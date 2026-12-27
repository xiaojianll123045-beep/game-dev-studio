using System;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;

public partial class U03Window : Node
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private SceneTree _tree;
    private string _folder;
    private string _language;

    public override async void _Ready()
    {
        _tree = GetTree();
        _tree.CreateTimer(180).Timeout += () => _tree.Quit(2);
        try
        {
            var args = OS.GetCmdlineUserArgs();
            if (args.Length != 3) throw new ArgumentException("Pass language, screenshot folder, and isolated user directory.");
            (_language, _folder) = (args[0], args[1]);
            var userDir = System.IO.Path.GetFullPath(OS.GetUserDataDir());
            var allowed = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(args[2]));
            GD.Print($"U03 USERDIR {userDir}");
            if (!userDir.StartsWith(allowed + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("User data directory is not isolated.");

            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = Array.IndexOf(Loc.LangNames, _language);
            if (GlobalSettings.Language < 0) throw new ArgumentException(_language);
            GlobalSettings.WindowGuidesEnabled = false;
            GlobalSettings.Resolution = 4;
            GlobalSettings.DisplayMode = 0;
            GlobalSettings.UIScale = 1;
            GlobalSettings.LoadGame = false;
            GlobalSettings.NewGame = false;
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            if (GetWindow().Size != new Vector2I(1280, 720)) GetWindow().Size = new Vector2I(1280, 720);
            await Frames(2);
            // Survive the normal career scene transition as a callback-only root sibling.
            if (_tree.CurrentScene == this) _tree.CurrentScene = null;
            var menu = GD.Load<PackedScene>("res://scenes/menu.tscn").Instantiate<MenuManager>();
            _tree.Root.AddChild(menu);
            _tree.CurrentScene = menu;
            await Frames(36);


            Press(menu, "Settings");
            Call(menu, "CloseTopPanel");
            Press(menu, "Play");
            var game = await WaitFor(() => _tree.CurrentScene as GameManager, "Career scene");
            var opening = await WaitFor(() => game.FindChild("CareerOpening", true, false) as ConfirmationDialog, "CareerOpening");
            var year = (OptionButton)opening.FindChild("OpeningYear", true, false);
            year.Select(year.GetItemIndex(2020));
            year.EmitSignal(OptionButton.SignalName.ItemSelected, year.Selected);
            opening.GetOkButton().EmitSignal(BaseButton.SignalName.Pressed);
            var founder = await WaitFor(() => game.FindChild("FounderStart", true, false) as Button, "FounderStart");
            founder.EmitSignal(BaseButton.SignalName.Pressed);
            await Frames(4);
            if (game.FindChild("FounderUnusedPointsConfirm", true, false) is ConfirmationDialog confirm && confirm.Visible)
                confirm.GetOkButton().EmitSignal(BaseButton.SignalName.Pressed);
            await WaitFor(() => game.FindChild("OpenOfficeBuilder", true, false), "Office HUD");
            for (int i = 0; i < 600 && _tree.Root.GetNodeOrNull("StudioCareerStartup") != null; i++) await Frames(1);
            game.SetStudioClockPaused(true);
            ClosePanels(game);
            GlobalSettings.WindowGuidesEnabled = false;
            game.GetNode<ResourceManager>("ResourceManager").SetCashDuringPlay(10000000);
            var engine = new GameEngine { Name = "Northstar", BizModel = EngineBizModel.Buyout, Generation = 2, VersionTag = "2.0" };
            game.Engines.Add(engine);
            game.RegisterEngineTechnicalRelease(engine, game.Engines.IndexOf(engine), true);
            var menuUi = new DevMenu(game);
            menuUi.ShowEnginePage();
            typeof(DevMenu).GetField("_selectedEngine", PrivateInstance).SetValue(menuUi, engine);
            var page = typeof(DevMenu).GetField("_enginePage", PrivateInstance);
            page.SetValue(menuUi, Enum.Parse(page.FieldType, "BizSettings"));
            typeof(DevMenu).GetMethod("RenderEngineBiz", PrivateInstance).Invoke(menuUi, null);
            await Snap("engine", game);
            menuUi.Close();
            var dev = game.GetNode<GameDevManager>("GameDevManager");
            var project = new GameProject { Name = "Aurora", Phase = DevPhase.Developing, EngineName = engine.Name, EngineGeneration = 1, EstimatedMonths = 8 };
            dev.Projects.Add(project);
            var popup = new GameDevPopup(game);
            popup.ShowProjectStatus(project);
            await Snap("project", game);
            popup.Close();
            dev.CompletedProjects.Add(new GameProject { Name = "Solstice", IsReleased = true });
            dev.CompletedProjects.Add(new GameProject { Name = "Equinox", IsReleased = true });
            menuUi.RenderPublishingCenter();
            await Snap("publishing", game);
            menuUi.Close();
            if (System.IO.Path.GetFileName(_folder) == "after")
                await (Task)GetType().GetMethod("U03Actions", PrivateInstance).Invoke(this, new object[] { game, engine, menuUi, project });
            GD.Print("U03 COMPLETE");
            _tree.Quit();
        }
        catch (Exception error) { GD.PushError("U03 FAILURE " + error); _tree.Quit(1); }
    }
    private static void Press(Node scope, string name)
    {
        if (scope.FindChild(name, true, false) is not BaseButton button)
            throw new InvalidOperationException($"Button {name} not found under {scope.Name}");
        button.EmitSignal(BaseButton.SignalName.Pressed);
    }

    private static void Call(Node scope, string method) => scope.GetType().GetMethod(method, PrivateInstance).Invoke(scope, null);

    private static void ClosePanels(GameManager game)
    {
        foreach (var panel in game.FindChildren("*", "Control", owned: false).OfType<DragPanel>().Reverse())
            if (GodotObject.IsInstanceValid(panel) && panel.Visible) panel.Hide();
    }

    private async Task Panel(GameManager game, string method, string view)
    {
        Call(game, method);
        await Snap(view, game);
    }

    private async Task<T> WaitFor<T>(Func<T> get, string description) where T : class
    {
        for (int i = 0; i < 300; i++)
        {
            if (get() is { } result) return result;
            await Frames(1);
        }
        throw new InvalidOperationException("Timed out waiting for " + description);
    }

    private async Task Frames(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(_tree, SceneTree.SignalName.ProcessFrame);
    }

    private async Task Snap(string screen, Node source)
    {
        await Frames(10);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        string path = System.IO.Path.Combine(_folder, $"{_language}-{screen}.png");
        var image = GetViewport().GetTexture().GetImage();
        var status = image.SavePng(path);
        GD.Print($"U03 SCREEN {_language} {screen} {image.GetWidth()}x{image.GetHeight()} {status} {Loc.CurrentLangCode}");
        if (status != Error.Ok) throw new InvalidOperationException(path);
    }
}
