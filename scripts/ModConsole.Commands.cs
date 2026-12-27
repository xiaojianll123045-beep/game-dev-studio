using Godot;
using System;
using System.Linq;

public partial class GameManager
{
    internal bool CommandDeskAvailable => HasIndustryCampaign && !_gameOver && !_presentingIndustryMonthClose &&
        !_careerDeleteInProgress && !StudioCareerBoot.Active(GetTree()) && !StudioArcade.IsPlaying &&
        !OfficeBuilding && !Alive(spatialOverlay) && CanUseDeskWindows && !PageGuideVisible &&
        !(IsInstanceValid(_founderOverlay) && _founderOverlay.IsVisibleInTree());
}

public partial class ModConsole
{
    private string _draft, _hintText, _pendingToken, _pendingLine;
    private GameManager _pendingGame;
    private int _hintCaret;
    private Label _usage, _identity, _stats, _scope, _badgeText, _badgeScope;
    private HBoxContainer _suggestions, _decision, _editor;
    private VBoxContainer _desk;
    private PanelContainer _badge;
    private Button _run, _yes, _no, _return, _openDesk, _quickReturn;
    private int _deskId;

    private static bool IsSlash(string text) => text.TrimStart().StartsWith('/');

    private bool TryOpenCommands(InputEventKey key)
    {
        if (key.CtrlPressed || key.MetaPressed || key.AltPressed ||
            (key.Unicode != '/' && !(key.Unicode == 0 && key.Keycode == Key.Slash && !key.ShiftPressed)) ||
            UiKeyboard.IsTextInput(GetViewport().GuiGetFocusOwner()) || _gm is not { CommandDeskAvailable: true } ||
            _subwindows.Keys.Any(w => IsInstanceValid(w) && w.Visible && w.Exclusive)) return false;
        GetViewport().SetInputAsHandled();
        OpenTerminal(slash: true);
        return true;
    }

    // Godot columns count Unicode scalars. The parser indexes the original UTF-16 string.
    private static int Column(string text, int offset)
    {
        int column = 0;
        for (int i = 0; i < offset && i < text.Length; i++)
            if (!char.IsLowSurrogate(text[i])) column++;
        return column;
    }

    private int Utf16Caret(string text)
    {
        int i = 0;
        for (int left = _input.CaretColumn; left > 0 && i < text.Length; left--)
            i += char.IsSurrogatePair(text, i) ? 2 : 1;
        return i;
    }

    private void SetCommandText(string text)
    {
        ResetCompletion();
        _input.Text = text;
        _input.CaretColumn = Column(text, text.Length);
    }

    private static Label Caption(string color)
    {
        var label = new Label { ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            SizeFlagsHorizontal = SizeFlags.ExpandFill, VerticalAlignment = VerticalAlignment.Center };
        label.AddThemeColorOverride("font_color", new Color(color));
        return label;
    }

    private void BuildCommandRows(VBoxContainer rows)
    {
        _desk = new VBoxContainer { Visible = false };
        rows.AddChild(_desk);
        rows.MoveChild(_desk, 0);
        var header = new HBoxContainer();
        _desk.AddChild(header);
        header.AddChild(_identity = Caption("ffda94"));
        header.AddChild(_return = global::Theme.CreateButton("", () => DeskAction("/return")));
        _desk.AddChild(_scope = Caption("ffda94"));
        _desk.AddChild(_stats = Caption("ffffff"));
        BuildActions();
        rows.AddChild(_usage = Caption("acd7c7"));
        rows.AddChild(_suggestions = new HBoxContainer());
        rows.AddChild(_editor = new HBoxContainer());
        _input.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _editor.AddChild(_input);
        _editor.AddChild(_run = global::Theme.CreateButton("", () => OnInput(_input.Text), true));
        _run.FocusMode = FocusModeEnum.None;
        rows.AddChild(_decision = new HBoxContainer { Visible = false });
        _decision.AddChild(_no = global::Theme.CreateButton("", () => { CancelPending(); _input.GrabFocus(); }));
        _decision.AddChild(_yes = global::Theme.CreateButton("", ConfirmPending, true));
        BuildBadge();
    }

    private void PrepareCommands(bool slash)
    {
        _hintText = null;
        _draft = slash ? "/" : "";
        SetCommandText(_draft);
        _run.Text = Loc.Tr("cmd.ui.run");
        _yes.Text = Loc.Tr("cmd.ui.confirm");
        _no.Text = Loc.Tr("cmd.ui.cancel");
        _return.Text = _quickReturn.Text = Loc.Tr("cmd.ui.return");
        _openDesk.Text = Loc.Tr("cmd.ui.desk");
        _badgeScope.Text = _scope.Text = Loc.Tr("cmd.ui.scope");
        _badgeScope.TooltipText = _scope.TooltipText = _scope.Text;
        if (slash)
        {
            _terminal.Title = Loc.Tr("cmd.ui.title");
            _shortcuts.Text = Loc.Tr("cmd.ui.keys");
            _input.PlaceholderText = Loc.TrF("cmd.ui.hint", "/help");
        }
        RefreshDesk();
        RefreshHints();
    }

    private void RefreshHints()
    {
        string text = _input.Text;
        int caret = _input.CaretColumn;
        if (_pendingToken != null || _input.HasImeText() || (_hintText == text && caret == _hintCaret)) return;
        _hintText = text;
        _hintCaret = caret;
        _usage.Visible = _suggestions.Visible = false;
        foreach (Node child in _suggestions.GetChildren())
        {
            _suggestions.RemoveChild(child);
            child.QueueFree();
        }
        if (!IsSlash(text) || _gm is not { CommandDeskAvailable: true } game) return;
        int offset = Utf16Caret(text);
        var options = StudioCommands.Complete(game, text, offset);
        var descriptions = StudioCommands.Describe(game, text, offset);
        _usage.Text = string.IsNullOrEmpty(options.Usage) ? descriptions.FirstOrDefault() ?? "" : options.Usage;
        _usage.TooltipText = string.Join("\n", descriptions.Take(6));
        _usage.Visible = _usage.Text.Length > 0;
        for (int i = 0; i < Math.Min(4, options.Matches.Length); i++)
        {
            int index = i;
            var button = global::Theme.CreateButton(options.Matches[i], () =>
            {
                if (_input.Text == text && _input.CaretColumn == caret && _pendingToken == null)
                    ChooseMatch(text, options, index);
            });
            button.FocusMode = FocusModeEnum.None;
            button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            button.ClipText = true;
            button.TooltipText = button.Text;
            _suggestions.AddChild(button);
            _suggestions.Visible = true;
        }
    }

    private void ChooseMatch(string text, StudioCommands.Completion options, int index)
    {
        if (options.Matches.Length <= index) return;
        _completionMatches = options.Matches;
        _completionIndex = index;
        _completionStart = text[..options.Start];
        _completionTail = text[(options.Start + options.Length)..];
        ApplyCompletion(_completionMatches[index], fullCommand: true);
        _input.GrabFocus();
    }

    private void ShowResult(GameManager game, string text, StudioCommands.CommandResult result)
    {
        _hintText = null;
        foreach (string line in result.Lines) Print(line);
        if (result.Code == "confirmation_required" && !string.IsNullOrEmpty(result.ConfirmationToken))
        {
            _pendingToken = result.ConfirmationToken;
            _pendingGame = game;
            _pendingLine = text;
            _usage.Visible = _suggestions.Visible = _editor.Visible = _desk.Visible = false;
            _decision.Visible = true;
            _no.GrabFocus();
            return;
        }
        _input.GrabFocus();
        if (!result.Success && result.Offset >= 0 && IsSlash(text))
        {
            int column = Column(text, result.Offset);
            Print(Loc.TrF("cmd.ui.offset", column + 1));
            SetCommandText(text);
            _input.CaretColumn = column;
            if (column < Column(text, text.Length)) _input.Select(column, column + 1);
        }
        RefreshDesk();
    }

    private void ConfirmPending()
    {
        if (_pendingToken == null) return;
        if (!IsInstanceValid(_pendingGame) || _pendingGame != _gm ||
            (IsSlash(_pendingLine) ? !_pendingGame.CommandDeskAvailable :
                !_pendingGame.HasStudioClock || _pendingGame.CommandControlledCompanyId != null))
        {
            CancelPending();
            Print(Loc.Tr("modui.console.unavailable"));
            _input.GrabFocus();
            return;
        }
        var game = _pendingGame;
        string token = _pendingToken, line = _pendingLine;
        ClearPending();
        ShowResult(game, line, StudioCommands.Confirm(game, token));
    }

    private void CancelPending()
    {
        if (_pendingToken == null) return;
        if (IsInstanceValid(_pendingGame)) StudioCommands.CancelConfirmation(_pendingGame, _pendingToken);
        ClearPending();
    }

    private void ClearPending()
    {
        _pendingToken = _pendingLine = null;
        _pendingGame = null;
        _decision.Visible = false;
        _editor.Visible = true;
        _hintText = null;
        RefreshDesk();
    }

    private void BuildActions()
    {
        var row = new HBoxContainer();
        _desk.AddChild(row);
        foreach (string route in new[] { "employees", "projects", "money transfer", "channel game", "strategy" })
        {
            var button = global::Theme.CreateButton("/" + route, () =>
            {
                if (!DeskReady()) return;
                string line = $"/execute as #{_deskId} run {route}";
                if (route is "employees" or "projects") OnInput(line);
                else { SetCommandText(line + " "); _input.GrabFocus(); }
            });
            button.ClipText = true;
            button.TooltipText = Loc.Tr("cheat.command." + route.Replace(' ', '.'));
            button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            row.AddChild(button);
        }
    }

    private bool DeskReady() => _pendingToken == null && _gm is { CommandDeskAvailable: true } game &&
        game.CommandControlInfo is { } info && info.CompanyId == _deskId;

    private void DeskAction(string command)
    {
        if (!DeskReady()) return;
        if (!IsOpen) OpenTerminal(slash: true);
        if (command != null) OnInput(command);
    }

    private void BuildBadge()
    {
        var layer = new CanvasLayer { Layer = 12 };
        AddChild(layer);
        _badge = new PanelContainer { Visible = false, Name = "CommandTarget", MouseFilter = MouseFilterEnum.Ignore };
        layer.AddChild(_badge);
        _badge.AddThemeStyleboxOverride("panel", global::Theme.Panel(new Color("172e38"), new Color("ffda94"), 6, 1, 6));
        var rows = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        _badge.AddChild(rows);
        var bar = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        rows.AddChild(bar);
        bar.AddChild(_badgeText = Caption("ffda94"));
        bar.AddChild(_openDesk = global::Theme.CreateButton("", () => DeskAction(null)));
        bar.AddChild(_quickReturn = global::Theme.CreateButton("", () => DeskAction("/return")));
        rows.AddChild(_badgeScope = Caption("ffffff"));
        _badgeScope.MouseFilter = _badgeText.MouseFilter = MouseFilterEnum.Ignore;
        _openDesk.FocusMode = _quickReturn.FocusMode = FocusModeEnum.None;
        var timer = new Timer { WaitTime = .35, IgnoreTimeScale = true };
        AddChild(timer);
        timer.Timeout += RefreshDesk;
        timer.Start();
    }

    private void RefreshDesk()
    {
        if (_gm is not { } game || game.CommandControlInfo is not { } info)
        {
            _desk.Visible = _badge.Visible = false;
            _deskId = 0;
            return;
        }
        _deskId = info.CompanyId;
        _badge.Visible = !IsOpen && game.CommandDeskAvailable;
        _desk.Visible = _pendingToken == null;
        string title = Loc.TrF("cmd.ui.control", $"#{info.CompanyId} {info.Name}");
        _identity.Text = _identity.TooltipText = _badgeText.Text = title;
        string strategy = Loc.Tr("world_dir.type." + info.Strategy.ToString().ToLowerInvariant());
        _stats.Text = _stats.TooltipText = Loc.TrF("cmd.ui.stats", info.Cash.ToString("N0"), info.Staff, strategy);
        float width = GetViewport().GetVisibleRect().Size.X;
        _badge.Size = new Vector2(Math.Min(width - 16, 660), 0);
        _badge.Position = new Vector2((width - _badge.Size.X) / 2, 54);
    }
}
