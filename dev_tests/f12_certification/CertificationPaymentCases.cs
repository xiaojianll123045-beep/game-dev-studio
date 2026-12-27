#if DEBUG
using System;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Godot;

internal static class CertificationPaymentCases
{
    internal static void Run(GameManager game)
    {
        Require(SteamManager.QaIsolationActive, "certification cases require Steam QA isolation");
        const string maker = TechAvailabilityState.PlayerCompanyId;
        var provider = game.GetNode<CompetitorAI>("CompetitorAI").Studios.First(s => s.IsOperating && s.Audited);
        string owner = CompetitorAI.IndustryStudioId(provider);
        var state = (IndustryHardwareState)typeof(GameManager).GetProperty("Hardware", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(game);
        decimal reserved = (decimal)provider.SeniorPayrollDue + (decimal)typeof(GameManager)
            .GetMethod("RivalResearchDebtDue", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(game, [provider]);
        int nextId = Math.Max(700, state.Products.Select(p => p.Id).DefaultIfEmpty(0).Max()) + 1;
        var book = provider.CashCompany.CashBook;
        var res = game.ResMgr;

        (string Product, string Hardware, OsVersion Version) Fixture(string suffix, string company)
        {
            var model = new IndustryHardwareProduct { Id = nextId++, Name = "F12 certification audit " + suffix,
                ShippedUnits = 10, Blueprint = new() { Form = IndustryDevice.Desktop } };
            state.Products.Add(model);
            string hardware = FormattableString.Invariant($"hw/{model.Id}");
            var target = game.OsTargetFromBlueprint(hardware, model.Blueprint);
            var version = new OsVersion { Major = 1, ReleasedMonth = game.GameMonth, Quality = new(85, 85, 85, 85, 85),
                Hardware = new() { target }, Drivers = new() { new(hardware, maker, OsDriverSource.HardwareMaker, 60) } };
            string product = "f12-cert-audit-" + suffix;
            game.OsProjects.Products.Add(new() { Id = product, Name = product, CompanyId = company,
                License = new(OsLicensePolicy.OemLicense, 12), Versions = new() { version } });
            return (product, hardware, version);
        }

        string Capture(OsVersion version) => JsonSerializer.Serialize(new {
            res.Money, res.ExactCash, res.CashbookRevision, res.MonthlyIncome, res.MonthlyExpense, res.TotalRevenue,
            res.PackRevenue, res.Cashbook, Annual = res.AnnualCashHistory(), provider.Wallet.Balance, provider.Wallet.Remainder,
            Journal = book.Vouchers, provider.FinanceBook, game.EconomicHistory, version.DriverCertificates });

        void SetProviderCash(decimal balance)
        {
            decimal delta = balance - provider.Wallet.Available;
            provider.PostCash((double)delta, delta < 0 ? StudioCashKind.Investment : StudioCashKind.Grant, "qa/certification-balance", exact: delta);
            Require(provider.Wallet.Available == balance, "exact provider test funding failed");
        }

        var fixture = Fixture("net", owner);
        var modelQuote = game.PreviewPlayerDriverCertification(fixture.Product, 1, fixture.Hardware);
        Require(modelQuote.ProviderCost > 2, $"foreign certification has no lab quote: {modelQuote.ReasonKey}");
        decimal lab = (decimal)modelQuote.ProviderCost;
        double fractionalFee = Math.Min(modelQuote.ProviderCost / 2, Math.Min(1234.567890123, FixF12OsRules.Balance.MaximumFee));
        fixture.Version.CertificationPolicy = new(true, fractionalFee);
        decimal fee = (decimal)fractionalFee;
        decimal net = lab - fee;
        Require(fee > 1 && net > 1, "fractional fee must be less than laboratory cost");
        bool Attempt() => game.TryCertifyPlayerDriver(fixture.Product, 1, fixture.Hardware);
        FixF12OsActionQuote Quote() => game.PreviewPlayerDriverCertification(fixture.Product, 1, fixture.Hardware);
        void FundMaker(decimal amount)
        {
            decimal delta = amount - res.AvailableForBank(decimal.MaxValue);
            Require(res.PostExactCorporateCash(delta, "cash_adjustment", detail: "qa/certification-balance"), "maker funding failed");
        }

        SetProviderCash(reserved + net);
        FundMaker(fee - 1);
        string before = Capture(fixture.Version);
        Require(Quote().ReasonKey == "fix.f12.funds" && !Attempt() && Capture(fixture.Version) == before, "maker shortfall changed books");
        FundMaker(fee);
        SetProviderCash(reserved + net - 1);
        before = Capture(fixture.Version);
        Require(Quote().ReasonKey == "fix.f12.funds" && !Attempt() && Capture(fixture.Version) == before, "provider shortfall changed books");
        SetProviderCash(reserved + net);
        Require(Quote().Available, "net cash plus the certification fee should cover the full lab debit");
        before = Capture(fixture.Version);
        int providerRows = book.Vouchers.Count, makerRows = res.Cashbook.Count, observed = 0;
        bool observedLegs = false;
        game.QaRejectCertificationLabPayment = () => {
            observed++;
            observedLegs = res.Cashbook.Count == makerRows + 1 && res.Cashbook.Last().ExactPosting == -fee &&
                book.Vouchers.Count == providerRows + 1 && book.Vouchers.Last() is { Kind: StudioCashKind.Royalty } credit &&
                credit.ExactAmount == fee && provider.Wallet.Available == reserved + lab && fixture.Version.DriverCertificates.Count == 0;
            return true;
        };
        try { Require(!Attempt(), "lab rejection committed certification"); }
        finally { game.QaRejectCertificationLabPayment = null; }
        Require(observed == 1 && observedLegs && Capture(fixture.Version) == before && book.ReplayWallet() == provider.Wallet,
            "lab rejection did not restore the manufacturer, system and lab ledgers or certificate state");

        Require(Attempt(), "valid retry at exact net provider funding failed");
        string source = $"driver-cert/{fixture.Product}/1/{fixture.Hardware}";
        Require(res.Cashbook.Count == makerRows + 1 && res.Cashbook.Last().ExactPosting == -fee && res.AvailableForBank(fee) == 0,
            "retry did not debit manufacturer exactly once");
        var legs = book.Vouchers.Skip(providerRows).ToArray();
        Require(legs.Length == 2 && legs[0].Kind == StudioCashKind.Royalty && legs[0].ExactAmount == fee && legs[0].Source == source &&
            legs[1].Kind == StudioCashKind.Expense && legs[1].ExactAmount == -lab && legs[1].Source == "rival-research/" + source &&
            provider.Wallet.Available == reserved && book.ReplayWallet() == provider.Wallet, "retry did not post the exact fee and lab debit");
        Require(fixture.Version.DriverCertificates.Single() == new FixF12DriverCertificate(fixture.Hardware, maker, 60, game.GameMonth, fractionalFee, modelQuote.ProviderCost),
            "retry did not write the exact certificate once");
        var reloaded = JsonSerializer.Deserialize<OsVersion>(JsonSerializer.Serialize(fixture.Version));
        Require(reloaded.DriverIsCertified(reloaded.Drivers.Single()), "certificate lost identity on serialization round-trip");
        before = Capture(fixture.Version);
        Require(!Attempt() && Capture(fixture.Version) == before, "duplicate request changed accounting");

        foreach (var (suffix, price) in new[] { ("equal", modelQuote.ProviderCost), ("above", modelQuote.ProviderCost + 1), ("waived", 0d) })
        {
            Require(price <= FixF12OsRules.Balance.MaximumFee, "fee boundary fixture exceeds the legal maximum");
            var other = Fixture(suffix, owner);
            other.Version.CertificationPolicy = new(true, price);
            FundMaker((decimal)price);
            SetProviderCash(reserved + (price == 0 ? lab : 0));
            int start = book.Vouchers.Count;
            Require(game.TryCertifyPlayerDriver(other.Product, 1, other.Hardware) && other.Version.DriverCertificates.Count == 1 &&
                book.Vouchers.Count == start + (price == 0 ? 1 : 2) && book.Vouchers.Last().ExactAmount == -lab &&
                provider.Wallet.Available == reserved + Math.Max(0m, (decimal)price - lab), "labor/fee split failed for " + suffix);
        }

        var self = Fixture("self", maker);
        self.Version.CertificationPolicy = new(true, fractionalFee);
        var selfQuote = game.PreviewPlayerDriverCertification(self.Product, 1, self.Hardware);
        Require(selfQuote.ProviderCost > 0 && selfQuote.Fee == 0, "self-certification must waive the fee");
        FundMaker((decimal)selfQuote.ProviderCost);
        makerRows = res.Cashbook.Count;
        Require(game.TryCertifyPlayerDriver(self.Product, 1, self.Hardware) && self.Version.DriverCertificates.Count == 1 &&
            res.Cashbook.Count == makerRows + 1 && res.Cashbook.Last().ExactPosting == -(decimal)selfQuote.ProviderCost,
            "self-certification must book exactly one lab debit");
        GD.Print("F12_QA PASS certification-payment");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
#endif
