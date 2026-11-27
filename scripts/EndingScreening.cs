using Godot;
using System.Linq;

public partial class GameManager
{
    private void ShowEndingAlbum()
    {
        Endings.CheckMilestones();
        var panel = MakePanel(Loc.Tr("ending.album"));
        panel.Name = "EndingAlbum";
        var scroll = AddScroll(panel);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        scroll.FollowFocus = true;
        var list = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 8);
        scroll.AddChild(list);
        list.AddChild(RecordAlbumMenu.LabelFor(Loc.Tr("ending.album_hint"), 15, DeskMuted));

        void AddAction(string title, System.Action action)
        {
            var button = Theme.CreateButton(title, () => { action(); ShowEndingAlbum(); });
            BusinessButtonColors(button, new Color("dce9df"), DeskInk);
            button.CustomMinimumSize = new(190, 37);
            button.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
            list.AddChild(button);
        }

        if (Endings.HasPendingTakeover)
        {
            list.AddChild(RecordAlbumMenu.LabelFor(Loc.TrF("ending.takeover_prompt", Endings.PendingTakeover), 15, DeskInk));
            AddAction(Loc.Tr("ending.keep_brand"), () => Endings.ResolveTakeover(true));
            AddAction(Loc.Tr("ending.absorb_brand"), () => Endings.ResolveTakeover(false));
        }
        if (Endings.CanYieldSpeech)
            AddAction(Loc.TrF("ending.hand_over_mic", Endings.WinningPartner), Endings.YieldSpeech);
        foreach (var engine in Endings.ResearchCandidates.Where(engine => engine.BizModel != EngineBizModel.OpenSource))
            AddAction(Loc.TrF("ending.publish_engine", engine.Name), () => Endings.PublishResearch(engine));

        foreach (var ending in VictoryManager.Endings)
        {
            bool ready = Endings.Ready(ending);
            bool hidden = ending.Hidden && !ready;
            var card = new PanelContainer();
            card.AddThemeStyleboxOverride("panel", BusinessSurface(DeskPaper, 14, 8, 6));
            list.AddChild(card);
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 16);
            card.AddChild(row);
            var description = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            row.AddChild(description);
            description.AddChild(RecordAlbumMenu.LabelFor(hidden ? Loc.Tr("ending.secret") : ending.Title, 18, DeskInk));
            var subtitle = RecordAlbumMenu.LabelFor(hidden ? Loc.Tr("ending.secret_hint") : ending.Description, 14, DeskMuted);
            subtitle.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            description.AddChild(subtitle);
            var status = Endings.Status(ending.Id);
            if (!ready && status.Length > 0)
                description.AddChild(RecordAlbumMenu.LabelFor(status, 13, DeskTeal));

            string ButtonText() => Loc.Tr(!ready ? "ending.locked" : EndingAlbum.Viewed(ending.Id) ? "ending.replay" : "ending.watch");
            Button watch = null;
            watch = Theme.CreateButton(ButtonText(), () => {
                if (Endings.View(ending)) watch.Text = ButtonText();
            });
            watch.Name = ending.Id;
            watch.Disabled = !ready;
            watch.CustomMinimumSize = new(138, 38);
            watch.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
            BusinessButtonColors(watch, ready ? DeskTeal : new Color("dce9df"), ready ? DeskPaper : DeskInk);
            row.AddChild(watch);
        }
    }
}

public partial class EndingScreening : CanvasLayer
{
    internal const string Group = "studio_ending_screening";
    private const double Runtime = 14;
    private EndingDefinition _ending;
    private string _detail;
    private bool _wasPaused;
    private Control _previousFocus;
    private PixelFrame _art;
    private ProgressBar _progress;
    private double _elapsed;

    internal static bool IsShowing(SceneTree tree) => tree.GetFirstNodeInGroup(Group) != null || tree.GetFirstNodeInGroup(TravelEnding.Group) != null;

    internal static bool TryShow(GameManager game, EndingDefinition ending, string detail)
    {
        if (IsShowing(game.GetTree())) return false;
        var screening = new EndingScreening { Name = "EndingScreening", Layer = 200, _ending = ending, _detail = detail,
            ProcessMode = ProcessModeEnum.Always };
        game.AddChild(screening);
        game.Endings.RecordViewed(ending.Id, detail);
        return true;
    }

    public override void _Ready()
    {
        AddToGroup(Group);
        _previousFocus = GetViewport().GuiGetFocusOwner();
        _wasPaused = GetTree().Paused;
        GetTree().Paused = true;
        var screen = new ColorRect { Color = new Color("0c1822"), MouseFilter = Control.MouseFilterEnum.Stop };
        AddChild(screen);
        screen.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var inset = new MarginContainer();
        screen.AddChild(inset);
        inset.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        inset.OffsetLeft = 36; inset.OffsetRight = -36;
        inset.OffsetTop = 18; inset.OffsetBottom = -20;
        var column = new VBoxContainer();
        column.AddThemeConstantOverride("separation", 10);
        inset.AddChild(column);
        var header = new HBoxContainer();
        column.AddChild(header);
        var title = RecordAlbumMenu.LabelFor(_ending.Title, 26, new Color("f4ecdb"));
        title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        header.AddChild(title);
        var exit = MenuManager.SheetButton(Loc.Tr("ending.continue"), true, QueueFree);
        exit.Name = "Skip";
        exit.CustomMinimumSize = new(150, 38);
        header.AddChild(exit);
        // Render pixels at their design resolution so foreground props and perspective lines
        // are clipped to the film frame, even when the player uses a wide monitor.
        var film = new SubViewport
        {
            Size = new(PixelFrame.Width, PixelFrame.Height), Disable3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
        };
        var filmSurface = new TextureRect
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill, Texture = film.GetTexture(),
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        column.AddChild(filmSurface);
        filmSurface.AddChild(film);
        _art = new PixelFrame { EndingId = _ending.Id, MouseFilter = Control.MouseFilterEnum.Ignore };
        film.AddChild(_art);
        _art.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var caption = RecordAlbumMenu.LabelFor(_ending.Scene, 18, new Color("dfebea"));
        caption.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        caption.HorizontalAlignment = HorizontalAlignment.Center;
        column.AddChild(caption);
        if (!string.IsNullOrEmpty(_detail))
        {
            var detail = RecordAlbumMenu.LabelFor(_detail, 14, new Color("91b6b7"));
            detail.HorizontalAlignment = HorizontalAlignment.Center;
            detail.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            detail.TooltipText = _detail;
            column.AddChild(detail);
        }
        _progress = new ProgressBar { MaxValue = Runtime, ShowPercentage = false, CustomMinimumSize = new(0, 3),
            MouseFilter = Control.MouseFilterEnum.Ignore };
        Theme.ApplyProgressBar(_progress, new Color("5baba2"), new Color("263d47"), 1);
        column.AddChild(_progress);
        exit.GrabFocus();
    }

    public override void _Process(double delta)
    {
        _elapsed += delta;
        if (_elapsed >= Runtime) { QueueFree(); return; }
        _progress.Value = _elapsed;
        _art.Age = _elapsed;
        _art.QueueRedraw();
    }

    public override void _Input(InputEvent input)
    {
        if (input is not (InputEventKey or InputEventJoypadButton)) return;
        if (input.IsActionPressed("ui_cancel") || input.IsActionPressed("ui_accept")) QueueFree();
        GetViewport().SetInputAsHandled();
    }

    public override void _ExitTree()
    {
        GetTree().Paused = _wasPaused;
        if (IsInstanceValid(_previousFocus) && _previousFocus.IsInsideTree() && _previousFocus.IsVisibleInTree())
            _previousFocus.GrabFocus();
    }
}
