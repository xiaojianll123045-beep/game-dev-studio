using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Serialization;

public sealed partial record CompetitorClosure
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Bankrupt { get; init; }
}

public partial class GameManager
{
    private bool _courtBatchExitIndexDirty;
    private HashSet<string> _courtBatchExitOwners;
    private void RetireBankruptCompany(CompetitorClosure closure, AIStudio studio = null)
    {
        if (_rivalDecisionFirms.TryGetValue(closure.Name, out var firm)) {
            _rivalDecisionOperations.Remove(firm);
            _rivalDecisionUnitCosts.Remove(firm);
        }
        PruneBankruptCompany(Industry, closure);
        _rivalDecisionStudios.Remove(closure.Name);
        _rivalDecisionStudioNames.Remove(closure.Name);
        _rivalDecisionFirms.Remove(closure.Name);
        _rivalDecisionSubsidiaries.Remove(closure.Name);
        _rivalDecisionDesks.Remove(closure.Name);
        _rivalDecisionCapacities.Remove(closure.Name);
        if (studio == null) return;
        _rivalDecisionQuotes.Remove(studio);
        CancelBankruptProductResearch(CompetitorAI.IndustryStudioId(studio));
        var exits = MarketLifecycle.Exits;
        string owner = closure.Id.ToString(CultureInfo.InvariantCulture);
        if (_courtBatchExitIndexDirty) {
            if (_courtBatchExitOwners != null && !_courtBatchExitOwners.Add(owner)) return;
            exits.Pending.Add(new(closure.Closed, owner, MarketCompetitionExitKind.Bankruptcy, null));
            return;
        }
        if (!exits.Pending.Concat(exits.Delivered).Any(row => row.CompanyId == owner && row.Kind == MarketCompetitionExitKind.Bankruptcy))
            exits.Pending.Add(new(closure.Closed, owner, MarketCompetitionExitKind.Bankruptcy, null));
    }

    private void CancelBankruptProductResearch(string company)
    {
        StopRivalProductResearch(company);
        foreach (var product in _rivalProductResearch.SoftwareLibrary.Where(product => product.CompanyId == company))
            CancelSoftwareSponsorship(product.Release);
    }

    private Dictionary<string, HashSet<int>> _courtAnnualModels;
    private static Dictionary<string, HashSet<int>> IndexCourtAnnualModels(IndustryCampaignData data)
    {
        var index = new Dictionary<string, HashSet<int>>(System.StringComparer.Ordinal);
        if (data.AnnualHistory?.Snapshot is not { } snapshot || data.AnnualHandoff is not { } handoff) return index;
        var models = snapshot.Products.Where(row => handoff.HardwareModels.ContainsKey(row.Id))
            .ToLookup(row => row.CompanyId, row => handoff.HardwareModels[row.Id]);
        // Match FirstOrDefault even when the first namesake owns no models.
        var empty = new HashSet<int>();
        foreach (var firm in snapshot.Firms) {
            if (firm.Name != null && !index.ContainsKey(firm.Name))
                index.Add(firm.Name, models.Contains(firm.Id) ? models[firm.Id].ToHashSet() : empty);
        }
        return index;
    }

    private CourtOrderExits _courtOrderExits;
    private sealed class CourtOrderExits
    {
        internal readonly HashSet<int> Ids = new();
        internal readonly HashSet<string> Names = new(System.StringComparer.Ordinal);
        internal IndustryRivalResourceOrders FilterResources(IndustryRivalResourceOrders orders)
        {
            if (orders == null || Ids.Count == 0) return orders;
            var equipment = orders.Equipment.Where(x => !Ids.Contains(x.CompanyId)).ToArray();
            var wafers = orders.Wafers.Where(x => !Names.Contains(x.Company)).ToArray();
            return equipment.Length == 0 && wafers.Length == 0 ? null : orders with {
                Equipment = equipment, Wafers = wafers, AuctionYear = equipment.Length == 0 ? -1 : orders.AuctionYear };
        }
        internal void Flush(List<CompetitorBoardReviewOrder> reviews, List<CompetitorChiefOrder> chiefs, List<CompetitorChannelOrder> channels,
            List<CompetitorPackagingOrder> packaging, List<CompetitorSpecialistLicenseOrder> licenses)
        {
            if (Ids.Count == 0) return;
            reviews.RemoveAll(order => Ids.Contains(order.CompanyId));
            chiefs.RemoveAll(order => Ids.Contains(order.CompanyId));
            channels.RemoveAll(order => Names.Contains(order.Company));
            packaging.RemoveAll(order => Ids.Contains(order.CompanyId));
            licenses.RemoveAll(order => Ids.Contains(order.SellerId) || Ids.Contains(order.BuyerId));
        }
    }
#if DEBUG
    internal static void CheckCourtOrders()
    {
        var batch = new CourtOrderExits();
        var reviews = new List<CompetitorBoardReviewOrder>();
        var chiefs = new List<CompetitorChiefOrder>();
        var channels = new List<CompetitorChannelOrder>();
        var packaging = new List<CompetitorPackagingOrder>();
        var licenses = new List<CompetitorSpecialistLicenseOrder>();
        for (int i = 0; i < 13200; i++) {
            packaging.Add(new(i, 0, 1, 1));
            licenses.Add(new(i, (i + 1) % 13200, 0, EmpireKind.Software, 1, 1));
            reviews.Add(new(i, 0, 0, 0, 0, 0, "", 0, default));
            chiefs.Add(new(i, 0, 0, ""));
            channels.Add(new($"c{i}", "", 0, 0, "", 0, false));
        }
        var expected = chiefs.ToList();
        var oldReviews = reviews.ToList(); var oldChannels = channels.ToList();
        var oldPackaging = packaging.ToList(); var oldLicenses = licenses.ToList();
        var timer = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 3714; i++) {
            int id = i * 3;
            string name = $"c{id}";
            oldReviews.RemoveAll(x => x.CompanyId == id);
            oldChannels.RemoveAll(x => x.Company == name);
            oldPackaging.RemoveAll(x => x.CompanyId == id);
            oldLicenses.RemoveAll(x => x.SellerId == id || x.BuyerId == id);
            expected.RemoveAll(x => x.CompanyId == id);
        }
        double oldMs = timer.Elapsed.TotalMilliseconds; timer.Restart();
        for (int i = 0; i < 3714; i++) { batch.Ids.Add(i*3); batch.Names.Add($"c{i*3}"); }
        batch.Flush(reviews, chiefs, channels, packaging, licenses);
        timer.Stop();
        if (!chiefs.SequenceEqual(expected) || !reviews.SequenceEqual(oldReviews) || !channels.SequenceEqual(oldChannels) ||
            !packaging.SequenceEqual(oldPackaging) || !licenses.SequenceEqual(oldLicenses))
            throw new System.InvalidOperationException("Court order cleanup mismatch");
        Godot.GD.Print($"COURT ORDERS PASS tables=5 exits=3714 kept={chiefs.Count} licenses={licenses.Count} oldMs={oldMs:F2} batchMs={timer.Elapsed.TotalMilliseconds:F2}");
        var source = new IndustryRivalResourceOrders(10, 2010,
            Enumerable.Range(0, 13200).Select(i => new IndustryRivalEquipmentOffer(i, $"c{i}", "AU", 1, 10)).ToArray(),
            Enumerable.Range(0, 13200).Select(i => new IndustryRivalWaferBid($"c{i}", 1)).ToArray());
        timer.Restart();
        var filtered = batch.FilterResources(source);
        timer.Stop();
        if (filtered.AuctionYear != 2010 || filtered.EffectiveMonth != 10 ||
            !filtered.Equipment.Select(x => x.CompanyId).SequenceEqual(expected.Select(x => x.CompanyId)) ||
            !filtered.Wafers.Select(x => x.Company).SequenceEqual(oldChannels.Select(x => x.Company)) ||
            batch.FilterResources(source with { Equipment = [source.Equipment[0]] }).AuctionYear != -1 ||
            batch.FilterResources(source with { Equipment = [source.Equipment[0]], Wafers = [source.Wafers[0]] }) != null)
            throw new System.InvalidOperationException("Court resource order cleanup mismatch");
        Godot.GD.Print($"COURT RESOURCES PASS equipment={filtered.Equipment.Length} wafers={filtered.Wafers.Length} batchMs={timer.Elapsed.TotalMilliseconds:F2}");
    }
#endif
    private void PruneBankruptCompany(IndustryCampaignData data, CompetitorClosure closure)
    {
        int id = closure.Id;
        string name = closure.Name;
        data.Competitors.Firms.RemoveAll(desk => desk.Name == name);
        data.Competitors.PendingDecisions.RemoveAll(desk => desk.Name == name);
        int boardSlot = CompetitorBoardSlot(data.CompetitorBoards, id);
        if (boardSlot >= 0) data.CompetitorBoards.RemoveAt(boardSlot);
        if (_courtOrderExits != null && ReferenceEquals(data, Industry)) {
            _courtOrderExits.Ids.Add(id); _courtOrderExits.Names.Add(name);
        } else {
            data.CompetitorBoardReviews.RemoveAll(order => order.CompanyId == id);
            data.CompetitorChiefOrders.RemoveAll(order => order.CompanyId == id);
            data.CompetitorChannelOrders.RemoveAll(order => order.Company == name);
            data.Population.PackagingOrders.RemoveAll(order => order.CompanyId == id);
            data.Population.LicenseOrders.RemoveAll(order => order.SellerId == id || order.BuyerId == id);
        }
        if (data.ScientistOrder?.CompanyId == id) data.ScientistOrder = null;
        if (data.PoachingOrder?.CompanyId == id) data.PoachingOrder = null;
        data.FactoryPlans.RemoveAll(plan => plan.CompanyId == id);
        data.Climate.PendingRivalResearch.Remove(id);
        if ((_courtOrderExits == null || !ReferenceEquals(data, Industry)) && data.RivalResourceOrders is { } orders) {
            var equipment = orders.Equipment.Where(offer => offer.CompanyId != id).ToArray();
            var wafers = orders.Wafers.Where(bid => bid.Company != name).ToArray();
            data.RivalResourceOrders = equipment.Length == 0 && wafers.Length == 0 ? null :
                orders with { Equipment = equipment, Wafers = wafers, AuctionYear = equipment.Length == 0 ? -1 : orders.AuctionYear };
        }
        var relevantLots = _courtLotBatch != null && ReferenceEquals(data, Industry)
            ? _courtLotBatch.Related(id)
            : data.Liquidation.Auctions.Where(lot => lot.Result == CompetitorLotResult.Open);
        foreach (var lot in relevantLots) {
            if (lot.Seller == id) {
                lot.PendingBids = null;
                lot.Result = CompetitorLotResult.Withdrawn;
            } else if (lot.PendingBids is { } pending && pending.Offers.Remove(id) && pending.Offers.Count == 0) {
                lot.PendingBids = null;
            }
        }

        var firms = data.Rivals.Firms;
        int slot;
        if (_courtFirms != null && ReferenceEquals(firms, MarketRivals.Firms)) {
            if (!_courtFirms.TryGetValue(name, out var indexed)) return;
            slot = firms.IndexOf(indexed);
        } else slot = firms.FindIndex(firm => firm.Name == name);
        if (slot < 0) return;
        var firm = firms[slot];
        HashSet<int> OriginalModels() => data.AnnualHistory?.Snapshot is { } snapshot && data.AnnualHandoff is { } handoff &&
            snapshot.Firms.FirstOrDefault(row => row.Name == name) is { } annualCompany
            ? snapshot.Products.Where(row => row.CompanyId == annualCompany.Id && handoff.HardwareModels.ContainsKey(row.Id))
                .Select(row => handoff.HardwareModels[row.Id]).ToHashSet() : [];
        if (_courtBatchExitOwners != null) _courtAnnualModels ??= IndexCourtAnnualModels(data);
        var annualModels = _courtAnnualModels == null ? OriginalModels() : _courtAnnualModels.GetValueOrDefault(name) ?? [];
#if DEBUG
        if (SteamManager.QaIsolationActive && System.Environment.GetEnvironmentVariable("GDT_VERIFY_ANNUAL_MODELS") == "1" &&
            !annualModels.SetEquals(OriginalModels())) throw new System.InvalidOperationException("Court model mismatch");
#endif
        var capitalLines = firm.DivestedLines.Where(line => line.CapitalId > 0 &&
            data.Kernel.Finance.Assets.Any(asset => asset.Owner == line.CapitalId)).ToList();
        if (firm.ShippedModels.Count == 0 && annualModels.Count == 0 && capitalLines.Count == 0 &&
            !firm.AcquiredPlayerHardware && firm.EntrantKey == 0 &&
            firm.FrontierStudy == null && firm.FrontierAttempts is not { Count: > 0 } &&
            firm.Manufacturing?.Models.Any(model => model.MaskResearchProjectId != null) != true) {
            firms.RemoveAt(slot);
            return;
        }

        // Save validators and sold platform rights still resolve the maker through this catalogue.
        // Keep original shipment and paid research evidence and discard the operating ledgers.
        var receipt = new IndustryRivalFirm {
            Name = name, Type = firm.Type, Asset = firm.Asset, Parent = firm.Parent, EntrantKey = firm.EntrantKey,
            AcquiredPlayerHardware = firm.AcquiredPlayerHardware, ModelQuarter = firm.ModelQuarter,
            DivestedLines = capitalLines,
            Performance = firm.Performance, Price = firm.Price, Sdk = firm.Sdk, ShippedModels = firm.ShippedModels,
            ModelBlueprints = firm.ModelBlueprints.Where(row => firm.ShippedModels.ContainsKey(row.Key) || annualModels.Contains(row.Key))
                .ToDictionary(row => row.Key, row => row.Value),
            FrontierStudy = firm.FrontierStudy, FrontierAttempts = firm.FrontierAttempts
        };
        foreach (string adoption in new[] { "store", "f2p" })
            if (firm.Adopted.Contains(adoption)) receipt.Adopted.Add(adoption);
        if (firm.Manufacturing is { } factory) {
            var products = factory.Models.Where(model => firm.AcquiredPlayerHardware || firm.ShippedModels.ContainsKey(model.Id - 1) ||
                    annualModels.Contains(model.Id - 1) || model.MaskResearchProjectId != null)
                .Select(model => new IndustryHardwareProduct {
                    Id = model.Id, Name = model.Name, Blueprint = model.Blueprint, LaunchMonth = model.LaunchMonth,
                    GenerationMonth = model.GenerationMonth, TechRestorationGrade = model.TechRestorationGrade,
                    MaskResearchProjectId = model.MaskResearchProjectId, FirstSale = model.FirstSale, LastSale = model.LastSale,
                    ShippedUnits = model.ShippedUnits, PlayerUnits = model.PlayerUnits,
                    SourceProductId = model.SourceProductId, PredecessorId = model.PredecessorId,
                    F13Service = model.F13Service, F24Safety = model.F24Safety, Retired = true, Overflow = false
                }).ToList();
            if (products.Count > 0) receipt.Manufacturing = new() { Models = products };
        }
        firms[slot] = receipt;
    }
}
