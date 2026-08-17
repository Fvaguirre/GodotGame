using Godot;
using System.Collections.Generic;

// FrostWall.cs — a persistent barrier of ice raised by the Frost Wall charged modifier. It BLOCKS enemies
// (registers a row of obstacle circles in Game.WallBlockers, which Enemy.AvoidBlockers steers around),
// stands for a few seconds (longer at higher rarity), then SHATTERS — bursting for area frost damage and a
// slow. Casting past your live-wall limit shatters your oldest wall early (see Player.SpawnFrostWallMod).
//
// Authoritative copy (Remote=false) lives on the caster: it owns the timeout, deals the shatter damage
// (routed to the host via Enemy.Hurt), and broadcasts spawn/shatter so allies get a remote copy. Remote
// copies are visual + obstacle only (so the HOST's enemy simulation avoids client-cast walls) and self-expire.
public partial class FrostWall : Node3D
{
    public bool Remote = false;
    public Vector3 Center;
    public Vector3 Along = Vector3.Right;   // the wall's long axis
    public float HalfLen = 3.6f;
    public float Dur = 5f;
    public float ShatterDmg = 0f;
    public float ShatterRad = 6f;
    public int Id = 0;
    public int Chill = 0;   // (OVERHAUL) Evo A Frostbite Wall: periodically freezes foes hugging the wall
    public int Pulse = 0;   // (OVERHAUL) Evo B Glacier: emits periodic frost damage pulses while it stands
    private Player _owner;

    private float _t;
    private float _chillT = 0f, _pulseT = 0f;
    private bool _shattered = false;
    private readonly List<Blocker> _circles = new();
    private readonly List<Deck> _decks = new();   // standable + solid volume; see RegisterObstacle
    // A CONSTANT, not a field written by Build(). It was the latter, and RegisterObstacle read it as 0 — the deck
    // tops came out exactly at terrain height, so the wall registered six colliders that nothing could stand on and
    // that blocked nothing. An ordering dependency between two methods on the same object is not worth the risk when
    // the value never varies; the scenario assertion caught it, but only because it compared against the terrain.
    public const float WallH = 6.2f;   // 2-3x player height: the reference is MONUMENTAL, well over head height
    private Node3D _riser;
    private ShaderMaterial _iceMat;   // shared by every block of this wall; also drives the shatter melt

    // remote copies register here so a networked shatter can find the right one by position
    internal static readonly List<FrostWall> Remotes = new();

    public void Init(Player owner, Vector3 center, Vector3 along, float halfLen, float dur, float shatterDmg, float shatterRad, int id, bool remote)
    {
        // (REMOVED) VfxPlay.Add("fx_frost_wall", ...) — an authored smoke sheet held across the WHOLE wall for its
        // entire duration. With several walls up it was a wall of lavender fog that hid the ice we are building here
        // and cost real frame time for it. The ice is the effect now; it does not need to be sold with smoke.
        _owner = owner; Center = center; HalfLen = halfLen; Dur = dur; ShatterDmg = shatterDmg; ShatterRad = shatterRad; Id = id; Remote = remote;
        along.Y = 0f; Along = along.LengthSquared() > 0.001f ? along.Normalized() : Vector3.Right;
        _t = dur;
        GlobalPosition = center;   // identity rotation — children placed with world-space Along offsets
        Build();
        RegisterObstacle();
        if (Remote) Remotes.Add(this);
    }

    private static readonly Color IceCol = new Color(0.60f, 0.85f, 1.0f);

    private void Build()
    {
        _riser = new Node3D { Position = new Vector3(0, -3.6f, 0) };   // starts buried, heaves up
        AddChild(_riser);

        // THE WALL ITSELF — a range of shouldered ice blocks, not a box (see IceWall.cs for why the old
        // slab-plus-cones read as blue perspex with party hats on it). Seeded off the wall's Id so every peer
        // builds the SAME wall: an ally must see the cover they are actually standing behind.
        // 4.2, was 3.2. A 3.2 wall over a 7-unit run is wider than it is tall by more than 2:1, which photographs
        // as a low kerb rather than as cover you get behind — and cover is the entire point of the barrier.
        float wallH = WallH;
        _iceMat = IceWall.Mat(wallH, Id * 0.37f, -1, Center.Y);   // Center.Y is the wall's foot: the rime measures from there
        var rng = new RandomNumberGenerator { Seed = (ulong)(Id * 7919 + 13) };
        IceWall.Build(_riser, Along, HalfLen, wallH, 0.62f, _iceMat, rng);

        // A LIGHT AT THE CENTROID FLATTENS THE MASS. At energy 1.6 in the middle of the wall it hit every outward
        // block face at nearly the same N.L, which cancels exactly the directional modelling the material needs —
        // the same defect as a large constant emission, arriving by a different route. Kept only as a faint cold
        // spill so the wall still reads at night, dropped low and pushed to one side so it models rather than fills.
        _riser.AddChild(new OmniLight3D { OmniRange = HalfLen * 2.0f, LightColor = IceCol, LightEnergy = 0.4f, ShadowEnabled = false, Position = new Vector3(HalfLen * 0.45f, 0.9f, 0f) });

        // heave up out of the ground with a slight overshoot
        var tw = _riser.CreateTween();
        tw.TweenProperty(_riser, "position", Vector3.Zero, 0.28f).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
        // NO SMOKE AT ALL. The heave itself is the effect — the ice shoulders up out of the ground with an
        // overshoot, which reads without a single particle. Everything that used to puff here (a ring, 16 pollen and
        // 9 tumbling shards with two tweens each) was covering the wall rather than selling it, and paying for it.
    }

    private void RegisterObstacle()
    {
        // approximate the wall with a row of overlapping circles so the circle-based enemy steering routes around it
        for (int i = -2; i <= 2; i++)
        {
            var c = new Blocker { Pos = Center + Along * (i * HalfLen * 0.5f), Radius = 1.3f };
            _circles.Add(c);
            Game.I.WallBlockers.Add(c);
        }

        // …AND A ROW OF DECKS, which is what makes it a real barrier rather than a picture of one. A Deck is the
        // engine's standable-and-solid volume: the player can climb it and stand on top, cannot walk through it,
        // bolts splat on it (Bolt.cs walks Game.I.Decks), and SightBlocked treats it as cover.
        //
        // A ROW of small axis-aligned boxes, not one big oriented one, because every consumer of Deck tests
        // `abs(p.X - Center.X) < Half.X` and IGNORES the Yaw field. One rotated deck would therefore collide as an
        // axis-aligned box the wrong shape, and a wall laid diagonally would block in the wrong places. A staircase
        // of small squares approximates any orientation correctly for all three consumers at once.
        //
        // PersistentDecks, not Decks: RebuildBlockers CLEARS Decks every time the chunk stream rebuilds, and this
        // wall has to survive that for its whole life. Persistent ones are flushed back into Decks on each rebuild.
        int segs = Mathf.Max(5, Mathf.CeilToInt(HalfLen * 2f / (WallH * 0.22f)));
        float halfSeg = (HalfLen * 2f / segs) * 0.75f;                  // 1.5x overlap: no seam between segments
        float halfThick = Mathf.Max(0.8f, WallH * 0.16f);
        for (int i = 0; i < segs; i++)
        {
            float t = segs == 1 ? 0.5f : i / (float)(segs - 1);
            var at = Center + Along * ((t * 2f - 1f) * HalfLen);
            // Square-ish footprint sized to the greater of the two, so the axis-aligned box covers the segment
            // whichever way the wall runs.
            float h = Mathf.Max(halfSeg, halfThick);
            var d = new Deck
            {
                Center = new Vector3(at.X, 0f, at.Z),
                Half = new Vector2(h, h),
                TopY = Center.Y + WallH * 0.72f,   // the crest is ragged; the standable top sits below the peaks
                Solid = false,                          // false = you can stand ON it (true would be side-block only)
            };
            _decks.Add(d);
            // BOTH lists on purpose: Decks is what every consumer actually reads THIS frame, and PersistentDecks is
            // what survives the chunk stream's RebuildBlockers (which clears Decks and re-flushes the persistent
            // ones into it). Registering only the persistent copy would leave the wall non-solid until the next
            // rebuild happened to fire.
            Game.I.Decks.Add(d);
            Game.I.PersistentDecks.Add(d);
        }
    }

    private void UnregisterObstacle()
    {
        if (Game.I != null) foreach (var c in _circles) Game.I.WallBlockers.Remove(c);
        _circles.Clear();
        // Dropping the decks is also what DROPS ANY PLAYER STANDING ON THE WALL: the ground check simply stops
        // finding a surface under them and they fall to the terrain, which is the behaviour we want when the ice
        // shatters underfoot. No special case needed, and no way to be left standing on a wall that no longer exists.
        if (Game.I != null)
        {
            foreach (var d in _decks) { Game.I.Decks.Remove(d); Game.I.PersistentDecks.Remove(d); }
        }
        _decks.Clear();
    }

    public override void _Process(double delta)
    {
        if (Game.I == null || _shattered) return;
        float dt = (float)delta;
        _t -= dt;
        if (!Remote && (Chill > 0 || Pulse > 0))   // authoritative copy runs the aura procs
        {
            if (Chill > 0)
            {
                _chillT -= dt;
                if (_chillT <= 0f)
                {
                    _chillT = 0.5f;
                    foreach (var e in Game.I.Enemies.ToArray())
                        if (e != null && !e.Dead && GodotObject.IsInstanceValid(e) && Flat(e, Center) < ShatterRad + e.Radius)
                            e.AddFreeze(0.3f * Chill, _owner != null ? _owner.FreezeThreshMul : 1f, _owner != null ? _owner.FrostDurBonus : 0f);
                }
            }
            if (Pulse > 0)
            {
                _pulseT -= dt;
                if (_pulseT <= 0f)
                {
                    _pulseT = Mathf.Max(0.4f, 1.2f - 0.15f * Pulse);
                    foreach (var e in Game.I.Enemies.ToArray())
                        if (e != null && !e.Dead && GodotObject.IsInstanceValid(e) && Flat(e, Center) < ShatterRad + e.Radius)
                            Game.HurtCredit(e, ShatterDmg * (0.12f + 0.04f * Pulse), DamageType.Frost, _owner, true);
                    // (NO VFX) the pulse is damage + slow; it used to fire a FULL shatter burst on a repeating
                    // timer — ~26 nodes and 18 tweens every pulse, per wall — which is where the lag came from.
                }
            }
        }
        if (_t <= 0f) Shatter(true);
    }

    // Break the wall: clear its obstacle, burst frost VFX/SFX, and (authoritative copy only) damage nearby foes.
    public void Shatter(bool dealDamage)
    {
        if (_shattered) return;
        _shattered = true;
        UnregisterObstacle();
        if (Game.I == null) { QueueFree(); return; }

        Game.I.SpawnFrostShatter(Center + Vector3.Up * 1.0f, HalfLen);   // the ONE burst that stays: the wall actually breaking
        Game.I.Sfx?.IceShatter(Center);

        if (!Remote && dealDamage)
        {
            foreach (var e in Game.I.Enemies.ToArray())
            {
                if (e == null || e.Dead || !GodotObject.IsInstanceValid(e)) continue;
                if (Flat(e, Center) > ShatterRad + e.Radius) continue;
                Game.HurtCredit(e, ShatterDmg, DamageType.Frost, _owner, true);
                e.Slow(2.0f, 0.55f);
            }
            Game.I.DamageWorld(Center, ShatterRad, ShatterDmg);
            Game.I.NetMgr?.BroadcastVfx(82, Center, Vector3.Zero, ShatterRad, 0f, IceCol);   // allies shatter their remote copy
        }

        _owner?.OnFrostWallGone(this);
        // LET IT COME APART. QueueFree()ing here deleted the wall on the same frame the shatter fired, so the burst
        // played over thin air and the wall itself simply blinked out — the one frame the whole effect is FOR. The
        // blockers and the damage are already gone (above), so this tail is purely visual: the shader eats the ice
        // from the top down along its own fracture planes, then the node frees itself.
        if (_iceMat != null)
        {
            var mt = CreateTween();
            mt.TweenMethod(Callable.From((float v) => IceWall.SetMelt(_iceMat, v)), 0f, 1f, 0.42f);
            mt.TweenCallback(Callable.From(() => { if (GodotObject.IsInstanceValid(this)) QueueFree(); }));
            SetProcess(false);
            return;
        }
        QueueFree();
    }

    private static float Flat(Enemy e, Vector3 p) { var d = e.GlobalPosition - p; d.Y = 0f; return d.Length(); }

    // network: shatter the remote wall nearest a broadcast position (visual only)
    public static void ShatterNearestRemote(Vector3 pos)
    {
        FrostWall best = null; float bestD = 8f * 8f;
        foreach (var w in Remotes)
        {
            if (w == null || !GodotObject.IsInstanceValid(w) || w._shattered) continue;
            float d = w.Center.DistanceSquaredTo(pos);
            if (d < bestD) { bestD = d; best = w; }
        }
        best?.Shatter(false);
    }

    public override void _ExitTree()
    {
        if (!_shattered) UnregisterObstacle();   // safety: never leave a stale obstacle if freed without shattering
        Remotes.Remove(this);
    }
}
