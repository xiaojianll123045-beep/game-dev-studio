using System.Linq;

internal sealed record FixF10ImporterQuote(string BlockReason, int Days, long Cost);

public partial class GameManager
{
    internal FixF10ImporterQuote PreviewSoftwareImporter(SoftwareRelease release, string format)
        => QuoteSoftwareImporter(release, format, null);

    private FixF10ImporterQuote QuoteSoftwareImporter(SoftwareRelease release, string format, AIStudio owner)
    {
        FixF10ImporterQuote Block(string key) => new(Loc.Tr(key), 0, 0);
        if (release?.ProductLine is not { Retired: false } line || (owner == null
            ? !_software.Library.Contains(release) || IndustryServiceLifeSoftwareEnded(release.Plan.DesktopId)
            : RivalSoftwareOwner(release) != owner)) return Block("software.line.invalid_plan");
        if (owner == null ? SoftwareUpdateReserved(release) : release.MaintenanceDue > 0) return Block("fix.f10.update_slot");
        if (owner == null && (!CanScheduleTechSoftwareUpdate(release, SoftwareUpdate.FormatCompatibility) ||
            !SoftwareDevelopmentEntitled(release.Plan.ProductLine, line.SupportedSystems))) return Block("fix.f06.maintenance_unavailable");
        if (string.IsNullOrWhiteSpace(format) || format == release.Plan.ProductLine.FormatId || line.ImportFormats.Contains(format) ||
            !SoftwareMarketCatalog().Any(p => p.Release.Plan.Genre == release.Plan.Genre && p.Release.Plan.ProductLine.FormatId == format))
            return Block("fix.f10.import_format");
        var rules = FixF10SoftwareBalance.Current;
        int days = rules.ImporterWorkDays * (1 + release.Plan.Scope);
        long cost = rules.ImporterToolsCost * (1 + release.Plan.Scope);
        return new((owner == null ? (decimal)_res.AvailableForBank(cost) : owner.Wallet.Available) < cost ? Loc.Tr("fix.f10.funds") : null, days, cost);
    }

    internal bool TryBuildSoftwareImporter(SoftwareRelease release, string format)
    {
        var quote = PreviewSoftwareImporter(release, format);
        if (quote.BlockReason != null || !TryUpdateReleasedSoftware(release, SoftwareUpdate.FormatCompatibility,
            new(FormatId: format) { BuildsImporter = true }, quote.Days)) return false;
        if (_res.SpendMoney(quote.Cost, "software_production", release.Plan.Name)) return true;
        release.ProductLine.Work = null;
        release.Maintenance = SoftwareUpdate.None;
        release.MaintenanceDue = 0;
        release.F06MaintenancePersonDays = null;
        return false;
    }

    private void RunRivalSoftwareImporters((string OwnerId, SoftwareRelease Release)[] titles)
    {
        foreach (var (owner, release) in titles)
        {
            if (owner == "0" || RivalSoftwareOwner(release) is not { } studio || release.ProductLine.Retired) continue;
            if (release.MaintenanceDue > 0) continue;
            if (RivalResearchRoster(studio, TalentMarketDomain.Software).Length == 0) continue;
            string format = GetSoftwareFormatStandard((SoftwareCategory)release.Plan.Genre);
            var quote = QuoteSoftwareImporter(release, format, studio);
            if (quote.BlockReason != null || !TrySpendRivalResearch(studio, quote.Cost, "software-importer/" + release.Plan.DesktopId)) continue;
            release.ProductLine.Work = new(FormatId: format) { BuildsImporter = true };
            release.Maintenance = SoftwareUpdate.FormatCompatibility;
            release.MaintenanceDue = BusinessDay + quote.Days;
            ReserveSoftwareMaintenanceWork(release, quote.Days);
        }
    }
}
