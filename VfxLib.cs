using Godot;
using System.Collections.Generic;
using System.Linq;

// VFX LIBRARY — the browsable index of every imported texture, plus what is known about each one.
// `VfxLab` uses this to let you pick ANY texture from ANY pack as a layer, rather than choosing between
// pre-authored stacks. Scanned from res:// at first use so adding assets needs no code change.
public static class VfxLib
{
    public class Entry
    {
        public string Pack;      // "davfx", "smoke", …
        public string File;      // "T_Crom_Flash_1_Trans.png"
        public string Path;      // full res:// path
        public int FlipH = 1, FlipV = 1;   // known sheet grid (1×1 = a still)
        public bool IsSheet => FlipH > 1 || FlipV > 1;
    }

    private static List<Entry> _all;
    private static List<string> _packs;

    // Sheets can't be detected reliably from the image, and getting this wrong renders the whole grid at
    // once instead of animating — so the grids are recorded here, measured off the contact sheets.
    private static readonly (string key, int h, int v)[] Sheets =
    {
        ("T_Smoke_flipbook_N7", 4, 4), ("T_VFX_Gas22", 4, 4), ("T_VFX_gas12", 4, 4),
        ("T_smoke_K97", 8, 8), ("T_wispy_smoke_K91", 8, 8), ("T_wispy_smoke_k3", 8, 8),
        ("T_smokex1_render_all_K0", 8, 8), ("T_smoke41_flipbook", 8, 8),
        ("T_fire_flipbook4_sm", 5, 5), ("T_plasma_flipbook02_sm", 5, 5),
        ("T_VFX_Smoke_4_alpha", 5, 4), ("T_splatter_subUV", 2, 2), ("T_Atlas_sparksa54", 2, 2),
        ("T_Crom_Flipbook_Shock_1", 8, 6), ("T_Crom_Flipbook_Shock_2", 8, 6),
        ("T_VFX_puff_animated1a", 5, 1),
    };

    public static List<Entry> All { get { Scan(); return _all; } }
    public static List<string> Packs { get { Scan(); return _packs; } }

    private static void Scan()
    {
        if (_all != null) return;
        _all = new List<Entry>();
        _packs = new List<string>();
        const string root = "res://assets/vfx/textures";
        var dir = DirAccess.Open(root);
        if (dir == null) { GD.PushWarning("[vfxlib] cannot open " + root); return; }
        foreach (var pack in dir.GetDirectories())
        {
            var pd = DirAccess.Open(root + "/" + pack);
            if (pd == null) continue;
            var seen = new HashSet<string>();
            foreach (var raw in pd.GetFiles())
            {
                // an exported build lists "foo.png.import"; the editor lists "foo.png". Normalise both.
                string f = raw.EndsWith(".import") ? raw.Substring(0, raw.Length - 7) : raw;
                string lower = f.ToLower();
                if (!lower.EndsWith(".png") && !lower.EndsWith(".jpg") && !lower.EndsWith(".jpeg") && !lower.EndsWith(".bmp")) continue;
                if (!seen.Add(f)) continue;
                var e = new Entry { Pack = pack, File = f, Path = root + "/" + pack + "/" + f };
                foreach (var (key, h, v) in Sheets)
                    if (f.StartsWith(key, System.StringComparison.OrdinalIgnoreCase)) { e.FlipH = h; e.FlipV = v; break; }
                _all.Add(e);
            }
            if (_all.Count > 0) _packs.Add(pack);
        }
        _packs.Sort();
        _all.Sort((a, b) => a.Pack == b.Pack ? string.CompareOrdinal(a.File, b.File) : string.CompareOrdinal(a.Pack, b.Pack));
    }

    public static Entry Find(string path)
    {
        Scan();
        foreach (var e in _all) if (e.Path == path) return e;
        return null;
    }
}

// THE AUTHORED EFFECT SCENES — the packs' own multi-emitter effects, imported whole.
//
// This is the thing worth having. A single one of these (VFX_Explosion_A) is ten GPUParticles3D emitters with
// curve-driven scale/alpha/velocity, a real Decal, an OmniLight3D, a particle collision box and an
// AnimationPlayer orchestrating the timing. Hand-built quad-and-tween layers cannot reach that, which is why
// they are the primary layer type now and VfxRecipe's own kinds are for cheap one-offs.
public static class VfxScenes
{
    public class Entry { public string Pack, File, Path; public string Label => File.Replace(".tscn", ""); }

    private static List<Entry> _all;
    private static List<string> _packs;
    private static readonly Dictionary<string, PackedScene> _cache = new();

    public static List<Entry> All { get { Scan(); return _all; } }
    public static List<string> Packs { get { Scan(); return _packs; } }

    private static void Scan()
    {
        if (_all != null) return;
        _all = new List<Entry>(); _packs = new List<string>();
        const string root = "res://assets/vfx/scenes";
        var dir = DirAccess.Open(root);
        if (dir == null) { GD.PushWarning("[vfxscenes] cannot open " + root); return; }
        foreach (var pack in dir.GetDirectories())
        {
            var pd = DirAccess.Open(root + "/" + pack);
            if (pd == null) continue;
            bool any = false;
            var seen = new HashSet<string>();
            foreach (var raw in pd.GetFiles())
            {
                string f = raw.EndsWith(".remap") ? raw.Substring(0, raw.Length - 6) : raw;
                if (!f.EndsWith(".tscn") || !seen.Add(f)) continue;
                _all.Add(new Entry { Pack = pack, File = f, Path = root + "/" + pack + "/" + f });
                any = true;
            }
            if (any) _packs.Add(pack);
        }
        _packs.Sort();
        _all.Sort((a, b) => a.Pack == b.Pack ? string.CompareOrdinal(a.File, b.File) : string.CompareOrdinal(a.Pack, b.Pack));
    }

    public static PackedScene Load(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        if (_cache.TryGetValue(path, out var ps)) return ps;
        ps = ResourceLoader.Exists(path) ? GD.Load<PackedScene>(path) : null;
        if (ps == null) GD.PushWarning("[vfxscenes] missing " + path);
        _cache[path] = ps;
        return ps;
    }

    // Instance one at a position. `scale` sizes the whole effect; `tint` re-colours every particle material it
    // owns UNIQUELY (materials are shared resources — without duplicating them, tinting one instance would recolour
    // every other effect using the same material). `life` is how long before it frees itself.
    // ---------------- INSTANCE POOL ----------------
    // Instantiating an authored scene is the single most expensive thing a blast does: a 6-layer pack effect is a deep
    // node tree plus a material/tree walk, and a Living Bomb cascade fires one PER BLAST PER FOE. Measured at 4K, that
    // (with the procedural fallback) put a whole-pack cascade at 143ms/frame with the GPU idling at 8ms — pure CPU.
    // So: recycle. Only instances that were spawned LIGHT-STRIPPED are pooled, which is deliberate —
    //   · a stripped instance has had nodes REMOVED, so it must never come back where lights were expected, and
    //   · the first few blasts of any effect keep their lights and take the untouched instantiate/free path,
    // meaning a single explosion still looks exactly as it did. Only the cascade overflow recycles, which is precisely
    // the case that was killing the frame. Reuse skips Instantiate, Retint, Fade and the light walks entirely.
    private static readonly Dictionary<string, Stack<Node3D>> _pool = new();
    private static int _pooled = 0;
    private const int PoolCap = 48;          // total parked instances across all keys — each one keeps its particle/mesh RIDs alive
    private const int PoolPerKey = 12;

    // Parked instances live OUTSIDE the scene tree, so nothing else will ever free them: without this the engine
    // reports a wall of "RID allocations were leaked at exit". That matters beyond tidiness — the log is what we grep
    // for real errors when judging a capture, and permanent noise in it hides the next genuine failure.
    public static void ClearPool()
    {
        foreach (var st in _pool.Values)
            while (st.Count > 0) { var n = st.Pop(); if (GodotObject.IsInstanceValid(n)) n.Free(); }
        _pool.Clear(); _pooled = 0;
    }

    private static string PoolKey(string path, int orient, float retintAmt, Color tint, float alpha, bool singleShot)
        => $"{path}|{orient}|{Mathf.RoundToInt(retintAmt * 100f)}|{tint.ToRgba32()}|{Mathf.RoundToInt(alpha * 100f)}|{singleShot}";

    // Park a finished instance instead of freeing it. Returns false if it could not be pooled (caller frees).
    private static bool Release(Node3D n)
    {
        if (!GodotObject.IsInstanceValid(n)) return false;
        if (n.GetMeta("vfx_pool_key", "").AsString() is not string key || key.Length == 0) return false;
        if (_pooled >= PoolCap) return false;
        if (!_pool.TryGetValue(key, out var st)) { st = new Stack<Node3D>(); _pool[key] = st; }
        if (st.Count >= PoolPerKey) return false;
        StopEmitting(n);
        n.GetParent()?.RemoveChild(n);
        st.Push(n); _pooled++;
        return true;
    }

    private static Node3D Rent(string key)
    {
        if (!_pool.TryGetValue(key, out var st)) return null;
        while (st.Count > 0)
        {
            var n = st.Pop(); _pooled--;
            if (GodotObject.IsInstanceValid(n)) return n;
        }
        return null;
    }

    public static Node3D Spawn(Node parent, string path, Vector3 at, float scale, Color tint, float retintAmt, float life, bool singleShot = false, int orient = 0, float yaw = 0f, float alpha = 1f, bool fitBudget = false, bool stripLights = false)
    {
        var ps = Load(path);
        if (ps == null || parent == null) return null;

        // Decide the light treatment up front — it is what makes an instance poolable, and it must be known before the
        // pool lookup. orient 3 adds a VfxFaceCam CHILD per spawn and fitBudget MULTIPLIES SpeedScale; both accumulate
        // on a reused node, so neither is ever pooled.
        bool wantStrip = stripLights || _vfxLights >= LightBudget;
        bool poolable = wantStrip && orient != 3 && !fitBudget && life > 0f;
        string key = poolable ? PoolKey(path, orient, retintAmt, tint, alpha, singleShot) : null;

        Node3D n = poolable ? Rent(key) : null;
        bool fresh = n == null;
        if (fresh)
        {
            if (ps.Instantiate() is not Node3D inst) return null;
            n = inst;
        }
        // RE-TINT BEFORE ENTERING THE TREE. This used to run ~50 lines further down, after AddChild — and that is what
        // made a re-tinted authored effect fall apart. AddChild starts the scene's autoplay AnimationPlayer, which
        // CACHES its track resolution, including the resolved material object behind every
        // `…:material_override:shader_parameter/x` track. Retint then swapped MaterialOverride for a duplicate, so the
        // animation went on driving the OLD material while the mesh rendered the NEW one — frozen at keyframe zero.
        // The effect did not lose its colour, it lost its ANIMATION: VFX_Explosion_C's stem, ground disc and shockwave
        // are AnimationPlayer-driven MeshInstance3Ds and simply stopped playing, while its GPU particles (which need
        // no animated material) carried on. That read as "tint it at all and most of the effect vanishes".
        // Retint needs no tree — only GlobalPosition below does — so doing it first costs nothing.
        if (fresh && retintAmt > 0.001f) Retint(n, tint, retintAmt);
        parent.AddChild(n);
        n.GlobalPosition = at;
        n.Scale = scale > 0f && Mathf.Abs(scale - 1f) > 0.01f ? Vector3.One * scale : Vector3.One;
        if (!fresh)
        {
            // Recycled: geometry, materials, tint, alpha and light-strip are all already baked in. Just re-aim it,
            // restart the emitters, and re-arm the stop/free timers. Density is NOT re-applied — Kick multiplies
            // Amount, so a second pass would shrink the effect away.
            if (orient == 4) n.RotationDegrees = new Vector3(0f, Mathf.RadToDeg(yaw), -90f);
            else if (orient == 1) n.RotationDegrees = new Vector3(-90f, Mathf.RadToDeg(yaw) + (yaw == 0f ? (float)GD.RandRange(0, 360) : 0f), 0f);
            else if (yaw != 0f) n.Rotation = new Vector3(0f, yaw, 0f);
            else if (orient == 2)
            {
                var rcam = n.GetViewport()?.GetCamera3D();
                n.Rotation = new Vector3(0f, rcam != null ? Mathf.Atan2(rcam.GlobalPosition.X - at.X, rcam.GlobalPosition.Z - at.Z) : 0f, 0f);
            }
            else n.Rotation = Vector3.Zero;
            float rlong = 0f;
            Kick(n, ref rlong, singleShot, applyDensity: false);
            ArmLifetime(n, life, rlong, false);
            return n;
        }
        // PLACEMENT. Authored effects are built standing upright around their own origin; a shockwave or sigil has to
        // be laid down, and some read best turned to camera. Applied here so it survives whatever the scene's own
        // AnimationPlayer does to its children.
        // orient 4 — STAND IT UP. Several pack effects are authored travelling along −X (VFX_Electric_strike's emitter
        // is literally `direction = Vector3(-1, 0, 0)`), so dropped in unrotated they lie sideways. A −90° roll about Z
        // maps local −X onto world +Y: the head stays at the spawn point and the tail rises straight up, which is what
        // an effect riding the TIP of a falling lance has to do.
        if (orient == 4) n.RotationDegrees = new Vector3(0f, Mathf.RadToDeg(yaw), -90f);
        else if (orient == 1) n.RotationDegrees = new Vector3(-90f, Mathf.RadToDeg(yaw) + (yaw == 0f ? (float)GD.RandRange(0, 360) : 0f), 0f);   // flat on the ground
        else if (yaw != 0f) n.Rotation = new Vector3(0f, yaw, 0f);                                       // turned out of the shape
        else if (orient == 2)
        {
            var cam = n.GetViewport()?.GetCamera3D();
            float camYaw = cam != null ? Mathf.Atan2(cam.GlobalPosition.X - at.X, cam.GlobalPosition.Z - at.Z) : 0f;
            n.Rotation = new Vector3(0f, camYaw, 0f);                                                       // face the camera ONCE, at spawn
        }
        else if (orient == 3) n.AddChild(new VfxFaceCam { Target = n });   // …and keep facing it, every frame
        // A PERSISTENT layer rides a player or a lingering entity for seconds, and several can be live at once
        // (a Wildfire trail per dash, a flame on every ember-marked foe). The pack's fire scenes ship 1-3 real
        // OmniLights each, and dynamic lights are the most expensive thing this renderer does at 4K — the game
        // already caps its OWN (DynLightCap). Authored decoration does not get to bypass that budget.
        // GLOBAL LIGHT BUDGET. Every pack explosion ships 2-4 real OmniLights, and a Living Bomb chaining through a
        // horde plays one per blast per foe — sixty-odd dynamic lights against a renderer whose own cap is 26. The
        // FIRST few keep their lights, so a single explosion looks right; everything on top of that runs unlit, which
        // is invisible in a cascade because the first blast is already lighting the scene.
        if (wantStrip) { StripLights(n); PruneDeadTracks(n, path); if (poolable) n.SetMeta("vfx_pool_key", key); }
        else
        {
            // The pack's big explosions ship their OmniLights with shadow_enabled = TRUE. A shadow-casting point
            // light renders the scene SIX times into a cubemap — on a half-second blast nobody can see the cast
            // shadows, and it is one of the most expensive things a frame can contain. Keep the light, drop the
            // shadow: same look, a fraction of the cost.
            NoLightShadows(n);
            int added = CountLights(n);
            if (added > 0) { _vfxLights += added; n.TreeExited += () => _vfxLights = Mathf.Max(0, _vfxLights - added); }
        }
        // (re-tint happens BEFORE AddChild now — see the note up there; do not move it back down here)
        // OPACITY. GeometryInstance3D.Transparency fades whatever material a node is wearing — Standard, Shader, a
        // particle draw pass, anything — so it is the one lever that works on an authored scene without knowing how
        // the artist built it. Folding alpha into the tint colour (which is what the texture kinds do) reaches none
        // of that, so a scene layer's alpha did nothing at all before this.
        if (alpha < 0.999f) Fade(n, Mathf.Clamp(alpha, 0f, 1f));
        // 52 of the 127 scenes are saved with `emitting = false` — they are ONE-SHOTS the artist expects the game to
        // fire, and 9 more have an AnimationPlayer with no autoplay. Instancing alone leaves those completely inert,
        // which is exactly the "nothing happens" case. Kick everything on, and take the real runtime from the
        // particles themselves rather than guessing.
        float longest = 0f;
        Kick(n, ref longest, singleShot, applyDensity: true);
        // LIFE is the EMISSION WINDOW, not the free time. Extending it to the scene's own longest particle (which is
        // what this used to do) makes a looping emitter run long past the effect that spawned it — a Haunt strike is
        // a third of a second and the lightning kept pouring. So: stop emitting at `life`, then let the particles
        // already in the air finish naturally, then free.
        // FIT-TO-BUDGET (a layer with its own pinned Life — "L" in the lab). `life` is normally only the EMISSION
        // window, so a scene whose particles outlive it hangs around for life + longest + tail: the Gale slam's
        // tornado ran 2.2s after an instantaneous punch. When a layer has explicitly pinned its duration, treat that
        // as the WHOLE budget and speed the emitters up to fit — this keeps the artist's shape and just plays it
        // faster, where trimming particle lifetimes would gut the effect.
        // Deliberately opt-in: applying it to every one-shot would also compress a nuke's 3s explosion to a blink.
        if (fitBudget && life > 0f && longest > life)
        {
            float k = Mathf.Clamp(longest / Mathf.Max(life, 0.05f), 1f, 6f);
            SetSpeed(n, k);
            longest /= k;
        }
        ArmLifetime(n, life, longest, fitBudget);
        return n;
    }

    // Stop emitting at `life` (the EMISSION window), then retire once the particles already in the air have finished.
    // Retire = back to the pool if this instance is poolable, otherwise the original QueueFree.
    private static void ArmLifetime(Node3D n, float life, float longest, bool fitBudget)
    {
        if (life <= 0f) return;
        var tree = n.GetTree(); if (tree == null) return;
        var stop = tree.CreateTimer(life);
        if (stop != null) stop.Timeout += () => { if (GodotObject.IsInstanceValid(n)) StopEmitting(n); };
        var end = tree.CreateTimer(Mathf.Max(0.2f, life + longest + (fitBudget ? 0.2f : 0.4f)));
        if (end != null) end.Timeout += () => { if (GodotObject.IsInstanceValid(n) && !Release(n)) n.QueueFree(); };
    }

    // run every emitter / animation in the tree faster, without touching what it looks like
    private static void SetSpeed(Node n, float k)
    {
        if (n is GpuParticles3D g) g.SpeedScale *= k;
        else if (n is CpuParticles3D cp) cp.SpeedScale *= k;
        else if (n is AnimationPlayer ap) ap.SpeedScale *= k;
        foreach (var ch in n.GetChildren()) SetSpeed(ch, k);
    }

    private const int LightBudget = 8;
    private static int _vfxLights = 0;

    private static int CountLights(Node n)
    {
        int k = (n is OmniLight3D || n is SpotLight3D) ? 1 : 0;
        foreach (var ch in n.GetChildren()) k += CountLights(ch);
        return k;
    }

    private static void NoLightShadows(Node n)
    {
        if (n is Light3D l) l.ShadowEnabled = false;
        foreach (var ch in n.GetChildren()) NoLightShadows(ch);
    }

    private static void StripLights(Node n)
    {
        foreach (var ch in n.GetChildren().ToArray()) StripLights(ch);
        // DETACH IMMEDIATELY, then queue the free. QueueFree alone is DEFERRED to the end of the frame, so the light
        // was still in the tree when PruneDeadTracks ran on the very next line — every 'OmniLight3D:light_energy'
        // track still resolved, nothing was pruned, and the node then died leaving the exact broken tracks the prune
        // exists to remove. That is why the log filled with "couldn't resolve track" despite the pruner being right
        // there. RemoveChild takes effect at once, so the resolution test below now sees the truth.
        if (n is OmniLight3D || n is SpotLight3D) { n.GetParent()?.RemoveChild(n); n.QueueFree(); }
    }

    // Stripping the lights leaves the pack's AnimationPlayers holding tracks that point at nodes we just freed
    // ('OmniLight3D:light_energy'), and Godot warns on every single Play() — dozens a second in a cascade, which
    // buries anything real in the log. So the stripped instance gets a PRUNED COPY of the animation library.
    //
    // It must be a copy: AnimationLibrary resources are SHARED between every instance of a PackedScene, so pruning in
    // place would also delete the light animation from the instances that KEPT their lights — the first few blasts,
    // the ones that are supposed to look right. Cached per scene+library, so this costs one pass per scene per run.
    private static readonly Dictionary<string, AnimationLibrary> _prunedLibs = new();
    private static void PruneDeadTracks(Node n, string path)
    {
        if (n is AnimationPlayer ap)
        {
            var root = ap.GetNodeOrNull(ap.RootNode);
            if (root != null)
                foreach (StringName libName in ap.GetAnimationLibraryList().ToArray())
                {
                    string key = $"{path}|{(string)libName}";
                    if (!_prunedLibs.TryGetValue(key, out var pruned))
                    {
                        var src = ap.GetAnimationLibrary(libName);
                        if (src == null) continue;
                        pruned = (AnimationLibrary)src.Duplicate(true);
                        foreach (StringName an in pruned.GetAnimationList())
                        {
                            var a = pruned.GetAnimation(an);
                            if (a == null) continue;
                            for (int i = a.GetTrackCount() - 1; i >= 0; i--)
                            {
                                // the exact condition Godot warns about — the track's target can't be resolved. Testing
                                // resolution rather than "is it a light" means this also cleans anything else the pack
                                // references and we removed.
                                var np = a.TrackGetPath(i);
                                if (root.GetNodeOrNull(new NodePath(np.ToString().Split(':')[0])) == null) a.RemoveTrack(i);
                            }
                        }
                        _prunedLibs[key] = pruned;
                    }
                    ap.RemoveAnimationLibrary(libName);
                    ap.AddAnimationLibrary(libName, pruned);
                }
        }
        foreach (var ch in n.GetChildren()) PruneDeadTracks(ch, path);
    }

    // close the tap but leave what is already in the air alone
    private static void StopEmitting(Node n)
    {
        if (n is GpuParticles3D g) g.Emitting = false;
        else if (n is CpuParticles3D cp) cp.Emitting = false;
        foreach (var ch in n.GetChildren()) StopEmitting(ch);
    }

    // start every emitter and animation in the instanced tree, and report the longest particle runtime found
    private static void Kick(Node n, ref float longest, bool singleShot, bool applyDensity)
    {
        float dens = applyDensity && Game.I != null ? Game.I.VfxDensity : 1f;   // recycled instances already carry it — re-applying would shrink Amount every reuse
        if (n is GpuParticles3D g)
        {
            longest = Mathf.Max(longest, (float)g.Lifetime);
            if (dens < 0.999f) g.Amount = Mathf.Max(1, Mathf.RoundToInt(g.Amount * dens));
            if (singleShot) g.OneShot = true;   // emit ONE burst; a looping emitter re-fires mid-effect and stutters
            g.Emitting = true;
            g.Restart();
        }
        else if (n is CpuParticles3D cp)
        {
            longest = Mathf.Max(longest, (float)cp.Lifetime);
            if (dens < 0.999f) cp.Amount = Mathf.Max(1, Mathf.RoundToInt(cp.Amount * dens));
            if (singleShot) cp.OneShot = true;
            cp.Emitting = true;
            cp.Restart();
        }
        else if (n is AnimationPlayer ap)
        {
            string want = ap.Autoplay;
            if (string.IsNullOrEmpty(want))
            {
                var list = ap.GetAnimationList();
                if (list.Length > 0) want = list[0];
            }
            if (!string.IsNullOrEmpty(want) && ap.HasAnimation(want))
            {
                longest = Mathf.Max(longest, (float)ap.GetAnimation(want).Length);
                ap.Play(want);
            }
        }
        foreach (var ch in n.GetChildren()) { var l = longest; Kick(ch, ref l, singleShot, applyDensity); longest = l; }
    }

    // RE-TINT, properly. The first version only knew about ParticleProcessMaterial.Color and a StandardMaterial3D
    // override, which is why it recoloured one emitter of a scene and left the rest alone: the pack effects get their
    // colour from SHADER UNIFORMS (Color, ColorParameter, Aura_Color, Fire_Color, …) and from particle COLOR RAMPS.
    // Uniform names are swept by pattern rather than hardcoded, so a shader we have not seen still re-tints.
    // `amt` blends 0..1 so a layer can be nudged toward the element instead of flatly replaced.
    // Hue-shift that KEEPS the original's intensity. These materials are HDR — the shield's gradient runs to 8.0 and
    // a decal modulates at 2.0 — so lerping toward a 0-1 element colour would crush the glow to a dull wash. Scale the
    // target by the source's magnitude instead, so only the hue moves.
    // Re-colour one value while keeping the SHAPE of the original.
    //
    // This used to scale the target colour by the source's max channel. That preserves brightness but throws away
    // SATURATION — and saturation is where an explosion keeps its detail. A white-hot core (0.1 saturated) and a
    // deep orange edge (0.95 saturated) can both have a max channel of 1.0, so they collapsed onto the SAME output
    // colour and the whole hot-core-to-cool-edge structure flattened into one smear. That is the detail loss.
    //
    // Instead: keep the source's own brightness AND saturation, and move only the HUE. A white-hot core stays
    // white-hot, a saturated edge becomes a saturated <element>, and every step between keeps its relative place —
    // so the effect re-colours without losing its internal contrast.
    private static Color TintKeepHdr(Color src, Color c, float amt)
    {
        float mx = Mathf.Max(src.R, Mathf.Max(src.G, src.B));
        if (mx <= 0.0001f) return src;                       // black stays black — it is the transparent end of a ramp
        float mn = Mathf.Min(src.R, Mathf.Min(src.G, src.B));
        float sat = (mx - mn) / mx;                          // 0 = white-hot, 1 = fully saturated
        // There used to be a cliff here — `if (amt >= 0.999f) sat = 1f;` — so that 100% meant "the element and nothing
        // else". Measured as a 0.99-vs-1.00 A/B in the arcane_nuke scenario, that is a straight downgrade: at 0.99 the
        // blast keeps its dark/bright striations and its white-hot streaks and reads SOLID; at 1.00 every stop goes
        // fully saturated, the striations flatten into one pale lavender, and because these layers are ADDITIVE the
        // brightness it throws away is opacity — the effect looks see-through. A near-white core is near-white because
        // it is hot, and forcing a hue onto it just makes it dimmer.
        // 100% now behaves like 99%: the element's hue, the source's own brightness AND saturation.
        float cmx = Mathf.Max(c.R, Mathf.Max(c.G, c.B));
        if (cmx <= 0.0001f) cmx = 1f;
        // the target hue normalised to 1, pulled back toward white by however UNSATURATED the source was,
        // then returned to the source's own brightness (HDR values above 1 survive intact)
        float tr = Mathf.Lerp(1f, c.R / cmx, sat) * mx;
        float tg = Mathf.Lerp(1f, c.G / cmx, sat) * mx;
        float tb = Mathf.Lerp(1f, c.B / cmx, sat) * mx;
        return new Color(Mathf.Lerp(src.R, tr, amt), Mathf.Lerp(src.G, tg, amt),
                         Mathf.Lerp(src.B, tb, amt), src.A);
    }

    private static void Fade(Node n, float alpha)
    {
        if (n is GeometryInstance3D gi) gi.Transparency = 1f - alpha;
        else if (n is OmniLight3D ol) ol.LightEnergy *= alpha;      // a fainter layer should light the world less too
        else if (n is SpotLight3D sl) sl.LightEnergy *= alpha;
        else if (n is Decal d) { var m = d.Modulate; d.Modulate = new Color(m.R, m.G, m.B, m.A * alpha); }
        foreach (var ch in n.GetChildren()) Fade(ch, alpha);
    }

    private static void Retint(Node n, Color c, float amt)
    {
        if (amt <= 0.001f) return;
        amt = Mathf.Clamp(amt, 0f, 1f);

        if (n is GpuParticles3D g)
        {
            if (g.ProcessMaterial is ParticleProcessMaterial pm)
            {
                var dup = (ParticleProcessMaterial)pm.Duplicate();
                dup.Color = TintKeepHdr(dup.Color, c, amt);
                dup.ColorRamp = TintRamp(dup.ColorRamp, c, amt);      // many emitters take colour from the ramp, not Color
                g.ProcessMaterial = dup;
            }
            TintDraw(g, c, amt);
        }
        else if (n is CpuParticles3D cp)
        {
            cp.Color = TintKeepHdr(cp.Color, c, amt);
            cp.ColorRamp = TintGradient(cp.ColorRamp, c, amt);
        }
        else if (n is OmniLight3D ol) ol.LightColor = ol.LightColor.Lerp(c, amt);   // lights are LDR — a plain lerp is right here
        else if (n is SpotLight3D sl) sl.LightColor = sl.LightColor.Lerp(c, amt);
        else if (n is Decal dc) dc.Modulate = TintKeepHdr(dc.Modulate, c, amt);
        else if (n is GeometryInstance3D gi) TintDraw(gi, c, amt);

        foreach (var ch in n.GetChildren()) Retint(ch, c, amt);
    }

    // every material a visual node can be wearing: the override, each surface override, and the mesh's own surfaces
    private static void TintDraw(GeometryInstance3D gi, Color c, float amt)
    {
        gi.MaterialOverride = TintMat(gi.MaterialOverride, c, amt);
        if (gi is MeshInstance3D mi)
        {
            for (int i = 0; i < mi.GetSurfaceOverrideMaterialCount(); i++)
            {
                var m = mi.GetSurfaceOverrideMaterial(i) ?? mi.Mesh?.SurfaceGetMaterial(i);
                var t = TintMat(m, c, amt);
                if (t != null) mi.SetSurfaceOverrideMaterial(i, t);
            }
        }
        else if (gi is GpuParticles3D g2)
        {
            // A particle's look lives on its draw-pass MESH material. Only DrawPasses of them exist — reading
            // DrawPass2/3/4 on a one-pass emitter is an out-of-bounds get_draw_pass_mesh() in the engine, and since
            // this runs on every retint of every layer it spat tens of thousands of errors per session.
            int passes = Mathf.Clamp(g2.DrawPasses, 0, 4);
            for (int i = 0; i < passes; i++)
            {
                var mesh = i == 0 ? g2.DrawPass1 : i == 1 ? g2.DrawPass2 : i == 2 ? g2.DrawPass3 : g2.DrawPass4;
                if (mesh == null) continue;
                // same reasoning as the material cache: the tinted mesh is identical every time, and duplicating
                // one per instance is the other half of what made a cascade hitch
                var mkey = (mesh.GetInstanceId(), c.ToRgba32(), Mathf.RoundToInt(amt * 255f));
                if (UseTintCache && _meshTintCache.TryGetValue(mkey, out var cached) && GodotObject.IsInstanceValid(cached))
                {
                    if (i == 0) g2.DrawPass1 = cached; else if (i == 1) g2.DrawPass2 = cached;
                    else if (i == 2) g2.DrawPass3 = cached; else g2.DrawPass4 = cached;
                    continue;
                }
                var dupMesh = (Mesh)mesh.Duplicate();
                for (int sfc = 0; sfc < dupMesh.GetSurfaceCount(); sfc++)
                {
                    var t = TintMat(dupMesh.SurfaceGetMaterial(sfc), c, amt);
                    if (t != null && dupMesh is ArrayMesh am) am.SurfaceSetMaterial(sfc, t);
                    else if (t != null && dupMesh is PrimitiveMesh pmz) pmz.Material = t;
                }
                if (UseTintCache)
                {
                    if (_meshTintCache.Count > 512) _meshTintCache.Clear();
                    _meshTintCache[mkey] = dupMesh;
                }
                if (i == 0) g2.DrawPass1 = dupMesh; else if (i == 1) g2.DrawPass2 = dupMesh;
                else if (i == 2) g2.DrawPass3 = dupMesh; else g2.DrawPass4 = dupMesh;
            }
        }
    }

    // Retinting DUPLICATES every material and draw-pass mesh an effect owns, walks its shader uniform list and
    // rebuilds its gradients — per instance. On a cascade that is the single most expensive thing here, and the
    // result is IDENTICAL every time for the same (material, colour, amount). Cache and share it: nothing mutates
    // a tinted material after creation, so one copy can serve every instance.
    private static readonly Dictionary<(ulong, uint, int), Material> _tintCache = new();
    private static readonly Dictionary<(ulong, uint, int), Mesh> _meshTintCache = new();
    // Both caches key on GetInstanceId() of the SOURCE resource. Godot reuses instance ids once a resource is freed,
    // so in principle a stale key could serve the wrong duplicate — but that was RULED OUT as the cause of the
    // re-tint corruption by bypassing both caches and re-running arcane_nuke (identical breakage). The real fault was
    // TintRamp nulling ColorRamp; see there. Left as a named flag because it is the first thing to flip if a
    // re-tinted effect ever renders as the wrong geometry again.
    private static readonly bool UseTintCache = true;   // static readonly, not const: a const folds and trips CS0162

    private static Material TintMat(Material m, Color c, float amt)
    {
        if (m == null) return null;
        var key = (m.GetInstanceId(), c.ToRgba32(), Mathf.RoundToInt(amt * 255f));
        if (UseTintCache && _tintCache.TryGetValue(key, out var hit) && GodotObject.IsInstanceValid(hit)) return hit;
        if (m is ShaderMaterial sm)
        {
            var dup = (ShaderMaterial)sm.Duplicate();
            var sh = dup.Shader;
            if (sh != null)
                foreach (var u in sh.GetShaderUniformList())
                {
                    var d = u.AsGodotDictionary();
                    if (!d.ContainsKey("name")) continue;
                    string name = d["name"].AsString();
                    string low = name.ToLower();
                    var cur = dup.GetShaderParameter(name);

                    // A GRADIENT parameter is a colour ramp by definition, whatever it is called — this is where the
                    // pack shields, auras and beams actually keep their colour, and skipping it was why re-tinting a
                    // blue hex shield did nothing at all.
                    if (cur.VariantType == Variant.Type.Object)
                    {
                        if (cur.Obj is GradientTexture1D g1 && g1.Gradient != null)
                        {
                            var gd = (GradientTexture1D)g1.Duplicate(true);
                            gd.Gradient = TintGradient(gd.Gradient, c, amt);
                            dup.SetShaderParameter(name, gd);
                        }
                        else if (cur.Obj is GradientTexture2D g2 && g2.Gradient != null)
                        {
                            var gd = (GradientTexture2D)g2.Duplicate(true);
                            gd.Gradient = TintGradient(gd.Gradient, c, amt);
                            dup.SetShaderParameter(name, gd);
                        }
                        continue;
                    }

                    if (!low.Contains("color") && !low.Contains("colour") && !low.Contains("tint")) continue;
                    if (cur.VariantType == Variant.Type.Color)
                        dup.SetShaderParameter(name, TintKeepHdr((Color)cur, c, amt));
                    else if (cur.VariantType == Variant.Type.Vector3)
                        dup.SetShaderParameter(name, ((Vector3)cur).Lerp(new Vector3(c.R, c.G, c.B), amt));
                    else if (cur.VariantType == Variant.Type.Vector4)
                    {
                        var v = (Vector4)cur;
                        dup.SetShaderParameter(name, new Vector4(
                            Mathf.Lerp(v.X, c.R, amt), Mathf.Lerp(v.Y, c.G, amt), Mathf.Lerp(v.Z, c.B, amt), v.W));
                    }
                }
            return Cache(key, dup);
        }
        if (m is BaseMaterial3D bm)
        {
            var dup = (BaseMaterial3D)bm.Duplicate();
            dup.AlbedoColor = TintKeepHdr(dup.AlbedoColor, c, amt);
            if (dup.EmissionEnabled) dup.Emission = TintKeepHdr(dup.Emission, c, amt);
            return Cache(key, dup);
        }
        return m;
    }

    // bounded so a long run with many tints cannot grow it without limit; a clear is cheap because the next
    // spawn simply rebuilds what it needs
    private static Material Cache((ulong, uint, int) key, Material m)
    {
        if (!UseTintCache) return m;
        if (_tintCache.Count > 512) _tintCache.Clear();
        _tintCache[key] = m;
        return m;
    }

    // THE RE-TINT KILLER. This used to be `return ramp as GradientTexture1D`, and the caller assigns the result
    // straight onto ParticleProcessMaterial.ColorRamp. Any ramp that is NOT a GradientTexture1D — a GradientTexture2D,
    // or the imported ImageTexture the authored packs actually ship — fell through that `as` as **null**, so tinting
    // an emitter by ANY amount above zero DELETED its colour ramp outright. The ramp carries the alpha curve as well
    // as the colour, so the particles stopped drawing entirely: a re-tinted pack explosion lost its fire billows,
    // its smoke and its ground disc, while the plain-mesh bits (debris spikes, spheres) survived untouched. That is
    // the "tint it anywhere and most of the effect vanishes" bug, and it hit every authored slot with rt > 0.
    // A ramp we cannot walk is now returned UNCHANGED — untinted beats deleted.
    private static Texture2D TintRamp(Texture2D ramp, Color c, float amt)
    {
        if (ramp is GradientTexture1D g1 && g1.Gradient != null)
        {
            var dup = (GradientTexture1D)g1.Duplicate(true);
            dup.Gradient = TintGradient(dup.Gradient, c, amt);
            return dup;
        }
        if (ramp is GradientTexture2D g2 && g2.Gradient != null)
        {
            var dup = (GradientTexture2D)g2.Duplicate(true);
            dup.Gradient = TintGradient(dup.Gradient, c, amt);
            return dup;
        }
        return ramp;
    }

    private static Gradient TintGradient(Gradient g, Color c, float amt)
    {
        if (g == null) return null;
        var dup = (Gradient)g.Duplicate();
        for (int i = 0; i < dup.GetPointCount(); i++)
        {
            dup.SetColor(i, TintKeepHdr(dup.GetColor(i), c, amt));
        }
        return dup;
    }

}

// Keeps a spawned scene turned to the camera EVERY FRAME (placement mode 3). Mode 2 aims it once at spawn, which is
// fine for a burst that is gone in half a second but wrong for anything that lingers — a portal hanging in the air
// for several seconds turns edge-on and vanishes as you walk around it. Rides as a child so it dies with its host.
public partial class VfxFaceCam : Node3D
{
    public Node3D Target;

    public override void _Process(double delta)
    {
        if (Target == null || !GodotObject.IsInstanceValid(Target)) { QueueFree(); return; }
        var cam = GetViewport()?.GetCamera3D();
        if (cam == null) return;
        var p = Target.GlobalPosition;
        Target.Rotation = new Vector3(0f, Mathf.Atan2(cam.GlobalPosition.X - p.X, cam.GlobalPosition.Z - p.Z), 0f);
    }
}
