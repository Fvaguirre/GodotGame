using Godot;
using System.Collections.Generic;

// VFX COMPOSER (dev command `vfx_selector`). An in-engine builder for what every effect in the game looks like.
//
// It walks a list of SLOTS — one per ability / spell / impact / shield / world effect. For each slot you BUILD a
// stack: keep the current shipped effect as the base if you want, then add layers picked from the ENTIRE imported
// texture library, each with its own kind, size, delay, opacity and flipbook grid. The stack replays on a loop as
// you edit, so every change is immediately visible in the world.
//
// Earlier versions offered a single texture, then a set of pre-authored stacks. Both were too rigid — the useful
// unit is a stack you assemble yourself, on top of what is already there. Presets survive only as SEEDS you can
// load into the stack and then edit.
//
// Still a chooser, not a switch: compositions are written to res://data/vfx_choices.json and the real call sites
// get wired up afterwards, deliberately.
public partial class VfxLab : Node3D
{
    // ---- a composition being built for one slot ----
    public class Comp
    {
        public bool Keep = true;                       // play the game's existing effect as the base layer
        public readonly List<VfxRecipe> Layers = new();
    }

    public class Slot
    {
        public string Group = "Core";
        public string Id, Label, Src;
        public DamageType Elem = DamageType.Lunar;
        public System.Action<Vector3, Color> Current;
        public readonly List<VfxPreset> Seeds = new();   // starting points, not the only options
    }

    private const string SavePath = "res://data/vfx_choices.json";
    private const float Replay = 2.6f;

    public bool Active { get; private set; }
    private readonly List<Slot> _slots = new();
    private readonly Dictionary<string, Comp> _comps = new();
    private int _slot = 0, _sel = 0;                    // _sel = index into the current stack (-1 = the base)
    private float _t = 0f;
    private bool _paused = false;
    private bool _firstPlay = true;   // true for a fresh start (slot change / manual replay), false for a loop repeat
    // (NEW) A/B COMPARE. A view state only — it never touches Comp.Keep and never writes to disk, so flipping back and
    // forth to judge a stack can't damage an authored composition. `C` still edits Keep permanently; this does not.
    public enum Ab { Authored, CurrentOnly, AuthoredOnly }
    private Ab _ab = Ab.Authored;
    public Ab AbMode => _ab;
    public static string AbName(Ab a) => a switch
    { Ab.CurrentOnly => "A — the game's CURRENT effect", Ab.AuthoredOnly => "B — the AUTHORED layers only", _ => "A+B — as authored" };
    private Node3D _stage;
    private CanvasLayer _layer;
    private LabUi _ui;
    private bool _wasNoSpawn;
    private GameState _wasState = GameState.Playing;
    private string _status = ""; private float _statusT = 0f;

    // browser state
    private bool _browse = false;
    private int _bPack = 0, _bIdx = 0, _bPage = 0;
    private VfxRecipe.Kind _addKind = VfxRecipe.Kind.Flash;
    // gallery: the whole category standing on a flat stage, playing on loop
    private bool _gallery = false;
    private int _gCat = 0;
    private float _gT = 0f;
    private Node3D _gRoot, _gFloor;
    private readonly List<(Vector3 pos, string label)> _gLabels = new();
    private const float GalleryPeriod = 3.6f, GallerySpacing = 9f;
    private const int GalleryPage = 4;   // only ever a handful at once — a full category is unreadable and effects overlap
    private int _gPage = 0;
    private int _tab = 0;             // 0 = authored pack SCENES (the good ones), 1 = loose textures, 2 = the game's own effects
    private int _fxIdx = 0, _scIdx = 0, _scPack = 0;
    private const int BCols = 8, BRows = 4, BPer = BCols * BRows;

    public Slot Cur => _slots.Count > 0 ? _slots[Mathf.Clamp(_slot, 0, _slots.Count - 1)] : null;
    // Two stacks per slot. A spell's scorch mark belongs at the HIT POINT, not at the caster, so the impact stack is
    // stored under its own key and edited in its own mode. Any slot that can damage therefore has somewhere for a
    // decal to live, which is the whole point of the impact pass.
    private bool _hitMode = false;
    public bool HitMode => _hitMode;
    public string CompKey => Cur == null ? "" : (_hitMode ? Cur.Id + "@hit" : Cur.Id);
    public Comp CurComp
    {
        get
        {
            var s = Cur; if (s == null) return null;
            string k = CompKey;
            if (!_comps.TryGetValue(k, out var c)) { c = new Comp { Keep = !_hitMode }; _comps[k] = c; }
            return c;
        }
    }
    public int SlotIndex => _slot; public int SlotTotal => _slots.Count;
    public string CurGroup => Cur != null ? Cur.Group : "";
    public List<string> Groups
    {
        get
        {
            if (_groups != null) return _groups;
            _groups = new List<string>();
            foreach (var sl in _slots) if (!_groups.Contains(sl.Group)) _groups.Add(sl.Group);
            return _groups;
        }
    }
    private List<string> _groups;
    public List<Slot> GroupSlots(string g)
    {
        var o = new List<Slot>();
        foreach (var sl in _slots) if (sl.Group == g) o.Add(sl);
        return o;
    }
    public bool Jumping => _jump;
    public int JumpIdx => _jumpIdx;
    private bool _jump = false; private int _jumpIdx = 0;
    public int Sel => _sel; public bool Browsing => _browse; public bool Paused => _paused;
    public float ReplayFrac => Mathf.Clamp(_t / Replay, 0f, 1f);
    public int LayerCountFor(string id) => _comps.TryGetValue(id, out var lc) ? lc.Layers.Count : 0;
    public string StatusLine => _statusT > 0f ? _status : "";
    public VfxRecipe.Kind AddKind => _addKind;
    public int BrowsePack => _bPack; public int BrowseIdx => _bIdx; public int BrowsePage => _bPage;
    public bool Gallery => _gallery;
    public int GalCat => _gCat;
    public int GalPage => _gPage;
    public int GalPages { get { var c = VfxGallery.Cats; if (c.Count == 0) return 1; int n = c[Mathf.Clamp(_gCat, 0, c.Count - 1)].Items.Count; return Mathf.Max(1, (n + GalleryPage - 1) / GalleryPage); } }
    public List<(Vector3 pos, string label)> GalLabels => _gLabels;
    public int Tab => _tab; public int FxIdx => _fxIdx; public int ScIdx => _scIdx; public int ScPack => _scPack;

    public override void _Ready() { SetProcessInput(false); SetProcess(false); Build(); Load(); }

    // ================= lifecycle =================
    public void Enter()
    {
        if (Active) return;
        Active = true;
        _stage = new Node3D(); AddChild(_stage);
        _layer = new CanvasLayer { Layer = 90 }; AddChild(_layer);
        _ui = new LabUi { Lab = this, MouseFilter = Control.MouseFilterEnum.Ignore }; _layer.AddChild(_ui);
        _ui.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _wasNoSpawn = Game.I != null && Game.I.NoSpawn;
        if (Game.I != null)
        {
            _wasState = Game.I.State;
            Game.I.NoSpawn = true; Game.I.ClearEnemies();
            Game.I.State = GameState.VfxLab;   // suppresses movement/attack (CanControlLocal) and the gameplay HUD
            Input.MouseMode = Input.MouseModeEnum.Captured;
        }
        _slot = 0; _sel = -1; _t = 0f; _paused = false; _browse = false;
        SetProcessInput(true); SetProcess(true);
        PlayNow();
    }

    public void Exit()
    {
        if (!Active) return;
        if (_gallery) ExitGallery();
        Active = false;
        SetProcessInput(false); SetProcess(false);
        if (Game.I != null)
        {
            Game.I.NoSpawn = _wasNoSpawn;
            Game.I.State = _wasState == GameState.VfxLab ? GameState.Playing : _wasState;
            Input.MouseMode = Input.MouseModeEnum.Captured;
            if (Game.I.Player != null)
            {
                var pp = Game.I.Player.GlobalPosition;
                pp.Y = Game.I.SurfaceHeight(pp, 1e9f) + 1.5f;
                Game.I.Player.GlobalPosition = pp;      // free-fly leaves the witch airborne; put her back down
                Game.I.Player.EditorLookPitch(0f);
            }
        }
        if (_stage != null && GodotObject.IsInstanceValid(_stage)) { _stage.QueueFree(); _stage = null; }
        if (_layer != null && GodotObject.IsInstanceValid(_layer)) { _layer.QueueFree(); _layer = null; }
        _ui = null;
    }

    private Vector3 StagePos()
    {
        var g = Game.I;
        if (g == null || g.Player == null) return Vector3.Zero;
        var p = g.Player.GlobalPosition;
        float yaw = g.Player.Rotation.Y;
        var fwd = new Vector3(Mathf.Sin(yaw), 0f, Mathf.Cos(yaw)) * -9f;
        var at = new Vector3(p.X + fwd.X, 0f, p.Z + fwd.Z);
        at.Y = g.SurfaceHeight(at, p.Y) + 0.02f;
        return at;
    }

    // play the WHOLE composition: the shipped effect (if kept) plus every added layer at its own delay
    private void PlayNow()
    {
        var s = Cur; var c = CurComp;
        if (s == null || c == null || _stage == null) return;
        var at = StagePos();
        var col = DamageTypes.Col(s.Elem);
        // A/B compare overrides Keep for this playback only — nothing is saved either way
        bool showBase = _ab == Ab.CurrentOnly || (_ab == Ab.Authored && c.Keep);
        bool showLayers = _ab != Ab.CurrentOnly;
        if (showBase)
        {
            // The base row runs the REAL cast/entity, which now re-enters the very hooks that read this slot.
            // Suppress them for the duration or the authored layers play twice and A/B compare means nothing.
            VfxPlay.Suppress = true;
            try
            {
                if (_hitMode) g_ImpactBase(at, s.Elem);   // what the game already stamps where a hit lands
                else s.Current?.Invoke(at, col);
            }
            finally { VfxPlay.Suppress = false; }
        }
        if (!showLayers) return;
        foreach (var l in c.Layers)
        {
            if (l.Mute) continue;   // (LAB) temporarily hidden so a single layer can be judged on its own
            if (l.Once && !_firstPlay) continue;   // an opening beat: plays when the effect STARTS, not on repeats
            if (l.Delay <= 0.001f) { l.Play(_stage, at, Vector3.Forward, col); continue; }
            var lay = l;
            var t = GetTree()?.CreateTimer(l.Delay);
            if (t == null) { lay.Play(_stage, at, Vector3.Forward, col); continue; }
            t.Timeout += () => { if (Active && _stage != null && GodotObject.IsInstanceValid(_stage)) lay.Play(_stage, at, Vector3.Forward, col); };
        }
    }

    public override void _Process(double delta)
    {
        if (!Active) return;
        float dt = (float)delta;
        if (_statusT > 0f) _statusT -= dt;
        if (_gallery)
        {
            _gT += dt;
            if (_gT >= GalleryPeriod) { _gT = 0f; BuildGallery(); }
            _ui?.QueueRedraw();
            return;
        }
        if (!_paused)
        {
            _t += dt;
            if (_t >= Replay) { _t = 0f; _firstPlay = false; ClearStage(); PlayNow(); }   // a loop repeat — 'once' layers sit this one out
        }
        _ui?.QueueRedraw();
    }

    private void g_ImpactBase(Vector3 at, DamageType dt)
    {
        var g = Game.I; if (g == null) return;
        g.SpawnImpactMark(at + Vector3.Up * 0.05f, Vector3.Up, null, dt, 0.8f);
        g.SpawnImpactDecal(at, dt, 0.8f, false);
    }

    private void ClearStage()
    {
        if (_stage == null) return;
        foreach (var ch in _stage.GetChildren()) if (ch is Node n && GodotObject.IsInstanceValid(n)) n.QueueFree();
    }

    private void Say(string s) { _status = s; _statusT = 2.6f; }
    private void Redo() { _t = 0f; _firstPlay = true; ClearStage(); PlayNow(); }   // manual replay = the effect STARTING again

    private void GoGroup(int d)
    {
        var gs = Groups;
        if (gs.Count == 0) return;
        int gi = gs.IndexOf(CurGroup); if (gi < 0) gi = 0;
        gi = (gi + d + gs.Count) % gs.Count;
        for (int i = 0; i < _slots.Count; i++)
            if (_slots[i].Group == gs[gi]) { _slot = i; break; }
        _sel = CurComp.Layers.Count > 0 ? 0 : -1;
        Redo(); Say($"{gs[gi]}  ({GroupSlots(gs[gi]).Count} slots)");
    }

    private void GoSlot(int d)
    {
        if (_slots.Count == 0) return;
        // step within the CURRENT group and wrap inside it — 100+ slots in one flat ring is unusable
        string g = CurGroup;
        var list = GroupSlots(g);
        int idx = list.IndexOf(Cur); if (idx < 0) idx = 0;
        idx = (idx + d + list.Count) % list.Count;
        _slot = _slots.IndexOf(list[idx]);
        _sel = CurComp.Layers.Count > 0 ? 0 : -1;
        Redo(); Say(Cur.Label);
    }

    // ================= gallery =================
    private void EnterGallery()
    {
        var g = Game.I; if (g == null) return;
        _gallery = true;
        g.SetWorldVisible(false);                    // same isolated stage the collider editor uses
        g.Player?.DevSetFpArmsVisible(false);         // the gloves sit right over the effects otherwise
        _gRoot = new Node3D(); AddChild(_gRoot);
        const float floorY = 700f;
        var p = g.Player;
        var c = new Vector3(p != null ? p.GlobalPosition.X : 0f, floorY, p != null ? p.GlobalPosition.Z : 0f);
        _gFloor = new MeshInstance3D
        {
            Mesh = new PlaneMesh { Size = new Vector2(400f, 400f) },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.07f, 0.07f, 0.10f), Roughness = 1f },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _gRoot.AddChild(_gFloor);
        _gFloor.GlobalPosition = c;
        _gT = 0f;
        BuildGallery();
        FrameGallery();
        Say("gallery — [ ] category, R replay, G or ESC back to the stack");
    }

    private void ExitGallery()
    {
        _gallery = false;
        if (_gRoot != null && GodotObject.IsInstanceValid(_gRoot)) { _gRoot.QueueFree(); _gRoot = null; }
        _gFloor = null; _gLabels.Clear();
        Game.I?.SetWorldVisible(true);
        Game.I?.Player?.DevSetFpArmsVisible(true);
        var p = Game.I?.Player;
        if (p != null) { var pp = p.GlobalPosition; pp.Y = Game.I.SurfaceHeight(pp, 1e9f) + 1.5f; p.GlobalPosition = pp; p.EditorLookPitch(0f); }
        Redo();
    }

    private Vector3 GalleryCentre()
    {
        var p = Game.I?.Player;
        return _gFloor != null && GodotObject.IsInstanceValid(_gFloor) ? _gFloor.GlobalPosition
             : (p != null ? p.GlobalPosition : Vector3.Zero);
    }

    // fire every effect in the category once, in a grid
    private void BuildGallery()
    {
        if (_gRoot == null) return;
        foreach (var ch in _gRoot.GetChildren())
            if (ch is Node n && n != _gFloor && GodotObject.IsInstanceValid(n)) n.QueueFree();
        _gLabels.Clear();
        var cats = VfxGallery.Cats;
        if (cats.Count == 0) return;
        var cat = cats[Mathf.Clamp(_gCat, 0, cats.Count - 1)];
        int first = Mathf.Clamp(_gPage, 0, GalPages - 1) * GalleryPage;
        int n2 = Mathf.Min(GalleryPage, Mathf.Max(0, cat.Items.Count - first));
        var centre = GalleryCentre();
        float half = (n2 - 1) * GallerySpacing * 0.5f;
        for (int i = 0; i < n2; i++)
        {
            // a single row, every other one pushed back a little: side by side nothing occludes anything, and the
            // stagger stops two neighbouring bursts bleeding into one another
            var at = centre + new Vector3(i * GallerySpacing - half, 0f, (i % 2 == 0 ? -1f : 1f) * GallerySpacing * 0.35f);
            VfxScenes.Spawn(_gRoot, cat.Items[first + i].Path, at, 1f, Colors.White, 0f, GalleryPeriod);
            _gLabels.Add((at, cat.Items[first + i].Label));
        }
    }

    // Stand back just far enough to see the whole grid — a fixed distance made a 6-effect category unreadably small
    // and a 47-effect one run off the screen.
    private void FrameGallery()
    {
        var p = Game.I?.Player; if (p == null) return;
        var cats = VfxGallery.Cats;
        float w = (GalleryPage - 1) * GallerySpacing;
        float dist = Mathf.Clamp(w * 0.62f + 10f, 14f, 60f);
        float high = Mathf.Clamp(w * 0.16f + 5f, 6f, 20f);
        var c = GalleryCentre();
        p.GlobalPosition = c + new Vector3(0f, high, dist);
        p.EditorLookPitch(-Mathf.Atan2(high - 2.5f, dist));
    }

    private void GalCatStep(int d)
    {
        var cats = VfxGallery.Cats;
        if (cats.Count == 0) return;
        _gCat = (_gCat + d + cats.Count) % cats.Count;
        _gPage = 0;
        _gT = 0f; BuildGallery(); FrameGallery();
        Say($"{cats[_gCat].Name}  ({cats[_gCat].Items.Count})");
    }

    // ================= editing =================
    private VfxRecipe SelLayer
    {
        get { var c = CurComp; return (c != null && _sel >= 0 && _sel < c.Layers.Count) ? c.Layers[_sel] : null; }
    }

    private void AddFromBrowser()
    {
        var list = PackEntries();
        int i = _bPage * BPer + _bIdx;
        if (i < 0 || i >= list.Count) return;
        var e = list[i];
        bool sheet = e.IsSheet;
        var kind = sheet && _addKind != VfxRecipe.Kind.Burst ? VfxRecipe.Kind.FlipPuff : _addKind;
        var r = new VfxRecipe(e.File, kind)
        {
            Tex = e.Path,
            Size = kind == VfxRecipe.Kind.Ring || kind == VfxRecipe.Kind.Decal ? 8f : 4f,
            Life = kind == VfxRecipe.Kind.Decal ? 1.4f : 0.6f,
            Count = 8, FlipH = e.FlipH, FlipV = e.FlipV, Delay = 0f, Alpha = 1f,
        };
        var c = CurComp;
        c.Layers.Add(r);
        _sel = c.Layers.Count - 1;
        Save(); Redo();
        Say($"+ {e.File}  as {kind}" + (sheet ? $"  (sheet {e.FlipH}x{e.FlipV})" : ""));
    }

    private List<VfxScenes.Entry> ScenePackEntries()
    {
        var packs = VfxScenes.Packs;
        var outl = new List<VfxScenes.Entry>();
        if (packs.Count == 0) return outl;
        string want = packs[Mathf.Clamp(_scPack, 0, packs.Count - 1)];
        foreach (var e in VfxScenes.All) if (e.Pack == want) outl.Add(e);
        return outl;
    }

    private void AddScene()
    {
        var list = ScenePackEntries();
        if (list.Count == 0) return;
        var e = list[Mathf.Clamp(_scIdx, 0, list.Count - 1)];
        var c = CurComp;
        c.Layers.Add(new VfxRecipe(e.Label, VfxRecipe.Kind.Scene)
        { Scene = e.Path, Size = 4f, Life = 0.9f, Delay = 0f, Alpha = 1f, RetintAmt = 0f });
        _sel = c.Layers.Count - 1;
        Save(); Redo();
        Say($"+ scene: {e.Label}   (T re-tints it to the element)");
    }

    private void AddGameFx()
    {
        var list = VfxGameFx.All;
        if (list.Count == 0) return;
        var e = list[Mathf.Clamp(_fxIdx, 0, list.Count - 1)];
        var c = CurComp;
        c.Layers.Add(new VfxRecipe(e.Label, VfxRecipe.Kind.GameFx) { Fx = e.Id, Size = 4f, Life = 0.6f, Delay = 0f, Alpha = 1f });
        _sel = c.Layers.Count - 1;
        Save(); Redo();
        Say($"+ effect: {e.Label}");
    }

    public static string ShapeName(int sh) => sh switch
    { 1 => "RING", 2 => "CYLINDER shell", 3 => "SPHERE", 4 => "LINE", 5 => "DOME", _ => "point" };

    public static string OrientName(int o) => o switch { 1 => "FLAT on the ground", 2 => "FACING the camera (at spawn)", 3 => "FACING the camera (always)", _ => "UPRIGHT (as authored)" };

    private static readonly VfxRecipe.Kind[] KindCycle =
    {
        VfxRecipe.Kind.Flash, VfxRecipe.Kind.Ring, VfxRecipe.Kind.Decal, VfxRecipe.Kind.Puff,
        VfxRecipe.Kind.FlipPuff, VfxRecipe.Kind.Burst, VfxRecipe.Kind.Column, VfxRecipe.Kind.Dome, VfxRecipe.Kind.Orb,
    };

    private static VfxRecipe.Kind NextKind(VfxRecipe.Kind k, int d)
    {
        int i = System.Array.IndexOf(KindCycle, k); if (i < 0) i = 0;
        return KindCycle[((i + d) % KindCycle.Length + KindCycle.Length) % KindCycle.Length];
    }

    private List<VfxLib.Entry> PackEntries()
    {
        var packs = VfxLib.Packs;
        if (packs.Count == 0) return new List<VfxLib.Entry>();
        string want = packs[Mathf.Clamp(_bPack, 0, packs.Count - 1)];
        var outl = new List<VfxLib.Entry>();
        foreach (var e in VfxLib.All) if (e.Pack == want) outl.Add(e);
        return outl;
    }

    // ================= input =================
    // The AI harness injects keys with only PhysicalKeycode set, so reading Keycode alone made the whole tool
    // undrivable from a scenario. Accept either.
    private static Key KeyOf(InputEventKey k) => k.Keycode != Key.None ? k.Keycode : k.PhysicalKeycode;

    public override void _Input(InputEvent ev)
    {
        if (!Active || ev is not InputEventKey k || !k.Pressed || k.Echo) return;
        bool handled = true;
        if (_gallery)
        {
            switch (KeyOf(k))
            {
                case Key.Bracketleft: GalCatStep(-1); break;
                case Key.Bracketright: GalCatStep(1); break;
                case Key.R: _gT = 0f; BuildGallery(); break;
                case Key.Pagedown: _gPage = (_gPage + 1) % GalPages; _gT = 0f; BuildGallery(); FrameGallery(); Say($"page {_gPage + 1}/{GalPages}"); break;
                case Key.Pageup: _gPage = (_gPage - 1 + GalPages) % GalPages; _gT = 0f; BuildGallery(); FrameGallery(); Say($"page {_gPage + 1}/{GalPages}"); break;
                case Key.G: case Key.Escape: ExitGallery(); break;
                default: handled = false; break;
            }
            if (handled) GetViewport().SetInputAsHandled();
            return;
        }
        if (_jump)
        {
            var list = GroupSlots(CurGroup);
            switch (KeyOf(k))
            {
                case Key.Up: _jumpIdx = (_jumpIdx - 1 + list.Count) % Mathf.Max(1, list.Count); break;
                case Key.Down: _jumpIdx = (_jumpIdx + 1) % Mathf.Max(1, list.Count); break;
                case Key.Pageup: _jump = false; GoGroup(-1); break;
                case Key.Pagedown: _jump = false; GoGroup(1); break;
                case Key.Enter: case Key.KpEnter:
                    if (list.Count > 0) { _slot = _slots.IndexOf(list[Mathf.Clamp(_jumpIdx, 0, list.Count - 1)]); _sel = CurComp.Layers.Count > 0 ? 0 : -1; Redo(); Say(Cur.Label); }
                    _jump = false; break;
                case Key.Escape: case Key.J: _jump = false; break;
                default: handled = false; break;
            }
            if (handled) GetViewport().SetInputAsHandled();
            return;
        }
        if (_browse) handled = BrowseKey(k);
        else handled = StageKey(k);
        if (handled) GetViewport().SetInputAsHandled();
    }

    private bool BrowseKey(InputEventKey k)
    {
        if (KeyOf(k) == Key.Key1) { _tab = 0; Say("library: AUTHORED SCENES"); return true; }
        if (KeyOf(k) == Key.Key2) { _tab = 1; Say("library: LOOSE TEXTURES"); return true; }
        if (KeyOf(k) == Key.Key3) { _tab = 2; Say("library: THE GAME'S OWN EFFECTS"); return true; }
        if (_tab == 0)
        {
            var sl = ScenePackEntries();
            int sn = sl.Count, sp = Mathf.Max(1, VfxScenes.Packs.Count);
            switch (KeyOf(k))
            {
                case Key.Escape: case Key.Tab: _browse = false; Say("stack"); return true;
                case Key.Up: _scIdx = (_scIdx - 1 + Mathf.Max(1, sn)) % Mathf.Max(1, sn); return true;
                case Key.Down: _scIdx = (_scIdx + 1) % Mathf.Max(1, sn); return true;
                case Key.Bracketleft: _scPack = (_scPack - 1 + sp) % sp; _scIdx = 0; return true;
                case Key.Bracketright: _scPack = (_scPack + 1) % sp; _scIdx = 0; return true;
                case Key.Enter: case Key.KpEnter: case Key.Space: AddScene(); return true;
            }
            return false;
        }
        if (_tab == 2)
        {
            int n = VfxGameFx.All.Count;
            switch (KeyOf(k))
            {
                case Key.Escape: case Key.Tab: _browse = false; Say("stack"); return true;
                case Key.Up: case Key.Left: _fxIdx = (_fxIdx - 1 + n) % Mathf.Max(1, n); return true;
                case Key.Down: case Key.Right: _fxIdx = (_fxIdx + 1) % Mathf.Max(1, n); return true;
                case Key.Enter: case Key.KpEnter: case Key.Space: AddGameFx(); return true;
            }
            return false;
        }
        var list = PackEntries();
        int pages = Mathf.Max(1, (list.Count + BPer - 1) / BPer);
        switch (KeyOf(k))
        {
            case Key.Escape: case Key.Tab: _browse = false; Say("stack"); return true;
            case Key.Left: _bIdx = Mathf.Max(0, _bIdx - 1); return true;
            case Key.Right: _bIdx = Mathf.Min(BPer - 1, _bIdx + 1); return true;
            case Key.Up: _bIdx = Mathf.Max(0, _bIdx - BCols); return true;
            case Key.Down: _bIdx = Mathf.Min(BPer - 1, _bIdx + BCols); return true;
            case Key.Pageup: _bPage = (_bPage - 1 + pages) % pages; _bIdx = 0; return true;
            case Key.Pagedown: _bPage = (_bPage + 1) % pages; _bIdx = 0; return true;
            case Key.Bracketleft: _bPack = (_bPack - 1 + VfxLib.Packs.Count) % Mathf.Max(1, VfxLib.Packs.Count); _bPage = 0; _bIdx = 0; return true;
            case Key.Bracketright: _bPack = (_bPack + 1) % Mathf.Max(1, VfxLib.Packs.Count); _bPage = 0; _bIdx = 0; return true;
            case Key.K: _addKind = NextKind(_addKind, k.ShiftPressed ? -1 : 1); Say("add as " + _addKind); return true;
            case Key.Enter: case Key.KpEnter: case Key.Space: AddFromBrowser(); return true;
        }
        return false;
    }

    private bool StageKey(InputEventKey k)
    {
        var c = CurComp;
        var l = SelLayer;
        // NOTE: guarded cases must come before their unguarded twins or the compiler calls them unreachable.
        switch (KeyOf(k))
        {
            case Key.Bracketleft when k.CtrlPressed:
                if (l != null) { l.ShapeN = Mathf.Max(1, l.ShapeN - 1); Save(); Redo(); Say($"{l.ShapeN} copies"); }
                return true;
            case Key.Bracketright when k.CtrlPressed:
                if (l != null) { l.ShapeN = Mathf.Min(64, l.ShapeN + 1); Save(); Redo(); Say($"{l.ShapeN} copies"); }
                return true;
            case Key.Bracketleft: GoSlot(-1); return true;
            case Key.Bracketright: GoSlot(1); return true;
            case Key.G: EnterGallery(); return true;
            case Key.I:
                _hitMode = !_hitMode;
                _sel = CurComp.Layers.Count > 0 ? 0 : -1;
                Redo();
                Say(_hitMode ? "IMPACT stack — what it leaves WHERE IT LANDS (decals go here)" : "CAST stack — what it looks like when fired");
                return true;
            case Key.Pageup: GoGroup(-1); return true;
            case Key.Pagedown: GoGroup(1); return true;
            case Key.J: _jump = true; _jumpIdx = Mathf.Max(0, GroupSlots(CurGroup).IndexOf(Cur)); Say("jump to a slot — up/down, ENTER"); return true;
            case Key.Tab: _browse = true; Say("library — [ ] pack, PgUp/PgDn page, K kind, Enter add"); return true;
            case Key.Up: _sel = Mathf.Max(-1, _sel - 1); return true;
            case Key.Down: _sel = Mathf.Min(c.Layers.Count - 1, _sel + 1); return true;
            case Key.C: c.Keep = !c.Keep; Save(); Redo(); Say("base effect " + (c.Keep ? "KEPT" : "off")); return true;
            // A/B compare — view only, never saved. Cycles as-authored → current only → authored only.
            case Key.E:
                _ab = _ab == Ab.Authored ? Ab.CurrentOnly : _ab == Ab.CurrentOnly ? Ab.AuthoredOnly : Ab.Authored;
                Redo(); Say(AbName(_ab)); return true;
            case Key.R: Redo(); return true;
            case Key.L:
                if (l != null && l.K == VfxRecipe.Kind.Scene)
                { l.SingleShot = !l.SingleShot; Save(); Redo(); Say(l.SingleShot ? "1-SHOT — one burst, no looping" : "looping — as the artist authored it"); }
                else Say("1-shot only applies to an authored scene layer");
                return true;
            case Key.O:
                if (l != null) { l.Once = !l.Once; Save(); Redo(); Say(l.Once ? "ONCE — plays on the first trigger only" : "plays on every trigger"); }
                return true;
            case Key.M:
            {
                if (c.Layers.Count == 0) { Say("nothing to hide"); return true; }
                if (k.ShiftPressed)
                {
                    // SOLO: hide everything except the selected layer — press again to bring them all back.
                    bool alreadySolo = l != null && !l.Mute;
                    for (int i = 0; i < c.Layers.Count && alreadySolo; i++)
                        if (i != _sel && !c.Layers[i].Mute) alreadySolo = false;
                    if (alreadySolo && _sel >= 0)
                    {
                        foreach (var q in c.Layers) q.Mute = false;
                        Say("all layers back");
                    }
                    else if (l != null)
                    {
                        for (int i = 0; i < c.Layers.Count; i++) c.Layers[i].Mute = i != _sel;
                        Say($"SOLO — only layer {_sel + 1} ({l.Name})");
                    }
                }
                else if (l != null) { l.Mute = !l.Mute; Say(l.Mute ? $"layer {_sel + 1} hidden" : $"layer {_sel + 1} back"); }
                else { c.Keep = !c.Keep; Say("base effect " + (c.Keep ? "back" : "hidden")); }
                Save(); Redo();
                return true;
            }
            case Key.U:   // unhide everything, including the base
                foreach (var q in c.Layers) q.Mute = false;
                c.Keep = true; Save(); Redo(); Say("everything visible");
                return true;
            case Key.T:
                if (l != null)
                {
                    // a SPECTRUM, not a switch: step 0 → .25 → .5 → .75 → 1 (shift steps back down)
                    l.RetintAmt = Mathf.Clamp(l.RetintAmt + (k.ShiftPressed ? -0.25f : 0.25f), 0f, 1f);
                    if (l.RetintAmt > 1f - 0.001f && !k.ShiftPressed && l.RetintAmt == 1f) { }
                    Save(); Redo();
                    Say(l.RetintAmt <= 0.001f ? "re-tint OFF — the artist's own colours"
                                              : $"re-tint {l.RetintAmt * 100f:0}% toward {Cur.Elem}");
                }
                return true;
            case Key.H: _paused = !_paused; Say(_paused ? "PAUSED" : "playing"); return true;   // NOT Space — free-fly uses Space to ascend
            case Key.Q: Save(); Exit(); return true;                       // explicit leave
            case Key.Escape: Save(); Exit(); return true;                  // …and ESC from the top level does the same
            case Key.X: case Key.Delete:
                if (l != null) { c.Layers.RemoveAt(_sel); _sel = Mathf.Min(_sel, c.Layers.Count - 1); Save(); Redo(); Say("layer removed"); }
                return true;
            case Key.K:
                if (l == null) return true;
                if (l.K == VfxRecipe.Kind.Scene)
                {
                    // an authored scene brings its own renderer — changing Kind would strip it to a textureless quad
                    // and it would silently vanish. Cycle PLACEMENT instead, which is the thing that actually varies.
                    l.Orient = (l.Orient + (k.ShiftPressed ? 3 : 1)) % 4;
                    Save(); Redo();
                    Say("placement: " + OrientName(l.Orient));
                }
                else if (l.K == VfxRecipe.Kind.GameFx) Say("a game effect brings its own look — nothing to change");
                else { l.K = NextKind(l.K, k.ShiftPressed ? -1 : 1); Save(); Redo(); Say("kind = " + l.K); }
                return true;
            // ---- shape projection: stamp this layer N times around a form ----
            case Key.S:
                if (l != null)
                {
                    l.Shape = (l.Shape + (k.ShiftPressed ? 5 : 1)) % 6;
                    Save(); Redo(); Say("shape: " + ShapeName(l.Shape) + (l.Shape == 0 ? "" : $"  ({l.ShapeN} copies)"));
                }
                return true;
            case Key.N:
                if (l != null) { l.ShapeR = Mathf.Max(0.5f, l.ShapeR + (k.ShiftPressed ? -1f : 1f)); Save(); Redo(); Say($"shape radius {l.ShapeR:0.0}"); }
                return true;
            case Key.B:
                if (l != null) { l.ShapeRows = Mathf.Clamp(l.ShapeRows + (k.ShiftPressed ? -1 : 1), 1, 12); Save(); Redo(); Say($"{l.ShapeRows} row{(l.ShapeRows == 1 ? "" : "s")}   (cylinder height {l.ShapeH:0.0})"); }
                return true;
            case Key.V:
                if (l != null) { l.ShapeH = Mathf.Max(0.5f, l.ShapeH + (k.ShiftPressed ? -1f : 1f)); Save(); Redo(); Say($"shape height {l.ShapeH:0.0}"); }
                return true;
            case Key.A:
                if (l != null) { l.AutoFit = !l.AutoFit; Save(); Redo(); Say(l.AutoFit ? "AUTO-FIT — copies sized to close the form" : "auto-fit off — each copy keeps its own size"); }
                return true;
            case Key.Z:
                if (l != null) { l.FaceOut = !l.FaceOut; Save(); Redo(); Say(l.FaceOut ? "facing OUT of the shape" : "all facing the same way"); }
                return true;
            case Key.Slash:   // how long this layer runs / emits for
                if (l != null)
                {
                    l.Life = Mathf.Clamp(l.Life + (k.ShiftPressed ? -0.1f : 0.1f), 0.05f, 20f);
                    l.LifeSet = true;   // from here on this layer keeps YOUR timing, not the call site's
                    Save(); Redo(); Say($"duration {l.Life:0.00}s" + (l.K == VfxRecipe.Kind.Scene ? "  (emission window)" : ""));
                }
                return true;
            case Key.D:
                if (l != null) { l.Additive = !l.Additive; Save(); Redo(); Say(l.Additive ? "ADDITIVE (glows, black is invisible)" : "alpha-blended (needs a real alpha channel)"); }
                return true;
            case Key.Y:
                if (l != null)
                {
                    l.YOff += k.ShiftPressed ? -0.5f : 0.5f;
                    Save(); Redo(); Say($"height {l.YOff:+0.0;-0.0;0.0}");
                }
                return true;
            case Key.F:
                if (l != null)
                {
                    (int h, int v)[] grids = { (1, 1), (2, 2), (4, 4), (5, 4), (5, 5), (8, 6), (8, 8) };
                    int gi = 0; for (int i = 0; i < grids.Length; i++) if (grids[i].h == l.FlipH && grids[i].v == l.FlipV) { gi = i; break; }
                    var gnew = grids[(gi + 1) % grids.Length];
                    l.FlipH = gnew.h; l.FlipV = gnew.v; Save(); Redo(); Say($"grid {l.FlipH}x{l.FlipV}");
                }
                return true;
            case Key.Minus: if (l != null) { l.Size = Mathf.Max(0.4f, l.Size - (k.ShiftPressed ? 2f : 0.5f)); Save(); Redo(); Say($"size {l.Size:0.0}"); } return true;
            case Key.Equal: if (l != null) { l.Size += k.ShiftPressed ? 2f : 0.5f; Save(); Redo(); Say($"size {l.Size:0.0}"); } return true;
            case Key.Comma: if (l != null) { l.Delay = Mathf.Max(0f, l.Delay - 0.02f); Save(); Redo(); Say($"delay {l.Delay:0.00}s"); } return true;
            case Key.Period: if (l != null) { l.Delay += 0.02f; Save(); Redo(); Say($"delay {l.Delay:0.00}s"); } return true;
            case Key.Semicolon: if (l != null) { l.Alpha = Mathf.Max(0.05f, l.Alpha - 0.05f); Save(); Redo(); Say($"alpha {l.Alpha:0.00}"); } return true;
            case Key.Apostrophe: if (l != null) { l.Alpha = Mathf.Min(1f, l.Alpha + 0.05f); Save(); Redo(); Say($"alpha {l.Alpha:0.00}"); } return true;
            case Key.P:   // seed the stack from one of the authored starting points
            {
                var s = Cur;
                if (s == null || s.Seeds.Count == 0) { Say("no seeds for this slot"); return true; }
                _seedIdx[s.Id] = (_seedIdx.GetValueOrDefault(s.Id, -1) + 1) % s.Seeds.Count;
                var seed = s.Seeds[_seedIdx[s.Id]];
                if (!k.ShiftPressed) c.Layers.Clear();
                foreach (var sl in seed.Layers) c.Layers.Add(Clone(sl));
                _sel = c.Layers.Count - 1;
                Save(); Redo();
                Say((k.ShiftPressed ? "appended seed: " : "loaded seed: ") + seed.Name);
                return true;
            }
            case Key.Key0: c.Layers.Clear(); _sel = -1; Save(); Redo(); Say("stack cleared"); return true;
        }
        return false;
    }

    private readonly Dictionary<string, int> _seedIdx = new();

    private static VfxRecipe Clone(VfxRecipe r) => new VfxRecipe(r.Name, r.K)
    {
        Tex = r.Tex, MeshPath = r.MeshPath, Tint = r.Tint, UseSlotTint = r.UseSlotTint, Fx = r.Fx, Scene = r.Scene, RetintAmt = r.RetintAmt, Mute = r.Mute, Orient = r.Orient, YOff = r.YOff, Shape = r.Shape, ShapeN = r.ShapeN, ShapeR = r.ShapeR, ShapeH = r.ShapeH, ShapeRows = r.ShapeRows, FaceOut = r.FaceOut, AutoFit = r.AutoFit, Once = r.Once, SingleShot = r.SingleShot,
        Size = r.Size, Life = r.Life, Count = r.Count, Additive = r.Additive, LifeSet = r.LifeSet,
        FlipH = r.FlipH, FlipV = r.FlipV, Spin = r.Spin, Delay = r.Delay, Alpha = r.Alpha,
    };

    // ================= persistence (FULL compositions, not an index) =================
    // MERGE, never blind-overwrite. This used to rebuild the whole file from the snapshot taken when the lab opened,
    // so any slot added to vfx_choices.json AFTER that (by a tool, or another session) was silently erased the next
    // time you pressed a key that saved. Re-reading the file first and only overlaying what this lab actually owns
    // makes an external edit survive a save. Costs one small file read per keystroke, which is nothing.
    private ulong _fileStamp;   // modified-time of the file as of our last read or write

    private void Save()
    {
        // If the file changed underneath us since we last touched it, something else edited it — adopt that version
        // before writing. Merging alone was not enough: it preserves slots ADDED externally, but our stale in-memory
        // snapshot still resurrected slots that were DELETED externally (this put the effigy smoke back twice).
        // Everything already edited this session is on disk (Save runs after every keystroke), so the only thing
        // worth protecting across the reload is the slot being edited right now.
        ulong now = FileAccess.FileExists(SavePath) ? FileAccess.GetModifiedTime(SavePath) : 0UL;
        if (_fileStamp != 0UL && now != _fileStamp)
        {
            string keepId = Cur?.Id;
            Comp keep = keepId != null && _comps.TryGetValue(keepId, out var kc) ? kc : null;
            _comps.Clear();
            Load();
            if (keepId != null && keep != null) _comps[keepId] = keep;
            Say("reloaded — the file changed on disk");
        }

        var root = new Godot.Collections.Dictionary();
        if (FileAccess.FileExists(SavePath))
        {
            using var rf = FileAccess.Open(SavePath, FileAccess.ModeFlags.Read);
            if (rf != null)
            {
                var onDisk = Json.ParseString(rf.GetAsText());
                if (onDisk.VariantType == Variant.Type.Dictionary)
                    foreach (var kv in (Godot.Collections.Dictionary)onDisk)
                        root[kv.Key] = kv.Value;   // keep everything; the loop below overlays the slots we own
            }
        }
        foreach (var kv in _comps)
        {
            // An empty stack does nothing at runtime, so it is not persisted — but it must also be REMOVED from
            // what we just read back, or clearing a composition in the lab would silently leave the old one on disk.
            if (kv.Value.Layers.Count == 0) { root.Remove(kv.Key); continue; }
            var arr = new Godot.Collections.Array();
            foreach (var l in kv.Value.Layers)
                arr.Add(new Godot.Collections.Dictionary {
                    { "k", l.K.ToString() }, { "t", l.Tex ?? "" }, { "m", l.MeshPath ?? "" },
                    { "s", l.Size }, { "l", l.Life }, { "d", l.Delay }, { "a", l.Alpha },
                    { "c", l.Count }, { "fh", l.FlipH }, { "fv", l.FlipV }, { "ad", l.Additive }, { "ls", l.LifeSet }, { "fx", l.Fx ?? "" }, { "sc", l.Scene ?? "" }, { "rt", l.RetintAmt }, { "mu", l.Mute }, { "or", l.Orient }, { "yo", l.YOff }, { "sh", l.Shape }, { "sn", l.ShapeN }, { "sr", l.ShapeR }, { "shh", l.ShapeH }, { "srw", l.ShapeRows }, { "fo", l.FaceOut }, { "af", l.AutoFit }, { "on", l.Once }, { "ss", l.SingleShot },
                });
            root[kv.Key] = new Godot.Collections.Dictionary { { "keep", kv.Value.Keep }, { "layers", arr } };
        }
        using (var f = FileAccess.Open(SavePath, FileAccess.ModeFlags.Write))
        {
            if (f == null) { GD.PushWarning("[vfxlab] could not write " + SavePath); return; }
            f.StoreString(Json.Stringify(root, "  "));
        }
        _fileStamp = FileAccess.GetModifiedTime(SavePath);   // our own write must not look like an external edit
    }

    private void Load()
    {
        if (!FileAccess.FileExists(SavePath)) return;
        _fileStamp = FileAccess.GetModifiedTime(SavePath);
        using var f = FileAccess.Open(SavePath, FileAccess.ModeFlags.Read);
        if (f == null) return;
        var parsed = Json.ParseString(f.GetAsText());
        if (parsed.VariantType != Variant.Type.Dictionary) return;
        foreach (var kv in (Godot.Collections.Dictionary)parsed)
        {
            if (kv.Value.VariantType != Variant.Type.Dictionary) continue;   // an older index-style file: ignore
            var d = (Godot.Collections.Dictionary)kv.Value;
            var c = new Comp { Keep = d.ContainsKey("keep") && (bool)d["keep"] };
            if (d.ContainsKey("layers") && d["layers"].VariantType == Variant.Type.Array)
                foreach (var it in (Godot.Collections.Array)d["layers"])
                {
                    if (it.VariantType != Variant.Type.Dictionary) continue;
                    var ld = (Godot.Collections.Dictionary)it;
                    string ks = ld.ContainsKey("k") ? ld["k"].AsString() : "Flash";
                    if (!System.Enum.TryParse<VfxRecipe.Kind>(ks, out var kk)) kk = VfxRecipe.Kind.Flash;
                    string tex = ld.ContainsKey("t") ? ld["t"].AsString() : "";
                    string mp = ld.ContainsKey("m") ? ld["m"].AsString() : "";
                    c.Layers.Add(new VfxRecipe(tex.Length > 0 ? tex.Substring(tex.LastIndexOf('/') + 1) : "layer", kk)
                    {
                        Tex = tex.Length > 0 ? tex : null,
                        MeshPath = mp.Length > 0 ? mp : null,
                        Size = ld.ContainsKey("s") ? (float)ld["s"] : 4f,
                        Life = ld.ContainsKey("l") ? (float)ld["l"] : 0.6f,
                        Delay = ld.ContainsKey("d") ? (float)ld["d"] : 0f,
                        Alpha = ld.ContainsKey("a") ? (float)ld["a"] : 1f,
                        Count = ld.ContainsKey("c") ? (int)ld["c"] : 8,
                        Additive = !ld.ContainsKey("ad") || (bool)ld["ad"],
                        LifeSet = ld.ContainsKey("ls") && (bool)ld["ls"],
                        FlipH = ld.ContainsKey("fh") ? (int)ld["fh"] : 1,
                        FlipV = ld.ContainsKey("fv") ? (int)ld["fv"] : 1,
                        Fx = ld.ContainsKey("fx") && ld["fx"].AsString().Length > 0 ? ld["fx"].AsString() : null,
                        Scene = ld.ContainsKey("sc") && ld["sc"].AsString().Length > 0 ? ld["sc"].AsString() : null,
                        RetintAmt = ld.ContainsKey("rt") ? (ld["rt"].VariantType == Variant.Type.Bool ? ((bool)ld["rt"] ? 1f : 0f) : (float)ld["rt"]) : 0f,
                        Orient = ld.ContainsKey("or") ? (int)ld["or"] : 0,
                        Shape = ld.ContainsKey("sh") ? (int)ld["sh"] : 0,
                        ShapeN = ld.ContainsKey("sn") ? (int)ld["sn"] : 8,
                        ShapeR = ld.ContainsKey("sr") ? (float)ld["sr"] : 6f,
                        ShapeH = ld.ContainsKey("shh") ? (float)ld["shh"] : 4f,
                        ShapeRows = ld.ContainsKey("srw") ? (int)ld["srw"] : 1,
                        FaceOut = !ld.ContainsKey("fo") || (bool)ld["fo"],
                        AutoFit = ld.ContainsKey("af") && (bool)ld["af"],
                        YOff = ld.ContainsKey("yo") ? (float)ld["yo"] : 0f,
                        Mute = ld.ContainsKey("mu") && (bool)ld["mu"],
                        Once = ld.ContainsKey("on") && (bool)ld["on"],
                        SingleShot = ld.ContainsKey("ss") && (bool)ld["ss"],
                    });
                }
            _comps[kv.Key.AsString()] = c;
        }
    }

    // ================= slots + seeds =================
    private const string T = "res://assets/vfx/textures/";
    private const string M = "res://assets/vfx/meshes/";

    private static VfxRecipe L(VfxRecipe.Kind k, string tex, float size, float life, float delay = 0f,
                               int count = 6, string mesh = null, float alpha = 1f)
        => new VfxRecipe(tex == null ? "layer" : tex.Substring(tex.LastIndexOf('/') + 1), k)
        { Tex = tex, Size = size, Life = life, Delay = delay, Count = count, MeshPath = mesh, Alpha = alpha };

    private static VfxRecipe LF(string tex, float size, float life, int fh, int fv, float delay = 0f,
                                int count = 6, float alpha = 1f)
        => new VfxRecipe(tex.Substring(tex.LastIndexOf('/') + 1), VfxRecipe.Kind.FlipPuff)
        { Tex = tex, Size = size, Life = life, FlipH = fh, FlipV = fv, Delay = delay, Count = count, Alpha = alpha };

    private static VfxPreset P(string name, params VfxRecipe[] layers) => new VfxPreset(name, layers);

    private Slot Add(string id, string label, string src, DamageType el, System.Action<Vector3, Color> cur)
    {
        var s = new Slot { Id = id, Label = label, Src = src, Elem = el, Current = cur };
        _slots.Add(s); return s;
    }

    private void Build()
    {
        var g = () => Game.I;
        const VfxRecipe.Kind RING = VfxRecipe.Kind.Ring, FLASH = VfxRecipe.Kind.Flash, PUFF = VfxRecipe.Kind.Puff,
                            BURST = VfxRecipe.Kind.Burst, DECAL = VfxRecipe.Kind.Decal, DOME = VfxRecipe.Kind.Dome,
                            COL = VfxRecipe.Kind.Column;

        var s = Add("spawn_poof", "Enemy spawn poof", "Game.cs:3069 SpawnPoof", DamageType.Curse,
                    (at, c) => g()?.SpawnPoof(at, net: false));
        s.Seeds.Add(P("billowing arrival",
            LF(T + "noise/T_Smoke_flipbook_N7.png", 3.4f, 0.8f, 4, 4, 0f, 7),
            L(RING, T + "davfx/T_Crom_Shockwave_5_Trans.png", 5f, 0.4f, 0f, 6, null, 0.7f),
            L(BURST, T + "noise/T_Gradient_circle22.jpg", 3.5f, 0.9f, 0.14f, 14)));
        s.Seeds.Add(P("dark bloom",
            L(PUFF, T + "smoke/T_smoke_bb1.png", 3.6f, 0.95f, 0f, 6),
            L(FLASH, T + "davfx/T_Crom_Flash_2_Trans.png", 3.2f, 0.28f, 0f),
            L(BURST, T + "impact/T_Fl5.PNG", 3.5f, 0.9f, 0.12f, 12)));

        s = Add("aoe_ring", "AoE shockwave ring", "Game.cs:5401 VfxRing", DamageType.Arcane,
                (at, c) => g()?.VfxRing(at, c, 7f, 0.5f));
        s.Seeds.Add(P("starburst + halo",
            L(RING, T + "davfx/T_Crom_Shockwave_12_Trans.png", 9f, 0.5f, 0f),
            L(FLASH, T + "davfx/T_Crom_Flash_4_Trans.png", 4f, 0.28f, 0f),
            L(RING, T + "impact/T_cicle21.PNG", 11f, 0.45f, 0.1f, 6, null, 0.7f)));
        s.Seeds.Add(P("double ring + grit",
            L(RING, T + "davfx/T_Crom_Shockwave_9_Trans.png", 9f, 0.5f, 0f),
            L(RING, T + "davfx/T_Crom_Shockwave_5_Trans.png", 6f, 0.35f, 0.07f, 6, null, 0.75f),
            L(BURST, T + "impact/T_Fl5.PNG", 5f, 0.7f, 0.03f, 14)));

        s = Add("impact", "Projectile impact", "Game.cs:2194 SpawnImpactBurst", DamageType.Ember,
                (at, c) => g()?.SpawnImpactBurst(at + Vector3.Up * 1.1f, Vector3.Up, c, 1.6f));
        s.Seeds.Add(P("flash + ring + sparks + scorch",
            L(FLASH, T + "davfx/T_Crom_Flash_1_Trans.png", 3.2f, 0.3f, 0f),
            L(RING, T + "davfx/T_Crom_Shockwave_5_Trans.png", 4.5f, 0.35f, 0.03f, 6, null, 0.8f),
            L(BURST, T + "impact/T_Spark2.PNG", 4.5f, 0.45f, 0.02f, 14),
            L(DECAL, T + "impact/T_groundmark_color.png", 3.2f, 1.0f, 0.06f, 6, null, 0.45f)));
        s.Seeds.Add(P("sharp hit",
            L(FLASH, T + "impact/T_circle23.png", 3.4f, 0.3f, 0f),
            L(BURST, T + "impact/T_Spark2.PNG", 4.5f, 0.4f, 0.01f, 16),
            L(RING, T + "impact/T_cicle21.PNG", 5f, 0.35f, 0.05f, 6, null, 0.7f)));

        s = Add("dust", "Movement dust", "Game.cs:3095 SpawnDust", DamageType.Nature,
                (at, c) => g()?.SpawnDust(at, Vector3.Forward));
        s.Seeds.Add(P("kick + faint mark",
            LF(T + "noise/T_Smoke_flipbook_N7.png", 2.4f, 0.65f, 4, 4, 0f, 7),
            L(DECAL, T + "impact/T_groundmark_color.png", 2.4f, 0.8f, 0.02f, 6, null, 0.35f)));

        s = Add("frost_shatter", "Frost shatter", "Game.cs:3044 SpawnFrostShatter", DamageType.Frost,
                (at, c) => g()?.SpawnFrostShatter(at + Vector3.Up * 1.2f, 2.2f));
        s.Seeds.Add(P("shatter + ice floor + mist",
            L(FLASH, T + "davfx/T_Crom_Crack_1_Trans.png", 5f, 0.45f, 0f),
            L(BURST, T + "impact/T_Spark2.PNG", 5f, 0.55f, 0.02f, 14),
            L(DECAL, T + "explosion/T_cracks35.png", 6f, 1.3f, 0.04f),
            LF(T + "noise/T_Smoke_flipbook_N7.png", 4f, 0.8f, 4, 4, 0.08f, 5, 0.6f)));

        s = Add("ground_crack", "Ground shatter / eruption", "SpawnMoltenEruption, SpawnGroundSpikes", DamageType.Ember,
                (at, c) => g()?.SpawnMoltenEruption(at, 4.5f, net: false));
        s.Seeds.Add(P("cracked earth + fire + grit",
            L(DECAL, T + "tornado/T_Groundmark20ko.png", 8f, 1.8f, 0f),
            L(RING, T + "davfx/T_Crom_Shockwave_9_Trans.png", 8f, 0.45f, 0.02f),
            LF(T + "noise/T_fire_flipbook4_sm.png", 5f, 0.7f, 5, 5, 0.05f, 6),
            L(BURST, T + "impact/T_Spark2.PNG", 6f, 0.6f, 0.05f, 16)));

        s = Add("ember_burst", "Ember burst / living bomb", "Game.cs:2461 SpawnEmberBurst", DamageType.Ember,
                (at, c) => g()?.SpawnEmberBurst(at + Vector3.Up * 1f, 3.2f, net: false));
        s.Seeds.Add(P("detonation",
            LF(T + "noise/T_fire_flipbook4_sm.png", 5f, 0.7f, 5, 5, 0f, 7),
            L(FLASH, T + "explosion/T_VFX_Glow_1.PNG", 5.5f, 0.3f, 0f),
            L(RING, T + "davfx/T_Crom_Shockwave_12_Trans.png", 8f, 0.45f, 0.04f),
            L(BURST, T + "impact/T_Spark2.PNG", 6f, 0.6f, 0.02f, 18),
            L(DECAL, T + "lightning/T_BlastMark_Rock01.PNG", 6f, 1.4f, 0.08f, 6, null, 0.6f)));

        s = Add("fire_column", "Light pillar (Moonbeam / Consecrate)", "Game.cs SpawnLightPillar", DamageType.Ember,
                (at, c) => g()?.SpawnLightPillar(at, c, 2.2f, 7f, 1.2f, net: false));
        s.Seeds.Add(P("pillar + base ring + embers",
            L(COL, T + "fire/T_Fire3.jpg", 5f, 0.8f, 0f),
            L(RING, T + "davfx/T_Crom_Shockwave_5_Trans.png", 6f, 0.45f, 0f, 6, null, 0.8f),
            L(BURST, T + "impact/T_Spark2.PNG", 6f, 0.9f, 0.1f, 16),
            L(DECAL, T + "lightning/T_BlastMark_Rock01.PNG", 5f, 1.4f, 0.02f, 6, null, 0.5f)));

        s = Add("doom_cloud", "Forsaken doom cloud", "DoomCloud.cs + doom_pall.gdshader", DamageType.Curse,
                (at, c) => { g()?.SpawnGroundSigil(at, 5f, c, net: false); g()?.SpawnRotBubbles(at, 4f, c); });
        s.Seeds.Add(P("pall: swirl + wisps + motes",
            L(RING, T + "davfx/T_Crom_Swirl_7_Trans.png", 9f, 0.9f, 0f),
            LF(T + "smoke/T_wispy_smoke_K91.png", 6f, 1.3f, 8, 8, 0.05f, 9),
            L(BURST, T + "impact/T_Fl5.PNG", 5f, 1.3f, 0.22f, 14)));

        s = Add("shield_dome", "Shield / ward dome", "Enemy.cs:3980, FaithShield.cs, WardArmor.cs", DamageType.Holy,
                (at, c) => {
                    var mi = new MeshInstance3D { Mesh = new SphereMesh { Radius = 2.4f, Height = 4.8f } };
                    mi.MaterialOverride = new StandardMaterial3D {
                        AlbedoColor = new Color(0.4f, 0.8f, 1f, 0.22f), EmissionEnabled = true, Emission = new Color(0.4f, 0.8f, 1f),
                        EmissionEnergyMultiplier = 1.3f, Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                        CullMode = BaseMaterial3D.CullModeEnum.Disabled };
                    _stage.AddChild(mi); mi.GlobalPosition = at + Vector3.Up * 2.2f;
                    var tw = mi.CreateTween(); tw.TweenInterval(1.2f);
                    tw.TweenProperty(mi, "transparency", 1f, 0.4f);
                    tw.TweenCallback(Callable.From(() => { if (GodotObject.IsInstanceValid(mi)) mi.QueueFree(); }));
                });
        s.Seeds.Add(P("hex ward + base ring + ripple",
            L(DOME, T + "shield/T_VFX_HitHex1.jpg", 5f, 1.3f, 0f, 6, null, 0.30f),
            L(RING, T + "impact/T_cicle21.PNG", 6f, 0.6f, 0f, 6, null, 0.8f),
            L(FLASH, T + "davfx/T_Crom_Flash_7_Trans.png", 4f, 0.35f, 0.5f, 6, null, 0.8f)));

        s = Add("pumpkin_smash", "Pumpkin smash", "Pumpkin.cs:66 Smash", DamageType.Nature,
                (at, c) => g()?.SpawnBrambleBurst(at, 1.4f, 8, net: false));
        s.Seeds.Add(P("splat + pulp + debris",
            L(DECAL, T + "fracture/T_pumpkin_splatter12.png", 5f, 1.8f, 0f),
            LF(T + "fracture/T_splatter_subUV.jpg", 4.5f, 0.6f, 2, 2, 0.02f, 8),
            LF(T + "tornado/T_Atlas_sparksa54.png", 4.5f, 0.6f, 2, 2, 0f, 14),
            L(RING, T + "davfx/T_Crom_Shockwave_5_Trans.png", 4.5f, 0.35f, 0.02f, 6, null, 0.6f)));

        s = Add("lightning", "Haunt storm lightning", "Haunt.cs", DamageType.Arcane,
                (at, c) => g()?.SpawnArcaneRupture(at + Vector3.Up * 0.4f, 3.5f));
        s.Seeds.Add(P("forked bolt + floor mark",
            L(COL, T + "tornado/T_VFX_LighteningRand2.png", 7f, 0.35f, 0f),
            L(FLASH, T + "davfx/T_Crom_Flash_5_Trans.png", 5f, 0.25f, 0f),
            L(DECAL, T + "lightning/T_floor_mark_texture.png", 6f, 1.3f, 0.06f)));

        s = Add("blood", "Crimson blood burst", "Game.cs:2496 SpawnBloodMist", DamageType.Blood,
                (at, c) => g()?.SpawnBloodMist(at + Vector3.Up * 1f, 3f, net: false));
        s.Seeds.Add(P("burst + stain + mist",
            L(FLASH, T + "davfx/T_Crom_Flash_2_Trans.png", 3.6f, 0.3f, 0f),
            LF(T + "shield/T_VFX_Smoke_4_alpha.PNG", 4f, 0.9f, 5, 4, 0.02f, 7),
            L(DECAL, T + "fracture/T_vfx_splatter1.jpg", 5.5f, 1.6f, 0.04f),
            L(BURST, T + "impact/T_Fl5.PNG", 4f, 0.6f, 0.04f, 12)));

        s = Add("sigil", "Charged-cast ground sigil", "Game.cs:2333 SpawnGroundSigil", DamageType.Lunar,
                (at, c) => g()?.SpawnGroundSigil(at, 5.5f, c, net: false));
        s.Seeds.Add(P("vortex + halo",
            L(RING, T + "portal/T_votex1.jpg", 9f, 0.8f, 0f),
            L(RING, T + "impact/T_cicle21.PNG", 10f, 0.6f, 0.09f, 6, null, 0.7f)));

        s = Add("pollen", "Motes / pollen", "Game.cs:2627 SpawnPollen", DamageType.Nature,
                (at, c) => g()?.SpawnPollen(at, 3.2f, c, 16, 0.9f, net: false));
        s.Seeds.Add(P("soft motes",
            L(BURST, T + "noise/T_Gradient_circle22.jpg", 4f, 1.1f, 0f, 20),
            L(BURST, T + "explosion/T_VFX_simple_1.png", 4.5f, 1.5f, 0.25f, 14, null, 0.6f)));

        s = Add("levelup", "Level-up flourish", "Hud.cs level-up (no 3D flourish today)", DamageType.Holy,
                (at, c) => g()?.SpawnLightPillar(at, c, 2f, 6f, 1.1f, net: false));
        s.Seeds.Add(P("aura column",
            L(COL, T + "levelup/T_Aurax12.jpg", 5f, 1.2f, 0f),
            L(RING, T + "impact/T_cicle21.PNG", 7f, 0.6f, 0.05f, 6, null, 0.8f),
            L(BURST, T + "noise/T_Gradient_circle22.jpg", 5f, 1.2f, 0.12f, 14)));

        // NOT the level portal — this hook lives in Game.SpawnAirColumn, whose only gameplay caller is
        // Player.FinUpdraft. Real portals are authored in fx_garden_portal. (Renamed from "portal".)
        s = Add("air_column", "Updraft air column", "Player.cs:4194 FinUpdraft -> Game.SpawnAirColumn", DamageType.Wind,
                (at, c) => g()?.SpawnAirColumn(at, 2.2f, 6f, 1.3f, net: false));
        s.Seeds.Add(P("galaxy spiral",
            L(RING, T + "noise/T_VFX_Spiral07.jpg", 9f, 1.0f, 0f),
            L(BURST, T + "impact/T_Fl5.PNG", 5f, 1.2f, 0.12f, 14)));

        s = Add("wind", "Gale cyclone / wind", "Cyclone.cs, GalePad.cs", DamageType.Wind,
                (at, c) => g()?.SpawnDowndraft(at, 3.5f, c));
        s.Seeds.Add(P("gust streaks + wave ring",
            L(COL, T + "noise/T_Windstreak3.png", 5.5f, 1.0f, 0f),
            L(RING, T + "noise/T_Wave43.png", 9f, 0.8f, 0.03f),
            LF(T + "noise/T_Smoke_flipbook_N7.png", 4f, 0.8f, 4, 4, 0.06f, 5, 0.5f)));

        foreach (var sl in _slots) sl.Group = "Core";
        BuildSpellSlots();
    }

    // ---- one slot per actual piece of spell content, generated from the enums so it can never drift out of sync
    // with the game. There is no "current effect" to replay for most of these — they only exist mid-cast — so the
    // base row is empty and you compose the look outright. That is the point: this is where a spell's VFX is
    // ASSIGNED, not where it is compared. ----
    // RETIRED CONTENT. These are still in the enums but UpgradePool no longer offers them, so they can never drop
    // in a run and authoring VFX for them is wasted work. Derived by diffing the enums against every FinType/ModType
    // referenced in Upgrade.cs — re-check this list if any of them are brought back.
    private static readonly HashSet<FinType> RetiredFin = new()
    { FinType.Wave, FinType.HexField, FinType.SoulReap, FinType.HexChains, FinType.DoomSigil,
      // Excluded from the pool by Upgrade.cs:217 and granted by nothing, so they can never be equipped:
      FinType.Crescendo,   // also passive — FinMeta.Passive, never key-fired
      FinType.Fullmod };   // "not offered (mirrors the scroll vendor)"
    private static readonly HashSet<ModType> RetiredMod = new()
    { ModType.HexMark, ModType.Cursefield };

    private void BuildSpellSlots()
    {
        var g = () => Game.I;
        // the BASE row for these replays the real cast — Player.DevCastFinisher runs the same Execute() the game does
        foreach (FinType t in System.Enum.GetValues(typeof(FinType)))
        {
            if (RetiredFin.Contains(t)) continue;   // still in the enum, no longer offered by UpgradePool
            var ft = t;   // capture per iteration
            Add($"fin_{t}", FinMeta.Name(t), $"FinType.{t}", FinMeta.DType(t),
                (at, c) => g()?.Player?.DevCastFinisher(ft)).Group = "Finishers";
        }

        foreach (ModType t in System.Enum.GetValues(typeof(ModType)))
        {
            if (RetiredMod.Contains(t)) continue;   // ditto
            var mt = t;
            Add($"mod_{t}", ModMeta.Name(t), $"ModType.{t}", ModMeta.DType(t),
                (at, c) => g()?.Player?.DevCastMod(mt, at)).Group = "Modifiers";
        }

        foreach (MinorType t in System.Enum.GetValues(typeof(MinorType)))
            Add($"min_{t}", MinorMeta.Name(t), $"MinorType.{t}", MinorMeta.DType(t), null).Group = "Minors";

        foreach (Player.UltKind t in System.Enum.GetValues(typeof(Player.UltKind)))
        {
            if (t == Player.UltKind.None) continue;
            // the shared activation flourish every ult erupts. The ult BODY is a multi-second transform/field and
            // firing it from a dev tool would leave the witch mid-ult, so the base row previews the cast, not the whole ult.
            var uk = t;
            Add($"ult_{t}", Hud.UltName(t), $"UltKind.{t}", UltElem(t),
                (at, c) => g()?.UltCast(at, c)).Group = "Ultimates";
        }

        // ---- the ENTITIES a spell spawns: projectiles, fields, summons, boss weapons. These are separate from the
        // cast itself — a Blood Wave's crimson dust or a meteor's fire trail lives on the thing in flight, not on the
        // moment you pressed the key. No base preview: they only exist as a live entity, so you compose them outright.
        (string id, string label, string src, DamageType d)[] ents =
        {
            ("fx_fireball", "Fireball (in flight)", "Fireball.cs", DamageType.Ember),
            ("fx_ember_meteor", "Ember Meteor", "EmberMeteor.cs:Init", DamageType.Ember),
            ("fx_phoenix", "Phoenix Dive", "PhoenixDive.cs", DamageType.Ember),
            ("fx_blood_wave", "Blood Wave", "BloodWave.cs", DamageType.Blood),
            ("fx_pentagram", "Crimson Pentagram", "CrimsonPentagram.cs:Init", DamageType.Blood),
            ("fx_moonshard", "Moonshard", "Moonshard.cs:Init", DamageType.Lunar),
            ("fx_crescent", "Crescent Orb", "CrescentOrb.cs", DamageType.Lunar),
            ("fx_blizzard", "Blizzard field", "Blizzard.cs:Init", DamageType.Frost),
            ("fx_frost_wall", "Frost Wall", "FrostWall.cs:Init", DamageType.Frost),
            ("fx_firewall", "Ring of Fire (the wall)", "FireWall.cs:_Ready", DamageType.Ember),
            ("fx_frost_elem", "Frost Elemental", "FrostElemental.cs", DamageType.Frost),
            ("fx_deep_freeze", "Deep Freeze spears", "DeepFreeze.cs", DamageType.Frost),
            ("fx_wind_orb", "Wind Orb", "WindOrb.cs:Init", DamageType.Wind),
            ("fx_cyclone", "Cyclone", "Cyclone.cs", DamageType.Wind),
            ("fx_gale_pad", "Gale launch pad", "GalePad.cs", DamageType.Wind),
            ("fx_thornling", "Thornling / tree-ent", "Thornling.cs", DamageType.Nature),
            ("fx_seed_mine", "Seed Mine", "SeedMine.cs:Detonate", DamageType.Nature),
            ("fx_guardian", "Grove Guardian", "Guardian.cs", DamageType.Nature),
            ("fx_holy_pulse", "Holy Pulse", "HolyPulse.cs", DamageType.Holy),
            ("fx_faith_shield", "Faith Shield", "FaithShield.cs", DamageType.Holy),
            ("fx_doom_sigil", "Doom Sigil", "DoomSigil.cs:Init", DamageType.Curse),
            ("fx_effigy", "Blessing effigy (world shrine)", "Effigy.cs — the explorable shrine, NOT the Doom doll", DamageType.Holy),
            ("fx_arcane_nuke", "Arcane Nuke", "ArcaneNuke.cs:Init", DamageType.Arcane),
            ("fx_arcane_unicorn", "Arcane Unicorn", "ArcaneUnicorn.cs", DamageType.Arcane),
            ("fx_arcane_storm", "Arcane Storm", "ArcaneStorm.cs", DamageType.Arcane),
            ("fx_boss_rock", "Boss rock", "BossRock.cs", DamageType.Ember),
            ("fx_boss_mine", "Boss mine", "BossMine.cs", DamageType.Arcane),
            ("fx_croc_bomb", "Croc bomb", "CrocBomb.cs", DamageType.Nature),
            ("fx_arrow_volley", "Arrow volley", "ArrowVolley.cs", DamageType.Nature),
            ("fx_haunt_bolt", "Haunt storm bolt", "HauntBolt.cs", DamageType.Arcane),
            ("fx_pestilence", "Pestilence pool", "PestilencePool.cs", DamageType.Nature),
            ("fx_magnet", "Magnet lodestone", "Magnet.cs", DamageType.Curse),
            ("fx_garden_portal", "Garden portal", "GardenPortal.cs", DamageType.Arcane),
            // the Ring of Fire's projectile-eat sizzle, placed on the wall itself (EnemyBolt aims it at the
            // circumference on the bolt's bearing). Separate from fx_firewall so the wall's own look stays untouched.
            ("fx_firewall_eat", "Ring of Fire — bolt eaten", "EnemyBolt.cs:138", DamageType.Ember),
            ("fx_risen", "Skeleton bursts from the ground", "Enemy.cs:FinishEmerge — the moment it breaks free", DamageType.Physical),
            ("fx_lance", "Heaven's Lance (rides the tip)", "Player.cs:Lance — attached to the blade", DamageType.Holy),
            ("fx_lance_land", "Heaven's Lances — landing", "Player.cs:FinLance — centre of the volley", DamageType.Holy),
            // (FAE) FaeSkip, split into its three authorable moments. The faelight ATTACHES (layers ride it for the
            // whole flight — this is the one to hang trails/motes on); the other two are bursts fired at a point.
            ("fx_faeskip", "Fae Skip faelight (rides the orb)", "FaeSkip.cs:_Ready — attached, follows the flight", DamageType.Fae),
            ("fx_faeskip_bounce", "Fae Skip — each bounce", "FaeSkip.cs:SpawnBounceVfx — where a field drops", DamageType.Fae),
            ("fx_faeskip_nova", "Fae Skip nova (the pillar)", "FaeSkip.cs:SpawnNovaVfx — the 3rd-bounce eruption", DamageType.Fae),
            ("fx_stampede_dust", "Wild Swarm — hooves kicking dust", "Stampede.cs:SpawnDust — under and ahead of the herd", DamageType.Nature),
            ("fx_wisproad", "Wisp Road wisp (rides the lantern)", "WispRoad.cs:BuildWisp — attached, leads the whole road", DamageType.Fae),
            ("fx_fae_boomerang", "Fae primary (rides the faelight)", "FaeBoomerang.cs:_Ready — attached, out AND back", DamageType.Fae),
            ("fx_fae_guardian", "Fae guardian (rides one orb)", "FaeGuardian.cs:_Ready — attached, follows the orbit", DamageType.Fae),
            ("fx_fae_impact", "Fae impact (primary + guardians)", "Game.FaeImpact — every boomerang/guardian hit AND surface strike", DamageType.Fae),
            // (PICKUPS) the world drops. fx_magnet was already here; these three draughts and the arcane bomb were
            // not, so the only pickup you could author was the lodestone.
            ("fx_potion_speed", "Draught — swiftness", "Potion.cs (PotionKind.Speed)", DamageType.Wind),
            ("fx_potion_mana", "Draught — azure (mana)", "Potion.cs (PotionKind.Mana)", DamageType.Arcane),
            ("fx_potion_health", "Draught — crimson (health)", "Potion.cs (PotionKind.Health)", DamageType.Blood),
            ("fx_arcane_bomb", "Arcane bomb (pickup)", "ArcaneBomb.cs", DamageType.Arcane),
        };
        foreach (var (eid, elabel, esrc, ed) in ents)
        {
            var id2 = eid;
            // The BASE row spawns the REAL entity, so you can see the projectile / field you are building on.
            // Passing null here left every one of these slots showing nothing at all.
            Add(eid, elabel, esrc, ed, (at, c) => SpawnEntityPreview(id2, at, c)).Group = "Projectiles & fields";
        }

        // ---- THE WORLD ITSELF. Not a spell you cast — the things the world puts in front of you: the roaming Haunt,
        // the boss lair beacon, ritual circles, chests, the eclipse overhead. Several of these had no VFX hook at all
        // until now, so there was nothing to author against. Persistent ones ATTACH (they live and move with the
        // object); the bursts fire once.
        (string id, string label, string src, DamageType d)[] world =
        {
            ("fx_haunt",        "Haunt — the storm zone",     "Haunt.cs:Init",           DamageType.Curse),
            ("fx_boss_lair",    "Boss lair beacon",           "BossLair.cs:_Ready",      DamageType.Curse),
            ("fx_boss_vortex",  "Boss vortex",                "BossVortex.cs:Init",      DamageType.Curse),
            ("fx_ritual",       "Ritual circle",              "RitualCircle.cs:_Ready",  DamageType.Arcane),
            ("fx_chest",        "Reward chest beacon",        "Chest.cs:_Ready",         DamageType.Holy),
            ("fx_fairy",        "Fairy — the maze guide",     "Fairy.cs:_Ready",         DamageType.Frost),
            ("fx_eclipse",      "Lunar Eclipse spectacle",    "EclipseVfx.cs:_Ready",    DamageType.Lunar),
            ("fx_eclipse_burst","Eclipse kill burst",         "EclipseBurst.cs:_Ready",  DamageType.Lunar),
            ("fx_element_beam", "Re-attune element beam",     "ElementBeam.cs:Init",     DamageType.Arcane),
            ("fx_arcane_vortex","Arcane Vortex swirl",        "ArcaneVortexVfx.cs:Init", DamageType.Arcane),
            ("fx_arcane_rift",  "Arcane Blink rift",          "ArcaneRift.cs:Init",      DamageType.Arcane),
            ("fx_air_mine",     "Gale air mine",              "AirMine.cs:Init",         DamageType.Wind),
            ("fx_ember_trail",  "Wildfire dash trail",        "EmberTrail.cs:_Ready",    DamageType.Ember),
            ("fx_ember_death",  "Living Bomb death burst",    "EmberDeathBurst.cs:Init", DamageType.Ember),
        };
        foreach (var (wid, wlabel, wsrc, wd) in world)
        {
            var id3 = wid;
            Add(wid, wlabel, wsrc, wd, (at, c) => SpawnWorldPreview(id3, at, c)).Group = "World & spectacle";
        }

        // ---- LINGERING FIELDS, one slot per ELEMENT. Every field in the game is a GroundField with one of three
        // shapes recoloured by TintColor, so authoring per finisher would mean re-making the same puddle nine times.
        // One hook in Field.cs reads these, which is why 30 spawn sites are covered by 9 slots. Authored at radius 6
        // (VfxPlay.FieldNominal); the call site passes the field's real radius and the stack scales to match.
        foreach (DamageType dt in System.Enum.GetValues(typeof(DamageType)))
        {
            if (dt == DamageType.Physical) continue;   // not an element; no GroundField is ever built with it
            var d2 = dt;
            Add($"field_{dt}", $"{dt} field", "Field.cs:_Ready (GroundField)", dt,
                (at, c) => SpawnFieldPreview(d2, at)).Group = "Lingering fields";
        }

        // the ten witches' own primary and charged release — the two things fired most in any run
        (string id, string name, DamageType d)[] witches =
        {
            ("lunar", "Lunar", DamageType.Lunar), ("divine", "Divine", DamageType.Holy),
            ("crimson", "Crimson", DamageType.Blood), ("verdant", "Verdant", DamageType.Nature),
            ("gale", "Gale", DamageType.Wind), ("frost", "Frost", DamageType.Frost),
            ("forsaken", "Forsaken", DamageType.Curse), ("ember", "Ember", DamageType.Ember),
            ("arcane", "Arcane", DamageType.Arcane), ("fae", "Fae", DamageType.Fae),
        };
        foreach (var (id, name, d) in witches)
        {
            // primary + charged fire the witch's REAL bolt, aimed from where you stand. They fire as whatever witch
            // you are currently playing — swap with the `witch` console command to preview another one's.
            Add($"prim_{id}", $"{name} — primary", "Player.FireBolt(0)", d,
                (at, c) => g()?.Player?.DevFirePrimary(0f)).Group = "Witch primaries";
            Add($"chg_{id}", $"{name} — charged release", "Player.FireBolt(1) + ApplyChargedMods", d,
                (at, c) => g()?.Player?.DevFirePrimary(1f)).Group = "Witch charged";
        }
    }

    // ults carry no element metadata of their own, so map them off the witch that owns each one
    private static DamageType UltElem(Player.UltKind k) => k switch
    {
        Player.UltKind.Eclipse or Player.UltKind.LunarLight or Player.UltKind.Crescent => DamageType.Lunar,
        Player.UltKind.FaithShield or Player.UltKind.Judgement or Player.UltKind.Divinity => DamageType.Holy,
        Player.UltKind.BloodTsunami or Player.UltKind.Exsanguinate or Player.UltKind.BloodRot => DamageType.Blood,
        Player.UltKind.GroveGuardian or Player.UltKind.WildSwarm or Player.UltKind.Barkskin => DamageType.Nature,
        Player.UltKind.Cyclone or Player.UltKind.Hurricane or Player.UltKind.Stormform => DamageType.Wind,
        Player.UltKind.Blizzard or Player.UltKind.FrostElemental or Player.UltKind.DeepFreeze => DamageType.Frost,
        Player.UltKind.HexCircle or Player.UltKind.LifeDrain or Player.UltKind.LifeCurse => DamageType.Curse,
        Player.UltKind.MeteorDescent or Player.UltKind.WildfireRush or Player.UltKind.PhoenixAscend => DamageType.Ember,
        _ => DamageType.Arcane,
    };


    // Spawn the actual thing an entity slot is about, so its base row shows the real projectile/field to build on.
    // Anything with no cheap standalone spawn falls back to a marker rather than silently doing nothing.
    // the BASE row for a WORLD slot: the real thing the world puts in front of you, so you compose against it rather
    // than against nothing. A few (the Haunt, the lair, chests) are world fixtures that cannot be conjured safely
    // mid-run without side effects, so they show only your stack — noted in the lab's source line.
    private void SpawnWorldPreview(string id, Vector3 at, Color col)
    {
        var g = Game.I; if (g == null) return;
        switch (id)
        {
            case "fx_arcane_vortex": { var v = new ArcaneVortexVfx(); g.AddChild(v); v.Init(at, 5f, Replay); break; }
            case "fx_arcane_rift":   { var r = new ArcaneRift();      g.AddChild(r); r.Init(g.Player, at, 4f, 0f, 1.0f); break; }
            case "fx_air_mine":      { var m = new AirMine();         g.AddChild(m); m.Init(g.Player, at, 0f); break; }
            case "fx_ember_death":   { var b = new EmberDeathBurst(); g.AddChild(b); b.Init(at, 1, 4f, 0f); break; }
            case "fx_boss_vortex":   { var v = new BossVortex();      g.AddChild(v); v.Init(at, Replay, 0f, false); break; }
            case "fx_element_beam":  { var e = new ElementBeam();     g.AddChild(e); e.GlobalPosition = at; e.Init(col); break; }
            case "fx_eclipse_burst": { var e = new EclipseBurst();    g.AddChild(e); e.GlobalPosition = at; break; }
            case "fx_ember_trail":   { var t = new EmberTrail();      g.AddChild(t); t.GlobalPosition = at; break; }
            // no safe stand-alone preview: these are world fixtures with their own placement + gameplay state
            default: break;
        }
    }

    // the BASE row for a field slot: a real GroundField of that element, so you compose against the puddle the game
    // actually draws. Remote = true keeps it visual-only — the lab must never tick damage or healing at anyone.
    private void SpawnFieldPreview(DamageType d, Vector3 at)
    {
        var g = Game.I; if (g == null) return;
        var f = new GroundField
        {
            Type = d == DamageType.Holy ? FieldType.Heal : d == DamageType.Lunar ? FieldType.Moon : FieldType.Hex,
            DType = d, TintColor = DamageTypes.Col(d),
            Radius = 6f, Dur = Replay, Power = 0f, EnemyDmg = 0f, Remote = true,
        };
        g.AddChild(f); f.GlobalPosition = new Vector3(at.X, 0.04f, at.Z);
    }

    private void SpawnEntityPreview(string id, Vector3 at, Color col)
    {
        var g = Game.I; if (g == null) return;
        var p = g.Player;
        Vector3 fwd = p != null ? new Vector3(Mathf.Sin(p.Rotation.Y), 0f, Mathf.Cos(p.Rotation.Y)) * -1f : Vector3.Forward;
        Vector3 from = p != null ? p.GlobalPosition + Vector3.Up * 1.2f : at + Vector3.Up * 1.2f;
        switch (id)
        {
            case "fx_fireball":
            {
                var fb = new Fireball { Remote = true, Dir = fwd, Speed = 26f, BlastRadius = 4f };
                g.AddChild(fb); fb.GlobalPosition = from;
                break;
            }
            case "fx_blood_wave":
            {
                var bw = new BloodWave { Remote = true, Dir = fwd, Width = 6f, Speed = 22f, Range = 26f, Dmg = 0f };
                g.AddChild(bw); bw.GlobalPosition = from;
                break;
            }
            case "fx_arcane_unicorn": g.SpawnArcaneUnicorn(at); break;
            // the REAL bloom, tinted by the slot's element — this is the whole point of the slot, and it was falling
            // through to the marker sigil, so the effect you were judging was never actually on screen.
            // Wipe = false: the lab never kills anything.
            case "fx_arcane_nuke":    { var n = new ArcaneNuke { Tint = col, Wipe = false }; g.AddChild(n); n.GlobalPosition = at; n.Init(3.4f); break; }
            case "fx_ember_meteor":   g.SpawnEmberMeteorGhost(at, 4f, 1.2f); break;
            case "fx_moonshard":      g.SpawnMoonshard(at + Vector3.Up * 8f, 1.2f, true); break;
            case "fx_boss_rock":      g.SpawnBossRock(from, at, 0f, true); break;
            case "fx_boss_mine":      g.SpawnBossMineGhost(at, 3f, 0f); break;
            case "fx_croc_bomb":      g.SpawnCrocBombGhost(at, from, 3.5f); break;
            case "fx_pestilence":     g.SpawnPestilence(at, 4f, 0f, true, false); break;
            case "fx_holy_pulse":     { var h = new HolyPulse(); g.AddChild(h); h.GlobalPosition = at; break; }
            case "fx_faith_shield":   { var f = new FaithShield(); g.AddChild(f); f.GlobalPosition = at; break; }
            case "fx_guardian":       { var gu = new Guardian { Ghost = true }; g.AddChild(gu); gu.GlobalPosition = at; break; }
            case "fx_magnet":         { var m = new Magnet { NetId = g.NextPickupId() }; g.AddChild(m); m.GlobalPosition = at; break; }
            case "fx_crescent":
            {
                var o = new CrescentOrb { Remote = true, OrbitCenter = p, Angle = 0f };   // orbits the witch, like it does in play
                g.AddChild(o); o.GlobalPosition = at + Vector3.Up * 1.5f;
                break;
            }
            case "fx_gale_pad":       { var gp = new GalePad { NetId = g.NextPickupId(), DirYaw = 0f }; g.AddChild(gp); gp.GlobalPosition = at; break; }
            case "fx_faeskip":
            {
                // A REAL faelight on a real solved path, so the attached layers are judged against the actual arc and
                // bounce cadence. Remote = visual only: it owns no damage and drops no fields in the lab.
                var pts = new List<Vector3>(); var bnc = new List<bool>();
                FaeSkip.SolvePath(from, fwd, FaeSkip.HopLen, FaeSkip.BaseHops, pts, bnc);
                var sk = new FaeSkip { Remote = true, Pts = pts.ToArray(), Bounce = bnc.ToArray(), FieldRadius = 5f, FieldDur = 6f };
                g.AddChild(sk);
                break;
            }
            case "fx_wisproad":
            {
                // A REAL road on a real solved wander, so the attached layers are judged against the actual drift
                // speed and the road they are laying. Remote = visual only: it owns no damage and curses nobody.
                var rp = new List<Vector3>();
                WispRoad.SolvePath(from, fwd, WispRoad.BaseLength, rp);
                if (rp.Count >= 2) g.AddChild(new WispRoad { Remote = true, Pts = rp.ToArray(), MoteLife = WispRoad.BaseLength / WispRoad.MoteSpeed });
                break;
            }
            // struck against the ground so the surface-aligned rosette is actually visible in the preview
            case "fx_fae_impact":     g.FaeImpact(new Vector3(at.X, g.SurfaceHeight(at, at.Y) + 0.05f, at.Z), Vector3.Up, 1f, false); break;
            case "fx_faeskip_bounce": FaeSkip.SpawnBounceVfx(at, 5f); break;
            case "fx_faeskip_nova":   FaeSkip.SpawnNovaVfx(at, 6.5f); break;
            // pickups spawn as the REAL item so an authored stack is judged on the thing that actually lies in the
            // grass — they idle in place until something walks over them, which is exactly the preview you want
            case "fx_potion_speed":   { var q = new Potion { Kind = PotionKind.Speed,  NetId = g.NextPickupId() }; g.AddChild(q); q.GlobalPosition = at; break; }
            case "fx_potion_mana":    { var q = new Potion { Kind = PotionKind.Mana,   NetId = g.NextPickupId() }; g.AddChild(q); q.GlobalPosition = at; break; }
            case "fx_potion_health":  { var q = new Potion { Kind = PotionKind.Health, NetId = g.NextPickupId() }; g.AddChild(q); q.GlobalPosition = at; break; }
            case "fx_arcane_bomb":    { var b = new ArcaneBomb { NetId = g.NextPickupId() }; g.AddChild(b); b.GlobalPosition = at; break; }
            case "fx_fae_guardian":
            {
                // one REAL guardian orbiting you, so an attached stack is judged against the actual orbit and flap.
                // Remote = visual only: it owns no damage in the lab.
                var gb = new FaeBatch { Left = 30f };
                var go = new FaeGuardian { Caster = g.Player, Batch = gb, Slot = 0, Remote = true };
                g.AddChild(go);
                break;
            }
            case "fx_fae_boomerang":
            {
                // Remote = visual only. It still flies the real out-and-back arc, so an attached stack is judged
                // against the actual flip — which is the moment the layers have to survive.
                var bm = new FaeBoomerang { Remote = true, Caster = g.Player, Dir = fwd, Range = 18f };
                g.AddChild(bm);
                bm.GlobalPosition = from;
                break;
            }
            // these have no standalone spawn worth faking — show a marker so the slot is never silently dead
            default:
                g.SpawnGroundSigil(at, 3f, col, net: false);
                break;
        }
    }

    // ================= overlay =================
    private partial class LabUi : Control
    {
        public VfxLab Lab;
        private static readonly Color Gold = new Color(0.910f, 0.784f, 0.416f);
        private static readonly Color GoldHi = new Color(1f, 0.953f, 0.784f);
        private static readonly Color Ink = new Color(0.055f, 0.055f, 0.125f, 0.92f);
        private static readonly Color Mute = new Color(0.60f, 0.58f, 0.72f);
        private static readonly Color Live = new Color(0.55f, 1f, 0.6f);

        public override void _Draw()
        {
            if (Lab == null || !Lab.Active) return;
            var s = Lab.Cur; var c = Lab.CurComp; if (s == null || c == null) return;
            var f = ThemeDB.GetFallbackFont();
            var vp = GetViewportRect().Size;
            float u = Mathf.Max(1f, vp.Y / 1080f);

            // ---- header ----
            float hw = 640 * u, hh = 74 * u, hx = 24 * u, hy = 22 * u;
            DrawRect(new Rect2(hx, hy, hw, hh), Ink);
            DrawRect(new Rect2(hx, hy, hw, hh), Gold, false, Mathf.Max(1f, 1.5f * u));
            DrawString(f, new Vector2(hx + 14 * u, hy + 28 * u), s.Label, HorizontalAlignment.Left, -1, (int)(24 * u), GoldHi);
            DrawString(f, new Vector2(hx + hw - 150 * u, hy + 28 * u), Lab.HitMode ? "IMPACT" : "CAST",
                       HorizontalAlignment.Left, -1, (int)(20 * u), Lab.HitMode ? new Color(1f, 0.72f, 0.45f) : Live);
            DrawString(f, new Vector2(hx + 14 * u, hy + 50 * u), s.Src, HorizontalAlignment.Left, -1, (int)(13 * u), Gold);
            var gl = Lab.GroupSlots(s.Group);
            int gi = gl.IndexOf(s) + 1;
            DrawString(f, new Vector2(hx + 14 * u, hy + 68 * u),
                       $"{s.Group}  {gi}/{gl.Count}   ·   {s.Elem}   ·   [ ] slot   PgUp/PgDn group   J jump   I cast/impact",
                       HorizontalAlignment.Left, -1, (int)(12 * u), Mute);

            if (Lab.Gallery) { DrawGallery(f, vp, u); return; }
            if (Lab.Jumping) { DrawJump(f, vp, u, s); return; }
            if (Lab.Browsing && Lab.Tab == 0) DrawSceneList(f, vp, u);
            else if (Lab.Browsing && Lab.Tab == 2) DrawFxList(f, vp, u);
            else if (Lab.Browsing) DrawBrowser(f, vp, u);
            else DrawStack(f, vp, u, s, c);

            string st = Lab.StatusLine;
            if (!string.IsNullOrEmpty(st))
                DrawString(f, new Vector2(0, vp.Y - 84 * u), st, HorizontalAlignment.Center, vp.X, (int)(18 * u), GoldHi);
            if (VfxRecipe.AnyMissing)
                DrawString(f, new Vector2(0, vp.Y - 104 * u), "texture failed to load: " + VfxRecipe.LastMissing,
                           HorizontalAlignment.Center, vp.X, (int)(13 * u), new Color(1f, 0.55f, 0.4f));
        }

        // ---------- the stack you are building ----------
        private void DrawStack(Font f, Vector2 vp, float u, Slot s, Comp c)
        {
            float w = 470 * u, x = 24 * u, y = 116 * u;
            float rowh = 58 * u;   // room for the shape line
            int rows = c.Layers.Count + 1;                     // +1 for the base row
            float h = 34 * u + rows * rowh + 10 * u;
            DrawRect(new Rect2(x, y, w, h), Ink);
            DrawRect(new Rect2(x, y, w, h), Gold, false, Mathf.Max(1f, 1.5f * u));
            DrawString(f, new Vector2(x + 12 * u, y + 24 * u),
                       (Lab.HitMode ? "IMPACT STACK" : "CAST STACK") + $"  ({c.Layers.Count} layer{(c.Layers.Count == 1 ? "" : "s")})",
                       HorizontalAlignment.Left, -1, (int)(16 * u), Lab.HitMode ? new Color(1f, 0.72f, 0.45f) : Gold);

            // base row = the shipped effect
            float ry = y + 34 * u;
            bool selBase = Lab.Sel < 0;
            if (selBase) DrawRect(new Rect2(x + 4 * u, ry, w - 8 * u, rowh - 4 * u), new Color(Gold.R, Gold.G, Gold.B, 0.16f));
            string baseLabel = Lab.HitMode ? "BASE — the game's existing impact mark" : "BASE — the shipped effect";
            DrawString(f, new Vector2(x + 14 * u, ry + 20 * u),
                       (c.Keep ? "▸ [x]" : "— [ ]") + "  " + baseLabel + (c.Keep ? "" : "        HIDDEN"),
                       HorizontalAlignment.Left, -1, (int)(15 * u), c.Keep ? Live : new Color(0.42f, 0.40f, 0.50f));
            DrawString(f, new Vector2(x + 14 * u, ry + 36 * u), "C toggles it — build on top, or replace it entirely",
                       HorizontalAlignment.Left, -1, (int)(11 * u), Mute);
            // A/B compare state. Only drawn when it is actually overriding, so the normal view stays uncluttered.
            if (Lab.AbMode != VfxLab.Ab.Authored)
                DrawString(f, new Vector2(x + 14 * u, ry + 50 * u), "E · " + VfxLab.AbName(Lab.AbMode) + "  (view only, not saved)",
                           HorizontalAlignment.Left, -1, (int)(12 * u), new Color(1f, 0.72f, 0.45f));

            for (int i = 0; i < c.Layers.Count; i++)
            {
                var l = c.Layers[i];
                float ly = y + 34 * u + (i + 1) * rowh;
                bool sel = Lab.Sel == i;
                bool mute = l.Mute;
                if (sel) DrawRect(new Rect2(x + 4 * u, ly, w - 8 * u, rowh - 4 * u), new Color(Gold.R, Gold.G, Gold.B, 0.20f));
                if (mute) DrawRect(new Rect2(x + 4 * u, ly, w - 8 * u, rowh - 4 * u), new Color(0f, 0f, 0f, 0.45f));
                var tex = VfxRecipe.Tex2D(l.Tex);
                var tr = new Rect2(x + 10 * u, ly + 3 * u, 36 * u, 36 * u);
                DrawRect(tr, new Color(0.06f, 0.05f, 0.09f));
                if (l.K == VfxRecipe.Kind.Scene)
                    DrawString(f, new Vector2(tr.Position.X, tr.Position.Y + 24 * u), "SCN", HorizontalAlignment.Center, tr.Size.X, (int)(14 * u), Live);
                else if (l.K == VfxRecipe.Kind.GameFx)
                    DrawString(f, new Vector2(tr.Position.X, tr.Position.Y + 24 * u), "FX", HorizontalAlignment.Center, tr.Size.X, (int)(15 * u), Live);
                else if (tex != null) DrawTextureRect(tex, tr, false);
                DrawRect(tr, sel ? GoldHi : new Color(Gold.R, Gold.G, Gold.B, 0.5f), false, 1f);
                var nameCol = mute ? new Color(0.42f, 0.40f, 0.50f) : (sel ? GoldHi : new Color(0.85f, 0.83f, 0.9f));
                DrawString(f, new Vector2(x + 54 * u, ly + 17 * u), $"{(mute ? "—" : "▸")} {i + 1}. {l.K}  ·  {l.Name}",
                           HorizontalAlignment.Left, -1, (int)(14 * u), nameCol);
                if (mute)
                    DrawString(f, new Vector2(x + w - 62 * u, ly + 17 * u), "HIDDEN", HorizontalAlignment.Left, -1, (int)(11 * u), new Color(1f, 0.6f, 0.45f));
                else
                {
                    string badge = l.Once ? "ONCE" : "";
                    if (l.SingleShot) badge = badge.Length > 0 ? badge + " 1-SHOT" : "1-SHOT";
                    if (badge.Length > 0)
                        DrawString(f, new Vector2(x + w - 96 * u, ly + 17 * u), badge, HorizontalAlignment.Right, 88 * u, (int)(11 * u), Live);
                }
                string extra;
                if (l.K == VfxRecipe.Kind.Scene)
                    extra = $"size {l.Size:0.0}   emit {l.Life:0.00}s   delay {l.Delay:0.00}s   alpha {l.Alpha:0.00}   {OrientName(l.Orient)}" + (l.RetintAmt > 0.001f ? $"   tint {l.RetintAmt * 100f:0}%" : "") + (Mathf.Abs(l.YOff) > 0.01f ? $"   y{l.YOff:+0.0;-0.0}" : "");
                else if (l.K == VfxRecipe.Kind.GameFx)
                    extra = $"scale {l.Size / 4f:0.00}   delay {l.Delay:0.00}s   (alpha n/a — the game effect sets its own)";
                else
                {
                    string grid = (l.FlipH > 1 || l.FlipV > 1) ? $"  grid {l.FlipH}x{l.FlipV}" : "";
                    extra = $"size {l.Size:0.0}   delay {l.Delay:0.00}s   alpha {l.Alpha:0.00}{grid}";
                }
                DrawString(f, new Vector2(x + 54 * u, ly + 33 * u), extra,
                           HorizontalAlignment.Left, -1, (int)(11 * u), Mute);
                if (l.Shape != 0)
                {
                    string rowTxt = l.Shape == 2 ? $" x{l.ShapeRows} rows h{l.ShapeH:0.#}" : "";
                    DrawString(f, new Vector2(x + 54 * u, ly + 44 * u),
                               $"{ShapeName(l.Shape)}  {l.ShapeN} copies  r{l.ShapeR:0.#}{rowTxt}{(l.AutoFit ? "  auto-fit" : "")}{(l.FaceOut ? "  face-out" : "")}",
                               HorizontalAlignment.Left, -1, (int)(11 * u), new Color(0.55f, 0.85f, 1f));
                }
            }

            // replay progress
            DrawRect(new Rect2(x, y + h + 6 * u, w, 3 * u), new Color(1, 1, 1, 0.12f));
            DrawRect(new Rect2(x, y + h + 6 * u, w * Lab.ReplayFrac, 3 * u), Gold);

            Hints(f, vp, u, new[] {
                "I  switch between the CAST stack and the IMPACT stack (decals belong in impact)",
                "G  GALLERY — every effect of a kind on a flat stage, playing together",
                "WASD + mouse to fly around it (Space up, Ctrl down, Shift fast)",
                "TAB  library — 1 AUTHORED SCENES, 2 textures, 3 the game's own effects",
                "↑/↓ select    M hide/show    shift+M solo    U show all    X delete    0 clear",
                "K kind (SCENE: upright/flat/facing)   D blend add/alpha   Y height   T re-tint   L 1-shot   O play-once",
                "-/= size   / duration   ,/. delay   ;/' alpha   F grid   (shift reverses)",
                "SHAPE:  S form   ctrl+[ ] count   N radius   V height   B rows   A auto-fit   Z face-out",
                "P seed the stack   shift+P append   R replay   H " + (Lab.Paused ? "resume" : "pause") + "   Q or ESC save & exit",
            });
        }

        // key hints on their OWN plate, anchored to the bottom. They used to be bare text over the world and sat
        // right on top of the ult and XP bars.
        private void Hints(Font f, Vector2 vp, float u, string[] lines)
        {
            float lh = 17 * u, pad = 9 * u;
            float h = lines.Length * lh + pad * 2f;
            float w = vp.X * 0.72f, x = vp.X / 2f - w / 2f, y = vp.Y - h - 14 * u;
            DrawRect(new Rect2(x, y, w, h), new Color(0.04f, 0.035f, 0.075f, 0.93f));
            DrawRect(new Rect2(x, y, w, h), new Color(Gold.R, Gold.G, Gold.B, 0.55f), false, Mathf.Max(1f, 1.2f * u));
            for (int i = 0; i < lines.Length; i++)
                DrawString(f, new Vector2(x, y + pad + (i + 1) * lh - 4 * u), lines[i],
                           HorizontalAlignment.Center, w, (int)(13 * u), Mute);
        }

        // ---------- jump straight to a slot in this group ----------
        private void DrawJump(Font f, Vector2 vp, float u, Slot cur)
        {
            var list = Lab.GroupSlots(cur.Group);
            int shown = Mathf.Min(list.Count, 24);
            int first = Mathf.Clamp(Lab.JumpIdx - shown / 2, 0, Mathf.Max(0, list.Count - shown));
            float w = 520 * u, rowh = 23 * u, h = 56 * u + shown * rowh + 12 * u;
            float x = vp.X / 2f - w / 2f, y = vp.Y / 2f - h / 2f;
            DrawRect(new Rect2(x, y, w, h), Ink);
            DrawRect(new Rect2(x, y, w, h), Gold, false, Mathf.Max(1f, 1.6f * u));
            DrawString(f, new Vector2(x + 14 * u, y + 26 * u), $"{cur.Group}  —  {list.Count} slots",
                       HorizontalAlignment.Left, -1, (int)(18 * u), GoldHi);
            DrawString(f, new Vector2(x + 14 * u, y + 46 * u), "↑/↓ move   ENTER go   PgUp/PgDn change group   ESC cancel",
                       HorizontalAlignment.Left, -1, (int)(12 * u), Mute);
            for (int i = 0; i < shown; i++)
            {
                int gi2 = first + i;
                if (gi2 >= list.Count) break;
                float ry = y + 56 * u + i * rowh;
                bool sel = gi2 == Lab.JumpIdx;
                if (sel) DrawRect(new Rect2(x + 6 * u, ry, w - 12 * u, rowh - 3 * u), new Color(Gold.R, Gold.G, Gold.B, 0.22f));
                int nlayers = Lab.LayerCountFor(list[gi2].Id) + Lab.LayerCountFor(list[gi2].Id + "@hit");
                DrawString(f, new Vector2(x + 18 * u, ry + 16 * u), list[gi2].Label,
                           HorizontalAlignment.Left, -1, (int)(13 * u), sel ? GoldHi : new Color(0.85f, 0.83f, 0.9f));
                if (nlayers > 0)
                    DrawString(f, new Vector2(x + w - 90 * u, ry + 16 * u), $"{nlayers} layer{(nlayers == 1 ? "" : "s")}",
                               HorizontalAlignment.Left, -1, (int)(11 * u), Live);
            }
        }

        // ---------- the gallery: name every effect where it actually stands ----------
        private void DrawGallery(Font f, Vector2 vp, float u)
        {
            var cats = VfxGallery.Cats;
            if (cats.Count == 0) return;
            var cat = cats[Mathf.Clamp(Lab.GalCat, 0, cats.Count - 1)];
            float hw = 620 * u, hh = 66 * u, hx = vp.X / 2f - hw / 2f, hy = 20 * u;
            DrawRect(new Rect2(hx, hy, hw, hh), Ink);
            DrawRect(new Rect2(hx, hy, hw, hh), Gold, false, Mathf.Max(1f, 1.5f * u));
            DrawString(f, new Vector2(hx, hy + 28 * u), $"GALLERY  ·  {cat.Name}  ·  page {Lab.GalPage + 1}/{Lab.GalPages}  ·  {cat.Items.Count} effects",
                       HorizontalAlignment.Center, hw, (int)(22 * u), GoldHi);
            DrawString(f, new Vector2(hx, hy + 52 * u), $"category {Lab.GalCat + 1}/{cats.Count}   ·   they all replay together every few seconds",
                       HorizontalAlignment.Center, hw, (int)(12 * u), Mute);

            // project each effect's world position and label it where it stands
            // Names go ABOVE each effect on their own plate. Sitting them at the base put the text inside the burst,
            // where it was unreadable — which is the whole point of a gallery you are trying to judge from.
            var cam = GetViewport().GetCamera3D();
            if (cam != null)
                foreach (var (pos, label) in Lab.GalLabels)
                {
                    var head = pos + Vector3.Up * 5.5f;
                    if (cam.IsPositionBehind(head)) continue;
                    float d = cam.GlobalPosition.DistanceTo(pos);
                    if (d > 170f) continue;
                    var sp = cam.UnprojectPosition(head);
                    float fade = Mathf.Clamp(1.25f - d / 150f, 0.35f, 1f);
                    int fs = (int)(15 * u);
                    float tw2 = f.GetStringSize(label, HorizontalAlignment.Left, -1, fs).X;
                    var plate = new Rect2(sp.X - tw2 / 2f - 7 * u, sp.Y - fs - 3 * u, tw2 + 14 * u, fs + 8 * u);
                    DrawRect(plate, new Color(0.03f, 0.025f, 0.06f, 0.86f * fade));
                    DrawRect(plate, new Color(Gold.R, Gold.G, Gold.B, 0.75f * fade), false, Mathf.Max(1f, 1.1f * u));
                    DrawString(f, new Vector2(plate.Position.X, plate.Position.Y + fs + 1 * u), label,
                               HorizontalAlignment.Center, plate.Size.X, fs, new Color(GoldHi.R, GoldHi.G, GoldHi.B, fade));
                }

            Hints(f, vp, u, new[] {
                "WASD + mouse to walk among them (Space up, Ctrl down, Shift fast)",
                "[ ] category   PgUp/PgDn page   R replay   G or ESC back to the stack",
            });
        }

        // ---------- the packs' AUTHORED effect scenes — the real thing ----------
        private void DrawSceneList(Font f, Vector2 vp, float u)
        {
            var packs = VfxScenes.Packs;
            var list = Lab.ScenePackEntries();
            string pack = packs.Count > 0 ? packs[Mathf.Clamp(Lab.ScPack, 0, packs.Count - 1)] : "?";
            int shown = Mathf.Min(list.Count, 22);
            int first = Mathf.Clamp(Lab.ScIdx - shown / 2, 0, Mathf.Max(0, list.Count - shown));
            float w = 560 * u, rowh = 24 * u, h = 76 * u + shown * rowh + 12 * u;
            float x = vp.X / 2f - w / 2f, y = vp.Y / 2f - h / 2f;
            DrawRect(new Rect2(x, y, w, h), Ink);
            DrawRect(new Rect2(x, y, w, h), Gold, false, Mathf.Max(1f, 1.6f * u));
            DrawString(f, new Vector2(x + 14 * u, y + 26 * u), $"AUTHORED EFFECTS   [ {pack} ]   {list.Count} scenes",
                       HorizontalAlignment.Left, -1, (int)(18 * u), GoldHi);
            DrawString(f, new Vector2(x + 14 * u, y + 46 * u),
                       "the packs' own multi-emitter effects — particles, curves, decals, lights",
                       HorizontalAlignment.Left, -1, (int)(12 * u), Live);
            DrawString(f, new Vector2(x + 14 * u, y + 64 * u),
                       "1 scenes   2 textures   3 game effects      [ ] pack   ↑/↓ move   ENTER add",
                       HorizontalAlignment.Left, -1, (int)(12 * u), Mute);
            for (int i = 0; i < shown; i++)
            {
                int gi = first + i;
                if (gi >= list.Count) break;
                float ry = y + 76 * u + i * rowh;
                bool sel = gi == Lab.ScIdx;
                if (sel) DrawRect(new Rect2(x + 6 * u, ry, w - 12 * u, rowh - 3 * u), new Color(Gold.R, Gold.G, Gold.B, 0.22f));
                DrawString(f, new Vector2(x + 18 * u, ry + 17 * u), list[gi].Label,
                           HorizontalAlignment.Left, -1, (int)(14 * u), sel ? GoldHi : new Color(0.85f, 0.83f, 0.9f));
            }
        }

        // ---------- the game's OWN effects, addable as layers ----------
        private void DrawFxList(Font f, Vector2 vp, float u)
        {
            var list = VfxGameFx.All;
            float w = 460 * u, rowh = 26 * u;
            float h = 54 * u + list.Count * rowh + 12 * u;
            float x = vp.X / 2f - w / 2f, y = vp.Y / 2f - h / 2f;
            DrawRect(new Rect2(x, y, w, h), Ink);
            DrawRect(new Rect2(x, y, w, h), Gold, false, Mathf.Max(1f, 1.6f * u));
            DrawString(f, new Vector2(x + 14 * u, y + 26 * u), "GAME EFFECTS  —  layer a real effect into the stack",
                       HorizontalAlignment.Left, -1, (int)(17 * u), GoldHi);
            DrawString(f, new Vector2(x + 14 * u, y + 44 * u), "1 scenes   2 textures   3 game effects   ·   ↑/↓ move   ENTER add   TAB/ESC back",
                       HorizontalAlignment.Left, -1, (int)(12 * u), Mute);
            for (int i = 0; i < list.Count; i++)
            {
                float ry = y + 54 * u + i * rowh;
                bool sel = i == Lab.FxIdx;
                if (sel) DrawRect(new Rect2(x + 6 * u, ry, w - 12 * u, rowh - 3 * u), new Color(Gold.R, Gold.G, Gold.B, 0.22f));
                DrawString(f, new Vector2(x + 18 * u, ry + 18 * u), list[i].Label,
                           HorizontalAlignment.Left, -1, (int)(14 * u), sel ? GoldHi : new Color(0.85f, 0.83f, 0.9f));
                DrawString(f, new Vector2(x + w - 130 * u, ry + 18 * u), list[i].Id,
                           HorizontalAlignment.Left, -1, (int)(11 * u), Mute);
            }
        }

        // ---------- the whole imported library ----------
        private void DrawBrowser(Font f, Vector2 vp, float u)
        {
            var packs = VfxLib.Packs;
            var list = Lab.PackEntries();
            int pages = Mathf.Max(1, (list.Count + BPer - 1) / BPer);
            int page = Mathf.Clamp(Lab.BrowsePage, 0, pages - 1);
            string pack = packs.Count > 0 ? packs[Mathf.Clamp(Lab.BrowsePack, 0, packs.Count - 1)] : "?";

            float cell = 96 * u, gap = 8 * u;
            float gw = BCols * cell + (BCols - 1) * gap, gh = BRows * (cell + 16 * u) + (BRows - 1) * gap;
            float gx = vp.X / 2f - gw / 2f, gy = vp.Y / 2f - gh / 2f + 20 * u;

            DrawRect(new Rect2(gx - 16 * u, gy - 54 * u, gw + 32 * u, gh + 86 * u), Ink);
            DrawRect(new Rect2(gx - 16 * u, gy - 54 * u, gw + 32 * u, gh + 86 * u), Gold, false, Mathf.Max(1f, 1.6f * u));
            DrawString(f, new Vector2(gx, gy - 30 * u),
                       $"LIBRARY   [ {pack} ]   page {page + 1}/{pages}   ·   {list.Count} textures   ·   adding as {Lab.AddKind}",
                       HorizontalAlignment.Left, -1, (int)(17 * u), GoldHi);

            for (int i = 0; i < BPer; i++)
            {
                int gi = page * BPer + i;
                if (gi >= list.Count) break;
                var e = list[gi];
                float cx = gx + (i % BCols) * (cell + gap);
                float cy = gy + (i / BCols) * (cell + 16 * u + gap);
                var r = new Rect2(cx, cy, cell, cell);
                DrawRect(r, new Color(0.07f, 0.06f, 0.10f));
                var tex = VfxRecipe.Tex2D(e.Path);
                if (tex != null) DrawTextureRect(tex, new Rect2(cx + 2 * u, cy + 2 * u, cell - 4 * u, cell - 4 * u), false);
                bool sel = i == Lab.BrowseIdx;
                DrawRect(r, sel ? GoldHi : new Color(Gold.R, Gold.G, Gold.B, 0.45f), false, Mathf.Max(1f, (sel ? 3f : 1f) * u));
                if (e.IsSheet)
                {
                    var br = new Rect2(cx, cy, 40 * u, 15 * u);
                    DrawRect(br, new Color(0.05f, 0.04f, 0.09f, 0.9f));
                    DrawString(f, new Vector2(cx + 2 * u, cy + 12 * u), $"{e.FlipH}x{e.FlipV}", HorizontalAlignment.Left, -1, (int)(11 * u), Gold);
                }
                DrawString(f, new Vector2(cx, cy + cell + 12 * u), e.File.Length > 15 ? e.File.Substring(0, 15) : e.File,
                           HorizontalAlignment.Left, -1, (int)(10 * u), sel ? GoldHi : Mute);
            }

            Hints(f, vp, u, new[] {
                "←/→/↑/↓ move    ENTER add to the stack    K change the kind before adding",
                "1 authored scenes   2 textures   3 game effects   ·   [ ] pack   PgUp/PgDn page   TAB/ESC back",
            });
        }
    }
}
