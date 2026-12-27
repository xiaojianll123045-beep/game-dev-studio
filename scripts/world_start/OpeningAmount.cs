using System;
using System.Globalization;
using System.Numerics;

// Decimal player input and cash postings retain their full coefficient. The legacy
// float view is used by balance curves and old save readers, never to store the wallet.
internal readonly record struct OpeningAmount : IComparable<OpeningAmount>
{
    private readonly BigInteger units;
    private readonly int scale;
    private OpeningAmount(BigInteger units, int scale) { this.units = units; this.scale = scale; }
    // Above all built-in starting amounts and within the exact whole-yuan range of the legacy float view.
    internal const long MaxStartingCash = 10_000_000;

    internal static bool TryReadStartingCash(string text, out OpeningAmount value)
    {
        if (TryRead(text, out value) && value.CompareTo(FromWhole(MaxStartingCash)) <= 0) return true;
        value = default;
        return false;
    }

    internal static bool TryRead(string text, out OpeningAmount value, bool signed = false)
    {
        value = default;
        if (string.IsNullOrEmpty(text)) return false;
        var digits = text.AsSpan();
        bool negative = digits[0] == '-';
        if (negative && signed) digits = digits[1..];
        if (digits.IsEmpty) return false;
        int dot = digits.IndexOf('.');
        if (dot == 0 || dot == digits.Length - 1) return false;
        for (int i = 0; i < digits.Length; i++)
            if (i != dot && (digits[i] < '0' || digits[i] > '9')) return false;
        int places = dot < 0 ? 0 : digits.Length - dot - 1;
        while (places > 0 && digits[^1] == '0') { digits = digits[..^1]; places--; }
        string integer = dot < 0 ? digits.ToString() : string.Concat(digits[..dot], digits[(dot + 1)..]);
        if (!BigInteger.TryParse(integer, NumberStyles.None, CultureInfo.InvariantCulture, out var n)) return false;
        value = n.IsZero ? default : new(negative ? -n : n, places);
        return true;
    }
    internal static OpeningAmount FromFloat(float amount)
    {
        if (!float.IsFinite(amount)) throw new ArgumentOutOfRangeException(nameof(amount));
        return FromScientific(amount.ToString("R", CultureInfo.InvariantCulture));
    }
    internal static OpeningAmount FromDouble(double amount)
    {
        if (!double.IsFinite(amount)) throw new ArgumentOutOfRangeException(nameof(amount));
        return FromScientific(amount.ToString("R", CultureInfo.InvariantCulture));
    }
    private static OpeningAmount FromScientific(string amount)
    {
        string[] parts = amount.Split('E');
        if (!TryRead(parts[0], out var value, true)) throw new FormatException();
        if (parts.Length == 1) return value;
        int places = value.scale - int.Parse(parts[1], CultureInfo.InvariantCulture);
        return places >= 0 ? new(value.units, places) : new(value.units * BigInteger.Pow(10, -places), 0);
    }
    public int CompareTo(OpeningAmount other)
    {
        int places = Math.Max(scale, other.scale);
        return At(places).CompareTo(other.At(places));
    }
    internal OpeningAmount Plus(OpeningAmount other)
    {
        int places = Math.Max(scale, other.scale);
        return new(At(places) + other.At(places), places);
    }
    internal OpeningAmount Negated() => new(-units, scale);
    internal long WholeShare(int numerator, int denominator)
    {
        if (units.Sign <= 0) return 0;
        var whole = units * numerator / (BigInteger.Pow(10, scale) * denominator);
        return (long)BigInteger.Min(whole, long.MaxValue);
    }
    internal static OpeningAmount FromWhole(long amount) => new(amount, 0);
    private BigInteger At(int places) => scale == places ? units : units * BigInteger.Pow(10, places - scale);
    public override string ToString()
    {
        if (units.IsZero) return "0";
        string number = BigInteger.Abs(units).ToString(CultureInfo.InvariantCulture);
        if (scale > 0) {
            number = number.PadLeft(scale + 1, '0');
            number = number.Insert(number.Length - scale, ".").TrimEnd('0').TrimEnd('.');
        }
        return units.Sign < 0 ? "-" + number : number;
    }
    internal float Projection => Math.Clamp(float.Parse(ToString(), CultureInfo.InvariantCulture), -float.MaxValue, float.MaxValue);
}
