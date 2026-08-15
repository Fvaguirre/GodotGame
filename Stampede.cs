using Godot;
using System.Collections.Generic;

// Stampede.cs — the Wild Swarm ultimate. A CONTINUOUS stream of little tree-ent critters pours forward for a few
// seconds, trampling everything in their lane, chanting silly battle-cries and kicking up dust, then peters out.
// The critters can't be damaged, detonated, or targeted — a pure forward sweep. Damage is owner-only (routes to the
// host like any other hit); allies get a visual-only copy + the chant.
//
// (PERF REWORK) The old version spawned a fresh multi-mesh ent Node3D ~19×/sec, each living the whole ~12s window →
// 200+ full-bodied ents on screen at once, a per-critter SurfaceHeight every frame, and an O(enemies×critters) trample
// scan. That tanked the framerate. Now ALL critters are ONE GPU-instanced MultiMesh (a single draw call), capped at a
// fixed instance count and recycled; ground height is sampled on a cheap per-critter stagger; and the trample is an
// analytic lane-band test (O(enemies), not O(enemies×critters)).
public partial class Stampede : Node3D
{
    private Player _caster;
    private Vector3 _origin, _fwd, _right;
    private float _width, _dmg, _dur, _travel, _speed = 16f;
    private bool _visualOnly;
    private float _elapsed = 0f, _spawnAcc = 0f, _chantAcc = 0.8f, _chantEvery = 2.5f, _dustT = 0f;

    private const int Cap = 80;                 // hard ceiling on live critters (one MultiMesh, one draw call)
    private MultiMeshInstance3D _mmi;
    private MultiMesh _mm;
    private static Mesh _critMesh;

    private struct Crit { public bool Active; public float Lane, Dist, Speed, Phase, GY, GYT, Scale, Yaw; }
    private readonly Crit[] _crits = new Crit[Cap];
    private readonly Stack<int> _free = new();
    private int _liveCount = 0;
    private float _minDist = 1e9f, _maxDist = -1e9f;   // the occupied lane band (for the analytic trample)

    private readonly Dictionary<ulong, float> _hitCd = new();

    // --- dev/ai hooks (the wild_swarm scenario asserts on these) ---
    public int DebugSurfaces => _mm?.Mesh is ArrayMesh am ? am.GetSurfaceCount() : 0;
    // VERTEX COUNT is what actually separates a real body from the bare-capsule regression this used to guard against.
    // Surface count no longer can: the old hand-built body baked one surface PER MATERIAL (bark/leaf/eye/…), so >1
    // meant "a real ent" — but the authored GLB is a single textured mesh, so it legitimately bakes to one surface.
    // A CapsuleMesh is ~100 verts; the authored ent is thousands.
    public int DebugCritVerts
    {
        get
        {
            if (_mm?.Mesh is not ArrayMesh am) return 0;
            int n = 0;
            for (int s = 0; s < am.GetSurfaceCount(); s++) n += am.SurfaceGetArrays(s)[(int)Mesh.ArrayType.Vertex].AsVector3Array().Length;
            return n;
        }
    }
    public int DebugLive => _liveCount;
    public float DebugLead => _maxDist;      // how far the front of the herd has run down the lane

    private static readonly string[] Lines = {
        "WEEEE!", "I get the eyeballs!", "CHAAARGE!", "for the grove!", "outta my way!",
        "yeehaw!", "snack time!", "last one's a toad!", "bonk!", "wheeee!", "I'm helping!", "LEEEROY!",
        "trample trample!", "Motherrr watches!", "squish 'em!", "no brakes!", "rooty tooty!"
    };

    public void Init(Player caster, Vector3 origin, Vector3 fwd, float width, float dmg, float durationSec, bool visualOnly)
    {
        _caster = caster; _origin = origin; _fwd = fwd.Normalized(); _width = width; _dmg = dmg; _dur = durationSec; _visualOnly = visualOnly;
        _right = new Vector3(_fwd.Z, 0, -_fwd.X);
        _travel = _dur * _speed + 6f;
        BuildMultiMesh();
        for (int i = Cap - 1; i >= 0; i--) { _free.Push(i); HideInstance(i); }
        Game.I.Sfx?.Rustle();
    }

    // The critters are her ACTUAL tree-ents, not brown pills: build one low-poly `Thornling.BuildEntBody`, freeze it in a
    // mid-stride run pose, and BAKE the whole node tree down to a single multi-surface mesh (one surface per material) so
    // the swarm still draws as a handful of instanced calls. Built once and cached for the process.
    // (An earlier perf pass replaced the body with a bare CapsuleMesh — that's what made the stampede render as pills.)
    private static Mesh CritMesh()
    {
        if (_critMesh != null) return _critMesh;
        // THE AUTHORED ENT, POSED AND FROZEN. A skinned GLB cannot go through Bake() — that walks MeshInstance3D
        // transforms, and a skinned mesh's shape lives in its skeleton, so it would flatten to the BIND pose and the
        // stampede would be eighty T-posed ents sliding down the lane. Instead the model is posed to a mid-stride
        // frame and CPU-skinned ONCE into static geometry, which keeps the whole herd at a single draw call.
        _critMesh = BakePosedEnt();
        if (_critMesh != null) return _critMesh;
        // fallback: the old hand-built body, still frozen in a run pose
        var root = new Node3D();
        Thornling.BuildEntBody(root, out var footL, out var footR, out var armL, out var armR, out var tuft, out _, out _, out _, detailed: true, segs: 6);
        // frozen run pose — the per-instance hop/lean below does the rest of the motion
        footL.Position += new Vector3(0f, 0.12f, 0.12f);
        footR.Position += new Vector3(0f, 0f, -0.12f);
        armL.Rotation = new Vector3(-1.0f, 0f, 0.3f);
        armR.Rotation = new Vector3(-1.0f, 0f, -0.3f);
        tuft.Rotation = new Vector3(-0.2f, 0f, 0f);
        _critMesh = Bake(root);
        root.Free();   // never entered the tree; the baked geometry is all we keep
        return _critMesh;
    }

    public const float CritHeight = 1.45f;   // the silhouette height the old hand-built body baked to; the per-instance
                                             // scales in the herd are all tuned against it, so the GLB is normalised to it

    // Pose the authored ent at MID-STRIDE and bake it to static geometry.
    //
    // Why mid-stride specifically: the herd's per-instance motion is a hop and a lean, not a leg cycle, so the frame
    // has to already read as "running". The midpoint of the locomotion clip is the moment the legs are at full
    // extension — a stride, not a stance.
    //
    // The clip picked is the LONGEST in the file, never the first. Meshy's custom generations ship an empty ~0.07s
    // `Armature|clip0|baselayer` stub alongside the real animation, and seeking a stub yields the bind pose — the
    // exact T-posed failure this whole function exists to avoid, arriving silently through the back door.
    private static Mesh BakePosedEnt()
    {
        const string glb = "res://assets/models/ent.glb";
        if (Game.I == null || !ResourceLoader.Exists(glb)) return null;
        var model = ResourceLoader.Load<PackedScene>(glb)?.Instantiate<Node3D>();
        if (model == null) return null;
        Game.I.AddChild(model);                       // Seek only poses a skeleton that is actually in the tree
        ModelAssets.Painterlify(model);               // bake the same surface the live ents wear
        var skel = ModelAssets.FindSkeleton(model);
        var ap = ModelAssets.FindAnimPlayer(model);
        var mi = FindSkinnedMesh(model);
        if (skel == null || ap == null || mi?.Mesh == null) { model.QueueFree(); return null; }

        string best = null; double bestLen = 0.0;
        foreach (StringName lib in ap.GetAnimationLibraryList())
        {
            var l = ap.GetAnimationLibrary(lib);
            foreach (StringName a in l.GetAnimationList())
            {
                double len = l.GetAnimation(a).Length;
                if (len <= bestLen) continue;
                bestLen = len;
                best = ((string)lib).Length == 0 ? (string)a : $"{(string)lib}/{(string)a}";
            }
        }
        if (best == null || bestLen <= 0.05) { model.QueueFree(); return null; }
        ap.Play(best);
        ap.Seek(bestLen * 0.5, true);                 // update:true applies the pose on this call, not next frame

        var baked = SkinToStatic(mi, skel);
        model.QueueFree();
        return baked;
    }

    private static MeshInstance3D FindSkinnedMesh(Node n)
    {
        if (n is MeshInstance3D m && m.Mesh != null && m.Skin != null) return m;
        foreach (var c in n.GetChildren()) { var f = FindSkinnedMesh(c); if (f != null) return f; }
        return null;
    }

    // CPU skinning, once. Godot's Skin holds the INVERSE bind pose per BIND index, and a vertex's bone indices address
    // those bind slots rather than skeleton bone ids — so the two have to be mapped through GetBindBone, not assumed
    // equal. Output is normalised to CritHeight and dropped so its feet sit at y=0, because the herd's instance
    // transforms were all authored against the old body's dimensions.
    private static Mesh SkinToStatic(MeshInstance3D mi, Skeleton3D skel)
    {
        var src = mi.Mesh; var skin = mi.Skin;
        int binds = skin?.GetBindCount() ?? 0;
        var mats = new Transform3D[Mathf.Max(1, binds)];
        for (int b = 0; b < binds; b++)
        {
            int bone = skin.GetBindBone(b);
            if (bone < 0) { string nm = skin.GetBindName(b); if (!string.IsNullOrEmpty(nm)) bone = skel.FindBone(nm); }
            mats[b] = (bone >= 0 ? skel.GetBoneGlobalPose(bone) : Transform3D.Identity) * skin.GetBindPose(b);
        }

        var am = new ArrayMesh();
        var posed = new System.Collections.Generic.List<Vector3[]>();
        var normal = new System.Collections.Generic.List<Vector3[]>();
        float minY = 1e9f, maxY = -1e9f;
        for (int s = 0; s < src.GetSurfaceCount(); s++)
        {
            var arr = src.SurfaceGetArrays(s);
            var verts = arr[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var norms = arr[(int)Mesh.ArrayType.Normal].AsVector3Array();
            var bones = arr[(int)Mesh.ArrayType.Bones].AsInt32Array();
            var wts = arr[(int)Mesh.ArrayType.Weights].AsFloat32Array();
            var op = new Vector3[verts.Length]; var on = new Vector3[verts.Length];
            int inf = (verts.Length > 0 && bones.Length > 0) ? bones.Length / verts.Length : 0;
            for (int v = 0; v < verts.Length; v++)
            {
                Vector3 p = verts[v], nr = norms.Length == verts.Length ? norms[v] : Vector3.Up;
                if (inf > 0 && wts.Length == bones.Length)
                {
                    Vector3 sp = Vector3.Zero, sn = Vector3.Zero; float tw = 0f;
                    for (int k = 0; k < inf; k++)
                    {
                        float w = wts[v * inf + k]; if (w <= 0f) continue;
                        int bi = bones[v * inf + k]; if (bi < 0 || bi >= mats.Length) continue;
                        sp += mats[bi] * p * w; sn += mats[bi].Basis * nr * w; tw += w;
                    }
                    if (tw > 0.0001f) { p = sp / tw; nr = sn / tw; }
                }
                op[v] = p; on[v] = nr.LengthSquared() > 1e-6f ? nr.Normalized() : Vector3.Up;
                if (p.Y < minY) minY = p.Y; if (p.Y > maxY) maxY = p.Y;
            }
            posed.Add(op); normal.Add(on);
        }
        float h = maxY - minY;
        float k2 = h > 0.01f ? CritHeight / h : 1f;

        for (int s = 0; s < src.GetSurfaceCount(); s++)
        {
            var arr = src.SurfaceGetArrays(s);
            var uvs = arr[(int)Mesh.ArrayType.TexUV].AsVector2Array();
            var idx = arr[(int)Mesh.ArrayType.Index].AsInt32Array();
            var op = posed[s]; var on = normal[s];
            if (op.Length == 0) continue;
            var st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);
            for (int v = 0; v < op.Length; v++)
            {
                if (uvs.Length == op.Length) st.SetUV(uvs[v]);
                st.SetNormal(on[v]);
                st.AddVertex(new Vector3(op[v].X, op[v].Y - minY, op[v].Z) * k2);
            }
            if (idx.Length > 0) for (int i = 0; i < idx.Length; i++) st.AddIndex(idx[i]);
            var mat = mi.GetActiveMaterial(s) ?? src.SurfaceGetMaterial(s);
            if (mat != null) st.SetMaterial(mat);
            st.Commit(am);
        }
        return am.GetSurfaceCount() > 0 ? am : null;
    }

    // flatten a node tree of MeshInstance3Ds into one ArrayMesh, grouping by material so each distinct ent part
    // (bark, leaf, eye glow, …) becomes one surface that keeps its own material under instancing
    private static Mesh Bake(Node3D root)
    {
        var tools = new Dictionary<Material, SurfaceTool>();
        var order = new List<Material>();
        void Walk(Node n, Transform3D xf)
        {
            foreach (var child in n.GetChildren())
            {
                if (child is not Node3D n3) continue;
                var t = xf * n3.Transform;
                if (n3 is MeshInstance3D mi && mi.Mesh != null)
                {
                    var mat = mi.MaterialOverride ?? mi.Mesh.SurfaceGetMaterial(0);
                    if (mat != null)
                    {
                        if (!tools.TryGetValue(mat, out var st))
                        {
                            st = new SurfaceTool();
                            st.Begin(Mesh.PrimitiveType.Triangles);
                            tools[mat] = st; order.Add(mat);
                        }
                        for (int s = 0; s < mi.Mesh.GetSurfaceCount(); s++) st.AppendFrom(mi.Mesh, s, t);
                    }
                }
                Walk(n3, t);
            }
        }
        Walk(root, Transform3D.Identity);
        ArrayMesh am = null;
        foreach (var mat in order)
        {
            am = tools[mat].Commit(am);
            am.SurfaceSetMaterial(am.GetSurfaceCount() - 1, mat);
        }
        return am;
    }

    private void BuildMultiMesh()
    {
        _mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = CritMesh(), InstanceCount = Cap };
        _mmi = new MultiMeshInstance3D { Multimesh = _mm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(_mmi);   // no MaterialOverride — the baked mesh carries the ent's own per-part materials
    }

    private void HideInstance(int i) => _mm.SetInstanceTransform(i, new Transform3D(Basis.Identity.Scaled(Vector3.Zero), new Vector3(0, -9999f, 0)));

    private void SpawnCritter()
    {
        if (_free.Count == 0) return;
        int i = _free.Pop();
        float back = (float)GD.RandRange(0.0, 3.0);
        _crits[i] = new Crit {
            Active = true,
            Lane = (float)GD.RandRange(-_width * 0.5, _width * 0.5),
            Dist = -back,
            Speed = _speed * (float)GD.RandRange(0.92, 1.12),
            Phase = (float)GD.RandRange(0.0, 6.28),
            GY = 0f, GYT = 0f, Scale = (float)GD.RandRange(0.6, 0.95),
            Yaw = (float)GD.RandRange(-0.35, 0.35),   // the herd fans out a little instead of marching in lockstep
        };
        _liveCount++;
    }

    public override void _Process(double delta)
    {
        if (Game.I == null || !Game.I.SimActive) return;   // freeze while paused
        float dt = (float)delta;
        _elapsed += dt;

        // continuous spawning at the back while the window is open (capped by the free pool → density without a node blowup)
        if (_elapsed < _dur)
        {
            _spawnAcc += dt;
            const float every = 0.08f;
            while (_spawnAcc >= every) { _spawnAcc -= every; SpawnCritter(); if (GD.Randf() < 0.5f) SpawnCritter(); }
        }

        // advance + write instance transforms in one pass; also track the occupied lane band for the trample
        _minDist = 1e9f; _maxDist = -1e9f;
        float yaw = Mathf.Atan2(_fwd.X, _fwd.Z);
        for (int i = 0; i < Cap; i++)
        {
            if (!_crits[i].Active) continue;
            ref var c = ref _crits[i];
            c.Dist += c.Speed * dt;
            c.Phase += dt * 16f;
            if (c.Dist > _travel) { c.Active = false; _liveCount--; HideInstance(i); _free.Push(i); continue; }

            // ground: sampled on a cheap per-critter stagger (~5×/s), not every frame for every critter
            c.GYT -= dt;
            var bp = _origin + _fwd * c.Dist + _right * c.Lane;
            if (c.GYT <= 0f) { c.GY = Game.I.SurfaceHeight(new Vector3(bp.X, 0f, bp.Z), 1e9f); c.GYT = 0.18f + GD.Randf() * 0.1f; }
            float hop = Mathf.Abs(Mathf.Sin(c.Phase)) * 0.3f;
            float lean = Mathf.Sin(c.Phase) * 0.18f;
            var basis = (new Basis(Vector3.Up, yaw + c.Yaw) * new Basis(Vector3.Right, lean)).Scaled(Vector3.One * c.Scale);
            _mm.SetInstanceTransform(i, new Transform3D(basis, new Vector3(bp.X, c.GY + hop, bp.Z)));   // the ent body's origin is its feet

            if (c.Dist < _minDist) _minDist = c.Dist;
            if (c.Dist > _maxDist) _maxDist = c.Dist;
        }

        // dust puffs across the front (throttled)
        _dustT -= dt;
        if (_dustT <= 0f && _liveCount > 0)
        {
            _dustT = 0.09f;
            // TWO puffs: one at the running front, one anywhere UNDER the herd. The critters are frozen in a single
            // baked pose, so their feet never actually move — kicked-up dust through the body of the herd is what
            // sells the run and hides the planted feet. Fronting it alone left the middle of the herd looking static.
            for (int k = 0; k < 2; k++)
            {
                float t = k == 0 ? 0.85f + GD.Randf() * 0.15f : GD.Randf();
                float d = Mathf.Lerp(_minDist, _maxDist, t);
                float lane = (float)GD.RandRange(-_width * 0.5, _width * 0.5);
                var dp = _origin + _fwd * d + _right * lane;
                SpawnDust(new Vector3(dp.X, 0.1f, dp.Z));
            }
        }

        // continuous chant
        _chantAcc -= dt;
        if (_chantAcc <= 0f && !_visualOnly && _liveCount > 0)
        {
            _chantAcc = _chantEvery = (float)GD.RandRange(1.8, 3.5);   // (TUNE) much sparser chirps — the longer ult made the old 0.35–0.7s spam grating
            float d = Mathf.Lerp(_minDist, _maxDist, GD.Randf());
            var cp = _origin + _fwd * d + _right * (float)GD.RandRange(-_width * 0.4, _width * 0.4);
            cp = new Vector3(cp.X, Game.I.SurfaceHeight(new Vector3(cp.X, 0f, cp.Z), 1e9f) + 1.2f, cp.Z);
            string line = Lines[(int)(GD.Randi() % (uint)Lines.Length)];
            var col = new Color(0.55f, 1f, 0.5f);
            Thornling.SpeakAt(cp, line, 3, col);
            Game.I.NetMgr?.BroadcastMinionSay(cp, line, 3, col);
        }

        // (PERF) trample = an analytic lane-band test: project each enemy onto the stampede axis and hit those inside the
        // occupied band + lane width. O(enemies), not O(enemies × critters). Per-enemy cooldown as before.
        if (!_visualOnly && _liveCount > 0)
        {
            float now = (float)Time.GetTicksMsec() / 1000f;
            float halfW = _width * 0.5f + 1.5f, lo = _minDist - 1.5f, hi = _maxDist + 1.5f;
            foreach (var e in Game.I.Enemies.ToArray())
            {
                if (e == null || e.Dead || !GodotObject.IsInstanceValid(e)) continue;
                if (_hitCd.TryGetValue(e.GetInstanceId(), out float t) && now < t) continue;
                Vector3 rel = e.GlobalPosition - _origin; rel.Y = 0f;
                float along = rel.Dot(_fwd);
                if (along < lo || along > hi) continue;
                if (Mathf.Abs(rel.Dot(_right)) > halfW + e.Radius) continue;
                _hitCd[e.GetInstanceId()] = now + 0.45f;
                Game.HurtCredit(e, _dmg, DamageType.Nature, _caster, true, false);
                e.Knockback(_origin, 1.1f);
            }
        }

        if (_elapsed >= _dur && _liveCount == 0) QueueFree();
    }

    private void SpawnDust(Vector3 pos)
    {
        // THE PACK'S dust first; the procedural puff below is the fallback when the slot is unauthored, exactly like
        // every other VfxPlay.Take site. Grounded, because this is meant to read as hooves tearing up the ground.
        float gy = Game.I != null ? Game.I.SurfaceHeight(pos, pos.Y + 4f) : pos.Y;
        var at = new Vector3(pos.X, gy + 0.08f, pos.Z);
        if (VfxPlay.Take("fx_stampede_dust", at, new Color(0.78f, 0.72f, 0.58f), 1.6f)) return;
        var dust = new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = 0.4f, Height = 0.5f, RadialSegments = 6, Rings = 4 },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color(0.75f, 0.70f, 0.58f, 0.6f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded
            }
        };
        Game.I.AddChild(dust);
        dust.GlobalPosition = pos;
        dust.Scale = Vector3.One * 0.4f;
        var tw = dust.CreateTween(); tw.SetParallel(true);
        tw.TweenProperty(dust, "scale", Vector3.One * 1.4f, 0.4f);
        tw.TweenProperty(dust, "position", pos + new Vector3(0, 0.6f, 0), 0.4f);
        tw.TweenProperty(dust, "transparency", 1f, 0.4f);
        tw.SetParallel(false);
        tw.TweenCallback(Callable.From(() => { if (GodotObject.IsInstanceValid(dust)) dust.QueueFree(); }));
    }
}
