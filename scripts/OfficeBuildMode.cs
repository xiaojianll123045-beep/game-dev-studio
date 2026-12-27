using Godot;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private OfficeBuildEditor _officeEditor;
    internal bool OfficeBuilding => IsInstanceValid(_officeEditor) && !_officeEditor.IsQueuedForDeletion();
    internal CampusView OfficeWorld => _campusView;
    internal void RefreshPlacedFurniture()
    {
        _campusRevision++;
        if (HasIndustryCampaign) PresentCampusScene(); else PresentClassicStudio();
    }

    private void OpenOfficeBuilder()
    {
        if (OfficeBuilding || !HasStudioClock || !CanUseDeskWindows || TutorialCapturesInput) return;
        if (HasIndustryCampaign) { ShowIndustryStaffCapacity(); return; }
        OpenOfficePlan();
    }

    private void OpenOfficePlan()
    {
        if (OfficeBuilding || !HasStudioClock || !CanUseDeskWindows || TutorialCapturesInput) return;
        GetViewport().GuiReleaseFocus();
        if (!EnsureStudioViewport()) return;
        if (_leaveSpatialDraft != null) { _leaveSpatialDraft(OpenOfficePlan); return; }
        _campusView.CancelStudio?.Invoke();
        ShowStudioFloor(1, null);
        _wallpaper.Show();
        _campusView.Show();
        _officeEditor = new OfficeBuildEditor { Name = "OfficeBuildLayer", Layer = 185 };
        AddChild(_officeEditor);
        _officeEditor.Open(_roomMgr, _res, _empMgr, CloseOfficeBuilder);
    }

    internal void PlaceStudioFromOffice(BonusRoom type)
    {
        if (!OfficeBuilding) return;
        // Restore the spatial view before dispatching the synchronous placement request.
        CloseOfficeBuilder();
        if (!BeginIndoorStudioPlacement(type))
            ShowToast(type.Name(), Loc.Tr("indoor_studio.indoor_only"), DeskTeal);
    }

    private void CloseOfficeBuilder()
    {
        if (!OfficeBuilding) return;
        _officeEditor.Hide();
        _officeEditor.QueueFree();
        _officeEditor = null;
        if (!HasIndustryCampaign) ApplyDesktopView();
        UpdateHUDTimeSensitive();
        UpdateHUDFull();
    }
}
