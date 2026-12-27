using System;
using System.Collections.Generic;
using System.Linq;

public enum PressureProductKind { System, Engine, Language, Hardware, InstructionSet, CpuCore }
public enum PressureAction { Royalty, Approval, Interface, Terms, Refuse }
[Flags]
public enum PressureLicenseTerms { None = 0, Upfront = 1, MinimumGuarantee = 2, LimitedTerm = 4, Exclusive = 8 }
public enum PressureBlock { None, Invalid, OpenSource, PublicInstructionSet, Unrelated, Affiliates, Remedy, Limit }
public enum PressureNoticeKind { Applied, Refused, Restored, Countered, AntitrustOpened, AntitrustClosed, AntitrustEnforced }
public sealed record PressureProduct(string OwnerId, PressureProductKind Kind, string ProductId,
    bool OpenSource = false, bool PublicInstructionSet = false);
public sealed record PressureTarget(string CompanyId, bool UsesProduct, bool LostShareToProduct);
public sealed record PressureMeasure(PressureAction Action, int Amount = 0, string ApprovalId = null,
    PressureLicenseTerms Terms = PressureLicenseTerms.None, int UpfrontRevenuePercent = 0,
    int GuaranteeRevenuePercent = 0, int TermMonths = 0, int ExclusiveCoveragePercent = 0, int ExclusiveMonths = 0);
public sealed record PressureNotice(PressureNoticeKind Kind, int Month, string OwnerId,
    string TargetId, string ProductId, int Points = 0, PressureMarketKey Market = null, decimal Fine = 0);
public sealed record PressureEntry(int Id, int Month, int Year, PressureProduct Product, string TargetId,
    int Points, bool Refusal, PressureMarketKey Market = null, int Difficulty = 3, bool IndependentRefusal = false, PressureAction? Action = null, string ApprovalId = null)
{
    public int? B09EpisodeId { get; init; }
}
public sealed record PressureRestriction(PressureProduct Product, string TargetId, PressureMeasure Measure,
    int EffectiveMonth, PressureMarketKey Market, int? EndMonth = null, int EntryId = 0)
{
    public int? B09EpisodeId { get; init; }
}
public sealed record PressureEffects(bool CanLicense, int ExtraRoyaltyPoints, int? CommissionCapPercent,
    int? ApprovalMonth, double InterfaceMultiplier, PressureLicenseTerms Terms, PressureMeasure Contract = null,
    bool MandatoryAccess = false, PressureRestriction ContractRule = null)
{
    public double RoyaltyPercent(double publicRate) => Math.Clamp(publicRate + ExtraRoyaltyPoints, 0, CommissionCapPercent ?? 100);
}

public sealed partial class PressureState
{
    // 数值稿 2.1。顺序为 L1 至 L5，含拒绝授权 20 点。
    private const int Window = 12;
    private static readonly int[] Caps = { 10, 25, 50, 75, 100 };
    private static readonly int[][] Maxima = {
        new[] { 3, 8, 15, 22, 30 }, new[] { 1, 2, 3, 4, 6 },
        new[] { 2, 4, 8, 12, 15 }, new[] { 1, 1, 2, 3, 3 }, new[] { 1, 1, 1, 1, 1 }
    };
    private static readonly int[] Costs = { 2, 5, 4, 10, 20 };
    public List<PressureEntry> Entries { get; set; } = new();
    public List<PressureRestriction> Restrictions { get; set; } = new();
    public int NextEntryId { get; set; } = 1;
    public int NextNoticeId { get; set; } = 1;
    public event Action<PressureNotice> Notice;

    private static int LevelIndex(int level) => Math.Clamp(level, 1, 5) - 1;
    private static bool InWindow(int entryMonth, int month) => entryMonth <= month && month - entryMonth < Window;
    private static bool SameProduct(PressureProduct a, PressureProduct b) =>
        a.OwnerId == b.OwnerId && a.Kind == b.Kind && a.ProductId == b.ProductId;
    private bool Chargeable(PressureEntry entry, int month) => InWindow(entry.Month, month) ||
        Restrictions.Any(r => B09CurrentMeasure(r, month) && B09SameEpisode(r, entry));

    public int UsedPoints(string ownerId, string targetId, int month) => Entries
        .Where(e => e.Product.OwnerId == ownerId && e.TargetId == targetId && Chargeable(e, month)).Sum(e => e.Points);
    public int RemainingPoints(string ownerId, string targetId, int month, int level) =>
        Math.Max(0, Caps[LevelIndex(level)] - Entries.Where(e => e.Product.OwnerId == ownerId && e.TargetId == targetId &&
            !e.IndependentRefusal && Chargeable(e, month)).Sum(e => e.Points));

    private static int Amount(PressureMeasure measure) => measure.Action switch {
        PressureAction.Terms => System.Numerics.BitOperations.PopCount((uint)measure.Terms),
        PressureAction.Refuse => 1,
        _ => measure.Amount
    };
    private static bool SameMeasure(PressureRestriction rule, PressureProduct product, string targetId, PressureMeasure measure,
        PressureMarketKey market) =>
        SameProduct(rule.Product, product) && rule.TargetId == targetId && rule.Measure.Action == measure.Action &&
        rule.Measure.ApprovalId == measure.ApprovalId && (market == null || rule.Market == market);
    private static bool Active(PressureRestriction rule, int month) => rule.EffectiveMonth <= month &&
        (rule.EndMonth == null || month < rule.EndMonth || B09TermMonths(rule.Measure) > 0) &&
        (rule.Measure.Action != PressureAction.Approval || month < rule.EffectiveMonth + rule.Measure.Amount);

    private static int MeasureCost(PressureMeasure measure) => measure.Action != PressureAction.Terms
        ? Amount(measure) * Costs[(int)measure.Action]
        : TermsCost(measure);

    private static int TermsCost(PressureMeasure m)
    {
        int Cost(PressureLicenseTerms flag, double impact) => m.Terms.HasFlag(flag)
            ? Math.Max(1, (int)Math.Ceiling(impact)) : 0;
        return Cost(PressureLicenseTerms.Upfront, m.UpfrontRevenuePercent == 0 ? 10 : m.UpfrontRevenuePercent / 2d) +
            Cost(PressureLicenseTerms.MinimumGuarantee, m.GuaranteeRevenuePercent == 0 ? 10 : m.GuaranteeRevenuePercent / 2d) +
            Cost(PressureLicenseTerms.LimitedTerm, m.TermMonths == 0 ? 10 : 120d / m.TermMonths) +
            Cost(PressureLicenseTerms.Exclusive, m.ExclusiveMonths == 0 ? 10 : m.ExclusiveMonths * (double)m.ExclusiveCoveragePercent / 120d);
    }

    private static bool ValidTerms(PressureMeasure m) =>
        ValidParameter(m.Terms, PressureLicenseTerms.Upfront, m.UpfrontRevenuePercent, 100) &&
        ValidParameter(m.Terms, PressureLicenseTerms.MinimumGuarantee, m.GuaranteeRevenuePercent, 100) &&
        ValidParameter(m.Terms, PressureLicenseTerms.LimitedTerm, m.TermMonths, 120) &&
        ValidParameter(m.Terms, PressureLicenseTerms.Exclusive, m.ExclusiveMonths, 120) &&
        ValidParameter(m.Terms, PressureLicenseTerms.Exclusive, m.ExclusiveCoveragePercent, 100) &&
        (m.ExclusiveMonths == 0) == (m.ExclusiveCoveragePercent == 0);

    private static bool ValidParameter(PressureLicenseTerms terms, PressureLicenseTerms flag, int value, int maximum) =>
        value == 0 || terms.HasFlag(flag) && value > 0 && value <= maximum;

    private static int Additional(PressureMeasure current, PressureMeasure previous) =>
        Math.Max(0, MeasureCost(current) - (previous == null ? 0 : MeasureCost(previous)));

    // The catalogue supplies ownership/open-source facts and the market supplies displacement facts.
    public PressureBlock Check(PressureProduct product, PressureTarget target, PressureMeasure measure,
        int month, int level, PressureMarketKey market)
    {
        if (product == null || target == null || measure == null || !Enum.IsDefined(typeof(PressureAction), measure.Action) ||
            !Enum.IsDefined(typeof(PressureProductKind), product.Kind) || month < 0 ||
            string.IsNullOrWhiteSpace(product.OwnerId) || string.IsNullOrWhiteSpace(product.ProductId) ||
            string.IsNullOrWhiteSpace(target.CompanyId) || target.CompanyId == product.OwnerId ||
            (measure.Action == PressureAction.Approval ? string.IsNullOrWhiteSpace(measure.ApprovalId) : measure.ApprovalId != null) ||
            (measure.Action == PressureAction.Terms ? (uint)measure.Terms > 15 : measure.Terms != PressureLicenseTerms.None) ||
            !ValidTerms(measure) || !MarketMatches(product, market) ||
            (measure.Action is PressureAction.Refuse or PressureAction.Terms && measure.Amount != 0) || Amount(measure) < 1)
            return PressureBlock.Invalid;
        if (product.OpenSource) return PressureBlock.OpenSource;
        if (measure.Action == PressureAction.Refuse && product.PublicInstructionSet) return PressureBlock.PublicInstructionSet;
        if (!target.UsesProduct && !target.LostShareToProduct) return PressureBlock.Unrelated;
        if (HasRemedy(product, target.CompanyId, market, month) &&
            measure.Action is PressureAction.Refuse or PressureAction.Terms)
            return PressureBlock.Remedy;
        int index = LevelIndex(level);
        var existing = Restrictions.Find(r => SameMeasure(r, product, target.CompanyId, measure, market) && B09CurrentMeasure(r, month));
        if (measure.Action == PressureAction.Terms && index < 3 && measure.Terms.HasFlag(PressureLicenseTerms.Exclusive))
            return PressureBlock.Limit;
        if (Amount(measure) > Maxima[(int)measure.Action][index]) return PressureBlock.Limit;
        int cost = Additional(measure, existing?.Measure);
        if (index == 0 && measure.Action == PressureAction.Refuse)
            return cost == 0 || !Entries.Any(e => e.Product.OwnerId == product.OwnerId && e.TargetId == target.CompanyId &&
                e.Refusal && Chargeable(e, month)) ? PressureBlock.None : PressureBlock.Limit;
        return cost <= RemainingPoints(product.OwnerId, target.CompanyId, month, level) ? PressureBlock.None : PressureBlock.Limit;
    }

    public int QuotePoints(PressureProduct product, string targetId, PressureMeasure measure, int month, PressureMarketKey market = null) =>
        Additional(measure, Restrictions.Find(r => SameMeasure(r, product, targetId, measure, market) && B09CurrentMeasure(r, month))?.Measure);

    public IReadOnlyList<PressureMeasure> AvailableMeasures(PressureProduct product, PressureTarget target,
        int month, int level, PressureMarketKey market, string approvalId = null)
    {
        var candidates = new List<PressureMeasure> { new(PressureAction.Refuse) };
        foreach (var action in new[] { PressureAction.Royalty, PressureAction.Approval, PressureAction.Interface })
            for (int amount = 1; amount <= Maxima[(int)action][LevelIndex(level)]; amount++)
                candidates.Add(new(action, amount, action == PressureAction.Approval ? approvalId : null));
        for (int terms = 1; terms <= 15; terms++) candidates.Add(new(PressureAction.Terms, Terms: (PressureLicenseTerms)terms));
        return candidates.Where(m => Check(product, target, m, month, level, market) == PressureBlock.None &&
            !Restrictions.Exists(r => SameMeasure(r, product, target.CompanyId, m, market) && B09CurrentMeasure(r, month) && r.Measure == m)).ToArray();
    }

    public PressureBlock Apply(PressureProduct product, PressureTarget target, PressureMeasure measure,
        int month, int year, int level, PressureMarketKey market, IEnumerable<string> affiliates = null)
    {
        var block = Check(product, target, measure, month, level, market);
        if (block != PressureBlock.None) return block;
        // The caller resolves affiliate IDs from current company control relationships.
        var connected = (affiliates ?? Array.Empty<string>()).Where(id => id != target.CompanyId).Distinct(StringComparer.Ordinal).ToArray();
        if (connected.Length > 0 && (level < 4 || measure.Action != PressureAction.Refuse ||
            connected.Any(id => Check(product, new(id, target.UsesProduct, target.LostShareToProduct), measure,
                month, level, market) != PressureBlock.None))) return PressureBlock.Affiliates;
        var notices = new List<PressureNotice>();
        foreach (string id in connected.Prepend(target.CompanyId)) {
            var existing = Restrictions.Find(r => SameMeasure(r, product, id, measure, market) && B09CurrentMeasure(r, month));
            if (existing?.Measure == measure) continue;
            int points = Additional(measure, existing?.Measure);
            bool refusal = measure.Action == PressureAction.Refuse;
            int effectiveMonth = existing?.EffectiveMonth ?? month;
            Restrictions.RemoveAll(r => SameMeasure(r, product, id, measure, market));
            int duration = measure.Action == PressureAction.Terms
                ? Math.Max(Window, measure.Terms.HasFlag(PressureLicenseTerms.Exclusive) ? measure.ExclusiveMonths : 0) : Window;
            int? end = refusal || B09TermMonths(measure) > 0 ? null : Math.Max(existing?.EndMonth ?? 0, effectiveMonth + duration);
            PressureMarketKey scope = existing?.Market ?? market;
            int entryId = points > 0 ? NextEntryId++ : existing?.EntryId ?? 0;
            int? episode = existing == null ? entryId : existing.B09EpisodeId;
            Restrictions.Add(new(product, id, measure, effectiveMonth, scope, end, entryId) { B09EpisodeId = episode });
            if (points > 0) Entries.Add(new(entryId, month, year, product, id, points, refusal, scope, level,
                refusal && LevelIndex(level) == 0, measure.Action, measure.ApprovalId) { B09EpisodeId = episode });
            notices.Add(new(refusal ? PressureNoticeKind.Refused : PressureNoticeKind.Applied,
                month, product.OwnerId, id, product.ProductId, points, market));
        }
        foreach (var notice in notices) Notice?.Invoke(notice);
        return PressureBlock.None;
    }

    public bool Lift(PressureProduct product, string targetId, PressureMeasure measure, int month, PressureMarketKey market = null)
    {
        if (Restrictions.RemoveAll(r => SameMeasure(r, product, targetId, measure, market)) == 0) return false;
        if (measure.Action == PressureAction.Refuse)
            Notice?.Invoke(new(PressureNoticeKind.Restored, month, product.OwnerId, targetId, product.ProductId));
        return true;
    }

    public PressureEffects GetEffects(PressureProduct product, string targetId, int month, PressureMarketKey market,
        string approvalId = null) => B09GetEffects(product, targetId, month, market, approvalId);

    internal PressureEffects B09GetEffects(PressureProduct product, string targetId, int month, PressureMarketKey market,
        string approvalId, PressureRestriction signedRule = null, IEnumerable<PressureRestriction> orderedRules = null)
    {
        bool remedy = HasRemedy(product, targetId, market, month);
        int? royalty = null, reduction = null;
        bool refused = false;
        PressureRestriction approval = null, terms = signedRule;
        foreach (var rule in orderedRules ?? Restrictions)
        {
            if (!SameProduct(rule.Product, product) || rule.TargetId != targetId || !Active(rule, month) ||
                (rule.Market != null && market != null && rule.Market != market)) continue;
            switch (rule.Measure.Action)
            {
                case PressureAction.Royalty: royalty ??= rule.Measure.Amount; break;
                case PressureAction.Interface: reduction ??= rule.Measure.Amount; break;
                case PressureAction.Approval when rule.Measure.ApprovalId == approvalId: approval ??= rule; break;
                case PressureAction.Terms: terms ??= rule; break;
                case PressureAction.Refuse: refused = true; break;
            }
        }
        var contractRule = product.OpenSource || remedy ? null : terms;
        var contract = contractRule?.Measure;
        bool termEnded = contractRule != null && B09TermExpired(contractRule, month);
        return new(product.OpenSource || product.PublicInstructionSet || remedy || !termEnded && !refused,
            product.OpenSource || remedy ? 0 : (royalty ?? 0), remedy ? CommissionCap : null,
            product.OpenSource || remedy || approval == null ? null : approval.EffectiveMonth + approval.Measure.Amount,
            product.OpenSource || remedy ? 1 : 1 - (reduction ?? 0) / 100d,
            contract?.Terms ?? PressureLicenseTerms.None, contract, remedy, contractRule);
    }
}
