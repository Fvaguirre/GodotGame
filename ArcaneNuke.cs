using Godot;

// ArcaneNuke.cs — the detonation bloom: the AUTHORED `fx_arcane_nuke` composition from the VFX Lab (a full mushroom —
// stem, billowing cap, striated ground shockwave disc), plus the add-wipe that runs underneath it.
//
// Used by: the arcane unicorn's self-detonation (ArcaneUnicorn.Detonate + Game.SetRemoteUnicornGone) and the arcane
// bomb pickup (Game.ArcaneBombFx — a smaller, Wipe=false copy; the bomb runs its own damage).
//
// THIS CLASS NO LONGER BUILDS ITS OWN CLOUD. It used to assemble ~100 noise-shaded sphere billows in code and then
// ALSO fire the authored composition on top, which is what "don't layer other stuff in there" was about: two nukes
// fighting for the same screen space, and the procedural one — being opaque and near the camera — won. It also
// quietly ignored the slot's own `keep:false` (VfxPlay.Add is additive by definition; only Take honours `keep`), and
// it passed the boss radius straight through as the size, which after VfxPlay's nominal scaling came out at ~0.4×.
// The authored look was in there the whole time, hidden and tiny.
public partial class ArcaneNuke : Node3D
{
    public const float Life = 2.8f;
    public const float WipeRadius = 36f;

    // --- set these BEFORE Init; the defaults are the unicorn's full-size detonation ---
    // The blast's layers are ADDITIVE, where brightness IS opacity — a darker tint does not read "deeper", it reads
    // MORE see-through, because it adds less light. Do not "enrich" this by pulling the channels down; that was tried
    // and it thinned the body out. Keep it bright.
    public Color Tint = new Color(0.62f, 0.34f, 0.98f);
    public bool Wipe = true;      // false = pure VFX; the caller owns the damage
    public float Reach = 0f;      // wipe radius; 0 = WipeRadius
    // Size fed to VfxPlay, NOT a world radius. The slot's nominal is 8 (VfxPlay.Nominal), and the authored layers are
    // themselves authored at size 4, so the scene ends up at Size/8. 32 → 4×, which is the mushroom at the scale the
    // capture was judged at. Passing a boss radius here (~3.4) is what made it 0.4× and invisible.
    public float Size = 32f;

    private float _t = 0f, _wipeT = 0f, _reach = WipeRadius;

    public void Init(float bossRadius)
    {
        _reach = Reach > 0.01f ? Reach : WipeRadius;
        // The composition and NOTHING else. No fallback light: the authored scene ships its own OmniLight3D (and
        // VfxLib budgets/strips it), so adding a second one just flooded the whole area — it lit the foreground grass
        // pink from 30u away and blew out the bloom the effect had already earned.
        VfxPlay.Add("fx_arcane_nuke", GlobalPosition, Tint, Size);
        Game.I?.Sfx?.ArcaneBoom(GlobalPosition);
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta; _t += dt;

        if (Wipe && Game.I != null && Game.I.IsAuthority)
        {
            _wipeT -= dt;
            if (_wipeT <= 0f)
            {
                _wipeT = 0.15f;
                foreach (var e in Game.I.Enemies.ToArray())
                    if (e != null && !e.Dead && GodotObject.IsInstanceValid(e) && !e.IsBoss &&
                        new Vector2(e.GlobalPosition.X - GlobalPosition.X, e.GlobalPosition.Z - GlobalPosition.Z).Length() < _reach)
                        Game.HurtCredit(e, e.MaxHp + 9999f, DamageType.Arcane, Game.I.Player, true);
            }
        }

        if (_t >= Life) { SetProcess(false); QueueFree(); }
    }
}
