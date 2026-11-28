using Godot;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private OfficeBuildEditor _officeEditor;
    internal bool OfficeBuilding => IsInstanceValid(_officeEditor) && !_officeEditor.IsQueuedForDeletion();
    private readonly List<CanvasLayer> _hiddenBuildLayers = new();
    private (Vector3 Target, float Yaw, float Pitch, float Distance) _beforeBuildView;
    private bool _beforeBuildPaused, _beforeBuildBg;

    private void OpenOfficeBuilder()
    {
        if (OfficeBuilding || !HasStudioClock || !CanUseDeskWindows || TutorialCapturesInput || _tutorialOfferOpen) return;
        _beforeBuildView = (_camTarget, _camYaw, _camPitch, _camDist);
        _beforeBuildPaused = Paused;
        Paused = true;
        _isRotating = false;
        GetViewport().GuiReleaseFocus();
        _beforeBuildBg = _uiBg.Visible;
        _uiLayer.Hide();
        _uiBg.Hide();
        foreach (var layer in GetChildren().OfType<CanvasLayer>().Where(l => l.Visible))
        {
            _hiddenBuildLayers.Add(layer);
            layer.Hide();
        }
        _roomMgr.ShowBuildFloor(true);
        _officeEditor = new OfficeBuildEditor { Name = "OfficeBuildLayer", Layer = 185 };
        AddChild(_officeEditor);
        _officeEditor.Open(_roomMgr, _res, _empMgr, CloseOfficeBuilder);
    }

    private void CloseOfficeBuilder()
    {
        if (!OfficeBuilding) return;
        _officeEditor.Hide();
        _officeEditor.QueueFree();
        _officeEditor = null;
        (_camTarget, _camYaw, _camPitch, _camDist) = _beforeBuildView;
        _roomMgr.ShowBuildFloor(false);
        _uiBg.Visible = _beforeBuildBg;
        _uiLayer.Show();
        foreach (var layer in _hiddenBuildLayers) if (IsInstanceValid(layer)) layer.Show();
        _hiddenBuildLayers.Clear();
        Paused = _beforeBuildPaused;
        UpdateCameraPos();
        UpdateHUDTimeSensitive();
        UpdateHUDFull();
    }
}
