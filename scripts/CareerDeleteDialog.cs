using System;
using System.IO;
using System.Threading.Tasks;
using Godot;

internal static class CareerDeleteDialog
{
    internal static void Show(Node owner, string name, string month, bool current, Action confirmed)
    {
        var dialog = new ConfirmationDialog
        {
            Title = Loc.Tr(current ? "interface.save.delete_current" : "interface.save.delete_career"),
            DialogText = Loc.TrF(current ? "interface.save.delete_confirm_current" : "interface.save.delete_confirm",
                name, month ?? Loc.Tr("interface.save.month_unknown")),
            OkButtonText = Loc.Tr("interface.save.delete_career"), CancelButtonText = Loc.Tr("ui.cancel"),
            Exclusive = true, Transient = true
        };
        dialog.GetLabel().AutowrapMode = TextServer.AutowrapMode.Arbitrary;
        UiTheme.Button(dialog.GetOkButton(), "UiDangerButton");
        owner.AddChild(dialog);
        dialog.Confirmed += () => { dialog.QueueFree(); confirmed(); };
        dialog.Canceled += dialog.QueueFree;
        dialog.PopupCenteredClamped(new Vector2I(450, 170), .9f);
        dialog.GetCancelButton().GrabFocus();
    }

    internal static bool TryDelete(StudioSaveLibrary.Entry entry, Action<string> onError)
    {
        try
        {
            StudioSaveLibrary.Delete(entry);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            GD.PushWarning($"[SAVE] Delete {entry.Path}: {error.Message}");
            onError(Loc.Tr("interface.save.delete_failed"));
            return false;
        }
    }
}

public partial class GameManager
{
    private string _careerLoadSource;
    private bool _careerDeleteInProgress;
    private string CurrentCareerDeletePath => StudioSaveLibrary.ActivePath ?? _careerLoadSource ?? B10CurrentAcquisitionCheckpoint();
    private bool CanDeleteCurrentCareer => !_careerDeleteInProgress && !_ironmanLeaving && !_closingMonth && !_savingGame;

    private void ShowDeleteCurrentCareer()
    {
        string path = CurrentCareerDeletePath;
        var entry = StudioSaveLibrary.Find(path);
        string name = entry?.Name ?? (path == null ? Founder.CompanyName : System.IO.Path.GetFileNameWithoutExtension(path));
        string month = StudioSaveLibrary.FormatMonth(_calendar, GameMonth);
        CareerDeleteDialog.Show(this, name, month, current: true, () => DeleteCurrentCareer(path, entry, ShowCareerDeleteError));
    }

    private void ShowCareerDeleteError(string message) => ShowToast(Loc.Tr("interface.save.delete_current"), message, DeskGold);

    private void ConfirmBrowserCareerDeletion(StudioSaveLibrary.Entry entry, Action<string> onError, Action onDeleted)
    {
        bool current = StudioSaveLibrary.SamePath(entry.Path, CurrentCareerDeletePath);
        string month = current ? StudioSaveLibrary.FormatMonth(_calendar, GameMonth) : entry.Month;
        CareerDeleteDialog.Show(this, entry.Name, month, current, () =>
        {
            if (current != StudioSaveLibrary.SamePath(entry.Path, CurrentCareerDeletePath))
            {
                onError(Loc.Tr("interface.save.delete_failed"));
                return;
            }
            if (current) DeleteCurrentCareer(CurrentCareerDeletePath, entry, onError);
            else if (CareerDeleteDialog.TryDelete(entry, onError)) onDeleted();
        });
    }

    private async void DeleteCurrentCareer(string path, StudioSaveLibrary.Entry entry, Action<string> onError)
    {
        if (!CanDeleteCurrentCareer || (path != CurrentCareerDeletePath &&
            !StudioSaveLibrary.SamePath(path, CurrentCareerDeletePath)))
        {
            onError(Loc.Tr("interface.save.delete_failed"));
            return;
        }

        _careerDeleteInProgress = true;
        bool deleted = false;
        try
        {
            await (_ironmanWriter?.WaitForIdleAsync() ?? Task.CompletedTask);
            if (!IsInsideTree()) return;
            // The first checkpoint may have been queued before the dialog opened.
            entry ??= StudioSaveLibrary.Find(path);
            if (entry != null && !CareerDeleteDialog.TryDelete(entry, onError)) return;
            StudioSaveLibrary.ActivePath = _careerLoadSource = null;
            GlobalSettings.NewGame = GlobalSettings.LoadGame = false;
            deleted = true;
            if (GlobalSettings.MultiplayerCareerSaves) StudioMultiplayer.Instance?.Leave("career_deleted");
            ReturnToMainMenu();
        }
        finally
        {
            if (!deleted) _careerDeleteInProgress = false;
        }
    }
}
