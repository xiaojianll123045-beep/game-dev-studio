using Godot;

/// <summary>A scene-owned screening. Pausing the host holds its input, simulation and music at their current positions.</summary>
public partial class TravelEnding : CanvasLayer
{
    internal const string Group = "travel_ending_screening";
    private const string Art = "res://assets/endings/holiday";
    internal const float DurationSeconds = 32f;
    private static readonly float[] Cuts = { 0, 6, 12, 18, 25, DurationSeconds };
    private FilmFrame _frame;
    private Label _caption;
    private AudioStreamPlayer _score;
    private Control _previousFocus;
    private bool _wasPaused;
    private float _elapsed;
    private int _lastShot = -1;

    public static bool Show(Node parent)
    {
        if (!IsInstanceValid(parent) || !parent.IsInsideTree() || parent.IsQueuedForDeletion() || !RecordCollection.Complete) return false;
        if (EndingScreening.IsShowing(parent.GetTree())) return false;
        var frame = new FilmFrame {
            Name = "FilmFrame", TextureFilter = CanvasItem.TextureFilterEnum.Nearest, MouseFilter = Control.MouseFilterEnum.Ignore,
            StudioView = Texture(Art + "_studio_view.png"), StudioRoom = Texture(Art + "_studio_room.png"),
            StudioGlow = Texture(Art + "_studio_glow.png"), Coast = Texture(Art + "_coast.png"), Cabin = Texture(Art + "_cabin.png"),
            Beach = Texture(Art + "_beach.png"), Surf = Texture(Art + "_surf.png"), Walker = Texture(Art + "_beach_walk.png")
        };
        if (!frame.HasArtwork) {
            GD.PushWarning("Holiday film artwork is unavailable.");
            frame.Free();
            return false;
        }
        var film = new TravelEnding { Name = "TravelEnding", Layer = 200, ProcessMode = ProcessModeEnum.Always, _frame = frame };
        parent.AddChild(film);
        var game = parent as GameManager ?? parent.GetTree().CurrentScene as GameManager;
        if (game?.Endings is { } endings) endings.RecordViewed(VictoryManager.Travel, "");
        else
        {
            EndingAlbum.MarkViewed(VictoryManager.Travel, "");
            EndingAlbum.QueueSteamAchievements();
        }
        return true;
    }

    private static Texture2D Texture(string path) => ResourceLoader.Exists(path) ? GD.Load<Texture2D>(path) : null;

    public override void _Ready()
    {
        AddToGroup(Group);
        _previousFocus = GetViewport().GuiGetFocusOwner();
        _wasPaused = GetTree().Paused;
        GetTree().Paused = true;
        var screen = new ColorRect { Color = new Color("102028") };
        AddChild(screen);
        screen.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        screen.AddChild(_frame);
        _frame.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _frame.OffsetTop = 60;
        _frame.OffsetBottom = -62;
        _caption = RecordAlbumMenu.LabelFor("", 20, StudioMenuHome.Paper);
        _caption.HorizontalAlignment = HorizontalAlignment.Center;
        screen.AddChild(_caption);
        _caption.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
        _caption.OffsetTop = -60;
        var skip = MenuManager.SheetButton(RecordAlbumMenu.TextIn("跳过", "Skip"), false, QueueFree);
        skip.Name = "Skip";
        screen.AddChild(skip);
        skip.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopRight);
        skip.OffsetLeft = -110; skip.OffsetRight = -16; skip.OffsetTop = 10; skip.OffsetBottom = 50;
        skip.GrabFocus();

        _score = new AudioStreamPlayer { Name = "FilmScore", Stream = GD.Load<AudioStream>(RecordCollection.PathFor(RecordCollection.LastCollected.Length == 0 ? "casa_bossa_nova" : RecordCollection.LastCollected)) };
        AddChild(_score);
        UpdateShot();
        UpdateScore();
    }

    public override void _Process(double delta)
    {
        _elapsed += (float)delta;
        if (_elapsed >= DurationSeconds) { QueueFree(); return; }
        UpdateShot();
        UpdateScore();
    }

    private void UpdateShot()
    {
        int shot = 0;
        while (shot < Cuts.Length - 2 && _elapsed >= Cuts[shot + 1]) shot++;
        float age = _elapsed - Cuts[shot];
        float duration = Cuts[shot + 1] - Cuts[shot];
        float fade = Mathf.SmoothStep(0, .45f, age) * Mathf.SmoothStep(0, .55f, duration - age);
        _frame.Shot = shot;
        _frame.Age = age;
        _frame.Progress = Mathf.SmoothStep(0, 1, age / duration);
        _frame.Modulate = _caption.Modulate = new Color(1, 1, 1, fade);
        _frame.QueueRedraw();
        if (shot == _lastShot) return;
        _lastShot = shot;
        _caption.Text = shot switch {
            0 => RecordAlbumMenu.TextIn("最后一个版本存好了。车票就在键盘旁边。", "One last save. My ticket is by the keyboard."),
            1 => RecordAlbumMenu.TextIn("在这扇窗前坐了几年，今天总算赶得上早班车。", "After years at this window, today I can catch the early train."),
            2 => RecordAlbumMenu.TextIn("过了这一站，铁轨就贴着海走。", "Past this station, the tracks follow the sea."),
            3 => RecordAlbumMenu.TextIn("沙子灌进了鞋。索性脱下来，慢慢走。", "Sand in my shoes. I take them off and walk a little slower."),
            _ => RecordAlbumMenu.TextIn("潮水漫过最后一串脚印。今天，工作室放假。", "The tide reaches my last footprints. Today, the studio is closed.")
        };
    }

    private void UpdateScore()
    {
        if (!GlobalSettings.SoundEnabled || !GlobalSettings.MusicEnabled || GlobalSettings.MusicVolume <= 0)
        {
            if (_score.Playing) _score.Stop();
            return;
        }
        if (_score.Stream == null) return;
        float envelope = Mathf.Min(1, Mathf.Min(_elapsed + .01f, DurationSeconds - _elapsed));
        _score.VolumeDb = GlobalSettings.MusicVolume * .8f - 80f + Mathf.LinearToDb(envelope);
        if (!_score.Playing) _score.Play(_elapsed % (float)_score.Stream.GetLength());
    }

    public override void _Input(InputEvent input)
    {
        if (input is InputEventKey or InputEventJoypadButton)
        {
            if (input.IsActionPressed("ui_cancel") || input.IsActionPressed("ui_accept")) QueueFree();
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _ExitTree()
    {
        // Children (including the score) have left the tree before the host's music resumes.
        GetTree().Paused = _wasPaused;
        if (IsInstanceValid(_previousFocus) && _previousFocus.IsInsideTree() && _previousFocus.IsVisibleInTree())
            _previousFocus.GrabFocus();
    }

    private partial class FilmFrame : Control
    {
        public Texture2D StudioView, StudioRoom, StudioGlow, Coast, Cabin, Beach, Surf, Walker;
        public int Shot;
        public float Age, Progress;
        public bool HasArtwork => StudioView != null && StudioRoom != null && StudioGlow != null && Coast != null && Cabin != null && Beach != null && Surf != null && Walker != null;

        private static readonly Vector2 Canvas = new(480, 270);
        private static readonly int[] Phases = { 0, 1, 2, 1 };

        // Camera movement is quantized to source pixels. Animated strips share the camera of the painted layer they belong to.
        private static Rect2 Lens(float zoom, float x, float y)
        {
            Vector2 size = (Canvas * zoom).Round();
            return new Rect2(((Canvas - size) * new Vector2(x, y)).Round(), size);
        }

        private void DrawCel(Rect2 dest, Texture2D strip, Rect2 source, float interval)
        {
            int cell = Phases[(int)(Age / interval) % Phases.Length];
            DrawTextureRectRegion(strip, dest, new Rect2(source.Position + new Vector2(Canvas.X * cell, 0), source.Size));
        }

        public override void _Draw()
        {
            float scale = Mathf.Min(Size.X / Canvas.X, Size.Y / Canvas.Y);
            if (scale <= 0) return;
            Vector2 size = (Canvas * scale).Round();
            var bounds = new Rect2(((Size - size) / 2).Round(), size);
            switch (Shot) {
                case 0:
                case 1: {
                    bool wide = Shot == 0;
                    float zoom = wide ? .96f : .73f;
                    float focus = wide ? Mathf.Lerp(.2f, .5f, Progress) : Mathf.Lerp(.52f, .69f, Progress);
                    var room = Lens(zoom, focus, wide ? .75f : .18f);
                    var street = Lens(zoom, Mathf.Lerp(.52f, .48f, Progress), wide ? .72f : .20f);
                    DrawTextureRectRegion(StudioView, bounds, street);
                    DrawTextureRectRegion(StudioRoom, bounds, room);
                    DrawCel(bounds, StudioGlow, room, .64f);
                    break;
                }
                case 2: {
                    var landscape = Lens(.86f, Mathf.Lerp(.96f, .04f, Progress), .51f);
                    var seat = Lens(.86f, Mathf.Lerp(.41f, .52f, Progress), .55f);
                    DrawTextureRectRegion(Coast, bounds, landscape);
                    DrawTextureRectRegion(Cabin, bounds, seat);
                    break;
                }
                default: {
                    bool arrival = Shot == 3;
                    float zoom = arrival ? .84f : .97f;
                    float focus = arrival ? Mathf.Lerp(.08f, .78f, Progress) : Mathf.Lerp(.75f, .42f, Progress);
                    var sand = Lens(zoom, focus, arrival ? .74f : .60f);
                    DrawTextureRectRegion(Beach, bounds, sand);
                    DrawCel(bounds, Surf, sand, .40f);
                    if (!arrival) DrawTextureRectRegion(Walker, bounds, sand);
                    break;
                }
            }
        }
    }
}
