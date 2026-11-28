using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

// One market print. The daily archive is persisted as compact numeric rows.
[JsonConverter(typeof(ExchangeCandleConverter))]
internal readonly record struct ExchangeCandle(int Day, int Hour, int Open, int High, int Low, int Close, int Volume);
internal sealed class ExchangeCandleConverter : JsonConverter<ExchangeCandle>
{
    public override ExchangeCandle Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException("Expected daily OHLCV row");
        Span<int> values = stackalloc int[6];
        for (int i = 0; i < values.Length; i++)
        {
            if (!reader.Read() || reader.TokenType != JsonTokenType.Number || !reader.TryGetInt32(out values[i])) throw new JsonException("Invalid daily OHLCV field");
        }
        if (!reader.Read() || reader.TokenType != JsonTokenType.EndArray) throw new JsonException("Invalid daily OHLCV length");
        return new(values[0], -1, values[1], values[2], values[3], values[4], values[5]);
    }
    public override void Write(Utf8JsonWriter writer, ExchangeCandle candle, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        writer.WriteNumberValue(candle.Day); writer.WriteNumberValue(candle.Open); writer.WriteNumberValue(candle.High);
        writer.WriteNumberValue(candle.Low); writer.WriteNumberValue(candle.Close); writer.WriteNumberValue(candle.Volume);
        writer.WriteEndArray();
    }
}
// Sparse per-hour player prints. The baseline remains the input for pricing and risk.
internal sealed class ExchangeExecution
{
    public int Shares, High, Low, Auction, Last;
}
internal sealed partial class ExchangeModel
{
    internal const int FirstHour = 9, LastHour = 15, MaxHistory = 260;
    internal static readonly int[] DayRanges = { 15, 60, 120, 260 }, HourRanges = { 14, 35, 70, 140 };
    private int _sessionHour = LastHour;
    // Mirrors StockExchange.baselineHour: adjacent bars share a boundary price and the
    // closing print completes the daily high, low, close and unused volume exactly.
    private ExchangeCandle[] BaselineHours(int id, ExchangeCandle daily)
    {
        int salt = Stocks[id].Salt, open = daily.Open, remaining = daily.Volume;
        var bars = new ExchangeCandle[LastHour - FirstHour + 1];
        int radius = Math.Max(1, daily.Open / 140);
        int top = Math.Min(daily.High, daily.Open + radius), bottom = Math.Max(daily.Low, daily.Open - radius);
        for (int hour = FirstHour; hour <= LastHour; hour++)
        {
            int move = Mix(daily.Day, salt * 128 + hour) % 2001 - 1000;
            int close = daily.Open + move * (move >= 0 ? top - daily.Open : daily.Open - bottom) / 1000;
            int wick = Mix(daily.Day, salt * 128 + hour + 20) % (1 + radius / 3);
            int high = Math.Min(top, Math.Max(open, close) + wick), low = Math.Max(bottom, Math.Min(open, close) - wick);
            int weight = 700 + Mix(daily.Day, salt * 128 + hour + 40) % 301;
            int volume = (int)((long)daily.Volume * weight / (bars.Length * 1000));
            if (hour == LastHour) { close = daily.Close; high = daily.High; low = daily.Low; volume = remaining; }
            bars[hour - FirstHour] = new(daily.Day, hour, open, high, low, close, volume);
            remaining -= volume; open = close;
        }
        return bars;
    }
    private void RecordExecution(int id, bool buy, ExchangeLevel fill, bool auction = false)
    {
        var b = S.Bars[id];
        int slot = Day * 8 + (auction ? 0 : _sessionHour - FirstHour);
        if (!b.Executions.TryGetValue(slot, out var flow))
            b.Executions[slot] = flow = new ExchangeExecution { Low = fill.Price };
        flow.Shares += fill.Shares;
        flow.High = Math.Max(flow.High, fill.Price);
        flow.Low = Math.Min(flow.Low, fill.Price);
        if (auction) { flow.Auction = fill.Price; return; }
        flow.Last = fill.Price;
        if (buy) b.AsksUsed += fill.Shares; else b.BidsUsed += fill.Shares;
    }
    internal ExchangeCandle[] HoursFromBaseline(int id, ExchangeCandle baseline)
    {
        var hours = BaselineHours(id, baseline);
        var executions = S.Bars[id].Executions;
        for (int i = 0; i < hours.Length; i++)
        {
            var h = hours[i];
            executions.TryGetValue(baseline.Day * 8 + i, out var f);
            int open = i > 0 ? hours[i - 1].Close : f?.Auction > 0 ? f.Auction : h.Open;
            hours[i] = h with { Open = open, High = Math.Max(open, Math.Max(h.High, f?.High ?? h.High)),
                Low = Math.Min(open, Math.Min(h.Low, f?.Low ?? h.Low)), Close = f?.Last > 0 ? f.Last : h.Close,
                Volume = h.Volume + (f?.Shares ?? 0) };
        }
        return hours;
    }
    internal ExchangeCandle Consolidated(int id, ExchangeCandle baseline)
    {
        var executions = S.Bars[id].Executions;
        if (executions.Count == 0) return baseline;
        int volume = baseline.Volume, high = baseline.High, low = baseline.Low, open = baseline.Open, close = baseline.Close;
        for (int i = 0; i <= LastHour - FirstHour; i++)
        {
            if (!executions.TryGetValue(baseline.Day * 8 + i, out var f)) continue;
            volume += f.Shares; high = Math.Max(high, f.High); low = Math.Min(low, f.Low);
            if (i == 0 && f.Auction > 0) open = f.Auction;
            if (i == LastHour - FirstHour && f.Last > 0) close = f.Last;
        }
        return baseline with { Open = open, High = high, Low = low, Close = close, Volume = volume };
    }
    internal ExchangeCandle[] Chart(int id, bool hourly, int count)
    {
        var tape = S.Bars[id].History;
        count = Math.Clamp(count, 1, MaxHistory);
        if (!hourly) return tape.TakeLast(count).Select(c => Consolidated(id, c)).ToArray();
        return tape.TakeLast((count + 6) / 7).SelectMany(c => HoursFromBaseline(id, c)).TakeLast(count).ToArray();
    }
    private ExchangeCandle Session(int id, bool auction = false)
    {
        var b = S.Bars[id];
        if (S.LegacyDailyDepth) return b.Print();
        var hours = b.HourCache ??= BaselineHours(id, b.Print());
        return hours[(auction ? FirstHour : _sessionHour) - FirstHour];
    }
}
