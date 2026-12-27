using System;
using System.Linq;
using System.Text.Json.Serialization;

public sealed record CompetitorStartupGame(string System, int Major, int Through, int Delivery = 0);

public sealed partial class CompetitorLegalCompany
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CompetitorStartupGame StartupGame { get; set; }
}

public partial class GameManager
{
    private const int GameStartupLead = 2; // Incorporate at F, propose at F+1, execute after F+2 payroll.
    private sealed record GameStartupQuote(CompetitorStartupGame Route, int Duration, decimal Setup, decimal WaitPayroll,
        decimal ProductionPayroll, decimal Content, long Tools, decimal Media)
    {
        internal decimal Cash => Setup + (GameStartupLead + 1) * WaitPayroll + Duration * ProductionPayroll + Content + Tools + Media;
    }

    private static double StartupScheduledGross(double wage, int present, int projects, bool regularFirstTitle)
    {
        double hours = AIStudio.RivalScheduledWorkHours(present, projects, regularFirstTitle);
        return wage + F19Payroll.OvertimePay(wage, StaffPolicy.Current.RegularWorkHoursPerDay, hours, 1);
    }

    private bool StartupDesktopHasAudience(string region, int observed, EngineExport desktop)
    {
        var project = new GameProject { Platform = Platform.PC, B02RequiresExplicitSystems = true };
        project.WizardPlan = new() { SystemIds = [desktop.SystemId],
            SystemMajors = new() { [desktop.SystemId] = desktop.SystemMajor } };
        return GameDeviceCohorts(region, Platform.PC, observed).Any(cohort => cohort.Units > 0 &&
            GameRunsInCohort(project, null, Platform.PC, cohort, observed));
    }

    // A new team has the public assembly skill but no private licenses or training receipts.
    private GameStartupQuote QuoteGameStartup(string region, int observed, int founded, double capacity,
        int delivery, TalentApplicant[] founders, StudioOfficeOrder office, string stage)
    {
        int start = founded + GameStartupLead;
        int minimum = FixF23DecisionRules.For(GlobalSettings.AiDecisionDifficulty).MinProductionMonths;
        int duration = CompetitorAI.B10MinimumTitleDuration(CompetitorAI.EcoStarterConcept("", minimum), null, CalendarYearAt(start), capacity);
        if (duration == int.MaxValue || (long)start + duration >= int.MaxValue) {
            TraceGameVenture(stage, region, observed, founded, "duration_unavailable", new { delivery, duration });
            return null;
        }
        var rules = DesignBlueprint.Rules;
        decimal admin = CompanyOperatingRules.AdministrativeCosts(founders.Length, CurrentRegionalWageIndex(region), false, 0);
        decimal rent = (decimal)office.AdditionalRent;
        var preview = new AIStudio { Name = "unregistered game venture", EmployeeCount = founders.Length };
        decimal Bills(int month, bool producing) => rent + admin + founders.Sum(person => {
            float wage = preview.QuotedSalary(person.Salary, ContractDepartment(person.Domain));
            double gross = StartupScheduledGross(wage, founders.Length, producing ? 1 : 0, regularFirstTitle: true);
            return (decimal)gross + (decimal)F19SocialInsurance(gross, region, month);
        });
        decimal wait = Math.Max(Bills(founded, false), Bills(start, false));
        decimal production = Math.Max(Bills(start + 1, true), Bills(start + duration, true));
        string buyer = RivalTechCompany(preview.Name);
        if (!TechAvailability.IsLanguageDeployedBy(buyer, "ASM")) {
            TraceGameVenture(stage, region, observed, founded, "asm_not_deployed", new { delivery, duration });
            return null;
        }
        GameStartupQuote best = null;
        int targets = 0;
        foreach (var id in TechAvailability.AvailableSystemIds.Order(StringComparer.Ordinal))
        foreach (var target in EcosystemDevelopmentRoutes(id, observed).OrderBy(x => x.MajorVersion)) {
            targets++;
            string block = MarketSystemForm(id, MarketDeviceForm.Computer) != MarketDeviceForm.Computer ? "device_form" :
                LanguageResearch.Supplement.QueryLanguageSystem("ASM", id, CalendarYearAt(start),
                    LanguageResearchSupplement.SystemProfile("ASM")) != TechSupportStatus.Supported ? "asm_route" :
                !StartupDesktopHasAudience(region, observed, new(id, target.MajorVersion)) ? "no_compatible_device_audience" : null;
            if (block != null) {
                TraceGameVenture(stage, region, observed, founded, block, new { system = id, major = target.MajorVersion, delivery, duration });
                continue;
            }
            var sdk = HasSoftwarePlatformSdk(buyer, target) ? null : B02QuoteSdk(buyer, SystemSdkTarget(id, target.MajorVersion), B02SdkMode.Buy, preview);
            // The proposed entity has no wallet before incorporation. SdkCash preserves the live price for the financier.
            if (sdk != null && !(sdk.HasAccess || sdk.CanBuy || sdk.BlockKey == SdkCash)) {
                TraceGameVenture(stage, region, observed, founded, "sdk_unavailable", new { system = id, major = target.MajorVersion, sdk.BlockKey, sdk.Due, delivery, duration });
                continue;
            }
            int end = start + duration;
            if (sdk?.B02KitExpiresMonth <= end || sdk?.B02ProgramExpiresMonth <= end ||
                OsProjects.FindProduct(id)?.FindVersion(target.MajorVersion)?.SupportEndedMonth <= end) {
                TraceGameVenture(stage, region, observed, founded, "support_ends_before_delivery", new { system = id, major = target.MajorVersion, end, delivery, duration });
                continue;
            }
            var quote = new GameStartupQuote(new(id, target.MajorVersion, end, delivery), duration, (decimal)office.MoveCost,
                wait, production, (decimal)rules.ArtCost(rules.Starter), sdk?.Due ?? 0,
                _devMgr?.StartupMinimumMediaCost(new(id, target.MajorVersion), end) ?? 0m);
            if (best == null || quote.Cash < best.Cash) best = quote;
        }
        TraceGameVenture(stage, region, observed, founded, best == null ? targets == 0 ? "no_development_route" : "no_usable_target" : "quoted",
            new { targets, duration, delivery, capacity, founders = founders.Select(person => new { person.Id, person.Salary }).ToArray(),
                rent, admin, quote = best, cash = best?.Cash });
        return best;
    }

    internal bool EcoGameStartupProtected(AIStudio studio) => ActiveGameStartup(studio) != null;

    internal bool EcoGameStartupCanSpareServiceSeat(AIStudio studio) => ActiveGameStartup(studio) is not {} startup ||
        studio.EmployeeCount - Math.Max(1, startup.Delivery) > F17VendorBookings(studio.Name);

    private CompetitorStartupGame ActiveGameStartup(AIStudio studio) =>
        studio is { IsOperating: true } && studio.Releases.Count == 0 &&
        PopulationCompany(studio.Name) is { InRestructuring: false, StartupGame: {} startup } &&
        (GameMonth <= startup.Through || _competitor.UpcomingReleases.Any(row => row.studio == studio && row.game.Production != null)) ? startup : null;

    internal bool EcoGameStartupFirstProposal(AIStudio studio) => EcoGameStartupProtected(studio) &&
        !_competitor.UpcomingReleases.Any(row => row.studio == studio);

    private bool StartupHasExternalProduction(AIStudio studio) => Industry.OriginalProductOrders?.Any(order => order.Closed == null &&
        (order.Producer == studio.Name && order.SponsorProgress < order.SponsorWork ||
         order.Contractor == studio.Name && order.DeveloperProgress < order.DeveloperWork)) == true;

    internal bool EcoGameStartupUsesRegularHours(AIStudio studio, int activeProjects) => activeProjects == 1 &&
        EcoGameStartupProtected(studio) && !StartupHasExternalProduction(studio) &&
        _competitor.UpcomingReleases.Any(row => row.studio == studio && row.monthsUntil > 0 && row.game.Production != null);

    // Absolute remaining cash requirement. New discretionary commitments apply their ordinary
    // budget tests independently, so overlapping payroll reserves are never added together.
    internal decimal EcoGameStartupReserve(AIStudio studio) => ReadGameStartupReserve(studio).Total;

    internal decimal EcoGameStartupMediaReserve(AIStudio studio) => ReadGameStartupReserve(studio).Media;

    internal decimal EcoGameStartupReserveForLaunchMedia(AIStudio studio, AIStudio.AIGameRelease title, decimal purchaseCost)
    {
        var reserve = ReadGameStartupReserve(studio, title);
        // Only the protected queued title can spend its own remaining media allocation.
        return reserve.Total - (reserve.WorkSerial == title.WorkSerial ? Math.Min(Math.Max(0m, purchaseCost), reserve.Media) : 0m);
    }

    private (decimal Total, decimal Media, long? WorkSerial) ReadGameStartupReserve(AIStudio studio, AIStudio.AIGameRelease? purchasing = null)
    {
        if (ActiveGameStartup(studio) is not {} route) return default;
        int firstUnbilled = studio.Payroll?.BilledMonth == GameMonth ? GameMonth + 1 : Math.Max(1, GameMonth);
        int launch = studio.FoundedMonth + GameStartupLead;
        decimal due = (decimal)studio.StaffPayable + RivalResearchDebtDue(studio);
        var active = _competitor.UpcomingReleases.FirstOrDefault(row => row.studio == studio && row.game.Production != null);
        if (active.studio != null) {
            bool matchingPurchase = purchasing is { } title && title.WorkSerial == active.game.WorkSerial && title.Production != null;
            var game = matchingPurchase ? purchasing.Value : active.game;
            var production = game.Production;
            double work = Math.Max(0d, production.RequiredWork - production.FinishedWork);
            double monthly = RivalGameLabor(studio, 1).Capacity * (1 - FixF23DecisionRules.Current.QualityWorkShare);
            int estimated = work <= 1e-9 ? 0 : monthly > 0
                ? (int)Math.Min(int.MaxValue, Math.Ceiling(work / monthly)) : Math.Max(0, route.Through - GameMonth);
            int launchMonth = matchingPurchase ? Math.Max(GameMonth, game.ReleaseMonth) :
                (int)Math.Min(int.MaxValue, (long)GameMonth + Math.Max(0, active.monthsUntil));
            decimal outstanding = _devMgr?.StartupOutstandingMediaCost(studio, game, launchMonth) ?? 0m;
            return (due + StartupProductionReserve(studio, firstUnbilled, estimated) + outstanding, outstanding, active.game.WorkSerial);
        }
        int waits = Math.Max(0, launch - firstUnbilled + 1);
        int months = Math.Max(0, route.Through - Math.Max(launch, GameMonth));
        var system = new SoftwareSystemSupport(route.System, route.Major);
        long tools = HasSoftwarePlatformSdk(RivalTechCompany(studio.Name), system) ? 0 :
            B02QuoteSdk(RivalTechCompany(studio.Name), SystemSdkTarget(route.System, route.Major), B02SdkMode.Buy, studio).Due;
        var rules = DesignBlueprint.Rules;
        decimal media = _devMgr?.StartupMinimumMediaCost(new(route.System, route.Major), route.Through) ?? 0m;
        decimal total = due + waits * ((decimal)studio.MonthlyStaffCost + RivalCompanyAdministration(studio)) +
            StartupProductionReserve(studio, Math.Max(launch + 1, firstUnbilled), months) +
            (decimal)rules.ArtCost(rules.Starter) + tools + media;
        return (total, media, null);
    }

    internal bool EcoGameStartupAllowsSpend(AIStudio studio, decimal expense) => expense >= 0m &&
        (!EcoGameStartupProtected(studio) || studio.Wallet.Available - expense >= EcoGameStartupReserve(studio));

    private decimal StartupProductionReserve(AIStudio studio, int first, int months) => months <= 0 ? 0 :
        Math.Max(StartupProductionBills(studio, first), StartupProductionBills(studio,
            (int)Math.Min(int.MaxValue, (long)first + months - 1))) * months;

    internal string FundedGameStartupGate(AIStudio studio, int start, double capacity, int wait,
        out EngineExport desktop, out PlatformSdkQuote sdk, out double content)
    {
        desktop = null;
        sdk = null;
        content = 0;
        if (ActiveGameStartup(studio) is not {} route || !(capacity > 0) || !double.IsFinite(capacity)) return "no_effective_labor";
        int minimum = FixF23DecisionRules.For(GlobalSettings.AiDecisionDifficulty).MinProductionMonths;
        int duration = CompetitorAI.B10MinimumTitleDuration(CompetitorAI.EcoStarterConcept("", minimum), null, CalendarYearAt(start), capacity);
        if (duration == int.MaxValue || (long)start + duration > route.Through) return "startup_schedule_changed";
        if (route.Delivery > 0 && CompetitorGameStaff(studio) < route.Delivery) return "startup_delivery_team_changed";
        if (!TryFundedGameRoute(studio, route, GameMonth, duration + wait, out desktop, out sdk)) return "startup_route_unavailable";
        var media = _devMgr?.StartupMinimumMediaCost(desktop, start + duration) ?? 0m;
        return CanStartFundedGame(studio, start, duration, sdk?.Due ?? 0, media, wait, out content) ? null : "startup_budget_shortfall";
    }

    internal bool BuyFundedGameTools(AIStudio studio, PlatformSdkQuote sdk) =>
        sdk == null || sdk.HasAccess || TryBuyPlatformSdk(sdk, studio);

    private decimal StartupProductionBills(AIStudio studio, int month)
    {
        string home = StudioOfficeRegion(studio) ?? HomeRegion;
        int activeTitles = _competitor.UpcomingReleases.Count(row => row.studio == studio && row.monthsUntil > 0);
        string studioId = CompetitorAI.IndustryStudioId(studio);
        int research = _rivalProductResearch.Active.Count(project => project.CompanyId == studioId &&
            project.CompletedPersonMonths < project.RequiredPersonMonths);
        int projects = Math.Max(1, activeTitles) + research;
        bool regular = projects == 1 && !StartupHasExternalProduction(studio);
        return (decimal)studio.OfficeRent + RivalCompanyAdministration(studio) +
            (decimal)studio.ContractWages(studio.EmployeeCount, (wage, region) => {
                double gross = StartupScheduledGross(wage, studio.EmployeeCount, projects, regular);
                return gross + F19SocialInsurance(gross, region ?? home, month);
            });
    }

    private bool CanStartFundedGame(AIStudio studio, int month, int duration, long tools, decimal media, int wait, out double content)
    {
        if (!CanFundCompetitorTitle(studio, duration, out content, tools)) return false;
        var close = CompetitorOperatingCloseForDecision(FindRivalFirm(studio.Name), studio);
        decimal payroll = StartupProductionReserve(studio, month + 1, duration) / duration;
        decimal total = payroll * duration + (decimal)close.Payroll * wait + (decimal)content + tools + media;
        decimal due = (decimal)studio.StaffPayable + RivalResearchDebtDue(studio);
        bool funded = studio.Wallet.Available >= total + due;
#if DEBUG
        if (CompetitorAI.RivalGameDecisionTraceEnabled)
            CompetitorAI.TraceRivalGameDecision(GameMonth, CompetitorCompanyId(studio.Name), studio.Name,
                funded ? "startup_budget_pass" : "startup_budget_shortfall",
                new { start = month, duration, wait, gameStaff = CompetitorGameStaff(studio), payroll, waitPayroll = close.Payroll, content, tools, media, due,
                    cash = studio.Wallet.Available, required = total + due });
#endif
        return funded;
    }

    private bool TryFundedGameRoute(AIStudio studio, CompetitorStartupGame route, int month, int duration,
        out EngineExport desktop, out PlatformSdkQuote sdk)
    {
        desktop = new(route.System, route.Major);
        sdk = null;
        string region = StudioOfficeRegion(studio), company = RivalTechCompany(studio.Name);
        if (region == null || !GameRegionAccess(GameRegionRivalOwner(studio.Name), region, month) ||
            !StartupDesktopHasAudience(region, month, desktop) || !F11LanguageEntitled(company, "ASM") ||
            LanguageResearch.Supplement.QueryLanguageSystem("ASM", route.System, CalendarYearAt(month),
                LanguageResearchSupplement.SystemProfile("ASM")) != TechSupportStatus.Supported) return false;
        var target = new SoftwareSystemSupport(route.System, route.Major);
        if (!TechAvailability.IsSystemAvailable(target.SystemId) ||
            !EcosystemDevelopmentRoutes(target.SystemId, month).Contains(target)) return false;
        if (OsProjects.FindProduct(route.System) is {} product &&
            (!B06OsLicenseAllowed(product, product.FindVersion(route.Major), company, month, null) ||
             product.FindVersion(route.Major)?.SupportEndedMonth <= (long)month + duration)) return false;
        if (HasSoftwarePlatformSdk(company, target)) {
            var receipt = TechAvailability.B02SdkReceipt(SystemSdkTarget(route.System, route.Major), company);
            return !(receipt?.B02KitExpiresMonth <= (long)month + duration || receipt?.B02ProgramExpiresMonth <= (long)month + duration);
        }
        sdk = B02QuoteSdk(company, SystemSdkTarget(route.System, route.Major), B02SdkMode.Buy, studio);
        return (sdk.CanBuy || sdk.HasAccess) && !(sdk.B02KitExpiresMonth <= (long)month + duration ||
            sdk.B02ProgramExpiresMonth <= (long)month + duration);
    }
}
