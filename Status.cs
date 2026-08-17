using Godot;
using System;
using System.Collections.Generic;

// Status.cs — THE KEYWORD REGISTRY. One table, one entry per player-facing effect, and every surface that shows an
// effect reads it from here instead of hand-listing statuses:
//
//   · card / finisher / mod descriptions        — coloured keyword + hover definition panel (Hades-style)
//   · the foe nameplate                          — pip row, stack counts, health-bar overlays
//   · the ally roster + the self buff strip      — same glyphs, so a stunned ALLY and a stunned FOE read identically
//
// WHY A TABLE. These effects were each grown privately: Doom invented "draw it on the health bar", Ember invented
// "draw a count above the bar", and the pip row under the bar knew about exactly three of ~15 states. Nothing could
// enumerate them, so a missing tell was an absence nobody noticed. Here a missing tell is Slot.None in a column.
//
// TWO RULES, both load-bearing:
//   1. DEFINITIONS ARE GENERATED, NEVER RETYPED. Define() reads the same constants gameplay does, and Wild Magic's
//      outcome list is built from Player.WildWeights/WildNames. A keyword panel is a big surface for desc/code
//      drift, and this codebase has already had to fix that class of bug more than once.
//   2. READS MUST WORK ON A CLIENT PROXY. The nameplate draws on every machine. Enemy.SetRemoteStatus mirrors the
//      host's statuses into the very same fields, so reading the field is correct on both sides — but ONLY for the
//      statuses that have a StatusMask bit. `Synced=false` marks the ones that silently read false on a client.
//      That flag is documentation of a real gap, not a knob: see docs/ai/architecture/status-effects.md (F8).
//
// Durations are NOT available client-side (the mask carries presence only), so StatusRead.T is 0 there by design.

public enum StatusId
{
    // --- foe: control ladder (severity order — keep it) ---
    Slowed, Rooted, Stunned, Frozen,
    // --- foe: damage over time ---
    Bleeding, Burning, Poisoned,
    // --- foe: stacking mechanics ---
    Chilled, LivingBomb, Cursed,
    // --- foe: marks & banks ---
    Marked, Conduit, Doomed,
    // --- foe: behaviour ---
    Routed, Puppeted,
    // --- the dispenser (an event, not a state) ---
    WildMagic,
    // --- GLOSSARY-ONLY MECHANICS. Not states on anything: verbs and resources a card can name that a player has no
    // other way to look up. They render no pip and no body tint (Primary/Secondary = None), they exist purely so the
    // keyword hover can define them. Wild Magic already worked this way; these are the rest of the vocabulary.
    Fling, BloodStacks, Shatter, Combo, Weave, Execute, Doom,
    // --- ally ---
    Hasted, Warded, Blessed, Empowered, Immune, Venomed, Fervor, WindRush, Sanctuary,
}

public enum StatusCat { Control, Dot, Stack, Mark, Behaviour, Event, Buff, Debuff }

// WHERE an effect is allowed to draw. One primary per keyword — that is what makes the surfaces predictable.
public enum StatusSlot
{
    None,     // no representation yet (a gap, and visible as one)
    Pip,      // glyph row under the health bar        → BINARY states
    Plate,    // icon + count above the health bar     → STACKING effects
    Bar,      // occupies the health bar itself        → effects about the HEALTH POOL (Doom, Ward)
    Body,     // body tint / emissive on the model     → priority-ranked, mutually exclusive
    Attach,   // a world mesh on the body (ice block, ground ring)
    Chip,     // the local player's buff strip
}

public readonly struct StatusRead
{
    public readonly bool On;
    public readonly float Mag;   // stacks / magnitude (0 if not a stacking effect)
    public readonly float Max;   // what Mag is counting toward (0 if not applicable)
    public readonly float T;     // remaining seconds — 0 on a client proxy, which never receives durations
    public StatusRead(bool on, float mag = 0f, float max = 0f, float t = 0f) { On = on; Mag = mag; Max = max; T = t; }
    public static readonly StatusRead Off = new StatusRead(false);
}

public sealed class StatusDef
{
    public StatusId Id;
    public string Name;          // the word as it appears in card text and on hover
    public string Glyph;         // pip/plate glyph — keep it legible at ~6px in the HUD font
    public DamageType Col;       // keyword colour, so the word matches the effect's element everywhere
    public StatusCat Cat;
    public StatusSlot Primary, Secondary;
    public bool Synced;          // has a StatusMask bit → visible on a client. false = a real gap (F8).
    public Func<Enemy, StatusRead> ReadFoe;
    public Func<Player, StatusRead> ReadAlly;
    public Func<string> Define;  // built from live constants — see rule 1

    public Color Color => DamageTypes.Col(Col);
    public StatusRead Foe(Enemy e) => (ReadFoe != null && e != null && !e.Dead) ? ReadFoe(e) : StatusRead.Off;
    public StatusRead Ally(Player p) => (ReadAlly != null && p != null) ? ReadAlly(p) : StatusRead.Off;
}

public static class StatusReg
{
    private static StatusRead T(float t) => new StatusRead(t > 0f, 0f, 0f, t);
    private static StatusRead Stack(float mag, float max) => new StatusRead(mag > 0.5f, mag, max);

    public static readonly StatusDef[] All =
    {
        // ===== THE CONTROL LADDER (severity order). The four are deliberately distinct; see Enemy.StunT's comment
        // and the action gate in Enemy.Tick. Rooted still acts — that IS the keyword's whole point. =====
        new StatusDef {
            Id = StatusId.Slowed, Name = "Slowed", Glyph = "⇣", Col = DamageType.Frost,
            Cat = StatusCat.Control, Primary = StatusSlot.Pip, Secondary = StatusSlot.Body, Synced = true,
            ReadFoe = e => new StatusRead(e.SlowT > 0f, e.SlowT > 0f ? 1f - e.SlowMul : 0f, 1f, e.SlowT),
            Define = () => "Moves more slowly. Acts freely. Slows do not stack — the strongest one active wins.",
        },
        new StatusDef {
            Id = StatusId.Rooted, Name = "Rooted", Glyph = "⊗", Col = DamageType.Nature,
            Cat = StatusCat.Control, Primary = StatusSlot.Pip, Secondary = StatusSlot.Attach, Synced = true,
            ReadFoe = e => T(e.RootT),
            Define = () => "Held in place — but NOT disabled. A rooted foe still attacks and casts.",
        },
        new StatusDef {
            Id = StatusId.Stunned, Name = "Stunned", Glyph = "⚡", Col = DamageType.Arcane,
            Cat = StatusCat.Control, Primary = StatusSlot.Pip, Secondary = StatusSlot.Body, Synced = true,
            ReadFoe = e => T(e.StunT),
            Define = () => "Held in place AND unable to act — no attacks, no casts, no abilities.",
        },
        new StatusDef {
            Id = StatusId.Frozen, Name = "Frozen", Glyph = "❄", Col = DamageType.Frost,
            Cat = StatusCat.Control, Primary = StatusSlot.Pip, Secondary = StatusSlot.Attach, Synced = true,
            ReadFoe = e => T(e.FrozenT),
            Define = () => $"Stunned and encased in ice for {Enemy.FreezeBaseDur:0.#}s. A frozen foe can be SHATTERED for a burst of Frost damage.",
        },

        // ===== DAMAGE OVER TIME =====
        new StatusDef {
            Id = StatusId.Bleeding, Name = "Bleeding", Glyph = "◆", Col = DamageType.Blood,
            Cat = StatusCat.Dot, Primary = StatusSlot.Pip, Secondary = StatusSlot.Body, Synced = true,
            // Reports its REMAINING TIME against the stack cap so the pip can show how deep the wound is. A wound
            // that has been stacked to 10s looked exactly like a 1s scratch before this, which made Bloodletter's
            // whole stacking mechanic invisible. Duration is withheld on a client proxy — a client mirrors the
            // bleeding FLAG, not the timer, so a bar drawn from it would be a lie.
            ReadFoe = e => new StatusRead(e.Bleeding, 0f, e.Remote ? 0f : Enemy.BleedStackCap, e.Remote ? 0f : e.BleedRemaining),
            Define = () => $"Takes Blood damage over time. Bleeding foes flick crimson slashes as they move. Some sources DEEPEN a wound instead of refreshing it, up to {Mathf.RoundToInt(Enemy.BleedStackCap)}s.",
        },
        new StatusDef {
            Id = StatusId.Burning, Name = "Burning", Glyph = "\U0001f525", Col = DamageType.Ember,
            Cat = StatusCat.Stack, Primary = StatusSlot.Plate, Secondary = StatusSlot.Pip, Synced = true,
            ReadFoe = e => Stack(e.BurnStacks, e.LivingBombThreshold),
            Define = () => "Takes Ember damage over time. Burn stacks build toward LIVING BOMB.",
        },
        new StatusDef {
            Id = StatusId.Poisoned, Name = "Poisoned", Glyph = "☣", Col = DamageType.Nature,
            Cat = StatusCat.Dot, Primary = StatusSlot.Pip, Secondary = StatusSlot.None, Synced = true,
            ReadFoe = e => new StatusRead(e.IsPoisoned),
            Define = () => $"Takes Nature damage over time and moves at {Enemy.PoisonSlowMul * 100f:0}% speed. Poison STACKS — each application adds to the damage.",
        },

        // ===== STACKING MECHANICS =====
        new StatusDef {
            Id = StatusId.Chilled, Name = "Chilled", Glyph = "❄", Col = DamageType.Frost,
            Cat = StatusCat.Stack, Primary = StatusSlot.Plate, Secondary = StatusSlot.None, Synced = true,
            ReadFoe = e => e.Frozen ? StatusRead.Off : Stack(e.FreezeStacks, e.FreezeThreshold),
            Define = () => "Frost stacks. Fill the meter and the foe becomes FROZEN. Tougher foes need more stacks; stacks fade if you stop chilling.",
        },
        new StatusDef {
            Id = StatusId.LivingBomb, Name = "Living Bomb", Glyph = "\U0001f4a3", Col = DamageType.Ember,
            Cat = StatusCat.Stack, Primary = StatusSlot.Plate, Secondary = StatusSlot.None, Synced = true,
            ReadFoe = e => Stack(e.LivingBombStacks, 0f),
            Define = () => "Each full bar of BURNING detonates on the foe and leaves a Living Bomb stack. Stacks keep piling.",
        },
        new StatusDef {
            Id = StatusId.Cursed, Name = "Cursed", Glyph = "✠", Col = DamageType.Curse,
            Cat = StatusCat.Stack, Primary = StatusSlot.Plate, Secondary = StatusSlot.Body, Synced = true,
            ReadFoe = e => new StatusRead(e.Cursed, e.CurseStacks, 0f),
            Define = () => "Curse stacks. Crush them to detonate the stack for Curse damage; the first few stacks count almost fully, then taper.",
        },

        // ===== MARKS & BANKS =====
        new StatusDef {
            Id = StatusId.Marked, Name = "Marked", Glyph = "◎", Col = DamageType.Curse,
            Cat = StatusCat.Mark, Primary = StatusSlot.Pip, Secondary = StatusSlot.Attach, Synced = true,
            ReadFoe = e => new StatusRead(e.MarkT > 0f, e.MarkT > 0f ? e.MarkAmp : 0f, 0f, e.MarkT),
            Define = () => "Takes amplified damage from every source while the mark lasts.",
        },
        new StatusDef {
            Id = StatusId.Conduit, Name = "Conduit", Glyph = "✵", Col = DamageType.Arcane,
            Cat = StatusCat.Mark, Primary = StatusSlot.Pip, Secondary = StatusSlot.None, Synced = true,
            ReadFoe = e => new StatusRead(e.ArcaneMarked),
            Define = () => "Arcane chains and torrents seek out and arc through conduit-marked foes.",
        },
        new StatusDef {
            Id = StatusId.Doomed, Name = "Doomed", Glyph = "☠", Col = DamageType.Curse,
            Cat = StatusCat.Mark, Primary = StatusSlot.Bar, Secondary = StatusSlot.None, Synced = true,
            ReadFoe = e => new StatusRead(e.Doomed, e.DoomShownBank, e.MaxHp, e.DoomShownT),
            Define = () => $"Damage is BANKED instead of dealt, then detonates after {Enemy.DoomFuse:0.#}s — or the instant the bank would be lethal. "
                         + $"A detonation carries {Enemy.DoomSplashFrac * 100f:0}% of the blast to foes within {Enemy.DoomSplashRadius:0.#}u, up to {Enemy.DoomMaxGen} generations deep.",
        },

        // ===== BEHAVIOUR =====
        new StatusDef {
            Id = StatusId.Routed, Name = "Routed", Glyph = "»", Col = DamageType.Curse,
            Cat = StatusCat.Behaviour, Primary = StatusSlot.Pip, Secondary = StatusSlot.None, Synced = true,
            ReadFoe = e => T(e.RoutT),
            Define = () => "Breaks and flees in blind panic, away from the caster. Bosses never rout.",
        },
        new StatusDef {
            Id = StatusId.Puppeted, Name = "Puppeted", Glyph = "✥", Col = DamageType.Curse,
            Cat = StatusCat.Behaviour, Primary = StatusSlot.Pip, Secondary = StatusSlot.Body, Synced = true,
            ReadFoe = e => new StatusRead(e.PuppetShown),
            Define = () => $"Turned against its own. It keeps its own AI and attacks — only its target changes — and hits them for x{Enemy.PuppetDmgMul:0.#} its contact damage. Bosses are never puppeted.",
        },

        // ===== THE DISPENSER. Not a state on anything — an event that rolls one of the above. =====
        new StatusDef {
            Id = StatusId.WildMagic, Name = "Wild Magic", Glyph = "❈", Col = DamageType.Fae,
            Cat = StatusCat.Event, Primary = StatusSlot.None, Secondary = StatusSlot.None, Synced = true,
            Define = WildMagicText,
        },

        // ===== GLOSSARY-ONLY MECHANICS (no pip, no tint — hover definitions for words cards use) =====
        // Every one of these appears in shipped card text with no way for a player to find out what it means. The
        // matcher is case-sensitive on purpose ("capitalisation is the author's opt-in"), so the card strings are
        // capitalised to opt in alongside these entries.
        new StatusDef {
            Id = StatusId.Fling, Name = "Fling", Glyph = "↑", Col = DamageType.Wind,
            Cat = StatusCat.Event, Primary = StatusSlot.None, Secondary = StatusSlot.None, Synced = false,
            Define = () => "Throws a foe into the air. They are helpless while airborne and take falling damage on landing. Bosses and warded foes cannot be flung.",
        },
        new StatusDef {
            Id = StatusId.BloodStacks, Name = "Blood Stacks", Glyph = "◆", Col = DamageType.Blood,
            Cat = StatusCat.Event, Primary = StatusSlot.None, Secondary = StatusSlot.None, Synced = false,
            Define = () => "The Crimson witch's resource. Her spells cost health rather than mana, and banked Blood Stacks are spent on release to heal her back. Landing hits banks more; a full charge banks an extra.",
        },
        new StatusDef {
            Id = StatusId.Shatter, Name = "Shatter", Glyph = "❄", Col = DamageType.Frost,
            Cat = StatusCat.Event, Primary = StatusSlot.None, Secondary = StatusSlot.None, Synced = false,
            Define = () => "The payoff for Frozen. A heavy hit on a Frozen foe breaks the ice for a burst of bonus damage — and finishes one outright if it is low enough. Chilled builds toward Frozen; Frozen is what Shatters.",
        },
        new StatusDef {
            Id = StatusId.Combo, Name = "Combo", Glyph = "●", Col = DamageType.Arcane,
            Cat = StatusCat.Event, Primary = StatusSlot.None, Secondary = StatusSlot.None, Synced = false,
            Define = () => "A running count of hits landed without a long pause. It multiplies your damage as it climbs, charges your spell combos, and ticks your cantrips. Taking a hit that reaches your health breaks it.",
        },
        new StatusDef {
            Id = StatusId.Weave, Name = "Weave", Glyph = "✵", Col = DamageType.Arcane,
            Cat = StatusCat.Event, Primary = StatusSlot.None, Secondary = StatusSlot.None, Synced = false,
            Define = () => "Charge earned toward your next spell combo. Landing hits weaves it; casting the combo spends it. Faster weaving means more combos per fight.",
        },
        new StatusDef {
            Id = StatusId.Execute, Name = "Execute", Glyph = "☠", Col = DamageType.Curse,
            Cat = StatusCat.Event, Primary = StatusSlot.None, Secondary = StatusSlot.None, Synced = false,
            Define = () => "Kills a foe outright once it falls below a health threshold, instead of dealing damage. Bosses are immune — against them it becomes bonus damage.",
        },
        // DOOM, the RESOURCE — distinct from Doomed, the state. The whole Forsaken kit writes cards about "+Doom
        // applied", "seeds Doom", "detonates the Doom it passes", and none of those words could be looked up: the
        // registry only knew "Doomed", and the matcher demands the author's exact spelling. A player reading the
        // ability that is entirely ABOUT this resource had no way to find out what it was.
        new StatusDef {
            Id = StatusId.Doom, Name = "Doom", Glyph = "☠", Col = DamageType.Curse,
            Cat = StatusCat.Event, Primary = StatusSlot.None, Secondary = StatusSlot.None, Synced = false,
            Define = () => $"Curse damage BANKED on a foe instead of dealt. Each bank goes off on its own after {Enemy.DoomFuse:0.#}s — or the instant it would be lethal — "
                         + $"carrying {Enemy.DoomSplashFrac * 100f:0}% of the blast to foes within {Enemy.DoomSplashRadius:0.#}u. "
                         + "Applying more Doom adds a SEPARATE bank with its own timer; it never refreshes the one already ticking.",
        },

        // ===== ALLY-FACING =====
        new StatusDef {
            Id = StatusId.Hasted, Name = "Hasted", Glyph = "⇡", Col = DamageType.Fae,
            Cat = StatusCat.Buff, Primary = StatusSlot.Chip, Secondary = StatusSlot.None, Synced = false,
            ReadAlly = p => new StatusRead(p.HasteT > 0f, p.HasteMul, 0f, p.HasteT),
            Define = () => "Moves faster. Reaches your minions too. Haste does not stack — the strongest source wins.",
        },
        new StatusDef {
            Id = StatusId.Warded, Name = "Warded", Glyph = "❉", Col = DamageType.Fae,
            Cat = StatusCat.Buff, Primary = StatusSlot.Chip, Secondary = StatusSlot.None, Synced = false,
            ReadAlly = p => new StatusRead(p.ResistBonusT > 0f, p.ResistBonus, 0f, p.ResistBonusT),
            Define = () => "Takes reduced damage, ADDED on top of your own resistance. Does not stack — the strongest source wins.",
        },
        // (BULWARK SAINT) Standing in her sanctuary mends you and cuts the damage you take — and until this entry
        // existed that reduction was an invisible number with no pip, no chip and no way to know it was on. It only
        // ever reads while a sanctuary is actually under you, so a witch without the route never sees it.
        new StatusDef {
            Id = StatusId.Sanctuary, Name = "Sanctuary", Glyph = "⌂", Col = DamageType.Holy,
            Cat = StatusCat.Buff, Primary = StatusSlot.Chip, Secondary = StatusSlot.None, Synced = false,
            ReadAlly = p => new StatusRead(p.SanctuaryT > 0f, Player.SanctuaryResistPct, 0f, p.SanctuaryT),
            Define = () => $"Standing in a consecrated field. It mends you and cuts the damage you take by {Mathf.RoundToInt(Player.SanctuaryResistPct * 100f)}%, and lingers for a moment after you step out.",
        },
        new StatusDef {
            Id = StatusId.Blessed, Name = "Blessed", Glyph = "✝", Col = DamageType.Holy,
            Cat = StatusCat.Buff, Primary = StatusSlot.Chip, Secondary = StatusSlot.None, Synced = true,
            ReadAlly = p => T(p.BlessedT),
            Define = () => "All healing you receive is amplified, and negative effects are purged as fast as they land — Stunned, Rooted, Slowed, Venom. Reaches allies and their minions.",
        },
        new StatusDef {
            Id = StatusId.Empowered, Name = "Empowered", Glyph = "✦", Col = DamageType.Holy,
            Cat = StatusCat.Buff, Primary = StatusSlot.Chip, Secondary = StatusSlot.None, Synced = false,
            ReadAlly = p => new StatusRead(p.HolyEmpowerT > 0f, p.HolyEmpowerAmt, 0f, p.HolyEmpowerT),
            Define = () => "Deals bonus Holy damage for the duration.",
        },
        new StatusDef {
            Id = StatusId.Immune, Name = "Immune", Glyph = "◉", Col = DamageType.Holy,
            Cat = StatusCat.Buff, Primary = StatusSlot.Chip, Secondary = StatusSlot.None, Synced = true,
            ReadAlly = p => new StatusRead(p.FullyImmune),
            Define = () => "Untouchable. All incoming damage and crowd control is nullified.",
        },
        new StatusDef {
            Id = StatusId.Fervor, Name = "Ember Fervor", Glyph = "\U0001f525", Col = DamageType.Ember,
            Cat = StatusCat.Buff, Primary = StatusSlot.Chip, Secondary = StatusSlot.None, Synced = true,
            ReadAlly = p => T(p.EmberFervorT),
            Define = () => "Heightened crit chance and attack speed while it burns.",
        },
        new StatusDef {
            Id = StatusId.WindRush, Name = "Wind Rush", Glyph = "≫", Col = DamageType.Wind,
            Cat = StatusCat.Buff, Primary = StatusSlot.Chip, Secondary = StatusSlot.None, Synced = false,
            ReadAlly = p => T(p.WindZoneT),
            Define = () => "Standing in a wind area — greatly increased move speed. Lapses the moment you leave it.",
        },
        new StatusDef {
            Id = StatusId.Venomed, Name = "Venom", Glyph = "☠", Col = DamageType.Nature,
            Cat = StatusCat.Debuff, Primary = StatusSlot.Chip, Secondary = StatusSlot.None, Synced = true,
            ReadAlly = p => new StatusRead(p.VenomT > 0f, p.VenomDps, 0f, p.VenomT),
            Define = () => "Takes Nature damage over time. Blessed purges it outright.",
        },
    };

    private static readonly Dictionary<StatusId, StatusDef> _by = Build();
    private static Dictionary<StatusId, StatusDef> Build()
    {
        var d = new Dictionary<StatusId, StatusDef>();
        foreach (var s in All) d[s.Id] = s;
        return d;
    }
    public static StatusDef Get(StatusId id) => _by.TryGetValue(id, out var s) ? s : null;

    // Case-insensitive lookup by the displayed word — this is what card-text markup resolves against.
    public static StatusDef ByName(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        foreach (var s in All) if (string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)) return s;
        return null;
    }

    // Everything currently active on a foe that draws in `slot`, in table order (which is severity order for control).
    public static void FoeIn(Enemy e, StatusSlot slot, List<(StatusDef def, StatusRead read)> into)
    {
        into.Clear();
        if (e == null || e.Dead) return;
        foreach (var s in All)
        {
            if (s.Primary != slot && s.Secondary != slot) continue;
            var r = s.Foe(e);
            if (r.On) into.Add((s, r));
        }
    }

    public static void AllyIn(Player p, StatusSlot slot, List<(StatusDef def, StatusRead read)> into)
    {
        into.Clear();
        if (p == null) return;
        foreach (var s in All)
        {
            if (s.Primary != slot && s.Secondary != slot) continue;
            var r = s.Ally(p);
            if (r.On) into.Add((s, r));
        }
    }

    // Generated from the live roll table — see rule 1 at the top and Player.WildWeights/WildNames.
    private static string WildMagicText()
    {
        int total = 0;
        foreach (var w in Player.WildWeights) total += w;
        if (total <= 0 || Player.WildNames.Length != Player.WildWeights.Length)
            return "Applies a random effect to the foe.";
        var sb = new System.Text.StringBuilder("Applies ONE random effect to the foe. It is a GAMBLE — one outcome mends the foe instead:\n");
        int n = Math.Min(Player.WildNames.Length, Player.WildWeights.Length);
        for (int i = 0; i < n; i++)
            sb.Append($"  {Player.WildNames[i]} {Player.WildWeights[i] * 100f / total:0}%\n");
        return sb.ToString().TrimEnd();
    }
}
