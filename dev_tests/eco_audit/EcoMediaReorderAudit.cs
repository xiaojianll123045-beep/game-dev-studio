#if DEBUG
using System;
using System.Linq;
using Godot;

public partial class GameDevManager
{
    private const long MediaAuditSerial = 8102600;
    private const decimal MediaAuditArrears = 75m;
    private static readonly string[] MediaAuditCases = ["full", "minimum", "refused"];

    internal void AuditMediaReorder(bool resume)
    {
        int month = _gm.GameMonth;
        var competitors = _gm.GetNode<CompetitorAI>("CompetitorAI");
        var studios = competitors.OperatingStudios.Where(s => s.Audited && !_gm.CourtFrozen(s.Name) &&
            !s.IsAcquired && s.EmployeeCount > 0).OrderByDescending(s => s.Wallet.Available).ThenBy(s => s.Name, StringComparer.Ordinal)
            .Take(MediaAuditCases.Length).ToArray();
        RequireMediaAudit(resume || studios.Length == MediaAuditCases.Length, "funded sellers");
        for (int index = 0; index < MediaAuditCases.Length; index++)
        {
            long serial = MediaAuditSerial + index;
            if (!resume)
            {
                var studio = studios[index];
                var account = new GameSalesAccount { TradeInventory = new() { Mix = GameTradeMix.PhysicalOnly,
                    GenericPcMedium = IndustryMedium.Disk }, UnitValue = 22, BaseReferencePrice = 40, LastMonth = month };
                studio.LastWorkSerial = Math.Max(studio.LastWorkSerial, serial);
                studio.Releases.Add(new AIStudio.AIGameRelease { Name = "QA media reorder " + MediaAuditCases[index],
                    WorkSerial = serial, ReleaseMonth = month, Score = 80, EngineSlot = -1,
                    Genre = GameInitialUnlocks.StartGenres.First(), Theme = GameInitialUnlocks.StartThemes.First(),
                    MarketSales = new() { Account = account, Quality = 80, Review = 80, EngineSlot = -1, Lifetime = 36 } });
                if (studio.Payroll == null) studio.Payroll = new();
                RequireMediaAudit(studio.Payroll.BilledMonth < month && studio.Payroll.WageBalance == 0, "opening payroll");
                // Seed an opening balance and let the ordinary billing path settle both old and current wages.
                studio.Payroll.WageBalance = MediaAuditArrears;
            }
            var owner = competitors.OperatingStudios.Single(s => s.Releases.Any(r => r.WorkSerial == serial));
            var release = owner.Releases.Single(r => r.WorkSerial == serial);
            AuditMediaReorderCase(new(_gm, competitors, owner, release), MediaAuditCases[index], resume);
        }
    }

    private void AuditMediaReorderCase(StudioGameSeller seller, string funding, bool resume)
    {
        var owner = seller.Owner;
        var game = seller.Product();
        var account = game.Market;
        var inventory = account.TradeInventory;
        var sku = _gm.TradeSkuFor(inventory, Platform.PC, null, _gm.GameMonth);
        var rules = GameTradeRules.Settings.Media[sku.Medium];
        int month = _gm.GameMonth;
        int missing = rules.Minimum * 4;
        int demand = (int)Math.Ceiling(missing * Math.Pow(.85, rules.Lead));
        int expected = funding == "full" ? demand : funding == "minimum" ? rules.Minimum : 0;
        var minimum = _gm.QuoteGameMediaBatch(game, inventory, sku, null, seller, rules.Minimum, month);
        var full = _gm.QuoteGameMediaBatch(game, inventory, sku, null, seller, demand, month);
        RequireMediaAudit(rules.Lead > 0 && minimum != null && full != null && demand > rules.Minimum, "batch quotes");
        decimal minimumCost = (decimal)(minimum.Manufacturing + minimum.License);
        decimal fullCost = (decimal)(full.Manufacturing + full.License);
        decimal cost = funding == "full" ? fullCost : funding == "minimum" ? minimumCost : 0m;
        decimal reserve = GameMediaPayrollReserve((decimal)owner.SeniorPayrollDue,
            (decimal)owner.MonthlyStaffCost, rules.Lead, 0m);
        var entries = owner.CashCompany.CashBook.Vouchers;
        string source = IndustryReplay.StudioKey(game.DesktopId);
        const string SetupSource = "qa/media-funding";
        string setupKey = IndustryReplay.StudioKey(SetupSource);
        string salaryKey = IndustryReplay.StudioKey("salary");
        int setupIndex;
        if (!resume)
        {
            decimal spendable = funding == "full" ? fullCost : funding == "minimum" ? minimumCost : minimumCost / 2m;
            decimal draw = owner.Wallet.Available - (reserve + spendable);
            RequireMediaAudit(draw > 0 && fullCost > minimumCost && minimumCost > 0, "funding fixture");
            setupIndex = entries.Count;
            owner.PostCash(-(double)draw, StudioCashKind.Expense, SetupSource, exact: -draw);
        }
        else
        {
            setupIndex = entries.FindLastIndex(v => v.Source == setupKey);
            RequireMediaAudit(setupIndex >= 0 && owner.Payroll.WageBalance == MediaAuditArrears &&
                inventory.OnHand(sku) == 0 && inventory.Pipeline(sku, month) == expected, "restored arrears and pipeline");
        }

        var prices = new GameReleasePriceTerms(PriceModel.BuyToPlay, 22, 22, 22, 0, 0, 0, 0);
        var shortage = new GameTradeLine(sku, _gm.HomeRegion, GameTradeRoute.DirectPhysical, null, null,
            ChannelRate: 0, PlatformRate: 0, Paid: 0, Pirated: 0, Refunds: 0, Used: 0, Stockout: missing,
            Price: 22, Gross: 0, ChannelFee: 0, PlatformFee: 0, Delivery: 0, Net: 0);
        var close = new GameTradeClose([shortage], [], 0, 0);
        var receipt = new GameSalesReceipt(month, 0, 1, 1, 1, 0, 1, 1, 1, 1, 0, 0, 0, null, 0)
            { Trade = close, Pricing = prices, NextTradeInventory = inventory };
        CommitGameTrade(game, receipt, seller);
        var afterOrder = owner.Wallet;
        CommitGameTrade(game, receipt, seller);
        var purchases = entries.Skip(setupIndex + 1).Where(v => v.Kind == StudioCashKind.Expense && v.Source == source).ToArray();
        RequireMediaAudit(owner.Wallet == afterOrder && inventory.Orders.Count == (expected > 0 ? 1 : 0) &&
            inventory.Orders.Sum(b => b.Units) == expected && purchases.Length == inventory.Orders.Count &&
            -purchases.Sum(v => v.ExactAmount.GetValueOrDefault()) == cost && afterOrder.Available >= reserve,
            "reorder quantity, cash, reserve or duplicate debit");
        GD.Print($"AUDIT MEDIA funding={funding} resume={resume} requested={demand} ordered={expected} paid={cost} reserve={reserve} wallet={afterOrder.Available}");
        if (!resume) return;

        var beforePayroll = owner.Wallet;
        int start = entries.Count;
        float currentWages = owner.ContractWages();
        owner.BillStaff(month);
        var afterPayroll = owner.Wallet;
        owner.BillStaff(month);
        decimal wages = -entries.Skip(start).Where(v => v.Kind == StudioCashKind.Payroll && v.Source == salaryKey)
            .Sum(v => v.ExactAmount.GetValueOrDefault());
        RequireMediaAudit(owner.Wallet == afterPayroll && owner.Payroll.WageBalance == 0 &&
            wages == MediaAuditArrears + (decimal)(double)currentWages &&
            beforePayroll.Available - afterPayroll.Available >= wages, "actual old and current wages or duplicate payroll");

        int arrival = month + rules.Lead;
        var delivery = QuoteGameTrade(game, account, [], null, null, 0, 0, 0, prices, arrival, seller, null).Inventory;
        account.TradeInventory = delivery;
        account.LastMonth = arrival;
        var repeated = QuoteGameTrade(game, account, [], null, null, 0, 0, 0, prices, arrival, seller, null).Inventory;
        RequireMediaAudit(delivery.OnHand(sku) == expected && repeated.OnHand(sku) == expected &&
            delivery.Pipeline(sku, arrival) == 0 && owner.Wallet == afterPayroll, "delivery, duplicate arrival or debit");
        GD.Print($"AUDIT MEDIA PAY funding={funding} arrears={MediaAuditArrears} current={currentWages} wages={wages} arrived={repeated.OnHand(sku)} replayCharge=0");
    }

    private static void RequireMediaAudit(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("media reorder: " + message);
    }
}
#endif
