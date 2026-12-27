using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

// Signed driver contracts refer to the Profiler's stable device ID. The cumulative
// shipment watermark belongs to a specific model, including after its maker retires it.
public enum IndustryOsDistribution { Embedded, Oem, OpenCore }
public sealed record IndustryOsRelease(HardwareEngineeringKernel Kernel, HardwareEngineeringPlugin Plugins,
    bool Gui, IndustryOsDistribution Distribution, int Revision, int Month, int DriverGeneration);
public sealed class IndustryOsDriver
{
    public int Generation { get; set; }
    public int Month { get; set; }
    public long Observed { get; set; }
    public double InstallCarry { get; set; }
}
public sealed record IndustryOsStatement(int Month, long Installs, double Forked, double Royalties, double Services, bool Review);

public sealed record IndustryOsRights(IndustryOsRelease Release, SortedDictionary<string, IndustryOsDriver> Drivers)
{
    internal bool Valid(int transferMonth, int savedMonth) => Release != null && Release.Month >= 0 && Release.Month <= transferMonth &&
        transferMonth <= savedMonth && Release.Revision > 0 && Release.DriverGeneration > 0 && Enum.IsDefined(Release.Distribution) &&
        Drivers != null && Drivers.All(row => !string.IsNullOrWhiteSpace(row.Key) && row.Value is {} driver &&
            driver.Month >= 0 && driver.Month <= transferMonth && driver.Generation > 0 &&
            driver.Generation <= Release.DriverGeneration && driver.Observed >= 0 && driver.InstallCarry is >= 0 and < 1);
}

public sealed partial record EmpireTransferredHolding
{
    public IndustryOsRights OperatingSystemRights { get; init; }
}

public sealed class IndustryOperatingSystemState
{
    public IndustryOsRelease DraftImage { get; set; }
    public SortedDictionary<int,int> EmbeddedRevisions { get; set; } = new();
    public string DesktopBrand { get; set; } = "";
    public bool UseDesktopBrand { get; set; }
    public string Target { get; set; } = "draft";
    public HardwareEngineeringKernel Kernel { get; set; }
    public HardwareEngineeringPlugin Plugins { get; set; }
    public bool GuiKit { get; set; }
    public bool GuiEnabled { get; set; }
    public int BundlePercent { get; set; }
    public int ReviewUntil { get; set; } = -1;
    public int DriverGeneration { get; set; } = 1;
    public int KernelMonth { get; set; } = -1;
    public int LastMonth { get; set; } = -1;
    public long PendingLicensed { get; set; }
    // Older saves contain only PendingLicensed. Their unitemized royalties settle at the original rate.
    public long BilledLicensedUnits { get; set; }
    public double CollectedOemFees { get; set; }
    public long PendingOpen { get; set; }
    public double PendingForked { get; set; }
    public double PendingBundleExposure { get; set; }
    public IndustryOsRelease Release { get; set; }
    public int LastTransferredRevision { get; set; }
    public SortedDictionary<string, IndustryOsDriver> Drivers { get; set; } = new(StringComparer.Ordinal);
    public double LicensedBase { get; set; }
    public double ServiceBase { get; set; }
    public double ForkBase { get; set; }
    public IndustryOsStatement Statement { get; set; }

    [JsonIgnore] public double ForkRisk => Release?.Distribution == IndustryOsDistribution.OpenCore ? 1 - BundlePercent / 100d : 0;
    internal bool ValidProfile(HardwareEngineeringPlugin researched, IndustryHardwareBlueprint board) =>
        ProfileFits(Kernel, Plugins, researched, board) && (!GuiEnabled || GuiKit && Plugins.HasFlag(HardwareEngineeringPlugin.Hal));

    internal static bool ProfileFits(HardwareEngineeringKernel kernel, HardwareEngineeringPlugin plugins,
        HardwareEngineeringPlugin researched, IndustryHardwareBlueprint board) => board != null && Enum.IsDefined(kernel) &&
        (plugins & ~researched) == 0 && HardwareEngineeringStack.Supported(board, plugins) == plugins &&
        (kernel == HardwareEngineeringKernel.Monitor || plugins.HasFlag(HardwareEngineeringPlugin.Preempt)) &&
        (kernel != HardwareEngineeringKernel.Full || plugins.HasFlag(HardwareEngineeringPlugin.Hal));

    internal bool CanPublish(IndustryOsDistribution mode, IndustryHardwareBlueprint board, HardwareEngineeringPlugin researched,
        double maturity, bool compiler, double threshold)
    {
        if (!Enum.IsDefined(mode) || !ValidProfile(researched, board)) return false;
        if (mode != IndustryOsDistribution.Embedded && (!GuiEnabled || !compiler || maturity < threshold ||
            Kernel == HardwareEngineeringKernel.Monitor || !Plugins.HasFlag(HardwareEngineeringPlugin.Preempt | HardwareEngineeringPlugin.Hal))) return false;
        return Release == null || Release.Kernel != Kernel || Release.Plugins != Plugins || Release.Gui != GuiEnabled || Release.Distribution != mode ||
            Release.DriverGeneration != DriverGeneration;
    }

    internal bool Publish(int month, IndustryOsDistribution mode, IndustryHardwareBlueprint board, HardwareEngineeringPlugin researched,
        double maturity, bool compiler, IndustryOsRules rules, Func<double, bool> pay)
    {
        if (!CanPublish(mode, board, researched, maturity, compiler, rules.CompilerMaturity) || !pay(rules.ReleaseCost)) return false;
        if (Release is {} previous && ((previous.Plugins ^ Plugins) & (HardwareEngineeringPlugin.Wide | HardwareEngineeringPlugin.Graphics)) != 0)
            DriverGeneration++;
        Release = new(Kernel, Plugins, GuiEnabled, mode, (Release?.Revision ?? LastTransferredRevision) + 1, month, DriverGeneration);
        if (mode != IndustryOsDistribution.OpenCore) BundlePercent = 0;
        return true;
    }

    internal IndustryOsRights TransferRights(out double collectedFees)
    {
        collectedFees = 0;
        if (Release == null) return null;
        var rights = new IndustryOsRights(Release, Drivers);
        LastTransferredRevision = Release.Revision;
        Release = DraftImage = null;
        Drivers = new(StringComparer.Ordinal);
        collectedFees = CollectedOemFees;
        CollectedOemFees = 0;
        PendingLicensed = BilledLicensedUnits = PendingOpen = 0;
        PendingForked = PendingBundleExposure = 0;
        LicensedBase = ServiceBase = ForkBase = 0;
        BundlePercent = 0;
        return rights;
    }

    internal bool CanCertify(string device, IndustryHardwareBlueprint board) => Release is { Distribution: not IndustryOsDistribution.Embedded } r &&
        r.DriverGeneration == DriverGeneration && !string.IsNullOrEmpty(device) &&
        (!Drivers.TryGetValue(device, out var d) || d.Generation != DriverGeneration) && ProfileFits(r.Kernel, r.Plugins, r.Plugins, board);

    internal bool Certify(int month, string device, long shipped, IndustryHardwareBlueprint board, IndustryOsRules rules, Func<double,bool> pay)
    {
        if (shipped < 0 || !CanCertify(device, board) || !pay(rules.CertificationCost + rules.SupportMonths * rules.SupportPerMonth)) return false;
        Drivers[device] = new() { Month = month, Generation = DriverGeneration, Observed = shipped };
        return true;
    }

    internal bool ConfigureBundle(int month, int percent) {
        if (Release?.Distribution != IndustryOsDistribution.OpenCore || percent is < 0 or > 100 || month < ReviewUntil && percent > 0) return false;
        BundlePercent = percent;
        return true;
    }

    // Capture commercial terms when units ship (or before changing the contract).
    // Paid and open preloads can therefore coexist in the same accounting period.
    internal void Observe(string key, long shipped, IndustryOsRules r, double sdk, double ecosystemBonus, int? regionalBundlePercent = null)
    {
        if (!Drivers.TryGetValue(key, out var driver)) return;
        var release = Release?.DriverGeneration == DriverGeneration ? Release : null;
        long whole = ObserveDriver(driver, shipped, release, r, sdk, ecosystemBonus);
        bool open = release?.Distribution == IndustryOsDistribution.OpenCore;
        if (open) {
            PendingOpen += whole;
            double coverage = (regionalBundlePercent ?? BundlePercent) / 100d;
            PendingForked += whole * (1 - coverage);
            PendingBundleExposure += whole * coverage;
        }
        else PendingLicensed += whole;
    }

    internal static long ObserveDriver(IndustryOsDriver driver, long shipped, IndustryOsRelease release,
        IndustryOsRules rules, double sdk, double ecosystemBonus = 0)
    {
        if (shipped <= driver.Observed) return 0;
        long delta = shipped - driver.Observed;
        driver.Observed = shipped;
        if (release == null || release.Distribution == IndustryOsDistribution.Embedded || driver.Generation != release.DriverGeneration) {
            driver.InstallCarry = 0;
            return 0;
        }
        double adoption = release.Distribution == IndustryOsDistribution.OpenCore ? rules.OpenAdoption : rules.LicensedAdoption;
        double demand = delta * Math.Clamp(adoption * (1 + rules.SdkAdoption * Math.Clamp(sdk, 0, 1) + ecosystemBonus), 0, 1) + driver.InstallCarry;
        long whole = Math.Min(delta, (long)Math.Floor(demand));
        driver.InstallCarry = demand - whole;
        return whole;
    }

    internal IndustryOsStatement Close(int month, IndustryOsRules r, bool services, double pressure, out double pressureAdded, int? lastObservedBeforeGap = null, bool legacyReview = true)
    {
        pressureAdded = 0;
        if (month <= LastMonth) return null;
        double retention = r.MonthlyRetention;
        if (LastMonth >= 0 && month != LastMonth + 1) {
            if (lastObservedBeforeGap != LastMonth) throw new InvalidOperationException("Missed OS settlement");
            // Age previously installed units through the omitted interval. Only the observed
            // close can realize pending deliveries, service income or regulatory pressure.
            retention = Math.Pow(retention, month - LastMonth);
        }
        long installs = PendingLicensed + PendingOpen;
        double forked = PendingForked;
        LicensedBase = LicensedBase * retention + PendingLicensed;
        ServiceBase = ServiceBase * retention + PendingOpen - forked;
        ForkBase = ForkBase * retention + forked;
        double fees = (PendingLicensed - BilledLicensedUnits) * r.OemFee + CollectedOemFees;
        BilledLicensedUnits = 0;
        CollectedOemFees = 0;
        double serviceRevenue = services ? ServiceBase * r.ServiceFee : 0;
        if (PendingOpen > 0 && month >= ReviewUntil) pressureAdded = r.RegulatoryRate * PendingBundleExposure / PendingOpen;
        PendingLicensed = PendingOpen = 0;
        PendingForked = PendingBundleExposure = 0;
        bool review = legacyReview && pressureAdded > 0 && pressure + pressureAdded >= r.ReviewThreshold;
        if (review) { ReviewUntil = month + r.ReviewMonths; BundlePercent = 0; }
        LastMonth = month;
        return Statement = new(month, installs, forked, fees, serviceRevenue, review);
    }

    internal void Validate(int month)
    {
        static bool Amount(double n) => double.IsFinite(n) && n >= 0;
        static bool Flags(HardwareEngineeringPlugin flags) => (flags & ~(HardwareEngineeringPlugin)1023) == 0;
        static bool ReleaseValid(IndustryOsRelease p, int month, int generation) => p == null || Enum.IsDefined(p.Distribution) && Enum.IsDefined(p.Kernel) &&
            Flags(p.Plugins) && p.Month >= 0 && p.Month <= month && p.Revision >= 1 && p.DriverGeneration >= 1 && p.DriverGeneration <= generation &&
            (p.Distribution == IndustryOsDistribution.Embedded || p.Gui && p.Kernel != HardwareEngineeringKernel.Monitor && p.Plugins.HasFlag(HardwareEngineeringPlugin.Hal | HardwareEngineeringPlugin.Preempt));
        if (DesktopBrand == null || DesktopBrand.Length > 32 || DesktopBrand.Any(char.IsControl) || UseDesktopBrand && (string.IsNullOrWhiteSpace(DesktopBrand) || !GuiKit))
            throw new JsonException("Invalid studio desktop brand");
        if (!ReleaseValid(Release, month, DriverGeneration) || !ReleaseValid(DraftImage, month, DriverGeneration) || DraftImage?.Revision > Release?.Revision ||
            LastTransferredRevision < 0 || Release != null && Release.Revision <= LastTransferredRevision ||
            EmbeddedRevisions == null || EmbeddedRevisions.Any(x => x.Key < 1 || x.Value < 1 || x.Value > (Release?.Revision ?? LastTransferredRevision)) ||
            (!GuiKit && Release?.Gui == true) || (BundlePercent > 0 && Release?.Distribution != IndustryOsDistribution.OpenCore) ||
            (Release == null && (DraftImage != null || Drivers?.Count > 0)) || string.IsNullOrWhiteSpace(Target) || !Enum.IsDefined(Kernel) || !Flags(Plugins) || GuiEnabled && !GuiKit ||
            KernelMonth < -1 || KernelMonth > month || PendingLicensed < 0 || PendingOpen < 0 ||
            BilledLicensedUnits < 0 || BilledLicensedUnits > PendingLicensed || !Amount(CollectedOemFees) ||
            !Amount(PendingForked) || PendingForked > PendingOpen || !Amount(PendingBundleExposure) || PendingBundleExposure > PendingOpen ||
            DriverGeneration < 1 || BundlePercent is < 0 or > 100 || ReviewUntil < -1 || LastMonth < -1 || LastMonth > month ||
            !Amount(LicensedBase) || !Amount(ServiceBase) || !Amount(ForkBase) || Drivers == null ||
            Drivers.Any(x => string.IsNullOrWhiteSpace(x.Key) || x.Value == null || x.Value.Month < 0 || x.Value.Month > month ||
                x.Value.Generation < 1 || x.Value.Generation > DriverGeneration || x.Value.Observed < 0 || !(x.Value.InstallCarry is >= 0 and < 1)) ||
            ((Statement == null) != (LastMonth == -1)) || Statement is {} t && (t.Month != LastMonth || t.Installs < 0 ||
                !Amount(t.Forked) || t.Forked > t.Installs || !Amount(t.Royalties) || !Amount(t.Services))) throw new JsonException("Invalid OS product or OEM statement");
    }
}
