using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private void B10TransferChipContracts(IndustryRivalFirm firm, string owner)
    {
        string Rename(string party) => party == PlayerTechCompany ? owner : party;
        F15ChipIp RenameAsset(F15ChipIp asset) => asset with { SellerId = Rename(asset.SellerId) };
        var book = HardwareDevelopment;
        book.ChipLicenses = book.ChipLicenses.Select(license => license with {
            BuyerId = Rename(license.BuyerId), Asset = RenameAsset(license.Asset)
        }).ToList();
        book.PlayerChipIpListings = book.PlayerChipIpListings.Select(RenameAsset).ToHashSet();
        book.ChipAgreements = book.ChipAgreements.Select(agreement => agreement with { BuyerId = Rename(agreement.BuyerId) }).ToList();
        if (book.ChipFabWafersUsed.Remove(PlayerTechCompany, out double starts))
            book.ChipFabWafersUsed[owner] = book.ChipFabWafersUsed.GetValueOrDefault(owner) + starts;

        if (book.SiliconSupply.Remove("owned/" + PlayerTechCompany, out var formerFab))
            book.SiliconSupply.TryAdd("owned/" + owner, formerFab);

        var assemblyKeys = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var model in firm.Manufacturing?.Models ?? []) {
            if (model.Blueprint.ChipId == null) continue;
            string oldKey = PlayerAssemblyOrder(model);
            string newKey = RivalAssemblyOrder(firm, model);
            assemblyKeys.Add(oldKey, newKey);
            assemblyKeys.Add(oldKey + "/contract", newKey + "/contract");
            if (book.AllocatedChips.Remove(oldKey, out int units)) book.AllocatedChips.Add(newKey, units);
            if (book.F13ChipBasis.Remove(oldKey, out double basis)) book.F13ChipBasis.Add(newKey, basis);
        }
        for (int i = 0; i < book.Orders.Count; i++) {
            var order = book.Orders[i];
            if (!assemblyKeys.TryGetValue(order.Id, out string key)) continue;
            book.Orders[i] = order with { Id = key,
                AllocationId = order.AllocationId == null ? null : assemblyKeys.GetValueOrDefault(order.AllocationId, order.AllocationId) };
        }
        foreach (var contract in Engineering.FoundryCommitments.Where(contract => contract.ChipId != null))
            contract.OwnerId = Rename(contract.OwnerId ?? PlayerTechCompany);
    }
}
