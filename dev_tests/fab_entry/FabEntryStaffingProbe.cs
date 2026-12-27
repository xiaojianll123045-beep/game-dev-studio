#if DEBUG
using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    internal string[] ProbeFabEntryStaffing()
    {
        var require = FabEntryProbe.Require;
        require(GameMonth == 0 && StepIndustryMonth(), "expected a fresh committed month for staffing fixtures");
        var sites = FoundryMarketRules.Config.Value.Available(WorldTechnology.IsAvailable)
            .OrderBy(site => site.Id, StringComparer.Ordinal).Take(2).ToArray();
        if (sites.Length < 2) return ["two-available-foundries"];
        var first = sites[0];
        var second = sites[1];
        var owner = FundPopulationStartup(EmpireKind.Fab, null, null, 16, null, 500_000, officeRegion: first.Region);
        var peer = FundPopulationStartup(EmpireKind.Fab, null, null, 8, null, 500_000, officeRegion: second.Region);
        require(owner != null && peer != null, "could not create two independent staffed Fab fixtures");
        int ownerId = PopulationCompany(owner.Name).Id, peerId = PopulationCompany(peer.Name).Id;
        var ownerFab = PopulationById(ownerId).Divisions.Single(division => division.Kind == EmpireKind.Fab);
        var peerFab = PopulationById(peerId).Divisions.Single(division => division.Kind == EmpireKind.Fab);
        var lines = HardwareDevelopment.EcoFoundries;
        var baseline = RegionalFoundries().ToDictionary(site => site.Id, site => site.MonthlyUnits, StringComparer.Ordinal);
        var a = new EcoFoundryLine(ownerId, first.Id, 12, GameMonth, GameMonth + 100, 44_000m);
        var b = a with { Site = second.Id };
        var other = b with { Owner = peerId };
        int start = lines.Count;
        try
        {
            Seat(8);
            var equal = a with { };
            Test("same-value-8", 12, 0, a, equal);
            require(EcoLineUnits(a) == 12 && EcoLineUnits(equal) == 0, "same-value lines require separate per-row allocation");
            CheckFee(RegionalFoundries().Single(site => site.Id == first.Id), 1200m, 0m);
            require(PreviewEcoFoundryCommissioningUnits(ownerId, second.Id, 12, GameMonth + 4) == 0,
                "a fully assigned owner cannot staff an additional proposal");
            Seat(16);
            Test("same-value-16", 24, 0, a, equal);
            Seat(12);
            Test("same-value-12", 18, 0, a, equal);
            require(EcoLineUnits(a) == 12 && EcoLineUnits(equal) == 6, "same-value lines must preserve the first crew and share only the remainder");
            var equalSite = RegionalFoundries().Single(site => site.Id == first.Id);
            CheckFee(equalSite, 1800m, 0m);

            Seat(8);
            SetLines(a, b);
            int firstUnits = Added(first.Id), secondUnits = Added(second.Id);
            require(firstUnits == 12 && secondUnits == 0, "an owner reused staff across sites or ignored stable line order");
            CheckFee(RegionalFoundries().Single(site => site.Id == first.Id), firstUnits * 100m, 0m);
            CheckFee(RegionalFoundries().Single(site => site.Id == second.Id), secondUnits * 100m, 0m);
            Test("existing-line-before-new-line", 12, 0, b, a with { Ready = GameMonth - 1 });
            CheckFee(RegionalFoundries().Single(site => site.Id == first.Id), 1200m, 0m);
            CheckFee(RegionalFoundries().Single(site => site.Id == second.Id), 0m, 0m);
            Test("expired-and-building", 0, 12, a with { Ready = GameMonth - 1, Expires = GameMonth },
                a with { Ready = GameMonth + 1 }, b);
            require(PreviewEcoFoundryCommissioningUnits(ownerId, first.Id, 12, GameMonth) == 0,
                "ready crews cannot be reused by a commissioning preview");
            Test("different-owners", 12, 12, a, other);
            CheckFee(RegionalFoundries().Single(site => site.Id == second.Id), 0m, 1200m);
            Seat(0);
            Test("owner-without-employees", 0, 12, a, b, other);
            CheckFee(RegionalFoundries().Single(site => site.Id == second.Id), 0m, 1200m);
        }
        finally { lines.RemoveRange(start, lines.Count - start); }
        return [];

        void Seat(int staff)
        {
            owner.EmployeeCount = ownerFab.Staff = staff;
            peer.EmployeeCount = peerFab.Staff = 8;
            require(EcoFabStaff(ownerId) == staff && EcoFabStaff(peerId) == 8, "employee fixture is not using production staff eligibility");
        }

        void SetLines(params EcoFoundryLine[] sample)
        {
            lines.RemoveRange(start, lines.Count - start);
            lines.AddRange(sample);
        }

        int Added(string site) => RegionalFoundries().Single(row => row.Id == site).MonthlyUnits - baseline[site];

        void Test(string label, int firstExpected, int secondExpected, params EcoFoundryLine[] sample)
        {
            SetLines(sample);
            int firstAdded = Added(first.Id), secondAdded = Added(second.Id);
            require(firstAdded == firstExpected && secondAdded == secondExpected,
                $"{label} active capacity expected={firstExpected}/{secondExpected} actual={firstAdded}/{secondAdded}");
            GD.Print($"FAB STAFFING {label} ownerEmployees={owner.EmployeeCount} active={firstAdded}/{secondAdded}");
        }

        void CheckFee(RegionalFoundry site, decimal ownerExpected, decimal peerExpected)
        {
            decimal ownerBefore = owner.Wallet.Available, peerBefore = peer.Wallet.Available;
            var ownerVouchers = owner.CashCompany.CashBook.Vouchers;
            var peerVouchers = peer.CashCompany.CashBook.Vouchers;
            int ownerStart = ownerVouchers.Count, peerStart = peerVouchers.Count;
            // This invoice gives exactly 100 currency per unit of effective staffed capacity.
            EcoPayFoundryOperators(site, site.MonthlyUnits * 400m);
            require(owner.Wallet.Available - ownerBefore == ownerExpected && peer.Wallet.Available - peerBefore == peerExpected &&
                Fees(ownerVouchers.Skip(ownerStart)) == ownerExpected && Fees(peerVouchers.Skip(peerStart)) == peerExpected,
                $"{site.Id} payout does not reconcile effective capacity {ownerExpected}/{peerExpected}");
            GD.Print($"FAB STAFFING settlement site={site.Id} paid={ownerExpected}/{peerExpected}");

            decimal Fees(System.Collections.Generic.IEnumerable<StudioCashVoucher> rows) => rows.Where(row =>
                row.Month == GameMonth && row.Kind == StudioCashKind.Contract && row.Source == "eco-foundry/" + site.Id)
                .Sum(row => row.ExactAmount ?? 0m);
        }
    }
}
#endif
