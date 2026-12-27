using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json.Serialization;

public enum IndustryInfluenceKind { Adoption, Variation, CulturalHistory }

public sealed record IndustryInfluenceWork(string WorkId, string Title, string StudioId, string StudioName,
    GameGenre Genre, GameTheme Theme, int ReleaseMonth, int ModuleMask)
{
    public EngineeringAxes Position { get; init; }
}

public sealed record IndustryInfluenceEvent(IndustryInfluenceKind Kind, int Month, IndustryInfluenceWork Origin,
    IndustryInfluenceWork Source, IndustryInfluenceWork Adopter, int ModuleId)
{
    [JsonIgnore] public string FeatureId => IndustryInfluence.FeatureId(ModuleId);
    [JsonIgnore] public int AddedModules => Adopter.ModuleMask & ~Source.ModuleMask;
    // For a cultural entry these are the actual releases attesting to its spread, including a variation.
    public ImmutableArray<IndustryInfluenceWork> SupportingWorks { get; init; } = [];
    public int IndependentStudios { get; init; }
    public IndustryInfluenceWork VariationSource { get; init; }
    public IndustryInfluenceWork VariationWork { get; init; }
}

// Only the chosen module is borrowed. Other modules in this design originate with the adopting work.
internal sealed record IndustryInfluenceCredit(IndustryInfluenceWork Origin, IndustryInfluenceWork Source, int ModuleId);
internal sealed record IndustryInfluenceRelease(IndustryInfluenceWork Work, IndustryInfluenceCredit Credit)
{
    // Calculated from the player's saved launch data when scouting. Never part of evidence or rival saves.
    [JsonIgnore] internal int DiscoveryPercent { get; init; } = CompetitorAI.MinimumPlayerDiscovery;
}

internal sealed partial class IndustryInfluence
{
    internal const int ReleaseLimit = 256, EventLimit = 1024, CultureLimit = 128;
    internal const string PlayerStudioId = "player";
    internal const int AllModules = DesignBlueprint.LargeMaps | DesignBlueprint.LocalCoop | DesignBlueprint.Permadeath |
        DesignBlueprint.EnvironmentalNarrative | DesignBlueprint.PhysicsShortcuts | DesignBlueprint.GarageScrolling | DesignBlueprint.PrecisionTrials |
        DesignBlueprint.Exploration3D | DesignBlueprint.OnlineCoop;
    internal static readonly ImmutableArray<int> NativeModules = [DesignBlueprint.LargeMaps, DesignBlueprint.LocalCoop,
        DesignBlueprint.Permadeath, DesignBlueprint.EnvironmentalNarrative, DesignBlueprint.PhysicsShortcuts];
    internal static readonly ImmutableArray<int> Modules = NativeModules.Add(DesignBlueprint.GarageScrolling).Add(DesignBlueprint.PrecisionTrials)
        .Add(DesignBlueprint.Exploration3D).Add(DesignBlueprint.OnlineCoop);
    internal static string FeatureId(int module) => module switch
    {
        DesignBlueprint.LargeMaps => "large_maps", DesignBlueprint.LocalCoop => "local_coop",
        DesignBlueprint.Permadeath => "permadeath", DesignBlueprint.EnvironmentalNarrative => "environmental_narrative",
        DesignBlueprint.Exploration3D => "exploration_3d", DesignBlueprint.OnlineCoop => "online_coop",
        DesignBlueprint.PrecisionTrials => "precision_trials", DesignBlueprint.PhysicsShortcuts => "physics_shortcuts", DesignBlueprint.GarageScrolling => "garage_scrolling", _ => string.Empty
    };

    private readonly List<IndustryInfluenceRelease> _releases = new();
    private readonly List<IndustryInfluenceEvent> _events = new(), _culture = new();
    internal IReadOnlyList<IndustryInfluenceRelease> Releases => _releases;
    internal IReadOnlyList<IndustryInfluenceEvent> Events => _events;
    internal IReadOnlyList<IndustryInfluenceEvent> Culture => _culture;

    internal static bool ValidWork(IndustryInfluenceWork w) => w != null && !string.IsNullOrWhiteSpace(w.WorkId) &&
        !string.IsNullOrWhiteSpace(w.StudioId) && !string.IsNullOrWhiteSpace(w.Title) && Enum.IsDefined(w.Genre) &&
        Enum.IsDefined(w.Theme) && w.Position is not { Valid: false } && w.ModuleMask != 0 && (w.ModuleMask & ~AllModules) == 0;

    internal static bool ValidCredit(IndustryInfluenceCredit credit, string studio, int mask, int month) =>
        credit != null && Modules.Contains(credit.ModuleId) && ValidWork(credit.Origin) && ValidWork(credit.Source) &&
        credit.Origin.ReleaseMonth <= credit.Source.ReleaseMonth && credit.Source.ReleaseMonth <= month &&
        credit.Source.StudioId != studio && credit.Origin.StudioId != studio &&
        (credit.ModuleId & mask & credit.Source.ModuleMask & credit.Origin.ModuleMask) != 0;

    internal static bool ValidEvent(IndustryInfluenceEvent entry)
    {
        if (entry == null || !ValidWork(entry.Adopter) || entry.Month != entry.Adopter.ReleaseMonth ||
            !ValidCredit(new(entry.Origin, entry.Source, entry.ModuleId), entry.Adopter.StudioId, entry.Adopter.ModuleMask, entry.Month))
            return false;
        bool variation = entry.AddedModules != 0 && entry.Adopter.ModuleMask != entry.Origin.ModuleMask;
        if (entry.Kind != IndustryInfluenceKind.CulturalHistory)
            return entry.Kind == (variation ? IndustryInfluenceKind.Variation : IndustryInfluenceKind.Adoption) &&
                entry.SupportingWorks.IsDefaultOrEmpty;
        return entry.IndependentStudios >= 3 && !entry.SupportingWorks.IsDefault && entry.SupportingWorks.Length is >= 3 and <= 4 &&
            entry.SupportingWorks.All(w => ValidWork(w) && w.ReleaseMonth <= entry.Month && (w.ModuleMask & entry.ModuleId) != 0) &&
            entry.SupportingWorks.DistinctBy(w => w.StudioId).Count() >= 3 && ValidWork(entry.VariationSource) &&
            ValidWork(entry.VariationWork) && entry.SupportingWorks.Contains(entry.VariationWork) &&
            (entry.VariationWork.ModuleMask & ~entry.VariationSource.ModuleMask) != 0;
    }

    internal IReadOnlyList<IndustryInfluenceEvent> History(string workId) => string.IsNullOrEmpty(workId) ? [] :
        _events.Concat(_culture).Where(e => e.Origin.WorkId == workId || e.Source.WorkId == workId ||
            e.Adopter.WorkId == workId || e.VariationSource?.WorkId == workId || e.SupportingWorks.Any(w => w.WorkId == workId))
            .OrderBy(e => e.Month).ThenBy(e => e.Kind).ToArray();

    private static void Append<T>(List<T> list, T item, int capacity)
    {
        if (list.Count == capacity) list.RemoveAt(0);
        list.Add(item);
    }

    internal void Restore(IEnumerable<IndustryInfluenceRelease> releases, IEnumerable<IndustryInfluenceEvent> events,
        IEnumerable<IndustryInfluenceEvent> culture, IEnumerable<IndustryCultureMarket> markets = null)
    {
        _releases.Clear(); _events.Clear(); _culture.Clear();
        _releases.AddRange(releases.Where(r => ValidWork(r?.Work) && (r.Credit == null ||
            ValidCredit(r.Credit, r.Work.StudioId, r.Work.ModuleMask, r.Work.ReleaseMonth)))
            .DistinctBy(r => r.Work.WorkId).TakeLast(ReleaseLimit));
        _events.AddRange(events.Where(e => ValidEvent(e) && e.Kind != IndustryInfluenceKind.CulturalHistory)
            .DistinctBy(e => e.Adopter.WorkId).TakeLast(EventLimit));
        _culture.AddRange(culture.Where(e => ValidEvent(e) && e.Kind == IndustryInfluenceKind.CulturalHistory)
            .DistinctBy(e => (e.Origin.WorkId, e.ModuleId)).TakeLast(CultureLimit));
        RestoreMarkets(markets);
    }

    internal void Record(IndustryInfluenceWork work, IndustryInfluenceCredit credit, Action<IndustryInfluenceEvent> publish,
        Func<string, bool> hasPlayerMarketEvidence = null)
    {
        if (!ValidWork(work) || _releases.Any(r => r.Work.WorkId == work.WorkId)) return;
        if (!ValidCredit(credit, work.StudioId, work.ModuleMask, work.ReleaseMonth)) credit = null;
        Append(_releases, new(work, credit), ReleaseLimit);
        if (credit == null) return;

        var entry = new IndustryInfluenceEvent(IndustryInfluenceKind.Adoption, work.ReleaseMonth, credit.Origin,
            credit.Source, work, credit.ModuleId);
        if (entry.AddedModules != 0 && work.ModuleMask != credit.Origin.ModuleMask) entry = entry with { Kind = IndustryInfluenceKind.Variation };
        Append(_events, entry, EventLimit);
        var milestone = RecognizeTradition(entry);
        bool recognized = milestone != null && (milestone.Origin.StudioId != PlayerStudioId ||
            hasPlayerMarketEvidence?.Invoke(milestone.Origin.WorkId) == true);
        if (recognized)
        {
            Establish(milestone);
            Append(_culture, milestone, CultureLimit);
        }
        publish?.Invoke(entry);
        if (recognized) publish?.Invoke(milestone);
    }

    private IndustryInfluenceEvent RecognizeTradition(IndustryInfluenceEvent latest)
    {
        bool SameLine(IndustryInfluenceEvent e) => e.Origin.WorkId == latest.Origin.WorkId && e.ModuleId == latest.ModuleId;
        if (_traditions.ContainsKey((latest.Origin.WorkId, latest.ModuleId))) return null;
        // Three waves of releases over at least a year within four years, on the same module lineage.
        var recent = _events.Where(e => SameLine(e) && latest.Month - (long)e.Month is >= 0 and <= 48).ToList();
        if (latest.Month - (long)recent[0].Month < 12) return null;
        var variant = recent.FirstOrDefault(e => e.Kind == IndustryInfluenceKind.Variation);
        if (variant == null) return null;
        // Each wave needs a different independent developer, even when one prolific studio has many releases.
        foreach (var middle in recent)
        {
            if (middle.Adopter.StudioId == latest.Adopter.StudioId || latest.Month - (long)middle.Month < 6) continue;
            var first = recent.FirstOrDefault(e => middle.Month - (long)e.Month >= 6 &&
                e.Adopter.StudioId != middle.Adopter.StudioId && e.Adopter.StudioId != latest.Adopter.StudioId);
            if (first == null) continue;
            return latest with { Kind = IndustryInfluenceKind.CulturalHistory,
                IndependentStudios = recent.DistinctBy(e => e.Adopter.StudioId).Count(),
                VariationSource = variant.Source, VariationWork = variant.Adopter,
                SupportingWorks = new[] { first.Adopter, middle.Adopter, latest.Adopter, variant.Adopter }
                    .DistinctBy(w => w.WorkId).OrderBy(w => w.ReleaseMonth).ToImmutableArray() };
        }
        return null;
    }
}
