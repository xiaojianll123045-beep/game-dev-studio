using System;
using System.Collections.Generic;
using System.Linq;

public sealed record HardwareVenturePreparation(string Maker, string Model, string Region, string SystemId, int Major,
    IndustryHardwareBlueprint Board, string WorkId, int Deadline, decimal LaunchReserve, int BatchUnits,
    int FirstDeliveryLead, decimal AppraisedOemCharge) : System.Text.Json.Serialization.IJsonOnDeserialized
{
    public bool Failed { get; set; }

    void System.Text.Json.Serialization.IJsonOnDeserialized.OnDeserialized()
    {
        if (string.IsNullOrWhiteSpace(Maker) || string.IsNullOrWhiteSpace(Model) || string.IsNullOrWhiteSpace(Region) ||
            string.IsNullOrWhiteSpace(SystemId) || string.IsNullOrWhiteSpace(WorkId) || Major < 1 || Deadline < 0 ||
            Board is not { Form: IndustryDevice.Home or IndustryDevice.Handheld } || LaunchReserve < 0 || BatchUnits < 1 ||
            FirstDeliveryLead < 1 || AppraisedOemCharge < 0 || AppraisedOemCharge > LaunchReserve)
            throw new System.Text.Json.JsonException("Invalid hardware venture preparation.");
    }
}

public partial class IndustryCampaignData
{
    public Dictionary<string, HardwareVenturePreparation> HardwareVenturePreparations { get; init; } = new(StringComparer.Ordinal);
}

public partial class GameManager
{
    private sealed record HardwarePreparationQuote(HardwareEntryPreload Route, int Months, decimal ResearchAndCertification);

    private static bool HardwarePreparationEnabled =>
#if DEBUG
        Godot.OS.GetEnvironment("GDT_ECO_DISABLE_HARDWARE_PREPARATION") != "1";
#else
        true;
#endif

    private static void ValidateHardwareVenturePreparations(IndustryCampaignData state)
    {
        if (state.HardwareVenturePreparations == null ||
            state.HardwareVenturePreparations.Any(row => row.Value == null || row.Key != row.Value.Maker ||
                row.Value.WorkId != DriverResearchId(row.Value.SystemId, row.Value.Major, row.Value.Model)))
            throw new System.Text.Json.JsonException("Invalid hardware venture preparation index.");
    }

    private bool HardwareVenturePreparing(string maker) => Industry.HardwareVenturePreparations.ContainsKey(maker);

    private bool IsHardwarePreparationDriver(string maker, string work) =>
        Industry.HardwareVenturePreparations.GetValueOrDefault(maker) is { Failed: false } preparation && preparation.WorkId == work;

    private IEnumerable<DriverModel> HardwarePreparationDriverModels()
    {
        foreach (var preparation in Industry.HardwareVenturePreparations.Values.OrderBy(p => p.Maker, StringComparer.Ordinal))
            if (!preparation.Failed && RivalStudio(preparation.Maker) is { IsOperating: true } studio && !CourtFrozen(preparation.Maker))
                yield return new(preparation.Model, preparation.Maker, CompetitorAI.IndustryStudioId(studio), preparation.Board.Form, preparation.Board);
    }

    private OsChannelQuote QuoteHardwarePreparationLicense(OsProduct system, OsVersion version, IndustryHardwareBlueprint board,
        string owner, string hardware, PressureMarketKey market, int month, int deliveryMonth, decimal capital, double margin)
    {
        if (!TechAvailability.IsSystemAvailable(system.Id) || !version.OnSale || version.ReleasedMonth > month ||
            (version.SupportEndedMonth ?? int.MaxValue) <= deliveryMonth ||
            (version.ScheduledSupportEndMonth ?? int.MaxValue) <= deliveryMonth ||
            version.CertificationPolicy is { Open: false } ||
            FindSdkListing(SystemSdkTarget(system.Id, version.Major)) is not { SalesEnded: false }) return null;
        var target = OsTargetFromBlueprint(hardware, board);
        if (!system.CanAdaptToHardware(target, version.Major) ||
            !system.CanMeetHardwareRequirements(target, version.Major)) return null;
        var provider = system.CompanyId == ProductResearchCompany ? null : PressureStudio(system.CompanyId);
        if (system.CompanyId != ProductResearchCompany && provider is not { IsOperating: true }) return null;
        const OsDistributionChannel channel = OsDistributionChannel.Oem;
        var offer = QuoteOsChannel(system, version.Major, hardware, owner, channel, market, month, board, forAdaptation: true);
        return RivalShipmentPreloadInvoice(target, system, offer, channel, market, capital, margin).HasValue ? offer : null;
    }

    private HardwarePreparationQuote QuoteHardwarePreparation(IndustryHardwareBlueprint board, string owner, string hardware,
        string region, int month, int deliveryMonth, TalentApplicant[] people, decimal capital, double margin)
    {
        var systems = people.Where(p => MarketEmployee(p).Talent.HasDomain(TalentDomain.System)).ToArray();
        if (systems.Length == 0) return null;
        decimal output = F19RivalTeamWork(RivalProductKind.Driver, systems, null) * LanguageResearchNumbers.Coordination(systems.Length);
        if (output <= 0) return null;
        double effort = DriverPersonYears(board.Form);
        decimal duration = Math.Ceiling((decimal)effort * 12 / output) + 2;
        if (duration > 24) return null;
        int months = (int)duration;
        var market = new PressureMarketKey(region, MarketForm(board.Form).ToString(), "system");
        foreach (var system in OsProjects.Products.OrderBy(p => p.Id, StringComparer.Ordinal))
        foreach (var version in system.Versions.OrderByDescending(v => v.Major)) {
            if (version.Hardware.Any(t => t.Id == hardware) ||
                OsProjects.FollowUps.Any(w => w.ProductId == system.Id && w.BaseMajorVersion == version.Major && w.Driver?.HardwareId == hardware)) continue;
            var provider = system.CompanyId == ProductResearchCompany ? null : PressureStudio(system.CompanyId);
            if (system.CompanyId != ProductResearchCompany && provider is not { IsOperating: true }) continue;
            var offer = QuoteHardwarePreparationLicense(system, version, board, owner, hardware, market, month, deliveryMonth + months, capital, margin);
            if (offer == null || (offer.EndsMonth ?? offer.Contract?.EndMonth ?? int.MaxValue) <= deliveryMonth + months ||
                (offer.Contract == null && !offer.SpecialAccess && deliveryMonth - month >= FixF12OsRules.Balance.OemAgreementMonths) ||
                !offer.SpecialAccess && (version.ScheduledSupportEndMonth ?? int.MaxValue) < month + months + FixF12OsRules.Balance.OemAgreementMonths) continue;
            double providerWage = provider == null ? (double)PlayerResearchWage() : RivalRegionalStartingPay(provider);
            double lab = effort * FixF12OsRules.Balance.DriverCertificationEffortShare * OsProjectRules.CostPerPersonYear(providerWage);
            double fee = owner == system.CompanyId ? 0 : version.CertificationPolicy?.Fee ?? lab;
            if (!CanPayCertification(provider, (decimal)lab, (decimal)fee)) continue;
            decimal research = (decimal)(effort * OsProjectRules.CostPerPersonYear(systems.Max(p => p.Salary)) + fee);
            return new(new(new(system.Id, version.Major, hardware, OsDistributionChannel.Oem), offer, market), months, research);
        }
        return null;
    }

    private void StartHardwareVenturePreparation(AIStudio studio, HardwareVentureCandidate terms)
    {
        var route = terms.Preparation.Route;
        var system = OsProjects.FindProduct(route.Image.SystemId);
        var version = system.FindVersion(route.Image.MajorVersion);
        string id = CompetitorAI.IndustryStudioId(studio);
        var model = new DriverModel(route.Image.HardwareTargetId, studio.Name, id, terms.Design.Form, terms.Design);
        var option = new DriverResearchOption(system, version, model, OsDriverSource.HardwareMaker, DriverPersonYears(model.Form), 1);
        string work = DriverResearchId(option);
        var state = new HardwareVenturePreparation(studio.Name, model.Id, route.Market.RegionId, system.Id, version.Major, terms.Design, work,
            GameMonth + terms.Preparation.Months, terms.Analysis.StartupCash - terms.Analysis.PreparationCash,
            terms.Analysis.BatchUnits, terms.Analysis.LeadMonths, terms.Analysis.BatchPreloadCharge);
        Industry.HardwareVenturePreparations.Add(studio.Name, state);
        if (StartDriverResearch(id, option, terms.People.Max(p => p.Salary)) == null) {
            FailHardwareVenturePreparation(state, studio);
            return;
        }
        var project = new RivalProductResearchProject { Id = work, CompanyId = id, DirectionId = work,
            Kind = RivalProductKind.Driver, StartedMonth = GameMonth, RequiredPersonMonths = (decimal)option.PersonYears * 12 };
        _rivalProductResearch.Active.Add(project);
        RegisterRivalFundingProject(studio, project);
        TraceHardwareVenturePreparation(state, "research_started", studio);
    }

    private void FailHardwareVenturePreparation(HardwareVenturePreparation preparation, AIStudio studio = null, string reason = "operator_unavailable")
    {
        preparation.Failed = true;
        OsProjects.FollowUps.RemoveAll(w => w.Id == preparation.WorkId && w.Driver?.HardwareId == preparation.Model);
        var work = _rivalProductResearch.Active.Find(p => p.Kind == RivalProductKind.Driver && p.Id == preparation.WorkId);
        if (work != null) FinishRivalResearch(work);
        TraceHardwareVenturePreparation(preparation, reason, studio, work?.CompletedPersonMonths);
        if (studio != null && PopulationCompany(preparation.Maker) is { } company && FindRivalFirm(preparation.Maker) is { } firm)
            OpenFinalRivalCourtCase(company, studio, firm, CourtAccount(company.Id));
    }

    private void AdvanceHardwareVenturePreparations()
    {
        foreach (var preparation in Industry.HardwareVenturePreparations.Values.ToArray()) {
            if (preparation.Failed) continue;
            if (RivalStudio(preparation.Maker) is not { IsOperating: true } studio || CourtFrozen(preparation.Maker)) {
                FailHardwareVenturePreparation(preparation);
                continue;
            }
            var firm = FindRivalFirm(preparation.Maker);
            var system = OsProjects.FindProduct(preparation.SystemId);
            var version = system?.FindVersion(preparation.Major);
            string owner = RivalTechCompany(preparation.Maker);
            var market = new PressureMarketKey(preparation.Region, MarketForm(preparation.Board.Form).ToString(), "system");
            double margin = firm == null ? 0 : firm.Price * (1 - CompetitorConfig.Value.SafeMargin) - RivalProductionInvoice(firm, preparation.Board);
            decimal cash = Math.Max(0, studio.Wallet.Available - (decimal)studio.SeniorPayrollDue - RivalResearchDebtDue(studio));
            int firstSale = GameMonth + Math.Max(1, preparation.FirstDeliveryLead);
            if (firm == null || preparation.Model != RivalMarketModelId(firm.Name, firm.ModelQuarter) ||
                !Equals(preparation.Board, StoredRivalBlueprint(firm, firm.ModelQuarter)) ||
                !Recruitment.Roster(studio.Name).Any(p => MarketEmployee(p).Talent.HasDomain(TalentDomain.System)) ||
                GameMonth > preparation.Deadline || version == null || cash < preparation.LaunchReserve ||
                QuoteHardwarePreparationLicense(system, version, preparation.Board, owner, preparation.Model, market,
                    GameMonth, firstSale, cash, margin) == null) {
                FailHardwareVenturePreparation(preparation, studio, GameMonth > preparation.Deadline ? "deadline" : "route_or_runway_lost");
                continue;
            }
            if (!OsSupportsHardware(system, preparation.Major, preparation.Model, preparation.Board)) continue;
            var quote = QuoteOsOemAgreement(system.Id, preparation.Major, preparation.Model, owner, market, GameMonth, preparation.Board);
            if (quote == null || (quote.EndsMonth ?? quote.Contract?.EndMonth ?? int.MaxValue) <= firstSale ||
                quote.Contract == null && !quote.SpecialAccess && preparation.FirstDeliveryLead >= FixF12OsRules.Balance.OemAgreementMonths ||
                QuoteOsBatch(quote, market, firstSale, preparation.BatchUnits, quote.UnitFee, out _, out _) >
                    cash - preparation.LaunchReserve + preparation.AppraisedOemCharge ||
                !SignOsOemAgreement(system.Id, preparation.Major, preparation.Model, owner, market, preparation.Board)) {
                FailHardwareVenturePreparation(preparation, studio, "oem_recheck_failed");
                continue;
            }
            var image = new IndustryHardwarePreload(system.Id, preparation.Major, preparation.Model, OsDistributionChannel.Oem);
            Industry.F24RegionalPreloads.Add(new(owner, preparation.Model, market, image));
            Industry.HardwareVenturePreparations.Remove(preparation.Maker);
            TraceHardwareVenturePreparation(preparation, "authorized_for_production", studio);
        }
    }

    private void TraceHardwareVenturePreparation(HardwareVenturePreparation preparation, string stage, AIStudio studio, decimal? effort = null)
    {
#if DEBUG
        if (Godot.OS.GetEnvironment("GDT_HARDWARE_ENTRY_MONTHLY_TRACE") == "1")
            Godot.GD.Print("HARDWARE_VENTURE_PREPARATION " + System.Text.Json.JsonSerializer.Serialize(new {
                GameMonth, Stage = stage, preparation.Maker, preparation.Model, preparation.Region, preparation.SystemId,
                preparation.Major, preparation.WorkId, preparation.Deadline, preparation.LaunchReserve, Cash = studio?.Wallet.Available,
                Effort = effort
            }));
#endif
    }
}
