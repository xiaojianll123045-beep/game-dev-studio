#if DEBUG
using System.Linq;
using System.Threading.Tasks;
using Godot;

public partial class ResearchNetworkGui : ResearchNetworkCase
{
    private static Vector2 Point(Control c, Vector2 local) => c.GetGlobalTransformWithCanvas() * local;
    private void Motion(Vector2 p, Vector2 delta = default, MouseButtonMask mask = 0) =>
        GetViewport().PushInput(new InputEventMouseMotion { Position = p, GlobalPosition = p, Relative = delta, ButtonMask = mask }, true);
    private void Mouse(Vector2 p, MouseButton button, bool down) =>
        GetViewport().PushInput(new InputEventMouseButton { Position = p, GlobalPosition = p, ButtonIndex = button, Pressed = down, Factor = 1 }, true);
    private async Task Click(Vector2 p, MouseButton button = MouseButton.Left)
    {
        Motion(p); Mouse(p, button, true); Mouse(p, button, false);
        await Frames();
    }
    private Control Visible(string name)
    {
        var c = Find<Control>(name);
        Require(c != null && c.IsVisibleInTree() && c.Size.X > 0 && c.Size.Y > 0, "missing " + name);
        var bounds = new Rect2(Point(c, Vector2.Zero), Point(c, c.Size) - Point(c, Vector2.Zero));
        Require(GetViewport().GetVisibleRect().Grow(1).Encloses(bounds), $"{name} outside viewport: {bounds}");
        return c;
    }
    private async Task ButtonClick(string name)
    {
        var b = (Button)Visible(name);
        Require(!b.Disabled && !string.IsNullOrWhiteSpace(b.Text), "unusable " + name);
        await Click(Point(b, b.Size / 2));
    }
    private async Task Snapshot(string label)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var img = GetViewport().GetTexture().GetImage();
        Require(img.SavePng($"user://{label}-{Year}-{Language}.png") == Error.Ok, "capture " + label);
    }
    protected override async Task Run()
    {
        Require(DisplayServer.GetName() != "headless", "GUI requires display");
        var root = GetTree().Root;
        root.Mode = Window.ModeEnum.Windowed;
        root.Size = new(1280, 720);
        await Frames(8);
        Require(root.Size == new Vector2I(1280, 720), "window size " + root.Size);
        void CheckApps()
        {
            foreach (var app in new[] { "research", "software", "engine", "debt" }) Require(Game.EraShowsApp(app), "hidden " + app);
        }
        CheckApps();
        Game.RnOpenDev();
        await Frames(12);
        var launch = await WaitFor<Button>("DevelopmentNewProject");
        var menu = launch.GetParent().GetChildren().OfType<Button>().ToList();
        Require(menu.Any(b => b.Text == Loc.Tr("proj.develop_software") && !b.Disabled), "software hidden");
        var os = menu.Single(b => b.Text == Loc.Tr("industry.tab.os"));
        Require(!os.Disabled && os.IsVisibleInTree(), "OS hidden");
        os.EmitSignal(BaseButton.SignalName.Pressed);
        await Frames(10);
        Require((await WaitFor<Button>("IndustrySection_os")).IsVisibleInTree(), "OS did not open");
        GD.Print("FIRST OS opened before project, reference=" + (Find<OptionButton>("OsReferenceHardware")?.ItemCount ?? 0));
        foreach (var slot in new[] { "user://first.json", "user://second.json" })
        {
            Require(Game.ApplySaveSlot(slot, true) && Game.ApplySaveSlot(slot, false), "roundtrip " + slot);
            await Frames(10);
            Game.Paused = true;
            CheckApps();
            GD.Print("FIRST restored " + slot);
        }
        Game.RnDesktopIndustry();
        await Frames(8);
        var tab = await WaitFor<Button>("IndustrySection_os");
        Require(!tab.Disabled && tab.IsVisibleInTree(), "desktop OS inaccessible");
        tab.EmitSignal(BaseButton.SignalName.Pressed);
        await Frames(8);
        var desktopReference = await WaitFor<OptionButton>("OsReferenceHardware");
        Require(desktopReference.IsVisibleInTree() && desktopReference.ItemCount > 0, "desktop OS reference missing");
        GD.Print("FIRST desktop OS reference=" + desktopReference.ItemCount);
        Game.OpenInternetDesk();
        await Frames(5);
        Visible("InternetDesk"); Visible("InternetBoard");
        await Snapshot("overview");
        await ButtonClick("InternetOrders");
        Visible("InternetSubmit");
        await Snapshot("orders");
        Require(!((Button)Visible("InternetTree")).Disabled && !Find<Button>("InternetTechLocalNetworking").Disabled, "research hidden");
        Require(((Button)Visible("InternetSubmit")).Disabled, "missing LAN silently granted");
        Require(Game.GetNode<GameDevManager>("GameDevManager").Projects.Count == 0, "unexpected starter project");
        string initial = Game.IndustryWorldHash();
        await Frames(52);
        await ButtonClick("InternetTree");
        var canvas = await WaitFor<ResearchTreeCanvas>("ResearchTreeCanvas");
        await Frames(4);
        await Frames(20);
        if (Find<Button>("MutePageGuides") is { } mute && mute.IsVisibleInTree())
        {
            mute.EmitSignal(BaseButton.SignalName.Pressed);
            await Frames(8);
        }
        Visible("ResearchTreeCanvas"); Visible("ResearchTreeSearch");
        await ButtonClick("ResearchTreeFit");
        float zoom = canvas.Zoom;
        Vector2 center = Point(canvas, canvas.Size / 2);
        await Click(center, MouseButton.WheelUp);
        Require(canvas.Zoom > zoom, "zoom input ignored");
        var pan = canvas.Pan;
        var d = new Vector2(48, 31);
        Mouse(center, MouseButton.Middle, true);
        Motion(center + d, d, MouseButtonMask.Middle);
        Mouse(center + d, MouseButton.Middle, false);
        await Frames();
        Require(canvas.Pan.DistanceTo(pan) > 1, "pan input ignored");
        string target = Game.GetAppliedResearch().First(r => r.CanPrioritize && !r.Prioritized).Definition.Id;
        canvas.Locate("applied.net.web");
        await Frames();
        canvas.Fit();
        Require(canvas.SelectedId != target, "target already selected");
        await Frames(5);
        var focus = canvas.NodeBounds(target).GetCenter();
        Require(canvas.NodeBounds(target).HasArea(), "target filtered " + target);
        canvas.ScaleAt(focus, .95f / canvas.Zoom);
        await Frames(3);
        GD.Print($"RN PICK {target} {canvas.NodeBounds(target)} selected={canvas.SelectedId} zoom={canvas.Zoom}");
        await Snapshot("beforePick");
        await Click(Point(canvas, canvas.NodeBounds(target).GetCenter()));
        Require(canvas.SelectedId == target, "fit view failed to pick " + target + " got " + canvas.SelectedId);
        canvas.Locate(target);
        await Frames();
        var node = canvas.NodeBounds(target);
        Require(node.HasArea() && new Rect2(Vector2.Zero, canvas.Size).HasPoint(node.GetCenter()), "locate failed " + target);
        await Click(Point(canvas, node.GetCenter()));
        Require(canvas.SelectedId == target, "wrong picked node " + canvas.SelectedId);
        Visible("ResearchTreeDetails");
        canvas.GrabFocus();
        var oldZoom = canvas.Zoom;
        foreach (bool down in new[] { true, false }) GetViewport().PushInput(new InputEventKey { Keycode = Key.Home, Pressed = down }, true);
        await Frames();
        Require(canvas.Zoom < oldZoom && canvas.HasFocus(), "keyboard Home did not fit tree");
        await Snapshot("tree");
        Require(Game.IndustryWorldHash() == initial, "browsing changed simulation");
        await ButtonClick("ResearchTreeStart");
        Require(Game.GetAppliedResearch(target).Prioritized, "click did not prioritize " + target);
        await Snapshot("started");
        await ButtonClick("ResearchTreeCancel");
        Require(!Game.GetAppliedResearch(target).Prioritized, "cancel left priority");
        canvas.Locate("applied.net.web");
        await Frames();
        var link = GetTree().Root.FindChildren("ResearchTreeLink_*", "Button", true, false).OfType<Button>().First(b => b.IsVisibleInTree());
        var scroll = Find<ScrollContainer>("ResearchTreeDetails");
        scroll.EnsureControlVisible(link);
        await Frames();
        await Click(Point(link, link.Size / 2));
        Require(canvas.SelectedId != "applied.net.web", "link failed to change focus");
        await ButtonClick("ResearchTreeBack");
        Require(canvas.SelectedId == "applied.net.web", "back lost node");
        await ButtonClick("ResearchTreeInternet");
        await Frames(10);
        Require(GetTree().Root.FindChildren("InternetBoard", "Control", true, false).OfType<Control>().Any(c => c.IsVisibleInTree()), "no visible topology after return");
        await Snapshot("returned");
        await ButtonClick("InternetTree");
        await Frames(8);
        var orders = GetTree().Root.FindChildren("ResearchTreeOrders", "Button", true, false).OfType<Button>().Last(b => b.IsVisibleInTree());
        await Click(Point(orders, orders.Size / 2));
        await WaitFor<Control>("ResearchPortfolio");
        await Frames(5);
    }
}
public partial class GameManager { internal void RnOpenDev() => ShowDevCenterPanel();
    internal void RnDesktopIndustry()
    {
        var id = _files.Children("desktop").Single(id => Target(id) == "app:industry");
        if (!VisibleFile(id)) throw new System.Exception("hidden desktop industry link");
        OpenFile(id);
    } }
#endif
