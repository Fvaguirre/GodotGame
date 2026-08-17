using Godot;
using System.Collections.Generic;

// Bolt.cs — the universal projectile (every witch bolt, Lunar crescent, Holy mote, Verdant needle &
// wood spike). _Ready builds the visual by DType and by Style (0 normal sphere, 1 purple needle,
// 2 knotted wood spike, oriented to Vel). _Process moves/homes/grows, checks collisions, and on hit
// calls Enemy.Hurt then applies ON-HIT RIDERS: Poison (additive), RootOnHit, and DetonatesEnts
// (scans Src.Ents in flight). Remote=true is a visual-only ghost spawned from BroadcastPBolt.
//
// To add an on-hit effect: add a field, set it via a new SpawnBolt parameter, apply it next to the
// e.Hurt(...) call, and if it's visual thread it through BroadcastPBolt/ReceivePBolt (as Style is).
// Crit is rolled in Player.SpawnBolt, not here. See DEV_GUIDE.md §6.4.
public partial class Bolt : Node3D
{
    public Vector3 Vel;
    public float Life = 1.6f;
    public float Dmg = 10f;
    public bool Crit = false;
    public float Radius = 0.5f;
    public Color Tint = Palette.Lunar;
    public int Pierce = 0;
    public bool FrostSpear = false, FrostSpearFull = false;   // (NEW) frost witch icicle spear: seeds freeze; full charge shatters frozen
    // (FROZEN SNIPER) how far this shot has actually flown, and how much extra damage each metre is worth. Measured
    // rather than derived from Life, which the range cards already stretch — a range build would otherwise read as a
    // "shorter" shot at the same real distance. 0 = the route is off and nothing scales.
    public float Flown = 0f;
    public float DmgPerMetre = 0f, DmgFlownCap = 0f;
    public float FlownMul => DmgPerMetre <= 0f ? 1f : 1f + Mathf.Min(Flown * DmgPerMetre, DmgFlownCap);
    public float FreezeOnHit = 0f;
    public bool Normal = true;
    public bool Charged = false;
    public bool ComboShot = true;
    public bool Homing = false;
    public bool Full = false;
    private bool _modsFired = false;   // (FIX) charged modifiers fire only on the first foe hit
    public bool FromCombo = false;
    public float Turn = 6f;
    public float HomeSpeed = 0f;          // if >0, homing maintains this speed
    public float HomeDelay = 0f;          // ballistic arch before homing engages
    public float Gravity = 0f;            // applied during the arch
    public Enemy Target = null;           // latched individual target
    public bool SeekLockedOnly = false;   // only home toward the latched Target; if it's gone, fly straight (no re-acquire)
    public Vector3 AimFallback = Vector3.Zero;
    public Player Src;
    public DamageType DType = DamageType.Lunar;
    public bool Remote = false;   // client visual copy: travels + animates, no collision/damage
    public bool Horizontal = false;   // crescent lies flat (Lunar full-charge sweep)
    public float Grow = 0f;           // Radius (and visual) expands per second
    public float Poison = 0f, PoisonDur = 2.5f;   // poison-on-hit (Verdant thorns)
    public int Splinter = 0;          // (OVERHAUL) Lunar Splintering Moon: homing shards loosed on first enemy hit
    public float SplinterDmg = 0f;
    private bool _splintered = false;
    public float MarkOnHit = 0f;      // (OVERHAUL) Arcane Conduit Swarm: apply a conduit mark on hit
    public int Arc = 0; public float ArcDmg = 0f;   // (OVERHAUL) Arcane Living Current: chain to nearby foes on hit
    private bool _arced = false;
    public int Style = 0;             // 0 normal, 1 purple needle, 2 knotted wood spike
    public float RootOnHit = 0f;      // root duration applied to enemies hit (Verdant full-charge thorn)
    public bool ArcaneBurst = false;  // (NEW) an Arcane primary-burst bolt — tracked for the 3-on-one-target slash payoff
    private Node3D _arcaneShards;         // (NEW) spinning jagged energy shell for the arcane plasma bolt
    private StandardMaterial3D _arcaneHalo;   // (NEW) its pulsing plasma halo
    private float _arcaneSeed;
    public bool DetonatesEnts = false;// passes through her own ents and blows them up
    private bool _entRefunded = false;// a charged detonation refunds at most one ent
    public float SpeedMul = 1f;       // applied to homing cruise speed (initial Vel is pre-scaled by ProjSpeed)
    public bool Forked = false;       // a Twin Light fork — won't fork again
    public bool RadiantHeal = false;  // (NEW) Divine Radiant Ascension: mend allies this mote passes through (once each)
    public float HealAmt = 0f;
    private bool _didHeal = false;
    private Node3D _crescent;
    private float _baseRadius = 0.5f;
    private bool _holyRay = false;    // (NEW) charged Holy right-click: drop a flickering ground scorch as it flies
    private float _scorchT = 0f;      // (NEW) scorch-drop throttle
    private float _age = 0f;          // (NEW) time alive — arms ground contact so a bolt can't self-mark at the muzzle

    private readonly HashSet<ulong> _hit = new();
    // (LUNAR — SILVER REAPER) a crescent that has been RECALLED: it turns and homes on the witch, and everything it
    // already cleaved is forgotten so the return trip cuts the same pack again.
    public bool Recalled = false;
    // (DIVINE — SUN CLERIC) the great mote: pierces everything, and blesses + mends allies it sweeps past. The heal
    // is carried rather than recomputed because Base() drifts with buffs mid-flight and it should pay what it was
    // thrown with. Throttled so one pass cannot heal the same warden every frame.
    public bool GreatMote = false;
    public float GreatMoteHeal = 0f;
    private float _greatTouchCd = 0f;
    public void RecallTo(Player w, int freshPierce)
    {
        if (w == null || !GodotObject.IsInstanceValid(w)) return;
        Recalled = true;
        Pierce = freshPierce;      // its max pierce is REFRESHED, which is the whole point of the route
        _hit.Clear();              // …and it may cut the same foes on the way home
        Life = Mathf.Max(Life, 2.2f);
        Src = w;
    }
    private static readonly List<Enemy> _scan = new();   // (PERF) shared collision-scan buffer, reused across all bolts (single-threaded)

    // perf: bolt lights draw from a shared global cap (Game.DynLightCap). In a bolt-storm, only the first N get a
    // real-time light; the rest still show via their emissive shader. Decremented in _ExitTree when the bolt frees.
    private bool _litReg = false;
    private void AddBoltLight(Color col, float range, float energy)
    {
        if (!Game.DynLightRoom) return;
        Game.DynLightAdd(); _litReg = true;
        AddChild(new OmniLight3D { OmniRange = range, LightColor = col, LightEnergy = energy });
    }
    public override void _ExitTree() { if (_litReg) { Game.DynLightRemove(); _litReg = false; } }

    public override void _Ready()
    {
        if (Style == 3)   // (NEW) icy ballista arrow: long shaft, faceted head, fletching at the tail
        {
            var holder = new Node3D(); AddChild(holder);
            if (Vel.LengthSquared() > 0.001f) { var v = Vel.Normalized(); holder.Rotation = new Vector3(-Mathf.Asin(Mathf.Clamp(v.Y, -1f, 1f)), Mathf.Atan2(v.X, v.Z), 0f); }
            var ice = Game.Emissive(new Color(0.72f, 0.9f, 1f), 2.6f);
            float s = 0.6f + Radius * 1.3f;   // charge → bigger bolt
            var shaft = new MeshInstance3D { Mesh = Vis.Cylinder(0.05f * s, 0.06f * s, 2.4f * s, 6), MaterialOverride = ice };
            shaft.RotationDegrees = new Vector3(90, 0, 0); shaft.Position = new Vector3(0, 0, -0.1f * s); holder.AddChild(shaft);
            var head = new MeshInstance3D { Mesh = Vis.Cylinder(0f, 0.2f * s, 0.7f * s, 4), MaterialOverride = ice };
            head.RotationDegrees = new Vector3(-90, 0, 0); head.Position = new Vector3(0, 0, -1.55f * s); holder.AddChild(head);   // point faces forward (-Z)
            for (int i = 0; i < 3; i++)   // fletching splayed around the tail
            {
                var pivot = new Node3D { Rotation = new Vector3(0, 0, i / 3f * Mathf.Tau) }; holder.AddChild(pivot);
                var fin = new MeshInstance3D { Mesh = Vis.Box(new Vector3(0.03f * s, 0.4f * s, 0.45f * s)), MaterialOverride = ice };
                fin.Position = new Vector3(0.16f * s, 0f, 0.95f * s); pivot.AddChild(fin);
            }
            AddBoltLight(new Color(0.7f, 0.9f, 1f), 4.5f, 1.6f);
            return;
        }
        if (Style == 1 || Style == 2)
        {
            var holder = new Node3D();
            AddChild(holder);
            // orient the spike along its travel direction
            if (Vel.LengthSquared() > 0.001f)
            {
                var v = Vel.Normalized();
                float yaw = Mathf.Atan2(v.X, v.Z);
                float pitch = -Mathf.Asin(Mathf.Clamp(v.Y, -1f, 1f));
                holder.Rotation = new Vector3(pitch, yaw, 0);
            }
            if (Style == 1)   // purple poison THORN — thin, tapered, reads as a poison needle in flight (NOT a bolt)
            {
                var pur = new Color(0.62f, 0.26f, 0.85f);
                var nmat = Game.ElementBoltMat(pur, DamageType.Arcane);   // (NEW) shader surface (Arcane sparkle) on the same needle
                // length tracks the hit radius so a bigger shot reads bigger, but it stays a SLENDER thorn (thin girth)
                float len = 1.1f + Radius * 1.6f;
                var needle = new MeshInstance3D { Mesh = Vis.Cylinder(0f, 0.03f + Radius * 0.08f, len), MaterialOverride = nmat };
                needle.RotationDegrees = new Vector3(90, 0, 0);          // lie along local -Z (forward)
                needle.Position = new Vector3(0, 0, -Radius + len * 0.5f);   // tip at the front of the hit sphere, body trails back
                holder.AddChild(needle);
                AddBoltLight(pur, 3f, 1.1f);
            }
            else   // (NEW look) living ROOT-LANCE: a writhing root spearing forward — a tapered shaft with tendrils
            {      // corkscrewing around it (spun in flight so it reads as alive) and a couple of gnarled root-nodes.
                var woodMat = Game.ElementBoltMat(new Color(0.42f, 0.3f, 0.17f), DamageType.Nature);   // Nature shader surface
                var glowCol = new Color(0.4f, 0.85f, 0.4f);
                float s = 0.4f + Radius * 0.9f;   // girth now tracks the hit radius so the lance matches the sphere it hits with (was ~fixed)
                var parts = new System.Collections.Generic.List<MeshInstance3D>();
                var shaft = new MeshInstance3D { Mesh = Vis.Cylinder(0f, 0.34f * s, 2.0f * s), MaterialOverride = woodMat };
                shaft.RotationDegrees = new Vector3(90, 0, 0);        // point along local -Z (travel)
                shaft.Position = new Vector3(0, 0, -0.25f);
                shaft.Transparency = 1f;                             // fades in from the muzzle
                holder.AddChild(shaft); parts.Add(shaft);
                var spinner = new Node3D();                          // tendrils spin as a group = writhing corkscrew
                holder.AddChild(spinner);
                for (int i = 0; i < 4; i++)   // writhing tendrils splayed around the shaft, angled toward the tail
                {
                    var tend = new MeshInstance3D { Mesh = Vis.Cylinder(0f, 0.09f * s, (1.1f + GD.Randf() * 0.5f) * s), MaterialOverride = woodMat };
                    float a = i / 4f * Mathf.Tau;
                    tend.RotationDegrees = new Vector3(60f + GD.Randf() * 15f, Mathf.RadToDeg(a), 0f);
                    tend.Position = new Vector3(Mathf.Cos(a) * 0.16f * s, Mathf.Sin(a) * 0.16f * s, (0.35f + GD.Randf() * 0.3f) * s);
                    tend.Transparency = 1f;
                    spinner.AddChild(tend); parts.Add(tend);
                }
                for (int i = 0; i < 2; i++)   // gnarled root-nodes
                {
                    var knot = new MeshInstance3D { Mesh = Vis.Sphere((0.12f + GD.Randf() * 0.08f) * s, 0.24f * s), MaterialOverride = woodMat };
                    float a = GD.Randf() * Mathf.Tau;
                    knot.Position = new Vector3(Mathf.Cos(a) * 0.24f * s, Mathf.Sin(a) * 0.24f * s, (0.2f - GD.Randf() * 0.7f) * s);
                    knot.Transparency = 1f;
                    spinner.AddChild(knot); parts.Add(knot);
                }
                AddBoltLight(glowCol, 5f, 1.4f);
                var spin = spinner.CreateTween(); spin.SetLoops();   // corkscrew the tendrils around the shaft in flight
                spin.TweenProperty(spinner, "rotation", new Vector3(0, 0, Mathf.Tau), 0.9f);
                var ft = CreateTween(); ft.SetParallel(true);        // fade each part in via instance transparency
                foreach (var mpart in parts) ft.TweenProperty(mpart, "transparency", 0f, 0.12f).SetDelay(0.1f);
            }
            AddChild(Game.MakeCometTrail(Tint));   // (NEW) comet tail for needle/wood too
            return;
        }
        if (DType == DamageType.Lunar)
        {
            // RAZOR-THIN GHOSTLY CRESCENT: a flat curved blade with sharp tips that flies straight and (full charge)
            // widens as it travels. Lays flat/parallel to the sky when Horizontal. (NEW — replaced the sphere-blob)
            float scale = 0.30f + Radius * 0.28f;
            var holder = new Node3D();
            AddChild(holder);
            _crescent = holder;
            _baseRadius = Mathf.Max(0.1f, Radius);
            if (Horizontal) holder.RotationDegrees = new Vector3(90, 0, 0);   // lay flat — parallel to the sky
            var blade = new MeshInstance3D
            {
                Mesh = Game.CrescentBladeMesh(),
                MaterialOverride = Game.CrescentBladeMat(Tint.Lerp(Colors.White, 0.7f)),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Scale = new Vector3(scale, scale, scale)
            };
            holder.AddChild(blade);
            var ctrail = Game.MakeCometTrail(new Color(1f, 1f, 1f));   // (NEW) bright white trail, beefed up for the big blade
            ctrail.Amount = 30; ctrail.Lifetime = 0.36; ctrail.ScaleAmountMin = 1.3f; ctrail.ScaleAmountMax = 2.3f;
            AddChild(ctrail);
        }
        else if (DType == DamageType.Holy)
        {
            if (Charged)
            {
                // HOLY RAY FROM ABOVE (right-click): a warm beam descends from the sky and sweeps along the GROUND in
                // the cast direction, searing a flickering trail. (NEW — now travels at ground level, so it hits ground foes.)
                _holyRay = true;
                if (new Vector2(Vel.X, Vel.Z).Length() > 0.01f)
                    Vel = new Vector3(Vel.X, 0f, Vel.Z).Normalized() * Vel.Length();   // flatten to a horizontal sweep
                var beam = new MeshInstance3D { Mesh = Vis.Cylinder(0.28f, 0.5f, 30f) };   // slight flare, base kept clear of the ground
                beam.MaterialOverride = Game.HolyRayMat();
                beam.Position = new Vector3(0, 15.7f, 0);   // base sits ~0.7 above the ground so hills don't cut through the beam
                beam.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
                AddChild(beam);
                var rayCore = new MeshInstance3D { Mesh = Vis.Sphere(0.5f, 1.0f) };   // bright impact flare at the ground
                rayCore.MaterialOverride = Game.ElementBoltMat(Tint.Lerp(Colors.White, 0.7f), DamageType.Holy);
                AddChild(rayCore);
            }
            else
            {
                // soft light mote (primary homing mote) — a bright core wrapped in a faint halo
                float core = 0.22f + Radius * 0.18f;
                var hmat = Game.ElementBoltMat(Tint.Lerp(Colors.White, 0.5f), DamageType.Holy);
                var inner = new MeshInstance3D { Mesh = Vis.Sphere(core, core * 2f) };
                inner.MaterialOverride = hmat;
                AddChild(inner);
                var halo = new MeshInstance3D { Mesh = Vis.Sphere(core * 2.1f, core * 4.2f) };
                var hm = new StandardMaterial3D
                {
                    AlbedoColor = new Color(Tint.R, Tint.G, Tint.B, 0.25f),
                    EmissionEnabled = true, Emission = Tint, EmissionEnergyMultiplier = 0.8f,
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded
                };
                halo.MaterialOverride = hm;
                AddChild(halo);
            }
        }
        else if (DType == DamageType.Arcane)
        {
            // RAW ARCANE PLASMA BOLT: a searing white-hot core inside a pulsing violet plasma halo, wrapped in jagged energy
            // shards that spin + jitter so it crackles like unstable raw magic (not a clean glowing marble). Animated in _Process.
            float vr = Radius * 0.82f + 0.12f;
            var holder = new Node3D(); AddChild(holder);
            var core = new MeshInstance3D { Mesh = Vis.Sphere(vr * 0.62f, vr * 1.24f), MaterialOverride = Game.ArcaneEnergyMat(), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            holder.AddChild(core);
            var halo = new MeshInstance3D { Mesh = Vis.Sphere(vr * 1.25f, vr * 2.5f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            _arcaneHalo = new StandardMaterial3D { AlbedoColor = new Color(Tint.R, Tint.G, Tint.B, 0.28f), EmissionEnabled = true, Emission = Tint, EmissionEnergyMultiplier = 1.6f, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, CullMode = BaseMaterial3D.CullModeEnum.Disabled };
            halo.MaterialOverride = _arcaneHalo;
            holder.AddChild(halo);
            _arcaneShards = new Node3D(); holder.AddChild(_arcaneShards);
            var smat = Game.Emissive(Tint.Lerp(Colors.White, 0.2f), 2.4f);
            for (int i = 0; i < 5; i++)
            {
                var spike = new MeshInstance3D { Mesh = Vis.Cylinder(0f, vr * 0.15f, vr * (1.4f + GD.Randf() * 0.9f), 4), MaterialOverride = smat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                spike.RotationDegrees = new Vector3(GD.Randf() * 360f, GD.Randf() * 360f, GD.Randf() * 360f);
                _arcaneShards.AddChild(spike);
            }
            _arcaneSeed = GD.Randf() * 10f;
        }
        else
        {
            // (PHASE 3) elongated ENERGY STREAK instead of a round marble — oriented along travel (local -Z), with a bright
            // leading core so the head reads sharp. Keeps the per-element animated shader. Modest stretch so homing bolts
            // (orientation is set once) still read fine.
            float vr = Radius * 0.82f + 0.12f;   // visual tracks the hit radius (kept just under the +0.4 hit grace)
            var holder = new Node3D(); AddChild(holder);
            if (Vel.LengthSquared() > 0.001f)
            {
                var v = Vel.Normalized();
                holder.Rotation = new Vector3(-Mathf.Asin(Mathf.Clamp(v.Y, -1f, 1f)), Mathf.Atan2(v.X, v.Z), 0f);
            }
            var mi = new MeshInstance3D
            {
                Mesh = Vis.Sphere(vr, vr * 2f),
                Scale = new Vector3(0.85f, 0.85f, 1.9f),   // stretch into a streak along -Z (travel)
                // The BODY takes the softer worn colour; the bright head, the light and the comet trail below all keep
                // the full one. That is the whole trick: those three are additive, where brightness IS opacity, so
                // softening them would make the bolt thin and washed out — while the solid core is what actually reads
                // as "neon" at full chroma. Soften the surface, never the glow.
                MaterialOverride = Game.ElementBoltMat(DamageTypes.Surface(DType), DType)
            };
            holder.AddChild(mi);
            holder.AddChild(new MeshInstance3D
            {
                Mesh = Vis.Sphere(vr * 0.5f, vr),
                Position = new Vector3(0, 0, -vr * 0.95f),   // sharp bright head at the front
                MaterialOverride = Game.Emissive(Tint.Lerp(Colors.White, 0.35f), 3f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
        }
        AddBoltLight(Tint, 5f, 1.4f);
        if (DType != DamageType.Lunar) AddChild(Game.MakeCometTrail(Tint));   // Lunar crescent adds its own bigger white trail above (NEW)
    }

    public override void _Process(double delta)
    {
        if (Game.I == null || !Game.I.SimActive) return;
        float dt = (float)delta;
        _age += dt;

        if (GreatMote)
        {
            _greatTouchCd -= dt;
            if (_greatTouchCd <= 0f && Src != null && GodotObject.IsInstanceValid(Src))
            { _greatTouchCd = 0.25f; Src.GreatMoteTouchAllies(GlobalPosition, GreatMoteHeal); }
        }

        // (SILVER REAPER) a recalled crescent steers home. It keeps its own speed — this is a boomerang, not a
        // tractor beam — and it simply expires when it reaches her, having cut everything twice on the way.
        if (Recalled)
        {
            if (Src == null || !GodotObject.IsInstanceValid(Src)) Recalled = false;
            else
            {
                var home = Src.GlobalPosition + Vector3.Up * 1.0f;
                var toHome = home - GlobalPosition;
                if (toHome.Length() < 1.4f) { QueueFree(); return; }
                float sp = Mathf.Max(Vel.Length(), 18f);
                Vel = Vel.Lerp(toHome.Normalized() * sp, 1f - Mathf.Exp(-7f * dt));
            }
        }

        if (_arcaneShards != null && GodotObject.IsInstanceValid(_arcaneShards))   // (NEW) arcane plasma bolt: erratic tumble + crackle jitter + halo pulse
        {
            _arcaneShards.RotationDegrees += new Vector3(dt * 210f, dt * 300f, dt * 160f);
            float j = 0.8f + 0.3f * Mathf.Sin(_age * 42f + _arcaneSeed) + (GD.Randf() - 0.5f) * 0.22f;
            _arcaneShards.Scale = Vector3.One * Mathf.Clamp(j, 0.55f, 1.35f);
            if (_arcaneHalo != null) _arcaneHalo.EmissionEnergyMultiplier = 1.3f + 0.7f * Mathf.Abs(Mathf.Sin(_age * 28f + _arcaneSeed));
        }

        // holy descending ray: lay down a flickering warm scorch on the ground it passes over (cosmetic) (NEW)
        if (_holyRay)
        {
            float g0 = Game.I.SurfaceHeight(GlobalPosition, GlobalPosition.Y);
            GlobalPosition = new Vector3(GlobalPosition.X, g0 + 0.1f, GlobalPosition.Z);   // hug the ground — the ray sweeps along it
            _scorchT -= dt;
            if (_scorchT <= 0f)
            {
                _scorchT = 0.05f;
                var d = Game.MakeHolyScorch();
                float sz = 1.1f + GD.Randf() * 0.9f;
                d.Size = new Vector3(sz, 4f, sz);
                float baseE = 2.4f + GD.Randf() * 1.6f;
                d.EmissionEnergy = baseE;
                Game.I.AddChild(d);
                // centre the decal box on the ground; it projects DOWN onto the terrain, conforming to any slope (no clipping)
                d.GlobalPosition = new Vector3(GlobalPosition.X, g0 + 1.5f, GlobalPosition.Z);
                var flick = d.CreateTween().SetLoops();   // candle flicker on the glow
                flick.TweenProperty(d, "emission_energy", baseE * 0.55f, 0.09f);
                flick.TweenProperty(d, "emission_energy", baseE * 1.15f, 0.07f);
                var fade = d.CreateTween();               // fade the mark out, then free (also kills the loop above)
                fade.TweenProperty(d, "modulate:a", 0f, 0.8f);
                fade.TweenCallback(Callable.From(() => { if (GodotObject.IsInstanceValid(d)) d.QueueFree(); }));
            }
        }

        if (HomeDelay > 0f)
        {
            HomeDelay -= dt;
            if (Gravity != 0f) Vel = new Vector3(Vel.X, Vel.Y - Gravity * dt, Vel.Z);
        }
        else if (Homing)
        {
            float spd = HomeSpeed > 0 ? HomeSpeed * SpeedMul : Vel.Length();

            // keep our latched target if it's still alive, else grab the nearest
            Enemy best = (Target != null && GodotObject.IsInstanceValid(Target) && !Target.Dead) ? Target : null;
            if (best == null && SeekLockedOnly)
            {
                Homing = false;   // locked target is gone (or none was ever set) — continue straight
            }
            else
            {
                if (best == null)
                {
                    float bd = 1e9f;
                    foreach (var e in Game.I.Enemies)
                    {
                        if (e == null || e.Dead || !GodotObject.IsInstanceValid(e)) continue;
                        float d = GlobalPosition.DistanceTo(e.GlobalPosition);
                        if (d < bd) { bd = d; best = e; }
                    }
                    Target = best;
                }

                Vector3 want;
                if (best != null)
                {
                    var to = best.GlobalPosition - GlobalPosition;
                    want = to.LengthSquared() > 0.04f ? to.Normalized() * spd : (Vel.LengthSquared() > 0.01f ? Vel.Normalized() : Vector3.Forward) * spd;
                }
                else if (AimFallback != Vector3.Zero) want = AimFallback.Normalized() * spd;
                else want = (Vel.LengthSquared() > 0.01f ? Vel.Normalized() : Vector3.Forward) * spd;
                Vel = Vel.Lerp(want, Mathf.Clamp(Turn * dt, 0, 1));
            }
        }

        GlobalPosition += Vel * dt;
        if (DmgPerMetre > 0f)
        {
            Flown += Vel.Length() * dt;   // (FROZEN SNIPER) real distance covered
            // The tell: the spear visibly WINDS UP as it flies, so the bonus is legible before the damage number
            // lands. Capped at the same point the damage is, so what you see is what it is worth.
            float k = Mathf.Min(Flown * DmgPerMetre, DmgFlownCap) / Mathf.Max(0.01f, DmgFlownCap);
            Scale = Vector3.One * (1f + k * 0.55f);
        }
        // (ABSOLUTE ZERO) any frost projectile passing a frozen shot breaks it. Checked along the flight path rather
        // than only on an enemy hit, because the ice hangs in open air where there is usually nothing to hit.
        if (DType == DamageType.Frost && FrozenShot.All.Count > 0) FrozenShot.FrostTouch(GlobalPosition, Radius + 0.6f);
        Game.I.SmashNear(GlobalPosition, Radius + 0.8f);   // player bolts shatter pumpkins they pass through (NEW)
        if (GD.Randf() < 0.25f) { Game.I.GlowFlowersNear(GlobalPosition, Radius + 1.5f); Game.I.WaterTouch(GlobalPosition, 0f); }   // light flowers + ripple water beneath the spell (throttled) (NEW)
        Life -= dt;

        if (Grow > 0f)
        {
            Radius = Mathf.Min(Radius + Grow * dt, 5.5f);   // widen as it travels (catches more foes); capped
            if (_crescent != null) { float k = Radius / _baseRadius; _crescent.Scale = new Vector3(k, k, k); }
        }

        if (!Remote)
        {
            if (DetonatesEnts && Src != null && GodotObject.IsInstanceValid(Src) && Src.VerdantWitch)
            {
                int dk = 0;
                foreach (var t in Src.Ents.ToArray())
                    if (t != null && GodotObject.IsInstanceValid(t) && GlobalPosition.DistanceTo(t.GlobalPosition) < 1.9f) dk += t.Detonate();
                if (dk > 0 && !_entRefunded) { _entRefunded = true; Src.RefundEnt(); }   // a charged detonation that scores a kill (incl. chain) refunds ONE ent
            }
            if (RadiantHeal && !_didHeal && Src != null && Game.I.NetMgr != null && Game.I.NetMgr.Active)   // (NEW) Radiant Ascension: mend allies this mote flies through, once each, then carry on to the foe behind
                // A HEAL IS CONTACT: the mote mending an ally charges finishers exactly as if it had struck a foe,
                // so a Divine flying support does not go hungry. Emission tier — one mote, one charge, once.
                if (Game.I.NetMgr.HealAlliesNear(GlobalPosition, 1.7f, HealAmt)) { _didHeal = true; Src.ChargeFinishers(); }
            // (PERF) snapshot into a REUSED static buffer instead of allocating a fresh array every frame for every bolt
            // (a hit can kill/spawn and mutate the live list). Safe: _Process is single-threaded + non-reentrant.
            _scan.Clear(); _scan.AddRange(Game.I.Enemies);
            var enemies = _scan;
            for (int i = enemies.Count - 1; i >= 0; i--)
            {
                var e = enemies[i];
                if (e == null || e.Dead || !GodotObject.IsInstanceValid(e)) continue;
                if (_hit.Contains(e.GetInstanceId())) continue;
                bool hitE;
                if (e.IsBoss)   // tall bosses: hittable up the whole body (cylinder), so the head + shoulder goblins can be struck
                {
                    float flat = new Vector2(GlobalPosition.X - e.GlobalPosition.X, GlobalPosition.Z - e.GlobalPosition.Z).Length();
                    float dy = GlobalPosition.Y - e.GlobalPosition.Y;
                    hitE = flat < e.Radius + Radius + 0.6f && dy > -(e.Radius + 0.6f) && dy < e.Radius * 3f;
                }
                else hitE = e.HitBy(GlobalPosition, Radius + 0.4f);   // (FIX) capsule spanning the whole body — was a sphere at the feet, so tall foes could only be hit low
                if (hitE)
                {
                    _hit.Add(e.GetInstanceId());
                    bool bcrit = Crit; float bdmg = Dmg * FlownMul;   // (FROZEN SNIPER) the further it flew, the harder it bites
                    if (!bcrit && Src != null && e.IsCritZone(GlobalPosition)) { bdmg *= Src.CritMult(); bcrit = true; }   // (NEW) head / shoulder-goblin hits always crit THE HOLLOW MOON
                    if (bcrit) e.CritHitReact(GlobalPosition);   // boss/goblin yelp (crit ping is played centrally in Hurt)
                    if (FrostSpear && FrostSpearFull && e.Frozen) { e.ShatterInstant(); Game.I.MyStats.Highlight++; }   // (NEW) full-charge / Glacial Impaler shatters a frozen foe (+ Frost highlight)
                    else e.Hurt(bdmg, DType, FromCombo, bcrit, direct: true);   // DIRECT projectile impact → triggers the hurt wince; the BEAM does the freezing
                    if (Vel.LengthSquared() > 0.01f) e.HitFrom(GlobalPosition - Vel.Normalized() * 25f);   // (NEW) idle zombie turns + investigates up the shot line
                    {   // (NEW) impact mark ON the enemy surface, facing outward, parented so it moves with them
                        var mn = GlobalPosition - e.GlobalPosition; mn.Y *= 0.35f;
                        mn = mn.LengthSquared() > 0.0001f ? mn.Normalized() : Vector3.Up;
                        Game.I.SpawnImpactMark(e.GlobalPosition + mn * (e.Radius * 0.9f), mn, e, DType, Radius);
                    }
                    if (Style == 2) Game.I.SpawnBrambleBurst(e.GlobalPosition, 0.8f, 3);   // (NEW) speared foes sprout brambles
                    if (Poison > 0f) e.Poison(Poison, PoisonDur);   // Verdant thorns: additive poison + slow
                    if (RootOnHit > 0f) e.Root(RootOnHit);          // full-charge thorn roots
                    Src?.OnHit(e, e.Dead, this);
                    if (MarkOnHit > 0f) e.MarkConduit(3f);   // (OVERHAUL) Conduit Swarm: leave a real CONDUIT mark (was a generic hex Mark — the "conduit" name now matches the code)
                    if (Arc > 0 && !_arced)   // (OVERHAUL) Living Current: chain to nearby un-hit foes on hit
                    {
                        _arced = true; Enemy prev = e;
                        for (int a = 0; a < Arc; a++)
                        {
                            Enemy nxt = null; float bd = 10f;
                            foreach (var o in Game.I.Enemies.ToArray())
                                if (o != null && !o.Dead && GodotObject.IsInstanceValid(o) && !_hit.Contains(o.GetInstanceId())) { float dd = prev.GlobalPosition.DistanceTo(o.GlobalPosition); if (dd < bd) { bd = dd; nxt = o; } }
                            if (nxt == null) break;
                            _hit.Add(nxt.GetInstanceId());
                            nxt.Hurt(ArcDmg, DType, FromCombo, false, direct: true);   // chain-arc is a direct strike too
                            Game.I.SpawnArcaneLightning(new List<Vector3> { prev.GlobalPosition + Vector3.Up, nxt.GlobalPosition + Vector3.Up }, 0.6f);
                            prev = nxt;
                        }
                    }
                    if (Splinter > 0 && !_splintered)   // (OVERHAUL) Splintering Moon: burst homing shards off the first foe struck
                    {
                        _splintered = true;
                        for (int s = 0; s < Splinter; s++)
                        {
                            float sa = s / (float)Splinter * Mathf.Tau + _age * 3f;
                            var sd = new Vector3(Mathf.Cos(sa), 0.12f, Mathf.Sin(sa)).Normalized();
                            var sh = new Bolt { Vel = sd * 26f, Dmg = SplinterDmg, Radius = Mathf.Max(0.2f, Radius * 0.6f), Tint = Tint, DType = DType, Src = Src, FromCombo = FromCombo, Homing = true, HomeSpeed = 30f, Turn = 7f, HomeDelay = 0.06f, Life = 1.3f };
                            Game.I.AddChild(sh); sh.GlobalPosition = GlobalPosition;
                        }
                    }
                    if (Full && !_modsFired) { Src?.ApplyChargedMods(GlobalPosition); _modsFired = true; }   // (FIX) mods trigger once, on the first foe hit — not per pierced enemy
                    if (Pierce > 0) { Pierce--; }
                    else { Game.I.Sfx?.Impact(DType); QueueFree(); return; }
                }
            }
        }

        // (NEW) ground contact — a flat mark where the bolt meets the terrain, then it disappears (the cosmetic
        // holy ray is exempt; a short arming window stops self-marking at the muzzle). No exceptions for the crescent.
        if (!_holyRay && _age > 0.05f)
        {
            float gy = Game.I.SurfaceHeight(GlobalPosition, GlobalPosition.Y);
            if (GlobalPosition.Y <= gy + 0.05f)
            {
                Game.I.SpawnImpactMark(new Vector3(GlobalPosition.X, gy + 0.02f, GlobalPosition.Z), Vector3.Up, null, DType, Radius);
                if (Style == 2) Game.I.SpawnBrambleBurst(new Vector3(GlobalPosition.X, gy, GlobalPosition.Z), 1.1f, 6);   // (NEW) landing erupts a bramble ring
                QueueFree(); return;
            }
        }

        foreach (var bl in Game.I.Blockers)
            if (new Vector2(GlobalPosition.X - bl.Pos.X, GlobalPosition.Z - bl.Pos.Z).Length() < bl.Radius)
            {   // mark on the structure/tree surface, then disappear
                var bn = new Vector3(GlobalPosition.X - bl.Pos.X, 0f, GlobalPosition.Z - bl.Pos.Z);
                bn = bn.LengthSquared() > 0.0001f ? bn.Normalized() : Vector3.Back;
                Game.I.SpawnImpactMark(new Vector3(bl.Pos.X + bn.X * bl.Radius, GlobalPosition.Y, bl.Pos.Z + bn.Z * bl.Radius), bn, null, DType, Radius);
                if (Style == 2) Game.I.SpawnBrambleBurst(GlobalPosition, 1.0f, 5);   // (NEW) brambles climb the struck surface
                QueueFree(); return;
            }

        // (NEW) structure walls (Decks) — bolts splat on fort/ruin walls instead of passing through; they still fly
        // OVER low walkable pads and over the top of a wall.
        foreach (var d in Game.I.Decks)
        {
            if (d.TopY < 1.8f || GlobalPosition.Y >= d.TopY) continue;
            float dx = GlobalPosition.X - d.Center.X, dz = GlobalPosition.Z - d.Center.Z;
            if (Mathf.Abs(dx) < d.Half.X && Mathf.Abs(dz) < d.Half.Y)
            {
                var bn = (d.Half.X - Mathf.Abs(dx) < d.Half.Y - Mathf.Abs(dz)) ? new Vector3(Mathf.Sign(dx), 0f, 0f) : new Vector3(0f, 0f, Mathf.Sign(dz));
                Game.I.SpawnImpactMark(GlobalPosition, bn, null, DType, Radius);
                if (Style == 2) Game.I.SpawnBrambleBurst(GlobalPosition, 1.0f, 5);
                QueueFree(); return;
            }
        }

        var pl = Game.I.Player;
        float far = pl != null ? GlobalPosition.DistanceTo(pl.GlobalPosition) : 0f;
        if (Life <= 0 || far > 95f)
            QueueFree();
    }
}
