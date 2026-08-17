using Godot;

// DamageType.cs — the element system spine. The DamageType enum is referenced everywhere (witch
// primaries/secondaries, bolts, finishers, enemy resistances). DamageTypes provides display Name()
// and Col() (the canonical per-element color used by VFX, models, popups, and HUD). Add an element
// here first if you need a genuinely new damage school; most new content reuses existing types.
// Fae is APPENDED deliberately: DamageType is cast to int and sent over the wire (BroadcastField carries it that
// way), so inserting in the middle would renumber every existing element and desync an older client.
public enum DamageType { Lunar, Arcane, Nature, Frost, Curse, Holy, Ember, Physical, Blood, Wind, Fae }

public static class DamageTypes
{
    // How many slots a per-element array needs. Computed as MAX VALUE + 1, not as the member count: the two are the
    // same only while the enum stays contiguous, and sizing by count would silently drop the top element the day
    // somebody gives a member an explicit value. Used by Player.ElemBonus and CasterProfile.
    public static readonly int Count = MaxValue() + 1;
    private static int MaxValue()
    {
        int mx = 0;
        foreach (DamageType t in System.Enum.GetValues(typeof(DamageType))) if ((int)t > mx) mx = (int)t;
        return mx;
    }

    public static string Name(DamageType t) => t.ToString();

    public static Color Col(DamageType t) => t switch {
        DamageType.Lunar    => new Color(0.91f, 0.89f, 1.00f),
        DamageType.Arcane   => new Color(0.52f, 0.24f, 0.98f),   // deep saturated violet (was a pale neon lavender that bloomed to white)
        DamageType.Nature   => new Color(0.37f, 0.89f, 0.60f),
        // (TONED) was (0.55, 0.85, 1.00). The neon came from the CHANNEL SPREAD, not the brightness: a 0.45 gap between
        // red and blue sits deep in electric-cyan territory, and every frost bolt, light, HUD pip and VFX tint in the
        // game inherits it. Narrowing the spread keeps it unmistakably ice while dropping the glow-stick quality.
        DamageType.Frost    => new Color(0.67f, 0.82f, 0.96f),
        DamageType.Curse    => new Color(0.82f, 0.36f, 0.90f),
        // (TONED) was (1.00, 0.93, 0.70) — the 0.30 spread down to blue is what read as acid yellow once emission
        // pushed it. Lifting blue turns it toward warm candlelight gold, which is the divine register anyway.
        DamageType.Holy     => new Color(0.99f, 0.93f, 0.78f),
        DamageType.Ember    => new Color(1.0f, 0.808f, 0.42f),
        DamageType.Physical => new Color(0.80f, 0.80f, 0.86f),
        DamageType.Blood    => new Color(0.78f, 0.07f, 0.12f),
        DamageType.Wind     => new Color(0.70f, 0.96f, 0.88f),
        DamageType.Fae      => new Color(1.00f, 0.74f, 0.90f),   // light ethereal pink — kept off pure white so it stays pink through bloom
        _ => Colors.White };

    // GLOW colour with a SATURATION FLOOR — for anything additive that has internal DETAIL to lose.
    //
    // Col() is tuned to survive bloom, and for most of the table it does. Lunar does not: (0.91, 0.89, 1.00) is
    // 0.11 saturated, and anything drawn in it additively, then bloomed, fuses into a featureless white disc. The
    // Lunar sigil is a crescent inside a ring with seven hanging pendants and every one of them vanished — the user's
    // report was simply "lunar is just a white circle". Arcane and Fae above already carry hand-tuned fixes for the
    // same hazard; this is that idea as a RULE instead of as per-entry folklore.
    //
    // Hue is untouched and value is untouched — only chroma is pushed up to the floor. Moonlight stays moonlight and
    // merely stops being white. A pure grey is returned unchanged: there is no hue there to preserve, and inventing
    // one would be a worse lie than the blob.
    // Use for emissive art with structure in it. NOT needed for a flat bolt or a light, where Col() is already right.
    public static Color Legible(Color c, float floor = 0.30f)
    {
        float mx = Mathf.Max(c.R, Mathf.Max(c.G, c.B));
        float mn = Mathf.Min(c.R, Mathf.Min(c.G, c.B));
        if (mx <= 0.0001f) return c;
        float sat = (mx - mn) / mx;
        if (sat >= floor || mx - mn <= 0.0001f) return c;
        // Push the darkest channel down to the floor and carry the middle channel along in proportion, which is what
        // keeps the hue exactly where it was instead of rotating it toward whichever channel happens to be lowest.
        float k = (mx * floor) / (mx - mn);
        return new Color(mx - (mx - c.R) * k, mx - (mx - c.G) * k, mx - (mx - c.B) * k, c.A);
    }

    // SURFACE colour: the same element identity, tuned for LIT GEOMETRY rather than for glow.
    //
    // Col() above has to survive bloom, so its values sit high and near their chroma ceiling. That is correct for an
    // additive bolt or a light — brightness there is literally opacity (see the arcane_nuke work) — but on a lit
    // surface the same value reads as neon plastic: Nature's (0.37, 0.89, 0.60) is a spring mint, not the sage a
    // forest witch should wear. The old toon ramp used to flatten these into bands and hid it; without it they are
    // shown raw. Deeper value, chroma eased off the ceiling, hue unchanged so the element still reads at a glance.
    //
    // Use this for anything the LIGHTING touches — robes, props, shrine stone, a projectile's solid core. Keep Col()
    // for emission, lights, HUD text and damage popups; swapping those to Surface() makes effects thin and text dim.
    public static Color Surface(DamageType t) => t switch {
        DamageType.Lunar    => new Color(0.62f, 0.63f, 0.82f),   // moonstone
        DamageType.Arcane   => new Color(0.42f, 0.24f, 0.68f),   // deep amethyst
        DamageType.Nature   => new Color(0.28f, 0.50f, 0.34f),   // dark sage forest
        DamageType.Frost    => new Color(0.44f, 0.64f, 0.78f),   // glacier slate
        DamageType.Curse    => new Color(0.54f, 0.30f, 0.60f),   // dusk orchid
        DamageType.Holy     => new Color(0.86f, 0.76f, 0.52f),   // warm parchment
        DamageType.Ember    => new Color(0.80f, 0.50f, 0.26f),   // forge ember
        DamageType.Physical => new Color(0.58f, 0.58f, 0.64f),   // pewter
        DamageType.Blood    => new Color(0.48f, 0.12f, 0.15f),   // dried crimson
        DamageType.Wind     => new Color(0.55f, 0.74f, 0.70f),   // sea glass
        DamageType.Fae      => new Color(0.80f, 0.55f, 0.70f),   // dusty rose
        _ => new Color(0.62f, 0.62f, 0.66f) };

    // The same treatment for a colour that ISN'T an element — shrine theme colours, ambient motes. Keeps the hue,
    // drops the value, and eases the chroma back off its ceiling, so one rule governs every softened surface rather
    // than a second hand-picked table drifting out of step with the one above.
    public static Color Soften(Color c, float amt = 1f)
    {
        float mx = Mathf.Max(c.R, Mathf.Max(c.G, c.B));
        if (mx <= 0.0001f) return c;
        float mn = Mathf.Min(c.R, Mathf.Min(c.G, c.B));
        float sat = (mx - mn) / mx;
        float v2 = mx * Mathf.Lerp(1f, 0.66f, amt);
        float k = sat > 0.0001f ? Mathf.Lerp(1f, 0.84f, amt) : 0f;   // how much of the hue's own chroma to keep
        return new Color(Mathf.Lerp(1f, c.R / mx, k) * v2,
                         Mathf.Lerp(1f, c.G / mx, k) * v2,
                         Mathf.Lerp(1f, c.B / mx, k) * v2, c.A);
    }
}
