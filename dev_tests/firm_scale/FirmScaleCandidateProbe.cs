#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private void FirmScaleCheckCandidateSelection(string region, int month)
    {
        int teamSize = PopRules.Founders;
        var people = Enumerable.Range(1, 2 * teamSize).Reverse().Select(id =>
            new TalentApplicant(id, $"QA founder {id}", TalentMarketDomain.Software, 1, 30, 1, 0, -1, TalentSource.Opening)
            { Region = region, Career = CareerExperience.Empty }).ToArray();
        // Intentionally pass both projects the same candidate pool. A cached first choice
        // must not hide the next full team after the first project signs.
        string[] projects = ["project-a", "project-b"];
        PopulationInvestorClose[] opening = [new(17, 100), new(9, 100)];
        int sector = Array.IndexOf(IndustryCompetitorPopulation.VentureKinds, EmpireKind.Software);
        const int capital = 60;
        int seed = MarketRivals.Seed;
        const string subsequentKey = "firm-scale/next-decision";
        int Draw() => RivalDraw(seed, month, subsequentKey, int.MaxValue);
        int before = Draw();
        var positions = ReplayStreams.Positions.OrderBy(row => row.Key, StringComparer.Ordinal).ToArray();
        var serial = Select(reuseRanking: false);
        CheckPositions();
        var shared = Select(reuseRanking: true);
        CheckPositions();
        FirmScaleProbe.Check(serial.SequenceEqual(shared), "candidate reuse preserves project order, founder IDs, sponsor and subsequent draw");
        FirmScaleProbe.Check(shared[0].Founders == string.Join(",", Enumerable.Range(1, teamSize)) &&
            shared[1].Founders == string.Join(",", Enumerable.Range(1 + teamSize, teamSize)) &&
            shared[0].Sponsor == 9 && shared[1].Sponsor == 17 && shared.All(row => row.Draw == before),
            "two projects select different full teams and respect serial sponsor reserves");
        Godot.GD.Print($"FIRM_SCALE CANDIDATES M{month} sponsors={shared[0].Sponsor},{shared[1].Sponsor} next_draw={before}");

        void CheckPositions() => FirmScaleProbe.Check(
            ReplayStreams.Positions.OrderBy(row => row.Key, StringComparer.Ordinal).SequenceEqual(positions),
            "candidate selection leaves every persisted random stream position unchanged");

        (string Project, string Founders, int Sponsor, int Draw)[] Select(bool reuseRanking)
        {
            var reserved = new HashSet<long>();
            var ledger = opening.ToArray();
            var budget = new VentureSponsorBudgets();
            foreach (var investor in opening) budget.Add(investor, region, [sector]);
            var ranked = reuseRanking ? VentureRankedApplicants(people, region).ToArray() : null;
            var result = new List<(string, string, int, int)>();
            foreach (string project in projects)
            {
                var free = ranked == null
                    ? VentureRankedApplicants(people.Where(person => !reserved.Contains(person.Id)), region)
                    : ranked.Where(person => !reserved.Contains(person.Id));
                var team = free.Chunk(teamSize).First();
                var parent = budget.Largest(sector, region);
                int sponsor = reuseRanking ? (parent.Available >= capital ? parent.Id : 0) : SelectPopulationInvestor(ledger, capital) ?? 0;
                FirmScaleProbe.Check(team.Length == teamSize && sponsor > 0, "fixture has a full team and funded sponsor for each project");
                if (reuseRanking) budget.Reserve(sponsor, capital);
                else
                {
                    int index = Array.FindIndex(ledger, row => row.Id == sponsor);
                    ledger[index] = ledger[index] with { Available = ledger[index].Available - capital };
                }
                reserved.UnionWith(team.Select(person => person.Id));
                result.Add((project, string.Join(",", team.Select(person => person.Id)), sponsor, Draw()));
            }
            return result.ToArray();
        }
    }

    private void FirmScaleCheckCrossGroupShelf(DmFirmUnit[] units, List<int> ids, List<AIStudio> studios, string home, int month)
    {
        var writerGroup = units.First(unit => unit.Key.SizeBand == 1);
        var readerGroup = units.First(unit => unit.Key.SizeBand == 0);
        AIStudio Actor(int id) => studios[ids.IndexOf(id)];
        var writer = Actor(writerGroup.Members[0]);
        var reader = Actor(readerGroup.Members[0]);
        string owner = B04SoftwareChannelOwner(writer);
        var markets = RegionalMarket.Regions.Where(region => region != home).Take(2).Order(StringComparer.Ordinal).ToArray();
        string switched = markets[0], control = markets[1];
        var account = new MarketChannelAccount { OwnerId = owner, Kind = MarketChannelKind.Software, RegionId = switched,
            Enabled = true, PaidThrough = month - 1 };
        var system = new SoftwareSystemSupport("qa-scale-cross-group", 1);
        const SoftwareCategory category = SoftwareCategory.Office;
        DmFirmShelf[] shelves = [new(Release(50), owner, home), new(Release(40), "qa-control", control),
            new(Release(20), "qa-local", switched)];
        var market = new DmFirmExpansionMarket(this, month, shelves);
        var accounts = MarketLifecycle.Channels.Accounts;
        accounts.Add(account);
        try
        {
            var writerOpening = market.PublicComparables(writer, switched)(system, category);
            var readerOpening = market.PublicComparables(reader, switched)(system, category);
            var controlOpening = market.PublicComparables(reader, control)(system, category);
            FirmScaleProbe.Check(!ReferenceEquals(writerOpening, readerOpening) && writerOpening.SequenceEqual(readerOpening),
                "different frozen groups expose the same public shelves via distinct cache entries");
            CheckOrder(switched, control);
            B04SetSoftwareChannelStrategy(owner, switched, false, account, market);
            CheckOrder(control, switched);
            FirmScaleProbe.Check(ReferenceEquals(controlOpening, market.PublicComparables(reader, control)(system, category)),
                "invalidating one region preserves the other region cache");
            B04SetSoftwareChannelStrategy(owner, switched, true, account, market);
            CheckOrder(switched, control);
            Godot.GD.Print($"FIRM_SCALE CROSS_GROUP_SHELF M{month} regions={switched},{control}");
        }
        finally { accounts.Remove(account); }

        void CheckOrder(string first, string second)
        {
            var rows = markets.Select(region => {
                var cached = market.PublicComparables(reader, region)(system, category);
                var direct = DmFirmComparableShelves(shelves, region, month - 1, system, category);
                FirmScaleProbe.Check(cached.SequenceEqual(direct), "cross-group shelf visibility matches the ordered direct scan");
                return (Region: region, Cached: RankScore(cached), Direct: RankScore(direct));
            }).ToArray();
            var ordered = rows.OrderByDescending(row => row.Cached).ThenBy(row => row.Region, StringComparer.Ordinal).Select(row => row.Region);
            var reference = rows.OrderByDescending(row => row.Direct).ThenBy(row => row.Region, StringComparer.Ordinal).Select(row => row.Region);
            FirmScaleProbe.Check(ordered.SequenceEqual(reference) && reference.SequenceEqual(new[] { first, second }),
                "the other group sees the same regional ordering as a direct scan after the same-month policy change");
        }

        // An explicit fixture ranking makes a stale shelf change the winner even when this
        // opening has no installed audience or qualifying paid software demand.
        static int RankScore(DmFirmShelf[] visible) => visible.Sum(shelf => (int)shelf.Release.Plan.Price);
        SoftwareRelease Release(int price) => new() {
            Plan = new() { Genre = (int)category, Mode = SoftwareMode.Buyout, Price = price, ProductLine = new() },
            ProductLine = new() { SupportedSystems = [system] }
        };
    }
}
#endif
