using System;
using System.Linq;

public partial class IndustryCampaignData
{
    public OsProjectState OsProjects { get; set; } = new();
}

public partial class GameManager
{
    public OsProjectState OsProjects => Industry.OsProjects;

    private static OsHistoricalProject FindOsHistory(string id)
    {
        if (TechHistoryCatalog.Current.FindSystem(id) is not { } system || system.Kind == "bare_metal") return null;
        if (system.PersonYears is decimal years) return new(system.FirstYear, (double)years);
        // No observed effort: reuse the small monitor engineering estimate, not a fabricated receipt.
        return system.Kind is "rom" or "runtime" ? new(system.FirstYear,
            OsProjectRules.CustomPersonYears(OsArchitecture.Monitor, OsProjectScale.Small, false, 1980, false, 1, false)) : null;
    }

    private static OsArchitecture HistoricalOsArchitecture(TechHistorySystem system) => system.Architecture switch
    {
        "single_task" or "rom_runtime" or "cartridge" or "console_runtime" => OsArchitecture.Monitor,
        "p_system" or "cooperative_multitasking" => OsArchitecture.Cooperative,
        "time_sharing" => OsArchitecture.TimeSharing,
        "gui_api_layer" => OsArchitecture.GraphicalLayer,
        _ => system.Kind is "rom" or "runtime" ? OsArchitecture.Monitor : OsArchitecture.Preemptive
    };

    private bool HistoricalOsProposalReady(OsProjectProposal proposal) => proposal.HistoricalId == null ||
        (TechHistoryCatalog.Current.FindSystem(proposal.HistoricalId) is { } system && FindOsHistory(system.Id) != null &&
         proposal.TargetHardware is { Valid: true } target && proposal.Architecture == HistoricalOsArchitecture(system) &&
         MatchesRivalHistoricalTarget(system, target, proposal.Architecture) &&
         (target == HistoricalOsReferenceTarget(system.Id) || OsHardwareBlueprint(target.Id) is { } board && OsTargetFromBlueprint(target.Id, board) == target) &&
         FixF12OsRules.HardwareShortfall(proposal.Architecture, proposal.GraphicalInterface, target) == 0);

    public OsHardwareTarget HistoricalOsReferenceTarget(string historicalSystemId) =>
        TechAvailability.IsSystemAvailable("PDP") && TechHistoryCatalog.Current.FindSystem(historicalSystemId ?? "") is { Architecture: "time_sharing" }
        ? FixF23DecisionRules.Current.HistoricalTimeSharingTarget : null;

    public bool TryStartOsProject(string companyId, OsProjectProposal proposal, out OsDevelopmentProject project)
    {
        if (!TryQuoteOsProject(companyId, proposal, out project)) return false;
        OsProjects.Projects.Add(project);
        return true;
    }

    internal bool TryQuotePlayerSystem(OsProjectProposal proposal, out OsDevelopmentProject project)
    {
        project = null;
        return CanStartPlayerProductResearch && TryQuoteOsProject(ProductResearchCompany, proposal, out project);
    }

    internal bool TryQuoteOsProject(string companyId, OsProjectProposal proposal, out OsDevelopmentProject project)
    {
        project = null;
        if (string.IsNullOrWhiteSpace(companyId) || companyId == ProductResearchCompany && AcquisitionBusinessBlockReason(EmpireKind.OS) != null ||
            proposal == null || string.IsNullOrWhiteSpace(proposal.Id) || TechAvailability.IsSystemAvailable(proposal.Id) || !HistoricalOsProposalReady(proposal) ||
            (proposal.HistoricalId == null && TechHistoryCatalog.Current.FindSystem(proposal.Id.ToUpperInvariant()) != null)) return false;
        if (proposal.Design == null)
            return OsProjects.TryQuoteRelease(companyId, proposal, CalendarYearAt(GameMonth), out project, FindOsHistory, TechAvailability.IsSystemAvailable);

        if (!HasIndustryCampaign || string.IsNullOrWhiteSpace(proposal.PrimaryLanguageId) ||
            !TechAvailability.IsLanguageAvailable(proposal.PrimaryLanguageId) || !F11LanguageAllowed(companyId, proposal.PrimaryLanguageId) ||
            !VerifiedOsTarget(proposal.TargetHardware) ||
            !Array.TrueForAll(proposal.AdditionalTargets ?? Array.Empty<OsHardwareTarget>(), VerifiedOsTarget)) return false;
        var market = new Lazy<TechMarketSnapshot>(() => TechMarket.Capture(this));
        return OsProjects.TryQuoteRelease(companyId, proposal, CalendarYearAt(GameMonth), out project, FindOsHistory,
            TechAvailability.IsSystemAvailable, (language, isa) => OsLanguageSupportsIsa(companyId, language, isa), isa => market.Value.IsaUnits(isa));
    }

    private bool VerifiedOsTarget(OsHardwareTarget target) => target?.Valid == true &&
        OsHardwareBlueprint(target.Id) is { } board && target == OsTargetFromBlueprint(target.Id, board);

    private static readonly object WizardPlayerOsHardwareTargetsKey = new();

    internal System.Collections.Generic.IReadOnlyList<OsHardwareTarget> PlayerOsHardwareTargets()
    {
        if (!HasIndustryCampaign) return Array.Empty<OsHardwareTarget>();
        using var preview = BeginGameWizardPreview();
        return GameWizardPreview.Get(WizardPlayerOsHardwareTargetsKey, ReadPlayerOsHardwareTargets);
    }

    private OsHardwareTarget[] ReadPlayerOsHardwareTargets() =>
        OrderedDriverModels(PublishedDriverModels()).Select(model => OsTargetFromBlueprint(model.Id, model.Board))
            .Where(target => target?.Valid == true && !string.IsNullOrWhiteSpace(target.CpuFamily) && VerifiedOsTarget(target)).ToArray();

    private OsHardwareTarget FindPlayerOsHardwareTarget(string id)
    {
        if (!HasIndustryCampaign || id == null) return null;
        using var preview = BeginGameWizardPreview();
        var index = GameWizardPreview.Get((WizardPlayerOsHardwareTargetsKey, "firstById"), () =>
            PlayerOsHardwareTargets().DistinctBy(target => target.Id).ToDictionary(target => target.Id, StringComparer.Ordinal));
        return index.TryGetValue(id, out var target) ? target : null;
    }

    internal bool PlayerOsLanguageSupportsIsa(string languageId, string isaId) =>
        OsLanguageSupportsIsa(ProductResearchCompany, languageId, isaId);

    private bool OsLanguageSupportsIsa(string companyId, string languageId, string isaId) =>
        !string.IsNullOrWhiteSpace(languageId) && !string.IsNullOrWhiteSpace(isaId) &&
        TechAvailability.IsLanguageAvailable(languageId) && F11LanguageAllowed(companyId, languageId) && IsaLanguageReady(languageId, isaId);

    public bool AdvanceOsCompanyMonth(string companyId, int month, Func<OsWorkRequest, double> allocate,
        Func<OsWorkRequest, double, bool> spend) => allocate != null && OsProjects.AdvanceCompanyMonth(companyId, month,
        request => MayAdvanceOsDriver(companyId, request, month) ? allocate(request) : 0, spend,
        product => TechAvailability.PublishSystem(product.CompanyId, product.Id));

    // Called once for the player by ResearchProgress. Allocation comes from the month-opening staffing snapshot.
    internal bool AdvancePlayerOsMonth(int month, Func<OsWorkRequest, double> allocate, Func<OsWorkRequest, double, bool> spend) =>
        AdvanceOsCompanyMonth(TechAvailabilityState.PlayerCompanyId, month, allocate, spend);

    public double OsDriverInterest(string osId, string makerId, PressureMarketKey market, int month, long onlineInstalls,
        long formFactorOnline, OsMakerPersonality personality)
    {
        var product = OsProjects.FindProduct(osId);
        return product == null ? 0 : B06OsDriverInterest(product, product.LatestVersion, makerId, market, month,
            onlineInstalls, formFactorOnline, personality);
    }

    private double B06OsDriverInterest(OsProduct product, OsVersion version, string makerId, PressureMarketKey market,
        int month, long onlineInstalls, long formFactorOnline, OsMakerPersonality personality)
    {
        if (!B06OsLicenseAllowed(product, version, makerId, month, market)) return 0;
        return OsProjectRules.DriverWillingness(onlineInstalls, formFactorOnline, personality,
            Pressure.AdaptationWillingness(product.CompanyId, month, CalendarYearAt(month)));
    }

    internal OsHardwareTarget OsTargetFromBlueprint(string id, IndustryHardwareBlueprint blueprint)
    {
        if (blueprint == null || string.IsNullOrWhiteSpace(id)) return null;
        OsHardwareKind? kind = blueprint.Form switch
        {
            IndustryDevice.Home => OsHardwareKind.Console,
            IndustryDevice.Desktop => blueprint.Workstation ? OsHardwareKind.ServerWorkstation : OsHardwareKind.HomeComputer,
            IndustryDevice.BaseStation => OsHardwareKind.Embedded,
            IndustryDevice.Handheld => OsHardwareKind.Handheld,
            IndustryDevice.Touch => OsHardwareKind.Phone,
            _ => null
        };
        if (!kind.HasValue) return null;
        bool wide = HardwareEngineeringStack.HasCap(blueprint, "Wide");
        double addressLimitKb = IndustryTechnologyState.AddressLimitKB(blueprint.Architecture, wide);
        int bits = double.IsPositiveInfinity(addressLimitKb) ? 64 : (int)Math.Log2(addressLimitKb * 1024);
        return new(id, kind.Value, bits, (long)(HardwareEngineeringStack.MemoryKb(blueprint) * 1024),
            HardwareEngineeringStack.HasCap(blueprint, "Mmu"), IsaForBlueprint(blueprint));
    }

    private static PressureProduct OsPressureProduct(OsProduct product) => B06OsPressureProduct(product, product.LatestVersion);

    internal bool OsLicenseAllowed(OsProduct product, string companyId, int month, PressureMarketKey market) =>
        B06OsLicenseAllowed(product, product.LatestVersion, companyId, month, market);

    private string OsHardwareTargetId(OsProduct product, int major, string hardware)
    {
        if (!HasIndustryCampaign || string.IsNullOrEmpty(hardware) || product.SupportsHardware(hardware, major)) return hardware;
        string root = FixF10HardwareRoot(hardware);
        if (product.SupportsHardware(root, major)) return root;
        return HardwareDevelopment.Systems.Where(project => project.ProductId is int id && root == "hw/" + id)
            .Select(project => OsPendingHardwareId(project)).FirstOrDefault(id => product.SupportsHardware(id, major)) ?? hardware;
    }

    // The planning pass cannot change shipped models. Keep the first match in firm/model order.
    private System.Collections.Generic.Dictionary<string, Func<IndustryHardwareBlueprint>> _planningBoards;
    private static readonly object WizardRivalBoardsKey = new();

    private void IndexPlanningBoards() => _planningBoards = ReadRivalBoardIndex();

    private System.Collections.Generic.Dictionary<string, Func<IndustryHardwareBlueprint>> ReadRivalBoardIndex()
    {
        var boards = new System.Collections.Generic.Dictionary<string, Func<IndustryHardwareBlueprint>>(StringComparer.Ordinal);
        foreach (var firm in MarketRivals.Firms)
        {
            if (firm.Manufacturing != null)
                foreach (var model in firm.Manufacturing.Models)
                    boards.TryAdd(RivalRegionalModel(firm, model), () => model.Blueprint);
            foreach (int quarter in firm.ShippedModels.Keys)
                boards.TryAdd(RivalMarketModelId(firm.Name, quarter), () => RivalModelBlueprint(firm, quarter));
        }
        return boards;
    }

    private readonly record struct WizardBoardKey(string Root);

    private IndustryHardwareBlueprint OsHardwareBlueprint(string hardware)
    {
        if (!HasIndustryCampaign || string.IsNullOrEmpty(hardware)) return null;
        string root = FixF10HardwareRoot(hardware);
        return GameWizardPreview is { } preview
            ? preview.Get(new WizardBoardKey(root), () => FindOsHardwareBlueprint(root))
            : FindOsHardwareBlueprint(root);
    }

    private IndustryHardwareBlueprint FindOsHardwareBlueprint(string hardware)
    {
        var player = Hardware.Products.Find(model => RivalHardwareId(model) == hardware);
        if (player != null) return player.Blueprint;
        var pending = HardwareDevelopment.Systems.Find(project => OsPendingHardwareId(project) == hardware);
        if (pending != null) return pending.ProductId is int id
            ? Hardware.Products.Find(model => model.Id == id)?.Blueprint ?? pending.Blueprint : pending.Blueprint;
        var boards = _planningBoards ?? GameWizardPreview?.Get(WizardRivalBoardsKey, ReadRivalBoardIndex);
        if (boards != null)
            return boards.TryGetValue(hardware, out var resolve) ? resolve() : null;
        foreach (var firm in MarketRivals.Firms)
        {
            var model = firm.Manufacturing?.Models.Find(row => RivalRegionalModel(firm, row) == hardware);
            if (model != null) return model.Blueprint;
            foreach (int quarter in firm.ShippedModels.Keys)
                if (RivalMarketModelId(firm.Name, quarter) == hardware) return RivalModelBlueprint(firm, quarter);
        }
        return null;
    }

    private bool OsSupportsHardware(OsProduct product, int major, string hardware, IndustryHardwareBlueprint actualBoard)
    {
        actualBoard ??= OsHardwareBlueprint(hardware);
        string target = OsHardwareTargetId(product, major, hardware);
        if (actualBoard == null) return product.HasReadyHardwareTarget(target, major);
        var actual = OsTargetFromBlueprint(target, actualBoard);
        return (actualBoard.ChipId == null || actual?.CpuFamily != null) && product.SupportsHardwareTarget(actual, major);
    }

    private sealed record OsChannelQuote(double UnitFee, bool SpecialAccess, FixF12OemAgreement Contract,
        PressureEffects Rights, string Supplier, bool UsesPressureTerms = false, int? EndsMonth = null)
    {
        internal int? MajorVersion { get; init; }
    }

    private string FirstPartyPreinstallBuyer(OsProduct product, string buyer, OsDistributionChannel channel) =>
        channel == OsDistributionChannel.FirstPartyPreinstall && product != null && buyer != null &&
        buyer.StartsWith("studio/", StringComparison.Ordinal) && PressureStudio(buyer) is { } studio &&
        RivalTechCompany(studio.Name) == buyer && CompetitorAI.IndustryStudioId(studio) == product.CompanyId
            ? product.CompanyId : buyer;

    private OsChannelQuote QuoteOsChannel(OsProduct product, int major, string hardware, string buyer, OsDistributionChannel channel,
        PressureMarketKey market, int month, IndustryHardwareBlueprint actualBoard = null, bool forAdaptation = false, bool ignoreOemAgreement = false)
    {
        if (product?.FindVersion(major) is not { } version || version.ReleasedMonth > month || string.IsNullOrWhiteSpace(buyer) ||
            !(forAdaptation ? product.CanAdaptToHardware(OsTargetFromBlueprint(hardware, actualBoard), major) :
                OsSupportsHardware(product, major, hardware, actualBoard))) return null;
        buyer = FirstPartyPreinstallBuyer(product, buyer, channel);
        string target = OsHardwareTargetId(product, major, hardware);
        bool externalOem = channel == OsDistributionChannel.Oem && buyer != product.CompanyId;
        var pressureProduct = B06OsPressureProduct(product, version);
        string recipient = PressureRecipient(buyer, PressureProductKind.System);
        var rights = B09LicenseEffects(pressureProduct, recipient, month, market, target);
        if (externalOem && !ignoreOemAgreement && OsProjects.FindOemAgreement(product.Id, major, target, buyer, month, OsOemMarketKey(market)) is { } contract)
        {
            var board = actualBoard ?? OsHardwareBlueprint(hardware);
            if (contract.CpuFamily != null && board != null && !string.Equals(contract.CpuFamily,
                    OsTargetFromBlueprint(hardware, board)?.CpuFamily, StringComparison.OrdinalIgnoreCase)) return null;
            return new OsChannelQuote(contract.UnitFee, false, contract, rights, contract.SupplierId ?? product.CompanyId) { MajorVersion = major };
        }
        if (externalOem && B11OemPact(product, major, buyer, month) is { } pact)
            return new OsChannelQuote(pact.UnitFee, true, null, rights, product.CompanyId, EndsMonth: pact.End) { MajorVersion = major };
        if (version.SupportEndedMonth <= month) return null;
        if (!rights.MandatoryAccess && F24ExclusiveAlternative(pressureProduct, recipient, market, month, target) ||
            buyer != product.CompanyId && (!rights.CanLicense || rights.ApprovalMonth != null)) return null;
        if (!version.OnSale) return null;
        if (externalOem && !pressureProduct.OpenSource && F24OsOemOwner(product.Id, market) is { } sale)
            return PressureStudio(sale.Buyer) == null ? null : new OsChannelQuote(sale.UnitFee, true, null, rights, sale.Buyer) { MajorVersion = major };
        bool mandatory = externalOem && !pressureProduct.OpenSource && rights.MandatoryAccess;
        double? fee = product.ChannelFee(version, channel, buyer);
        if (mandatory) fee ??= product.OfferFor(version).OemFee ?? 0;
        if (channel is OsDistributionChannel.Oem or OsDistributionChannel.Retail) fee *= 1 + rights.ExtraRoyaltyPoints / 100d;
        return fee is double amount && double.IsFinite(amount) && amount >= 0
            ? new OsChannelQuote(amount, mandatory || externalOem && rights.ContractRule != null, null, rights, product.CompanyId,
                externalOem && !pressureProduct.OpenSource && rights.ContractRule != null) { MajorVersion = major } : null;
    }

    public bool CanDistributeOs(string osId, int major, string hardwareId, string companyId, OsDistributionChannel channel,
        PressureMarketKey market) => CanDistributeOsAt(osId, major, hardwareId, companyId, channel, market, GameMonth);

    public bool CanDistributeOs(string osId, int major, string hardwareId, string companyId, OsDistributionChannel channel,
        PressureMarketKey market, IndustryHardwareBlueprint actualBoard) =>
        QuoteOsChannel(OsProjects.FindProduct(osId), major, hardwareId, companyId, channel, market, GameMonth, actualBoard) != null;

    private bool CanDistributeOsAt(string osId, int major, string hardwareId, string companyId, OsDistributionChannel channel,
        PressureMarketKey market, int month) => QuoteOsChannel(OsProjects.FindProduct(osId), major, hardwareId, companyId, channel, market, month) != null;

    internal bool CanShipWithOs(string osId, int major, string hardwareId, string buyer, OsDistributionChannel channel,
        PressureMarketKey market, IndustryHardwareBlueprint actualBoard)
    {
        var product = OsProjects.FindProduct(osId);
        var quote = QuoteOsChannel(product, major, hardwareId, buyer, channel, market, GameMonth, actualBoard);
        return quote != null && (channel != OsDistributionChannel.Oem || buyer == product.CompanyId || quote.Contract != null || quote.SpecialAccess);
    }

    private double? F24OsUnitFee(OsProduct product, int major, string hardware, string distributor, OsDistributionChannel channel,
        PressureMarketKey market, int month) => QuoteOsChannel(product, major, hardware, distributor, channel, market, month)?.UnitFee;

    private decimal QuoteOsBatch(OsProduct product, int major, string hardware, string distributor, OsDistributionChannel channel, PressureMarketKey market,
        int month, long units, double unitFee, out F24LicenseAccount account, out decimal baseRoyalty)
    {
        var quote = QuoteOsChannel(product, major, hardware, distributor, channel, market, month);
        return QuoteOsBatch(quote, market, month, units, unitFee, out account, out baseRoyalty);
    }

    private decimal QuoteOsBatch(OsChannelQuote quote, PressureMarketKey market, int month, long units, double unitFee,
        out F24LicenseAccount account, out decimal baseRoyalty)
    {
        baseRoyalty = (decimal)(unitFee * units);
        account = quote is { Contract: null, UsesPressureTerms: true } ? F24Account(quote.Rights, market, month, baseRoyalty) : null;
        return F24ContractInvoice(account, month, baseRoyalty);
    }

    public bool RecordOsInstallBatch(string osId, int major, string hardwareId, int month, string shipmentId,
        string companyId, OsDistributionChannel channel, PressureMarketKey market, long units, out double royalties, Func<double, bool> authorizePayment = null,
        double? agreedUnitFee = null) => RecordOsInstallBatch(osId, major, hardwareId, month, shipmentId, companyId, channel, market,
            units, out royalties, authorizePayment, agreedUnitFee, null);

    public bool RecordOsInstallBatch(string osId, int major, string hardwareId, int month, string shipmentId,
        string companyId, OsDistributionChannel channel, PressureMarketKey market, long units, out double royalties, Func<double, bool> authorizePayment,
        double? agreedUnitFee, IndustryHardwareBlueprint actualBoard)
    {
        royalties = 0;
        if (market == null || units <= 0) return false;
        var product = OsProjects.FindProduct(osId);
        var quote = QuoteOsChannel(product, major, hardwareId, companyId, channel, market, month, actualBoard);
        if (quote == null) return false;
        string target = OsHardwareTargetId(product, major, hardwareId);
        double unitFee = channel == OsDistributionChannel.Oem ? quote.UnitFee : agreedUnitFee ?? quote.UnitFee;
        if (unitFee < 0 || !double.IsFinite(units * unitFee) || units * unitFee >= (double)decimal.MaxValue) return false;
        decimal invoice = QuoteOsBatch(quote, market, month, units, unitFee, out var account, out decimal baseRoyalty);
        if (account != null && F24AvailableCash(companyId, invoice) < invoice) return false;
        if (!OsProjects.RecordInstallBatch(osId, major, target, month, shipmentId,
            FirstPartyPreinstallBuyer(product, companyId, channel), channel, units, out _,
            authorizePayment == null ? null : _ => authorizePayment((double)invoice), unitFee, quote.SpecialAccess, OsOemMarketKey(market))) return false;
        F24RecordLicenseInvoice(account, month, baseRoyalty);
        royalties = (double)invoice;
        if (channel == OsDistributionChannel.Oem && companyId != product.CompanyId && month == GameMonth) {
            int coverage = quote.UsesPressureTerms && quote.Rights.Contract is { } terms && terms.Terms.HasFlag(PressureLicenseTerms.Exclusive)
                ? (terms.ExclusiveCoveragePercent > 0 ? terms.ExclusiveCoveragePercent : 100) : 0;
            if (Pressure.HasBundleRemedy(product.CompanyId, market, month, product.Id)) coverage = 0;
            RecordF24OsExposure(product.Id, quote.Supplier, market, companyId, units, quote.Supplier == product.CompanyId ? coverage : 0);
        }
        RecordDriverMarketInstall(osId, month, market, units);
        return true;
    }

    private void NotifyOsDownstream()
    {
        var states = OsProjects.DownstreamLicenses;
        var current = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
        foreach (var model in Hardware.Products.Where(model => !model.Retired && !model.Runout))
        foreach (string region in RegionalMarket.Regions)
        {
            string hardware = RivalHardwareId(model);
            var market = new PressureMarketKey(region, MarketForm(model.Blueprint.Form).ToString(), "system");
            var preload = F24ShipmentPreload(PlayerTechCompany, hardware, market, model.Blueprint.Preload);
            if (preload == null || OsProjects.FindProduct(preload.SystemId) is not { } product || product.CompanyId == PlayerTechCompany ||
                product.FindVersion(preload.MajorVersion) is not { } version) continue;
            string key = FormattableString.Invariant($"{hardware}/{region}/{product.Id}/{version.Major}/{preload.Channel}");
            current.Add(key);
            string target = preload.HardwareTargetId;
            string subject = $"{product.Name} {version.Number} · {model.Name} · {region}";
            states.TryGetValue(key, out var prior);
            if (version.ScheduledSupportEndMonth is int due && prior?.ScheduledEnd != due)
                RecordInboxItem(InboxEventKind.MarketPressureUpdate, key, subject, $"eol/{due}",
                    detail: $"{Loc.Tr("world_dir.fact.support_end_month")} · {U05Date(due)}");
            if (version.SupportEndedMonth is int ended && prior?.Ended != ended)
                RecordInboxItem(InboxEventKind.OsSupportEnded, key, subject, $"eol/{ended}", detail: U05Date(ended));

            var quote = QuoteOsChannel(product, version.Major, target, PlayerTechCompany, preload.Channel, market, GameMonth, model.Blueprint);
            var renewal = QuoteOsChannel(product, version.Major, target, PlayerTechCompany, preload.Channel, market, GameMonth,
                model.Blueprint, ignoreOemAgreement: true);
            if (preload.Channel == OsDistributionChannel.Oem && renewal is { SpecialAccess: false } &&
                !OsProjects.CanSignOemAgreement(product, version, PlayerTechCompany, GameMonth)) renewal = null;
            var state = new OsDownstreamLicenseState(renewal?.Supplier ?? product.CompanyId, product.OfferFor(version),
                CanShipWithOs(product.Id, version.Major, target, PlayerTechCompany, preload.Channel, market, model.Blueprint),
                renewal?.UnitFee, quote?.Contract?.EndMonth ?? quote?.EndsMonth,
                quote?.Contract?.UnitFee ?? (quote?.EndsMonth == null ? null : quote.UnitFee), version.ScheduledSupportEndMonth, version.SupportEndedMonth);
            if (prior != null ? (prior with { ScheduledEnd = state.ScheduledEnd, Ended = state.Ended }) != state :
                !state.CanShip && version.SupportEndedMonth == null)
            {
                string shipment = state.LockedUntil is int expires ? $"¥{state.LockedFee:N2} · {U05Date(expires)}" :
                    state.CanShip ? Loc.Tr("mod.enabled") : Loc.Tr("r2.u05.off");
                string price = state.RenewalFee is double fee ? $"¥{fee:N2}" : Loc.Tr("r2.u05.off");
                RecordInboxItem(InboxEventKind.MarketPressureUpdate, key, subject, $"license/{GameMonth}",
                    detail: $"{Loc.Tr("ui.licenses")} · {Loc.Tr("hud.contracts")}: {shipment} · {Loc.Tr("development.distribution.renew")}: {price}");
            }
            states[key] = state;
        }
        foreach (string key in states.Keys.Where(key => !current.Contains(key)).ToArray()) states.Remove(key);
    }

    private void NotifyOsOwnersOfOfferChanges()
    {
        var offers = OsProjects.OwnerOffers;
        foreach (var product in OsProjects.Products.Where(product => product.HasFirstPartyAccess(PlayerTechCompany)))
        foreach (var version in product.Versions)
        {
            string key = FormattableString.Invariant($"{product.Id}/{version.Major}");
            var current = new OsOwnerOfferState(product.OfferFor(version), version.AcceptsNewLicenses != false);
            if (offers.TryGetValue(key, out var prior) && prior != current)
                RecordInboxItem(InboxEventKind.MarketPressureUpdate, product.Id, $"{product.Name} {version.Number}",
                    $"offer/{version.Major}/{GameMonth}", detail: $"{Loc.Tr("world_dir.fact.license_policy")} · " +
                        (current.OnSale ? Loc.Tr("misc.sales") : Loc.Tr("r2.u05.off")));
            offers[key] = current;
        }
    }

    internal void FlushOsEvents()
    {
        if (HasIndustryCampaign)
        {
            NotifyOsDownstream();
            NotifyOsOwnersOfOfferChanges();
        }
        foreach (var item in OsProjects.Events.ToArray())
        {
            string affectedCompany = item.CompanyId ?? TechAvailability.GetSystemPublisher(item.ProductId);
            if (affectedCompany != TechAvailabilityState.PlayerCompanyId) continue;
            var kind = item.Kind switch
            {
                OsEventKind.Released => InboxEventKind.OsReleased,
                OsEventKind.MajorVersionReleased => InboxEventKind.OsVersionReleased,
                OsEventKind.CompatibilityThreat => InboxEventKind.OsCompatibilityThreat,
                OsEventKind.SupportEnded => InboxEventKind.OsSupportEnded,
                OsEventKind.SupportEndScheduled => InboxEventKind.MarketPressureUpdate,
                _ => throw new ArgumentOutOfRangeException()
            };
            string occurrence = FormattableString.Invariant($"{item.MajorVersion}/{item.Month}/{item.OtherProductId}");
            string detail = item.Kind == OsEventKind.SupportEndScheduled && int.TryParse(item.OtherProductId, out int due)
                ? $"{item.MajorVersion}.x · {Loc.Tr("world_dir.fact.support_end_month")} · {U05Date(due)}"
                : item.Kind is OsEventKind.MajorVersionReleased or OsEventKind.SupportEnded
                    ? FormattableString.Invariant($"{item.MajorVersion}.x") : null;
            RecordInboxItem(kind, item.ProductId, OsProjects.FindProduct(item.ProductId)?.Name ?? item.ProductId, occurrence, detail: detail);
        }
        OsProjects.Events.Clear();
    }
}
