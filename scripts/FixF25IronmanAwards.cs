using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

internal sealed record IronmanAwardReceipt(string Id, int Month, string School = null)
{
    internal const string SaveKey = "fixF25IronmanAwards";
    internal string Key => School ?? Id;

    internal static IronmanAwardReceipt[] Read(JsonElement root, int month)
    {
        if (!root.TryGetProperty(SaveKey, out var data)) return [];
        var receipts = data.Deserialize<IronmanAwardReceipt[]>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        if (!IronmanJournal.HasMarker(root) || receipts == null || receipts.Any(receipt => receipt == null ||
            receipt.Month < 0 || receipt.Month > month || !keys.Add(receipt.Key) ||
            (receipt.School == null ? !AchievementV231Progress.IsKnown(receipt.Id) : receipt.Id != null ||
                !GameManager.FrontierSchoolIds.Contains(receipt.School))))
            throw new JsonException("Invalid ironman achievement receipts");
        return receipts;
    }
}

internal static class IronmanCareerAward
{
    internal const string Id = "ach_ironman_first_year";
    internal const string Title = "fix.f25.ironman_year_title";
    internal const string Description = "fix.f25.ironman_year_desc";
    internal static readonly AchievementV231Definition Definition = new(Id, AchievementV231Progress.Count,
        "铁人第一年", false, "", "", AchievementV231Category.HistoryAndEndgame);

    internal static bool Qualified(bool ironman, bool highest, int closedMonths, bool terminal) =>
        ironman && highest && closedMonths >= 12 && !terminal;
}

public partial class GameManager
{
    private readonly Dictionary<string, (IronmanAwardReceipt Receipt, long Tick)> _ironmanAwards = new(StringComparer.Ordinal);
    private long _ironmanAwardRetryAt;
    private long _ironmanAwardsCheckedThrough = -1;

    private static TechAvailabilityState ReadSavedTechAvailability(JsonElement root, SavedStudioClock clock) =>
        TechAvailabilitySave.Read(root, clock.Calendar.YearAt(clock.Month), clock.Month, clock.Calendar.StartYear);

    private static void ValidateIronmanSnapshot(JsonElement root)
    {
        if (!IronmanJournal.HasMarker(root) || !root.TryGetProperty("meta", out var meta) || meta.ValueKind != JsonValueKind.Object)
            throw new System.IO.InvalidDataException("Invalid ironman snapshot header");
        _ = SaveFileIO.LoadRoot(root, out _, out var world);
        if (world.NetworkCareer != null) throw new System.IO.InvalidDataException("Ironman is a single-player career");
    }

    private void RestoreIronmanAwards(JsonElement root)
    {
        if (!root.TryGetProperty(IronmanAwardReceipt.SaveKey, out _)) return;
        _ironmanAwardsCheckedThrough = -1;
        _ironmanAwardRetryAt = 0;
        var receipts = IronmanAwardReceipt.Read(root, SavedStudioClock.Read(root).Month);
        foreach (var receipt in receipts) _ironmanAwards.Add(receipt.Key, (receipt, _ironmanTick));
    }

    internal void RecognizeSettledAward(Action award)
    {
        if (IsIronmanCareer) award();
        else PublishAfterMonth(award);
    }

    internal bool StageIronmanAward(string id, CampusAwardEvidence evidence)
    {
        var receipt = new IronmanAwardReceipt(id, GameMonth);
        if (!_ironmanAwards.TryAdd(id, (receipt, _ironmanTick + 1))) return false;
        RememberCampusAward(id, evidence);
        return true;
    }

    internal void StageIronmanSchool(string school)
    {
        var receipt = new IronmanAwardReceipt(null, GameMonth, school);
        _ironmanAwards.TryAdd(receipt.Key, (receipt, _ironmanTick + 1));
    }

    private void AppendIronmanAwards(System.Text.StringBuilder save)
    {
        if (!IsIronmanCareer || _ironmanAwards.Count == 0) return;
        save.Append('"').Append(IronmanAwardReceipt.SaveKey).Append("\":").Append(JsonSerializer.Serialize(
            _ironmanAwards.Values.Select(row => row.Receipt).OrderBy(row => row.Key, StringComparer.Ordinal))).Append(',');
    }

    private void PublishDurableIronmanAwards()
    {
        if (_achMgr == null || _ironmanAwards.Count == 0) return;
        long committed = _ironmanHealth.CommittedTick;
        if (_ironmanAwardRetryAt != 0 && System.Diagnostics.Stopwatch.GetTimestamp() < _ironmanAwardRetryAt) return;
        if (committed == _ironmanAwardsCheckedThrough && _ironmanAwardRetryAt == 0) return;
        _ironmanAwardsCheckedThrough = committed;
        _ironmanAwardRetryAt = 0;
        foreach (var (receipt, tick) in _ironmanAwards.Values.ToArray())
        {
            if (tick > committed) continue;
            if (AchievementV231Progress.PublishIronmanReceipt(_achMgr, this, receipt)) _ironmanAwards.Remove(receipt.Key);
            else _ironmanAwardRetryAt = System.Diagnostics.Stopwatch.GetTimestamp() + System.Diagnostics.Stopwatch.Frequency;
        }
    }

    internal bool QualifiesForIronmanYear => IronmanCareerAward.Qualified(IsIronmanCareer,
        GlobalSettings.AiDecisionDifficulty == GlobalSettings.Difficulty.Hard, GameMonth, _gameOver || TerminalDefault);

    private void FinishIronmanMonth(int previous, List<Action> effects)
    {
        if (GameMonth == previous && !_gameOver && effects == null) return;
        if (GameMonth > previous && QualifiesForIronmanYear)
            _achMgr.TryUnlockV231(IronmanCareerAward.Id);
        _ironmanMonthEffects = effects;
        _ironmanMonthWaiting = true;
        _ironmanMonthSaveTick = _ironmanTick + 1;
        _ = QueueIronmanSave(force: true);
    }
}
