using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public enum StudioCashKind { Payroll, Sale, Port, Hardware, Contract, Royalty, Expense, EquityTrade, Dividend,
    Acquisition, Investment, PaidIn, Loan, Principal, Interest, Grant, Disposal, Escrow, PublishedSale, ShareIssue, IssueFee, CorporateTax }
public enum StudioCashRounding { Nearest, Down }
public sealed record StudioCashVoucher(int Month, StudioCashKind Kind, string Source, double Amount, StudioCashRounding Round)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public decimal? ExactAmount { get; init; }
}

// The published float is still used by game logic. Carry the part of a bank posting it cannot represent.
internal readonly record struct StudioWallet(float Balance, decimal Remainder)
{
    private static decimal Difference(float current, float previous) => current == previous ? 0 :
        (decimal)(double)current - (decimal)(double)previous;
    internal decimal Available => (double)Balance >= (double)decimal.MaxValue ? decimal.MaxValue :
        Balance < 0 ? 0 : Math.Max(0, (decimal)(double)Balance + Remainder);
    internal StudioWallet Post(double amount, StudioCashRounding rounding, decimal? exact)
    {
        float basis = exact.HasValue ? Balance : StudioCashBook.Apply(Balance, amount, rounding);
        decimal tail = Remainder + exact.GetValueOrDefault();
        if (tail == 0) return new(basis, 0);
        float projected = (float)((double)basis + (double)tail);
        decimal remainder = tail - Difference(projected, basis);
        // The slot omits a zero remainder. Use the same scale-zero value in live settlement.
        return new(projected, remainder == 0m ? 0m : remainder);
    }
    internal decimal ChangeFrom(StudioWallet previous) => Difference(Balance, previous.Balance) + Remainder - previous.Remainder;
}
public sealed class StudioCashBook
{
    public string Origin { get; set; }
    public int Month { get; set; }
    public float Opening { get; set; }
    public List<StudioCashVoucher> Vouchers { get; set; } = new();
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public decimal OpeningRemainder { get; set; }
    [JsonIgnore] internal StudioWallet ExpectedWallet;
    [JsonIgnore] internal float Expected => ExpectedWallet.Balance;
    [JsonIgnore] internal HashSet<(StudioCashKind,string)> SettledTitles = new();
    private static bool IsTitle(StudioCashKind kind) => kind is StudioCashKind.Sale or StudioCashKind.Port or StudioCashKind.PublishedSale;
    internal void Claim(StudioCashVoucher v, HashSet<(StudioCashKind,string)> seen)
    {
        if (Origin == "incorporation" && v.Kind == StudioCashKind.PaidIn && !seen.Add((v.Kind,"incorporation")))
            throw new InvalidOperationException("T1 duplicate capital formation");
        if (IsTitle(v.Kind) && !seen.Add((v.Kind,v.Source)))
            throw new InvalidOperationException($"T1 duplicate title settlement {v.Kind}/{v.Source}");
    }
    internal static float Apply(float opening, double amount, StudioCashRounding round)
    {
        float result = (float)(opening + amount);
        if (round == StudioCashRounding.Down && (double)result - opening > amount) result = MathF.BitDecrement(result);
        return result;
    }
    internal StudioWallet ReplayWallet(bool restoring = false)
    {
        if (!float.IsFinite(Opening) || Month < 0 || Vouchers == null || string.IsNullOrEmpty(Origin)) throw new JsonException("Invalid T1 cash opening");
        var seen = new HashSet<(StudioCashKind,string)>();
        var balance = new StudioWallet(Opening, OpeningRemainder);
        int month = Month;
        for (int index = 0; index < Vouchers.Count; index++) {
            var v = Vouchers[index];
            if (v == null || v.Month < month || !Enum.IsDefined(v.Kind) || !Enum.IsDefined(v.Round) || string.IsNullOrEmpty(v.Source) || !double.IsFinite(v.Amount))
                throw new JsonException("Invalid T1 cash voucher");
            Claim(v,seen);
            if (v.ExactAmount is decimal exact && (double)exact != v.Amount)
                throw new JsonException(FormattableString.Invariant($"Inconsistent bank voucher amount: index={index}, month={v.Month}, kind={v.Kind}, source={v.Source}, amount={v.Amount:R}, exact={exact:G29}, projected={(double)exact:R}"));
            balance = balance.Post(v.Amount, v.Round, v.ExactAmount);
            month = v.Month;
        }
        if (restoring) SettledTitles = seen;
        return balance;
    }
    internal float Replay() => ReplayWallet().Balance;
}

public partial class IndustryCampaignData
{
    public int TierOneCashVersion { get; set; }
    public bool AllCompanyCashBooks { get; set; }
}

public sealed partial class CompetitorLegalCompany
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public StudioCashBook CashBook { get; set; }
}

public partial class AIStudio
{
#if DEBUG
    private static readonly bool TraceVoucherProjection = Environment.GetEnvironmentVariable("ECO_TRACE_VOUCHER_PROJECTION") == "1";
    private static int _reportedVoucherProjectionMismatch;
#endif
    internal GameManager CashManager;
    internal CompetitorLegalCompany CashCompany;
    internal bool Audited => CashCompany?.CashBook != null;
    internal float RawSharePrice = 100f;
    internal float? FoundingSales, FoundingExpenses;
    internal decimal CashRemainder;
    internal StudioWallet Wallet => new(Money, CashRemainder);
    internal void PostBankCash(decimal amount, StudioCashKind kind) => PostCash((double)amount, kind, "bank", exact: amount);
    internal void PostCash(double amount, StudioCashKind kind, string source, StudioCashRounding rounding = StudioCashRounding.Nearest, decimal? exact = null)
    {
        if (exact is decimal supplied)
        {
            double projected = (double)supplied;
#if DEBUG
            if (TraceVoucherProjection && Audited && projected != amount &&
                System.Threading.Interlocked.Exchange(ref _reportedVoucherProjectionMismatch, 1) == 0)
                Godot.GD.PrintErr(FormattableString.Invariant($"T1 POST mismatch: company={CashCompany.Id}, index={CashCompany.CashBook.Vouchers.Count}, month={CashManager.GameMonth}, kind={kind}, source={source}, amount={amount:R}, exact={supplied:G29}, projected={projected:R}\n{Environment.StackTrace}"));
#endif
            // The wallet already uses the exact decimal. Publish the same projection in its voucher.
            amount = projected;
        }
        if (amount == 0) return;
        var next = Wallet.Post(amount, rounding, exact);
        if (Audited) {
            var book = CashCompany.CashBook;
            CheckCash(book.ExpectedWallet);
            if (!double.IsFinite(amount) || string.IsNullOrEmpty(source)) throw new InvalidOperationException("Invalid T1 cash instruction");
            var voucher = new StudioCashVoucher(CashManager.GameMonth, kind, IndustryReplay.StudioKey(source), amount, rounding) { ExactAmount = exact };
            book.Claim(voucher,book.SettledTitles);
            book.Vouchers.Add(voucher);
            book.ExpectedWallet = next;
        }
        float opening = Money;
        Money = next.Balance;
        CashRemainder = next.Remainder;
        if (FinanceBook != null && (CashManager ?? Services.GameManager) is {} gm)
            FinanceBook.Period(gm.StudioPostingMonth).Post(kind, source, exact.HasValue ? (double)exact.Value : StudioCashBook.Apply(opening, amount, rounding) - (double)opening);
    }
    internal void CheckCash(StudioWallet expected)
    {
        if (Wallet != expected || !float.IsFinite(expected.Balance))
            throw new InvalidOperationException($"T1 wallet {Name}: expected {expected}, actual {Wallet}");
    }
    internal void EndCashPeriod()
    {
        if (Audited) CheckCash(CashCompany.CashBook.ExpectedWallet);
        CashCompany = null; CashManager = null;
    }
    internal static float AtLeast(double value)
    {
        float rounded = (float)value;
        return rounded < value ? MathF.BitIncrement(rounded) : rounded;
    }
}

public sealed record TierOneInvariant(int CompanyId, string Company, int Month, float Cash, float VouchedCash,
    int Vouchers, double D0, double DMin, double MarketCap, double PledgeableNetAssets);

public partial class GameManager
{
    internal void SettleTierOnePublishedCopies(GameDevManager.PublishedProject p, int index, int units, ref float publisherShare, string publisher = null)
    {
        if (!HasIndustryCampaign) return;
        if (Population.LegacyHistory.TryGetValue(p.StudioName,out var receipt)) {
            float sales=units*50f;
            publisherShare=Math.Clamp(sales*p.RoyaltyRate,0,sales);
            Population.Sectors[receipt.Region].Cash+=sales-publisherShare;
            AddRegionalEarnings(p.StudioName,sales-publisherShare);
            return;
        }
        if (RivalStudio(p.StudioName) is not { Audited:true } developer) return;
        float gross = units * 50f;
        publisherShare = Math.Clamp(gross * p.RoyaltyRate,0,gross);
        // ContractSerial is persisted on new contracts. An old active contract's settlement month
        // and slot together identify its single close even as earlier projects leave the list.
        string reference = p.ContractSerial > 0 ? $"{p.ContractSerial}/{p.MonthsOnMarket}" : $"migrated/{GameMonth}/{index}";
        ReceiveStudioRevenue(developer, gross - publisherShare, StudioCashKind.PublishedSale,
            publisher == null ? reference : $"acquired/{publisher}/{reference}");
    }

    private void BindTierOne(CompetitorLegalCompany c, AIStudio s, bool restoring = false,
        IReadOnlyDictionary<string, IndustryRivalFirm> openingFirms = null)
    {
        if (s == null || c.Id == 0 || GlobalSettings.MultiplayerCareerSaves) return;
        if (s.CashCompany == c && s.Audited) {
            s.CheckCash(c.CashBook.ExpectedWallet);
            return; // Promotion keeps the same ledger and operating book.
        }
        if (!restoring) {
            if (Industry.TierOneCashVersion == 0) Industry.AllCompanyCashBooks = true;
            Industry.TierOneCashVersion = 1;
        }
        s.CashCompany = c; s.CashManager = this;
        if (restoring && c.CashBook != null) {
            s.CheckCash(c.CashBook.ExpectedWallet);
            BindAuditedOperatingBook(c, s, true);
            return;
        }
        bool historical = !restoring && s.FoundingSales.HasValue && GameMonth == 0 && c.Founded < 0;
        if (historical) s.Money = 0;
        c.CashBook = new() { Month = GameMonth, Origin = restoring ? "migrated-wallet" : historical ? "founding-trade" :
            s.FoundedMonth == GameMonth && s.Money == 0 ? "incorporation" : "tier-admission", Opening = s.Money, OpeningRemainder = s.CashRemainder, ExpectedWallet = s.Wallet };
        if (historical) {
            s.PostCash(s.FoundingSales.Value,StudioCashKind.Sale,"prehistory/releases");
            s.PostCash(-s.FoundingExpenses.Value,StudioCashKind.Payroll,"prehistory/payroll");
        }
        BindAuditedOperatingBook(c, s, restoring, openingFirms);
    }
    private static void ValidateTierOneCash(JsonElement root, IndustryCampaignData state, int month)
    {
        if (state.TierOneCashVersion == 0) return;
        if (state.TierOneCashVersion != 1 || !root.TryGetProperty("competitors",out var wallets)) throw new JsonException("Invalid T1 register");
        var cash = new Dictionary<string,StudioWallet>(StringComparer.Ordinal);
        foreach (var row in wallets.EnumerateArray()) cash[row.GetProperty("name").GetString()] = new(row.GetProperty("money").GetSingle(),
            row.TryGetProperty("cashRemainder", out var remainder) ? remainder.GetDecimal() : 0);
        foreach (var c in state.Population.Active.Where(c => c.Id > 0 && (state.AllCompanyCashBooks || c.Tier == CompetitorTier.Full))) {
            c.AuditedOperatingBook?.Validate();
            var book = c.CashBook ?? throw new JsonException($"Missing T1 ledger {c.Id}");
            if (book.Month > month || !cash.TryGetValue(c.Name,out var actual)) throw new JsonException($"Invalid T1 ledger {c.Id}");
            // Rebuild the transient sequence/uniqueness index once while validating the candidate save.
            try { book.ExpectedWallet = book.ReplayWallet(true); }
            catch (JsonException e) { throw new JsonException($"T1 ledger {c.Id}: {e.Message}", e); }
            catch (InvalidOperationException e) { throw new JsonException($"Invalid T1 ledger {c.Id}",e); }
            if (book.Vouchers.LastOrDefault()?.Month > month || !float.IsFinite(actual.Balance) || actual != book.ExpectedWallet)
                throw new JsonException($"T1 wallet disagrees with saved vouchers {c.Id}");
        }
    }

    internal void RestoreTierOneBooks()
    {
        if (!HasIndustryCampaign) return;
        if (Industry.TierOneCashVersion is < 0 or > 1) throw new JsonException("Unknown T1 cash format");
        foreach (var c in Population.Active) {
            // Older demotions left a closed journal that no longer tracks the wallet.
            if (!Industry.AllCompanyCashBooks && c.Tier == CompetitorTier.Specialist) c.CashBook = null;
            if (Industry.TierOneCashVersion == 1 && c.Id != 0 && (Industry.AllCompanyCashBooks || c.Tier == CompetitorTier.Full) && c.CashBook == null)
                throw new JsonException($"Missing T1 cash book {c.Id}");
            BindTierOne(c,RivalStudio(c.Name),true);
        }
        if (!GlobalSettings.MultiplayerCareerSaves) {
            Industry.TierOneCashVersion = 1;
            Industry.AllCompanyCashBooks = true;
        }
    }
    private (double Nav, double Debt) TierOneAssets(AIStudio s)
    {
        var f = FindRivalFirm(s.Name);
        var plant = f?.Manufacturing;
        double nav = StudioInventoryBasis(plant)
            + B12DealerFinance.B12NetReceivables(plant?.Dealers) + (f?.DivestedLines.Sum(l => CourtLineValue(l).Book) ?? 0);
        nav += StudioSecuritiesValue(s);
        int id = CompetitorCompanyId(s.Name);
        var finance = HasIndustryCampaign ? Industry.CompanyFinance?.GetValueOrDefault(id) : null;
        double debt = s.StaffPayable + (Court.Companies.GetValueOrDefault(s.CashCompany?.Id ?? id)?.BankPayoff ?? 0)
            + CourtLoans(s.Name).Sum(l => l.Contract.KnightLoan) + CourtTradeDue(f?.Manufacturing) + (double)B12RivalIncomeTaxDue(s)
            + (double)((finance?.BondPrincipal ?? 0) + (finance?.BondInterestDue ?? 0));
        if (f != null) debt += f.EmpireHoldings.Sum(h => h.Liability * Math.Clamp((24 - (GameMonth - h.Month))/24d,0,1));
        return (nav,debt);
    }
    private static decimal B12RivalIncomeTaxDue(AIStudio studio) => Math.Max(0, studio.FinanceBook?.IncomeTaxAccount?.Balance ?? 0);

    private double StudioSecuritiesValue(AIStudio s)
    {
        double nav = 0;
        // An issuer's last published close is independent of this holder's valuation, including cross-holdings.
        foreach (var (name,shares) in s.Portfolio) {
            if (RivalStudio(name) is not { IsListed:true, MarketRecord.Delisted:false } issuer || issuer == s ||
                issuer.MarketStatus == StudioMarketStatus.Suspended) continue;
            var price = issuer.PriceHistory.Count > 0 ? issuer.PriceHistory[^1].price : issuer.RawSharePrice;
            nav += Math.Min(shares,issuer.Shareholders.GetValueOrDefault(s.Name)) * (double)Math.Max(0,price);
        }
        return nav;
    }
    internal double TierOnePledge(AIStudio s)
    {
        var (nav,debt) = TierOneAssets(s);
        return Math.Max(0,s.Money + nav - debt);
    }
    internal float TierOneQuote(AIStudio s) => Math.Max(s.RawSharePrice,AIStudio.AtLeast(KernelRules.AssetFloor * TierOnePledge(s) / s.SharesOutstanding));
    internal float PrivateTierOneValue(AIStudio s)
    {
        var (nav,debt) = TierOneAssets(s);
        var q = IndustryKernelFinance.Value(KernelRules,4d*s.LastQuarterProfit,4d*s.LastQuarterRevenue,0,1,nav,Math.Max(0,s.Money+nav-debt),s.Money,debt,s.LastQuarterProfit);
        return AIStudio.AtLeast(q.Cap);
    }
    private void CheckTierOneCapital(CompetitorLegalCompany c, IndustryRivalFirm firm)
    {
        var book = c.CashBook;
        if (book.Origin != "incorporation") return;
        var f = c.Funding ?? throw new InvalidOperationException($"T1 {c.Id} missing subscribed capital");
        var paid = book.Vouchers.FirstOrDefault(v => v.Kind == StudioCashKind.PaidIn);
        if (book.Opening != 0 || paid == null || paid.Month != f.Month || paid.Amount != f.Cash || f.InvestorId < 0 || f.InvestorId == c.Id ||
            paid.ExactAmount is decimal exact && (double)exact != f.Cash)
            throw new InvalidOperationException($"T1 {c.Id} paid-in capital mismatch");
        if (firm is { EntrantKey: not 0 }) {
            var reserve = Industry.Competitors.EntryFunding.GetValueOrDefault(firm.EntrantKey);
            if (reserve == null || reserve.Source != paid.Source || reserve.Month != f.Month || reserve.Transferred != paid.Amount ||
                reserve.Remaining != 0 || reserve.Opening != reserve.Transferred || Industry.CompanyRegister.Find("entrant-parent/" + reserve.Source) != f.InvestorId)
                throw new InvalidOperationException($"T1 {c.Id} parent reserve mismatch");
        } else if (f.InvestorId == 0 ? paid.Source != StudioShares.Player || f.Cash != PopRules.SeedCash :
            Industry.CompanyRegister.Find(paid.Source) != f.InvestorId && Industry.CompanyRegister.Find(IndustryReplay.StudioKey(paid.Source)) != f.InvestorId)
            throw new InvalidOperationException($"T1 {c.Id} investor mismatch");
    }
    // Call after a closed month. Full journal replay is also performed on restore.
    public List<TierOneInvariant> AssertTierOneInvariants(bool replayVouchers = false)
    {
        var rows = new List<TierOneInvariant>();
        if (!HasIndustryCampaign || GlobalSettings.MultiplayerCareerSaves) return rows;
        double min = HardwareEngineeringBalance.Get("dMin");
        foreach (var c in Population.Active.Where(c => c.Id != 0)) {
            var s = RivalStudio(c.Name) ?? throw new InvalidOperationException($"T1 {c.Id} missing wallet");
            if (s.CashCompany != c || c.CashBook == null) throw new InvalidOperationException($"T1 {c.Id} missing journal");
            s.CheckCash(replayVouchers ? c.CashBook.ReplayWallet() : c.CashBook.ExpectedWallet);
            var f = TechReferencePath ? MarketRivals.Firms.Find(r => r.Name == c.Name) : FindLiveRivalFirm(c.Name);
            CheckTierOneCapital(c,f);
            double d0 = double.PositiveInfinity;
            for (int node = 1; node <= 8; node++) {
                d0 = Math.Min(d0,HardwareEngineeringRivalProcess(node));
                if (f == null) continue; // Pure software and pre-production founders use the shared supplier process.
                d0 = Math.Min(d0,RivalProcessDensity(f,node));
                if (f.ProcessDensity.TryGetValue(node,out double own)) d0 = Math.Min(d0,own);
                if (IndustryTech.RivalDefects.TryGetValue(node + "/" + f.Name,out double diffused)) d0 = Math.Min(d0,diffused);
            }
            double cap = s.MarketCap, pledge = TierOnePledge(s);
            if (!double.IsFinite(d0+cap+pledge) || d0 < min-1e-12 || cap < .35*pledge-1e-6)
                throw new InvalidOperationException($"T1 {c.Id} {c.Name} month {GameMonth}: D0 {d0:R}, minimum {min:R}, cap {cap:R}, pledge {pledge:R}");
            rows.Add(new(c.Id,c.Name,GameMonth,s.Money,c.CashBook.Expected,c.CashBook.Vouchers.Count,d0,min,cap,pledge));
        }
        return rows;
    }
}
