using System;
using System.Collections.Generic;
using System.Linq;

internal enum StudioMatchMode { Career, Rivalry, Cooperative, Contracts }
internal enum StudioMatchPhase { Lobby, Planning, Results, Finished, Office }

internal enum StudioGroupAction { None, Quality, Publishing, Subsidiary }

internal sealed record StudioDlcVersions(string Governance = "", string Serene = "")
{
    internal bool Valid => ValidVersion(Governance) && ValidVersion(Serene);
    private static bool ValidVersion(string version) => version is { Length: <= 32 }
        && version.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_');
}

internal sealed record StudioPlan(int Genre, int Focus, int Budget, StudioGroupAction Group = StudioGroupAction.None);
internal sealed record StudioMarket(int Trend, int Bonus, int Focus, int Event);
internal sealed record StudioRelease(ulong Player, string Name, StudioPlan Plan, int Score, int Sales, int Profit, int Points, int Dividends = 0);

internal sealed class StudioPlayer
{
    public ulong Id { get; set; }
    public string Name { get; set; }
    public bool Connected { get; set; } = true;
    public bool Ready { get; set; }
    public int Reservation { get; set; } = -1;
    public int Cash { get; set; } = 160;
    public int Fans { get; set; }
    public int Points { get; set; }
    public int Releases { get; set; }
    public int BestScore { get; set; }
    public StudioDlcVersions Dlc { get; set; } = new();
    public int Subsidiaries { get; set; }
    public StudioCareerPresence Office { get; set; }
}

internal sealed class StudioMatchState
{
    public StudioMatchMode Mode { get; set; }
    public StudioMatchPhase Phase { get; set; }
    public int Length { get; set; } = 6;
    public int Round { get; set; }
    public int TeamTarget { get; set; }
    public int TeamProfit { get; set; }
    public int Acclaimed { get; set; }
    public int AcclaimTarget { get; set; }
    public bool TeamVictory { get; set; }
    public bool Abandoned { get; set; }
    public ulong Winner { get; set; }
    public bool Governance { get; set; }
    public int SereneTrack { get; set; }
    public StudioMarket Market { get; set; }
    public List<StudioPlayer> Players { get; set; } = new();
    public List<StudioRelease[]> History { get; set; } = new();
}

internal sealed class StudioMultiplayerMatch
{
    internal const int Capacity = 4;
    internal static readonly int[] RoundCounts = { 4, 6, 8 };
    internal static readonly int[] BudgetCosts = { 26, 52, 85 };
    private readonly Dictionary<ulong, StudioPlan> _plans = new();
    private readonly Random _market;
    public StudioMatchState State { get; } = new() { Mode = StudioMatchMode.Career };

    public StudioMultiplayerMatch(int seed) => _market = new Random(seed);

    internal StudioMatchState Observe(ulong viewer) => new()
    {
        Mode = State.Mode, Phase = State.Phase, Length = State.Length, Round = State.Round,
        TeamTarget = State.TeamTarget, TeamProfit = State.TeamProfit, Acclaimed = State.Acclaimed,
        AcclaimTarget = State.AcclaimTarget, TeamVictory = State.TeamVictory, Abandoned = State.Abandoned,
        Winner = State.Winner, Governance = State.Governance, SereneTrack = State.SereneTrack, Market = State.Market,
        History = State.History.Select(row => (StudioRelease[])row.Clone()).ToList(),
        Players = State.Players.Select(player => new StudioPlayer {
            Id = player.Id, Name = player.Name, Connected = player.Connected, Ready = player.Ready,
            Reservation = player.Reservation, Cash = player.Id == viewer ? player.Cash : 0,
            Fans = player.Fans, Points = player.Points, Releases = player.Releases, BestScore = player.BestScore,
            Dlc = player.Dlc, Subsidiaries = player.Id == viewer ? player.Subsidiaries : 0,
            Office = player.Office?.PublicView()
        }).ToList()
    };

    public bool CanEnableGovernance => State.Players.Count != 0 && State.Players[0].Dlc.Governance.Length != 0
        && State.Players.All(p => p.Dlc.Governance == State.Players[0].Dlc.Governance);

    public bool SetGovernance(bool enabled)
    {
        if (State.Phase != StudioMatchPhase.Lobby || State.Governance == enabled || (enabled && !CanEnableGovernance)) return false;
        State.Governance = enabled;
        foreach (var player in State.Players) player.Ready = false;
        return true;
    }

    public bool SetSereneTrack(int track)
    {
        if (State.Players.Count == 0 || State.Players[0].Dlc.Serene.Length == 0 || track is < 0 or > 4 || State.SereneTrack == track) return false;
        State.SereneTrack = track;
        return true;
    }

    public bool Add(ulong id, string name, StudioDlcVersions dlc = null)
    {
        if (State.Phase is not (StudioMatchPhase.Lobby or StudioMatchPhase.Office) || State.Players.Count >= Capacity || Find(id) != null) return false;
        if (dlc != null && !dlc.Valid) return false;
        State.Players.Add(new StudioPlayer { Id = id, Name = name, Dlc = dlc ?? new() });
        if (State.Governance && !CanEnableGovernance) SetGovernance(false);
        return true;
    }

    public StudioPlayer Find(ulong id) => State.Players.Find(player => player.Id == id);

    public bool Remove(ulong id)
    {
        if (Find(id) is not { } player || !player.Connected) return false;
        if (State.Phase is StudioMatchPhase.Lobby or StudioMatchPhase.Office) State.Players.Remove(player);
        else
        {
            player.Connected = false;
            _plans.Remove(id);
            if (State.Phase == StudioMatchPhase.Planning && Active().Count() >= 2 && Active().All(p => p.Ready)) Resolve();
            else if (State.Phase != StudioMatchPhase.Finished && Active().Count() < 2)
            {
                State.Abandoned = true;
                State.Phase = StudioMatchPhase.Finished;
            }
        }
        return true;
    }

    public bool Configure(StudioMatchMode mode, int length)
    {
        if (State.Phase != StudioMatchPhase.Lobby || !Enum.IsDefined(mode) || !RoundCounts.Contains(length)) return false;
        State.Mode = mode;
        if (mode == StudioMatchMode.Career) { State.Governance = false; State.SereneTrack = 0; }
        State.Length = length;
        foreach (var player in State.Players) player.Ready = false;
        return true;
    }

    public bool Ready(ulong id, bool? ready)
    {
        if (State.Phase != StudioMatchPhase.Lobby || Find(id) is not { Connected: true } player) return false;
        bool desired = ready ?? !player.Ready;
        if (desired == player.Ready) return false;
        player.Ready = desired;
        return true;
    }

    public bool CanStart(ulong host) => State.Phase == StudioMatchPhase.Lobby && (State.Mode == StudioMatchMode.Career || State.Players.Count >= 2)
        && State.Players.All(player => player.Id == host || player.Ready);

    public bool Start(ulong host)
    {
        if (!CanStart(host)) return false;
        if (State.Mode == StudioMatchMode.Career)
        {
            State.Phase = StudioMatchPhase.Office;
            return true;
        }
        int playerCount = State.Players.Count;
        State.TeamTarget = playerCount * State.Length * 25;
        State.AcclaimTarget = playerCount + State.Length / 2;
        NextRound();
        return true;
    }

    public bool Submit(ulong id, int round, StudioPlan plan)
    {
        if (State.Phase != StudioMatchPhase.Planning || round != State.Round || Find(id) is not { Connected: true, Ready: false } player
            || plan == null || (uint)plan.Genre >= 5 || (uint)plan.Focus >= 4 || (uint)plan.Budget >= BudgetCosts.Length
            || !CanAfford(plan, State.Market, player, State.Governance)) return false;
        _plans.Add(id, plan);
        player.Ready = true;
        if (Active().All(p => p.Ready)) Resolve();
        return true;
    }

    public bool Reserve(ulong id, int round, int genre)
    {
        if (State.Mode != StudioMatchMode.Cooperative || State.Phase != StudioMatchPhase.Planning || State.Round != round
            || Find(id) is not { Connected: true, Ready: false } player || genre is < -1 or > 4 || player.Reservation == genre) return false;
        player.Reservation = genre;
        return true;
    }

    public bool SettleOverdueRound()
    {
        if (State.Phase != StudioMatchPhase.Planning) return false;
        foreach (var player in Active().Where(p => !p.Ready))
        {
            _plans.Add(player.Id, new StudioPlan(player.Reservation >= 0 ? player.Reservation : State.Market.Bonus, 2, 0));
            player.Ready = true;
        }
        Resolve();
        return true;
    }

    public bool Advance()
    {
        if (State.Phase == StudioMatchPhase.Results) NextRound();
        else if (State.Phase == StudioMatchPhase.Finished) Reset();
        else return false;
        return true;
    }

    private IEnumerable<StudioPlayer> Active() => State.Players.Where(player => player.Connected);

    private void NextRound()
    {
        ++State.Round;
        int trend = _market.Next(5);
        State.Market = new StudioMarket(trend, (trend + 1 + _market.Next(4)) % 5, _market.Next(4), _market.Next(4));
        State.Phase = StudioMatchPhase.Planning;
        _plans.Clear();
        foreach (var player in State.Players)
        {
            player.Ready = false;
            player.Reservation = -1;
        }
    }

    internal static int Cost(StudioPlan plan, StudioMarket market) => BudgetCosts[plan.Budget]
        + (market.Event == 2 && plan.Focus != 2 ? 8 : 0) + (plan.Focus == 3 ? 13 : 0)
        + (plan.Group switch { StudioGroupAction.None => 0, StudioGroupAction.Subsidiary => 30, _ => 12 });

    internal static bool CanAfford(StudioPlan plan, StudioMarket market, StudioPlayer player, bool governance) =>
        Enum.IsDefined(plan.Group) && (plan.Group == StudioGroupAction.None || governance)
        && (plan.Group != StudioGroupAction.Subsidiary || player.Subsidiaries < 3)
        && ((plan.Budget == 0 && plan.Group == StudioGroupAction.None) || player.Cash >= Cost(plan, market));

    private void Resolve()
    {
        var picks = Active().Select(player => (player, plan: _plans[player.Id])).ToArray();
        var market = State.Market;
        bool shared = State.Mode == StudioMatchMode.Cooperative;
        int variety = picks.Select(p => p.plan.Genre).Distinct().Count();
        var releases = new List<StudioRelease>();
        // Draw randomness in stable seat order, irrespective of submission order.
        foreach (var (player, plan) in picks)
        {
            int competing = picks.Count(p => p.plan.Genre == plan.Genre) - 1;
            int cost = Cost(plan, market);
            int dividends = player.Subsidiaries * 12;
            if (plan.Group == StudioGroupAction.Subsidiary) player.Subsidiaries++;
            bool trend = plan.Genre == market.Trend, niche = plan.Genre == market.Bonus, brief = plan.Focus == market.Focus;
            int score = Math.Clamp(57 + plan.Budget * 7 + (brief ? 8 : 0) + (plan.Focus == 0 ? 5 : plan.Focus == 2 ? 9 : 0)
                + (market.Event == 3 && plan.Focus == 2 ? 5 : 0) + (plan.Group == StudioGroupAction.Quality ? 8 : 0) + _market.Next(-6, 7), 0, 100);
            int sales = Math.Max(4, 24 + (score - 55) + (trend ? 30 : niche ? 14 : 0) + (plan.Focus == 3 ? 25 : plan.Focus == 1 && (trend || niche) ? 19 : 0)
                + Math.Min(22, player.Fans / 7) + (shared ? (variety - 1) * 7 : -competing * 15)
                + (market.Event == 1 && niche ? 18 : 0) + (market.Event == 0 ? 9 : 0) + (plan.Group == StudioGroupAction.Publishing ? 18 : 0));
            int bonus = State.Mode == StudioMatchMode.Contracts ? (trend && brief ? 34 : trend || brief ? 12 : 0) : 0;
            int profit = sales + bonus + dividends - cost;
            int points = State.Mode == StudioMatchMode.Contracts
                ? (trend && brief ? 14 : trend || brief ? 6 : 0) + score / 15 + Math.Max(0, profit / 15)
                : profit + score / 3;
            player.Cash = Math.Max(0, player.Cash + profit);
            player.Fans += Math.Max(0, (score - 46) / 2) + (plan.Focus == 3 ? 7 : 0);
            player.Points += points;
            player.Releases++;
            player.BestScore = Math.Max(player.BestScore, score);
            State.TeamProfit += profit;
            if (score >= 80) State.Acclaimed++;
            releases.Add(new StudioRelease(player.Id, player.Name, plan, score, sales, profit, points, dividends));
        }
        State.History.Add(releases.ToArray());
        if (State.Round < State.Length)
        {
            State.Phase = StudioMatchPhase.Results;
            return;
        }
        State.Phase = StudioMatchPhase.Finished;
        State.TeamVictory = shared && State.TeamProfit >= State.TeamTarget && State.Acclaimed >= State.AcclaimTarget;
        if (!shared)
        {
            uint tieSeed = (uint)_market.Next();
            State.Winner = Active().OrderByDescending(p => p.Points).ThenByDescending(p => p.BestScore)
                .ThenByDescending(p => p.Cash).ThenBy(p => (uint)p.Id ^ tieSeed).First().Id;
        }
    }

    private void Reset()
    {
        State.Players.RemoveAll(p => !p.Connected);
        foreach (var player in State.Players)
        {
            player.Ready = false;
            player.Reservation = -1;
            player.Cash = 160;
            player.Subsidiaries = 0;
            player.Fans = player.Points = player.Releases = player.BestScore = 0;
        }
        _plans.Clear();
        State.History.Clear();
        State.Round = State.TeamProfit = State.Acclaimed = 0;
        State.Abandoned = State.TeamVictory = false;
        State.Winner = 0;
        State.Market = null;
        State.Phase = StudioMatchPhase.Lobby;
    }
}
