using System;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;

public partial class U06Window : Node
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private SceneTree _tree;
    private string _folder;
    private string _language;

    public override async void _Ready()
    {
        _tree = GetTree();
        _tree.CreateTimer(70).Timeout += () => _tree.Quit(2);
        try
        {
            var args = OS.GetCmdlineUserArgs();
            if (args.Length != 3) throw new ArgumentException("Pass language, screenshot folder, and isolated user directory.");
            (_language, _folder) = (args[0], args[1]);
            var userDir = System.IO.Path.GetFullPath(OS.GetUserDataDir());
            var allowed = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(args[2]));
            GD.Print($"U06 USERDIR {userDir}");
            if (!userDir.StartsWith(allowed + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("User data directory is not isolated.");

            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = Array.IndexOf(Loc.LangNames, _language);
            if (GlobalSettings.Language < 0) throw new ArgumentException(_language);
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
            
            
            
            
            
            Press(menu, "Play");
            var game = await WaitFor(() => _tree.CurrentScene as GameManager, "Career scene");
            var opening = await WaitFor(() => game.FindChild("CareerOpening", true, false) as ConfirmationDialog, "CareerOpening");
            
            opening.GetOkButton().EmitSignal(BaseButton.SignalName.Pressed);
            var founder = await WaitFor(() => game.FindChild("FounderStart", true, false) as Button, "FounderStart");
            
            founder.EmitSignal(BaseButton.SignalName.Pressed);
            await Frames(4);
            if (game.FindChild("FounderUnusedPointsConfirm", true, false) is ConfirmationDialog confirm && confirm.Visible)
                confirm.GetOkButton().EmitSignal(BaseButton.SignalName.Pressed);
            await WaitFor(() => game.FindChild("OpenOfficeBuilder", true, false), "Office HUD");
            game.SetStudioClockPaused(true);
            
            var hardware = (IndustryHardwareState)typeof(GameManager).GetProperty("Hardware", PrivateInstance | BindingFlags.Public).GetValue(game);
            var model = new IndustryHardwareProduct { Id = 71, Name = "Atlas 16", Blueprint = new() { Binning = true, Price = 400 }, Inventory = 80 };
            hardware.Products.Add(model);
            hardware.Draft.Form = IndustryDevice.Peripheral;
            var layer = new CanvasLayer { Layer = 100 }; AddChild(layer);
            var background = new ColorRect { Color = new Color("172029") }; layer.AddChild(background);
            background.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            var scroll = new ScrollContainer { Position = new(40, 24), Size = new(1200, 672), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled }; layer.AddChild(scroll);
            var body = WorkspaceUi.Stack(); body.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill; scroll.AddChild(body);
            foreach (var (view, method, args2) in new (string,string,object[])[] {
                ("research", "BuildHardwareResearchProjects", new object[]{body, (Action)(()=>{})}),
                ("binning", "EngineeringCutLedger", new object[]{body,model}),
                ("supply", "EngineeringSupply", new object[]{body}) }) {
                WorkspaceUi.Clear(body);
                typeof(GameManager).GetMethod(method, PrivateInstance).Invoke(game,args2);
                await Snap(view,body);
            }
            GD.Print($"U06 COMPLETE {_language}");
            _tree.Quit();
        }
        catch (Exception error)
        {
            GD.PushError("U06 FAILURE " + error);
            _tree.Quit(1);
        }
    }

    private void PriceContract()
    {
        var parser = typeof(GameManager).GetMethod("TryPricingNumber", BindingFlags.Static | BindingFlags.NonPublic);
        foreach (string input in new[] { "12,50", "12.50" })
        {
            object[] args = { input, 0.0 };
            var ok = parser.Invoke(null, args);
            GD.Print($"U06 PRICE lang={Loc.CurrentLangCode} culture={CultureInfo.CurrentCulture.Name} input={input} ok={ok} parsed={args[1]}");
        }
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
        GD.Print($"U06 SCREEN {_language} {screen} {image.GetWidth()}x{image.GetHeight()} {status} {Loc.CurrentLangCode}");
        if (status != Error.Ok) throw new InvalidOperationException(path);
        foreach (var label in source.FindChildren("*", "Label", owned: false).OfType<Label>())
        {
            if (!label.IsVisibleInTree() || string.IsNullOrWhiteSpace(label.Text)) continue;
            int line = label.GetLineCount();
            int visible = label.GetVisibleLineCount();
            if (line > visible)
                GD.Print($"U06 CLIP {_language} {screen} {label.Name} {visible}/{line} {label.GetGlobalRect()} {label.Text.Replace('\n', ' ')}");
            if (label.Text is "Disparado" || System.Text.RegularExpressions.Regex.IsMatch(label.Text, @"\{\d+(:[^}]*)?\}"))
                GD.Print($"U06 TOKEN {_language} {screen} {label.Name} {label.Text}");
        }
    }
}
