using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

public enum AiCompanyPersonality { Content, Technology, Platform, Price, Licensing }
public enum AiResearchLine { Language, OperatingSystem, Hardware, Software, Game }
public enum AiThreatKind { Pressure, LicenseRefusal, ShareDisplacement }
public enum AiTacticAction
{
    SwitchPlatform, UseExistingAlternative, UseOpenSource, Negotiate, PassCostToCustomers,
    StartReplacementResearch, EvaluateReplacementResearch, MoveUsers, PublishTerms, CounterPressure,
    Discount, IncreaseMarketing, LaunchNextGeneration, Poach, BuildCompetitorProduct, SellReplacement,
    ShareAlternative, CollectiveSwitch, JointResearch, JointComplaint
}

// Month uses one calendar coordinate throughout each decision. Seed is the persisted campaign seed.
public sealed record AiTacticalContext(int Level, int Month, int Seed, string CompanyId,
    AiCompanyPersonality Personality, bool ReliableIntelligence = true);
public sealed record AiThreat(AiThreatKind Kind, string OpponentId, int StartMonth, bool ForecastLoss,
    double CumShareLossPp, int ConsecutiveShareLossMonths, int? ShareThresholdReachedMonth,
    int ConsecutiveSalesLossMonths, bool PressureAnnounced = false)
{
    // Stable ID from the source ledger (market, product or event). Distinguishes concurrent threats.
    public string Id { get; init; }
    public int? PressureNoticeMonth { get; init; }
}

// Each candidate is already quoted and checked by the same rules used for the player.
// Joint actions require consenting AI partners affected by the same opponent; candidates may list only such partners.
public sealed record AiTacticCandidate(string Id, AiTacticAction Action, double Score,
    bool SafeWhenUncertain = true, AiCompanyPersonality? PreferredPersonality = null)
{
    public IReadOnlyCollection<string> OtherAffectedAiCompanyIds { get; init; } = Array.Empty<string>();
}

public sealed record AiResearchDecisionContext(int Level, int Month, int Seed, string CompanyId,
    AiCompanyPersonality Personality, bool CashAmple, bool HasAnyActiveProject, IReadOnlyCollection<string> ActiveDirections)
{
    public bool ReliableIntelligence { get; init; } = true;
}
public sealed record AiResearchCandidate(string Id, string DirectionId, AiResearchLine Line, int WindowMonth,
    int? HistoricalAppearanceMonth, bool CompetitorAlreadyReleased, bool AffordableAndStaffed,
    bool CanStartUnderSharedRules, bool HasForecast, double Score)
{
    public bool HistoricalEntry { get; init; }
    public bool StaffingShortfall { get; init; }
    public bool SafeWhenUncertain { get; init; } = true;
}

public enum AiAllianceAction { Accept, Propose, Coordinate, OrganizeAgainstLeader, Disband }
public sealed record AiAllianceCandidate(string Id, AiAllianceAction Action, double Score, bool IsRelatedMarketLeader = false,
    bool ObjectiveAchieved = false, bool SafeWhenUncertain = true);

public enum AiAntitrustAction { AcceptRemedy, SubmitEvidence, GatherEvidence, Report, CompeteForCustomers,
    PrepareEvidenceAsAffectedParty, JointReport, AvoidCrossingThreshold }
public sealed record AiAntitrustCandidate(string Id, AiAntitrustAction Action, double Score,
    bool OwnInvestigation = false, bool ExcessivePressureAgainstUs = false, bool OpponentOverThreshold = false,
    bool OpponentInRemedyPeriod = false, bool HasAffectedAiPartners = false, bool OwnMarketAtRisk = false,
    bool SafeWhenUncertain = true);

// A quote can represent a legally combinable package on one product. Points are incremental.
public sealed record AiPressureCandidate(string Id, double Score, int Points, int UsedTargetPoints,
    double OpponentDependence, bool ShareDisplacementSignificant, bool MatchesPersonality,
    bool CanApplyUnderSharedRules, bool StaysBelowAntitrustThreshold, bool SafeWhenUncertain = true);

/// <summary>Pure decisions over a monthly snapshot. The caller owns history, quotes, execution and reporting.</summary>
public static class IndustryAiBrain
{
    // Timings, thresholds, bet counts and error rates come from impl07 (numeric/数值稿.md §8).
    private static GlobalSettings.Difficulty DifficultyFor(int level) => level is >= 1 and <= 5
        ? (GlobalSettings.Difficulty)level : GlobalSettings.Difficulty.Normal;

    public static AiCompanyPersonality PersonalityFor(CompetitorSpecies species) => species switch
    {
        CompetitorSpecies.BLUE_OCEAN_TOYMASTER => AiCompanyPersonality.Content,
        CompetitorSpecies.PERF_HARDWARE_JUNKIE or CompetitorSpecies.IDM_SILICON_TITAN => AiCompanyPersonality.Technology,
        CompetitorSpecies.FAST_FOLLOWER_CLONER => AiCompanyPersonality.Price,
        CompetitorSpecies.PURE_IP_NPE => AiCompanyPersonality.Licensing,
        _ => AiCompanyPersonality.Platform
    };

    // Public funding quotes have already passed the same admissions rules as player quotes.
    internal static CompanyFundingApplication ChoosePublicFunding(int level, AiCompanyPersonality personality,
        decimal cashReserve, IEnumerable<(CompanyFundingApplication Application, decimal Amount)> quotes)
    {
        var difficulty = DifficultyFor(level);
        return quotes.Where(q => q.Application.Kind == CompanyFundingKind.IndustrySubsidy ||
                difficulty >= GlobalSettings.Difficulty.Normal && cashReserve < q.Amount)
            .OrderByDescending(q => q.Application.Kind == CompanyFundingKind.IndustrySubsidy ||
                personality is AiCompanyPersonality.Price or AiCompanyPersonality.Platform ? q.Amount : q.Amount / 2m)
            .ThenBy(q => q.Application.Kind)
            .ThenBy(q => q.Application.ProjectId, StringComparer.Ordinal)
            .Select(q => q.Application).FirstOrDefault();
    }

    public static IReadOnlyList<AiResearchCandidate> ChooseResearch(AiResearchDecisionContext context,
        IEnumerable<AiResearchCandidate> candidates) => ChooseResearchCore(context, candidates, staffing: false);

    // The caller quotes real staffing shortfalls with sufficient finances; it still hires through the shared labor market.
    public static IReadOnlyList<AiResearchCandidate> ChooseResearchStaffing(AiResearchDecisionContext context,
        IEnumerable<AiResearchCandidate> candidates) => ChooseResearchCore(context, candidates, staffing: true);

    private static IReadOnlyList<AiResearchCandidate> ChooseResearchCore(AiResearchDecisionContext context,
        IEnumerable<AiResearchCandidate> candidates, bool staffing)
    {
        var level = DifficultyFor(context.Level);
        var rules = AiDifficultyRules.For(level);
        var occupied = new HashSet<string>(context.ActiveDirections ?? Array.Empty<string>(), StringComparer.Ordinal);
        int slots = rules.ConcurrentBetDirections - occupied.Count;
        if (slots <= 0 || level == GlobalSettings.Difficulty.Relaxed && (!context.CashAmple || context.HasAnyActiveProject))
            return Array.Empty<AiResearchCandidate>();

        bool CanPrepare(AiResearchCandidate c) => staffing && c.HasForecast && context.ReliableIntelligence &&
            rules.ProjectWindowLeadMonths > 0 && (long)c.WindowMonth - context.Month <= rules.ProjectWindowLeadMonths;
        var eligible = candidates.Where(c => c != null && (c.CanStartUnderSharedRules || CanPrepare(c)) && ValidScore(c.Score) &&
                !string.IsNullOrWhiteSpace(c.Id) && !string.IsNullOrWhiteSpace(c.DirectionId) && !occupied.Contains(c.DirectionId) &&
                (staffing ? c.StaffingShortfall && !c.AffordableAndStaffed : c.AffordableAndStaffed))
            .Where(c => c.HistoricalAppearanceMonth is not int first || context.Month >= first || CanPrepare(c))
            .Where(c => c.HistoricalEntry || level != GlobalSettings.Difficulty.Easy || c.CompetitorAlreadyReleased)
            .Where(c => c.HistoricalEntry && context.Month >= c.WindowMonth ||
                (long)context.Month - c.WindowMonth >= rules.MinimumProjectWindowAgeMonths ||
                context.ReliableIntelligence && c.HasForecast && rules.ProjectWindowLeadMonths > 0 &&
                (long)context.Month - c.WindowMonth >= -rules.ProjectWindowLeadMonths)
            .Where(c => level != GlobalSettings.Difficulty.Hard || context.ReliableIntelligence || c.SafeWhenUncertain)
            .Where(c => level != GlobalSettings.Difficulty.Hard || context.ReliableIntelligence || context.Month >= c.WindowMonth);
        var draw = DmExposureDecision.ResearchBands;
        AiResearchCandidate[] choices;
        if (draw != null)
        {
            var pool = eligible.OrderBy(c => c.Id, StringComparer.Ordinal).ThenBy(c => c.DirectionId, StringComparer.Ordinal).ToArray();
            if (pool.Length < 2) return pool;
            var ranks = new double[pool.Length];
            ulong seed = unchecked(((ulong)(uint)context.Seed << 32) | (uint)context.Month) ^ (staffing ? 1UL << 63 : 0);
            foreach (char ch in context.CompanyId ?? "") seed = unchecked((seed ^ ch) * 1099511628211UL);
            int cap = Math.Min(pool.Length, slots + 1);
            Span<int> top = cap <= 64 ? stackalloc int[cap] : new int[cap];
            Span<int> meta = pool.Length <= 64 ? stackalloc int[pool.Length] : new int[pool.Length];
            Dictionary<string,int> ids = pool.Length > 16 ? new(StringComparer.Ordinal) : null;
            for (int i=0; i<pool.Length; ++i)
            {
                var item = pool[i];
                int id = i;
                if (ids != null) { if (!ids.TryAdd(item.DirectionId,i)) id = ids[item.DirectionId]; }
                else for (int j=0;j<i;++j) if (pool[j].DirectionId == item.DirectionId) { id = j; break; }
                meta[i] = (id << 2) | (item.HistoricalEntry ? 2 : 0) | (LikesResearch(context.Personality, item.Line) ? 1 : 0);
                ranks[i] = item.Score;
            }
            int chosen = DmExposureDecision.Projects(seed, ref ranks[0], ref meta[0], pool.Length, ref top[0], cap);
            if (chosen < 1 || chosen > cap) throw new InvalidOperationException("Invalid project selection");
            choices = new AiResearchCandidate[chosen];
            for (int i=0;i<chosen;++i) choices[i] = pool[top[i]];
#if DEBUG
            if (DmExposureDecision.VerifyProjects)
            {
                var scores = pool.Select(item => item.Score).ToArray();
                if (draw(seed, ref scores[0], scores.Length) != 1) throw new InvalidOperationException("Invalid reference scores");
                var expected = Enumerable.Range(0,pool.Length).OrderByDescending(i => pool[i].HistoricalEntry)
                    .ThenByDescending(i => pool[i].HistoricalEntry ? pool[i].Score : scores[i])
                    .ThenByDescending(i => LikesResearch(context.Personality, pool[i].Line))
                    .Select(i => pool[i]).DistinctBy(c => c.DirectionId, StringComparer.Ordinal).Take(cap);
                if (!choices.SequenceEqual(expected)) throw new InvalidOperationException("Native project mismatch");
            }
#endif
        }
        else choices = eligible
            .OrderByDescending(c => c.HistoricalEntry)
            .ThenByDescending(c => c.Score)
            .ThenByDescending(c => LikesResearch(context.Personality, c.Line))
            .ThenBy(c => c.Id, StringComparer.Ordinal)
            .ThenBy(c => c.DirectionId, StringComparer.Ordinal)
            .DistinctBy(c => c.DirectionId, StringComparer.Ordinal).ToArray();
        var brainContext = new AiTacticalContext(context.Level, context.Month, context.Seed, context.CompanyId,
            context.Personality, context.ReliableIntelligence);
        // A mistake can skip a superior direction only when there is a lower-ranked eligible one to choose.
        int skip = choices.Length > slots && !choices[0].HistoricalEntry && Mistake(brainContext, staffing ? "staffing" : "research", "") ? 1 : 0;
        return choices.Skip(skip).Take(slots).ToArray();
    }

    private static bool LikesResearch(AiCompanyPersonality personality, AiResearchLine line) => personality switch
    {
        AiCompanyPersonality.Content => line is AiResearchLine.Game or AiResearchLine.Software,
        AiCompanyPersonality.Technology => line is AiResearchLine.Language or AiResearchLine.OperatingSystem,
        AiCompanyPersonality.Platform => line is AiResearchLine.Hardware or AiResearchLine.OperatingSystem,
        _ => false // Price and licensing viability are captured in each business quote's score.
    };

    // lang-os/设计.md §6 and tech-history/数据草案.md: the canonical earliest appearance arrives with the quote.
    // This also guards publication of projects loaded from an older campaign.
    public static bool CanPublishResearch(AiResearchCandidate candidate, int month) =>
        candidate != null && (candidate.HistoricalAppearanceMonth is not int first || month >= first);

    public static IReadOnlyList<AiTacticCandidate> ChooseTactics(AiTacticalContext context, AiThreat threat,
        IEnumerable<AiTacticCandidate> candidates)
    {
        var level = DifficultyFor(context.Level);
        var rules = AiDifficultyRules.For(level);
        if (!rules.CanCounter || !ThreatReady(context, threat)) return Array.Empty<AiTacticCandidate>();
        string eventKey = threat.Id ?? threat.OpponentId;
        var available = candidates.Where(c => c != null && ValidScore(c.Score) &&
                !string.IsNullOrWhiteSpace(c.Id) && (level != GlobalSettings.Difficulty.Hard ||
                    context.ReliableIntelligence || c.SafeWhenUncertain))
            .OrderBy(c => c.Id, StringComparer.Ordinal).ToArray();
        var result = new List<AiTacticCandidate>();
        bool Pick(params AiTacticAction[] actions)
        {
            var ranked = available.Where(c => actions.Contains(c.Action))
                .Where(c => !RequiresAffectedPartners(c.Action) || HasAffectedPartners(context, threat, c))
                .OrderByDescending(c => level == GlobalSettings.Difficulty.Normal && c.PreferredPersonality == context.Personality)
                .ThenByDescending(c => c.Score).ThenBy(c => c.Id, StringComparer.Ordinal).ToArray();
            if (ranked.Length == 0) return false;
            int index = ranked.Length > 1 && Mistake(context, actions[0].ToString(), eventKey) ? 1 : 0;
            result.Add(ranked[index]);
            return true;
        }

        switch (threat.Kind, level)
        {
            case (AiThreatKind.Pressure, GlobalSettings.Difficulty.Relaxed):
                Pick(AiTacticAction.SwitchPlatform);
                break;
            case (AiThreatKind.Pressure, GlobalSettings.Difficulty.Normal):
                Pick(AiTacticAction.SwitchPlatform, AiTacticAction.Negotiate, AiTacticAction.PassCostToCustomers);
                break;
            case (AiThreatKind.Pressure, GlobalSettings.Difficulty.Challenging):
                if (Pick(AiTacticAction.CollectiveSwitch, AiTacticAction.SwitchPlatform)) Pick(AiTacticAction.MoveUsers);
                Pick(AiTacticAction.StartReplacementResearch);
                break;
            case (AiThreatKind.Pressure, GlobalSettings.Difficulty.Hard):
                Pick(AiTacticAction.CollectiveSwitch, AiTacticAction.SwitchPlatform);
                if (!threat.PressureAnnounced || context.Month >= threat.StartMonth)
                {
                    Pick(AiTacticAction.CounterPressure);
                    Pick(AiTacticAction.PublishTerms);
                }
                break;
            case (AiThreatKind.LicenseRefusal, GlobalSettings.Difficulty.Relaxed):
                Pick(AiTacticAction.UseExistingAlternative);
                break;
            case (AiThreatKind.LicenseRefusal, GlobalSettings.Difficulty.Normal):
                Pick(AiTacticAction.SwitchPlatform, AiTacticAction.UseOpenSource);
                break;
            case (AiThreatKind.LicenseRefusal, GlobalSettings.Difficulty.Challenging):
                Pick(AiTacticAction.ShareAlternative, AiTacticAction.SwitchPlatform, AiTacticAction.UseExistingAlternative, AiTacticAction.UseOpenSource);
                Pick(AiTacticAction.EvaluateReplacementResearch);
                break;
            case (AiThreatKind.LicenseRefusal, GlobalSettings.Difficulty.Hard):
                Pick(AiTacticAction.CollectiveSwitch, AiTacticAction.SwitchPlatform, AiTacticAction.UseExistingAlternative, AiTacticAction.UseOpenSource);
                if (Pick(AiTacticAction.JointResearch, AiTacticAction.StartReplacementResearch)) Pick(AiTacticAction.SellReplacement);
                break;
            case (AiThreatKind.ShareDisplacement, GlobalSettings.Difficulty.Relaxed):
                Pick(AiTacticAction.Discount);
                break;
            case (AiThreatKind.ShareDisplacement, GlobalSettings.Difficulty.Normal):
                Pick(AiTacticAction.Discount, AiTacticAction.IncreaseMarketing, AiTacticAction.LaunchNextGeneration);
                break;
            case (AiThreatKind.ShareDisplacement, GlobalSettings.Difficulty.Challenging):
                Pick(AiTacticAction.Discount, AiTacticAction.LaunchNextGeneration);
                Pick(AiTacticAction.Poach);
                break;
            case (AiThreatKind.ShareDisplacement, GlobalSettings.Difficulty.Hard):
                Pick(AiTacticAction.Discount, AiTacticAction.LaunchNextGeneration, AiTacticAction.Poach,
                    AiTacticAction.BuildCompetitorProduct, AiTacticAction.StartReplacementResearch, AiTacticAction.CollectiveSwitch);
                break;
        }
        // Common complaints are proposals only. The regulatory subsystem validates standing, evidence and case status.
        if (level == GlobalSettings.Difficulty.Hard && threat.Kind != AiThreatKind.LicenseRefusal &&
            (!threat.PressureAnnounced || context.Month >= threat.StartMonth)) Pick(AiTacticAction.JointComplaint);
        return result;
    }

    private static bool RequiresAffectedPartners(AiTacticAction action) => action is AiTacticAction.ShareAlternative or
        AiTacticAction.CollectiveSwitch or AiTacticAction.JointResearch or AiTacticAction.JointComplaint;

    private static bool HasAffectedPartners(AiTacticalContext context, AiThreat threat, AiTacticCandidate candidate) =>
        candidate.OtherAffectedAiCompanyIds?.Any(id => !string.IsNullOrWhiteSpace(id) &&
            id != context.CompanyId && id != threat.OpponentId) == true;

    private static bool ThreatReady(AiTacticalContext context, AiThreat threat)
    {
        var level = DifficultyFor(context.Level);
        var rules = AiDifficultyRules.For(level);
        long age = (long)context.Month - threat.StartMonth;
        if (threat.Kind == AiThreatKind.LicenseRefusal)
            return rules.LicenseRefusalSwitchDelayMonths is int refusalDelay && age >= refusalDelay;
        if (threat.Kind == AiThreatKind.Pressure && rules.ReactsToPressureNotice && threat.PressureAnnounced &&
            context.Month >= (threat.PressureNoticeMonth ?? context.Month)) return true;
        if (age < 0 || rules.PressureReactionDelayMonths is not int reactionDelay) return false;
        bool forecast = rules.CanAnticipateShareDrop && context.ReliableIntelligence && threat.ForecastLoss;
        bool crossed = rules.ShareDropThresholdPercentagePoints is int threshold &&
            double.IsFinite(threat.CumShareLossPp) && threat.CumShareLossPp >= threshold &&
            threat.ConsecutiveShareLossMonths >= rules.ConsecutiveShareDropMonths;
        if (level == GlobalSettings.Difficulty.Relaxed)
        {
            // L2's clock starts when the decline actually qualifies. It needs a sales decline too for a price response.
            return crossed && threat.ShareThresholdReachedMonth is int crossedMonth && crossedMonth >= threat.StartMonth &&
                (long)context.Month - crossedMonth >= reactionDelay &&
                (threat.Kind != AiThreatKind.ShareDisplacement || threat.ConsecutiveSalesLossMonths >= rules.ConsecutiveShareDropMonths);
        }
        // Without a notice L5 can still respond to effective pressure; the share-only trigger requires a forecast.
        if (level == GlobalSettings.Difficulty.Hard && threat.Kind == AiThreatKind.Pressure) return true;
        return age >= reactionDelay && (crossed || forecast);
    }

    public static IReadOnlyList<AiAllianceCandidate> ChooseAlliances(AiTacticalContext context,
        bool hasPreviouslyInitiated, IEnumerable<AiAllianceCandidate> candidates)
    {
        var mode = AiDifficultyRules.For(DifficultyFor(context.Level)).Alliance;
        if (mode == AiAllianceMode.None) return Array.Empty<AiAllianceCandidate>();
        var ranked = candidates.Where(c => c != null && ValidScore(c.Score) &&
            !string.IsNullOrWhiteSpace(c.Id) && (mode != AiAllianceMode.AgainstLeader || context.ReliableIntelligence || c.SafeWhenUncertain))
            .Where(c => c.Action switch
            {
                AiAllianceAction.Accept => true,
                AiAllianceAction.Propose => mode == AiAllianceMode.CoordinateMultiple || mode == AiAllianceMode.InitiateOnce && !hasPreviouslyInitiated,
                AiAllianceAction.Coordinate => mode == AiAllianceMode.CoordinateMultiple,
                AiAllianceAction.OrganizeAgainstLeader => mode == AiAllianceMode.AgainstLeader && c.IsRelatedMarketLeader,
                AiAllianceAction.Disband => mode == AiAllianceMode.AgainstLeader && c.ObjectiveAchieved,
                _ => false
            }).OrderByDescending(c => c.Score).ThenBy(c => c.Id, StringComparer.Ordinal).ToArray();
        if (mode == AiAllianceMode.CoordinateMultiple || mode == AiAllianceMode.AgainstLeader) return ranked;
        return ranked.Skip(ranked.Length > 1 && Mistake(context, "alliance", "") ? 1 : 0).Take(1).ToArray();
    }

    public static IReadOnlyList<AiAntitrustCandidate> ChooseAntitrust(AiTacticalContext context,
        IEnumerable<AiAntitrustCandidate> candidates)
    {
        var mode = AiDifficultyRules.For(DifficultyFor(context.Level)).Antitrust;
        if (mode == AiAntitrustMode.None) return Array.Empty<AiAntitrustCandidate>();
        var choices = candidates.Where(c => c != null && ValidScore(c.Score) && !string.IsNullOrWhiteSpace(c.Id) &&
                (mode != AiAntitrustMode.JointReport || context.ReliableIntelligence || c.SafeWhenUncertain))
            .Where(c => c.Action switch
            {
                AiAntitrustAction.AcceptRemedy => c.OwnInvestigation,
                AiAntitrustAction.SubmitEvidence => mode != AiAntitrustMode.AcceptRemedy && c.ExcessivePressureAgainstUs,
                AiAntitrustAction.GatherEvidence => mode is AiAntitrustMode.Report or AiAntitrustMode.JointReport,
                AiAntitrustAction.Report => (mode is AiAntitrustMode.Report or AiAntitrustMode.JointReport) && c.OpponentOverThreshold,
                AiAntitrustAction.CompeteForCustomers => (mode is AiAntitrustMode.Report or AiAntitrustMode.JointReport) && c.OpponentInRemedyPeriod,
                AiAntitrustAction.PrepareEvidenceAsAffectedParty => mode == AiAntitrustMode.JointReport,
                AiAntitrustAction.JointReport => mode == AiAntitrustMode.JointReport && c.OpponentOverThreshold && c.HasAffectedAiPartners,
                AiAntitrustAction.AvoidCrossingThreshold => mode == AiAntitrustMode.JointReport && c.OwnMarketAtRisk,
                _ => false
            }).OrderByDescending(c => c.Action == AiAntitrustAction.JointReport)
            .ThenByDescending(c => c.Score).ThenBy(c => c.Id, StringComparer.Ordinal);
        return choices.ToArray();
    }

    public static AiPressureCandidate ChoosePressure(AiTacticalContext context, IEnumerable<AiPressureCandidate> candidates)
    {
        var level = DifficultyFor(context.Level);
        var rules = AiDifficultyRules.For(level);
        int points = (int)Math.Floor(rules.PressurePointCap * rules.PressureUseFraction);
        if (points == 0) return null;
        var choices = candidates.Where(c => c != null && c.CanApplyUnderSharedRules && ValidScore(c.Score) &&
                !string.IsNullOrWhiteSpace(c.Id) && c.UsedTargetPoints >= 0 && c.Points > 0 && c.Points <= points - c.UsedTargetPoints)
            .Where(c => level != GlobalSettings.Difficulty.Relaxed || c.ShareDisplacementSignificant)
            .Where(c => level != GlobalSettings.Difficulty.Normal || c.MatchesPersonality)
            .Where(c => level != GlobalSettings.Difficulty.Hard || c.StaysBelowAntitrustThreshold &&
                (context.ReliableIntelligence || c.SafeWhenUncertain))
            .OrderByDescending(c => level == GlobalSettings.Difficulty.Challenging && double.IsFinite(c.OpponentDependence)
                ? c.OpponentDependence : 0)
            .ThenByDescending(c => c.Points).ThenByDescending(c => c.Score).ThenBy(c => c.Id, StringComparer.Ordinal)
            .Take(2).ToArray();
        return choices.Skip(choices.Length > 1 && Mistake(context, "outgoing-pressure", "") ? 1 : 0).FirstOrDefault();
    }

    private static bool ValidScore(double score) => double.IsFinite(score);

    private static bool Mistake(AiTacticalContext context, string decision, string subject)
    {
        var level = DifficultyFor(context.Level);
        double rate = AiDifficultyRules.For(level).DecisionMistakeRate;
        if (rate <= 0 || level == GlobalSettings.Difficulty.Challenging && context.ReliableIntelligence) return false;
        // Stable across processes, enumeration order and replay after an interrupted month (difficulty §8.3).
        unchecked
        {
            uint hash = 2166136261u;
            void Add(string value)
            {
                string text = value ?? "";
                hash = (hash ^ (uint)text.Length) * 16777619u;
                foreach (char c in text) hash = (hash ^ c) * 16777619u;
            }
            Add(context.Seed.ToString(CultureInfo.InvariantCulture));
            Add(context.Month.ToString(CultureInfo.InvariantCulture));
            Add(context.CompanyId);
            Add(decision);
            Add(subject);
            hash ^= hash >> 16;
            hash *= 0x85ebca6bu;
            hash ^= hash >> 13;
            hash *= 0xc2b2ae35u;
            hash ^= hash >> 16;
            return hash / 4294967296.0 < rate;
        }
    }
}
