using Godot;

// PerfHud.cs — an on-screen frame-time breakdown, so performance work is MEASURED instead of guessed at.
//
// FPS alone tells you almost nothing: 90fps could be a GPU wall or a CPU wall, and the fix is opposite in each case.
// What matters is which of the two is longer. Godot exposes real per-viewport GPU and CPU render times, so this
// reads those directly rather than inferring from the frame delta:
//   GPU ms  — the graphics card drawing the frame. Fill-rate, MSAA, SSIL, shadows, particle overdraw live here.
//   CPU ms  — the render thread preparing it. Draw-call count, culling and object count live here.
//   Frame   — total wall time, including our own _Process work in C#.
// Whichever of GPU/CPU is closest to the frame budget is what to attack; the other has headroom to spend.
//
// Toggle with the `perf` dev command. Costs nothing while hidden.
public partial class PerfHud : Control
{
    public static PerfHud I;

    private Font _font;
    private float _acc = 0f;
    private double _gpu, _cpu, _frame;
    private double _gpuPeak, _framePeak;
    private float _peakHold = 0f;
    private int _draws, _objs;
    private bool _measuring = false;

    public override void _Ready()
    {
        I = this;
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.TopRight);
        _font = ThemeDB.FallbackFont;
        ZIndex = 200;
    }

    public void Toggle()
    {
        Visible = !Visible;
        if (Visible) Measure(true);
        else { Measure(false); _gpuPeak = _framePeak = 0; }
    }

    // per-viewport GPU/CPU timing is opt-in: it costs a little to collect, so only run it while the overlay is up
    private void Measure(bool on)
    {
        var vp = GetViewport(); if (vp == null) return;
        RenderingServer.ViewportSetMeasureRenderTime(vp.GetViewportRid(), on);
        _measuring = on;
    }

    public override void _Process(double delta)
    {
        if (!Visible) return;
        if (!_measuring) Measure(true);

        var vp = GetViewport();
        if (vp != null)
        {
            var rid = vp.GetViewportRid();
            _gpu = RenderingServer.ViewportGetMeasuredRenderTimeGpu(rid);
            _cpu = RenderingServer.ViewportGetMeasuredRenderTimeCpu(rid);
        }
        _frame = delta * 1000.0;

        // hold the worst of the last 2s — an average hides exactly the spikes that read as stutter
        _peakHold -= (float)delta;
        if (_peakHold <= 0f) { _peakHold = 2f; _gpuPeak = _gpu; _framePeak = _frame; }
        else { if (_gpu > _gpuPeak) _gpuPeak = _gpu; if (_frame > _framePeak) _framePeak = _frame; }

        _acc += (float)delta;
        if (_acc >= 0.25f)
        {
            _acc = 0f;
            _draws = (int)Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame);
            _objs = (int)Performance.GetMonitor(Performance.Monitor.RenderTotalObjectsInFrame);
        }
        QueueRedraw();
    }

    public override void _Draw()
    {
        var g = Game.I;
        float fps = (float)Engine.GetFramesPerSecond();
        int target = g != null && g.MaxFps > 0 ? g.MaxFps : 120;
        float budget = 1000f / Mathf.Max(1, target);

        const float w = 300f, h = 150f;
        float x = GetViewportRect().Size.X - w - 16f, y = 16f;
        DrawRect(new Rect2(x, y, w, h), new Color(0, 0, 0, 0.62f));

        var white = new Color(1, 1, 1);
        var mute = new Color(0.68f, 0.72f, 0.78f);
        // the bound is whichever side is closest to the budget — that is the one worth attacking
        bool gpuBound = _gpu >= _cpu;
        var hot = new Color(1f, 0.45f, 0.35f);
        var ok = new Color(0.55f, 0.95f, 0.6f);

        float ly = y + 22f;
        void Line(string s, Color c, int size = 14) { DrawString(_font, new Vector2(x + 12f, ly), s, HorizontalAlignment.Left, -1, size, c); ly += size + 5f; }

        Line($"{fps:0} FPS      budget {budget:0.0} ms @ {target}", fps >= target * 0.95f ? ok : hot, 16);
        Line($"GPU   {_gpu:0.00} ms   (peak {_gpuPeak:0.00})", _gpu > budget ? hot : white);
        Line($"CPU   {_cpu:0.00} ms", _cpu > budget ? hot : white);
        Line($"frame {_frame:0.00} ms   (peak {_framePeak:0.00})", _frame > budget ? hot : white);
        Line($"draw calls {_draws}    objects {_objs}", mute, 12);
        Line(gpuBound ? "GPU-BOUND — cut MSAA / SSIL / render scale" : "CPU-BOUND — cut draw calls / enemy count", gpuBound ? hot : mute, 12);
        if (g != null)
            Line($"msaa {Game.MsaaNames[Mathf.Clamp(g.Msaa, 0, 3)]}  ssil {(g.GfxSsil ? "on" : "off")}  scale {Mathf.RoundToInt(g.RenderScale * 100)}%", mute, 12);
    }
}
