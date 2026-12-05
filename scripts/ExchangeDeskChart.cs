using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    private bool _exchangeHourly;
    private readonly int[] _exchangeRanges = new int[2];
    private void ExchangeCandles(VBoxContainer page, ExchangeModel exchange, int id)
    {
        var mode = new OptionButton { Name = "ExchangeChartPeriod" };
        var range = new OptionButton { Name = "ExchangeChartRange" };
        StyleBusinessPicker(mode); StyleBusinessPicker(range);
        mode.AddItem(BusinessText("日 K 线", "Daily candles"));
        mode.AddItem(BusinessText("小时 K 线", "Hourly candles"));
        mode.Select(_exchangeHourly ? 1 : 0);
        var toolbar = new HFlowContainer();
        toolbar.AddThemeConstantOverride("h_separation", 8);
        page.AddChild(toolbar);
        toolbar.AddChild(mode);
        toolbar.AddChild(range);
        var plot = new Control
        {
            Name = "ExchangeCandles",
            CustomMinimumSize = new Vector2(0, 185),
            FocusMode = Control.FocusModeEnum.All,
            MouseDefaultCursorShape = Control.CursorShape.Cross,
            TooltipText = BusinessText("点击查看，方向键切换蜡烛", "Click to inspect a candle, use arrow keys to step")
        };
        page.AddChild(plot);
        var detail = BusinessLabel(page, "", ""); detail.Name = "ExchangeCandleDetail";
        int selectedDay = 0, selectedHour = -1, selected = 0;
        ExchangeCandle[] bars = Array.Empty<ExchangeCandle>();
        void Inspect()
        {
            if (bars.Length == 0) { detail.Text = BusinessText("尚无已发布行情。", "No published bars."); return; }
            var b = bars[selected];
            string stamp = $"D{b.Day}" + (b.Hour >= 0 ? $" {b.Hour:00}:00" : "");
            detail.Text = stamp + BusinessText($"   开 {XPrice(b.Open)}    高 {XPrice(b.High)}    低 {XPrice(b.Low)}    收 {XPrice(b.Close)}    量 {b.Volume:N0}",
                Loc.InlineFormat($"   O {XPrice(b.Open)}    H {XPrice(b.High)}    L {XPrice(b.Low)}    C {XPrice(b.Close)}    Vol {b.Volume:N0}"));
        }
        void Refresh()
        {
            int[] sizes = _exchangeHourly ? ExchangeModel.HourRanges : ExchangeModel.DayRanges;
            bars = exchange.Chart(id, _exchangeHourly, sizes[_exchangeRanges[_exchangeHourly ? 1 : 0]]);
            int position = Array.FindIndex(bars, b => b.Day == selectedDay && b.Hour == selectedHour);
            selected = position < 0 ? Math.Max(0, bars.Length - 1) : position;
            Inspect(); plot.QueueRedraw();
        }
        void SetRanges()
        {
            range.Clear();
            foreach (int n in _exchangeHourly ? ExchangeModel.HourRanges : ExchangeModel.DayRanges)
                range.AddItem(_exchangeHourly ? BusinessText($"{n} 根", Loc.InlineFormat($"{n} bars")) : BusinessText($"{n} 日", Loc.InlineFormat($"{n} days")));
            range.Select(_exchangeRanges[_exchangeHourly ? 1 : 0]);
        }
        mode.ItemSelected += index => { _exchangeHourly = index == 1; selectedDay = 0; SetRanges(); Refresh(); };
        range.ItemSelected += index => { _exchangeRanges[_exchangeHourly ? 1 : 0] = (int)index; selectedDay = 0; Refresh(); };
        plot.GuiInput += input =>
        {
            if (bars.Length == 0) return;
            int index;
            if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } click)
            {
                index = (int)((click.Position.X - 4) / Math.Max(1, plot.Size.X - 68) * bars.Length); plot.GrabFocus();
            }
            else if (input is InputEventKey { Pressed: true } key && (key.Keycode == Key.Left || key.Keycode == Key.Right))
            {
                index = selected + (key.Keycode == Key.Left ? -1 : 1);
            }
            else return;
            selected = Math.Clamp(index, 0, bars.Length - 1);
            selectedDay = selected == bars.Length - 1 ? 0 : bars[selected].Day; selectedHour = bars[selected].Hour;
            Inspect(); plot.QueueRedraw(); plot.AcceptEvent();
        };
        plot.Draw += () => DrawExchangeCandles(plot, bars, selected);
        SetRanges(); Refresh(); BusinessDaily(Refresh);
    }
    private static void DrawExchangeCandles(Control plot, ExchangeCandle[] bars, int selected)
    {
        var size = plot.Size;
        plot.DrawRect(new Rect2(Vector2.Zero, size), new Color("faf9f4"));
        if (bars.Length == 0 || size.X < 100) return;
        float left = 4, width = size.X - 68, top = 10, priceHeight = size.Y * .58f;
        float volumeTop = top + priceHeight + 15, bottom = size.Y - 7, step = width / bars.Length;
        int high = bars.Max(b => b.High), low = bars.Min(b => b.Low), peak = Math.Max(1, bars.Max(b => b.Volume));
        float Y(int price) => high == low ? top + priceHeight / 2 : top + priceHeight * (high - price) / (high - low);
        var grid = new Color("d1d8ce"); var ink = new Color("435650");
        void Guide(float y, string label)
        {
            plot.DrawLine(new(left, y), new(left + width, y), grid);
            plot.DrawString(ThemeDB.FallbackFont, new(left + width + 3, Math.Clamp(y + 4, 12, size.Y - 2)), label, HorizontalAlignment.Left, -1, 11, ink);
        }
        Guide(top, (high / 100m).ToString("0.00")); Guide(top + priceHeight, (low / 100m).ToString("0.00")); Guide(volumeTop, $"{peak / 1000m:0.#}k");
        float body = Math.Clamp(step * .70f, 1, 20);
        for (int index = 0; index < bars.Length; index++)
        {
            var b = bars[index]; float x = left + (index + .5f) * step;
            var color = b.Close > b.Open ? new Color("b34631") : b.Close < b.Open ? new Color("267565") : ink;
            if (index == selected) plot.DrawLine(new(x, top), new(x, bottom), new Color("a1aaa1"));
            plot.DrawLine(new(x, Y(b.High)), new(x, Y(b.Low)), color, 1);
            float yOpen = Y(b.Open), yClose = Y(b.Close);
            plot.DrawRect(new Rect2(x - body / 2, Math.Min(yOpen, yClose), body, Math.Max(1, Math.Abs(yOpen - yClose))), color);
            float volumeHeight = (bottom - volumeTop) * b.Volume / peak;
            plot.DrawRect(new Rect2(x - body / 2, bottom - volumeHeight, body, volumeHeight), new Color(color, .72f));
        }
    }
}
