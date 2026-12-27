using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

public partial class GameManager
{
#if DEBUG
    private long _quoteLang, _quoteSdk, _quoteBuild, _quoteCheck;
#endif
    // Mirror the normal release order on a private payroll copy. Do not release people or book severance here.
    private AIStudio PreviewGameRetentionPayroll(AIStudio studio, int retained, out TalentApplicant[] trainees)
    {
        var roster = Recruitment.Roster(studio.Name);
        var preview = new AIStudio { Name = studio.Name, EmployeeCount = studio.EmployeeCount,
            IsListed = studio.IsListed, FundedByPlayer = studio.FundedByPlayer, Payroll = new() {
                Contracts = studio.Payroll?.Contracts.ToList() ?? new(),
                RegionalStaff = studio.Payroll?.RegionalStaff.ToList() ?? new(),
                DepartmentPolicies = studio.Payroll?.DepartmentPolicies
            } };
        trainees = F19RivalTrainees(studio);
        if (retained == preview.EmployeeCount) return preview;
        var matched = roster.Where(p => p.Contract == null || preview.Payroll.Contracts.Any(c => c.Source == p.Contract)).ToArray();
        var unmatched = matched.OrderBy(p => p.Contract != null).Take(Math.Max(0, matched.Length - preview.EmployeeCount))
            .Select(p => p.Id).ToHashSet();
        matched = matched.Where(p => !unmatched.Contains(p.Id)).ToArray();
        // Reconciliation appends any missing (pooled) seats before Release traverses the roster backwards.
        int unprofiled = Math.Max(0, preview.EmployeeCount - matched.Length);
        int cuts = preview.EmployeeCount - retained;
        preview.EmployeeCount -= Math.Min(cuts, unprofiled);
        foreach (var person in matched.Reverse().Take(Math.Max(0, cuts - unprofiled)))
            if (RemoveMarketSeat(preview, person)) unmatched.Add(person.Id);
        preview.EmployeeCount = retained;
        trainees = trainees.Where(p => !unmatched.Contains(p.Id) && (p.Contract == null ||
            preview.Payroll.Contracts.Any(c => c.Source == p.Contract))).ToArray();
        return preview;
    }

    private double GameRetentionCapacity(AIStudio payroll, int delivery)
    {
        var team = RivalResearchRoster(payroll, TalentMarketDomain.Games).Take(delivery).ToArray();
        double effective = delivery - team.Length + team.Sum(p => TalentProgression.EffectivePersonMonths(p.Rank, p.Ability, 1, 1));
        double management = payroll.EmployeeCount < 40 ? 1 : .35 * TalentHrRules.ScaleEfficiency(payroll.EmployeeCount);
        return effective * Math.Min(delivery, FixF23DecisionRules.Current.GameTeamSize) / delivery * management;
    }

    private decimal GameRetentionOperatingCost(AIStudio studio, AIStudio payroll, TalentApplicant[] trainees,
        int through, int? productionStarts = null, int? productionEnds = null)
    {
        string home = StudioOfficeRegion(studio) ?? HomeRegion;
        decimal rent = studio.Payroll?.Offices?.Sum(lease => lease.ExactRent) ?? 0;
        decimal admin = CompanyOperatingRules.AdministrativeCosts(payroll.EmployeeCount, CurrentRegionalWageIndex(home), payroll.IsListed, 0);
        string owner = CompetitorAI.IndustryStudioId(studio);
        // Carry research already in progress through the forecast when its completion is uncertain.
        int research = _rivalProductResearch.Active.Count(p => p.CompanyId == owner && p.CompletedPersonMonths < p.RequiredPersonMonths);
        decimal cost = 0;
        for (int month = GameMonth + 1; month <= through; month++) {
            // BillStaff runs before a new title is signed and before same-month training returns settle.
            bool producing = productionStarts is int start && productionEnds is int end && month > start && month <= end;
            int active = research + (producing ? 1 : 0);
            cost += rent + admin + payroll.QuoteGameRetentionStaffBill(this, home, month, active, trainees);
        }
        return cost;
    }

    private readonly record struct RetentionPublicationQuote(string System, string Region, string Language, int StartMonth, int FinishMonth, int SaleMonth,
        decimal Tools, decimal Media, decimal Reviews, decimal Channel)
    {
        internal decimal Cost => Tools + Media + Reviews + Channel;
    }

    // The opening snapshot is frozen. Keep the first computer for each normalized ID, as FirstOrDefault did.
    private static readonly ConditionalWeakTable<WorldAnnualSnapshot, Dictionary<string, DateOnly>> RetentionHistoricalSupport = new();

    private int? GameRetentionAnnualSupportEnd(string system)
    {
        if (AnnualHistory is not { } history) return null;
        var supportEnds = RetentionHistoricalSupport.GetValue(history.Snapshot, static snapshot => {
            var dates = new Dictionary<string, DateOnly>(StringComparer.Ordinal);
            foreach (var product in snapshot.Products)
                if (product.Kind == WorldAnnualProductKind.Computer)
                    dates.TryAdd(AnnualOpeningSystemId(product), product.SupportEndsOn);
            return dates;
        });
        return supportEnds.TryGetValue(system, out var date) ? AnnualHandoffMonth(history.StartYear, date) : null;
    }

    private RetentionPublicationQuote? QuoteGameRetentionPublication(AIStudio studio, IndustryStudioTitlePlan concept, double capacity, int teamReady,
        System.Collections.Generic.Dictionary<string, GameDeviceCohort[]> devices, SoftwareQuoteCatalog catalog,
        Func<RetentionPublicationQuote, decimal> totalCost)
    {
        string owner = GameRegionRivalOwner(studio.Name), buyer = RivalTechCompany(studio.Name);
        string home = F02StudioHome(studio);
#if DEBUG
            long langBytes=GC.GetAllocatedBytesForCurrentThread();
#endif
        var languages = TechAvailability.AvailableLanguageIds.OrderBy(language => language, StringComparer.Ordinal)
            .Select(language => (Id: language, Quote: ReadLanguageQuote(language)))
            .Where(language => language.Quote.Allowed).ToArray();
#if DEBUG
            _quoteLang+=GC.GetAllocatedBytesForCurrentThread()-langBytes;
#endif
        if (languages.Length == 0 && !DmExposureDecision.VerifySlices) return null;
        GameDeviceCohort[] Devices(string region)
        {
            if (!devices.TryGetValue(region, out var rows))
                return devices[region] = GameDeviceCohorts(region, Platform.PC, GameMonth).Where(c => c.Units > 0).ToArray();
            if (DmExposureDecision.VerifySlices && !rows.SequenceEqual(GameDeviceCohorts(region, Platform.PC, GameMonth).Where(c => c.Units > 0)))
                throw new InvalidOperationException("Retention device snapshot changed");
            return rows;
        }
        var markets = RegionalMarket.Regions.Where(region => GameRegionAccess(owner, region, GameMonth))
            .Select(region => (Region: region, Cohorts: Devices(region))).Where(market => market.Cohorts.Length != 0).ToArray();
        if (markets.Length == 0 && !DmExposureDecision.VerifySlices) return null;
        RetentionPublicationQuote? best = null;
        decimal bestCost = decimal.MaxValue;
        var lookups = new SoftwareQuoteLookups(this, catalog);
        bool verify = DmExposureDecision.VerifySlices;
        if (verify && !catalog.Routes.SequenceEqual(TechAvailability.AvailableSystemIds.OrderBy(id => id, StringComparer.Ordinal)
            .SelectMany(id => EcosystemDevelopmentRoutes(id, GameMonth)))) throw new InvalidOperationException("Retention route mismatch");
        foreach (var route in catalog.Routes) {
            if (MarketSystemForm(route.SystemId, MarketDeviceForm.Computer) != MarketDeviceForm.Computer) continue;
            var os = lookups.Product(route.SystemId);
            var version = os?.FindVersion(route.MajorVersion);
            if (os != null) {
                if (version == null) continue;
                bool allowed = B06OsLicenseAllowed(os, version, buyer, GameMonth, null, lookups);
                if (verify && allowed != B06OsLicenseAllowed(os, version, buyer, GameMonth, null)) throw new InvalidOperationException("Retention license mismatch");
                if (!allowed) continue;
            }
#if DEBUG
            long sdkBytes=GC.GetAllocatedBytesForCurrentThread();
#endif
            int? annualSupportEnd = GameRetentionAnnualSupportEnd(route.SystemId);
            bool reachable = false;
            foreach (var language in languages)
            {
                int ready = Math.Max(teamReady, language.Quote.ReadyMonth);
                if (annualSupportEnd <= ready || version?.ScheduledSupportEndMonth <= ready || version?.SupportEndedMonth <= ready) continue;
                if (LanguageResearch.Supplement.QueryLanguageSystem(language.Id, route.SystemId, CalendarYearAt(ready),
                        LanguageResearchSupplement.SystemProfile(language.Id)) == TechSupportStatus.Supported)
                { reachable = true; break; }
            }
            if (!reachable && !verify) continue;
            var targetSdk = SystemSdkTarget(route.SystemId, route.MajorVersion);
            var sdk = B02BestStudioSdkQuote(studio, targetSdk, lookups);
            if (verify && sdk != B02BestStudioSdkQuote(studio, targetSdk)) throw new InvalidOperationException("Retention SDK mismatch");
#if DEBUG
            _quoteSdk+=GC.GetAllocatedBytesForCurrentThread()-sdkBytes;
#endif
            if (!(sdk.HasAccess || sdk.CanBuy)) continue;
#if DEBUG
            long buildBytes=GC.GetAllocatedBytesForCurrentThread();
#endif
            var build = new GameProject { DesktopId = "retention-preview/" + buyer, Platform = Platform.PC,
                Genre = concept.Genre, Theme = concept.Theme, PriceModel = PriceModel.BuyToPlay, B02RequiresExplicitSystems = true,
                WizardPlan = new() { SystemIds = [route.SystemId], SystemMajors = new() { [route.SystemId] = route.MajorVersion } } };
            // A bare runtime match cannot buy copies. Require the native desktop route the media planner actually enumerates.
            if (!B02GameRoutes(build).Any(target => target.Form == Platform.PC && target.Target == null)) continue;
            var inventory = GameTradeState(build, null, null);
#if DEBUG
            _quoteBuild+=GC.GetAllocatedBytesForCurrentThread()-buildBytes;
#endif
            string[] compatibleMarkets = null;
#if DEBUG
            long checkBytes=GC.GetAllocatedBytesForCurrentThread();
#endif
            foreach (var language in languages) {
            int start = Math.Max(teamReady, language.Quote.ReadyMonth);
            if (LanguageResearch.Supplement.QueryLanguageSystem(language.Id, route.SystemId, CalendarYearAt(start),
                    LanguageResearchSupplement.SystemProfile(language.Id)) != TechSupportStatus.Supported) continue;
            int duration = CompetitorAI.B10MinimumTitleDuration(concept, null, CalendarYearAt(start), capacity);
            if ((long)start + duration + 1 >= int.MaxValue) continue;
            int finish = start + duration;
            var sku = TradeSkuFor(inventory, Platform.PC, null, finish);
            // The build and its device compatibility are fixed across the route's languages.
            compatibleMarkets ??= markets.Where(market => market.Cohorts.Any(cohort =>
                GameRunsInCohort(build, null, Platform.PC, cohort, GameMonth))).Select(market => market.Region).ToArray();
            foreach (string region in compatibleMarkets) {
                Consider(QuoteGameRetentionMedium(FixF02Medium.Physical));
                if (!CanGameTradeDigital(Platform.PC, null, sku.Medium, GameMonth)) continue;
                Consider(QuoteGameRetentionMedium(FixF02Medium.Digital));

                RetentionPublicationQuote? QuoteGameRetentionMedium(FixF02Medium medium)
                {
                    int year = CalendarYearAt(finish);
                    var plan = new FixF02GamePlan();
                    int age = (int)F02Age(build, plan);
                    var (_, _, platform) = F02Platform(Platform.PC, null, B02DirectPc(Platform.PC, medium, plan), year);
                    // The actual release submits the applicable reviews. Estimate only the legal initial review and its lead time.
                    var ratings = F02RegionReviews(build, region, year, plan, permit: true, onlyMedium: medium).ToArray();
                    if (platform?.MaxAge < age || ratings.Any(review => review.Contract.MaxAge < age)) return null;
                    decimal reviewCost = (decimal)(platform?.Annual ?? 0) + (platform?.Listing ?? 0) + (platform?.Certification ?? 0) +
                        ratings.Sum(review => (decimal)review.Contract.Certification);
                    var other = medium == FixF02Medium.Physical && CanGameTradeDigital(Platform.PC, null, sku.Medium, GameMonth)
                        ? F02Platform(Platform.PC, null, false, year).Contract : null;
                    if (other?.MaxAge < age) return null;
                    reviewCost += (decimal)(other?.Annual ?? 0) + (other?.Listing ?? 0) + (other?.Certification ?? 0);
                    long sale = (long)finish + Math.Max(platform?.Months ?? 0, other?.Months ?? 0) +
                        ratings.Select(review => review.Contract.Months).DefaultIfEmpty().Max();
                    if (sale >= int.MaxValue || sdk.B02KitExpiresMonth <= sale || sdk.B02ProgramExpiresMonth <= sale ||
                        version?.ScheduledSupportEndMonth <= sale || version?.SupportEndedMonth <= sale || annualSupportEnd <= sale) return null;
                    decimal mediaCost = 0;
                    if (medium == FixF02Medium.Physical || GameTradePhysicalShare(inventory, Platform.PC, null, sku.Medium,
                        build.PriceModel, GameMonth) > 0) {
                        var terms = GameTradeRules.Settings.Media[sku.Medium];
                        if (sku.Medium == IndustryMedium.Digital || terms.Minimum <= 0 ||
                            QuoteGameMediaBatch(build, inventory, sku, null, null, terms.Minimum, Math.Max(GameMonth, finish - terms.Lead)) is not {} batch ||
                            batch.Arrives > finish) return null;
                        mediaCost = (decimal)(batch.Manufacturing + batch.License);
                    }
                    decimal channel = region == home ? 0 : MarketChannelState.Quote(MarketChannelKind.Game,
                        F02PurchasingPower(region)).Monthly * (sale - GameMonth);
                    if (!reachable) throw new InvalidOperationException("Retention prefilter mismatch");
                    return new(route.SystemId, region, language.Id, start, finish, (int)sale,
                        language.Quote.Cost + sdk.Due, mediaCost, reviewCost, channel);
                }
            }
            }
#if DEBUG
            _quoteCheck+=GC.GetAllocatedBytesForCurrentThread()-checkBytes;
#endif
        }
        if ((markets.Length == 0 || languages.Length == 0) && best.HasValue)
            throw new InvalidOperationException("Invalid empty publication choice");
        return best;

        FixF11Quote ReadLanguageQuote(string language)
        {
            if (F11LanguageEntitled(buyer, language)) return new(0, ReadyMonth: GameMonth);
            if (TechAvailability.GetLanguageReadyMonth(buyer, language) is int ready && ready > GameMonth &&
                F11ExistingProjectEntitled(buyer, language)) return new(0, ReadyMonth: ready);
            return TechAvailability.HasLanguageTraining(buyer, GameMonth)
                ? new FixF11Quote(0, "language_training_in_progress") : F11PreviewDeployment(buyer, language);
        }

        void Consider(RetentionPublicationQuote? quote)
        {
            if (quote is not { } candidate) return;
            decimal cost = totalCost(candidate);
            if (cost >= bestCost) return;
            best = candidate;
            bestCost = cost;
        }
    }
}

public partial class AIStudio
{
    internal decimal QuoteGameRetentionStaffBill(GameManager game, string home, int month, int activeProjects, TalentApplicant[] trainees)
    {
        var away = trainees.Where(person => person.F19Work?.Course != null && person.F19Work.ReturnMonth >= month).ToArray();
        var signed = away.Select(person => person.Contract ?? GameManager.MarketContract(person.Id))
            .Where(source => Payroll.Contracts.Any(contract => contract.Source == source))
            .GroupBy(source => source).ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
        int pooled = away.Length - signed.Values.Sum();
        double regular = StaffPolicy.Current.RegularWorkHoursPerDay;
        double scheduled = RivalScheduledWorkHours(Math.Max(0, EmployeeCount - away.Length), activeProjects, regularFirstTitle: false);
        double insurance = 0;
        float wages = (float)SumContractWages(EmployeeCount, (wage, region, source, count) => {
            int leave = Math.Min(count, source == null ? pooled : signed.GetValueOrDefault(source));
            if (source == null) pooled -= leave;
            else if (leave > 0) signed[source] -= leave;
            double overtime = F19Payroll.OvertimePay(wage, regular, scheduled, 1);
            insurance += leave * game.F19SocialInsurance(wage, region ?? home, month) +
                (count - leave) * game.F19SocialInsurance(wage + overtime, region ?? home, month);
            return count * wage + (count - leave) * overtime;
        });
        return (decimal)(double)wages + (decimal)insurance;
    }
}
