using System;
using System.Globalization;
using System.Linq;
using Godot;

internal sealed partial class EconomyFinanceTrend : Control
{
    // Value is in the same display units as Reading (e.g. 3.2 for 3.2%).
    internal readonly record struct Sample(int Month, string Date, decimal? Value, string Reading);
    internal readonly record struct Axis(decimal Low, decimal High, decimal Step)
    {
        internal static Axis For(decimal low, decimal high, bool normalized, int digits)
        {
            if (normalized) return new(0, 1, .25m);
            decimal quantum = 1;
            for (int i = 0; i < digits; i++) quantum /= 10;
            if (low == high)
            {
                decimal padding = Math.Max(2 * quantum, Math.Abs(low) / 20);
                low -= padding;
                high += padding;
            }
            decimal target = Math.Max(quantum, (high - low) / 4);
            decimal magnitude = quantum;
            while (magnitude <= target / 10) magnitude *= 10;
            decimal step = magnitude;
            if (target > magnitude) step = magnitude * (target <= 2 * magnitude ? 2 : target <= 5 * magnitude ? 5 : 10);
            return new(decimal.Floor(low / step) * step, decimal.Ceiling(high / step) * step, step);
        }
    }

    private Sample[] _samples = [];
    private Axis _axis;
    private CultureInfo _culture;

    public EconomyFinanceTrend()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        FocusMode = FocusModeEnum.Accessibility;
        ClipContents = true;
        CustomMinimumSize = new(0, 15 * UiTheme.Size("caption"));
    }

    internal void SetHistory(Sample[] history, string area, string indicator, string unit, bool normalized, int digits, CultureInfo culture)
    {
        _samples = history;
        _culture = culture;
        var values = history.Where(s => s.Value.HasValue).Select(s => s.Value.Value).ToArray();
        Visible = history.Length > 1 && values.Length > 0;
        if (!Visible) return;
        _axis = Axis.For(values.Min(), values.Max(), normalized, digits);
        AccessibilityName = string.Join(" · ", Loc.Tr("economy_finance.monthly_trend"), area, indicator, unit);
        AccessibilityDescription = string.Join("\n", history.Select(s => s.Date + "  " +
            (s.Reading ?? Loc.Tr("economy_finance.unobserved"))));
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (!Visible || _samples.Length < 2) return;
        var first = _samples[0];
        var last = _samples[^1];
        var font = UiTheme.Body;
        int caption = UiTheme.Size("caption");
        int gap = UiTheme.Metric("gap_card");
        float height = font.GetHeight(caption);
        float ascent = font.GetAscent(caption);
        float Width(string text) => font.GetStringSize(text, fontSize: caption).X;
        string Tick(decimal value) => value.ToString("#,0.############################", _culture);
        float labelWidth = 0;
        for (decimal tick = _axis.Low; tick <= _axis.High; tick += _axis.Step)
            labelWidth = Math.Max(labelWidth, Width(Tick(tick)));
        float dateWidth = _samples.Max(s => Width(s.Date));
        float left = Math.Max(dateWidth / 2, labelWidth + gap);
        float right = Size.X - dateWidth / 2 - 1;
        float top = height / 2 + 1;
        float bottom = Size.Y - height - gap - 2;
        if (right <= left || bottom <= top) return;

        var rule = UiTheme.Color("rule");
        var ink = WorkspaceUi.Accent;
        void Label(string text, float x, float baseline) =>
            DrawString(font, new(x, baseline), text, fontSize: caption, modulate: WorkspaceUi.Muted);
        float X(int month) => Mathf.Lerp(left, right, (float)(month - first.Month) / (last.Month - first.Month));
        float Y(decimal value) => Mathf.Lerp(bottom, top, (float)((value - _axis.Low) / (_axis.High - _axis.Low)));

        for (decimal tick = _axis.Low; tick <= _axis.High; tick += _axis.Step)
        {
            float y = Y(tick);
            string text = Tick(tick);
            Label(text, left - gap - Width(text), y + ascent - height / 2);
            DrawLine(new(left, y), new(right, y), tick == 0 ? rule : rule.Lerp(WorkspaceUi.Paper, .5f));
        }
        Sample? previous = null;
        foreach (var sample in _samples)
        {
            // A missing calendar month and an unpublished value both interrupt the line.
            if (sample.Value is decimal value && previous is { Value: decimal prior } p && p.Month + 1 == sample.Month)
                DrawLine(new(X(p.Month), Y(prior)), new(X(sample.Month), Y(value)), ink, 2, true);
            previous = sample;
        }
        foreach (var sample in _samples)
        {
            if (sample.Value is not decimal value) continue;
            var point = new Vector2(X(sample.Month), Y(value));
            bool selected = sample.Month == last.Month;
            if (selected) DrawCircle(point, 6, WorkspaceUi.Paper, antialiased: true);
            DrawCircle(point, selected ? 4.5f : 3, ink, antialiased: true);
            if (!selected) DrawCircle(point, 1.5f, WorkspaceUi.Paper, antialiased: true);
        }
        float baseline = bottom + gap + ascent;
        var middle = _samples[_samples.Length / 2];
        foreach (var sample in _samples)
        {
            float x = X(sample.Month);
            DrawLine(new(x, bottom + 2), new(x, bottom + 5), rule);
            bool roomForMiddle = x - left > dateWidth + gap && right - x > dateWidth + gap;
            if (sample.Month == first.Month || sample.Month == last.Month || (sample.Month == middle.Month && roomForMiddle))
                Label(sample.Date, x - Width(sample.Date) / 2, baseline);
        }
    }
}
