using System;
using System.Linq;

internal enum VentureDepth { Light, Standard, Full }

public partial class GameManager
{
    internal VentureDepth VentureDetail(AIStudio studio)
    {
        if (studio == null || !HasIndustryCampaign) return VentureDepth.Full;
        var c = PopulationCompany(studio.Name);
        if (c == null || c.Id <= 0 || studio.EmployeeCount >= 10 || studio.PlayerShares > 0 ||
            studio.FundedByPlayer || c.TierHistory?.Promotions > 0 || c.InRestructuring) return VentureDepth.Full;
        return studio.EmployeeCount > 3 || c.ProfitableServiceQuarters > 0 || studio.LastQuarterRevenue > 0
            ? VentureDepth.Standard : VentureDepth.Light;
    }

    internal double VentureDraw(AIStudio studio, int month, int salt)
    {
        unchecked {
            ulong key = (ReplayStreams?.Seed ?? AnnualHistory?.WorldSeed ?? 0UL) ^ ((ulong)(uint)month << 32) ^ (uint)salt;
            foreach (char ch in studio.Name) key = (key ^ ch) * 1099511628211UL;
            key = (key ^ (key >> 30)) * 0xbf58476d1ce4e5b9UL;
            key = (key ^ (key >> 27)) * 0x94d049bb133111ebUL;
            return ((key ^ (key >> 31)) >> 11) / 9007199254740992.0;
        }
    }

    // Only unsolicited planning is time-sliced. Contracts, training, payroll and insolvency stay monthly.
    internal bool VenturePlanningDue(AIStudio studio, CompetitorLegalCompany company, int month)
    {
        if (company == null || company.Id <= 0) return true;
        if (studio.EmployeeCount <= 0) return false;
        int cadence = VentureDetail(studio) switch { VentureDepth.Full => 1, VentureDepth.Standard => 3, _ => 12 };
        return month % cadence == company.Id % cadence;
    }

    internal bool EcoPeripheral(AIStudio studio) => studio != null && studio.EmployeeCount < 10 &&
        PopulationCompany(studio.Name) is { Id: > 0, Tier: CompetitorTier.Specialist, Divisions.Count: <= 1 } &&
        !ControlsCorporateStudio(studio);

    internal decimal EcoResearchThreshold(AIStudio studio)
    {
        var company = PopulationCompany(studio.Name);
        bool unit = company?.Divisions.Any(d => d.Kind is EmpireKind.Compiler or EmpireKind.OS or EmpireKind.Software or EmpireKind.Engine or EmpireKind.ArchitectureLab) == true;
        var domain = TechDepartmentActive(studio, EmpireKind.Compiler) ? TalentMarketDomain.Languages :
            TechDepartmentActive(studio, EmpireKind.OS) ? TalentMarketDomain.Systems : TalentMarketDomain.Software;
        bool signed = Recruitment.Pending.Any(h => h.Company == studio.Name && h.Person.Domain == domain);
        bool staffed = F19SignedRivalRoster(studio).Any(person => person.Domain == domain);
        decimal salary = Math.Max(0m, (decimal)RivalRegionalStartingPay(studio));
        return (unit ? 0m : GroupSetupCost) + (signed || staffed ? 0m : 6000m) +
            (staffed ? 0m : 3m * salary) + EcoFirstResearchReserve(studio);
    }

    internal bool EcoResearchFunded(AIStudio studio) => studio is { IsOperating: true } &&
        EcoResearchFreeCash(studio) >= EcoResearchThreshold(studio);

    internal bool EcoCanResearch(AIStudio studio, EmpireKind? product = null)
    {
        if (studio == null) return false;
        if (!EcoPeripheral(studio)) return true;
        if (product.HasValue && PopulationCompany(studio.Name) is {} company &&
            (company.Divisions.Any(d => d.Kind == product.Value) ||
             company.Divisions.Count == 0 && EcoPopulationIndustry(company.Asset) == product.Value)) return true;
        return EcoResearchFunded(studio);
    }
}
