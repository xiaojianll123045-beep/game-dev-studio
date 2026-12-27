using System;
using System.Collections.Generic;
using System.Linq;

public sealed record IndustryFrontierPatentLine(int ModelQuarter, int Units, double UnitPrice);

public sealed record IndustryFrontierPatentInvoice(int Quarter, int DeliveredMonth, string Buyer,
    List<IndustryFrontierPatentLine> Lines, double Share)
{
    public long Units => Lines.Sum(l => (long)l.Units);
    public int CollectedMonth { get; set; } = -1;
    public double Paid { get; set; }
    public double BroughtForward { get; init; }
    public double Outstanding => Due + BroughtForward - Paid;
    public double PayerOpening { get; set; }
    public double PayerClosing { get; set; }
    public double Due => Lines.Sum(l => l.Units * l.UnitPrice) * .01 * Share;

    internal bool Valid(IndustryFrontierStandard war, int month) => war.Result == "won" && Buyer != null &&
        war.Deals.ContainsKey(Buyer) && war.B11BacksPlayerAfterVote(Buyer) &&
        DeliveredMonth >= war.Deadline && DeliveredMonth <= month && Quarter == DeliveredMonth / 3 &&
        Lines is { Count: > 0 } && Lines.All(l => l != null && l.ModelQuarter >= 0 && l.ModelQuarter <= Quarter &&
            l.Units > 0 && double.IsFinite(l.UnitPrice) && l.UnitPrice > 0) && Lines.DistinctBy(l => l.ModelQuarter).Count() == Lines.Count && Share == war.RoyaltyShare &&
        double.IsFinite(Due + BroughtForward) && BroughtForward >= 0 && double.IsFinite(Paid) && Paid >= 0 && Outstanding >= 0 &&
        double.IsFinite(PayerOpening) && double.IsFinite(PayerClosing) && PayerOpening - PayerClosing == Paid &&
        (CollectedMonth == -1 ? Paid == 0 : CollectedMonth > DeliveredMonth && CollectedMonth <= month);
}

public partial class GameManager
{
    private static void AlignFrontierStockBasis(IndustryHardwareState hardware, IndustryFrontierStandard war)
    {
        foreach (var product in hardware.Products.Where(p => FrontierFormatUses(p.Blueprint, war.Medium)))
            product.InventoryUnitBom = product.Inventory > 0 ? product.InventoryValue / product.Inventory : 0;
    }

    private void ImpairFrontierStandard(IndustryFrontierStandard war)
    {
        foreach (var product in Hardware.Products.Where(p => FrontierFormatUses(p.Blueprint, war.Medium))) {
            double loss = product.InventoryValue * .35;
            product.InventoryValue -= loss;
            war.StockImpairment += loss;
        }
        if (war.Medium == "disc") {
            IEnumerable<IndustryHardwareLine> lines = Hardware.Lines;
            if (FrontierProject(Frontiers.Active)?.ConvertedLine is { } pilot) lines = lines.Append(pilot);
            foreach (var line in lines.Where(l => l.Tooling == IndustryTooling.Disc)) {
                war.ToolingImpairment += RetireFrontierOpticalTooling(line);
                line.Tooling = IndustryTooling.Assembly;
                line.RetoolUntil = Math.Max(line.RetoolUntil, GameMonth + 3);
            }
        }
        war.Impairment = war.StockImpairment + war.ToolingImpairment;
    }

    private double RetireFrontierOpticalTooling(IndustryHardwareLine line)
    {
        if (line.CapitalId <= 0) return 0;
        var finance = Kernel.Finance;
        int close = KernelNextBookMonth;
        var lots = finance.Assets.Where(a => a.Owner == line.CapitalId && a.OpticalTooling).ToArray();
        if (lots.Length == 0 && VerifiedLegacyOpticalLot(line) is { } legacy) lots = [legacy];
        double total = 0;
        foreach (var lot in lots) {
            double value = finance.CarryingValue(KernelRules, lot, close - 1);
            finance.BasisVouchers.Add(new(lot.Owner, lot.Start, lot.Cost, lot.Source, lot.ReceiptDay, close, value, true, lot.ReceiptAmount));
            finance.Assets.Remove(lot);
            total += value;
        }
        finance.Pending.DisposedBasis += total;
        return total;
    }

    // Before component tags, the line retained the original refit month. Only use an individually provable payment.
    private IndustryKernelAsset VerifiedLegacyOpticalLot(IndustryHardwareLine line)
    {
        int vintage = line.RetoolUntil - 1;
        if (line.Tooling != IndustryTooling.Disc || vintage < 1) return null;
        var entries = _res.Cashbook;
        if (entries.Count == ResourceManager.CashbookLimit && entries[0].Day >= _calendar.Start(vintage - 1) + 1) return null;
        var payments = entries.Where(e => e.ReasonKey == "industry.hardware.cash.factory" && e.Amount < 0 &&
            _calendar.MonthOf(e.Day) + 1 == vintage).Take(2).ToArray();
        if (payments.Length != 1) return null;
        var lots = Kernel.Finance.Assets.Where(a => a.Owner == line.CapitalId && a.Start == vintage &&
            a.Kind == IndustryKernelAssetKind.Equipment && a.Source is IndustryBasisSource.Posted or IndustryBasisSource.MatchedReceipt &&
            a.Cost == -(double)payments[0].Amount).Take(2).ToArray();
        return lots.Length == 1 ? lots[0] : null;
    }

    // Called at the quarterly delivery, before a competitor can change the selling price or switch generations.
    private void RecordFrontierStandardShipment(IndustryRivalFirm firm)
    {
        foreach (var war in Crisis.Standards) {
            if (war.Result != "won" || !war.Deals.ContainsKey(firm.Name) || !B11StandardBacksPlayer(war, firm.Name) ||
                war.PatentInvoices.Any(i => i.Quarter == RivalQuarter && i.Buyer == firm.Name)) continue;
            var lines = new List<IndustryFrontierPatentLine>();
            var previous = war.PatentInvoices.LastOrDefault(i => i.Buyer == firm.Name);
            var sales = firm.Manufacturing.RecentRetail.Where(r => r.Month >= war.Deadline && r.Month > (previous?.DeliveredMonth ?? -1)).SelectMany(r => r.Products);
            foreach (var sku in sales.GroupBy(s => s.Model)) {
                int model = sku.Key - 1;
                if (StoredRivalBlueprint(firm, model) is not {} board || !FrontierFormatUses(board, war.Medium)) continue;
                int units = sku.Sum(s => s.Units);
                double gross = sku.Sum(s => s.Gross);
                if (units > 0 && gross > 0) lines.Add(new(model, units, gross / units));
            }
            if (lines.Count == 0) continue;
            war.PatentInvoices.Add(new(RivalQuarter, GameMonth, firm.Name, lines, war.RoyaltyShare) {
                BroughtForward = previous?.Outstanding ?? 0
            });
        }
    }

    private void CollectFrontierStandardInvoices(IndustryFrontierStandard war)
    {
        foreach (var invoice in war.PatentInvoices.Where(i => i.CollectedMonth < 0 && i.DeliveredMonth < GameMonth)) {
            var buyer = RivalStudio(invoice.Buyer);
            invoice.PayerOpening = buyer?.Money ?? 0;
            float opening = _res.Money;
            float payment = buyer == null ? 0 : FrontierPatentPayment(buyer.Money, opening, invoice.Outstanding);
            if (payment > 0) {
                buyer.PostCash(-(payment), StudioCashKind.Royalty, war.Medium);
                _res.EarnMoney(payment, "engine_license", invoice.Buyer, "industry.tech.tx.royalty");
                invoice.Paid = (double)_res.Money - opening;
                war.Royalties += invoice.Paid;
                if (invoice.Paid > 0) DipDelivered(invoice.Buyer,RivalPlayer);
            }
            invoice.PayerClosing = buyer?.Money ?? 0;
            invoice.CollectedMonth = GameMonth;
        }
    }

    // Both wallets store floats. Round down to an amount both balances can actually transfer, including large studios.
    internal static float FrontierPatentPayment(float payer, float payee, double bill)
    {
        double limit = Math.Min(payer, bill);
        if (!(limit > 0) || !double.IsFinite(limit)) return 0;
        double magnitude = Math.Max(payer, Math.Max(Math.Abs((double)payee), Math.Abs(payee + limit)));
        double step = Math.ScaleB(1d, Math.Max(-149, Math.ILogB(magnitude) - 23));
        float amount = (float)(Math.Floor(limit / step) * step);
        if (amount > 0 && (double)payer - (payer - amount) == amount && (double)(payee + amount) - payee == amount) return amount;
        // An opening balance off the coarser grid can still reach the boundary from below on its original grid.
        double boundary = Math.ScaleB(1d, Math.ILogB(magnitude));
        if (payee > 0 && payee < boundary && limit >= boundary - payee) {
            double openingMagnitude = Math.Max(payer, payee);
            double openingStep = Math.ScaleB(1d, Math.Max(-149, Math.ILogB(openingMagnitude) - 23));
            amount = (float)(Math.Floor((boundary - payee) / openingStep) * openingStep);
            if (amount > 0 && (double)payer - (payer - amount) == amount && (double)(payee + amount) - payee == amount) return amount;
        }
        return 0;
    }
}
