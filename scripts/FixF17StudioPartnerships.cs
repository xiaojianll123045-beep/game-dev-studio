using System;
using System.Collections.Generic;
using System.Linq;

public sealed record FixF17FrameworkQuote(string Studio, int EndsBefore, long Retainer, int FirstLookMonths, int TargetTitles, string DisabledReason);
public sealed record FixF17FrameworkExitQuote(string Studio, long Refund, int Month, string DisabledReason);
public sealed class FixF17Framework
{
    public int Starts { get; set; }
    public int EndsBefore { get; set; }
    public int FirstLookMonths { get; set; }
    public int TargetTitles { get; set; }
    public long Retainer { get; set; }
    public long Remaining { get; set; }
    public int Delivered { get; set; }
    public Dictionary<long, int> FirstLookDeadlines { get; set; } = new();
}

public sealed record FixF17SeedQuote(string Name, int Founders, int Cost, int Shares, string DisabledReason);

public partial class IndustryCampaignData
{
    public Dictionary<string, FixF17Framework> StudioFrameworks { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, FixF17PublishingAccount> GamePublishingFinance { get; set; } = new(StringComparer.Ordinal);
}

public partial class GameManager
{
    private bool F17IndependentCompany(string name) => !string.IsNullOrEmpty(name) &&
        RivalStudio(name) is { IsOperating: true, IsAcquired: false } studio && !ControlsCorporateStudio(studio) && !CourtFrozen(name);

    private bool F17PublisherEligible(IndustryRivalFirm firm, AIStudio studio, long price) => IndependentRival(firm) &&
        studio.Releases.Count > 0 && !CourtFrozen(studio.Name) && studio.Wallet.Available >=
        Math.Max(FixF17Balance.Value.MinimumPublisherCash, studio.EmployeeCount * (decimal)PopRules.ReservePerWorker) + price;

    public IReadOnlyList<string> GamePublishingFinanciers() => !HasIndustryCampaign ? [] : MarketRivals.Firms
        .Where(firm => RivalStudio(firm.Name) is { } studio && F17PublisherEligible(firm, studio, 0))
        .OrderByDescending(firm => firm.DistributionAccounts).ThenByDescending(firm => firm.MarketShare).Select(firm => firm.Name).ToArray();

    public FixF17PublishingQuote PreviewGamePublishingFinance(GameProject game, string publisher, bool fundDevelopment = true)
    {
        var rules = FixF17Balance.Value;
        if (!HasIndustryCampaign || !ModAPI.IsFeatureEnabled(ModAPI.Features.PublishingSystem) || _gameOver ||
            game is not { IsReleased: false, PostRelease: PostReleaseType.None or PostReleaseType.Sequel, Phase: DevPhase.Developing or DevPhase.Polishing or DevPhase.Testing or DevPhase.ReadyToRelease } ||
            !_devMgr.Projects.Contains(game) || string.IsNullOrEmpty(game.DesktopId) || Industry.GamePublishingFinance.ContainsKey(game.DesktopId) ||
            game.GarageStudioRevenueShare < 1 || !F17IndependentCompany(publisher) || FindRivalFirm(publisher) is not { } firm)
            return new(publisher, 0, 0, 0, Loc.Tr("fix.f17.unavailable"));
        int remaining = (int)Math.Clamp(Math.Ceiling(game.EstimatedMonths - game.MonthsSpent), 1, int.MaxValue);
        float quality = game.ExpectedScore > 0 ? game.ExpectedScore : game.EffectiveGameplayScore;
        long advance = fundDevelopment ? F17Advance(remaining) : 0;
        long promotion = F17Promotion(Math.Max(rules.QualificationReview, quality));
        float share = Math.Clamp(rules.DefaultShare + (rules.QualificationReview - quality) / 400,
            rules.MinimumShare, rules.MaximumShare);
        string reason = !F17PublisherEligible(firm, RivalStudio(publisher), advance + promotion) ? Loc.Tr("fix.f17.funds") : null;
        return new(publisher, advance, promotion, share, reason);
    }

    public bool SignGamePublishingFinance(GameProject game, string publisher, bool fundDevelopment, FixF17PublishingQuote expected)
    {
        var quote = PreviewGamePublishingFinance(game, publisher, fundDevelopment);
        if (!quote.Available || quote != expected) return false;
        RivalStudio(publisher).PostCash(-quote.TotalCommitment, StudioCashKind.Contract, "publishing/commitment/" + game.DesktopId);
        Industry.GamePublishingFinance.Add(game.DesktopId, FixF17PublishingAccount.Sign(quote));
        _res.EarnMoney(quote.SigningPayment, "publishing", game.Name);
        F17FundPlayerMilestone(game);
        return true;
    }

    public FixF17PublishingAccount ReadGamePublishingFinance(GameProject game) => F17PlayerPublishing(game)?.Snapshot();

    private FixF17PublishingAccount F17PlayerPublishing(GameProject game) => HasIndustryCampaign && !string.IsNullOrEmpty(game?.DesktopId) ?
        Industry.GamePublishingFinance.GetValueOrDefault(game.DesktopId) : null;

    private void F17FundPlayerMilestone(GameProject game)
    {
        if (F17PlayerPublishing(game) is not { Closed: false, Launched: false } account ||
            game.DevProgress < 1 && game.Phase is not (DevPhase.Testing or DevPhase.ReadyToRelease)) return;
        long amount = account.AcceptMilestone();
        if (amount > 0) _res.EarnMoney(amount, "publishing", game.Name);
    }

    internal void F17LaunchPlayerPublishing(GameProject game)
    {
        if (F17PlayerPublishing(game) is not { Closed: false } account) return;
        F17FundPlayerMilestone(game);
        account.Launch();
    }

    internal long F17PlayerPromotion(GameProject game) => F17PlayerPublishing(game)?.PromotionSpent ?? 0;

    internal float F17SplitPlayerPayout(GameProject game, float amount)
    {
        if (F17PlayerPublishing(game) is not {} account) return amount;
        float publisher = account.Allocate(amount);
        F17CreditStudioParty(account.Counterparty, publisher, StudioCashKind.Royalty, "publishing/" + game.DesktopId);
        return amount - publisher;
    }

    internal void F17UpdatePlayerPublishing()
    {
        if (!HasIndustryCampaign) return;
        foreach (var (id, account) in Industry.GamePublishingFinance)
        {
            if (account.Closed || account.Launched) continue;
            var game = _devMgr.Projects.Find(game => game.DesktopId == id);
            if (game == null)
                F17CreditStudioParty(account.Counterparty, account.Cancel(), StudioCashKind.Contract, "publishing/refund/" + id);
            else F17FundPlayerMilestone(game);
        }
        F17UpdateFrameworks();
    }

    public FixF17FrameworkQuote PreviewStudioFramework(string name)
    {
        var rules = FixF17Balance.Value;
        string reason = !HasIndustryCampaign || !ModAPI.IsFeatureEnabled(ModAPI.Features.PublishingSystem) || _gameOver ||
            !F17IndependentCompany(name) || !PopulationPublishesGames(name) || RivalStudio(name).Releases.Count == 0 ||
            Industry.StudioFrameworks.TryGetValue(name, out var active) && GameMonth < active.EndsBefore ? Loc.Tr("fix.f17.unavailable") :
            _res.Money < rules.FrameworkRetainer ? Loc.Tr("fix.f17.funds") : null;
        return new(name, GameMonth + rules.FrameworkTerm, rules.FrameworkRetainer, rules.FrameworkFirstLook,
            rules.FrameworkMinimumDeliveries, reason);
    }

    public bool SignStudioFramework(FixF17FrameworkQuote expected)
    {
        if (expected == null) return false;
        var quote = PreviewStudioFramework(expected.Studio);
        if (quote != expected || quote.DisabledReason != null || !_res.SpendMoney(quote.Retainer, "publishing", quote.Studio)) return false;
        F17CloseFramework(quote.Studio);
        Industry.StudioFrameworks[quote.Studio] = new() { Starts = GameMonth, EndsBefore = quote.EndsBefore,
            FirstLookMonths = quote.FirstLookMonths, TargetTitles = quote.TargetTitles, Retainer = quote.Retainer, Remaining = quote.Retainer };
        F17UpdateFrameworks();
        return true;
    }

    public FixF17FrameworkExitQuote PreviewStudioFrameworkExit(string name)
    {
        var accord = ReadStudioFramework(name);
        return new(name, accord?.Remaining ?? 0, GameMonth, !F17HasFirstLook(name) ? Loc.Tr("fix.f17.unavailable") : null);
    }

    public bool ExitStudioFramework(FixF17FrameworkExitQuote expected)
    {
        if (expected == null || expected.DisabledReason != null || PreviewStudioFrameworkExit(expected.Studio) != expected) return false;
        F17CloseFramework(expected.Studio);
        return true;
    }

    public FixF17Framework ReadStudioFramework(string name) => HasIndustryCampaign && !string.IsNullOrEmpty(name) &&
        Industry.StudioFrameworks.TryGetValue(name, out var agreement) ? new() {
            Starts = agreement.Starts, EndsBefore = agreement.EndsBefore, FirstLookMonths = agreement.FirstLookMonths,
            TargetTitles = agreement.TargetTitles, Retainer = agreement.Retainer, Remaining = agreement.Remaining,
            Delivered = agreement.Delivered, FirstLookDeadlines = new(agreement.FirstLookDeadlines)
        } : null;

    internal bool F17HasFirstLook(string name) => HasIndustryCampaign && !string.IsNullOrEmpty(name) && Industry.StudioFrameworks.TryGetValue(name, out var accord) &&
        GameMonth < accord.EndsBefore && F17IndependentCompany(name);

    private bool F17HoldRightsForFirstLook(string name, long serial) => F17HasFirstLook(name) &&
        (!Industry.StudioFrameworks[name].FirstLookDeadlines.TryGetValue(serial, out int deadline) || GameMonth < deadline);

    private void F17UpdateFrameworks()
    {
        foreach (var (name, accord) in Industry.StudioFrameworks.ToArray())
        {
            if (!F17HasFirstLook(name)) { F17CloseFramework(name); continue; }
            foreach (var row in _competitor.UpcomingReleases.Where(row => row.studio.Name == name && row.game.Distribution?.Exclusive != true))
                accord.FirstLookDeadlines.TryAdd(row.game.WorkSerial, Math.Min(accord.EndsBefore, GameMonth + accord.FirstLookMonths));
        }
    }

    private void F17CloseFramework(string name)
    {
        if (!Industry.StudioFrameworks.TryGetValue(name, out var accord)) return;
        if (accord.Remaining > 0) _res.EarnMoney(accord.Remaining, "publishing", name);
        accord.Remaining = 0;
        accord.EndsBefore = Math.Min(accord.EndsBefore, GameMonth);
    }

    internal void F17FrameworkDelivery(string name, int launch)
    {
        if (!F17HasFirstLook(name)) return;
        var accord = Industry.StudioFrameworks[name];
        if (launch < accord.Starts) return;
        accord.Delivered++;
        if (accord.Delivered > accord.TargetTitles) return;
        long payment = accord.Delivered == accord.TargetTitles ? accord.Remaining : accord.Retainer / accord.TargetTitles;
        accord.Remaining -= payment;
        F17CreditStudioParty(name, payment, StudioCashKind.Contract, "publishing/framework");
    }

    public FixF17SeedQuote PreviewStudioIncubation(string proposed)
    {
        string name = proposed?.Trim();
        if (!HasIndustryCampaign || _gameOver || !Founder.HasCreated || CourtFrozen(0) || PlayerFinanceFrozen || string.IsNullOrEmpty(name) || name.Length > 64 ||
            name.Any(char.IsControl) || name == RivalPlayer || name == Founder.CompanyName || CompetitorCompanyId(name) >= 0 ||
            Population.Archive.Any(company => company.Name == name) || RivalStudio(name) != null || Empire.TalentPool < PopRules.Founders)
            return new(name, PopRules.Founders, PopRules.SeedCash, PopRules.MinorityShares, Loc.Tr("fix.f17.unavailable"));
        double surplus = _res.Money - _empMgr.Employees.Count * (double)PopRules.ReservePerWorker;
        string reason = CanFinancePopulationVenture(_res.Money, surplus, PopRules.SeedCash) ? null : Loc.Tr("fix.f17.funds");
        return new(name, PopRules.Founders, PopRules.SeedCash, PopRules.MinorityShares, reason);
    }

    public bool FundStudioIncubation(FixF17SeedQuote expected)
    {
        if (expected == null) return false;
        var quote = PreviewStudioIncubation(expected.Name);
        if (quote != expected || quote.DisabledReason != null) return false;
        var undo = IndustryKernelMonthUndo.Begin(this);
        try
        {
            if (!_res.SpendMoney(quote.Cost, "stock", quote.Name)) return false;
            Empire.TalentPool -= quote.Founders;
            var wave = new CompetitorIncubator(0, EmpireKind.Games, GameMonth, quote.Founders, 0, 0);
            if (FundPopulationStartup(EmpireKind.Games, wave, quote.Name, quote.Founders, null, playerSponsor: true) != null) return true;
            undo.Restore();
            return false;
        }
        catch { undo.Restore(); throw; }
        finally { undo.Release(); }
    }
}
