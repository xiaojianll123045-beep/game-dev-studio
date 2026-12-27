using System;
using System.Collections.Generic;
using System.Linq;

internal static partial class WorldAnnualEngine
{
    private static void ValidateOperatingSystems(WorldAnnualSnapshot snapshot, DateOnly cutoff, bool enabled,
        Dictionary<string, WorldAnnualFirm> firms, Dictionary<string, WorldAnnualProduct> products,
        Dictionary<string, WorldAnnualLanguage> languages, Func<string, string, DateOnly, bool> known)
    {
        var state = snapshot.OperatingSystems;
        if (!enabled)
        {
            if (state != null || products.Values.Any(product => product.PlatformTarget != null) ||
                snapshot.Contracts.Any(contract => contract?.PreinstalledTarget != null))
                throw Invalid("os", "independent operating system fields under an earlier rule set");
            return;
        }
        if (state?.Isas == null || !state.Isas.SequenceEqual(IndependentIsas.Where(isa => isa.AvailableOn < cutoff)) ||
            state.Versions == null || state.Agreements == null || state.Installations == null)
            throw Invalid("os", "missing catalog or incompatible ISA standards");
        var isaDates = state.Isas.ToDictionary(isa => isa.IsaId, isa => isa.AvailableOn, StringComparer.Ordinal);
        var families = Unique(state.Families, family => family.SystemId, "os/families");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var family in families.Values)
            if (family.PublisherId == null || !firms.ContainsKey(family.PublisherId) ||
                string.IsNullOrWhiteSpace(family.Name) || !names.Add(family.Name) ||
                family.License is not ("Open" or "Paid") || family.Positioning is not ("General-purpose" or "Personal" or "Institutional"))
                throw Invalid("os/families", "invalid family identity, publisher, license or name");

        var ports = new Dictionary<AnnualPlatformTarget, DateOnly>();
        var versions = new Dictionary<(string System, int Major), AnnualOsVersion>();
        foreach (var version in state.Versions)
        {
            if (version?.SystemId == null || !families.TryGetValue(version.SystemId, out var family) || version.Major < 1 ||
                version.ReleasedOn < firms[family.PublisherId].FoundedOn || version.ReleasedOn >= cutoff ||
                version.SupportEndsOn <= version.ReleasedOn || version.Ports is not { Length: > 0 } ||
                !versions.TryAdd((version.SystemId, version.Major), version))
                throw Invalid("os/versions", "invalid or duplicate major version");
            foreach (var port in version.Ports)
            {
                if (port?.IsaId == null || !isaDates.TryGetValue(port.IsaId, out var available) ||
                    port.CompletedOn < available || port.CompletedOn < version.ReleasedOn || port.CompletedOn >= cutoff ||
                    !ports.TryAdd(new(version.SystemId, version.Major, port.IsaId), port.CompletedOn) ||
                    port.CapabilityTechIds == null || port.LanguageIds == null || port.EngineVersionIds == null ||
                    port.CapabilityTechIds.Any(tech => !known(tech, family.PublisherId, port.CompletedOn)) ||
                    port.LanguageIds.Any(id => id != "ASM" && (id == null || !languages.ContainsKey(id) ||
                        !known(WorldTechCatalog.LanguageTechnologyId(id), family.PublisherId, port.CompletedOn))))
                    throw Invalid("os/ports", "invalid ISA, date or tool evidence");
            }
        }
        var oemIntervals = new Dictionary<(string Oem, string Isa, string System, int Major), DateOnly>();
        var pendingPreloads = snapshot.Contracts.Where(contract => contract?.PreinstalledTarget != null)
            .ToLookup(contract => (contract.SellerId, contract.PreinstalledTarget.IsaId, contract.PreinstalledTarget.SystemId,
                contract.PreinstalledTarget.Major));
        var validPreloads = new HashSet<string>(StringComparer.Ordinal);
        foreach (var agreement in state.Agreements)
        {
            if (agreement?.OemId == null || agreement.SystemId == null || !firms.ContainsKey(agreement.OemId) ||
                !ports.TryGetValue(new(agreement.SystemId, agreement.Major, agreement.IsaId), out var available) ||
                agreement.EffectiveFrom < available || agreement.EffectiveFrom < firms[agreement.OemId].FoundedOn || agreement.EffectiveFrom >= cutoff ||
                agreement.EffectiveUntil <= agreement.EffectiveFrom || agreement.Royalty is < 0m or > 1m ||
                agreement.EffectiveUntil > versions[(agreement.SystemId, agreement.Major)].SupportEndsOn)
                throw Invalid("os/agreements", "invalid OEM, port, terms or effective dates");
            var key = (agreement.OemId, agreement.IsaId, agreement.SystemId, agreement.Major);
            if (oemIntervals.TryGetValue(key, out var end) && end > agreement.EffectiveFrom)
                throw Invalid("os/agreements", "overlapping agreement renewal");
            oemIntervals[key] = agreement.EffectiveUntil;
            foreach (var contract in pendingPreloads[key])
                if (contract.DeliverOn >= agreement.EffectiveFrom && contract.DeliverOn < agreement.EffectiveUntil &&
                    contract.ProductId != null && products.TryGetValue(contract.ProductId, out var hardware) &&
                    hardware.Kind == WorldAnnualProductKind.Computer && hardware.InstructionSetId == agreement.IsaId)
                    validPreloads.Add(contract.Id);
        }
        if (pendingPreloads.SelectMany(group => group).Any(contract => !validPreloads.Contains(contract.Id)))
            throw Invalid("os/agreements", "pending order has no valid OEM agreement for its hardware and delivery date");

        var installations = new HashSet<(string, string, bool, string, int)>();
        var deviceTotals = new Dictionary<(string Hardware, string Region), (long Home, long Institutional)>();
        var regionTotals = new Dictionary<string, (long Installed, long Institutional)>(StringComparer.Ordinal);
        foreach (var row in state.Installations)
        {
            if (row?.HardwareId == null || !products.TryGetValue(row.HardwareId, out var hardware) ||
                hardware.Kind != WorldAnnualProductKind.Computer || !EconomicRegionCatalog.IsActive(row.RegionId) || row.Units <= 0 ||
                (row.SystemId == null ? row.Major != 0 : !ports.ContainsKey(new(row.SystemId, row.Major, hardware.InstructionSetId))) ||
                !installations.Add((row.HardwareId, row.RegionId, row.Institutional, row.SystemId, row.Major)))
                throw Invalid("os/installations", "invalid or duplicate installation cohort");
            var key = (row.HardwareId, row.RegionId);
            var (home, institution) = deviceTotals.GetValueOrDefault(key);
            deviceTotals[key] = row.Institutional ? (home, checked(institution + row.Units)) : (checked(home + row.Units), institution);
            var totals = regionTotals.GetValueOrDefault(row.RegionId);
            regionTotals[row.RegionId] = (checked(totals.Installed + row.Units),
                checked(totals.Institutional + (row.Institutional ? row.Units : 0)));
        }
        foreach (var product in products.Values)
        {
            if (product.Kind == WorldAnnualProductKind.Computer)
            {
                if (product.PlatformTarget != null || product.PreinstalledOsEvidenceTechId != null || product.CompatibleProductId != null ||
                    product.InstructionSetId == null || !isaDates.TryGetValue(product.InstructionSetId, out var available) || available > product.ReleasedOn)
                    throw Invalid($"products/{product.Id}/isa", "invalid independent hardware target");
                foreach (var stock in product.Stocks ?? [])
                {
                    if (stock == null) throw Invalid($"products/{product.Id}/stocks", "missing stock");
                    deviceTotals.Remove((product.Id, stock.RegionId), out var count);
                    if (count != (stock.ActiveUnits, stock.InstitutionalUnits))
                        throw Invalid($"os/installations/{product.Id}/{stock.RegionId}", "physical stock does not match installed cohorts");
                }
                continue;
            }
            var target = product.PlatformTarget;
            if (product.CompatibleProductId != null || target?.IsaId == null ||
                (target.SystemId == null ? target.Major != 0 || !isaDates.TryGetValue(target.IsaId, out var date) || date > product.ReleasedOn :
                    !ports.TryGetValue(target, out var completed) || completed > product.ReleasedOn ||
                    versions[(target.SystemId, target.Major)].SupportEndsOn <= product.ReleasedOn))
                throw Invalid($"products/{product.Id}/target", "missing platform capability at release");
        }
        if (deviceTotals.Count != 0 || snapshot.Regions.Any(region =>
            regionTotals.GetValueOrDefault(region.RegionId) != (region.InstalledComputers, region.InstitutionalComputers)))
            throw Invalid("os/installations", "unbalanced physical stock or regional population");
    }
}
