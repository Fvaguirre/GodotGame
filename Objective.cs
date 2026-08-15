using Godot;

// Objective.cs — the world's standing asks. TWO at a time, no timer, replaced individually as each is met. They exist
// to give the lull somewhere to point you: the breath stops the world hunting you, and these are what tell you where to
// spend it. Paid in souls + gold, making them the run's second soul faucet (Haunt kills are the first).
//
// The FAMILY split decides three separate things at once, which is why it's the only structural idea in here:
//
//   EXPLORE  — smash / open / rouse / rite / travel. Feasibility-gated: the generator reads live world state and will
//              not ask for five pumpkins when three are left. SHARED in co-op and paid to the whole coven, because
//              there is exactly one set of chests and effigies on the map — two wardens can't each open their own two.
//
//   COMBAT   — finisher damage / combo / flings / airtime / ult kills / kill counts. Calibration- or unlock-gated:
//              locked until the run has watched you do the thing enough to set a number you've already proven you can
//              hit, or until the enemy type in question can actually spawn. PERSONAL — your finisher, your combo, your
//              airtime — so each machine rolls, tracks and pays its own, with no syncing at all.
//
// Normally one of each. When the world has no feasible EXPLORE ask left, the second slot becomes a second personal
// COMBAT one rather than sitting empty.
public enum ObjKind
{
    // --- EXPLORE ---
    SmashPumpkins, OpenChests, ClaimEffigies, CompleteRite, CompleteShrine, Travel,
    // --- COMBAT --- (everything from KillCount on is combat; Family keys off this ordering)
    KillCount, KillType, KillMiniboss, KillSpecial,
    FinisherDamage, ComboPeak, Flings, Airtime, UltKills,
}

public enum ObjFamily { Explore, Combat }

public class Objective
{
    public ObjKind Kind;
    public float Goal = 1f, Prog = 0f;
    public int SoulPay, GoldPay;

    public FinType FinTarget;      // FinisherDamage only — migrates if you swap the finisher out
    public RiteType RiteType;      // CompleteRite  — the scattered ritual circles (Ward / Summon / Cleanse)
    public NerfKind ShrineKind;    // CompleteShrine — the single boss-nerfer shrine
    public int RiteId = 0;
    public string MobType = "";    // KillType / KillSpecial — the enemy type string it counts
    public string MobLabel = "";   // plural display name for that type

    public ObjFamily Family => Kind >= ObjKind.KillCount ? ObjFamily.Combat : ObjFamily.Explore;
    public bool Shared => Family == ObjFamily.Explore;
    public bool Done => Prog >= Goal - 0.0001f;
    public float Frac => Goal > 0f ? Mathf.Clamp(Prog / Goal, 0f, 1f) : 0f;

    public string Text => Kind switch
    {
        ObjKind.SmashPumpkins  => $"smash {Goal:0} pumpkins",
        ObjKind.OpenChests     => $"open {Goal:0} chests",
        ObjKind.ClaimEffigies  => $"rouse {Goal:0} effig{(Goal > 1.5f ? "ies" : "y")}",
        ObjKind.CompleteRite   => $"complete {(Goal > 1.5f ? $"{Goal:0} " : "a ")}{RitualCircle.KindName(RiteType)} rite{(Goal > 1.5f ? "s" : "")}",
        ObjKind.CompleteShrine => $"complete the {NerfShrine.KindName(ShrineKind)}",
        ObjKind.Travel         => $"range {Goal:0}u across the Grove",
        ObjKind.KillCount      => $"defeat {Goal:0} foes",
        ObjKind.KillType       => $"defeat {Goal:0} {MobLabel}",
        ObjKind.KillMiniboss   => $"defeat {Goal:0} miniboss{(Goal > 1.5f ? "es" : "")}",
        ObjKind.KillSpecial    => $"defeat a {MobLabel}",
        ObjKind.FinisherDamage => $"deal {Goal:0} damage with {FinMeta.Name(FinTarget)}",
        ObjKind.ComboPeak      => $"reach a {Goal:0}x combo",
        ObjKind.Flings         => $"fling {Goal:0} foes",
        ObjKind.Airtime        => $"spend {Goal:0}s airborne",
        ObjKind.UltKills       => $"kill {Goal:0} foes during your ult",
        _ => "—",
    };

    public string Readout => Kind switch
    {
        ObjKind.FinisherDamage => $"{Prog:0} / {Goal:0}",
        ObjKind.Airtime        => $"{Prog:0.0}s / {Goal:0}s",
        ObjKind.Travel         => $"{Prog:0}u / {Goal:0}u",
        ObjKind.ComboPeak      => $"best {Prog:0} / {Goal:0}",
        _ => $"{Prog:0} / {Goal:0}",
    };
}
