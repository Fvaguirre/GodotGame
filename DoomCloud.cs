using Godot;

// DoomCloud.cs — the Forsaken's charged release (Player.FireDoomCloud). A ground-placed pall of curse that feeds the
// Doom bank of everything standing in it and sets them squabbling with each other while they're inside.
//
// This node is VISUAL + bookkeeping only. The Doom application and the puppet leash live in Player.UpdateDoomClouds,
// for the same reason UpdateHexCircle does: enemy state is host-authoritative and the owning Player already routes
// AddDoom / Puppet correctly for both host and client. A field that applied its own status would have to duplicate all
// of that routing.
public partial class DoomCloud : Node3D
{
    public Vector3 Centre;
    public float Radius = 6f;
    public float DoomPerTick = 1f;
    public long OwnerPeer = 0;   // NOT `Owner` — that hides Node.Owner (same trap EnemyBolt hit)
    public bool Due { get; private set; }        // a tick came round this frame — Player reads and clears it
    public void ClearDue() => Due = false;

    private float _life, _tick;
    private Decal _stain;
    private Node3D _swirl;
    private MeshInstance3D _pall;
    private ShaderMaterial _pallMat;
    private Color _col = new Color(0.72f, 0.35f, 0.95f);

    public void Init(Vector3 at, float radius, float life, float doomPerTick, long owner, Color col)
    {
        Centre = at; Radius = radius; _life = life; DoomPerTick = doomPerTick; OwnerPeer = owner; _col = col;
        VfxPlay.Attach("doom_cloud", this, col, radius);   // attached: it lives and dies with the cloud, and rides it
        GlobalPosition = new Vector3(at.X, at.Y + 0.05f, at.Z);
        Build();
    }

    private void Build()
    {
        // a projected stain rather than a flat disc, so the pall conforms to slopes instead of clipping through them
        _stain = new Decal
        {
            Size = new Vector3(Radius * 2f, 5f, Radius * 2f),
            TextureAlbedo = Game.FieldTex(),
            Modulate = new Color(_col.R, _col.G, _col.B, 0.85f),
            EmissionEnergy = 1.6f,
            AlbedoMix = 1f,
        };
        AddChild(_stain);
        // AIM IT DOWN — a Decal's box is CENTRED on its node, so a depth picked to cover hilly ground also
        // projects that far UP and stains every body standing in it. See RitualCircle.DecalLift.
        _stain.Position = new Vector3(0f, -(_stain.Size.Y * 0.5f - RitualCircle.DecalLift), 0f);
        _stain.Position = new Vector3(0, 1.6f, 0);

        // The pall itself: ONE squashed dome carrying doom_pall.gdshader, not a ring of primitive spheres. A dozen
        // alpha-blended balls read as a dozen balls from any angle and sort against each other badly; a single
        // fbm-churned volume reads as weather. cull_disabled in the shader means it still renders correctly from
        // INSIDE, which matters because fighting inside it is the whole point.
        var dome = new SphereMesh { Radius = 1f, Height = 2f, RadialSegments = 24, Rings = 12, IsHemisphere = true };
        _pall = new MeshInstance3D { Mesh = dome };
        _pallMat = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/doom_pall.gdshader") };
        // deliberately NOT the raw curse magenta — pushed toward the dark violet mass so the pall reads as rot
        // rather than neon. The hot colour stays on the ground stain and the rings, which is where it belongs.
        var rot = _col.Lerp(new Color(0.16f, 0.05f, 0.24f), 0.55f);
        _pallMat.SetShaderParameter("pall_rot", new Vector3(rot.R, rot.G, rot.B));
        _pallMat.SetShaderParameter("fade", 1f);
        _pall.MaterialOverride = _pallMat;
        _pall.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        // wide and low — a pall you wade through, not a bubble you stand under
        _pall.Scale = new Vector3(Radius, Mathf.Min(Radius * 0.22f, 2.6f), Radius);   // knee-to-chest high — fog you wade through, not a bubble you stand under
        AddChild(_pall);
        _swirl = _pall;              // the churn rotates the whole volume slowly
    }

    // returns false once it's spent and freed itself
    public bool Tick(float dt)
    {
        _life -= dt;
        if (_life <= 0f) { QueueFree(); return false; }
        _tick -= dt;
        if (_tick <= 0f) { _tick = Player.CloudTick; Due = true; }

        if (_swirl != null) _swirl.RotateY(dt * 0.22f);   // slow — the fbm churn carries the motion, not the transform
        // fade out over the last second so it doesn't blink out of existence while foes are still standing in it
        float k = Mathf.Clamp(_life, 0f, 1f);
        if (_stain != null) _stain.Modulate = new Color(_col.R, _col.G, _col.B, 0.85f * k);
        if (_pallMat != null) _pallMat.SetShaderParameter("fade", k);
        return true;
    }

    public override void _Process(double delta)
    {
        // the host/owner drives Tick() from Player so application and lifetime can't drift apart; a REMOTE copy (spawned
        // by the VFX broadcast) has no owner to drive it, so it ages itself out here.
        if (OwnerPeer != 0) return;
        if (!Tick((float)delta)) return;
        Due = false;
    }
}
