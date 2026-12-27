using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public partial class IndustryCampaignData
{
    private TechnologyDiffusionBook _technologyDiffusion;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TechnologyDiffusionBook TechnologyDiffusion
    {
        get => _technologyDiffusion;
        set => _technologyDiffusion = value ?? throw new JsonException("Null technology diffusion book.");
    }

    internal void ResetTechnologyEngineering()
    {
        if (_technologyDiffusion is { } book) TechnologyDiffusion = book with { Engineering = TechnologyDiffusionBook.Empty.Engineering };
    }

    internal void MigrateTechnologyDiffusion(WorldTechState world, int month, bool opening = false)
    {
        if (_technologyDiffusion != null) return;
        var orders = TechnologyDiffusionBook.Empty.Engineering;
        var inherited = world.ToSave().Evidence.Where(row => row.CompanyId == GameManager.PlayerTechCompany &&
            !(row.Month > month) && !(row.LicenseEndMonth <= month) &&
            (opening ? (row.Month is null or 0) && row.Kind is WorldTechEvidenceKind.Snapshot or WorldTechEvidenceKind.Legacy :
                row.Kind != WorldTechEvidenceKind.PartialProgress && !WorldTechOpenSource.IsPublication(row)))
            .Select(row => row.TechId).ToHashSet(StringComparer.Ordinal);
        foreach (var node in AppliedResearchCatalog.Definitions)
        {
            if (!inherited.Contains(node.Id) || !world.CanUseAt(GameManager.PlayerTechCompany, node.Id, month)) continue;
            orders = orders.Add(node.Id, new(0, Work: global::TechnologyDiffusion.RequiredWork(node.Info.RequiredManMonths), QualifiedMonth: 0));
        }
        // A legacy save with no recoverable evidence keeps the book absent.
        // A new career records its opening book so later loads never infer an opening from later evidence.
        if (opening || orders.Count != 0)
            TechnologyDiffusion = TechnologyDiffusionBook.Empty with { Engineering = orders };
    }

    internal void ValidateTechnologyDiffusion(int month)
    {
        var book = TechnologyDiffusion;
        if (book == null) return;
        if (book.Version != 1 || book.Engineering == null || book.PublicMarkets == null)
            throw new JsonException("Invalid technology diffusion book.");
        foreach (var (id, order) in book.Engineering)
        {
            if (AppliedResearchCatalog.Find(id) is not { } node || order == null || order.OrderedMonth < 0 ||
                order.OrderedMonth > month || order.LastWorkedMonth < -1 || order.LastWorkedMonth > LastMonth || order.Paid < 0 ||
                !double.IsFinite(order.Work) || order.Work < 0 || order.QualifiedMonth < 0 || order.QualifiedMonth > month)
                throw new JsonException("Invalid technology engineering order.");
            double required = global::TechnologyDiffusion.RequiredWork(node.Info.RequiredManMonths);
            bool inherited = order is { OrderedMonth: 0, LastWorkedMonth: -1, QualifiedMonth: 0 };
            if (order.Work > required || (order.Work == required) != order.QualifiedMonth.HasValue ||
                order.QualifiedMonth.HasValue && order.Paused || inherited && order.Paid != 0 || !inherited &&
                (order.LastWorkedMonth >= 0 && order.LastWorkedMonth <= order.OrderedMonth ||
                (order.Work > 0) != (order.LastWorkedMonth >= 0) || (order.Work > 0) != (order.Paid > 0) ||
                order.QualifiedMonth.HasValue && order.QualifiedMonth != order.LastWorkedMonth))
                throw new JsonException("Invalid technology engineering qualification.");
            if (!inherited && order.QualifiedMonth is int qualified &&
                (!WorldTechnology.CanUseAt(GameManager.PlayerTechCompany, id, qualified) ||
                 node.Prerequisites.Any(prerequisite => !WorldTechnology.CanUseAt(GameManager.PlayerTechCompany, prerequisite, qualified))))
                throw new JsonException("Technology engineering lacks dated implementation rights.");
        }
        foreach (var (id, row) in book.PublicMarkets)
            if (string.IsNullOrWhiteSpace(id) || row == null ||
                row.Stage is not (TechnologyDiffusionStage.CommercialDeployment or TechnologyDiffusionStage.Adoption or TechnologyDiffusionStage.Decline) ||
                row.FirstDeploymentMonth < 0 || row.LastObservedMonth < row.FirstDeploymentMonth || row.LastObservedMonth > LastMonth ||
                !double.IsFinite(row.Usage) || !double.IsFinite(row.PeakUsage) || !double.IsFinite(row.ReachAtDeployment) ||
                row.Usage < 0 || row.PeakUsage <= 0 || row.Usage > row.PeakUsage || row.ReachAtDeployment < 0 || row.LowObservations is < 0 or > 3 ||
                row.Stage != TechnologyDiffusionStage.Decline && row.LowObservations == 3 ||
                row.Stage == TechnologyDiffusionStage.Adoption && !row.FirstAdoptionMonth.HasValue ||
                row.Stage == TechnologyDiffusionStage.CommercialDeployment && row.FirstAdoptionMonth.HasValue ||
                row.FirstAdoptionMonth <= row.FirstDeploymentMonth || row.FirstAdoptionMonth > row.LastObservedMonth)
                throw new JsonException("Invalid observed technology diffusion.");
    }
}

public partial class GameManager
{
    private TechnologyDiffusionBook DiffusionBook => Industry.TechnologyDiffusion ?? TechnologyDiffusionBook.Empty;

    private void InitializeTechnologyDiffusion()
    {
        if (HasIndustryCampaign) Industry.MigrateTechnologyDiffusion(WorldTechnology, 0, opening: true);
    }

    private bool HasEngineeringRights(AppliedResearchDefinition node, int month) =>
        WorldTechnology.CanUseAt(PlayerTechCompany, node.Id, month) &&
        node.Prerequisites.All(id => WorldTechnology.CanUseAt(PlayerTechCompany, id, month));

    internal bool CanDeployAppliedTechnology(string id) => CanDeployAppliedTechnology(id, GameMonth);

    internal bool CanDeployAppliedTechnology(string id, int month) => AppliedResearchCatalog.Find(id) is { } node &&
        (HasIndustryCampaign
            ? DiffusionBook.Engineering.GetValueOrDefault(id)?.QualifiedMonth is int qualified && qualified <= month && HasEngineeringRights(node, month)
            : HasAppliedResearch(id));

    private (double Capability, double Facilities) TechnologyEngineeringResources(AppliedResearchDefinition node)
    {
        double capacity = 0, equipped = 0;
        var labs = new Dictionary<int, double>();
        foreach (var person in _empMgr.Employees)
        {
            // Use idle delivery time after the portfolio, side contracts and protected exploration.
            if ((_teamMgr.TeamOf(person)?.Task ?? TeamTask.None) != TeamTask.None ||
                person.GetSkillLevel(node.Info.PrimarySkill) < node.Info.PrimarySkillLevel) continue;
            double effort = StudioResearchNet(person) * (1 - ResearchEmployeeReserved(person));
            if (node.Info.SecondarySkill is SkillType secondary && person.GetSkillLevel(secondary) < node.Info.SecondarySkillLevel)
                effort *= .5;
            if (effort <= 0) continue;
            int site = _workplace?.People.GetValueOrDefault(person.Id)?.Campus ?? 1;
            if (!labs.TryGetValue(site, out double lab)) labs[site] = lab = WorkplaceSiteStats(site).Lab;
            capacity += effort;
            // A seated engineering workstation can run ordinary software tests. A hardware pilot
            // needs a lab or usable production line in addition to a staffed workstation.
            double bench = WorkplaceResearchRate(person);
            if (node.Effect.Context == AppliedResearchContext.Hardware && !Hardware.Lines.Any(line => line.RetoolUntil <= GameMonth))
                bench *= Math.Min(1, lab);
            equipped += effort * Math.Clamp(bench * (1 + lab), 0, 2);
        }
        return (capacity, capacity > 0 ? equipped / capacity : 0);
    }

    private static long EngineeringRate => Math.Max(1, (long)Math.Ceiling(TechRoadmap.Balance.BudgetUnit * 1.25));

    private KeyValuePair<string, TechnologyEngineeringOrder> NextTechnologyEngineering(TechnologyDiffusionBook book, int month) =>
        book.Engineering.Where(row => row.Value is { Paused: false, QualifiedMonth: null } &&
            row.Value.OrderedMonth < month && row.Value.LastWorkedMonth < month &&
            HasEngineeringRights(AppliedResearchCatalog.Find(row.Key), month))
            .OrderBy(row => row.Value.OrderedMonth).ThenBy(row => row.Key, StringComparer.Ordinal).FirstOrDefault();

    private double TechnologyReach(AppliedResearchDefinition node)
    {
        if (node.Effect.Context == AppliedResearchContext.Network)
            return Industry.InternetMarket?.LastSnapshot?.FindRegion(HomeRegion)?.ServiceableAccounts ?? 0;
        return TechnologyDeviceReach(HomeRegion);
    }

    private double TechnologyDeviceReach(string region) => GameDeviceCohorts(region, Platform.PC, GameMonth).Sum(cohort => cohort.Units) +
        GameDeviceCohorts(region, Platform.Console, GameMonth).Sum(cohort => cohort.Units) +
        GameDeviceCohorts(region, Platform.Mobile, GameMonth).Sum(cohort => cohort.Units);

    internal TechnologyDiffusionPreview PreviewTechnologyDiffusion(string id)
    {
        if (!HasIndustryCampaign || AppliedResearchCatalog.Find(id) is not { } node) return null;
        double research = _techMgr.ResearchProgress.GetValueOrDefault(id);
        double required = TechnologyDiffusion.RequiredWork(node.Info.RequiredManMonths);
        var order = DiffusionBook.Engineering.GetValueOrDefault(id);
        bool qualified = order?.QualifiedMonth.HasValue == true;
        bool ordered = order is { Paused: false, QualifiedMonth: null };
        bool prototype = WorldTechnology.HasAcquired(PlayerTechCompany, id) || order != null;
        var stage = qualified || ordered || order?.Work > 0 ? TechnologyDiffusionStage.Engineering :
            TechnologyDiffusion.ResearchStage(research, node.Info.RequiredManMonths, prototype);
        double progress = stage switch
        {
            TechnologyDiffusionStage.Engineering => order.Work / required,
            TechnologyDiffusionStage.Prototype => 1,
            _ => Math.Clamp(research / node.Info.RequiredManMonths, 0, 1)
        };
        var (capability, facilities) = prototype && !qualified ? TechnologyEngineeringResources(node) : default;
        bool licensed = prototype && HasEngineeringRights(node, GameMonth);
        var (work, cost, blocker) = prototype ? TechnologyDiffusion.Quote(required - (order?.Work ?? 0), required,
            capability, facilities, EngineeringRate, _res.ResearchSpendableCash(StudioDue), licensed) : (0d, 0L, "research");
        if (ordered && NextTechnologyEngineering(DiffusionBook, GameMonth + 1).Key is { } next && next != id && licensed)
            (work, cost, blocker) = (0, 0, "queue");
        bool canOrder = !_gameOver && !_closingMonth && !ModDecisionReadOnly && prototype && licensed && !qualified && !ordered;
        return new(stage, progress, work / required, cost, TechnologyReach(node), blocker, ordered, canOrder,
            DiffusionBook.PublicMarkets.GetValueOrDefault(id)?.Stage);
    }

    internal bool TrySetTechnologyEngineering(string id, bool enabled, int quotedMonth)
    {
        if (!HasIndustryCampaign || quotedMonth != GameMonth || _closingMonth || _gameOver || ModDecisionReadOnly ||
            AppliedResearchCatalog.Find(id) is not { } node) return false;
        var book = DiffusionBook;
        var order = book.Engineering.GetValueOrDefault(id);
        if (enabled)
        {
            if (order?.QualifiedMonth != null || order is { Paused: false } || !HasEngineeringRights(node, GameMonth)) return false;
            order = order == null ? new(GameMonth) : order with { Paused = false };
        }
        else
        {
            if (order is not { Paused: false, QualifiedMonth: null }) return false;
            order = order with { Paused = true };
        }
        Industry.TechnologyDiffusion = book with { Engineering = book.Engineering.SetItem(id, order) };
        return true;
    }

    private void CloseTechnologyEngineering()
    {
        if (!HasIndustryCampaign) return;
        var book = DiffusionBook;
        // One line of qualification at a time. Earliest open order has the first claim on shared idle engineering capacity.
        var selected = NextTechnologyEngineering(book, GameMonth);
        if (selected.Value == null || book.Engineering.Values.Any(order => order.LastWorkedMonth == GameMonth)) return;
        var node = AppliedResearchCatalog.Find(selected.Key);
        var order = selected.Value;
        var (capability, facilities) = TechnologyEngineeringResources(node);
        double required = TechnologyDiffusion.RequiredWork(node.Info.RequiredManMonths);
        var (work, cost, _) = TechnologyDiffusion.Quote(required - order.Work, required, capability, facilities,
            EngineeringRate, _res.ResearchSpendableCash(StudioDue), licensed: true);
        if (work <= 0 || !_res.SpendResearchPortfolio(cost, TechnologyMarketTitle(node.Id))) return;
        F21RecordResearch(null, "engineering/" + node.Id, cost);
        double total = work >= required - order.Work ? required : order.Work + work;
        Industry.TechnologyDiffusion = book with { Engineering = book.Engineering.SetItem(node.Id,
            order with { Work = total, LastWorkedMonth = GameMonth, QualifiedMonth = total >= required ? GameMonth : null, Paid = order.Paid + cost }) };
    }

    private void CloseTechnologyDiffusion()
    {
        if (!HasIndustryCampaign) return;
        var book = DiffusionBook;
        var markets = book.PublicMarkets;
        var usage = new Dictionary<string, double>(StringComparer.Ordinal);
        void Report(string id, double units)
        {
            if (units > 0) usage[id] = usage.GetValueOrDefault(id) + units;
        }

        void HardwareSales(IndustryHardwareProduct product, string company, string receipt)
        {
            // The retail units include dealer sales collected in an earlier wholesale posting.
            if (product.LastSale is not { Units: > 0 } sale || sale.Month != GameMonth) return;
            foreach (var id in ShippedHardwareTechnologies(product.Blueprint).Distinct(StringComparer.Ordinal))
                if (WorldTechnology.Receipt(id, receipt) is { } evidence && evidence.CompanyId == company && evidence.Month <= GameMonth)
                    Report(id, sale.Units);
        }
        foreach (var model in Hardware.Products)
            HardwareSales(model, PlayerTechCompany, PlayerHardwareShipmentReceiptId(model.Id));
        foreach (var firm in MarketRivals.Firms)
            if (firm.Manufacturing is { } factory)
                foreach (var model in factory.Models)
                {
                    string company = RivalTechCompany(firm.Name);
                    string proof = firm.AcquiredPlayerHardware ? PlayerHardwareShipmentReceiptId(model.Id) : ProductReceiptId(company, model.Id - 1);
                    HardwareSales(model, company, proof);
                }

        var playerTitles = (_devMgr?.ReleasedGameSources() ?? Enumerable.Empty<GameProject>())
            .Where(game => game.ExistingDesktopId != null && game.Market?.Receipts.LastOrDefault()?.Month == GameMonth)
            .DistinctBy(game => game.ExistingDesktopId).ToDictionary(game => game.ExistingDesktopId, game => game.Market.Receipts[^1], StringComparer.Ordinal);
        var rivalTitles = new Dictionary<(string, long), GameSalesReceipt>();
        if (_competitor != null)
            foreach (var studio in _competitor.Studios)
            {
                string company = RivalTechCompany(studio.Name);
                foreach (var release in studio.Releases)
                    if (release.WorkSerial > 0 && release.MarketSales?.Account?.Receipts.LastOrDefault() is { } sale && sale.Month == GameMonth)
                        rivalTitles[(company, release.WorkSerial)] = sale;
            }
        foreach (var sample in Industry.SoftwareSamples)
        {
            if (sample.Month > GameMonth || !sample.ReleaseId.StartsWith("game/", StringComparison.Ordinal)) continue;
            string[] pieces = sample.ReleaseId.Split('/', 4);
            GameSalesReceipt sale = sample.CompanyId == PlayerTechCompany ? playerTitles.GetValueOrDefault(pieces[1]) :
                long.TryParse(pieces[1], NumberStyles.None, CultureInfo.InvariantCulture, out long serial) ?
                    rivalTitles.GetValueOrDefault((sample.CompanyId, serial)) : null;
            if (sale == null) continue;
            // Regional trade splits paid/free activations from piracy. Both receipt models
            // have already subtracted refunds. Free editions can still reach real users.
            long measured = sale.Trade is { } trade ? trade.Lines.Sum(line => (long)line.Paid) : sale.Units;
            foreach (var id in sample.Technologies.Keys) Report(id, measured);
        }

        double? reach = null;
        foreach (var id in usage.Keys.Union(markets.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            if (AppliedResearchCatalog.Find(id)?.Effect.Context == AppliedResearchContext.Network) continue;
            var previous = markets.GetValueOrDefault(id);
            if (previous == null) reach ??= RegionalMarket.Regions.Sum(TechnologyDeviceReach);
            markets = markets.SetItem(id, TechnologyDiffusion.Observe(previous, GameMonth, usage.GetValueOrDefault(id), reach ?? 0, false));
        }
        if (Industry.InternetMarket?.LastSnapshot is { } network && network.Month == GameMonth - 1)
        {
            double accounts = network.Regions.Sum(row => (double)row.InternetAccounts);
            double web = network.Regions.Sum(row => (double)row.WebAccounts);
            double reachable = network.Regions.Sum(row => (double)row.ServiceableAccounts);
            foreach (var id in new[] { AppliedResearchCatalog.Internetworking, AppliedResearchCatalog.Routing,
                AppliedResearchCatalog.Access, AppliedResearchCatalog.Web })
            {
                var observed = TechnologyDiffusion.Observe(markets.GetValueOrDefault(id), network.Month,
                    id == AppliedResearchCatalog.Web ? web : accounts, reachable, true);
                if (observed != null) markets = markets.SetItem(id, observed);
            }
        }
        if (!ReferenceEquals(markets, book.PublicMarkets)) Industry.TechnologyDiffusion = book with { PublicMarkets = markets };
    }
}
