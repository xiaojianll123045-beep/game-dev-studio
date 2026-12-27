using System;
using System.Collections.Generic;
using System.Linq;

// Saved with the edition. Quotes never mutate the cash ledger or run a settlement hook.
internal sealed record IndustryReceiptAudit(double UnitPrice, double MarketChange, double MonthlyModifier,
    double Orders, double StoreShare, float QuotedNet, GameSalesFactor[] IndustryFactors = null, float PhysicalCopyCost = 0, double? StorefrontShare = null,
    IndustryCultureQuote CultureMarket = null);

internal sealed class IndustrySalesCash
{
    public double OpeningPaid { get; set; }
    public double OpeningPending { get; set; }
    public double CashReceived { get; set; }
    public double PostingPrecision { get; set; }
    public double B07EngineRoyalty { get; set; }
    public double AdvanceFees { get; set; }
    public double PublishingDeductions { get; set; }
    public bool EarlierHistory { get; set; }
}

internal sealed record IndustryCashLine(string Category, string Reason, bool Income, double Amount, double Basis = 0, int? FundingMonth = null);
internal sealed class IndustryCashYear
{
    public int Year { get; set; }
    public double Opening { get; set; }
    public double Closing { get; set; }
    public bool Partial { get; set; }
    public List<IndustryCashLine> Lines { get; set; } = new();

    internal void Add(string category, string reason, double amount, double basis = 0, int? fundingMonth = null)
    {
        if (amount == 0) return;
        int i = Lines.FindIndex(row => row.Category == category && row.Reason == reason && row.Income == (amount > 0) && row.FundingMonth == fundingMonth);
        if (i < 0) Lines.Add(new(category, reason, amount > 0, amount, basis, fundingMonth));
        else Lines[i] = Lines[i] with { Amount = Lines[i].Amount + amount, Basis = Lines[i].Basis + basis };
    }
}

public partial class ResourceManager
{
    private readonly SortedDictionary<int, IndustryCashYear> _annualCash = new();
    private bool _recoverAnnualCash;

    internal void RestoreAnnualCash(IndustryCashYear[] years)
    {
        _annualCash.Clear();
        _recoverAnnualCash = years == null;
        if (years != null)
            foreach (var year in years) _annualCash.Add(year.Year, year);
    }

    // Calendar migration finishes after studio finance is restored. Recover the retained entries
    // lazily using the restored epoch and month lengths, before appending the next new posting.
    private void RecoverAnnualCash(double balance)
    {
        if (!_recoverAnnualCash) return;
        _recoverAnnualCash = false;
        double prior = _cashbook.Count > 0 ? (double)_cashbook[0].Balance - _cashbook[0].Amount : balance;
        bool first = true;
        foreach (var entry in _cashbook)
        {
            int month = entry.AccountingMonth ?? _gm.PostingMonth(entry.Day);
            var year = YearForMonth(month, prior);
            if (first) year.Partial = _cashbook.Count == CashbookLimit || year.Year > _gm.CampaignStartYear;
            AppendPosting(year, entry, prior, month);
            prior = entry.Balance;
            first = false;
        }
        if (first) YearForMonth(_gm.PostingMonth(_gm.BusinessDay), balance).Partial = _gm.GameMonth > 0;
    }

    private IndustryCashYear YearForMonth(int month, double opening)
    {
        int year = _gm.CalendarYearAt(month);
        if (!_annualCash.TryGetValue(year, out var result))
            _annualCash.Add(year, result = new() { Year = year, Opening = opening, Closing = opening });
        return result;
    }

    private static void AppendPosting(IndustryCashYear year, CashEntry entry, double previous, int month)
    {
        double amount = entry.BankPayment is {} bank ? -(double)bank.Total : entry.ExactBalance == null ? entry.Balance - previous : entry.Amount;
        if (previous != year.Closing)
            year.Add("cash_adjustment", "industry.report.balance_change", previous - year.Closing);
        if (entry.ReasonKey is "industry.crisis.holiday.fund" or "industry.gov.ledger.supplement" && amount < 0)
        {
            bool holiday = entry.ReasonKey == "industry.crisis.holiday.fund";
            double productive = amount * (holiday ? .70 : IndustryGovernanceState.SupplementEfficiency(month));
            year.Add(entry.Category, holiday ? "industry.report.holiday_work" : "industry.report.effective", productive, -amount, holiday ? null : month % 12);
            year.Add(entry.Category, holiday ? "industry.report.holiday_loss" : "industry.report.budget_loss", amount - productive, -amount, holiday ? null : month % 12);
        }
        else year.Add(entry.Category, entry.ReasonKey, amount);
        year.Closing = entry.Balance;
    }

    private void RecordAnnualPosting(CashEntry entry, float previous)
    {
        if (_gm == null) return;
        _gm.RecordKernelCash(entry, previous);
        RecoverAnnualCash(previous);
        int month = entry.AccountingMonth ?? _gm.PostingMonth(entry.Day);
        AppendPosting(YearForMonth(month, previous), entry, previous, month);
    }

    internal IndustryCashYear[] AnnualCashHistory()
    {
        RecoverAnnualCash(Money);
        return _annualCash.Values.ToArray();
    }
}

internal sealed record IndustryWaterfallRow(string Label, double Before, double After, double Basis = 0, bool Total = false, bool Featured = false);

public partial class GameManager
{
    internal int PostingMonth(int day) => _calendar.MonthOf(day);

    internal void OpenIndustrySalesCash(GameProject p)
    {
        if (p?.Market == null || p.Market.Posted != null) return;
        p.Market.Posted = new IndustrySalesCash {
            OpeningPaid = p.Revenue, CashReceived = p.Revenue, OpeningPending = ExtensionPendingTotal(p.PlatformCatalogId),
            EarlierHistory = p.Market.Legacy || p.Market.Receipts.Count > 0 || p.Revenue != 0
        };
    }

    internal void PostIndustryGameCash(GameProject p, string title, float amount, string reason = null, double fee = 0)
    {
        float engineRoyalty = PayExternalEngineRoyalty(p?.B07RuntimeEngineDeal(), amount, title);
        amount -= engineRoyalty;
        OpenIndustrySalesCash(p);
        float original = amount;
        amount = F17SplitPlayerPayout(p, amount);
        double publishing = original - amount;
        double before = _res.Money;
        bool exactWallet = _res.ExactCash != null;
        if (p != null) p.Revenue += amount;
        _res.EarnMoney(amount, "game_sales", title, reason, enjoinableShare:
            HasIndustryCampaign && p != null && (p.Platform is Platform.All or Platform.Console) &&
                IndustryPatentLaw.PhysicalTitle(p.Platform, CommerceMedium(p) is "cartridge" or "disc" or "disk" or "solid") ? 1 : 0);
        if (p?.Market?.Posted is {} cash)
        {
            // A positive receipt adds its full amount to the exact wallet. The HUD projection can round that delta.
            double posted = exactWallet && amount > 0 && float.IsFinite(amount) ? amount : _res.Money - before;
            cash.CashReceived += posted;
            cash.PostingPrecision += posted - amount;
            cash.AdvanceFees += fee;
            cash.PublishingDeductions += publishing;
            cash.B07EngineRoyalty += engineRoyalty;
        }
    }

    internal static string ReportText(string key) => Loc.Tr("industry.report." + key);
    internal List<IndustryWaterfallRow> IndustryGameRows(GameProject p)
    {
        var rows = new List<IndustryWaterfallRow>();
        double balance = 0;
        void To(string label, double after, double basis = 0, bool total = false, bool featured = false)
        {
            if (total || Math.Abs(after - balance) > .000001) rows.Add(new(label, balance, after, basis, total, featured));
            balance = after;
        }
        void Change(string key, double delta, double basis = 0) => To(ReportText(key), balance + delta, basis, featured: key is "holiday" or "holiday_loss");
        var a = p.Market;
        var cash = a?.Posted;
        var receipts = a?.Receipts.Where(r => r.Audit != null).ToArray() ?? Array.Empty<GameSalesReceipt>();
        // Weight the common launch factors by recorded sales windows and actual per-unit prices.
        double window = receipts.Sum(r => r.Share * r.Audit.UnitPrice);
        if (receipts.Length > 0)
        {
            double audience = 0;
            foreach (var f in a.Factors)
            {
                if (f.Key == "petition")
                {
                    audience = Math.Truncate(Math.Clamp(audience, 0, 1_500_000_000));
                    To(ReportText("demand_limit"), audience * window);
                }
                audience = f.Key switch { "base" => f.Value, "fans" => audience + f.Value, _ => audience * f.Value };
                To(GameSalesReport.Name(f.Key), audience * window, f.Key is "base" or "fans" ? 0 : balance);
            }
            To(ReportText(a.Factors.Count == 0 ? "historic_demand" : "demand_limit"), window * a.Demand);
            var values = receipts.Select(r => a.Demand * r.Share * r.Audit.UnitPrice).ToArray();
            void Stage(string key, Func<GameSalesReceipt, double, double> apply, string label = null)
            {
                double affectedBase = 0;
                for (int i = 0; i < values.Length; i++)
                {
                    double before = values[i];
                    values[i] = apply(receipts[i], before);
                    if (Math.Abs(values[i] - before) > .000001) affectedBase += before;
                }
                To(label ?? ReportText(key), values.Sum(), affectedBase);
            }
            Stage("reputation", (r,v) => v * r.Reputation);
            Stage("season", (r,v) => v * r.Season);
            Stage("competition", (r,v) => v * r.Competition);
            Stage("editions", (r,v) => v * r.Editions);
            Stage("generation", (r,v) => v * r.Generation);
            Stage("promotion", (r,v) => v * r.Promotion);
            Stage("market_change", (r,v) => v * r.Audit.MarketChange);
            Stage("social_reach", (r,v) => v * r.SocialReach);
            // Months can omit neutral factors. Apply each stage to its own month's base,
            // then sum the resulting values. In particular, never fold piracy into the mod multiplier.
            string[] industryOrder = ["industry_crisis", "regional_demand", "industry_commerce", "retail", "piracy", "response", "commerce_cap", "black_swan"];
            foreach (string key in industryOrder)
                Stage(key, (r,v) => v * (r.Audit.IndustryFactors?.FirstOrDefault(f => f.Key == key)?.Value ?? 1), GameSalesReport.Name(key));
            var origins = receipts.SelectMany(r => r.Audit.CultureMarket?.Sources ?? [])
                .DistinctBy(s => s.WorkId).Select(s => s.Title).ToArray();
            if (origins.Length > 0) Stage("culture_market", (r,v) => v * (r.Audit.CultureMarket?.Factor ?? 1),
                Loc.TrF("industry.report.culture_market", string.Join(", ", origins)));
            Stage("mod_demand", (r,v) => v * r.Audit.MonthlyModifier);
            Stage("orders", (r,v) => r.Gross);
            Stage("refunds", (r,v) => r.Units * r.Audit.UnitPrice);
            Stage("store", (r,v) => v * (r.Audit.StorefrontShare ?? r.Audit.StoreShare));
            Stage("publisher_promotion", (r,v) => r.Units * r.Audit.UnitPrice * r.Audit.StoreShare);
            Stage("settlement", (r,v) => r.Audit.QuotedNet);
            double physicalCost = receipts.Sum(r => (double)Math.Min(r.Audit.QuotedNet, r.Audit.PhysicalCopyCost));
            if (physicalCost > 0) To(Loc.Tr("industry.crisis.media"), balance - physicalCost);
            bool holiday = HasIndustryCampaign && Crisis.HolidayReport && Crisis.HolidayProject == p.DesktopId;
            double bonus = holiday && receipts.Any(r => r.Age == 0 && r.Month == Crisis.HolidayReleased) ? Crisis.HolidayBonus : 0;
            Change("holiday", bonus, holiday ? Crisis.HolidayBase : 0);
            To(ReportText("publisher"), receipts.Sum(r => (double)r.Net), balance);
        }
        double earlierPaid = cash?.OpeningPaid ?? p.Revenue;
        var earlier = a?.Receipts.Where(r => r.Audit == null).ToArray() ?? Array.Empty<GameSalesReceipt>();
        if (earlier.Length == 0) Change("older", earlierPaid);
        else
        {
            // Old receipts have unit counts, gross and net, but no saved store rate or modifier trace.
            double gross = earlier.Sum(r => r.Gross);
            double refunds = earlier.Where(r => r.Refunds > 0).Sum(r => r.Gross * r.Refunds / ((double)r.Units + r.Refunds));
            double net = earlier.Sum(r => (double)r.Net);
            Change("older_gross", gross);
            Change("refunds", -refunds, gross);
            Change("older_terms", net - (gross - refunds), gross - refunds);
            Change("older_cash", earlierPaid - net);
        }
        if (a?.RegionalReceipts.Count > 0)
        {
            double regionalNet = a.RegionalReceipts.Sum(r => (double)r.Net);
            To(GameSalesReport.Name("regional_sales"), balance + regionalNet, a.RegionalReceipts.Sum(r => r.Gross));
        }
        if (cash != null)
        {
            Change("older_pending", cash.OpeningPending);
            Change("pending", -ExtensionPendingTotal(p.PlatformCatalogId));
            To(Loc.Tr("cashbook.tx.engine_license"), balance - cash.B07EngineRoyalty);
            Change("publisher", -cash.PublishingDeductions);
            Change("advance", -cash.AdvanceFees);
            Change("precision", cash.PostingPrecision);
        }
        To(ReportText("paid"), cash?.CashReceived ?? p.Revenue, total: true);
        if (HasIndustryCampaign && Crisis.HolidayProject == p.DesktopId && Crisis.HolidaySpend > 0)
        {
            // The cashbook records the whole payment. The two uses divide that one debit.
            double spend = -_res.AnnualCashHistory().SelectMany(y => y.Lines)
                .Where(l => l.Reason is "industry.report.holiday_work" or "industry.report.holiday_loss").Sum(l => l.Amount);
            if (spend == 0 && (cash == null || cash.EarlierHistory)) spend = Crisis.HolidaySpend;
            double effective = spend * .7;
            Change("holiday_work", -effective, spend);
            Change("holiday_loss", effective - spend, spend);
            To(ReportText("funded_total"), balance, total: true);
        }
        return rows;
    }
}
