using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

public partial class GameManager
{
    private static readonly ConditionalWeakTable<WorldAnnualHandoffLedger, AnnualProjectSchedule> AnnualProjectSchedules = new();

    private sealed class AnnualProjectSchedule
    {
        internal readonly WorldAnnualSnapshot Snapshot;
        internal readonly Dictionary<string, WorldAnnualFirm> Owners;
        internal int ExpectedClosedMonth;
        private readonly PriorityQueue<int, DateOnly> _milestones = new();

        internal AnnualProjectSchedule(WorldAnnualSnapshot snapshot, WorldAnnualHandoffLedger ledger)
        {
            Snapshot = snapshot;
            Owners = snapshot.Firms.ToDictionary(row => row.Id, StringComparer.Ordinal);
            for (int index = 0; index < snapshot.Projects.Length; index++)
                if (ledger.Projects.TryGetValue(snapshot.Projects[index].Id, out var project))
                    _milestones.Enqueue(index, project.NextMilestoneOn);
        }

        internal List<int> TakeDue(DateOnly through)
        {
            List<int> due = null;
            while (_milestones.TryPeek(out _, out DateOnly date) && date <= through)
                (due ??= new()).Add(_milestones.Dequeue());

            // Due dates select work. Snapshot order controls cash and technology dependencies.
            due?.Sort();
            return due;
        }

        internal void Reschedule(int index, DateOnly date) => _milestones.Enqueue(index, date);
    }

    private static AnnualProjectSchedule ScheduleAnnualProjects(WorldAnnualSnapshot snapshot, WorldAnnualHandoffLedger ledger, int month)
    {
        if (!AnnualProjectSchedules.TryGetValue(ledger, out var schedule) ||
            !ReferenceEquals(schedule.Snapshot, snapshot) || schedule.ExpectedClosedMonth != ledger.ClosedMonth)
        {
            AnnualProjectSchedules.Remove(ledger);
            schedule = new(snapshot, ledger);
            AnnualProjectSchedules.Add(ledger, schedule);
        }

        // If this close fails or is rolled back in place, rebuild from the restored ledger.
        schedule.ExpectedClosedMonth = month;
        return schedule;
    }
}
