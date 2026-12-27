using System;
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ResearchPortfolio;

// The wire form is [numerator, denominator]. Keep a policy's entered fraction even if unreduced.
[JsonConverter(typeof(RatioJson))]
internal sealed class Ratio : IComparable<Ratio>
{
    internal BigInteger Numerator { get; }
    internal BigInteger Denominator { get; }
    internal Ratio(BigInteger numerator, BigInteger denominator)
    {
        if (numerator < 0 || denominator <= 0) throw new ArgumentOutOfRangeException(nameof(denominator), "Expected a nonnegative ratio with positive denominator.");
        Numerator = numerator;
        Denominator = denominator;
    }

    internal static readonly Ratio Zero = new(0, 1), One = new(1, 1);
    public static implicit operator Ratio(long amount) => new(amount, 1);
    public int CompareTo(Ratio other) => (Numerator * other.Denominator).CompareTo(other.Numerator * Denominator);
    internal BigInteger Floor => Numerator / Denominator;
    private static Ratio Reduced(BigInteger n, BigInteger d)
    {
        var gcd = BigInteger.GreatestCommonDivisor(n, d);
        return new(n / gcd, d / gcd);
    }
    public static Ratio operator +(Ratio a, Ratio b) => Reduced(a.Numerator * b.Denominator + b.Numerator * a.Denominator, a.Denominator * b.Denominator);
    public static Ratio operator -(Ratio a, Ratio b) => Reduced(a.Numerator * b.Denominator - b.Numerator * a.Denominator, a.Denominator * b.Denominator);
    public static Ratio operator *(Ratio a, Ratio b) => Reduced(a.Numerator * b.Numerator, a.Denominator * b.Denominator);
    public static Ratio operator /(Ratio a, Ratio b) => Reduced(a.Numerator * b.Denominator, a.Denominator * b.Numerator);
    public override string ToString() => FormattableString.Invariant($"{Numerator}/{Denominator}");
}

internal sealed class RatioJson : JsonConverter<Ratio>
{
    public override bool HandleNull => true;
    public override Ratio Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        using var doc = JsonDocument.ParseValue(ref reader);
        var pair = doc.RootElement;
        if (pair.ValueKind != JsonValueKind.Array || pair.GetArrayLength() != 2 || !Integer(pair[0], out var n) ||
            !Integer(pair[1], out var d) || d <= 0) throw new JsonException("Expected [nonnegative integer, positive integer].");
        return new(n, d);
    }
    private static bool Integer(JsonElement element, out BigInteger value)
    {
        value = default;
        return element.ValueKind == JsonValueKind.Number && BigInteger.TryParse(element.GetRawText(), NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }
    public override void Write(Utf8JsonWriter writer, Ratio value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        writer.WriteRawValue(value.Numerator.ToString(CultureInfo.InvariantCulture));
        writer.WriteRawValue(value.Denominator.ToString(CultureInfo.InvariantCulture));
        writer.WriteEndArray();
    }
}
