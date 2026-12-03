using System;
using System.Linq;
using Godot;

internal sealed record StudioNetworkRelease(string Title, GameGenre Genre, Platform Platform, int Month, int Score)
{
    internal bool Valid => StudioCareerPresence.DisplayText(Title) && Enum.IsDefined(Genre) && Enum.IsDefined(Platform)
        && Month >= 0 && Score is >= 0 and <= 100;
}

internal sealed record StudioCareerPresence(string Company, string Founder, long Cash, int Fans, int Staff,
    int Month, int Releases, StudioNetworkRelease[] Games)
{
    internal static bool DisplayText(string text) => text is { Length: > 0 and <= 120 } && !text.Any(char.IsControl);
    internal bool Valid => DisplayText(Company) && DisplayText(Founder) && Fans >= 0 && Staff >= 0 && Month >= 0
        && Games is { Length: <= 5 } && Releases >= Games.Length && Games.All(g => g?.Valid == true && g.Month <= Month);

    internal bool SameAs(StudioCareerPresence other) => other != null && Company == other.Company && Founder == other.Founder
        && Cash == other.Cash && Fans == other.Fans && Staff == other.Staff && Month == other.Month && Releases == other.Releases
        && Games.SequenceEqual(other.Games);
}

public partial class StudioMultiplayer
{
    internal bool ResumeOffice { get; set; } = true;
    private StudioCareerPresence _lastOffice;
    private long _nextOfficeUpdate;

    private void UpdateOffice(StudioCareerPresence office)
    {
        if (!office.Valid || office.SameAs(_lastOffice)) return;
        if (_hosting)
        {
            _match.Find(LocalId).Office = office;
            Publish();
        }
        else if (!Send(HostId, StudioMessageKind.Office, office: office)) return;
        _lastOffice = office;
    }
}

public partial class GameManager
{
    internal StudioCareerPresence NetworkPresence()
    {
        if (Founder?.HasCreated != true || _res == null || _devMgr == null) return null;
        static string Clean(string name)
        {
            string clean = new string((name ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
            return clean.Length == 0 ? Loc.Tr("multiplayer.unnamed") : GameTitles.LimitName(clean);
        }
        var titles = _devMgr.CompletedProjects.Where(p => p.IsReleased && GameDevManager.IsMarketEdition(p)).ToList();
        var latest = titles.AsEnumerable().Reverse().Take(5).Select(p => new StudioNetworkRelease(Clean(GameTitles.DisplayName(p)),
            p.Genre, p.Platform, p.OriginalReleaseMonth, p.ReleaseReviewScore)).ToArray();
        return new(Clean(Founder.CompanyName), Clean(Founder.Name), (long)_res.Money, _fanMgr.TotalFans,
            _empMgr.Employees.Count, GameMonth, titles.Count, latest);
    }

    private void BuildOfficeRosterButton()
    {
        var room = StudioMultiplayer.Instance;
        if (room == null) return;
        var button = DeskButton(_desk, "", () => { if (CanUseDeskWindows) ShowOfficePlayers(); },
            16, 310, 292, 28, DeskTeal, DeskPaper);
        button.Name = "OfficePlayers";
        void Refresh()
        {
            var players = room.State?.Players.Where(p => p.Connected).ToArray();
            if (players == null)
            {
                button.Text = Loc.Tr("multiplayer.office_offline");
                button.TooltipText = Loc.Tr("multiplayer.office_offline_help");
                return;
            }
            string names = string.Join(", ", players.Where(p => p.Id != room.LocalId).Select(p => p.Name));
            button.Text = Loc.TrF("multiplayer.players", players.Length, StudioMultiplayerMatch.Capacity) + (names.Length == 0 ? "" : " · " + names);
            button.TooltipText = string.Join("\n", players.Select(p => p.Name));
        }
        room.Changed += Refresh;
        button.TreeExiting += () => room.Changed -= Refresh;
        Refresh();
    }

    private void ShowOfficePlayers()
    {
        var room = StudioMultiplayer.Instance;
        var panel = MakeWorkspaceWindow(Loc.Tr("multiplayer.office_players"), new(560, 480), new(320, 240));
        var scroll = AddScroll(panel);
        var body = WorkspaceUi.Stack();
        scroll.AddChild(body);
        if (room is { IsHost: true, Kind: "steam" })
            body.AddChild(WorkspaceUi.ActionButton(Loc.Tr("multiplayer.invite_friends"), room.InviteFriends));
        var list = WorkspaceUi.Stack();
        body.AddChild(list);
        void Refresh()
        {
            WorkspaceUi.Clear(list);
            if (room?.State == null) { list.AddChild(WorkspaceUi.Text(Loc.Tr("multiplayer.office_offline_help"))); return; }
            list.AddChild(WorkspaceUi.Text(Loc.TrF(room.Kind == "steam" ? "multiplayer.room_steam" : "multiplayer.room_lan", room.Address)));
            foreach (var player in room.State.Players.Where(p => p.Connected))
            {
                var card = WorkspaceUi.Card(list);
                string title = player.Name + (player.Id == room.HostId ? " · " + Loc.Tr("multiplayer.host_badge") : "");
                var office = player.Office;
                WorkspaceUi.Heading(card, title, office == null ? Loc.Tr("multiplayer.office_creating") : office.Company + " · " + office.Founder);
                if (office == null) continue;
                card.AddChild(WorkspaceUi.Text(Loc.TrF("multiplayer.office_stats", office.Cash, office.Fans, office.Staff, office.Releases)));
                foreach (var game in office.Games)
                    card.AddChild(WorkspaceUi.Text(Loc.TrF("multiplayer.office_release", game.Title, game.Score), 13, WorkspaceUi.Muted));
            }
        }
        if (room != null)
        {
            room.Changed += Refresh;
            panel.TreeExiting += () => room.Changed -= Refresh;
        }
        Refresh();
    }
}
