using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using WorldEconomy;

// Each row is an actual booking, including the month in which the company took possession.
internal sealed record StudioOfficeLease([property: JsonRequired] string Region, [property: JsonRequired] HouseTier Tier,
    [property: JsonRequired] int Units, [property: JsonRequired] int SignedMonth)
{
    public decimal Unpaid { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? RentPerUnit { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? MoveCostPerUnit { get; init; }
    internal long Seats => Units * (long)HouseData.Data[Tier].Capacity;
    internal decimal Area => Units * (decimal)HouseData.Data[Tier].Size.X * (decimal)HouseData.Data[Tier].Size.Z;
    internal decimal ExactRent => Units * (RentPerUnit ?? (decimal)RoomManager.BaseOfficeRent(Tier));
}

internal readonly record struct StudioOfficeOrder(StudioOfficeLease Full, StudioOfficeLease Tail)
{
    internal double MoveCost => Cost(Full) + Cost(Tail);
    internal double AdditionalRent => (double)((Full?.ExactRent ?? 0) + (Tail?.ExactRent ?? 0));
    private static double Cost(StudioOfficeLease lease) => lease == null ? 0 : lease.Units *
        (double)(lease.MoveCostPerUnit ?? (decimal)HouseData.Data[lease.Tier].MoveCost);
}

public partial class AIStudio
{
    internal long? OfficeSeats => Payroll?.Offices?.Sum(l => l.Seats);
    internal float OfficeRent => (float)(Payroll?.Offices?.Sum(l => l.ExactRent) ?? 0);

    // Keep signed space. Prefer a new booking only when it improves the setup or rent
    // without increasing the other, since signed offices have no fixed expiry.
    internal StudioOfficeOrder QuoteOffice(string region, int localStaff, int month, bool firstSite = true)
    {
        long capacity = 0;
        if (Payroll?.Offices is {} offices) foreach (var lease in offices)
            if (lease.Region == region) capacity += lease.Seats;
        int missing = (int)Math.Max(0, localStaff - capacity);
        if (missing == 0) return default;
        decimal index = (CashManager ?? Services.GameManager)?.StudioOfficeCostIndex(region) ?? 1;
        StudioOfficeLease Lease(HouseTier tier, int units) {
            var lease = new StudioOfficeLease(region, tier, units, month);
            return index == 1 ? lease : lease with {
                RentPerUnit = (decimal)RoomManager.BaseOfficeRent(tier) * index,
                MoveCostPerUnit = (decimal)HouseData.Data[tier].MoveCost * index
            };
        }
        int largest = HouseData.Data[HouseTier.HighRise].Capacity;
        int buildings = missing / largest, rest = missing % largest;
        StudioOfficeLease full = buildings == 0 ? null : Lease(HouseTier.HighRise, buildings);
        bool garageAvailable = firstSite && buildings == 0 && Payroll?.Offices is not { Count: > 0 };
        var tier = garageAvailable ? HouseTier.Garage : HouseTier.SmallOffice;
        while (HouseData.Data[tier].Capacity < rest) tier = HouseData.NextTier(tier);
        var best = new StudioOfficeOrder(full, rest == 0 ? null : Lease(tier, 1));
#if DEBUG
        if (Godot.OS.GetEnvironment("ECO_AI_OFFICE_LEGACY") == "1") return best;
#endif
        int smallSeats = HouseData.Data[HouseTier.SmallOffice].Capacity;
        StudioOfficeLease SmallOffices(int seats) {
            if (seats <= 0) return null;
            int units = (int)(((long)seats + smallSeats - 1) / smallSeats);
            return Lease(HouseTier.SmallOffice, units);
        }
        void Compare(StudioOfficeOrder candidate) {
            if (candidate.MoveCost <= best.MoveCost && candidate.AdditionalRent <= best.AdditionalRent &&
                (candidate.MoveCost < best.MoveCost || candidate.AdditionalRent < best.AdditionalRent))
                best = candidate;
        }
        Compare(new(SmallOffices(missing), null));
        if (garageAvailable) {
            int garageSeats = HouseData.Data[HouseTier.Garage].Capacity;
            Compare(new(SmallOffices(missing - garageSeats), Lease(HouseTier.Garage, 1)));
        }
        return best;
    }

    internal void SignOffices(StudioOfficeOrder order)
    {
        if (order.Full == null && order.Tail == null) return;
        if ((decimal)order.MoveCost > Wallet.Available) throw new InvalidOperationException("Unfunded office booking");
        Payroll ??= new();
        PostCash(-order.MoveCost, StudioCashKind.Expense, "office_move", exact: -(decimal)order.MoveCost);
        Payroll.QuarterCosts += (float)order.MoveCost;
        Payroll.Offices ??= new();
        if (order.Full != null) Payroll.Offices.Add(order.Full);
        if (order.Tail != null) Payroll.Offices.Add(order.Tail);
    }

    internal void HouseOperatingRoster(string region, int staff, int month)
    {
        var order = QuoteOffice(region, staff, month);
        if (order.Full == null && order.Tail == null) return;
        double cash = (double)Wallet.Available - SeniorPayrollDue - MonthlyStaffCost;
        if (order.MoveCost + order.AdditionalRent > cash) {
            // A cash-poor incumbent can fill part of its shortfall and retry next month.
            int low = 0, high = staff;
            while (low < high) {
                int count = low + (int)(((long)high - low + 1) / 2);
                var part = QuoteOffice(region, count, month);
                if (part.MoveCost + part.AdditionalRent <= cash) low = count;
                else high = count - 1;
            }
            order = QuoteOffice(region, low, month);
        }
        SignOffices(order);
    }
}

public partial class GameManager
{
    internal decimal StudioOfficeCostIndex(string region)
    {
        if (!HasIndustryCampaign || !EconomicRegionCatalog.IsActive(region)) return 1;
        double basis = EconomicRegionCatalog.IsEmerging(region) ? OpeningRegionalRules.Regions.First(r => r.Id == region).Labor : 1;
        return (decimal)basis * (EconomicRegion(region)?.Next.RentIndex ?? 1);
    }

    internal string StudioOfficeRegion(AIStudio studio) => HasIndustryCampaign && studio != null && PopulationCompany(studio.Name) is {} c
        ? (c.RegisteredOffice ?? ResolveCompanyOffice(c)).Region : null;

    // Use the same assignment priority as the regional employment census. The remaining
    // roster includes independently contracted staff who have no known division site.
    private Dictionary<string,int> OfficeRoster(AIStudio studio, int additionalStaff = 0)
    {
        var rows = new Dictionary<string,int>(StringComparer.Ordinal);
        string home = StudioOfficeRegion(studio);
        int remaining = checked(studio.EmployeeCount + additionalStaff);
        if (HasIndustryCampaign && PopulationCompany(studio.Name) is {} company) {
            if (FindRivalFirm(studio.Name) is {} firm) foreach (var holding in firm.EmpireHoldings)
                Assign(holding.FabRegion ?? home, holding.RetainedStaff);
            int divisionalStaff = remaining;
            for (int i = 0; i < company.Divisions.Count; i++) {
                var division = company.Divisions[i];
                int staff = additionalStaff == 0 ? division.Staff : PopulationUnitStaff(company, divisionalStaff, i);
                Assign(division.Hub ?? home, staff);
            }
        }
        Assign(home, remaining);
        return rows;
        void Assign(string region, int staff) {
            int count = Math.Min(remaining, staff);
            if (count <= 0) return;
            string key = region ?? "";
            rows[key] = rows.GetValueOrDefault(key) + count;
            remaining -= count;
        }
    }

    internal void HouseStudioRoster(AIStudio studio, int month)
    {
        if (studio.Payroll?.BilledMonth >= month) return;
        foreach (var (region, count) in OfficeRoster(studio))
            studio.HouseOperatingRoster(region.Length == 0 ? null : region, count, month);
    }

    private (decimal MoveCost, decimal Rent) QuoteStudioHiringOffices(AIStudio studio, int hires, List<StudioOfficeOrder> orders = null)
    {
        decimal move = 0, rent = 0;
        bool firstSite = true;
        foreach (var (region, count) in OfficeRoster(studio, hires)) {
            var order = studio.QuoteOffice(region.Length == 0 ? null : region, count, GameMonth, firstSite);
            if (order == default) continue;
            firstSite = false;
            move += (decimal)order.MoveCost;
            rent += (order.Full?.ExactRent ?? 0) + (order.Tail?.ExactRent ?? 0);
            orders?.Add(order);
        }
        return (move, rent);
    }

    internal bool TryBookStudioHire(AIStudio studio, int hires, double fee, double additionalWages)
    {
        if (hires <= 0 || fee < 0 || additionalWages < 0 || !double.IsFinite(fee + additionalWages)) return false;
        if (EcoGameStartupProtected(studio)) return false;
        var orders = new List<StudioOfficeOrder>();
        var quote = QuoteStudioHiringOffices(studio, hires, orders);
        double budget = (double)studio.Wallet.Available - StudioHiringLiabilities(studio) - studio.MonthlyStaffCost;
        if (budget < fee + (double)quote.MoveCost + (double)quote.Rent + additionalWages) return false;
        foreach (var order in orders) studio.SignOffices(order);
        return true;
    }

    private float StudioPoolStartingSalary(AIStudio studio) => StaffPolicy.RoundWage(Employee.StartingPay(1) *
        (float)CurrentRegionalWageIndex(StudioOfficeRegion(studio) ?? HomeRegion));

    private readonly record struct StudioPoolHireQuote(long Fee, decimal MoveCost, decimal Wages, decimal Rent)
    {
        internal decimal Upfront => Fee + MoveCost;
        internal decimal Monthly => Wages + Rent;
    }

    private StudioPoolHireQuote QuoteStudioPoolHire(AIStudio studio, int hires, List<StudioOfficeOrder> orders = null)
    {
        var office = QuoteStudioHiringOffices(studio, hires, orders);
        decimal wages = (decimal)(double)studio.QuotedSalary(StudioPoolStartingSalary(studio), IndustryDepartment.Production) * hires;
        return new(EmployeeStaffingCosts.Recruitment(hires), office.MoveCost, wages, office.Rent);
    }

    private decimal StudioPoolHiringBudget(AIStudio studio, int months)
    {
        var payroll = studio.Payroll;
        decimal loanDue = HasIndustryCampaign
            ? Court.Companies.GetValueOrDefault(CompetitorCompanyId(studio.Name))?.TermLoan?.Installments.Sum(row => row.Total) ?? 0 : 0;
        double wages = studio.ContractWages();
        if (!double.IsFinite(wages) || wages >= (double)decimal.MaxValue / months) return -1;
        decimal rent = payroll?.Offices?.Sum(lease => lease.ExactRent) ?? 0;
        return studio.Wallet.Available - (payroll?.WageBalance ?? 0) - (payroll?.RentBalance ?? 0) - loanDue -
            months * ((decimal)wages + rent);
    }

    internal bool TryHireStudioPoolStaff(AIStudio studio, int hires)
    {
        if (studio is not { IsOperating: true, EmployeeCount: >= 0 } || hires <= 0 || hires > int.MaxValue - studio.EmployeeCount) return false;
        if (EcoGameStartupProtected(studio)) return false;
        var orders = new List<StudioOfficeOrder>();
        var quote = QuoteStudioPoolHire(studio, hires, orders);
        if (StudioPoolHiringBudget(studio, 1) < quote.Upfront + quote.Monthly) return false;

        foreach (var order in orders) studio.SignOffices(order);
        studio.PostCash(-quote.Fee, StudioCashKind.Payroll, "regional-hires", exact: -quote.Fee);
        studio.SignStaff("talent-pool", StudioPoolStartingSalary(studio), IndustryDepartment.Production, hires);
        studio.Payroll.QuarterCosts += quote.Fee;
        return true;
    }

    internal static void AddStudioOfficeCensus(Dictionary<Area,RegionalCensus> census, AIStudio studio)
    {
        if (!studio.IsOperating || studio.Payroll?.Offices == null) return;
        foreach (var lease in studio.Payroll.Offices) {
            if (lease.Region == null) continue;
            var region = EconomyArea(lease.Region);
            var row = census[region];
            census[region] = row with { Floor = row.Floor + lease.Area, Occupied = row.Occupied + lease.Area };
        }
    }

    internal void PostStudioLeasePayment(AIStudio studio, StudioOfficeLease lease, decimal paid)
    {
        if (!HasIndustryCampaign || lease.Region == null || paid <= 0) return;
        decimal paidArea = lease.Area * paid / lease.ExactRent;
        // Cash can retain a positive decimal remainder smaller than a measurable area fraction.
        if (paidArea == 0) return;
        PostEconomy(KernelPhase == IndustryKernelPhase.Organization ? GameMonth : KernelNextBookMonth, IndustryReplay.StudioKey(studio.Name), "office-lease", lease.Region + "/" + lease.Tier,
            EconomyArea(lease.Region), new FactorBill(Factor.LeaseM2Month, paidArea, paid));
    }
}
