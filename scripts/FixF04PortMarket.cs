using System;
using System.Linq;

public partial class GameDevManager
{
    private double PortUnserved(GameProject port, GameProject source)
    {
        var editions = CompletedProjects.Where(other => other != port && other.BaseProject == source &&
            other.IsReleased && other.PostRelease == PostReleaseType.Port).Prepend(source).ToArray();
        double units = 0, overlapping = 0;
        foreach (string region in RegionalMarket.Regions)
        foreach (var form in new[] { Platform.PC, Platform.Console, Platform.Mobile })
        {
            double reachable = _gm.PreviewGameReach(port, region, form, _gm.GameMonth);
            if (reachable <= 0) continue;
            units += reachable;
            foreach (var other in editions)
            {
                double shared = EditionOverlap(port, other);
                if (shared <= 0) continue;
                var trades = other.Market?.Receipts.SelectMany(receipt => receipt.RegionalTrades ?? []).ToArray();
                double owners = trades is { Length: > 0 }
                    ? trades.Where(row => row.Region == region).Sum(row => Math.Max(0, row.Units - row.Pirated))
                    : region == _gm.HomeRegion ? other.Sales : 0;
                overlapping += Math.Min(reachable * shared, owners);
            }
        }
        return units > 0 ? 1 - Math.Clamp(overlapping / units, 0, 1) : 1;
    }

    private void UpdateLegacyPortAudience(GameProject game, GameSalesAccount account)
    {
        if (game.PostRelease != PostReleaseType.Port || account.F04PortAudience || game.BaseProject is not { } source) return;
        double share = PortUnserved(game, source);
        double previous = account.Factors.LastOrDefault(factor => factor.Key == "edition")?.Value ?? 1;
        if (previous > 0)
        {
            account.Demand = Math.Clamp(account.Demand * share / previous, 0, int.MaxValue);
            if (account.DiscoveryDemand is double discovery) account.DiscoveryDemand = discovery * share / previous;
        }
        else
        {
            // An exhausted legacy ceiling zeroed discovery. Rebuild a neutral-quality estimate for pending months.
            double baseDemand = Math.Max(0, BalanceModDB.Get("sales.base_constant", 3000) +
                game.ReleaseReviewScore * BalanceModDB.Get("sales.base_per_score", 350));
            account.DiscoveryDemand = account.Demand = baseDemand * game.Platform.SalesBase() * share;
        }
        account.Edition = new(source.Name, source.Platform, share, account.Demand);
        account.F04PortAudience = true;
    }
}
