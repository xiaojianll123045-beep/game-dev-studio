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
internal sealed partial class ExchangeModel
{
    internal const int FirstHour = 9, LastHour = 15, MaxHistory = 260;
    internal static readonly int[] DayRanges = { 15, 60, 120, 260 }, HourRanges = { 14, 35, 70, 140 };
    private int _sessionHour = LastHour;
    // Mirrors StockExchange.baselineHour: adjacent bars share a boundary price and the
    // closing print completes the daily high, low, close and unused volume exactly.
    internal ExchangeCandle[] Hours(int id, ExchangeCandle daily)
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
    internal ExchangeCandle[] Chart(int id, bool hourly, int count)
    {
        var tape = S.Bars[id].History;
        count = Math.Clamp(count, 1, MaxHistory);
        if (!hourly) return tape.TakeLast(count).ToArray();
        return tape.TakeLast((count + 6) / 7).SelectMany(c => Hours(id, c)).TakeLast(count).ToArray();
    }
    private ExchangeCandle Session(int id, bool auction = false)
    {
        var b = S.Bars[id];
        if (S.LegacyDailyDepth) return b.Print();
        var hours = b.HourCache ??= Hours(id, b.Print());
        return hours[(auction ? FirstHour : _sessionHour) - FirstHour];
    }
}
