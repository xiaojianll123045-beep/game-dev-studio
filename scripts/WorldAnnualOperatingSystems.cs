using System;
using System.Collections.Generic;
using System.Linq;

internal static partial class WorldAnnualEngine
{
    internal sealed record OsResearch(string SystemId, int Major, string IsaId, DateOnly StartedOn, DateOnly DueOn);
    internal sealed record OsCheckpoint(AnnualOperatingSystems Catalog, OsResearch[] Research, KeyValuePair<string, int>[] FamilyBirths);

    private static readonly AnnualIsa[] IndependentIsas =
    [
        new("annual-isa/standard/ferrove", "Ferrove-32", null, true, new(1960, 1, 1), 32),
        new("annual-isa/standard/tessarin", "Tessarin-32", null, true, new(1962, 1, 1), 32),
        new("annual-isa/standard/caldrin", "Caldrin-16", null, true, new(1964, 1, 1), 16),
        new("annual-isa/standard/orvess", "Orvess-64", null, true, new(1985, 1, 1), 64),
        new("annual-isa/standard/pelaris", "Pelaris-32", null, true, new(1992, 1, 1), 32)
    ];

    private sealed partial class Simulation
    {
        private readonly record struct InstallSlot(string Hardware, string Region, bool Institutional);
        private readonly record struct InstallTarget(string System, int Major);
        private readonly record struct PortOffer(AnnualOsFamily Family, AnnualOsVersion Version, AnnualOsPort Port);
        private readonly Dictionary<InstallSlot, Dictionary<InstallTarget, long>> installations = new();
        private readonly Dictionary<(AnnualPlatformTarget Target, string Region, bool Institutional), long> platformUnits = new();
        private readonly Dictionary<(string Isa, string Region), long> isaUnits = new();
        private readonly Dictionary<(string System, string Isa, string Region), long> familyUnits = new();
        private readonly Dictionary<(string System, string Isa), long> globalFamilyUnits = new();
        private readonly Dictionary<string, long> installedByFamily = new(StringComparer.Ordinal);
        private long globalComputerCount;
        private readonly Dictionary<string, long> globalIsaUnits = new(StringComparer.Ordinal);
        private readonly Dictionary<string, AnnualOsFamily> osFamilies = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> osFamilyBirths = new(StringComparer.Ordinal);
        private readonly Dictionary<(string System, int Major), AnnualOsVersion> osVersions = new();
        private readonly Dictionary<string, AnnualOsVersion> currentOsVersions = new(StringComparer.Ordinal);
        private readonly List<OsResearch> osResearch = new();
        private readonly List<AnnualOemAgreement> oemHistory = new();
        private readonly Dictionary<(string Oem, string Isa, string System), int> oemAgreementIndexes = new();
        private readonly Dictionary<(string Oem, string Region, string System), double> oemAffinities = new();
        private readonly Dictionary<(string Oem, string Isa, string Region, bool Institutional), PortOffer?> oemChoices = new();
        private ILookup<string, PortOffer> osOffers = Array.Empty<PortOffer>().ToLookup(offer => offer.Port.IsaId);
        private AnnualPlatformTarget leadingOsPlatform;

        private static readonly string[] OsNameHeads = ["Aven", "Brevi", "Corvi", "Daru", "Emino", "Feren", "Gavri", "Hesca", "Ivora", "Jorvi", "Kelvi", "Lunet"];
        private static readonly string[] OsNameTails = ["brial", "cairn", "delis", "faryn", "glade", "mire", "nivar", "ravel", "senn", "taren", "vessa"];

        private string IndependentHardwareIsa(WorldAnnualFirm firm, DateOnly on)
        {
            if (UsesPooledOpening(rulesVersion)) return RepresentativeHardwareIsa(firm, on);
            // OEM platform investment persists across product generations. New standards can displace
            // an OEM choice only once its word size and release date fit the hardware generation.
            decimal preference = Draw(0, firm.RegionId, "isa", firm.Id, "standard");
            int branch = on.Year >= 1992 && preference >= .974m ? 4 : on.Year >= 1985 && preference >= .897m ? 3 :
                on.Year >= 1964 && preference >= .735m ? 2 : on.Year >= 1962 && preference >= .554m ? 1 : 0;
            return IndependentIsas[branch].IsaId;
        }

        private void AdvanceOperatingSystems(DateOnly on)
        {
            if (on.Month == 5)
            {
                StartOsResearch(on);
                StartOsPorts(on);
            }
            for (int i = 0; i < osResearch.Count;)
            {
                var work = osResearch[i];
                if (work.DueOn > on) { i++; continue; }
                osResearch.RemoveAt(i);
                var family = osFamilies[work.SystemId];
                if (!firms[family.PublisherId].Active && !osVersions.ContainsKey((work.SystemId, work.Major))) continue;
                var port = CompleteOsPort(family, work.IsaId, on);
                if (osVersions.TryGetValue((work.SystemId, work.Major), out var existing))
                    SaveOsVersion(existing with { Ports = [.. existing.Ports, port] });
                else
                    SaveOsVersion(new(work.SystemId, work.Major, on, on.AddYears(7), [port]));
            }
            RefreshOsOffers(on);
            if (on.Month == 5) MigrateInstallations(on);
        }

        private void RefreshOsOffers(DateOnly on)
        {
            osOffers = currentOsVersions.Values.Where(version => version.SupportEndsOn > on &&
                    (firms[osFamilies[version.SystemId].PublisherId].Active || osFamilies[version.SystemId].License == "Open"))
                .OrderBy(version => version.SystemId, StringComparer.Ordinal)
                .SelectMany(version => version.Ports.Select(port => new PortOffer(osFamilies[version.SystemId], version, port)))
                .ToLookup(offer => offer.Port.IsaId, StringComparer.Ordinal);
            oemChoices.Clear();
        }

        private void StartOsResearch(DateOnly on)
        {
            foreach (var version in currentOsVersions.Values.OrderBy(row => row.SystemId, StringComparer.Ordinal))
            {
                var family = osFamilies[version.SystemId];
                if (!firms[family.PublisherId].Active || osResearch.Any(row => row.SystemId == family.SystemId)) continue;
                int cycle = 3 + (int)(Draw(0, "", "os", family.SystemId, "cycle") * 4);
                if (on.Year < version.ReleasedOn.Year + cycle - 1 || on >= version.SupportEndsOn) continue;
                if (version.Major > 1 && on.Year >= 1984 && FamilyInstalled(family.SystemId) < GlobalComputerCount() / 2400) continue;
                foreach (var port in version.Ports)
                    osResearch.Add(new(family.SystemId, version.Major + 1, port.IsaId, on, on.AddYears(1)));
            }

            if (on.Year < 1967) return;
            int projectsToFund = on.Year < 1982 ? (on.Year % 4 == 0 ? 0 : 1) : on.Year % 3 == 0 ? 0 : 1;
            if (projectsToFund == 0) return;
            var candidates = firms.Values.Where(firm => firm.Active && firm.Industry is "software" or "hardware" or "services" &&
                    firm.Staff >= 4 && !osFamilyBirths.ContainsKey(firm.Id) && HasKnowledge(firm.Id, "console_os", on))
                .Select(firm => (Firm: firm, Merit: firm.Reputation * .2m + (HasKnowledge(firm.Id, "os.Hal", on) ? .25m : 0m) +
                    Draw(on.Year, firm.RegionId, "os", firm.Id, "venture")))
                .OrderByDescending(row => row.Merit).ThenBy(row => row.Firm.Id, StringComparer.Ordinal).Take(projectsToFund);
            foreach (var candidate in candidates.ToArray())
            {
                var firm = candidate.Firm;
                int serial = osFamilies.Count;
                string id = FormattableString.Invariant($"annual-os/{serial + 1:D3}");
                var available = IndependentIsas.Where(row => row.AvailableOn <= on).ToArray();
                int primary = serial < 6 ? serial % 3 : serial % available.Length;
                int nameOffset = (int)(Draw(0, "", "os", "", "naming") * (OsNameHeads.Length * OsNameTails.Length));
                int name = (serial + nameOffset) % (OsNameHeads.Length * OsNameTails.Length);
                string license = serial % 5 == 2 ? "Open" : "Paid";
                string positioning = serial < 3 ? "General-purpose" : serial % 3 == 0 ? "Institutional" : "Personal";
                osFamilies.Add(id, new(id, firm.Id, OsNameHeads[name % OsNameHeads.Length] + OsNameTails[name / OsNameHeads.Length], license, positioning));
                osFamilyBirths.Add(firm.Id, on.Year);
                osResearch.Add(new(id, 1, available[primary].IsaId, on, on.AddYears(1)));
            }
        }

        private void StartOsPorts(DateOnly on)
        {
            if (on.Year < 1978 || !GlobalKnown("os.Hal", on)) return;
            long world = GlobalComputerCount();
            if (world < 1000) return;
            foreach (var version in currentOsVersions.Values.OrderBy(row => row.SystemId, StringComparer.Ordinal))
            {
                var family = osFamilies[version.SystemId];
                int limit = on.Year < 1986 ? 2 : 4;
                if (version.Ports.Length >= limit || version.SupportEndsOn <= on.AddYears(2) ||
                    !firms[family.PublisherId].Active || osResearch.Any(row => row.SystemId == family.SystemId) ||
                    FamilyInstalled(family.SystemId) < world / (version.Ports.Length == 1 ? 8 : 4)) continue;
                var candidate = IndependentIsas.Where(isa => isa.AvailableOn <= on &&
                        version.Ports.All(port => port.IsaId != isa.IsaId) && globalIsaUnits.GetValueOrDefault(isa.IsaId) > world / 25)
                    .OrderByDescending(isa => globalIsaUnits.GetValueOrDefault(isa.IsaId)).FirstOrDefault();
                if (candidate != null) osResearch.Add(new(family.SystemId, version.Major, candidate.IsaId, on, on.AddYears(2)));
            }
        }

        private long GlobalComputerCount() => globalComputerCount;
        private long FamilyInstalled(string system) => installedByFamily.GetValueOrDefault(system);

        private AnnualOsPort CompleteOsPort(AnnualOsFamily family, string isa, DateOnly on)
        {
            string publisher = family.PublisherId;
            string[] capabilities = ["console_os", "os.Hal", "sdk", "os.Preempt", "os.Paging", "os.Graphics", "os.Wide", "3d_v2"];
            var language = DevelopmentLanguage(publisher, WorldAnnualProductKind.Software, on);
            string[] engines = on.Year >= 1998 && SupportsAnnualNativeEngine(language) &&
                HasKnowledge(publisher, "3d_v2", on) && HasKnowledge(publisher, "sdk", on) ? ["commercial_native_1998"] : [];
            return new(isa, on, capabilities.Where(tech => HasKnowledge(publisher, tech, on)).ToArray(),
                language == null ? ["ASM"] : ["ASM", language.Id], engines);
        }

        private void SaveOsVersion(AnnualOsVersion version)
        {
            osVersions[(version.SystemId, version.Major)] = version;
            if (currentOsVersions.GetValueOrDefault(version.SystemId)?.Major > version.Major) return;
            currentOsVersions[version.SystemId] = version;
        }

        private AnnualPlatformTarget BookDevicePreinstall(WorldAnnualProduct hardware, string region, bool institutional,
            DateOnly on, DateOnly delivery, string orderId)
        {
            decimal uncoveredRate = on.Year < 1980 ? .27m : Math.Max(.009m, .22m - (on.Year - 1980) * .012m);
            if (on.Year < 1985 && hardware.TechId != "device.Desktop") uncoveredRate += .07m;
            if (Draw(on.Year, region, "oem", orderId, "unbundled") < uncoveredRate ||
                ChooseOs(hardware, region, institutional, on) is not { } selected || selected.Version.SupportEndsOn <= delivery)
                return null;
            var key = (hardware.CompanyId, hardware.InstructionSetId, selected.Family.SystemId);
            var agreement = CurrentOemAgreement(key);
            if (agreement == null || agreement.Major != selected.Version.Major || agreement.EffectiveUntil <= delivery)
            {
                bool extend = agreement?.Major == selected.Version.Major && agreement.EffectiveUntil > on;
                var start = extend ? agreement.EffectiveFrom : on;
                var end = on.AddYears(2);
                if (end > selected.Version.SupportEndsOn) end = selected.Version.SupportEndsOn;
                int renewalIndex = extend ? oemAgreementIndexes[key] : oemHistory.Count;
                agreement = new(hardware.CompanyId, selected.Family.SystemId, selected.Version.Major, hardware.InstructionSetId,
                    start, end, OemRoyalty(selected.Family));
                oemAgreementIndexes[key] = renewalIndex;
                if (extend) oemHistory[renewalIndex] = agreement;
                else oemHistory.Add(agreement);
            }
            return new(selected.Family.SystemId, selected.Version.Major, hardware.InstructionSetId);
        }

        private void AddDeviceDelivery(WorldAnnualProduct hardware, WorldAnnualContract order) =>
            ChangeInstallations(new(hardware.Id, order.RegionId, order.Institutional),
                order.PreinstalledTarget is { } target ? new(target.SystemId, target.Major) : default,
                hardware.InstructionSetId, order.Quantity);

        private PortOffer? ChooseOs(WorldAnnualProduct hardware, string region, bool institution, DateOnly on)
        {
            var key = (hardware.CompanyId, hardware.InstructionSetId, region, institution);
            if (oemChoices.TryGetValue(key, out var cached) && (cached == null || cached.Value.Version.SupportEndsOn > on)) return cached;
            PortOffer? best = null;
            double bestScore = double.NegativeInfinity;
            string isa = hardware.InstructionSetId;
            long regionalTotal = isaUnits.GetValueOrDefault((isa, region));
            bool mature = on.Year >= 1990;
            long globalTotal = Math.Max(1, globalComputerCount);
            long isaTotal = Math.Max(1, globalIsaUnits.GetValueOrDefault(isa));
            foreach (var offer in osOffers[isa])
            {
                if (offer.Version.SupportEndsOn <= on || offer.Port.CompletedOn > on) continue;
                string system = offer.Family.SystemId;
                var prior = CurrentOemAgreement((hardware.CompanyId, isa, system));
                long regional = familyUnits.GetValueOrDefault((system, isa, region));
                long global = globalFamilyUnits.GetValueOrDefault((system, isa));
                double network = (regional / (double)Math.Max(1, regionalTotal) +
                    global / (double)isaTotal) * .5;
                var affinityKey = (hardware.CompanyId, region, system);
                if (!oemAffinities.TryGetValue(affinityKey, out double affinity))
                {
                    affinity = (double)Draw(0, region, "oem", hardware.CompanyId, system);
                    oemAffinities.Add(affinityKey, affinity);
                }
                double score = affinity * (mature ? .78 : 1.4) + network * (mature ? .98 : .30) +
                    (offer.Port.CapabilityTechIds.Contains("sdk") ? .07 : 0) +
                    (offer.Family.Positioning == (institution ? "Institutional" : "Personal") ? .07 : 0) +
                    (offer.Version.SupportEndsOn.DayNumber - on.DayNumber) / 365.25 * .016 - (double)OemRoyalty(offer.Family) * .7 +
                    (prior == null ? 0 : prior.EffectiveUntil > on ? .15 : .06);
                if (offer.Family.Positioning == "General-purpose") score += mature ? .17 : .035;
                // Shared application libraries make a mature multi-port OS attractive even
                // on a secondary ISA where its local installation share is still small.
                if (mature && offer.Version.Ports.Length > 1)
                {
                    // A mature cross-platform catalog especially benefits customers on secondary ports.
                    bool primaryPort = offer.Version.Ports[0].IsaId == isa;
                    score += (primaryPort ? .20 : .40) * Math.Min(1d, 3d * FamilyInstalled(system) / globalTotal);
                }
                if (score <= bestScore) continue;
                bestScore = score;
                best = offer;
            }
            return oemChoices[key] = best;
        }

        private static decimal OemRoyalty(AnnualOsFamily family) => family.License == "Open" ? 0 : .045m;

        private void RetireCompletedOemAgreements(DateOnly on)
        {
            // Keep active terms and the recent OEM renewal window. Fulfilled institutional
            // orders may still reference a preload while final payment is outstanding.
            var referenced = contracts.Values.Where(order => order.PreinstalledTarget != null)
                .ToLookup(order => (order.SellerId, order.PreinstalledTarget.IsaId, order.PreinstalledTarget.SystemId, order.PreinstalledTarget.Major));
            int position = 0;
            var expiresBefore = on.AddYears(-2);
            for (int i = 0; i < oemHistory.Count; i++)
            {
                var agreement = oemHistory[i];
                var key = (agreement.OemId, agreement.IsaId, agreement.SystemId, agreement.Major);
                if (agreement.EffectiveUntil <= expiresBefore && !referenced[key].Any(order =>
                        agreement.EffectiveFrom <= order.DeliverOn && order.DeliverOn < agreement.EffectiveUntil)) continue;
                oemHistory[position++] = agreement;
            }
            oemHistory.RemoveRange(position, oemHistory.Count - position);
            oemAgreementIndexes.Clear();
            for (int i = 0; i < oemHistory.Count; i++)
            {
                var row = oemHistory[i];
                oemAgreementIndexes[(row.OemId, row.IsaId, row.SystemId)] = i;
            }
            oemAffinities.Clear();
        }
        private AnnualOemAgreement CurrentOemAgreement((string Oem, string Isa, string System) key) =>
            oemAgreementIndexes.TryGetValue(key, out int at) ? oemHistory[at] : null;
    }
}
