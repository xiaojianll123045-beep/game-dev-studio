using System;
using System.Linq;
using Godot;

internal sealed record StudioNetworkRelease(string Title, GameGenre Genre, Platform Platform, int Month, int Score)
{
    internal bool Valid => StudioCareerPresence.DisplayText(Title) && Enum.IsDefined(Genre) && Enum.IsDefined(Platform)
        && Month >= 0 && Score is >= 0 and <= 100;
}

internal sealed record StudioCareerPresence(string Company, string Founder, long Cash, int Fans, int Staff,
    int Month, int Releases, StudioNetworkRelease[] Games, int CampaignStartYear)
{
    public string ExactCash { get; init; }
    internal StudioCareerPresence PublicView() => this with { Cash = 0, ExactCash = null, Staff = 0, Games = (StudioNetworkRelease[])Games.Clone() };
    internal static bool DisplayText(string text) => text is { Length: > 0 and <= 120 } && !text.Any(char.IsControl);
    internal bool Valid => DisplayText(Company) && DisplayText(Founder) && Fans >= 0 && Staff >= 0 && Month >= 0
        && CampaignStartYear is >= 1 and <= 9999
        && (ExactCash == null || OpeningAmount.TryRead(ExactCash, out _, true))
        && Games is { Length: <= 5 } && Releases >= Games.Length && Games.All(g => g?.Valid == true && g.Month <= Month);

    internal long MonthInCampaign(int month, int targetStartYear) => (long)month + (CampaignStartYear - targetStartYear) * 12;

    internal bool SameAs(StudioCareerPresence other) => other != null && Company == other.Company && Founder == other.Founder
        && Cash == other.Cash && ExactCash == other.ExactCash && Fans == other.Fans && Staff == other.Staff && Month == other.Month && Releases == other.Releases
        && CampaignStartYear == other.CampaignStartYear && Games.SequenceEqual(other.Games);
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
        return new(Clean(Founder.CompanyName), Clean(Founder.Name), 0, _fanMgr.TotalFans,
            0, GameMonth, titles.Count, latest, CampaignStartYear);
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
            StudioOfficeDesk.Draw(list,room);
            foreach (var player in room.State.Players.Where(p => p.Connected))
            {
                var card = WorkspaceUi.Card(list);
                string title = player.Name + (player.Id == room.HostId ? " · " + Loc.Tr("multiplayer.host_badge") : "");
                var office = player.Office;
                WorkspaceUi.Heading(card, title, office == null ? Loc.Tr("multiplayer.office_creating") : office.Company + " · " + office.Founder);
                if (office == null) continue;
                card.AddChild(WorkspaceUi.Text(Loc.TrF("multiplayer.office_stats", player.Id == room.LocalId ? _res.ExactCash ?? _res.Money.ToString("N0") : "—", office.Fans,
                    player.Id == room.LocalId ? _empMgr.Employees.Count.ToString() : "—", office.Releases)));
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
