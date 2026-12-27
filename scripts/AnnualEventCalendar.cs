using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

public partial class GameManager
{
    private static readonly ConditionalWeakTable<WorldAnnualHandoffLedger, AnnualEventCalendar> eventCalendars = new();

    private static AnnualEventCalendar CalendarForClose(WorldAnnualSnapshot snapshot, WorldAnnualHandoffLedger ledger, int month)
    {
        if (!eventCalendars.TryGetValue(ledger, out var calendar) || calendar.Month != ledger.ClosedMonth ||
            !ReferenceEquals(calendar.Snapshot, snapshot))
        {
            eventCalendars.Remove(ledger);
            calendar = new(snapshot, ledger);
            eventCalendars.Add(ledger, calendar);
        }
        calendar.Month = month;
        return calendar;
    }

    // Calendar is derived from the saved ledger. Unpaid and partially delivered orders stay eligible.
    private sealed class AnnualEventCalendar
    {
        internal int Month;
        internal readonly WorldAnnualSnapshot Snapshot;
        private readonly SortedDictionary<DateOnly, List<WorldAnnualEvent>> dates = new();
        internal AnnualEventCalendar(WorldAnnualSnapshot snapshot, WorldAnnualHandoffLedger ledger)
        {
            Snapshot = snapshot;
            foreach (var item in snapshot.PendingEvents)
                if (!ledger.CompletedEvents.Contains(item.Id)) Schedule(item, ledger);
        }

        private void Schedule(WorldAnnualEvent item, WorldAnnualHandoffLedger ledger)
        {
            var due = ledger.DeferredLoanDates.GetValueOrDefault(item.Id, item.DueOn);
            if (!dates.TryGetValue(due, out var batch)) dates.Add(due, batch = new());
            batch.Add(item);
        }

        internal IEnumerable<WorldAnnualEvent> Due(DateOnly through, WorldAnnualHandoffLedger ledger)
        {
            var ready = dates.TakeWhile(pair => pair.Key <= through).ToArray();
            foreach (var pair in ready) dates.Remove(pair.Key);
            try
            {
                foreach (var pair in ready)
                    foreach (var item in pair.Value.OrderBy(e => e.Kind).ThenBy(e => e.EntityId, StringComparer.Ordinal)
                        .ThenBy(e => e.Id, StringComparer.Ordinal))
                        yield return item;
            }
            finally
            {
                foreach (var pair in ready)
                    foreach (var item in pair.Value)
                        if (!ledger.CompletedEvents.Contains(item.Id)) Schedule(item, ledger);
            }
        }

        internal bool HasDue(DateOnly through) => dates.Count != 0 && dates.First().Key <= through;
    }
}
