using System;
using System.Linq;
using System.Text.Json;

internal sealed record GamePreorderCampaign(int OpenMonth, int LastMonth, int Orders, double Audience,
    float OpeningTrust, float LowestTrust, bool TrustCollapse, int? PromisedMonth = null)
{
    internal double CancellationRate => Preorders.CancellationRate(OpeningTrust, LowestTrust, TrustCollapse);
    internal int Cancelled => (int)Math.Round(Orders * CancellationRate);
    internal int Outstanding => Orders - Cancelled;
}

public partial class GameProject
{
    internal GamePreorderCampaign Preorder { get; set; }
}

public partial class StoryEvents
{
    internal bool PreorderTrustCollapsePending => HasCampaignEvent(TrustCollapsePending);
}

public partial class GameDevManager
{
    private sealed record PreorderSaveRow(string ProjectId, GamePreorderCampaign Campaign);

    private static void RegisterPreorderSave() => ModAPI.RegisterSaveHandler("core.preorders.v1",
        () => Services.GameDevManager.SavePreorders(), json => Services.GameDevManager.RestorePreorders(json));

    private string SavePreorders() => JsonSerializer.Serialize(Projects.Where(p => p.Preorder != null)
        .Select(p => new PreorderSaveRow(p.DesktopId, p.Preorder)));

    private void RestorePreorders(string json)
    {
        foreach (var row in JsonSerializer.Deserialize<PreorderSaveRow[]>(json) ?? Array.Empty<PreorderSaveRow>())
        {
            if (row?.Campaign is not { Orders: >= 0, Audience: >= 0, OpeningTrust: >= 0 and <= 100,
                LowestTrust: >= 0 and <= 100 } campaign || !double.IsFinite(campaign.Audience)) continue;
            var project = Projects.FirstOrDefault(p => p.DesktopId == row.ProjectId);
            if (project != null) project.Preorder = campaign;
        }
    }

    internal bool CanOpenPreorders(GameProject project) => IsReleaseCandidate(project) && Projects.Contains(project) &&
        IsMarketEdition(project) && project.PriceModel == PriceModel.BuyToPlay && project.OriginalListPrice > 0 &&
        project.Blueprint?.Prototype is not { Phase: not PrototypePhase.Production } && project.Preorder == null &&
        !GameManager.F05NeedsCertification(project.PlatformTarget, GameManager.PlayerTechCompany) && _gm.B07PreviewGameEngineRenewal(project).Allowed;

    private bool PreorderTrustCollapsePending => _gm.GetNodeOrNull<StoryEvents>("StoryEvents")?.PreorderTrustCollapsePending == true;

    internal bool TryOpenPreorders(GameProject project)
    {
        if (!CanOpenPreorders(project) || !_gm.B07EnsureGameEngine(project)) return false;
        var rules = Preorders.Settings;
        int fans = _gm.GetNodeOrNull<FanManager>("FanManager")?.TotalFans ?? 0;
        double funded = (project.TrackedMarketingSpend ?? 0) + project.GaragePublisherPromotion;
        double audience = Math.Max(0, fans) + rules.LaunchDiscoveryAudience + rules.ScaleDiscoveryAudience * Math.Clamp(project.Scale, 0, 1) +
            Math.Clamp(funded * rules.AudiencePerMarketingBudget, 0, rules.MaxMarketingAudience);
        float trust = Preorders.TrustLevel(PlayerTrust);
        int month = _gm.GameMonth;
        project.Preorder = new(month, month, Preorders.NewOrders(audience, rules.InitialOrderRate, trust), audience,
            trust, trust, PreorderTrustCollapsePending, _gm.ReadGameDispatchPlan(project).TargetMonth ??
                ForecastCompletionMonth(project));
        return true;
    }

    internal void RefreshContractTrust() => ObservePreorderTrust();

    private void ObservePreorderTrust()
    {
        bool collapse = PreorderTrustCollapsePending;
        float trust = Preorders.TrustLevel(PlayerTrust);
        foreach (var project in Projects)
            if (!project.IsReleased && project.Preorder is { } campaign)
                project.Preorder = campaign with { LowestTrust = Math.Min(campaign.LowestTrust, trust),
                    TrustCollapse = campaign.TrustCollapse || collapse };
    }

    private void AdvancePreorderMonth(GameProject project)
    {
        if (project.Preorder is not { } campaign) return;
        int month = _gm.GameMonth;
        int lastGrowthMonth = (int)Math.Min(month, (long)campaign.OpenMonth + Preorders.Settings.GrowthMonths);
        if (lastGrowthMonth <= campaign.LastMonth) return;
        if (!_gm.B07EnsureGameEngine(project))
        {
            project.Preorder = campaign with { LastMonth = lastGrowthMonth };
            return;
        }
        long newOrders = (long)Preorders.NewOrders(campaign.Audience, Preorders.Settings.MonthlyOrderRate, PlayerTrust) *
            (lastGrowthMonth - campaign.LastMonth);
        project.Preorder = campaign with { LastMonth = lastGrowthMonth, Orders = (int)Math.Min(int.MaxValue, campaign.Orders + newOrders) };
    }
}
