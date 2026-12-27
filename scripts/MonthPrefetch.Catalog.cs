using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private readonly record struct RivalPrefetchModel(string Maker, int Quarter);
    private readonly record struct RivalCatalogPlayer(string Work, int MarketMonth);
    private readonly record struct RivalCatalogPartner(float Score, int ReleaseMonth);
    private readonly record struct RivalCatalogLaunch(float Score, int MonthsUntil);

    private sealed record RivalCatalogInputs(int Month, int Seed, double Uncertainty, double LaunchWeight,
        ILookup<RivalPrefetchModel, RivalCatalogPlayer> Player,
        ILookup<RivalPrefetchModel, RivalCatalogPartner> Partners,
        ILookup<RivalPrefetchModel, RivalCatalogLaunch> Launches)
    {
        // Main-thread comparison only. Shadow inputs stay immutable on the worker.
        private RivalCatalogInputs comparedShadow;
        private HashSet<string> dirtyMakers;
        internal bool CleanMaker(RivalCatalogInputs shadow, string maker)
        {
            if (Month != shadow.Month) return false;
            if (!ReferenceEquals(comparedShadow, shadow))
            {
                var dirty = new HashSet<string>(StringComparer.Ordinal);
                void Compare<T>(ILookup<RivalPrefetchModel, T> live, ILookup<RivalPrefetchModel, T> prior)
                {
                    foreach (var row in live)
                        if (!dirty.Contains(row.Key.Maker) && !Matches(shadow, row.Key)) dirty.Add(row.Key.Maker);
                    foreach (var row in prior)
                        if (!live.Contains(row.Key)) dirty.Add(row.Key.Maker);
                }
                Compare(Player, shadow.Player);
                Compare(Partners, shadow.Partners);
                Compare(Launches, shadow.Launches);
                dirtyMakers = dirty;
                comparedShadow = shadow;
            }
            return !dirtyMakers.Contains(maker);
        }

        internal bool Matches(RivalCatalogInputs previous, RivalPrefetchModel model) =>
            Month == previous.Month && Player[model].SequenceEqual(previous.Player[model]) &&
            (!Player.Contains(model) || Seed == previous.Seed && Uncertainty == previous.Uncertainty) &&
            Partners[model].SequenceEqual(previous.Partners[model]) && Launches[model].SequenceEqual(previous.Launches[model]) &&
            (!Launches.Contains(model) || LaunchWeight == previous.LaunchWeight);

        internal double Calculate(RivalPrefetchModel model, int company)
        {
            double player = 0;
            foreach (var work in Player[model]) {
                player += RivalCatalogPlayerValue(work.Work, Month, work.MarketMonth, Seed, company, Uncertainty);
            }
            double partners = Partners[model].Sum(work => (.25 + Math.Clamp(work.Score / 100d, 0, 1)) /
                (1 + Math.Max(0, Month - work.ReleaseMonth) / 60d));
            double launches = Launches[model].Sum(work => LaunchWeight *
                (.25 + Math.Clamp(work.Score / 100d, 0, 1)) / (1 + Math.Max(0, work.MonthsUntil)));
            return Math.Log(1 + player + partners + launches) / 2;
        }
    }

    private static double RivalCatalogPlayerValue(string work, int month, int marketMonth, int seed, int company, double uncertainty)
    {
        int key = 0;
        foreach (char c in work) key = unchecked(key * 31 + c);
        double draw = IndustryCompetitorIntelligence.Draw(seed, key, company, marketMonth, 9);
        double estimate = .75 + (draw - .5) * uncertainty;
        return estimate / (1 + (month - marketMonth) / 60d);
    }

    private RivalCatalogInputs CaptureRivalCatalogInputs(int month)
    {
        // Only the industry route owns a current release register. Availability can be projected
        // to the target month without observing any mutable game or advancing the register.
        var reports = Intel.GameReleases;
        var player = new List<(RivalPrefetchModel Model, RivalCatalogPlayer Work)>();
        if (reports is { Count: > 0 }) {
            foreach (var game in _devMgr.ReleasedGameSources()) {
                if (game.PlatformTarget is not { Own: false } target ||
                    !reports.TryGetValue(game.DesktopId ?? "", out var report) ||
                    report.CompanyId != 0 || report.Available > month) continue;
                player.Add((new(target.Maker, target.ModelQuarter), new(report.WorkId, report.MarketMonth)));
            }
        }
        var partners = SignedStudioLibrary().Where(entry => entry.Game.Distribution.Model.SystemId == null)
            .ToLookup(entry => new RivalPrefetchModel(entry.Game.Distribution.Model.Maker, entry.Game.Distribution.Model.Quarter),
                entry => new RivalCatalogPartner(entry.Game.Score, entry.Game.ReleaseMonth));
        var launches = new List<(RivalPrefetchModel Model, RivalCatalogLaunch Work)>();
        foreach (var (studio, work, monthsUntil) in _competitor.UpcomingReleases) {
            if (work.Distribution is not { F05Launch: { } contract, Model: { ProductId: 0 } model } || !studio.IsOperating ||
                contract.AgreedMonth > month + PlatformEcologyRules.LaunchGraceMonths || contract.Deadline < month) continue;
            launches.Add((new(model.Maker, model.Quarter), new(work.Score, monthsUntil)));
        }
        return new(month, player.Count == 0 ? 0 : IntelSeed, player.Count == 0 ? 0 : 1 - IntelConfig.Value.GameThemeAccuracy,
            launches.Count == 0 ? 0 : PlatformEcologyRules.LaunchCatalogueWeight,
            player.ToLookup(entry => entry.Model, entry => entry.Work), partners,
            launches.ToLookup(entry => entry.Model, entry => entry.Work));
    }

#if DEBUG
    internal static void ProbeCatalogBoundary()
    {
        var a = new RivalPrefetchModel("A", 1);
        var b = new RivalPrefetchModel("B", 1);
        var empty = Array.Empty<RivalPrefetchModel>();
        RivalCatalogInputs Snapshot(params RivalPrefetchModel[] works) => new(1, 701, 0, 1,
            works.ToLookup(m => m, m => new RivalCatalogPlayer("game", 1)),
            empty.ToLookup(m => m, m => new RivalCatalogPartner(1, 1)),
            empty.ToLookup(m => m, m => new RivalCatalogLaunch(1, 1)));
        var shadow = Snapshot(b);
        var changed = Snapshot(a, b);
        if (changed.CleanMaker(shadow, "A") || !changed.CleanMaker(shadow, "B") ||
            Snapshot(b).CleanMaker(changed, "A") || Snapshot(b).CleanMaker(shadow with { Seed = 702 }, "B") ||
            !Snapshot(b).CleanMaker(shadow, "B") || Snapshot(b).CleanMaker(shadow with { Month = 2 }, "B"))
            throw new InvalidOperationException("Invalid catalog dirty boundary");
        Godot.GD.Print("CATALOG BOUNDARY PASS");
    }
#endif
    private double ResolveRivalCatalog(RivalCatalogInputs inputs, IndustryRivalFirm firm, int quarter)
    {
        var model = new RivalPrefetchModel(firm.Name, quarter);
        // Preserve registration at the point where the original calculation required a company ID.
        int company = inputs.Player.Contains(model) ? CompetitorCompanyId(firm.Name) : -1;
        var prefetched = CurrentMonthPrefetch()?.Catalog;
        double value;
        string status;
        if (prefetched?.IsCompletedSuccessfully == true && prefetched.Result is { } catalog &&
            catalog.Values.TryGetValue(model, out var result)) {
            bool matches = (!inputs.Player.Contains(model) || company == result.Company) && inputs.CleanMaker(catalog.Inputs, model.Maker);
            value = matches ? result.Value : inputs.Calculate(model, company);
            status = matches ? "reused" : "recomputed";
        } else {
            value = inputs.Calculate(model, company);
            status = "computed";
        }
#if DEBUG
        if (VerifyMonthPrefetchResults && _closingMonth &&
            BitConverter.DoubleToInt64Bits(value) != BitConverter.DoubleToInt64Bits(RivalSoftwareCatalogReference(firm, quarter)))
            throw new InvalidOperationException($"Month {GameMonth}: software catalogue differs for {firm.Name}/{quarter}");
#endif
        ObserveMonthPrefetch(model, "catalog", status);
        return value;
    }

    private sealed record RivalCatalogForecast(RivalCatalogInputs Inputs, Dictionary<RivalPrefetchModel, (int Company, double Value)> Values)
    {
        internal static RivalCatalogForecast Calculate(RivalCatalogInputs inputs, Dictionary<RivalPrefetchModel, int> companies)
            => new(inputs, companies.ToDictionary(row => row.Key, row => (row.Value, inputs.Calculate(row.Key, row.Value))));
    }
}
