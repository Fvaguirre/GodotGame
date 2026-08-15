using Godot;
using System.Collections.Generic;

// THE GAME'S OWN EFFECTS, as addable layers.
//
// "How far do we go — just textures on top of each other, or on top of another effect?" This is the answer:
// a layer can be a TEXTURE or any of the effects the game already ships. So an impact can be built as
// [flash texture] + [the real frost-shatter] + [the real ground sigil] + [sparks], each with its own delay.
//
// That is the sensible ceiling for a dev tool. Beyond it you are writing a node-graph editor, and the win
// over "stack of layers, each delayed" stops paying for the complexity.
public static class VfxGameFx
{
    public class Fx
    {
        public string Id, Label;
        public System.Action<Vector3, Color, float> Play;   // (position, element colour, scale)
    }

    private static List<Fx> _all;

    public static List<Fx> All
    {
        get
        {
            if (_all != null) return _all;
            _all = new List<Fx>();
            void A(string id, string label, System.Action<Vector3, Color, float> p) => _all.Add(new Fx { Id = id, Label = label, Play = p });
            Game G() => Game.I;

            // Every one of these is an existing Spawn* the game already uses somewhere. `s` scales the effect so a
            // layer can be tuned in the stack like any other.
            A("poof", "spawn poof", (at, c, s) => G()?.SpawnPoof(at, net: false));
            A("dust", "movement dust", (at, c, s) => G()?.SpawnDust(at, Vector3.Forward));
            A("impact", "impact burst", (at, c, s) => G()?.SpawnImpactBurst(at + Vector3.Up * 1.1f, Vector3.Up, c, 1.6f * s));
            A("ring", "AoE ring", (at, c, s) => G()?.VfxRing(at, c, 7f * s, 0.5f));
            A("sigil", "ground sigil", (at, c, s) => G()?.SpawnGroundSigil(at, 5.5f * s, c, net: false));
            A("sigil_linger", "sigil (lingering)", (at, c, s) => G()?.SpawnGroundSigilLinger(at, 5.5f * s, c, 1.5f, net: false));
            A("ember", "ember burst", (at, c, s) => G()?.SpawnEmberBurst(at + Vector3.Up, 3.2f * s, net: false));
            A("blood", "blood mist", (at, c, s) => G()?.SpawnBloodMist(at + Vector3.Up, 3f * s, net: false));
            A("frost_shatter", "frost shatter", (at, c, s) => G()?.SpawnFrostShatter(at + Vector3.Up * 1.2f, 2.2f * s));
            A("frost_form", "frost form", (at, c, s) => G()?.SpawnFrostForm(at, 2.5f * s));
            A("bramble", "bramble burst", (at, c, s) => G()?.SpawnBrambleBurst(at, 1.4f * s, 8, net: false));
            A("bramble_patch", "bramble patch", (at, c, s) => G()?.SpawnBramblePatch(at, 4f * s, 1.6f, net: false));
            A("spikes", "ground spikes", (at, c, s) => G()?.SpawnGroundSpikes(at, 4f * s, 8, c, 1.4f, net: false));
            A("molten", "molten eruption", (at, c, s) => G()?.SpawnMoltenEruption(at, 4.5f * s, net: false));
            A("pillar", "light pillar", (at, c, s) => G()?.SpawnLightPillar(at, c, 2.2f * s, 7f, 1.2f, net: false));
            A("air_column", "air column", (at, c, s) => G()?.SpawnAirColumn(at, 2.2f * s, 6f, 1.3f, net: false));
            A("burn_mark", "burn mark", (at, c, s) => G()?.SpawnBurnMark(at, c, 3f * s, 1.6f, net: false));
            A("pollen", "pollen motes", (at, c, s) => G()?.SpawnPollen(at, 3.2f * s, c, 16, 0.9f, net: false));
            A("meadow", "meadow bloom", (at, c, s) => G()?.SpawnMeadow(at, 3.5f * s, c, 1.6f, net: false));
            A("downdraft", "downdraft", (at, c, s) => G()?.SpawnDowndraft(at, 3.5f * s, c));
            A("blood_column", "blood column", (at, c, s) => G()?.SpawnBloodColumn(at, c));
            A("rot", "rot bubbles", (at, c, s) => G()?.SpawnRotBubbles(at, 4f * s, c));
            A("arcane_rupture", "arcane rupture", (at, c, s) => G()?.SpawnArcaneRupture(at + Vector3.Up * 0.4f, 3.5f * s));
            A("wind_puff", "wind puff", (at, c, s) => G()?.SpawnWindPuff(at));
            A("flame_cone", "flame cone", (at, c, s) => G()?.SpawnFlameCone(at + Vector3.Up, Vector3.Forward, 8f * s, c));
            A("scythe", "scythe arc", (at, c, s) => G()?.SpawnScytheVfx(at, Vector3.Forward, 3.5f * s, c));
            A("holy_sweep", "holy sweep", (at, c, s) => G()?.SpawnHolySweep(at + Vector3.Up, Vector3.Forward, 8f * s, 3f));
            A("blight", "blight flower", (at, c, s) => G()?.SpawnBlightFlower(at, c, 1.8f, net: false));
            return _all;
        }
    }

    public static Fx Find(string id)
    {
        foreach (var e in All) if (e.Id == id) return e;
        return null;
    }
}
