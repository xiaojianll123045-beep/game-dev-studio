#if DEBUG
using System;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static class CareerMobilityRegression
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException("Career mobility: " + message);
    }

    internal static void RunModel()
    {
        var early = CareerExperience.Empty.Join(TalentMarket.Player, "NA", 0).RecordWork(1, .5, 80);
        var veteran = early.RecordWork(2, 1, 80);
        Check(veteran.MonthsWorked == 2 && Math.Abs(veteran.Knowledge - 1.275) < 1e-9 &&
            ReferenceEquals(veteran.RecordWork(2, 1, 100), veteran), "count actual work once per month");
        var transferred = veteran.Leave(3).Join("Studio B", "EU", 4);
        Check(transferred.History[0].Ended == 3 && transferred.History[1] == new CareerTenure("Studio B", "EU", 4), "tenure move");
        transferred.Validate();
        double Chance(int salary, double opportunities = 0, double knowledge = 0, double relocation = 0) =>
            CareerMobility.MoveChance(salary, 10_000, TalentHrRules.PoachingChance(salary, 11_000, 35, false), opportunities, knowledge, relocation);
        Check(Chance(10_000) == 0 && Chance(12_000) > Chance(11_000) && Chance(11_000, .6) > Chance(11_000) &&
            Chance(11_000, knowledge: 60) > Chance(11_000) && Chance(11_000, relocation: .15) < Chance(11_000), "isolated mobility inputs");
        Check(CareerMobility.StartupKnowledge([veteran], .2) > CareerMobility.StartupKnowledge([early], .2), "founders carry practice");
        Check(CareerMobility.CanFundStartup(262144, 262144, 2000, 50000) &&
            !CareerMobility.CanFundStartup(262143, 262144, 2000, 50000) &&
            !CareerMobility.CanFundStartup(262144, 262144, 2000, 90000), "funding and runway independently required");

        var market = new TalentMarket(203) { EmployerRegion = company => company == TalentMarket.Player ? "EU" : "NA" };
        market.AdvanceRegionalSupply(0, 1990, 1, 1000, null, [new("NA", 1), new("EU", 0)]);
        Check(market.Applicants.Count > 20 && market.Applicants.All(p => p.Region == "NA"), "regional opening supply");
        var saved = market.Save();
        market = TalentMarket.Load(saved);
        Check(saved == market.Save(), "hidden cohorts round trip with origin and IDs");
        market.EmployerRegion = company => company == TalentMarket.Player ? "EU" : "NA";
        var applicant = market.Applicants.First(p => p.Rank < 6);
        var local = market.Post("Studio B", applicant.Domain, 0, 5, 1, 20000, 60, 0, _ => true);
        var distant = market.Post(TalentMarket.Player, applicant.Domain, 0, 5, 1, 20000, 60, 0, _ => true);
        Check(market.QuoteOffer(distant, applicant, 5000) > market.QuoteOffer(local, applicant, 5000), "relocation raises minimum wage");
        market.Offer(local.Id, applicant.Id, 10000, 5000, 0, _ => true);
        market.Offer(distant.Id, applicant.Id, 10000, 5000, 0, _ => true);
        market.CloseOffers(0);
        Check(market.Pending.Single().Company == "Studio B" && !market.Applicants.Any(p => p.Id == applicant.Id), "one competing offer wins");
        market.StartHires(1, _ => true);
        Check(market.Roster("Studio B").Single().Id == applicant.Id && market.Pending.Count == 0, "one payroll identity");
        Check(market.Transfer("Studio B", TalentMarket.Player, applicant.Id, 11000, 2, () => true) &&
            !market.Transfer("Studio B", TalentMarket.Player, applicant.Id, 11000, 2, () => true), "repeat transfer cannot sign twice");
        var changed = JsonNode.Parse(market.Save()).AsObject();
        changed["Visible"].AsArray().Add(JsonSerializer.SerializeToNode(market.Pending.Single().Person));
        bool caught = false;
        try { TalentMarket.Load(changed.ToJsonString()); }
        catch (JsonException) { caught = true; }
        Check(caught, "duplicate saved identity rejected");
        market.StartHires(3, _ => true);
        Check(market.CanBePlayerEmployee(applicant.Id), "accepted player hire owns the identity");
        var release = market.AddReleased(applicant with { Career = transferred }, 4);
        market.EmployApplicant("New Studio", release.Id, 4);
        Check(market.Roster("New Studio").Single().Career.Knowledge == veteran.Knowledge &&
            !market.Applicants.Any(p => p.Id == applicant.Id) && market.Pending.Count == 0, "spinout consumes the same applicant and retains practice");
    }
}
#endif
