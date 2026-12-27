using System;
using System.Collections.Generic;

public partial class IndustryCampaignData
{
    public PressureState Pressure { get; set; } = new();
    public bool UnifiedPressureAntitrust { get; set; }
}

public partial class GameManager
{
    internal bool UsesUnifiedPressureAntitrust => HasIndustryCampaign && Industry.UnifiedPressureAntitrust;

    // The host enables this before the other monthly industry phases once all market feeds are wired.
    public void EnableUnifiedPressureAntitrust() { if (HasIndustryCampaign) Industry.UnifiedPressureAntitrust = true; }

    private PressureState _pressureWithNoticeHandler;
    public PressureState Pressure
    {
        get
        {
            var state = Industry.Pressure;
            if (_pressureWithNoticeHandler != state) {
                if (_pressureWithNoticeHandler != null) _pressureWithNoticeHandler.Notice -= RecordPlatformPressureNotice;
                state.Notice += RecordPlatformPressureNotice;
                _pressureWithNoticeHandler = state;
            }
            return state;
        }
    }

    private void RecordPlatformPressureNotice(PressureNotice notice)
    {
        var market = notice.Market;
        string id = $"pressure/{notice.Month}/{notice.Kind}/{notice.OwnerId}/{notice.TargetId}/{notice.ProductId}/" +
            $"{market?.RegionId}/{market?.DeviceForm}/{market?.ProductClass}/{Industry.Pressure.NextNoticeId++}";
        RecordIndustryMilestone(id, "world_economy.pressure." + notice.Kind,
            notice.OwnerId, notice.TargetId ?? "", notice.ProductId ?? "",
            notice.Points.ToString(System.Globalization.CultureInfo.InvariantCulture),
            notice.Fine.ToString("N0", System.Globalization.CultureInfo.InvariantCulture));
        RecordPressureInbox(notice);
    }

    private void RecordPressureInbox(PressureNotice notice)
    {
        static bool IsPlayer(string companyId) => PlayerPressureId(companyId);
        static string Part(string id) => Uri.EscapeDataString(id ?? "");
        static string CompanyPart(string id) => Part(IsPlayer(id) ? "0" : id);
        if (notice.Kind is PressureNoticeKind.AntitrustOpened or PressureNoticeKind.AntitrustClosed or PressureNoticeKind.AntitrustEnforced) {
            var market = notice.Market;
            string subject = $"pressure:regulation/{CompanyPart(notice.OwnerId)}/{Part(market.RegionId)}/{Part(market.DeviceForm)}/{Part(market.ProductClass)}";
            string detail = $"{market.RegionId} / {market.DeviceForm} / {market.ProductClass}";
            var kind = notice.Kind switch {
                PressureNoticeKind.AntitrustOpened => InboxEventKind.AntitrustOpened,
                PressureNoticeKind.AntitrustEnforced => InboxEventKind.AntitrustEnforced,
                _ => InboxEventKind.AntitrustClosed
            };
            if (kind != InboxEventKind.AntitrustOpened) ResolveInboxItem(InboxEventKind.AntitrustOpened, subject);
            RecordInboxItem(kind, subject, PressureCompanyName(notice.OwnerId),
                requiresDecision: kind == InboxEventKind.AntitrustOpened && IsPlayer(notice.OwnerId), detail: detail);
            return;
        }

        if (!IsPlayer(notice.TargetId)) return;
        string pressureSubject = $"pressure:licensing/{CompanyPart(notice.OwnerId)}/{Part(notice.ProductId)}/{CompanyPart(notice.TargetId)}";
        var company = PressureCompanyName(notice.OwnerId);
        if (notice.Kind is PressureNoticeKind.Applied or PressureNoticeKind.Refused) {
            RecordInboxItem(InboxEventKind.MarketPressure, pressureSubject, company, detail: notice.ProductId);
        } else if (notice.Kind is PressureNoticeKind.Restored or PressureNoticeKind.Countered) {
            ResolveInboxItem(InboxEventKind.MarketPressure, pressureSubject);
            RecordInboxItem(InboxEventKind.MarketPressureUpdate, pressureSubject, company, detail: notice.ProductId);
        }
    }

    private string PressureCompanyName(string companyId)
    {
        if (PlayerPressureId(companyId)) return Founder.CompanyName;
        if (PressureStudio(companyId) is { } studio) return studio.Name;
        return int.TryParse(companyId, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int id)
            ? PopulationById(id)?.Name ?? companyId : companyId;
    }

    public IReadOnlyList<PressureMeasure> AvailablePlatformPressure(PressureProduct product, PressureTarget target,
        PressureMarketKey market, string approvalId = null) =>
        Pressure.AvailableMeasures(product, target, GameMonth, (int)GlobalSettings.GameDifficulty, market, approvalId);

    public PressureBlock ApplyPlatformPressure(PressureProduct product, PressureTarget target, PressureMeasure measure,
        PressureMarketKey market, IEnumerable<string> affiliates = null) =>
        ModDecisionReadOnly ? PressureBlock.Invalid :
        Pressure.Apply(product, target, measure, GameMonth, IndustryYear, (int)GlobalSettings.GameDifficulty, market, affiliates);

    public bool FilePlatformPressureComplaint(string holder, PressureMarketKey market, IReadOnlyCollection<PressureCompany> filers) =>
        !ModDecisionReadOnly && UsesUnifiedPressureAntitrust && IndustryEndlessRuleEnabled("antitrust") &&
        Pressure.FileComplaint(GameMonth, IndustryYear, (int)GlobalSettings.GameDifficulty, holder, market, filers, F24ObservedMarketMonth);

    public bool AdoptPlatformPressureRemedy(string holder, PressureMarketKey market, Func<PressureOrder, bool> syncLicenses = null) =>
        !ModDecisionReadOnly && UsesUnifiedPressureAntitrust && Pressure.AdoptRemedy(holder, market, GameMonth, syncLicenses);

    public int RunPressureResponses(int seed, IEnumerable<PressureObservation> observations,
        Func<PressureEntry, IReadOnlyList<string>, IEnumerable<AiTacticCandidate>> quote,
        Func<PressureResponse, bool> execute)
    {
        int completed = 0;
        foreach (var response in Pressure.GetAiResponses(GameMonth, (int)GlobalSettings.AiDecisionDifficulty, seed, observations, quote)) {
            if (!execute(response)) continue;
            Pressure.RecordResponse(response, GameMonth);
            completed++;
        }
        return completed;
    }

    public void ReviewPlatformPressure(IEnumerable<PressureMarketSnapshot> markets, IReadOnlyCollection<PressureCompany> companies,
        Func<PressureOrder, bool> syncLicenses = null, Func<PressureFine, decimal> payFine = null)
    {
        if (!HasIndustryCampaign || !IndustryEndlessRuleEnabled("antitrust")) return;
        Pressure.RecordMarkets(GameMonth, markets);
        EnableUnifiedPressureAntitrust();
        Pressure.ResolveDueCases(GameMonth, syncLicenses);
        Pressure.CollectFines(GameMonth, payFine ?? PayPlatformPressureFine);
        Pressure.FileAiComplaints(GameMonth, IndustryYear, (int)GlobalSettings.AiDecisionDifficulty, companies, Industry.F24JoinAiComplaints);
    }

    // New company registries can supply their own ID adapter via payFine.
    private decimal PayPlatformPressureFine(PressureFine fine)
    {
        const string key = "world_economy.pressure.Fine";
        if (PlayerPressureId(fine.OwnerId)) {
            decimal payment = _res.AvailableForBank(fine.Outstanding);
            return _res.PostExactCorporateCash(-payment, "antitrust_fine", key) ? payment : 0;
        }
        string studioName = int.TryParse(fine.OwnerId, System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out int id) ? PopulationById(id)?.Name : fine.OwnerId;
        var studio = PressureStudio(fine.OwnerId) ?? (studioName == null ? null : RivalStudio(studioName));
        if (studio == null) return 0;
        decimal available = Math.Max(0, (decimal)studio.Money + studio.CashRemainder);
        decimal amount = Math.Min(fine.Outstanding, available);
        studio.PostCash(-(double)amount, StudioCashKind.Expense, key, exact: -amount);
        return amount;
    }
}
