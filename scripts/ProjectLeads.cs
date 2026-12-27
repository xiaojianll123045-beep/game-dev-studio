using System;
using System.Collections.Generic;
using System.Linq;

// Stable axis order is shared by project persistence, the workbench and settlement.
public sealed class ProjectLeads
{
    private int[] _owners = new int[6];
    public int[] Owners { get => _owners; set => _owners = value?.Length == 6 ? value : new int[6]; }
    public int Locked { get; set; }
    internal void RemoveEmployee(int id)
    {
        for (int i = 0; i < Owners.Length; i++) if (Owners[i] == id) { Owners[i] = 0; Locked &= ~(1 << i); }
    }
    internal static float Energy(Employee e) => 1f - .008f * Math.Clamp(e.Fatigue - 50f, 0, 50);
    internal static float Share(int count) => count switch { <= 1 => 1, 2 => .75f, 3 => .55f, 4 => .43f, 5 => .35f, _ => .30f };
    internal static float ExtraFatigue(int count) => Math.Max(0, count - 1) * .5f;
    internal static int GameAxes(GameProject p) => p.OnlineServices ? 6 : 5;
    internal static int GameMask(GameProject p)
    {
        int mask = 0;
        if (p.ModuleProgressCore < 1) mask |= 1;
        if (p.ModuleProgressVisual < 1 && !p.VendorMakingArt) mask |= 2;
        if (p.ModuleProgressAudio < 1) mask |= 4;
        if (p.ModuleProgressStory < 1) mask |= 8;
        if (p.ModuleProgressStability < 1) mask |= 16;
        if (p.OnlineServices && p.ModuleProgressOnline < 1) mask |= 32;
        return mask;
    }
    internal static int SoftwareMask(SoftwareProject p)
    {
        int mask = 0;
        if (p.Progress >= 100 && p.Focus == 0) return 0;
        for (int i = 0; i < 4; i++) if (p.Metrics[i] < 100 && p.Allocation[i] > 0) mask |= 1 << i;
        return mask;
    }
    internal static float Raw(Employee e, int axis, bool software)
    {
        int L(SkillType skill) => e.GetSkillLevel(skill);
        if (software) return axis switch { 0 => L(SkillType.Program), 1 => L(SkillType.Art),
            2 => .6f * L(SkillType.Planning) + .4f * L(SkillType.AI), _ => L(SkillType.Audio) };
        return axis switch { 0 => .5f * L(SkillType.Program) + .3f * L(SkillType.AI) + .2f * L(SkillType.Planning),
            1 => .7f * L(SkillType.Art) + .3f * L(SkillType.Program), 2 => L(SkillType.Audio),
            3 => .7f * L(SkillType.Planning) + .3f * L(SkillType.Art),
            4 => .6f * L(SkillType.Program) + .4f * L(SkillType.Network), _ => L(SkillType.Network) };
    }
    internal static int Load(int[] owners, int id, int mask)
    {
        int count = 0;
        for (int i = 0; i < owners.Length; i++) if ((mask & 1 << i) != 0 && owners[i] == id) count++;
        return count;
    }
    internal static float Effective(int[] owners, Employee employee, int axis, int mask, bool software) =>
        Raw(employee, axis, software) * Energy(employee) * Share(Load(owners, employee.Id, mask));
    internal static void Charge(Employee e, int count, float day = 1) => e.Fatigue = Math.Min(100, e.Fatigue + ExtraFatigue(count) * day);
    internal static bool Present(Employee e) => GameDevManager.WorkingToday(e) && e.SickDays <= 0;

    // Six axes allow an exact allocation with a subset table. Locked assignments consume capacity first.
    internal int[] Recommend(IReadOnlyList<Employee> staff, int active, bool software)
    {
        int free = active & ~Locked;
        var result = (int[])Owners.Clone();
        for (int i = 0; i < 6; i++) if ((free & 1 << i) != 0) result[i] = 0;
        if (free == 0) return result;
        var candidates = staff.OrderBy(e => e.Id).ToArray();
        int size = 1 << (software ? 4 : 6);
        var best = new float[size]; Array.Fill(best, float.NegativeInfinity); best[0] = 0;
        var choices = new byte[candidates.Length, size];
        for (int index = 0; index < candidates.Length; index++)
        {
            var e = candidates[index]; int lockedCount = Load(Owners, e.Id, active & Locked);
            float lockedValue = 0;
            for (int i = 0; i < 6; i++) if ((active & Locked & 1 << i) != 0 && Owners[i] == e.Id) lockedValue += Raw(e, i, software);
            var values = new float[size];
            for (int group = free; group > 0; group = (group - 1) & free)
            {
                float value = lockedValue; int count = lockedCount;
                for (int i = 0; i < 6; i++) if ((group & 1 << i) != 0) { value += Raw(e, i, software); count++; }
                values[group] = Energy(e) * (value * Share(count) - lockedValue * Share(lockedCount));
            }
            var next = (float[])best.Clone();
            for (int mask = 0; mask < size; mask++)
            {
                if (!float.IsFinite(best[mask])) continue;
                int left = free & ~mask;
                for (int group = left; group > 0; group = (group - 1) & left)
                {
                    int dest = mask | group;
                    if (best[mask] + values[group] <= next[dest]) continue;
                    next[dest] = best[mask] + values[group]; choices[index, dest] = (byte)group;
                }
            }
            best = next;
        }
        int occupied = Array.IndexOf(best, best.Max());
        for (int index = candidates.Length - 1; index >= 0; index--)
        {
            int group = choices[index, occupied]; occupied ^= group;
            for (int i = 0; i < 6; i++) if ((group & 1 << i) != 0) result[i] = candidates[index].Id;
        }
        return result;
    }
}

public partial class GameProject
{
    public ProjectLeads ModuleLeads { get; set; } = new();
    public int LeadSampleMonth { get; set; } = -1;
    public int LeadSampleDays { get; set; }
    public float[] LeadLevelDays { get; set; } = new float[6];
    internal void RecordLeadDay(Team team, int month)
    {
        if (LeadSampleMonth != month || LeadLevelDays?.Length != 6)
        { LeadSampleMonth = month; LeadSampleDays = 0; LeadLevelDays = new float[6]; }
        if (team.OnTeamVacation || Phase != DevPhase.Developing || StagePlan is {} plan && plan.WorkDone < GameDevManager.PlanningWork(this) || IsReleased) return;
        LeadSampleDays++;
        int mask = ProjectLeads.GameMask(this);
        foreach (var e in team.Members)
        {
            if (!ProjectLeads.Present(e)) continue;
            var ids = ModuleLeads.Owners;
            int count = ProjectLeads.Load(ids, e.Id, mask);
            if (count == 0) continue;
            for (int i = 0; i < 6; i++) if ((mask & 1 << i) != 0 && ids[i] == e.Id)
                LeadLevelDays[i] += ProjectLeads.Effective(ids, e, i, mask, false);
            ProjectLeads.Charge(e, count);
        }
    }
    internal float LeadMultiplier(int axis) => LeadSampleDays > 0 && LeadLevelDays?.Length == 6
        ? 1 + .03f * Math.Clamp(LeadLevelDays[axis] / LeadSampleDays, 0, 10) : 1;
}
