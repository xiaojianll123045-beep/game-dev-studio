using Godot;
using System;
using System.Collections.Generic;
using static TalentReel;

/// <summary>Reveals an ordered list of candidates. The caller owns subsequent signing decisions.</summary>
public partial class TalentBatchReel : Control
{
    private const int HeaderHeight = 48, RowHeight = 50;
    private const double RollMs = 3250, BulkRollMs = 2150, HoldMs = 500;
    private Lane[] _rows;
    private int _candidateCount;
    private TalentBulkArtwork _bulkArtwork;
    private double _clockMs, _nextTickMs;
    private int _revealed;
    private Action _onRevealed;
    private bool _started, _finished, _wasVisible, _scrolled;
    private ScrollContainer _scroll;
    private Window _window;
    private Panel _bar;
    private Label _title, _count;
    private Button _skip;
    private AudioStreamPlayer _tick, _latch;

    /// <summary>Skip All places every candidate at the gate and invokes the callback synchronously.</summary>
    public static void Play(VBoxContainer parent, IReadOnlyList<Employee> winners, Action onRevealed)
    {
        if (!IsInstanceValid(parent) || parent.IsQueuedForDeletion()) return;
        ArgumentNullException.ThrowIfNull(winners);
        bool bulk = winners.Count == EmployeeManager.BulkTalentDrawCount;
        var rows = new Lane[bulk ? 0 : winners.Count];
        int startMs = 0;
        for (int i = 0; i < rows.Length; i++) {
            var candidate = Snapshot(winners[i] ?? throw new ArgumentException("Missing candidate", nameof(winners)));
            if (i > 0) startMs += System.Security.Cryptography.RandomNumberGenerator.GetInt32(200, 1001);
            rows[i] = new Lane { Name = $"Row{i + 1:00}", Number = i + 1, Candidate = candidate, StartMs = startMs,
                MouseFilter = MouseFilterEnum.Ignore, ClipContents = true };
        }
        foreach (var child in parent.GetChildren()) {
            if (child is TalentBatchReel previous) {
                previous.Cancel();
                parent.RemoveChild(previous);
                previous.QueueFree();
            }
        }
        if (winners.Count == 0) { onRevealed?.Invoke(); return; }
        var batch = new TalentBatchReel {
            Name = "TalentBatchReel", _onRevealed = onRevealed,
            _candidateCount = winners.Count, _rows = rows, SizeFlagsHorizontal = SizeFlags.ExpandFill,
            _bulkArtwork = bulk ? new TalentBulkArtwork { Name = "TalentBulkArtwork" } : null,
            CustomMinimumSize = new Vector2(0, HeaderHeight + (bulk ? 96 : rows.Length * RowHeight)),
            ClipContents = true, MouseFilter = MouseFilterEnum.Ignore, ProcessMode = ProcessModeEnum.Always
        };
        // Container sorting runs later. An immediate skip still needs correctly centered rows.
        batch.Size = new Vector2(parent.Size.X, batch.CustomMinimumSize.Y);
        parent.AddChild(batch);
    }

    public override void _Ready()
    {
        foreach (var lane in _rows) AddChild(lane);
        if (_bulkArtwork != null) AddChild(_bulkArtwork);
        _bar = new Panel { Name = "Header", MouseFilter = MouseFilterEnum.Ignore, ZIndex = 1 };
        _bar.AddThemeStyleboxOverride("panel", global::Theme.Panel(Shell));
        AddChild(_bar);
        _title = Caption(_bar, "Title", 18, Paper);
        _title.Text = _bulkArtwork == null ? Text("揭晓候选人", "Candidate reveal") : Text("批量筛选档案", "Scanning candidates");
        _title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _count = Caption(_bar, "Progress", 14, Brass);
        _count.HorizontalAlignment = HorizontalAlignment.Right;
        _skip = new Button { Name = "SkipAll", Text = Text("跳过全部", "Skip all"), MouseDefaultCursorShape = CursorShape.PointingHand };
        _bar.AddChild(_skip);
        global::Theme.ApplyButton(_skip, Paper, Muted, 4);
        _skip.AddThemeStyleboxOverride("focus", global::Theme.Panel(Colors.Transparent, Brass, 4, 2));
        _skip.AddThemeFontSizeOverride("font_size", 14);
        _skip.Pressed += SkipAll;
        _tick = Sound(this, "Tick", "rollover1.wav");
        _latch = Sound(this, "Latch", "switch6.wav");
        for (var p = GetParent(); p != null; p = p.GetParent()) {
            if (p is ScrollContainer scroll) { _scroll = scroll; break; }
        }
        _window = GetWindow();
        if (_window == GetTree().Root) _window = null;
        if (_window != null) _window.VisibilityChanged += CheckVisibility;
        VisibilityChanged += CheckVisibility;
        Resized += Layout;
        Layout();
        ShowProgress();
        CheckVisibility();
    }

    private void Layout()
    {
        float w = Size.X;
        Place(_bar, 0, _bar.Position.Y, w, HeaderHeight);
        int countWidth = _bulkArtwork == null ? 52 : 88;
        Place(_title, 12, 0, Math.Max(0, w - countWidth - 114), HeaderHeight);
        Place(_count, Math.Max(0, w - countWidth - 103), 0, countWidth, HeaderHeight);
        if (_bulkArtwork != null) Place(_bulkArtwork, 0, HeaderHeight, w, 96);
        if (_skip != null) Place(_skip, Math.Max(0, w - 92), 7, 82, 34);
        for (int i = 0; i < _rows.Length; i++)
            Place(_rows[i], 0, HeaderHeight + i * RowHeight, w, RowHeight);
    }

    private void PinHeader()
    {
        if (_scroll == null || Size.X <= 1) return;
        // Wait for parent containers to sort before scrolling the newly inserted board into view.
        float offset = (GetGlobalTransform().AffineInverse() * _scroll.GlobalPosition).Y;
        if (!_scrolled && _clockMs > 0) {
            _scrolled = true;
            _scroll.ScrollVertical -= Mathf.RoundToInt(offset);
            offset = (GetGlobalTransform().AffineInverse() * _scroll.GlobalPosition).Y;
        }
        _bar.Position = new Vector2(0, Mathf.Clamp(offset, 0, Size.Y - HeaderHeight));
    }

    public override void _Process(double delta)
    {
        if (_finished || !_wasVisible || !IsVisibleInTree()) return;
        if (IsClosing()) { Cancel(); return; }
        PinHeader();
        if (_started) _clockMs += delta * 1000.0;
        else _started = true;
        if (!GlobalSettings.SoundEnabled || GlobalSettings.SoundVolume <= 0) { _tick.Stop(); _latch.Stop(); }
        if (_bulkArtwork != null) { AdvanceBulk(); return; }
        bool crossed = false, landed = false;
        foreach (var row in _rows) {
            if (row.Locked || _clockMs < row.StartMs) continue;
            double age = _clockMs - row.StartMs;
            if (age >= RollMs) {
                row.Land();
                _revealed++;
                landed = true;
            } else {
                crossed |= row.Advance((float)(age / RollMs));
            }
        }
        if (landed) {
            ShowProgress();
            Cue(_latch, 13, 1f);
        } else if (crossed && _clockMs >= _nextTickMs) {
            Cue(_tick, 17, 1.08f);
            _nextTickMs = _clockMs + 125;
        }
        if (_clockMs >= _rows[^1].StartMs + RollMs + HoldMs) Finish();
    }

    private void AdvanceBulk()
    {
        float progress = Mathf.Clamp((float)(_clockMs / BulkRollMs), 0, 1);
        _bulkArtwork.SetProgress(progress);
        int count = progress >= 1 ? _candidateCount : (int)(progress * _candidateCount);
        if (count != _revealed)
        {
            if (count == _candidateCount) Cue(_latch, 13, 1f);
            else if (count / 200 > _revealed / 200) Cue(_tick, 17, 1.08f);
            _revealed = count;
            ShowProgress();
        }
        if (_clockMs >= BulkRollMs + HoldMs) Finish();
    }

    private void ShowProgress() => _count.Text = $"{_revealed} / {_candidateCount}";

    private void SkipAll()
    {
        if (_finished || !IsInsideTree() || !IsVisibleInTree() || (_window != null && !_window.Visible) || IsClosing()) return;
        foreach (var row in _rows) if (!row.Locked) row.Land();
        _revealed = _candidateCount;
        _bulkArtwork?.SetProgress(1);
        ShowProgress();
        _tick.Stop();
        Cue(_latch, 13, 1f);
        // Keep the signal emitter alive through its Pressed dispatch if the caller frees the page.
        _bar.RemoveChild(_skip);
        _skip.QueueFree();
        _skip = null;
        Finish();
    }

    private bool IsClosing()
    {
        for (Node p = this; p != null; p = p.GetParent()) if (p.IsQueuedForDeletion()) return true;
        return false;
    }

    private void Finish()
    {
        if (_finished) return;
        _finished = true;
        SetProcess(false);
        _skip?.Hide();
        _bar.Position = Vector2.Zero;
        var callback = _onRevealed;
        _onRevealed = null;
        callback?.Invoke(); // The caller can synchronously free this board or open another one.
    }

    private void CheckVisibility()
    {
        if (!IsInsideTree()) return;
        if (IsVisibleInTree() && (_window == null || _window.Visible)) { _wasVisible = true; return; }
        if (!_wasVisible || _finished) return;
        Cancel();
        QueueFree();
    }

    private void Cancel()
    {
        _onRevealed = null;
        _finished = true;
        SetProcess(false);
        if (IsInstanceValid(_tick)) _tick.Stop();
        if (IsInstanceValid(_latch)) _latch.Stop();
    }

    public override void _ExitTree()
    {
        if (IsInstanceValid(_window)) _window.VisibilityChanged -= CheckVisibility;
        Cancel();
    }

    private partial class Lane : Control
    {
        internal int Number, StartMs;
        internal Profile Candidate;
        internal bool Locked { get; private set; }
        private bool _rolling;
        private float _position, _pitch;
        private Film _film;
        private Label _index, _state;

        public override void _Ready()
        {
            _film = new Film(Candidate, compact: true);
            AddChild(_film);
            _index = Caption(this, "Index", 14, Muted);
            _index.Text = Number.ToString("00");
            _index.HorizontalAlignment = HorizontalAlignment.Center;
            _state = Caption(this, "State", 12, Muted);
            _state.HorizontalAlignment = HorizontalAlignment.Center;
            SetState(Text("等候", "Queued"), Muted);
            _film.Modulate = new Color(.55f, .59f, .57f);
            Resized += LayoutLane;
            LayoutLane();
        }

        private void LayoutLane()
        {
            float w = Size.X;
            float margin = Math.Min(w / 2, w >= 440 ? 57 : 28);
            _pitch = Mathf.Clamp(Mathf.Round(w * .25f), 145, 178);
            Place(_index, 0, 0, margin, RowHeight);
            Place(_state, w - margin, 0, margin, RowHeight);
            _state.Visible = w >= 440;
            Place(_film, margin, 5, Math.Max(0, w - 2 * margin), 40);
            Present();
        }

        private void SetState(string text, Color color)
        {
            _state.Text = text;
            _state.AddThemeColorOverride("font_color", color);
        }

        internal bool Advance(float t)
        {
            if (!_rolling) {
                _rolling = true;
                _film.Modulate = Colors.White;
                SetState(Text("检索中", "Rolling"), Paper);
            }
            int before = Mathf.FloorToInt(_position + .5f);
            _position = WinnerSlot * (1 - Mathf.Pow(1 - t, 2.65f));
            Present();
            return before != Mathf.FloorToInt(_position + .5f);
        }

        internal void Land()
        {
            Locked = true;
            _position = WinnerSlot;
            _film.Modulate = Colors.White;
            SetState(Text("已揭晓", "Revealed"), Candidate.IsZero ? Foil : Brass);
            Present();
        }

        private void Present()
        {
            _film.Present(_position, Locked, _pitch);
            QueueRedraw();
        }

        public override void _Draw()
        {
            float center = Size.X / 2;
            var tint = Locked && Candidate.IsZero ? Foil : Brass;
            DrawRect(new Rect2(Vector2.Zero, Size), Number % 2 == 0 ? Shell : Rail);
            DrawRect(new Rect2(0, RowHeight - 1, Size.X, 1), Perforation);
            DrawColoredPolygon(new[] {new Vector2(center - 5, 0), new Vector2(center + 5, 0), new Vector2(center, 5)}, tint);
            if (Locked) DrawRect(new Rect2(center - (_pitch - 7) / 2 - 1, 4, _pitch - 5, 42), tint, false, 2);
            if (!_state.Visible) DrawCircle(new Vector2(Size.X - 14, RowHeight / 2), 3, Locked ? tint : _rolling ? Paper : Muted);
        }
    }
}
