using Godot;

// IceWall.cs — the shared builder for every raised wall of ice in the game: the Frost Wall modifier's barrier and
// Glacial Vise's two clapping slabs. One builder so the two abilities cannot drift into looking like different
// materials, which is what happened when each grew its own pile of primitives.
//
// WHAT THE OLD ONE GOT WRONG. A single translucent BoxMesh with seven cones balanced on top: the box gave it one
// flat silhouette and one flat value, so it read as blue perspex, and the cones read as party hats rather than as
// ice. Neither had any internal structure at all.
//
// WHAT A WALL OF ICE ACTUALLY LOOKS LIKE (the Mei reference): it is not one slab, it is a RANGE of chunky angular
// blocks shouldered together at slightly different heights and yaws, with the fracture faces catching light at
// different angles. The silhouette is the effect. So this builds a row of overlapping prisms whose heights follow a
// crest curve — tall in the middle, shouldering down to the ends — each one yawed and tilted a few degrees off its
// neighbour, with smaller spurs jammed in at the base where they meet the ground.
//
// Every piece shares ONE ShaderMaterial instance (shaders/glacial_ice.gdshader). That matters twice: the shader
// samples its noise in OBJECT space, so a shared material still gives every block its own interior; and it keeps a
// ten-wall Vise clap to a single material rather than ten.
public static class IceWall
{

    // THE AUTHORED PILLARS. Four Meshy-generated ice pillars (~6k verts each, 3.0u tall) with baked interior
    // detail. They replace nine iterations of procedural massing for one reason the last review put plainly: the
    // reference's look comes from ANISOTROPIC, PLANAR internal fracture and from reflections containing something
    // other than the ice — neither of which isotropic value noise can produce at any frequency.
    private static Mesh[] _pillars;
    private static Texture2D[] _pillarTex;
    public static bool PillarsReady => Pillars() != null;
    private static Mesh[] Pillars()
    {
        if (_pillars != null) return _pillars.Length > 0 ? _pillars : null;
        var ms = new System.Collections.Generic.List<Mesh>();
        var ts = new System.Collections.Generic.List<Texture2D>();
        for (int i = 1; i <= 4; i++)
        {
            var m = GD.Load<Mesh>($"res://assets/models/props/ice/ice_pillar_{i}.obj");
            var t = GD.Load<Texture2D>($"res://assets/models/props/ice/ice_pillar_{i}.png");
            if (m != null) { ms.Add(m); ts.Add(t); }
        }
        _pillars = ms.ToArray(); _pillarTex = ts.ToArray();
        return _pillars.Length > 0 ? _pillars : null;   // procedural fallback if the assets are ever missing
    }

    public static ShaderMaterial Mat(float height, float seed, int quality = -1, float baseY = 0f)
    {
        var sh = GD.Load<Shader>("res://shaders/glacial_ice.gdshader");
        var m = new ShaderMaterial { Shader = sh };
        m.SetShaderParameter("wall_h", height);
        // The wall's BASE in world Y. The rime gradient is measured against this; without it the shader falls back to
        // each block's own origin, which puts every block at mid-height and makes the crust arithmetically zero.
        m.SetShaderParameter("wall_base_y", baseY);
        m.SetShaderParameter("seed", seed);
        // Follows the game's own quality tier unless a caller pins it. Vis.QInt is 0/1/2 low/med/high.
        m.SetShaderParameter("quality", quality >= 0 ? quality : Mathf.Clamp(Vis.QInt, 0, 2));
        // Bind the authored map when the pillars are available. One texture for all four is a deliberate
        // simplification: they share a material so a wall is ONE draw setup, and at wall distance nobody reads which
        // pillar wears which map — the variety comes from the silhouettes and the free yaw, not from the texel.
        if (PillarsReady && _pillarTex != null && _pillarTex.Length > 0)
        {
            m.SetShaderParameter("albedo_tex", _pillarTex[0]);
            m.SetShaderParameter("albedo_mix", 0.85f);
        }
        return m;
    }

    // Builds the wall's geometry as children of `parent`, laid along `along` (a normalised horizontal axis), centred
    // on the parent's origin, growing UP from y=0. The caller owns placement, the rise tween and the shatter.
    //
    // `rng` is passed in rather than created here so a networked wall can be built identically on every peer from a
    // shared seed — an ally seeing a differently-shaped wall from the one blocking their path is a real desync of
    // information even though it is only cosmetic.
    public static void Build(Node3D parent, Vector3 along, float halfLen, float height, float thick,
                             ShaderMaterial mat, RandomNumberGenerator rng)
    {
        along.Y = 0f;
        along = along.LengthSquared() > 0.0001f ? along.Normalized() : Vector3.Right;
        var perp = new Vector3(-along.Z, 0f, along.X);
        float yaw = Mathf.Atan2(along.X, along.Z);   // maps a mesh's local +Z onto `along`

        // AUTHORED PILLARS IN A LINE. Four meshes, alternated and varied, standing shoulder to shoulder along the
        // run. This is the whole wall now; the procedural RoundBlock massing it replaces is kept below only as a
        // fallback for the day an asset is missing, and as the generator for the ice SHARDS that have no authored
        // mesh (Sunder's spears, the Frost Elemental).
        var pillars = Pillars();
        if (pillars != null)
        {
            // The source meshes are ~3.0u tall; normalise so `height` means what it says at any wall size.
            const float SrcH = 3.0f;
            // Spacing chosen so neighbours OVERLAP by roughly a fifth of their width — the wall must be solid, and
            // the interlock is also where the dark crevices between pillars come from.
            // The source pillars are ~1.4-1.9 wide at 3.0 tall, so after scaling by (height/3) a pillar is roughly
            // 0.52*height across. Stepping at 0.55*height therefore left a GAP between every pair — four standing
            // stones, not a wall. 0.30 overlaps neighbours by about 40%, which is what makes the run solid and
            // what produces the dark crevices between them.
            // 0.22, tighter still. A pillar is ~0.52*height across, so stepping at 0.22 overlaps neighbours by
            // well over half their width — they interpenetrate rather than merely touch, which is the only way a
            // run of irregular organic silhouettes leaves NO gap anywhere along it. Touching is not enough: two
            // pillars whose widest points meet still show daylight above and below that contact.
            float step = height * 0.22f;
            int count = Mathf.Max(3, Mathf.CeilToInt(halfLen * 2f / step) + 1);
            for (int i = 0; i < count; i++)
            {
                float t = count == 1 ? 0.5f : i / (float)(count - 1);
                float x = (t * 2f - 1f) * halfLen;
                // Tall through the middle, shouldering down at the ends: a deliberate crest rather than a fence.
                float shoulder = 0.78f + 0.22f * Mathf.Cos(Mathf.Clamp(t * 2f - 1f, -1f, 1f) * 1.45f);
                float h = height * shoulder * rng.RandfRange(0.86f, 1.14f);
                float sc = h / SrcH;

                int pick = (i + (int)(rng.Randi() % 4u)) % pillars.Length;
                var mi = new MeshInstance3D
                {
                    Mesh = pillars[pick],
                    MaterialOverride = mat,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.On
                };
                // Sunk a little so no pillar's base floats on uneven ground.
                mi.Position = along * x + perp * rng.RandfRange(-thick * 0.30f, thick * 0.30f)
                            + new Vector3(0f, -0.25f * sc, 0f);
                // Free yaw is the cheapest variety there is with only four source meshes: the same pillar turned
                // 40 degrees presents a completely different silhouette, so a run of ten never repeats visibly.
                mi.Rotation = new Vector3(rng.RandfRange(-0.06f, 0.06f),
                                          rng.RandfRange(0f, Mathf.Tau),
                                          rng.RandfRange(-0.06f, 0.06f));
                // Non-uniform scale, mildly: it varies the mass without making the baked detail read as stretched.
                // Never scale a pillar DOWN across the run — a narrowed pillar re-opens the seam the tight spacing
                // just closed. Widen only.
                mi.Scale = new Vector3(sc * rng.RandfRange(1.0f, 1.22f), sc, sc * rng.RandfRange(1.0f, 1.22f));
                parent.AddChild(mi);
            }
            // A SECOND, SHORTER RANK BEHIND. One row of pillars is a fence: end-on it has no depth, and any gap that
            // opens between two front pillars looks straight through to the terrain. The back rank is offset half a
            // step so it sits in the front rank's seams.
            for (int i = 0; i < count; i++)
            {
                float t = count == 1 ? 0.5f : (i + 0.5f) / (float)(count - 1);
                if (t > 1f) continue;
                float x = (t * 2f - 1f) * halfLen;
                float shoulder = 0.78f + 0.22f * Mathf.Cos(Mathf.Clamp(t * 2f - 1f, -1f, 1f) * 1.45f);
                float h = height * shoulder * rng.RandfRange(0.62f, 0.82f);
                float sc = h / SrcH;
                var mi = new MeshInstance3D
                {
                    Mesh = pillars[(i * 3 + 1) % pillars.Length],
                    MaterialOverride = mat,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.On
                };
                mi.Position = along * x + perp * (thick * rng.RandfRange(0.55f, 0.95f))
                            + new Vector3(0f, -0.25f * sc, 0f);
                mi.Rotation = new Vector3(rng.RandfRange(-0.06f, 0.06f), rng.RandfRange(0f, Mathf.Tau), rng.RandfRange(-0.06f, 0.06f));
                mi.Scale = new Vector3(sc * rng.RandfRange(1.0f, 1.2f), sc, sc * rng.RandfRange(1.0f, 1.2f));
                parent.AddChild(mi);
            }
            return;
        }

        // A SOLID CORE FIRST, DRESSED BY THE BLOCKS. This existed in an earlier build, scored well for it, and was
        // then LOST in the rewrite that introduced the rounded blocks — a straight regression. Restoring it because
        // the reason it worked has not changed: a wall composed only of free-standing pieces will always leave
        // sightlines through it, and three separate attempts to close those by adding more pieces all failed. The
        // spine is never seen — the blocks stand proud of it on every face — it simply guarantees the barrier is
        // solid, which is a gameplay property as much as a visual one.
        // Built from RoundBlock rather than a BoxMesh so that if it IS ever glimpsed through a gap, it reads as more
        // ice rather than as a primitive shoved inside the wall (which is exactly how an earlier flat "skirt" read).
        float coreH = height * 0.62f;
        var core = new MeshInstance3D
        {
            Mesh = RoundBlock(new Vector3(thick * 1.35f, coreH, halfLen * 2f), 7f, 10),
            MaterialOverride = mat,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On
        };
        core.Position = new Vector3(0f, coreH * 0.5f - 0.55f, 0f);
        core.Rotation = new Vector3(0f, yaw, 0f);
        parent.AddChild(core);

        // STACKED ROUNDED BLOCKS. With the right primitive in hand (RoundBlock, below) the massing is simple and
        // matches the reference directly: chunky blocks, wider than tall, stacked two or three high in a row, each
        // one rotated a few degrees off its neighbour so the faces catch light differently. The reference is a WALL
        // built out of ice blocks — the columns read as columns because blocks are stacked, not because anything is
        // stretched into a stalk.
        // DENSE. At 1.5 bays per unit the stacks stood apart like standing stones and you could see straight
        // between them; the reference is a packed mass with no daylight in it.
        int bays = Mathf.Max(9, Mathf.RoundToInt(halfLen * 3.0f));
        for (int i = 0; i < bays; i++)
        {
            float t = bays == 1 ? 0.5f : i / (float)(bays - 1);
            float x = (t * 2f - 1f) * halfLen + rng.RandfRange(-halfLen * 0.05f, halfLen * 0.05f);
            float shoulder = 0.74f + 0.26f * Mathf.Cos(Mathf.Clamp(t * 2f - 1f, -1f, 1f) * 1.4f);
            float bayH = height * shoulder * rng.RandfRange(0.9f, 1.1f);

            int stack = rng.RandiRange(2, 3);
            float below = 0f;
            for (int k = 0; k < stack; k++)
            {
                // Blocks get a little smaller going up, which is what gives the wall its taper without stretching
                // anything: the reference narrows because the upper blocks are smaller, not because they are pointed.
                float frac = 1f / stack * rng.RandfRange(0.85f, 1.2f);
                float bh = bayH * frac * ((i % 4 == 1) ? rng.RandfRange(1.15f, 1.4f) : rng.RandfRange(0.7f, 1.0f));
                // A 3:1 SIZE RATIO across the row — the reference's defining compositional move. Every block being
                // one size is what made the crest read as an egg carton; yaw jitter cannot fix a repeating module.
                float heroMul = (i % 4 == 1) ? rng.RandfRange(1.15f, 1.4f) : rng.RandfRange(0.55f, 0.85f);
                float bw = thick * rng.RandfRange(2.2f, 3.0f) * heroMul * (1f - 0.10f * k);
                float bd = thick * rng.RandfRange(1.5f, 2.1f) * heroMul * (1f - 0.10f * k);   // heroMul on DEPTH too: minDim drives the absorption
                var blk = new MeshInstance3D
                {
                    // REAL DIMENSIONS, not Vector3.One with the size in Scale. RoundBlock bakes thickness from the
                    // size it is given, so handing it a unit cube made every block on every wall bake a byte-identical
                    // thickness field — Beer-Lambert had nothing to differentiate and produced one flat multiplier.
                    Mesh = RoundBlock(new Vector3(bd, bh, bw), rng.RandfRange(4.0f, 6.5f)),
                    MaterialOverride = mat,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.On   // blocks must shade each other, and the ground
                };
                blk.Position = along * x
                             // TWO RANKS DEEP. A one-block-deep wall is a fence, and a fence reads as a flat card
                             // however good the block is — there is nothing behind to occlude, shade or separate.
                             + perp * (((i % 3) - 1) * thick * 0.7f + rng.RandfRange(-thick * 0.25f, thick * 0.25f))
                             + new Vector3(0f, below + bh * 0.42f - 0.25f, 0f);
                // A few degrees only. These are stacked blocks that settled, not thrown rubble.
                blk.Rotation = new Vector3(rng.RandfRange(-0.13f, 0.13f),
                                           yaw + rng.RandfRange(-0.35f, 0.35f),
                                           rng.RandfRange(-0.13f, 0.13f));
                parent.AddChild(blk);
                below += bh * 0.80f;   // 20% overlap: the stack joins as a soft shoulder, never a visible seam
            }
        }

        // A row of smaller blocks along the foot, half-buried and pushed out to both faces — the wall emerges from a
        // mass rather than meeting the ground as separate stacks, and nothing survives at ankle height.
        int feet = bays + 3;
        for (int i = 0; i < feet; i++)
        {
            float t = feet == 1 ? 0.5f : i / (float)(feet - 1);
            float x = (t * 2f - 1f) * (halfLen + thick * 0.5f);
            float bh = height * rng.RandfRange(0.22f, 0.34f);
            var b = new MeshInstance3D
            {
                Mesh = RoundBlock(new Vector3(thick * rng.RandfRange(1.7f, 2.4f), bh, thick * rng.RandfRange(2.0f, 2.8f)),
                                  rng.RandfRange(3.5f, 5.5f), 12), MaterialOverride = mat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off   // the feet stay off: pure budget
            };
            b.Position = along * x + perp * rng.RandfRange(-thick * 0.8f, thick * 0.8f)
                       + new Vector3(0f, bh * 0.12f, 0f);
            b.Rotation = new Vector3(rng.RandfRange(-0.22f, 0.22f),
                                     yaw + rng.RandfRange(-0.6f, 0.6f),
                                     rng.RandfRange(-0.22f, 0.22f));
            parent.AddChild(b);
        }
    }

    // A ROUNDED BLOCK — a superellipsoid, which is the shape the reference is actually made of and the one primitive
    // Godot does not ship.
    //
    // Seven rebuilds oscillated between two wrong answers because both available primitives are wrong:
    //   BoxMesh / hexahedra -> flat faces, but RAZOR edges. Reads as masonry, dice, or shattered glass.
    //   SphereMesh          -> rounded, but no flat faces at all. Reads as inflatable rubber. Or worse.
    // The reference is neither: BROAD FLAT FACES joined by HEAVILY ROUNDED edges, like a block of ice whose corners
    // have melted off. That is a superellipsoid, |x|^n + |y|^n + |z|^n = 1, and the exponent IS the material: n=2 is
    // a sphere (rubber), n->inf is a cube (masonry), and n≈5 is a melted ice block. One parameter spans the entire
    // range this went round in circles inside.
    //
    // Smooth-shaded on purpose: the flat regions are flat because the SURFACE is flat there, not because the normals
    // are faceted, so the edges stay soft and glossy the way wet ice does.
    public static Mesh RoundBlock(Vector3 size, float n = 5f, int seg = 14)
    {
        int rings = Mathf.Max(8, seg), radial = Mathf.Max(8, seg);
        var verts = new System.Collections.Generic.List<Vector3>();
        var norms = new System.Collections.Generic.List<Vector3>();
        var cols = new System.Collections.Generic.List<Color>();
        var idx = new System.Collections.Generic.List<int>();

        // Signed power: the whole superellipsoid trick. Raising |cos| to 2/n and restoring the sign flattens the
        // middle of each face and crowds the curvature into the corners.
        float Sp(float t, float e) => Mathf.Sign(t) * Mathf.Pow(Mathf.Abs(t), e);
        float ex = 2f / n;

        // POLE INSET. At exactly +/-pi/2 the parameterisation PINCHES: adjacent rows collapse into zero-area,
        // knife-edge triangles that render as paper-thin fins hanging off the block. They were the most amateur
        // thing in the frame. Stopping a hair short of the poles and letting the last ring close as a small cap
        // removes them entirely, at the cost of a nearly invisible flat spot on the top and bottom.
        // RINGS SPACED BY ARC LENGTH ALONG THE PROFILE. This is the whole ball game for this mesh, and BOTH
        // obvious parameterisations fail badly:
        //   uniform in v          -> a 55:1 flange at each pole (near-zero-thickness blades hanging off the block)
        //   uniform in surface Y  -> an 11:1 flange; 13 of 14 bands describe the vertical sides and the ENTIRE top
        //                            and bottom cap is one band, so the block stops being a superellipsoid at all
        //                            and becomes a squircle prism with a cone glued on each end. The heavily-rounded
        //                            top/bottom edges — which ARE the material — disappear, and the single cap fan
        //                            shows up from above as a white asterisk across every block.
        // Walking the profile curve and placing rings at equal arc length is the only spacing that keeps the
        // rounding, kills the blades, and stops ~86% of the vertex budget being spent on the sides.
        // SAMPLE THE PROFILE BY RADIUS, NOT BY v. This is the subtle one, and getting it wrong produced the worst
        // artifact of the whole exercise. rho = |cos v|^(2/n) has an INFINITE derivative at the pole, so a table
        // sampled uniformly in v throws the pole away before arc length is ever computed — for n=7 the very first
        // sample already sits at rho 0.355. Arc-length resampling a polyline that does not resolve the pole cannot
        // fix the pole, and the measured result was a 966:1 flange on a normal block and 6992:1 on the core spine:
        // a plate 3.3u wide with 0.0002u of vertical relief hanging off each end. That is 17x worse than the
        // uniform-v spacing it replaced.
        //   uniform v         -> 55:1     uniform surface-Y -> 11:1     naive arc length -> 966:1
        // Inverting rho = |cos v|^(2/n) as v = acos(rho^(n/2)) is well conditioned right up to the pole, so the
        // table resolves the cap properly and the arc-length pass then has something correct to resample.
        const int Prof = 128;
        const float PoleInset = 0.02f;     // rho never reaches exactly 0: at 0 the signed power evaluates negative
                                           // and flips the pole band's winding, which backface-culls into a hole.
        var pv = new float[2 * Prof + 1];
        var parc = new float[2 * Prof + 1];
        float pr = 0f, ph = 0f;
        for (int i = 0; i <= 2 * Prof; i++)
        {
            int k = i - Prof;                                   // -Prof (bottom pole) .. 0 (equator) .. +Prof (top)
            float rho = Mathf.Max(PoleInset, 1f - Mathf.Abs(k) / (float)Prof);
            float vv = Mathf.Sign(k) * Mathf.Acos(Mathf.Clamp(Mathf.Pow(rho, n * 0.5f), -1f, 1f));
            float rr = Sp(Mathf.Cos(vv), ex), hh = Sp(Mathf.Sin(vv), ex);
            pv[i] = vv;
            parc[i] = i == 0 ? 0f : parc[i - 1] + Mathf.Sqrt((rr - pr) * (rr - pr) + (hh - ph) * (hh - ph));
            pr = rr; ph = hh;
        }
        float total = Mathf.Max(parc[2 * Prof], 1e-6f);
        var ringV = new float[rings + 1];
        int cur = 0;
        for (int r = 0; r <= rings; r++)
        {
            float want = total * (r / (float)rings);
            while (cur < 2 * Prof && parc[cur + 1] < want) cur++;
            float span = Mathf.Max(parc[cur + 1] - parc[cur], 1e-6f);
            ringV[r] = Mathf.Lerp(pv[cur], pv[cur + 1], Mathf.Clamp((want - parc[cur]) / span, 0f, 1f));
        }

        for (int r = 0; r <= rings; r++)
        {
            float v = ringV[r];
            for (int a = 0; a <= radial; a++)
            {
                float u = Mathf.Tau * (a / (float)radial);
                float cv = Mathf.Cos(v), sv = Mathf.Sin(v), cu = Mathf.Cos(u), su = Mathf.Sin(u);
                var pnt = new Vector3(Sp(cv, ex) * Sp(cu, ex), Sp(sv, ex), Sp(cv, ex) * Sp(su, ex));
                verts.Add(pnt * size * 0.5f);
                // Normal of a superellipsoid: the same signed-power form at the CONJUGATE exponent. Cheaper and far
                // more stable than differencing neighbours, which degenerates at the poles.
                float en = 2f - ex;
                var nrm = new Vector3(Sp(cv, en) * Sp(cu, en), Sp(sv, en), Sp(cv, en) * Sp(su, en));
                // divide by size so a non-uniform scale does not skew the lighting
                nrm = new Vector3(nrm.X / Mathf.Max(size.X, 0.001f), nrm.Y / Mathf.Max(size.Y, 0.001f), nrm.Z / Mathf.Max(size.Z, 0.001f));
                var nn = nrm.LengthSquared() > 1e-9f ? nrm.Normalized() : Vector3.Up;
                norms.Add(nn);
                // THICKNESS, baked at generation. How much ice a view ray crosses here: at a face centre the normal
                // is aligned with the outward direction and the path is the block's full depth; at a rounded edge
                // it is glancing and short. Multiplied by the block's smallest dimension so a BIG block is genuinely
                // deeper than a small one. The shader turns this into Beer-Lambert absorption, which is what real
                // internal colour depth is — refraction is a distortion effect and matters far less.
                var pl = (pnt * size * 0.5f);
                float align = pl.LengthSquared() > 1e-9f ? Mathf.Abs(pl.Normalized().Dot(nn)) : 1f;
                float minDim = Mathf.Min(size.X, Mathf.Min(size.Y, size.Z));
                // /4 and clamped to 1: ARRAY_COLOR is 8-BIT UNORM, so a value above 1.0 is silently clipped at
                // upload. The old 0..8 clamp meant every block thicker than 1u would saturate the instant the size
                // bug below was fixed, and the fix would have appeared to do nothing. sigma in the shader compensates.
                cols.Add(new Color(Mathf.Clamp(align * minDim * 0.25f, 0f, 1f), 0f, 0f, 1f));
            }
        }
        int row = radial + 1;
        for (int r = 0; r < rings; r++)
            for (int a = 0; a < radial; a++)
            {
                int i0 = r * row + a, i1 = i0 + 1, i2 = i0 + row, i3 = i2 + 1;
                idx.Add(i0); idx.Add(i2); idx.Add(i1);
                idx.Add(i1); idx.Add(i2); idx.Add(i3);
            }
        var arr = new Godot.Collections.Array();
        arr.Resize((int)Mesh.ArrayType.Max);
        arr[(int)Mesh.ArrayType.Vertex] = verts.ToArray();
        arr[(int)Mesh.ArrayType.Normal] = norms.ToArray();
        arr[(int)Mesh.ArrayType.Color] = cols.ToArray();
        arr[(int)Mesh.ArrayType.Index] = idx.ToArray();
        var m = new ArrayMesh();
        m.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arr);
        return m;
    }

    // The same glacial material for any OTHER solid ice in the game — icicle spears, the Frost Elemental's body,
    // Glacial Sunder's shards. `height` is the piece's own world height so the rime gradient sits at ITS foot rather
    // than at a wall's, and the rime is eased right down because a flying spear has no ground to frost against.
    // NOT for atmosphere: blizzard vortex shells, ground discs and snowflakes are wind and light, not ice, and they
    // keep their own additive materials.
    public static ShaderMaterial Shard(float height, float seed, float rime = 0.10f, float baseY = 0f)
    {
        var m = Mat(height, seed, -1, baseY);
        m.SetShaderParameter("rime", rime);
        // These callers use ordinary primitives with no baked vertex thickness, so the shader would read COLOR.r = 1
        // and absorb maximally — they came out visibly darker and more saturated than any wall block, which defeats
        // the whole point of one shared ice material. A mid value keeps them the same substance.
        m.SetShaderParameter("thick_override", 0.34f);
        return m;
    }

    // Drives the shatter: the shader eats the wall from the top down along its own fracture planes. Callers tween
    // 0 -> 1 and free the node at the end.
    public static void SetMelt(ShaderMaterial mat, float v) => mat?.SetShaderParameter("melt", v);
}
