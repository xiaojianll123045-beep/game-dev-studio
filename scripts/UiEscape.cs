using System;
using Godot;

// Bind the page itself (including its backdrop) to its existing cancel/close action.
internal static class UiEscape
{
    internal const string Pages = "ui_escape_pages";
    private const string CloseAction = "ui_escape_close";

    internal static void Bind(Node page, Action close)
    {
        if (!page.IsInGroup(Pages)) page.AddToGroup(Pages);
        page.SetMeta(CloseAction, Callable.From(close));
    }

    internal static void Bind(Node page, Button close) => Bind(page, () =>
    {
        if (!close.Disabled) close.EmitSignal(BaseButton.SignalName.Pressed);
    });

    internal static void Dismiss(Node page)
    {
        if (page.HasMeta(CloseAction)) page.GetMeta(CloseAction).AsCallable().Call();
    }

    internal static Node Frontmost(Node current, Node page)
    {
        if (page is CanvasItem item && !item.IsVisibleInTree()) return current;
        for (Node parent = page; parent != null; parent = parent.GetParent())
            if (parent.IsQueuedForDeletion() || parent is CanvasLayer { Visible: false }) return current;

        static int Layer(Node node) => node is CanvasLayer canvas ? canvas.Layer :
            (node as CanvasItem)?.GetCanvasLayerNode()?.Layer ?? 0;
        // Within a canvas, later siblings (including raised DragPanels) draw last.
        if (current == null || Layer(page) > Layer(current) ||
            (Layer(page) == Layer(current) && page.IsGreaterThan(current))) return page;
        return current;
    }
}
