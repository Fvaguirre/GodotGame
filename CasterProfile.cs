using Godot;

// (MP DAMAGE PROFILE) The host simulates every enemy, so every status tick, detonation and shatter resolves on the
// host's machine — but the NUMBERS those resolutions need belong to whoever cast the thing. Host-side code used to
// reach for `Game.I.Player`, which on the host is the HOST'S witch, so a client's element cards, curse profile, Doom
// spread and frost profile were all silently replaced by the host's. This is the per-peer mirror that fixes that:
// each client publishes its damage-relevant stats a few times a second, the host keeps one of these per peer, and
// anything resolving somebody else's damage looks the profile up by owner peer instead of grabbing the local witch.
//
// Deliberately a flat value snapshot, not a Player reference: the host has no Player object for a remote ally and
// never will (clients own their own avatars). Everything here is a plain readable number so it can ride one float[].
public class CasterProfile
{
    // what nothing-is-known looks like. Handing this back for an unknown peer is the whole point — the old code
    // fell back to the host's witch, which is exactly the bug.
    public static readonly CasterProfile Neutral = new CasterProfile();

    // ---- element / ladder cards ----
    public int Element = -1;             // (int)Player.WitchDamage; -1 = none. Kept for the legacy wire slot only.
    public float ElementBonus = 0f;      // her NATIVE element's bonus. Legacy wire slot; ElemBonus is the truth.
    public bool NightAffinity = false;   // Lunar passive: lunar damage waxes at night
    // PER-ELEMENT scaling, mirroring Player.ElemBonus. This is what makes an off-element investment real: the host
    // resolves a client's damage through DmgMul below, so if only the native bonus rode the wire then every
    // "Borrowed <element>" card would be a placebo — it would be WRITTEN locally and never READ by the thing that
    // actually multiplies damage.
    public float[] ElemBonus = new float[DamageTypes.Count];

    // ---- Forsaken: curse + Doom ----
    public int CurseBonusType = (int)DamageType.Curse;
    public int CurseBonusType2 = -1;     // Cursebrand's second type (-1 = none)
    public float CurseBonusMul = 1.5f;
    public float DoomSpreadMul = 1f;
    public float DoomSplashBonus = 0f;
    public float DoomSpreadRadius = 5f;
    public int MaxLinks = 6;             // how many neighbours one blast seeds

    // ---- Frost ----
    public float ShatterPowerMul = 1f;
    public float ShatterBurstDmg = 24f;
    public float ShatterFreezeStacks = 1f;
    public bool ShatterCascade = false;
    public float FreezeThreshMul = 1f;
    public float FrostDurBonus = 0f;
    public bool DeepWinter = false;
    public float SpellArea = 1f;         // her AoE cards — the shatter splash scales off it

    // ---- the effigy doll (a share of everything you do elsewhere banks on its host) ----
    public bool EffigyActive = false;
    public float EffigyShare = 0f;
    public int EffigyTgtNetId = 0;

    // The one multiplier `Enemy.Hurt` owes the attacker: their element ladder, and the Lunar night bonus. Kept here so
    // there is a single expression of it and the host can apply the CASTER's, not its own.
    public float DmgMul(DamageType t)
    {
        int i = (int)t;
        float m = 1f + ((i >= 0 && i < ElemBonus.Length) ? ElemBonus[i] : 0f);
        if (NightAffinity && t == DamageType.Lunar && Game.I != null && Game.I.IsNight) m *= 1.3f;
        return m;
    }

    // Refresh from a live witch. Called on the owning machine (once a frame for the local witch, and again just
    // before publishing) — never allocates, so it is safe on the hot path.
    public void CaptureFrom(Player p)
    {
        if (p == null) { Reset(); return; }
        Element = (int)p.WitchDamage;
        ElementBonus = p.ElementBonus;   // legacy slot: her native bonus, so an older peer still reads something sane
        for (int i = 0; i < ElemBonus.Length; i++) ElemBonus[i] = (i < p.ElemBonus.Length) ? p.ElemBonus[i] : 0f;
        NightAffinity = p.NightAffinity;
        CurseBonusType = (int)p.CurseBonusType;
        CurseBonusType2 = p.CurseBonusType2;
        CurseBonusMul = p.CurseBonusMul;
        DoomSpreadMul = p.DoomSpreadMul();
        DoomSplashBonus = p.DoomSplashBonus;
        DoomSpreadRadius = p.DoomSpreadRadius;
        MaxLinks = p.MaxLinks;
        ShatterPowerMul = p.ShatterPowerMul;
        ShatterBurstDmg = p.ShatterBurstDmg();
        ShatterFreezeStacks = p.ShatterFreezeStacks;
        ShatterCascade = p.ShatterCascade;
        FreezeThreshMul = p.FreezeThreshMul;
        FrostDurBonus = p.FrostDurBonus;
        DeepWinter = p.DeepWinter;
        SpellArea = p.S != null ? p.S.SpellArea : 1f;
        bool eff = p.EffigyT > 0f && p.EffigyTgt != null && !p.EffigyTgt.Dead && GodotObject.IsInstanceValid(p.EffigyTgt);
        EffigyActive = eff;
        EffigyShare = eff ? p.EffigyShare : 0f;
        EffigyTgtNetId = eff ? p.EffigyTgt.NetId : 0;
    }

    private void Reset()
    {
        Element = -1; ElementBonus = 0f; NightAffinity = false;
        System.Array.Clear(ElemBonus, 0, ElemBonus.Length);
        CurseBonusType = (int)DamageType.Curse; CurseBonusType2 = -1; CurseBonusMul = 1.5f;
        DoomSpreadMul = 1f; DoomSplashBonus = 0f; DoomSpreadRadius = 5f; MaxLinks = 6;
        ShatterPowerMul = 1f; ShatterBurstDmg = 24f; ShatterFreezeStacks = 1f; ShatterCascade = false;
        FreezeThreshMul = 1f; FrostDurBonus = 0f; DeepWinter = false; SpellArea = 1f;
        EffigyActive = false; EffigyShare = 0f; EffigyTgtNetId = 0;
    }

    // The ORIGINAL 21 slots. Their meaning is frozen: an older peer unpacking a newer packet must still read these
    // correctly, so nothing may ever be inserted before this point — only appended after it.
    public const int LegacySlots = 21;
    // …and the per-element block appended after them. Slots therefore GREW; see Unpack for why that is safe.
    public static readonly int Slots = LegacySlots + DamageTypes.Count;

    // one float[] so it rides a single RPC. Order is load-bearing — keep Pack and Unpack in step.
    public float[] Pack()
    {
        var a = new float[Slots];
        a[0] = Element; a[1] = ElementBonus; a[2] = NightAffinity ? 1f : 0f;
        a[3] = CurseBonusType; a[4] = CurseBonusType2; a[5] = CurseBonusMul;
        a[6] = DoomSpreadMul; a[7] = DoomSplashBonus; a[8] = DoomSpreadRadius; a[9] = MaxLinks;
        a[10] = ShatterPowerMul; a[11] = ShatterBurstDmg; a[12] = ShatterFreezeStacks; a[13] = ShatterCascade ? 1f : 0f;
        a[14] = FreezeThreshMul; a[15] = FrostDurBonus; a[16] = DeepWinter ? 1f : 0f;
        a[17] = EffigyActive ? 1f : 0f; a[18] = EffigyShare; a[19] = EffigyTgtNetId; a[20] = SpellArea;
        for (int i = 0; i < ElemBonus.Length && LegacySlots + i < a.Length; i++) a[LegacySlots + i] = ElemBonus[i];
        return a;
    }

    // LENGTH-TOLERANT ON PURPOSE. This used to be `if (a.Length < Slots) return;` — a hard reject. Growing the packet
    // with that guard in place would make an older peer silently DROP every profile update forever and keep resolving
    // a stale one, with no error anywhere: the worst possible failure for a wire change. Now the legacy block is the
    // only hard requirement, and anything beyond it is read if present and left at default if not. A short packet
    // (older sender) still lands its native bonus through the legacy slot below.
    public void Unpack(float[] a)
    {
        if (a == null || a.Length < LegacySlots) return;
        Element = Mathf.RoundToInt(a[0]); ElementBonus = a[1]; NightAffinity = a[2] > 0.5f;
        CurseBonusType = Mathf.RoundToInt(a[3]); CurseBonusType2 = Mathf.RoundToInt(a[4]); CurseBonusMul = a[5];
        DoomSpreadMul = a[6]; DoomSplashBonus = a[7]; DoomSpreadRadius = a[8]; MaxLinks = Mathf.RoundToInt(a[9]);
        ShatterPowerMul = a[10]; ShatterBurstDmg = a[11]; ShatterFreezeStacks = a[12]; ShatterCascade = a[13] > 0.5f;
        FreezeThreshMul = a[14]; FrostDurBonus = a[15]; DeepWinter = a[16] > 0.5f;
        EffigyActive = a[17] > 0.5f; EffigyShare = a[18]; EffigyTgtNetId = Mathf.RoundToInt(a[19]); SpellArea = a[20];
        // Per-element block. Absent from an older sender's packet, in which case we fall back to the legacy pair so
        // her NATIVE element still scales — the off-element slots simply stay 0, which is exactly what that peer means.
        // Copy AS MANY element slots as the sender actually sent. An earlier version demanded the whole block and
        // fell back to the legacy pair otherwise, which is tolerant at exactly one boundary: it survives 21 -> 32 and
        // then throws away a perfectly readable packet the first time an element is APPENDED to the enum — which is
        // the documented way to grow it (Fae was appended). Partial is the normal case across versions, not an error.
        System.Array.Clear(ElemBonus, 0, ElemBonus.Length);
        int have = Mathf.Min(ElemBonus.Length, a.Length - LegacySlots);
        if (have > 0) for (int i = 0; i < have; i++) ElemBonus[i] = a[LegacySlots + i];
        else if (Element >= 0 && Element < ElemBonus.Length) ElemBonus[Element] = ElementBonus;   // pre-array sender
    }
}
