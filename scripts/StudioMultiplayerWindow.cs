using System;
using System.Globalization;
using System.Linq;
using Godot;

internal partial class StudioMultiplayerWindow : DragPanel
{
    private static readonly string[] Modes = { "career", "rivalry", "cooperative", "contracts" };
    private static readonly string[] Genres = { "action", "strategy", "simulation", "adventure", "puzzle" };
    private static readonly string[] Focuses = { "gameplay", "art", "polish", "marketing" };
    private static readonly string[] MarketEvents = { "festival", "niche", "costs", "reviewers" };
    private StudioMultiplayer _room;
    private VBoxContainer _body;
    private ScrollContainer _scroll;
    private Label _clock;
    private int _lastSecond = -1;
    private StudioMatchPhase? _lastPhase;
    private string _name, _ip = "", _port = StudioLanTransport.DefaultPort.ToString(), _lobby = "";
    private bool _steam, _confirmClose, _history, _renderQueued, _showModeGuide;
    private int _guideReturnScroll;
    private int? _nextScroll;
    private string _nextFocus;
    private int _round = -1, _genre, _focus, _budget;
    private StudioGroupAction _groupAction;
    private bool _wasInRoom;
    private bool _careerSaveAvailable;

    private static string T(string key) => Loc.Tr("multiplayer." + key);
    private static string TF(string key, params object[] args) => Loc.TrF("multiplayer." + key, args);

    internal void Build()
    {
        _room = StudioMultiplayer.Instance;
        _careerSaveAvailable = MenuManager.LatestCareerSave() != null;
        _steam = _room.PendingInvite != 0;
        _body = WorkspaceUi.SheetBody(this, T("title"), RequestClose, out _scroll);
        UiEscape.Bind(this, RequestClose);
        _room.Changed += QueueRender;
        TreeExiting += () => _room.Changed -= QueueRender;
        Render();
    }

    internal void Fit(Vector2 viewport) => Size = new Vector2(840, 670).Min(viewport - new Vector2(34, 34));

    private void RequestClose()
    {
        if (_showModeGuide) { SetModeGuide(false); return; }
        if (!_room.InRoom) { _room.StopLanSearch(); _room.DismissInvite(); QueueFree(); return; }
        _confirmClose = !_confirmClose;
        if (_confirmClose) _scroll.ScrollVertical = 0;
        QueueRender();
    }

    private void SetModeGuide(bool visible)
    {
        _showModeGuide = visible;
        if (visible) _guideReturnScroll = _scroll.ScrollVertical;
        _nextScroll = visible ? 0 : _guideReturnScroll;
        _nextFocus = visible ? "back_from_guide" : "mode_guide";
        QueueRender();
    }

    private void QueueRender()
    {
        if (_renderQueued || !IsInsideTree() || IsQueuedForDeletion()) return;
        _renderQueued = true;
    }

    public override void _Process(double delta)
    {
        base._Process(delta);
        if (_renderQueued && !IsQueuedForDeletion() && !WorkspaceUi.HasPendingButtonPress(_body)
            && (!_room.InRoom || !_body.FindChildren("*", "OptionButton", true, false).OfType<OptionButton>().Any(option => option.GetPopup().Visible)))
        {
            _renderQueued = false;
            Render();
        }
        if (_clock == null) return;
        int seconds = _room.SecondsLeft;
        if (_lastSecond == seconds) return;
        _lastSecond = seconds;
        _clock.Text = TF("deadline", seconds);
    }

    private void Render()
    {
        var phase = _room.State?.Phase;
        int previousScroll = _nextScroll ?? (_showModeGuide || phase == _lastPhase ? _scroll.ScrollVertical : 0);
        _nextScroll = null;
        _lastPhase = phase;
        _clock = null;
        _lastSecond = -1;
        string focused = _nextFocus;
        _nextFocus = null;
        if (focused == null && GetViewport().GuiGetFocusOwner() is Control focus && _body.IsAncestorOf(focus))
            focused = focus.Name.ToString();
        foreach (var child in _body.GetChildren()) { _body.RemoveChild(child); child.QueueFree(); }
        if (!_room.InRoom && _wasInRoom)
        {
            _confirmClose = _history = false;
            _round = -1;
        }
        _wasInRoom = _room.InRoom;

        if (_confirmClose && !_showModeGuide)
        {
            var warning = WorkspaceUi.Card(_body, new Color("faeee5"), WorkspaceUi.Warn);
            Line(warning, _room.IsHost ? T("close_host") : T("close_guest"), 15);
            var actions = Actions(warning);
            ActionButton(actions, "leave", () => { _room.Leave(); QueueFree(); }, caution: true);
            ActionButton(actions, "stay", () => { _confirmClose = false; QueueRender(); });
        }
        if (_room.PendingInvite != 0)
        {
            var invite = WorkspaceUi.Card(_body, WorkspaceUi.Soft, WorkspaceUi.Accent);
            Line(invite, T("invite_received"), 16);
            var actions = Actions(invite);
            ulong code = _room.PendingInvite;
            ActionButton(actions, "join_invite", () =>
            {
                if (_showModeGuide) SetModeGuide(false);
                _room.DismissInvite();
                _room.Leave();
                _steam = true;
                _room.OpenSteam(false, _name, code);
            }, primary: true);
            ActionButton(actions, "dismiss_invite", _room.DismissInvite);
        }
        if (_room.Status is { } status) Line(_body, T("status." + status), 14, WorkspaceUi.Warn);
        if (_showModeGuide) RenderModeGuide();
        else if (!_room.InRoom) RenderConnection();
        else if (_room.State is { } state) RenderRoom(state);
        else ActionButton(_body, "cancel_connection", () => _room.Leave(), caution: true);

        _scroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, previousScroll);
        if (focused != null && _body.FindChild(focused, true, false) is Control replacement && replacement is not BaseButton { Disabled: true })
            replacement.CallDeferred(Control.MethodName.GrabFocus);
    }

    private void RenderConnection()
    {
        WorkspaceUi.Heading(_body, T("pick_connection"), T("intro"));
        var transports = Actions(_body);
        ActionButton(transports, "lan", () => { _steam = false; QueueRender(); }, primary: !_steam);
        ActionButton(transports, "steam", () => { _room.StopLanSearch(); _steam = true; QueueRender(); }, primary: _steam);
        ActionButton(transports, "mode_guide", () => SetModeGuide(true));
        var card = WorkspaceUi.Card(_body);
        Entry(card, "name", _name, value => _name = value, 28, T("unnamed"));
        if (_careerSaveAvailable)
            Picker(card, "office_save", new[] { T("office_continue"), T("office_new") }, _room.ResumeOffice ? 0 : 1, selected => _room.ResumeOffice = selected == 0);
        Line(card, T(_steam ? "steam_help" : "lan_help"), 13, WorkspaceUi.Muted);
        if (_steam)
        {
            if (!SteamManager.Initialized) Line(card, T("status.steam_unavailable"), 14, WorkspaceUi.Warn);
            var host = ActionButton(card, "host", () => _room.OpenSteam(true, _name, 0), primary: true);
            var code = Entry(card, "lobby_code", _lobby, value => _lobby = value, 20);
            void Join()
            {
                ulong.TryParse(_lobby?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out ulong lobby);
                _room.OpenSteam(false, _name, lobby);
            }
            var join = ActionButton(card, "join", Join);
            code.TextSubmitted += _ => { if (!join.Disabled) Join(); };
            host.Disabled = join.Disabled = !SteamManager.Initialized;
        }
        else
        {
            Entry(card, "port", _port, value => _port = value, 5);
            ActionButton(card, "host", () => ConnectLan(true), primary: true);
            var address = Entry(card, "ip", _ip, value => _ip = value, 64, "192.168.1.10");
            ActionButton(card, "join", () => ConnectLan(false));
            address.TextSubmitted += _ => ConnectLan(false);
            var search = ActionButton(card, _room.Searching ? "searching" : "search", _room.SearchLan);
            search.Disabled = _room.Searching;
            foreach (string found in _room.LanRooms.Order())
            {
                var discovered = WorkspaceUi.ActionButton(TF("found_room", found), () => { _ip = found; ConnectLan(false); });
                card.AddChild(discovered);
            }
        }
    }

    private void ConnectLan(bool host)
    {
        string address = _ip.Trim();
        int.TryParse(_port, NumberStyles.None, CultureInfo.InvariantCulture, out int port);
        bool hasAddress = System.Net.IPAddress.TryParse(address, out _);
        if (!host && !hasAddress && System.Net.IPEndPoint.TryParse(address, out var endpoint) && endpoint.Port != 0)
        {
            address = endpoint.Address.ToString();
            port = endpoint.Port;
            hasAddress = true;
        }
        if (port is >= 1024 and <= 65535 && (host || hasAddress))
        {
            _room.OpenLan(host, _name, address, port);
            return;
        }
        _room.ReportStatus("invalid_address");
    }

    private void RenderRoom(StudioMatchState state)
    {
        var card = WorkspaceUi.Card(_body, WorkspaceUi.Soft, WorkspaceUi.Accent);
        var me = state.Players.Single(player => player.Id == _room.LocalId);
        bool planning = state.Phase == StudioMatchPhase.Planning;
        bool lobby = state.Phase == StudioMatchPhase.Lobby;
        if (state.Phase == StudioMatchPhase.Office) { RenderRoster(state); return; }
        WorkspaceUi.Heading(card, lobby ? T("room") : T("mode." + Modes[(int)state.Mode]),
            lobby ? TF(_room.Kind == "steam" ? "room_steam" : "room_lan", _room.Address) : TF("round", state.Round, state.Length));
        var controls = Actions(card);
        if (lobby)
        {
            ActionButton(controls, "copy", () => { DisplayServer.ClipboardSet(_room.Address); _room.ReportStatus("copied"); });
            if (_room.IsHost && _room.Kind == "steam") ActionButton(controls, "invite_friends", _room.InviteFriends);
        }
        ActionButton(controls, "mode_guide", () => SetModeGuide(true));
        if (state.History.Count > 0) ActionButton(controls, _history ? "return_to_match" : "history", () => { _history = !_history; QueueRender(); });
        ActionButton(controls, "leave", RequestClose, caution: true);
        if (!lobby && state.SereneTrack > 0) Line(card, TF("dlc.music_track", state.SereneTrack), 13, WorkspaceUi.Muted);

        if (_history && state.History.Count > 0)
        {
            for (int i = state.History.Count - 1; i >= 0; i--) RenderReleases(state.History[i], i + 1);
            return;
        }
        if (lobby)
        {
            RenderRoster(state);
            RenderLobby(state, me);
            if (state.Mode != StudioMatchMode.Career) RenderDlcLobby(state);
            return;
        }
        else if (planning) RenderPlanning(state, me);
        else RenderResults(state);
        RenderRoster(state);
    }

    private void RenderDlcLobby(StudioMatchState state)
    {
        var dlc = WorkspaceUi.Card(_body);
        WorkspaceUi.Heading(dlc, T("dlc.title"));
        Line(dlc, T(state.Governance ? "dlc.governance_on" : "dlc.governance_off"), 14, WorkspaceUi.Accent);
        Line(dlc, T("dlc.governance_help"), 13, WorkspaceUi.Muted);
        string governanceVersion = state.Players[0].Dlc.Governance;
        if (governanceVersion.Length == 0) Line(dlc, T("dlc.host_missing"), 13, WorkspaceUi.Warn);
        else
        {
            var unmatched = state.Players.Where(p => p.Dlc.Governance != governanceVersion).Select(p => p.Name);
            if (unmatched.Any()) Line(dlc, TF("dlc.version_mismatch", string.Join(", ", unmatched)), 13, WorkspaceUi.Warn);
        }
        if (_room.IsHost)
        {
            var toggle = ActionButton(Actions(dlc), state.Governance ? "dlc.disable_governance" : "dlc.enable_governance",
                () => _room.SetGovernance(!state.Governance));
            toggle.Name = "governance_toggle";
            toggle.Disabled = !state.Governance && !_room.CanEnableGovernance;
        }
        if (_room.CanSelectSerene)
        {
            string[] tracks = new[] { T("dlc.music_local") }.Concat(Enumerable.Range(1, 4).Select(track => TF("dlc.music_track", track))).ToArray();
            Picker(dlc, "dlc.music", tracks, state.SereneTrack, _room.SetSereneTrack).Name = "room_soundtrack";
        }
        else Line(dlc, state.SereneTrack == 0 ? T("dlc.music_local") : TF("dlc.music_track", state.SereneTrack), 13);
        Line(dlc, T(state.SereneTrack > 0 && !_room.CanHearSerene ? "dlc.music_unavailable" : "dlc.music_help"), 13, WorkspaceUi.Muted);
    }

    private void RenderLobby(StudioMatchState state, StudioPlayer me)
    {
        if (_room.IsHost)
        {
            var rules = WorkspaceUi.Card(_body);
            var modes = Modes.Select(m => T("mode." + m)).ToArray();
            Picker(rules, "rules", modes, (int)state.Mode, id => _room.Configure((StudioMatchMode)id, state.Length));
            if (state.Mode == StudioMatchMode.Career) { RenderCareerStart(rules); return; }
            var sizes = StudioMultiplayerMatch.RoundCounts;
            Picker(rules, "rounds", sizes.Select(length => TF("round_count", length)).ToArray(), Array.IndexOf(sizes, state.Length), id => _room.Configure(state.Mode, sizes[id]));
            Line(rules, T("rules." + Modes[(int)state.Mode]), 13, WorkspaceUi.Muted);
            var start = ActionButton(rules, "start", _room.StartMatch, primary: true);
            start.Disabled = !_room.CanStart;
            if (start.Disabled) Line(rules, T("start_help"), 13, WorkspaceUi.Muted);
        }
        else
        {
            var rules = WorkspaceUi.Card(_body);
            WorkspaceUi.Heading(rules, T("mode." + Modes[(int)state.Mode]), state.Mode == StudioMatchMode.Career ? "" : TF("round_count", state.Length));
            Line(rules, T("rules." + Modes[(int)state.Mode]), 13, WorkspaceUi.Muted);
            ActionButton(rules, me.Ready ? "unready" : "ready", _room.Ready, primary: !me.Ready);
        }
    }

    private void RenderCareerStart(Container rules)
    {
        Line(rules, T("rules.career"), 13, WorkspaceUi.Muted);
        var start = ActionButton(rules, "enter_office", _room.StartMatch, primary: true);
        start.Disabled = !_room.CanStart;
        if (start.Disabled) Line(rules, T("start_help_office"), 13, WorkspaceUi.Muted);
    }

    private void RenderPlanning(StudioMatchState state, StudioPlayer me)
    {
        var market = state.Market;
        var card = WorkspaceUi.Card(_body);
        WorkspaceUi.Heading(card, T("market"), T("event." + MarketEvents[market.Event]));
        Line(card, TF(state.Mode == StudioMatchMode.Contracts ? "brief" : "trends", NameOfGenre(market.Trend), NameOfGenre(market.Bonus), NameOfFocus(market.Focus)), 15);
        RenderTeamTarget(card, state);
        _clock = Line(card, TF("deadline", _room.SecondsLeft), 13, WorkspaceUi.Muted);
        if (me.Ready) { Line(card, T("locked"), 15, WorkspaceUi.Accent); return; }
        if (_round != state.Round)
        {
            _round = state.Round; _genre = market.Trend; _focus = market.Focus; _budget = 0;
            _groupAction = StudioGroupAction.None;
        }

        var form = WorkspaceUi.Card(_body);
        WorkspaceUi.Heading(form, T("release_plan"), T("plan_help"));
        var genre = Enumerable.Range(0, Genres.Length).Select(NameOfGenre).ToArray();
        var focus = Enumerable.Range(0, Focuses.Length).Select(NameOfFocus).ToArray();
        var genrePicker = Picker(form, "genre", genre, _genre, id => _genre = id);
        if (state.Mode == StudioMatchMode.Cooperative)
        {
            var actions = Actions(form);
            var reserve = ActionButton(actions, "reserve", () => _room.Reserve(_genre));
            reserve.Disabled = me.Reservation == _genre;
            genrePicker.ItemSelected += id => reserve.Disabled = me.Reservation == id;
            if (me.Reservation >= 0) ActionButton(actions, "clear_reservation", () => _room.Reserve(-1));
            Line(form, T("reservation_help"), 13, WorkspaceUi.Muted);
        }
        var budgetNames = new[] { T("budget.small"), T("budget.medium"), T("budget.large") };
        var budget = Picker(form, "budget", budgetNames, _budget, id => _budget = id);
        var focusPicker = Picker(form, "focus", focus, _focus, id => _focus = id);
        OptionButton group = null;
        if (state.Governance)
        {
            Line(form, TF("dlc.subsidiaries", me.Subsidiaries, me.Subsidiaries * 12), 14, WorkspaceUi.Accent);
            var choices = Enum.GetValues<StudioGroupAction>().Select(GroupActionText).ToArray();
            group = Picker(form, "dlc.group_action", choices, (int)_groupAction, id => _groupAction = (StudioGroupAction)id);
            group.Name = "group_action";
            group.SetItemDisabled((int)StudioGroupAction.Subsidiary, me.Subsidiaries >= 3);
        }
        StudioPlan Plan(int size) => new(_genre, _focus, size, state.Governance ? _groupAction : StudioGroupAction.None);
        var estimate = Line(form, "", 13, WorkspaceUi.Muted);
        var commit = ActionButton(form, "submit", () => _room.Submit(Plan(_budget)), primary: true);
        void Estimate()
        {
            for (int i = 0; i < budgetNames.Length; ++i)
            {
                int price = StudioMultiplayerMatch.Cost(Plan(i), market);
                budget.SetItemText(i, TF("budget_price", budgetNames[i], price));
            }
            var plan = Plan(_budget);
            int cost = StudioMultiplayerMatch.Cost(plan, market);
            commit.Disabled = !StudioMultiplayerMatch.CanAfford(plan, market, me, state.Governance);
            estimate.Text = TF("estimate", cost, me.Cash, T("focus_help." + Focuses[_focus]));
        }
        budget.ItemSelected += _ => Estimate();
        focusPicker.ItemSelected += _ => Estimate();
        if (group != null) group.ItemSelected += _ => Estimate();
        Estimate();
    }

    private void RenderTeamTarget(Container parent, StudioMatchState state)
    {
        if (state.Mode != StudioMatchMode.Cooperative) return;
        Line(parent, TF("team_target", state.TeamProfit, state.TeamTarget, state.Acclaimed, state.AcclaimTarget), 14, WorkspaceUi.Accent);
        parent.AddChild(WorkspaceUi.Progress((double)state.TeamProfit / state.TeamTarget));
    }

    private void RenderResults(StudioMatchState state)
    {
        var summary = WorkspaceUi.Card(_body, WorkspaceUi.Paper, WorkspaceUi.Accent);
        if (state.Abandoned) WorkspaceUi.Heading(summary, T("abandoned"));
        else if (state.Phase == StudioMatchPhase.Finished)
        {
            if (state.Mode == StudioMatchMode.Cooperative) WorkspaceUi.Heading(summary, T(state.TeamVictory ? "team_won" : "team_lost"));
            else WorkspaceUi.Heading(summary, TF("winner", state.Players.FirstOrDefault(p => p.Id == state.Winner)?.Name ?? T("unnamed")));
        }
        else WorkspaceUi.Heading(summary, T("round_results"));
        RenderTeamTarget(summary, state);
        if (_room.IsHost)
        {
            string action = state.Phase == StudioMatchPhase.Finished ? "rematch" : "next_round";
            ActionButton(summary, action, () => { _round = -1; _history = false; _room.Advance(); }, primary: true);
        }
        else Line(summary, T("waiting_host"), 13, WorkspaceUi.Muted);
        if (state.History.Count > 0) RenderReleases(state.History[^1], state.History.Count);
    }

    private void RenderReleases(StudioRelease[] releases, int round)
    {
        var report = WorkspaceUi.Card(_body);
        WorkspaceUi.Heading(report, TF("release_history", round));
        foreach (var release in releases.OrderByDescending(r => r.Points))
        {
            Line(report, TF("release", release.Name, NameOfGenre(release.Plan.Genre), NameOfFocus(release.Plan.Focus), release.Score, release.Sales), 14);
            Line(report, TF("release_profit", release.Profit, release.Points), 13, release.Profit >= 0 ? WorkspaceUi.Accent : WorkspaceUi.Warn);
            if (release.Plan.Group != StudioGroupAction.None || release.Dividends > 0)
                Line(report, TF("dlc.release", GroupActionText(release.Plan.Group), release.Dividends), 13, WorkspaceUi.Muted);
        }
    }

    private void RenderRoster(StudioMatchState state)
    {
        var list = WorkspaceUi.Card(_body);
        WorkspaceUi.Heading(list, TF("players", state.Players.Count(p => p.Connected), StudioMultiplayerMatch.Capacity));
        foreach (var player in state.Players.OrderBy(p => !p.Connected).ThenByDescending(p => p.Points).ThenByDescending(p => p.BestScore).ThenByDescending(p => p.Cash))
        {
            string status = T(!player.Connected ? "offline" : state.Phase == StudioMatchPhase.Lobby && player.Id == _room.HostId ? "host_badge" : player.Ready ? "ready_badge" : "waiting");
            if (state.Mode == StudioMatchMode.Career || state.Phase == StudioMatchPhase.Lobby)
            {
                Line(list, player.Name + " · " + status, 14, WorkspaceUi.Ink);
                continue;
            }
            if (state.Phase == StudioMatchPhase.Planning && state.Mode == StudioMatchMode.Cooperative && player.Connected && player.Reservation >= 0)
                status = TF("reserved", status, NameOfGenre(player.Reservation));
            Line(list, !player.Connected || state.Phase is StudioMatchPhase.Lobby or StudioMatchPhase.Planning
                ? TF("player_status", player.Name, status, player.Cash, player.Fans)
                : TF("player_score", player.Name, player.Points, player.Cash, player.Fans), 14, player.Connected ? WorkspaceUi.Ink : WorkspaceUi.Muted);
        }
    }

    private void RenderModeGuide()
    {
        ActionButton(Actions(_body), "back_from_guide", () => SetModeGuide(false));
        WorkspaceUi.Heading(_body, T("mode_guide"), T("intro"));
        Line(_body, T("guide.dlc"), 13, WorkspaceUi.Muted);
        var state = _room.State;
        if (state != null) Line(_body, TF("guide.current_mode", T("mode." + Modes[(int)state.Mode])), 14, WorkspaceUi.Accent);
        if (state?.Phase == StudioMatchPhase.Planning)
            _clock = Line(_body, TF("deadline", _room.SecondsLeft), 13, WorkspaceUi.Muted);

        for (int i = 0; i < Modes.Length; i++)
        {
            string mode = Modes[i];
            var card = WorkspaceUi.Card(_body, rail: state != null && i == (int)state.Mode ? WorkspaceUi.Accent : null);
            card.Name = "ModeGuide_" + mode;
            WorkspaceUi.Heading(card, T("mode." + mode), T("rules." + mode));
            if (i == (int)StudioMatchMode.Career) continue;
            Line(card, T("guide.win"), 14, WorkspaceUi.Accent);
            Line(card, T("guide.win." + mode), 13);
            Line(card, T("guide.first_pick"), 14, WorkspaceUi.Accent);
            Line(card, T("guide.first_pick." + mode), 13);
        }
    }

    private static string GroupActionText(StudioGroupAction action) => T("dlc.group." + action.ToString().ToLowerInvariant());
    private static string NameOfGenre(int index) => T("genre." + Genres[index]);
    private static string NameOfFocus(int index) => T("focus." + Focuses[index]);
    private static HFlowContainer Actions(Container container) { var flow = WorkspaceUi.Actions(); container.AddChild(flow); return flow; }
    private static Label Line(Container parent, string text, int size, Color? color = null)
    {
        var label = WorkspaceUi.Text(text, size, color);
        parent.AddChild(label);
        return label;
    }

    private static Button ActionButton(Container parent, string key, Action action, bool primary = false, bool caution = false)
    {
        var button = WorkspaceUi.ActionButton(T(key), action, primary, caution);
        button.Name = key;
        parent.AddChild(button);
        return button;
    }

    private static LineEdit Entry(Container parent, string key, string value, Action<string> changed, int maxLength, string hint = null)
    {
        Line(parent, T(key), 13);
        var input = new LineEdit { Name = key, Text = value ?? "", MaxLength = maxLength, PlaceholderText = hint ?? "", CustomMinimumSize = new(0, 33) };
        input.TextChanged += text => changed(text);
        parent.AddChild(input);
        return input;
    }

    private static OptionButton Picker(Container parent, string key, string[] choices, int selected, Action<int> changed)
    {
        Line(parent, T(key), 13);
        var option = new OptionButton { Name = key, FitToLongestItem = false };
        global::Theme.StyleOptionButton(option);
        WorkspaceUi.ButtonStyle(option);
        foreach (string choice in choices) option.AddItem(choice);
        option.Select(selected);
        option.ItemSelected += id => changed((int)id);
        parent.AddChild(option);
        return option;
    }
}
