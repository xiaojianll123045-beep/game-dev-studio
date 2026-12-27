using Godot;
using System.Collections.Generic;

// Label owns shaping and layout. The decoration never participates in minimum size.
internal partial class HoverHintText : Label
{
    private readonly List<Rect2> _lines = new(2);
    private bool _hovered, _dirty = true;
    private (string Text, Vector2 Size, HorizontalAlignment H, VerticalAlignment V, bool Rtl,
        int Skipped, int Max, int Visible, TextServer.AutowrapMode Wrap, string Language) _layout;

    internal void SetHint(string hint)
    {
        bool enabled = !string.IsNullOrWhiteSpace(hint);
        TooltipText = AccessibilityDescription = enabled ? hint : "";
        MouseFilter = enabled ? MouseFilterEnum.Pass : MouseFilterEnum.Ignore;
        MouseDefaultCursorShape = enabled ? CursorShape.Help : CursorShape.Arrow;
        QueueRedraw();
    }

    public override void _Ready()
    {
        MouseEntered += () => SetHover(true);
        MouseExited += () => SetHover(false);
        ThemeChanged += InvalidateLines;
        MinimumSizeChanged += InvalidateLines;
    }

    internal void SetHover(bool active)
    {
        if (_hovered == active) return;
        _hovered = active;
        QueueRedraw();
    }

    private void InvalidateLines() { _dirty = true; QueueRedraw(); }

    public override Control _MakeCustomTooltip(string text) => WorkspaceUi.CreateHintTooltip(this, text);

    public override void _Draw()
    {
        if (string.IsNullOrEmpty(TooltipText) || Size.X < 2 || Size.Y < 2) return;
        var layout = (Text, Size, HorizontalAlignment, VerticalAlignment, IsLayoutRtl(),
            LinesSkipped, MaxLinesVisible, VisibleCharacters, AutowrapMode, Language);
        if (_dirty || _layout != layout)
        {
            _layout = layout;
            _dirty = false;
            _lines.Clear();
            var clip = new Rect2(Vector2.Zero, Size);
            int count = GetTotalCharacterCount();
            for (int i = 0; i < count; i++)
            {
                // Character bounds already include BiDi, alignment, wrapping and composite glyphs.
                var glyph = GetCharacterBounds(i).Intersection(clip);
                if (!glyph.HasArea()) continue;
                if (_lines.Count > 0 && Mathf.Abs(_lines[^1].GetCenter().Y - glyph.GetCenter().Y) < glyph.Size.Y * .55f)
                    _lines[^1] = _lines[^1].Merge(glyph);
                else _lines.Add(glyph);
            }
        }
        DrawLines(this, _lines, _hovered);
    }

    internal static void DrawLines(Control owner, List<Rect2> lines, bool hovered)
    {
        float em = owner.GetThemeFontSize(owner is RichTextLabel ? "normal_font_size" : "font_size");
        float width = Mathf.Clamp(em / 15f, 1, 1.5f);
        var ink = hovered ? new Color("23776d") : new Color("567d76b8");
        var fg = owner.GetThemeColor(owner is RichTextLabel ? "default_color" : "font_color");
        if (fg.R * .213f + fg.G * .715f + fg.B * .072f > .55f)
            ink = hovered ? new Color("d4fff1") : new Color("abd9cad0");
        foreach (var line in lines)
        {
            float y = Mathf.Min(owner.Size.Y - width * .5f, Mathf.Floor(line.End.Y - width) + .5f);
            if (line.Size.X > 1) owner.DrawDashedLine(new(line.Position.X, y), new(line.End.X, y), ink,
                width, Mathf.Clamp(em * .21f, 2.5f, 4.5f), true, true);
        }
    }
}
