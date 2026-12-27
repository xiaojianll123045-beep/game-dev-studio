using System;
using System.Globalization;
using System.Text.Json;

public enum DelegatedPrice { Standard, Budget, Premium }

public sealed class EmpireDivisionDirection
{
    private static readonly Lazy<PriceRules> Rules = new(() => JsonSerializer.Deserialize<PriceRules>(
        FileAccess.GetFileAsString("res://scripts/world_economy/delegated_prices.json")));
    private sealed record PriceRules(double Budget, double Premium);

    public string NamePattern { get; set; } = "";
    public GameTheme? Theme { get; set; }
    public Platform? Platform { get; set; }
    public string SoftwareId { get; set; } = "";
    public EmpireModel? SoftwareModel { get; set; }
    public DelegatedPrice Price { get; set; }

    internal bool IsDefault => string.IsNullOrWhiteSpace(NamePattern) && !HasGamePreset && string.IsNullOrEmpty(SoftwareId) && !SoftwareModel.HasValue;
    internal bool HasGamePreset => Theme.HasValue || Platform.HasValue || Price != DelegatedPrice.Standard;
    internal double PriceFactor => Price switch { DelegatedPrice.Budget => Rules.Value.Budget, DelegatedPrice.Premium => Rules.Value.Premium, _ => 1 };

    internal string Name(int year, int sequence, string fallback)
    {
        if (string.IsNullOrWhiteSpace(NamePattern)) return fallback;
        string name = NamePattern.Replace("{year}", year.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{sequence}", sequence.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal).Trim();
        return name.Length is > 0 and <= 60 ? name : fallback;
    }
}

public sealed partial class EmpireSoftware
{
    public string ProductName { get; set; }
}
