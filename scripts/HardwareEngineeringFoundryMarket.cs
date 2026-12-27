using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using Godot;
using WorldEconomy;

internal sealed record RegionalFoundry(string Id,string Region,int BenchmarkYear,string RequiredTech,double PriceFactor,int MonthlyUnits,int LeadMonths, int MaxProcess = 8, int FrontierLag = 0)
{
    // The spot invoice apportions the same staffed capacity used to quote this supply.
    [System.Text.Json.Serialization.JsonIgnore]
    internal ImmutableArray<(EcoFoundryLine Line, int Units)> EcoCapacity { get; init; }
}
internal sealed record FoundryMarketRules(int MinMonths,int MaxMonths,RegionalFoundry[] Offers, int MaximumLineExpansions, double LineExpansionPriceFactor, FoundryLogisticsRules Logistics)
{
    internal static readonly Lazy<FoundryMarketRules> Config = new(() => JsonSerializer.Deserialize<FoundryMarketRules>(
        FileAccess.GetFileAsString("res://scripts/world_economy/foundry_market.json")));
    internal RegionalFoundry[] Available(Func<string, bool> proven) => Offers.Where(f => f.RequiredTech == null || proven(f.RequiredTech))
        .GroupBy(f => f.Id,StringComparer.Ordinal).Select(group => group.MaxBy(f => f.BenchmarkYear))
        .OrderBy(f => f.Id,StringComparer.Ordinal).ToArray();
}

public sealed class FoundryCommitment
{
    public string Foundry { get; set; }
    public string Region { get; set; }
    public string Supplier { get; set; }
    public int Product { get; set; }
    public string ChipId { get; set; }
    public string OwnerId { get; set; }
    public int Process { get; set; }
    public bool DepositInEscrow { get; set; }
    public int Start { get; set; }
    public int End { get; set; }
    public int LastClose { get; set; } = -1;
    public int Units { get; set; }
    public int Lead { get; set; }
    public int Used { get; set; }
    public decimal LockedUnitPrice { get; set; }
    public FixF21ForeignAmount ForeignUnit { get; set; }
    public decimal UnpaidMinimum { get; set; }
    public decimal PrepaidShare { get; set; }
    public decimal MinimumShare { get; set; }

    internal bool Valid(bool allowLegacyRegion = false) => !string.IsNullOrWhiteSpace(Foundry) &&
        (allowLegacyRegion && Region == null || Enum.TryParse<Area>(Region, out _)) &&
        (ChipId == null ? Product > 0 : !string.IsNullOrWhiteSpace(ChipId)) && Process is >= 0 and <= 8 &&
        Start > 0 && End > Start && Units > 0 && Lead > 0 && Used >= 0 && Used <= Units &&
        LockedUnitPrice > 0 && UnpaidMinimum >= 0 && PrepaidShare is >= 0 and < 1 &&
        MinimumShare >= PrepaidShare && MinimumShare <= 1;
}

public sealed partial class HardwareEngineeringState
{
    public List<FoundryCommitment> FoundryCommitments { get; set; } = [];
}

public partial class GameManager
{
    private RegionalFoundry[] RegionalFoundries()
    {
        var sites = FoundryMarketRules.Config.Value.Available(WorldTechnology.IsAvailable);
        if (!HasIndustryCampaign || HardwareDevelopment.EcoFoundries.Count == 0) return sites;
        var availableSites = sites.Select(site => site.Id).ToHashSet(StringComparer.Ordinal);
        var extra = AllocateEcoFoundryCapacity(GameMonth, availableSites).Where(row => row.Units > 0)
            .ToLookup(row => row.Line.Site, StringComparer.Ordinal);
        return sites.Select(site => {
            if (!extra.Contains(site.Id)) return site;
            var capacity = extra[site.Id].ToImmutableArray();
            return site with { MonthlyUnits = checked(site.MonthlyUnits + capacity.Sum(row => row.Units)), EcoCapacity = capacity };
        }).ToArray();
    }
    private (RegionalFoundry Site, int Units) FirstContractSite(IndustryBid bid, int lane, int start, int end, (double Wafer, double Packages) load)
    {
        foreach (var site in OrderFoundries(RegionalFoundries(), bid)) {
            int units = B08FoundryContractRoom(site, lane, start, end, load);
            if (units > 0) return (site, units);
        }
        return (null, 0);
    }

    private static IOrderedEnumerable<RegionalFoundry> OrderFoundries(IEnumerable<RegionalFoundry> foundries, IndustryBid bid) =>
        bid == IndustryBid.Economy ? foundries.OrderBy(f => f.PriceFactor).ThenBy(f => f.LeadMonths) :
            foundries.OrderBy(f => f.LeadMonths).ThenBy(f => f.PriceFactor);

    private RegionalFoundry SpotFoundry(IndustryHardwareBlueprint board, int month,
        Dictionary<(string Supplier, int Process), double> preview = null, Func<RegionalFoundry, bool> eligible = null,
        double b08Load = 1, double packageLoad = 1)
    {
        int process = board.ChipId != null ? 0 : FoundryProcess(board);
        var available = RegionalFoundries().Where(f => (eligible == null || eligible(f)) &&
            B08RemainingSpotUnits(f, month, process, b08Load, preview, packageLoad) > 0);
        return OrderSpotFoundries(available, board.Bid, process, month, f => f.LeadMonths).FirstOrDefault();
    }

    private string FoundryDisplay(RegionalFoundry foundry) => Loc.Tr("opening.area." + foundry.Region);
    private double FoundryUnitPrice(IndustryHardwareProduct product, RegionalFoundry foundry) =>
        ApplyProductionRamp(HardwareQuote(product.Blueprint,1,product.CrossArchitecture), product).FoundryInvoice * foundry.PriceFactor;
    private int FoundryCommittedUnits(string foundry, int start, int end)
    {
        int peak = 0;
        for (int month = start; month < end; month++)
            peak = Math.Max(peak, FoundryReservations(month).Where(c => c.Supplier == foundry).Sum(c => c.Units));
        return peak;
    }

    private double LineExpansionPrice(IndustryHardwareLine line) =>
        IndustryHardwareFactory.LinePrice(0, line.Process) * FoundryMarketRules.Config.Value.LineExpansionPriceFactor;

    private bool CanExpandHardwareLine(IndustryHardwareLine line) =>
        Hardware.Lines.Contains(line) && GameMonth >= line.RetoolUntil &&
        line.Expansions < FoundryMarketRules.Config.Value.MaximumLineExpansions && _res.Money >= LineExpansionPrice(line);

    private bool ExpandHardwareLine(IndustryHardwareLine line)
    {
        if (!CanExpandHardwareLine(line)) return false;
        double cost = LineExpansionPrice(line);
        if (!InvestInLine(line, cost)) return false;
        line.Expansions++;
        RecordIndustryInvestment("plant", cost);
        IndustryMonthlyDepreciation = (float)IndustryHardwareMonthlyDepreciation;
        return true;
    }

    internal FixF21FoundryQuote PreviewFoundryCommitment(IndustryHardwareProduct product, RegionalFoundry foundry,
        int units, int months, string supplier, bool fixedHomeCurrency = false)
    {
        var rules = FoundryMarketRules.Config.Value;
        int start = GameMonth + 1;
        if (_gameOver || ModDecisionReadOnly || product == null || product.Retired || foundry == null || units <= 0 ||
            months < rules.MinMonths || months > rules.MaxMonths || !RegionalFoundries().Contains(foundry) ||
            supplier != null && !AvailableDiplomacyFoundry(PopulationCompany(supplier)))
            return new(0, 0, null, 0, 0, 0, 0, Loc.Tr("fix.f21.foundry_unavailable"));
        int capacity = B08FoundryContractRoom(foundry, B08FoundryLane(product, FoundryProcess(product.Blueprint)), start, start + months, B08FoundryLoads(product));
        decimal unit = SiliconContractPrice(foundry, B08FoundryLane(product, FoundryProcess(product.Blueprint)),
            (decimal)FoundryUnitPrice(product, foundry));
        decimal prepaid = (decimal)HardwareEngineeringBalance.Get("contractDeposit");
        decimal minimum = (decimal)HardwareEngineeringBalance.Get("unusedCharge");
        decimal deposit = unit * units * months * prepaid;
        var foreign = F21ForeignUnit(foundry.Region, HomeRegion, unit, GameMonth, fixedHomeCurrency);
        decimal invoice = unit * units;
        var (duty, freight) = FoundryLanding(HomeRegion, foundry.Region, invoice, product.Blueprint, true);
        var (fee, _) = FoundryPort(product, foundry, start);
        decimal vat = F21InputVat(HomeRegion, foundry.Region, invoice, duty);
        string reason = unit <= 0 || units > capacity ? Loc.Tr("fix.f21.foundry_unavailable") :
            _res.AvailableForBank(deposit) < deposit ? Loc.Tr("research_portfolio.insufficient_cash") : null;
        return new(capacity, deposit, foreign, unit, invoice * (1 - prepaid) + duty + freight + fee + vat,
            duty, invoice * (minimum - prepaid), reason) { InputVat = vat };
    }

    internal bool SignFoundryCommitment(IndustryHardwareProduct product, RegionalFoundry foundry, int units, int months,
        string supplier, bool fixedHomeCurrency = false)
    {
        var quote = PreviewFoundryCommitment(product, foundry, units, months, supplier, fixedHomeCurrency);
        return quote.UnavailableReason == null && BookRegionalFoundry(product, foundry, units, months, quote.UnitPrice,
            GameMonth + 1, supplier: supplier, fixedHomeCurrency: fixedHomeCurrency);
    }

    private bool BookRegionalFoundry(IndustryHardwareProduct product, RegionalFoundry foundry, int units, int months,
        decimal unitPrice, int start, IndustryChipProject chip = null, string supplier = null, bool fixedHomeCurrency = false)
    {
        var rules = FoundryMarketRules.Config.Value;
        int process = FoundryProcess(product.Blueprint);
        int end = start + months;
        if (foundry == null || units <= 0 || months < rules.MinMonths || months > rules.MaxMonths ||
            units > B08FoundryContractRoom(foundry, B08FoundryLane(product, process), start, end, B08FoundryLoads(product, chip: chip))) return false;
        decimal unit = decimal.Round(unitPrice, 2);
        decimal deposit = (decimal)HardwareEngineeringBalance.Get("contractDeposit");
        decimal total = unit * units * months * deposit;
        string owner = chip?.Spec.OwnerId ?? PlayerTechCompany;
        if (total <= 0) return false;
        string destination;
        if (owner == PlayerTechCompany) {
            destination = HomeRegion;
            if (!_res.PostExactCorporateCash(-total, "industry_hardware", HardwarePrefix + "cash.production", detail: product.Name)) return false;
        } else {
            var studio = HardwareCompanyStudio(owner);
            if (studio == null || studio.Wallet.Available < total) return false;
            destination = BankArea(studio.Name).ToString();
            studio.PostCash(-(double)total, StudioCashKind.Expense, "factory-invoice", exact: -total);
        }
        Engineering.FoundryCommitments.Add(new() { Foundry = foundry.Id, Region = foundry.Region, Supplier = supplier,
            Product = product.Id, ChipId = chip?.Id, OwnerId = owner, Process = process, DepositInEscrow = true,
            Start = start, End = end, Units = units, Lead = foundry.LeadMonths, LockedUnitPrice = unit,
            ForeignUnit = F21ForeignUnit(foundry.Region, destination, unit, GameMonth, fixedHomeCurrency),
            PrepaidShare = deposit, MinimumShare = (decimal)HardwareEngineeringBalance.Get("unusedCharge") });
        return true;
    }

    private (int Units, double Cost) FillFoundryCommitments(IndustryHardwareProduct product, int month, int demand,
        HardwareEngineeringWafer wafer = null, IndustryChipProject chip = null)
    {
        int count = 0;
        double cash = 0;
        string owner = chip?.Spec.OwnerId ?? PlayerTechCompany;
        var studio = owner == PlayerTechCompany ? null : HardwareCompanyStudio(owner);
        if (owner != PlayerTechCompany && studio == null) return (0, 0);
        string destination = studio == null ? HomeRegion : BankArea(studio.Name).ToString();
        wafer ??= ApplyProductionRamp(HardwareQuote(product.Blueprint, 1, product.CrossArchitecture), product).Foundry;
        foreach (var contract in Engineering.FoundryCommitments.Where(c => c.ChipId == chip?.Id && c.Product == product.Id &&
            c.Start <= month && month < c.End).OrderBy(c => c.LockedUnitPrice).ThenBy(c => c.Foundry, StringComparer.Ordinal)) {
            if (count >= demand) break;
            var foundry = RegionalFoundries().FirstOrDefault(f => f.Id == contract.Foundry);
            if (chip != null && !ChipFoundryEligible(chip.Spec, foundry)) continue;
            int available = Math.Max(0, B08FoundryDeliverable(foundry, B08FoundryLane(product, CommitmentProcess(contract)), month, contract.Units) - contract.Used);
            int cut = Math.Max(0, Math.Min(demand - count, contract.Units - contract.Used) - available);
            RecordFoundryReduction(product, contract.Supplier ?? contract.Foundry, cut, chip?.Id);
            var batch = BuyRegionalFoundry(product, month, foundry, Math.Min(demand - count, available), contract.LockedUnitPrice,
                contract.PrepaidShare, contract.Lead + FoundryPdkDelay(studio), wafer, studio, destination,
                $"contract/{chip?.Id ?? product.Id.ToString()}/{contract.Foundry}/{contract.Start}/{contract.Used}", chip == null, chip, contract.ForeignUnit);
            if (batch.Units == 0) continue;
            contract.Used += batch.Units;
            count += batch.Units;
            cash += batch.Cash;
            if (contract.Supplier != null) {
                decimal current = F21FoundryUnit(contract.Region, contract.LockedUnitPrice, contract.ForeignUnit, month);
                decimal released = contract.DepositInEscrow ? contract.LockedUnitPrice * contract.PrepaidShare : 0;
                DipIncome(contract.Supplier, (float)(batch.Units * (current * (1 - contract.PrepaidShare) + released)), "foundry_delivery");
            }
        }
        return (count, cash);
    }

    private (int Units, double Cost) FillSpotFoundry(IndustryHardwareProduct product, int requested, HardwareEngineeringWafer wafer, RegionalFoundry foundry)
    {
        if (foundry == null) return default;
        return BuyFoundrySpot(product, foundry, requested, (decimal)FoundryUnitPrice(product, foundry),
            Engineering.PdkDelay, wafer, null, HomeRegion, $"spot/{product.Id}", true);
    }

    private void SettleFoundryCommitments()
    {
        foreach (var contract in Engineering.FoundryCommitments) {
            var owner = contract.OwnerId ?? PlayerTechCompany;
            var studio = owner == PlayerTechCompany ? null : HardwareCompanyStudio(owner);
            if (owner != PlayerTechCompany && studio == null) continue;
            if (contract.LastClose < GameMonth && GameMonth >= contract.Start && GameMonth < contract.End) {
                int deliverable = FoundryDeliverable(contract, GameMonth);
                var (minimum, refund) = FixF14Foundry.CloseMonth(contract.Units, deliverable, contract.Used,
                    contract.LockedUnitPrice, contract.PrepaidShare, contract.MinimumShare);
                decimal current = F21FoundryUnit(contract.Region, contract.LockedUnitPrice, contract.ForeignUnit, GameMonth);
                contract.UnpaidMinimum += contract.LockedUnitPrice > 0 ? minimum * current / contract.LockedUnitPrice : minimum;
                contract.LastClose = GameMonth;
                RefundFoundryDeposit(studio, refund, contract.Supplier, contract.DepositInEscrow);
                decimal unusedDeposit = Math.Max(0, deliverable - contract.Used) * contract.LockedUnitPrice * contract.PrepaidShare;
                if (contract.DepositInEscrow && contract.Supplier != null && unusedDeposit > 0)
                    DipIncome(contract.Supplier, (float)unusedDeposit, "foundry_minimum");
            }
            var wallet = studio?.Wallet.Available ?? (decimal)_res.Money;
            decimal payment = Math.Min(contract.UnpaidMinimum, Math.Max(0, wallet));
            if (payment <= 0 || !PayChipBuyer(owner, (double)payment, null)) continue;
            contract.UnpaidMinimum -= payment;
            if (contract.Supplier != null) DipIncome(contract.Supplier, (float)payment, "foundry_minimum");
        }
        Engineering.FoundryCommitments.RemoveAll(c => c.End <= GameMonth && c.UnpaidMinimum == 0);
    }

    private void DrawFoundryCommitmentOffer(Container panel,IndustryHardwareProduct product,RegionalFoundry[] foundries,Action redraw,string supplier = null)
    {
        int process = FoundryProcess(product.Blueprint);
        foundries = foundries.Where(f => FoundryNodeCapacity(f, process) > 0).ToArray();
        if (foundries.Length == 0) return;
        U06FoundryOffer(panel, product, foundries, redraw, supplier);
    }
}
