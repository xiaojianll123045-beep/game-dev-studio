using Godot;
using System;
using System.Collections.Generic;
using Break = Godot.TextServer.LineBreakFlag;

// A snapshot for all matches on one control. Coordinates stay local: the caller
// owns canvas transforms and ancestor clipping. No proxy controls or tree changes.
internal sealed class TermTextLayout : IDisposable
{
    internal static string GetText(Control control) => control switch
    {
        Label l => l.Uppercase ? l.Atr(l.Text).ToUpperInvariant() : l.Atr(l.Text),
        Button b => b.Atr(b.Text),
        RichTextLabel r when !r.Threaded || r.IsFinished() => r.GetParsedText(),
        _ => string.Empty
    };

    internal static TermTextLayout Create(Control control, string text) => new(control, text);

    internal static IReadOnlyList<Rect2> Measure(Control control, string text, int start, int length)
    {
        using var layout = Create(control, text);
        return layout.Measure(start, length);
    }

    private readonly Control _control;
    private readonly string _text;
    private readonly int[] _utf16;
    private readonly TextServer _server;
    private readonly List<Line> _lines = new();
    private readonly TextParagraph _paragraph;
    private Rect2 _clip;
    private int _visible;

    private sealed class Line
    {
        internal int Start, End;
        internal float X, Y, Width, Height;
        internal Rid Rid;
        internal TextLine RichShape;
    }

    private TermTextLayout(Control control, string text)
    {
        _control = control;
        _text = text;
        _clip = new Rect2(Vector2.Zero, control.Size);
        // Godot indexes code points. Only allocate a reverse map for supplementary text.
        if (text.AsSpan().IndexOfAnyInRange((char)0xd800, (char)0xdbff) >= 0)
        {
            var offsets = new List<int>(text.Length + 1);
            for (int i = 0; i < text.Length; i++)
            {
                offsets.Add(i);
                if (char.IsSurrogatePair(text, i)) i++;
            }
            offsets.Add(text.Length);
            _utf16 = offsets.ToArray();
        }
        _visible = _utf16 == null ? text.Length : _utf16.Length - 1;
        if (_visible == 0 || !_clip.HasArea()) return;
        if (control is Label label)
        {
            _visible = Math.Min(_visible, label.GetTotalCharacterCount());
            if (label.VisibleCharacters >= 0) _visible = Math.Min(_visible, label.VisibleCharacters);
            return;
        }
        _server = TextServerManager.GetPrimaryInterface();
        if (control is Button button)
        {
            _paragraph = new TextParagraph();
            LayoutButton(button);
        }
        else if (control is RichTextLabel rich && (!rich.Threaded || rich.IsFinished()))
            LayoutRich(rich);
    }

    public void Dispose()
    {
        _paragraph?.Dispose();
        foreach (var line in _lines) line.RichShape?.Dispose();
    }

    private int Utf16(int i) => _utf16 == null ? i : _utf16[i];
    private int CodePoint(int i) => _utf16 == null ? i : Array.BinarySearch(_utf16, i);

    internal IReadOnlyList<Rect2> Measure(int start, int length)
    {
        if (start < 0 || length <= 0 || start > _text.Length - length || !_clip.HasArea())
            return Array.Empty<Rect2>();
        int from = CodePoint(start), to = CodePoint(start + length);
        if (from < 0 || from >= to || from >= _visible) return Array.Empty<Rect2>();
        to = Math.Min(to, _visible);
        var result = new List<Rect2>(2);
        if (_control is Label label)
        {
            // Same native glyph geometry as HoverHintText, restricted to this match.
            for (int i = from; i < to; i++)
            {
                var glyph = label.GetCharacterBounds(i).Intersection(_clip);
                if (!glyph.HasArea()) continue;
                if (result.Count > 0 && Adjacent(result[^1], glyph)) result[^1] = result[^1].Merge(glyph);
                else result.Add(glyph);
            }
            return result;
        }

        foreach (var line in _lines)
        {
            if (line.Start >= to) break;
            if (line.End <= from) continue;
            int a = Math.Max(from, line.Start), b = Math.Min(to, line.End);
            float scale = 1;
            if (_control is RichTextLabel rich)
            {
                // RichTextLabel exposes its actual wrapped rows, but no per-glyph bounds.
                // Shape each matched row once, calibrating to its rendered width.
                if (line.RichShape == null)
                {
                    var shape = line.RichShape = new TextLine { Direction = Direction(rich, rich.TextDirection) };
                    shape.AddString(_text[Utf16(line.Start)..Utf16(line.End)], rich.GetThemeFont("normal_font"),
                        rich.GetThemeFontSize("normal_font_size"), rich.Language);
                    line.Rid = shape.GetRid();
                }
                float width = line.RichShape.GetLineWidth();
                if (width <= 0) continue;
                scale = line.Width / width;
                a -= line.Start;
                b -= line.Start;
            }
            foreach (var span in _server.ShapedTextGetSelection(line.Rid, a, b))
            {
                var rect = new Rect2(line.X + span.X * scale, line.Y, (span.Y - span.X) * scale, line.Height);
                rect = rect.Intersection(_clip);
                if (rect.HasArea()) result.Add(rect);
            }
        }
        return result;
    }

    private static bool Adjacent(Rect2 a, Rect2 b) =>
        Mathf.Abs(a.GetCenter().Y - b.GetCenter().Y) < Math.Min(a.Size.Y, b.Size.Y) * .55f &&
        a.Position.X <= b.End.X + 1 && b.Position.X <= a.End.X + 1;

    private static TextServer.Direction Direction(Control c, Control.TextDirection direction) =>
        direction == Control.TextDirection.Inherited
            ? (c.IsLayoutRtl() ? TextServer.Direction.Rtl : TextServer.Direction.Ltr)
            : (TextServer.Direction)direction;

    private static float Align(Control c, HorizontalAlignment alignment, float space)
    {
        if (alignment == HorizontalAlignment.Center) return Mathf.Floor(space / 2);
        return (alignment == HorizontalAlignment.Right) != c.IsLayoutRtl() ? space : 0;
    }

    private void LayoutButton(Button b)
    {
        var style = b.GetThemeStylebox("normal");
        Vector2 origin = style.GetOffset(), area = b.Size - style.GetMinimumSize();
        int gap = b.GetThemeConstant("h_separation");
        bool rtl = b.IsLayoutRtl();
        void Reserve(float width, bool leading)
        {
            if (leading != rtl) origin.X += width;
            area.X -= width;
        }

        string indicator = b switch { CheckBox or CheckButton => "checked", OptionButton => "arrow", _ => null };
        if (indicator != null && b.HasThemeIcon(indicator))
            Reserve(b.GetThemeIcon(indicator).GetWidth() + gap, b is CheckBox);
        var icon = b.Icon ?? (b.HasThemeIcon("icon") ? b.GetThemeIcon("icon") : null);
        if (icon != null && icon.GetHeight() > 0 && icon.GetWidth() > 0)
        {
            var size = icon.GetSize();
            if (b.ExpandIcon) size *= Mathf.Min(area.X / size.X, area.Y / size.Y);
            int limit = b.GetThemeConstant("icon_max_width");
            if (limit > 0 && size.X > limit) size *= limit / size.X;
            if (b.IconAlignment != HorizontalAlignment.Center)
                Reserve(size.X + gap, b.IconAlignment == HorizontalAlignment.Left);
            else if (b.VerticalIconAlignment != VerticalAlignment.Center)
            {
                float h = size.Y + b.GetThemeConstant("v_separation");
                area.Y -= h;
                if (b.VerticalIconAlignment == VerticalAlignment.Top) origin.Y += h;
            }
        }
        if (area.X <= 0 || area.Y <= 0) return;
        _clip = _clip.Intersection(new Rect2(origin, area));
        _paragraph.Direction = Direction(b, b.TextDirection);
        _paragraph.Alignment = b.Alignment;
        _paragraph.LineSpacing = b.GetThemeConstant("line_spacing");
        _paragraph.TextOverrunBehavior = b.TextOverrunBehavior;
        _paragraph.Width = area.X;
        _paragraph.BreakFlags = Break.Mandatory | b.AutowrapTrimFlags | (b.AutowrapMode switch
        {
            TextServer.AutowrapMode.Arbitrary => Break.GraphemeBound,
            TextServer.AutowrapMode.Word => Break.WordBound,
            TextServer.AutowrapMode.WordSmart => Break.WordBound | Break.Adaptive,
            _ => Break.None
        });
        _paragraph.AddString(_text, b.GetThemeFont("font"), b.GetThemeFontSize("font_size"), b.Language);
        float y = origin.Y + Mathf.Floor((area.Y - _paragraph.GetSize().Y) / 2);
        int count = _paragraph.GetLineCount();
        for (int i = 0; i < count; i++)
        {
            var range = _paragraph.GetLineRange(i);
            var size = _paragraph.GetLineSize(i);
            _lines.Add(new Line { Start = range.X, End = range.Y, Rid = _paragraph.GetLineRid(i),
                X = origin.X + Align(b, b.Alignment, area.X - size.X), Y = y, Width = size.X, Height = size.Y });
            y += size.Y + _paragraph.LineSpacing;
        }
    }

    private void LayoutRich(RichTextLabel r)
    {
        int count = r.GetLineCount();
        if (count <= 0) return;
        var bar = r.GetVScrollBar();
        var style = r.GetThemeStylebox("normal");
        Vector2 origin = style.GetOffset(), area = r.Size - style.GetMinimumSize();
        if (bar.Visible)
        {
            area.X -= bar.Size.X;
            if (r.IsLayoutRtl()) origin.X += bar.Size.X;
        }
        if (area.X <= 0 || area.Y <= 0) return;
        _clip = _clip.Intersection(new Rect2(origin, area));
        float extra = Math.Max(0, area.Y - r.GetContentHeight());
        float top = origin.Y - (float)bar.Value - r.GetLineOffset(0);
        if (r.VerticalAlignment == VerticalAlignment.Center) top += Mathf.Floor(extra / 2);
        if (r.VerticalAlignment == VerticalAlignment.Bottom) top += extra;
        float spacing = r.VerticalAlignment == VerticalAlignment.Fill && count > 1 ? extra / (count - 1) : 0;
        if (r.VisibleCharacters >= 0) _visible = Math.Min(_visible, r.VisibleCharacters);
        for (int i = 0; i < count; i++)
        {
            float y = top + r.GetLineOffset(i) + spacing * i;
            if (y >= _clip.End.Y) break;
            float h = r.GetLineHeight(i);
            if (y + h <= _clip.Position.Y) continue;
            var range = r.GetLineRange(i);
            int start = range.X, end = Math.Min(range.Y, _visible);
            if (start < 0 || end <= start) continue;
            while (end > start && _text[Utf16(end - 1)] is '\n' or '\r') end--;
            float width = r.GetLineWidth(i);
            if (end <= start || width <= 0) continue;
            _lines.Add(new Line { Start = start, End = end, Width = width, Height = h,
                X = origin.X + Align(r, r.HorizontalAlignment, area.X - width), Y = y });
        }
    }
}
