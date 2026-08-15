using Godot;

// Potion.cs — the flask pickups a witch knocks loose from a slain foe. One class, three brews, because they differ
// only in colour, garnish and what they do on pickup:
//   Speed  — winged green flask, x2 move speed for a spell
//   Mana   — blue flask ringed with sigils, INFINITE mana for a spell
//   Health — red flask with a cross, restores half your max health instantly
// Host spawns + detects the pickup; the EFFECT runs on the machine of whoever grabbed it, so in co-op the boon lands
// on the right warden. Plumbing mirrors Magnet.cs — copy that pair when adding another world pickup.
public enum PotionKind { Speed, Mana, Health }

public partial class Potion : Node3D
{
    public PotionKind Kind = PotionKind.Speed;
    public int NetId = 0;
    public bool Remote = false;
    public const float Radius = 2.4f;      // walk within this → grab it

    public const float SpeedMul = 2.0f, SpeedDur = 12f;
    public const float ManaDur = 6f;       // seconds of unlimited mana — 10s was ~15-20 free charged casts now that
                                           // a charged release is a flat 0.5 with no refunds, i.e. mana is a real cost again
    public const float HealFrac = 0.5f;    // fraction of MAX health restored

    private float _t;
    private Node3D _spin, _wingL, _wingR, _ring;

    public static Color ColorOf(PotionKind k) => k switch
    {
        PotionKind.Mana => new Color(0.36f, 0.62f, 1f),
        PotionKind.Health => new Color(1f, 0.32f, 0.38f),
        _ => new Color(0.55f, 1f, 0.85f),
    };

    public static string NameOf(PotionKind k) => k switch
    {
        PotionKind.Mana => "AZURE DRAUGHT",
        PotionKind.Health => "CRIMSON DRAUGHT",
        _ => "WINGED DRAUGHT",
    };

    public override void _Ready()
    {
        var brew = ColorOf(Kind);
        var glass = brew.Lerp(Colors.White, 0.45f);
        _spin = new Node3D { Position = new Vector3(0, 1.0f, 0) };
        AddChild(_spin);

        var body = new MeshInstance3D
        {
            Mesh = Vis.Sphere(0.34f, 0.68f, 14, 10),
            MaterialOverride = Game.ToonEmissive(brew, 2.2f, 0.05f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        body.Scale = new Vector3(1f, 0.86f, 1f);
        _spin.AddChild(body);
        _spin.AddChild(new MeshInstance3D
        {
            Mesh = Vis.Cylinder(0.10f, 0.14f, 0.26f, 10),
            MaterialOverride = Game.ToonEmissive(glass, 1.4f, 0.06f),
            Position = new Vector3(0, 0.36f, 0),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
        _spin.AddChild(new MeshInstance3D
        {
            Mesh = Vis.Cylinder(0.11f, 0.11f, 0.12f, 8),
            MaterialOverride = Game.Toon(new Color(0.55f, 0.38f, 0.20f), 0.9f, 0.3f, 0f),
            Position = new Vector3(0, 0.54f, 0),
        });

        // the garnish is the whole read at a glance — you should know which brew it is from across the field
        if (Kind == PotionKind.Speed)
        {
            _wingL = MakeWing(-1f); _wingR = MakeWing(1f);
            _spin.AddChild(_wingL); _spin.AddChild(_wingR);
        }
        else if (Kind == PotionKind.Mana)
        {
            _ring = new Node3D(); _spin.AddChild(_ring);   // a slowly turning sigil band = "resource"
            _ring.AddChild(new MeshInstance3D
            {
                Mesh = Vis.Torus(0.46f, 0.53f, 22, 8),
                MaterialOverride = Game.ToonEmissive(brew, 2.8f, 0f),
                RotationDegrees = new Vector3(78, 0, 0),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
        }
        else
        {
            var cross = Game.ToonEmissive(Colors.White, 3f, 0f);   // a plain cross = "heal", legible instantly
            _spin.AddChild(new MeshInstance3D { Mesh = Vis.Box(new Vector3(0.30f, 0.075f, 0.075f)), MaterialOverride = cross, Position = new Vector3(0, 0.02f, 0.3f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            _spin.AddChild(new MeshInstance3D { Mesh = Vis.Box(new Vector3(0.075f, 0.30f, 0.075f)), MaterialOverride = cross, Position = new Vector3(0, 0.02f, 0.3f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }

        AddChild(new OmniLight3D { LightColor = brew, LightEnergy = 1.7f, OmniRange = 6f, Position = new Vector3(0, 1.0f, 0) });
        Game.AddBeacon(this, brew);   // a shaft so it's findable from range, like the lodestone
        // (LAB) authored layers RIDE the pickup so they follow it as it bobs. Per KIND, because the three draughts
        // are different items — one shared slot would force the health flask to wear the mana flask's stack.
        VfxPlay.Attach(Kind switch { PotionKind.Mana => "fx_potion_mana", PotionKind.Health => "fx_potion_health", _ => "fx_potion_speed" }, this, ColorOf(Kind));
    }

    private Node3D MakeWing(float side)
    {
        var pivot = new Node3D { Position = new Vector3(side * 0.28f, 0.16f, 0f) };
        var feather = new Color(0.95f, 0.98f, 1f);
        for (int i = 0; i < 3; i++)
        {
            float len = 0.46f - i * 0.09f;
            var f = new MeshInstance3D
            {
                Mesh = Vis.Box(new Vector3(len, 0.045f, 0.16f)),
                MaterialOverride = Game.ToonEmissive(feather, 1.9f, 0f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            f.Position = new Vector3(side * len * 0.5f, i * 0.10f, 0f);
            f.RotationDegrees = new Vector3(0, 0, side * (14f - i * 9f));
            pivot.AddChild(f);
        }
        return pivot;
    }

    public override void _Process(double delta)
    {
        if (Game.I == null || !Game.I.WorldRunning) return;
        float dt = (float)delta;
        _t += dt;
        if (_spin == null) return;
        _spin.RotationDegrees = new Vector3(0, _spin.RotationDegrees.Y + dt * 55f, 0);
        _spin.Position = new Vector3(0, 1.0f + Mathf.Sin(_t * 2.6f) * 0.16f, 0);   // hovers rather than sits
        if (_wingL != null)   // wings BEAT — a spin alone reads as a pickup; the flap reads as speed
        {
            float beat = Mathf.Sin(_t * 11f) * 34f;
            _wingL.RotationDegrees = new Vector3(0, 0, beat);
            _wingR.RotationDegrees = new Vector3(0, 0, -beat);
        }
        if (_ring != null) _ring.RotationDegrees = new Vector3(0, _ring.RotationDegrees.Y + dt * 90f, 0);
    }
}
