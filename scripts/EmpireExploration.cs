using System;
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed class EmpireExplorationQuotaConverter : JsonConverter<double>
{
    public override double Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.Number || !reader.TryGetDouble(out double value))
            throw new JsonException("Invalid exploration quota");
        if (EmpireExploration.Valid(value)) return value;
        // Earlier studio saves could store any whole percentage from 0 through 30.
        if (value >= 1 && value <= 30 && value == Math.Truncate(value))
            return value / 100;
        throw new JsonException("Invalid exploration quota");
    }

    public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options)
    {
        if (!EmpireExploration.Valid(value)) throw new JsonException("Invalid exploration quota");
        writer.WriteNumberValue(value);
    }
}

internal static class EmpireExploration
{
    internal const double BoardCap = .15;

    internal static (double Delivery, double Protected) Split(double available, double quota)
    {
        double reserve = available * quota;
        return (available - reserve, reserve);
    }
    internal static (double Delivery, int Protected) SplitStaff(double netStaff, double quota)
    {
        netStaff = Math.Max(0, netStaff);
        int protectedStaff = (int)Math.Floor(netStaff * quota);
        return (netStaff - protectedStaff, protectedStaff);
    }

    internal static bool Valid(double quota) => quota is >= 0 and <= .30;
    internal static double Effective(double quota, bool board) => board ? Math.Min(BoardCap, quota) : quota;
}
