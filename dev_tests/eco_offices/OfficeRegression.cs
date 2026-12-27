#if DEBUG
using System;
using System.Linq;
using System.Text.Json;
public sealed partial class TalentMarket
{
    internal void SeedOfficeApplicants(int month, int year) => Fill(8, month, year, TalentSource.Graduate, null,
        new[] { new CareerRegionWeight("SAS", 1) });
}
public partial class GameManager
{
    internal void VerifyEcoOffices()
    {
        VerifyRivalOfficeQuotes();
        _res.Money = 8_000_000;
        Recruitment.SeedOfficeApplicants(GameMonth, IndustryYear);
        var bids = Enum.GetValues<TalentMarketDomain>().SelectMany(d => EcoHireQuotes("IND", d, 25)).OrderBy(q => q.Salary).Take(2).ToArray();
        if (bids.Length != 2) throw new Exception("Need two available SAS applicants");
        var first = bids[0]; var second = bids[1];
        void Check(bool test, string name) { if (!test) throw new InvalidOperationException(name); }
        var before = _res.Money;
        var options = EcoOfficeOptions(1);
        var q = options.Single(x => x.Area == "IND");
        Check(q.Region == "SAS" && q.RentSource == "regional" && options.Single(x => x.Area == "NA").Region == "NA", "site");
        Check(!TryOpenEcoOffice(q with { Setup = 0 }, out var error) && error == "stale" && before == _res.Money, "tampered");
        Check(TryOpenEcoOffice(q, out _) && Math.Abs(before - _res.Money - (double)q.Setup) < 1, "capex");
        Check(!TryOpenEcoOffice(q, out error) && error == "open", "duplicate");
        before = _res.Money;
        Check(TryEcoOfficeHire("IND", first, false, out _) && before - _res.Money == first.Fees, "bid");
        Check(!TryEcoOfficeHire("IND", first, true, out error) && error == "pending", "duplicate bid");
        Check(!TryEcoOfficeHire("IND", second, false, out error) && error == "full", "reservation");
        Check(TryEcoOfficeHire("IND", second, true, out _), "remote");
        var copy = JsonSerializer.Deserialize<EcoOfficeBook>(JsonSerializer.Serialize(Industry.OfficeNetwork));
        var sample = new IndustryCampaignData { OfficeNetwork = copy };
        ValidateEcoOffices(sample, GameMonth);
        copy.Staff.Add(999999, new("IND", false));
        try { ValidateEcoOffices(sample, GameMonth); throw new Exception("overbooked"); } catch (JsonException) {}
        Check(EcoOfficeEmployment().Sum(x => x.Count) == _empMgr.Employees.Count + Empire.Divisions.Sum(d => d.Staff), "census");
    }
    private void VerifyRivalOfficeQuotes()
    {
        bool legacy = Godot.OS.GetEnvironment("ECO_AI_OFFICE_LEGACY") == "1";
        void Check(bool condition, string label) {
            if (!condition) throw new InvalidOperationException("rival office: " + label);
        }
        foreach (string region in EconomicRegionCatalog.ActiveIds) {
            var studio = new AIStudio { Name = "QA Office Quote", Money = 4_000_000, EmployeeCount = 26 };
            decimal index = StudioOfficeCostIndex(region);
            foreach (int staff in new[] { 0, 2, 3, 5, 6, 7, 12, 13, 25, 26, 27, 28, 29, 30, 31, 32, 33, 50, 51, int.MaxValue }) {
                var order = studio.QuoteOffice(region, staff, 1);
                Check(order.Equals(studio.QuoteOffice(region, staff, 1)), $"deterministic {region}/{staff}");
                Check((order.Full?.Seats ?? 0) + (order.Tail?.Seats ?? 0) >= staff, $"seat coverage {region}/{staff}");
                if (staff is >= 26 and <= 33) {
                    double maxSetup = (double)((legacy ? 2_500_000m : 560_000m) * index);
                    double maxRent = (double)((legacy ? 120_000m : 35_000m) * index);
                    Check(order.MoveCost <= maxSetup + .001 && order.AdditionalRent <= maxRent + .001, $"cost {region}/{staff}");
                }
            }
        }
        var funded = new AIStudio { Name = "QA Office Funded", Money = 900_000, EmployeeCount = 26 };
        funded.HouseOperatingRoster("NA", 26, 1);
        if (!legacy) Check(funded.OfficeSeats >= 26, "fully housed below old setup price");
        else Check(funded.OfficeSeats < 26, "legacy price requires partial booking");
        var studioBefore = funded.Wallet;
        var officesBefore = funded.Payroll.Offices.ToArray();
        if (!legacy) {
            funded.HouseOperatingRoster("NA", 26, 2);
            Check(funded.Wallet == studioBefore && funded.Payroll.Offices.SequenceEqual(officesBefore), "no second setup payment");
        }
        funded.BillStaff(2);
        var paid = funded.Wallet;
        funded.BillStaff(2);
        Check(funded.Wallet == paid, "duplicate month rent or payroll");
        var copy = JsonSerializer.Deserialize<StudioPayroll>(JsonSerializer.Serialize(funded.Payroll));
        copy.Validate(funded.EmployeeCount);
        Check(copy.Offices.SequenceEqual(funded.Payroll.Offices), "contract prices survive serialization");
        funded.Payroll = copy;
        if (!legacy) Check(funded.QuoteOffice("NA", 26, 3) == default, "loaded seats fill demand");
        var existing = new StudioOfficeLease("NA", HouseTier.HighRise, 1, 1) { RentPerUnit = 121_000 };
        var incumbent = new AIStudio { Name = "QA Office Incumbent", Money = 1_000_000, EmployeeCount = 51, Payroll = new() { Offices = [existing] } };
        incumbent.HouseOperatingRoster("NA", 51, 2);
        Check(incumbent.Payroll.Offices.First() == existing && incumbent.OfficeSeats == 55 &&
            incumbent.OfficeRent == 126_000, "preserve existing contract and add only the deficit");
        var poor = new AIStudio { Name = "QA Office Unfunded", Money = 0, EmployeeCount = 33 };
        poor.HouseOperatingRoster("NA", 33, 1);
        Check(poor.OfficeSeats == null && poor.Wallet.Available == 0, "cash protection");
        var small = new AIStudio { Name = "QA Office Garage", Money = 1_000_000, EmployeeCount = 2 };
        small.HouseOperatingRoster("NA", 2, 1);
        Check(small.Payroll.Offices.Single().Tier == HouseTier.Garage &&
            small.QuoteOffice("EA", 2, 2).Tail?.Tier != HouseTier.Garage, "one garage per company");
        Godot.GD.Print($"RIVAL_OFFICE_QUOTE_PASS legacy={legacy} regions={EconomicRegionCatalog.ActiveIds.Count}");
    }

    internal void VerifyEcoOfficeClose()
    {
        var cash = _res.Money;
        var debt = Empire.Arrears;
        if (Industry.OfficeNetwork.Closed != GameMonth || Industry.OfficeNetwork.Offers.Keys.Any(id => !EcoHireLive(id)))
            throw new Exception("unsettled month or stale reservation");
        CloseEcoOfficesMonth();
        if (cash != _res.Money || debt != Empire.Arrears || Industry.OfficeNetwork.Closed != GameMonth)
            throw new Exception("duplicate rent");
        foreach (var (id,p) in Industry.OfficeNetwork.Staff) {
            var e = _empMgr.Employees.Single(e => e.Id == id);
            if (_workplace.People[id].Occupied != null || TalentWorkRegion(e) != OfficeRegion(p.Area) ||
                WorkplaceCurrent(e, WorkRole.Program) <= 0) throw new Exception("posting");
        }
    }
}
#endif
