using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

internal static class StudioArcade
{
    private static readonly string[] BuiltInIds = { "battlecity", "minesweeper", "snake", "tetris" };
    private static CanvasLayer _activeGame;

    public static bool IsBuiltIn(string id) => BuiltInIds.Contains(id, StringComparer.OrdinalIgnoreCase);
    public static bool IsPlaying => GodotObject.IsInstanceValid(_activeGame);

    public static void ShowPicker(Control parent, GameManager studio = null)
    {
        if (IsPlaying) return;
        var menu = new PopupMenu { Name = "ArcadePicker" };
        var launches = new List<Action>();

        void AddGame(string name, string description, Action launch)
        {
            int index = launches.Count;
            menu.AddItem(name, index);
            menu.SetItemTooltip(menu.ItemCount - 1, description);
            launches.Add(launch);
        }

        foreach (string id in BuiltInIds)
            AddGame(Loc.Tr($"arcade.{id}"), Loc.Tr($"arcade.{id}.help"), () => Launch(parent, studio, id));

        if (studio != null)
        {
            var dlcs = DlcManager.ActiveMinigames.Where(d => DlcManager.IsDlcEnabled(d.Id)).ToList();
            var mods = DlcManager.ModMinigames.ToList();
            if (dlcs.Count + mods.Count > 0) menu.AddSeparator();
            foreach (var dlc in dlcs)
                AddGame($"{dlc.Name} v{dlc.Version}", dlc.Description, () => DlcManager.LaunchMinigame(studio, dlc));
            foreach (var mod in mods)
                AddGame(mod.Name, "", () => mod.LaunchFunc.Call());
        }

        menu.IdPressed += id =>
        {
            if (id >= 0 && id < launches.Count) launches[(int)id]();
        };
        menu.PopupHide += menu.QueueFree;
        parent.AddChild(menu);
        menu.Position = (Vector2I)parent.GetViewport().GetMousePosition();
        menu.Popup();
    }

    private static void Launch(Control parent, GameManager studio, string id)
    {
        if (IsPlaying) return;
        var script = ResourceLoader.Load<Script>($"res://minigames/{id}.gd");
        if (script == null)
        {
            GD.PushError($"Missing built-in minigame: {id}");
            return;
        }

        var layer = new CanvasLayer { Name = "StudioArcade", Layer = 100 };
        var game = new Control { Name = id, MouseFilter = Control.MouseFilterEnum.Ignore };
        game.SetScript(script);
        if (!game.HasMethod("start"))
        {
            GD.PushError($"Missing start method in built-in minigame: {id}");
            game.Free();
            layer.Free();
            return;
        }
        game.Set("english", Loc.CurrentLang == 1);

        var previousFocus = parent.GetViewport().GuiGetFocusOwner();
        previousFocus?.ReleaseFocus();
        _activeGame = layer;
        if (studio != null) studio.IsAnyModalOpen = true;
        layer.TreeExited += () =>
        {
            _activeGame = null;
            if (GodotObject.IsInstanceValid(studio)) studio.IsAnyModalOpen = false;
            if (GodotObject.IsInstanceValid(previousFocus) && previousFocus.IsVisibleInTree())
                previousFocus.CallDeferred(Control.MethodName.GrabFocus);
        };
        parent.AddChild(layer);
        var shade = new ColorRect { Color = new Color(0.04f, 0.08f, 0.11f, 0.72f), MouseFilter = Control.MouseFilterEnum.Stop };
        layer.AddChild(shade);
        shade.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        layer.AddChild(game);
        game.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        game.TreeExited += () => { if (!layer.IsQueuedForDeletion()) layer.QueueFree(); };
        game.Call("start");
    }

    // Gameplay still receives its own inputs while the desktop shortcuts are suspended.
    public static bool RouteInput(InputEvent input, Viewport viewport)
    {
        if (!IsPlaying) return false;
        if (input is InputEventKey { Keycode: Key.Escape } key)
        {
            if (key.Pressed && !key.Echo) _activeGame.QueueFree();
            viewport.SetInputAsHandled();
        }
        return true;
    }
}
