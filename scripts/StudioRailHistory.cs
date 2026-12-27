using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    private const int RailHistoryLimit = 80;
    private const int RailHistoryTitleLimit = 240;
    private const int RailHistoryMessageLimit = 3000;
    private const int RailHistorySummaryLimit = 240;

    // Archive rendered text and presentation metadata so replay needs no live event or business state.
    private sealed record StudioRailRecord(int Month, string Key, string Kind, string Impact, string Title, string Message)
    {
        public (int Month, string Key, string Title, string Message) Identity() => Key == null
            ? (Month, null, Title, Message)
            : (Month, Key, null, null);
    }

    private readonly List<StudioRailRecord> _studioRailHistory = new();

    private void RecordRailHistory(StudioEvent item)
    {
        if (item == null || string.IsNullOrWhiteSpace(item.ShortTitle)) return;

        var (kind, impact) = RailClassify(item);
        string title = RailHistoryText(item.ShortTitle, RailHistoryTitleLimit);
        string message = RailHistoryMessage(item);
        var record = new StudioRailRecord(item.FactMonth ?? item.CreatedMonth, item.Key, kind, impact, title, message);
        var identity = record.Identity();
        if (_studioRailHistory.Any(existing => existing.Identity() == identity)) return;

        _studioRailHistory.Insert(0, record);
        if (_studioRailHistory.Count > RailHistoryLimit) _studioRailHistory.RemoveAt(RailHistoryLimit);
    }

    private static string RailHistoryMessage(StudioEvent item)
    {
        string message = null;
        if (item.CurrentMessage == null) message = item.Message;
        else
        {
            try
            {
                if (item.Valid?.Invoke() != false) message = item.Message;
            }
            catch (Exception)
            {
                // A removed event may no longer have the live state used by its message delegate.
            }
        }
        return RailHistoryText(string.IsNullOrWhiteSpace(message) ? item.ShortTitle : message, RailHistoryMessageLimit);
    }

    private string SaveRailHistory() => JsonSerializer.Serialize(_studioRailHistory);

    private void RestoreRailHistory(JsonElement root)
    {
        _studioRailHistory.Clear();
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("studioRailHistory", out var history) || history.ValueKind != JsonValueKind.Array) return;

        var seen = new HashSet<(int Month, string Key, string Title, string Message)>();
        foreach (var entry in history.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object) continue;
            StudioRailRecord record;
            try { record = entry.Deserialize<StudioRailRecord>(); }
            catch (JsonException) { continue; }
            if (record == null || string.IsNullOrWhiteSpace(record.Title)) continue;

            record = record with {
                Kind = record.Kind is "finance" or "talent" or "market" or "law" or "tech" or "company" or "advisor" or "report"
                    ? record.Kind : "report",
                Impact = record.Impact is "good" or "bad" or "warning" or "neutral" or "opportunity" ? record.Impact : "neutral",
                Title = RailHistoryText(record.Title, RailHistoryTitleLimit),
                Message = RailHistoryText(string.IsNullOrWhiteSpace(record.Message) ? record.Title : record.Message, RailHistoryMessageLimit)
            };
            if (!seen.Add(record.Identity())) continue;
            _studioRailHistory.Add(record);
            if (_studioRailHistory.Count == RailHistoryLimit) break;
        }
    }

    private RailItem[] RailHistoryItems() => _studioRailHistory.Select(record => new RailItem(
        record, false, record.Kind, record.Impact, record.Title,
        () => RailHistoryText(record.Message, RailHistorySummaryLimit),
        () => ShowRailRecord(record.Title, record.Message), static () => true)).ToArray();

    private static string RailHistoryText(string text, int limit)
    {
        text = text.Trim();
        if (text.Length <= limit) return text;
        int end = limit - 1;
        if (char.IsHighSurrogate(text[end - 1])) end--;
        return text[..end].TrimEnd() + "…";
    }
}
