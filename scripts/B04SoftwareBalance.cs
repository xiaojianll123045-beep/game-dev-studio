using System;
using System.Text.Json;

internal sealed record B04SoftwareBalance(double B04NewReviewRate, double B04MonthlyReviewRate,
    int B04ChannelHorizon, double B04ChannelEntryMargin, double B04ToolchainWeight)
{
    private static readonly Lazy<B04SoftwareBalance> B04Rules = new(() => JsonSerializer.Deserialize<B04SoftwareBalance>(
        Godot.FileAccess.GetFileAsString("res://data/b04_software.json")) ?? throw new JsonException("Missing B04 software rules"));

    internal static B04SoftwareBalance B04Current => B04Rules.Value;
}
