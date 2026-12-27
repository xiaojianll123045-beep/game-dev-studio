using Godot;
using System.Linq;
using System.Text.Json;

public partial class IndustryCampaignData
{
    public GarageContractProgress GarageContracts { get; set; } = new();
}

public sealed class GarageContractProgress
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ScrollingUnlocked { get; set; }
    public int PublisherTrust { get; set; }
}

public partial class GameProject
{
    public int GaragePublisherSharePercent { get; set; }
    internal int GaragePublisherPromotion => GaragePublisherSharePercent == 0 ? 0 : GameManager.GaragePromotionBudget;
    internal double GarageStudioRevenueShare => (100 - GaragePublisherSharePercent) / 100d;
}

public partial class GameManager
{
    internal const int GaragePromotionBudget = 25_000;
    private const int ScrollingOfferMonth = 3, GarageEndMonth = 96, MaxGaragePublisherTrust = 4;
    internal const int ScrollingContractCash = 60_000;
    private const string GarageScrollingTech = "rendering.layered_scrolling";

    internal bool GarageScrollingUnlocked => HasIndustryCampaign && WorldTechnology.IsAvailable(GarageScrollingTech);
    internal int GaragePublisherTrust => HasIndustryCampaign ? Industry.GarageContracts.PublisherTrust : 0;
    internal int GaragePublisherQuote => GaragePublisherTrust > 0 ? 18 - 3 * GaragePublisherTrust : 0;

    internal static void ValidateGarageContracts(GarageContractProgress progress, int month)
    {
        if (progress == null || progress.PublisherTrust is < 0 or > MaxGaragePublisherTrust ||
            progress.ScrollingUnlocked && month <= ScrollingOfferMonth)
            throw new JsonException("Invalid garage contract progress");
    }

    internal static bool ValidGaragePublisherShare(int percent) => percent is 0 or 6 or 9 or 12 or 15;

    internal void ProbeGarageDateMemory(GameProject p)
    {
        if (!EarlyDateEngineering || Crisis.DateDigits != 0 || p.Scale < .5f || p.PerformanceSpec is not { } machine ||
            machine.UsableMemoryKB > DesignBlueprint.Rules.BaseRamLimitKB || p.Blueprint?.Prototype is not { } state) return;
        // Test the fully populated save/calendar working set during prototype validation.
        state.DateProbeKB = DesignBlueprint.Rules.DateTestKB;
        RegisterIndustryCrisisProject(p);
        if (!ExceedsEarlyRam(p, out _, out _)) state.DateProbeKB = 0;
    }

    internal bool PendingGarageDate(GameProject p) => p?.Blueprint?.Prototype is { DateProbeKB: > 0 } && EarlyDateEngineering &&
        Crisis.DateDigits == 0 && ExceedsEarlyRam(p, out _, out _);

    internal void EnsureGarageScrollingOffer()
    {
        if (OpeningSnapshot?.ServicesOnly == true && !WorldTechnology.IsAvailable("device.Desktop")) return;
        if (!HasIndustryCampaign || GameMonth < ScrollingOfferMonth || GarageScrollingUnlocked ||
            !ModAPI.IsFeatureEnabled(ModAPI.Features.OutsourceSystem) || OutsourceTaskPool.Any(t => t.GarageScrolling)) return;

        OutsourceTaskPool.Add(new OutsourceTask
        {
            GarageScrolling = true,
            Name = Loc.Tr("garage.contract.title"),
            Description = Loc.Tr("garage.contract.description"),
            Reward = ScrollingContractCash,
            Duration = 1,
            Remaining = 1,
            RequiredSkill = SkillType.Program,
            RequiredLevel = 0
        });
        TrimOutsourceOffers();
    }

    private static bool ValidGarageScrollingOffer(OutsourceTask task) => task.Duration == 1 && task.Remaining == 1 &&
        task.RequiredSkill == SkillType.Program && task.RequiredLevel == 0 && task.Reward == ScrollingContractCash && task.MonthsSpent == 0;

    internal static string ContractOfferTitle(OutsourceTask task) =>
        task.OpeningService != null ? Loc.Tr("opening.job." + task.OpeningService) :
        task.GarageScrolling ? Loc.Tr("garage.contract.title") : task.Name;

    internal void AddGarageContractTerms(Container content, OutsourceTask task)
    {
        if (task.GarageScrolling)
        {
            content.AddChild(WorkspaceUi.Text(Loc.Tr("garage.contract.description"), 13, WorkspaceUi.Muted));
            content.AddChild(WorkspaceUi.Text(EngineeringText.Get("garage"), 13, WorkspaceUi.Muted));
            content.AddChild(WorkspaceUi.Text(Loc.TrF("garage.contract.unlock", Loc.Tr("garage.module.name")), 13, DeskTeal));
        }
        if (HasIndustryCampaign && GameMonth < GarageEndMonth && GaragePublisherTrust < MaxGaragePublisherTrust)
            content.AddChild(WorkspaceUi.Text(Loc.Tr("garage.publisher.trust_reward"), 12, WorkspaceUi.Muted));
    }

    internal bool TryStartDeliveryContract(Team team, OutsourceTask task)
    {
        if (PreviewOutsourceDelivery(team, task).DisabledReason != null) return false;
        if (!float.IsFinite(task.Reward) || task.Reward < 0 || task.Duration < 1) return false;
        int estimatedDuration = DeliveryEstimate(team, task);
        int maximumDuration = DeliveryLimit(task);
        float deposit = OutsourceContract.DepositFor(task.Reward);
        if (!F17EscrowClient(task)) return false;
        task.EstimatedDuration = estimatedDuration;
        task.MaximumDuration = maximumDuration;
        if (task.F17Client != null) task.F17ClientEscrow -= deposit;
        task.F17SignedMonth = GameMonth;
        task.Accepted = true;
        task.AssignedTeam = team;
        team.Task = TeamTask.Outsource;
        team.OutsourceMonthsRemaining = task.EstimatedDuration;
        team.CurrentContract = new OutsourceContract
        {
            Name = ContractOfferTitle(task),
            PrimarySkill = task.RequiredSkill,
            Payment = task.Reward,
            RequiredMonths = task.Duration,
            MinSkillLevel = task.RequiredLevel, DepositPaid = deposit,
            DeliveryTask = task
        };
        if (deposit > 0) _res.EarnMoney(deposit, "outsource", ContractOfferTitle(task), "cashbook.tx.contract_deposit");
        return true;
    }

    private void RecordGarageContractDelivery(OutsourceTask delivery = null)
    {
        if (!HasIndustryCampaign) return;
        var progress = Industry.GarageContracts;
        if (GameMonth <= GarageEndMonth && progress.PublisherTrust < MaxGaragePublisherTrust)
            progress.PublisherTrust++;
        if (delivery?.GarageScrolling != true || GarageScrollingUnlocked) return;
        if (!WorldTechnology.IsAvailable("2d_v1"))
            WorldTechnology.Record(new("2d_v1", PlayerTechCompany, WorldTechEvidenceKind.Actual,
                "outsourced_research", GameMonth, "contract/layered_scrolling_base"));
        WorldTechnology.Record(new(GarageScrollingTech, PlayerTechCompany, WorldTechEvidenceKind.Actual,
            "outsourced_research", GameMonth, "contract/layered_scrolling"));
        RecordIndustryMilestone("garage:scrolling", "garage.history.scrolling");
    }

    internal void AddGaragePublisherSummary(Container parent)
    {
        int share = GaragePublisherQuote;
        if (share > 0)
            parent.AddChild(WorkspaceUi.Text(Loc.TrF("garage.publisher.available", GaragePublisherTrust, share, GaragePromotionBudget), 13, DeskTeal));
    }

    internal CheckBox AddGaragePublisherOption(Container parent)
    {
        int share = GaragePublisherQuote;
        if (share == 0 || !ModAPI.IsFeatureEnabled(ModAPI.Features.PublishingSystem)) return null;

        var option = new CheckBox { Name = "GaragePublisherDeal", Text = Loc.Tr("garage.publisher.option"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart };
        Theme.StyleToggle(option);
        parent.AddChild(option);
        parent.AddChild(WorkspaceUi.Text(Loc.TrF("garage.publisher.terms", GaragePromotionBudget, share), 12, WorkspaceUi.Muted));
        return option;
    }
}
