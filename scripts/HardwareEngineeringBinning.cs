using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;

public sealed record HardwareEngineeringBinLot(int Month, int Units, double Basis);
public sealed class HardwareEngineeringBinMonth
{
    public int FlagMade { get; set; }
    public int FlagSold { get; set; }
    public double FlagPrice { get; set; }
    public double FlagRevenue { get; set; }
    public int FlagStock { get; set; }
    public int CutMade { get; set; }
    public int Received { get; set; }
    public int Orders { get; set; }
    public int Sold { get; set; }
    public int Stock { get; set; }
    public int Transit { get; set; }
    public double Price { get; set; }
    public double Gross { get; set; }
    public double Finishing { get; set; }
    public double ReleasedBasis { get; set; }
    public double WriteDown { get; set; }
    public double ClosingValue { get; set; }
    public double WaferCost { get; set; }
    public double FlagSilicon { get; set; }
    public double CutBasis { get; set; }
    public double JointInvoice { get; set; }
}

public sealed class HardwareEngineeringBinBook : IJsonOnDeserialized
{
    public int Stock { get; set; }
    public double Basis { get; set; }
    public double Fraction { get; set; }
    public bool Listed { get; set; } = true;
    public long Sold { get; set; }
    public List<HardwareEngineeringBinLot> Pending { get; set; } = new();
    public SortedDictionary<int,HardwareEngineeringBinMonth> Months { get; set; } = new();
    [JsonIgnore] internal double TotalInventoryValue => Basis + Pending.Sum(l => l.Basis);
    internal HardwareEngineeringBinMonth At(int month)
    {
        if (!Months.TryGetValue(month, out var row)) Months.Add(month, row = new());
        return row;
    }
    // The fab invoices the full production run. Only the allocated book basis moves from
    // flagship inventory to cut dies. The market pays cash only when a cut SKU ships.
    internal double Split(int month, int due, int flagship, double invoice, IndustryHardwareBlueprint b, HardwareEngineeringWafer wafer,
        double b08PerDieRoyalty = 0)
    {
        if (!b.Binning || flagship <= 0 || wafer.Cut <= 0) return invoice;
        var row = At(month);
        double expected = Fraction + flagship * wafer.Cut / wafer.Flagship;
        int cut = (int)Math.Floor(expected + 1e-10);
        Fraction = Math.Max(0, expected - cut);
        double joint = Math.Min(invoice, flagship * wafer.WaferCost / wafer.GoodPerWafer);
        double minFlagBasis = joint * HardwareEngineeringBalance.Get("minimumBlendedSiliconShare") * wafer.Flagship / (wafer.Flagship + wafer.Cut);
        double margin = Math.Max(0, b.CutPrice - HardwareEngineeringBalance.Get("cutVariableCost"));
        // At zero cut NRV its share of joint cost is zero and the flagship absorbs the wafer.
        double allocated = Math.Min(joint - minFlagBasis, cut * Math.Max(0, margin - b08PerDieRoyalty));
        double directCutRoyalty = cut * b08PerDieRoyalty;
        row.FlagMade += flagship; row.CutMade += cut; row.JointInvoice += invoice;
        row.WaferCost += joint; row.FlagSilicon += joint - allocated; row.CutBasis += allocated + directCutRoyalty;
        if (cut > 0) Pending.Add(new(due,cut,allocated + directCutRoyalty));
        return invoice - allocated - directCutRoyalty;
    }
    internal void Receive(int month)
    {
        foreach (var lot in Pending.Where(l => l.Month <= month).ToArray()) {
            Stock += lot.Units; Basis += lot.Basis; At(month).Received += lot.Units; Pending.Remove(lot);
        }
    }
    internal double B08ReleaseChipStock(int month, int units, double paid)
    {
        double released = units == Stock ? Basis : Basis * units / Stock;
        Stock -= units;
        Basis -= released;
        Sold += units;
        var row = At(month);
        row.Orders += units;
        row.Sold += units;
        row.Gross += paid;
        row.Price = row.Gross / row.Sold;
        row.ReleasedBasis += released;
        row.Stock = Stock;
        row.ClosingValue = Basis;
        row.Transit = Pending.Sum(lot => lot.Units);
        return released;
    }

    internal int Sell(int month, double price, int orders, Func<double> balance, Func<double,bool> pay, Action<double> earn)
    {
        var row = At(month);
        double variable = HardwareEngineeringBalance.Get("cutVariableCost");
        double nrv = Math.Max(0, price - variable);
        double limit = Math.Min(Basis, Stock * nrv);
        row.WriteDown += Basis - limit; Basis = limit;
        int units = IndustryHardwareFactory.FundBatch(Math.Min(orders,Stock), variable, balance(), pay);
        double cost = 0;
        if (units > 0) {
            // On sellout, release the exact remaining basis. Multiplying then dividing can lose one ULP.
            cost = units == Stock ? Basis : Basis * units / Stock;
            earn(units * price); Stock -= units; Basis -= cost; Sold += units;
        }
        row.Orders += orders; row.Sold += units; row.Gross += price * units;
        row.Price = row.Sold > 0 ? row.Gross / row.Sold : price;
        row.Finishing += variable * units; row.ReleasedBasis += cost;
        row.Stock = Stock; row.ClosingValue = Basis; row.Transit = Pending.Sum(l => l.Units);
        return units;
    }
    public void OnDeserialized()
    {
        static bool Amount(double n) => double.IsFinite(n) && n >= 0;
        if (Stock < 0 || Sold < 0 || !Amount(Fraction) || Fraction >= 1 ||
            Pending == null || Pending.Any(l => l == null || l.Month < 0 || l.Units <= 0 || !Amount(l.Basis)) ||
            Months == null || Months.Any(p => p.Key < 0 || p.Value == null || p.Value.Sold < 0 || p.Value.Stock < 0 || !Amount(p.Value.Gross)))
            throw new JsonException("Invalid binned hardware stock or sales journal");
        if (Stock == 0 && Basis < 0) RestoreSelloutRemainder();
        if (!Amount(Basis)) throw new JsonException("Invalid binned hardware Basis");
    }

    private void RestoreSelloutRemainder()
    {
        // Old sellouts could over-release one ULP. Require the matching closing entry before repairing a save.
        var sale = Months.LastOrDefault(p => p.Value.Sold > 0 || p.Value.Received != 0 || p.Value.Stock != 0);
        var row = sale.Value;
        if (row == null || row.Stock != 0 || row.Sold == 0 || row.ClosingValue != Basis ||
            !(row.ReleasedBasis > 0) || !double.IsFinite(row.ReleasedBasis) ||
            -Basis > row.ReleasedBasis - Math.BitDecrement(row.ReleasedBasis)) return;

        row.ReleasedBasis += Basis;
        foreach (var (month, close) in Months)
            if (month >= sale.Key && close.ClosingValue == Basis) close.ClosingValue = 0;
        Basis = 0;
    }
}

public partial class GameManager
{
    internal double HardwareEngineeringCutInventoryValue => Hardware.Products.Sum(p => p.BinBook.TotalInventoryValue);
    private static string EngineeringCutId(string flagship) => flagship + "/cut";
    private IndustryHardwareOffer EngineeringCutOffer(IndustryHardwareOffer flagship, IndustryHardwareProduct p, IndustryHardwareQuote quote,
        IndustryRivalFirm firm = null)
    {
        double price = Math.Max(.001, EffectiveHardwareCutPrice(p, firm) / quote.Envelope.Price);
        double performance = (Math.Pow(2, flagship.Performance)-1) * HardwareEngineeringBalance.Get("cutPerformanceFactor");
        return flagship with { Id = EngineeringCutId(flagship.Id), PriceRatio = price, Performance = Math.Log2(1 + performance),
            Value = flagship.Value - 1.25 / (.45 + flagship.PriceRatio) + 1.25 / (.45 + price) };
    }
    private void EngineeringCutLedger(VBoxContainer card, IndustryHardwareProduct product)
    {
        if (!product.Blueprint.Binning) return;
        var book = product.BinBook;
        WorkspaceUi.Heading(card, EngineeringLabel("晶圆分档销售账", "Binned SKU sales ledger"));
        U06CutPrice(card, product);
        EngineeringToggle(card, EngineeringLabel("上架降级款", "List cut-down SKU"), book.Listed, value => book.Listed = value);
        card.AddChild(WorkspaceUi.Text(EngineeringLabel("每售一件的配件与组装成本", "Parts and finishing per cut-down unit sold") + $"  ¥{HardwareEngineeringBalance.Get("cutVariableCost"):N2}"));
        if (book.Months.Count == 0) return;
        var months=book.Months.Keys.Reverse().ToArray(); var select=HardwareEngineeringPicker(); card.AddChild(select);
        foreach (int month in months) select.AddItem(EngineeringDate(month));
        var detail=WorkspaceUi.Text(""); card.AddChild(detail);
        void Show(int i) {
            var r=book.Months[months[i]];
            detail.Text = EngineeringLabel("型号 · 单价 / 实销 / 销售额 / 期末库存", "SKU · unit price / sold / gross receipts / closing units") +
                $"\n{product.Name}   ¥{r.FlagPrice:N2} / {r.FlagSold:N0} / ¥{r.FlagRevenue:N2} / {r.FlagStock:N0}" +
                "\n" + EngineeringLabel("降级款", "Cut-down") + $"   ¥{r.Price:N2} / {r.Sold:N0} / ¥{r.Gross:N2} / {r.Stock:N0}" +
                "\n" + EngineeringLabel("降级款产出 / 到货 / 订单 / 在途", "Cut-down produced / received / ordered / in transit") + $"  {r.CutMade} / {r.Received} / {r.Orders} / {r.Transit}" +
                "\n" + EngineeringLabel("晶圆成本 = 旗舰硅成本 + 降级款分摊", "Wafer cost = flagship silicon + cut-down basis") + $"  ¥{r.WaferCost:N2} = ¥{r.FlagSilicon:N2} + ¥{r.CutBasis:N2}" +
                "\n" + EngineeringLabel("降级款加工支出 / 已售成本结转 / 存货减值 / 期末账面值", "Cut-down finishing / sold basis / impairment / closing value") + $"  ¥{r.Finishing:N2} / ¥{r.ReleasedBasis:N2} / ¥{r.WriteDown:N2} / ¥{r.ClosingValue:N2}";
        }
        select.ItemSelected += i=>Show((int)i); Show(0);
    }
}