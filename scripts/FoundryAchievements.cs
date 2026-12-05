using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class AchievementManager
{
    internal static readonly string[] FoundryAchievementIds =
    [
        "ACH_FOUNDRY_STOREFRONT", "ACH_FOUNDRY_FIRST_UNIT", "ACH_FOUNDRY_OWN_FACTORY",
        "ACH_FOUNDRY_THREE_MARKETS", "ACH_FOUNDRY_ECOSYSTEM", "ACH_FOUNDRY_SECOND_GEN", "ACH_FOUNDRY_PROFIT"
    ];

    private void AddFoundryAchievements()
    {
        if (!DlcManager.IsDlcEnabled(GameManager.FoundrySlot) && !FoundryAchievementIds.Any(Unlocked.Contains)) return;
        var dlc = DlcManager.Loaded.FirstOrDefault(pack => pack.Id == GameManager.FoundrySlot);
        foreach (string id in FoundryAchievementIds)
            AllAchievements.Add(new Achievement { Id = id, Name = DlcText.AchievementField(dlc, id, "name") ?? Loc.Tr($"ach.{id}"),
                Desc = DlcText.AchievementField(dlc, id, "description") ?? Loc.Tr($"ach.{id}_desc"),
                Category = Loc.Tr("ach.cat_foundry") });
    }

    internal void AwardFoundryAchievement(string id)
    {
        var definition = AllAchievements.Find(achievement => achievement.Id == id);
        if (definition != null && TryUnlock(id, true))
            _gm.ShowToast(Loc.Tr("ach.unlock_title"), definition.Name, new Color("ab7c2d"));
    }
}

public partial class ModBridge
{
    public void foundry_award(string id)
    {
        if (_gm?.FoundryAvailable == true && DlcManager.IsDlcEnabled(GameManager.FoundrySlot) &&
            AchievementManager.FoundryAchievementIds.Contains(id, StringComparer.Ordinal))
            _gm.GetNode<AchievementManager>("AchievementManager").AwardFoundryAchievement(id);
    }
}
