using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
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
        using var file = FileAccess.Open(dlc.Folder.PathJoin("achievements.json"), FileAccess.ModeFlags.Read);
        if (file == null) return;
        try
        {
            using var catalog = JsonDocument.Parse(file.GetAsText());
            var seen = new HashSet<string>(StringComparer.Ordinal);
            string language = Loc.CurrentLangCode;
            foreach (var entry in catalog.RootElement.EnumerateArray())
            {
                string id = entry.GetProperty("id").GetString();
                if (!CorporateAchievementIds.Contains(id) || !seen.Add(id)) continue;
                var text = entry.GetProperty(language);
                AllAchievements.Add(new Achievement
                {
                    Id = id, Name = text.GetProperty("name").GetString(), Desc = text.GetProperty("description").GetString(),
                    Category = Loc.Tr("ach.cat_corporate")
                });
            }
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            GD.PushWarning($"[Company governance] Could not read achievement catalogue: {error.Message}");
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
    public void corporate_award(string id) => _gm?.AwardCorporateAchievement(id);
}
