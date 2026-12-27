using System;
using System.Collections.Generic;
using System.Linq;

internal enum IndustryMonthEventLevel { Green, Amber, Red }
internal enum IndustryMonthEventCategory
{
    FrontierWall, Cash, Y2K, AiBreakthrough, TakeoverAntitrust, Respin, AnnualBudget,
    Cto, EngineeringApproval, Release, ResearchGate, DesignWin, EquipmentBid, GiantWarning, Quarter, EngineContract
}

// A fact, not a copy of a notification. Payload is either an IndustryInboxSource or a StudioEvent.
// This type deliberately has no save attribute or campaign-data counterpart.
internal sealed record IndustryMonthEvent(string Id, IndustryMonthEventCategory Category,
    IndustryMonthEventLevel Level, int Month, object Payload = null)
{
    internal bool ForceNotice { get; init; }
}

// Presentation receipts and settings are session state, never included in BuildSaveJson or a world digest.
internal sealed class IndustryMonthEvents
{
    private readonly List<IndustryMonthEvent> _queue = new();
    private readonly HashSet<string> _ids = new(StringComparer.Ordinal);
    private readonly HashSet<string> _continuingRed = new(StringComparer.Ordinal);
    private readonly HashSet<string> _shown = new(StringComparer.Ordinal);
    private readonly HashSet<IndustryMonthEventCategory> _enabled = new();
    internal IReadOnlyList<IndustryMonthEvent> Queue => _queue;
    internal int Month { get; private set; } = -1;
    internal bool Interrupted { get; private set; }

    // Configurable amber briefing groups. Quarter finance is included so the settings panel can
    // turn routine quarterly briefings off; special notices can opt into automatic display.
    internal static readonly IndustryMonthEventCategory[] AmberCategories = Enum.GetValues<IndustryMonthEventCategory>()
        .Where(c => c != IndustryMonthEventCategory.FrontierWall && c != IndustryMonthEventCategory.Cash &&
            c != IndustryMonthEventCategory.Y2K && c != IndustryMonthEventCategory.TakeoverAntitrust).ToArray();

    internal IndustryMonthEvents()
    {
        // Seeded from the saved preferences; categories the player muted stay muted across reloads.
        foreach (var category in AmberCategories)
            if (!GlobalSettings.MutedMonthEventCategories.Contains(category.ToString())) _enabled.Add(category);
    }

    internal static bool IsRed(IndustryMonthEventCategory category, string kind, string detail, bool wall = false) =>
        category switch
        {
            IndustryMonthEventCategory.FrontierWall => wall,
            IndustryMonthEventCategory.Cash => true,
            IndustryMonthEventCategory.Y2K => kind is "audit" or "rescue" || kind == "rollover" && detail == "recall",
            IndustryMonthEventCategory.TakeoverAntitrust => kind == "antitrust" || detail is "takeover" or "bid_loss" or "breach",
            IndustryMonthEventCategory.GiantWarning => detail is "y2k" or "takeover" or "bid_loss",
            _ => false
        };

    internal bool ShouldDisplay(IndustryMonthEvent entry, bool automatic)
    {
        if (entry == null || entry.Level == IndustryMonthEventLevel.Green) return false;
        if (entry.Level == IndustryMonthEventLevel.Red) return !_continuingRed.Contains(entry.Id);
        var category = entry.Id.StartsWith("restructuring-quarter:", StringComparison.Ordinal)
            ? IndustryMonthEventCategory.Quarter : entry.Category;
        return automatic && entry.ForceNotice || !AmberCategories.Contains(category) || IsAmberEnabled(category);
    }

    internal bool IsAmberEnabled(IndustryMonthEventCategory category) => _enabled.Contains(category);
    // Mutates the session set and the persisted preference mirror. The settings sheet
    // flushes the file once per interaction, so tests and headless runs never rewrite it.
    internal void SetAmber(IndustryMonthEventCategory category, bool enabled)
    {
        if (enabled) { _enabled.Add(category); GlobalSettings.MutedMonthEventCategories.Remove(category.ToString()); }
        else { _enabled.Remove(category); GlobalSettings.MutedMonthEventCategories.Add(category.ToString()); }
    }

    // Replacing a month only clears presentation receipts; all business facts remain in their owning systems.
    internal void BeginMonth(int month, bool interrupted = false)
    {
        if (month < 0) throw new ArgumentOutOfRangeException(nameof(month));
        if (interrupted || Month != month)
        {
            if (Month != month)
            {
                _continuingRed.Clear();
                if (month == Month + 1)
                    _continuingRed.UnionWith(_queue.Where(e => e.Level == IndustryMonthEventLevel.Red).Select(e => e.Id));
            }
            _queue.Clear();
            _ids.Clear();
            _shown.Clear();
            Month = month;
        }
        Interrupted = interrupted;
    }

    internal bool Collect(IndustryMonthEvent entry)
    {
        if (entry == null || string.IsNullOrWhiteSpace(entry.Id) || entry.Month != Month) return false;
        // Red is an escalation of the same fact, not a second event. The same applies to forced amber.
        int prior = _queue.FindIndex(e => e.Id == entry.Id);
        if (prior >= 0)
        {
            var old = _queue[prior];
            if (entry.Level > old.Level || entry.ForceNotice && !old.ForceNotice || old.Payload == null && entry.Payload != null)
                _queue[prior] = old with { Level = (IndustryMonthEventLevel)Math.Max((int)old.Level, (int)entry.Level),
                    ForceNotice = old.ForceNotice || entry.ForceNotice, Payload = old.Payload ?? entry.Payload };
            return false;
        }
        if (!_ids.Add(entry.Id)) return false;
        _queue.Add(entry);
        return true;
    }

    // One-shot display receipt. Re-entering the same month never reopens a briefing.
    internal IndustryMonthEvent[] TakeForDisplay(bool automatic) => _queue
        .Where(e => ShouldDisplay(e, automatic) && _shown.Add(e.Id)).ToArray();

    // Kept for replay probes; the reporting queue has no clock side effect.
    internal static bool StableReplay(IndustryMonthEvent[] facts, bool automatic, out int pauses)
    {
        var queue = new IndustryMonthEvents();
        queue.BeginMonth(120);
        foreach (var fact in facts) queue.Collect(fact);
        queue.TakeForDisplay(automatic);
        int count = queue.Queue.Count;
        queue.BeginMonth(120);
        foreach (var fact in facts) queue.Collect(fact);
        pauses = 0;
        return count == queue.Queue.Count && queue.TakeForDisplay(automatic).Length == 0;
    }
}
