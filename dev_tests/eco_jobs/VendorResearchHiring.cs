#if DEBUG
using System;
using System.Linq;

public partial class GameManager
{
    internal void VerifyVendorResearchHiring(AIStudio studio)
    {
        if (!EcoResearchFunded(studio)) throw new Exception("vendor below research threshold");
        var region = StudioOfficeRegion(studio) ?? HomeRegion;
        var domain = TalentMarketDomain.Software;
        Recruitment.AddReleased(new TalentApplicant(0, "QA Vendor Architect", domain, 3, 20, 0, GameMonth,
            GameMonth, TalentSource.Released, Specialty: 1) { Region = region }, GameMonth);
        int staff = studio.EmployeeCount;
        PlanRivalProductResearch();
        if (!_rivalTalentDemand.Any(d => d.Company == studio.Name && d.ResearchRole == RivalProductKind.Software))
            throw new Exception($"vendor no software vacancy at month {GameMonth}");
        decimal before = studio.Wallet.Available;
        TickTalentMarket();
        decimal paid = before - studio.Wallet.Available;
        var signed = Recruitment.Pending.Single(h => h.Company == studio.Name && h.Person.Domain == domain);
        if (paid != TalentMarket.PostingFee + TalentMarket.OfferFee || signed.ProjectReserve == null)
            throw new Exception($"vendor fee {paid} or reserve {signed.ProjectReserve}");
        StartTalentMarketHires();
        var person = F19SignedRivalRoster(studio).Single(p => p.Id == signed.Person.Id);
        if (studio.EmployeeCount != staff + 1 || person.Salary != signed.Person.Salary || person.Salary <= 0 ||
            !RivalResearchCanContribute(RivalProductKind.Software, [person])) throw new Exception("vendor staff mismatch");
        Godot.GD.Print($"ECO_VENDOR_HIRE month={GameMonth} firm={studio.Name} fees={paid} id={person.Id} wage={person.Salary} staff={studio.EmployeeCount}");
    }
}
#endif
