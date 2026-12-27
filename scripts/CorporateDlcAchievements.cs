using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class AchievementManager
{
    internal static readonly HashSet<string> CorporateAchievementIds = new(StringComparer.Ordinal)
    {
        "ACH_CORP_DELEGATE", "ACH_CORP_DEPUTY", "ACH_CORP_INCORPORATE", "ACH_CORP_FIRST_RELEASE",
        "ACH_CORP_DIVIDEND", "ACH_CORP_PORTFOLIO", "ACH_CORP_TURNAROUND", "ACH_CORP_CONTROL"
    };

    private void AddCorporateAchievements()
    {
        var dlc = DlcManager.Loaded.FirstOrDefault(entry => entry.Id == GameManager.CorporateDlcId && entry.LoadedScript != null);
        if (dlc == null || !DlcManager.IsDlcEnabled(dlc.Id)) return;
        foreach (string id in CorporateAchievementIds)
        {
            string name = DlcText.AchievementField(dlc, id, "name");
            if (name == null) continue;
            AllAchievements.Add(new Achievement { Id = id, Name = name,
                Desc = DlcText.AchievementField(dlc, id, "description") ?? "", Category = Loc.Tr("ach.cat_corporate") });
        }
    }

    internal void AwardCorporateAchievement(string id)
    {
        var achievement = AllAchievements.Find(item => item.Id == id);
        if (achievement == null || !TryUnlock(id, true)) return;
        _gm.ShowToast(Loc.Tr("ach.unlock_title"), achievement.Name, new Color("ab7c2d"));
    }
}

public partial class GameManager
{
    internal void AwardCorporateAchievement(string id)
    {
        if (IsCorporateSession && AchievementManager.CorporateAchievementIds.Contains(id)) _achMgr.AwardCorporateAchievement(id);
    }
}

public partial class ModBridge
{
    public void corporate_award(string id) { if (!DecisionReadOnly) _gm?.AwardCorporateAchievement(id); }
}
