using Godot;
using System;

public partial class GameManager
{
    private Label U07PauseSaveStatus;
    private PanelContainer U07ClockWarning;
    private Label U07ClockWarningText;
    private Button U07RetryButton;

    private void U07AddPauseSave(VBoxContainer parent)
    {
        if (!IsIronmanCareer) return;
        U07PauseSaveStatus = WorkspaceUi.Text("");
        parent.AddChild(U07PauseSaveStatus);
        U07RetryButton = BusinessButton(parent, U07Text("retry") + " · ¥0", () => { RetryIronmanCheckpoint(); U07RefreshSave(); });
        U07RetryButton.Name = "U07Retry";
        U07RefreshSave();
    }

    private void U07RefreshSave()
    {
        if (!IsIronmanCareer) return;
        var state = ReadIronmanSaveStatus();
        bool warning = state.Message != null || state.MonthPending;
        if (warning && Alive(_clockBar) && !Alive(U07ClockWarning))
        {
            U07ClockWarning = new PanelContainer { Name = "U07Checkpoint", MouseFilter = Control.MouseFilterEnum.Ignore };
            _clockBar.AddChild(U07ClockWarning);
            U07ClockWarning.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopRight);
            U07ClockWarning.OffsetLeft = -Math.Min(400, _clockBar.Size.X);
            U07ClockWarning.OffsetRight = -4;
            U07ClockWarning.GrowVertical = Control.GrowDirection.Begin;
            U07ClockWarningText = WorkspaceUi.Text("", 13, WorkspaceUi.Warn);
            U07ClockWarning.AddThemeStyleboxOverride("panel", Theme.Panel(WorkspaceUi.Paper));
            U07ClockWarning.AddChild(U07ClockWarningText);
        }
        if (Alive(U07ClockWarning)) U07ClockWarning.Visible = warning;
        if (!warning && !Alive(U07PauseSaveStatus)) return;
        var checkpoint = state.LastCheckpoint?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") ?? "—";
        string details = $"{U07Text("checkpoint")} · {checkpoint}\n{U07Text("failures")} · {state.ConsecutiveFailures}";
        if (state.Pending || state.MonthPending) details += "\n" + U07Text("saving");
        if (state.Message != null) details += "\n" + state.Message;
        if (warning && Alive(U07ClockWarningText)) U07ClockWarningText.Text = details;
        if (Alive(U07PauseSaveStatus)) U07PauseSaveStatus.Text = details + (state.RetryBlock == null ? "" : "\n" + state.RetryBlock);
        if (Alive(U07RetryButton)) U07RetryButton.Disabled = state.RetryBlock != null;
    }
}
