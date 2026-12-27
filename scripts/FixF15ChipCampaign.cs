using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record F15ChipStartPreview(F15ChipIssue Issue, double PersonYears, double MaskCost)
{
    internal string Error => F15ChipRules.Reason(Issue);
}
internal sealed record F15TapeoutPreview(F15ChipIssue Issue, double MaskCost, double ValidationCost, int Rounds, int ValidationMonths,
    int MaskMonths, double Failure, double UnvalidatedFailure, double Eda, double Formal)
{
    internal string Error => F15ChipRules.Reason(Issue);
}
internal sealed record F15SystemStartPreview(F15ChipIssue Issue, IndustryHardwareBlueprint Board, F15ChipSource Source,
    double PersonYears, double FirstBatchComponents)
{
    internal string Error => F15ChipRules.Reason(Issue);
}
internal sealed record F15IpPreview(F15ChipIssue Issue, F15ChipLicense Contract)
{
    internal string Error => F15ChipRules.Reason(Issue);
}
internal sealed record F15ChipSource(F15ChipIssue Issue, IndustryChipProject Chip, IndustryHardwareBlueprint Board,
    double UnitPrice, int Stock, int Lead, IndustryHardwareQuote Quote, bool IsaMismatch, double Score)
{
    internal string Error => F15ChipRules.Reason(Issue);
}

public partial class GameManager
{
    internal IEnumerable<F15PublicIsa> AvailableChipInstructionSets() => F15ChipRules.Balance.PublicInstructionSets
        .Where(isa => HardwareDevelopment.PublicIsaAvailable(isa, CampaignStartYear, GameMonth));

    private IEnumerable<F15PublicIsa> ResearchableChipInstructionSets() => F15ChipRules.Balance.PublicInstructionSets
        .Where(isa => !HistoricalOpening.Contains(CampaignStartYear, isa.FirstYear) && HardwareDevelopment.IsaFounder(isa.Id) == null);
    internal IEnumerable<F15ChipIp> AvailableChipIp() => HardwareDevelopment.ChipIpCatalog(GameMonth);

    private double ChipCompanyCash(string company) => company == PlayerTechCompany ? _res.Money : HardwareCompanyStudio(company)?.Money ?? 0;
    private int ChipFabTier(string company) => company == PlayerTechCompany ? Engineering.InstalledTier :
        HardwareCompanyStudio(company) is { } studio && FindRivalFirm(studio.Name) is { } firm && OwnRivalFab(firm)
            ? RivalEquipmentTier(firm.Name) : 0;

    private int ChipCompanyProcess(string company) => company == PlayerTechCompany ? HardwareLimits.Process : CurrentFoundryProcess().Tier;
    private int ChipOwnedWaferCapacity(IndustryChipSpec spec) => spec.Process > ChipCompanyProcess(spec.OwnerId) ? 0 :
        F15ChipRules.WaferCapacity(ChipFabTier(spec.OwnerId), spec.Process);

    private static int ChipFoundryTier(RegionalFoundry foundry) => foundry.RequiredTech switch {
        "fab.wafer_12in" => 3, "fab.wafer_8in" => 2, "fab.wafer_6in" => 1, _ => 0
    };

    private bool ChipFoundryEligible(IndustryChipSpec spec, RegionalFoundry foundry) => foundry != null &&
        FoundryNodeCapacity(foundry, spec.Process) > 0 && spec.FabTier <= ChipFoundryTier(foundry) &&
        (!spec.Chiplet || WorldTechnology.IsAvailable("industry.wall.packaging"));

    private RegionalFoundry SelectChipFoundry(IndustryChipSpec spec)
    {
        var qualified = RegionalFoundries().Where(foundry => ChipFoundryEligible(spec, foundry));
        var ranked = spec.FoundryBid == IndustryBid.Economy ? qualified.OrderBy(foundry => foundry.PriceFactor) :
            qualified.OrderBy(foundry => foundry.LeadMonths).ThenByDescending(foundry => foundry.PriceFactor);
        return ranked.FirstOrDefault(foundry => RemainingSpotUnits(foundry, GameMonth, spec.Process) > 0) ?? ranked.FirstOrDefault();
    }

    private bool ChipManufacturingRoute(IndustryChipSpec spec, bool own, IndustryChipManufacturing? manufacturing = null)
    {
        var board = NewChipStock(spec).Blueprint;
        if (!board.ValidMask || !MaskFits(board) ||
            HardwareEngineeringPhysics.Evaluate(board, 0, !own, false, 1, 1, 0).GoodPerWafer <= 0) return false;
        var route = manufacturing ?? new IndustryChipProject { Spec = spec }.OperatingPolicy.Manufacturing;
        return own ? route != IndustryChipManufacturing.FoundryOnly && board.FabTier <= ChipFabTier(spec.OwnerId) && ChipOwnedWaferCapacity(spec) > 0 :
            route != IndustryChipManufacturing.OwnOnly && SelectChipFoundry(spec) != null;
    }

    internal F15ChipStartPreview PreviewHardwareChip(IndustryChipSpec spec)
    {
        F15ChipIssue issue;
        if (!HasIndustryCampaign || spec?.OwnerId == null || ModDecisionReadOnly || _gameOver || !WorldTechnology.IsAvailable("asic") ||
            (spec.OwnerId == PlayerTechCompany ? !HardwareWorkshopReady : HardwareCompanyStudio(spec.OwnerId) == null) ||
            !HardwareDevelopment.ValidChipSpec(spec, 8) || spec.Architecture.Risc &&
                (!WorldTechnology.IsAvailable("risc") || !WorldTechnology.CanUse(spec.OwnerId, "risc"))) issue = F15ChipIssue.Invalid;
        else if (!HardwareDevelopment.ValidInstructionSet(spec, CampaignStartYear, GameMonth) ||
            spec.InstructionSet.Mode == IndustryInstructionSetMode.PublicCompatible &&
            !Pressure.GetEffects(F15ChipRules.PublicIsaPressure(F15ChipRules.PublicIsa(spec.InstructionSet.Id)), spec.OwnerId, GameMonth, null).CanLicense)
            issue = F15ChipIssue.Rights;
        else if (AcceleratorTechnology(F15ChipRules.ChipAccelerator(spec)) is { } accelerator && !WorldTechnology.IsAvailable(accelerator) ||
            !ChipManufacturingRoute(spec, true) && !ChipManufacturingRoute(spec, false)) issue = F15ChipIssue.Manufacturing;
        else issue = F15ChipIssue.None;
        return issue != F15ChipIssue.None ? new(issue, 0, 0) : new(issue, new IndustryChipProject { Spec = spec }.DesignPersonYears,
            IndustryHardwareDevelopmentState.MaskCost(spec.Process));
    }

    private IndustryChipProject StartCompanyHardwareChip(IndustryChipSpec spec) => PreviewHardwareChip(spec).Issue == F15ChipIssue.None
        ? HardwareDevelopment.TryStartChip(spec, 8, CampaignStartYear, GameMonth) : null;

    private IndustryChipProject StartRivalHardwareChip(IndustryChipSpec spec, F15ChipLicense contract)
    {
        if (contract == null) return StartCompanyHardwareChip(spec);
        if (!HardwareDevelopment.ValidChipSpec(spec, 8) ||
            !ChipManufacturingRoute(spec, true) && !ChipManufacturingRoute(spec, false) ||
            !TryTradeChipIp(contract, true)) return null;
        return StartCompanyHardwareChip(spec);
    }

    private bool ChipIpTradeAllowed(F15ChipIp asset, string buyer) =>
        Pressure.GetEffects(F15ChipRules.IpPressure(asset), buyer, GameMonth, null).CanLicense;

    internal F15IpPreview PreviewChipIpLicense(string seller, string buyer, string id, F15ChipIpKind kind, bool upfrontOnly)
    {
        if (!HasIndustryCampaign || ModDecisionReadOnly || _gameOver || buyer == seller ||
            (buyer != PlayerTechCompany && !CanOfferRivalTechnology(HardwareCompanyStudio(buyer))) ||
            (seller != PlayerTechCompany && !CanOfferRivalTechnology(HardwareCompanyStudio(seller))))
            return new(F15ChipIssue.Invalid, null);
        var asset = AvailableChipIp().FirstOrDefault(row => row.SellerId == seller && row.Id == id && row.Kind == kind);
        if (asset == null || !ChipIpTradeAllowed(asset, buyer) || HardwareDevelopment.ChipLicense(buyer, id, kind, GameMonth) != null)
            return new(F15ChipIssue.Rights, null);
        var rules = F15ChipRules.Balance;
        bool core = kind == F15ChipIpKind.CpuCore;
        var source = core ? PublishedChip(id) : HardwareDevelopment.IsaFounder(id);
        double work = core ? source.ArchitecturePersonYears : source.InstructionSetPersonYears;
        double upfront = work * rules.PersonYearPrice * (core ? rules.CoreUpfrontShare : rules.IsaUpfrontShare);
        if (upfrontOnly) upfront *= rules.UpfrontOnlyPremium;
        var contract = new F15ChipLicense(asset, buyer, GameMonth, upfront, upfrontOnly ? 0 : core ? rules.CoreRoyalty : rules.IsaRoyalty);
        return new(ChipCompanyCash(buyer) < upfront ? F15ChipIssue.Funds : F15ChipIssue.None, contract);
    }

    internal bool TryTradePlayerChipIp(F15ChipLicense quote, bool upfrontOnly) => quote != null &&
        (quote.BuyerId == PlayerTechCompany || quote.Asset.SellerId == PlayerTechCompany) && TryTradeChipIp(quote, upfrontOnly);

    private bool TryTradeChipIp(F15ChipLicense quote, bool upfrontOnly)
    {
        var fresh = PreviewChipIpLicense(quote.Asset.SellerId, quote.BuyerId, quote.Asset.Id, quote.Asset.Kind, upfrontOnly);
        if (fresh.Issue != F15ChipIssue.None || fresh.Contract != quote || !PayChipBuyer(quote.BuyerId, quote.Upfront, quote.Asset.Name)) return false;
        CreditChipIp(quote, quote.Upfront);
        HardwareDevelopment.ChipLicenses.Add(quote);
        return true;
    }

    private void CreditChipIp(F15ChipLicense license, double amount)
    {
        if (amount <= 0) return;
        var seller = license.Asset.SellerId;
        if (seller == PlayerTechCompany) HardwareEarn(amount, "hardware", license.Asset.Name);
        else if (HardwareCompanyStudio(seller) is { } studio)
            ReceiveStudioRevenue(studio, (float)amount, StudioCashKind.Royalty, "chip-ip/" + license.Asset.Id);
    }

    internal bool SetPlayerChipIpListing(F15ChipIp asset, bool listed)
    {
        if (!HasIndustryCampaign || ModDecisionReadOnly || _gameOver || _closingMonth || KernelPhase.HasValue ||
            asset?.SellerId != PlayerTechCompany || !AvailableChipIp().Contains(asset)) return false;
        return listed ? HardwareDevelopment.PlayerChipIpListings.Add(asset) : HardwareDevelopment.PlayerChipIpListings.Remove(asset);
    }

    internal bool PlayerChipIpListed(F15ChipIp asset) => HardwareDevelopment.PlayerChipIpListings.Contains(asset);

    private (IndustryChipSpec Spec, F15ChipLicense Contract) SelectRivalChipIp(IndustryChipSpec original, AIStudio buyer)
    {
        if (!ChipManufacturingRoute(original, true) && !ChipManufacturingRoute(original, false)) return default;
        var roster = RivalResearchRoster(buyer, TalentMarketDomain.Hardware);
        decimal wage = roster.Length == 0 ? (decimal)RivalRegionalStartingPay(buyer) : roster.Average(person => (decimal)person.Salary);
        double labor = (double)LanguageResearchNumbers.PersonMonthCost(wage) * 12;
        double best = new IndustryChipProject { Spec = original }.DesignPersonYears * labor;
        (IndustryChipSpec Spec, F15ChipLicense Contract) selected = default;
        foreach (var standard in AvailableChipInstructionSets()) {
            var compatible = original with { InstructionSet = new(standard.Id, IndustryInstructionSetMode.PublicCompatible),
                Architecture = original.Architecture with { Risc = true } };
            double cost = new IndustryChipProject { Spec = compatible }.DesignPersonYears * labor;
            if (cost >= best || PreviewHardwareChip(compatible).Issue != F15ChipIssue.None) continue;
            selected = (compatible, null);
            best = cost;
        }
        foreach (var asset in AvailableChipIp().Where(asset => asset.SellerId != PlayerTechCompany || PlayerChipIpListed(asset))) {
            var offer = PreviewChipIpLicense(asset.SellerId, original.OwnerId, asset.Id, asset.Kind, true);
            if (offer.Issue != F15ChipIssue.None || (decimal)offer.Contract.Upfront > RivalResearchAvailableCash(buyer)) continue;
            bool core = asset.Kind == F15ChipIpKind.CpuCore;
            var source = core ? PublishedChip(asset.Id) : HardwareDevelopment.IsaFounder(asset.Id);
            if (core && source.Spec.Kind != original.Kind) continue;
            var design = original with { InstructionSet = new(source.Spec.InstructionSet.Id, core ?
                IndustryInstructionSetMode.LicensedCore : IndustryInstructionSetMode.LicensedImplementation) {
                    CoreId = core ? source.Id : null,
                    Extensions = core ? source.Spec.InstructionSet.Extensions : IsaExtension.None },
                Architecture = core ? source.Spec.Architecture : original.Architecture with { Risc = source.Spec.Architecture.Risc } };
            if (!ChipManufacturingRoute(design, true) && !ChipManufacturingRoute(design, false)) continue;
            double cost = new IndustryChipProject { Spec = design }.DesignPersonYears * labor + offer.Contract.Upfront;
            if (cost >= best) continue;
            best = cost;
            selected = (design, offer.Contract);
        }
        return selected;
    }

    internal IEnumerable<RivalTechnologyQuote> ChipEdaOffers() => (_competitor?.OperatingStudios ?? Enumerable.Empty<AIStudio>())
        .SelectMany(seller => TechnologyQuotes(seller, null)).Where(offer => offer.TechId == "eda").OrderBy(offer => offer.Price);

    internal F15ChipIssue PreviewChipEdaPurchase(RivalTechnologyQuote quote)
    {
        if (quote?.TechId != "eda" || quote.Buyer != PlayerTechCompany || _gameOver || ModDecisionReadOnly ||
            !ChipEdaOffers().Contains(quote)) return F15ChipIssue.Rights;
        return CanPayTechnologyQuote(null, HardwareCompanyStudio(quote.Seller), quote.Price) ? F15ChipIssue.None : F15ChipIssue.Funds;
    }

    internal bool BuyChipEda(RivalTechnologyQuote quote) => PreviewChipEdaPurchase(quote) == F15ChipIssue.None && BuyRivalTechnology(quote);

    private void TryBuyRivalChipEda(AIStudio buyer, IndustryRivalFirm firm, IndustryChipProject chip)
    {
        var current = ChipMaskTools(chip.Spec.OwnerId, firm);
        var licensed = F15ChipRules.WithEdaLicense(current, true);
        int architecture = chip.Spec.Architecture.Complexity + 1, revision = chip.MaskRevision + 1;
        double maskCost = IndustryHardwareDevelopmentState.MaskCost(chip.Spec.Process);
        double savings = maskCost * (current.FailureChance(architecture, revision) - licensed.FailureChance(architecture, revision));
        if (savings <= 0 || (double)RivalResearchAvailableCash(buyer) <= maskCost) return;
        var offers = _competitor.OperatingStudios.Append(null).SelectMany(seller => TechnologyQuotes(seller, buyer)
            .Where(quote => quote.TechId == "eda" && quote.Price <= savings && (double)RivalResearchAvailableCash(buyer) >= maskCost + quote.Price)
            .Select(quote => (Seller: seller, Quote: quote))).OrderBy(row => row.Quote.Price).ThenBy(row => row.Quote.Seller, StringComparer.Ordinal);
        foreach (var offer in offers)
            if (SettleTechnologyQuote(offer.Quote, offer.Seller, buyer)) return;
    }

    private HardwareMaskVerification ChipMaskTools(string company, IndustryRivalFirm firm = null) => F15ChipRules.WithEdaLicense(
        company == PlayerTechCompany ? PlayerMaskVerification() : firm == null ? default : CompetitorMaskVerification(firm),
        Industry.TechnologyLicenses.Any(row => row.TechId == "eda" && row.Buyer == company && LicenseInForce(row, GameMonth)));

    internal int AvailableChipBenchRounds(int campus, decimal assignedStaff)
    {
        int capacity = CompanyEquipmentCapacity(campus, CompanyEquipmentKind.PrototypeBench, Math.Min(assignedStaff, CampusStaffAt(campus)));
        int used = HardwareDevelopment.BenchUseMonth == GameMonth ? HardwareDevelopment.BenchRoundsUsed.GetValueOrDefault(campus) : 0;
        return Math.Max(0, capacity - used);
    }

    internal (int Campus, int Rounds, decimal Staff) DefaultChipBench()
    {
        return _workSites.Keys.OrderBy(campus => campus).Select(campus => {
            decimal staff = CampusStaffAt(campus);
            return (Campus: campus, Rounds: Math.Min(F15ChipRules.Balance.MaxUsefulValidationRounds, AvailableChipBenchRounds(campus, staff)), Staff: staff);
        }).OrderByDescending(row => row.Rounds).FirstOrDefault();
    }

    internal F15TapeoutPreview PreviewPlayerChipTapeout(IndustryChipProject project, int? campus = null, int rounds = 0, decimal staff = 0)
    {
        if (project?.Spec.OwnerId != PlayerTechCompany) return new(F15ChipIssue.Invalid, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        int available = campus.HasValue ? AvailableChipBenchRounds(campus.Value, staff) : F15ChipRules.Balance.MaxUsefulValidationRounds;
        return PreviewChipTapeout(project, ChipMaskTools(PlayerTechCompany), rounds, available, !campus.HasValue);
    }

    private F15TapeoutPreview PreviewChipTapeout(IndustryChipProject project, HardwareMaskVerification tools, int rounds, int available, bool service)
    {
        var rules = F15ChipRules.Balance;
        if (!HasIndustryCampaign || ModDecisionReadOnly || _gameOver || project == null || !HardwareDevelopment.Chips.Contains(project))
            return new(F15ChipIssue.Invalid, 0, 0, 0, 0, 0, 0, 0, tools.EdaMaturity, tools.FormalCoverage);
        var spec = project.Spec;
        double cost = IndustryHardwareDevelopmentState.MaskCost(spec.Process);
        double validation = rounds * (service ? rules.ServiceRoundPrice : 0);
        double risk = tools.FailureChance(spec.Architecture.Complexity + 1, project.MaskRevision + 1);
        var issue = project.PublishedMonth.HasValue || project.TapeoutDueMonth.HasValue ? F15ChipIssue.Busy :
            project.RemainingPersonYears > 0 ? F15ChipIssue.WorkRemaining :
            !ChipManufacturingRoute(spec, true) && !ChipManufacturingRoute(spec, false) ? F15ChipIssue.Manufacturing :
            rounds < 0 || rounds > Math.Min(available, rules.MaxUsefulValidationRounds) ? F15ChipIssue.Capacity :
            ChipCompanyCash(spec.OwnerId) < cost + validation ? F15ChipIssue.Funds : F15ChipIssue.None;
        int time = rounds <= 0 ? 0 : service ? (int)Math.Ceiling((double)rounds / rules.ServiceRoundsPerMonth) : 1;
        return new(issue, cost, validation, rounds, time, Math.Max(1, HardwareEngineeringBalance.Int("normalLeadMonths")),
            risk * CompanyOperatingRules.TapeoutFailureMultiplier(Math.Max(0, rounds)), risk, tools.EdaMaturity, tools.FormalCoverage);
    }

    private bool SubmitChipTapeout(IndustryChipProject project, F15TapeoutPreview fresh, Func<double, bool> pay, int? campus = null)
    {
        if (fresh.Issue != F15ChipIssue.None) return false;
        int roll = RivalDraw(MarketRivals.Seed, project.MaskRevision, "chip/" + project.Id, 10_000);
        bool accepted = project.TryTapeout(GameMonth, fresh.MaskMonths + fresh.ValidationMonths, 3 * fresh.Eda,
            100 * fresh.Formal, roll / 10_000d, cost => pay(cost + fresh.ValidationCost), CompanyOperatingRules.TapeoutFailureMultiplier(fresh.Rounds));
        if (!accepted) return false;
        project.ValidationRounds = fresh.Rounds;
        project.ValidationDueMonth = GameMonth + fresh.ValidationMonths;
        if (campus.HasValue && fresh.Rounds > 0) {
            var state = HardwareDevelopment;
            if (state.BenchUseMonth != GameMonth) { state.BenchRoundsUsed.Clear(); state.BenchUseMonth = GameMonth; }
            state.BenchRoundsUsed[campus.Value] = state.BenchRoundsUsed.GetValueOrDefault(campus.Value) + fresh.Rounds;
        }
        return true;
    }

    internal bool TryRunPlayerChipTapeout(IndustryChipProject project, int? campus, int rounds, decimal staff) =>
        SubmitChipTapeout(project, PreviewPlayerChipTapeout(project, campus, rounds, staff),
            cost => F21PayPlayerMask(project, cost), campus);

    private void TryRivalChipTapeout(IndustryChipProject chip, IndustryRivalFirm firm, Func<double, bool> pay)
    {
        var tools = ChipMaskTools(chip.Spec.OwnerId, firm);
        var bare = PreviewChipTapeout(chip, tools, 0, 0, false);
        if (bare.Issue != F15ChipIssue.None) return;
        var assisted = PreviewChipTapeout(chip, tools, F15ChipRules.Balance.ServiceRoundsPerMonth,
            F15ChipRules.Balance.MaxUsefulValidationRounds, true);
        if (!(bare.Failure - assisted.Failure > 0 && (bare.Failure - assisted.Failure) * bare.MaskCost > assisted.ValidationCost) ||
            !SubmitChipTapeout(chip, assisted, pay)) SubmitChipTapeout(chip, bare, pay);
    }
}
