using System;
using System.Collections.Generic;

public partial class GameManager
{
    // Select from the validated opening snapshot without changing its firms or identities.
    // Audit mode assumes that fixed assets and depreciation stay on the annual carry ledger.
    internal static HashSet<string> PoolableAnnualServices(WorldAnnualSnapshot snapshot, bool allowCarriedAssets = false)
    {
        var eligible = new HashSet<string>(StringComparer.Ordinal);
        if (snapshot == null) return eligible;

        foreach (var firm in snapshot.Firms)
        {
            if (firm.Active && firm.Industry == "services" && firm.Staff > 0 &&
                CompanyOperatingRules.Scale(firm.Staff) == CompanyScale.Garage &&
                firm.RestrictedCash == 0m && firm.Receivables == 0m && firm.Payables == 0m && firm.Debt == 0m &&
                (allowCarriedAssets || (firm.FixedAssets == 0m && firm.AccumulatedDepreciation == 0m)) &&
                firm.InventoryCost == 0m &&
                firm.SubsidiaryInvestment == 0m && firm.FoundingParentId == null && firm.FoundingSource != "subsidiary")
                eligible.Add(firm.Id);
        }
        if (eligible.Count == 0) return eligible;

        // Even an exited child can still reference its parent in the opening archive.
        foreach (var firm in snapshot.Firms)
            eligible.Remove(firm.FoundingParentId);
        foreach (var product in snapshot.Products)
            eligible.Remove(product.CompanyId);
        foreach (var technology in snapshot.Technologies)
        {
            eligible.Remove(technology.CompanyId);
            eligible.Remove(technology.SourceCompanyId);
        }
        foreach (var project in snapshot.Projects)
            eligible.Remove(project.CompanyId);
        foreach (var item in snapshot.PendingEvents)
            eligible.Remove(item.EntityId);
        foreach (var order in snapshot.Contracts)
        {
            if (order.Delivered == order.Quantity && order.Paid == order.Total) continue;
            eligible.Remove(order.SellerId);
            eligible.Remove(order.BuyerId);
        }
        foreach (var loan in snapshot.Loans)
        {
            eligible.Remove(loan.CompanyId);
            eligible.Remove(loan.LenderId);
        }
        return eligible;
    }
}
