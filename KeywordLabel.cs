using Godot;
using System.Collections.Generic;

// KeywordLabel — a wrapped text Control that lights up registered keywords and defines them on hover.
//
// WHY THIS EXISTS SEPARATELY FROM HUD. Hud already does this, and does it well (Hud.LayoutKeywordRuns /
// DrawKeywordText), but it is immediate-mode drawing inside one enormous _Draw, keyed off Hud's own private
// _kwHover/_kwMouse state and its own fonts. CharSelect is a node-based Control tree — Labels in VBoxes — so it
// cannot call into that. Rather than duplicate the matcher a third time somewhere else later, this is a real
// reusable node: drop it anywhere in a Control tree and keywords work.
//
// THE MATCH RULE IS COPIED EXACTLY from Hud, and must stay that way: exact name, case-sensitive, on word boundaries,
// longest-run-first so "Living Bomb" beats a bare "Living". Capitalisation is the author's opt-in — that is what
// stops ordinary prose lighting up — with one trailing 's' allowed so a card can write "Shatters" and "Flings".
public partial class KeywordLabel : Control
{
    public string Text = "";
    public Color BaseCol = new Color(0.78f, 0.76f, 0.86f);
    public int FontSize = 14;
    public Font TextFont;

    private readonly List<(string text, Vector2 pos, float w, StatusDef kw)> _runs = new();
    private StatusDef _hover;
    private float _height;

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Stop;   // needed for the hover; it never consumes clicks
        TextFont ??= ThemeDB.FallbackFont;
    }

    private static string Bare(string w) => w.TrimEnd('.', ',', ';', ':', '!', '?', ')').TrimStart('(');

    private void Layout(float maxW)
    {
        _runs.Clear();
        var f = TextFont ?? ThemeDB.FallbackFont;
        float lineH = FontSize * 1.35f, spaceW = f.GetStringSize(" ", HorizontalAlignment.Left, -1, FontSize).X;
        var words = Text.Split(' ');
        float x = 0f, y = 0f;
        for (int i = 0; i < words.Length; i++)
        {
            StatusDef kw = null; int span = 1;
            for (int n = Mathf.Min(3, words.Length - i); n >= 1 && kw == null; n--)
            {
                string joined = Bare(string.Join(" ", words, i, n));
                var hit = StatusReg.ByName(joined);
                if (hit != null && joined == hit.Name) { kw = hit; span = n; }
                else if (joined.Length > 3 && joined.EndsWith("s"))
                {
                    string sing = joined.Substring(0, joined.Length - 1);
                    var h2 = StatusReg.ByName(sing);
                    if (h2 != null && sing == h2.Name) { kw = h2; span = n; }
                }
            }
            string tok = string.Join(" ", words, i, span);
            float w = f.GetStringSize(tok, HorizontalAlignment.Left, -1, FontSize).X;
            if (x > 0.01f && x + w > maxW) { x = 0f; y += lineH; }
            _runs.Add((tok, new Vector2(x, y), w, kw));
            x += w + spaceW;
            i += span - 1;
        }
        _height = y + lineH;
    }

    public override void _Draw()
    {
        float maxW = Mathf.Max(40f, Size.X);
        Layout(maxW);
        // The node has to reserve its own height or the VBox above it overlaps the next row. Layout is cheap (a few
        // dozen words) and runs on draw, so this stays correct when the panel is resized.
        if (Mathf.Abs(CustomMinimumSize.Y - _height) > 0.5f) CustomMinimumSize = new Vector2(0, _height);

        var f = TextFont ?? ThemeDB.FallbackFont;
        var mouse = GetLocalMousePosition();
        _hover = null;
        foreach (var (text, pos, w, kw) in _runs)
        {
            var at = new Vector2(pos.X, pos.Y + FontSize);
            if (kw == null) { DrawString(f, at, text, HorizontalAlignment.Left, -1, FontSize, BaseCol); continue; }
            var kc = DamageTypes.Col(kw.Col);
            var box = new Rect2(pos.X - 2f, pos.Y, w + 4f, FontSize * 1.25f);
            bool on = box.HasPoint(mouse);
            if (on) _hover = kw;
            // A keyword reads as a keyword through COLOUR and a faint underline, not a box — a boxed word in running
            // prose reads as a button and invites a click that does nothing.
            DrawString(f, at, text, HorizontalAlignment.Left, -1, FontSize, on ? kc.Lerp(Colors.White, 0.35f) : kc);
            DrawLine(new Vector2(pos.X, pos.Y + FontSize * 1.12f), new Vector2(pos.X + w, pos.Y + FontSize * 1.12f),
                     new Color(kc.R, kc.G, kc.B, on ? 0.9f : 0.4f), 1f);
        }
        if (_hover != null) DrawTip(f, mouse, _hover);
    }

    private void DrawTip(Font f, Vector2 at, StatusDef kw)
    {
        string title = kw.Glyph + "  " + kw.Name;
        string body = kw.Define != null ? kw.Define() : "";
        float w = 320f, pad = 10f;
        int bs = Mathf.Max(11, FontSize - 2);
        // measure the wrapped body so the panel fits it rather than clipping
        var words = body.Split(' ');
        float x = 0f, lines = 1f, sw = f.GetStringSize(" ", HorizontalAlignment.Left, -1, bs).X;
        foreach (var wd in words)
        {
            float ww = f.GetStringSize(wd, HorizontalAlignment.Left, -1, bs).X;
            if (x > 0.01f && x + ww > w - pad * 2f) { x = 0f; lines++; }
            x += ww + sw;
        }
        float h = pad * 2f + FontSize + 6f + lines * (bs * 1.3f);
        var p = at + new Vector2(14f, 16f);
        // keep it inside the control's own rect so it cannot hang off the panel edge
        if (p.X + w > Size.X) p.X = Mathf.Max(0f, Size.X - w);
        var kc = DamageTypes.Col(kw.Col);
        DrawRect(new Rect2(p, new Vector2(w, h)), new Color(0.05f, 0.04f, 0.09f, 0.97f));
        DrawRect(new Rect2(p, new Vector2(w, h)), new Color(kc.R, kc.G, kc.B, 0.85f), false, 1.5f);
        DrawString(f, p + new Vector2(pad, pad + FontSize), title, HorizontalAlignment.Left, -1, FontSize, kc);
        DrawMultilineString(f, p + new Vector2(pad, pad + FontSize + 6f + bs), body, HorizontalAlignment.Left,
                            w - pad * 2f, bs, (int)lines + 1, new Color(0.80f, 0.78f, 0.88f));
    }

    public override void _Process(double delta) { QueueRedraw(); }   // hover is per-frame; the layout is trivial
}
