using System;
using System.Collections.Generic;
using System.Linq;

// Retained on the physical asset until repair or disposal, including across a save at either stage.
internal sealed record InsuranceComputerFailure(string Id, string SiteId, string[] Policies, int? Month = null, int? Day = null, Dictionary<string,InsuranceQuote> Coverage = null);

public partial class GameManager
{
    private const string InsuredComputerHosts = "computers/shared-hosts";

    private static string ComputerPolicyLocation(string socket)
    {
        if (socket?.StartsWith("desk/", StringComparison.Ordinal) == true) return "studio";
        if (socket?.Split('/') is ["floor", var floor, _, _]) return "floor/" + floor;
        if (socket?.Split('/') is ["site", var title, _, _] && int.TryParse(title, out int campus) && campus > 0)
            return InsuranceCampusId(campus);
        return null;
    }

    partial void AddComputerInsuranceSites(Dictionary<string, InsuranceSite> sites)
    {
        if (HasIndustryCampaign)
            foreach (var floor in Estate.Floors.Where(f => f.TitleId == 0 && !f.Transferred))
            {
                string id = FormattableString.Invariant($"floor/{floor.Id}");
                sites.TryAdd(id, new(id, Loc.TrF("insurance.site.floor", floor.Id), false, false, false,
                    Region: floor.Region, PropertyValue: (decimal)Math.Max(0, floor.Book(CR, GameMonth) - floor.Land)));
            }
        if (_computers == null) return;
        if (Computers.Hosts.Count != 0) sites.TryAdd(InsuredComputerHosts, new(InsuredComputerHosts,
            Loc.Tr("insurance.site.hosts"), false, false, false, Region: HomeRegion));
        var assets = Computers.Seats.Where(pair => pair.Value.Active != null)
            .Select(pair => (Site: ComputerPolicyLocation(pair.Key), Asset: pair.Value.Active))
            .Concat(Computers.Hosts.Values.Select(asset => (Site: InsuredComputerHosts, Asset: asset)));
        foreach (var group in assets.Where(pair => pair.Site != null && !pair.Asset.Owner.HasValue && pair.Asset.Source != "lease" && !pair.Asset.Disposed)
            .GroupBy(pair => pair.Site))
            if (sites.TryGetValue(group.Key, out var site))
                sites[group.Key] = site with { ComputerValue = site.ComputerValue + (decimal)group.DistinctBy(pair => pair.Asset.Id).Sum(pair => pair.Asset.Basis) };
    }

    private string ComputerAssetSite(ComputerAsset asset) => Computers.Hosts.ContainsKey(asset.Id) ? InsuredComputerHosts :
        ComputerPolicyLocation(Computers.Seats.FirstOrDefault(x => x.Value.Active?.Id == asset.Id).Key);

    private void LockComputerInsurance(ComputerAsset asset)
    {
        if (asset.Owner.HasValue || asset.Source == "lease" || ComputerAssetSite(asset) is not { } site) return;
        string id = FormattableString.Invariant($"computer/{asset.Id}/failure/{GameMonth}");
        asset.InsuranceFailure = new(id, site, EffectiveInsurance(site, GameMonth, BusinessDay));
    }

    private void ConfirmComputerInsuredLoss(ComputerAsset asset)
    {
        if (asset.InsuranceFailure is not { } pending || ComputerAssetSite(asset) is not { } site) return;
        // No contract signed after the failure was drawn can be backdated to that draw.
        var policies = EffectiveInsurance(site, GameMonth, BusinessDay).Intersect(pending.Policies).ToArray();
        asset.InsuranceFailure = pending with { SiteId = site, Month = GameMonth, Day = BusinessDay,
            Policies = policies, Coverage = FreezeInsuranceQuotes(policies, BusinessDay) };
    }

    private void RecordComputerRepairInvoices(ComputerAsset[] damaged, double walletDebit)
    {
        if (!double.IsFinite(walletDebit) || walletDebit <= 0 || walletDebit > 1e12) return;
        var bills = damaged.Select(a => (Asset: a, Charge: RepairPrice(a))).Where(row => row.Charge > 0).ToArray();
        double billed = bills.Sum(row => row.Charge);
        decimal paid = decimal.Round((decimal)walletDebit, 2), left = paid;
        for (int i = 0; i < bills.Length; i++)
        {
            var (asset, charge) = bills[i];
            decimal share = i + 1 == bills.Length ? left : Math.Min(left, decimal.Round(paid * (decimal)(charge / billed), 2));
            left -= share;
            if (share <= 0 || asset.InsuranceFailure is not { Month: int month, Day: int day } origin) continue;
            string objectId = FormattableString.Invariant($"computer/{asset.Id}");
            string invoice = FormattableString.Invariant($"{objectId}/repair/day/{BusinessDay}");
            var line = new InsuranceLossLine(invoice, objectId, "computer", share, 0, invoice);
            if (_insurance.Incidents.ContainsKey(origin.Id)) RecordInsuranceSupplement(origin.Id, invoice, [line]);
            else AcceptInsuranceOccurrence(new(origin.Id, origin.SiteId, null, month, day, "breakdown", false, false, false,
                [line]), null, origin.Policies, origin.Coverage);
        }
    }
}
