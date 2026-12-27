using System;
using System.Collections.Generic;
using System.Linq;

internal static class B11Staffing
{
    // Fill with the current team first. Each later augment adds an idle employee only if it fills another slot.
    internal static Dictionary<int, int> B11Match<TRole>(IReadOnlyList<TRole> slots,
        Func<TRole, IEnumerable<int>> current, Func<TRole, IEnumerable<int>> available)
    {
        var matches = new Dictionary<int, int>();
        bool Fill(int slot, IReadOnlyList<int>[] choices, HashSet<int> seen)
        {
            foreach (int person in choices[slot])
            {
                if (!seen.Add(person) || matches.TryGetValue(person, out int other) && !Fill(other, choices, seen)) continue;
                matches[person] = slot;
                return true;
            }
            return false;
        }

        var initial = slots.Select(role => (IReadOnlyList<int>)current(role).ToArray()).ToArray();
        var expanded = slots.Select((role, slot) => (IReadOnlyList<int>)initial[slot].Concat(available(role)).ToArray()).ToArray();
        foreach (var choices in new[] { initial, expanded })
        {
            var filled = matches.Values.ToHashSet();
            for (int slot = slots.Count - 1; slot >= 0; slot--)
                if (!filled.Contains(slot)) Fill(slot, choices, new());
        }
        return matches;
    }

    private sealed class B11StaffEdge(int to, int reverse, int capacity, long cost)
    {
        internal int To { get; } = to;
        internal int Reverse { get; } = reverse;
        internal int Capacity { get; set; } = capacity;
        internal long Cost { get; } = cost;
    }

    internal static Dictionary<int, int> B11GameStaffMatch(IReadOnlyList<SkillType> slots,
        IReadOnlyList<Employee> current, IReadOnlyList<Employee> idle)
    {
        var people = current.Concat(idle).ToArray();
        var roles = slots.Select((role, slot) => (role, slot)).GroupBy(row => row.role).ToArray();
        var matches = new Dictionary<int, int>();
        if (roles.Length == 0 || people.Length == 0) return matches;
        int source = people.Length + roles.Length;
        int sink = source + 1;
        var edges = Enumerable.Range(0, sink + 1).Select(_ => new List<B11StaffEdge>()).ToArray();
        void Connect(int from, int to, int capacity, long cost)
        {
            edges[to].Add(new(from, edges[from].Count, 0, -cost));
            edges[from].Add(new(to, edges[to].Count - 1, capacity, cost));
        }
        // Fill as many roles as possible, then retain existing crew, then maximize total role skill.
        long idleCost = 1 + (long)slots.Count * people.Max(person => roles.Max(role => person.GetSkillLevel(role.Key)));
        for (int person = 0; person < people.Length; person++)
        {
            Connect(source, person, 1, person < current.Count ? 0 : idleCost);
            for (int role = 0; role < roles.Length; role++)
            {
                int skill = people[person].GetSkillLevel(roles[role].Key);
                if (skill > 0) Connect(person, people.Length + role, 1, -skill);
            }
        }
        for (int role = 0; role < roles.Length; role++) Connect(people.Length + role, sink, roles[role].Count(), 0);

        var queue = new Queue<int>();
        var distances = new long[edges.Length];
        var previous = new (int From, B11StaffEdge Edge)[edges.Length];
        var enqueued = new bool[edges.Length];
        for (int flow = 0; flow < slots.Count; flow++)
        {
            Array.Fill(distances, long.MaxValue);
            Array.Clear(previous);
            distances[source] = 0;
            queue.Enqueue(source);
            while (queue.TryDequeue(out int from))
            {
                enqueued[from] = false;
                if (from == sink) continue;
                foreach (var edge in edges[from])
                {
                    long distance = distances[from] + edge.Cost;
                    if (edge.Capacity == 0 || edge.To == source || distance >= distances[edge.To]) continue;
                    distances[edge.To] = distance;
                    previous[edge.To] = (from, edge);
                    if (enqueued[edge.To]) continue;
                    enqueued[edge.To] = true;
                    queue.Enqueue(edge.To);
                }
            }
            if (previous[sink].Edge == null) break;
            for (int to = sink; to != source;)
            {
                var (from, edge) = previous[to];
                edge.Capacity--;
                edges[to][edge.Reverse].Capacity++;
                to = from;
            }
        }
        var roleSlots = roles.Select(role => new Queue<int>(role.Select(row => row.slot))).ToArray();
        for (int person = 0; person < people.Length; person++)
            foreach (var edge in edges[person].Where(edge => edge.To >= people.Length && edge.To < source && edge.Capacity == 0))
                matches.Add(people[person].Id, roleSlots[edge.To - people.Length].Dequeue());
        return matches;
    }

    internal static F19CrewQuote B11RoleQuote(F19CrewQuote quote, TalentAbility role)
    {
        var members = quote.Crew.Where(member => member.Role == role && member.Work > 0).ToArray();
        decimal rawWork = quote.Crew.Sum(member => member.Work);
        decimal work = members.Length == 0 || rawWork == 0 ? 0 :
            quote.Capacity * members.Sum(member => member.Work) / rawWork / LanguageResearchNumbers.Coordination(members.Length);
        return new(members, work, quote.Wage, members.Sum(member => member.Payroll));
    }

    internal static bool B11SettleChip(IndustryChipProject project, F19CrewQuote quote, Func<decimal, decimal, bool> pay,
        Action<F19CrewQuote, decimal> record)
    {
        var architecture = B11RoleQuote(quote, TalentAbility.Microarchitecture);
        var instructionSet = B11RoleQuote(quote, TalentAbility.InstructionSet);
        decimal architectureWork = Math.Min(architecture.Capacity, (decimal)Math.Max(0, project.ArchitecturePersonYears - project.ArchitectureWork) * 12);
        decimal instructionWork = Math.Min(instructionSet.Capacity, (decimal)Math.Max(0, project.InstructionSetPersonYears - project.InstructionSetWork) * 12);
        decimal work = architectureWork + instructionWork;
        if (work <= 0) return false;
        decimal loaded = work * LanguageResearchNumbers.PersonMonthCost(quote.Wage);
        decimal payroll = architecture.Payroll * architecture.UsedFraction(architectureWork) + instructionSet.Payroll * instructionSet.UsedFraction(instructionWork);
        if (!pay(loaded, payroll)) return false;
        project.AdvanceArchitecture((double)(architectureWork / 12));
        project.AdvanceInstructionSet((double)(instructionWork / 12));
        record(architecture, architectureWork);
        record(instructionSet, instructionWork);
        return true;
    }
    internal static double B11RegionalEmployerPayroll(int staff, double wage, Func<double, double> contribution) =>
        staff <= 0 ? 0 : staff * (wage + contribution(wage));
}
