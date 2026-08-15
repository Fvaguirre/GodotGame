using Godot;

// Respec.cs — the UNWEAVING STONE. When the world boss falls, a mossy waist-high shrine boulder heaves out of the
// spot where it died: one chance, for one minute, to unweave a spell combo or a charge modifier you regret.
// Dissolving one frees its slot AND refunds every level ever poured into it as fresh level-up rolls, so a build
// that dead-ended on a card taken at level 3 is recoverable without ending the run.
//
// The rock is PROCEDURAL (five squashed low-poly masses + moss patch geometry) rather than an authored GLB, for
// two reasons the authored one could not fix: it baked a plum albedo that read as obsidian, and it had the witch
// hat WELDED into the mesh — so the hat could never be tilted crooked, lifted when the spider comes out, twitched
// at idle, or given its own felt material. All four are the feature. The hat is a separate three-node rig on
// assets/models/avatar/hat.glb, and under it lives a WeaverSpider (bottom of this file) that does the unweaving.
//
// The rune grooves are CARVED TO FIT: one per special-ability SLOT, an upper band of tall cartouches for the spell
// combos and a lower band of round studs for the charge modifiers, laid out from the capacity Game hands in before
// AddChild. FinSlots+ModSlots is 3 at worst and 8 at best and it changes mid-run as the Coven legendaries land, so
// anything hard-coded to 3 (or to 5) is a bug: the stone and the on-screen rack must always agree.
//
// Deliberately LOCAL to each peer. Every warden respecs their own kit and nobody else's, so there is nothing for the
// host to arbitrate: it tells the clients where to raise their own copy (Net kind 84 carries a position and nothing
// else) and each machine owns its stone from there. Nothing about the ceremony goes on the wire.
public partial class RespecShrine : Node3D
{
    public const float Lifetime = 60f;    // one minute, then it sinks — this is meant to be a decision, not a menu you park in
    // Waist-high or slightly smaller. The shipping FP camera puts the warden's eye at 2.60 (Player.cs:1627), so she
    // stands ~2.77u and her waist is ~1.52u. 1.30 puts the crown just under the belt: you LOOK DOWN at this thing,
    // which is the whole difference between a shrine and a monolith. Judge it from an FP capture — beside the 4.8u
    // tp3 puppet it will look knee-high, and that is the tp3 rig disagreeing with the FP camera, not this number.
    // 2.60, doubled on the user's call: at 1.30 the shrine read as a garden ornament rather than something a boss
    // died on. Everything on the assembly is expressed against StoneH/HalfW, so this moves the hat, the sigil row,
    // the plant ring and the weaver's perches with it.
    public const float StoneH = 4.55f;    // crown of the rock, hat excluded
    public const float HalfW = 2.87f;     // the settled skirt's half-width — the real footprint (scales with StoneH)
    // hat.glb is registered byMaxDim, and its max dim is its BRIM — so this is the brim span, not the height.
    // 1.06 made the brim WIDER than the rock's shoulder and drove one side of the felt straight through the
    // boulder on the +roll: the hat has to sit ON the stone, not eat it.
    public const float HatBrim = 0.86f;
    public const int MaxGrooves = 8;      // FinSlots caps at 5 (Upgrade.cs:594) and ModSlots at 3 (Upgrade.cs:744)

    public static readonly Color Col = new Color(0.72f, 0.42f, 1f);              // arcane violet — unmaking belongs to no one element
    // DEAD is not "unlit violet" and it is not the stone's colour: it is DARKER than the rock it is carved into. A
    // groove that merely stops glowing reads as a groove that is currently dim; a groove that reads as a HOLE reads
    // as empty, and that difference is the whole lesson the player is being taught here.
    public static readonly Color DeadRune = new Color(0.035f, 0.030f, 0.045f);

    public bool Used = false;             // spent (used or expired) — the interact scan and the minimap pin drop it the instant this flips
    public float Life = Lifetime;
    public int Seed = 0;                  // set BEFORE AddChild. 0 ⇒ pick one. Same boss corpse ⇒ same rock on every peer.
    // Capacity SNAPSHOT, set before AddChild. _Ready runs on AddChild and Game assigns GlobalPosition after, so
    // neither the seed nor the groove count can be derived in here — they have to be handed in.
    public int FinSlotsAt = 2;
    public int ModSlotsAt = 1;
    public int GrooveCount => FinSlotsAt + ModSlotsAt;
    public int DebugGrooveCount => GrooveCount;

    // ---- stone palette --------------------------------------------------------------------------------------------
    // Weathered granite, cool grey-green and DARK. The previous values were a full stop brighter and warm, and under
    // this sun they rendered as a flat mud-tan sack — the one thing a shrine boulder must never be is beige. Two
    // stone values (not one) so the overlapping masses break apart instead of fusing into a single silhouette.
    private static readonly Color StoneCol = new Color(0.225f, 0.230f, 0.205f);
    private static readonly Color StoneDarkCol = new Color(0.135f, 0.142f, 0.126f);  // the second mass — a real value break, not a shade
    // WARM, not neutral-dark. At (0.082,0.088,0.076) the skirt took the sky's ambient straight on and rendered a cool
    // aubergine #2C2027 against warm brown terrain — the "dark plum disc laid on the grass" note. R and G are lifted
    // clear of B so the ambient cannot pull it purple; it is still the darkest value on the object.
    private static readonly Color StoneDampCol = new Color(0.108f, 0.098f, 0.076f);  // buried skirt: nearly black where rock meets ground
    private static readonly Color EarthCol = new Color(0.125f, 0.100f, 0.074f);      // the displaced-earth collar the rock heaved up
    private static readonly Color MossCol = new Color(0.185f, 0.300f, 0.125f);
    // Pulled a third of a stop down from (0.44,0.48,0.28): at that value the crust was BRIGHTER than the moss it rims
    // and read as a hard tan fringe around a green sticker rather than as the patch fading into the stone.
    // Down again from (0.315,0.345,0.215). Reviewers sampled the rendered crumbs at #A4915F — still the BRIGHTEST
    // element anywhere on the boulder, and ringing the dark moss patches they read as bone or teeth around eye
    // sockets. A crust that out-values the moss it is edging has stopped being a gradient and become jewellery.
    private static readonly Color LichenCol = new Color(0.215f, 0.235f, 0.145f);     // yellow-green crust — this is what makes rock read as OLD

    // The body ellipsoid, in _face-local space. Every groove is placed ON this surface analytically, so re-scaling
    // the body moves the whole carved set with it instead of leaving marks hovering off a rock that got wider.
    private static readonly Vector3 BodyExt = new Vector3(0.62f, 0.72f, 0.56f);
    // BodyRadial/BodyRings are LOAD-BEARING NUMBERS, not a look preference: a UV sphere's facet CENTRE sags inside the
    // ideal ellipsoid by ~r*(1-cos(half the facet angle)), and everything carved onto this rock is placed on the IDEAL
    // surface. At the old radial 8 / rings 5 that sag was ~0.047 — so every mark stood up to 5cm proud of the stone it
    // was supposed to be cut INTO, which is exactly the row of "little brown crates glued to a boulder" the reviewers
    // saw. At 16/9 the worst sag is ~0.022 and Clear is sized to it, so a mark can never be more than a couple of
    // millimetres off the shell. The chiselled read comes from the FOUR other masses and the skirt, not from this one.
    // 40x22, not 16x9. The old numbers were load-bearing ONLY because marks were carved onto this shell and had to stay
    // within a couple of millimetres of the ideal ellipsoid — a coarse sphere's facet centres sag inward and pushed the
    // marks proud. The slots are projected into the air now, so that constraint is gone with them, and the only thing
    // left to optimise for is the look: at 16x9 the boulder read as a faceted low-poly egg, which is the opposite of
    // the painterly world it sits in. One shrine object at a few thousand triangles is free on a fill-rate-bound
    // renderer — this costs vertices, which we have, not overdraw, which we do not.
    private const int BodyRadial = 40, BodyRings = 22;
    private const float Clear = 0.024f;

    // ONE carved band, read left to right in slot order. Combos are LONG VERTICAL strokes and modifiers are SHORT
    // HORIZONTAL notches — length and orientation carry the difference, never a second row of round studs. The old
    // two-row layout (framed rectangles above, circles below) manufactured a face: four lit windows and three eyes.
    //
    // Dropped from +0.10 to -0.06: the band has to live BELOW the hat's shadow footprint and BELOW where the weaver
    // stands, or the two most important things on the rock cover each other. At -0.06 the panel is at the boulder's
    // widest point (surface z ~0.55 against a brim that only reaches out 0.44), so it faces the player squarely and
    // nothing overhangs it.
    // Raised from -0.06: that height was chosen to duck UNDER a hat brim that no longer exists, and on the taller
    // stone it put the row down by the skirt. Mid-face is where the eye lands and where the reference art sits.
    private const float BandY = 0.04f;
    // 0.60 of the body's X half-extent, and NOT a hand-picked span: past that the surface normal starts to turn away
    // from the viewer and a mark lands on the shoulder that curves out of sight, which is how the right-hand notch
    // ended up breaking the silhouette with daylight under it.
    private const float BandMaxX = 0.372f;      // == BodyExt.X * 0.60
    private const float BandSpan = BandMaxX * 2f;
    private const float GroupGap = 0.6f;    // extra PITCH UNITS of air between the combo strokes and the modifier notches

    private static Mesh UnitBox => Vis.Box(Vector3.One);                  // ONE cached mesh behind every lip, bar, thread segment and sigil arc — sized per instance
    // 7x5, not 4x2. An 8-tri diamond resolves to a hard-edged SQUARE at mote size — the "flat magenta quads stuck on
    // the rock" note. 70 tris on eight nodes is nothing; a readable round speck is the whole point of the geometry.
    private static Mesh Speck => Vis.Sphere(0.5f, 1f, 7, 5);
    private static Mesh Bead => Vis.Sphere(0.5f, 1f, 12, 7);              // was 6x4 — a visible HEXAGON at refund-mote size

    private float _t, _heart = 3.6f;
    private RandomNumberGenerator _rng;
    private Node3D _rise;                 // the spawn heave and the sink both live here, so neither fights Game's GlobalPosition assignment
    private Node3D _face;                 // carries the body's -8 pitch; NO scale, or every square child would shear
    private OmniLight3D _light;
    private ShaderMaterial _stoneMat, _stoneDarkMat, _dampMat, _cutMat;
    private AudioStreamPlayer3D _hum;

    // ---- hat rig (three nodes on purpose: tweens write the pivot, per-frame sway writes the sway node, the
    // crooked base pose lives on the mesh. Collapse them onto one node and the tween and the sway fight, which
    // looks like a physics bug and is not.)
    // Rest pose in ONE place — lift, drop and twitch all tween back to it, and three hand-typed copies is how the
    // hat ends up settling somewhere it was never built.
    // 1.35, not 1.215. The boulder's CROWN is at StoneH = 1.30 and the brim mesh's lowest point sits exactly at this
    // node's Y (PropGlb bakes every prop's feet to the origin) — so at 1.215 the rock was 8.5cm THROUGH the felt and
    // the crook's roll drove the low lobe of the brim another 7cm into the shoulder. That is the oval of rock-tan
    // showing through the hat. 1.35 clears the crown at every yaw with the crook applied; see BuildHat for the roll.
    private static readonly Vector3 HatRest = new Vector3(0.035f, 1.35f, -0.02f);
    // `static readonly`, not `const`: a compile-time constant false makes the BuildHat() call provably unreachable
    // and the build stops being 0/0. This also keeps the whole hat rig compiled and one edit away from returning.
    public static readonly bool ShowHat = false;   // see BuildHat's call site — off until the spider takes the crown
    // Spider parked too. Her silhouette is not right yet (the legs fan up and back instead of reaching down to the
    // rock) and a half-built creature on an otherwise finished shrine drags the whole object down. Every call into
    // her is null-safe, so this leaves the class compiled and one flag away from returning rather than ripping the
    // rig out and having to write it twice.
    public static readonly bool ShowSpider = false;
    // The unweave THREAD is parked too. It is still the old box-segment chain — which is exactly what it looks like —
    // and its animation is a straight slide rather than anything that reads as unravelling. It should be rebuilt on
    // energy_trail.gdshader like the sigil filaments, so it is off rather than shipping a primitive next to art that
    // finally works. BeginThread/ClearThread/TickThread stay live so turning it back on is one flag.
    public static readonly bool ShowThread = false;
    // The AUTHORED rigged spider (Weaver.cs), separate from the old primitive WeaverSpider above so the harness's
    // assertions about that one stay correctly switched off while this is evaluated on its own.
    public static readonly bool ShowWeaver = true;
    private Node3D _hatPivot, _hatSway;
    private MeshInstance3D _hatMesh;
    private bool _hatBusy, _hatLifted;
    private float _twitchT, _hatSpike;
    public bool HatLifted => _hatLifted;

    // ---- grooves --------------------------------------------------------------------------------------------------
    private Node3D[] _rune;
    private MeshInstance3D[][] _runeBar;              // [slot][bar] — the untieable knot
    private StandardMaterial3D[] _runeMat;
    private StandardMaterial3D _deadMat;
    private bool[] _runeLit, _untied;
    private float[] _runeX;
    private Vector3[] _runeLocal, _runeNormal;        // _rise-local centre + outward normal
    private float _slotPoll;

    // ---- PROJECTED SIGILS ------------------------------------------------------------------------------------------
    // The slot marks do NOT live on the rock any more. Three rounds of reviewers rejected every carved variant we
    // tried — cut too shallow and nothing reads, cut deep enough to read and the mark's own mouth stands proud and
    // becomes "a brown matchbox glued to a boulder" — and on top of that the band was permanently fighting the hat's
    // shadow above it, the skirt below it and the interact prompt drawn straight across it. So the stone PROJECTS
    // them instead: a floating glyph of the ability's damage type, hanging in the air off the rock's front face, lit
    // in that damage type's own colour, with a soft beam tying it back to the stone. Nothing to occlude, nothing to
    // mis-cut, and the colour language finally lands because the glyph IS the light rather than a dark slot with a
    // little light in it. An empty slot projects nothing at all — the clearest "this slot is free" there is.
    private const float ProjDist = 0.40f;             // how far off the surface the glyph floats, along the local normal
    // LIFTED clear of the anchor row. The rune anchors sit low on the face (BandY) because that is where a CARVED band
    // had to live to stay out of the hat's shadow — but a projection has no such constraint, and inheriting that height
    // put the glyphs down at the dirt line, tangled with the ground and the interact prompt. Floating them a third of a
    // unit higher puts them in open air at chest height, which is where the eye goes first.
    // 0.06, was 0.34. These are FACE-LOCAL units and _face is now scaled by StoneH/1.30 (=3.5 on the 4.55 stone),
    // so BandY and ProjLift compound and then get multiplied: 0.16 + 0.34 came out as ~1.75 WORLD units of lift and
    // put the row at roughly 83% of the stone's height, sitting up by its crown. Together these now total ~0.10
    // local, which lands the sigils across the middle of the face where the eye actually goes.
    private const float ProjLift = 0.06f;
    private const float GlyphR = 0.095f;              // glyph half-size — 0.062 resolved to a few pixels at approach distance
    private const float ProjFit = 1.45f;              // quad-to-art ratio; MUST match the `fit` uniform in sigil_projection.gdshader
    private static Shader _sigilShader, _trailShader;
    private static Shader SigilShader => _sigilShader ??= GD.Load<Shader>("res://shaders/sigil_projection.gdshader");
    private static Shader TrailShader => _trailShader ??= GD.Load<Shader>("res://shaders/energy_trail.gdshader");
    private Node3D[] _proj;                          // one per slot, parented to the rune anchor
    private bool _authoredRock;   // true once the modelled shrine stone loaded — gates off the primitive moss
    private Vector3 _rockR, _rockC;   // the authored stone's own ellipsoid — what the weaver actually crawls
    private float _rockScale = 1f;
    private Weaver _weaver;       // the authored rigged spider, procedurally gaited (Weaver.cs)
    private bool _weaverBit;      // the ceremony holds until she has reached the mark and closed on it
    private float _weaverWait;    // …but only for so long — see the timeout in TickCeremony
    private ShaderMaterial[] _beamMat;               // energy_trail.gdshader — the filament web back to the rock
    private ShaderMaterial[] _projMat;               // sigil_projection.gdshader — the glyph is DRAWN per pixel, not modelled
    private MeshInstance3D[] _beam;
    private int[] _glyph;                             // damage-type index that picked the stroke pattern

    // ---- idle motes -----------------------------------------------------------------------------------------------
    private const int Motes = 8;
    private const float MoteCycle = 9f;
    private Node3D _moteRoot;
    private readonly MeshInstance3D[] _mote = new MeshInstance3D[Motes];
    private readonly float[] _moteSeed = new float[Motes];
    private float _chimeT; private int _chimeStep;

    // ---- thread / ceremony ----------------------------------------------------------------------------------------
    private const int Segs = 26;   // 12 made every segment a quarter-metre SLAB; at 26 each one is a stitch, and the ones nearest the eye taper away
    // Parented to Game.I, NOT to the stone: the sink tween drops _rise a metre and a half underground and would
    // drag a thread that is supposed to end in front of the player's face down the hole with it.
    private Node3D _world;
    private MeshInstance3D[] _seg; private MeshInstance3D _bead;
    private StandardMaterial3D _thin, _mid, _hot;
    private Color _dt = Colors.White;
    private int _threadSlot = -1;
    private float _taut = 1f, _twist = 4f;
    private Vector3 _threadA, _threadB, _threadC;
    private bool[] _segFree; private Vector3[] _segPos, _segVel; private float[] _segSpin, _segShrink, _segLen, _segAng; private Basis[] _segBasis;
    private Node3D _sigil; private Vector3 _sigilPos; private MeshInstance3D[] _arc;
    private float _cerT = -1f; private int _cerSlot = -1;
    // True from the moment an unweave starts until the burst has finished and the mark has gone. Game waits on this
    // before opening the refund level-up, so the two clocks cannot drift apart into the level-up landing on top of
    // the effect it is supposed to follow.
    public bool Unweaving => _cerT >= 0f;
    // …and SHE has to be finished too. The burst value reaching 1 only says the MARK is gone; if she is still
    // climbing, still holding the rear, or still settling, the performance is not over and the level-up must not
    // take the screen. Waiting on the sigil alone is why it kept opening early.
    // Exact ceremony state, for the harness. "she posed but nothing burst" is a claim about which link in the
    // chain broke, and only the flags can say.
    public string DebugCeremony => $"y {(_weaver != null ? _weaver.Position.Y : 0f):0.00} seatY {(_weaver != null ? _weaver.DebugSeatY : 0f):0.00} togo {(_weaver != null ? _weaver.DebugToGo : -1f):0.00} arriveR {(_weaver != null ? _weaver.DebugArriveR : -1f):0.000} " +
        $"cerT {_cerT:0.00} present {_cerPresenting} burst {_cerBursting} " +
        $"phaseT {_cerPhaseT:0.00} arrived {(_weaver == null ? "n/a" : _weaver.Arrived.ToString())} " +
        $"biting {(_weaver == null ? "n/a" : _weaver.Biting.ToString())}";

    public bool DebugWeaverAtSeat => _weaver != null && _weaver.AtSeat;
    public float DebugWeaverRear => _weaver != null ? _weaver.RearNow : 0f;
    public bool DebugPresenting => _cerPresenting;
    // Was the mark she pulled actually switched off? Answered from the NODE, not from a flag we set ourselves.
    public bool DebugSlotHidden(int slot) =>
        _proj != null && slot >= 0 && slot < _proj.Length && _proj[slot] != null && !_proj[slot].Visible;
    public bool DebugCeremonyBurst => _cerBursting || _cerT < 0f;
    // (HARNESS) How much of the row is actually showing a sigil, read off the NODES — so a stone that carved eight
    // grooves but only lit five cannot report eight. (Groove count is DebugGrooveCount, further up.)
    public int DebugLitCount
    {
        get
        {
            if (_proj == null) return 0;
            int n = 0;
            for (int i = 0; i < _proj.Length; i++) if (_proj[i] != null && _proj[i].Visible) n++;
            return n;
        }
    }
    // The MARK's own clock, in seconds — 0 at the start of the wind-up, PopAt*BurstDur at the pop, BurstDur when the
    // mark is gone. This is what maps a capture onto the beat it was supposed to photograph.
    public float DebugCeremonyPhase => _cerBursting ? _cerPhaseT : (_bfx != null && GodotObject.IsInstanceValid(_bfx) ? _bfxT : 0f);
    // (HARNESS) The burst is real geometry now, so it can be counted and measured rather than judged from a frame
    // that may or may not have landed on it. Alive = pieces still inside their own lifetime; Spread = how far the
    // furthest one has travelled, in glyph radii. Debris that spawns and never moves reads as ALIVE but SPREAD 0 —
    // which is exactly what a parked instance, a zero basis or a dead velocity would produce.
    public int DebugBurstAlive
    {
        get
        {
            if (_bfx == null || !GodotObject.IsInstanceValid(_bfx)) return 0;
            int n = 0;
            for (int i = 0; i < StreakN; i++) if (_bsAge[i] < 1f) n++;
            for (int i = 0; i < MoteN; i++) if (_bmAge[i] < 1f) n++;
            return n;
        }
    }
    public float DebugBurstSpread
    {
        get
        {
            if (_bfx == null || !GodotObject.IsInstanceValid(_bfx) || _bfxUnit <= 0f) return 0f;
            float m = 0f;
            for (int i = 0; i < StreakN; i++) if (_bsAge[i] < 1f) m = Mathf.Max(m, _bsP[i].Length());
            for (int i = 0; i < MoteN; i++) if (_bmAge[i] < 1f) m = Mathf.Max(m, _bmP[i].Length());
            return m / _bfxUnit;
        }
    }

    public bool WeaverBusy => _weaver != null && (!_weaver.Arrived || _weaver.Biting);
    // BOUNDED. Waiting on her unconditionally is a DEADLOCK: the 12s watchdog rescues the ceremony (the mark shakes,
    // bursts and clears _cerT) but Arrived can stay false forever if her surface walk never converges — measured at
    // "extension 3.72 of reach · moving True" — and then Performing never clears, the refund's level-up never opens,
    // and a build's worth of levels is permanently unspendable with the mark already gone. The mark bursting is the
    // real signal: the burst is CHAINED off her presentation, so by the time it completes she has done her part. The
    // tail below is only so a settling frame or two does not land the level-up on top of her, and it cannot hang.
    public bool Performing => Unweaving || (WeaverBusy && _cerTail > 0f);
    private float _cerTail;
    private float _cerBurstWait;   // how long the burst has been ORDERED but held; see the backstop in TickCeremony
    private bool _cerPresenting, _cerBursting; private float _cerPhaseT, _cerCarryT;   // see the event chain kicked off in Unweave
    private float _cerSpan0;   // mark→seat distance in _face space, captured at commit: the thread's slack is spent against THIS
    private float _cerLen0 = -1f;   // …and the run's length at the START of the carry, which is where slack = 1 actually sits
    // (HARNESS) How straight the carried thread actually is, 0 = fully slack, 1 = dead taut. "It never goes taut" is a
    // claim about a number, and until this existed the number could not be read.
    // -1 means NOT YET MEASURED. Defaulting the backing field to 0 made the first ceremony of every run report a
    // perfectly slack thread before the ribbon had been built even once — a stale read that looked like the one
    // healthy sample in the set and made the other seven look broken by comparison.
    public float DebugThreadTaut => _cerTautNow;
    private float _cerTautNow = -1f;
    private bool _dusted;
    private bool _clockHeld;   // the menu had the clock last frame — leaving it restarts the window (see _Process)
    public bool Unravelling => _cerT >= 0f;

    // ---- refund motes ---------------------------------------------------------------------------------------------
    private const int MoteCap = 8;   // BUDGET CAP. A 20-level refund as 20 nodes is the uncapped fan-out that froze MP once; past eight the eye stops counting anyway, and "a lot" is a SIZE problem, not a COUNT problem.
    private MeshInstance3D[] _rm; private Vector3[] _rmFrom, _rmBow; private float[] _rmT, _rmDelay;
    private int _rmCount;

    private WeaverSpider _spider;
    public string DebugSpiderState => _spider != null ? _spider.DebugSpiderState : "None";
    // (HARNESS) The state string proved NOTHING: the weaver reported Reach in every capture of the rejected build
    // while being placed inside the boulder, so the scenario passed and no reviewer could find her. Visibility and
    // an ellipsoid-normalised radius are the two things that can actually catch that — >1 means she is standing
    // proud of the ideal shell, <1 means she is buried in it.
    public bool DebugSpiderVisible => _spider != null && GodotObject.IsInstanceValid(_spider) && _spider.Visible;
    // (HARNESS) …and NONE of the three above says anything about what is actually on screen: they all read _spider,
    // the DISABLED primitive (ShowSpider = false), so a run printed "visible=False shellRadius=-1.00 spider=None"
    // while the real authored weaver was hanging off the side of the rock in every capture. These read the WEAVER,
    // and they report the two numbers that can catch the failure the user keeps rejecting: how far her planted toes
    // are from the rock's own triangles, and how much of each leg the stance is using (1.0 = a straight spoke).
    public bool DebugWeaverOn => _weaver != null && GodotObject.IsInstanceValid(_weaver);
    public Vector3 DebugWeaverPos => DebugWeaverOn ? _weaver.Position : Vector3.Zero;
    public Vector3 DebugWeaverNormal => DebugWeaverOn ? _weaver.SurfaceUp : Vector3.Up;
    public float DebugWeaverFootResidual => DebugWeaverOn ? _weaver.FootResidual() : -1f;
    public float DebugWeaverExtension => DebugWeaverOn ? _weaver.MaxExtension() : -1f;
    public float DebugWeaverEta => DebugWeaverOn ? _weaver.Eta : -1f;
    public bool DebugWeaverArrived => DebugWeaverOn && _weaver.Arrived;
    // (HARNESS) The two counters that were SCREAMING through a run the scenario still shipped as a pass on the walk.
    // A gather is the walker quietly clamping an unreachable foot target into a straighter leg, and the belly
    // constraint binding is the stone coming up through her — both are frames the player is looking at a broken
    // pose, so they are readable as numbers and not just as text inside a warning.
    public int DebugWeaverGatherFrames => DebugWeaverOn ? _weaver.GatherFrames : 0;
    public int DebugWeaverBellyFrames => DebugWeaverOn ? _weaver.BellyFrames : 0;
    public string DebugWeaver => DebugWeaverOn ? _weaver.Diag() : "no weaver";
    // Send her across the rock with no menu up, so the descent can be photographed at all (every capture of the walk
    // so far was framed on the rack with the crown above the top of the frame).
    public void DebugWeaverWalk(int slot) { if (DebugWeaverOn && _rune != null && slot >= 0 && slot < _rune.Length) _weaver.WalkTo(WeaverPerch(slot), WeaverBudget); }
    public void DebugWeaverHome() { _weaver?.GoHome(WeaverBudget); }
    public float DebugSpiderRadius()
    {
        if (_spider == null || !GodotObject.IsInstanceValid(_spider) || _rise == null) return -1f;
        var l = _rise.ToLocal(_spider.GlobalPosition) - new Vector3(0f, 0.58f, 0f);
        return new Vector3(l.X / BodyExt.X, l.Y / BodyExt.Y, l.Z / BodyExt.Z).Length();
    }

    public override void _Ready()
    {
        _rng = new RandomNumberGenerator();
        _rng.Seed = (ulong)(Seed != 0 ? Seed : (int)GD.Randi());
        _t = _rng.RandfRange(0f, 6.28f);

        // Clamp the SNAPSHOT itself, not a derived count, so GrooveCount always names what was actually carved —
        // the harness asserts stone == UI and a silently-truncated build would make that assertion a lie.
        FinSlotsAt = Mathf.Clamp(FinSlotsAt, 1, 5);
        ModSlotsAt = Mathf.Clamp(ModSlotsAt, 1, 3);

        _stoneMat = Vis.Stone(StoneCol);
        // A second, DARKER stone. macroValue is cranked so the mass carries its own cracks and value break instead of
        // rendering as one uniform lump — "there is no surface incident anywhere on it" was the note.
        _stoneDarkMat = Vis.Painterly(StoneDarkCol, rough: 0.98f, roughVar: 0.12f, macroValue: 0.26f, macroHue: 0.03f, macroScale: 0.55f, detailScale: 5.0f, detailValue: 0.16f);
        _dampMat = Vis.Stone(StoneDampCol);
        // The cut itself: near-black, matte, no emission of any kind. A dark stroke on stone is what a chisel mark
        // LOOKS like — the previous raised lintel/jamb/sill frames read as window recesses.
        _cutMat = Vis.Painterly(new Color(0.048f, 0.046f, 0.042f), rough: 1f, roughVar: 0.04f, macroValue: 0.10f, macroHue: 0f, macroScale: 0.7f, detailScale: 11f, detailValue: 0.10f);
        var moss = Vis.Painterly(MossCol, rough: 1f, roughVar: 0.06f, macroValue: 0.20f, macroHue: 0.05f, macroScale: 0.45f, detailScale: 7.5f, detailValue: 0.16f);
        var lichen = Vis.Painterly(LichenCol, rough: 1f, roughVar: 0.06f, macroValue: 0.22f, macroHue: 0.06f, macroScale: 0.60f, detailScale: 9f, detailValue: 0.18f);
        _deadMat = Game.Toon(DeadRune, 1f, 0f, 0f);   // rim 0: a rim light on a dead groove puts the highlight straight back on it

        // Everything hangs off _rise so the heave (and the sink) can be tweened WITHOUT touching this node's own
        // Position — SpawnRespecStone assigns GlobalPosition AFTER AddChild and a tween on `this` would fight it.
        _rise = new Node3D { Position = new Vector3(0f, -1.45f, 0f) };
        AddChild(_rise);

        BuildBoulder(moss);
        BuildFace(moss, lichen);
        BuildGrooves();
        // HAT OFF for now, on the user's call: against the authored carved stone the felt cone was cheapening the
        // whole object — a prop sitting on a shrine rather than part of one. The crown it was covering is where the
        // spider will live, so this is a hole to be filled rather than something to redesign around.
        // Every hat reference is null-guarded (LiftHat/DropHat/Twitch all early-out on _hatPivot, and the idle sway
        // checks _hatSway), so leaving it unbuilt is safe rather than needing the rig torn out.
        if (ShowHat) BuildHat();
        BuildPlants();
        BuildMotes();

        // One light, and it is a CANDLE, not a searchlight. Game.AddBeacon is banned here for washing the grove violet
        // — but a range-3.4 / energy-0.55 violet omni on a 1.30u object did the same thing at half the size: it blew a
        // hard-edged near-white pool roughly six boulder-widths across and stained the terrain magenta. Range now ends
        // barely past the moss ring (2 x HalfW), the energy is a quarter of what it was, and the colour is a warm
        // near-neutral so NOTHING violet touches the ground or the rock's albedo.
        _light = new OmniLight3D
        {
            OmniRange = 1.7f,
            LightEnergy = 0.22f,
            LightColor = new Color(1f, 0.91f, 0.80f),
            ShadowEnabled = false,                      // (PERF) a shadow-casting omni is a whole cubemap pass for a 60-second prop
            // OUTSIDE THE SHELL. At z = 0.26 this omni sat INSIDE the body (whose front surface is at z ~0.55 at that
            // height), so every fragment of the carved face had the light behind its own normal and received nothing
            // from it — the band was lit by ambient alone, which is a large part of why "grooves_front" read as a
            // blank dome. 0.74 puts it a hand's width off the panel where it rakes the cuts edge-on.
            Position = new Vector3(0f, 0.78f, 0.74f)
        };
        _rise.AddChild(_light);

        // One continuous ambience layer, node-owned so it dies with the stone. A second overlapping loop on a 60s
        // prop is exactly the drone this is trying to avoid, so the thread's singing partials live inside this one.
        var hs = Sfx.StoneHumStream();
        if (hs != null)
        {
            _hum = new AudioStreamPlayer3D { Stream = hs, Autoplay = true, VolumeDb = -24f, MaxDistance = 13f, UnitSize = 2.5f };
            _rise.AddChild(_hum);
        }

        if (ShowWeaver)
        {
            // Rides the crown — the seat the hat used to occupy, which is where she is meant to live.
            _weaver = new Weaver();
            _rise.AddChild(_weaver);
            if (!_weaver.Build(StoneH * 0.19f)) { _weaver.QueueFree(); _weaver = null; }
            else
            {
                float fs = StoneH / 1.30f;
                // OFF THE AXIS, toward the CARVED FACE (+Z). Seat() picks the meridian she walks down from the
                // direction she is spawned in, and dead on the crown's axis that direction is Atan2(0, 0) — zero by
                // accident of the library, not by intent. It happened to land on +Z, which is the face and is where
                // the marks are, so the errand was cheap by luck; a rock or a rig that moved the face would have
                // seated her on the far flank and spent the ceremony's entire budget on the opening turn.
                // BEHIND the apex, not in front of it. On a pointed stone the front slope tips her face DOWN at
                // the ground; sitting back past the peak puts her on the rear slope, so the same surface-normal
                // alignment tilts her face UP and she meets the player's eye instead of studying her own feet.
                // She is then yawed to face front (+Z, the carved face) so the player sees her head-on.
                _weaver.Position = new Vector3(0f, StoneH * 0.930f, StoneH * 0.045f);   // FRONT of the peak, not behind it: sat back she was hidden by the ridge from the only angle the player ever
                // looks from. Height is just under the tip because the radial shell has no angular resolution where the
                // radius goes to zero, so feet planted ON the apex land INSIDE the real cone (measured: 0.082u buried).
                // Prefer the authored rock's measured shell; fall back to the procedural ellipsoid only if that
                // model failed to load and the primitive boulder is what is standing there.
                // Sample the rock's REAL silhouette when we have the authored mesh; the ellipsoid is only the
                // fallback for the primitive boulder.
                var rockMesh = _authoredRock ? GD.Load<Mesh>("res://assets/models/structures/unweaving_rock.obj") : null;
                if (rockMesh != null) _weaver.SetShellFromMesh(rockMesh, _rockScale, StoneH * 0.010f);
                else _weaver.SetSurface(new Vector3(0f, 0.58f * fs, 0f), BodyExt * fs, StoneH * 0.045f);
                _weaver.Speed = 0.2f;
            }
        }

        if (ShowSpider)
        {
        _spider = new WeaverSpider();
        _rise.AddChild(_spider);
        _spider.Build(StoneH, BrimLocal(), BrimNormal(), LipLocal(), LipNormal(), FaceLocal(), FaceNormal());
        }

        _twitchT = _rng.RandfRange(4f, 6f);   // the FIRST twitch lands while the player is still walking up — a twitch nobody sees is a twitch that did not happen
        _chimeT = _rng.RandfRange(3f, 6f);

        // A 1.30u rock cannot be found by being big, so it is found by MOVING. The Back/Out overshoot is doing real
        // work: the rock lurches past its resting height and drops back, which is what heaved-out-of-the-earth looks
        // like as opposed to rose-on-a-lift.
        var rise = CreateTween();
        rise.TweenProperty(_rise, "position", Vector3.Zero, 1.10f).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
        // TRUTHFUL ON FRAME ONE. The old code lit EVERY groove in the shrine's violet for the 1.10s of the heave and
        // only ran RefreshSlots afterwards — so the first second of the stone's life showed an empty slot glowing
        // exactly like an occupied one, in a colour that belongs to no ability. The grooves are built dead (above)
        // and told the truth here, before anybody can look at them.
        RefreshSlots();
    }

    public override void _ExitTree()
    {
        // The thread and the refund motes live under Game.I so the sink cannot eat them — which means nothing else
        // will ever clean them up if the stone is freed out from under a running ceremony (portal, SoftResetRun).
        if (_world != null && GodotObject.IsInstanceValid(_world)) _world.QueueFree();
        _world = null;
        // Same problem, same answer, for the burst debris: it is parented to Game.I so the sink cannot drag it
        // underground, and nothing but this drives it. Unweave with a second left on the clock and the stone is gone
        // while the embers are still in the air — without this they would sit in the scene, un-ticked, forever.
        if (_bfx != null && GodotObject.IsInstanceValid(_bfx)) _bfx.QueueFree();
        _bfx = null;
    }

    // ================= BUILD =================

    // One stone mass. `s` is the base half-extent triple; the seed only ever multiplies it by 0.92..1.08 per axis and
    // adds +/-14 deg of yaw, so NO seed can wreck the silhouette — the worst case is the same rock 8% wider.
    private MeshInstance3D Mass(Mesh m, Material mat, Vector3 pos, Vector3 s, Vector3 rot, int vseed, bool jitter = true)
    {
        var mi = new MeshInstance3D { Mesh = m, MaterialOverride = mat };
        mi.Position = pos;
        mi.Scale = jitter ? new Vector3(s.X * _rng.RandfRange(0.92f, 1.08f), s.Y * _rng.RandfRange(0.92f, 1.08f), s.Z * _rng.RandfRange(0.92f, 1.08f)) : s;
        mi.RotationDegrees = rot + (jitter ? new Vector3(0f, _rng.RandfRange(-14f, 14f), 0f) : Vector3.Zero);
        Vis.VarySeeded(mi, vseed, 0.030f, 0.075f);   // per-part hue/value drift — an INSTANCE uniform, so it costs no material and no draw call
        _rise.AddChild(mi);
        return mi;
    }

    // The authored shrine stone. Returns false if it is not on disk, so the caller falls back to the procedural rock.
    //
    // Normalised HERE rather than through PropGlb because PropGlb loads .glb via PackedScene and this asset is an
    // .obj, which Godot imports as a bare Mesh. Same normalising contract though: measure the AABB, scale so the
    // stone stands exactly StoneH tall, and sit it centred on XZ with its base at y=0 — everything else on this
    // shrine (hat anchor, sigil row, plants, the weaver's perches) is expressed against StoneH and HalfW, so if the
    // model is ever swapped for another the whole assembly moves with it instead of floating off a rock that
    // changed shape.
    private bool BuildAuthoredRock()
    {
        var mesh = GD.Load<Mesh>("res://assets/models/structures/unweaving_rock.obj");
        if (mesh == null) { GD.PushWarning("[respec] authored rock missing — using the procedural boulder"); return false; }
        var ab = mesh.GetAabb();
        if (ab.Size.Y <= 0.0001f) return false;

        float k = StoneH / ab.Size.Y;
        var mi = new MeshInstance3D
        {
            Mesh = mesh,
            Scale = new Vector3(k, k, k),
            // -centre on XZ, -min on Y, all in the mesh's own units, then scaled with it
            Position = new Vector3(-(ab.Position.X + ab.Size.X * 0.5f) * k, -ab.Position.Y * k, -(ab.Position.Z + ab.Size.Z * 0.5f) * k),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.On
        };
        _rise.AddChild(mi);
        _authoredRock = true;
        // Remember the REAL shell so the weaver crawls the rock that is actually there. BodyExt describes the
        // PROCEDURAL boulder and is far wider than this stone (2.17 vs 1.47 on X), so hugging it left her clinging
        // to thin air half a metre off the flank. Pulled in slightly because the model tapers toward its crown and
        // an ellipsoid through its widest point would otherwise stand her off the narrow upper half.
        _rockR = new Vector3(ab.Size.X * 0.5f * k * 0.88f, ab.Size.Y * 0.5f * k, ab.Size.Z * 0.5f * k * 0.88f);
        _rockC = new Vector3(0f, ab.Size.Y * 0.5f * k, 0f);
        _rockScale = k;
        GD.Print($"[respec] authored rock: aabb={ab.Size} scale={k:0.000} -> {StoneH:0.00}u tall");
        return true;
    }

    private void BuildBoulder(ShaderMaterial moss)
    {
        // THE COLLAR — displaced earth the rock shoved up as it heaved out, and it is SIX IRREGULAR LUMPS, never one
        // disc. The single squashed 8-gon this replaces was the "flat, hard-edged polygonal apron" note verbatim: one
        // straight facet edge ran clean across the terrain with the grass texture continuing unbroken underneath it,
        // and a circular outline reads as a coaster no matter what colour it is. Each lump is scaled non-uniformly,
        // yawed, and sunk so its bottom is below the terrain plane — so the outline is broken everywhere and there is
        // no ring, and the seam where rock meets ground is soil rather than a rim.
        var earth = Vis.Painterly(EarthCol, rough: 1f, roughVar: 0.10f, macroValue: 0.26f, macroHue: 0.05f, macroScale: 0.6f, detailScale: 6f, detailValue: 0.20f);
        for (int i = 0; i < 6; i++)
        {
            float a = i * Mathf.Tau / 6f + _rng.RandfRange(-0.34f, 0.34f);
            float r = HalfW * _rng.RandfRange(0.80f, 1.05f);
            float w = _rng.RandfRange(0.30f, 0.52f);
            Mass(Vis.Sphere(1f, 2f, 20, 11), earth,
                 new Vector3(Mathf.Cos(a) * r, _rng.RandfRange(-0.135f, -0.085f), Mathf.Sin(a) * r),
                 new Vector3(w, _rng.RandfRange(0.16f, 0.24f), w * _rng.RandfRange(0.55f, 0.95f)),
                 new Vector3(0f, Mathf.RadToDeg(a) + 90f, 0f), 7 + i * 13);
        }
        // The settle. The skirt is sunk another 0.06 and its bottom sits at -0.50, i.e. deeply BURIED — the rock has to
        // BITE into the soil, not stand on it. A nearly black value where rock meets ground is the cheapest
        // hundred-years-old cue there is, and burying the bottom facet means no straight base edge is ever in silhouette.
        Mass(Vis.Sphere(1f, 2f, 22, 12), _dampMat, new Vector3(0f, -0.12f, 0f), new Vector3(HalfW * 1.02f, 0.38f, 0.80f), Vector3.Zero, 11);
        // THE MASS. Crown lands exactly at StoneH and the ideal ellipsoid is exactly BodyExt — NO jitter and NO yaw
        // here on purpose: Surface()/SurfaceNormal() place every carved mark and every one of the weaver's perches on
        // this ellipsoid, and an 8% scale jitter plus 20-34 deg of yaw pushed the real shell up to 0.07u proud of the
        // ideal one. That buried the grooves and swallowed the spider whole — it is why she is in no capture at all.
        // Variation comes from the four masses around it instead, which is where it belongs.
        // BodyRadial/BodyRings, NOT a hand-typed pair: this shell has to stay within Clear of the ideal ellipsoid or
        // every carved mark stands proud of it. See the constant for the arithmetic.
        // THE AUTHORED ROCK, when it imported. A carved, textured, hand-modelled shrine stone beats anything an
        // arrangement of squashed spheres can be talked into being — that arrangement is what three rounds of
        // reviewers and the user both called primitive. The procedural masses below stay as the fallback so a
        // missing or failed import still leaves a usable interactable rather than an invisible one you can press E on.
        if (BuildAuthoredRock()) return;

        Mass(Vis.Sphere(1f, 2f, BodyRadial, BodyRings), _stoneMat, new Vector3(0f, 0.58f, 0f), BodyExt, new Vector3(-8f, 0f, 0f), 23, false);
        // Fuses into the back-left so the silhouette is not one egg. Radial 6 = hard facets against the body's 16, and
        // the DARK stone so the two masses read as two rocks rather than one smooth blob.
        Mass(Vis.Sphere(1f, 2f, 20, 11), _stoneDarkMat, new Vector3(-0.36f, 0.60f, -0.26f), new Vector3(0.44f, 0.36f, 0.40f), new Vector3(12f, -40f, -16f), 37);
        // A chipped outcrop breaking the front-right lower edge. Rings 3 is almost polyhedral — it reads as a fracture.
        // Dropped from y 0.26 to 0.17 and pushed out to x 0.50: the band moved DOWN to BandY, and at the old position
        // this lump's top corner came up into the right-hand end of the carved run and broke it.
        Mass(Vis.Sphere(1f, 2f, 18, 10), _stoneDarkMat, new Vector3(0.50f, 0.17f, 0.22f), new Vector3(0.30f, 0.20f, 0.26f), new Vector3(-18f, 33f, 22f), 53);
        // A broken shelf half-sunk against the front-left base. Sunk far enough that only its top corner shows above
        // the collar — a straight edge is welcome as an ACCENT, never as the object's base.
        Mass(Vis.Box(new Vector3(0.42f, 0.10f, 0.32f)), _dampMat, new Vector3(-0.48f, 0.055f, 0.30f), Vector3.One, new Vector3(-12f, -27f, 15f), 71, false);

        // THE GROUND CRACK, as three IRREGULAR lumps rather than one flat disc. The disc was a 10-gon plate with
        // straight facet edges sitting proud of the terrain — a coaster. These sit low, overlap, and their bottoms
        // are under the ground plane, so the seam where rock meets earth is green crust and nothing else.
        float[] ca = { 0.5f, 2.4f, 4.4f };
        float[] cr = { 0.30f, 0.46f, 0.38f };
        for (int i = 0; i < 3; i++)
        {
            float a = ca[i] + _rng.RandfRange(-0.4f, 0.4f);
            float s = 0.52f + _rng.RandfRange(0f, 0.20f);
            _rise.AddChild(new MeshInstance3D
            {
                Mesh = Vis.Sphere(1f, 2f, 20, 11), MaterialOverride = moss,
                Position = new Vector3(Mathf.Cos(a) * cr[i], 0.035f, Mathf.Sin(a) * cr[i]),
                Scale = new Vector3(s, 0.095f, s * 0.82f),
                RotationDegrees = new Vector3(0f, _rng.Randf() * 360f, 0f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
        }
    }

    private void BuildFace(ShaderMaterial moss, ShaderMaterial lichen)
    {
        // EVERY face-local number below — the sigil row's spread, how far the glyphs float off the rock, how big they
        // are, where the moss would sit — was authored against a 1.30u stone. Doubling StoneH left the whole assembly
        // at its old size, clustered tiny around the base of a rock twice as tall. Scaling this ONE node carries all
        // of it, and a UNIFORM scale is safe here (the "no scale" warning on this node was about non-uniform scale
        // shearing the square children).
        float fs = StoneH / 1.30f;
        _face = new Node3D { Position = new Vector3(0f, 0.58f * fs, 0f), Scale = Vector3.One * fs, RotationDegrees = new Vector3(-8f, 0f, 0f) };
        _rise.AddChild(_face);

        // MOSS AS PATCH GEOMETRY, not an overlay shell. A shell duplicates every stone surface — opaque that is five
        // extra full-surface draws, transparent (the only way a shell looks like moss rather than a repaint) it is
        // five full-surface passes of OVERDRAW, on a renderer the perf audit already found fill-rate bound at 4K.
        //
        // Placed ANALYTICALLY on the same ellipsoid the grooves are carved into, and — crucially — placed in the
        // FRONT arc. The old set was three hand-typed positions, two of them on the BACK of the rock and the third at
        // z = +0.10 which is 0.46 INSIDE a shell whose Z half-extent is 0.56, so it could never be seen at all. Result:
        // not one green pixel anywhere on the boulder in any capture, from the only angle the player ever uses. These
        // sit ABOVE and BELOW the rune band (which owns y ~= BandY) so they frame the carving instead of hiding it.
        // Moved CLEAR of the band, which now owns y in [-0.16, +0.04] across |x| <= BandMaxX: at the old positions the
        // lower two patches ran straight through the carved run.
        // ANTI-PAREIDOLIA RULE, and it is load-bearing: never two patches of similar size at similar height on
        // opposite sides of the centreline. The previous set had (-0.33,0.45,0.21) and (0.22,0.52,0.17) — a near-mirrored
        // pair high on the front face, both sitting in the hat's shadow so they rendered as near-black ovals. With the
        // rune band below them and a base mushroom below that, the rock grew eyes, teeth and a tongue: the exact
        // comedic read the googly-eyed version was scrapped for, arrived at by three systems that each looked fine alone.
        // So the patches are now deliberately UNEQUAL and UNPAIRED — one large and low, one small and high, and the
        // remaining two well below the band. Any future edit here must keep that asymmetry.
        (float x, float y, float s, bool lich)[] mp =
        {
            (-0.42f,  0.20f, 0.25f, false),   // ONE large patch, low on the left flank — clear of the hat's shadow, so it reads GREEN
            ( 0.30f,  0.34f, 0.11f, false),   // a much smaller one, right — too small to pair with the left, and low enough to catch light rather than sit in the brim's shadow
            ( 0.44f, -0.34f, 0.16f, true ),   // front-lower RIGHT flank — the lichen crust, framing the band from below
            (-0.20f, -0.44f, 0.17f, false),   // front-lower LEFT, running down into the skirt
        };
        // MOSS PATCHES ARE OFF on the authored rock. Its texture already paints moss into the carving, and stacking
        // primitive blobs on top of a modelled stone is exactly the "you can see the primitives" problem — clusters of
        // squashed spheres read as stickers however they are tinted, and an earlier arrangement of them accidentally
        // composed into a pair of eye sockets. They stay available for the procedural fallback rock, which has no
        // texture of its own and would otherwise be bare grey.
        if (!_authoredRock)
        {
            for (int i = 0; i < mp.Length; i++) MossPatch(moss, lichen, mp[i].x, mp[i].y, mp[i].s, mp[i].lich, 101 + i * 17, false);
            MossPatch(moss, lichen, -0.10f, 0.50f, 0.19f, false, 211, true);
        }
    }

    // ONE patch, built from THREE overlapping squashed blobs with real depth, plus a lichen crust on its rim. The
    // previous single Vis.Sphere(1,2,6,3) flattened to 0.050 was a flat HEXAGON with a hard straight-edged outline and
    // a bright tan fringe where it separated from the stone — a green sticker cut with scissors, which is exactly what
    // the reviewers called it. Sub-blobs break the boundary, the depth lets it DOME over the shell, and each one gets
    // its own VarySeeded drift so the patch has internal value variation instead of one flat green.
    private void MossPatch(ShaderMaterial moss, ShaderMaterial lichen, float x, float y, float s, bool lich, int seed, bool back)
    {
        for (int b = 0; b < 3; b++)
        {
            // sub-blobs walk off the anchor point ALONG the surface, so each one is still analytically on the shell
            float ox = b == 0 ? 0f : _rng.RandfRange(-s * 0.62f, s * 0.62f);
            float oy = b == 0 ? 0f : _rng.RandfRange(-s * 0.52f, s * 0.52f);
            var sp = Surface(x + ox, y + oy);
            var nrm = SurfaceNormal(sp);
            float k = (b == 0 ? 1f : _rng.RandfRange(0.48f, 0.78f)) * _rng.RandfRange(0.90f, 1.12f);
            var mi = new MeshInstance3D
            {
                Mesh = Vis.Sphere(1f, 2f, 20, 11), MaterialOverride = moss,
                Position = back ? new Vector3(sp.X, sp.Y, -sp.Z - 0.010f) : sp + nrm * 0.010f,
                // +Z down the normal, so the flattened axis is Z and the patch lies ON the shell instead of slicing it
                RotationDegrees = back
                    ? new Vector3(24f, 180f, _rng.RandfRange(0f, 360f))
                    : new Vector3(-Mathf.RadToDeg(Mathf.Asin(Mathf.Clamp(nrm.Y, -1f, 1f))), Mathf.RadToDeg(Mathf.Atan2(nrm.X, nrm.Z)), _rng.RandfRange(0f, 360f)),
                // 0.115 deep, not 0.050: a patch with thickness catches its own shading and reads as a cushion of moss
                Scale = new Vector3(s * k, s * k * _rng.RandfRange(0.66f, 0.92f), 0.115f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            };
            Vis.VarySeeded(mi, seed + b * 29, 0.06f, 0.14f);
            _face.AddChild(mi);
        }
        if (back) return;
        // CRUST ON THE RIM ONLY, and small. Lichen through the middle of a patch is a second flat colour; lichen at the
        // edge is the gradient that stops the boundary reading as a cut line. Half the brightness it used to carry.
        int crumbs = lich ? 5 : 3;
        for (int c = 0; c < crumbs; c++)
        {
            float a = c * Mathf.Tau / crumbs + _rng.RandfRange(-0.5f, 0.5f);
            var sp = Surface(x + Mathf.Cos(a) * s * 0.92f, y + Mathf.Sin(a) * s * 0.74f);
            var nrm = SurfaceNormal(sp);
            float cs = s * _rng.RandfRange(0.20f, 0.34f);
            var mi = new MeshInstance3D
            {
                Mesh = Vis.Sphere(1f, 2f, 18, 10), MaterialOverride = lichen,
                Position = sp + nrm * 0.008f,
                RotationDegrees = new Vector3(-Mathf.RadToDeg(Mathf.Asin(Mathf.Clamp(nrm.Y, -1f, 1f))), Mathf.RadToDeg(Mathf.Atan2(nrm.X, nrm.Z)), _rng.RandfRange(0f, 360f)),
                Scale = new Vector3(cs, cs * 0.8f, 0.075f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            };
            Vis.VarySeeded(mi, seed + 7 + c * 11, 0.05f, 0.16f);
            _face.AddChild(mi);
        }
    }

    // The ellipsoid surface point and outward normal for a face-local (x, y). Deriving these instead of hand-tuning
    // three Z literals is what lets the groove count be dynamic at all — and it means a change to BodyExt moves the
    // whole carved set with the rock instead of sinking half of it inside.
    private Vector3 Surface(float x, float y)
    {
        float k = 1f - (x * x) / (BodyExt.X * BodyExt.X) - (y * y) / (BodyExt.Y * BodyExt.Y);
        return new Vector3(x, y, BodyExt.Z * Mathf.Sqrt(Mathf.Max(0.04f, k)));
    }
    private Vector3 SurfaceNormal(Vector3 p) =>
        new Vector3(p.X / (BodyExt.X * BodyExt.X), p.Y / (BodyExt.Y * BodyExt.Y), p.Z / (BodyExt.Z * BodyExt.Z)).Normalized();

    private void BuildGrooves()
    {
        int n = GrooveCount, nf = FinSlotsAt, nm = ModSlotsAt;
        _rune = new Node3D[n]; _runeBar = new MeshInstance3D[n][]; _runeMat = new StandardMaterial3D[n];
        _runeLit = new bool[n]; _untied = new bool[n]; _runeX = new float[n];
        _runeLocal = new Vector3[n]; _runeNormal = new Vector3[n];
        _proj = new Node3D[n]; _projMat = new ShaderMaterial[n]; _beam = new MeshInstance3D[n]; _beamMat = new ShaderMaterial[n]; _glyph = new int[n];
        // -1, NOT the default 0. SetGlyph early-outs when the requested damage type equals the cached one, and a
        // zero-initialised cache claims every slot is already showing DamageType.Lunar — which is 0. So the ONE
        // element whose enum value collides with C#'s default never had its texture bound at all, and an unbound
        // sampler2D reads as opaque white: a fully-lit quad, which the projection's radial cut-off then renders as a
        // flawless white circle about twice the size of the emblem. It survived three separate colour fixes because
        // it was never a colour problem. A sentinel must not be a legal value.
        for (int i = 0; i < n; i++) _glyph[i] = -1;

        // ONE ROW, read left to right in slot order (combos first, then modifiers — the same order the menu's rack
        // uses). Pitch is derived from the count, with GroupGap pitch-units of extra air between the two kinds, so a
        // 3-groove face reads as a short centred inscription and an 8-groove face fills the panel without cramping.
        // Deliberately NOT two bands: a row of tall marks above a row of round ones is a pair of eyes over a mouth,
        // and that is exactly the googly-rock personality this rework exists to kill.
        float units = (n - 1) + GroupGap;
        float pitch = n > 1 ? Mathf.Min(0.17f, BandSpan / units) : 0f;
        float x0 = -units * pitch * 0.5f;

        // (The combo-stroke / modifier-notch dimensions that used to live here died with the carved marks — the two
        //  kinds are now told apart by glyph SIZE in SetGlyph, not by cut shape.)

        for (int i = 0; i < n; i++)
        {
            bool fin = i < nf;
            float t = fin ? i : i + GroupGap;
            // HARD CLAMP to the front hemisphere. The pitch arithmetic above already fits inside BandSpan, but the
            // clamp is the guarantee: no arithmetic change, and no future groove count, can put a mark out on the
            // shoulder where the surface curves away from the reader and daylight shows under its outer end.
            float x = Mathf.Clamp(x0 + t * pitch, -BandMaxX, BandMaxX);
            var sp = Surface(x, BandY);
            var nrm = SurfaceNormal(sp);
            var g = new Node3D { Position = sp + nrm * Clear };
            // Aim +Z down the surface normal so each mark lies FLAT on the rock instead of floating off it, plus a
            // fixed couple of degrees of roll — hand-cut marks are not parallel.
            g.RotationDegrees = new Vector3(-Mathf.RadToDeg(Mathf.Asin(Mathf.Clamp(nrm.Y, -1f, 1f))), Mathf.RadToDeg(Mathf.Atan2(nrm.X, nrm.Z)), (i % 2 == 0 ? 2.2f : -1.7f) + i * 0.3f);
            _face.AddChild(g);
            _rune[i] = g;
            _runeX[i] = x;
            _runeLocal[i] = _face.Transform * g.Position;
            _runeNormal[i] = (_face.Transform.Basis * nrm).Normalized();

            // Built DEAD. Game.ToonEmissive(Col, 0.9) put the shrine's arcane violet through GlowEmission, which
            // clamps R and B to 1.0 for that hue — the grooves rendered as clipped #FF70FF magenta and bled pink into
            // the rock's albedo. Nothing violet touches a groove now: SetSlotRaw lights it in the SLOT'S OWN
            // damage-type colour, at an energy that cannot clip.
            // NO CARVED MARK. Every embedded variant was rejected: too shallow to read, or deep enough that its mouth
            // stood proud and read as a crate stuck to the rock. The rock's face stays clean stone; the slot is shown
            // by the projected glyph below. _runeBar stays allocated-but-empty so the untie loops remain no-ops rather
            // than needing a null check at every site.
            _runeMat[i] = Game.Toon(DeadRune, 1f, 0f, 0f);
            _runeBar[i] = new MeshInstance3D[0];
            BuildSigil(i, sp, nrm, fin);
            SetSlotRaw(i, false, Col);
        }
    }

    // ---- the projected sigils --------------------------------------------------------------------------------------
    // AUTHORED SIGIL ART, one PNG per damage type in assets/ui/sigils/. The emblem, its ring and its ornament are
    // all in the art; sigil_projection.gdshader supplies the motion. This replaced a hand-built table of line
    // strokes assembled from emissive boxes — boxes have hard silhouettes, one flat value and no motion, which is
    // exactly why the whole shrine kept being called primitive.
    //
    // The file name IS the DamageType member, lowercased, so there is no lookup table to drift out of step with
    // the enum. An earlier version hand-wrote the order, got it wrong, and every Ember ability projected a plant.
    // DamageType.cs:9 = { Lunar, Arcane, Nature, Frost, Curse, Holy, Ember, Physical, Blood, Wind, Fae }.
    // NOTE: Physical has no art supplied (the user expects to drop that damage type), so it projects nothing
    // rather than borrowing another element's mark and lying about what is in the slot.
    private static readonly System.Collections.Generic.Dictionary<int, Texture2D> _sigilTex = new();
    public static Texture2D SigilTex(int dt)
    {
        if (_sigilTex.TryGetValue(dt, out var t)) return t;
        string name = System.Enum.IsDefined(typeof(DamageType), dt) ? ((DamageType)dt).ToString().ToLowerInvariant() : null;
        t = name == null ? null : GD.Load<Texture2D>($"res://assets/ui/sigils/{name}.png");
        _sigilTex[dt] = t;
        return t;
    }

    // The sigil hangs in clear air off the rock's front face — no shadow to sit in, no skirt to sink behind, and
    // nothing for the interact prompt to draw across, all of which the carved band fought and lost. The trail
    // ribbon is what says the light is coming OUT of the stone rather than floating in front of it by coincidence.
    private void BuildSigil(int i, Vector3 sp, Vector3 nrm, bool fin)
    {
        // STRAIGHT FORWARD, not along each anchor's own surface normal. Projecting down the normal fans the row
        // around the boulder's flanks and the outermost sigils end up beside and behind the rock. A projection is a
        // DISPLAY: every glyph belongs on one plane, squarely facing whoever the stone turned to greet.
        // Vector3.Back is +Z, and +Z is the stone's front (see FaceToward), so no rotation is needed.
        var s = new Node3D { Position = sp + Vector3.Back * ProjDist + Vector3.Up * ProjLift };
        _face.AddChild(s);
        _proj[i] = s;

        _projMat[i] = new ShaderMaterial { Shader = SigilShader, RenderPriority = 3 };
        _projMat[i].SetShaderParameter("seed", i * 0.617f);
        _projMat[i].SetShaderParameter("energy", 0f);
        float qr = GlyphR * (fin ? 1f : 0.80f);
        // THE QUAD IS BIGGER THAN THE ART. sigil_projection.gdshader draws the emblem at 1/ProjFit of the mesh, so
        // growing the mesh by the same factor keeps the sigil exactly the size it was while handing the halo, the
        // shake and the burst's expansion somewhere to go. Before this the halo was clipped at spawn and the burst
        // ran straight into the quad's rectangle — a hard straight edge across expanding light.
        _projMat[i].SetShaderParameter("fit", ProjFit);
        s.AddChild(new MeshInstance3D
        {
            Mesh = Vis.Quad(new Vector2(qr * 2f * ProjFit, qr * 2f * ProjFit)), MaterialOverride = _projMat[i],
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        });

        // THE TRAIL. A flat ribbon spanning rock -> sigil, with energy_trail.gdshader drawing several wandering
        // filaments and the beads crawling along them. Its UV.x runs 0 at the stone to 1 at the sigil, so the quad
        // is built along X and then aimed: QuadMesh lies in its own XY plane facing +Z, so a Z-rotation lays it
        // along the run and a Y-rotation turns the ribbon's face toward the front.
        _beamMat[i] = new ShaderMaterial { Shader = TrailShader, RenderPriority = 2 };
        _beamMat[i].SetShaderParameter("seed", i * 1.31f + 0.4f);
        _beamMat[i].SetShaderParameter("energy", 0f);
        // A CURVED ribbon, not a straight quad. The trail has to leave the rock's face, bow OUTWARD and FORWARD, and
        // arrive anchored at the sigil — a flat quad between two points can only ever be a straight bar, which is why
        // the filaments read as vertical streaks stuck beside the stone instead of something the stone is casting.
        // Control point: pushed out along X away from the centreline (so the outer sigils get the wider sweep), out
        // in +Z toward the player, and dipped slightly so the strand hangs rather than arcs over.
        // The trail must pass BEHIND the sigil, never across its face. Two things were putting it in front: the
        // control point bowed forward by more than the sigil's own standoff, so the curve's belly overshot the
        // emblem's plane toward the camera; and the ribbon terminated exactly ON that plane, so its last segments
        // z-fought the art. Now the bow stays well short of the sigil's depth and the ribbon ends a little way
        // behind it — the emblem reads as the thing the filaments are feeding, with nothing crossing it.
        var tail = s.Position - Vector3.Back * (qr * 0.55f);
        var mid = (sp + tail) * 0.5f;
        float side = sp.X >= 0f ? 1f : -1f;
        var ctrl = mid + new Vector3(side * (0.16f + Mathf.Abs(sp.X) * 0.42f), -0.12f, ProjDist * 0.26f);
        var ribbon = new MeshInstance3D
        {
            Mesh = TrailRibbon(sp, ctrl, tail, qr * 0.95f), MaterialOverride = _beamMat[i],
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        _face.AddChild(ribbon);
        _beam[i] = ribbon;

        _projFin = _projFin ?? new bool[_proj.Length];
        _projFin[i] = fin;
    }
    private bool[] _projFin;

    // A ribbon swept along a quadratic Bezier, built once at spawn. UV.x runs 0 at the ROCK to 1 at the SIGIL, which
    // is the contract energy_trail.gdshader draws its filaments and travelling beads against — so the strands are
    // anchored at both ends by construction rather than by hoping two world positions line up.
    //
    // The ribbon's width axis is the curve tangent crossed with the stone's forward (+Z), which keeps the strip in
    // the plane the player is looking at. Cross with a near-parallel tangent collapses to zero, so it falls back to
    // world up — without that guard a segment heading straight at the camera silently becomes a degenerate sliver.
    private static Mesh TrailRibbon(Vector3 p0, Vector3 p1, Vector3 p2, float halfW)
    {
        const int Seg = 18;   // enough that the bow reads as a curve and not a chain of straight facets
        var verts = new Vector3[(Seg + 1) * 2];
        var uvs = new Vector2[(Seg + 1) * 2];
        var idx = new int[Seg * 6];
        for (int i = 0; i <= Seg; i++)
        {
            float t = i / (float)Seg;
            float it = 1f - t;
            var p = p0 * (it * it) + p1 * (2f * it * t) + p2 * (t * t);
            var tan = (p1 - p0) * (2f * it) + (p2 - p1) * (2f * t);           // exact Bezier derivative
            if (tan.LengthSquared() < 1e-6f) tan = Vector3.Right;
            tan = tan.Normalized();
            var w = tan.Cross(Vector3.Back);
            if (w.LengthSquared() < 1e-5f) w = tan.Cross(Vector3.Up);
            w = w.Normalized() * halfW;
            verts[i * 2] = p - w; verts[i * 2 + 1] = p + w;
            uvs[i * 2] = new Vector2(t, 0f); uvs[i * 2 + 1] = new Vector2(t, 1f);
            if (i < Seg)
            {
                int b = i * 6, v = i * 2;
                idx[b] = v; idx[b + 1] = v + 1; idx[b + 2] = v + 2;
                idx[b + 3] = v + 1; idx[b + 4] = v + 3; idx[b + 5] = v + 2;
            }
        }
        var arr = new Godot.Collections.Array();
        arr.Resize((int)Mesh.ArrayType.Max);
        arr[(int)Mesh.ArrayType.Vertex] = verts;
        arr[(int)Mesh.ArrayType.TexUV] = uvs;
        arr[(int)Mesh.ArrayType.Index] = idx;
        var m = new ArrayMesh();
        m.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arr);
        return m;
    }

    // Swaps in the damage type's art. A no-op when the type has not changed, so the half-second slot poll is free.
    private void SetGlyph(int i, int dt)
    {
        if (_proj == null || i < 0 || i >= _proj.Length || _projMat[i] == null) return;
        if (_glyph[i] == dt) return;
        _glyph[i] = dt;
        var tex = SigilTex(dt);
        _projMat[i].SetShaderParameter("sigil_tex", tex);
        // No art for this damage type -> project nothing at all. Borrowing another element's emblem would state
        // something false about what is in the slot, which is worse than an empty projection.
        if (_proj[i] != null) _proj[i].Visible = tex != null;
        if (_beam[i] != null) _beam[i].Visible = tex != null;
    }

    // A REAL CARVED MARK: a dark cut with a single thin lit line along its inner edge, and nothing else. No frame, no
    // lintel, no sill, no round stud — those built a lit cottage facade with three glowing eyes under it. The lit line
    // is in TWO collinear pieces so the untie has something to part: after an unweave they slide away from each other
    // and go dead, which is the permanent "this slot is empty" read.
    // A cut is 12mm THICK, not 100mm DEEP. That single number is the whole defect: a 0.10-deep box whose mouth ends up
    // even slightly outside the shell shows two lit side faces and a lit top face, and a row of them reads as brown
    // matchboxes glued to a boulder — which is precisely what three reviewers independently described. At 0.012 there
    // are no side faces to catch the light: whatever residual clearance the facet sag leaves, all the eye can resolve
    // is a dark stroke lying on stone, which is what a chisel mark actually looks like from two metres.
    private const float CutT = 0.012f;    // the dark mouth's thickness
    private const float BarT = 0.006f;    // the lit line, thinner again and flush INSIDE the mouth

    private MeshInstance3D[] BuildMark(Node3D g, bool fin, float w, float h, int slot)
    {
        // Centred so the plate's FRONT face lands exactly on the node plane and its body recedes into the rock. The
        // node plane is Clear (24mm) off the ideal ellipsoid, and the rendered shell is at most ~22mm inside that, so
        // the mouth is never more than a couple of millimetres proud and is usually flush or bitten in.
        var cut = new MeshInstance3D
        {
            Mesh = UnitBox, MaterialOverride = _cutMat,
            Scale = new Vector3(w, h, CutT), Position = new Vector3(0f, 0f, -CutT * 0.5f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        Vis.VarySeeded(cut, slot * 7 + 3, 0.02f, 0.06f);
        g.AddChild(cut);

        var bars = new MeshInstance3D[2];
        if (fin)
        {
            // vertical stroke: the lit line hugs the cut's LEFT inner wall, broken once in the middle
            float lx = -w * 0.26f, seg = h * 0.42f, off = h * 0.24f;
            bars[0] = Line(g, new Vector3(w * 0.36f, seg, BarT), new Vector3(lx, off, 0f), slot);
            bars[1] = Line(g, new Vector3(w * 0.36f, seg, BarT), new Vector3(lx, -off, 0f), slot);
        }
        else
        {
            float ly = h * 0.24f, seg = w * 0.42f, off = w * 0.24f;
            bars[0] = Line(g, new Vector3(seg, h * 0.34f, BarT), new Vector3(-off, ly, 0f), slot);
            bars[1] = Line(g, new Vector3(seg, h * 0.34f, BarT), new Vector3(off, ly, 0f), slot);
        }
        return bars;
    }

    private MeshInstance3D Line(Node3D g, Vector3 s, Vector3 p, int slot)
    {
        var mi = new MeshInstance3D
        {
            Mesh = UnitBox, MaterialOverride = _runeMat[slot], Scale = s,
            // Sunk so the bar's front face sits a hair BEHIND the cut's, i.e. down inside the mouth. The dark plate
            // therefore always frames the light on all four sides — that frame is what says "recess" rather than "decal".
            Position = p + new Vector3(0f, 0f, -BarT * 0.5f - 0.0015f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        g.AddChild(mi);
        return mi;
    }

    private void BuildHat()
    {
        // Raised out of the shoulder. At 1.14 the brim PLANE cut through the rock: with the crook's +roll one side of
        // the felt dipped to ~1.00, where the body is still 0.50 wide, so the shoulder poked through the brim as a
        // separate dark lump. HatRest clears BodyExt at the crown radius with the crook applied.
        _hatPivot = new Node3D { Position = HatRest };
        _rise.AddChild(_hatPivot);
        _hatSway = new Node3D();
        _hatPivot.AddChild(_hatSway);

        // seed 0 on purpose — PropGlb.Instance writes node_var itself when seeded, and the painterly material this
        // instance wears reads `inst_var`, not `node_var`.
        var hat = PropGlb.Instance("hat", HatBrim);
        // AFTER Instance(), which assigns Scale itself. Squashed hard in Y: the brim-to-tip span has to stay under
        // ~40% of StoneH or the HAT becomes the subject and the shrine its pedestal, which is what it was doing.
        hat.Scale = new Vector3(HatBrim * 1.02f, HatBrim * 0.72f, HatBrim * 0.96f);
        // Crooked on all three axes — one axis reads as a mistake, three read as character. Pitch/roll pulled back
        // again to -4/+5: the crook is measured at the BRIM'S CONTACT RING, not at the crown. Over a 0.44 brim radius
        // 4+5 degrees dips the low lobe by ~0.069, and HatRest.Y is set so even that lobe clears the shell (whose
        // greatest height at radius 0.44 is ~1.08). At the old -7/+7 the low lobe reached 1.14 and the boulder's
        // shoulder cut a wedge out of the felt.
        hat.RotationDegrees = new Vector3(-4f, 26f + _rng.RandfRange(-8f, 8f), 5f);

        // DARK WORN FELT — and NOT through prop_instanced's base_tint. That uniform is declared `vec3 : source_color`
        // and was being fed a raw Vector3, which skips the colour path a source_color uniform expects: the tint never
        // reached the surface and the hat rendered as the authored pastel pink-lilac, brighter in value than the
        // granite it sits on. Vis.Painterly is the proven route (a Color into a vec3:source_color uniform, the way
        // every other material in the game is built) AND it synthesises the felt nap, dirt and value break-up that
        // the baked texture does not have. The authored silhouette — which is why this asset is here — is untouched.
        hat.MaterialOverride = Vis.Painterly(new Color(0.160f, 0.142f, 0.185f), rough: 1f, roughVar: 0.16f,
            macroValue: 0.34f, macroHue: 0.05f, macroScale: 1.1f, detailScale: 11f, detailValue: 0.22f,
            detailAniso: new Vector3(1f, 0.45f, 1f));
        hat.SetInstanceShaderParameter("inst_var", new Vector4(0.012f, 0.006f, 0.020f, 0f));
        // CastShadow stays On: the hat's shadow across the mossy crown is the one thing that gives the boulder a head.
        _hatSway.AddChild(hat);
        _hatMesh = hat;
    }

    private void BuildPlants()
    {
        // "A FEW TINY MUSHROOMS OR HERBS", and that is all. The old set put 0.38u ferns — a third of the whole rock —
        // at r up to 0.98 against a HalfW of 0.82, so the biggest, loudest props on the object were also STRANDED off
        // the skirt on open ground. Both front-quarter entries are mushroom/flower now: the fern's leaf cards read as
        // detached floating blades at any size, and its acid green/traffic orange were the most saturated colours in
        // the frame. Nothing sits inside +/-20 deg of front, which is the rune sightline.
        // NO FERN. Its leaf cards are thin one-sided quads: at a 0.13-0.20u instance they resolve to a spray of
        // detached green/orange/yellow slivers with daylight between them — "an exploded or clipped mesh" was the note,
        // and it was the loudest, most saturated thing in an otherwise muted autumn frame. Mushrooms and flowers are
        // solid volumes at this size and cannot shred.
        string[] name = { "mushroom", "flower", "mushroom", "mushroom", "flower" };
        // Widened from 44/-58. Those clear the rune sightline on paper, but the player stands close and low, and at that
        // FOV a prop 44 deg round still projects to just under the band — which is how a red-capped mushroom ended up
        // reading as a tongue hanging under the carved row. 66 deg is the first angle that stays clear in the capture,
        // not just in the maths.
        float[] ang = { 66f, -78f, 132f, -150f, 208f };
        float[] lo = { 0.105f, 0.100f, 0.125f, 0.105f, 0.100f };
        float[] hi = { 0.185f, 0.165f, 0.205f, 0.175f, 0.165f };   // <= a sixth of StoneH, every one of them
        var tint = new System.Collections.Generic.Dictionary<string, ShaderMaterial>();
        for (int i = 0; i < 5; i++)
        {
            float a = Mathf.DegToRad(ang[i] + _rng.RandfRange(-14f, 14f));
            float h = _rng.RandfRange(lo[i], hi[i]);
            var pl = PropGlb.Instance(name[i], h, (int)_rng.Randi());
            // OUT PAST THE SKIRT, by the prop's own measured half-extent. The old ring (0.58..0.74) sat INSIDE the
            // skirt, whose half-width is HalfW*1.02 — so every prop intersected the boulder's flank and the dark apron
            // and read as broken geometry poking through the rock. NormExtents x the world height is the real
            // footprint, so this is the first radius at which the prop's own silhouette clears the stone entirely; the
            // earth collar reaches HalfW*1.05 so they still stand in disturbed soil, not out on open grass.
            var ext = PropGlb.NormExtents(name[i]);
            float r = HalfW * 1.04f + Mathf.Max(ext.X, ext.Y) * h + _rng.RandfRange(0f, 0.09f);
            if (!tint.TryGetValue(name[i], out var tm))
            {
                // Duplicated so only THIS shrine's props are touched. Pushed down and desaturated into the grove's
                // autumn palette — at full strength these props are pure safety-orange and school-bus yellow, the
                // loudest thing in the entire frame, on an object whose whole job is to read as old wet stone.
                tm = (ShaderMaterial)PropGlb.Mat(name[i]).Duplicate();
                tm.SetShaderParameter("base_tint", new Color(0.60f, 0.58f, 0.48f));
                tint[name[i]] = tm;
            }
            pl.MaterialOverride = tm;
            pl.Position = new Vector3(Mathf.Sin(a) * r, -0.055f, Mathf.Cos(a) * r);   // sunk deeper: nothing hovers, and the stems disappear into the moss collar
            pl.RotationDegrees = new Vector3(_rng.RandfRange(-6f, 6f), _rng.Randf() * 360f, _rng.RandfRange(-6f, 6f));
            pl.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;   // (PERF) five sub-0.2u props do not earn shadow passes
            _rise.AddChild(pl);
        }
    }

    private void BuildMotes()
    {
        // Eight OPAQUE specks on trig, not a GpuParticles3D. A particle node runs its process pass and draws its
        // generous AABB whether or not anyone is looking; eight nodes I own die on one distance check. They also have
        // to rise and wink out AT THE BRIM — an authored path that walks the eye to where the spider lives, which a
        // statistical spray cannot do.
        // A DARKER, MORE SATURATED violet at a QUARTER of the energy. Col (0.72,0.42,1.0) is already near the ceiling
        // in R and at it in B; Game.GlowEmission then pushes every channel away from luminance by k = 1+0.55*(1+e*1.2)
        // and CLAMPS, so at energy 0.60 R and B both railed and the specks rendered as #FF86FF — flat fuchsia squares,
        // the only saturated pink in a muted autumn frame. At (0.42,0.20,0.72) and 0.22 the brightest channel lands
        // near 0.86 and it stays a violet mote. Verify by sampling a mote pixel, not by eye.
        var mm = Game.ToonEmissive(new Color(0.42f, 0.20f, 0.72f), 0.22f, 0f);
        _moteRoot = new Node3D();
        _rise.AddChild(_moteRoot);
        for (int i = 0; i < Motes; i++)
        {
            _moteSeed[i] = i / (float)Motes + _rng.RandfRange(0f, 0.06f);
            _mote[i] = new MeshInstance3D { Mesh = Speck, MaterialOverride = mm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            _moteRoot.AddChild(_mote[i]);
        }
    }

    // ================= PERCHES (spider) =================
    // Three points on the SAME ellipsoid the grooves are carved into, in _rise-local space. Derived rather than
    // hand-typed for the reason the grooves are: a change to BodyExt has to move the weaver's path with the rock or
    // it ends up walking through thin air a centimetre off the surface, which is invisible in code and obvious in a
    // screenshot. Brim is up under the hat (normal ~up), Lip is the rolled-over front edge, Face is the rune panel.
    // Every perch is pushed out by Clear for the same reason the grooves are: the rendered shell is a FACET sphere and
    // a facet centre sags ~0.045 inside the ideal ellipsoid. At the old zero offset the weaver was being placed inside
    // the rock, which is precisely why she is not visible in a single capture in the run.
    private Vector3 Perch(float y) { var p = Surface(0f, y); return _face.Transform * (p + SurfaceNormal(p) * Clear); }
    private Vector3 PerchN(float y) { var p = Surface(0f, y); return (_face.Transform.Basis * SurfaceNormal(p)).Normalized(); }
    // EVERY ONE OF THESE MOVED DOWN, and the reason is the hat, not the rock. The brim spans HatBrim = 0.86, so its
    // felt overhangs everything within ~0.44 of the stone's axis. At the old heights the Lip and Face perches were at
    // horizontal radius 0.41 and 0.44 — i.e. UNDER the brim — so the one capture that found the weaver at all showed a
    // mauve lump and a single leg poking past the felt with 7 legs behind it. At the new heights the face perch sits
    // at radius ~0.50 before she adds her own S*0.30 stand-off, which puts her clear of the brim's footprint at every
    // yaw of the crooked pose. Brim is still UNDER the hat on purpose: that is where she peeks from.
    private const float BrimY = 0.562f, LipY = 0.396f, FaceY = 0.20f;   // == BodyExt.Y * 0.78 / 0.55, and a face perch clear of both
    private Vector3 BrimLocal() => Perch(BrimY);
    private Vector3 BrimNormal() => PerchN(BrimY);
    private Vector3 LipLocal() => Perch(LipY);
    private Vector3 LipNormal() => PerchN(LipY);
    // The face perch sits ABOVE the carved band (which now owns y around -0.06) and OUTSIDE the brim's shadow: high
    // enough that she never covers the mark she is pointing at, low enough that no felt is between her and the player.
    private Vector3 FaceLocal() => Perch(FaceY);
    private Vector3 FaceNormal() => PerchN(FaceY);

    // ================= PUBLIC SURFACE =================

    // Front is local +Z and that is where the runes are, so it just aims +Z at whoever it rose for. No back-face
    // flip: that only ever existed to keep the old baked mesh's rune away from the googly eyes, and both are gone.
    //
    // CALLED REPEATEDLY, not once. Called once at spawn (which is what shipped) the carved face pointed at wherever
    // the warden happened to be standing when the boss died — so by the time she walked up, the inscription, the
    // weaver's whole perch chain and the thread's anchor were all on the far side of the rock. The capture literally
    // named "grooves_front" showed a blank grey dome for exactly this reason. Game re-aims it every frame the player
    // is inside interact range; the yaw EASES rather than snapping (TickFace) so a warden circling the shrine gets a
    // rock that turns to keep reading to her, not one that pops.
    private float _yawTo; private bool _yawSet;
    public void FaceToward(Vector3 worldPos, bool instant = false)
    {
        var d = worldPos - GlobalPosition; d.Y = 0f;
        if (d.LengthSquared() < 0.01f) return;
        _yawTo = Mathf.Atan2(d.X, d.Z);
        if (instant || !_yawSet) { _yawSet = true; Rotation = new Vector3(0f, _yawTo, 0f); }
    }

    private void TickFace(float dt)
    {
        if (!_yawSet) return;
        float cur = Rotation.Y;
        float delta = Mathf.Wrap(_yawTo - cur, -Mathf.Pi, Mathf.Pi);
        if (Mathf.Abs(delta) < 0.001f) return;
        // 3.5 rad/s: a half turn lands in ~0.9s, comfortably faster than a warden can cross the 12u re-aim range, so
        // the band is always already facing her by the time she is close enough to read it — and still slow enough
        // that it reads as the shrine turning toward her rather than as a transform popping.
        Rotation = new Vector3(0f, cur + Mathf.Clamp(delta, -3.5f * dt, 3.5f * dt), 0f);
    }

    public float RuneX(int slot) => _runeX != null && slot >= 0 && slot < _runeX.Length ? _runeX[slot] : 0f;

    // Groove centre in SHRINE-local space (i.e. including however far _rise has heaved out of the ground), so the
    // thread anchors where the carving actually is mid-rise instead of where it will end up.
    public Vector3 RuneAnchorLocal(int slot)
    {
        if (_runeLocal == null || slot < 0 || slot >= _runeLocal.Length || _rise == null) return Vector3.Up * (StoneH * 0.5f);
        return _rise.Position + _runeLocal[slot];
    }

    // One material per slot, MUTATED IN PLACE. Rebuilding on every occupancy change is the per-frame allocation
    // pattern Vis's cache exists to prevent (a Living Bomb cascade measured 143ms/frame doing exactly that).
    public void SetSlot(int slot, bool occupied, Color c)
    {
        if (_untied != null && slot >= 0 && slot < _untied.Length && _untied[slot]) return;   // an unwoven groove is dead for the rest of the stone's life
        SetSlotRaw(slot, occupied, c);
    }

    private void SetSlotRaw(int slot, bool occupied, Color c, int dt = -1)
    {
        if (_runeMat == null || slot < 0 || slot >= _runeMat.Length || _runeMat[slot] == null) return;
        // A SATURATION FLOOR before anything additive is tinted with it. Lunar's table colour is 0.11 saturated, and
        // the sigil, the filaments and the burst are all additive and all bloomed — in that colour the whole slot
        // rendered as a white blob with no crescent, no ring and no pendants in it. Hue is unchanged; see
        // DamageTypes.Legible. Applied HERE so the mark and its thread cannot disagree about the element.
        c = DamageTypes.Legible(c);

        // THE PROJECTION is now the whole slot read. An occupied slot throws its damage type's glyph into the air in
        // that type's own colour; an empty one projects NOTHING — no dim outline, no placeholder — because absence is
        // the least ambiguous way to say "this slot is free", and it is what makes the moment the ceremony snuffs one
        // out legible from across the clearing.
        if (_proj != null && slot < _proj.Length && _proj[slot] != null)
        {
            _proj[slot].Visible = occupied;
            // The beam hangs off _face, not off the glyph, so hiding the glyph does NOT hide it — an empty slot would
            // have kept projecting a bare tether into thin air, which reads as a bug rather than as a free slot.
            if (_beam[slot] != null && GodotObject.IsInstanceValid(_beam[slot])) _beam[slot].Visible = occupied;
            if (occupied)
            {
                if (dt >= 0) SetGlyph(slot, dt);
                // The colour goes in RAW. sigil_projection.gdshader is the one that decides how hot the core gets and
                // where it is allowed to approach white — pre-brightening it here would just clip the damage type out
                // of the very thing that exists to communicate it.
                // The art already carries its element's colour; tint only leans it toward the damage table so the
                // sigil, the filaments and the upgrade card all agree.
                _projMat[slot].SetShaderParameter("tint", c);
                _projMat[slot].SetShaderParameter("energy", 1f);
                _projMat[slot].SetShaderParameter("dissolve", 0f);
                if (_beamMat[slot] != null)
                {
                    _beamMat[slot].SetShaderParameter("col", c);
                    // Deliberately dimmer than the sigil it feeds: the eye should land on the emblem and read the
                    // filaments as its source rather than competing with it.
                    _beamMat[slot].SetShaderParameter("energy", 0.62f);
                    _beamMat[slot].SetShaderParameter("dissolve", 0f);
                }
            }
        }

        var m = _runeMat[slot];
        _runeLit[slot] = occupied;
        m.AlbedoColor = occupied ? new Color(c.R * 0.40f, c.G * 0.40f, c.B * 0.40f) : DeadRune;   // the line is DOWN INSIDE a cut — a bright albedo on top of the emission is what blew it out
        m.EmissionEnabled = occupied;
        if (occupied)
        {
            // The SATURATED DamageTypes.Col, but NOT through Game.GlowEmission: that helper pushes saturation away
            // from luminance by ~2.3x and CLAMPS, which for any two-channel-dominant colour pins both channels at
            // 1.0 — the violet grooves came out as flat #FF70FF and the ember ones would have come out flat yellow.
            // A carved line lit at 0.35 is a lit line; at 2.38 it is a lamp that floods the rock it is cut into.
            m.Emission = c;
            m.EmissionEnergyMultiplier = LitEnergy;
        }
    }

    // 0.80, not 0.35. The ceiling below is right and was derived correctly — but 0.35 is nowhere near it, and the
    // correction away from the blown-out flat #FF70FF overshot straight past "lit" into "invisible": Ember (1.0,
    // 0.808, 0.42) at 0.35 renders (0.35,0.28,0.15), a dark smudge at the bottom of a shadowed cut. Three reviewers
    // independently reported that NO groove is ever visibly lit in any capture despite five occupied slots — which
    // kills the one thing this stone teaches without text. At 0.80 the hottest channel lands at 0.80, still under the
    // 0.85 ceiling, so it reads as a lit line without becoming the lamp that floods the rock it is cut into.
    private const float LitEnergy = 0.80f;   // measured ceiling: no channel of the rendered groove may exceed ~0.85

    // Groove i mirrors slot i of the SAME rack the menu draws: combos first, then modifiers. Untied grooves are
    // skipped rather than counted, so after an unweave the surviving abilities slide past the dead one instead of
    // one of them vanishing off the rock.
    public void RefreshSlots()
    {
        var p = Game.I?.Player;
        if (p == null || _runeMat == null) return;
        int fi = 0, mi = 0;
        for (int g = 0; g < _runeMat.Length; g++)
        {
            if (_untied[g]) continue;
            bool fin = g < FinSlotsAt;
            if (fin && fi < p.Fin.Count) { var d = FinMeta.DType(p.Fin[fi++].Type); SetSlotRaw(g, true, DamageTypes.Col(d), (int)d); }
            else if (!fin && mi < p.Mods.Count) { var d = ModMeta.DType(p.Mods[mi++].Type); SetSlotRaw(g, true, DamageTypes.Col(d), (int)d); }
            else SetSlotRaw(g, false, Col);
        }
    }

    // CHOOSER ROW -> LIVE GROOVE. The chooser lists EQUIPPED abilities, and that list COMPACTS when one is dissolved.
    // The grooves do not: an unwoven one stays dark for the rest of the stone's life. So the moment a second unweave
    // happens, "finisher 0" is no longer groove 0 — RefreshSlots above has already re-flowed the survivors past the
    // dead mark — and the positional mapping Game used to do would thread a corpse and burst the wrong sigil.
    // This walks the grooves exactly the way RefreshSlots does, so the two agree by construction rather than by luck.
    // Returns -1 when the row has no groove, which the caller must treat as "that press finds nothing".
    public int GrooveFor(bool fin, int k)
    {
        if (_untied == null || k < 0) return -1;
        int from = fin ? 0 : FinSlotsAt, to = fin ? FinSlotsAt : _untied.Length;
        for (int g = from; g < to && g < _untied.Length; g++)
        {
            if (_untied[g]) continue;
            if (k-- == 0) return g;
        }
        return -1;
    }

    public void SpiderEmerge()
    {
        LiftHat();
        _spider?.Emerge();
    }

    // How long the weaver gets to cross the rock. It is a BUDGET she solves her pace from, not a hope: her natural
    // 0.95u/s over the 2.3u surface path from the crown to a mark is 3.7s, and the ceremony's hard timeout was 1.5s,
    // so before this she covered under a third of the trip and the bite always played into open air near the crown.
    // Sized against Game.RespecCeremonyTime (2.2s) so the shrine's own thread beats still have most of the clock.
    public const float WeaverBudget = 1.35f;

    public void SpiderReach(int slot, Color dtCol)
    {
        if (_weaver != null && _rune != null && slot >= 0 && slot < _rune.Length)
            _weaver.WalkTo(WeaverPerch(slot), WeaverBudget);

        if (_spider == null || _rune == null || slot < 0 || slot >= _rune.Length) return;
        // Derived from the ARMED GROOVE, so she is always on the panel the player is looking at rather than parked on
        // a fixed centreline. Horizontal in full, vertical at a fifth: she has to stand OVER her mark, not ON it — the
        // full delta slid her down on top of the very thing she is pointing at, and zero vertical made her ignore the
        // rune's height entirely. The Y term is what turns "standing near it" into "leaning toward it".
        var off = _runeLocal[slot] - FaceLocal();
        off.Y *= 0.20f;
        _spider?.Reach(slot, off, dtCol);
    }

    public void SpiderGoHome()
    {
        _spider?.GoHome();
        _weaver?.GoHome(WeaverBudget);   // back to the seat Seat() proved, not to the bare apex
        DropHat();
    }

    public void DebugForce(SpiderState s)
    {
        if (s != SpiderState.Hidden && !_hatLifted) LiftHat(0.05f);
        _spider?.DebugForce(s);
    }

    // ================= HAT =================

    public void LiftHat(float dur = 0.30f)
    {
        if (_hatPivot == null || _hatLifted) return;
        _hatBusy = true; _hatLifted = true;
        Game.I?.Sfx?.HatRustle(GlobalPosition + Vector3.Up * 1.2f, 1f);
        var tw = CreateTween();
        // SHOVED ASIDE FROM UNDERNEATH — up AND across AND pitched, never a clean levitation. 0.155 did not clear a
        // brim whose span is 0.86: the weaver stepped out INSIDE the felt and 7 of her 8 legs were behind it. 0.28 up
        // plus a +16 deg TIP AWAY from the emerge side (front is +Z, so a positive pitch lifts the front lobe) opens a
        // real doorway on the side she actually comes out of.
        tw.TweenProperty(_hatPivot, "position", HatRest + new Vector3(0f, 0.28f, 0.10f), dur).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
        tw.Parallel().TweenProperty(_hatPivot, "rotation_degrees", new Vector3(16f, 14f, -9f), dur).SetEase(Tween.EaseType.Out);
        tw.TweenCallback(Callable.From(() => _hatBusy = false));
    }

    public void DropHat(float dur = 0.45f)
    {
        if (_hatPivot == null || !_hatLifted) return;
        _hatLifted = false; _hatBusy = true;
        Game.I?.Sfx?.HatRustle(GlobalPosition + Vector3.Up * 1.2f, 0.6f);
        var tw = CreateTween();
        tw.TweenProperty(_hatPivot, "position", HatRest, dur).SetTrans(Tween.TransitionType.Bounce).SetEase(Tween.EaseType.Out);   // felt settling, not a lid closing
        tw.Parallel().TweenProperty(_hatPivot, "rotation_degrees", Vector3.Zero, dur * 0.8f).SetEase(Tween.EaseType.InOut);
        tw.TweenCallback(Callable.From(() => { _hatBusy = false; _twitchT = _rng.RandfRange(7f, 13f); }));
    }

    // Something alive under there. Peak displacement is 0.035u and 7 deg — deliberately small: a big hop is a gag,
    // a small one is unease. This is the direct replacement for the scrapped googly eyes' panic.
    private void HatTwitch(bool urgent)
    {
        if (_hatPivot == null || _hatBusy || _hatLifted) return;
        _hatBusy = true;
        float s = _rng.Randf() < 0.5f ? -1f : 1f;   // it does not always jump the same way
        float a = urgent ? 2f : 1f;
        _hatSpike = 0.030f;   // a puff of magic comes off the brim with the twitch — the shimmer is what sells "something in there is awake"
        Game.I?.Sfx?.HatRustle(GlobalPosition + Vector3.Up * 1.2f, urgent ? 0.38f : 0.22f);
        var rest = HatRest;
        var tw = CreateTween();
        tw.TweenProperty(_hatPivot, "position", rest + new Vector3(0f, 0.035f * a, 0f), 0.07f).SetEase(Tween.EaseType.Out);
        tw.Parallel().TweenProperty(_hatPivot, "rotation_degrees", new Vector3(2.5f * s * a, 7f * s * a, -3.5f * s * a), 0.07f);
        tw.TweenProperty(_hatPivot, "rotation_degrees", new Vector3(-1.2f * s * a, -2.5f * s * a, 1.6f * s * a), 0.10f);   // rebound the other way — a single push reads mechanical
        tw.Parallel().TweenProperty(_hatPivot, "position", rest, 0.14f);
        tw.TweenProperty(_hatPivot, "rotation_degrees", Vector3.Zero, 0.22f).SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
        tw.TweenCallback(Callable.From(() => _hatBusy = false));
    }

    // ================= PROCESS =================
    // ORDER IS LOAD-BEARING. The spider and the ceremony both run ABOVE both early-outs, because Used is true and
    // State is Respec for the ENTIRE ceremony — put either below and the whole feature animates nothing.
    public override void _Process(double delta)
    {
        if (Game.I == null) return;
        float dt = (float)delta;
        _t += dt;
        // Deferred one frame on purpose: SpawnRespecStone assigns GlobalPosition AFTER AddChild, so firing this in
        // _Ready would puff dust at the world origin instead of at the rock.
        if (!_dusted) { _dusted = true; Game.I.SpawnDust(GlobalPosition, Vector3.Up); }

        var pl = Game.I.Player;
        bool haveP = pl != null && GodotObject.IsInstanceValid(pl);
        TickFace(dt);   // above the early-outs: the face must keep turning through the menu and the whole ceremony
        _spider?.Tick(dt, haveP && _rise != null ? _rise.ToLocal(pl.GlobalPosition) : Vector3.Inf);
        _weaver?.Tick(dt);

        if (_cerTail > 0f) _cerTail -= dt;
        TickCeremony(dt);
        // ABOVE the early-outs and outside the ceremony: the debris outlives both. The ceremony ends when the mark is
        // gone (0.85s), the level-up opens half a second after that, and the embers are still drifting through it.
        TickBurstFx(dt);
        TickIdle(dt, haveP ? pl.GlobalPosition : Vector3.Inf);

        if (Used) return;
        // Hold the clock while the world is frozen or while THIS warden stands in the unweaving menu — solo already
        // pauses the sim, but in co-op the fight rolls on around a menuing witch and the stone would tick out from
        // under her mid-decision. Deciding is not dawdling.
        // THE CLOCK PAUSES IN THE MENU AND RESTARTS WHEN YOU LEAVE IT — it is a "how long you may stand here without
        // using me" timer, not a total budget. Deciding is not dawdling (and in co-op the fight rolls on around a
        // menuing witch), so the window is held while the chooser is up; the moment it closes the stone gets a fresh
        // sixty seconds. The same condition that pauses it is the one that resets it, so the two can never disagree.
        bool held = !Game.I.SimActive || Game.I.State == GameState.Respec;
        if (held) { _clockHeld = true; return; }
        if (_clockHeld) { _clockHeld = false; Life = Lifetime; }
        Life -= dt;
        // THE CLOCK CANNOT INTERRUPT A CEREMONY. Unweave at one second left and the whole journey still plays —
        // walk down, carry up, present, shake, burst — and the stone only sinks once it is over. Cutting it short
        // would strand the level-up the burst is supposed to hand off to, and the refund with it.
        if (Life <= 0f && _cerT < 0f) { SpiderGoHome(); Consume(); }
    }

    private void TickIdle(float dt, Vector3 playerPos)
    {
        bool urgent = !Used && Life <= 10f;
        float d2 = playerPos.X < float.MaxValue ? playerPos.DistanceSquaredTo(GlobalPosition) : 1e9f;

        // The hat never freezes while lifted — the spider is fidgeting under it. This runs on the SWAY node, never
        // the pivot, so it cannot fight the pivot's tween. At idle it is a +/-0.35 deg breath: invisible as motion,
        // but it kills the "static prop" read.
        if (_hatSway != null)
        {
            float sw = _hatLifted ? 1.2f : 0.35f;
            _hatSway.RotationDegrees = new Vector3(Mathf.Sin(_t * 1.9f) * sw * 0.5f, Mathf.Sin(_t * 1.5f) * sw, Mathf.Cos(_t * 1.15f) * sw * 0.7f);
        }
        if (!_hatLifted && !_hatBusy && !Used)
        {
            _twitchT -= dt;
            if (_twitchT <= 0f) { HatTwitch(urgent); _twitchT = urgent ? _rng.RandfRange(1.6f, 2.6f) : _rng.RandfRange(7f, 13f); }
        }
        // The hat SHIMMERS by breathing an additive violet offset through the shader's per-instance channel: no halo
        // quad, no second light, no extra draw — the felt itself just gets a little magic in it. The channel is
        // `inst_var` because the hat wears a Vis.Painterly material now, not prop_instanced's `node_var`; writing the
        // wrong name is a silent no-op, which is exactly how a shimmer goes missing without anything erroring.
        if (_hatMesh != null)
        {
            float sh = 0.010f + 0.008f * Mathf.Sin(_t * 1.15f) + _hatSpike;
            _hatMesh.SetInstanceShaderParameter("inst_var", new Vector4(0.012f + Col.R * sh, 0.006f + Col.G * sh, 0.020f + Col.B * sh, 0f));
            _hatSpike = Mathf.MoveToward(_hatSpike, 0f, dt * 0.30f);
        }

        // Light BREATHES on two incommensurate rates so the loop never becomes visible. In the last ten seconds it
        // becomes a QUICKENING heartbeat that runs hot — the most legible clock there is in a dark grove, and the
        // only colour change on the whole object, so it cannot be misread as something else.
        // Skipped once the ceremony or the sink owns the light: a per-frame write and a tween on the same property
        // fight, and the tween silently loses.
        if (_light != null && _cerT < 0f && !_sinking)
        {
            if (urgent)
            {
                float u01 = 1f - Mathf.Clamp(Life / 10f, 0f, 1f);
                _heart = 3.6f + u01 * 5.4f;
                float beat = Mathf.Pow(Mathf.Abs(Mathf.Sin(_t * _heart)), 3f);   // cubed => a sharp thump, not a sine wobble
                _light.LightEnergy = 0.24f + 0.13f * beat;
                // warm candle -> hot ember. NEVER toward Col: a violet omni on wet ground stained the whole terrain.
                _light.LightColor = new Color(1f, 0.91f, 0.80f).Lerp(new Color(1f, 0.66f, 0.44f), u01);
            }
            else _light.LightEnergy = 0.20f + 0.035f * Mathf.Sin(_t * 1.15f) + 0.012f * Mathf.Sin(_t * 2.70f);
        }

        // Kit does not change between frames — poll at 2 Hz.
        _slotPoll -= dt;
        if (_slotPoll <= 0f) { _slotPoll = 0.5f; RefreshSlots(); }

        // Per-slot breathing, phase-offset so no two grooves are in lockstep: in sync they read as one blinking
        // indicator light, out of sync as several separate live things.
        if (_runeMat != null)
            for (int i = 0; i < _runeMat.Length; i++)
            {
                if (!_runeLit[i] || _runeMat[i] == null) continue;
                float b = LitEnergy;
                float wob = urgent
                    ? 0.55f + 0.85f * Mathf.Pow(Mathf.Abs(Mathf.Sin(_t * _heart + i * 1.3f)), 3f)   // stuttering out of sync — the weave coming loose
                    : 0.88f + 0.14f * Mathf.Sin(_t * 1.05f + i * 2.1f);
                _runeMat[i].EmissionEnergyMultiplier = b * wob;
            }

        // Idle ambience is charm, not information: past 30u it is sub-pixel, and the stone stands for 60s in the
        // middle of a live fight. Skipping the trig and hiding eight draws here keeps it off the frame budget. 22 was
        // too tight now that the two plume motes are the object's ONLY at-distance read — they have to be alive before
        // the player is close enough to see the rock itself.
        bool near = d2 < 900f;
        if (_moteRoot != null && _moteRoot.Visible != near) _moteRoot.Visible = near;
        if (near) TickMotes();

        if (d2 < 400f && !Used)
        {
            _chimeT -= dt;
            if (_chimeT <= 0f) { Game.I.Sfx?.StoneChime(GlobalPosition + Vector3.Up * 0.9f, _chimeStep); _chimeStep = (_chimeStep + 1) % 5; _chimeT = _rng.RandfRange(6.5f, 11f); }
        }
    }

    private void TickMotes()
    {
        for (int i = 0; i < Motes; i++)
        {
            var m = _mote[i]; if (m == null) continue;
            float ph = _moteSeed[i];
            float k = Mathf.PosMod(_t / MoteCycle + ph, 1f);   // C# Mathf has no Repeat(); PosMod is the wrap
            float a = ph * Mathf.Tau + k * Mathf.Tau * 0.55f;             // drifts half a turn as it rises
            // OUTSIDE THE BOULDER'S SILHOUETTE. At 0.50 +/- 0.34 half the ring passed in front of a body whose half
            // width is 0.62, so motes sat directly ON the rock's albedo and read as pixel garbage stuck to the stone.
            // 0.72..0.94 keeps the ring clear of the widest part of the shell.
            float r = 0.83f + 0.11f * Mathf.Sin(ph * 9.7f + k * 3.1f);
            bool plume = i % 4 == 3;   // two of the eight are thread FIBRES: same mesh, stretched and slowly yawing
            // They RISE and die at the brim line. The ambience terminating AT THE HAT walks the eye to the exact
            // spot the spider lives in, for free. The two fibres carry ON PAST the crown to ~2.2u — the one at-distance
            // cue this object has (a slow vertical drift above a 1.3u rock in reeds), and cheaper by two orders of
            // magnitude than the banned Game.AddBeacon.
            m.Position = new Vector3(Mathf.Cos(a) * r, 0.14f + (plume ? 2.05f : 1.06f) * k + 0.05f * Mathf.Sin(_t * 1.7f + ph * 6f), Mathf.Sin(a) * r);
            // Fade in over the first 18%, out over the last 30%. A mote that never dies stops being dust and becomes
            // an orbiting prop — which is exactly how the scrapped shard ring failed.
            float s = Mathf.Max(0f, Mathf.Min(k / 0.18f, Mathf.Min(1f, (1f - k) / 0.30f)));
            if (plume)
            {
                m.Scale = new Vector3(0.016f, 0.046f, 0.016f) * s;
                m.Rotation = new Vector3(0.5f, _t * 0.8f + ph * 4f, 0.35f);
            }
            else m.Scale = Vector3.One * (0.030f * s);
        }
    }

    // ================= THREAD =================

    private Node3D World()
    {
        if (_world != null && GodotObject.IsInstanceValid(_world)) return _world;
        if (Game.I == null) return null;
        _world = new Node3D();
        Game.I.AddChild(_world);
        return _world;
    }

    // THE HANDOFF. Above this line everything is the stone's violet; below it everything is the ability's element.
    // dtCol is the ONLY route by which a damage-type colour enters this file, and Col is never passed into the
    // thread, the sigil, the sparks or the refund motes. A violet-to-ember crossfade is exactly how a player loses
    // track of which of the two coloured things on screen is the one being destroyed.
    public void BeginThread(int slot, Color dtCol)
    {
        if (!ShowThread) return;
        if (_rune == null || slot < 0 || slot >= _rune.Length) return;
        ClearThread();
        var w = World(); if (w == null) return;
        _dt = DamageTypes.Legible(dtCol); _threadSlot = slot; _taut = 1f; _twist = 4f;   // saturation floor — see SetSlotRaw

        // NOT Game.ToonEmissive — that routes the colour through Game.GlowEmission, which pushes every channel away
        // from luminance by k = 1 + 0.55*(1 + energy*1.2) and clamps. Ember is (1.0, 0.808, 0.42) with a luminance of
        // 0.82, so at energy 1.5 that lands on (1.28, 0.79, -0.20) -> clamped to (1.0, 0.79, 0.0): a flat lemon yellow
        // with the blue channel DELETED. The reviewers sampled it at (184,183,27) and correctly said the damage type
        // no longer reads. ThreadMat is the same route the grooves already take (SetSlotRaw's comment) — the saturated
        // table colour verbatim, at an energy where nothing clips.
        _thin = ThreadMat(_dt, 0.34f);
        _mid = ThreadMat(_dt, 0.58f);
        _hot = ThreadMat(_dt, 0.88f);

        // 12 shared-mesh segments x 2 WOUND STRANDS. The double helix is what makes a line read as SPUN rather than
        // drawn, and at unravel time the 24 nodes are already sitting on the exact curve the player was looking at —
        // so the strands that fly apart ARE the strands that were woven, which no particle spray can fake.
        _relDone = 0;   // a rebuilt strand set has released nothing yet — a stale cursor would skip the whole unzip
        _seg = new MeshInstance3D[Segs * 2];
        _segFree = new bool[Segs * 2]; _segPos = new Vector3[Segs * 2]; _segVel = new Vector3[Segs * 2];
        _segSpin = new float[Segs * 2]; _segShrink = new float[Segs * 2]; _segLen = new float[Segs * 2];
        _segAng = new float[Segs * 2]; _segBasis = new Basis[Segs * 2];
        for (int i = 0; i < _seg.Length; i++)
        {
            _seg[i] = new MeshInstance3D { Mesh = UnitBox, MaterialOverride = _thin, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            _segShrink[i] = 1f;
            w.AddChild(_seg[i]);
        }
        _bead = new MeshInstance3D { Mesh = Bead, MaterialOverride = _hot, Scale = Vector3.One * 0.026f, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        w.AddChild(_bead);
        TickThread(0f);
    }

    public void ClearThread()
    {
        if (_seg != null) foreach (var s in _seg) if (s != null && GodotObject.IsInstanceValid(s)) s.QueueFree();
        if (_bead != null && GodotObject.IsInstanceValid(_bead)) _bead.QueueFree();
        _seg = null; _bead = null; _threadSlot = -1;
    }

    // The saturated element colour straight onto Emission at a sub-1.0 energy — see BeginThread for why nothing in the
    // ceremony may go through Game.ToonEmissive/GlowEmission.
    private static StandardMaterial3D ThreadMat(Color c, float energy)
    {
        var m = Game.Toon(new Color(c.R * 0.30f, c.G * 0.30f, c.B * 0.30f), 0.85f, 0.20f, 0f);
        m.EmissionEnabled = true;
        m.Emission = c;
        m.EmissionEnergyMultiplier = energy;
        return m;
    }

    private Vector3 ThreadEnd()
    {
        var p = Game.I?.Player;
        if (p == null || !GodotObject.IsInstanceValid(p) || p.Cam == null) return GlobalPosition + Vector3.Up * 1.9f;
        var b = p.Cam.GlobalTransform.Basis;
        // OFF TO THE SIDE of the eye, not straight down the view axis. `- b.Z * d` alone put the far end almost exactly
        // where the camera is looking, so the entire span was foreshortened into a few pixels and projected as a short
        // DEAD-VERTICAL streak — the "dashed road marking" the reviewers saw, in every ceremony capture. Pushing it
        // right and low lays the run diagonally ACROSS the frame, which is the only way the length reads at all in
        // first person, and the sideways offset is what turns Point()'s hang into a visible catenary.
        Vector3 c = p.EyePos - b.Z * 1.90f + b.X * 0.76f - b.Y * 0.44f;
        // In MP the world keeps running and a warden can wander mid-decision. A 6-unit thread is already the whole
        // width of the screen; at the old 14 each of its segments was longer than the entire boulder, which is how a
        // thread came out as ten hard-edged slabs radiating through the rock and off the bottom of frame.
        Vector3 d = c - _threadA; float len = d.Length();
        return len > 6f ? _threadA + d / len * 6f : c;
    }

    // Two legs (rune -> spider at 45%, spider -> player at 55%) plus a hang. _taut is 1 at rest and eases to 0.22
    // when the spider pulls, which is how a PULL reads without moving anything else.
    private Vector3 Point(float u)
    {
        Vector3 p = u < 0.45f ? _threadA.Lerp(_threadB, u / 0.45f) : _threadB.Lerp(_threadC, (u - 0.45f) / 0.55f);
        p.Y -= Mathf.Sin(u * Mathf.Pi) * 0.28f * _taut;   // it HANGS. A taut straight line reads as a laser.
        // FLOOR. The hang plus a low-aimed camera used to drag the middle of the span under the plinth and out through
        // the terrain, so the thread visibly passed THROUGH the rock and kept going into the ground below it. The
        // plinth top is the shrine's own y; nothing woven may sample below it.
        float floorY = GlobalPosition.Y + 0.06f;
        if (p.Y < floorY) p.Y = floorY;
        return p;
    }

    // Thickest at the rune, thinnest at BOTH ends of the run: fibre, not a rod. The near-camera taper is what stops the
    // last few segments looming across the lens as untapered slabs; the anchor-end taper is what makes the mark look
    // like it is holding a thread rather than sprouting a pipe.
    private static float SegRad(float u) => 0.0175f * (1f - 0.60f * u) * Mathf.Clamp(u * 9f, 0.30f, 1f);

    private void TickThread(float dt)
    {
        if (_seg == null || _threadSlot < 0) return;
        _threadA = ToGlobal(RuneAnchorLocal(_threadSlot)) + GlobalTransform.Basis * (_runeNormal[_threadSlot] * 0.04f);
        _threadB = _spider != null ? _spider.SpinneretGlobal : _threadA.Lerp(ThreadEnd(), 0.35f);
        _threadC = ThreadEnd();

        Vector3 prev = Point(0f);
        for (int i = 0; i < Segs; i++)
        {
            float u0 = i / (float)Segs, u1 = (i + 1) / (float)Segs;
            Vector3 a = prev, b = Point(u1); prev = b;
            Vector3 d = b - a; float len = d.Length();
            if (len < 1e-4f) continue;
            Vector3 dir = d / len;
            Vector3 side = dir.Cross(Vector3.Up);
            if (side.LengthSquared() < 1e-4f) side = dir.Cross(Vector3.Right);
            side = side.Normalized();
            Vector3 up = side.Cross(dir).Normalized();

            for (int s = 0; s < 2; s++)
            {
                int n = i * 2 + s;
                var seg = _seg[n]; if (seg == null || !GodotObject.IsInstanceValid(seg)) continue;
                if (_segFree[n]) continue;   // released strands run on their own integrator below
                _segLen[n] = len;
                // THE WOVEN SHIMMER. The two strands wind around the path and the winding phase advances with _t, so
                // the twist TRAVELS down the thread — a shader-quality effect bought with one sin per segment, and it
                // is what makes a line read as spun fibre instead of drawn light.
                // 0.011, not 0.028. The helix offset is evaluated at each segment's OWN phase, so a fat amplitude
                // displaces neighbouring segments laterally by up to twice it and their ends stop meeting — that, not
                // the segment count, is what put visible daylight between the "dashes". At a third of the amplitude
                // and 30% overlap the chain fuses into one continuous fibre and the twist still travels down it.
                float ph = u0 * Mathf.Tau * 5f + _t * _twist + s * Mathf.Pi;
                Vector3 off = (side * Mathf.Cos(ph) + up * Mathf.Sin(ph)) * 0.011f;
                Vector3 mid = (a + b) * 0.5f + off;
                Vector3 aim = b + off;
                seg.GlobalPosition = mid;
                if ((aim - mid).LengthSquared() > 1e-6f) seg.LookAtFromPosition(mid, aim, up);   // GLOBAL space — safe only because _world is a child of Game.I, never of the stone
                // TAPERED toward the free end: fibre is thickest where it is still anchored, and the segments
                // nearest the camera (u -> 1) are the ones that used to loom as untapered slabs across the lens.
                float rad = SegRad(u0);
                seg.Scale = new Vector3(rad, rad, len * 1.30f);   // 30% overlap so the chain has no visible gaps
                // A bright bead of light runs the length: each segment picks one of three SHARED materials by its
                // phase. A per-frame material-pointer write is free; 24 per-segment materials would not be.
                float pulse = Mathf.Sin(u0 * Mathf.Tau * 3f - _t * 6f);
                seg.MaterialOverride = pulse > 0.86f ? _hot : (pulse > 0.35f ? _mid : _thin);
                _segPos[n] = mid;
                _segVel[n] = dir;
            }
        }
        if (_bead != null && GodotObject.IsInstanceValid(_bead)) _bead.GlobalPosition = Point(Mathf.PosMod(_t * 0.55f, 1f));
    }

    // ================= THE CEREMONY =================

    // COMMIT. Fire-and-forget: Game owns the ceremony clock and this must never call back into it — a callback fired
    // from a node that QueueFrees is precisely how a refund gets lost. Used flips NOW, before any tween, so the
    // interact prompt and the minimap pin both drop the stone on this frame.
    // NOT SINGLE-USE. The stone is a sixty-second WINDOW, not one shot: a warden may unweave as many abilities as
    // they can get through before it crumbles. So this no longer flips Used — the clock alone decides when the
    // stone is done, and it is checked in _Process against a ceremony being in flight.
    public void Unweave(int slot, Color dtCol, int levels)
    {
        if (_rune == null || slot < 0 || slot >= _rune.Length) { Sink(0.2f); return; }
        if (_threadSlot != slot) BeginThread(slot, dtCol);
        _dt = DamageTypes.Legible(dtCol); _cerSlot = slot; _cerT = 0f; _relDone = 0;    // the BURST inherits this — a white burst has no element

        _cerPresenting = false; _cerBursting = false; _cerPhaseT = 0f; _cerCarryT = 0f; _bfxFired = false; _cerBurstWait = 0f;
        // THE LENGTH OF THIS PARTICULAR CARRY, in _face space — mark to seat. The thread's slack is spent against it
        // as she climbs, so it is dead straight exactly when she arrives, at any size and from any groove.
        _cerSpan0 = 0f; _cerLen0 = -1f; _cerTautNow = -1f;
        if (_weaver != null && _rise != null && _face != null && _proj != null && slot < _proj.Length && _proj[slot] != null)
            _cerSpan0 = Mathf.Max(0.001f, (_face.ToLocal(_rise.ToGlobal(_weaver.SeatPos)) - _proj[slot].Position).Length());
        // GRAB -> CARRY -> PRESENT -> BURST, each step started by the previous one REPORTING that it finished.
        // Read top to bottom it is the whole choreography, and it holds at any size or speed she is ever given.
        if (_weaver != null)
            _weaver.Bite(0.45f, () =>                                   // grab the thread where she read it
                _weaver.GoHome(0f, () =>                                // carry it back to the seat she spawned on
                {
                    // FACE THE PLAYER FIRST, snapped — she is holding the thread up for them to see, so she may
                    // not present a flank for even a few frames while a slerp catches up.
                    _weaver.PresentToPlayer();
                    _cerPresenting = true;                              // legs up + shimmy; the mark starts rattling
                    _weaver.Bite(1.0f, () => { _cerPresenting = false; _cerBursting = true; _cerPhaseT = 0f; });
                }));
        else _cerBursting = true;                                       // no weaver (fallback rock): just burst
        // CLAIM THE SLOT IMMEDIATELY. The ability is already out of the kit by the time this runs, so the half-
        // second RefreshSlots poll would find the slot empty and switch its sigil off mid-burst. Untied grooves
        // are skipped by that poll, so marking it here hands the mark to the ceremony for the rest of the stone's
        // life. Untie() itself still runs later for the rune-bar break; it early-outs on the second call.
        if (_untied != null && slot >= 0 && slot < _untied.Length) _untied[slot] = true;
        _taut = 1f; _twist = 8f;
        // The old flourish is retired: a floating gold-ruled card with orbiting arc shards, which reviewers called
        // "an empty gold-ruled frame ... like unfinished placeholder art" and the user simply hates. The unmaking
        // now happens to the PROJECTED SIGIL ITSELF — shake, then burst — which is the thing the player is looking
        // at anyway. SpawnSigil is left in the file, unused, in case the card is ever wanted back.
        // SpawnSigil(slot);
        BuildRefundMotes(levels);
        _spider?.Unweave(dtCol);
        // Send her to the mark. The target is the rune's own anchor, lifted and pushed out along its normal so she
        // stands ON the face beside it rather than clipping into the rock — and the ceremony above waits for her.
        _weaverBit = false; _weaverWait = 0f;
        _weaver?.WalkTo(WeaverPerch(slot), WeaverBudget);
        if (_runeMat != null && _runeMat[slot] != null) _runeMat[slot].EmissionEnergyMultiplier = 3.2f;   // one bright flare: THIS one
    }

    // Where she stands to work a given mark: just above the rune's anchor, on the rock's own shell. She is projected
    // onto that shell every step anyway, so this only has to be close — the surface walk does the rest.
    private Vector3 WeaverPerch(int slot)
    {
        if (_rune == null || slot < 0 || slot >= _rune.Length) return Position;
        return RuneAnchorLocal(slot) + new Vector3(0f, StoneH * 0.10f, 0f);
    }

    private void SpawnSigil(int slot)
    {
        var w = World(); if (w == null) return;
        _sigilPos = ToGlobal(RuneAnchorLocal(slot)) + Vector3.Up * 0.55f + GlobalTransform.Basis * (_runeNormal[slot] * 0.22f);
        _sigil = new Node3D { Position = _sigilPos };
        w.AddChild(_sigil);
        _sigil.AddChild(new MeshInstance3D { Mesh = Bead, MaterialOverride = _hot, Scale = Vector3.One * 0.09f, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        // SIX arcs, because six can leave one at a time and still read as a ring coming apart: at four it reads as a
        // broken square, at eight the departures blur into one event.
        _arc = new MeshInstance3D[6];
        for (int i = 0; i < 6; i++)
        {
            float a = i / 6f * Mathf.Tau;
            var arc = new MeshInstance3D { Mesh = UnitBox, MaterialOverride = _mid, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            arc.Scale = new Vector3(0.175f, 0.022f, 0.022f);
            arc.Position = new Vector3(Mathf.Cos(a) * 0.20f, Mathf.Sin(a) * 0.20f, 0f);
            arc.RotationDegrees = new Vector3(0f, 0f, Mathf.RadToDeg(a) + 90f);   // TANGENT to the ring, not radial: a radial spoke reads as a sun, a tangent reads as a woven band
            _sigil.AddChild(arc);
            _arc[i] = arc;
        }
        // Aimed at the eye ONCE and then frozen — a per-frame billboard on a 0.8s effect is churn nobody sees. This
        // is safe here only because the node is already in the tree at its final world position.
        var p = Game.I?.Player;
        if (p != null && GodotObject.IsInstanceValid(p) && (p.EyePos - _sigilPos).LengthSquared() > 0.01f)
            _sigil.LookAtFromPosition(_sigilPos, p.EyePos, Vector3.Up);
    }

    private void BuildRefundMotes(int levels)
    {
        var w = World(); if (w == null) return;
        int n = Mathf.Clamp(levels, 1, MoteCap);
        float carry = levels / (float)n;
        // ThreadMat, not Game.ToonEmissive: same clipping story as the thread — at 0.85 through GlowEmission an Ember
        // refund mote rendered as a flat unlit-looking yellow polygon with the blue channel deleted, i.e. "a sticker
        // pasted on the rock". A saturated core at 0.55 keeps the damage type and stops the facets blowing out.
        var mm = ThreadMat(_dt, 0.55f);
        _rm = new MeshInstance3D[n]; _rmFrom = new Vector3[n]; _rmBow = new Vector3[n]; _rmT = new float[n]; _rmDelay = new float[n];
        _rmCount = n;
        // THE BOW IS BUILT IN CAMERA SPACE. A random world-space bow sent half the motes sliding ACROSS the boulder's
        // face — they read as stickers on the stone because they never left it. Bowing along the camera's own right/up
        // and pulling toward the eye means every mote leaves the rock's silhouette on its first few frames and arrives
        // as a stream converging on the player, which is the entire "your levels are coming home" read.
        Vector3 br = Vector3.Right, bu = Vector3.Up, bz = Vector3.Back;
        var pc = Game.I?.Player;
        if (pc != null && GodotObject.IsInstanceValid(pc) && pc.Cam != null)
        { var cb = pc.Cam.GlobalTransform.Basis; br = cb.X; bu = cb.Y; bz = cb.Z; }
        // 23 levels still reads as 23 with 8 motes because SIZE and DENSITY carry the volume, not the count: a mote
        // that carries three levels is visibly heavier, and a big refund arrives as a fast stream where a small one
        // arrives as three deliberate motes.
        float s = Mathf.Clamp(0.055f * Mathf.Pow(carry, 0.34f), 0.055f, 0.16f);
        float span = n > 1 ? 0.30f : 0f;
        for (int i = 0; i < n; i++)
        {
            _rm[i] = new MeshInstance3D { Mesh = Bead, MaterialOverride = mm, Scale = Vector3.One * s, Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            w.AddChild(_rm[i]);
            _rmDelay[i] = MoteStart + (n > 1 ? span * i / (n - 1) : 0f);
            // alternating left/right off the view axis + always UP + always a little toward the eye
            _rmBow[i] = br * (_rng.RandfRange(0.28f, 0.62f) * ((i & 1) == 0 ? 1f : -1f))
                      + bu * _rng.RandfRange(0.20f, 0.58f)
                      + bz * _rng.RandfRange(0.16f, 0.40f);
        }
    }

    private const float MoteStart = 1.18f, MoteFly = 0.36f;   // first mote leaves as the mark parts, last lands at 1.84 — inside Game's 2.2s ceremony with the tail free for the strip's closing line

    private void TickCeremony(float dt)
    {
        if (_cerT < 0f) return;

        // THE WEAVER GETS THERE FIRST. The unweaving is hers to perform, so the whole ceremony clock is held while
        // she crosses the rock — otherwise the mark has already come apart by the time she arrives and she is
        // reacting to something that finished without her. The hold releases the instant her palps start closing,
        // so the mark parts DURING the bite rather than after it.
        // (The old arrive-then-bite hold that lived here is GONE. It froze _cerT until she reached the mark,
        // which the event chain in Unweave now owns end to end — leaving it in place stalled the clock for the
        // first half-second of every ceremony and fought the chain for control of the same beats.)
        float p0 = _cerT;
        _cerT += dt;

        // THE UNMAKING — EVENT DRIVEN. Nothing here waits on a stopwatch except the burst itself, which is a VFX
        // length rather than a movement. Every other beat ends when the weaver says it has ended:
        //     Unweave()  -> Bite(grab, ...)    ends -> GoHome(...)  arrives -> Bite(rear, ...) ends -> BURST
        // Timing her instead was wrong twice over in one session: rescaling her sent the crown-to-mark trip from
        // 3s to 8s, and the Froude cadence fix moved it again. Any hard beat here is correct at exactly one size.
        if (_cerSlot >= 0 && _projMat != null && _cerSlot < _projMat.Length && _projMat[_cerSlot] != null)
        {
            // SHAKE runs for exactly as long as she is presenting — it starts when the rear does and ends with it,
            // so it stretches or shortens with her, automatically.
            float shake = _cerBursting ? Mathf.Max(0f, 1f - _cerPhaseT / 0.20f)
                                       : (_cerPresenting ? 1f : 0f);
            float burst = _cerBursting ? Mathf.Clamp(_cerPhaseT / BurstDur, 0f, 1f) : 0f;
            // THE MARK DOES NOT BURST UNTIL SHE IS DONE. The event chain already waits for the rear to finish, but
            // GoHome fires its arrival callback IMMEDIATELY when she happens to already be near the seat — so on a
            // short carry the rear could start, and finish, while she was still climbing, and the mark blew apart
            // under a spider who had not got there yet. This is the backstop: the burst clock simply does not run
            // while she is moving or still holding the bite, whatever the callbacks think.
            // CARRY WATCHDOG. She has to actually get home for the chain to advance, and a surface walk can fail
            // to converge — the seat sits near the apex where the shell has the least resolution. Measured: she
            // reported `arrived False` for five seconds straight and the presentation never fired at all. If the
            // climb overruns, put her on the seat and run the beat anyway: losing the crawl is survivable, losing
            // the snap (and the level-up behind it) is not.
            if (!_cerPresenting && !_cerBursting && _weaver != null)
            {
                _cerCarryT += dt;
                // NO TELEPORT. She walks, or she presents wherever she got to — jumping her to the seat was a
                // cheat that hid the real fault (an arrival radius she could never land inside) and looked exactly
                // like what it was. The watchdog now only guarantees the beat still HAPPENS; it never moves her.
                if (_cerCarryT > 12.0f && !_weaver.Biting)   // a HANG guard, nothing more — it must never be the normal path
                {
                    _weaver.PresentToPlayer();
                    _cerPresenting = true;
                    _weaver.Bite(1.0f, () => { _cerPresenting = false; _cerBursting = true; _cerPhaseT = 0f; });
                }
            }

            // …BUT THE WATCHDOG HAS TO BE ABLE TO OVERRIDE IT. Holding the burst clock on Arrived is right in the
            // normal case (GoHome fires its arrival callback immediately when she is already near the seat, so
            // without this the rear could start and finish mid-climb). It is a DEADLOCK in the abnormal one: if her
            // surface walk never converges she is never Arrived, _cerPhaseT never advances, the burst never reaches 1,
            // _cerT never clears — and the refund the burst is supposed to hand off to is stranded forever with the
            // ability already gone. _cerCarryT stops accumulating once the watchdog fires, so it stays latched.
            bool sheIsDone = _weaver == null || (!_weaver.Biting && (_weaver.Arrived || _cerCarryT > 12.0f));
            // A HARD BACKSTOP ON THE BURST ITSELF. Once the burst has been ordered, it completes — inside 1.5s at the
            // latest — whatever the weaver is doing. Every gate above is a LOOK decision (do not blow the mark apart
            // before she has presented it); none of them is worth the refund. Measured failure: she never reported
            // Arrived, _cerPhaseT never advanced, _cerT never cleared, and eleven banked levels became permanently
            // unspendable with the ability already dissolved. The player's build must not depend on a gait solver
            // converging. If she is late, the mark parts without her — a worse SHOT, not a broken RUN.
            if (_cerBursting) _cerBurstWait += dt;
            if (_cerBursting && (sheIsDone || _cerBurstWait > 1.5f)) _cerPhaseT += dt;

            // THE THREAD IS IN HER MOUTH. From the moment she grabs it the ribbon stops running rock -> sigil and
            // runs MOUTH -> sigil instead, rebuilt every frame from where her palps actually are. It is the whole
            // reason the carry reads as carrying: the line follows her up the stone, and the slack in it is spent
            // as she climbs, so by the time she is presenting at the top it is dead straight and visibly under
            // tension — which is what makes the snap land.
            // …and it keeps following her right up to the SNAP, not merely to the start of the burst: the mark spends
            // its first tenth of a second winding up, and a thread that froze in space for that tenth would let go of
            // the mouth it is supposed to be held in just before the one frame everybody is looking at.
            if (_weaver != null && _beam[_cerSlot] != null && !_bfxFired)
            {
                // INTO _face SPACE. MouthPar is in _rise space (the weaver's parent), but _proj/_beam are children
                // of _face, which carries BOTH an offset and a uniform scale. Feeding the ribbon one point from each
                // space is why the mouth end flew off into the distance as the run stretched — the error scaled with
                // the length. Convert through world, which is the only space the two agree on.
                var mouth = _face.ToLocal(_rise.ToGlobal(_weaver.MouthPar));
                var mark = _proj[_cerSlot] != null ? _proj[_cerSlot].Position : mouth;
                var span = mark - mouth;
                float len = Mathf.Max(span.Length(), 0.001f);
                // Sag falls off as the run lengthens: slack while she is still beside the mark, none at full stretch.
                // DEAD STRAIGHT while presenting. Slack is spent as she climbs, and by the time she is holding it
                // up at the top there is none left — a line that still sags cannot read as being under tension, and
                // the snap is the whole point of the beat.
                // SLACK IS A FRACTION OF THE CARRY, not of a world constant. This used to read
                //     1 - len / (StoneH * 0.55)
                // which compares a length in _face LOCAL units against a WORLD one: _face is scaled by StoneH/1.30
                // (=3.5 on the 4.55 stone), so `len` tops out around 0.6 local against a 2.50 threshold and the
                // expression never fell below ~0.76. The thread therefore carried three quarters of its sag the whole
                // way up and NEVER went taut — which is the one thing the beat is built on. Measuring against the
                // actual mark→seat distance is unit-safe by construction and rescales with her automatically.
                // NORMALISED OVER THE RANGE SHE CAN ACTUALLY COVER. Measuring slack as 1 - len/span assumes she can
                // bring her mouth all the way to the mark, and she cannot: the mark floats ProjDist in FRONT of the
                // rock face and she is crawling ON that face, so the run never shortens below ~58% of the span. The
                // thread therefore only ever tightened through the last 42% of its travel — a shallow bow that went
                // slightly less shallow, which is exactly what "it isn't going taut" looks like. Anchoring the far end
                // to the distance she starts at gives the beat its whole range back, at any size and from any groove.
                if (_cerLen0 < 0f) _cerLen0 = len;
                float room = Mathf.Max(_cerSpan0 - _cerLen0, 0.0001f);
                float slack = _cerPresenting || _cerSpan0 <= 0f ? 0f : Mathf.Clamp((_cerSpan0 - len) / room, 0f, 1f);
                _cerTautNow = 1f - slack;
                // …and TELL THE SHADER. Straight geometry alone reads as loose: energy_trail draws four wandering
                // filaments, so without this they keep waving at full stretch and the thread never looks pulled.
                if (_beamMat[_cerSlot] != null) _beamMat[_cerSlot].SetShaderParameter("taut", _cerTautNow);
                var mid = mouth + span * 0.5f - Vector3.Up * (len * 0.28f * slack);
                _beam[_cerSlot].Mesh = TrailRibbon(mouth, mid, mark, GlyphR * 0.95f);
                _beam[_cerSlot].Position = Vector3.Zero;
                _beam[_cerSlot].Rotation = Vector3.Zero;
                // NOT every frame. PresentToPlayer SNAPS the Basis, and the per-frame orientation pass in Tick
                // writes that same Basis from the heading — calling both every frame is two authors fighting over
                // one transform, which is what span her ~50 times on the spot while she worked the thread. It is
                // called ONCE on entering the present; her heading is stable after that and Tick maintains it.
            }

            _projMat[_cerSlot].SetShaderParameter("shake", shake);
            _projMat[_cerSlot].SetShaderParameter("burst", burst);
            // NO `dissolve` ON THE THREAD ANY MORE. That uniform erases the ribbon from the stone end and lets the
            // remainder retract toward the sigil, which is a thread being PUT AWAY — the user's word for it was
            // "retreats". The thread now stays whole and taut right up to the pop and then comes apart into real
            // flying pieces (SnapThread), which is the only way a line under tension can look like it failed.
            if (!_bfxFired && burst >= PopAt) { _bfxFired = true; FireBurst(_cerSlot); }

            if (burst >= 1f)
            {
                if (_proj[_cerSlot] != null) _proj[_cerSlot].Visible = false;
                if (_beam[_cerSlot] != null) _beam[_cerSlot].Visible = false;
                _cerT = -1f; _cerSlot = -1; _cerBursting = _cerPresenting = false; _cerPhaseT = 0f;
                _cerTail = 1.2f;   // a settle grace, NOT a wait for her — see Performing
                if (Life <= 0f) { SpiderGoHome(); Consume(); }   // expiry waited for the animation; take it now
                return;
            }
        }

        // The thread TIGHTENS. A tightening line is the entire language of "something is pulling on this".
        _taut = Mathf.MoveToward(_taut, 0.22f, dt / 0.14f * 0.78f);
        TickThread(dt);

        // A ROLLING UNZIP, not two snapshots. The rejected build parted 8 strands at 0.62 and everything else at 0.96,
        // and the captures land at ~0.37 / ~0.80 / ~1.30 — so "thread taut" and "thread unravelling" photographed the
        // same frame and the middle beat did not exist. Releasing continuously from 0.44 to 1.04, IN INDEX ORDER (which
        // runs rune end -> camera end), means the parting has a visible DIRECTION and every instant in that window
        // shows a different amount of thread still woven. The freed fibres then live up to 0.85s instead of 0.26, so
        // the ones that parted first are still in the air when the last ones let go.
        if (_cerT >= RelStart && _seg != null)
        {
            int upto = Mathf.Clamp(Mathf.CeilToInt(_seg.Length * (_cerT - RelStart) / RelSpan), 0, _seg.Length);
            if (upto > _relDone) { ReleaseSegments(_relDone, upto, 0.85f); _relDone = upto; }
        }
        // 0.96 — the mark parts, permanently.
        if (p0 < 0.96f && _cerT >= 0.96f)
        {
            Untie(_cerSlot);
            if (_seg != null && _seg.Length > 0 && _seg[0] != null && GodotObject.IsInstanceValid(_seg[0]))
                Fx.Sparks(_seg[0].GlobalPosition, _dt, 0.075f, 14, 3.2f);   // pooled and it SKIPS gracefully when exhausted — the releasing strands have to carry the beat alone
        }
        // A breath out and back: BRIGHTNESS only, never a colour flash. The pool lights wet moss and base mushrooms,
        // and a one-frame ember flash on wet moss reads as the stone catching fire.
        if (_light != null && !_sinking)
            _light.LightEnergy = _cerT < 0.96f ? 0.22f
                : (_cerT < 1.08f ? Mathf.Lerp(0.22f, 0.05f, (_cerT - 0.96f) / 0.12f) : Mathf.Min(0.20f, 0.05f + (_cerT - 1.08f) * 0.55f));
        TickFreeSegments(dt);

        // The sigil loses one arc at a time from 0.20. Sequential, never simultaneous: a ring that pops all at once
        // is an explosion, a ring that loses one piece at a time is being TAKEN APART.
        if (_arc != null)
            for (int i = 0; i < _arc.Length; i++)
            {
                var arc = _arc[i]; if (arc == null || !GodotObject.IsInstanceValid(arc)) continue;
                float go = 0.66f + i * 0.050f;
                if (_cerT < go) continue;
                float k = Mathf.Min(1f, (_cerT - go) / 0.22f);
                arc.Position += arc.Position.Normalized() * (0.55f * dt);
                arc.RotationDegrees += new Vector3(0f, 0f, 260f * dt);
                arc.Scale = new Vector3(0.175f, 0.022f, 0.022f) * (1f - k);
                if (k >= 1f) arc.Visible = false;
            }
        if (_sigil != null && GodotObject.IsInstanceValid(_sigil) && _cerT >= 1.40f) { _sigil.QueueFree(); _sigil = null; _arc = null; }

        TickRefund(dt);

        // Behind the menu, where nobody is watching and it is free: the weaver walks home and the stone sinks. The
        // level-up window opens at 1.6 on Game's clock, so this tail is covered.
        // THE CEREMONY NO LONGER ENDS THE STONE. It used to send her home and sink the rock the moment the mark
        // parted, because one unweave was the whole life of the shrine. Now the burst just finishes and she stays
        // where she is, at the peak, ready for the next one — the clock in _Process is the only thing that sinks
        // the stone, and it waits for _cerT to go idle first.
        // NO TIME-BASED TEARDOWN. A leftover `_cerT >= 3.3f` used to end the ceremony here, and it fired the moment
        // the presentation began (measured: cerT 3.10 with present just true, then slot -1 on the next sample) —
        // so the mark never shook, never burst, and the level-up opened over a spider still holding the thread.
        // The ONLY exit is the burst completing, which lives with the rest of the chain above.
    }

    // ================= THE UNMAKING — BURST VFX =================
    //
    // What was wrong with the version this replaces, in the user's words: "the thread after bursting just retreats
    // into the sigil, but no it needs to like burst", and "the sigil just expands and bursts but there isn't any
    // vfx and since it's a quad texture as it expands you can see it reach the boundaries of the invis quad".
    // Both faults are the same mistake — asking the SOURCE ART to be the explosion. A texture on a quad can only
    // ever grow until it hits its own rectangle, and a shader-side `cut` on the trail can only ever erase the
    // ribbon from one end, which is a retract, not a snap.
    //
    // So the mark's art now only supplies the FLASH and then gets out of the way (see sigil_projection.gdshader:
    // wind-up, capped growth inside a margin, faded out under the debris), and the burst itself is real geometry:
    //   - an expanding shock RING with a hot leading lip, easing out as it widens
    //   - a core FLASH, one bright breath at the instant of the unmaking
    //   - SHARDS thrown radially out of the mark, stretched along their flight and dragged to a stop
    //   - the THREAD coming apart ALONG ITS OWN LENGTH, laid out at frame one exactly where the ribbon was
    //   - EMBERS that outlive all of it, so the beat has a tail instead of a hard stop
    //
    // BUDGET CAPPED BY CONSTRUCTION (DEV_HANDOFF: uncapped fan-out froze MP once). Every piece above is a fixed
    // instance in one of two MultiMeshes, so forty-odd pieces of debris cost two draw calls and two nodes, and the
    // count cannot grow with the number of slots, levels refunded or players.
    private const float BurstDur = 0.85f;   // the MARK's clock — wind-up, pop, fade. Reaching 1 ends the ceremony.
    private const float PopAt = 0.12f;      // where in that clock the wind-up ends and everything lets go at once
    private const float RingDur = 0.34f;    // a SHOCK, not a smoke ring; at 0.52 it was still hanging there after the mark had gone
    private const float BfxLife = 1.9f;     // the embers outlive the ceremony on purpose; they carry into the level-up
    private const int ShardN = 26;
    private const int FragN = 14;           // pieces of the snapped thread — sampled from the ribbon it actually was
    private const int StreakN = ShardN + FragN;
    private const int MoteN = 16;

    private static Shader _ringShader, _shardShader;
    private static Shader RingShader => _ringShader ??= GD.Load<Shader>("res://shaders/burst_ring.gdshader");
    private static Shader ShardShader => _shardShader ??= GD.Load<Shader>("res://shaders/burst_shard.gdshader");

    private Node3D _bfx; private float _bfxT = -1f; private bool _bfxFired;
    private ShaderMaterial _bfxRingM, _bfxCoreM;
    private MultiMesh _bfxStreakMM, _bfxMoteMM;
    private float _bfxRingR, _bfxUnit;      // ring quad radius and one glyph radius, both in WORLD units
    private readonly Vector3[] _bsP = new Vector3[StreakN], _bsV = new Vector3[StreakN], _bsAxis = new Vector3[StreakN];
    private readonly float[] _bsAge = new float[StreakN], _bsLife = new float[StreakN], _bsLen = new float[StreakN],
                             _bsW = new float[StreakN], _bsSeed = new float[StreakN], _bsSpin = new float[StreakN],
                             _bsDrag = new float[StreakN], _bsInt = new float[StreakN];
    private readonly bool[] _bsAlign = new bool[StreakN];   // true = lie along the FLIGHT (a shard), false = along the THREAD
    private readonly Vector3[] _bmP = new Vector3[MoteN], _bmV = new Vector3[MoteN];
    private readonly float[] _bmAge = new float[MoteN], _bmLife = new float[MoteN], _bmSize = new float[MoteN],
                             _bmSeed = new float[MoteN], _bmInt = new float[MoteN];

    private static readonly Transform3D Parked = new Transform3D(new Basis(Vector3.Zero, Vector3.Zero, Vector3.Zero), Vector3.Zero);

    // Fired ONCE, at the end of the mark's wind-up. Everything is built in the sigil's own plane and then handed a
    // world transform, so the whole burst can be reasoned about in plain 2D: +X right across the face, +Y up it,
    // +Z out of it toward whoever the stone turned to greet.
    private void FireBurst(int slot)
    {
        if (Game.I == null || _face == null || _proj == null || slot < 0 || slot >= _proj.Length) return;
        if (_bfx != null && GodotObject.IsInstanceValid(_bfx)) _bfx.QueueFree();

        var xf = _face.GlobalTransform;
        _bfxUnit = GlyphR * xf.Basis.Column0.Length();       // _face carries a uniform scale; this is one glyph radius in world units
        var origin = xf * (_proj[slot] != null ? _proj[slot].Position : Vector3.Zero);

        // PARENTED TO THE WORLD, NOT TO THE STONE. The shrine can sink while the last embers are still in the air —
        // unweave with a second left on the clock and it does exactly that — and debris that slides into the ground
        // with the rock it came from is the tell that it was never debris at all. Sink() also ClearThread()s, which
        // takes the shrine's own scratch node with it.
        _bfx = new Node3D();
        Game.I.AddChild(_bfx);
        _bfx.GlobalTransform = new Transform3D(
            new Basis(xf.Basis.Column0.Normalized(), xf.Basis.Column1.Normalized(), xf.Basis.Column2.Normalized()), origin);
        _bfxT = 0f;

        // 3.0, was 5.2. A front that ends up nine glyph radii across is not a shock coming off a hand-sized mark —
        // it is a hoop thrown around the whole stone, and with the scene's bloom on top it read as a lasso.
        // The quad is 3.6 but the front only travels to 2.6, for the same reason the sigil's own quad carries a
        // margin: a ring that reaches its mesh's edge gets cut into four arcs by the rectangle, which is the exact
        // artefact this whole pass exists to remove.
        _bfxRingR = _bfxUnit * 3.6f;
        _bfxRingM = new ShaderMaterial { Shader = RingShader, RenderPriority = 4 };
        _bfxRingM.SetShaderParameter("col", _dt);
        _bfxRingM.SetShaderParameter("seed", _rng.Randf());
        _bfxRingM.SetShaderParameter("flash", 0f);
        _bfx.AddChild(new MeshInstance3D
        {
            Mesh = Vis.Quad(new Vector2(_bfxRingR * 2f, _bfxRingR * 2f)), MaterialOverride = _bfxRingM,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        });

        // The core flash is its OWN quad rather than a term on the ring's, because it wants to be small and the ring
        // wants to be five glyphs wide — sharing one mesh would spend the flash's resolution on empty margin.
        _bfxCoreM = new ShaderMaterial { Shader = RingShader, RenderPriority = 5 };
        _bfxCoreM.SetShaderParameter("col", _dt);
        _bfxCoreM.SetShaderParameter("ring_amt", 0f);
        _bfx.AddChild(new MeshInstance3D
        {
            Mesh = Vis.Quad(new Vector2(_bfxUnit * 3.4f, _bfxUnit * 3.4f)), MaterialOverride = _bfxCoreM,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        });

        _bfxStreakMM = NewBurstMultiMesh(StreakN, 0, out var streakNode);
        _bfxMoteMM = NewBurstMultiMesh(MoteN, 1, out var moteNode);
        streakNode.CustomAabb = moteNode.CustomAabb = new Aabb(Vector3.One * -_bfxRingR * 2f, Vector3.One * _bfxRingR * 4f);

        for (int i = 0; i < ShardN; i++)
        {
            // Evenly spaced angles with a jitter of less than one step: pure random angles clump, and a clumped
            // radial spray reads as two or three fans rather than as one thing coming apart.
            float a = (i + _rng.RandfRange(0f, 0.75f)) / ShardN * Mathf.Tau;
            var dir = new Vector3(Mathf.Cos(a), Mathf.Sin(a), _rng.RandfRange(-0.22f, 0.22f)).Normalized();
            // THEY START ON THE EMBLEM'S RIM, NOT AT ITS CENTRE, and they do not fly straight out of it. Spawned at
            // the middle and aimed dead radially, 26 equal streaks converge on one point and the result is a
            // dandelion clock — a decal, not debris. Starting them out on the ring means each one is a piece that
            // LEFT the mark, and the tangential lean means no two of them point at the same place.
            _bsP[i] = dir * (_bfxUnit * _rng.RandfRange(0.80f, 1.15f));
            var tangent = new Vector3(-dir.Y, dir.X, 0f);
            var fly = (dir + tangent * _rng.RandfRange(-0.34f, 0.34f)).Normalized();
            // A WIDE SPREAD OF SPEEDS. Uniform speed is the other half of the dandelion: every piece reaching the
            // same distance at the same time is the one thing debris never does.
            float sp = Mathf.Lerp(3.4f, 12.5f, Mathf.Pow(_rng.Randf(), 1.7f));
            _bsV[i] = fly * (_bfxUnit * sp);
            _bsAxis[i] = fly; _bsAlign[i] = true; _bsSpin[i] = 0f;
            _bsAge[i] = 0f; _bsLife[i] = _rng.RandfRange(0.34f, 0.68f);
            _bsLen[i] = _bfxUnit * _rng.RandfRange(0.16f, 0.45f);
            _bsW[i] = _bfxUnit * _rng.RandfRange(0.055f, 0.115f);
            _bsSeed[i] = _rng.Randf();
            _bsInt[i] = _rng.RandfRange(0.45f, 1f);         // a field of identically bright pieces reads as a printed pattern
            _bsDrag[i] = _rng.RandfRange(3.2f, 5.2f);       // they lose the fight with the air quickly; a shard that coasts reads as a projectile
        }
        SnapThread(slot);

        for (int i = 0; i < MoteN; i++)
        {
            float a = _rng.Randf() * Mathf.Tau;
            var dir = new Vector3(Mathf.Cos(a), Mathf.Sin(a), _rng.RandfRange(-0.30f, 0.30f)).Normalized();
            _bmP[i] = dir * _bfxUnit * _rng.RandfRange(0.20f, 1.10f);
            _bmV[i] = dir * (_bfxUnit * _rng.RandfRange(1.6f, 4.2f));
            _bmAge[i] = 0f; _bmLife[i] = _rng.RandfRange(1.00f, 1.75f);
            _bmSize[i] = _bfxUnit * _rng.RandfRange(0.16f, 0.40f);
            _bmSeed[i] = _rng.Randf();
            _bmInt[i] = _rng.RandfRange(0.40f, 0.85f);     // the tail is meant to be the quiet part of the beat
        }
    }

    private MultiMesh NewBurstMultiMesh(int count, int kind, out MultiMeshInstance3D node)
    {
        var mat = new ShaderMaterial { Shader = ShardShader, RenderPriority = kind == 0 ? 6 : 4 };
        mat.SetShaderParameter("col", _dt);
        mat.SetShaderParameter("kind", kind);
        // ORDER MATTERS: format and custom-data flags must be set BEFORE InstanceCount, because setting the count is
        // what allocates the buffer they describe. Set afterwards and the buffer is silently reallocated empty.
        var mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseCustomData = true,
            Mesh = Vis.Quad(Vector2.One)
        };
        mm.InstanceCount = count;
        for (int i = 0; i < count; i++) { mm.SetInstanceTransform(i, Parked); mm.SetInstanceCustomData(i, new Color(1f, 0f, 0f, 0f)); }
        node = new MultiMeshInstance3D { Multimesh = mm, MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        _bfx.AddChild(node);
        return mm;
    }

    // THE THREAD BREAKS ALONG ITS OWN LENGTH. The pieces start exactly where the ribbon was, at the length it had, so
    // the first frame of the snap reconstructs the thread — which is the whole difference between a line breaking and
    // a handful of sparks appearing where a line used to be. Then the tension is released at the SIGIL end (which is
    // what just detonated), and the recoil runs back down the line: the pieces nearest the mark are thrown hardest,
    // the far end merely slackens.
    private void SnapThread(int slot)
    {
        for (int k = ShardN; k < StreakN; k++) { _bsAge[k] = 1f; _bsLife[k] = 1f; }   // start dead; a thread we cannot locate simply has no pieces
        if (_beam == null || slot < 0 || slot >= _beam.Length || _beam[slot] == null || _bfx == null) return;

        var xf = _face.GlobalTransform;
        Vector3 markL = _proj[slot] != null ? _proj[slot].Position : Vector3.Zero;
        // Her mouth if she is holding it, otherwise the anchor on the rock's face the ribbon was built from
        // (BuildSigil: s.Position = sp + Back*ProjDist + Up*ProjLift, so this inverts exactly).
        Vector3 mouthL = _weaver != null && _rise != null
            ? _face.ToLocal(_rise.ToGlobal(_weaver.MouthPar))
            : markL - Vector3.Back * ProjDist - Vector3.Up * ProjLift;

        var inv = _bfx.GlobalTransform.AffineInverse();
        Vector3 a = inv * (xf * mouthL), b = inv * (xf * markL);
        var along = b - a;
        if (along.LengthSquared() < 1e-8f) return;
        var runDir = along.Normalized();

        for (int k = 0; k < FragN; k++)
        {
            int i = ShardN + k;
            float t0 = k / (float)FragN, t1 = (k + 1) / (float)FragN;
            Vector3 p0 = a.Lerp(b, t0), p1 = a.Lerp(b, t1);
            _bsP[i] = (p0 + p1) * 0.5f;
            _bsLen[i] = (p1 - p0).Length();
            _bsAxis[i] = runDir;
            _bsAlign[i] = false;                             // a piece of thread lies along the THREAD, not along its flight
            _bsW[i] = _bfxUnit * 0.085f;                     // as thin as the filament it came from — a fat fragment reads as a shard
            _bsAge[i] = 0f; _bsLife[i] = _rng.RandfRange(0.30f, 0.55f);
            _bsSeed[i] = _rng.Randf();
            _bsInt[i] = _rng.RandfRange(0.65f, 1f);
            _bsDrag[i] = 2.4f;
            _bsSpin[i] = _rng.RandfRange(-11f, 11f);         // tumbling is what sells a line that has gone slack

            float whip = Mathf.Lerp(0.22f, 1f, t1);          // hardest at the break
            var side = runDir.Cross(Vector3.Back);           // burst-local +Z is the plane normal
            if (side.LengthSquared() < 1e-6f) side = Vector3.Up;
            side = side.Normalized() * ((k & 1) == 0 ? 1f : -1f);
            _bsV[i] = side * (_bfxUnit * 6.0f * whip * _rng.RandfRange(0.7f, 1.35f))
                    - runDir * (_bfxUnit * 3.4f * whip)      // recoil AWAY from the break, back down the line
                    + Vector3.Back * (_bfxUnit * _rng.RandfRange(-0.5f, 0.5f));
        }
        _beam[slot].Visible = false;   // the ribbon is now these pieces
    }

    private void TickBurstFx(float dt)
    {
        if (_bfx == null) return;
        if (!GodotObject.IsInstanceValid(_bfx)) { _bfx = null; return; }
        _bfxT += dt;

        // THE FRONT EASES OUT — fast off the mark, slowing as it widens. A constant-speed ring reads as a circle
        // being scaled; one that decelerates reads as energy losing the argument with the air.
        float rt = Mathf.Clamp(_bfxT / RingDur, 0f, 1f);
        float e = 1f - Mathf.Pow(1f - rt, 2.6f);
        if (_bfxRingM != null)
        {
            _bfxRingM.SetShaderParameter("ring", _bfxUnit * (0.30f + 2.30f * e) / _bfxRingR);
            _bfxRingM.SetShaderParameter("ring_w", Mathf.Lerp(0.040f, 0.130f, rt));   // it thickens and softens as it dies
            _bfxRingM.SetShaderParameter("ring_amt", rt >= 1f ? 0f : Mathf.Pow(1f - rt, 1.5f) * 0.62f);
        }
        if (_bfxCoreM != null)
        {
            float f = Mathf.Max(0f, 1f - _bfxT / 0.15f);
            _bfxCoreM.SetShaderParameter("flash", f * f * 1.05f);   // see burst_ring.gdshader: over 1.0 the scene's glow turns this into a poof cloud
        }

        if (_bfxStreakMM != null)
            for (int i = 0; i < StreakN; i++)
            {
                if (_bsAge[i] >= 1f) continue;
                _bsAge[i] = Mathf.Min(1f, _bsAge[i] + dt / Mathf.Max(_bsLife[i], 0.01f));
                if (_bsAge[i] >= 1f) { _bfxStreakMM.SetInstanceTransform(i, Parked); continue; }
                _bsV[i] -= _bsV[i] * Mathf.Min(1f, _bsDrag[i] * dt);
                _bsP[i] += _bsV[i] * dt;
                if (_bsSpin[i] != 0f) _bsAxis[i] = _bsAxis[i].Rotated(Vector3.Back, _bsSpin[i] * dt).Normalized();

                var dir = _bsAlign[i] && _bsV[i].LengthSquared() > 1e-8f ? _bsV[i].Normalized() : _bsAxis[i];
                // STRETCHED BY SPEED. A shard that keeps one length while it decelerates reads as a solid object;
                // one whose streak shortens as it slows reads as light. Only the shards do this — a fragment of
                // thread is a fixed piece of a fixed line and must keep the length it broke off with.
                float len = _bsLen[i] + (_bsAlign[i] ? _bsV[i].Length() * 0.030f : 0f);
                var up = Vector3.Back.Cross(dir);
                if (up.LengthSquared() < 1e-6f) up = Vector3.Up;
                up = up.Normalized();
                var b = new Basis(dir * len, up * _bsW[i], dir.Cross(up).Normalized());
                // The quad is centred on its own origin, so the HEAD lands on the tracked point and the tail trails it.
                _bfxStreakMM.SetInstanceTransform(i, new Transform3D(b, _bsP[i] - dir * (len * 0.5f)));
                _bfxStreakMM.SetInstanceCustomData(i, new Color(_bsAge[i], _bsSeed[i], _bsInt[i], 1f));
            }

        if (_bfxMoteMM != null)
            for (int i = 0; i < MoteN; i++)
            {
                if (_bmAge[i] >= 1f) continue;
                _bmAge[i] = Mathf.Min(1f, _bmAge[i] + dt / Mathf.Max(_bmLife[i], 0.01f));
                if (_bmAge[i] >= 1f) { _bfxMoteMM.SetInstanceTransform(i, Parked); continue; }
                _bmV[i] -= _bmV[i] * Mathf.Min(1f, 2.1f * dt);
                _bmV[i] += Vector3.Up * (_bfxUnit * 0.55f * dt);   // the tail RISES; embers that fall read as ash, and this is a grove, not a fire
                _bmP[i] += _bmV[i] * dt;
                var b = new Basis(Vector3.Right * _bmSize[i], Vector3.Up * _bmSize[i], Vector3.Back);
                _bfxMoteMM.SetInstanceTransform(i, new Transform3D(b, _bmP[i]));
                _bfxMoteMM.SetInstanceCustomData(i, new Color(_bmAge[i], _bmSeed[i], _bmInt[i], 1f));
            }

        if (_bfxT > BfxLife)
        {
            _bfx.QueueFree(); _bfx = null; _bfxStreakMM = null; _bfxMoteMM = null; _bfxRingM = null; _bfxCoreM = null;
        }
    }

    // The unzip window. Start held to 0.44 so 02b_ceremony (~0.37s) still photographs a WHOLE thread under tension.
    private const float RelStart = 0.44f, RelSpan = 0.60f;
    private int _relDone;

    private void ReleaseSegments(int from, int to, float window)
    {
        if (_seg == null) return;
        for (int i = from; i < to && i < _seg.Length; i++)
        {
            if (_segFree[i]) continue;
            _segFree[i] = true;
            float frac = i / (float)_seg.Length;
            Vector3 dir = _segVel[i].LengthSquared() > 1e-6f ? _segVel[i].Normalized() : Vector3.Up;
            Vector3 side = dir.Cross(Vector3.Up);
            if (side.LengthSquared() < 1e-4f) side = dir.Cross(Vector3.Right);
            side = side.Normalized();
            // The two strands spring APART — that is the difference between unravelling and shattering.
            _segVel[i] = dir * 0.5f + side * ((i & 1) == 0 ? 1f : -1f) * (0.7f + 0.35f * frac) + Vector3.Up * 0.32f;
            _segSpin[i] = _rng.RandfRange(180f, 340f);
            _segShrink[i] = window * (0.45f + frac * 0.55f);
            // A released strand is a SHORT fibre, not the whole span it used to bridge. Uncapped, the segments nearest
            // the camera flew as metre-long blades straight through the boulder and out through the ground plate.
            _segLen[i] = Mathf.Min(_segLen[i], 0.12f);
            // Snapshot the ORIENTATION it had at the instant the weave failed and spin that, instead of calling
            // RotateObjectLocal on a basis that already carries a 1:1:60 non-uniform scale — re-setting Scale on a
            // rotated, sheared basis every frame accumulates skew that reads as the strands melting.
            _segBasis[i] = _seg[i] != null && GodotObject.IsInstanceValid(_seg[i]) ? _seg[i].GlobalTransform.Basis.Orthonormalized() : Basis.Identity;
            _segAng[i] = 0f;
        }
    }

    private void TickFreeSegments(float dt)
    {
        if (_seg == null) return;
        for (int i = 0; i < _seg.Length; i++)
        {
            if (!_segFree[i]) continue;
            var s = _seg[i]; if (s == null || !GodotObject.IsInstanceValid(s)) continue;
            _segVel[i] += Vector3.Down * (1.6f * dt);
            _segVel[i] -= _segVel[i] * Mathf.Min(1f, 4.2f * dt);   // drag — heavier, so a fibre drifts and fades instead of falling through the terrain
            _segPos[i] += _segVel[i] * dt;
            _segAng[i] += _segSpin[i] * dt;
            // Each strand THINS OUT to nothing on its own staggered window. Snapping off at full width is shattering,
            // and shattering is the wrong verb.
            _segShrink[i] = Mathf.Max(0f, _segShrink[i] - dt);
            float k = _segShrink[i] <= 0f ? 0f : Mathf.Min(1f, _segShrink[i] / 0.45f);
            var b = new Basis(Vector3.Right, Mathf.DegToRad(_segAng[i])) * _segBasis[i];
            float rad = SegRad(i / (float)_seg.Length);   // the same taper the woven strand carried
            s.GlobalTransform = new Transform3D(b.Scaled(new Vector3(Mathf.Max(0.001f, rad * k), Mathf.Max(0.001f, rad * k), Mathf.Max(0.001f, _segLen[i] * k))), _segPos[i]);
            if (k <= 0f) s.Visible = false;
        }
    }

    private void TickRefund(float dt)
    {
        if (_rm == null) return;
        Vector3 target = ThreadEnd();
        for (int i = 0; i < _rmCount; i++)
        {
            var m = _rm[i]; if (m == null || !GodotObject.IsInstanceValid(m)) continue;
            if (_cerT < _rmDelay[i]) continue;
            if (!m.Visible) { m.Visible = true; _rmFrom[i] = _sigilPos + new Vector3(_rng.RandfRange(-0.12f, 0.12f), _rng.RandfRange(-0.12f, 0.12f), _rng.RandfRange(-0.12f, 0.12f)); }
            _rmT[i] = Mathf.Min(1f, _rmT[i] + dt / MoteFly);
            float k = _rmT[i];
            // Parameterised by k, not by a speed: the levels have to be home before the level-up window opens no
            // matter how far the warden has drifted, and a MoveToward chase cannot promise that.
            // 0.70, not 0.45: the bow has to be big enough to carry the mote OFF the boulder's silhouette within the
            // first few frames. At 0.45, with a world-space bow, half of them slid across the rock's face for the whole
            // flight and read as stickers on the stone rather than as anything travelling.
            m.GlobalPosition = _rmFrom[i].Lerp(target, k * k) + _rmBow[i] * Mathf.Sin(k * Mathf.Pi) * 0.70f;
            if (k >= 1f)
            {
                // Silent on purpose. Sfx.LevelReturn plays ONE capped run of notes 0.30s after the commit; eight
                // per-mote chimes inside 0.4s machine-guns the local pool into mush.
                Fx.Sparks(m.GlobalPosition, _dt, 0.05f, 5, 2.4f);
                m.QueueFree(); _rm[i] = null;
            }
        }
    }

    // The mark PARTS. Two permanent changes at once: the lit line goes dead, and its two pieces retract away from
    // each other down into the cut, leaving a wider dark gap than any live mark has. Every other groove still shows
    // one continuous line; this one shows a broken one. The player learns the vocabulary in a single use and can then
    // read the stone's state from six metres without opening anything.
    private void Untie(int slot)
    {
        if (_runeBar == null || slot < 0 || slot >= _runeBar.Length || _untied[slot]) return;
        _untied[slot] = true;
        _runeLit[slot] = false;
        var bars = _runeBar[slot];
        if (bars == null) return;
        for (int b = 0; b < bars.Length; b++)
        {
            var bar = bars[b]; if (bar == null || !GodotObject.IsInstanceValid(bar)) continue;
            bar.MaterialOverride = _deadMat;
            // Retract ALONG the line's own long axis, whichever that is: a combo stroke is tall (Y) and a modifier
            // notch is wide (X), so the piece pulls back the way the mark runs.
            bool tall = bar.Scale.Y > bar.Scale.X;
            // Z pull is 0.004, not 0.010: the cut plate is only CutT thick now, and a 10mm retreat put the bar clean
            // out the back of it — the mark went blank instead of showing a widened dark gap.
            var pull = tall ? new Vector3(0f, Mathf.Sign(bar.Position.Y == 0f ? 1f : bar.Position.Y) * 0.010f, -0.004f)
                            : new Vector3(Mathf.Sign(bar.Position.X == 0f ? 1f : bar.Position.X) * 0.010f, 0f, -0.004f);
            var tw = CreateTween();
            tw.SetParallel(true);
            tw.TweenProperty(bar, "scale", tall ? new Vector3(bar.Scale.X, bar.Scale.Y * 0.55f, bar.Scale.Z)
                                               : new Vector3(bar.Scale.X * 0.55f, bar.Scale.Y, bar.Scale.Z), 0.28f);
            tw.TweenProperty(bar, "position", bar.Position + pull, 0.28f).SetEase(Tween.EaseType.Out);
        }
    }

    // ================= END OF LIFE =================

    // Used + sink NOW. Kept separate from Unweave so expiry and teardown have a path that does not play a ceremony,
    // while a real unweave can flip Used at t=0 (prompt and pin drop instantly) and still defer the sink.
    public void Consume()
    {
        if (_cerT >= 0f) return;   // a running ceremony already owns the sink; re-entering here would delete it mid-play
        Used = true;
        Sink(0.55f);
    }

    private bool _sinking;
    private void Sink(float dur)
    {
        if (_sinking || _rise == null) return;
        _sinking = true;
        Used = true;
        DropHat(0.2f);
        ClearThread();
        var tw = CreateTween();
        tw.SetParallel(true);
        tw.TweenProperty(_rise, "position", new Vector3(0f, -1.6f, 0f), dur).SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.In);   // it goes back into the ground it came out of
        if (_light != null) tw.TweenProperty(_light, "light_energy", 0f, dur * 0.7f);
        if (_hum != null) tw.TweenProperty(_hum, "volume_db", -50f, dur * 0.8f);
        tw.Chain().TweenCallback(Callable.From(() => { if (GodotObject.IsInstanceValid(this)) QueueFree(); }));
    }
}

// ================= THE WEAVER =================

public enum SpiderState { Hidden, Peek, Descend, Wait, Reach, Pull, Settle, Return }

// WeaverSpider — the small painterly spirit that lives under the shrine's hat and does the actual unweaving.
// The RIG PATTERN (8 legs, femur + tibia, hip pivot with a knee child, the (i%2)^((i/4)&1) tetrapod grouping) is
// lifted from Creature.Spider, which is proven and cheap — including the detail that matters most: the hips are
// parented to the ROOT and not to the body node, which is why its crawl does not look like it is bouncing on springs.
// It is NOT a Creature: it has a state machine and a surface-relative root basis, and it must never inherit
// Creature's enemy LOD/anim contract. Driven by RespecShrine._Process, not its own — see Tick().
public partial class WeaverSpider : Node3D
{
    // Body unit S as a fraction of StoneH. EVERY dimension below is a multiple of S; a world-unit literal would
    // silently drift the day the stone is resized. 0.072 gave a 0.09u body and 0.13 a 0.17u one — at both, three
    // reviewers independently described her as "a ~15px mauve lump", "a pink blister" and "a purple slug". 0.21 puts
    // the body at 0.27u and the leg span at ~0.8u against a 1.24u-wide rock: unmistakably a creature ON a boulder,
    // still small enough to have been living under a hat. Do not read this as the only fix — she was ALSO under the
    // brim and the same value as the felt; see the perch heights and the limb colour below.
    // 0.30, not 0.21. At 0.21 against StoneH 1.30 the weaver's body was ~0.20u — roughly a 20cm creature on a 1.3m
    // boulder — and three independent reviewers measured her at about 15 screen pixels and could not identify her in a
    // single capture, including the one whose entire purpose was to show her. "Small" in the brief means small NEXT TO
    // A PERSON, not too small to read at the distance the player actually stands. At 0.30 the body is ~0.28u and the
    // leg span roughly half the boulder's width: still unmistakably a little creature the rock is hosting, but one with
    // an actual silhouette. The charm cannot land if nobody can see her.
    public const float SizeFrac = 0.30f;
    private float S = 0.27f;

    public SpiderState State { get; private set; } = SpiderState.Hidden;
    public string DebugSpiderState => State.ToString();
    public bool Busy => State != SpiderState.Hidden && State != SpiderState.Wait;

    private Node3D _body, _ceph, _motes, _threadNode;
    private readonly Node3D[] _hip = new Node3D[8];
    private readonly Node3D[] _knee = new Node3D[8];
    private readonly Node3D[] _palp = new Node3D[2];
    private readonly Vector3[] _hipBase = new Vector3[8];
    private readonly float[] _kneeBase = new float[8];
    private readonly MeshInstance3D[] _eyeMesh = new MeshInstance3D[4];

    // The shrine owns the hat and the ceremony clock; this class raises no events and holds no timer of its own for
    // either. Two drivers on one hat transform fight, and a second ceremony clock is a second thing to desync.
    private Vector3 _brimP, _brimN, _lipP, _lipN, _faceP, _faceN, _rFace, _fFace;
    private float _u, _uFrom, _uTo, _stT, _stDur, _gait, _stride, _strideTarget = 1f;
    private float _t, _tiltT, _pullDrop, _haulYaw, _pitchBeat, _push, _eyeScale;
    private Vector3 _reachOff, _reachTarget, _prevPos;
    private float _fidgetT; private int _fidgetLeg = -1; private float _fidgetK; private bool _fidgetOut;
    private float _lastGait;
    private float _bodyRest;

    public Vector3 SpinneretGlobal => _body != null && GodotObject.IsInstanceValid(_body) ? _body.ToGlobal(new Vector3(0f, 0f, -S * 0.62f)) : GlobalPosition;

    public void Build(float stoneHeight, Vector3 brimLocal, Vector3 brimNormal, Vector3 lipLocal, Vector3 lipNormal, Vector3 faceLocal, Vector3 faceNormal)
    {
        S = stoneHeight * SizeFrac;
        _bodyRest = S * 0.72f;
        _brimP = brimLocal; _brimN = brimNormal.Normalized(); _lipP = lipLocal; _lipN = lipNormal.Normalized(); _faceP = faceLocal; _faceN = faceNormal.Normalized();
        Visible = false;

        // ZERO transparent surfaces. Not one. The game is fill-rate bound at 4K and the "ethereal" read is bought
        // entirely with emission plus the motes — state it as a rule so nobody later "improves" a mote into an alpha
        // sprite. Every fade in this class is Visible or geometry Scale, NEVER a shader parameter: Vis.Painterly
        // returns a CACHED SHARED material and mutating one recolours every other user that hashed to the same key.
        // FELT — a spun-wool spirit, not a chitin bug. The Y-squashed fine detail is the whole trick: it reads as
        // fibre at first-person distance, which is what stops this looking like an insect.
        // WARM, not violet. At (0.34,0.30,0.44) the felt was the same hue AND the same value as the hat above her
        // (0.160,0.142,0.185 through the same painterly path), so wherever she stood near the brim she dissolved into
        // it — "she reads as a pink blister on the hat" was the note, and it is a VALUE-TIE problem, not a size one.
        // A warm dusty rose against cool grey-green granite and cold violet felt separates her from both.
        var felt = Vis.Painterly(new Color(0.50f, 0.33f, 0.31f), rough: 0.92f, roughVar: 0.18f, macroValue: 0.16f, macroHue: 0.05f, macroScale: 1.6f, detailScale: 9f, detailValue: 0.16f, detailAniso: new Vector3(1f, 0.35f, 1f));
        // LIMBS NEAR-BLACK. At (0.24,0.21,0.33) they were a mid violet on mid grey stone — no contrast, so the one
        // capture that found her showed a body and a single leg. The silhouette IS the legs; they have to be the
        // darkest thing on the shrine or the creature has no readable shape at all.
        var limb = Vis.Painterly(new Color(0.055f, 0.046f, 0.062f), rough: 0.95f, roughVar: 0.10f, macroValue: 0.10f, macroHue: 0.03f, macroScale: 1.2f, detailScale: 12f, detailValue: 0.12f);
        // EYES: a SATURATED sibling of the shrine violet at a MODEST energy. A pale colour here tonemaps to flat
        // white and you get two headlights, which is horror rather than charm.
        var eye = Vis.Painterly(new Color(0.16f, 0.10f, 0.26f), rough: 0.50f, roughVar: 0.05f, macroValue: 0.04f, macroHue: 0f, macroScale: 0.3f, emission: new Color(0.62f, 0.34f, 1f), emissionEnergy: 1.6f, emissionThreshold: 0f);
        // THREAD bands and motes at a LOWER energy than the eyes, so the eyes stay the brightest thing on the
        // creature — that is what makes it read as looking at you.
        var thread = Vis.Painterly(new Color(0.30f, 0.26f, 0.40f), rough: 0.85f, roughVar: 0.08f, macroValue: 0.08f, macroHue: 0.02f, macroScale: 0.5f, emission: new Color(0.70f, 0.52f, 1f), emissionEnergy: 1.1f, emissionThreshold: 0f);

        _body = new Node3D { Position = new Vector3(0f, _bodyRest, 0f) };
        AddChild(_body);

        var abd = new MeshInstance3D { Mesh = Vis.Sphere(S * 0.42f, S * 0.84f, 24, 14), MaterialOverride = felt, Position = new Vector3(0f, 0f, -S * 0.40f), Scale = new Vector3(0.92f, 0.80f, 1.18f) };
        _body.AddChild(abd);
        for (int b = 0; b < 2; b++)   // "wound with thread", INSIDE the existing silhouette — a carried drop-spindle would be a second blob on a 13cm subject
            _body.AddChild(new MeshInstance3D { Mesh = Vis.Torus(S * 0.02f, S * 0.31f, 10, 5), MaterialOverride = thread, Position = new Vector3(0f, 0f, b == 0 ? -S * 0.28f : -S * 0.52f), RotationDegrees = new Vector3(90f, 0f, 0f), Scale = new Vector3(1f, 1f, 0.86f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });

        _ceph = new Node3D { Position = new Vector3(0f, 0f, S * 0.26f) };
        _body.AddChild(_ceph);
        _ceph.AddChild(new MeshInstance3D { Mesh = Vis.Sphere(S * 0.30f, S * 0.60f, 24, 14), MaterialOverride = felt, Scale = new Vector3(1.06f, 0.70f, 1.15f) });
        // FOUR eyes, not eight: eight tiny eyes is a spider photograph, four in a shallow arc is a face.
        Vector3[] ep = { new Vector3(-S * 0.095f, S * 0.10f, S * 0.26f), new Vector3(S * 0.095f, S * 0.10f, S * 0.26f), new Vector3(-S * 0.19f, S * 0.07f, S * 0.19f), new Vector3(S * 0.19f, S * 0.07f, S * 0.19f) };
        for (int i = 0; i < 4; i++)
        {
            float r = i < 2 ? S * 0.075f : S * 0.045f;
            _eyeMesh[i] = new MeshInstance3D { Mesh = Vis.Sphere(r, r * 2f, 14, 8), MaterialOverride = eye, Position = ep[i], Scale = Vector3.One * 0.001f, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            _ceph.AddChild(_eyeMesh[i]);
        }
        for (int i = 0; i < 2; i++)   // PEDIPALPS — the grabbing limbs. They must not be walking legs or the grab has nothing to read as.
        {
            _palp[i] = new Node3D { Position = new Vector3((i == 0 ? -1f : 1f) * S * 0.13f, -S * 0.06f, S * 0.28f), RotationDegrees = new Vector3(-52f, (i == 0 ? -22f : 22f), 0f) };
            _ceph.AddChild(_palp[i]);
            _palp[i].AddChild(new MeshInstance3D { Mesh = Vis.Cylinder(S * 0.030f, S * 0.038f, S * 0.34f, 6), MaterialOverride = limb, Position = new Vector3(0f, -S * 0.17f, 0f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }

        _motes = new Node3D();
        _body.AddChild(_motes);
        for (int i = 0; i < 3; i++)
            _motes.AddChild(new MeshInstance3D { Mesh = Vis.Sphere(S * 0.035f, S * 0.07f, 6, 4), MaterialOverride = thread, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });

        for (int i = 0; i < 8; i++)
        {
            int side = i < 4 ? 1 : -1, idx = i % 4;
            // ATTACHMENT on the CEPHALOTHORAX, and the HIPS HANG OFF THE ROOT, not off _body: parent them to the body
            // and the feet inherit the gait bob and the whole spider reads as bouncing on springs.
            float hipPitch = -34f;
            float hipYaw = side * (58f - idx * 26f);   // front legs sweep forward, rear legs trail
            float hipRoll = side * -10f;
            _hip[i] = new Node3D { Position = new Vector3(side * S * 0.30f, _bodyRest - S * 0.06f, S * (0.44f - idx * 0.20f)), RotationDegrees = new Vector3(hipPitch, hipYaw, hipRoll) };
            AddChild(_hip[i]);
            _hipBase[i] = new Vector3(hipPitch, hipYaw, hipRoll);
            _hip[i].AddChild(new MeshInstance3D { Mesh = Vis.Cylinder(S * 0.048f, S * 0.058f, S * 0.62f, 12), MaterialOverride = limb, Position = new Vector3(0f, -S * 0.31f, 0f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            _knee[i] = new Node3D { Position = new Vector3(0f, -S * 0.62f, 0f), RotationDegrees = new Vector3(112f, 0f, 0f) };
            _hip[i].AddChild(_knee[i]);
            _kneeBase[i] = 112f;
            _knee[i].AddChild(new MeshInstance3D { Mesh = Vis.Cylinder(S * 0.026f, S * 0.044f, S * 0.86f, 12), MaterialOverride = limb, Position = new Vector3(0f, -S * 0.43f, 0f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }

        // the drag-line, in LOCAL space: a world-space line streaks across the grove the frame FaceToward runs
        _threadNode = new Node3D();
        AddChild(_threadNode);
        _threadNode.AddChild(new MeshInstance3D { Mesh = Vis.Cylinder(S * 0.014f, S * 0.014f, 1f, 5), MaterialOverride = thread, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        _threadNode.Visible = false;

        CacheFaceBasis();
        Position = _brimP;
        _prevPos = Position;
        _fidgetT = (float)GD.RandRange(2.4, 4.6);
    }

    private void CacheFaceBasis()
    {
        // Hand-built, never LookAt: LookAtFromPosition is GLOBAL space in this codebase and silently teleported
        // Haunt's ambient lightning to the world origin for months.
        Vector3 t = Bez(1f) - Bez(0.98f);
        Vector3 n = _faceN;
        _fFace = (t - n * t.Dot(n));
        if (_fFace.LengthSquared() < 1e-6f) _fFace = Vector3.Down;
        _fFace = _fFace.Normalized();
        _rFace = _fFace.Cross(n).Normalized();
    }

    // Quadratic Bezier over three PERCHES, with the lip as the control point. The lip being both the control point
    // AND a true surface point is deliberate: a rock edge is convex, so the curve bulges OUTWARD and the path can
    // never cut into the stone.
    private Vector3 Bez(float u) { float k = 1f - u; return _brimP * (k * k) + _lipP * (2f * u * k) + _faceP * (u * u); }
    // The normal uses the SAME weights as the position, so orientation and placement turn over the edge together.
    private Vector3 Nrm(float u) { float k = 1f - u; return (_brimN * (k * k) + _lipN * (2f * u * k) + _faceN * (u * u)).Normalized(); }

    // 0.28, not 0.55. Tucking her back by more than half her own body length put her entirely inside the brim's
    // shadow footprint: reviewers found "a ~15px mauve lump, 95% occluded", which is not a peek, it is a hide. She
    // still starts BEHIND the brim line — the occlusion stays honest, done by position rather than by hiding parts —
    // but far enough forward that the head, the front pair of legs and the palps actually clear it.
    private Vector3 PeekStart() => _brimP - Vector3.Back * (S * 0.28f);   // Vector3.Back is +Z, and +Z is the stone's FRONT (see FaceToward)

    // ---- public beats -------------------------------------------------------------------------------------------
    public void Emerge()
    {
        if (State != SpiderState.Hidden) return;
        Visible = true;
        _u = 0f; _eyeScale = 0f; _stride = 0f; _strideTarget = 0.35f;
        // Parked BEHIND the brim and eased forward (front is the stone's +Z), so only the head, the front legs and
        // the palps clear the brim line — the occlusion is done by POSITION, not by hiding parts, which is what keeps
        // it honest when the player looks at the shrine from below.
        Position = PeekStart();
        Go(SpiderState.Peek, 0.55f);
    }

    public void Reach(int slot, Vector3 faceOffset, Color dtCol)
    {
        // RE-ENTRANT on purpose: the player can re-arm a different slot before confirming, and a fire-once
        // transition would leave the weaver pointing at the wrong rune — actively misinforming them about which
        // ability is on the block.
        _reachTarget = faceOffset;
        if (State == SpiderState.Hidden || State == SpiderState.Return) { Emerge(); return; }
        if (State == SpiderState.Peek || State == SpiderState.Descend) return;   // it will settle into Wait and pick the target up there
        Go(SpiderState.Reach, 0.40f);
    }

    public void Unweave(Color dtCol)
    {
        if (State == SpiderState.Hidden) { Emerge(); return; }
        Go(SpiderState.Pull, 1.06f);   // synced to TickCeremony: hold to 0.30, haul to 0.96, snap on the frame the mark parts
    }

    // Legal from EVERY state, and it re-parameterises the path from wherever u currently is — the 60s clock can
    // expire under the weaver mid-Wait and the node has to die cleanly.
    public void GoHome()
    {
        if (State == SpiderState.Hidden || State == SpiderState.Return) return;
        _uFrom = _u; _uTo = 0f;
        _reachTarget = Vector3.Zero;
        Go(SpiderState.Return, 0.90f);
    }

    // Jump straight to a beat so a showcase capture does not have to wait out the whole 2.75s tail. _stT lands at the
    // MIDPOINT of the beat, which is the frame worth photographing — the edge roll-over in particular, where a wrong
    // basis column or a wrong knee sign is invisible in code and obvious in the picture.
    public void DebugForce(SpiderState s)
    {
        Visible = s != SpiderState.Hidden;
        _eyeScale = s == SpiderState.Hidden ? 0f : 1f;
        _uFrom = 0f; _uTo = s == SpiderState.Return ? 0f : 1f;
        _u = s == SpiderState.Hidden || s == SpiderState.Peek ? 0f : (s == SpiderState.Descend ? 0.5f : 1f);
        _stride = s == SpiderState.Descend || s == SpiderState.Return ? 1f : 0.25f;
        Go(s, s == SpiderState.Wait || s == SpiderState.Hidden ? 9999f : 0.6f);
        if (s == SpiderState.Descend) { _uFrom = 0f; _uTo = 1f; }
        if (s == SpiderState.Return) { _uFrom = 1f; _uTo = 0f; }
        if (s != SpiderState.Wait && s != SpiderState.Hidden) _stT = _stDur * 0.5f;
    }

    private void Go(SpiderState s, float dur)
    {
        if (s == SpiderState.Descend) { _uFrom = 0f; _uTo = 1f; }
        State = s; _stT = 0f; _stDur = dur;
        _strideTarget = (s == SpiderState.Descend || s == SpiderState.Return) ? 1f : (s == SpiderState.Reach ? 0.7f : 0.25f);
        if (s == SpiderState.Hidden) Visible = false;
        if (_threadNode != null) _threadNode.Visible = s == SpiderState.Descend || s == SpiderState.Return;
    }

    // ---- the tick -----------------------------------------------------------------------------------------------
    // Must be called ABOVE RespecShrine's clock-hold early-out: that early-out fires precisely while the menu is
    // open, which is the only moment anyone will ever see this.
    public void Tick(float dt, Vector3 playerLocal)
    {
        _t += dt;
        // Cheap and safe when Hidden — that is the common case (the stone usually sits for 60s and is never used),
        // and 16 Sin() a frame to animate an invisible object for a minute is not free.
        if (State == SpiderState.Hidden) return;

        _stT += dt;
        _stride = Mathf.MoveToward(_stride, _strideTarget, dt * 5f);   // legs must not snap to full amplitude on frame 1 of Descend
        float k = _stDur > 0f ? Mathf.Clamp(_stT / _stDur, 0f, 1f) : 1f;
        float sm = k * k * (3f - 2f * k);

        switch (State)
        {
            case SpiderState.Peek:
                _eyeScale = Mathf.Min(1f, _stT / 0.20f);   // the eyes fade in by geometry SCALE, never by an emission ramp: the material is a shared Vis cache entry
                Position = PeekStart().Lerp(_brimP, sm);
                Basis = BasisFrom(_brimN, Vector3.Back);
                if (k >= 1f) Go(SpiderState.Descend, 0.75f);
                break;
            case SpiderState.Descend:
                _u = Mathf.Lerp(_uFrom, _uTo, sm);   // eased at BOTH ends so it steps carefully off the lip
                PlaceOnPath();
                if (k >= 1f) { _u = 1f; Go(SpiderState.Wait, 9999f); }
                break;
            case SpiderState.Wait:
                _push = Mathf.Sin(_t * 0.83f) * S * 0.03f;
                // _reachTarget, not zero: a player who arms a slot DURING the descend gets no Reach transition (the
                // beat is already running), and Wait is where that target has to be honoured or the weaver silently
                // ignores the arm and points at nothing.
                PlaceOnFace(dt, _reachTarget);
                break;
            case SpiderState.Reach:
                _push = 0f;
                PlaceOnFace(dt, _reachTarget);
                // both palps extend: the weaver physically pointing at the armed rune is free confirmation of "THIS one"
                for (int i = 0; i < 2; i++) _palp[i].RotationDegrees = new Vector3(Mathf.Lerp(-52f, -38f, sm), (i == 0 ? -1f : 1f) * Mathf.Lerp(22f, 14f, sm), 0f);
                if (k >= 1f) Go(SpiderState.Wait, 9999f);
                break;
            case SpiderState.Pull:
                TickPull(dt);
                break;
            case SpiderState.Settle:
                _pullDrop = Mathf.Lerp(_pullDrop, 0f, Mathf.Min(1f, dt * 6f));
                _haulYaw = Mathf.Lerp(_haulYaw, 0f, Mathf.Min(1f, dt * 6f));
                _push = Mathf.Lerp(_push, 0f, Mathf.Min(1f, dt * 5f));
                // THE DAB: the front-right leg extends once and touches the now-empty groove. A check, not a wave —
                // and it doubles as UX, because it points at the slot that is now free.
                if (_stT > 0.10f && _stT < 0.50f)
                {
                    float d = _stT < 0.28f ? (_stT - 0.10f) / 0.18f : 1f - (_stT - 0.28f) / 0.22f;
                    _knee[0].RotationDegrees = new Vector3(_kneeBase[0] - 34f * d, 0f, 0f);
                    _hip[0].RotationDegrees = _hipBase[0] + new Vector3(-16f * d, 0f, 0f);
                }
                PlaceOnFace(dt, _reachTarget);
                if (k >= 1f) Go(SpiderState.Wait, 9999f);
                break;
            case SpiderState.Return:
                _u = Mathf.Lerp(_uFrom, _uTo, sm);
                PlaceOnPath();
                // the retreat glance: a short hold partway up the lip, head tilted back down toward the player
                _pitchBeat = (_u < 0.22f && _u > 0.08f) ? -8f : 0f;
                if (k >= 1f) Go(SpiderState.Hidden, 9999f);
                break;
        }

        TickGait(dt);
        TickSecondary(dt, playerLocal);
        TickDragLine();
    }

    private void TickPull(float dt)
    {
        // Three sub-beats in ONE state, so the machine stays small. 0.00-0.14 HOLD: the palps close and it LOOKS AT
        // THE KNOT. Total silence in this window — the silence is the beat.
        if (_stT < 0.30f)
        {
            float d = _stT / 0.30f;
            _pullDrop = -S * 0.10f * d;
            _pitchBeat = 4f * d;
            for (int i = 0; i < 2; i++) _palp[i].RotationDegrees = new Vector3(-38f, (i == 0 ? -6f : 6f), 0f);
        }
        else if (_stT < 0.96f)
        {
            // 0.30-0.96 HAUL. Gait phase runs NEGATIVE here: legs stepping forward while the body retreats is wrong
            // in a way nobody can name and everybody sees.
            float d = (_stT - 0.30f) / 0.66f;
            float e = 1f - (1f - d) * (1f - d);
            _push = -S * 0.90f * e;
            _haulYaw = 12f * e;
            _gait -= dt * 3.2f;
            // the BRACE: front two leg pairs splay and drop their knees. Two lines, and it is the difference between
            // hauling and floating backwards.
            for (int i = 0; i < 8; i++)
            {
                int idx = i % 4; if (idx > 1) continue;
                _hip[i].RotationDegrees = _hipBase[i] + new Vector3(0f, (i < 4 ? 9f : -9f) * e, 0f);
                _knee[i].RotationDegrees = new Vector3(_kneeBase[i] + 8f * e, 0f, 0f);
            }
        }
        else
        {
            // 0.96 SNAP — synced to the frame the mark unties and the thread parts at the rune end.
            float d = (_stT - 0.96f) / 0.10f;
            _push = Mathf.Lerp(-S * 0.90f, -S * 0.75f + S * 0.15f, Mathf.Min(1f, d));
            _pullDrop = Mathf.Lerp(-S * 0.10f, 0f, Mathf.Min(1f, d));
        }
        PlaceOnFace(dt, _reachTarget);
        if (_stT >= _stDur) Go(SpiderState.Settle, 0.55f);
    }

    // Root placement along the perch path. At u=0 the basis is upright on the crown, at the lip it rolls ~45 deg,
    // at u=1 it is fully sideways with the abdomen hanging out over the ground — a spider walking down a wall
    // belly-to-the-wall is the single most alive thing on the whole shrine.
    private void PlaceOnPath()
    {
        Vector3 n = Nrm(_u);
        Vector3 t = Bez(Mathf.Min(_u + 0.02f, 1f)) - Bez(Mathf.Max(_u - 0.02f, 0f));
        if (t.LengthSquared() < 1e-6f) t = -Vector3.Forward;
        Position = Bez(_u) + n * (S * 0.30f);   // a facet centre sags ~0.045 inside the ideal shell — at S*0.06 the weaver was inside the rock
        Basis = BasisFrom(n, t);
    }

    private void PlaceOnFace(float dt, Vector3 offTarget)
    {
        _reachOff = _reachOff.Lerp(offTarget, Mathf.Min(1f, dt * 6f));
        // NO up-push any more. _fFace is the direction she travelled coming DOWN, so the old `- S*0.35` shoved her a
        // third of a body length back UP the face — straight into the hat brim's overhang, which is where every
        // reviewer failed to find her. The face perch height itself is now the thing that keeps her clear of both the
        // felt above and the carved band below (see FaceY), so this term is just the pull displacement.
        Position = _faceP + _faceN * (S * 0.30f) + _reachOff + _fFace * _push;
        Basis = BasisFrom(_faceN, _fFace);
    }

    // Godot's Basis(x, y, z) third column is BACK, not forward. Pass +f here and the weaver crawls down the rock
    // backwards — which looks like a bug but not obviously like THIS bug.
    private Basis BasisFrom(Vector3 n, Vector3 travel)
    {
        n = n.Normalized();
        Vector3 f = travel - n * travel.Dot(n);
        if (f.LengthSquared() < 1e-6f) f = Vector3.Forward - n * Vector3.Forward.Dot(n);
        if (f.LengthSquared() < 1e-6f) f = Vector3.Right;
        f = f.Normalized();
        return new Basis(f.Cross(n), n, -f);
    }

    private void TickGait(float dt)
    {
        // Phase driven by DISTANCE, not time: a creature that leg-cycles while standing still is the number one tell
        // of a fake walk. The clamp stops a re-FaceToward or a respawn teleport from spinning the legs into a blur.
        float moved = Mathf.Min((Position - _prevPos).Length(), S * 0.5f);
        _prevPos = Position;
        if (State != SpiderState.Pull) _gait += (moved / (S * 0.55f)) * Mathf.Pi * (State == SpiderState.Return ? 1.25f : 1f);

        for (int i = 0; i < 8; i++)
        {
            if (State == SpiderState.Pull && (i % 4) < 2) continue;   // the braced front pairs are driven by TickPull
            if (State == SpiderState.Settle && i == 0 && _stT > 0.10f && _stT < 0.50f) continue;
            int group = (i % 2) ^ ((i / 4) & 1);          // the proven Creature.Spider alternating-tetrapod grouping
            float ph = _gait + group * Mathf.Pi + (i % 4) * 0.22f;   // METACHRONAL LAG front->back: this is what turns a mechanical two-beat into a crawl, and its absence is exactly what reads as "wobble"
            float sw = Mathf.Sin(ph);
            float lift = Mathf.Max(0f, sw);              // 50% duty: swing on the positive half, planted on the other
            float fid = (i == _fidgetLeg) ? _fidgetK * 14f : 0f;
            _hip[i].RotationDegrees = new Vector3(_hipBase[i].X - lift * 9f * _stride, _hipBase[i].Y + sw * 13f * _stride, _hipBase[i].Z);
            // SIGN WARNING: the knee fold INCREASES on the swing half. Subtracting extends the leg and stabs the foot
            // down through the rock on every single step. Both signs produce motion; only one produces walking.
            _knee[i].RotationDegrees = new Vector3(_kneeBase[i] + lift * 26f * _stride + fid, 0f, 0f);
        }

        // one skitter per stride wrap while it is actually travelling (Sfx rate-limits internally)
        if (State == SpiderState.Descend || State == SpiderState.Return)
        {
            if (Mathf.Floor(_gait / Mathf.Pi) != Mathf.Floor(_lastGait / Mathf.Pi))
                Game.I?.Sfx?.SpiderSkitter(GlobalPosition);
        }
        _lastGait = _gait;
    }

    private void TickSecondary(float dt, Vector3 playerLocal)
    {
        float bob = Mathf.Abs(Mathf.Sin(_gait)) * S * 0.055f * _stride;   // |sin| is already double-rate: two bumps per cycle from one sin
        float yaw = Mathf.Sin(_gait) * 3.2f * _stride;                    // the body waggles AGAINST the stepping set
        float roll = Mathf.Cos(_gait) * 2.0f * _stride;                   // quarter-phase off the yaw => a real gait figure-8
        _body.Position = new Vector3(0f, _bodyRest + bob + _pullDrop, 0f);
        _body.RotationDegrees = new Vector3(0f, yaw + _haulYaw, roll);
        _body.Scale = Vector3.One * (1f + Mathf.Sin(_t * 1.9f) * 0.018f);   // 1.8% breathe — deliberately under the threshold where it reads as squash-and-stretch

        // Head tilt toward the player, and ONLY the head. That asymmetry is what makes it read as ATTENTION rather
        // than as turning. The eyes do not track: any eye with independent physics is a gag by construction, and the
        // old googly rock died of exactly that.
        // the consider-pitch belongs to Pull and the retreat glance to Return; anywhere else it has to bleed off or
        // the weaver spends the rest of the interaction staring at its own feet
        if (State != SpiderState.Pull && State != SpiderState.Return) _pitchBeat = Mathf.Lerp(_pitchBeat, 0f, Mathf.Min(1f, dt * 4f));

        float want = 0f;
        if (playerLocal.X < float.MaxValue && (State == SpiderState.Wait || State == SpiderState.Settle))
            want = Mathf.Clamp((playerLocal - Position).Dot(_rFace) * 2.0f, -1f, 1f);
        _tiltT = Mathf.Lerp(_tiltT, want, Mathf.Min(1f, dt * 3f));
        _ceph.RotationDegrees = new Vector3(_pitchBeat, 0f, _tiltT * 11f);

        // Scale, never an energy ramp — Vis.Painterly hands back a CACHED SHARED material and tweening its emission
        // would recolour every other surface in the game that hashed to the same key. 0.001 rather than 0 because a
        // dead-zero basis is a degenerate transform.
        for (int i = 0; i < 4; i++) if (_eyeMesh[i] != null) _eyeMesh[i].Scale = Vector3.One * Mathf.Max(0.001f, _eyeScale);
        if (_motes != null)
            for (int i = 0; i < 3; i++)
            {
                float a = _t * 0.9f + i * Mathf.Tau / 3f;
                _motes.GetChild<Node3D>(i).Position = new Vector3(Mathf.Cos(a) * S * 0.55f, S * (0.42f + 0.08f * Mathf.Sin(_t * 1.6f + i)), -S * 0.35f + Mathf.Sin(a) * S * 0.35f);
            }

        // Palps ease back to rest whenever they are not being asked to point or grab, so a cancelled arm does not
        // leave the weaver frozen mid-gesture at the next rune.
        if (State == SpiderState.Wait || State == SpiderState.Descend || State == SpiderState.Return)
            for (int i = 0; i < 2; i++)
                _palp[i].RotationDegrees = _palp[i].RotationDegrees.Lerp(new Vector3(-52f, (i == 0 ? -22f : 22f), 0f), Mathf.Min(1f, dt * 4f));

        // THE FIDGET. A real spider resettles one foot at a time and nothing else on screen does that — it is also
        // what stops the player noticing the gait is a sine wave. One leg, 0.25s out and 0.35s back.
        if (State == SpiderState.Wait)
        {
            if (_fidgetLeg < 0)
            {
                _fidgetT -= dt;
                if (_fidgetT <= 0f) { _fidgetLeg = (int)(GD.Randi() % 8); _fidgetK = 0f; _fidgetOut = true; }
            }
            else if (_fidgetOut) { _fidgetK += dt / 0.25f; if (_fidgetK >= 1f) { _fidgetK = 1f; _fidgetOut = false; } }
            else { _fidgetK -= dt / 0.35f; if (_fidgetK <= 0f) { _fidgetK = 0f; _fidgetLeg = -1; _fidgetT = (float)GD.RandRange(2.4, 4.6); } }
        }
        else { _fidgetLeg = -1; _fidgetK = 0f; }
    }

    private void TickDragLine()
    {
        if (_threadNode == null || !_threadNode.Visible) return;
        var mi = _threadNode.GetChild<MeshInstance3D>(0);
        // Built in LOCAL space and CLAMPED: a world-space line streaks across the grove the frame FaceToward runs,
        // and an unclamped one becomes a rope back to the hat instead of the short recent tail a spider trails.
        Vector3 a = ToLocal(SpinneretGlobal);
        Vector3 b = ToLocal(GetParent<Node3D>()?.ToGlobal(_brimP) ?? GlobalPosition);
        Vector3 d = b - a; float len = d.Length();
        if (len < 1e-4f) { mi.Visible = false; return; }
        mi.Visible = true;
        len = Mathf.Min(len, S * 6f);
        Vector3 dir = d.Normalized();
        Vector3 x = dir.Cross(Vector3.Up);
        if (x.LengthSquared() < 1e-5f) x = dir.Cross(Vector3.Right);
        x = x.Normalized();
        mi.Basis = new Basis(x, dir, x.Cross(dir).Normalized());
        mi.Position = a + dir * (len * 0.5f);
        mi.Scale = new Vector3(1f, len, 1f);
    }
}
