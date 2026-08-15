using Godot;
using System.Collections.Generic;

// VFX RECIPE — a candidate LOOK for one effect slot, expressed as data rather than as a bespoke class.
//
// The audit found ~600 primitive-mesh VFX built by hand, each its own little pile of tween code. Authoring five
// alternatives for forty slots that way would be hundreds of new classes, so a variant here is instead a small
// value: pick a KIND (ring / puff / flash / dome / …), point it at one of the imported textures or meshes, and set
// a few numbers. `VfxLab` plays them side by side against the current implementation so the look can be CHOSEN in
// engine instead of argued about in a doc.
//
// Nothing here replaces a live effect on its own — `VfxLab` writes the winners to res://data/vfx_choices.json and
// the real call sites get switched over deliberately, one at a time, once a look has actually been picked.
public class VfxRecipe
{
    public enum Kind
    {
        Current,   // #1 — whatever the game does today; played through the slot's own delegate
        Ring,      // flat ground quad, scales outward and fades — shockwaves
        Puff,      // a few drifting billboards — smoke, dust, spawn poofs
        Flash,     // one camera-facing pop at a point — impacts
        Burst,     // GPU particles carrying a still texture — sparks, debris
        FlipPuff,  // GPU particles playing a FLIPBOOK sheet — the only correct way to use an animated sheet
        Dome,      // hemisphere/sphere shell — shields, wards
        Decal,     // flat ground quad that lingers — cracks, scorch, splatter
        Column,    // vertical cylinder with a scrolling texture — fire, tornado, pillars
        Orb,       // a textured sphere — projectiles, cores
        GameFx,    // ANOTHER EFFECT THE GAME ALREADY SHIPS (VfxGameFx) — layer effects on effects, not just textures
        Scene,     // AN AUTHORED PACK EFFECT (VfxScenes) — 10 particle emitters, curves, a decal and a light. The good one.
    }

    public string Name = "unnamed";
    public Kind K = Kind.Ring;
    public string Tex;              // res:// texture, or null
    public string MeshPath;         // res:// .obj to use instead of the built-in primitive, or null
    public Color Tint = Colors.White;
    public bool UseSlotTint = true; // take the slot's element colour rather than Tint
    public float Size = 6f;
    public float Life = 0.55f;
    public int Count = 6;           // Puff/Burst
    public bool Additive = true;   // black-background art MUST be additive or its square shows
    public int FlipH = 1, FlipV = 1;   // flipbook grid (1×1 = a still image)
    public float Spin = 0f;
    public float Delay = 0f;           // seconds after the trigger — layering only reads right if the beats are staggered
    public float Alpha = 1f;           // per-layer opacity, so a support layer can sit under the hero one
    public string Fx;                  // Kind.GameFx: which existing game effect this layer fires (VfxGameFx id)
    public string Scene;               // Kind.Scene: res:// path of an authored pack effect
    // Kind.Scene ignores K entirely — an authored scene brings its own renderer. What it DOES need is placement:
    // most pack effects are built standing upright, but a shockwave or a sigil has to lie flat on the ground, and a
    // few read best turned to face the camera. That is what K cycles on a scene layer.
    public int Orient = 0;             // 0 upright (as authored) · 1 flat on the ground · 2 face the camera at spawn · 3 face it always
    // ---- SHAPE PROJECTION ----
    // One effect at a point is a point effect. A WALL, a dome or a ring is the same effect stamped N times around a
    // form, each turned to face out of it. That is how a fire wall gets built from a tornado: a cylinder shell of
    // them, auto-spaced so they touch. Works for every kind, scenes included, because it only changes WHERE and
    // WHICH WAY each copy is played.
    public int Shape = 0;              // 0 point · 1 ring · 2 cylinder shell · 3 sphere · 4 line · 5 dome
    public int ShapeN = 8;             // how many copies
    public float ShapeR = 6f;          // radius (or half-length for a line)
    public float ShapeH = 4f;          // height for a cylinder / arc rise
    public int ShapeRows = 1;          // stacked rings up a cylinder
    public bool FaceOut = true;        // turn each copy to face away from the centre — what makes a shell read as a wall
    public bool AutoFit = false;       // size each copy to the gap between them, so the form closes with no seams
    public float YOff = 0f;            // lift or sink it — authored effects assume their own ground plane
    // 0 = the artist's own colours, 1 = fully the element, anything between = nudged toward it. A dial rather than a
    // switch, because a hellfire tornado tinted 100% violet loses the fire and just becomes a violet smear.
    public float RetintAmt = 0f;
    public bool Mute = false;          // (LAB) temporarily skipped on replay, so a single layer can be isolated
    // Fire only on the FIRST trigger, not on every repeat. Some pack scenes are establishing beats — a portal's
    // opening flare, a shield's forming shell — that should play once when the effect starts and never again while
    // it persists. Without this they re-fire on every retrigger and the effect strobes.
    public bool Once = false;
    // 158 emitters across 77 pack scenes LOOP by design — a tornado or a smoke ring is meant to run continuously.
    // Used as a one-shot layer that reads as a stutter: the ring emits again before the first has finished. This
    // forces every emitter in the instanced scene to a single burst instead.
    public bool SingleShot = false;

    // Has the duration been set BY HAND? If not, the call site's own timing wins — an effect should keep the
    // length it always had unless you deliberately change it. Inventing a default (0.9s) made short effects linger
    // and long ones cut out.
    public bool LifeSet = false;
    public bool Persistent = false;   // set by VfxPlay.Attach — the layer lives until its host frees it
    private float _yaw = 0f;   // per-copy facing set by the shape projector

    // A copy sized for the call site. Compositions are authored against one nominal radius in the lab, but the real
    // caller has its own — a spell's area stat, a bigger blast, a smaller foe. Everything that describes EXTENT scales
    // together; timings, counts and opacity deliberately do not.
    // An always-distinct copy. Scaled() deliberately returns `this` at scale 1 to avoid an allocation, which is safe
    // only for READ-ONLY use — anything that then writes to the result (a per-call Life or Persistent) would be
    // editing the stored composition itself, permanently, for every later play. Use this before any such write.
    public VfxRecipe Clone() => (VfxRecipe)MemberwiseClone();

    public VfxRecipe Scaled(float k)
    {
        if (Mathf.Abs(k - 1f) < 0.01f) return this;
        var r = (VfxRecipe)MemberwiseClone();
        r.Size = Size * k;
        r.ShapeR = ShapeR * k;
        r.ShapeH = ShapeH * k;
        r.YOff = YOff * k;
        return r;
    }


    public VfxRecipe(string name, Kind k) { Name = name; K = k; }

    // ---- shared asset loading. Godot only writes .godot/imported/ from the EDITOR, so a freshly copied texture
    // returns null until the project has been opened once. Fail soft and let the lab say so on screen rather than
    // throwing in the middle of a showcase. ----
    private static readonly Dictionary<string, Texture2D> _texCache = new();
    private static readonly Dictionary<string, Mesh> _meshCache = new();
    public static bool AnyMissing { get; private set; }
    public static string LastMissing = "";

    public static Texture2D Tex2D(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        if (_texCache.TryGetValue(path, out var t)) return t;
        t = ResourceLoader.Exists(path) ? GD.Load<Texture2D>(path) : null;
        if (t == null) { AnyMissing = true; LastMissing = path; }
        _texCache[path] = t;
        return t;
    }

    public static Mesh MeshRes(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        if (_meshCache.TryGetValue(path, out var m)) return m;
        m = ResourceLoader.Exists(path) ? GD.Load<Mesh>(path) : null;
        if (m == null) { AnyMissing = true; LastMissing = path; }
        _meshCache[path] = m;
        return m;
    }

    private StandardMaterial3D Mat(Color c, bool billboard)
    {
        var m = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = Additive ? BaseMaterial3D.BlendModeEnum.Add : BaseMaterial3D.BlendModeEnum.Mix,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            AlbedoColor = c,
            VertexColorUseAsAlbedo = false,
            AlbedoTexture = Tex2D(Tex),
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps,
        };
        if (billboard) { m.BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled; m.BillboardKeepScale = true; }
        // NOTE: flipbook frames are advanced by PARTICLE custom data, so a sheet on a plain MeshInstance3D shows the
        // WHOLE GRID at once rather than animating. That is why flipbooks are only ever used by FlipPuff/Burst below,
        // and why every other kind must be pointed at a single-frame texture.
        return m;
    }

    // Play this look once at `at`. `slotTint` is the element colour the slot wants.
    public void Play(Node3D parent, Vector3 at, Vector3 dir, Color slotTint)
    {
        if (Shape == 0) { PlayOne(parent, at, 0f, dir, slotTint, Size); return; }
        var pts = ShapePoints();
        float sz = AutoFit ? FitSize(pts.Count) : Size;
        foreach (var (off, yaw) in pts) PlayOne(parent, at + off, yaw, dir, slotTint, sz);
    }

    // even spacing around the chosen form. Yaw points each copy away from the centre when FaceOut is set.
    private List<(Vector3 off, float yaw)> ShapePoints()
    {
        var o = new List<(Vector3, float)>();
        int n = Mathf.Max(1, ShapeN);
        switch (Shape)
        {
            case 1:   // ring
                for (int i = 0; i < n; i++)
                {
                    float a = i / (float)n * Mathf.Tau;
                    o.Add((new Vector3(Mathf.Cos(a) * ShapeR, 0f, Mathf.Sin(a) * ShapeR), FaceOut ? a : 0f));
                }
                break;
            case 2:   // cylinder shell — rings stacked up the height
            {
                int rows = Mathf.Max(1, ShapeRows);
                for (int r = 0; r < rows; r++)
                {
                    float y = rows == 1 ? 0f : r / (float)(rows - 1) * ShapeH;
                    for (int i = 0; i < n; i++)
                    {
                        float a = (i + (r % 2) * 0.5f) / n * Mathf.Tau;   // stagger alternate rows so seams don't line up
                        o.Add((new Vector3(Mathf.Cos(a) * ShapeR, y, Mathf.Sin(a) * ShapeR), FaceOut ? a : 0f));
                    }
                }
                break;
            }
            case 3:   // sphere — fibonacci points, so they spread evenly instead of bunching at the poles
                for (int i = 0; i < n; i++)
                {
                    float k = (i + 0.5f) / n;
                    float phi = Mathf.Acos(1f - 2f * k);
                    float th = Mathf.Pi * (1f + Mathf.Sqrt(5f)) * i;
                    o.Add((new Vector3(Mathf.Sin(phi) * Mathf.Cos(th), Mathf.Cos(phi), Mathf.Sin(phi) * Mathf.Sin(th)) * ShapeR,
                           FaceOut ? th : 0f));
                }
                break;
            case 4:   // line
                for (int i = 0; i < n; i++)
                {
                    float t = n == 1 ? 0f : i / (float)(n - 1) * 2f - 1f;
                    o.Add((new Vector3(t * ShapeR, 0f, 0f), 0f));
                }
                break;
            case 5:   // dome — upper half of the sphere
                for (int i = 0; i < n; i++)
                {
                    float k = (i + 0.5f) / n;
                    float phi = Mathf.Acos(1f - k);            // 0..pi/2
                    float th = Mathf.Pi * (1f + Mathf.Sqrt(5f)) * i;
                    o.Add((new Vector3(Mathf.Sin(phi) * Mathf.Cos(th), Mathf.Cos(phi), Mathf.Sin(phi) * Mathf.Sin(th)) * ShapeR,
                           FaceOut ? th : 0f));
                }
                break;
            default: o.Add((Vector3.Zero, 0f)); break;
        }
        return o;
    }

    // the gap between neighbours, so copies just meet instead of leaving holes or piling up
    private float FitSize(int count)
    {
        int n = Mathf.Max(1, ShapeN);
        return Shape switch
        {
            1 or 2 => Mathf.Max(0.4f, Mathf.Tau * ShapeR / n * 1.35f),
            3 or 5 => Mathf.Max(0.4f, 4f * ShapeR / Mathf.Sqrt(Mathf.Max(1, count)) * 1.1f),
            4 => Mathf.Max(0.4f, 2f * ShapeR / Mathf.Max(1, n - 1) * 1.3f),
            _ => Size,
        };
    }

    private void PlayOne(Node3D parent, Vector3 at, float yaw, Vector3 dir, Color slotTint, float size)
    {
        float saved = Size; Size = size;
        try { PlayInner(parent, at, yaw, dir, slotTint); }
        finally { Size = saved; }
    }

    private void PlayInner(Node3D parent, Vector3 at, float yaw, Vector3 dir, Color slotTint)
    {
        var c = UseSlotTint ? slotTint : Tint;
        c = new Color(c.R, c.G, c.B, c.A * Alpha);
        _yaw = yaw;
        switch (K)
        {
            case Kind.Ring: PlayRing(parent, at, c); break;
            case Kind.Decal: PlayDecal(parent, at, c); break;
            case Kind.Puff: PlayPuff(parent, at, c); break;
            case Kind.Flash: PlayFlash(parent, at, c); break;
            case Kind.Burst: PlayBurst(parent, at, c); break;
            case Kind.FlipPuff: PlayFlipPuff(parent, at, c); break;
            case Kind.Dome: PlayDome(parent, at, c); break;
            case Kind.Column: PlayColumn(parent, at, c); break;
            case Kind.Orb: PlayOrb(parent, at, c); break;
            // an existing game effect as a layer. It parents itself wherever it normally does (usually Game.I),
            // so it is NOT cleaned up with the lab's stage — these are short-lived and self-freeing anyway.
            case Kind.GameFx: VfxGameFx.Find(Fx)?.Play?.Invoke(at, c, Mathf.Max(0.05f, Size / 4f)); break;
            case Kind.Scene:
                // Life is normally how long it EMITS. But a layer with a PINNED life (LifeSet — "L" in the lab) is
                // stating its whole on-screen budget, so pass fitBudget and let Spawn speed the scene up to fit.
                VfxScenes.Spawn(parent, Scene, at + Vector3.Up * YOff, Mathf.Max(0.05f, Size / 4f), c, RetintAmt,
                                Persistent ? 0f : Mathf.Max(0.05f, Life), SingleShot, Orient, _yaw, Alpha,
                                fitBudget: LifeSet && !Persistent, stripLights: Persistent);
                break;
        }
    }

    private MeshInstance3D Quad(Node3D parent, Vector3 at, Color c, float size, bool flat, bool billboard = false)
    {
        var mi = new MeshInstance3D
        {
            Mesh = MeshRes(MeshPath) ?? new QuadMesh { Size = new Vector2(size, size) },
            MaterialOverride = Mat(c, billboard),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        parent.AddChild(mi);
        mi.GlobalPosition = at;
        if (flat) mi.RotationDegrees = new Vector3(-90f, Spin, 0f);
        if (MeshPath != null) mi.Scale = Vector3.One * size;
        return mi;
    }

    private static void Fade(Node3D n, float life, Vector3 fromScale, Vector3 toScale)
    {
        n.Scale = fromScale;
        var tw = n.CreateTween(); tw.SetParallel(true);
        tw.TweenProperty(n, "scale", toScale, life).SetEase(Tween.EaseType.Out);
        tw.TweenProperty(n, "transparency", 1f, life);
        tw.SetParallel(false);
        tw.TweenCallback(Callable.From(() => { if (GodotObject.IsInstanceValid(n)) n.QueueFree(); }));
    }

    private void PlayRing(Node3D p, Vector3 at, Color c)
    {
        var mi = Quad(p, at + Vector3.Up * 0.08f, c, 1f, true);
        Fade(mi, Life, Vector3.One * (Size * 0.25f), Vector3.One * Size);
    }

    // A REAL Decal node, not a flat quad. This is the whole reason to use one: it PROJECTS down a box volume onto
    // whatever is under it, so a scorch mark wraps a slope, hugs a step and never z-fights or hovers the way a quad
    // laid on the terrain does. The pack effects all use Decal for their ground marks; copied their settings.
    private void PlayDecal(Node3D p, Vector3 at, Color c)
    {
        var tex = Tex2D(Tex);
        var d = new Decal
        {
            Size = new Vector3(Size, Mathf.Max(3f, Size * 0.8f), Size),   // Y is the PROJECTION DEPTH — too shallow and it misses sloped ground
            TextureAlbedo = tex,
            Modulate = c,
            AlbedoMix = 1f,
            UpperFade = 0.35f,
            LowerFade = 0.35f,
            DistanceFadeEnabled = true,
            DistanceFadeBegin = 60f,
            DistanceFadeLength = 25f,
        };
        // additive layers glow: feed the same texture to emission so cracks and embers read as hot
        if (Additive && tex != null) { d.TextureEmission = tex; d.EmissionEnergy = 2.2f; }
        p.AddChild(d);
        d.GlobalPosition = at + Vector3.Up * (d.Size.Y * 0.35f);   // sink the box so the ground sits inside it
        d.RotationDegrees = new Vector3(0f, Spin != 0f ? Spin : GD.Randf() * 360f, 0f);   // random yaw or a stamp never varies
        var start = d.Modulate;
        var tw = d.CreateTween();
        tw.TweenInterval(Mathf.Max(0.05f, Life));
        tw.TweenProperty(d, "modulate", new Color(start.R, start.G, start.B, 0f), 1.2f);
        tw.TweenCallback(Callable.From(() => { if (GodotObject.IsInstanceValid(d)) d.QueueFree(); }));
    }

    private void PlayPuff(Node3D p, Vector3 at, Color c)
    {
        for (int i = 0; i < Count; i++)
        {
            var mi = Quad(p, at + Vector3.Up * 0.7f, c, Size * 0.55f, false, billboard: true);
            var vel = new Vector3((float)GD.RandRange(-1.0, 1.0), (float)GD.RandRange(0.35, 1.2), (float)GD.RandRange(-1.0, 1.0))
                          .Normalized() * Size * (0.32f + GD.Randf() * 0.4f);
            mi.RotationDegrees = new Vector3(0, 0, GD.Randf() * 360f);
            var tw = mi.CreateTween(); tw.SetParallel(true);
            tw.TweenProperty(mi, "global_position", mi.GlobalPosition + vel, Life);
            tw.TweenProperty(mi, "scale", Vector3.One * (1.5f + GD.Randf()), Life);
            tw.TweenProperty(mi, "transparency", 1f, Life);
            tw.SetParallel(false);
            tw.TweenCallback(Callable.From(() => { if (GodotObject.IsInstanceValid(mi)) mi.QueueFree(); }));
        }
    }

    private void PlayFlash(Node3D p, Vector3 at, Color c)
    {
        var mi = Quad(p, at + Vector3.Up * 1.1f, c, Size, false, billboard: true);
        Fade(mi, Life, Vector3.One * 0.35f, Vector3.One * 1.5f);
    }

    private void PlayBurst(Node3D p, Vector3 at, Color c)
    {
        var tex = Tex2D(Tex);
        var quad = new QuadMesh { Size = new Vector2(Size * 0.16f, Size * 0.16f) };
        quad.Material = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = Additive ? BaseMaterial3D.BlendModeEnum.Add : BaseMaterial3D.BlendModeEnum.Mix,
            AlbedoTexture = tex, AlbedoColor = c,
            BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles,
            BillboardKeepScale = true,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            // NO MIPMAPS. A particle is a few pixels across, so a mipped white-blob-on-black texture averages to a
            // grey quad — and grey added over the scene is a visible square around every single mote.
            TextureFilter = BaseMaterial3D.TextureFilterEnum.Linear,
        };
        var g = new GpuParticles3D
        {
            Amount = Mathf.Max(1, Count), OneShot = true, Lifetime = Life, Explosiveness = 0.95f,
            DrawPass1 = quad, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            ProcessMaterial = new ParticleProcessMaterial
            {
                Direction = Vector3.Up, Spread = 70f,
                InitialVelocityMin = Size * 0.5f, InitialVelocityMax = Size * 1.1f,
                Gravity = new Vector3(0, -8f, 0), ScaleMin = 0.6f, ScaleMax = 1.4f, Color = c,
            },
        };
        p.AddChild(g);
        g.GlobalPosition = at + Vector3.Up * 0.6f;
        g.Emitting = true;
        var tw = g.CreateTween();
        tw.TweenInterval(Life * 2.2f + 0.4f);
        tw.TweenCallback(Callable.From(() => { if (GodotObject.IsInstanceValid(g)) g.QueueFree(); }));
    }

    // A flipbook sheet played PROPERLY: GPU particles, one frame-sequence per particle. Anything else and the sheet
    // renders as a static grid of little frames, which is what a smoke texture on a plain quad looks like.
    private void PlayFlipPuff(Node3D p, Vector3 at, Color c)
    {
        var quad = new QuadMesh { Size = new Vector2(Size * 0.6f, Size * 0.6f) };
        var qm = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = Additive ? BaseMaterial3D.BlendModeEnum.Add : BaseMaterial3D.BlendModeEnum.Mix,
            AlbedoTexture = Tex2D(Tex), AlbedoColor = c,
            BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles,
            BillboardKeepScale = true,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            TextureFilter = BaseMaterial3D.TextureFilterEnum.Linear,   // same reason as Burst — mips grey out a sheet frame
            ParticlesAnimHFrames = Mathf.Max(1, FlipH),
            ParticlesAnimVFrames = Mathf.Max(1, FlipV),
            ParticlesAnimLoop = false,
        };
        quad.Material = qm;
        int frames = Mathf.Max(1, FlipH * FlipV);
        var pm = new ParticleProcessMaterial
        {
            Direction = Vector3.Up, Spread = 55f,
            InitialVelocityMin = Size * 0.15f, InitialVelocityMax = Size * 0.45f,
            Gravity = new Vector3(0, 0.6f, 0),
            ScaleMin = 0.75f, ScaleMax = 1.5f, Color = c,
            // play the sheet exactly once across the particle's life
            AnimSpeedMin = frames / Mathf.Max(0.05f, Life),
            AnimSpeedMax = frames / Mathf.Max(0.05f, Life),
        };
        var g = new GpuParticles3D
        {
            Amount = Mathf.Max(1, Count), OneShot = true, Lifetime = Life, Explosiveness = 0.85f,
            DrawPass1 = quad, ProcessMaterial = pm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        p.AddChild(g);
        g.GlobalPosition = at + Vector3.Up * 0.8f;
        g.Emitting = true;
        var tw = g.CreateTween();
        tw.TweenInterval(Life * 2.2f + 0.4f);
        tw.TweenCallback(Callable.From(() => { if (GodotObject.IsInstanceValid(g)) g.QueueFree(); }));
    }

    private void PlayDome(Node3D p, Vector3 at, Color c)
    {
        var mi = new MeshInstance3D
        {
            Mesh = MeshRes(MeshPath) ?? new SphereMesh { Radius = 1f, Height = 2f, RadialSegments = 32, Rings = 16 },
            MaterialOverride = Mat(new Color(c.R, c.G, c.B, 0.5f), false),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        p.AddChild(mi);
        mi.GlobalPosition = at + Vector3.Up * Size * 0.55f;
        mi.Scale = Vector3.One * Size * 0.55f;
        var tw = mi.CreateTween();
        tw.TweenProperty(mi, "scale", Vector3.One * Size * 0.62f, Life * 0.5f).SetTrans(Tween.TransitionType.Sine);
        tw.TweenProperty(mi, "scale", Vector3.One * Size * 0.55f, Life * 0.5f).SetTrans(Tween.TransitionType.Sine);
        tw.TweenProperty(mi, "transparency", 1f, 0.4f);
        tw.TweenCallback(Callable.From(() => { if (GodotObject.IsInstanceValid(mi)) mi.QueueFree(); }));
    }

    private void PlayColumn(Node3D p, Vector3 at, Color c)
    {
        var mi = new MeshInstance3D
        {
            Mesh = MeshRes(MeshPath) ?? new CylinderMesh { TopRadius = Size * 0.30f, BottomRadius = Size * 0.42f, Height = Size * 1.6f, RadialSegments = 20 },
            MaterialOverride = Mat(c, false),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        p.AddChild(mi);
        mi.GlobalPosition = at + Vector3.Up * Size * 0.8f;
        if (MeshPath != null) mi.Scale = Vector3.One * Size * 0.5f;
        var tw = mi.CreateTween(); tw.SetParallel(true);
        tw.TweenProperty(mi, "rotation:y", Mathf.Tau * 1.2f, Life * 2f);
        tw.TweenProperty(mi, "transparency", 1f, Life * 2f).SetDelay(Life * 0.4f);
        tw.SetParallel(false);
        tw.TweenCallback(Callable.From(() => { if (GodotObject.IsInstanceValid(mi)) mi.QueueFree(); }));
    }

    private void PlayOrb(Node3D p, Vector3 at, Color c)
    {
        var mi = new MeshInstance3D
        {
            Mesh = MeshRes(MeshPath) ?? new SphereMesh { Radius = Size * 0.3f, Height = Size * 0.6f },
            MaterialOverride = Mat(c, false),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        p.AddChild(mi);
        mi.GlobalPosition = at + Vector3.Up * 1.2f;
        if (MeshPath != null) mi.Scale = Vector3.One * Size * 0.3f;
        Fade(mi, Life * 1.6f, mi.Scale, mi.Scale * 1.35f);
    }
}

// A PRESET is what the selector actually offers: an ordered STACK of layers with per-layer delays.
// Real effects are never one image — an impact is a flash, then a ring, then sparks, then a scorch mark that
// outlives all three. Offering a single texture per slot was the wrong unit, so this is the unit now.
public class VfxPreset
{
    public string Name;
    public readonly System.Collections.Generic.List<VfxRecipe> Layers = new();

    public VfxPreset(string name, params VfxRecipe[] layers) { Name = name; Layers.AddRange(layers); }

    public string Summary
    {
        get
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < Layers.Count; i++) { if (i > 0) sb.Append(" + "); sb.Append(Layers[i].K.ToString().ToLower()); }
            return sb.ToString();
        }
    }

    public void Play(Node3D parent, Vector3 at, Vector3 dir, Color tint)
    {
        foreach (var l in Layers)
        {
            if (l.Delay <= 0.001f) { l.Play(parent, at, dir, tint); continue; }
            // staggered beats: a SceneTreeTimer is enough here and dies with the tree if the lab exits mid-stack
            var lay = l;
            var t = parent.GetTree()?.CreateTimer(l.Delay);
            if (t == null) { lay.Play(parent, at, dir, tint); continue; }
            t.Timeout += () => { if (GodotObject.IsInstanceValid(parent)) lay.Play(parent, at, dir, tint); };
        }
    }
}
