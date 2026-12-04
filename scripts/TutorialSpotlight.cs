using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using Chapter = TutorialManager.Chapter;

public partial class GameManager
{
    private bool _tutorialClockHold;
    private bool _tutorialOfferPending, _tutorialOfferOpen, _tutorialReadInspiration;
    private CanvasLayer _tutorialLayer;
    private TutorialMask _tutorialMask;
    private PanelContainer _tutorialPrompt, _tutorialSpotlight, _resourceExplanation;
    private Label _spotlightTitle, _spotlightHint, _resourceExplanationText;
    private Button _spotlightContinue, _spotlightOpenSprint;
    private Control _spotlightTarget;
    private string _spotlightMessage;

    private bool TutorialCapturesInput => IsInstanceValid(_tutorialMask) && _tutorialMask.Visible;

    private void EnsureTutorialLayer()
    {
        if (IsInstanceValid(_tutorialLayer)) return;
        _tutorialLayer = new CanvasLayer { Name = "TutorialLayer", Layer = 170 };
        AddChild(_tutorialLayer);
        _tutorialMask = new TutorialMask { Name = "TutorialMask", MouseFilter = Control.MouseFilterEnum.Stop };
        _tutorialLayer.AddChild(_tutorialMask);
        _tutorialMask.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _tutorialMask.Hide();

        (_resourceExplanation, var explanationRows) = MakeTutorialCard("ResourceExplanation", childrenIgnoreMouse: true);
        _resourceExplanationText = StudioInboxText("", 15, DeskInk);
        explanationRows.AddChild(_resourceExplanationText);
        _resourceExplanation.Hide();
    }

    private (PanelContainer card, VBoxContainer rows) MakeTutorialCard(string name, bool childrenIgnoreMouse = false)
    {
        var card = new PanelContainer { Name = name,
            MouseFilter = childrenIgnoreMouse ? Control.MouseFilterEnum.Ignore : Control.MouseFilterEnum.Stop };
        var surface = Theme.Panel(DeskPaper, DeskGold, 10, 2, 4);
        surface.ContentMarginLeft = surface.ContentMarginRight = 16;
        surface.ContentMarginTop = surface.ContentMarginBottom = 13;
        card.AddThemeStyleboxOverride("panel", surface);
        _tutorialLayer.AddChild(card);
        var rows = new VBoxContainer { MouseFilter = childrenIgnoreMouse ? Control.MouseFilterEnum.Ignore : Control.MouseFilterEnum.Pass };
        rows.AddThemeConstantOverride("separation", 8);
        card.AddChild(rows);
        return (card, rows);
    }

    private void ShowTutorialOffer()
    {
        _tutorialOfferPending = false;
        _tutorialOfferOpen = true;
        IsAnyModalOpen = true;
        (_tutorialPrompt, var rows) = MakeTutorialCard("TutorialOffer");
        _tutorialPrompt.CustomMinimumSize = new(492, 0);
        rows.AddChild(StudioInboxText(Loc.Tr("tut.offer.title"), 24, DeskInk));
        rows.AddChild(StudioInboxText(Loc.Tr("tut.offer.body"), 16, DeskInk));
        var pageTips = new CheckBox { Name = "OfferPageTutorials", Text = Loc.Tr("tut.window.enable"),
            Disabled = !GlobalSettings.WindowGuidesEnabled, ButtonPressed = GlobalSettings.WindowGuidesEnabled && _tutorialMgr.PageGuidesEnabled };
        if (pageTips.Disabled) pageTips.TooltipText = Loc.Tr("set.page_guides_disabled_hint");
        Theme.StyleToggle(pageTips);
        pageTips.Toggled += enabled => _tutorialMgr.PageGuidesEnabled = enabled;
        rows.AddChild(pageTips);
        var buttons = new HFlowContainer();
        buttons.AddThemeConstantOverride("h_separation", 10);
        rows.AddChild(buttons);
        AddGuideButton(buttons, "StartTutorial", "tut.offer.start", () => AnswerTutorialOffer(true), primary: true);
        AddGuideButton(buttons, "DeclineTutorial", "tut.skip", () => AnswerTutorialOffer(false));
        buttons.GetChild<Button>(0).GrabFocus();
        _tutorialPrompt.Modulate = new Color(1, 1, 1, 0);
        CreateTween().TweenProperty(_tutorialPrompt, "modulate:a", 1f, 0.18);
    }

    private void AnswerTutorialOffer(bool start)
    {
        if (!_tutorialOfferOpen) return;
        _tutorialOfferOpen = false;
        IsAnyModalOpen = false;
        _tutorialPrompt.Hide();
        _tutorialPrompt.QueueFree();
        _tutorialPrompt = null;
        if (start && _files is { OfficeVisible: false })
        {
            _files.OfficeTutorialPending = true;
            _officeHint.Show();
        }
        else if (start) StartSpotlight();
        else _tutorialMgr.SkipAll();
        UpdateTutorialPresentation();
    }

    private void ResetTutorialOverlaysForLoad()
    {
        ClosePageTutorial();
        if (_tutorialOfferOpen) IsAnyModalOpen = false;
        _tutorialOfferPending = _tutorialOfferOpen = _tutorialClockHold = _tutorialReadInspiration = false;
        if (IsInstanceValid(_tutorialPrompt)) { _tutorialPrompt.Hide(); _tutorialPrompt.QueueFree(); }
        _tutorialPrompt = null;
    }

    private void StartSpotlight(bool reset = false)
    {
        if (_files != null && !_files.OfficeVisible) PresentOffice(true);
        _tutorialReadInspiration = false;
        _tutorialClockHold = true;
        if (reset) _tutorialMgr.ResetTutorial();
        else _tutorialMgr.StartTutorial();
    }

    private void EnsureSpotlightCard()
    {
        if (IsInstanceValid(_tutorialSpotlight)) return;
        (_tutorialSpotlight, var rows) = MakeTutorialCard("TutorialSpotlight");
        _spotlightTitle = StudioInboxText("", 17, DeskTeal);
        _spotlightHint = StudioInboxText("", 15, DeskInk);
        rows.AddChild(_spotlightTitle);
        rows.AddChild(_spotlightHint);
        var actions = new HFlowContainer();
        actions.AddThemeConstantOverride("h_separation", 6);
        actions.AddThemeConstantOverride("v_separation", 6);
        rows.AddChild(actions);
        AddGuideButton(actions, "ContinueSpotlight", "tut.understood", () => {
            var chapter = _tutorialMgr.Current;
            if (chapter == Chapter.Resources && _tutorialReadInspiration || chapter is Chapter.Speed or Chapter.Pause)
                _tutorialMgr.FinishIntroStep(chapter);
            else if (_tutorialMgr.Current == Chapter.Finance && IsCashbookFrontmost()) _tutorialMgr.CompleteTutorial();
        }, primary: true);
        _spotlightContinue = actions.GetChild<Button>(0);
        AddGuideButton(actions, "OpenSpotlightSprint", "inbox.sprint_open", () => {
            if (FindTutorialSprintMessage() is { } message) OpenStudioEventDetail(message);
        }, primary: true);
        _spotlightOpenSprint = actions.GetChild<Button>(1);
        AddGuideButton(actions, "SpotlightReference", "tut.spotlight.help", () => {
            if (!CanUseDeskWindows) return;
            ShowStudioTasks();
            SwitchTutorialView(true);
        });
        AddGuideButton(actions, "SkipSpotlight", "tut.skip", _tutorialMgr.SkipAll);
        // Keep the explanation above the dimmer and the instructional card.
        _tutorialLayer.MoveChild(_resourceExplanation, -1);
    }

    private void UpdateTutorialPresentation()
    {
        EnsureTutorialLayer();
        Rect2 screen = GetViewport().GetVisibleRect();
        if (_tutorialOfferPending && !IsUIPanelOpen && HasStudioClock) ShowTutorialOffer();
        if (_tutorialOfferOpen)
        {
            _tutorialMask.SetHighlights();
            _tutorialMask.Show();
            _tutorialSpotlight?.Hide();
            _resourceExplanation.Hide();
            _tutorialPrompt.Position = ((screen.Size - _tutorialPrompt.Size) / 2).Round();
            return;
        }

        bool showGuide = _tutorialMgr.Active && !ImportantEventWaiting && HasStudioClock && CanUseDeskWindows &&
            IsInstanceValid(_desk) && _desk.IsVisibleInTree();
        if (showGuide) UpdateSpotlight(screen);
        else
        {
            _tutorialMask.Hide();
            _tutorialSpotlight?.Hide();
        }
        UpdateResourceExplanation(screen);
    }

    private bool IsCashbookFrontmost() => _openPanels.TryPeek(out var top) && top.IsVisibleInTree() &&
        top.FindChild("Cashbook", true, false) != null;

    private void UpdateSpotlight(Rect2 screen)
    {
        EnsureSpotlightCard();
        var chapter = _tutorialMgr.Current;
        string key = TutorialManager.KeyFor(chapter);
        _openPanels.TryPeek(out var panel);
        if (!IsInstanceValid(panel) || !panel.IsVisibleInTree() || panel.IsQueuedForDeletion()) panel = null;
        Control primary = panel;
        Rect2 sprintRow = default;
        bool showSprintShortcut = false;
        var sprint = chapter == Chapter.Develop ? FindTutorialSprintMessage() : null;
        bool projectWindowOpen = panel != null && _openDevPopup?.OwnsPanel(panel) == true;
        string hint = $"tut.spotlight.{key}";
        var review = chapter == Chapter.Finance ? _uiLayer.GetNodeOrNull<Control>("ReleaseReviewOverlay/ReleaseReview") : null;
        if (IsInstanceValid(review) && review.IsVisibleInTree() && !review.GetParent().IsQueuedForDeletion())
        {
            primary = review;
            hint = "tut.spotlight.report";
        }
        else if (panel?.IsInGroup(SprintPlanningGroup) == true)
        {
            hint = "tut.spotlight.sprint_plan";
        }
        else if (sprint != null && panel != null && panel == _studioEventDetail && sprint == _openStudioEvent)
        {
            hint = "tut.spotlight.sprint_detail";
        }
        else if (sprint != null && (panel == null || projectWindowOpen))
        {
            if (TryGetVisibleSprintRow(sprint, screen, out var rowButton, out sprintRow))
            {
                primary = rowButton;
                hint = "tut.spotlight.sprint_message";
            }
            else
            {
                primary = panel ?? _studioMessages;
                hint = "tut.spotlight.sprint_shortcut";
                showSprintShortcut = true;
            }
        }
        else if (panel != null)
        {
            if (panel == _studioTaskWindow) hint = "tut.spotlight.reference";
            else if (chapter == Chapter.Finance && IsCashbookFrontmost()) hint = "tut.spotlight.cashbook";
            else if (projectWindowOpen)
            {
                hint = chapter switch
                {
                    Chapter.Plan when panel.FindChild("ProjectUpfrontCost", true, false) != null => "tut.spotlight.budget",
                    Chapter.Plan when panel.FindChild("ProjectDirectionNext", true, false) is Button { Disabled: false } => "tut.spotlight.direction_ready",
                    Chapter.Plan => "tut.spotlight.wizard",
                    Chapter.Team => "tut.spotlight.assign",
                    Chapter.Release when GameDevManager.NeedsPlaytestReview(FindTutorialProject()) => "tut.spotlight.playtest",
                    Chapter.Release when _devMgr.CanReleaseNow(FindTutorialProject()) => "tut.spotlight.release",
                    Chapter.Release => Paused ? "tut.spotlight.resume" : "tut.spotlight.wait_release",
                    Chapter.Finance => "tut.spotlight.report",
                    Chapter.Develop when Paused => "tut.spotlight.resume",
                    _ => hint
                };
            }
        }
        else
        {
            primary = chapter switch
            {
                Chapter.Resources => _inspirationTile,
                Chapter.Speed => _speedOpt,
                Chapter.Pause => _pauseBtn,
                Chapter.Develop when Paused => _pauseBtn,
                Chapter.Finance => _deskLedgerButton,
                _ => _briefButton
            };
            hint = chapter switch
            {
                Chapter.Develop when Paused => "tut.spotlight.resume",
                Chapter.Release => "tut.spotlight.open_release",
                Chapter.Pause when Paused => "tut.spotlight.space_resume",
                Chapter.Resources when _tutorialReadInspiration => "tut.spotlight.read",
                _ => hint
            };
        }

        if (chapter is Chapter.Develop or Chapter.Release && FindTutorialProject()?.StagePlan is { PlannerId: 0 } && sprint == null &&
            (panel == null || projectWindowOpen))
        {
            primary = panel != null ? panel : _briefButton;
            hint = projectWindowOpen ? "stage_plan.choose" : "tut.spotlight.plan_stage";
        }
        else if (chapter == Chapter.Develop && FindTutorialProject()?.StagePlan?.Target == PlanTarget.Concept &&
            (panel == null || projectWindowOpen))
        {
            primary = panel ?? (Control)_briefButton;
            hint = Paused ? "tut.spotlight.resume" : "tut.spotlight.wait_concept";
        }
        var primaryRect = sprintRow.HasArea() ? sprintRow : ViewportBounds(primary, screen);
        if (!primaryRect.HasArea())
        {
            _tutorialMask.Hide();
            _tutorialSpotlight.Hide();
            return;
        }
        var clockRect = ViewportBounds(_speedOpt, screen).Merge(ViewportBounds(_pauseBtn, screen));
        var messagesRect = chapter == Chapter.Develop && sprint == null && !Paused && panel == null && _studioEvents.Count > 0
            ? ViewportBounds(_studioMessages, screen) : default;
        _tutorialMask.SetHighlights(primaryRect, clockRect, messagesRect);
        _tutorialMask.Show();
        _spotlightTitle.Text = _tutorialMgr.ChapterHeading;
        _spotlightHint.Text = Loc.Tr(hint);
        _spotlightContinue.Visible = (chapter is Chapter.Resources or Chapter.Speed or Chapter.Pause && panel == null) ||
            (chapter == Chapter.Finance && IsCashbookFrontmost());
        _spotlightContinue.Disabled = chapter == Chapter.Resources && !_tutorialReadInspiration;
        _spotlightContinue.Text = Loc.Tr(chapter switch {
            Chapter.Speed or Chapter.Pause => "tut.skip_step", Chapter.Finance => "tut.finish", _ => "tut.understood"
        });
        _spotlightOpenSprint.Visible = showSprintShortcut;
        _tutorialSpotlight.Show();
        PlaceSpotlightCard(screen, primaryRect, clockRect, messagesRect);
        if (primary != _spotlightTarget || hint != _spotlightMessage)
        {
            _spotlightTarget = primary;
            _spotlightMessage = hint;
            _tutorialMask.Pulse();
        }
    }

    private StudioEvent FindTutorialSprintMessage()
    {
        var project = FindTutorialProject();
        if (project is not { SprintPlanningPending: true }) return null;
        var team = _teamMgr.Teams.FirstOrDefault(team => team.CurrentProject == project);
        if (team == null) return null;
        string key = SprintMessageKey(team);
        return _studioEvents.FirstOrDefault(item => item.Key == key && item.Valid?.Invoke() != false);
    }

    private bool TryGetVisibleSprintRow(StudioEvent item, Rect2 screen, out Button button, out Rect2 row)
    {
        row = default;
        if (!_studioMessageButtons.TryGetValue(item, out button) || !IsInstanceValid(button)) return false;
        var rawRow = ViewportBounds(button, screen);
        var scroll = _studioMessageRows.GetParent<ScrollContainer>();
        var visibleRow = rawRow.Intersection(ViewportBounds(scroll, screen, 0));
        // A clipped row can be visible in the tree and still have no usable hit target.
        var clickPoint = rawRow.GetCenter();
        if (!visibleRow.HasPoint(clickPoint) || _openPanels.Any(panel => ViewportBounds(panel, screen, 0).HasPoint(clickPoint)))
            return false;
        row = visibleRow;
        return true;
    }

    private static Rect2 ViewportBounds(Control control, Rect2 screen, float padding = 4)
    {
        if (!IsInstanceValid(control) || !control.IsVisibleInTree()) return default;
        // Both the spotlight and pointer positions use viewport coordinates, including per-canvas transforms.
        var transform = control.GetGlobalTransformWithCanvas();
        return new Rect2(transform * Vector2.Zero, transform.BasisXform(control.Size)).Abs().Grow(padding).Intersection(screen);
    }

    private void PlaceSpotlightCard(Rect2 screen, Rect2 target, Rect2 clock, Rect2 messages)
    {
        const float gap = 12;
        var inner = screen.Grow(-gap);
        float right = inner.End.X - target.End.X - gap;
        float left = target.Position.X - inner.Position.X - gap;
        float below = inner.End.Y - target.End.Y - gap;
        float maxSide = Mathf.Max(left, right);
        bool bigTarget = target.Size.X > 380 && target.Size.Y > 150;
        float width = bigTarget && maxSide >= 150 ? Mathf.Min(326, maxSide) : Mathf.Min(326, inner.Size.X);
        _tutorialSpotlight.CustomMinimumSize = new(width, 0);
        _tutorialSpotlight.Size = new(width, 0);
        var size = _tutorialSpotlight.Size;
        var midpoint = target.GetCenter();
        var candidates = new Vector2[] {
            new(target.End.X + gap, midpoint.Y - size.Y / 2),
            new(target.Position.X - gap - size.X, midpoint.Y - size.Y / 2),
            new(midpoint.X - size.X / 2, target.End.Y + gap),
            new(midpoint.X - size.X / 2, target.Position.Y - gap - size.Y),
            new(inner.End.X - size.X, inner.End.Y - size.Y)
        };
        float best = float.PositiveInfinity;
        foreach (var candidate in candidates)
        {
            var position = ClampCard(candidate, size, inner);
            var bounds = new Rect2(position, size);
            float overlap = bounds.Intersection(target).Area * 4 + bounds.Intersection(clock).Area + bounds.Intersection(messages).Area;
            float score = overlap * 10 + position.DistanceSquaredTo(candidate) * .005f + bounds.GetCenter().DistanceTo(midpoint);
            if (target.Size.Y < 85 && below >= size.Y && candidate.Y == target.End.Y + gap) score -= 25;
            if (score >= best) continue;
            best = score;
            _tutorialSpotlight.Position = position.Round();
        }
    }

    private static Vector2 ClampCard(Vector2 position, Vector2 size, Rect2 available) => new(
        Mathf.Clamp(position.X, available.Position.X, Mathf.Max(available.Position.X, available.End.X - size.X)),
        Mathf.Clamp(position.Y, available.Position.Y, Mathf.Max(available.Position.Y, available.End.Y - size.Y)));

    private void UpdateResourceExplanation(Rect2 screen)
    {
        // Explicit in-game help avoids the native tooltip timer and its separate popup window.
        var tile = GetViewport().GuiGetHoveredControl() as TutorialResourceTile;
        if (!HasStudioClock || !CanUseDeskWindows || !IsInstanceValid(tile) || !tile.IsVisibleInTree() ||
            string.IsNullOrEmpty(tile.Explanation))
        {
            _resourceExplanation.Hide();
            return;
        }
        var target = ViewportBounds(tile, screen);
        if (_tutorialMask.Visible && !_tutorialMask.Allows(target.GetCenter()))
        {
            _resourceExplanation.Hide();
            return;
        }
        _resourceExplanationText.Text = tile.Explanation;
        _resourceExplanation.CustomMinimumSize = new(308, 0);
        _resourceExplanation.Size = new(308, 0);
        var size = _resourceExplanation.Size;
        var inner = screen.Grow(-10);
        var position = new Vector2(target.GetCenter().X - size.X / 2, target.End.Y + 6);
        if (_tutorialSpotlight is { Visible: true } && new Rect2(position, size).Intersects(_tutorialSpotlight.GetRect()))
        {
            float toLeft = _tutorialSpotlight.Position.X - size.X - 8;
            position.X = toLeft >= inner.Position.X ? toLeft : _tutorialSpotlight.GetRect().End.X + 8;
        }
        _resourceExplanation.Position = ClampCard(position, size, inner).Round();
        _resourceExplanation.Show();
        if (tile == _inspirationTile && _tutorialMgr.Current == Chapter.Resources) _tutorialReadInspiration = true;
    }

    private bool HandleTutorialInput(InputEvent input)
    {
        if (!TutorialCapturesInput) return false;
        // Do not forward pointer events to the 3D office or mod shortcuts. The GUI still receives them.
        if (input is InputEventMouse) return true;
        if (input is InputEventKey { Keycode: Key.Escape } escape)
        {
            if (escape.Pressed && !escape.Echo)
            {
                if (_tutorialOfferOpen) AnswerTutorialOffer(false);
                else if (!TryCloseTopPage()) _tutorialMgr.SkipAll();
            }
            GetViewport().SetInputAsHandled();
            return true;
        }
        var focus = GetViewport().GuiGetFocusOwner();
        var card = _tutorialOfferOpen ? _tutorialPrompt : _tutorialSpotlight;
        if (!_tutorialOfferOpen && !UiKeyboard.IsTextInput(focus))
        {
            if (input is InputEventKey { Keycode: Key.Space }) return false; // Use the normal clock toggle, even after clicking a button.
            if (TryHandleStudioRateKey(input)) return true;
        }
        bool allowed = IsInstanceValid(focus) && (card.IsAncestorOf(focus) ||
            (!_tutorialOfferOpen && _tutorialMask.Allows(ViewportBounds(focus, GetViewport().GetVisibleRect()).GetCenter())));
        if (!allowed && input is not InputEventKey { Keycode: Key.Tab }) GetViewport().SetInputAsHandled();
        return true;
    }
}

internal partial class TutorialMask : Control
{
    private static readonly Color Shade = new(0f, 0f, 0f, .91f);
    private static readonly Color Outline = new("f6c572");
    private Rect2[] _highlights = Array.Empty<Rect2>();
    private float _pulse;
    private Tween _pulseTween;

    internal void SetHighlights(params Rect2[] highlights)
    {
        if (highlights.SequenceEqual(_highlights)) return;
        _highlights = highlights;
        QueueRedraw();
    }

    internal bool Allows(Vector2 point) => Array.Exists(_highlights, rect => rect.HasPoint(point));
    public override bool _HasPoint(Vector2 point) => new Rect2(Vector2.Zero, Size).HasPoint(point) && !Allows(point);
    public override void _Ready() => Resized += QueueRedraw;

    internal void Pulse()
    {
        _pulseTween?.Kill();
        _pulse = 1;
        QueueRedraw();
        _pulseTween = CreateTween();
        _pulseTween.TweenMethod(Callable.From<float>(value => { _pulse = value; QueueRedraw(); }), 1f, 0f, .36)
            .SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
    }

    public override void _Draw()
    {
        var shadow = new List<Rect2> { new(Vector2.Zero, Size) };
        foreach (var hole in _highlights)
        {
            if (!hole.HasArea()) continue;
            var remaining = new List<Rect2>();
            foreach (var strip in shadow) Subtract(strip, hole, remaining);
            shadow = remaining;
        }
        foreach (var strip in shadow) DrawRect(strip, Shade);
        foreach (var hole in _highlights)
        {
            if (!hole.HasArea()) continue;
            DrawRect(hole.Grow(1), Outline, false, 2);
            if (_pulse > 0) DrawRect(hole.Grow(2 + 8 * (1 - _pulse)), new Color(Outline, _pulse * .6f), false, 2);
        }
    }

    private static void Subtract(Rect2 piece, Rect2 hole, List<Rect2> remaining)
    {
        var cut = piece.Intersection(hole);
        if (!cut.HasArea()) { remaining.Add(piece); return; }
        void Add(float x, float y, float width, float height)
        {
            if (width > 0 && height > 0) remaining.Add(new Rect2(x, y, width, height));
        }
        Add(piece.Position.X, piece.Position.Y, piece.Size.X, cut.Position.Y - piece.Position.Y);
        Add(piece.Position.X, cut.End.Y, piece.Size.X, piece.End.Y - cut.End.Y);
        Add(piece.Position.X, cut.Position.Y, cut.Position.X - piece.Position.X, cut.Size.Y);
        Add(cut.End.X, cut.Position.Y, piece.End.X - cut.End.X, cut.Size.Y);
    }
}
