using System;
using System.Collections.Generic;
using System.Linq;

internal static partial class WorldAnnualEngine
{
    private sealed partial class Simulation
    {
        private void ChangeInstallations(InstallSlot slot, InstallTarget target, string isa, long delta)
        {
            if (!installations.TryGetValue(slot, out var group)) installations.Add(slot, group = new());
            Update(group, target, delta);
            if (group.Count == 0) installations.Remove(slot);
            Update(platformUnits, (new(target.System, target.Major, isa), slot.Region, slot.Institutional), delta);
            Update(isaUnits, (isa, slot.Region), delta);
            Update(globalIsaUnits, isa, delta);
            globalComputerCount = checked(globalComputerCount + delta);
            if (target.System == null) return;
            Update(familyUnits, (target.System, isa, slot.Region), delta);
            Update(globalFamilyUnits, (target.System, isa), delta);
            Update(installedByFamily, target.System, delta);
        }

        private static void Update<TKey>(Dictionary<TKey, long> map, TKey key, long delta)
        {
            long next = checked(map.GetValueOrDefault(key) + delta);
            if (next < 0) throw Invalid("installed devices", "change exceeds cohort capacity");
            if (next == 0) map.Remove(key);
            else map[key] = next;
        }

        private void RetireDevices(string hardware, WorldAnnualStock stock, string isa, long count, bool institution)
        {
            if (count == 0) return;
            var slot = new InstallSlot(hardware, stock.RegionId, institution);
            var group = installations[slot];
            if (group.Count == 1)
            {
                ChangeInstallations(slot, group.Keys.First(), isa, -count);
                return;
            }
            // Cumulative rounding distributes exactly the physical retirement count across tenants.
            long remaining = count;
            long total = institution ? stock.InstitutionalUnits : stock.ActiveUnits;
            long accumulated = 0;
            foreach (var row in OrderedTargets(group).ToArray())
            {
                accumulated += row.Value;
                long retired = Whole((decimal)count * accumulated / total) - (count - remaining);
                remaining -= retired;
                if (retired > 0) ChangeInstallations(slot, row.Key, isa, -retired);
            }
            if (remaining != 0) throw Invalid("installed devices", "retirement did not balance");
        }

        private void MigrateInstallations(DateOnly on)
        {
            // Retire abandoned platforms completely after their long-term support window. Compute
            // destination choices before redistributing counts so checkpoint order has no effect.
            var replacementByChannel = new Dictionary<(string Isa, string Region, bool Institutional), InstallTarget>();
            foreach (var isa in IndependentIsas)
            foreach (string region in Regions)
            for (int channel = 0; channel < 2; channel++)
            {
                bool institutional = channel == 1;
                var fallback = osOffers[isa.IsaId].OrderByDescending(offer =>
                    familyUnits.GetValueOrDefault((offer.Family.SystemId, isa.IsaId, region)) +
                    globalFamilyUnits.GetValueOrDefault((offer.Family.SystemId, isa.IsaId)) / 16)
                    .FirstOrDefault();
                if (fallback.Family != null)
                    replacementByChannel.Add((isa.IsaId, region, institutional), new(fallback.Family.SystemId, fallback.Version.Major));
            }
            foreach (var (slot, group) in installations)
            {
                var hardware = products[slot.Hardware];
                string isa = hardware.InstructionSetId;
                foreach (var row in group.ToArray())
                {
                    if (row.Key.System == null) continue;
                    var version = osVersions[(row.Key.System, row.Key.Major)];
                    var successor = currentOsVersions[row.Key.System];
                    long migrate = 0;
                    InstallTarget target = default;
                    if (successor.Major != version.Major && successor.SupportEndsOn > on && successor.Ports.Any(port => port.IsaId == isa))
                    {
                        migrate = on >= version.SupportEndsOn ? row.Value : Whole(row.Value * (slot.Institutional ? .26m : .48m));
                        target = new(successor.SystemId, successor.Major);
                    }
                    else if (on >= version.SupportEndsOn.AddYears(2) &&
                        replacementByChannel.TryGetValue((isa, slot.Region, slot.Institutional), out target))
                    {
                        migrate = row.Value;
                    }
                    if (migrate == 0) continue;
                    // Add first so a fully migrated slot is never removed while enumerating slots.
                    ChangeInstallations(slot, target, isa, migrate);
                    ChangeInstallations(slot, row.Key, isa, -migrate);
                }
            }
        }

        private AnnualPlatformTarget SelectOsPlatform(DateOnly on)
        {
            if (platformSelectionDay == on) return leadingOsPlatform;
            platformSelectionDay = on;
            leadingOsPlatform = platformUnits.GroupBy(row => row.Key.Target)
                .Where(rows => rows.Key.SystemId == null || osVersions[(rows.Key.SystemId, rows.Key.Major)].SupportEndsOn > on)
                .Select(rows => (Target: rows.Key, Units: rows.Sum(row => row.Value)))
                .OrderByDescending(row => row.Units).ThenBy(row => row.Target.SystemId, StringComparer.Ordinal)
                .ThenBy(row => row.Target.Major).ThenBy(row => row.Target.IsaId, StringComparer.Ordinal)
                .Select(row => row.Target).FirstOrDefault();
            return leadingOsPlatform;
        }

        private AnnualOperatingSystems CaptureOperatingSystems(DateOnly closed, bool includeResearchFamilies = false)
        {
            if (!UsesIndependentOs(rulesVersion)) return null;
            var isas = IndependentIsas.Where(isa => isa.AvailableOn <= closed).ToArray();
            var families = osFamilies.Values.Where(family => includeResearchFamilies || currentOsVersions.ContainsKey(family.SystemId))
                .OrderBy(family => family.SystemId, StringComparer.Ordinal).ToArray();
            var versions = osVersions.Values.OrderBy(version => version.SystemId, StringComparer.Ordinal).ThenBy(version => version.Major).ToArray();
            var rows = new List<AnnualInstallation>();
            foreach (var (slot, group) in OrderedInstallations())
                foreach (var (target, count) in OrderedTargets(group))
                    rows.Add(new(slot.Hardware, slot.Region, slot.Institutional, target.System, target.Major, count));
            return new(isas, families, versions, oemHistory.ToArray(), rows.ToArray());
        }

        private IOrderedEnumerable<KeyValuePair<InstallSlot, Dictionary<InstallTarget, long>>> OrderedInstallations() =>
            installations.OrderBy(row => row.Key.Hardware, StringComparer.Ordinal)
                .ThenBy(row => row.Key.Region, StringComparer.Ordinal).ThenBy(row => row.Key.Institutional);

        private static IEnumerable<KeyValuePair<InstallTarget, long>> OrderedTargets(Dictionary<InstallTarget, long> group) =>
            group.Count <= 1 ? group : group.OrderBy(row => row.Key.System, StringComparer.Ordinal).ThenBy(row => row.Key.Major);

        private OsCheckpoint CaptureOsCheckpoint() => UsesIndependentOs(rulesVersion)
            ? new(CaptureOperatingSystems(new DateOnly(checkpointClosedYear, 12, 31), includeResearchFamilies: true), osResearch.ToArray(), osFamilyBirths.ToArray()) : null;

        private void RestoreOperatingSystems(OsCheckpoint state, int closedYear)
        {
            if (!UsesIndependentOs(rulesVersion))
            {
                if (state != null) throw Invalid("checkpoint/os", "unexpected operating system state");
                return;
            }
            if (state?.Catalog == null) throw Invalid("checkpoint/os", "missing operating system state");
            var closing = new DateOnly(closedYear, 12, 31);
            if (!RequireRows(state.Catalog.Isas).SequenceEqual(IndependentIsas.Where(isa => isa.AvailableOn <= closing)))
                throw Invalid("checkpoint/os", "invalid ISA standards");
            foreach (var family in RequireRows(state.Catalog.Families)) osFamilies.Add(family.SystemId, family);
            foreach (var version in RequireRows(state.Catalog.Versions)) SaveOsVersion(version);
            foreach (var agreement in RequireRows(state.Catalog.Agreements))
            {
                oemAgreementIndexes[(agreement.OemId, agreement.IsaId, agreement.SystemId)] = oemHistory.Count;
                oemHistory.Add(agreement);
            }
            foreach (var installation in RequireRows(state.Catalog.Installations))
                ChangeInstallations(new(installation.HardwareId, installation.RegionId, installation.Institutional),
                    new(installation.SystemId, installation.Major), products[installation.HardwareId].InstructionSetId, installation.Units);
            foreach (var (publisher, year) in RequireRows(state.FamilyBirths)) osFamilyBirths.Add(publisher, year);
            foreach (var work in RequireRows(state.Research))
            {
                if (!osFamilies.ContainsKey(work.SystemId) || work.Major < 1 || work.StartedOn > closing || work.DueOn <= closing ||
                    !IndependentIsas.Any(isa => isa.IsaId == work.IsaId && isa.AvailableOn <= work.StartedOn))
                    throw Invalid("checkpoint/os", "invalid in-progress project");
                osResearch.Add(work);
            }
        }
    }
}
