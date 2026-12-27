using System;
using System.Linq;

internal sealed partial class SoftwareRelease
{
    public double? F06MaintenancePersonDays { get; set; }
    public int F06MaintenancePriority { get; set; }
    public int F06AutoRepairThreshold { get; set; }
}

public partial class GameManager
{
    internal bool SoftwareUpdateReserved(SoftwareRelease release) => release != null &&
        (release.MaintenanceDue > 0 || SidePatchReserved(release));

    internal sealed record SoftwareMaintenancePreview(int EarliestDay, double PersonDays, string BlockedReason);

    internal SoftwareMaintenancePreview PreviewSoftwareMaintenance(SoftwareRelease release, SoftwareUpdate kind)
    {
        if (release == null || !_software.Library.Contains(release) || release.ProductLine?.Retired == true ||
            IndustryServiceLifeSoftwareEnded(release.Plan.DesktopId) || !CanScheduleTechSoftwareUpdate(release, kind) ||
            kind is not (SoftwareUpdate.Stability or SoftwareUpdate.Compatibility or SoftwareUpdate.Content))
            return new(0, 0, Loc.Tr("fix.f06.maintenance_unavailable"));
        if (SoftwareUpdateReserved(release)) return new(0, 0, Loc.Tr("fix.f06.update_busy"));
        if (!SoftwareDevelopmentEntitled(release.Plan.ProductLine, release.ProductLine?.SupportedSystems))
            return new(0, 0, Loc.Tr("fix.f06.maintenance_unavailable"));
        var benefits = F11SoftwareBenefits(release.Plan);
        double speed = SoftwareDevelopmentTraining(release.Plan.ProductLine, release.ProductLine?.SupportedSystems) * benefits.Work;
        if (kind == SoftwareUpdate.Stability) speed *= benefits.Recovery;
        int days = (int)Math.Ceiling(SoftwareUpdateDays(kind) / speed);
        return new(BusinessDay + days, days * F06Development.Rules.SoftwareMaintenancePersonDaysPerDay * TechSoftwareQaMultiplier(release, kind), null);
    }

    internal bool SetSoftwareMaintenancePriority(SoftwareRelease release, int priority)
    {
        if (release == null || !_software.Library.Contains(release) || release.ProductLine?.Retired == true || priority is < 0 or > 2)
            return false;
        release.F06MaintenancePriority = priority;
        return true;
    }

    internal bool SetSoftwareAutoRepairThreshold(SoftwareRelease release, int threshold)
    {
        if (release == null || !_software.Library.Contains(release) || release.ProductLine?.Retired == true || threshold < 0)
            return false;
        release.F06AutoRepairThreshold = threshold;
        return true;
    }

    internal static bool SoftwareAutoRepairDue(SoftwareRelease release, int threshold) =>
        threshold > 0 && release.Bugs >= threshold && release.MaintenanceDue == 0 && release.ProductLine?.Retired != true;

    private bool ScheduleSoftwareMaintenance(SoftwareRelease release, SoftwareUpdate kind, int days, SoftwareMaintenanceWork work)
    {
        if (!CanScheduleTechSoftwareUpdate(release, kind) ||
            !SoftwareDevelopmentEntitled(release.Plan.ProductLine, release.ProductLine?.SupportedSystems) ||
            !SoftwareProductLine.TrySchedule(_software, release, kind, BusinessDay, days, work, SoftwareUpdateReserved(release))) return false;
        ReserveSoftwareMaintenanceWork(release, days);
        release.F06MaintenancePersonDays *= TechSoftwareQaMultiplier(release, kind);
        return true;
    }

    private void AdvanceSoftwareMaintenance(int day)
    {
        foreach (var release in _software.Library.Where(r => SoftwareAutoRepairDue(r, r.F06AutoRepairThreshold)))
            SoftwareMaintain(release, SoftwareUpdate.Stability);
        var queued = _software.Library.Where(r => r.MaintenanceDue > 0 && r.ProductLine?.Retired != true)
            .OrderByDescending(r => r.F06MaintenancePriority).ThenBy(r => r.MaintenanceDue).ToArray();
        if (queued.Length == 0) return;
        bool developing = _software.Current is { LaunchDay: 0 };
        var staff = _empMgr.Employees.Where(e => SoftwareStaffAvailable(e) &&
                !(developing && InSoftwareProductionCrew(e)))
            .Select(e => (Assignment: ProductAssignment(e), Capacity: SoftwareDeliveryShare(e))).Where(e => e.Capacity > 0).ToArray();
        double pool = staff.Where(e => e.Assignment == null).Sum(e => e.Capacity);
        foreach (var release in queued)
        {
            string assignment = SoftwareCrewId(release.Plan);
            double dedicated = staff.Where(e => e.Assignment == assignment).Sum(e => e.Capacity);
            pool -= WorkSoftwareMaintenance(release, dedicated, pool, 1);
            if (SoftwareMaintenanceReady(release, day)) SoftwareFinishUpdate(release);
        }
    }

    internal static void ReserveSoftwareMaintenanceWork(SoftwareRelease release, int days) =>
        release.F06MaintenancePersonDays = days * F06Development.Rules.SoftwareMaintenancePersonDaysPerDay;

    internal static double WorkSoftwareMaintenance(SoftwareRelease release, double dedicated, double available, int days)
    {
        if (release.F06MaintenancePersonDays is not double pending || pending <= 0) return 0;
        double work = Math.Min(pending, days * F06Development.Rules.SoftwareMaintenancePersonDaysPerDay);
        double shared = Math.Min(available, Math.Max(0, work - dedicated));
        release.F06MaintenancePersonDays = Math.Max(0, pending - Math.Min(work, dedicated + shared));
        return shared;
    }

    // Legacy orders already committed to a date under the former rules.
    internal static bool SoftwareMaintenanceReady(SoftwareRelease release, int day) =>
        release.MaintenanceDue > 0 && day >= release.MaintenanceDue && release.F06MaintenancePersonDays.GetValueOrDefault() <= 1e-6;
}
