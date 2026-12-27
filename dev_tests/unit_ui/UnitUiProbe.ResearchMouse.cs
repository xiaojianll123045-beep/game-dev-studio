#if DEBUG
using System;
using System.Threading.Tasks;
using Godot;

public partial class UnitUiProbe
{
    private const string ResearchMouseFlag = "--research-mouse";

    private async Task CheckResearchMouse()
    {
        Need(game.GameMonth == 0, "mouse regression uses the unclosed opening career");
        foreach (bool windowDispatch in new[] { false, true })
        {
            string route = windowDispatch ? "window-dispatch" : "r27-root-viewport";
            await CheckCoverageCase($"region mouse release {route}", () => ResearchMouseCase(false, windowDispatch));
            await CheckCoverageCase($"checkout country mouse release {route}", () => ResearchMouseCase(true, windowDispatch));
        }
        GD.Print($"UNIT_UI_MOUSE_RESULT checks={checks}/4 failures={failures.Count} [{string.Join(" | ", failures)}]");
        GetTree().Quit(failures.Count == 0 && checks == 4 ? 0 : 1);
    }

    private async Task ResearchMouseCase(bool checkout, bool windowDispatch)
    {
        var desk = await OpenCoverageDesk();
        string name = checkout ? "Dm_country" : "Dm_region";
        if (checkout)
        {
            await ShowCheckoutHardware(desk);
            await CheckoutButton(desk, "Dm_request");
        }
        else await ResearchButton(desk, "Dm_filters");

        OptionButton Locate() => FindCoverageControl<OptionButton>(checkout ? CheckoutFormCard(desk) : desk, name);
        var before = Locate();
        string previous = before.GetItemText(before.Selected);
        ulong clickedId = await CoverageClick(Locate, name, resetScroll: true, routeMouseRelease: windowDispatch);
        var after = Locate();
        string selected = after.GetItemText(after.Selected);
        coveragePopup = after.GetPopup();
        string route = windowDispatch ? "window-dispatch" : "r27-root-viewport";
        GD.Print($"UNIT_UI_MOUSE_OUTCOME target={name} route={route} before={previous} after={selected} " +
            $"rebuilt={after.GetInstanceId() != clickedId} popupOpen={PopupOpen(coveragePopup)}");
        await Capture($"research-mouse-{name}-{route}");
        Need(previous == selected, $"{name}: {route} release selected {selected} before any confirmation");
        Need(PopupOpen(coveragePopup), $"{name}: {route} mouse click leaves the selector open");
    }

    private void ReleaseResearchMouse(OptionButton picker, string name, Vector2 point, bool windowDispatch)
    {
        var root = GetWindow();
        var popup = CoverageControlAlive(picker) ? picker.GetPopup() : null;
        Vector2 windowPoint = root.GetFinalTransform() * point;
        string popupGeometry = "closed";
        if (PopupOpen(popup))
        {
            var bounds = new Rect2(popup.Position, popup.Size);
            popupGeometry = $"id={popup.GetWindowId()} bounds={bounds}";
            if (root.GuiEmbedSubwindows)
                popupGeometry += $" rootWindowPointInBounds={bounds.HasPoint(windowPoint)} " +
                    $"rootWindowPointMinusPopupOrigin={windowPoint - (Vector2)popup.Position}";
        }
        GD.Print($"UNIT_UI_MOUSE_RELEASE target={name} route={(windowDispatch ? "window-dispatch" : "r27-root-viewport")} " +
            $"rootId={root.GetWindowId()} rootViewportPoint={point} rootWindowPoint={windowPoint} " +
            $"embedSubwindows={root.GuiEmbedSubwindows} popup={popupGeometry}");
        DispatchResearchMouseEdge(point, down: false, windowDispatch: windowDispatch);
    }

    private void DispatchResearchMouseEdge(Vector2 point, bool down, bool windowDispatch)
    {
        if (!windowDispatch)
        {
            PushMouseButton(point, down);
            return;
        }

        var root = GetWindow();
        Vector2 windowPoint = root.GetFinalTransform() * point;
        // Let window dispatch route both edges from the root window, including any embedded popup.
        using var input = new InputEventMouseButton { WindowId = root.GetWindowId(), Position = windowPoint,
            GlobalPosition = windowPoint, ButtonIndex = MouseButton.Left, Pressed = down,
            ButtonMask = down ? MouseButtonMask.Left : 0 };
        Input.ParseInputEvent(input);
    }
}
#endif
