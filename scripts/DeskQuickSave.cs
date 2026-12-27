using Godot;

public partial class GameManager
{
    private void QuickSave()
    {
        if (IsIronmanCareer) { ClickIronmanSave(); return; }
        string path = StudioSaveLibrary.ActivePath;
        if (path == null || StudioSaveLibrary.IsRecovery(path) || !FileAccess.FileExists(path))
        {
            ShowSavePanel();
            return;
        }
        bool saved = SaveGame(path);
        ShowToast(Loc.Tr(saved ? "interface.save.quick" : "save.write_failed"), System.IO.Path.GetFileName(path), saved ? DeskTeal : DeskGold);
    }
}
