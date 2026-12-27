#if DEBUG
using System;
using System.Linq;

public partial class GameManager
{
    internal int EcoVendorRegression()
    {
        EcoAssertVendorBook();
        var s = _competitor.OperatingStudios.First(x => x.EmployeeCount > 0 && F17IndependentCompany(x.Name) &&
            PopulationCompany(x.Name) is { Id: > 0, InRestructuring: false } && FindRivalFirm(x.Name) == null && F17VendorCapacity(x) > 0);
        var c = PopulationCompany(s.Name);
        var old = (c.Tier, c.Divisions, s.Releases, Industry.F17RivalCommissions, Industry.EcoVendorReceipts);
        try {
            c.Tier = CompetitorTier.Specialist;
            c.Divisions = new() { new() { Kind = EmpireKind.Software } };
            s.Releases = new();
            Industry.EcoVendorReceipts = new() { [s.Name] = new() { new(3, 75, 1) } };
            if (EcoVendorQuarterRevenue(s.Name, 2) != 0 || EcoVendorQuarterRevenue(s.Name, 5) != 75 || EcoVendorQuarterRevenue(s.Name, 8) != 0)
                throw new InvalidOperationException("Quarter end receipt counted outside its close");
            var order = F17QuoteNamedCommission(CommissionService.Art, 75, GameMonth + 2, s) with { Signed = GameMonth - 1 };
            Industry.F17RivalCommissions = new() { new("test-buyer", 1, order) };
            if (!F17VendorAssignments().Contains(order)) throw new InvalidOperationException("Missing vendor assignment");
            EcoAssertVendorContinuity(s);
            return 1;
        } finally { (c.Tier, c.Divisions, s.Releases, Industry.F17RivalCommissions, Industry.EcoVendorReceipts) = old; }
    }

    // Isolated replay only. Supply a live, staffed software specialist before promotion.
    internal void EcoAssertVendorContinuity(AIStudio studio)
    {
        var c = PopulationCompany(studio.Name);
        if (!EcoIsSpecialistVendor(studio.Name) || studio.Releases.Count != 0 || !EcoCanSupplyServices(studio, CommissionService.Art))
            throw new InvalidOperationException("Expected an eligible zero-release vendor");
        var orders = F17VendorAssignments().Where(x => x.F17Vendor == studio.Name).ToArray();
        var wallet = studio.Wallet;
        bool advertised = F17CommissionVendors(CommissionService.Art).Contains(studio);
        try {
            c.Tier = CompetitorTier.Full;
            if (EcoIsSpecialistVendor(studio.Name) || !EcoCanSupplyServices(studio, CommissionService.Art) ||
                F17CommissionVendors(CommissionService.Art).Contains(studio) != advertised ||
                orders.Any(x => !F17VendorAssignments().Contains(x)))
                throw new InvalidOperationException("Promotion disrupted supply or delivery");
            c.InRestructuring = true;
            if (EcoCanSupplyServices(studio)) throw new InvalidOperationException("Frozen company submitted a new bid");
        } finally { c.Tier = CompetitorTier.Specialist; c.InRestructuring = false; }
        if (studio.Wallet != wallet || studio.Releases.Count != 0) throw new InvalidOperationException("Eligibility mutated the studio");
    }

    internal void EcoAssertVendorBook()
    {
        foreach (var (name, months) in Industry.EcoVendorReceipts) {
            if (months.Count > 12 || months.Select(x => x.Month).Distinct().Count() != months.Count ||
                months.Any(x => x.Revenue <= 0 || x.Delivered <= 0)) throw new InvalidOperationException("Bad vendor book: " + name);
            var stats = EcoVendorPerformance(name);
            if (stats.Revenue != Enumerable.Range(0, 4).Sum(i => EcoVendorQuarterRevenue(name, GameMonth - 3 * i)))
                throw new InvalidOperationException("Quarter boundary mismatch: " + name);
        }
        var orders = Industry.F17RivalCommissions;
        if (orders.Any(c => c.Buyer == c.Order.F17Vendor || c.Order.F17Escrow <= 0 || c.Order.F17Failed || c.Order.Delivered) ||
            orders.Select(c => (c.Buyer, c.WorkSerial)).Distinct().Count() != orders.Count)
            throw new InvalidOperationException("Invalid procurement escrow or duplicate work");
    }
}
#endif
