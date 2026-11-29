using Godot;

// The focused text widget owns composition. Desktop shortcuts and the office do not.
internal partial class UiKeyboard : Node
{
    private bool _hadEditor;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        GetWindow().FocusEntered += DisableIdleIme;
        DisableIdleIme();
    }

    public override void _ExitTree() => GetWindow().FocusEntered -= DisableIdleIme;

    public override void _Process(double delta)
    {
        bool editing = IsTextInput(GetViewport().GuiGetFocusOwner());
        if (_hadEditor && !editing) DisableIdleIme();
        _hadEditor = editing;
    }

    private void DisableIdleIme()
    {
        if (DisplayServer.HasFeature(DisplayServer.Feature.Ime) && !IsTextInput(GetViewport().GuiGetFocusOwner()))
            GetWindow().SetImeActive(false);
    }

    internal static bool IsTextInput(Control control) => control is LineEdit { Editable: true } line && line.IsEditing()
        || control is TextEdit { Editable: true };

    internal static void ReleaseEditorOnOutsideClick(Viewport viewport, InputEvent input)
    {
        if (input is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left or MouseButton.Right } click) return;
        var focus = viewport.GuiGetFocusOwner();
        if (IsTextInput(focus) && !new Rect2(Vector2.Zero, focus.Size).HasPoint(focus.MakeCanvasPositionLocal(click.Position)))
            focus.ReleaseFocus();
    }

    internal static bool CancelComposition(Viewport viewport, InputEvent input)
    {
        if (input is not InputEventKey { Keycode: Key.Escape, Pressed: true, Echo: false }) return false;
        switch (viewport.GuiGetFocusOwner())
        {
            case LineEdit line when line.HasImeText(): line.CancelIme(); break;
            case TextEdit text when text.HasImeText(): text.CancelIme(); break;
            default: return false;
        }
        viewport.SetInputAsHandled();
        return true;
    }
}
