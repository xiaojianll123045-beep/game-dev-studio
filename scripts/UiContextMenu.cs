using Godot;

internal static class UiContextMenu
{
    internal static bool IsShortcut(InputEvent input) => input is InputEventKey { Pressed: true, Echo: false } key &&
        (key.Keycode == Key.Menu || key.Keycode == Key.F10 && key.ShiftPressed);

    // Point is in the owner viewport's logical coordinates. Native and embedded windows use different origins.
    internal static void Open(PopupMenu menu, Control owner, Vector2 point, Control returnFocus = null)
    {
        Window host = owner.GetWindow();
        var viewport = owner.GetViewport();
        Vector2 anchor;
        Rect2I available;
        if (menu.IsEmbedded())
        {
            // CanvasItem.GetScreenTransform uses the same popup space as an OptionButton.
            // In particular, a 1920px window can embed menus in a 1280-unit viewport.
            var localPoint = owner.GetGlobalTransformWithCanvas().AffineInverse() * point;
            anchor = owner.GetScreenTransform() * localPoint;
            var embedder = menu.GetParent().GetViewport();
            while (!embedder.GuiEmbedSubwindows && embedder.GetParent() != null)
                embedder = embedder.GetParent().GetViewport();
            available = (Rect2I)embedder.GetVisibleRect();
        }
        else
        {
            anchor = viewport.GetScreenTransform() * point;
            available = DisplayServer.ScreenGetUsableRect(host.CurrentScreen);
        }
        menu.Theme ??= UiTheme.Current;
        menu.ResetSize();
        returnFocus ??= host.GuiGetFocusOwner();
        var previous = returnFocus;
        menu.PopupHide += () => Callable.From(() =>
        {
            if (!GodotObject.IsInstanceValid(host) || !GodotObject.IsInstanceValid(previous) || !previous.IsVisibleInTree() || previous.IsQueuedForDeletion()) return;
            var focused = host.GuiGetFocusOwner();
            if (focused == null) previous.GrabFocus();
        }).CallDeferred();
        menu.Popup(new Rect2I((Vector2I)anchor, menu.Size.Max(Vector2I.One)));
        // PopupMenu adds the themed shadow after its initial fit. Include the final bounds at edges.
        var lastOrigin = (available.End - menu.Size).Max(available.Position);
        menu.Position = menu.Position.Clamp(available.Position, lastOrigin);
    }
}
