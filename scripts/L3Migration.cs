using System;
using System.Text.Json;

public partial class IndustryCampaignData
{
    public int BackgroundFormatVersion { get; set; } = L3Migration.CurrentVersion;
}

internal static class L3Migration
{
    internal const int CurrentVersion = 1;

    internal static void Restore(IndustryCampaignData state, JsonElement campaign, int month)
    {
        bool versioned = campaign.TryGetProperty(nameof(state.BackgroundFormatVersion), out var version);
        if (versioned && (version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var value) || value != CurrentVersion))
            throw new JsonException("Unsupported L3 background format");

        L3World world;
        if (campaign.TryGetProperty(nameof(state.Background), out _))
        {
            world = state.Background ?? throw new JsonException("Null L3 world");
        }
        else
        {
            if (versioned) throw new JsonException("Missing L3 world");
            world = Rebuild(state.AnnualHistory, month);
        }

        world.ValidateLedger(month);
        state.Background = world;
        state.BackgroundFormatVersion = CurrentVersion;
    }

    private static L3World Rebuild(WorldAnnualHistoryState history, int month)
    {
        if (history?.Years is not { Length: > 0 } years) return new L3World { Month = month };

        try
        {
            var world = L3World.ReplayHistory(history.WorldSeed, years);
            // Annual observations describe the period before opening. The playable months
            // have already closed in the save, so carry the rebuilt ledger forward as-is.
            world.Month = month;
            return world;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or OverflowException)
        {
            throw new JsonException("Invalid L3 replay history", error);
        }
    }
}
