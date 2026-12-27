#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;

internal static class RivalCrewTests
{
    internal static void Run(GameManager game)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var marketField = typeof(GameManager).GetField("_recruitment", flags);
        var crewMethod = typeof(GameManager).GetMethod("RivalResearchCrews", flags);
        var vacancies = typeof(GameManager).GetMethod("RivalResearchVacancies", flags);
        var previous = marketField.GetValue(game);
        var market = new TalentMarket(191);
        marketField.SetValue(game, market);
        try
        {
            var studio = new AIStudio { Name = "RN-191 isolated studio", Money = 1000000, EmployeeCount = 0 };
            const TalentMarketDomain domain = TalentMarketDomain.Languages;
            var applicant = new TalentApplicant(0, "Researcher", domain, 3, 20, 10000, 0, 0, TalentSource.Opening);
            var first = market.RegisterStaff(studio.Name, applicant);
            studio.SignStaff(GameManager.MarketContract(first.Id), first.Salary, IndustryDepartment.Research);

            RivalProductResearchProject Project(string id, string direction) => new() {
                Kind = RivalProductKind.Language, Id = id, DirectionId = direction, CompanyId = "rn-191",
                StartedMonth = 0, RequiredPersonMonths = 100 };
            var a = Project("CUSTOM_LANG_Z", "language/first");
            var b = Project("CUSTOM_LANG_A", "language/second");
            RivalProductResearchProject[] active = [a, b];
            (RivalProductResearchProject[] Projects, TalentApplicant[][] Crews) Assign(RivalProductResearchProject[] rows)
            {
                var crews = (IEnumerable<(TalentMarketDomain Domain, RivalProductResearchProject[] Projects,
                    TalentApplicant[][] Crews, TalentApplicant[] Roster)>)crewMethod.Invoke(game, [studio, rows, false]);
                var selected = crews.Single(line => line.Domain == domain);
                return (selected.Projects, selected.Crews);
            }
            TalentMarketDomain[] Gaps() => ((IEnumerable<TalentMarketDomain>)vacancies.Invoke(game, [studio, active])).ToArray();

            Require(Gaps().SequenceEqual(new[] { domain }), "one signed researcher must yield one domain vacancy");
            var allocation = Assign(active);
            Require(allocation.Projects[0].DirectionId == a.DirectionId && allocation.Crews[0].Single().Id == first.Id &&
                allocation.Crews[1].Length == 0, "the earlier list entry must win scarce capacity");
            var flippedIds = Assign([Project(b.Id, a.DirectionId), Project(a.Id, b.DirectionId)]);
            Require(flippedIds.Projects[0].DirectionId == a.DirectionId && flippedIds.Crews[0].Single().Id == first.Id,
                "changing generated IDs must not change same-month staffing priority");
            var old = new RivalProductResearchState();
            old.Active.AddRange(active);
            using var save = JsonDocument.Parse(JsonSerializer.Serialize(new { rivalProductResearch = old }));
            var loaded = RivalProductResearchState.Read(save.RootElement, 0);
            Require(Assign(loaded.Active.ToArray()).Projects.Select(p => p.Id).SequenceEqual(active.Select(p => p.Id)),
                "save/restore must preserve project identities and staffing order");

            int month = game.GameMonth;
            int fees = 0;
            bool Pay(int amount) { fees += amount; return true; }
            var wrong = market.AddReleased(applicant with { Domain = TalentMarketDomain.Software }, month);
            var job = market.Post(studio.Name, domain, 0, 20, 1, 20000, 100, month, Pay);
            Require(market.Offer(job.Id, wrong.Id, 10000, 10000, month, Pay) == null &&
                fees == TalentMarket.PostingFee && Gaps().Length == 1, "ineligible applicant must not fill or bill an offer");
            var candidate = market.AddReleased(applicant, month);
            Require(market.Offer(job.Id, candidate.Id, 10000, 10000, month, Pay)?.State == TalentOfferState.Ready,
                "eligible applicant must receive a real offer");
            market.CloseOffers(month, nextWorkday: true);
            Require(market.Pending.Single().Person.Id == candidate.Id && Gaps().Length == 1,
                "pending recruit must not count as staff before joining");
            market.StartHires(month, hire => {
                studio.SignStaff(GameManager.MarketContract(hire.Person.Id), hire.Person.Salary, IndustryDepartment.Research);
                return true;
            });
            Require(Gaps().Length == 0 && Assign(active).Crews.Select(crew => crew.Single().Id).Distinct().Count() == 2,
                "a second signed researcher must fill both project crews without double-counting time");
        }
        finally { marketField.SetValue(game, previous); }
    }

    private static void Require(bool valid, string detail)
    {
        if (!valid) throw new InvalidOperationException("RN rival crew: " + detail);
    }
}
#endif
