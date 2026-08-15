using Godot;
using System.Collections.Generic;

// FairyRing.cs — the FAIRY RING finisher (DamageType.Fae). Summons a circle of fae guardians around the CASTER; each
// one connects with a single foe and winks out, with a chance to leave a random fae effect behind.
//
// It is equippable by ANY witch, which drives almost every decision here:
//
//  • IT OWNS ITS ORBS, the Fae witch does not. They hold no slot in Player._faeSlots, belong to no player batch, and
//    count toward neither MaxFaeGuardians nor the scalings that feed it (guardian damage rides S.MaxCharge; this rides
//    the finisher's own power). She can equip this and run her innate ring at full strength at the same time.
//  • IT SITS ON ITS OWN ORBIT ROW. For the Fae witch the row is chosen just OUTSIDE her live rows, so the circle reads
//    as one more ring on the outside instead of interpenetrating hers. For everyone else there is nothing to avoid, so
//    it takes the innermost row and orbits close.
//  • IT BUILDS ITS OWN NEAR-LIST. Player.FaeNear is only rebuilt inside the `if (FaeWitch)` branch of _Process, so an
//    Ember witch's orbs would read a permanently empty list and sail straight through the horde. One filtered list per
//    ring per frame, shared by all its orbs — the same shape as Player.RebuildFaeNear, and for the same reason: the
//    per-orb enemy-list copy is what cost 8-11 fps the first time around.
//
// Spell Area still scales the whole thing (the orbs read Caster.S.SpellArea themselves); RadiusMul is the finisher's
// OWN radius upgrade, kept separate so the two never double-apply.
public partial class FairyRing : Node3D
{
    public Player Caster;
    public int Count = 6;             // orbs per ring
    public int Rings = 1;             // Second Circle evolution adds a second, wider one
    public float Dmg = 10f;
    public float Dur = 6f;
    public float WildChance = 0.10f;
    public float RadiusMul = 1f;
    public int Row = 0;
    public int Rebirths = 0;          // Unending Revel: how many spent guardians the circle may replace
    public const int RebirthCeil = 18;

    // ---- MULTIPLAYER ----
    // A ghost is PURELY the picture. The caster owns every hit (Game.HurtCredit routes it host-authoritatively), so a
    // ghost's orbs are Remote — they ride the orbit and collide with nothing. What the ghost cannot do is work out WHEN
    // an orb should vanish, because that depends on collisions it never runs; so each spend is broadcast as it happens
    // rather than re-simulated. The alternative, streaming the ring per tick like Dance does, would be six or twelve
    // orbit positions a frame for a purely decorative circle.
    public bool Remote = false;
    public Node3D Host;               // ghost: orbit this ally's avatar instead of a Player
    public long OwnerPeer = 0;        // whose circle this is — the key for one-per-caster AND for routing spend events
    private Node3D Center => Remote ? Host : Caster;
    public static FairyRing GhostFor(long peer)
    {
        for (int i = 0; i < Live.Count; i++)
            if (Live[i] != null && GodotObject.IsInstanceValid(Live[i]) && Live[i].Remote && Live[i].OwnerPeer == peer) return Live[i];
        return null;
    }

    private int _rebirthLeft;
    private FaeBatch _batch;
    private readonly List<FaeGuardian> _orbs = new();
    public readonly List<Enemy> Near = new();

    // (BUDGET — see CLAUDE.md) a finisher fires on a combo cadence and each cast is up to 12 orbs, so the live count is
    // capped twice over: a caster's re-cast REPLACES their own circle rather than stacking, and the global list evicts
    // oldest-first. Four wardens spamming it can therefore never exceed MaxLive rings.
    private static readonly List<FairyRing> Live = new();
    public const int MaxLive = 6;

    public override void _Ready()
    {
        Live.RemoveAll(r => r == null || !GodotObject.IsInstanceValid(r));
        // one circle per caster — keyed by peer in MP so a ghost replaces the right ally's, not whichever came first
        for (int i = Live.Count - 1; i >= 0; i--)
            if (Live[i].Remote == Remote && (Remote ? Live[i].OwnerPeer == OwnerPeer : Live[i].Caster == Caster)) Live[i].Expire();
        while (Live.Count >= MaxLive) { Live[0].Expire(); Live.RemoveAt(0); }
        Live.Add(this);

        _rebirthLeft = Mathf.Min(Rebirths, RebirthCeil);
        _batch = new FaeBatch { Left = Dur, Max = Dur };
        for (int ring = 0; ring < Mathf.Max(1, Rings); ring++)
            for (int i = 0; i < Count; i++)
                SpawnOrb(i, Row + ring, 0f);
    }

    private void SpawnOrb(int slot, int row, float arm)
    {
        // THIS CIRCLE SPACES ITSELF. Her innate rows now widen as they go out (row 4 holds 14), so deriving an angle
        // from the slot index would spread six orbs across a fourteen-slot ring and bunch them. Count is the divisor.
        // Ring 1 is offset half a step so its orbs sit BETWEEN ring 0's rather than directly outside them.
        int ring = Mathf.Clamp(row - Row, 0, 1);
        float ang = (slot + (ring == 0 ? 0f : 0.5f)) / Mathf.Max(1, Count) * Mathf.Tau;
        var o = new FaeGuardian
        {
            AngleOverride = ang,
            Caster = Caster, Batch = _batch, Dmg = Dmg,
            Slot = slot, RowOverride = row,
            Remote = Remote, OrbitCenter = Remote ? Host : null,
            OneShot = true, WildChance = WildChance, RadiusMul = RadiusMul,
            // six orbs on a wide circle leave wide gaps — unlike Spell Area, a bigger ROW does not grow the orbs with
            // it, so the hit pad carries the difference and the circle still reads as solid.
            PadMul = 1.45f,
            NearOverride = Near, Ring = this, ArmDelay = arm,
        };
        Game.I.AddChild(o);
        _orbs.Add(o);
    }

    // (EVO Unending Revel) a guardian that connects is replaced, so the circle keeps dancing instead of thinning out.
    // Hard-capped: the budget is spent per rebirth and never refunded, so a big pack cannot turn one cast into a
    // permanent ring — and the replacement holds fire for a moment so it cannot re-strike the same foe on contact.
    public void OrbSpent(int slot, int row)
    {
        bool reborn = _rebirthLeft > 0 && _batch != null && _batch.Left > 0.4f;
        if (reborn) { _rebirthLeft--; SpawnOrb(slot, row, 0.35f); }
        // Tell the allies. Only a REAL ring ever gets here (a ghost's orbs run no collision), and a real ring only ever
        // exists on its own caster's machine, so this is always "my circle, my event".
        if (!Remote) Game.I?.NetMgr?.BroadcastFairyRingSpend(slot, row, reborn);
    }

    // ghost side: an ally's orb connected — wink out the matching one, and put it back if theirs was reborn
    public void GhostSpend(int slot, int row, bool reborn)
    {
        for (int i = _orbs.Count - 1; i >= 0; i--)
        {
            var o = _orbs[i];
            if (o == null || !GodotObject.IsInstanceValid(o)) { _orbs.RemoveAt(i); continue; }
            if (o.Slot != slot || o.RowOverride != row) continue;
            Game.I?.FaeImpact(o.GlobalPosition, Vector3.Up, 0.9f, false);
            _orbs.RemoveAt(i);
            o.QueueFree();
            break;
        }
        if (reborn) SpawnOrb(slot, row, 0.35f);
    }

    public void Expire() { if (_batch != null) _batch.Left = 0f; }

    public override void _Process(double delta)
    {
        var g = Game.I;
        if (g == null || !g.SimActive) return;
        var ctr = Center;
        if (ctr == null || !GodotObject.IsInstanceValid(ctr)) { Done(); return; }   // caster died / ally left

        _batch.Left -= (float)delta;
        if (_batch.Left <= 0f) { Done(); return; }

        for (int i = _orbs.Count - 1; i >= 0; i--)
            if (_orbs[i] == null || !GodotObject.IsInstanceValid(_orbs[i])) _orbs.RemoveAt(i);
        if (_orbs.Count == 0) { Done(); return; }   // every orb has connected — the circle is spent

        if (!Remote) RebuildNear();   // a ghost collides with nothing, so it needs no near-list at all
    }

    // One shared pass over the enemy list, mirroring Player.RebuildFaeNear (including the per-enemy radius in the
    // test, so a big foe is caught by the edge of the ring rather than only by its centre).
    private void RebuildNear()
    {
        Near.Clear();
        var g = Game.I;
        if (g == null || _orbs.Count == 0) return;
        float area = Caster.S != null ? Caster.S.SpellArea : 1f;
        float reach = (FaeGuardian.RowRadius(Row + Mathf.Max(1, Rings) - 1) * RadiusMul + FaeGuardian.HitPad * 1.45f) * area + 3f;
        var c = Caster.GlobalPosition;
        foreach (var e in g.Enemies)
        {
            if (e == null || e.Dead || !GodotObject.IsInstanceValid(e)) continue;
            float dx = e.GlobalPosition.X - c.X, dz = e.GlobalPosition.Z - c.Z;
            float rr = reach + e.Radius;
            if (dx * dx + dz * dz > rr * rr) continue;
            Near.Add(e);
        }
    }

    private void Done()
    {
        if (_batch != null) _batch.Left = 0f;   // the orbs free themselves off this shared clock on their next frame
        Live.Remove(this);
        QueueFree();
    }
}
