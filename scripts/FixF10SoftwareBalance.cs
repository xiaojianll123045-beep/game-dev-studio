using System;
using System.Text.Json;
using System.Collections.Generic;

internal sealed class FixF10SoftwareBalance
{
    private static readonly Lazy<FixF10SoftwareBalance> Data = new(() =>
        JsonSerializer.Deserialize<FixF10SoftwareBalance>(Godot.FileAccess.GetFileAsString("res://data/fix_f10_software.json"))
        ?? throw new JsonException("Missing software market balance"));
    internal static FixF10SoftwareBalance Current => Data.Value;

    public int DefaultSystemPermission { get; init; }
    public int OpenSourcePermission { get; init; }
    public Dictionary<string, int> HistoricalPermissions { get; init; }
    public int PreinstallAiTerm { get; init; }
    public int PreinstallAiMinimumShipments { get; init; }
    public int PreinstallMaxMonths { get; init; }
    public double PreinstallAiFeeFraction { get; init; }
    public double PreinstallAiMinimumFraction { get; init; }
    public int InstitutionalFirstYear { get; init; }
    public double InstitutionalAdoption { get; init; }
    public double FormatRetention { get; init; }
    public double FormatLeadMargin { get; init; }
    public double ReplacementMonths { get; init; }
    public int ImporterWorkDays { get; init; }
    public long ImporterToolsCost { get; init; }
    public double MajorDemandRecovery { get; init; }
    public int UpgradeMonths { get; init; }
    public double UpgradeMonthlyRate { get; init; }
    public double UpgradePriceFraction { get; init; }
}
