using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class ArcadeInputSmoke : Control
{
    private async Task Frames(int count = 5)
    {
        for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task KeyInput(Key key, bool pressed)
    {
        using var input = new InputEventKey { Keycode = key, Pressed = pressed };
        GetViewport().PushInput(input, true);
        await Frames(2);
    }

    private async Task Press(Key key)
    {
        await KeyInput(key, true);
        await KeyInput(key, false);
    }

    private async Task Click(Control control)
    {
        var point = control.GetGlobalRect().GetCenter();
        foreach (bool pressed in new[] { true, false })
        {
            using var input = new InputEventMouseButton
            {
                ButtonIndex = MouseButton.Left, Position = point, GlobalPosition = point, Pressed = pressed
            };
            GetViewport().PushInput(input, true);
            await Frames(2);
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private async Task CheckGame(string id, int item, string boardName)
    {
        // Enter through the same picker as the main menu.
        StudioArcade.ShowPicker(this);
        var picker = GetNode<PopupMenu>("ArcadePicker");
        picker.EmitSignal(PopupMenu.SignalName.IdPressed, item);
        picker.Hide();
        await Frames();

        var game = GetNode<Control>($"StudioArcade/{id}");
        var frame = (DragPanel)game.Get("panel").AsGodotObject();
        var board = (Control)game.Get(boardName).AsGodotObject();
        var minimize = frame.GetNode<Button>("WindowMinimize");
        Check(board.HasFocus(), $"{id}: launch did not focus the board");
        await Press(Key.Tab);
        Check(minimize.HasFocus(), $"{id}: Tab did not focus the minimize button");

        await KeyInput(Key.Space, true);
        Check(game.Get("score").AsInt32() == 0, $"{id}: focused Space also scored");
        if (id == "snake") Check(!game.Get("boosting").AsBool(), "Snake: focused Space also boosted");
        if (id == "battlecity") Check(game.Get("bullet_id_counter").AsInt32() == 0, "Tank Defense: focused Space also fired");
        await KeyInput(Key.Space, false);
        Check(frame.IsMinimized, $"{id}: Space did not activate the focused minimize button");

        await Click(game.GetNode<Button>("MinimizedWindow/WindowRestore"));
        Check(frame.IsVisibleInTree() && board.HasFocus(), $"{id}: restoring the window did not focus the board");
        await Press(Key.Tab);
        Check(minimize.HasFocus(), $"{id}: Tab after restore did not focus the minimize button");
        await Click(board);
        Check(board.HasFocus(), $"{id}: clicking the board did not return focus to gameplay");

        await KeyInput(Key.Space, true);
        if (id == "tetris") Check(game.Get("score").AsInt32() > 0, "Block Stack: board Space did not hard drop");
        if (id == "snake") Check(game.Get("boosting").AsBool(), "Snake: board Space did not boost");
        if (id == "battlecity") Check(game.Get("bullet_id_counter").AsInt32() > 0, "Tank Defense: board Space did not fire");
        if (id != "tetris") await Press(Key.Tab);
        await KeyInput(Key.Space, false);
        Check(!frame.IsMinimized, $"{id}: releasing gameplay Space activated minimize");
        if (id == "snake") Check(!game.Get("boosting").AsBool(), "Snake: boost stayed held after focus changed");
        if (id == "battlecity") Check(!game.Get("fire_held").AsBool(), "Tank Defense: fire stayed held after focus changed");

        await Click(board);
        game.Set("game_over", true);
        await Press(Key.Enter);
        Check(!game.Get("game_over").AsBool(), $"{id}: board Enter did not restart");
        await Frames();
        var rebuilt = (DragPanel)game.Get("panel").AsGodotObject();
        Check(!IsInstanceValid(frame) && ((Control)game.Get(boardName).AsGodotObject()).HasFocus(),
            $"{id}: restarting did not replace the frame and focus the new board");
        game.Set("game_over", true);
        var close = rebuilt.GetChildren().OfType<Button>().Single(button => button.Text == "✕");
        close.GrabFocus();
        await Press(Key.Enter);
        Check(!StudioArcade.IsPlaying, $"{id}: focused Enter restarted instead of closing");
        GD.Print($"ARCADE INPUT PASS {Loc.CurrentLangCode} {id}");
    }

    public override async void _Ready()
    {
        try
        {
            await Frames();
            GetWindow().Mode = Window.ModeEnum.Windowed;
            GetWindow().Size = new Vector2I(520, 640);
            await Frames(12);
            Loc.Init();
            GlobalSettings.SoundEnabled = false;
            GD.Print($"ARCADE WINDOW {GetWindow().Size} CANVAS {GetViewportRect().Size}");
            foreach (var language in new[] { "bg", "ar" })
            {
                Loc.SetLang(Array.IndexOf(Loc.LangNames, language));
                await CheckGame("battlecity", 0, "terrain");
                await CheckGame("snake", 2, "board_view");
                await CheckGame("tetris", 3, "grid_container");
            }
            GD.Print("ARCADE INPUT SMOKE PASS");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
    }
}
