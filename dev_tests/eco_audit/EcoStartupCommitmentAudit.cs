#if DEBUG
using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    private static void RequireStartupCommitment(bool ok, string scenario)
    {
        if (!ok) throw new InvalidOperationException("startup commitment: " + scenario);
    }

    internal void AuditStartupCommitments(string mode)
    {
        var buyer = FundPopulationStartup(EmpireKind.Games, null, "QA protected buyer", 2, null, 500000, officeRegion: HomeRegion);
        RequireStartupCommitment(buyer != null, "buyer incorporation");
        var legal = PopulationCompany(buyer.Name);
        BindTierOne(legal, buyer);
        GameMonth = Math.Max(1, GameMonth);
        legal.StartupGame = new("ADOS", 0, GameMonth + 19, 2);
        var title = new AIStudio.AIGameRelease { Name = "QA first title", Score = 80, ProductionCost = 7750,
            WorkSerial = 9001, ReleaseMonth = GameMonth + 4, Production = new(5), EngineSlot = -1,
            B02DesktopBuild = new("ADOS", 0),
            Genre = GameInitialUnlocks.StartGenres.First(), Theme = GameInitialUnlocks.StartThemes.First(),
            TradeBeforeRelease = new() { Mix = GameTradeMix.PhysicalOnly, GenericPcMedium = IndustryMedium.Disk } };
        _competitor.UpcomingReleases.Clear();
        _competitor.UpcomingReleases.Add((buyer, title, 4));
        RequireStartupCommitment(EcoGameStartupProtected(buyer), "startup reserve active");
        if (mode == "startup-media-audit")
            _devMgr.AuditStartupMediaPurchase(buyer, title);
        else if (mode == "startup-ai-order-audit")
            AuditStartupAiOrder(buyer, legal, title);
        else
            AuditStartupPlayerOrder(buyer, title);
    }

    private static void SetStartupAuditWallet(AIStudio buyer, decimal cash)
    {
        decimal delta = cash - buyer.Wallet.Available;
        buyer.PostCash((double)delta, StudioCashKind.Grant, "qa/startup/funding", exact: delta);
        RequireStartupCommitment(buyer.Wallet.Available == cash, "precise fixture cash");
    }

    private void AuditStartupAiOrder(AIStudio buyer, CompetitorLegalCompany legal, AIStudio.AIGameRelease title)
    {
        OutsourceTaskPool.RemoveAll(t => !t.Accepted && t.F17Client != null);
        int duration = F17CommissionDuration(F17RivalService);
        long fee = F17ServiceFee(F17RivalService);
        var vendors = F17CommissionVendors(F17RivalService).Where(v => v != buyer)
            .Where(v => F17VendorBookings(v.Name) < F17VendorCapacity(v)).ToArray();
        var bids = vendors.Select(v => F17QuoteNamedCommission(F17RivalService, fee, GameMonth + duration, v))
            .Where(q => EcoVendorAccepts(RivalStudio(q.F17Vendor), q.F17Escrow, duration)).ToArray();
        RequireStartupCommitment(bids.Length != 0, "eligible outside seller");
        decimal price = bids.Min(q => q.F17Escrow);
        decimal reserve = EcoGameStartupReserve(buyer);
        decimal ordinary = buyer.EmployeeCount * (decimal)PopRules.ReservePerWorker;
        RequireStartupCommitment(reserve > ordinary, "protected floor is binding");
        var vouchers = buyer.CashCompany.CashBook.Vouchers;
        SetStartupAuditWallet(buyer, reserve + price - .01m);
        var opening = buyer.Wallet;
        int count = vouchers.Count;
        var seats = vendors.Select(v => (v.Wallet, Bookings: F17VendorBookings(v.Name))).ToArray();
        F17MatchRivalCommissions();
        RequireStartupCommitment(buyer.Wallet == opening && vouchers.Count == count &&
            !Industry.F17RivalCommissions.Any(o => o.Buyer == buyer.Name) &&
            seats.SequenceEqual(vendors.Select(v => (v.Wallet, Bookings: F17VendorBookings(v.Name)))), "AI one cent rejection, zero side effects");
        SetStartupAuditWallet(buyer, reserve + price);
        opening = buyer.Wallet;
        count = vouchers.Count;
        F17MatchRivalCommissions();
        var order = Industry.F17RivalCommissions.Single(o => o.Buyer == buyer.Name).Order;
        var seller = RivalStudio(order.F17Vendor);
        var sellerOpening = seller.Wallet;
        RequireStartupCommitment(order.F17Escrow == price && buyer.Wallet.ChangeFrom(opening) == -price &&
            vouchers.Count == count + 1 && vouchers[^1].ExactAmount == -price && F17VendorBookings(seller.Name) > 0, "AI exact boundary escrow");
        SetStartupAuditWallet(buyer, 0);
        for (int month = 0; month < duration; month++) { GameMonth++; F17SettleRivalCommissions(F17VendorAssignments()); }
        F17SettleRivalCommissions(F17VendorAssignments());
        RequireStartupCommitment(order.Delivered && buyer.Wallet.Available == 0 && seller.Wallet.ChangeFrom(sellerOpening) == price, "AI signed order settles once even below floor");
        legal.StartupGame = null;
        var ordinaryTitle = title;
        ordinaryTitle.WorkSerial++;
        _competitor.UpcomingReleases.Clear();
        _competitor.UpcomingReleases.Add((buyer, ordinaryTitle, 4));
        SetStartupAuditWallet(buyer, price + ordinary);
        F17MatchRivalCommissions();
        RequireStartupCommitment(Industry.F17RivalCommissions.Any(o => o.Buyer == buyer.Name) && buyer.Wallet.Available == ordinary, "ordinary AI buyer keeps normal floor");
        GD.Print($"AUDIT STARTUP AI price={price} reserve={reserve} rejectDelta=0 rejectBookings=0 delivered={price} ordinary={ordinary}");
    }

    private void AuditStartupPlayerOrder(AIStudio buyer, AIStudio.AIGameRelease title)
    {
        var team = _teamMgr.Teams.FirstOrDefault(t => _teamMgr.CanTakeContract(t, SkillType.Art, 0));
        RequireStartupCommitment(team != null, "idle player supplier team");
        long fee = F17ServiceFee(CommissionService.Art);
        decimal reserve = EcoGameStartupReserve(buyer);
        var task = new OutsourceTask { Name = "QA player supply", Reward = fee, F17Client = buyer.Name, F17Work = title.WorkSerial,
            F17OfferMonth = GameMonth, Duration = 2, Remaining = 2, RequiredSkill = SkillType.Art, RequiredLevel = 0 };
        OutsourceTaskPool.Add(task);
        SetStartupAuditWallet(buyer, reserve + fee);
        var exact = PreviewOutsourceDelivery(team, task);
        RequireStartupCommitment(exact.DisabledReason == null, "player exact-boundary preview");
        SetStartupAuditWallet(buyer, reserve + fee - .01m);
        var lower = buyer.Wallet;
        var supplierCash = _res.Money;
        int entries = buyer.CashCompany.CashBook.Vouchers.Count;
        RequireStartupCommitment(PreviewOutsourceDelivery(team, task).DisabledReason == Loc.Tr("fix.f17.funds") &&
            !SignOutsourceDelivery(team, task, exact) && lower == buyer.Wallet && _res.Money == supplierCash &&
            !task.Accepted && task.F17ClientEscrow == 0 && team.CurrentContract == null &&
            buyer.CashCompany.CashBook.Vouchers.Count == entries &&
            !Industry.F17ProcuredWork.Contains(CompetitorAI.GetRivalWorkId(buyer, title)), "stale player quote and seller slot stay idle");
        SetStartupAuditWallet(buyer, reserve + fee);
        RequireStartupCommitment(SignOutsourceDelivery(team, task, PreviewOutsourceDelivery(team, task)) &&
            buyer.Wallet.Available == reserve && task.Accepted && team.CurrentContract != null &&
            buyer.CashCompany.CashBook.Vouchers[^1].ExactAmount == -fee, "player signs and debits once at boundary");
        SetStartupAuditWallet(buyer, 0);
        RequireStartupCommitment(F17DeliverClientWork(task) && task.F17ClientEscrow == 0 &&
            !F17DeliverClientWork(task) && buyer.Wallet.Available == 0, "existing player delivery and no duplicate");
        team.CurrentContract = null;
        team.Task = TeamTask.None;
        const long softwareWork = -9002;
        string companyId = CompetitorAI.IndustryStudioId(buyer);
        var project = new RivalProductResearchProject { CompanyId = companyId, Id = "qa-software",
            StartedMonth = GameMonth, Kind = RivalProductKind.Software, RequiredPersonMonths = 5 };
        _rivalProductResearch.Active.Add(project);
        Industry.EcoProductJobs.Add(softwareWork, new(buyer.Name, companyId, EmpireKind.Software, project.Id, GameMonth, GameMonth));
        var software = new OutsourceTask { Name = "QA software supply", Reward = fee, F17Client = buyer.Name,
            F17Work = softwareWork, Duration = 2, Remaining = 2, RequiredSkill = SkillType.Art, RequiredLevel = 0 };
        OutsourceTaskPool.Add(software);
        decimal ordinary = buyer.EmployeeCount * (decimal)PopRules.ReservePerWorker;
        SetStartupAuditWallet(buyer, ordinary + fee);
        RequireStartupCommitment(F17ClientWork(software).studio == buyer &&
            buyer.Wallet.Available - fee < EcoGameStartupReserve(buyer), "software buyer identity and protected shortfall");
        var softwarePreview = PreviewOutsourceDelivery(team, software);
        RequireStartupCommitment(softwarePreview.DisabledReason == null, "software ordinary floor preview: " + softwarePreview.DisabledReason);
        RequireStartupCommitment(SignOutsourceDelivery(team, software, softwarePreview) &&
            Industry.EcoProductJobs[softwareWork].Signed && buyer.Wallet.Available == ordinary &&
            buyer.CashCompany.CashBook.Vouchers[^1].ExactAmount == -fee, "negative software order real debit");
        GD.Print($"AUDIT STARTUP PLAYER fee={fee} reserve={reserve} staleRejected=True delivered=True softwareSigned=True");
    }
}

public partial class GameDevManager
{
    internal void AuditStartupMediaPurchase(AIStudio buyer, AIStudio.AIGameRelease title)
    {
        int month = _gm.GameMonth;
        var stock = title.TradeBeforeRelease;
        var sku = _gm.TradeSkuFor(stock, Platform.PC, null, month);
        var terms = GameTradeRules.Settings.Media[sku.Medium];
        var competitors = _gm.GetNode<CompetitorAI>("CompetitorAI");
        title.MarketSales ??= new() { Quality = title.Score, Review = title.Score };
        var seller = new StudioGameSeller(_gm, competitors, buyer, title);
        var game = seller.Product();
        var quote = _gm.QuoteGameMediaBatch(game, stock, sku, null, seller, terms.Minimum, month);
        if (quote == null) throw new InvalidOperationException("startup media quote missing");
        decimal price = (decimal)(quote.Manufacturing + quote.License);
        decimal reserve = _gm.EcoGameStartupReserve(buyer);
        decimal mediaReserve = _gm.EcoGameStartupMediaReserve(buyer);
        decimal physicalQuote = StartupOutstandingMediaCost(buyer, title, month + terms.Lead);
        if (mediaReserve != price || physicalQuote != price)
            throw new InvalidOperationException($"Physical first batch price={price}, reserve={mediaReserve}, query={physicalQuote}");
        var digital = title with { TradeBeforeRelease = new() { Mix = GameTradeMix.DigitalOnly, GenericPcMedium = IndustryMedium.Disk } };
        decimal fallback = StartupOutstandingMediaCost(buyer, digital, month + terms.Lead);
        if (_gm.CanGameTradeDigital(Platform.PC, null, sku.Medium, month) || fallback != price)
            throw new InvalidOperationException($"Unavailable digital route must fall back to physical: {fallback}");
        decimal delta = reserve - buyer.Wallet.Available;
        buyer.PostCash((double)delta, StudioCashKind.Grant, "qa/startup/funding", exact: delta);
        var before = buyer.Wallet;
        int vouchers = buyer.CashCompany.CashBook.Vouchers.Count;
        if (!BuyPlannedGameMedia(game, stock, sku, null, seller, null, terms.Minimum, terms.Minimum, month, phase: "launch") ||
            buyer.Wallet.ChangeFrom(before) != -price || buyer.CashCompany.CashBook.Vouchers.Count != vouchers + 1 ||
            stock.OnHand(sku) != 0 || stock.Pipeline(sku, month) != terms.Minimum)
            throw new InvalidOperationException("First-media allocation did not fund one real batch");
        var after = buyer.Wallet;
        if (StartupOutstandingMediaCost(buyer, title, month + terms.Lead) != 0 ||
            BuyPlannedGameMedia(game, stock, sku, null, seller, null, terms.Minimum, terms.Minimum, month, phase: "launch") || buyer.Wallet != after)
            throw new InvalidOperationException("In-transit media budget or duplicate buy");
        stock.Deliver(quote.Arrives, month);
        stock.Deliver(quote.Arrives, quote.Arrives);
        if (stock.OnHand(sku) != terms.Minimum || stock.Pipeline(sku, quote.Arrives) != 0 || buyer.Wallet != after)
            throw new InvalidOperationException("First media arrival");
        _gm.WorldTechnology.Record(new("media.Digital", GameManager.PlayerTechCompany, WorldTechEvidenceKind.Actual,
            "qa_startup_media", month, "qa/startup/digital"));
        if (!_gm.CanGameTradeDigital(Platform.PC, null, sku.Medium, month) ||
            StartupOutstandingMediaCost(buyer, digital, month + terms.Lead) != 0)
            throw new InvalidOperationException("Available digital-only route has a physical reserve");
        GD.Print($"AUDIT STARTUP MEDIA paid={price} vouchers=1 arrived={stock.OnHand(sku)} duplicate=0 fallbackReserve={fallback} digitalReserve=0");
    }
}
#endif
