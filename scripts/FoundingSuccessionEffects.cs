using Godot;
using System;
using System.Linq;

public partial class FounderLegacy
{
    private const string Postponement = "founder-succession/deferred/";

    internal void CheckSuccessionWithDeferral()
    {
        CheckSuccession();
    }

    private string SuccessionDeferralKey => $"{Postponement}{SuccessionCount}/{_gm.GameYear}";
    private bool SuccessionDeferred => _gm.GetNode<StoryEvents>("StoryEvents").HasCampaignEvent(SuccessionDeferralKey);

    internal bool DeferSuccession()
    {
        if (!ChoicePending) return false;
        _gm.GetNode<StoryEvents>("StoryEvents").TryMarkCampaignEvent(SuccessionDeferralKey);
        if (IsInstanceValid(_choice)) _choice.QueueFree();
        _choice = null;
        _headlessChoice = false;
        _gm.IsAnyModalOpen = false;
        return true;
    }

    private void AddSuccessionDeferralButton()
    {
        if (_choice == null || _choice.GetChildren().OfType<ScrollContainer>().FirstOrDefault() is not { } scroll ||
            scroll.GetChild(0) is not VBoxContainer body || body.GetNodeOrNull<Node>("DeferSuccession") != null) return;
        var panel = _choice;
        var button = Theme.CreateButton(Loc.Tr("sim.succession.next_year"), () =>
        {
            if (_choice != panel || panel.IsQueuedForDeletion()) return;
            DeferSuccession();
        });
        button.Name = "DeferSuccession";
        body.AddChild(button);
    }
}

public partial class GameManager
{
    internal float SuccessionStaffEfficiency => _legacySys?.CurrentHeir == HeirType.PeoplePerson ? StoryEventBalance.Config.Succession.StaffEfficiency : 1;
    internal float SuccessionResearchSpeed => _legacySys?.CurrentHeir == HeirType.TechArchitect ? StoryEventBalance.Config.Succession.ResearchSpeed : 1;

    internal float SuccessionReviewCeiling(GameProject project) => _legacySys?.CurrentHeir switch
    {
        HeirType.ProductVisionary => StoryEventBalance.Config.Succession.ReviewCeiling,
        HeirType.CreativeDirector when (project.Blueprint?.Innovation ?? 0) > 0 => StoryEventBalance.Config.Succession.ExperimentalCeiling,
        _ => 0,
    };

    private (GameProject Project, float Debt)[] CaptureBlackSwanDebt() => BlackSwanManager.ProductionDebtGrowth() == 1
        ? [] : _devMgr.Projects.Where(p => !p.IsReleased).Select(p => (p, p.TechDebt)).ToArray();

    private static void AdjustBlackSwanDebtGrowth((GameProject Project, float Debt)[] before)
    {
        float extra = BlackSwanManager.ProductionDebtGrowth() - 1;
        foreach (var (project, debt) in before)
            if (project.TechDebt > debt) project.ApplyCappedDebtChange((project.TechDebt - debt) * extra);
    }
}
