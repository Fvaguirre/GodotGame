using Godot;
using System.Collections.Generic;

// Weaver.cs — the Unweaving Stone's spider: a PLANTED-FOOT surface walker over an authored rigged GLB.
//
// The model (assets/models/props/weaver_spider.glb) ships with a skeleton and NO animations (verified: the GLB's JSON
// chunk has no "animations" array), so nothing ever re-poses this skeleton behind us. That is why the gait can write
// ABSOLUTE, rest-derived bone poses straight out of Tick() instead of living in a SkeletonModifier3D like every other
// rig in this project — a modifier's read-modify-write style would integrate its own delta forever with no clip to
// reset it.
//
// THE RIG, re-measured off the GLB by accumulating each bone chain's rest transforms (do not trust the older table
// that used to live here — it was wrong on every axis and is the single biggest reason this walk kept getting
// rejected):
//   Bone_000 (root) -> Bone_001 (body). THIRTEEN chains hang off the body, and only TEN of them are legs:
//       leg: hip Bone_0NN -> knee Bone_0(NN-1) -> foot Bone_0(NN-2), reach 1.21..1.38
//       Bone_003 = ABDOMEN  (one segment, midline, runs back to z -1.24)   <- was being driven as a "pedipalp"
//       Bone_006 / Bone_009 = PEDIPALPS (reach 0.28 / 0.31, the paired mouthparts at z +1.03)  <- the bite
//   The old arrays mixed the two sides, drove pedipalp Bone_009 as a leg, and never drove leg Bone_039 at all — so a
//   mouthpart waved like a leg, one leg was frozen, and the travelling wave was handed out in scrambled body order.
//
// +Z IS FORWARD, proved off the rest pose three ways: the two short paired mouthpart chains sit at z +1.03 (anterior),
// the single unpaired abdomen chain runs to z -1.24 (posterior), and the mesh's tall bulk is at -Z tapering to a small
// low tip at +Z. Godot's Basis.LookingAt aims -Z at its target, so a +Z-forward model must be handed -f. The old code
// claimed that negation in a comment and did not do it: she walked the rock backwards.
//
// THE TECHNIQUE is the published one for procedural many-legged wall-walkers (PhilS94's Unity IK wall-walking spider,
// the 80.lv Godot 4.5 write-up, Ryan Juckett's analytic two-bone IK):
//   1. Each foot has a HOME in the body's frame; the world hold is only picked up when it has drifted too far.
//   2. A PLANTED foot is anchored in the PARENT's space and does not move at all until it swings. That, and only
//      that, is what "contact" means — a body-relative foot slides v*dt every single frame, which is the "floaty".
//   3. The BODY's HEIGHT is derived FROM the feet — but from the rig's own REST TRIANGLE, not from the toe
//      centroid: the height at which each leg's hip sits its own measured rest distance above its own foot bone,
//      clamped into the window in which no leg is past Stretch, with the belly clearance folded in as the last
//      constraint. The centroid rule reproduces the rest pose on a plane and on nothing else, and on this stone's
//      crown it stretched the uphill legs to 0.96 of reach while the belly guard shoved her back out every frame.
//      Deriving height from the feet does NOT make contact structural —
//      it makes the body track the feet, and the feet track the surface query. Get the query wrong and the whole
//      animal floats by exactly that much, self-consistently, with nothing in the walker able to notice; four
//      rejections say so. So the query is an exact ray-triangle cast against the rock's own mesh, and SelfTest()
//      measures the residual against those triangles rather than against the thing that placed the feet. (Her TILT
//      is read off the rock instead — see the note in Tick; taking that from the feet closes a loop and oscillates.)
//   4. Analytic two-bone IK per leg, pole = the body's own up (this rig's knees rest ABOVE the hip->foot line, the
//      classic arachnid high shoulder), so the joint cannot invert.
// Every constant below is derived from the measured rig or from the sampled rock; the handful that are not are each
// marked GUESS or say outright that the factor is a look call.
public partial class Weaver : Node3D
{
    // Hips FRONT -> BACK down each side, by measured hip Z (+0.715, +0.548, +0.232, -0.176, -0.585). Named by the
    // SIGN OF X rather than "left"/"right" because the three independent measurements of this rig disagreed about
    // which side of a +Z-facing spider is her left, and the gait does not care — it only needs the two mirror sets
    // in body order so the alternating pattern lands on real neighbours.
    private static readonly int[] HipNegX = { 24, 39, 30, 12, 18 };
    private static readonly int[] HipPosX = { 27, 36, 33, 15, 21 };
    private const int Legs = 10;

    // The foot bone is a LEAF: the visible tarsus is 0.42..0.49 of skin geometry hanging off it with no bone inside.
    // Measured off the GLB's skin weights (dominant-bone vertex farthest from each foot bone): mean bone->toe 0.4629
    // model units, at a mean 31 deg off the bone's own +Y axis. The gait aims that axis at the surface, so the toe
    // lands 0.4629 * cos(31 deg) = 0.394 below the foot bone. Ignoring this segment entirely is what buried the toes;
    // treating it as vertical is what lets the two-bone solver aim at a point the toe can actually reach.
    private const float TipDropModel = 0.394f;

    // --- the two numbers the rig cannot give us -----------------------------------------------------------------
    // GUESS: how long a leg spends in the air at her NATURAL pace. A spider's leg swing is around a tenth of a second;
    // nothing in the rig says so. It is a floor, not a constant: the duty cycle is the real constraint (see WalkTo),
    // so when she has to cover ground inside a ceremony's budget the swing shortens instead of the feet skating.
    private const float StepDurBase = 0.09f, StepDurMin = 0.045f;
    // GUESS: what fraction of the cycle a leg may be airborne. Under 0.5 keeps the majority of the feet down at any
    // instant, which is the difference between a walk and a swim.
    private const float Duty = 0.45f;
    private const int MaxSwing = 5;      // == Duty * Legs rounded up: the alternating pentapod, and no more
    // ONE NUMBER FOR "HOW MUCH OF A LEG MAY BE USED". There used to be five and they disagreed: Standable accepted a
    // stance at 1.00 of reach, Plant clamped to 0.97, the step trigger fired at 0.92, SelfTest warned above 0.90 and
    // the harness errored above 0.95 — so Seat() could return a 0.96 stance that SelfTest rejected on the very next
    // line (it did, twice, in the same log). This is the acceptance bound, the gather's clamp TARGET and the step
    // trigger; SelfTest asserts strictly above it, so a seat that passes cannot be one SelfTest fails. 0.88 rather
    // than the rig's own rest ratio (0.784 of _reach): the difference is the headroom one stride needs, and a leg
    // clamped to 0.88 still shows a third of the rest pose's knee bend where 0.97 showed none.
    private const float Stretch = 0.88f;

    // How far off her bearing she has to be before she gains NO ground at all. It used to be a hard 0.30rad gate that
    // dropped Speed to zero, which cost the errand a dead 0.78s on the first turn and is most of why she never
    // reached the mark inside the ceremony (measured: 3.70s of travel against a 1.50s timeout). Forward motion now
    // fades in continuously below this, so "turn, then crawl" still reads as two acts without stalling.
    private const float TurnGate = 1.00f;
    // A foot is FLOATING if it is further off the rock than this. Anything above it is the failure the user keeps
    // rejecting, so it is asserted rather than assumed — see SelfTest.
    private const float ContactTol = 0.02f;

    // --- rig, in SKELETON space (model units) -------------------------------------------------------------------
    private Skeleton3D _sk;
    // THE REAL TOE, measured off the skin weights at Build — not assumed. TipDropModel said the tarsus hangs
    // 0.394 straight down the foot bone's aim axis; the actual claw is 0.4625 model units out at 31.5 degrees OFF
    // that axis. Planting the phantom point meant the visible toe sat ~0.065u to the side of its "hold", and since
    // the aim is a minimal-arc rotation nothing pinned the roll, so the toe swept a circle of that radius as the
    // leg swung — up to 0.13u of slip, 28% of her body height. That is the float every reviewer kept seeing, and
    // no diagnostic in the file could see it because they all measured the phantom.
    private readonly Vector3[] _toeLocal = new Vector3[Legs];
    private readonly Vector3[] _toeNow = new Vector3[Legs];   // where each claw ACTUALLY ended up after posing, parent space
    private float _stepDurNat = 0.09f;   // cadence derived from leg length (Froude) — see Build
    private float _mScale = 1f;                                     // model units -> her local units
    private readonly int[] _hip = new int[Legs], _knee = new int[Legs], _foot = new int[Legs];
    private readonly Transform3D[] _hipInBody = new Transform3D[Legs];   // hip rest expressed in the BODY bone's rest frame
    private readonly Basis[] _kneeInHip = new Basis[Legs], _footInKnee = new Basis[Legs];
    private readonly Vector3[] _restHK = new Vector3[Legs];         // unit hip->knee in the HIP's own rest frame
    private readonly Vector3[] _restKF = new Vector3[Legs];         // unit knee->foot in the KNEE's own rest frame
    // …and the FOOT bone's own along-bone axis, measured off ITS rest basis. The old code reused _restKF here. That
    // only worked because this exporter happens to run every bone down local +Y, so the knee's axis and the foot's
    // coincide; the first rig that does not would have aimed every tarsus at nothing with no error anywhere.
    private readonly Vector3[] _restFT = new Vector3[Legs];
    private readonly Transform3D[] _footRestG = new Transform3D[Legs];   // foot bone rest, skeleton space — the frame the measured toe lives in
    private readonly float[] _l1 = new float[Legs], _l2 = new float[Legs];
    private int _bodyBone = -1;
    private Transform3D _bodyRestG;
    private Basis _bodyParentRest;
    private bool _hipsOnBody;                                       // every hip's parent IS the body bone

    // --- the walker, in HER LOCAL space (world units) ------------------------------------------------------------
    private readonly Vector3[] _home = new Vector3[Legs];           // where each toe wants to be, in her frame
    private readonly Vector3[] _hipL = new Vector3[Legs];           // and where the hip that has to reach it is
    private readonly float[] _restDrop = new float[Legs];           // how far the rig RESTS its hip above its own foot bone
    private readonly float[] _trig = new float[Legs];               // drift allowed before that leg picks its foot up
    private readonly float[] _reach = new float[Legs];              // 0.95 of that leg's own two-bone reach
    private readonly Vector3[] _tmpToe = new Vector3[Legs];         // scratch for the seat test — no per-candidate alloc
    private float _span, _tipY, _hipY, _tipDrop, _arc, _arriveR;
    private float _vNat, _turnNat, _trigMean;                       // the pace the RIG wants
    private float _vMax, _turnRate, _stepDur;                       // …and the pace this errand's budget demands
    public float Eta;                                               // solved travel time for the current WalkTo, seconds

    // --- the walker, in the PARENT's space (this is the part that must never be recomputed from the body) --------
    private readonly Vector3[] _fp = new Vector3[Legs];             // where each toe actually IS
    // Her INTENDED motion for this frame — the step's feed-forward. It used to be measured as (home - homePrev)/dt,
    // but `home` was sampled BEFORE HeightFromFeet rewrote Position and compared against a sample taken AFTER it did,
    // so every landing target carried the body's own height correction back into the gait. That is the same closed
    // loop as the spin bug this file's header warns about, one axis over; these two values cannot close one.
    private Vector3 _bodyVel, _spin;
    private readonly Vector3[] _stepFrom = new Vector3[Legs], _stepTo = new Vector3[Legs];
    private readonly bool[] _stepping = new bool[Legs];
    private readonly float[] _stepT = new float[Legs];

    private float _t;
    public float Speed = 0f;               // 0 = standing, 1 = full walk. Only drives the body's idle weight-shift now.
    private float _speedSm;

    // --- errand: crawl to a spot on the rock, then bite ----------------------------------------------------------
    private Vector3 _tgt, _seat;
    private bool _moving, _settled;
    private float _yaw, _yawTo;
    private Vector3 _heading = Vector3.Forward;
    private float _biteT, _biteDur;
    private int _palpL = -1, _palpR = -1;
    private Basis _palpLRest, _palpRRest, _palpLParent, _palpRParent;
    private bool _palpLOnBody, _palpROnBody;   // their parent IS Bone_001, which Pose re-poses every frame
    public bool Arrived => !_moving;
    public float DebugSeatY => _seat.Y;
    // Where she is going home TO, in her parent's space. The shrine needs it to know how long the carry is, and so
    // how much slack the thread should still be holding — see RespecShrine's ribbon rebuild.
    public Vector3 SeatPos => _seat;
    public float DebugToGo => _moving ? (_tgt - Position).Length() : 0f;
    public float DebugArriveR => _arriveR;
    public float RearNow => Rear;
    public bool AtSeat => _settled && (Position - _seat).Length() < _arriveR * 1.8f;

    // Where the thread is held: between the pedipalps, in the PARENT's space (the shrine's), which is the space the
    // trail ribbon is built in. Falls back to her origin before the rig is bound so a caller can never get garbage.
    public Vector3 MouthPar
    {
        get
        {
            if (_sk == null || _palpL < 0 || _palpR < 0) return Position;
            var a = _sk.GlobalTransform * _sk.GetBoneGlobalPose(_palpL).Origin;
            var b = _sk.GlobalTransform * _sk.GetBoneGlobalPose(_palpR).Origin;
            var w = (a + b) * 0.5f;
            return GetParent() is Node3D par ? par.ToLocal(w) : w;
        }
    }

    // FACE THE FRONT and hold it. Used while she is presenting at the top: the player must be looking at her face
    // for the whole pull, not at whichever way she happened to arrive.
    public void FaceFront()
    {
        if (!_onSurf) return;
        var n = SurfNormal(Position);
        var f = Vector3.Back - n * Vector3.Back.Dot(n);
        if (f.LengthSquared() > 1e-6f) _heading = f.Normalized();
    }

    // SNAP, don't ease. FaceFront only nudges the heading and lets the per-frame slerp catch up, which is right
    // while she is walking and wrong for the presentation: the player has to be looking at her FACE for the whole
    // pull, from the first frame of it. This also stops her dead, so the walk cannot drag the heading back.
    // Put her ON the seat immediately. Only for the watchdog: a carry that has not converged must still end with
    // her where the presentation belongs.
    public void SnapToSeat()
    { if (_settled) { Position = _seat; _moving = false; Speed = 0f; _onArrive = null; } }

    public void PresentToPlayer()
    {
        _moving = false; Speed = 0f; _onArrive = null;
        FaceFront();
        if (!_onSurf) return;
        var n = SurfNormal(Position);
        Basis = Basis.LookingAt(_heading, n).Orthonormalized();
    }

    // Side-to-side shimmy while she works the thread. Rides the same envelope as the rear, so it starts and stops
    // with it and needs no clock of its own.
    public float Wiggle => Rear;
    public bool Biting => _biteT > 0f;

    // ================= THE SURFACE SHE IS STUCK TO =================
    //
    // She is a SPIDER: she does not cross open air between the crown and a mark, she crawls the rock. Sampling the
    // rock's OWN triangles (rather than hugging an ellipsoid that was fitted to the procedural boulder and is half a
    // metre wider than this stone) is what finally gave real contact and a correct shadow, and it stays.
    //
    // WHAT CHANGED, twice over:
    //   (a) The sample used to be a CYLINDRICAL silhouette, "how far out is the surface at this angle and this
    //       height". That has no representation of the stone's TOP CAP, so at her spawn point directly over the crown
    //       it read the rim radius and shoved her 0.35u sideways off the peak with a near-horizontal "up" — and every
    //       foot target collapsed onto a 0.27u circle under her belly, which is precisely the folded-up-legs
    //       monstrosity the IK attempt was blamed for. The same table in SPHERICAL coordinates ("how far from the
    //       middle of the rock is the surface in this direction") is defined everywhere including the cap.
    //   (b) The cell values are no longer the outermost VERTEX in the cell. This rock has 8894 vertices against 2048
    //       cells and they thin out badly toward the crown — measured 2 to 5 samples per cell up there, with two
    //       whole rings EMPTY — so the max-of-a-handful-of-points reading was pure noise exactly where she starts,
    //       and the slope taken off it (i.e. her "up") was garbage. Every cell is now an exact RAY-TRIANGLE
    //       intersection along its own centre direction, computed once at spawn by rasterising each of the rock's
    //       triangles into the cells it covers. That is the canonical raycast every reference implementation uses,
    //       just paid for once instead of ten times a frame.
    //   (c) …and the TABLE IS NO LONGER WHAT HER FEET ARE PLACED AGAINST. Measured against the real 17,773-triangle
    //       mesh, a 64x32 bilinear table is p99 0.026u / max 0.046u off over the face she crawls — a fifth of her
    //       body height of float, and no amount of gait tuning can take it out. So the same rasterisation that fills
    //       the table now ALSO buckets every triangle into the cell it covers, and RadiusOf() finishes with a real
    //       ray-triangle cast against that bucket. The table survives as the broad phase: it is what the body's TILT
    //       is read off (a normal differenced from exact facets jitters by tens of degrees and shakes her), and it is
    //       the fallback for any direction the buckets do not cover.
    private const int ABins = 64, EBins = 32;
    private float[,] _rad;
    private Vector3[] _tv;         // 3 verts per triangle, in her parent's space
    private int[] _cellOff, _cellTri;   // CSR: which triangles can be hit looking out through each (azimuth, elevation) cell
    private bool _radial, _onSurf;
    private Vector3 _sc, _sr;      // centre (both models) and ellipsoid radii (fallback only)
    private float _standOff;       // fallback only — on the real rock the ride height comes from the FEET
    private int _gathered, _gatherFrames, _bellyFired;   // diagnostics: both firing often means the surface query is lying to the walker
    private bool _gatherWarned;

    public void SetSurface(Vector3 centre, Vector3 radii, float standOff)
    {
        _sc = centre; _sr = radii; _standOff = standOff; _onSurf = true; _radial = false;
        Position = ToSurface(Position);
        Settle();
    }

    public void SetShellFromMesh(Mesh m, float scale, float standOff)
    {
        if (m == null || m.GetSurfaceCount() == 0) return;
        var ab = m.GetAabb();
        // The rock's MeshInstance3D is re-centred on XZ and sat on y=0 (BuildAuthoredRock); sampling raw vertices
        // without the same offset is only a 2mm error on THIS model but it is free to be exact, and a swapped rock
        // that is not already centred would otherwise silently walk her beside it.
        var off = new Vector3(-(ab.Position.X + ab.Size.X * 0.5f) * scale, -ab.Position.Y * scale, -(ab.Position.Z + ab.Size.Z * 0.5f) * scale);
        _sc = new Vector3(0f, ab.Size.Y * scale * 0.5f, 0f);
        _rad = new float[ABins, EBins];
        int filled = 0;

        var tris = new List<Vector3>();
        for (int s = 0; s < m.GetSurfaceCount(); s++)
        {
            var arr = m.SurfaceGetArrays(s);
            var vv = arr[(int)Mesh.ArrayType.Vertex];
            if (vv.VariantType == Variant.Type.Nil) continue;
            var verts = vv.As<Vector3[]>();
            var iv = arr[(int)Mesh.ArrayType.Index];
            int[] idx = iv.VariantType == Variant.Type.Nil ? null : iv.As<int[]>();
            int cnt = idx != null ? idx.Length : verts.Length;
            for (int t = 0; t + 2 < cnt; t += 3)
            {
                tris.Add(verts[idx != null ? idx[t] : t] * scale + off);
                tris.Add(verts[idx != null ? idx[t + 1] : t + 1] * scale + off);
                tris.Add(verts[idx != null ? idx[t + 2] : t + 2] * scale + off);
            }
        }
        _tv = tris.ToArray();

        // One pass fills the smooth table AND buckets each triangle into every cell it can be seen through. The bucket
        // is what makes an exact per-foot raycast affordable: ~2000 cells against ~8900 triangles is a handful of
        // triangle tests per placement instead of the whole mesh.
        var bucket = new List<int>[ABins * EBins];
        for (int t = 0; t * 3 + 2 < _tv.Length; t++)
            Raster(_tv[t * 3], _tv[t * 3 + 1], _tv[t * 3 + 2], t, bucket, ref filled);
        _cellOff = new int[ABins * EBins + 1];
        int total = 0;
        for (int c = 0; c < bucket.Length; c++) { _cellOff[c] = total; total += bucket[c]?.Count ?? 0; }
        _cellOff[bucket.Length] = total;
        _cellTri = new int[total];
        for (int c = 0; c < bucket.Length; c++)
            if (bucket[c] != null) bucket[c].CopyTo(_cellTri, _cellOff[c]);
        // Fall back to the old outermost-vertex reading only if the mesh handed over no usable triangles at all —
        // a coarse surface still beats none, and the alternative is a spider stood on the centreline.
        if (filled < ABins * EBins / 2)
        {
            for (int s = 0; s < m.GetSurfaceCount(); s++)
            {
                var arr = m.SurfaceGetArrays(s);
                var vv = arr[(int)Mesh.ArrayType.Vertex];
                if (vv.VariantType == Variant.Type.Nil) continue;
                foreach (var v0 in vv.As<Vector3[]>())
                {
                    var d = v0 * scale + off - _sc;
                    float r = d.Length();
                    if (r < 1e-5f) continue;
                    int ai = Mathf.Clamp((int)(Mathf.PosMod(Mathf.Atan2(d.X, d.Z), Mathf.Tau) / Mathf.Tau * ABins), 0, ABins - 1);
                    int ei = Mathf.Clamp((int)((Mathf.Asin(Mathf.Clamp(d.Y / r, -1f, 1f)) / Mathf.Pi + 0.5f) * EBins), 0, EBins - 1);
                    if (r > _rad[ai, ei]) _rad[ai, ei] = r;
                }
            }
        }
        // Fill empties, so a sparse band cannot drop her to the centreline: first from neighbours around the same
        // ring, then whole empty rings from the nearest ring that has data (only ever the poles on a closed mesh).
        var has = new bool[EBins];
        for (int e = 0; e < EBins; e++)
            for (int a = 0; a < ABins; a++) if (_rad[a, e] > 0f) { has[e] = true; break; }
        for (int e = 0; e < EBins; e++)
        {
            if (!has[e]) continue;
            for (int a = 0; a < ABins; a++)
            {
                if (_rad[a, e] > 0f) continue;
                for (int d = 1; d <= ABins / 2; d++)
                {
                    float v = Mathf.Max(_rad[(a + d) % ABins, e], _rad[(a - d + ABins) % ABins, e]);
                    if (v > 0f) { _rad[a, e] = v; break; }
                }
            }
        }
        for (int e = 0; e < EBins; e++)
        {
            if (has[e]) continue;
            int src = -1;
            for (int d = 1; d < EBins && src < 0; d++)
            {
                if (e - d >= 0 && has[e - d]) src = e - d;
                else if (e + d < EBins && has[e + d]) src = e + d;
            }
            if (src < 0) continue;
            for (int a = 0; a < ABins; a++) _rad[a, e] = _rad[a, src];
        }

        _standOff = standOff; _onSurf = true; _radial = true;
        Position = Seat(Position);
        Settle();
    }

    // Burn one triangle into every cell whose centre direction it covers. A triangle smaller than a cell touches one
    // or two; the ones that straddle the azimuth seam or sit over a pole span the whole ring, which is what the
    // `wrap` test catches — miss it and the crown gets a wedge of holes.
    private void Raster(Vector3 a, Vector3 b, Vector3 c, int tri, List<int>[] bucket, ref int filled)
    {
        Cell(a, out float a1, out float e1); Cell(b, out float a2, out float e2); Cell(c, out float a3, out float e3);
        float amin = Mathf.Min(a1, Mathf.Min(a2, a3)), amax = Mathf.Max(a1, Mathf.Max(a2, a3));
        float emin = Mathf.Min(e1, Mathf.Min(e2, e3)), emax = Mathf.Max(e1, Mathf.Max(e2, e3));
        bool wrap = amax - amin > 0.5f;
        int el0 = Mathf.Max(0, Mathf.FloorToInt(emin * EBins - 0.5f) - 1);
        int el1 = Mathf.Min(EBins - 1, Mathf.CeilToInt(emax * EBins - 0.5f) + 1);
        int az0 = wrap ? 0 : Mathf.FloorToInt(amin * ABins - 0.5f) - 1;
        int az1 = wrap ? ABins - 1 : Mathf.CeilToInt(amax * ABins - 0.5f) + 1;
        for (int ai = az0; ai <= az1; ai++)
        {
            int A = ((ai % ABins) + ABins) % ABins;
            for (int ei = el0; ei <= el1; ei++)
            {
                int cell = A * EBins + ei;
                (bucket[cell] ??= new List<int>(4)).Add(tri);
                float t = RayTri(_sc, DirOf((A + 0.5f) / ABins, (ei + 0.5f) / EBins), a, b, c);
                if (t <= _rad[A, ei]) continue;
                if (_rad[A, ei] <= 0f) filled++;
                _rad[A, ei] = t;   // FARTHEST hit: a concavity must not hide the outer skin she walks on
            }
        }
    }

    private void Cell(Vector3 p, out float a01, out float e01)
    {
        var d = p - _sc; float r = d.Length();
        a01 = Mathf.PosMod(Mathf.Atan2(d.X, d.Z), Mathf.Tau) / Mathf.Tau;
        e01 = r < 1e-6f ? 0.5f : Mathf.Asin(Mathf.Clamp(d.Y / r, -1f, 1f)) / Mathf.Pi + 0.5f;
    }
    private static Vector3 DirOf(float a01, float e01)
    {
        float el = (e01 - 0.5f) * Mathf.Pi, az = a01 * Mathf.Tau;
        return new Vector3(Mathf.Cos(el) * Mathf.Sin(az), Mathf.Sin(el), Mathf.Cos(el) * Mathf.Cos(az));
    }

    // Moller-Trumbore, deliberately TWO-SIDED: nothing here knows the rock's winding and a back-facing triangle is
    // still the surface she has to stand on.
    private static float RayTri(Vector3 o, Vector3 d, Vector3 a, Vector3 b, Vector3 c)
    {
        var e1 = b - a; var e2 = c - a;
        var p = d.Cross(e2);
        float det = e1.Dot(p);
        if (Mathf.Abs(det) < 1e-12f) return -1f;
        float inv = 1f / det;
        var tv = o - a;
        float u = tv.Dot(p) * inv;
        if (u < -1e-5f || u > 1.00001f) return -1f;
        var q = tv.Cross(e1);
        float v = d.Dot(q) * inv;
        if (v < -1e-5f || u + v > 1.00001f) return -1f;
        return e2.Dot(q) * inv;
    }

    // Radius of the stone in a given (azimuth, elevation) cell, bilinear about the CELL CENTRES — sampling from the
    // cell's low corner (which the old table did) biases every lookup half a bin outward, and half a bin on the
    // crown's 35-degree cone is 6cm of pure float.
    private float RadiusAE(float a01, float e01)
    {
        float af = a01 * ABins - 0.5f, ef = Mathf.Clamp(e01, 0f, 1f) * EBins - 0.5f;
        int a0 = Mathf.FloorToInt(af), e0 = Mathf.FloorToInt(ef);
        float ta = af - a0, te = ef - e0;
        int A0 = ((a0 % ABins) + ABins) % ABins, A1 = (A0 + 1) % ABins;
        int E0 = Mathf.Clamp(e0, 0, EBins - 1), E1 = Mathf.Clamp(e0 + 1, 0, EBins - 1);
        if (e0 < 0 || e0 >= EBins - 1) te = Mathf.Clamp(te, 0f, 1f);
        return Mathf.Lerp(Mathf.Lerp(_rad[A0, E0], _rad[A1, E0], ta),
                          Mathf.Lerp(_rad[A0, E1], _rad[A1, E1], ta), te);
    }

    // THE EXACT SURFACE, in one direction: a real ray-triangle cast against the triangles bucketed into that cell.
    // Returns -1 when nothing is bucketed there, which is the caller's cue to fall back to the smooth table rather
    // than to invent a radius. FARTHEST hit for the same reason the table takes it — the ray starts at the middle of
    // the rock, so the last thing it crosses is the outer skin she walks on.
    private float RadiusExact(Vector3 dir)
    {
        if (_cellOff == null) return -1f;
        int A = Mathf.Clamp((int)(Mathf.PosMod(Mathf.Atan2(dir.X, dir.Z), Mathf.Tau) / Mathf.Tau * ABins), 0, ABins - 1);
        int E = Mathf.Clamp((int)((Mathf.Asin(Mathf.Clamp(dir.Y, -1f, 1f)) / Mathf.Pi + 0.5f) * EBins), 0, EBins - 1);
        int c = A * EBins + E;
        float best = -1f;
        for (int k = _cellOff[c]; k < _cellOff[c + 1]; k++)
        {
            int t = _cellTri[k] * 3;
            float h = RayTri(_sc, dir, _tv[t], _tv[t + 1], _tv[t + 2]);
            if (h > best) best = h;
        }
        return best;
    }

    // Where a FOOT goes: the true mesh. (SurfSmooth below is the table, and the body's tilt still comes off that.)
    private Vector3 SurfDir(Vector3 dir) => _sc + dir * RadiusOf(dir);

    private Vector3 SurfSmooth(Vector3 dir)
    {
        float a01 = Mathf.PosMod(Mathf.Atan2(dir.X, dir.Z), Mathf.Tau) / Mathf.Tau;
        float e01 = Mathf.Asin(Mathf.Clamp(dir.Y, -1f, 1f)) / Mathf.Pi + 0.5f;
        return _sc + dir * RadiusAE(a01, e01);
    }
    private Vector3 SurfAE(float a01, float e01)
    {
        float el = (Mathf.Clamp(e01, 0f, 1f) - 0.5f) * Mathf.Pi, az = a01 * Mathf.Tau;
        var dir = new Vector3(Mathf.Cos(el) * Mathf.Sin(az), Mathf.Sin(el), Mathf.Cos(el) * Mathf.Cos(az));
        return _sc + dir * RadiusAE(a01, e01);
    }

    public Vector3 ToSurface(Vector3 p)
    {
        if (_radial)
        {
            var d = p - _sc;
            if (d.LengthSquared() < 1e-8f) d = Vector3.Up;
            return SurfDir(d.Normalized());
        }
        var q = p - _sc;
        var u = new Vector3(q.X / _sr.X, q.Y / _sr.Y, q.Z / _sr.Z);
        if (u.LengthSquared() < 1e-8f) u = Vector3.Up;
        u = u.Normalized();
        var on = _sc + new Vector3(u.X * _sr.X, u.Y * _sr.Y, u.Z * _sr.Z);
        return on + SurfNormal(on) * _standOff;
    }

    // Outward normal. Four surface samples in a small tangent frame around the direction to p, crossed — that is
    // pole-free (a finite difference in azimuth/height degenerates at the crown, which is exactly where she starts)
    // and it is the true slope of the sampled stone rather than of a lossy silhouette.
    private Vector3 SurfNormal(Vector3 p)
    {
        if (_radial)
        {
            var d = p - _sc;
            if (d.LengthSquared() < 1e-8f) d = Vector3.Up;
            var dir = d.Normalized();
            var t1 = dir.Cross(Vector3.Up);
            if (t1.LengthSquared() < 1e-6f) t1 = dir.Cross(Vector3.Right);
            t1 = t1.Normalized();
            var t2 = dir.Cross(t1).Normalized();
            const float eps = 0.09f;   // ~1 azimuth bin: any tighter and the difference lives inside one cell
            // SMOOTH samples on purpose. Differencing the EXACT mesh here reads individual facets — on this rock a
            // facet is ~0.05u against a 0.126u sample spacing, so her "up" would swing tens of degrees between
            // adjacent frames and shake the whole animal. The table is the right tool for a tilt field; it is the
            // wrong tool for a foot, which is why those two now go to different places.
            var n = (SurfSmooth((dir + t1 * eps).Normalized()) - SurfSmooth((dir - t1 * eps).Normalized()))
                .Cross(SurfSmooth((dir + t2 * eps).Normalized()) - SurfSmooth((dir - t2 * eps).Normalized()));
            if (n.Dot(dir) < 0f) n = -n;
            return n.LengthSquared() < 1e-10f ? dir : n.Normalized();
        }
        var q = p - _sc;
        var e = new Vector3(q.X / (_sr.X * _sr.X), q.Y / (_sr.Y * _sr.Y), q.Z / (_sr.Z * _sr.Z));
        return e.LengthSquared() < 1e-8f ? Vector3.Up : e.Normalized();
    }

    // DROP a point onto the rock ALONG A GIVEN AXIS — the raycast the references use to place a foot, solved against
    // the radial table by Newton rather than against 17,000 triangles. Projecting a foot RADIALLY from the middle of
    // the rock instead (which is all ToSurface can do) slides it metres down the flank near the crown, because up
    // there the surface is steeply inclined to the radius: measured, one home moved 1.2u and ended up halfway down
    // the stone. Dropped along her own up-axis the same foot moves 0.2u and lands where a foot should.
    private Vector3 Drop(Vector3 p, Vector3 n) => Drop(p, n, out _);

    // ITERATES TO A RESIDUAL, and hands it back. The old version ran a fixed four Newton steps and returned whatever
    // it had with no convergence test — simulated against her ten homes, one or two feet in ten finished more than
    // 2cm off the surface every frame, and nothing anywhere could tell. Every caller that cares about contact now
    // gets the number, and SelfTest/Diag fail on it.
    private Vector3 Drop(Vector3 p, Vector3 n, out float residual)
    {
        residual = 0f;
        if (!_radial) return ToSurface(p);
        // 20, not 12. On a near-tangential axis the 0.25 cosine clamp plus the 0.85 under-relaxation converges
        // slowly, and twelve steps left the worst foot in ten 0.011u off the rock every frame — a centimetre of
        // float on a 0.46u creature, which is the only residual the last run still reported.
        for (int it = 0; it < 20; it++)
        {
            var d = p - _sc; float r = d.Length();
            if (r < 1e-5f) return p;
            var dr = d / r;
            float gap = r - RadiusOf(dr);
            residual = Mathf.Abs(gap);
            if (residual < 1e-4f) return p;
            // The gap is measured along the RADIUS but we are moving along n, so it is divided by the cosine between
            // them; clamped because on a near-tangential axis that ratio runs away and would fling the foot. The
            // 0.85 under-relaxation is what stops that clamp turning into a two-step limit cycle on a steep flank,
            // which is where the old fixed-iteration version left its worst 0.043u of float.
            p -= n * (0.85f * gap / Mathf.Max(0.25f, dr.Dot(n)));
        }
        var dd = p - _sc; float rr = dd.Length();
        residual = rr < 1e-5f ? 0f : Mathf.Abs(rr - RadiusOf(dd / rr));
        return p;
    }

    // EXACT where the mesh is bucketed, the smooth table only where it is not — and NEVER a sentinel. A radius of
    // zero or less is not a surface, it is "I do not know", and handing that to Drop()/Plant() collapses every foot
    // target onto the middle of the rock. The table's empty cells are already filled from their neighbours at build
    // time, so the last clause can only fire on a mesh with no triangles at all; it holds her stance's own radius
    // rather than teleporting her to the centreline.
    private float RadiusOf(Vector3 dir)
    {
        float e = RadiusExact(dir);
        if (e > 0f) return e;
        float t = RadiusAE(Mathf.PosMod(Mathf.Atan2(dir.X, dir.Z), Mathf.Tau) / Mathf.Tau,
                           Mathf.Asin(Mathf.Clamp(dir.Y, -1f, 1f)) / Mathf.Pi + 0.5f);
        return t > 1e-4f ? t : Mathf.Max(_span, 0.05f);
    }

    // WHERE SHE SITS. She is 1.17u across the toes but the crown of this stone is barely 0.2u wide: seated dead on
    // the apex, EVERY foot target is out of reach (measured 1.97 of a full leg — the toes cannot get within a whole
    // leg-length of the rock) and the peak comes up through her belly. So walk down the meridian she was placed on
    // to the first point where all ten toes can actually be planted without a straight leg. That test is the rig's
    // own reach against the sampled stone; nothing here is a height that looked about right.
    private Vector3 Seat(Vector3 p)
    {
        if (!_radial) return ToSurface(p);
        var d = p - _sc;
        if (d.LengthSquared() < 1e-8f) d = Vector3.Up;
        d = d.Normalized();
        float a01 = Mathf.PosMod(Mathf.Atan2(d.X, d.Z), Mathf.Tau) / Mathf.Tau;
        float e0 = Mathf.Asin(Mathf.Clamp(d.Y, -1f, 1f)) / Mathf.Pi + 0.5f;
        // THREE IN A ROW, not the first hit. The stone is lumpy and the crown throws up isolated knobs that pass the
        // reach test on their own while every neighbouring patch fails — seated on one of those she can stand but she
        // cannot take a step off it. Requiring the patch below to work as well is what makes the seat a place she can
        // walk away from. (Measured: the first-hit rule perched her at y 4.34 and the first second of the walk was
        // spent with a leg stretched to 1.9 of its own length.)
        // TWO PASSES. The first wants a patch that is both reachable AND clear of her belly; the second drops the
        // belly test, because a spider with the crown grazing her sternum still reads better than one seated at the
        // stone's equator, which is where the single-pass version fell through to. Which pass won is printed, so a
        // rock this shape can never quietly move her halfway down itself again.
        for (int pass = 0; pass < 2; pass++)
        {
            int run = 0; var first = Vector3.Zero;
            for (float e = e0; e > 0.5f; e -= 0.5f / EBins)
            {
                var s = SurfAE(a01, e);
                if (Standable(s, pass == 0)) { if (run++ == 0) first = s; if (run >= 3) { _seatPass = pass; return first; } }
                else run = 0;
            }
        }
        _seatPass = 2;
        return SurfAE(a01, 0.5f);   // the stone's own equator: the widest it ever gets
    }
    private int _seatPass = -1;

    // ONE RULE FOR THE RIDE HEIGHT, called from BOTH the seat test and the walker, and it is no longer the toe
    // CENTROID.
    //
    // The old rule pinned her origin a constant _tipY under the mean toe. That reproduces the rest pose on a PLANE
    // and nowhere else, because it holds the wrong thing constant: it fixes the body's offset from the mean toe and
    // lets each leg's own hip->toe distance be whatever the rock makes it. On this crown a leg reaching UPHILL finds
    // that the shell has fallen away over the shoulder — measured, one home dropped 0.3u below her tangent plane —
    // the body follows the MEAN of that, and the uphill legs finish at 0.96 of their own reach. That is the logged
    // `extension 0.96`, the harness error, and the straight radial spokes in every rejected capture.
    //
    // So the height is solved against the RIG'S OWN REST TRIANGLE instead. Each leg states the height at which its
    // hip would sit exactly its rest distance above its own foot bone (`_restDrop`, measured, per leg — on a plane
    // this is the rest pose EXACTLY, per leg, to the last decimal), and also states the WINDOW of heights inside
    // which that leg is under Stretch of its reach. Take the mean of the wants, CLAMP it into the intersection of
    // the windows, and no leg can be a straight spoke while any height exists that would have avoided it.
    //
    // The belly clearance is folded in HERE as the last constraint rather than applied afterwards. It used to be a
    // post-hoc shove in HeightFromFeet that fought Errand's own Drop for ownership of Position.Y: the log read
    // `belly-guard 560` against 560 frames, i.e. it fired EVERY frame, which is a per-frame vertical oscillation of
    // a fifth of her body height and is a large part of what still read as popping and floating.
    private Vector3 BodyHeightOn(Vector3 near, Basis bs, Vector3 n, Vector3[] toe, bool[] air, bool belly)
    {
        float want = 0f, lo = -1e9f, hi = 1e9f; int np = 0;
        for (int i = 0; i < Legs; i++)
        {
            if (air != null && air[i]) continue;
            // hip -> FOOT BONE, measured from the body BEFORE this frame's lift, so the lift is the only unknown.
            var q = toe[i] + n * _tipDrop - near - bs * _hipL[i];
            float a = q.Dot(n);
            float run = (q - n * a).Length();               // the lateral run the leg has to cover — height cannot change it
            want += a + _restDrop[i]; np++;
            float m = Stretch * _reach[i];
            // Nothing to say when the run alone already exceeds the leg: that foot is out of reach at EVERY height
            // and only Plant's gather can save it. Leaving the window open is what lets the other nine still choose.
            if (run >= m) continue;
            float h = Mathf.Sqrt(m * m - run * run);
            lo = Mathf.Max(lo, a - h); hi = Mathf.Min(hi, a + h);
        }
        if (np == 0) return near;
        want /= np;
        float lift = lo <= hi ? Mathf.Clamp(want, lo, hi) : (lo + hi) * 0.5f;
        var p = near + n * lift;
        if (!belly || !_radial) return p;

        // …and the stone must not come up through her BODY. Her body begins at the plane her hips sit in (measured
        // 0.1357u above her origin, which is her toe plane) — testing her ORIGIN had it backwards, since the origin
        // is MEANT to sit below the crest by the foot span's sag. Two passes because the shift is along n while the
        // gap is measured along the radius.
        for (int it = 0; it < 2; it++)
        {
            var d = p + n * _hipY - _sc; float r = d.Length();
            if (r < 1e-5f) break;
            var dr = d / r;
            float gap = r - RadiusOf(dr);
            if (gap >= -1e-4f) break;
            if (it == 0) _bellyFired++;
            p -= n * (gap / Mathf.Max(0.25f, dr.Dot(n)));
        }
        return p;
    }

    // Can she stand here in her NATURAL stance — every toe on the rock, no leg past Stretch, and the rock not
    // through her belly? Deliberately the un-gathered stance: Plant() below will pull a leg in to keep a foot down
    // anywhere, so testing with it would call the bare apex standable, and a spider clutching a point with all ten
    // legs folded is the thing that got this rejected. Now measured with the SAME bound the walker clamps to, so
    // Seat can no longer hand back a stance SelfTest rejects on the next line.
    private bool Standable(Vector3 cand, bool needBelly = true)
    {
        var n = SurfNormal(cand);
        var f = n.Cross(Vector3.Up);
        if (f.LengthSquared() < 1e-6f) f = n.Cross(Vector3.Right);
        var bs = Basis.LookingAt(-f.Normalized(), n).Orthonormalized();
        for (int i = 0; i < Legs; i++) _tmpToe[i] = Drop(cand + bs * _home[i], n);
        var body = BodyHeightOn(cand, bs, n, _tmpToe, null, needBelly);
        for (int i = 0; i < Legs; i++)
            if ((_tmpToe[i] + n * _tipDrop - (body + bs * _hipL[i])).Length() > Stretch * _reach[i]) return false;
        return true;
    }

    // Where leg i's toe goes: its home plus this step's feed-forward, dropped onto the rock, and — only if that lands
    // outside the leg — SHORTENED ALONG ITS OWN DIRECTION back onto the hip's reach sphere and re-dropped.
    //
    // The old version lerped the HOME toward the hip and then re-added the feed-forward AFTER the gather, so the
    // feed-forward was never shortened and the loop could only converge by collapsing the stance: six iterations
    // bottom out at 0.8^6 = 26% of the rest offset, i.e. the toe almost directly under the hip. That is the bunched,
    // vertical-legged pose in the rejected captures. Clamping the FINAL target instead preserves the sprawl — the
    // step gets shorter, the splay does not.
    //
    // It is also instrumented, because it is a MASK: it turns an unreachable target into a barely-reachable straight
    // one instead of failing loudly, and every time it fires it is telling us the surface query is wrong.
    private Vector3 Plant(int i, Vector3 n, Vector3 extra)
    {
        var hipW = Position + Basis * _hipL[i];
        var p = Drop(Position + Basis * _home[i] + extra, n);
        float lim = Stretch * _reach[i];
        for (int it = 0; it < 4; it++)
        {
            var v = p + n * _tipDrop - hipW;         // the FOOT BONE's target is what has to be in reach
            float d = v.Length();
            if (d <= lim || d < 1e-5f) break;
            _gathered++;
            // Clamped to Stretch, not to 1.00 and not to the old 0.97: landing ON the reach sphere leaves the leg
            // dead straight, which IS the rejected pose. Accepting up to 1.00 and clamping to 0.97 also meant the
            // acceptance test and the clamp disagreed, so the gather could not converge on a value the rest of the
            // file called legal. One bound does both.
            p = Drop(hipW + v * (lim / d) - n * _tipDrop, n);
        }
        return p;
    }

    // (There used to be a `Ready` property here. Nothing called it and it hid Node.Ready — CS0108 on every build.)

    // Send her somewhere in the shrine's local space. She crawls rather than teleports, because the whole reason she
    // exists is that a player should SEE something perform the unweaving.
    //
    // THE TARGET IS PROJECTED ONTO THE ROCK, and it has to be: the shrine's rune anchors are laid out on BodyExt
    // (the PROCEDURAL boulder's ellipsoid, half-extents 2.17 x 2.52 x 1.96) while the authored stone standing there
    // is 1.47 x 2.28 x 1.48, so every perch it hands over is ~0.9u out in open air. Walking at one of those, she
    // would creep to the nearest bit of rock and then never register as Arrived, and the ceremony would time out on
    // her every single time. Treating the perch as a BEARING and finding the rock at that bearing is what makes her
    // stand at the mark. (The mark's own geometry is the shrine's problem, not the walker's.)
    //
    // THE BUDGET IS AN ARGUMENT, not a hope. Her natural pace falls out of the rig (a leg must step once per 2*trig
    // of travel and may only be airborne for Duty of its cycle), and that pace is 0.95u/s — against a 2.34u surface
    // path from the crown to a mark and a ceremony that gives her 1.5s, which is 3.70s of travel and is why the hard
    // timeout fired EVERY time and the bite played into open air near the crown. So the caller states the budget and
    // this solves the pace from the actual arc, clamping to what still reads as a spider rather than a dragged prop.
    // The swing time shortens with the pace instead of the feet skating: the duty cycle is the real constraint and
    // StepDur is the free variable, not the other way round.
    // BEATS REPORT THEIR OWN COMPLETION. Nothing outside this class should be timing her: her speed is derived
    // from leg length and her cadence from Froude scaling, so every duration moves the moment she is rescaled or
    // re-tuned — which happened twice in one session, sending the crown-to-mark trip from 3s to 8s and back. A
    // caller that waits on these callbacks is correct at any size; a caller holding a stopwatch is correct at
    // exactly one.
    private System.Action _onArrive, _onBiteDone;

    public void WalkTo(Vector3 localTarget, float budget = 0f, System.Action onArrive = null)
    {
        _onArrive = onArrive;
        _tgt = _onSurf ? ToSurface(localTarget) : localTarget;
        _moving = true;
        _vMax = _vNat; _turnRate = _turnNat; _stepDur = _stepDurNat;

        // Arc along the rock, not the chord: she crawls the surface, and on a stone this size the chord under-reads
        // the trip by a third at the crown-to-face angles this errand actually uses.
        var a = Position - _sc; var b = _tgt - _sc;
        float ra = a.Length(), rb = b.Length();
        float arc = ra > 1e-4f && rb > 1e-4f && _radial
            ? Mathf.Acos(Mathf.Clamp(a.Dot(b) / (ra * rb), -1f, 1f)) * (ra + rb) * 0.5f + Mathf.Abs(ra - rb)
            : (_tgt - Position).Length();
        // The turn is paid before any ground is gained above TurnGate, and the last _span is walked on the ease-out's
        // 0.3..1 ramp — both are in the estimate, because leaving them out is what made the old 1.5s look sufficient.
        var toT = _tgt - Position;
        float ang = toT.LengthSquared() > 1e-8f ? Mathf.Acos(Mathf.Clamp(_heading.Dot(toT.Normalized()), -1f, 1f)) : 0f;
        Eta = Travel(arc, ang, _vNat, _turnNat);
        if (budget > 0.05f && Eta > budget)
        {
            // Everything in Travel except the fixed 0.05 settle is a distance over a rate, and the turn rate is
            // derived from vMax, so the whole estimate is EXACTLY (Eta - 0.05)/k + 0.05. One factor solves the
            // budget outright — no iteration, and no quietly accepting an over-budget Eta from a single pass that
            // used the wrong ratio (the log read `eta 1.36s` against a 1.35s budget).
            float k = Mathf.Clamp((Eta - 0.05f) / Mathf.Max(budget - 0.05f, 0.02f), 1f, StepDurBase / StepDurMin);
            _vMax = _vNat * k; _turnRate = _turnNat * k; _stepDur = StepDurBase / k;
            // …and when the clamp cannot meet the budget, SAY SO: Eta is re-measured and handed back over budget so
            // the ceremony's hold is sized off the truth rather than off a number that was asserted and not met.
            Eta = Travel(arc, ang, _vMax, _turnRate);
        }
    }
    // Every term here is a real cost the walker pays, because the point of the exercise is that the estimate and the
    // walk agree: she stops when her MOUTH is over the mark (_arriveR), turns the whole way in at `turn`, gains
    // ground during that turn on Errand's own ramp, and eases to 0.3 over the last stride.
    private float Travel(float arc, float ang, float v, float turn)
    {
        arc = Mathf.Max(0f, arc - _arriveR);
        float t = Mathf.Max(turn, 0.01f);
        // THE TURN IS CHARGED IN FULL. The old estimate billed it as a flat 0.5*ang/turn "stall" AND billed the same
        // stretch again at full v further down, so it under-read every errand that opened with a turn — which is
        // every errand, since Settle deliberately rests her ACROSS the slope.
        float tTurn = ang / t;
        // Ground genuinely gained while turning, integrated against Errand's gate law (gate = 1 - ang/TurnGate)
        // rather than assumed to be nothing. Halved because Errand advances along her HEADING, not along the
        // bearing to the mark, so only about half of that path closes the distance.
        float m = Mathf.Min(ang, TurnGate);
        float gained = Mathf.Min(arc, 0.5f * v / t * (m - m * m / (2f * TurnGate)));
        float rest = arc - gained;
        float slow = Mathf.Min(rest, _span);
        return tTurn + Mathf.Max(0f, rest - slow) / v + slow / (0.65f * v) + 0.05f;
    }

    // Snap the pedipalps shut on the thread. Bone_006 / Bone_009 — the two SHORT PAIRED chains at z +1.03, i.e. the
    // only part of this rig that reads as a mouth. The old code drove Bone_003 as one of them, which is the abdomen:
    // she used to bite by waggling her backside. (It was moot anyway — Tick never read _biteT, so the bite was a
    // visual no-op. It is driven for real below.)
    public void Bite(float dur = 0.55f, System.Action onDone = null)
    { _biteDur = Mathf.Max(dur, 0.05f); _biteT = _biteDur; _onBiteDone = onDone; }

    // 0 while she is standing, 1 at the top of the strike. Salticids rear the FRONT pair before they bite — it is
    // the single most recognisable thing a jumping spider does, and it is what turns "she is next to the mark"
    // into "she is attacking the mark". Front legs are index 0 (left) and 5 (right); the ordering is front->back
    // per side, which is exactly why that ordering is load-bearing.
    private float Rear => _biteDur > 0.001f && _biteT > 0f
        ? Mathf.Sin(Mathf.Clamp(1f - _biteT / _biteDur, 0f, 1f) * Mathf.Pi) : 0f;

    // `height` is the desired body height in world units; the GLB is normalised to it off its own AABB so a model
    // swap does not silently rescale the creature.
    public bool Build(float height)
    {
        var ps = GD.Load<PackedScene>("res://assets/models/props/weaver_spider.glb");
        if (ps == null) { GD.PushWarning("[weaver] spider GLB missing"); return false; }
        var root = ps.Instantiate<Node3D>();
        AddChild(root);

        _sk = FindSkeleton(root);
        if (_sk == null) { GD.PushWarning("[weaver] no Skeleton3D in the spider GLB"); return false; }

        // Scale off the visual AABB rather than a bone, because the bones sit at the body's centre and say nothing
        // about how big the creature reads. The AABB's floor is the LOWEST TOE, so her node origin is her contact
        // plane — which is the fact the whole ride height hangs off.
        var mi = FindMesh(root);
        if (mi != null && mi.Mesh != null)
        {
            // NORMALISE BY THE LARGEST AXIS, NOT BY HEIGHT. This mesh is a splayed spider: its AABB is 1.70 tall
            // but 4.51 ACROSS THE LEGSPAN. Sizing it by height therefore produced a creature 1.21u wide for a
            // requested 0.455u — 41% of the whole stone's width — on a rock whose radius at the crown is 0.22u.
            // She could not physically seat up there, so the seat search walked her a third of the way down the
            // side and the "walk down to the mark" collapsed into a 0.55u sideways shuffle SHORTER THAN HER OWN
            // LEGSPAN. Every gait, IK and contact fix was downstream of that: the errand the user asked for was
            // geometrically impossible at this size. `height` is now the creature's overall FOOTPRINT.
            var mab = mi.Mesh.GetAabb().Size;
            float big = Mathf.Max(mab.X, Mathf.Max(mab.Y, mab.Z));
            if (big > 0.0001f) { _mScale = height / big; root.Scale = Vector3.One * _mScale; }
        }
        _tipDrop = TipDropModel * _mScale;

        _bodyBone = _sk.FindBone("Bone_001");
        if (_bodyBone < 0) { GD.PushWarning("[weaver] no Bone_001"); return false; }
        _bodyRestG = _sk.GetBoneGlobalRest(_bodyBone);
        _bodyRestG.Basis = _bodyRestG.Basis.Orthonormalized();
        int bp = _sk.GetBoneParent(_bodyBone);
        _bodyParentRest = bp >= 0 ? _sk.GetBoneGlobalRest(bp).Basis.Orthonormalized() : Basis.Identity;

        _hipsOnBody = true;
        float sumTrig = 0f;
        for (int i = 0; i < Legs; i++)
        {
            int n = i < 5 ? HipNegX[i] : HipPosX[i - 5];
            _hip[i] = _sk.FindBone($"Bone_{n:D3}");
            _knee[i] = _sk.FindBone($"Bone_{n - 1:D3}");
            _foot[i] = _sk.FindBone($"Bone_{n - 2:D3}");
            if (_hip[i] < 0 || _knee[i] < 0 || _foot[i] < 0) { Warn($"[weaver] leg chain Bone_{n:D3} incomplete"); return false; }
            if (_sk.GetBoneParent(_hip[i]) != _bodyBone) _hipsOnBody = false;

            var hg = _sk.GetBoneGlobalRest(_hip[i]); hg.Basis = hg.Basis.Orthonormalized();
            var kg = _sk.GetBoneGlobalRest(_knee[i]); kg.Basis = kg.Basis.Orthonormalized();
            var fg = _sk.GetBoneGlobalRest(_foot[i]); fg.Basis = fg.Basis.Orthonormalized();

            _hipInBody[i] = _bodyRestG.AffineInverse() * hg;
            _kneeInHip[i] = hg.Basis.Inverse() * kg.Basis;
            _footInKnee[i] = kg.Basis.Inverse() * fg.Basis;
            _l1[i] = Mathf.Max((kg.Origin - hg.Origin).Length(), 0.0001f);
            _l2[i] = Mathf.Max((fg.Origin - kg.Origin).Length(), 0.0001f);
            // The exporter ran a single axis down every bone (measured: local +Y on all thirty leg bones). Taking it
            // off the rest POSITIONS rather than assuming an axis means nothing here has to know that.
            _restHK[i] = (hg.Basis.Inverse() * (kg.Origin - hg.Origin)).Normalized();
            _restKF[i] = (kg.Basis.Inverse() * (fg.Origin - kg.Origin)).Normalized();
            // The foot bone is a LEAF, so it has no child to point at — but the chain's own direction through it,
            // read in ITS rest basis, IS its along-bone axis. Measured off the foot bone rather than borrowed from
            // the knee, which is what the old code did and which only worked by coincidence of this exporter.
            _restFT[i] = (fg.Basis.Inverse() * (fg.Origin - kg.Origin)).Normalized();
            _footRestG[i] = fg;

            // HOME = this leg's own rest foot position, with the tarsus hanging straight down off it. Solving the IK
            // at home therefore reproduces the rest pose EXACTLY — which is the whole answer to "what ride height?".
            // The rig's rest stance is a flat splay: the toes are 0.44 model units below the hips at a horizontal run
            // of 1.41, i.e. 75% of full two-bone reach. That is the stance the model was built in, and copying it is
            // the only ride height that is measured rather than picked.
            // STANCE PULLED IN toward the body. The rig's rest splay is a FLAT-GROUND pose: on flat ground a
            // straight leg between hip and toe lies along the surface and nothing is buried. On a CONVEX rock the
            // same straight leg is a chord, and the middle of it cuts INSIDE the stone — which is the legs-sunk-in
            // -the-rock read, and it gets worse the bigger she is because the chord spans more curvature. Drawing
            // the foot home closer to the body bends the knee, and a raised knee is what lifts the limb off the
            // chord and lets it follow the surface. It also brings extension back toward the 0.745 the rig
            // actually rests at, instead of the 0.85-0.92 straight-spoke stance reviewers kept rejecting.
            const float StanceIn = 0.82f;
            var homeFlat = fg.Origin * _mScale - Vector3.Up * _tipDrop;
            _home[i] = new Vector3(homeFlat.X * StanceIn, homeFlat.Y, homeFlat.Z * StanceIn);
            _hipL[i] = hg.Origin * _mScale;
            // …and how far this leg RESTS its hip above its own foot bone. Measured per leg, and it is the whole of
            // the ride height: solving for the height that reproduces it on any face is what makes the stance
            // curvature-invariant instead of letting a convex crown stretch the uphill legs straight.
            _restDrop[i] = (hg.Origin.Y - fg.Origin.Y) * _mScale;

            // THE STRIDE IS WHAT IS LEFT BETWEEN THE RIG'S REST STANCE AND THE ONE BOUND. This leg rests at 78% of
            // _reach, so the room a foot has to drift before it is past Stretch is the whole of its stride — sizing
            // it against 1.00 of reach (which is what this did) let every foot drift to a dead-straight leg BEFORE
            // any step was triggered, and Plant's gather then had to drag it back. That is the steady-state gather,
            // independent of the surface, and it is why the counter never went to zero.
            // The 0.9 is margin: the foot lands half a trigger AHEAD of home and steps at a full trigger behind it,
            // so the worst drift is one whole _trig and it must land INSIDE the bound, not on it.
            _reach[i] = 0.95f * (_l1[i] + _l2[i]) * _mScale;
            float rest = (fg.Origin - hg.Origin).Length() * _mScale;
            _trig[i] = Mathf.Max(0.02f, 0.9f * (Stretch * _reach[i] - rest));
            sumTrig += _trig[i];

            _span = Mathf.Max(_span, new Vector2(_home[i].X, _home[i].Z).Length());
            _tipY += _home[i].Y / Legs;
            _hipY += _hipL[i].Y / Legs;    // where her BODY begins — the plane the stone must stay under
        }
        // Everything below FOLLOWS from the measured step length and the two guesses at the top.
        //   arc      one half of the tarsus, capped at a stride's worth. The half is a look call; a whole tarsus
        //            reads as a high-stepping insect rather than a spider.
        //   vMax     a leg must step once per 2*trig of travel; ten legs may spend Duty of their cycle airborne.
        //            The stride is now the room between the rig's rest stance and Stretch, so this comes out at
        //            about half what it was — which is the honest pace for a stance that never straightens a leg.
        //            WalkTo scales it against the ceremony's budget and reports what it could actually achieve.
        //   turnRate the same ceiling, expressed at her widest foot: the outermost toe may not outrun a swing.
        //   arriveR  set below from the PEDIPALPS: she has arrived when her mouth is over the mark, not when her
        //            navel is — crawling the last stretch only parks her body on top of the thing she is biting.
        _trigMean = sumTrig / Legs;
        // …but never more than a stride's worth of lift. Half a tarsus is the right clearance for a long step and
        // absurd for a short one: with the stride now sized off Stretch it is 0.045u, and a 0.053u lift over it is a
        // leg pogoing straight up and down in place rather than swinging.
        _arc = Mathf.Min(0.5f * TipDropModel * _mScale, 0.6f * _trigMean);
        // CADENCE SCALES WITH SIZE — Froude, and it runs BOTH ways. A fixed step duration meant that shrinking
        // her to fit the crown also made her 3x slower, while the rock stayed the same size: the crown-to-mark
        // errand came out at eta 8.2s against a ~2s ceremony, so she never arrived and the bite played into air.
        // Real animals hold Froude roughly constant, so step frequency goes as 1/sqrt(leg length) — small things
        // step FAST. Referenced to a 1u leg, with a floor so the swing can never drop below ~2 frames at 60fps
        // and start teleporting (reviewers caught exactly that at 0.045s).
        MeasureToes(mi);
        _stepDurNat = Mathf.Max(0.033f, StepDurBase * Mathf.Sqrt(Mathf.Clamp(_reach[0] / 1.0f, 0.02f, 4f)));
        // x1.9. The derived figure is the speed her STRIDE alone can carry her at, which is a floor rather than a
        // target — a real spider covers ground far faster than its stance length implies by overlapping swings.
        // At the derived rate the 1.6u climb home did not fit inside the ceremony. Still derived, so it continues
        // to scale correctly when she is resized.
        _vNat = Duty * 2f * _trigMean / _stepDurNat * 1.9f;
        _turnNat = _vNat / Mathf.Max(_span, 0.05f);
        _vMax = _vNat; _turnRate = _turnNat; _stepDur = _stepDurNat;

        _palpL = _sk.FindBone("Bone_006"); _palpR = _sk.FindBone("Bone_009");
        // ABS: a rig whose mouth sits at -Z would hand back a NEGATIVE arrival radius and `togo < _arriveR` could
        // then never fire — she would crawl at the mark forever and the ceremony would only ever end on its timeout.
        // FLOORED AT A THIRD OF HER SPAN. The mouth offset alone is a very small target on a creature this size,
        // and the walk is a surface projection that nudges her every frame — so she orbited the seat without ever
        // landing inside the radius, `arrived` never went true, and the whole ceremony chain stalled behind it.
        // A third of her own legspan is still "standing on it" and is reachable.
        _arriveR = Mathf.Max(_palpL >= 0 ? Mathf.Abs(_sk.GetBoneGlobalRest(_palpL).Origin.Z) * _mScale : 0f,
                             _span * 0.34f);
        if (_palpL >= 0)
        {
            _palpLRest = _sk.GetBoneGlobalRest(_palpL).Basis.Orthonormalized();
            int pp = _sk.GetBoneParent(_palpL);
            _palpLParent = pp >= 0 ? _sk.GetBoneGlobalRest(pp).Basis.Orthonormalized() : Basis.Identity;
            _palpLOnBody = pp == _bodyBone;
        }
        if (_palpR >= 0)
        {
            _palpRRest = _sk.GetBoneGlobalRest(_palpR).Basis.Orthonormalized();
            int pp = _sk.GetBoneParent(_palpR);
            _palpRParent = pp >= 0 ? _sk.GetBoneGlobalRest(pp).Basis.Orthonormalized() : Basis.Identity;
            _palpROnBody = pp == _bodyBone;
        }

        _tgt = Position;
        GD.Print($"[weaver] rig bound: {Legs} legs, palps {_palpL}/{_palpR} (onBody {_palpLOnBody}/{_palpROnBody}), " +
                 $"height {height:0.00}u, span {_span:0.000}, hipY {_hipY:0.000}, tipY {_tipY:0.000}, " +
                 $"step {_trigMean:0.000}, reach {_reach[0]:0.000}, vnat {_vNat:0.00}u/s, turn {_turnNat:0.00}rad/s");
        return true;
    }

    private static Skeleton3D FindSkeleton(Node n)
    {
        if (n is Skeleton3D s) return s;
        foreach (var c in n.GetChildren()) { var r = FindSkeleton(c); if (r != null) return r; }
        return null;
    }
    private static MeshInstance3D FindMesh(Node n)
    {
        if (n is MeshInstance3D m && m.Mesh != null) return m;
        foreach (var c in n.GetChildren()) { var r = FindMesh(c); if (r != null) return r; }
        return null;
    }

    // Stand her up on the surface once and plant every foot. Until this runs her Basis is whatever the scene tree
    // gave her, and planting feet off a wrong Basis would have her spend the first second dragging them into place.
    private void Settle()
    {
        if (_sk == null || !_onSurf) return;
        var n = SurfNormal(Position);
        // She RESTS ACROSS THE SLOPE, so that being sent to a mark below her is a visible turn-then-crawl rather than
        // a creature that was already pointing the right way. (Facing straight uphill would be a 180 and cost the
        // ceremony two seconds it does not have.)
        // FACE THE PLAYER. +Z is the stone's front — the face it turns toward whoever it rose for — so she sits at
        // the peak looking straight down it. Resting across the slope (which this used to do) meant the player's
        // first sight of her was side-on, and she spent the opening beat presenting a flank instead of a face.
        // Flattened into the tangent plane below, so on a sloped crown she looks along the surface, not through it.
        var f = Vector3.Back - n * Vector3.Back.Dot(n);
        if (f.LengthSquared() < 1e-6f) f = n.Cross(Vector3.Up);
        if (f.LengthSquared() < 1e-6f) f = n.Cross(Vector3.Right);
        _heading = f.Normalized();
        // ITERATE. The feet decide the body's height and the body decides where the feet go, so one pass leaves the
        // two disagreeing — measured, by a third of a leg — and the walker then spends its first half-second visibly
        // scrambling to reconcile them while the player watches.
        for (int pass = 0; pass < 8; pass++)
        {
            n = SurfNormal(Position);
            var t = _heading - n * _heading.Dot(n);
            if (t.LengthSquared() > 1e-6f) _heading = t.Normalized();
            Basis = Basis.LookingAt(-_heading, n).Orthonormalized();
            // The seat SEARCH tests dozens of candidate patches through the same two counters the walk uses, so they
            // are meaningless until she is actually standing on one. Zeroed each pass, so what SelfTest prints is
            // the count for the stance she FINISHED in and a non-zero number there means exactly one thing: the
            // surface query handed the walker a foot target the rig cannot reach.
            _gathered = 0; _bellyFired = 0;
            for (int i = 0; i < Legs; i++) { _fp[i] = Plant(i, n, Vector3.Zero); _stepping[i] = false; _stepT[i] = 0f; }
            HeightFromFeet(n);
        }
        _seat = Position; _settled = true;
        _gatherFrames = 0;
        SelfTest();
    }

    // Back to the spot Seat() proved she can actually stand on — NOT to the bare apex, which is where a naive
    // "walk to the crown" sends her and which fails the belly test by a third of a leg.
    // Back to the exact seat Seat() proved at spawn — the same spot, the same facing — so the presentation always
    // happens where the player first saw her rather than wherever she happened to stop.
    public void GoHome(float budget = 0f, System.Action onArrive = null)
    { if (_settled) WalkTo(_seat, budget, onArrive); else onArrive?.Invoke(); }

    // THE CHECK THAT WOULD HAVE CAUGHT ALL FOUR REJECTIONS. Raycast every planted toe back against the surface and
    // measure how far off it is, and measure how much of each leg the stance is actually using. Straight legs in
    // every frame are the fingerprint of a foot target beyond reach, so both numbers are printed at the seat and
    // both are readable at runtime through Diag() — a run can now FAIL on floating feet instead of printing
    // "passed" while she hangs beside the rock.
    private void SelfTest()
    {
        if (!_radial) return;
        GD.Print($"[weaver] seated at {Position} (seat pass {_seatPass}: 0 = reach+belly, 1 = reach only, 2 = fell " +
                 $"through to the equator) — {Diag()}");
        float sr = FootResidual();
        if (Mathf.Abs(sr) > ContactTol) Warn($"[weaver] SEATED WITH {(sr < 0f ? "BURIED" : "FLOATING")} FEET: {Diag()}");
        // Strictly ABOVE the one bound Standable accepts and Plant clamps to, so this can no longer contradict the
        // seat that was just returned. It fired on the very next line after Seat() passed a 0.96 stance, twice.
        if (MaxExtension() > Stretch) Warn($"[weaver] SEATED AT FULL STRETCH: {Diag()}");
        // …and the other end. A stance this folded is the "legs tucked under her belly" failure, which the reach
        // test alone cannot see because a folded leg is trivially in reach.
        if (MaxExtension() < 0.45f) Warn($"[weaver] SEATED WITH HER LEGS FOLDED UNDER HER: {Diag()}");
        if (_gathered > 0 || _bellyFired > 0) Warn($"[weaver] SEATED ON A STANCE THE SURFACE QUERY HAD TO CLAMP: {Diag()}");
    }

    // DIAGNOSTICS ARE FOR THE HARNESS, NOT FOR PLAY. Every warning below reports a MARGINAL condition — a stance the
    // surface query had to clamp, a leg gathered because its target sat past the rig's reach — and in normal play
    // those resolve well inside tolerance and change nothing the player can see (measured live: a 0.0002u residual
    // against a 0.02 tolerance still fired the seated warning). Shipping them as GD.PushWarning trains the log to be
    // ignored, which is worse than silence: the one run where the residual IS out of bounds has to stand out.
    // The AI scenarios switch this on, so the regression cover is unchanged.
    public static bool Diagnostics = false;
    private static void Warn(string msg) { if (Diagnostics) GD.PushWarning(msg); }

    // Worst distance from any planted toe to the real rock. This is "walking on air", as a number.
    // Signed: >0 the claws hover, <0 they are buried. Magnitude is what the tolerance is compared against.
    public float FootResidual()
    {
        if (!_radial || !_settled) return 0f;
        float worst = 0f;
        for (int i = 0; i < Legs; i++)
        {
            if (_stepping[i]) continue;
            // MEASURE THE POSED CLAW, NOT THE PLAN. This read _fp[i] — the hold that Plant()/Drop() had just
            // placed ON the shell — and compared it against that same shell. It could not fail, and it duly
            // reported 0.0001u against a 0.02 tolerance through four builds the user rejected for floating feet.
            // _toeNow is where the tarsus actually finished after the IK and the pinned roll, so this now answers
            // the only question that matters: is the thing on screen touching the rock?
            var d = _toeNow[i] - _sc; float r = d.Length();
            if (r < 1e-5f) continue;
            // SIGNED. This was Abs(), so a claw 30mm INSIDE the rock scored exactly the same as one 30mm above it
            // and the harness reported burial as "walking on air" — which sent the last round of tuning in the
            // wrong direction entirely. Positive = proud of the surface, negative = sunk into it; the caller
            // reports which, because they need opposite fixes.
            float e = r - RadiusOf(d / r);
            if (Mathf.Abs(e) > Mathf.Abs(worst)) worst = e;
        }
        return worst;
    }

    // Worst |target - hip| / reach. A natural stance sits at 0.6..0.8; anything at 1.0 is a leg the solver has
    // clamped to a straight spoke, which is what every rejected capture shows.
    public float MaxExtension()
    {
        if (!_settled) return 0f;
        var n = _onSurf ? SurfNormal(Position) : Vector3.Up;
        float worst = 0f;
        for (int i = 0; i < Legs; i++)
        {
            var hipW = Position + Basis * _hipL[i];
            worst = Mathf.Max(worst, (_fp[i] + n * _tipDrop - hipW).Length() / Mathf.Max(_reach[i], 1e-4f));
        }
        return worst;
    }

    public Vector3 SurfaceUp => _onSurf && _settled ? SurfNormal(Position) : Vector3.Up;

    // Exposed so the scenario can FAIL on them rather than read them out of a warning string. Either counter being
    // non-zero once she is settled means the surface query fed the walker a foot target the rig cannot reach, and
    // every frame it fires is a frame the player is looking at a clamped pose.
    public int GatherFrames => _gatherFrames;
    public int BellyFrames => _bellyFired;

    public string Diag() =>
        $"foot residual {FootResidual():0.0000}u (tol {ContactTol:0.00}) · extension {MaxExtension():0.00} of reach · " +
        $"gathers {_gathered} this frame ({_gatherFrames} bad frames) · belly-guard {_bellyFired} · " +
        $"v {_vMax:0.00}u/s · step {_stepDur:0.000}s · eta {Eta:0.00}s · moving {_moving}";

    public void Tick(float dt)
    {
        if (_sk == null) return;
        if (_onSurf && !_settled) Settle();
        _t += dt;
        dt = Mathf.Min(dt, 0.05f);   // a hitch must not teleport the body past its own feet

        // BODY UP = the rock's normal under her own origin. NOT the average of the planted feet's normals, which is
        // what the references do and what was tried here first: the feet are placed FROM this frame, so averaging
        // them back into it closes the loop and it limit-cycles — measured, the body oscillated 0.1u every frame and
        // half the legs re-stepped every frame chasing it. Height still comes from the feet (below); only the tilt is
        // read off the surface. That is a LINK, not a guarantee — see HeightFromFeet.
        Vector3 n = _onSurf ? SurfNormal(Position) : Vector3.Up;
        Errand(dt, n);
        if (_onSurf) n = SurfNormal(Position);

        if (_onSurf)
        {
            // Nose = the direction of travel flattened into the tangent plane, up = the rock's normal under her.
            // THE HEADING IS NEVER DERIVED FROM HER CURRENT BASIS. It was: the fallback read Basis.Z, fed it into the
            // target basis, slerped toward it and read the new Basis next frame — a closed loop that spun her on the
            // spot forever, which is exactly what she does when parked at a mark and no longer moving.
            var f = _heading - n * _heading.Dot(n);
            if (f.LengthSquared() < 1e-6f)
            {
                f = Vector3.Up.Cross(n);
                if (f.LengthSquared() < 1e-6f) f = Vector3.Right.Cross(n);
            }
            _heading = f.Normalized();
            // Basis.LookingAt aims -Z at its target and THIS RIG'S NOSE IS +Z (pedipalps at z +1.03, abdomen at
            // z -1.24), so it is handed -f. Without the negation she crawls the rock abdomen-first.
            // Rate 16 (a 60ms constant), not the old 8. The Basis is not just what she looks like — it is the frame
            // the foot homes are computed in, so a lagging body drags every home backwards and the feet spend the
            // whole turn catching up. Fast enough to track the rate-limited heading, slow enough to still smooth the
            // normal as she crosses a bump.
            Basis = Basis.Slerp(Basis.LookingAt(-_heading, n), 1f - Mathf.Exp(-16f * dt)).Orthonormalized();
        }
        else
        {
            _yawTo = Mathf.Atan2(_heading.X, _heading.Z);   // +Z forward: this branch was always right
            _yaw = Mathf.LerpAngle(_yaw, _yawTo, 1f - Mathf.Exp(-7f * dt));
            Rotation = new Vector3(0f, _yaw, 0f);
        }

        if (_onSurf)
        {
            _gathered = 0;
            Feet(dt, n);
            HeightFromFeet(n);
            // A GATHER IS A SURFACE BUG, NOT A GAIT ONE — at ANY count, not just above one. The gather exists to cope
            // with a leg reaching over a lip; every time it fires it is quietly converting an unreachable target
            // into a barely-reachable straighter one, which is the spokes pose that got this rejected, so it is
            // counted from the first occurrence rather than tuned until it stops complaining. Latched so it says so
            // ONCE instead of a warning a frame.
            if (_gathered > 0 && _settled)
            {
                _gatherFrames++;
                if (!_gatherWarned) { _gatherWarned = true; Warn($"[weaver] {_gathered} leg(s) gathered in one frame — the foot targets are past the rig's reach: {Diag()}"); }
            }
        }

        _speedSm = Mathf.Lerp(_speedSm, Mathf.Clamp(Speed, 0f, 1f), 1f - Mathf.Exp(-6f * dt));
        Pose(dt, n);
    }

    // ================= THE ERRAND =================

    private void Errand(float dt, Vector3 n)
    {
        _bodyVel = Vector3.Zero; _spin = Vector3.Zero;
        if (!_moving) { Speed = Mathf.Lerp(Speed, 0f, 1f - Mathf.Exp(-4f * dt)); return; }

        var to = _tgt - Position;
        if (_onSurf) to -= n * to.Dot(n);          // only the part of the bearing that lies ALONG the rock counts
        // ARRIVAL IS MEASURED ALONG THE ROCK TOO. It used to be the raw 3D distance, taken BEFORE that projection —
        // but her target sits on the shell while her own origin rides a ride height below it, so the 3D distance had
        // a floor of about one ride height and sat just under the arrival radius forever. The harness's second error
        // was exactly that: `DebugWeaverArrived` never went true in 180 frames with her standing on the mark.
        float d = to.Length();
        // EITHER MEASURE COUNTS. Tangential distance is the right one out on the flanks — it was 3D once, and the
        // ride height put a floor under that which she could never get below. But near the APEX the tangent plane
        // swings through a large angle over a short crawl, and the tangential measure stops converging at all:
        // measured, she walked the whole way home and `arrived` never went true in four seconds. Taking whichever
        // measure is satisfied first is correct in both regions.
        float d3 = (_tgt - Position).Length();
        if (d < _arriveR || d3 < _arriveR * 1.6f || d < 1e-5f)
        {
            _moving = false; Speed = 0f;
            var cb = _onArrive; _onArrive = null; cb?.Invoke();   // cleared FIRST: a callback that re-issues a walk must not be wiped by its own completion
            return;
        }
        var want = to / d;

        // TURN FIRST, THEN CRAWL — the user's words, and it falls out of the walker for free: the foot homes swing
        // round with the body, the drift trigger fires, and she pivots by STEPPING rather than by spinning her whole
        // transform on the spot.
        float cos = Mathf.Clamp(_heading.Dot(want), -1f, 1f);
        float ang = Mathf.Acos(cos);
        float step = Mathf.Min(ang, _turnRate * dt);
        if (step > 1e-5f)
        {
            var axis = _heading.Cross(want);
            if (axis.LengthSquared() < 1e-8f) axis = n;      // exactly reversed: pick a stable axis, never her Basis
            axis = axis.Normalized();
            _heading = _heading.Rotated(axis, step).Normalized();
            if (dt > 1e-5f) _spin = axis * (step / dt);      // the feet's feed-forward while she pivots on the spot
        }
        // The turn OVERLAPS the crawl instead of blocking it. A hard gate at 0.30rad meant a 90-degree turn cost a
        // dead 0.78s with Speed pinned at 0 — most of the ceremony's whole budget spent standing still, and the
        // reason the timeout was the normal path rather than the safety net. She still visibly turns before she
        // travels: at 90 degrees off bearing this is zero, and it only opens up as she comes round.
        // SHE ALWAYS CREEPS, even while turning. A hard gate here deadlocks on a cone: the bearing to a target
        // above her is mostly RADIAL, so its tangential projection swings as she turns — near the apex it swings
        // faster than her turn rate can chase, `ang` never falls under the gate, and she turns a little and travels
        // ZERO every single frame. Measured: six samples over 2.5s with y pinned at 3.03 and togo frozen at 1.63,
        // while `_moving` stayed true. She was walking on the spot and could never get home.
        // A floor on the gate means a leg still goes down every step, so the bearing is re-evaluated from somewhere
        // NEW and the chase terminates. Real spiders crab forward through a turn too; they do not pivot in place.
        // 0.85 floor, not 0.30. The gate exists to stop her sliding before she has turned — but she TRANSLATES
        // ALONG THE BEARING now, not along her facing, so her heading has nothing to do with whether progress is
        // honest. At a 0.30 floor she crawled the 1.6u climb at 30% speed and needed 5.3s against a 4s watchdog,
        // which is why she kept getting presented halfway up the rock.
        float gate = Mathf.Max(Mathf.Clamp(1f - ang / TurnGate, 0f, 1f), 0.85f);

        // Ease over the last stride so she settles onto the mark instead of stopping dead on it.
        // No slow-down until she is genuinely closing on the mark. The old term started easing a whole legspan
        // out, which on a 1.6u climb meant most of the trip was spent at the 0.3 floor — she ran out of window
        // before she ran out of rock.
        float v = gate * _vMax * Mathf.Clamp((d - _arriveR) / Mathf.Max(_span * 0.35f, 0.03f), 0.55f, 1f);
        // TRANSLATE ALONG THE BEARING, FACE ALONG THE HEADING. Moving along `_heading` meant that during a turn she
        // crept in whatever direction she was still pointing — measured, she walked AWAY from the seat and `togo`
        // grew from 0.58 to 1.75 while supposedly heading home. Facing and travel are separate concerns: a spider
        // crabs. `want` is the bearing to the target, already flattened onto the rock, so this always closes the gap
        // and the turn just decides which way she is looking while she does it.
        Position += want * Mathf.Min(v * dt, d);
        // NO DROP HERE. Errand translates TANGENTIALLY and nothing else; HeightFromFeet is the single authority on
        // Position.Y. Two rules used to write it every frame and fight — Drop put her origin exactly on the rock,
        // the feet rule then put it below the crest where the belly guard shoved it back out, and the log showed
        // that guard firing on all 560 frames. That is a per-frame vertical oscillation of a fifth of her body
        // height, and it is what still read as popping and floating.
        _bodyVel = _heading * v;
        Speed = v / _vMax;
    }

    // ================= THE FEET =================

    private void Feet(float dt, Vector3 n)
    {
        int air = 0;
        for (int i = 0; i < Legs; i++) if (_stepping[i]) air++;

        // Advance the legs already in the air. The lift is along the BODY's up, not world up — on the flank of a rock
        // those are nowhere near each other, and a foot lifted "up" there just scrapes sideways along the stone.
        for (int i = 0; i < Legs; i++)
        {
            if (!_stepping[i]) continue;
            _stepT[i] += dt;
            float u = Mathf.Clamp(_stepT[i] / _stepDur, 0f, 1f);
            float e = u * u * (3f - 2f * u);
            _fp[i] = _stepFrom[i].Lerp(_stepTo[i], e) + n * (Mathf.Sin(u * Mathf.Pi) * _arc);
            if (u >= 1f) { _stepping[i] = false; air--; _fp[i] = _stepTo[i]; }
        }

        // Pick up the feet that have been dragged too far from home. The gate is the biological rule — a leg only
        // moves when neither of its neighbours down the body nor its opposite number is already in the air — which
        // keeps a spanning support polygon under her on broken ground without hard-coding a schedule.
        // FRONT PAIR FIRST. The gait is otherwise index-ordered, which hands the wave out rear-first and is a large
        // part of why she reads as a tick being slid rather than a spider walking — the front pair should LEAD the
        // travel and take the first step of each cycle. Legs 0 and 5 are the two frontmost hips (measured hip Z
        // +0.715), so the order is front-pair, then down each side.
        for (int q = 0; q < Legs; q++)
        {
            int i = FrontFirst[q];
            var home = Plant(i, n, Vector3.Zero);
            // How fast that home is running away from the foot — her INTENDED motion (translation plus the pivot's
            // rigid-body term at this leg's radius), which covers walking, turning on the spot and both at once.
            // It used to be differenced off `home` between frames, but the two samples were taken either side of
            // HeightFromFeet's rewrite of Position, so the body's own height correction was fed straight back into
            // every landing target. Same closed loop as the spin bug, on the height axis.
            var vel = _bodyVel + _spin.Cross(home - Position);

            if (_stepping[i] || air >= MaxSwing) continue;
            // TWO triggers, and the second one is the real constraint. _trig is a sphere around the HOME, but what
            // actually breaks a leg is its distance from its own HIP: at home the leg already sits at 79% of reach,
            // so a foot that drifts one _trig straight outward arrives exactly AT the limit and Solve2's clamp takes
            // over — the toe lets go of the rock before any step is ever triggered. That is a foot detaching in the
            // steady state, independent of everything else in this file. _trig now only sets the STRIDE.
            var hipW = Position + Basis * _hipL[i];
            float now = (_fp[i] + n * _tipDrop - hipW).Length();
            // …and only if stepping would actually HELP. Standing on a lip where even the home is over-stretched, a
            // bare "am I stretched?" test re-fires every frame onto the same target and the leg twitches forever.
            bool stretched = now > Stretch * _reach[i] && now - (home + n * _tipDrop - hipW).Length() > 0.01f;
            if (!stretched && (_fp[i] - home).LengthSquared() <= _trig[i] * _trig[i]) continue;
            if (NeighbourInAir(i)) continue;
            // LAND WHERE HOME WILL BE, not where it is: the swing takes StepDur, during which the body has moved on.
            // `vel * _stepDur` is exactly that and nothing more — it lands the foot ON the future home.
            //
            // HALF A TRIGGER of overshoot on top, and half is the whole point: it is what makes the drift SYMMETRIC
            // about home (land at +trig/2, step again at -trig/2) instead of every foot trailing the body. It used
            // to be a FULL _trig, which is a second stride nothing justified: at trig 0.095 and vel 1.09u/s over a
            // 0.079s swing the landing sat 0.19u past home, twice the radius the trigger is meant to bound, so the
            // target was out of reach before the foot got there and Plant's gather had to drag it back — logged at
            // 2 to 4 gathers a frame across 560 frames, and each one of those is a leg pulled toward a spoke.
            var lead = _moving ? _heading * (0.5f * _trig[i]) : Vector3.Zero;
            _stepFrom[i] = _fp[i];
            _stepTo[i] = Plant(i, n, lead + vel * _stepDur);
            _stepT[i] = 0f; _stepping[i] = true; air++;
        }
    }

    // front pair, then front->back down each side
    private static readonly int[] FrontFirst = { 0, 5, 1, 6, 2, 7, 3, 8, 4, 9 };

    private bool NeighbourInAir(int i)
    {
        int side = i < 5 ? 0 : 1, k = i - side * 5;
        if (k > 0 && _stepping[side * 5 + k - 1]) return true;
        if (k < 4 && _stepping[side * 5 + k + 1]) return true;
        return _stepping[(i + 5) % Legs];
    }

    // RIDE HEIGHT COMES FROM THE FEET — and it is now the ONLY rule that writes Position along n, belly clearance
    // included (BodyHeightOn folds it in as a constraint rather than as a shove the next frame undoes). What that
    // guarantees is only that THE BODY TRACKS THE FEET; the feet track the SURFACE QUERY, so if the query is wrong
    // the whole animal floats by exactly that much, perfectly self-consistently, and nothing here can tell. That is
    // why Drop()/RadiusOf() are exact ray-triangle casts and why SelfTest/Diag measure the residual against the
    // rock's own triangles rather than against the thing that placed the feet.
    // NOT smoothed on purpose — a lagged height IS "walking on air".
    private void HeightFromFeet(Vector3 n) => Position = BodyHeightOn(Position, Basis, n, _fp, _stepping, true);

    // ================= THE SKELETON =================

    private void Pose(float dt, Vector3 n)
    {
        // BODY. A small weight-shift on periods unrelated to the gait; the IK below absorbs it, so it shifts her
        // weight over her feet rather than moving them. Amplitude is deliberately tiny — the legs carry the walk now.
        float amp = 0.5f + _speedSm * 0.5f;
        // THE SHIMMY. Fast yaw + roll, scaled by the rear envelope, so she visibly worries at the thread instead of
        // holding a static pose while the mark rattles on its own.
        float wig = Wiggle;
        var bodyDelta = new Basis(Vector3.Up, Mathf.DegToRad(Mathf.Sin(_t * 1.1f) * 1.4f * amp + Mathf.Sin(_t * 23f) * 7f * wig))
                      * new Basis(Vector3.Forward, Mathf.DegToRad(Mathf.Sin(_t * 1.7f) * 1.1f * amp + Mathf.Sin(_t * 19f) * 5f * wig))
                      * new Basis(Vector3.Right, Mathf.DegToRad(Mathf.Sin(_t * 2.6f) * 0.9f * amp));
        var bodyNow = new Transform3D(bodyDelta * _bodyRestG.Basis, _bodyRestG.Origin);
        SetLocal(_bodyBone, _bodyParentRest, bodyNow.Basis);

        if (!_onSurf) { Palps(dt, bodyNow.Basis); return; }

        var inv = Basis.Orthonormalized().Inverse();
        var parentB = _hipsOnBody ? bodyNow.Basis : _bodyRestG.Basis;
        // Her own up, in skeleton space. The tarsi are all aimed down this rather than down each toe's own local
        // normal: the toe is planted on the rock either way (Plant put it there), but per-toe normals on a crest
        // fan out by 40 degrees and shove each foot BONE that far off the body, which costs reach the leg has not
        // got — measured, it was the difference between a stance that works at y 3.85 and one that only works at 2.8.
        var nLocal = inv * n;
        var aim = -nLocal;

        for (int i = 0; i < Legs; i++)
        {
            // The hip rides the posed body: converting against the body's REST basis while the body is posed is the
            // stale-parent bug that leaks a body wobble into every leg.
            var hipCarried = bodyNow * _hipInBody[i];
            var H = hipCarried.Origin;

            // Target the FOOT BONE at the toe's hold lifted back up by the tarsus, in skeleton units. Aiming the foot
            // bone at the rock itself is what buried the toes half a leg deep.
            // THE HOLD IS WHERE THE CLAW GOES, so solve for the CLAW, not for the foot bone. The bone target is
            // hold - (foot orientation * measured toe), but that orientation falls out of the solve — so run the
            // solve twice and correct with the error between them. Two passes is plenty: the toe offset is rigid,
            // so the second pass lands within a fraction of a millimetre.
            var toeHold = (inv * (_fp[i] - Position)) / _mScale;

            // THE STRIKE. The front pair lift off their holds, swing forward and rise — everything else stays
            // planted and carries her, which is what makes it read as a rear rather than a stumble. Applied to the
            // TOE TARGET rather than to the bone rotations so the same IK that keeps her gripping also poses the
            // raised legs; hand-rotating them would fight the solver and pop.
            float rear = Rear;
            if (rear > 0.001f && (i == 0 || i == 5))
            {
                var upL = -aim;                                    // away from the rock, in skeleton space
                var fwdL = (inv * (Basis.Orthonormalized() * Vector3.Forward)).Normalized();
                toeHold += (upL * 1.45f + fwdL * 0.85f) * rear * _reach[i] / _mScale;
            }
            var T = toeHold + nLocal * _toeLocal[i].Length();     // first guess: magnitude only, direction unknown
            Vector3 K = Vector3.Zero, F = Vector3.Zero;
            Basis hipB = Basis.Identity, kneeB = Basis.Identity, footB = Basis.Identity;

            for (int pass = 0; pass < 2; pass++)
            {
                Solve2(H, T, _l1[i], _l2[i], nLocal, out K, out F);

                hipB = new Basis(FromTo((hipCarried.Basis * _restHK[i]).Normalized(), (K - H).Normalized())) * hipCarried.Basis;
                var kneeCarried = hipB * _kneeInHip[i];
                kneeB = new Basis(FromTo((kneeCarried * _restKF[i]).Normalized(), (F - K).Normalized())) * kneeCarried;
                var footCarried = kneeB * _footInKnee[i];

                // ROLL IS PINNED, not left to the minimal-arc rotation. FromTo gives whatever twist the chain
                // happens to leave, so the measured toe — which sits 31 degrees off the bone axis — swept a circle
                // as the leg swung while its "hold" stayed put. Aiming the bone and then rolling it so the toe
                // falls on the OUTWARD side of the leg makes the claw's position a function of the surface alone.
                footB = new Basis(FromTo((footCarried * _restFT[i]).Normalized(), aim)) * footCarried;
                var outw = (F - H) - nLocal * (F - H).Dot(nLocal);
                if (outw.LengthSquared() > 1e-8f)
                {
                    outw = outw.Normalized();
                    var toeDir = (footB * _toeLocal[i]) - aim * (footB * _toeLocal[i]).Dot(aim);
                    if (toeDir.LengthSquared() > 1e-8f)
                    {
                        toeDir = toeDir.Normalized();
                        float roll = Mathf.Atan2(aim.Cross(toeDir).Dot(outw), toeDir.Dot(outw));
                        footB = new Basis(aim, -roll) * footB;
                    }
                }

                if (pass == 0)
                {
                    var toeNow = F + footB * _toeLocal[i];
                    T += toeHold - toeNow;            // move the BONE target by however far the CLAW missed
                }
            }

            SetLocal(_hip[i], parentB, hipB);
            SetLocal(_knee[i], hipB, kneeB);
            SetLocal(_foot[i], kneeB, footB);
            _toeNow[i] = Position + (Basis.Orthonormalized() * (F + footB * _toeLocal[i])) * _mScale;   // REAL claw, for the assertions
        }
        Palps(dt, bodyNow.Basis);
    }

    // The palps hang off Bone_001, which Pose has just re-posed with the weight-shift — so converting them against
    // the parent's REST basis (which is what this did) subtracts that shift back out and the mouthparts
    // counter-rotate against the body on the one beat the player is watching closely. Same stale-parent bug the leg
    // loop above already names and fixes.
    // Find each foot's real claw: of the vertices this foot bone dominates, the one furthest from the bone's own
    // rest origin. Expressed in that bone's rest space, so it rides the bone through any pose. Falls back to the
    // old straight-down assumption only if the mesh carries no skin data.
    private void MeasureToes(MeshInstance3D mi)
    {
        for (int i = 0; i < Legs; i++) _toeLocal[i] = Vector3.Down * TipDropModel;
        if (mi == null || mi.Mesh == null || mi.Mesh.GetSurfaceCount() == 0) return;

        var arr = mi.Mesh.SurfaceGetArrays(0);
        var vV = arr[(int)Mesh.ArrayType.Vertex];
        var bV = arr[(int)Mesh.ArrayType.Bones];
        var wV = arr[(int)Mesh.ArrayType.Weights];
        if (vV.VariantType == Variant.Type.Nil || bV.VariantType == Variant.Type.Nil || wV.VariantType == Variant.Type.Nil) return;

        var verts = vV.As<Vector3[]>();
        var bones = bV.As<int[]>();
        var wts = wV.As<float[]>();
        if (bones.Length < verts.Length * 4 || wts.Length < verts.Length * 4) return;

        var best = new float[Legs];
        var bestP = new Vector3[Legs];
        for (int v = 0; v < verts.Length; v++)
        {
            // dominant joint for this vertex
            int dom = -1; float dw = 0f;
            for (int k = 0; k < 4; k++)
            {
                float w = wts[v * 4 + k];
                if (w > dw) { dw = w; dom = bones[v * 4 + k]; }
            }
            if (dom < 0) continue;
            for (int i = 0; i < Legs; i++)
            {
                if (_foot[i] != dom) continue;
                // SANITY WINDOW. The mesh's bone indices are the SKIN's joint indices and do not necessarily map
                // 1:1 onto Skeleton3D bone indices, so an unfiltered "farthest dominated vertex" happily returns
                // something from the abdomen — first run reported a 3.311-unit toe at 138 degrees off the bone
                // axis, which is a body vertex, not a claw. A real tarsus cannot be longer than the shin it hangs
                // off, so anything past that is not this foot and is discarded.
                float d = (verts[v] - _footRestG[i].Origin).Length();
                if (d > _l2[i] * 1.15f) break;
                if (d > best[i]) { best[i] = d; bestP[i] = verts[v]; }
                break;
            }
        }
        int found = 0;
        var mean = Vector3.Zero;
        for (int i = 0; i < Legs; i++)
        {
            if (best[i] <= 0.0001f) continue;
            _toeLocal[i] = _footRestG[i].AffineInverse() * bestP[i];
            mean += _toeLocal[i]; found++;
        }
        // The legs are a mirrored set of the same limb, so a foot the skin mapping did not resolve borrows the
        // average of the ones it did — far closer to the truth than the straight-down assumption it replaces.
        if (found > 0)
        {
            mean /= found;
            for (int i = 0; i < Legs; i++) if (best[i] <= 0.0001f) _toeLocal[i] = mean;
        }
        if (found > 0)
            GD.Print($"[weaver] toes measured off skin weights: {found}/{Legs}, |toe| {_toeLocal[0].Length():0.000} model " +
                     $"({Mathf.RadToDeg(_toeLocal[0].Normalized().AngleTo(_restFT[0].Normalized())):0.0} deg off the bone axis)");
    }

    private void Palps(float dt, Basis bodyB)
    {
        if (_biteT > 0f)
        {
            _biteT = Mathf.Max(0f, _biteT - dt);
            if (_biteT <= 0f) { var cb = _onBiteDone; _onBiteDone = null; cb?.Invoke(); }
        }
        float b = _biteDur > 0.001f && _biteT > 0f ? Mathf.Sin((1f - _biteT / _biteDur) * Mathf.Pi) : 0f;
        float a = Mathf.DegToRad(-34f * b);   // one closing stroke, out and back
        if (_palpL >= 0) SetLocal(_palpL, _palpLOnBody ? bodyB : _palpLParent, new Basis(_palpLRest.X, a) * _palpLRest);
        if (_palpR >= 0) SetLocal(_palpR, _palpROnBody ? bodyB : _palpRParent, new Basis(_palpRRest.X, a) * _palpRRest);
    }

    // ================= MATHS =================

    // Analytic two-bone IK (Juckett). `d` is clamped short of collinear because a straight chain is singular and pops.
    private static void Solve2(Vector3 h, Vector3 t, float a, float b, Vector3 pole, out Vector3 k, out Vector3 f)
    {
        var v = t - h;
        float len = v.Length();
        var nh = len > 1e-6f ? v / len : Vector3.Down;
        float d = Mathf.Clamp(len, Mathf.Abs(a - b) + 1e-4f, 0.98f * (a + b));
        float ct = Mathf.Clamp((d * d + a * a - b * b) / (2f * a * d), -1f, 1f);
        float th = Mathf.Acos(ct);
        var u = pole - nh * pole.Dot(nh);
        if (u.LengthSquared() < 1e-8f) u = nh.Cross(Vector3.Right);
        if (u.LengthSquared() < 1e-8f) u = nh.Cross(Vector3.Up);
        u = u.Normalized();
        k = h + a * (ct * nh + Mathf.Sin(th) * u);
        f = h + nh * d;
    }

    // Shortest-arc rotation between two unit vectors. Godot has no built-in and the IK needs it three times per leg
    // per frame; it also works off the bone's ACTUAL rest direction, so nothing here has to know which axis the
    // exporter ran down a given bone.
    private static Quaternion FromTo(Vector3 a, Vector3 b)
    {
        float d = a.Dot(b);
        if (d > 0.99999f) return Quaternion.Identity;
        if (d < -0.99999f)
        {
            var ortho = Mathf.Abs(a.X) < 0.9f ? Vector3.Right : Vector3.Up;
            return new Quaternion(a.Cross(ortho).Normalized(), Mathf.Pi);
        }
        var c = a.Cross(b);
        return new Quaternion(c.X, c.Y, c.Z, 1f + d).Normalized();
    }

    // Godot's bone POSE is parent-relative and REPLACES the rest, but everything above is reasoned about in skeleton
    // space. This converts one to the other — and it must be handed the parent's LIVE basis, not its rest, or every
    // child silently inherits a pose its parent no longer has.
    private void SetLocal(int bone, Basis parentB, Basis wantGlobal)
    {
        if (bone < 0) return;
        _sk.SetBonePoseRotation(bone, (parentB.Inverse() * wantGlobal).Orthonormalized().GetRotationQuaternion());
    }
}
