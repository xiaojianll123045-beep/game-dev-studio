using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

internal sealed record EndingDefinition(string Id, bool Hidden = false)
{
    private string FranchiseText(string field) => VictoryManager.IsFranchiseEnding(Id)
        ? DlcText.AchievementField(DlcManager.Loaded.FirstOrDefault(pack => pack.Id == GameManager.FranchiseSlot), Id, field) : null;
    internal string Title => FranchiseText("name") ?? Loc.Tr($"ending.{Id}.title");
    internal string Description => FranchiseText("description") ?? Loc.Tr($"ending.{Id}.desc");
    internal string Scene => Loc.Tr($"ending.{Id}.scene");
}

public partial class VictoryManager : Node
{
    internal const string Comeback = "ending_last_light", Research = "ending_open_source",
        Publisher = "ending_publisher", Takeover = "ending_boardroom", Hosting = "ending_servers",
        Travel = "ending_last_record", Bankruptcy = "ending_bankruptcy", EmptyOffice = "ending_empty_office";
    internal const string FranchiseIndependent = "ending_franchise_independent", FranchiseMedia = "ending_franchise_media",
        FranchiseReturn = "ending_franchise_return";
    internal static readonly EndingDefinition[] Endings = {
        new(Comeback), new(Research), new(Publisher), new(Takeover), new(Hosting), new(Travel, true),
        new("ending_hall_of_fame"), new("ending_industry_giant"), new("ending_tech_pioneer"),
        new("ending_100m_copies"), new("ending_legendary_studio"), new("ending_eternal"), new(Bankruptcy, true), new(EmptyOffice, true),
        new(FranchiseIndependent), new(FranchiseMedia), new(FranchiseReturn)
    };

    internal sealed class Progress
    {
        public Dictionary<string, string> Ready { get; set; } = new();
        public HashSet<string> AiBreakthroughs { get; set; } = new();
        public HashSet<string> ResearchEngines { get; set; } = new();
        public HashSet<string> PartnerStudios { get; set; } = new();
        public string WinningPartner { get; set; } = "";
        public Dictionary<string, int> RetainedStudios { get; set; } = new();
        public string PendingTakeover { get; set; } = "";
        public bool FinancialCrisis { get; set; }
        public float WageArrears { get; set; }
        public string ComebackTitle { get; set; } = "";
        public int ProfitableMonths { get; set; }
        public int HostingMonths { get; set; }
        public int LastClose { get; set; } = -1;
        public Dictionary<string, string> Viewed { get; set; } = new();
    }

    private GameManager _game;
    private GameDevManager _development;
    private CompetitorAI _competitors;
    private TechManager _technology;
    private ResourceManager _resources;
    private Progress _progress = new();

    public override void _Ready()
    {
        _game = GetParent<GameManager>();
        _development = _game.GetNode<GameDevManager>("GameDevManager");
        _competitors = _game.GetNode<CompetitorAI>("CompetitorAI");
        _technology = _game.GetNode<TechManager>("TechManager");
        _resources = _game.GetNode<ResourceManager>("ResourceManager");
    }

    internal static bool IsFranchiseEnding(string id) => id is FranchiseIndependent or FranchiseMedia or FranchiseReturn;
    internal static IEnumerable<EndingDefinition> DisplayedEndings => Endings.Where(ending =>
        !IsFranchiseEnding(ending.Id) || DlcManager.IsDlcEnabled(GameManager.FranchiseSlot) || EndingAlbum.Available(ending.Id));
    internal static bool IsKnown(string id) => Endings.Any(ending => ending.Id == id);
    internal bool Ready(EndingDefinition ending) => EndingAlbum.Viewed(ending.Id) ||
        (ending.Id == Travel ? RecordCollection.Complete : _progress.Ready.ContainsKey(ending.Id));
    internal string Detail(string id) => _progress.Ready.GetValueOrDefault(id) ?? EndingAlbum.Detail(id);
    internal string Status(string id) => id switch
    {
        Comeback => Loc.TrF("ending.recovery_progress", _progress.WageArrears, _progress.ProfitableMonths),
        Publisher => Loc.TrF("ending.publisher_progress", _progress.PartnerStudios.Count),
        Hosting => Loc.TrF("ending.hosting_progress", _progress.HostingMonths),
        _ => ""
    };
    internal string PendingTakeover => _progress.PendingTakeover;
    internal string WinningPartner => _progress.WinningPartner;
    internal bool CanYieldSpeech => _progress.PartnerStudios.Count >= 3 && WinningPartner.Length > 0 && !_progress.Ready.ContainsKey(Publisher);
    internal IEnumerable<GameEngine> ResearchCandidates => _game.Engines.Where(engine => _progress.ResearchEngines.Contains(engine.Name));

    private void Offer(string id, string detail = "")
    {
        if (!_progress.Ready.TryAdd(id, detail) || !EndingAlbum.Unlock(id, detail)) return;
        _game.ShowToast(Loc.Tr("ending.ready"), new EndingDefinition(id).Title, new Color("378a81"));
    }

    internal void OfferExpansionEnding(string id, string detail) => Offer(id, detail);

    internal bool View(EndingDefinition ending)
    {
        if (!Ready(ending)) return false;
        if (ending.Id == Travel) return TravelEnding.Show(_game);
        return EndingScreening.TryShow(_game, ending, Detail(ending.Id));
    }

    internal void RecordViewed(string id, string detail)
    {
        _progress.Viewed.TryAdd(id, detail);
        EndingAlbum.MarkViewed(id, detail);
        _game.GetNode<AchievementManager>("AchievementManager").UnlockExternalAchievement(id);
    }

    internal void ReconcileAchievements()
    {
        foreach (var ending in Endings)
            if (EndingAlbum.Viewed(ending.Id)) RecordViewed(ending.Id, EndingAlbum.Detail(ending.Id));
    }

    internal string SerializeState() => JsonSerializer.Serialize(_progress);

    internal static Progress ReadProgress(JsonElement root)
    {
        if (!root.TryGetProperty("endings", out var block)) return new();
        var progress = block.Deserialize<Progress>();
        if (progress is null || progress.Ready == null || progress.Viewed == null || progress.AiBreakthroughs == null ||
            progress.ResearchEngines == null || progress.PartnerStudios == null || progress.RetainedStudios == null ||
            progress.ComebackTitle == null || progress.PendingTakeover == null || progress.WinningPartner == null ||
            !float.IsFinite(progress.WageArrears) || progress.WageArrears < 0 || progress.ProfitableMonths < 0 ||
            progress.HostingMonths < 0 || progress.LastClose < -1 || progress.Ready.Keys.Any(id => !IsKnown(id)) ||
            progress.Viewed.Keys.Any(id => !IsKnown(id))) throw new JsonException("Invalid ending progress");
        return progress;
    }

    internal void Restore(JsonElement root)
    {
        _progress = ReadProgress(root);
        foreach (var project in _development.PublishedProjects.Where(project => project.IsReleased))
            NotePartnerLaunch(project);
        EndingAlbum.Import(_progress);
        ReconcileAchievements();
    }

    internal void PayPayroll(float payroll)
    {
        if (payroll > 0 && !_resources.SpendMoney(payroll, "salary"))
        {
            _progress.WageArrears += payroll;
            _game.ShowToast(Loc.Tr("ending.payroll_due"), Loc.TrF("ending.payroll_due_note", _progress.WageArrears), new Color("aa635a"));
            _progress.FinancialCrisis = true;
        }
        if (_progress.WageArrears > 0 && _resources.SpendMoney(_progress.WageArrears, "salary"))
            _progress.WageArrears = 0;
    }

    internal void NoteLayoff(float payrollBeforeLayoff)
    {
        if (_resources.Money < payrollBeforeLayoff) _progress.FinancialCrisis = true;
    }

    internal void NoteAiResearch(string id)
    {
        if (TechTreeData.AllTech.TryGetValue(id, out var tech) && tech.Level >= 3)
            _progress.AiBreakthroughs.Add(id);
    }

    internal void NoteOwnLaunch(GameProject game)
    {
        if (!AchievementManager.IsReleasedTitle(game)) return;
        if (_progress.FinancialCrisis && _progress.ComebackTitle.Length == 0 && game.ReleaseReviewScore >= 80)
        {
            _progress.ComebackTitle = game.Name;
            _progress.ProfitableMonths = 0;
        }
        if (_game.Engines.FirstOrDefault(engine => engine.Name == game.EngineName) is { } match &&
            (match.AppliedTechs.Any(_progress.AiBreakthroughs.Contains) || GameComponentDB.GetAllWithMods().Any(component =>
                game.EquippedComponents.Contains(component.Id) && component.RequiredTech != null && _progress.AiBreakthroughs.Contains(component.RequiredTech))))
            _progress.ResearchEngines.Add(match.Name);
        CheckMilestones();
    }

    internal void PublishResearch(GameEngine engine)
    {
        if (!ResearchCandidates.Contains(engine)) return;
        if (engine.BizModel != EngineBizModel.OpenSource)
        {
            engine.BizModel = EngineBizModel.OpenSource;
            engine.Reputation += 20;
            _game.GetNode<AchievementManager>("AchievementManager").TrackLicense(engine);
        }
        EvaluateResearch();
    }

    private void EvaluateResearch()
    {
        var open = ResearchCandidates.FirstOrDefault(engine => engine.BizModel == EngineBizModel.OpenSource);
        if (open != null) Offer(Research, open.Name);
    }

    internal void NotePartnerLaunch(GameDevManager.PublishedProject game) => _progress.PartnerStudios.Add(game.StudioName);

    internal void YieldSpeech()
    {
        if (CanYieldSpeech) Offer(Publisher, WinningPartner);
    }

    internal void SetTakeoverTarget(AIStudio studio) => _progress.PendingTakeover = studio.Name;
    internal bool HasPendingTakeover => _progress.PendingTakeover.Length != 0;
    internal bool IsRetained(string studio) => _progress.RetainedStudios.ContainsKey(studio);

    internal void ResolveTakeover(bool retain)
    {
        var studio = _competitors.Studios.Find(candidate => candidate.Name == _progress.PendingTakeover);
        _progress.PendingTakeover = "";
        if (studio == null) return;
        if (retain)
        {
            _progress.RetainedStudios[studio.Name] = _game.GameMonth;
            EnsureControl(studio);
        }
        else
        {
            _competitors.UpcomingReleases.RemoveAll(release => release.studio == studio);
            _competitors.Studios.Remove(studio);
        }
    }

    internal void EnsureControl(AIStudio studio)
    {
        if (!IsRetained(studio.Name) || !studio.IsListed) return;
        // Transfer existing shares up to a controlling stake and reconcile any corporate sellers.
        int needed = studio.SharesOutstanding / 2 + 1 - studio.Shareholders.GetValueOrDefault(StudioShares.Player);
        var sellers = studio.Shareholders.Keys.Where(owner => owner != StudioShares.Player)
            .OrderBy(owner => owner == StudioShares.Founder ? 0 : owner == StudioShares.Public ? 1 : 2).ToArray();
        foreach (var seller in sellers)
        {
            if (needed <= 0) break;
            int transfer = Math.Min(needed, studio.Shareholders[seller]);
            if (transfer <= 0) continue;
            StudioShares.Transfer(studio, seller, StudioShares.Player, transfer);
            needed -= transfer;
            var counterparty = _competitors.Studios.Find(candidate => candidate.Name == seller);
            if (counterparty == null) continue;
            int remaining = studio.Shareholders.GetValueOrDefault(seller);
            if (remaining == 0) counterparty.Portfolio.Remove(studio.Name);
            else counterparty.Portfolio[studio.Name] = remaining;
        }
    }

    internal void NoteSubsidiaryLaunch(string studio, string title)
    {
        if (!_progress.RetainedStudios.ContainsKey(studio)) return;
        var company = _competitors.Studios.Find(candidate => candidate.Name == studio);
        if (company != null && (!company.IsListed || company.Shareholders.GetValueOrDefault(StudioShares.Player) > company.SharesOutstanding / 2))
            Offer(Takeover, $"{studio} · {title}");
    }

    public void MonthlyCheck()
    {
        CheckMilestones();
        int month = _game.GameMonth;
        if (month <= _progress.LastClose) return;
        bool consecutive = month == _progress.LastClose + 1;
        _progress.LastClose = month;
        bool profit = _resources.MonthlyIncome - _resources.MonthlyCapitalInflow >
            _resources.MonthlyExpense - _resources.MonthlyCapitalOutflow;
        bool recovery = _progress.ComebackTitle.Length > 0 && _progress.WageArrears == 0 && profit;
        _progress.ProfitableMonths = recovery ? Math.Min(3, (consecutive ? _progress.ProfitableMonths : 0) + 1) : 0;
        if (_progress.ProfitableMonths == 3) Offer(Comeback, _progress.ComebackTitle);

        var receipt = _game.GetNode<ServerManager>("ServerManager").LastReceipt;
        bool servesBoth = receipt is { Paid: true, GameRevenue: > 0, TenantRevenue: > 0 } && receipt.Month == month &&
            (long)receipt.GameRevenue + receipt.TenantRevenue > receipt.Fee;
        _progress.HostingMonths = servesBoth ? Math.Min(6, (consecutive ? _progress.HostingMonths : 0) + 1) : 0;
        if (_progress.HostingMonths == 6) Offer(Hosting);

        if (month > 0 && month % 12 == 0 && WinningPartner.Length == 0)
        {
            var winner = _development.PublishedProjects.Where(project => project.IsReleased && project.ActualScore >= 85 &&
                project.ReleaseMonth > month - 12 && project.ReleaseMonth <= month)
                .OrderByDescending(project => project.ActualScore).ThenByDescending(project => project.Sales).FirstOrDefault();
            if (winner != null)
            {
                _progress.WinningPartner = $"{winner.StudioName} · {winner.GameName}";
                _game.ShowToast(Loc.Tr("ending.publisher_award"), _progress.WinningPartner, new Color("378a81"));
            }
        }
    }

    internal void CheckMilestones()
    {
        EvaluateResearch();
        var titles = _development.CompletedProjects.Where(AchievementManager.IsReleasedTitle).ToList();
        if (titles.Count(project => project.ReleaseReviewScore >= 90) >= 5) Offer("ending_hall_of_fame");
        double market = _competitors.Studios.Where(studio => studio.IsListed && !studio.IsAcquired).Sum(studio => (double)studio.MarketCap);
        if (_development.IsListed && market > 0 && (double)_development.SharePrice * _development.SharesOutstanding > market)
            Offer("ending_industry_giant");
        if (TechTreeData.AllTech.Count > 0 && TechTreeData.AllTech.Keys.All(_technology.IsResearched)) Offer("ending_tech_pioneer");
        var hit = titles.FirstOrDefault(project => project.Sales >= 100_000_000);
        if (hit != null) Offer("ending_100m_copies", hit.Name);
        int streak = 0, lastYear = -2;
        foreach (int year in titles.Where(project => project.OriginalReleaseMonth >= 0 && project.ReleaseReviewScore >= 85)
            .Select(project => project.OriginalReleaseMonth / 12).Distinct().Order())
        {
            streak = year == lastYear + 1 ? streak + 1 : 1;
            lastYear = year;
            if (streak >= 10) { Offer("ending_legendary_studio"); break; }
        }
        if (_game.GameYear >= 30) Offer("ending_eternal");
    }
}

internal static class EndingAlbum
{
    private const string PathInProfile = "user://ending_album.json";
    // Preserve the original id → detail entries so existing replay records stay readable.
    private const string UnwatchedPrefix = "unwatched:";
    private static Dictionary<string, string> _entries;

    private static void Load()
    {
        if (_entries != null) return;
        _entries = new();
        string path = ProjectSettings.GlobalizePath(PathInProfile);
        if (!File.Exists(path)) return;
        try
        {
            var entries = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path));
            if (entries == null) return;
            foreach (var (key, detail) in entries)
            {
                string id = key.StartsWith(UnwatchedPrefix, StringComparison.Ordinal) ? key[UnwatchedPrefix.Length..] : key;
                if (VictoryManager.IsKnown(id)) _entries[key] = detail ?? "";
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            GD.PushWarning($"Unable to load ending album: {error.Message}");
        }
    }

    internal static bool Viewed(string id) { Load(); return _entries.ContainsKey(id); }
    internal static bool Available(string id) => Viewed(id) || _entries.ContainsKey(UnwatchedPrefix + id) ||
        (id == VictoryManager.Travel && RecordCollection.Complete);
    internal static string Detail(string id) { Load(); return _entries.GetValueOrDefault(id) ?? _entries.GetValueOrDefault(UnwatchedPrefix + id) ?? ""; }

    internal static bool Unlock(string id, string detail)
    {
        if (Viewed(id) || !_entries.TryAdd(UnwatchedPrefix + id, detail ?? "")) return false;
        Save();
        return true;
    }

    internal static void Import(VictoryManager.Progress progress)
    {
        Load();
        bool changed = false;
        foreach (var (id, detail) in progress.Viewed)
        {
            changed |= _entries.TryAdd(id, detail ?? "");
            changed |= _entries.Remove(UnwatchedPrefix + id);
        }
        foreach (var (id, detail) in progress.Ready)
            if (!_entries.ContainsKey(id)) changed |= _entries.TryAdd(UnwatchedPrefix + id, detail ?? "");
        if (changed) Save();
    }

    internal static void MarkViewed(string id, string detail)
    {
        if (Viewed(id)) return;
        _entries.Remove(UnwatchedPrefix + id);
        _entries.Add(id, detail ?? "");
        Save();
    }

    private static void Save()
    {
        string path = ProjectSettings.GlobalizePath(PathInProfile);
        try
        {
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(_entries));
            File.Move(path + ".tmp", path, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            GD.PushWarning($"Unable to save ending album: {error.Message}");
        }
    }

    internal static void QueueSteamAchievements()
    {
        Load();
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.AchievementSystem)) return;
        foreach (var ending in VictoryManager.Endings)
            if (_entries.ContainsKey(ending.Id)) SteamManager.UnlockAchievement(ending.Id);
    }
}
