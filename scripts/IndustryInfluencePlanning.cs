using Godot;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SHA256 = System.Security.Cryptography.SHA256;
using System.Text;

public partial class CompetitorAI
{
    private readonly IndustryInfluence _industry = new();
    private ulong? _industrySeed;
    public event Action<IndustryInfluenceEvent> InfluencePublished;

    public IReadOnlyList<IndustryInfluenceEvent> GetInfluenceHistory(GameProject project) => _industry.History(project?.DesktopId);
    public IReadOnlyList<IndustryInfluenceEvent> GetInfluenceHistory(string workId) => _industry.History(workId);
    public IReadOnlyList<IndustryInfluenceEvent> GetCulturalHistory() => _industry.Culture.ToArray();

    // The founding month and original roster name already identify the studio in the game save.
    private static byte[] Digest(string value) => SHA256.HashData(Encoding.UTF8.GetBytes(value));
    internal static string IndustryStudioId(AIStudio s) => s.InfluenceStudioId();
    private static long ReserveWorkSerial(AIStudio studio) =>
        studio.LastWorkSerial = checked(Math.Max(studio.LastWorkSerial, studio.Releases.Count) + 1);

    public static string GetRivalWorkId(AIStudio studio, AIStudio.AIGameRelease game)
    {
        if (studio == null) return null;
        long serial = game.WorkSerial > 0 ? game.WorkSerial : studio.Releases.IndexOf(game) + 1L;
        return serial > 0 ? IndustryStudioId(studio) + "/" + serial.ToString(CultureInfo.InvariantCulture) : null;
    }

    public IndustryInfluenceWork GetInfluenceWork(string workId)
    {
        var released = _industry.Releases.LastOrDefault(r => r.Work.WorkId == workId)?.Work;
        if (released != null) return released;
        foreach (var e in _industry.History(workId))
        {
            if (e.Origin.WorkId == workId) return e.Origin;
            if (e.Source.WorkId == workId) return e.Source;
            if (e.Adopter.WorkId == workId) return e.Adopter;
            if (e.VariationSource?.WorkId == workId) return e.VariationSource;
            var witness = e.SupportingWorks.FirstOrDefault(w => w.WorkId == workId);
            if (witness != null) return witness;
        }
        return ReleasedPlayerDesigns(_gameMonth).FirstOrDefault(r => r.Work.WorkId == workId)?.Work;
    }

    private ulong IndustrySeed => _industrySeed ??= _gm?.ReplayStreams?.Seed ?? BinaryPrimitives.ReadUInt64LittleEndian(Digest(
        string.Join("/", Studios.Select(IndustryStudioId).Order(StringComparer.Ordinal))));

    private bool IndependentStudio(AIStudio studio, IReadOnlySet<string> studioNames = null)
    {
        if (!studio.IsOperating || _gm?.Endings?.IsRetained(studio.Name) == true ||
            _gm?.HasInfluenceStudioParent(studio.Name) == true) return false;
        int shares = studio.SharesOutstanding;
        if (shares <= 0) return true;
        foreach (var (owner, stake) in studio.Shareholders) {
            if (stake <= shares / 2) continue;
            if (owner == StudioShares.Player) return false;
            if (studioNames != null) {
                if (studioNames.Contains(owner)) return false;
            } else {
                foreach (var candidate in Studios)
                    if (candidate.Name == owner) return false;
            }
        }
        return true;
    }

    internal const int MinimumPlayerDiscovery = 25;

    private static int PlayerDiscoveryPercent(GameProject project, double retention)
    {
        // Use the recorded launch campaign (funded advertising, publisher promotion, hype and its outcome)
        // and storefront reach. Older market accounts can still supply the project's launch hype and platform.
        double LaunchFactor(string key, double fallback)
        {
            var factor = project.Market?.Factors?.Find(f => f?.Key == key);
            return factor != null && double.IsFinite(factor.Value) ? factor.Value : fallback;
        }
        double hype = float.IsFinite(project.MarketingHype) ? GameProject.LaunchHypeBonus(project.MarketingHype) : 0;
        double campaign = Math.Clamp((LaunchFactor("marketing", 1 + hype) - 1) / 2, 0, 1);
        double storefront = Math.Clamp((LaunchFactor("platform", project.Platform.SalesBase()) - 1) / 1.5, 0, 1);
        int reach = MinimumPlayerDiscovery + (int)Math.Round(45 * campaign + 20 * storefront);
        if (project.Blueprint is { Engineering: not null } d && project.Sales > 0)
        {
            var rules = DesignBlueprint.Rules;
            double gap = 1 - d.MarketFatigue / (double)rules.MaxFatigue;
            reach += (int)Math.Round(rules.DiscoveryBonus * gap * (.5 + .5 * retention));
        }
        return Math.Min(100, reach);
    }

    internal IEnumerable<IndustryInfluenceRelease> ReleasedPlayerDesigns(int month)
    {
        var dev = _gm?.GetNodeOrNull<GameDevManager>("GameDevManager");
        if (dev == null) yield break;
        var retained = _gm.GetNodeOrNull<LiveOpsSystem>("LiveOpsSystem")?.ObservedDesignRetention();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in dev.ReleasedGameSources())
        {
            int mask = (p.Blueprint?.ModuleMask ?? 0) & IndustryInfluence.AllModules;
            if (mask == 0 || string.IsNullOrWhiteSpace(p.DesktopId) || string.IsNullOrWhiteSpace(p.Name) ||
                p.OriginalReleaseMonth > month || !seen.Add(p.DesktopId)) continue;
            yield return new(new(p.DesktopId, p.Name, IndustryInfluence.PlayerStudioId, _gm.Founder?.CompanyName ?? "",
                p.Genre, p.Theme, p.OriginalReleaseMonth, mask) { Position = p.Blueprint.Engineering }, null)
                { DiscoveryPercent = PlayerDiscoveryPercent(p, retained?.GetValueOrDefault(p.DesktopId) ?? 0) };
        }
    }

    // Take a single snapshot after this month's shipments. Announced games can never inspire each other.
    private IndustryInfluenceRelease[] RivalDesignSources(int month) => _industry.Releases
        .Where(r => r.Work.ReleaseMonth <= month).ToArray();

    internal static IndustryInfluenceCredit PlanModules(string studioId, AIStrategy strategy, RandomNumberGenerator rng,
        IReadOnlyList<IndustryInfluenceRelease> playerWorks, IReadOnlyList<IndustryInfluenceRelease> rivalWorks,
        ref AIStudio.AIGameRelease game, IReadOnlyList<IndustryCultureMarket> promoted = null,
        IReadOnlyList<int> ownReleasePositions = null)
    {
        int Choose(IReadOnlyList<int> list) => list[rng.RandiRange(0, list.Count - 1)];
        var modules = IndustryInfluence.Modules;
        game.ModuleMask = Choose(IndustryInfluence.NativeModules);
        if (promoted is { Count: > 0 })
        {
            var genre = game.Genre;
            int matches = 0;
            foreach (var market in promoted)
                if (market.Origin.Genre == genre && market.Origin.StudioId != studioId) matches++;
            if (matches > 0 && rng.RandiRange(0, 99) < 60) {
                int pick = rng.RandiRange(0, matches - 1);
                foreach (var tradition in promoted) {
                    if (tradition.Origin.Genre != genre || tradition.Origin.StudioId == studioId || pick-- != 0) continue;
                    var witness = tradition.Witness.StudioId == studioId ? tradition.Alternate : tradition.Witness;
                    // Study a shipped example of the recognized module in the planned genre.
                    if (strategy == AIStrategy.Copycat) game.Theme = witness.Theme;
                    return AdoptModule(tradition.Origin, witness, tradition.ModuleId, rng, ref game);
                }
            }
        }
        int likelihood = strategy switch { AIStrategy.Copycat => 80, AIStrategy.Balanced => 46,
            AIStrategy.Aggressive => 36, _ => 27 };
        if (rng.RandiRange(0, 99) >= likelihood) return null;
        int peers = rivalWorks.Count;
        if (ownReleasePositions != null) peers -= ownReleasePositions.Count;
        else for (int i = 0; i < rivalWorks.Count; i++)
            if (rivalWorks[i].Work.StudioId == studioId) peers--;
        bool studyPlayer = playerWorks.Count > 0 && (peers == 0 || rng.RandiRange(0, 99) < 55);
        if (!studyPlayer && peers == 0) return null;
        IndustryInfluenceRelease model;
        if (studyPlayer) model = playerWorks[rng.RandiRange(0, playerWorks.Count - 1)];
        else {
            int pick = rng.RandiRange(0, peers - 1);
            if (ownReleasePositions != null) {
                // Skip the author's entries while retaining the original shipped-catalogue order.
                for (int i = 0; i < ownReleasePositions.Count && ownReleasePositions[i] <= pick; i++) pick++;
                model = rivalWorks[pick];
            } else {
                int index = 0;
                while (rivalWorks[index].Work.StudioId == studioId || pick-- != 0) index++;
                model = rivalWorks[index];
            }
        }
        // Spotting even a lone player release depends on its exposure. An unseen release creates no credit.
        if (model.Work.StudioId == IndustryInfluence.PlayerStudioId && rng.RandiRange(0, 99) >= model.DiscoveryPercent)
            return null;
        var source = model.Work;
        Span<int> eligible = stackalloc int[modules.Length];
        int choices = 0;
        foreach (int id in modules)
            if ((source.ModuleMask & id) != 0 && (id != model.Credit?.ModuleId || model.Credit.Origin.StudioId != studioId))
                eligible[choices++] = id;
        if (choices == 0) return null;
        int adopted = eligible[rng.RandiRange(0, choices - 1)];
        var origin = model.Credit?.ModuleId == adopted ? model.Credit.Origin : source;
        if (strategy == AIStrategy.Copycat)
        {
            game.Genre = source.Genre;
            game.Theme = source.Theme;
        }
        return AdoptModule(origin, source, adopted, rng, ref game);
    }

    private static IndustryInfluenceCredit AdoptModule(IndustryInfluenceWork origin, IndustryInfluenceWork source,
        int adopted, RandomNumberGenerator rng, ref AIStudio.AIGameRelease game)
    {
        game.ModuleMask = adopted;
        // Add a mechanic absent from the immediate model. Reconstructing the origin's exact combination
        // is not a variation. Even a fully equipped origin can later inspire a different combination via a peer.
        var native = IndustryInfluence.NativeModules;
        Span<int> additions = stackalloc int[native.Length];
        int choices = 0;
        foreach (int id in native)
            if ((source.ModuleMask & id) == 0 && (adopted | id) != origin.ModuleMask) additions[choices++] = id;
        if (choices > 0 && rng.RandiRange(0, 99) < 45) game.ModuleMask |= additions[rng.RandiRange(0, choices - 1)];
        return new(origin, source, adopted);
    }

    private static EngineeringAxes RivalPosition(int mask, IndustryInfluenceCredit credit)
    {
        // A credited adopter starts from the actual source audience. A variation moves only the axes of its additions.
        var a = credit?.Source.Position ?? DesignBlueprint.Rules.Starter;
        int added = credit?.Source.Position == null ? mask : mask & ~credit.Source.ModuleMask;
        int high = 100 - DesignBlueprint.Rules.DefaultAxis;
        return a with { Difficulty = (added & DesignBlueprint.Permadeath) != 0 ? high : a.Difficulty,
            Session = (added & DesignBlueprint.LargeMaps) != 0 ? high : a.Session,
            Social = (added & DesignBlueprint.LocalCoop) != 0 ? high : a.Social,
            Narrative = (added & DesignBlueprint.EnvironmentalNarrative) != 0 ? high : a.Narrative };
    }

    private void RecordInfluenceRelease(AIStudio studio, AIStudio.AIGameRelease game)
    {
        if (game.ModuleMask == 0 || !IndependentStudio(studio)) return;
        var work = new IndustryInfluenceWork(GetRivalWorkId(studio, game), game.Name, IndustryStudioId(studio), studio.Name,
            game.Genre, game.Theme, game.ReleaseMonth, game.ModuleMask) { Position = RivalPosition(game.ModuleMask, game.InfluenceCredit) };
        _industry.Record(work, game.InfluenceCredit, entry => InfluencePublished?.Invoke(entry), PlayerCultureMarketEvidence);
    }

    private bool PlayerCultureMarketEvidence(string workId) =>
        _gm?.GetNodeOrNull<LiveOpsSystem>("LiveOpsSystem")?.HasCultureMarketEvidence(workId) == true;
}

public partial class AIStudio
{
    private readonly record struct InfluenceIdentity(int Founded, string Key, string Id);
    private InfluenceIdentity _influenceIdentity;

    internal string InfluenceStudioId()
    {
        int founded = FoundedMonth;
        string key = IndustryReplay.StudioKey(Name);
        var cached = _influenceIdentity;
        if (cached.Id != null && cached.Founded == founded && cached.Key == key) return cached.Id;
        var input = founded.ToString(CultureInfo.InvariantCulture) + ":" + key;
        string id = "studio:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input)).AsSpan(0, 16));
        _influenceIdentity = new(founded, key, id);
        return id;
    }
}

public partial class GameManager
{
    // A private acquisition in the industry campaign may never appear in a listed share register.
    internal bool HasInfluenceStudioParent(string name) => HasIndustryCampaign &&
        (KernelPhase == IndustryKernelPhase.Rivals ? _rivalDecisionSubsidiaries.Contains(name) :
            Industry.Rivals?.Firms.Any(f => f.Name == name && !string.IsNullOrEmpty(f.Parent)) == true);
}

public partial class LiveOpsSystem
{
    internal bool HasCultureMarketEvidence(string workId)
    {
        foreach (var (key, project) in Catalogue())
            if (project.DesktopId == workId)
                return HasCultureMarketEvidence(project, GameMetrics.GetValueOrDefault(key));
        return false;
    }

    internal static bool HasCultureMarketEvidence(GameProject project, LiveOpsMetrics metrics) =>
        project.Sales > 0 && metrics is { ObservedSales: > 0, ActivePlayers: > 0, Paused: false } &&
        metrics.LastActivityMonth > project.OriginalReleaseMonth;

    internal Dictionary<string,double> ObservedDesignRetention()
    {
        var retained = new Dictionary<string,double>(StringComparer.Ordinal);
        foreach (var (key, p) in Catalogue())
            if (p.Blueprint?.Engineering != null && p.Sales > 0 && GameMetrics.TryGetValue(key, out var m))
                retained[p.DesktopId] = Math.Clamp(m.ActivePlayers / (double)p.Sales, 0, 1);
        return retained;
    }
}
