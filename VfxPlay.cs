using Godot;
using System.Collections.Generic;

// VFX PLAY — the runtime side of the composer. Reads res://data/vfx_choices.json once and plays the authored
// compositions at the game's real call sites.
//
// The contract that makes this safe to sprinkle through Game.cs: if a slot has NO composition, Take() does nothing
// and returns false, so the original code runs exactly as it always did. Wiring a call site therefore changes
// nothing until a composition actually exists for it, and deleting a composition reverts that effect instantly.
//
// `keep` on a composition decides whether the ORIGINAL effect still plays underneath:
//   keep = true   → the original runs and the layers are added on top
//   keep = false  → the layers REPLACE the original
public static class VfxPlay
{
    private class Comp
    {
        public bool Keep = true;
        public int Scenes;                       // authored-scene layers — each is 1-15 nodes with its own emitters
        public readonly List<VfxRecipe> Layers = new();
    }

    // BUDGET CAP. Some call sites fan out: Living Bomb detonates once per stack and CHAINS through a crowd, so one
    // death can start dozens of copies of the same effect in a single frame. The pack's explosion scenes are up to
    // 10 emitters + 2 lights + 2 decals each, and thirty of those at once will drop the frame rate through the floor.
    // The 20th identical explosion adds nothing you can see, so cap how many copies of ONE slot may START per window.
    // Cheap texture stacks get a much higher ceiling; only scene-bearing compositions are held tight.
    private const int SceneBurstCap = 4, CheapBurstCap = 24;
    private const ulong BurstWindowMs = 150;
    private static readonly Dictionary<string, (ulong t, int n)> _burst = new();

    private static bool BudgetOk(string id, Comp c)
    {
        ulong now = Time.GetTicksMsec();
        int cap = c.Scenes > 0 ? SceneBurstCap : CheapBurstCap;
        if (_burst.TryGetValue(id, out var w) && now - w.t < BurstWindowMs)
        {
            if (w.n >= cap) return false;
            _burst[id] = (w.t, w.n + 1);
            return true;
        }
        _burst[id] = (now, 1);
        return true;
    }

    private const string Path = "res://data/vfx_choices.json";
    private static Dictionary<string, Comp> _comps;
    public static bool Enabled = true;   // dev kill-switch (`vfxlive off`) so the authored looks can be A/B'd in a real run
    // (LAB) Set while VfxLab replays a slot's BASE row. That row runs the REAL cast — DevCastFinisher/DevCastMod and the
    // entity previews all re-enter hooked call sites — so without this the authored layers play once from the hook and
    // again from the lab's own stack, and "current effect only" would still show them. Base means base.
    public static bool Suppress = false;

    private static void Load()
    {
        if (_comps != null) return;
        _comps = new Dictionary<string, Comp>();
        if (!FileAccess.FileExists(Path)) return;
        using var f = FileAccess.Open(Path, FileAccess.ModeFlags.Read);
        if (f == null) return;
        var parsed = Json.ParseString(f.GetAsText());
        if (parsed.VariantType != Variant.Type.Dictionary) return;
        foreach (var kv in (Godot.Collections.Dictionary)parsed)
        {
            if (kv.Value.VariantType != Variant.Type.Dictionary) continue;
            var d = (Godot.Collections.Dictionary)kv.Value;
            var c = new Comp { Keep = !d.ContainsKey("keep") || (bool)d["keep"] };
            if (d.ContainsKey("layers") && d["layers"].VariantType == Variant.Type.Array)
                foreach (var it in (Godot.Collections.Array)d["layers"])
                {
                    if (it.VariantType != Variant.Type.Dictionary) continue;
                    var ld = (Godot.Collections.Dictionary)it;
                    string ks = ld.ContainsKey("k") ? ld["k"].AsString() : "Flash";
                    if (!System.Enum.TryParse<VfxRecipe.Kind>(ks, out var kk)) kk = VfxRecipe.Kind.Flash;
                    string tex = ld.ContainsKey("t") ? ld["t"].AsString() : "";
                    string mp = ld.ContainsKey("m") ? ld["m"].AsString() : "";
                    c.Layers.Add(new VfxRecipe(tex.Length > 0 ? tex.Substring(tex.LastIndexOf('/') + 1) : "layer", kk)
                    {
                        Tex = tex.Length > 0 ? tex : null,
                        MeshPath = mp.Length > 0 ? mp : null,
                        Size = F(ld, "s", 4f), Life = F(ld, "l", 0.6f), Delay = F(ld, "d", 0f), Alpha = F(ld, "a", 1f),
                        Count = I(ld, "c", 8), LifeSet = B(ld, "ls"), Additive = !ld.ContainsKey("ad") || (bool)ld["ad"], FlipH = I(ld, "fh", 1), FlipV = I(ld, "fv", 1),
                        Fx = S(ld, "fx"), Scene = S(ld, "sc"),
                        RetintAmt = ld.ContainsKey("rt")
                            ? (ld["rt"].VariantType == Variant.Type.Bool ? ((bool)ld["rt"] ? 1f : 0f) : (float)ld["rt"]) : 0f,
                        Mute = B(ld, "mu"), Once = B(ld, "on"), SingleShot = B(ld, "ss"),
                        Orient = I(ld, "or", 0), YOff = F(ld, "yo", 0f),
                        Shape = I(ld, "sh", 0), ShapeN = I(ld, "sn", 8), ShapeR = F(ld, "sr", 6f),
                        ShapeH = F(ld, "shh", 4f), ShapeRows = I(ld, "srw", 1),
                        FaceOut = !ld.ContainsKey("fo") || (bool)ld["fo"], AutoFit = B(ld, "af"),
                    });
                }
            foreach (var l in c.Layers) if (l.K == VfxRecipe.Kind.Scene) c.Scenes++;
            _comps[kv.Key.AsString()] = c;
        }
        GD.Print($"[vfx] loaded {_comps.Count} authored compositions");
    }

    private static float F(Godot.Collections.Dictionary d, string k, float def) => d.ContainsKey(k) ? (float)d[k] : def;
    private static int I(Godot.Collections.Dictionary d, string k, int def) => d.ContainsKey(k) ? (int)d[k] : def;
    private static bool B(Godot.Collections.Dictionary d, string k) => d.ContainsKey(k) && (bool)d[k];
    private static string S(Godot.Collections.Dictionary d, string k)
    { if (!d.ContainsKey(k)) return null; var v = d[k].AsString(); return v.Length > 0 ? v : null; }

    // What each slot's composition was AUTHORED against, so a call site can pass its own radius and have the whole
    // stack scale to match. These mirror the base-effect sizes the lab previewed with — change one here only if the
    // lab's base preview for that slot changes too.
    private static readonly Dictionary<string, float> Nominal = new()
    {
        { "impact", 1.6f }, { "aoe_ring", 7f }, { "ember_burst", 3.2f }, { "blood", 3f },
        { "frost_shatter", 2.2f }, { "ground_crack", 4.5f }, { "sigil", 5.5f }, { "pollen", 3.2f },
        { "lightning", 3.5f }, { "wind", 3.5f }, { "fire_column", 2.2f }, { "air_column", 2.2f },
        { "pumpkin_smash", 1.4f }, { "fx_firewall", 5f }, { "shield_dome", 2.4f }, { "doom_cloud", 5f },
        // ENTITY slots. Without an entry here the size a call site passes is ignored entirely (scale 1), so a
        // Blizzard grown by Spell Area drew the same stack as a base one. These are the radii each stack is
        // authored against — change one only if that composition is re-authored at a different size.
        { "fx_fireball", 2f }, { "fx_ember_meteor", 5f }, { "fx_phoenix", 4f }, { "fx_blood_wave", 3f },
        { "fx_pentagram", 6f }, { "fx_moonshard", 2f }, { "fx_crescent", 2f }, { "fx_blizzard", 8f },
        { "fx_frost_wall", 5f }, { "fx_frost_elem", 2f }, { "fx_deep_freeze", 6f }, { "fx_wind_orb", 3f },
        { "fx_cyclone", 4f }, { "fx_gale_pad", 2f }, { "fx_thornling", 2f }, { "fx_seed_mine", 3f },
        { "fx_guardian", 2f }, { "fx_holy_pulse", 3f }, { "fx_faith_shield", 3f }, { "fx_doom_sigil", 5f },
        { "fx_effigy", 1.5f }, { "fx_arcane_nuke", 8f }, { "fx_arcane_unicorn", 2f }, { "fx_arcane_storm", 13f },
        { "fx_boss_rock", 2f }, { "fx_boss_mine", 4f }, { "fx_croc_bomb", 4f }, { "fx_arrow_volley", 7f },
        { "fx_haunt_bolt", 3f }, { "fx_pestilence", 4f }, { "fx_magnet", 1f }, { "fx_garden_portal", 3f },
        { "fx_firewall_eat", 1.3f }, { "fx_lance", 1f }, { "fx_lance_land", 4.5f }, { "fx_risen", 1.7f },
        // FAESKIP. Faelight + bounce are authored against the field radius (5); the nova against its blast radius,
        // which is that radius x1.3. The lab's previews spawn at exactly these sizes.
        { "fx_faeskip", 5f }, { "fx_faeskip_bounce", 5f }, { "fx_faeskip_nova", 6.5f }, { "fx_fae_boomerang", 2.5f }, { "fx_fae_guardian", 1.2f },
        { "fx_potion_speed", 1.2f }, { "fx_potion_mana", 1.2f }, { "fx_potion_health", 1.2f }, { "fx_arcane_bomb", 1.6f },
        // WORLD & SPECTACLE
        { "fx_haunt", 42f }, { "fx_boss_lair", 8f }, { "fx_boss_vortex", 8f }, { "fx_ritual", 6f },
        { "fx_chest", 1.5f }, { "fx_fairy", 1f }, { "fx_eclipse", 6f }, { "fx_eclipse_burst", 3f },
        { "fx_element_beam", 3f }, { "fx_arcane_vortex", 5f }, { "fx_arcane_rift", 4f },
        { "fx_air_mine", 1.5f }, { "fx_ember_trail", 2f }, { "fx_ember_death", 4f },
    };

    // Slot families that scale without needing a per-id entry:
    //   fin_ / mod_  — authored against SpellArea 1, so the call site passes the AREA MULTIPLIER (nominal 1).
    //   field_       — the call site passes the field's real RADIUS; the stacks are authored at radius 6.
    // Entity slots without an entry keep scale 1, which is what they have always done; do not change that fallback
    // or every fx_* that passes a real radius will suddenly jump in size.
    private const float FieldNominal = 6f;
    private static float FamilyNominal(string id)
        => id.StartsWith("fin_") || id.StartsWith("mod_") ? 1f
         : id.StartsWith("field_") ? FieldNominal
         : 0f;

    private static float ScaleFor(string id, float sizeAtCall)
    {
        if (sizeAtCall < 0f) return 1f;
        float nom = Nominal.TryGetValue(id, out var n) ? n : FamilyNominal(id);
        return nom > 0.01f
            ? Mathf.Clamp(sizeAtCall / nom, 0.15f, 8f)   // clamped: a stray radius must not spawn a kilometre of particles
            : 1f;
    }

    public static void Reload() { _comps = null; _burst.Clear(); _live.Clear(); Load(); }
    public static bool Has(string id) { Load(); return Enabled && !Suppress && _comps.TryGetValue(id, out var c) && c.Layers.Count > 0; }
    // (HARNESS) every authored slot id, so a scenario can sweep the whole pack — see the vfx_tracks scenario, which
    // fires all of them to force the light-strip path and prove no AnimationPlayer is left holding a dead track.
    public static System.Collections.Generic.List<string> AllIds()
    { Load(); var l = new System.Collections.Generic.List<string>(); if (_comps != null) foreach (var k in _comps.Keys) l.Add(k); return l; }

    // Play a slot's composition. Returns TRUE if it REPLACES the original effect, so a call site reads:
    //     if (VfxPlay.Take("impact", at, col)) return;
    //     …the original code…
    // `forceDur` overrides a layer's PINNED life (LifeSet). Normally a pinned life wins, because it is the author
    // stating the budget — but when the same cast can last a different length depending on an upgrade, gameplay has
    // to win. Tempest Heart is the case: the slam is a snap, unless it leaves a whirlwind grinding for 3s.
    public static bool Take(string id, Vector3 at, Color tint, float sizeAtCall = -1f, float dur = -1f, bool forceDur = false)
    {
        Load();
        if (!Enabled || Suppress || !_comps.TryGetValue(id, out var c) || c.Layers.Count == 0) return false;
        if (!BudgetOk(id, c)) return false;   // over budget: fall through to the original effect rather than nothing
        Fire(c, at, tint, ScaleFor(id, sizeAtCall), dur, forceDur);
        return !c.Keep;
    }

    // Additive only — for call sites that carry gameplay and must always run their own body.
    public static void Add(string id, Vector3 at, Color tint, float sizeAtCall = -1f, float dur = -1f)
    {
        Load();
        if (!Enabled || Suppress || !_comps.TryGetValue(id, out var c) || c.Layers.Count == 0) return;
        if (!BudgetOk(id, c)) return;
        Fire(c, at, tint, ScaleFor(id, sizeAtCall), dur);
    }

    // Does this slot's composition REPLACE the original, rather than layer over it?
    public static bool Replaces(string id)
    { Load(); return Enabled && !Suppress && _comps.TryGetValue(id, out var c) && c.Layers.Count > 0 && !c.Keep; }

    // ATTACH a composition to a moving, persistent thing — an enemy's ward, a field that has to follow its owner.
    // The layers are parented to `host` so they track it, and nothing self-frees: the caller frees the returned
    // holder when the state ends. Firing these as one-shots at a world position (which is what Take does) gave a
    // shield that neither persisted nor followed the foe wearing it.
    // Attached compositions are NOT one-shots — each lives until its host frees it, so they ACCUMULATE rather than
    // overlap. A Wildfire trail per dash or a flame per burning foe stacks into dozens of live particle scenes.
    private const int AttachCap = 8;
    private static readonly Dictionary<string, int> _live = new();

    public static Node3D Attach(string id, Node3D host, Color tint, float sizeAtCall = -1f)
    {
        Load();
        if (!Enabled || Suppress || host == null || !_comps.TryGetValue(id, out var c) || c.Layers.Count == 0) return null;
        _live.TryGetValue(id, out int liveNow);
        if (c.Scenes > 0 && liveNow >= AttachCap) return null;   // the 9th simultaneous copy is not worth the frame
        var holder = new Node3D { Name = "vfx_" + id };
        host.AddChild(holder);
        _live[id] = liveNow + 1;
        holder.TreeExited += () => { if (_live.TryGetValue(id, out int m)) _live[id] = Mathf.Max(0, m - 1); };
        float scale = ScaleFor(id, sizeAtCall);
        foreach (var l in c.Layers)
        {
            if (l.Mute) continue;
            var lay = l.Scaled(scale).Clone();   // always a copy: Persistent is a per-call flag, not part of the stored layer
            lay.Persistent = true;
            if (lay.Delay <= 0.001f) { lay.Play(holder, holder.GlobalPosition, Vector3.Forward, tint); continue; }
            var t = holder.GetTree()?.CreateTimer(lay.Delay);
            if (t == null) { lay.Play(holder, holder.GlobalPosition, Vector3.Forward, tint); continue; }
            t.Timeout += () => { if (GodotObject.IsInstanceValid(holder)) lay.Play(holder, holder.GlobalPosition, Vector3.Forward, tint); };
        }
        return holder;
    }

    // the "@hit" stack — what a spell leaves where it lands
    public static bool TakeHit(string id, Vector3 at, Color tint) => Take(id + "@hit", at, tint);
    public static void AddHit(string id, Vector3 at, Color tint) => Add(id + "@hit", at, tint);

    private static void Fire(Comp c, Vector3 at, Color tint, float scale = 1f, float dur = -1f, bool forceDur = false)
    {
        var parent = Game.I;
        if (parent == null) return;
        foreach (var l in c.Layers)
        {
            if (l.Mute) continue;
            var lay = l.Scaled(scale);   // scaled COPY — the stored composition is never mutated
            // the original effect's own duration wins unless this layer was tuned by hand
            // Scaled() returns `this` at scale 1, so the old `l.Scaled(1f)` guard here was a no-op and this line
            // permanently overwrote the STORED layer's Life with whatever the first caller happened to pass.
            if ((forceDur || !lay.LifeSet) && dur > 0f) { lay = lay.Clone(); lay.Life = dur; }
            if (lay.Delay <= 0.001f) { lay.Play(parent, at, Vector3.Forward, tint); continue; }
            var t = parent.GetTree()?.CreateTimer(lay.Delay);
            if (t == null) { lay.Play(parent, at, Vector3.Forward, tint); continue; }
            t.Timeout += () => { if (GodotObject.IsInstanceValid(parent)) lay.Play(parent, at, Vector3.Forward, tint); };
        }
    }
}
