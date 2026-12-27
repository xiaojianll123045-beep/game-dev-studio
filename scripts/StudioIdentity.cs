using System.Linq;

public partial class GameManager
{
    internal const int StudioIdentityNameLimit = GameTitles.MaxProjectNameLength;

    internal static string NormalizeStudioIdentityName(string value)
    {
        string name = value?.Trim() ?? "";
        return name.Any(char.IsControl) || GameTitles.LimitName(name, StudioIdentityNameLimit) != name ? "" : name;
    }

    private bool CanRenameStudio => Founder?.HasCreated == true && !_gameOver && !_closingMonth && !_savingGame &&
        (!GlobalSettings.MultiplayerCareerSaves || OfficeBoundary);

    private bool TryRenameStudio(string newName)
    {
        if (!CanRenameStudio) return false;
        string name = NormalizeStudioIdentityName(newName);
        if (name.Length == 0) return false;
        string previous = Founder.CompanyName;
        if (previous == name) return true;
        if (GlobalSettings.MultiplayerCareerSaves && OfficeNameTaken(name, PlayerTechCompany)) return false;

        Founder.CompanyName = name;
        bool office = GlobalSettings.MultiplayerCareerSaves;
        bool pendingOfficeSave = OfficeNeedsSave;
        string path = StudioSaveLibrary.ActivePath == null && GlobalSettings.LastPlayedSlot == 0
            ? GlobalSettings.GetAutoSavePath() : SavePath;
        bool saved = false;
        try
        {
            saved = office ? CheckpointOffice() : SaveGame(path);
        }
        finally
        {
            if (!saved)
            {
                Founder.CompanyName = previous;
                OfficeNeedsSave = pendingOfficeSave;
            }
        }
        if (!saved) return false;

        _boardRefreshAt = 0;
        RefreshHUD();
        UpdateIndustryDesktopBoard();
        return true;
    }
}
