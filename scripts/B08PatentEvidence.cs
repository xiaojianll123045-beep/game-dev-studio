using System;
using System.Collections.Generic;
using System.Linq;

public sealed record B08HardwarePatentReceipt(int ProductId, int Month, double Amount);

public partial class IndustryCampaignData
{
    public List<B08HardwarePatentReceipt> B08HardwarePatentReceipts { get; set; } = [];
}

public partial class GameManager
{
    private static bool B08PatentInfringes(TechnologyPatent patent, IEnumerable<WorldTechEvidence> licenses, int month) =>
        month >= patent.Granted && month < patent.Expires && !licenses.Any(row => row.Month <= month &&
            (row.SourceCompanyId == patent.Owner || patent.Inventor != null && row.SourceCompanyId == patent.Inventor) &&
            (row.Source == WorldTechOpenSource.Adoption || row.LicenseEndMonth == null || month < row.LicenseEndMonth));

    private void B08BookHardwarePatentRevenue(IndustryHardwareProduct product, double amount)
    {
        var receipts = Industry.B08HardwarePatentReceipts;
        receipts.RemoveAll(r => r.Month <= GameMonth - IntelConfig.Value.QuarterMonths);
        if (amount <= 0) return;
        int index = receipts.FindLastIndex(r => r.ProductId == product.Id && r.Month == GameMonth);
        if (index >= 0) receipts[index] = receipts[index] with { Amount = receipts[index].Amount + amount };
        else receipts.Add(new(product.Id, GameMonth, amount));
    }

    private IEnumerable<(int Month, double Amount)> B08PatentProductRevenue(string target, string product)
    {
        int since = GameMonth - IntelConfig.Value.QuarterMonths;
        if (product.StartsWith("software.shipment/", StringComparison.Ordinal)) {
            var sample = Industry.SoftwareSamples.Find(s => s.CompanyId == PatentParty(target) && SoftwareShipmentReceiptId(s.Number) == product);
            if (sample == null) yield break;
            string[] key = sample.ReleaseId.Split('/', 4);
            if (key[0] == "game" && key.Length >= 2) {
                if (target == RivalPlayer) {
                    var market = _devMgr.ReleasedGameSources().FirstOrDefault(p => p.DesktopId == key[1])?.Market;
                    if (market != null)
                        foreach (var receipt in market.Receipts.Where(r => r.Month > since && r.Month <= GameMonth && r.Net > 0))
                            yield return (receipt.Month, receipt.Net);
                } else if (long.TryParse(key[1], out long serial) && RivalStudio(target) is { } studio &&
                    studio.Releases.Find(g => g.WorkSerial == serial).MarketSales?.Account is { } account) {
                    foreach (var receipt in account.Receipts.Where(r => r.Month > since && r.Month <= GameMonth && r.Net > 0))
                        yield return (receipt.Month, receipt.Net);
                }
            }
            if (key[0] == "enterprise" && key.Length == 4 && target == RivalPlayer && Empire.LastMonth > since && Empire.LastMonth <= GameMonth)
                foreach (var current in Empire.Products.Where(r => r.Id == key[1] && r.LastSales > 0))
                    yield return (Empire.LastMonth, current.LastSales);
            yield break;
        }
        if (target == RivalPlayer) {
            var model = Hardware.Products.Find(p => PlayerHardwareShipmentReceiptId(p.Id) == product);
            if (model == null) yield break;
            var receipts = Industry.B08HardwarePatentReceipts.Where(r => r.ProductId == model.Id && r.Month > since && r.Month <= GameMonth).ToArray();
            foreach (var receipt in receipts) yield return (receipt.Month, receipt.Amount);
            if (model.LastSale is { HardwareGross: > 0 } sale && sale.Month > since && sale.Month <= GameMonth &&
                !receipts.Any(r => r.Month == sale.Month)) yield return (sale.Month, sale.HardwareGross);
            yield break;
        }
        var book = FindRivalFirm(target)?.Manufacturing;
        if (book == null) yield break;
        foreach (var month in book.RecentRetail.Where(r => r.Month > since && r.Month <= GameMonth))
        foreach (var line in month.Products.Where(p => p.Gross > 0 && SampleReceiptId(PatentParty(target), p.Model - 1, "hardware") == product))
            yield return (month.Month, line.Gross);
    }
}
