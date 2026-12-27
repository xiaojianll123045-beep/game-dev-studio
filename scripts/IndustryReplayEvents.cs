using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record IndustryReplaySwan(string Id, int Duration, int Remaining, bool Responded, int Choice,
    Dictionary<string,float> Modifiers, bool Historical, int TemplateIndex);

public static partial class BlackSwanManager
{
    internal static IndustryReplaySwan[] CaptureReplay() => ActiveEvents.Select(e => Snapshot(e,false))
        .Concat(EventHistory.Select(e => Snapshot(e,true))).ToArray();
    private static IndustryReplaySwan Snapshot(BlackSwanEvent e,bool past) => new(e.Id,e.DurationMonths,e.RemainingMonths,
        e.PlayerResponded,e.PlayerChoice,e.ActiveModifiers,past,e.TemplateIndex);
    internal static void ResetReplay() { ActiveEvents.Clear(); EventHistory.Clear(); }
    internal static void RestoreReplay(GameManager game, IndustryReplaySwan[] rows)
    {
        ResetReplay();
        if (rows == null || rows.Length==0) return;
        foreach (var row in rows) {
            var e = row.TemplateIndex >= 0 && row.TemplateIndex < _templates.Count ? _templates[row.TemplateIndex]() : null;
            bool available = e?.Id == row.Id;
            if (!available) e = new BlackSwanEvent { Id=row.Id, Title=row.Id };
            e.TemplateIndex = row.TemplateIndex;
            (e.DurationMonths,e.RemainingMonths,e.PlayerResponded,e.PlayerChoice,e.ActiveModifiers) =
                (row.Duration,row.Remaining,row.Responded,row.Choice,row.Modifiers);
            if (row.Historical) EventHistory.Add(e);
            else if (available && !CanRunTemplate(e.TemplateIndex, game, restoring: true)) {
                e.RemainingMonths = 0;
                EventHistory.Add(e);
            }
            else {
                ActiveEvents.Add(e);
                if (!e.PlayerResponded && available) OfferResponse(game,e);
            }
        }
    }
}
