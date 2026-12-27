using System;
using System.Collections.Generic;
using System.Linq;

public partial class IndustryCampaignData
{
    public FixF02PublicationState F02Publication { get; set; } = new();
}

public partial class GameProject
{
    internal IndustryPlatformTarget F02RivalTarget { get; set; }
    internal IndustryPlatformTarget F02SignedTarget => F02RivalTarget ?? PlatformTarget;
}

public partial class GameManager
{
    private static readonly Lazy<FixF02ReleaseRules> F02Rules = new(() => FixF02ReleaseRules.Load(
        Godot.FileAccess.GetFileAsString("res://data/fix_f02_release.json")));
    private FixF02PublicationState F02 => Industry.F02Publication ??= new();
    private static FixF02ReleaseRules F02Balance => F02Rules.Value;
    private const string F02Player = "0";
    private const string F02Authority = "@authority";
    private const string F02MarketOperator = "@market";
    private static string F02Rival(AIStudio studio) => "studio/" + CompetitorAI.IndustryStudioId(studio);
    private string F02Owner(AIStudio studio) => studio == null ? F02Player : F02Rival(studio);
    private static readonly Platform[] F02Platforms = [Platform.PC, Platform.Console, Platform.Mobile];
    private static IEnumerable<Platform> F02Forms(Platform platform) => platform == Platform.All ? F02Platforms : [platform];

    private long F02Cash(AIStudio studio) => (long)Math.Clamp(studio == null ? GovernanceCash :
        (double)studio.Wallet.Available, 0, (double)long.MaxValue / 2);

    private bool F02Pay(AIStudio studio, long amount, string label, string category = "publishing")
    {
        if (amount == 0) return true;
        if (F02Cash(studio) < amount) return false;
        if (studio == null) return _res.SpendMoney(amount, category, label);
        studio.PostCash(-amount, StudioCashKind.Expense, label, exact: -amount);
        return true;
    }

    private void F02Credit(string recipient, long amount, string work)
    {
        if (amount <= 0) return;
        if (recipient == F02Player) _res.EarnMoney(amount, "publishing", work);
        else if (_competitor?.Studios.FirstOrDefault(s => F02Rival(s) == recipient) is { } operatorStudio)
            ReceiveStudioRevenue(operatorStudio, amount, StudioCashKind.Contract, work);
    }

    private bool F02Submit(FixF02ReviewQuote quote, AIStudio studio, string category = "publishing")
    {
        if (ModDecisionReadOnly || !F02.Submit(quote, GameMonth, fee => F02Pay(studio, fee, quote.Build + "/" + quote.Route, category))) return false;
        if (quote.Listing > 0 && quote.RecoveryCopies > 0)
            F02.UpdateRecovery(new(quote.Owner, quote.Work, quote.Recipient, quote.Listing, quote.RecoveryCopies));
        F02Credit(quote.Recipient, quote.Total - quote.Rework, quote.Work);
        return true;
    }

    private string F02PlatformOwner(IndustryPlatformTarget target) => target?.Own == true ? F02Player :
        target?.SystemId != null ? F02MarketOperator :
        target?.Maker != null && RivalStudio(target.Maker) is { } studio ? F02Rival(studio) : F02MarketOperator;

    private (string Route, string Recipient, FixF02Contract Contract) F02Platform(Platform form,
        IndustryPlatformTarget target, bool direct, int year)
    {
        string kind = form switch { Platform.Console => "console", Platform.Mobile => "mobile", _ => direct ? "direct" : "pc-store" };
        string recipient = F02PlatformOwner(target);
        string route = target?.SystemId is { } system ? $"{kind}/{recipient}/historical/{system}" : target == null ? kind :
            FormattableString.Invariant($"{kind}/{recipient}/{target.ProductId}/{target.ModelQuarter}");
        // Independent BASIC tapes are not a Bally platform license or a native cartridge contract.
        return (route, recipient, target?.SystemId == BallySystemId ? null : F02Balance.Contract(kind, year));
    }

    private FixF02GamePlan F02Plan(GameProject p) => F02.Games.GetValueOrDefault(p.DesktopId) ?? new();
    private static FixF02Age F02SuggestedAge(GameProject p) => p.Theme is GameTheme.Horror or GameTheme.War || p.Genre == GameGenre.FPS
        ? FixF02Age.Mature : p.Genre is GameGenre.ACT or GameGenre.FTG ? FixF02Age.Teen : FixF02Age.Everyone;
    private static FixF02Age F02Age(GameProject p, FixF02GamePlan plan) => plan.DeclaredAge ?? F02SuggestedAge(p);
    internal FixF02GamePlan FixF02GetGamePlan(GameProject p) => HasIndustryCampaign && p != null ? F02Plan(p) : null;

    internal string FixF02PreviewGamePlan(GameProject p, FixF02GamePlan plan)
    {
        if (!HasIndustryCampaign || ModDecisionReadOnly || p == null || plan == null || !_devMgr.Projects.Contains(p) ||
            p.PostRelease == PostReleaseType.ConsoleHardware || plan.DeclaredAge.HasValue && !Enum.IsDefined(plan.DeclaredAge.Value) ||
            plan.PcMedium.HasValue && !Enum.IsDefined(plan.PcMedium.Value)) return Loc.Tr(FixF02Text.Key("unavailable"));
        var current = F02Plan(p);
        if ((current.Published || F02.History.Any(r => r.Quote.Owner == F02Player && r.Quote.Build == p.DesktopId)) &&
            (current.DirectPc != plan.DirectPc || current.PcMedium != plan.PcMedium || current.DeclaredAge != plan.DeclaredAge))
            return Loc.Tr(FixF02Text.Key("unavailable"));
        return null;
    }

    internal bool FixF02SetGamePlan(GameProject p, FixF02GamePlan plan)
    {
        if (FixF02PreviewGamePlan(p, plan) != null) return false;
        var current = F02Plan(p);
        F02.Games[p.DesktopId] = plan with { Published = current.Published, PublishedYear = current.PublishedYear, DomesticResumeMonth = current.DomesticResumeMonth };
        return true;
    }

    private IEnumerable<(string Route, string Recipient, FixF02Contract Contract, PlatformSdkTarget Program)> F02GamePlatforms(GameProject p,
        AIStudio studio, FixF02GamePlan plan, int year, bool includeNextBatch = false)
    {
        var source = GameDevManager.IsMarketEdition(p) || p.WizardPlan is { SystemIds.Length: > 0 } ? p : p.BaseProject ?? p;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (form, target) in B02GameRoutes(source, includeNextBatch))
        foreach (var (medium, _) in B02GameMedia(source, form, target, plan, GameMonth))
        {
            var (route, recipient, contract) = F02Platform(form, target, B02DirectPc(form, medium, plan), year);
            if (!seen.Add(route)) continue;
            if (contract == null) continue;
            bool own = recipient == F02Owner(studio);
            var program = !own && B02SharesDeveloperPlan(target) ? CurrentModelSdkTarget(target) : null;
            yield return (route, recipient, own ? contract with { Annual = 0, Listing = 0, Certification = 0, Resubmission = 0 } :
                program != null ? contract with { Annual = 0 } : contract, program);
        }
    }

    private IEnumerable<(string Route, FixF02Contract Contract)> F02RegionReviews(GameProject p, string region, int year,
        FixF02GamePlan plan, bool permit, FixF02Medium? onlyMedium = null, bool includeNextBatch = false)
    {
        foreach (var medium in (onlyMedium.HasValue ? [onlyMedium.Value] : B02GameRoutes(p, includeNextBatch)
                     .SelectMany(route => B02GameMedia(p, route.Form, route.Target, plan, GameMonth)).Select(route => route.Medium)).Distinct())
        {
            if (F02Balance.Rating(region, year) is not { } r) continue;
            bool digital = medium == FixF02Medium.Digital;
            bool questionnaire = digital && year >= r.QuestionnaireFrom && (!plan.DirectPc || p.Platform != Platform.PC) &&
                (int)F02Age(p, plan) < (int)FixF02Age.Adult;
            yield return ("rating/" + region + "/" + medium, new(0, 0, 0, digital ? questionnaire ? 0 : r.Digital : r.Physical,
                digital ? questionnaire ? 0 : r.Digital : r.Physical, questionnaire ? 0 : r.Months, int.MaxValue, r.MaxAge));
        }
        if (permit && region == "EA" && year >= F02Balance.PermitFrom &&
            (p.OnlineServices || (onlyMedium.HasValue ? onlyMedium == FixF02Medium.Digital : F02Online(p, plan, year))))
            yield return ("permit/EA", new(0, 0, 0, F02Balance.PermitPreparation, F02Balance.PermitPreparation,
                F02Balance.PermitMonths, int.MaxValue, F02Balance.MainlandMaxAge));
    }

    private bool F02Online(GameProject p, FixF02GamePlan plan, int year) => p.OnlineServices || B02GameRoutes(p)
        .Any(route => B02GameMedia(p, route.Form, route.Target, plan, GameMonth).Any(m => m.Medium == FixF02Medium.Digital));

    private IEnumerable<FixF02ReviewQuote> F02GameQuotes(GameProject p, AIStudio studio, string region, bool remediation,
        bool platform, bool ratings, bool permit, bool includeNextBatch = false)
    {
        var source = platform && !GameDevManager.IsMarketEdition(p) ? p.BaseProject ?? p : p;
        var plan = F02Plan(source);
        int year = plan.PublishedYear > 0 && source == p ? plan.PublishedYear : CalendarYearAt(GameMonth);
        string owner = F02Owner(studio);
        var age = F02Age(source, plan);
        long cash = F02Cash(studio);
        if (platform)
            foreach (var (route, recipient, contract, program) in F02GamePlatforms(p, studio, plan, year, includeNextBatch))
                yield return F02.Quote(owner, source.DesktopId, p.DesktopId, route, recipient, GameMonth, cash,
                    contract, p.BugCount, age, remediation, F02Balance) with { B02ProgramTarget = program };
        if (ratings || permit)
            foreach (var (route, contract) in F02RegionReviews(p, region, year, plan, permit, includeNextBatch: includeNextBatch))
            {
                bool isPermit = route == "permit/EA";
                if (!isPermit && !ratings) continue;
                var quote = F02.Quote(owner, p.DesktopId, p.DesktopId, route, F02Authority, GameMonth, cash,
                    contract, 0, age, false, F02Balance, isPermit && plan.DomesticResumeMonth > GameMonth ?
                        plan.DomesticResumeMonth + contract.Months : 0);
                if (isPermit && plan.DeferDomestic && quote.Status != FixF02ReviewStatus.Approved)
                    quote = quote with { BlockKey = FixF02Text.Key("deferred") };
                yield return quote;
            }
    }

    internal IReadOnlyList<FixF02ReviewQuote> FixF02PreviewGamePublication(GameProject p, string region, bool remediation = false)
    {
        if (!HasIndustryCampaign || !MarketChannelState.ValidRegion(region) || p == null ||
            !(_devMgr.Projects.Contains(p) || _devMgr.CompletedProjects.Contains(p)) ||
            !GameDevManager.IsMarketEdition(p) && p.BaseProject == null || p.PostRelease == PostReleaseType.ConsoleHardware) return [];
        return F02GameQuotes(p, null, region, remediation, true, GameDevManager.IsMarketEdition(p), GameDevManager.IsMarketEdition(p),
            includeNextBatch: p.IsReleased).ToArray();
    }

    internal string FixF02PreviewGameSubmission(GameProject p, string region, string route, bool remediation = false)
    {
        if (ModDecisionReadOnly || p == null) return Loc.Tr(FixF02Text.Key("unavailable"));
        if (!p.IsReleased && _devMgr.B02ReleasePreparationBlock(p) is { } reason) return PlaytestText.Get(reason);
        var quote = FixF02PreviewGamePublication(p, region, remediation).FirstOrDefault(q => q.Route == route);
        return quote == null || quote.Status == FixF02ReviewStatus.Approved ? Loc.Tr(FixF02Text.Key("unavailable")) : FixF02Text.Localize(quote.BlockKey);
    }

    internal string FixF02SubmitGameReview(GameProject p, string region, string route, bool remediation = false)
    {
        if (FixF02PreviewGameSubmission(p, region, route, remediation) is { } blocker) return blocker;
        var quote = FixF02PreviewGamePublication(p, region, remediation).First(q => q.Route == route);
        if (!F02Submit(quote, null)) return Loc.Tr(FixF02Text.Key("unavailable"));
        if (!p.IsReleased && quote.Rework > 0 && p.BugCount > quote.Defects) p.FixBugs(p.BugCount - quote.Defects);
        return null;
    }

    private string F02Process(IEnumerable<FixF02ReviewQuote> quotes, AIStudio studio, bool automatic, string category = "publishing")
    {
        string blocker = null;
        foreach (var q in quotes)
        {
            if (q.Status == FixF02ReviewStatus.Approved)
            {
                B02LinkDeveloperPlan(q.Owner, q.Route, q.B02ProgramTarget);
                if (!F02RenewAccount(q.Owner, q.Route, studio)) blocker ??= FixF02Text.Key("cash");
                continue;
            }
            if (q.BlockKey != null) { blocker ??= q.BlockKey; continue; }
            if (automatic && F02Submit(q, studio, category))
            {
                var result = F02.Receipt(q.Owner, q.Build, q.Route).At(GameMonth);
                if (result == FixF02ReviewStatus.Approved) continue;
                blocker ??= FixF02Text.Key(result == FixF02ReviewStatus.Pending ? "pending" : "required");
            }
            else blocker ??= FixF02Text.Key(automatic && F02Cash(studio) < q.Total ? "cash" : "required");
        }
        return blocker;
    }

    internal string B02F05PreparationKey(GameProject game)
    {
        if (!HasIndustryCampaign) return null;
        var quotes = F02GameQuotes(game, null, HomeRegion, false, true, false, false);
        return quotes.Any(q => q.FindingKey == FixF02Text.Key("defects") ||
            F02.Receipt(q.Owner, q.Build, q.Route)?.Quote is { Rework: > 0 } repaired && game.BugCount > repaired.Defects)
            ? FixF02Text.Key("defects") : null;
    }

    internal string FixF02PrepareGame(GameProject p, AIStudio studio = null)
    {
        if (!HasIndustryCampaign) return null;
        var plan = F02Plan(GameDevManager.IsMarketEdition(p) ? p : p.BaseProject ?? p);
        string home = studio == null ? HomeRegion : F02StudioHome(studio);
        bool edition = GameDevManager.IsMarketEdition(p);
        var certifiedRegions = edition ? p.F05Certificate?.Routes.Select(route => route.Region).ToArray() : null;
        var first = F02GameQuotes(p, studio, home, false, true, edition && certifiedRegions == null, false).ToArray();
        var retries = first.Where(q => q.Status == FixF02ReviewStatus.Rejected && q.Attempt > 1).Select(q => q.Route).ToHashSet();
        if (studio == null && p.F05Certificate != null && retries.Count > 0)
            return FixF02Text.Key("defects");
        var quotes = retries.Count == 0 ? first : F02GameQuotes(p, studio, home, true, true, edition && certifiedRegions == null, false)
            .Select((q, i) => retries.Contains(q.Route) ? q : first[i]).ToArray();
        string reason = F02Process(quotes, studio, plan.Automatic);
        if (certifiedRegions != null)
        {
            bool anyApproved = false;
            string firstBlock = null;
            foreach (string region in certifiedRegions)
            {
                var regionalBlock = F02Process(F02GameQuotes(p, studio, region, false, false, true, false), studio, plan.Automatic);
                if (regionalBlock == null) anyApproved = true;
                else firstBlock ??= regionalBlock;
                if (region == "EA" && plan.Automatic)
                    F02Process(F02GameQuotes(p, studio, region, false, false, false, true), studio, true);
            }
            if (!anyApproved) reason ??= firstBlock ?? FixF02Text.Key("required");
        }
        else if (edition && plan.Automatic) F02Process(F02GameQuotes(p, studio, home, false, false, false, true), studio, true);
        if (studio != null || reason == null && p.F05Certificate == null)
        {
            var repaired = quotes.Where(q => q.Rework > 0 || q.Status == FixF02ReviewStatus.Approved)
                .Select(q => F02.Receipt(q.Owner, q.Build, q.Route))
                .Where(r => r?.Quote.Rework > 0 && (studio == null || r.At(GameMonth) == FixF02ReviewStatus.Approved))
                .Select(r => r.Quote.Defects).DefaultIfEmpty(p.BugCount).Min();
            if (studio != null) p.BugCount = Math.Min(p.BugCount, repaired);
            else if (p.BugCount > repaired) p.FixBugs(p.BugCount - repaired);
        }
        return reason;
    }

    internal void FixF02RecordGamePublication(GameProject p)
    {
        if (HasIndustryCampaign) F02.Games[p.DesktopId] = F02Plan(p) with { Published = true, PublishedYear = CalendarYearAt(GameMonth) };
    }

    internal bool FixF02NeedsPatchCertification(GameProject p) => HasIndustryCampaign && p?.BaseProject is { } parent &&
        p.PostRelease is PostReleaseType.BugFixPatch or PostReleaseType.ContentUpdate or PostReleaseType.Expansion or PostReleaseType.SkinDLC &&
        F02GamePlatforms(p, null, F02Plan(parent), CalendarYearAt(GameMonth)).Any();

    internal void FixF02DomesticChoice(GameProject p, bool postpone)
    {
        if (!HasIndustryCampaign || p == null) return;
        var plan = F02Plan(p);
        int decisionMonth = GameMonth;
        if (postpone)
        {
            int existingDue = F02.Receipt(F02Player, p.DesktopId, "permit/EA")?.Quote.DueMonth ?? GameMonth;
            decisionMonth = Math.Max(GameMonth, existingDue) + F02Balance.PermitMonths;
        }
        F02.Games[p.DesktopId] = plan with { DeferDomestic = false, DomesticResumeMonth = decisionMonth };
        if (!postpone) F02Process(F02GameQuotes(p, null, "EA", false, false, false, true), null, true);
    }

    internal bool FixF02DomesticEvent(GameProject p) => HasIndustryCampaign &&
        F02RegionReviews(p, "EA", CalendarYearAt(GameMonth), F02Plan(p), true).Any(x => x.Route == "permit/EA") &&
        F02.Receipt(F02Player, p.DesktopId, "permit/EA")?.At(GameMonth) != FixF02ReviewStatus.Approved;

    private double F02ComplianceReach(GameProject p, string owner, string region, Platform form, int month, bool checkPlatform,
        IndustryPlatformTarget target, FixF02Medium medium)
    {
        if (target?.SystemId == BallySystemId && (medium != FixF02Medium.Physical || !BallyTitle(p) ||
            HistoricalBallyBasicDevices(region, month) <= 0)) return 0;
        if (!HasIndustryCampaign || !F02.Games.TryGetValue(p.DesktopId, out var plan) || !plan.Published) return 1;
        int year = plan.PublishedYear > 0 ? plan.PublishedYear : CalendarYearAt(month);
        var (route, _, contract) = F02Platform(form, target, B02DirectPc(form, medium, plan), year);
        if (checkPlatform && contract != null && (!F02ApprovalActive(owner, p.DesktopId, route, month) || !B02PublicationProgram(target, owner))) return 0;
        double reach = F02Balance.Audience(F02Age(p, plan));
        foreach (var requirement in F02RegionReviews(p, region, year, plan, true, medium))
        {
            var receipt = F02.Receipt(owner, p.DesktopId, requirement.Route);
            if (requirement.Route == "permit/EA")
            {
                if (receipt?.At(month) != FixF02ReviewStatus.Approved || month < plan.DomesticResumeMonth || plan.DeferDomestic)
                    reach *= 1 - F02Balance.MainlandShareOfEA;
            }
            else if (receipt?.At(month) != FixF02ReviewStatus.Approved) return 0;
        }
        return reach;
    }

    private bool F02ApprovalActive(string owner, string build, string route, int month) =>
        F02.Receipt(owner, build, route) is { } receipt && receipt.At(month) == FixF02ReviewStatus.Approved &&
        (F02.Account(owner, route) == null || F02.Enrolled(owner, route, month));

    internal double FixF02RegionalGameReach(GameProject p, string channelOwner, string region, Platform form, int month) =>
        B02GameCohortReach(p, channelOwner, region, form, month, p.F02SignedTarget?.Platform == form ? p.F02SignedTarget : null);

    internal double FixF02LicensedGameReach(GameProject p, AIStudio studio, string region, Platform form, int month) =>
        B02GameCohortReach(p, F02Owner(studio), region, form, month,
            p.F02SignedTarget?.Platform == form ? p.F02SignedTarget : null, licensedDistribution: true);
}
