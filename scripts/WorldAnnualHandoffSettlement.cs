using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    private static HashSet<string> AnnualObligationCompanies(WorldAnnualSnapshot snapshot) =>
        snapshot.PendingEvents.Select(row => row.EntityId).ToHashSet(StringComparer.Ordinal);

    private static bool RequiresAnnualCarryFirm(WorldAnnualFirm firm, IReadOnlySet<string> inheritedObligations) =>
        firm.Active || inheritedObligations.Contains(firm.Id);

    // The studio clock is advanced before the month stages run. At close 1, January is due.
    internal void SettleAnnualIndustryHandoff(int month)
    {
        if (AnnualHistory is not { } history || Industry.AnnualHandoff is not { } ledger || ledger.ClosedMonth >= month) return;
        var cutoff = new DateOnly(history.StartYear, 1, 1);
        if (month <= 0) return;
        DateOnly through = cutoff.AddMonths(month).AddDays(-1);
        var snapshot = history.Snapshot;
        if (ledger.CompletedEvents.Count != snapshot.PendingEvents.Length &&
            CalendarForClose(snapshot, ledger, month) is { } calendar && calendar.HasDue(through))
        {
            var firms = snapshot.Firms.ToDictionary(row => row.Id, StringComparer.Ordinal);
            var products = snapshot.Products.ToDictionary(row => row.Id, StringComparer.Ordinal);
            var contracts = snapshot.Contracts.ToDictionary(row => row.Id, StringComparer.Ordinal);
            var loans = snapshot.Loans.ToDictionary(row => row.Id, StringComparer.Ordinal);
            var deliveryEvents = snapshot.PendingEvents.Where(row => row.Kind == WorldAnnualEventKind.Delivery)
                .ToDictionary(row => row.ContractId, StringComparer.Ordinal);
            var deliveredUnits = ledger.Deliveries.GroupBy(row => row.Value.ContractId ?? row.Key, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Sum(row => row.Value.Units), StringComparer.Ordinal);
            foreach (var item in calendar.Due(through, ledger))
            {
                DateOnly due = ledger.DeferredLoanDates.GetValueOrDefault(item.Id, item.DueOn);
                var company = firms[item.EntityId];
                var balance = ledger.Firms[item.EntityId];
                var studio = _competitor.Studios.Find(studio => studio.Name == company.Name && studio.IsOperating);
                if (item.Kind == WorldAnnualEventKind.LoanPayment)
                {
                    if (!SettleAnnualLoan(ledger, item, loans[item.ContractId], studio, balance, due, through)) continue;
                }
                else
                {
                    var order = contracts[item.ContractId];
                    var product = order.ProductId == null ? null : products[order.ProductId];
                    if (item.Kind == WorldAnnualEventKind.Delivery)
                    {
                        long prior = deliveredUnits.GetValueOrDefault(order.Id);
                        long actual = DeliverAnnualOrder(ledger, order, product, company, studio, balance, month, prior);
                        deliveredUnits[order.Id] = prior + actual;
                        if (prior + actual != order.Quantity) continue;
                    }
                    else
                    {
                        if (order.Delivered == 0 && !ledger.CompletedEvents.Contains(deliveryEvents[order.Id].Id)) continue;
                        PayAnnualOrder(ledger, order, product, studio, balance);
                    }
                }
                ledger.CompletedEvents.Add(item.Id);
            }
        }
        AdvanceAnnualProjects(history, ledger, through, month);
        EndAnnualProductSupport(history, ledger, through);
        RetireAnnualHouseholdDevices(history, ledger, month);
        ledger.ClosedMonth = month;
    }

    private long DeliverAnnualOrder(WorldAnnualHandoffLedger ledger, WorldAnnualContract order, WorldAnnualProduct product,
        WorldAnnualFirm company, AIStudio studio, WorldAnnualCarryFirm balance, int closeMonth, long prior)
    {
        bool household = IsAnnualHouseholdDelivery(product, order);
        string batchId = prior == 0 ? order.Id : AnnualDeliveryBatchId(order.Id, closeMonth);
        if (ledger.Deliveries.ContainsKey(batchId) || order.Delivered != 0 || order.Paid != 0 ||
            prior >= order.Quantity || prior != 0 && !household)
            throw new InvalidOperationException($"Repeated annual delivery {order.Id}");
        long quantity = order.Quantity - prior;
        DateOnly deliveredOn = order.DeliverOn;
        if (household)
        {
            if (ledger.ReservedInventory.GetValueOrDefault(product.Id) < quantity)
                throw new InvalidOperationException($"Missing annual inventory reserve {order.Id}");
            quantity = SettleAnnualHouseholdDevices(order, product, closeMonth, batchId, quantity);
            if (quantity == 0) return 0;
            var monthStart = new DateOnly(AnnualHistory.StartYear, 1, 1).AddMonths(closeMonth - 1);
            if (deliveredOn < monthStart) deliveredOn = monthStart;
        }
        decimal amount = AnnualDeliveredAmount(order, prior + quantity) - AnnualDeliveredAmount(order, prior);
        decimal basis;
        if (product == null)
        {
            basis = AnnualMoney(order.Total * .22m);
            if (balance.RestrictedCash < basis) throw new InvalidOperationException($"Missing annual supplies reserve {order.Id}");
            balance.RestrictedCash -= basis;
            AddAnnualExternal(ledger.ExternalCashChanges, "external/service-inputs/" + order.RegionId, basis);
        }
        else
        {
            if (WorldAnnualStockHandoff.Owns(product))
                basis = WorldAnnualStockHandoff.Deliver(ledger.GameAndSoftwareInventory, order);
            else
            {
                basis = product.UnitCost * quantity;
                long reserved = ledger.ReservedInventory.GetValueOrDefault(product.Id);
                if (reserved < quantity) throw new InvalidOperationException($"Missing annual inventory reserve {order.Id}");
                ledger.ReservedInventory[product.Id] = reserved - quantity;
            }
            IndustryRivalFirm maker = null;
            if (product.Kind == WorldAnnualProductKind.Computer && ledger.HardwareModels.ContainsKey(product.Id))
                maker = MarketRivals.Firms.Find(row => row.Name == company.Name) ??
                    throw new InvalidOperationException($"Missing annual manufacturer {company.Id}/{product.Id}");
            if (AnnualHardwareRuntime(ledger, company.Name, product.Id) is { } hardware)
            {
                var (firm, model, unit) = hardware;
                unit.ShippedUnits += quantity;
                if (household) unit.PlayerUnits += quantity;
                unit.FirstSale ??= new() { Month = closeMonth,
                    Units = checked((int)quantity), Players = order.Institutional ? 0 : checked((int)quantity) };
            }
            if (maker != null)
            {
                int count = checked((int)quantity);
                RecordRivalShipment(maker, ledger.HardwareModels[product.Id], count, order.Institutional ? 0 : count, 0, maker.Performance);
            }
            var receipt = new WorldAnnualDeliveryReceipt(deliveredOn, closeMonth, product.Id, order.RegionId, quantity,
                order.Institutional, maker != null) { ContractId = household ? order.Id : null, HasInstallationEvidence = household };
            ledger.Deliveries.Add(batchId, receipt);
            RecordAnnualHardwareShipmentTechnology(product, company, batchId, receipt);
            if (product.Kind == WorldAnnualProductKind.Game)
                AddAnnualGameSales(company.Name, studio, product.Id, order.Quantity);
            else if (studio != null && product.Kind == WorldAnnualProductKind.Software &&
                _rivalProductResearch.SoftwareLibrary.FirstOrDefault(row => row.Release.Plan.DesktopId == product.Id)?.Release is { } software)
            {
                software.Users += order.Quantity;
                software.Active += order.Quantity;
                software.Audience = Math.Max(software.Audience, software.Users);
                software.Orders += order.Quantity;
                software.ProductLine.RetailOrders += order.Quantity;
                software.ProductLine.ActiveRetailUsers += order.Quantity;
                AddAnnualSoftwareCustomers(software, order.RegionId, order.Quantity, order.Quantity, closeMonth);
            }
        }
        balance.Receivables += amount;
        balance.RetainedEarnings += amount - basis;
        AddAnnualExternal(ledger.ExternalPayableChanges, order.BuyerId, amount);
        return quantity;
    }

    private static void PayAnnualOrder(WorldAnnualHandoffLedger ledger, WorldAnnualContract order, WorldAnnualProduct product,
        AIStudio studio, WorldAnnualCarryFirm balance)
    {
        if (product != null && order.Delivered != order.Quantity && !ledger.Deliveries.ContainsKey(order.Id))
            throw new InvalidOperationException($"Undelivered annual order {order.Id}");
        if (balance.Receivables < order.Total) throw new InvalidOperationException($"Unconfirmed annual receivable {order.Id}");
        decimal levy = product == null || order.OriginRegionId == order.RegionId ? 0 : order.Total - order.Quantity * product.UnitPrice;
        PostAnnualCash(studio, balance, order.Total - levy, StudioCashKind.Contract, order.Id);
        balance.Receivables -= order.Total;
        balance.RetainedEarnings -= levy;
        AddAnnualExternal(ledger.ExternalCashChanges, order.BuyerId, -order.Total);
        AddAnnualExternal(ledger.ExternalPayableChanges, order.BuyerId, -order.Total);
        if (levy != 0) AddAnnualExternal(ledger.ExternalCashChanges, "external/customs/" + order.RegionId, levy);
    }

    private static bool SettleAnnualLoan(WorldAnnualHandoffLedger ledger, WorldAnnualEvent item, WorldAnnualLoan loan,
        AIStudio studio, WorldAnnualCarryFirm balance, DateOnly due, DateOnly through)
    {
        decimal interest = AnnualMoney(loan.Principal * loan.AnnualRate);
        decimal available = studio?.Wallet.Available ?? balance.ClosedCash;
        decimal payment = loan.Principal + interest;
        if (available < payment)
        {
            // The inherited loan stays outstanding. A later close retries the original obligation once.
            DateOnly next = due.AddMonths(4);
            while (next <= through) next = next.AddMonths(4);
            ledger.DeferredLoanDates[item.Id] = next;
            return false;
        }
        PostAnnualCash(studio, balance, -loan.Principal, StudioCashKind.Principal, loan.Id);
        PostAnnualCash(studio, balance, -interest, StudioCashKind.Interest, loan.Id);
        balance.Debt -= loan.Principal;
        balance.RetainedEarnings -= interest;
        ledger.DeferredLoanDates.Remove(item.Id);
        AddAnnualExternal(ledger.ExternalCashChanges, loan.LenderId, payment);
        return true;
    }

    private void AdvanceAnnualProjects(WorldAnnualHistoryState history, WorldAnnualHandoffLedger ledger, DateOnly through, int month)
    {
        if (ledger.Projects.Count == 0) return;
        var schedule = ScheduleAnnualProjects(history.Snapshot, ledger, month);
        if (schedule.TakeDue(through) is not { } due) return;
        foreach (int index in due)
        {
            var original = schedule.Snapshot.Projects[index];
            if (history.Snapshot.Languages != null && original.TechId.StartsWith("language.", StringComparison.Ordinal))
                throw new InvalidOperationException("A V4 annual opening cannot carry historical language research");
            var project = ledger.Projects[original.Id];
            var owner = schedule.Owners[original.CompanyId];
            int registered = Industry.CompanyRegister.Find(original.CompanyId);
            // Earlier annual saves could register the frozen opening name instead of the annual ID.
            if (registered <= 0) registered = Industry.CompanyRegister.Find(owner.Name);
            if (!owner.Active || registered > 0 && Population.Archive.Exists(closure => closure.Id == registered))
            {
                ledger.Projects.Remove(original.Id);
                continue;
            }
            if (registered <= 0 || CourtFrozen(registered) || PopulationById(registered) is not { } legal ||
                legal.Founded != AnnualHandoffMonth(history.StartYear, owner.FoundedOn) ||
                RivalStudio(legal.Name) is not { IsOperating: true } studio)
            {
                schedule.Reschedule(index, project.NextMilestoneOn);
                continue;
            }
            string company = AnnualTechnologyCompany(original.CompanyId);
            if (WorldTechnology.CanUse(company, original.TechId))
            {
                ledger.Projects.Remove(original.Id);
                continue;
            }
            int staff = Math.Min(project.Staff, studio.EmployeeCount / 2);
            decimal available = Math.Max(0, studio.Wallet.Available - (decimal)CompetitorConfig.Value.Reserve(studio.EmployeeCount));
            decimal required = project.Progress > 0 && project.Invested > 0 ? project.Invested / project.Progress : 6_000m;
            decimal spend = staff > 0 ? AnnualMoney(Math.Min(available * .12m, required * (1 - project.Progress))) : 0;
            var prerequisites = WorldTechCatalog.PrerequisitesFor(original.TechId);
            if (spend > 0 && prerequisites != null && prerequisites.All(id => WorldTechnology.CanUseAt(company, id, month)))
            {
                studio.PostCash(-(double)spend, StudioCashKind.Expense, original.Id, exact: -spend);
                var balance = ledger.Firms[owner.Id];
                balance.RetainedEarnings -= spend;
                AddAnnualExternal(ledger.ExternalCashChanges, "external/research-inputs/" + owner.RegionId, spend);
                decimal progress = spend >= AnnualMoney(required * (1 - project.Progress)) ? 1 : project.Progress + spend / required;
                project = project with { Progress = progress, Invested = project.Invested + spend };
                MarkDmFirmCashChanged(registered);
                if (progress >= 1)
                {
                    WorldTechnology.Record(new(original.TechId, company, WorldTechEvidenceKind.Actual, "annual_research", month, original.Id + "/completed"));
                    if (original.TechId.StartsWith("language.", StringComparison.Ordinal))
                    {
                        string language = original.TechId["language.".Length..];
                        string publisher = CompetitorAI.IndustryStudioId(studio);
                        if (TechAvailability.PublishLanguage(publisher, language))
                            CompleteInheritedLanguage(original.Id, language, publisher, through);
                        TechAvailability.RecordAnnualLanguageDeployment(publisher, language, month);
                    }
                    ledger.Projects.Remove(original.Id);
                    continue;
                }
            }
            project = project with { Staff = staff, NextMilestoneOn = through.AddDays(1) };
            ledger.Projects[original.Id] = project;
            schedule.Reschedule(index, project.NextMilestoneOn);
        }
    }

    private void EndAnnualProductSupport(WorldAnnualHistoryState history, WorldAnnualHandoffLedger ledger, DateOnly through)
    {
        // A due product can be missing its runtime model or release, so retry on each close.
        var owners = history.Snapshot.Firms.ToDictionary(f => f.Id, f => f.Name, StringComparer.Ordinal);
        var makers = MarketRivals.Firms.ToLookup(f => f.Name, StringComparer.Ordinal);
        var softwareById = _rivalProductResearch.SoftwareLibrary.ToLookup(row => row.Release.Plan.DesktopId, StringComparer.Ordinal);
        foreach (var product in history.Snapshot.Products.Where(product => product.SupportEndsOn <= through))
        {
            string owner = owners[product.CompanyId];
            if (ledger.HardwareModels.TryGetValue(product.Id, out int model) &&
                makers[owner].FirstOrDefault()?.Manufacturing?.Models.Find(row => row.Id == model + 1) is { } unit)
                unit.Runout = true;
            else if (product.Kind == WorldAnnualProductKind.Software &&
                softwareById[product.Id].FirstOrDefault()?.Release is { } software)
                software.F09ServiceEnded = true;
        }
    }

    private (IndustryRivalFirm Firm, int Model, IndustryHardwareProduct Unit)? AnnualHardwareRuntime(WorldAnnualHandoffLedger ledger,
        string owner, string productId)
    {
        if (!ledger.HardwareModels.TryGetValue(productId, out int model) ||
            MarketRivals.Firms.Find(firm => firm.Name == owner) is not { } firm ||
            firm.Manufacturing?.Models.Find(row => row.Id == model + 1) is not { } unit) return null;
        return (firm, model, unit);
    }

    private long SettleAnnualHouseholdDevices(WorldAnnualContract order, WorldAnnualProduct product, int month, string batchId, long quantity)
    {
        // Production precedes the market stage that normally expands the previous close’s packed layers.
        DmCohortService.MaterializeSavings(DynamicMarket.Cohorts);
        var households = DynamicMarket.Cohorts.Groups.Where(group => DmCohortGroupRegion(group) == order.RegionId)
            .SelectMany(group => group.Layers.Where(layer => !layer.Devices.ContainsKey(batchId)).Select(layer => (Group: group, Layer: layer)))
            .OrderBy(row => row.Layer.Devices.Count).ThenBy(row => row.Layer.Id, StringComparer.Ordinal).ToArray();
        long remaining = quantity;
        var target = AnnualCarryHardwareTarget(AnnualHistory.Snapshot, product, order);
        foreach (var (group, layer) in households)
        {
            if (remaining == 0) break;
            long units = Math.Min(remaining, layer.Count);
            var (selected, rest) = DmCohortService.Split(layer, units, AnnualHistory.WorldSeed, month, "annual-delivery", 0, batchId);
            selected.Devices.Add(batchId, new(batchId, Platform.PC.ToString(), target.System, product.Id, target.Major));
            int slot = group.Layers.IndexOf(layer);
            group.Layers[slot] = selected;
            if (rest != null) group.Layers.Insert(slot + 1, rest);
            remaining -= units;
        }
        long installed = quantity - remaining;
        if (installed > 0)
            Industry.AnnualHandoff.HouseholdInstallations.Add(batchId, new(product.Id, order.RegionId, installed));
        return installed;
    }

    private void RetireAnnualHouseholdDevices(WorldAnnualHistoryState history, WorldAnnualHandoffLedger ledger, int month)
    {
        if (month < 2 || ledger.Deliveries.Count == 0) return;
        var products = history.Snapshot.Products.Where(product => product.Kind == WorldAnnualProductKind.Computer)
            .Select(product => product.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var (batchId, delivery) in ledger.Deliveries.OrderBy(row => row.Key, StringComparer.Ordinal))
        {
            if (delivery.Institutional || !products.Contains(delivery.ProductId) || delivery.CloseMonth >= month) continue;
            DmCohortService.MaterializeSavings(DynamicMarket.Cohorts);
            var holders = DynamicMarket.Cohorts.Groups.Where(group => DmCohortGroupRegion(group) == delivery.RegionId)
                .SelectMany(group => group.Layers.Where(layer => layer.Devices.ContainsKey(batchId)).Select(layer => (Group: group, Layer: layer)))
                .OrderBy(row => row.Layer.Id, StringComparer.Ordinal).ToArray();
            int age = month - delivery.CloseMonth;
            long expected = (long)Math.Floor(delivery.Units * MarketDeviceLife.Retention(MarketDeviceForm.Computer, 0, age));
            long retire = holders.Sum(row => row.Layer.Count) - expected;
            foreach (var (group, layer) in holders)
            {
                if (retire <= 0) break;
                long units = Math.Min(retire, layer.Count);
                var (selected, rest) = DmCohortService.Split(layer, units, history.WorldSeed, month, "annual-device-retirement", 0, batchId);
                selected.Devices.Remove(batchId);
                int slot = group.Layers.IndexOf(layer);
                group.Layers[slot] = selected;
                if (rest != null) group.Layers.Insert(slot + 1, rest);
                retire -= units;
            }
        }
    }

    private static void PostAnnualCash(AIStudio studio, WorldAnnualCarryFirm balance, decimal amount, StudioCashKind kind, string source)
    {
        if (studio != null) studio.PostCash((double)amount, kind, source, exact: amount);
        else balance.ClosedCash += amount;
    }

    private static decimal AnnualMoney(decimal amount) => decimal.Round(amount, 2, MidpointRounding.ToEven);

    private static void AddAnnualExternal(Dictionary<string, decimal> accounts, string id, decimal amount) =>
        accounts[id] = accounts.GetValueOrDefault(id) + amount;

    internal static void ValidateAnnualIndustryProgress(IndustryCampaignData state, int month)
    {
        if (state.AnnualHistory is not { } history)
        {
            if (state.AnnualHandoff != null) throw new JsonException("Annual industry carry ledger has no opening snapshot");
            return;
        }
        var ledger = state.AnnualHandoff ?? throw new JsonException("Missing annual industry carry ledger");
        if (ledger.GenerationId != history.GenerationId || ledger.SnapshotHash != history.SnapshotHash || ledger.ClosedMonth < -1 ||
            ledger.ClosedMonth > month || ledger.Firms == null || ledger.Projects == null || ledger.HardwareModels == null || ledger.ReservedInventory == null ||
            ledger.Deliveries == null || ledger.CompletedEvents == null || ledger.DeferredLoanDates == null || ledger.ExternalCashChanges == null || ledger.ExternalPayableChanges == null)
            throw new JsonException("Invalid annual industry carry ledger");
        var snapshot = history.Snapshot;
        var expectedModels = new Dictionary<string, int>(StringComparer.Ordinal);
        var hardware = snapshot.Products.Where(p => p.Kind == WorldAnnualProductKind.Computer)
            .ToLookup(p => p.CompanyId, StringComparer.Ordinal);
        foreach (var firm in snapshot.Firms.Where(firm => firm.Active))
        {
            var products = hardware[firm.Id]
                .OrderBy(product => product.ReleasedOn).ThenBy(product => product.Id, StringComparer.Ordinal).ToArray();
            for (int i = 0; i < products.Length; i++) expectedModels.Add(products[i].Id, i == products.Length - 1 ? 0 : 10_000 + i);
        }
        if (expectedModels.Count != ledger.HardwareModels.Count || expectedModels.Any(row => ledger.HardwareModels.GetValueOrDefault(row.Key, -1) != row.Value))
            throw new JsonException("Invalid annual hardware model mapping");
        var events = snapshot.PendingEvents.ToDictionary(row => row.Id, StringComparer.Ordinal);
        var projects = snapshot.Projects.ToDictionary(row => row.Id, StringComparer.Ordinal);
        var delivered = snapshot.PendingEvents.Where(row => row.Kind == WorldAnnualEventKind.Delivery && ledger.CompletedEvents.Contains(row.Id))
            .Select(row => row.ContractId).ToHashSet(StringComparer.Ordinal);
        var productsById = snapshot.Products.ToDictionary(product => product.Id, StringComparer.Ordinal);
        var ordersById = snapshot.Contracts.ToDictionary(order => order.Id, StringComparer.Ordinal);
        var deliveredUnits = ValidateAnnualDeliveryBatches(ledger, history.StartYear, ordersById, productsById, delivered);
        if (snapshot.PendingEvents.Any(row => row.Kind != WorldAnnualEventKind.LoanPayment &&
                AnnualHandoffMonth(history.StartYear, row.DueOn) < ledger.ClosedMonth && !ledger.CompletedEvents.Contains(row.Id) &&
                (!ordersById.TryGetValue(row.ContractId, out var waiting) || waiting.Delivered != 0 || delivered.Contains(waiting.Id) ||
                 waiting.ProductId == null || !IsAnnualHouseholdDelivery(productsById[waiting.ProductId], waiting))) ||
            snapshot.PendingEvents.Any(row => row.Kind == WorldAnnualEventKind.Payment && ledger.CompletedEvents.Contains(row.Id) &&
                snapshot.Contracts.Any(order => order.Id == row.ContractId && order.Delivered == 0 && !delivered.Contains(order.Id))))
            throw new JsonException("Invalid annual delivery or payment event order");
        var productContracts = snapshot.Contracts.Where(row => row.ProductId != null).ToArray();
        var carriedProducts = snapshot.Products.Where(WorldAnnualStockHandoff.Owns).Select(product => product.Id)
            .ToHashSet(StringComparer.Ordinal);
        bool legacyInventory = ledger.GameAndSoftwareInventory == null;
        var reserved = productContracts.Where(row => row.Delivered == 0 &&
                (legacyInventory || !carriedProducts.Contains(row.ProductId)))
            .GroupBy(row => row.ProductId, StringComparer.Ordinal).ToDictionary(group => group.Key,
                group => group.Sum(row => row.Quantity - deliveredUnits.GetValueOrDefault(row.Id)), StringComparer.Ordinal);
        if (reserved.Any(row => ledger.ReservedInventory.GetValueOrDefault(row.Key) != row.Value) ||
            ledger.ReservedInventory.Any(row => row.Value != reserved.GetValueOrDefault(row.Key) ||
                !legacyInventory && carriedProducts.Contains(row.Key)))
            throw new JsonException("Invalid annual inventory reserve");
        var inventory = WorldAnnualStockHandoff.Read(ledger.GameAndSoftwareInventory, snapshot.Products, productContracts, delivered);
        var paid = snapshot.PendingEvents.Where(row => row.Kind == WorldAnnualEventKind.Payment && ledger.CompletedEvents.Contains(row.Id))
            .Select(row => row.ContractId).ToHashSet(StringComparer.Ordinal);
        ValidateAnnualExternalCash(ledger, snapshot, productsById, delivered, paid);
        ValidateAnnualHouseholdInstallations(ledger, state.Kernel?.DynamicMarket?.Cohorts, ordersById, productsById, snapshot);
        decimal NewReceivable(WorldAnnualContract order) => order.ProductId == null
            ? delivered.Contains(order.Id) ? order.Total : 0
            : AnnualDeliveredAmount(order, deliveredUnits.GetValueOrDefault(order.Id));
        var payableChanges = snapshot.Contracts.GroupBy(order => order.BuyerId, StringComparer.Ordinal).ToDictionary(group => group.Key,
            group => group.Sum(order => NewReceivable(order) - (paid.Contains(order.Id) ? order.Total : 0)),
            StringComparer.Ordinal);
        if (payableChanges.Any(row => ledger.ExternalPayableChanges.GetValueOrDefault(row.Key) != row.Value) ||
            ledger.ExternalPayableChanges.Any(row => !payableChanges.ContainsKey(row.Key)))
            throw new JsonException("Invalid inherited buyer payable balance");
        var receivable = snapshot.Contracts.Where(order => !paid.Contains(order.Id)).GroupBy(order => order.SellerId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Sum(order =>
                (order.Delivered == order.Quantity ? order.Total : NewReceivable(order)) - order.Paid), StringComparer.Ordinal);
        // Earlier saves carry a balance for every opening firm. Keep validating those balances.
        var inheritedObligations = AnnualObligationCompanies(snapshot);
        bool fullFirmLedger = ledger.Firms.Count == snapshot.Firms.Length;
        var expectedFirms = snapshot.Firms.Where(firm => fullFirmLedger || RequiresAnnualCarryFirm(firm, inheritedObligations)).ToArray();
        if (ledger.Firms.Count != expectedFirms.Length || expectedFirms.Any(firm => !ledger.Firms.TryGetValue(firm.Id, out var row) ||
            row == null || row.ClosedCash < 0 || row.RestrictedCash < 0 || row.RestrictedCash > firm.RestrictedCash ||
            row.Receivables != receivable.GetValueOrDefault(firm.Id) || row.Debt < 0 || row.Debt > firm.Debt ||
            row.FixedAssets != firm.FixedAssets || row.PaidInCapital != firm.PaidInCapital || row.AccumulatedDepreciation != firm.AccumulatedDepreciation ||
            row.SubsidiaryInvestment < 0 || row.SubsidiaryInvestment != firm.SubsidiaryInvestment ||
            row.FoundingSource != firm.FoundingSource || row.FoundingParentId != firm.FoundingParentId) ||
            ledger.CompletedEvents.Any(id => !events.TryGetValue(id, out var row) || AnnualHandoffMonth(history.StartYear, row.DueOn) >= ledger.ClosedMonth) ||
            ledger.DeferredLoanDates.Any(pair => !events.TryGetValue(pair.Key, out var row) || row.Kind != WorldAnnualEventKind.LoanPayment ||
                pair.Value <= row.DueOn || ledger.CompletedEvents.Contains(pair.Key)) ||
            ledger.Projects.Any(pair => !projects.TryGetValue(pair.Key, out var row) || pair.Value == null || pair.Value.Progress < row.Progress ||
                pair.Value.Progress >= 1 || pair.Value.Invested < row.Invested || pair.Value.Staff < 0 || pair.Value.Staff > row.Staff ||
                pair.Value.NextMilestoneOn < row.NextMilestoneOn))
            throw new JsonException("Invalid annual industry obligation or research continuation");
        ValidateAnnualCustodiedStock(ledger, snapshot);
        if (legacyInventory)
        {
            foreach (string id in carriedProducts) ledger.ReservedInventory.Remove(id);
            ledger.GameAndSoftwareInventory = inventory;
        }
    }
}
