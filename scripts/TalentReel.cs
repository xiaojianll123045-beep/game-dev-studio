using Godot;
using System;
using System.Collections.Generic;

/// <summary>A film reader for a selected candidate. Removing or closing the host cancels its UI callback.</summary>
public partial class TalentReel : Control
{
    internal const int FirstSlot = 0, WinnerSlot = 31;
    private const float SpinSeconds = 4.15f, HoldSeconds = 0.65f;
    private const float SkipHoldSeconds = 0.24f;
    internal static readonly Color Foil = new("95f5df");
    private const int FrameHeight = 256, CardY = 57, CardHeight = 152;
    internal static readonly Color Shell = new("172e32"), Rail = new("091e22"), Brass = new("ffd188"),
        Paper = new("f4f0e4"), Ink = new("213335"), Muted = new("a2b7ae"), Perforation = new("395148");
    private static readonly Color[] Grade = { new("a7bbb0"), new("9bc9b7"), new("80b8eb"), new("C5A1EF"), new("F4C275"), new("F6A592") };
    private static readonly string[] ZhRoles = { "程序开发", "视觉美术", "声音设计", "网络工程", "人工智能", "游戏策划" };
    private static readonly string[] EnRoles = { "Programming", "Visual art", "Sound design", "Networking", "AI engineering", "Game design" };
    private static readonly string[] ZhNames = { "白榆", "陈青野", "林照", "贺云帆", "许闻溪", "江晚", "叶舒", "顾星遥", "何墨", "周柏川", "沈鹿", "苏弦", "陆桥", "乔深", "夏岚", "唐雨禾", "冯微", "彭一宁", "方越", "姚未央", "罗米", "钟默", "简澄" };
    private static readonly string[] EnNames = { "Kit Mercer", "Ada Bell", "Iris Lin", "Jules Lane", "Nora Kwan", "Ren Alder", "Owen Park", "Mika Sol", "Ray Chen", "Noa Hale", "Alex Wu", "Emi Moss", "Robin Lee", "Ari Vale", "Pia Cruz", "Bea Lake", "Sam Reed", "Eva Cho", "Lou Ash", "Theo Hart", "Remy Cole", "Max Yun", "Cleo Fox" };

    internal readonly record struct Profile(string Name, int Role, int Rank, uint Portrait, bool IsZero = false, int PayBand = 0);
    private Profile _hire;
    private Action _onRevealed;
    private float _elapsed, _position = FirstSlot, _tickCooldown, _pitch;
    private bool _locked, _finished, _wasVisible, _locatedInScroll;
    private int _lastSlot = FirstSlot;
    private Label _heading, _status;
    private Film _strip;
    private Button _skip;
    private AudioStreamPlayer _tick, _latch;
    private Window _window;

    /// <summary>Add the animation on the main thread. Natural completion and Skip call onRevealed once while the host is open.</summary>
    public static void Play(VBoxContainer parent, Employee winner, Action onRevealed)
    {
        if (!IsInstanceValid(parent) || parent.IsQueuedForDeletion() || winner == null) return;
        var reel = new TalentReel {
            Name = "TalentReel", _hire = Snapshot(winner), _onRevealed = onRevealed,
            CustomMinimumSize = new Vector2(0, FrameHeight), SizeFlagsHorizontal = SizeFlags.ExpandFill,
            ClipContents = true, MouseFilter = MouseFilterEnum.Ignore, ProcessMode = ProcessModeEnum.Always
        };
        parent.AddChild(reel);
    }

    internal static string Text(string zh, string en) => Loc.CurrentLang == 0 ? zh : en;

    internal static Profile Snapshot(Employee winner)
    {
        int role = (int)winner.Profession;
        string name = string.IsNullOrWhiteSpace(winner.Name) ? Text("候选人", "Candidate") : winner.Name;
        uint seed = (uint)winner.Id;
        foreach (char c in name) seed = unchecked(seed * 16777619u ^ c);
        return new(name, role, Math.Clamp(winner.TalentRank, 0, 4), Mix(seed), winner.IsZeroTalent, winner.MatchedPayRank);
    }

    private static uint Mix(uint n)
    {
        unchecked { n ^= n >> 16; n *= 0x7feb352d; n ^= n >> 15; n *= 0x846ca68b; return n ^ (n >> 16); }
    }

    // Only display data: no employee generation, IDs, or use of the game's random stream.
    private static Profile At(Profile hire, int slot)
    {
        if (slot == WinnerSlot) return hire;
        uint seed = Mix(unchecked((uint)slot + hire.Portrait));
        var names = Loc.CurrentLang == 0 ? ZhNames : EnNames;
        int index = Mathf.PosMod(slot * 7 + (int)(hire.Portrait % 101), names.Length);
        if (names[index] == hire.Name) index = (index + 1) % names.Length;
        int rank = EmployeeManager.TalentRankAt((int)(seed % EmployeeManager.TalentRankDenominator), 0);
        return new(names[index], (int)((seed >> 8) % 6), rank, seed);
    }

    public override void _Ready()
    {
        _strip = new Film(_hire);
        AddChild(_strip);
        _heading = Caption(this, "Heading", 19, Paper);
        _heading.Text = Text("人才检索台", "Talent scanner");
        _status = Caption(this, "Status", 14, Muted);
        _status.Text = Text("正在翻阅档案…", "Reading profiles…");
        _skip = new Button { Name = "Skip", Text = Text("跳过", "Skip"), FocusMode = FocusModeEnum.All, MouseDefaultCursorShape = CursorShape.PointingHand };
        AddChild(_skip);
        global::Theme.ApplyButton(_skip, new Color("e8e8d8"), new Color("81978c"), 4);
        _skip.AddThemeStyleboxOverride("focus", global::Theme.Panel(Colors.Transparent, Brass, 4, 2));
        _skip.AddThemeFontSizeOverride("font_size", 14);
        _skip.Pressed += Skip;
        _tick = Sound(this, "Tick", "rollover1.wav");
        _latch = Sound(this, "Latch", "switch6.wav");
        _window = GetWindow();
        if (_window == GetTree().Root) _window = null;
        if (_window != null) _window.VisibilityChanged += CheckVisibility;
        VisibilityChanged += CheckVisibility;
        Resized += Layout;
        CheckVisibility();
        Layout();
    }

    internal static Label Caption(Control parent, string nodeName, int size, Color color)
    {
        var label = new Label { Name = nodeName, MouseFilter = MouseFilterEnum.Ignore, ClipText = true,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, VerticalAlignment = VerticalAlignment.Center };
        global::Theme.ApplyLabel(label, size, color);
        parent.AddChild(label);
        return label;
    }

    internal static AudioStreamPlayer Sound(Node owner, string nodeName, string file)
    {
        string path = "res://assets/sounds/" + file;
        var player = new AudioStreamPlayer { Name = nodeName, MaxPolyphony = 1 };
        player.Stream = ModAssetOverride.Load<AudioStream>(path);
        owner.AddChild(player);
        return player;
    }

    internal static void Cue(AudioStreamPlayer player, float attenuation, float pitch)
    {
        if (!GlobalSettings.SoundEnabled || GlobalSettings.SoundVolume <= 0 || player.Stream == null) return;
        player.VolumeDb = Math.Clamp(GlobalSettings.SoundVolume, 0, 100) * 0.8f - 80f - attenuation;
        player.PitchScale = pitch;
        player.Play();
    }

    private void Layout()
    {
        float w = Size.X;
        _pitch = Mathf.Clamp(Mathf.Round(w * 0.26f), 123, 166);
        _strip.Position = new Vector2(2, CardY - 3);
        _strip.Size = new Vector2(Math.Max(0, w - 4), CardHeight + 6);
        Place(_heading, 43, 3, Math.Max(0, w - 127), 38);
        Place(_skip, Math.Max(2, w - 75), 8, Math.Min(w, 63), 28);
        Place(_status, 32, 218, Math.Max(0, w - (w >= 300 ? 145 : 44)), 32);
        MoveFilm();
    }

    internal static void Place(Control control, float x, float y, float w, float h)
    {
        control.Position = new Vector2(x, y);
        control.Size = new Vector2(w, h);
    }

    private void MoveFilm()
    {
        _strip.Present(_position, _locked, _pitch);
        QueueRedraw();
    }

    public override void _Process(double delta)
    {
        if (_finished || !_wasVisible || !IsVisibleInTree()) return;
        if (!_locatedInScroll && Size.X > 1 && _elapsed > 0) {
            // The hire button can be at the foot of a scrolled page. Bring its new reel into view once,
            // after container sorting, then leave the player in control of scrolling.
            _locatedInScroll = true;
            for (Node p = GetParent(); p != null; p = p.GetParent()) {
                if (p is not ScrollContainer scroll) continue;
                scroll.EnsureControlVisible(this);
                break;
            }
        }
        float dt = (float)delta;
        _elapsed += dt;
        if (!_locked) {
            float t = Mathf.Clamp(_elapsed / SpinSeconds, 0, 1);
            // Position is measured in card pitches so resizing cannot change which card wins.
            _position = Mathf.Lerp(FirstSlot, WinnerSlot, 1f - Mathf.Pow(1f - t, 2.65f));
            _tickCooldown -= dt;
            int slot = Mathf.FloorToInt(_position + 0.5f);
            if (slot != _lastSlot && _tickCooldown <= 0 && t < 1) {
                Cue(_tick, 13, 1.18f - t * 0.32f);
                _tickCooldown = 0.09f;
            }
            _lastSlot = slot;
            if (t >= 1) Lock();
            MoveFilm();
        }
        if (!GlobalSettings.SoundEnabled || GlobalSettings.SoundVolume <= 0) { _tick.Stop(); _latch.Stop(); }
        if (_elapsed >= SpinSeconds + HoldSeconds) Finish();
    }

    private void Skip()
    {
        if (_finished || !HostOpen()) return;
        Lock();
        _elapsed = Math.Max(_elapsed, SpinSeconds + HoldSeconds - SkipHoldSeconds);
        MoveFilm();
    }

    private void Lock()
    {
        if (_locked) return;
        _locked = true;
        _position = WinnerSlot;
        _tick.Stop();
        Cue(_latch, 8, 0.96f);
        _skip.Hide();
        _status.Text = (_hire.IsZero ? Text("专属档案已解锁 · ", "Exclusive file unlocked · ") : Text("档案已锁定 · ", "Profile locked · ")) + _hire.Name;
        _status.AddThemeColorOverride("font_color", _hire.IsZero ? Foil : Brass);
    }

    private bool HostOpen()
    {
        if (!IsInsideTree() || !IsVisibleInTree() || (_window != null && !_window.Visible)) return false;
        for (Node n = this; n != null; n = n.GetParent())
            if (n.IsQueuedForDeletion()) return false;
        return true;
    }

    private void Finish()
    {
        if (_finished || !HostOpen()) return;
        _finished = true;
        SetProcess(false);
        var callback = _onRevealed;
        _onRevealed = null;
        callback?.Invoke(); // May remove the entire host synchronously.
    }

    private void CheckVisibility()
    {
        if (!IsInsideTree()) return;
        if (IsVisibleInTree() && (_window == null || _window.Visible)) { _wasVisible = true; return; }
        if (!_wasVisible || _finished) return;
        _finished = true;
        _onRevealed = null;
        SetProcess(false);
        _tick.Stop();
        _latch.Stop();
        QueueFree();
    }

    public override void _ExitTree()
    {
        if (IsInstanceValid(_window)) _window.VisibilityChanged -= CheckVisibility;
        _onRevealed = null;
        _finished = true;
        SetProcess(false);
    }

    public override void _Draw()
    {
        float w = Size.X, c = w / 2;
        DrawRect(new Rect2(0, 0, w, FrameHeight), Shell);
        DrawRect(new Rect2(0, 43, w, 175), Rail);
        DrawRect(new Rect2(0, 0, w, FrameHeight), new Color("425951"), false, 2);
        // Film transport: sprockets on the fixed gate, two jaws clear of the portrait and name.
        for (int x = 8; x < w; x += 19) {
            DrawRect(new Rect2(x, 48, 7, 3), Perforation);
            DrawRect(new Rect2(x, 213, 7, 2), Perforation);
        }
        DrawRect(new Rect2(c - 16, 43, 32, 3), Brass);
        DrawColoredPolygon(new[] { new Vector2(c - 8, 45), new Vector2(c + 8, 45), new Vector2(c, 56) }, Brass);
        DrawColoredPolygon(new[] { new Vector2(c - 7, 218), new Vector2(c + 7, 218), new Vector2(c, 210) }, Brass);
        if (_locked) DrawRect(new Rect2(c - (_pitch - 10) / 2 - 2, CardY - 2, _pitch - 6, CardHeight + 4), _hire.IsZero ? Foil : Brass, false, 2);
        // Small folder mark, with offset leaves rather than a font-dependent icon.
        DrawRect(new Rect2(13, 14, 7, 3), Brass);
        DrawRect(new Rect2(13, 17, 20, 13), Brass);
        DrawRect(new Rect2(17, 21, 12, 2), Shell);
        DrawCircle(new Vector2(17, 234), 4, _locked ? Brass : Muted);
        if (w >= 300) {
            float progress = _locked ? 1 : Mathf.Clamp(_elapsed / SpinSeconds, 0, 1);
            for (int i = 0; i < 12; i++) DrawRect(new Rect2(w - 97 + i * 7, 231, 4, 7), i < 12 * progress ? Brass : new Color("415850"));
        }
    }

    // A recycled strip shared by both readers. Distances are in card pitches, independent of viewport size.
    internal partial class Film : Control
    {
        private readonly List<Face> _faces = new();
        private readonly Profile _hire;
        private readonly bool _compact;
        private int _count;

        public Film() { }
        internal Film(Profile hire, bool compact = false)
        {
            _hire = hire;
            _compact = compact;
            Name = "Film";
            MouseFilter = MouseFilterEnum.Ignore;
            ClipContents = true;
        }

        internal void Present(float position, bool locked, float pitch)
        {
            int count = 2 * Mathf.CeilToInt(Size.X / (2 * pitch)) + 3;
            if (count != _count) {
                while (_faces.Count < count) {
                    var face = new Face { Compact = _compact, MouseFilter = MouseFilterEnum.Ignore };
                    AddChild(face);
                    _faces.Add(face);
                }
                for (int i = 0; i < _faces.Count; i++) _faces[i].Visible = i < count;
                _count = count;
            }
            int first = Mathf.FloorToInt(position) - count / 2;
            float width = pitch - (_compact ? 7 : 10);
            for (int i = 0; i < count; i++) {
                int slot = first + i;
                var face = _faces[Mathf.PosMod(slot, count)];
                if (face.Slot != slot) face.Bind(slot, At(_hire, slot));
                face.SetExclusive(locked && slot == WinnerSlot && _hire.IsZero);
                face.SetWidth(width);
                face.Position = new Vector2(Mathf.Round(Size.X / 2 + (slot - position) * pitch - width / 2), _compact ? 0 : 3);
                face.Modulate = locked && slot != WinnerSlot ? new Color(.68f, .73f, .71f) : Colors.White;
            }
        }
    }

    // Godot caches the canvas commands for each face. Moving cards changes transforms only.
    private partial class Face : Control
    {
        internal int Slot { get; private set; } = int.MinValue;
        private Profile _data;
        internal bool Compact { get; init; }
        private Label _name, _role, _seal, _rank;
        private Texture2D _paySeal;
        private Label _payLabel;
        private const int ArtHeight = 95;
        private static readonly Color[] Skin = { new("efbd95"), new("d79970"), new("b87857"), new("f2c6ab"), new("a6664d") };
        private static readonly Color[] Hair = { new("493735"), new("303940"), new("9c5436"), new("73665b"), new("4f3846"), new("be9057") };
        private static readonly Color[] Jackets = { new("496e9b"), new("984c46"), new("447766"), new("af793b"), new("785887"), new("377685"), new("817242"), new("8b5777") };

        public override void _Ready()
        {
            _name = Caption(this, "EmployeeName", Compact ? 15 : 18, Ink);
            _role = Caption(this, "Specialty", Compact ? 11 : 13, new Color("495d5b"));
            _seal = Caption(this, "ZeroSeal", 12, Foil);
            _seal.Text = Text("零号", "ZERO");
            Place(_seal, 18, 2, 38, 19);
            if (Compact) {
                _rank = Caption(this, "RankCode", 11, Ink);
                _rank.HorizontalAlignment = HorizontalAlignment.Center;
                Place(_seal, 1, 0, 35, 16);
                _seal.HorizontalAlignment = HorizontalAlignment.Center;
            }
            if (!Compact) {
                _payLabel = Caption(this, "PayBand", 12, Paper);
                _payLabel.Hide();
            }
            _seal.Hide();
        }

        internal void Bind(int slot, Profile data)
        {
            Slot = slot;
            _data = data;
            _name.Text = data.Name;
            if (Compact) _rank.Text = Employee.TalentRankCode(data.Rank);
            if (!Compact && data.PayBand > 0) _paySeal ??= GD.Load<Texture2D>(GameManager.PayBadgeArt);
            _role.Text = (Loc.CurrentLang == 0 ? ZhRoles : EnRoles)[data.Role];
            if (Compact) {
                if (data.PayBand > 0) _role.Text = Employee.MatchedPayLabel(data.PayBand);
                LayoutCompactLabels(Size.X);
            } else {
                _payLabel.Visible = data.PayBand > 0;
                if (_payLabel.Visible) _payLabel.Text = Employee.MatchedPayLabel(data.PayBand);
            }
            QueueRedraw();
        }

        internal void SetExclusive(bool exclusive)
        {
            if (_seal.Visible == exclusive) return;
            _seal.Visible = exclusive;
            QueueRedraw();
        }

        private void LayoutCompactLabels(float w)
        {
            bool tagged = _data.PayBand > 0;
            Place(_rank, tagged ? 4 : 42, 20, 29, 17);
            float x = tagged ? 43 : 74;
            Place(_role, x, 19, Math.Max(0, w - x - 3), 19);
        }

        internal void SetWidth(float w)
        {
            if (Size.X == w) return;
            if (Compact) {
                Size = new Vector2(w, 40);
                Place(_name, 43, 0, w - 47, 20);
                LayoutCompactLabels(w);
                QueueRedraw();
                return;
            }
            Size = new Vector2(w, CardHeight);
            Place(_payLabel, 27, ArtHeight - 20, w - 30, 20);
            Place(_name, 11, 97, w - 20, 25);
            Place(_role, 11, 122, w - 19, 21);
            QueueRedraw();
        }

        public override void _Draw()
        {
            float w = Size.X;
            if (w <= 0 || Slot == int.MinValue) return;
            var dye = _seal.Visible ? Foil : Grade[_data.Rank];
            if (Compact) {
                DrawRect(new Rect2(0, 0, w, 40), Paper);
                DrawRect(new Rect2(0, 0, 37, 40), dye);
                Portrait(new Vector2(0, 5), _data.Portrait, 1.25f);
                if (_seal.Visible) DrawRect(new Rect2(0, 0, 37, 16), Rail);
                if (_rank.Text.Length > 0) DrawRect(new Rect2(_rank.Position.X, 22, 29, 14), Grade[_data.Rank]);
                DrawRect(new Rect2(0, 38, w, 2), dye);
                return;
            }
            DrawRect(new Rect2(0, 0, w, CardHeight), Paper);
            DrawRect(new Rect2(0, 0, w, ArtHeight), dye);
            DrawColoredPolygon(new[] { new Vector2(w * 0.42f, ArtHeight), new Vector2(w * 0.82f, 0), new Vector2(w, 0), new Vector2(w, ArtHeight) }, dye.Lerp(Ink, 0.14f));
            var print = dye.Lerp(Ink, 0.28f);
            for (int j = 0; j < 4; j++)
                for (int i = 0; i < 5 - j; i++) DrawRect(new Rect2(7 + i * 5, ArtHeight - 8 - j * 5, 2, 2), print);
            Portrait(new Vector2(Mathf.Floor(w / 2) - 37, ArtHeight - 84), _data.Portrait);
            if (_data.PayBand > 0) {
                DrawRect(new Rect2(0, ArtHeight - 21, w, 21), Rail);
                DrawTextureRect(_paySeal, new Rect2(4, ArtHeight - 21, 21, 21), false);
            }
            if (_seal.Visible) {
                DrawColoredPolygon(new[] { Vector2.Zero, new Vector2(59, 0), new Vector2(50, 22), new Vector2(0, 22) }, Rail);
                DrawArc(new Vector2(10, 11), 4, 0, Mathf.Tau, 16, Foil, 1.5f, true);
                DrawLine(new Vector2(6, 16), new Vector2(14, 6), Foil, 1.5f, true);
            }
            DrawString(GetThemeDefaultFont(), new Vector2(_seal.Visible ? w - 41 : 8, 16), Employee.TalentRankCode(_data.Rank), HorizontalAlignment.Left, -1, 12, Ink);
            for (int i = 0; i < 4; i++) DrawRect(new Rect2(w - 9, 8 + i * 5, 4, 3), i < _data.Rank ? Ink : print);
            DrawRect(new Rect2(0, ArtHeight, w, 1), Ink);
            DrawRect(new Rect2(0, CardHeight - 4, w, 4), dye);
        }

        // A three-quarter pixel bust printed from an employee-specific palette and silhouette.
        private void Portrait(Vector2 origin, uint seed, float pixel = 3)
        {
            void Stamp(float x, float y, int w, int h, Color color) =>
                DrawRect(new Rect2(origin + new Vector2(x, y) * pixel, new Vector2(w * pixel, h * pixel)), color);
            var skin = Skin[seed % (uint)Skin.Length];
            var hair = Hair[(seed >> 5) % (uint)Hair.Length];
            var coat = Jackets[(seed >> 12) % (uint)Jackets.Length];
            var shade = skin.Darkened(.22f);
            var rim = hair.Darkened(.27f);
            var seam = coat.Darkened(.30f);
            int style = (int)((seed >> 17) % 5);
            // Behind the head: bob, tied knot, or long braid.
            if (style is 1 or 2) {
                Stamp(5, 7, 12, 12, rim); Stamp(4, 11, 3, 9, hair);
                if (style == 2) { Stamp(2, 3, 5, 5, rim); Stamp(3, 2, 3, 2, hair); }
            }
            if (style == 4) { Stamp(4, 10, 4, 10, rim); Stamp(3, 18, 4, 4, hair); }
            // Jaw, cheek light, nose and ear.
            Stamp(8, 4, 10, 2, rim); Stamp(7, 6, 13, 9, rim); Stamp(8, 9, 12, 7, shade);
            Stamp(10, 6, 9, 9, skin); Stamp(12, 14, 7, 4, skin); Stamp(11, 17, 7, 2, shade);
            Stamp(7, 11, 3, 4, skin); Stamp(7, 12, 2, 2, shade); Stamp(17, 12, 3, 2, skin);
            Stamp(17, 14, 2, 1, shade); Stamp(15, 16, 3, 1, new Color("a46455"));
            Stamp(11, 18, 5, 4, shade); Stamp(13, 19, 3, 3, skin);
            // Swept highlights, curl, fringe, or a peaked cap.
            Stamp(7, 5, 3, 6, hair); Stamp(6, 6, 2, 5, rim);
            Stamp(7, 3, 12, 4, hair); Stamp(9, 2, 8, 2, hair); Stamp(10, 2, 5, 1, hair.Lightened(.21f));
            if (style == 0) { Stamp(8, 1, 4, 3, hair); Stamp(15, 5, 5, 2, hair); Stamp(10, 6, 3, 2, hair); }
            if (style == 1) { Stamp(10, 5, 9, 3, hair); Stamp(10, 7, 3, 2, hair); Stamp(18, 7, 2, 3, hair); }
            if (style == 2) { Stamp(7, 5, 5, 3, hair); Stamp(5, 4, 2, 3, Brass); }
            if (style == 3) { Stamp(7, 4, 12, 2, seam); Stamp(9, 2, 7, 3, coat); Stamp(8, 5, 14, 2, seam); }
            if (style == 4) { Stamp(7, 4, 7, 3, hair); Stamp(8, 7, 3, 2, hair); Stamp(4, 17, 3, 1, Brass); }
            Stamp(12, 9, 3, 1, rim); Stamp(17, 9, 2, 1, rim);
            Stamp(13, 11, 1, 2, Ink); Stamp(18, 11, 1, 2, Ink);
            if (((seed >> 23) & 3) == 0) {
                Stamp(9, 10, 11, 1, Ink); Stamp(11, 11, 1, 2, Ink); Stamp(15, 11, 1, 2, Ink);
                Stamp(17, 11, 1, 2, Ink); Stamp(20, 10, 1, 3, Ink); Stamp(12, 13, 3, 1, Ink); Stamp(18, 13, 2, 1, Ink);
            } else if (_data.Role == 2) {
                Stamp(7, 4, 2, 7, Ink); Stamp(8, 3, 7, 1, Ink); Stamp(6, 10, 4, 5, Ink); Stamp(6, 11, 2, 3, Brass);
            }
            // Shoulders, turned collar and clipped studio pass.
            Stamp(7, 21, 12, 7, coat); Stamp(4, 22, 5, 6, coat); Stamp(18, 22, 3, 6, seam);
            Stamp(2, 24, 5, 4, coat); Stamp(20, 24, 3, 4, seam); Stamp(1, 26, 3, 2, seam);
            Stamp(6, 24, 1, 4, seam); Stamp(10, 20, 2, 2, coat.Lightened(.28f)); Stamp(12, 22, 2, 2, Paper);
            Stamp(14, 21, 2, 2, Paper); Stamp(16, 20, 2, 2, coat.Lightened(.28f));
            Stamp(13, 24, 1, 4, seam); Stamp(17, 25, 3, 2, Paper); Stamp(18, 25, 1, 1, Brass);
        }
    }
}
