using Godot;
using System;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using WorldEconomy;

public partial class S14Probe : Node
{
    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    public override async void _Ready()
    {
        try {
            var args = OS.GetCmdlineUserArgs();
            if (!Path.GetFullPath(OS.GetUserDataDir()).StartsWith(Path.GetFullPath(args[0]) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new Exception("Godot profile escaped fixture");
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            GlobalSettings.EnsureLoaded();
            GlobalSettings.IndustryCareerStarted = GlobalSettings.NewGame = GlobalSettings.TutorialCompleted = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.WindowGuidesEnabled = false;
            GlobalSettings.ReportPopupsEnabled = GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            GlobalSettings.CustomSavePath = "";
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.EnableIndustryHeadless();
            var historyOpening = args[1] switch {
                "history" => (1970, "NA"), "history-asia" => (1990, "EA"),
                "history-credit" => (2000, "NA"), "history-pandemic" => (2020, "EU"), _ => (0, "NA")
            };
            if (historyOpening.Item1 > 0) {
                var (year, area) = historyOpening;
                game.SetCareerOpening(year, area, WorldOpening.For(year).Area(area).StandardCash);
            }
            game.SetIndustryReplaySeed(198010);
            game.Paused = game.Founder.HasCreated = true;
            await Frame();
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int i = 0; i < 180 && game.Engines.Count == 0; i++) await Frame();
            game.VerifyS14(args[1]);
            GetTree().CurrentScene = this;
            game.QueueFree();
            await Frame();
            GD.Print("S14_PASS " + args[1]);
            GetTree().Quit();
        } catch (Exception e) { GD.PushError(e.ToString()); GetTree().Quit(1); }
    }
}

public partial class GameManager
{
    private static void S14Check(bool ok, string note) { if (!ok) throw new Exception(note); }
    private static void S14Near(double value, double expected, double tolerance, string note) =>
        S14Check(Math.Abs(value - expected) <= tolerance, $"{note}: {value} != {expected}");
    private static void S14Pass(int section, string evidence) => GD.Print($"S14_CHECK {section:00} {evidence}");

    internal void VerifyS14(string section)
    {
        S14Check(HasIndustryCampaign && GameMonth == 0, "not a clean industry opening");
        if (section == "world" || section.StartsWith("history", StringComparison.Ordinal)) { S14World(section); return; }
        OnMonthEnd();
        S14Check(GameMonth == 1 && Industry.Economy?.Published?.Next.Closed == 1, "opening close failed");
        switch (section) {
            case "bank": S14Bank(); break;
            case "hardware": S14Hardware(); break;
            case "shares": S14Shares(); break;
            case "renew": S14Renew(); break;
            case "rivals": S14Rivals(); break;
            default: throw new Exception("unknown probe fixture");
        }
    }

    private void S14World(string section)
    {
        var expectedHistory = section switch {
            "history" => new[] { "oil_shock_1973", "oil_shock_1978" },
            "history-asia" => ["asian_financial_crisis_1997"],
            "history-credit" => ["global_financial_crisis_2008"],
            "history-pandemic" => ["covid_19_pandemic_2020"],
            _ => Array.Empty<string>()
        };
        var shocks = expectedHistory.Select(id => EconomyHistoryRegistry.Single(row => row.Fact.Id == id)).ToArray();
        int Month(DateOnly date) => (date.Year - CampaignStartYear) * 12 + date.Month;
        int through = shocks.Length == 0 ? 240 : shocks.Max(row => Month(row.Fact.Effective));
        for (int expected = GameMonth + 1; expected <= through; expected++) {
            OnMonthEnd();
            S14Check(GameMonth == expected && Industry.Economy?.Published?.Next.Closed == expected, $"campaign failed to close month {expected}");
        }
        var news = Industry.Economy.News;
        if (shocks.Length > 0) {
            foreach (var shock in shocks) {
                string id = shock.Fact.Id;
                var warning = news.Single(row => row.Id == id && row.Stage == "warning");
                var eventRow = news.Single(row => row.Id == id && row.Stage == "historical");
                var exposure = shock.Exposure[EconomyHome];
                string severity = Loc.Tr(exposure <= 1m / 3 ? "mod_risk.low" : exposure <= 2m / 3 ? "mod_risk.medium" : "mod_risk.high");
                string region = Loc.Tr("opening.area." + EconomyHome);
                S14Check(warning.Month == Month(shock.WarningDate.Value) && eventRow.Month == Month(shock.Fact.Effective) &&
                    eventRow.Month - warning.Month is >= 1 and <= 3 && warning.Area == EconomyHome, $"{id} warning lead or region wrong");
                S14Check(_competitor.NewsFeed.Count(item => item.Month == warning.Month && item.Headline == Loc.Tr("world_economy.news.warning") &&
                    item.Detail.Contains(EconomicFactName(id)) && item.Detail.Contains(region) && item.Detail.Contains(severity)) == 1,
                    $"{id} not published exactly once with the player's region and severity");
                S14Pass(11, $"{id} warning={shock.WarningDate:yyyy-MM-dd} effective={eventRow.Effective:yyyy-MM-dd} area={warning.Area} exposure={exposure}");
            }
            return;
        }
        var incident = news.FirstOrDefault(row => row.Stage == "enter" && row.Id is "Tariff" or "Recession" or "Shakeout");
        S14Check(incident != null, "240 months without a tariff or industry downturn");
        S14Pass(12, $"seed=198010 closes={through} first={incident.Id} month={incident.Month} area={incident.Area} peak={incident.Peak}");
    }

    private void S14Benchmark(decimal increment)
    {
        var book = Industry.Economy;
        book.Published = book.Published with { Regions = book.Published.Regions.Select(r =>
            r.Next.Area == EconomyHome ? r with { NextAnnualLoanRate = r.NextAnnualLoanRate + increment } : r).ToImmutableArray() };
    }

    private void S14Bank()
    {
        _res.Money = 1_000_000;
        var line = new IndustryHardwareLine();
        S14Check(InvestInLine(line, 600_000), "fixture collateral");
        _res.Money = 1_000_000;
        Array.Fill(Kernel.Finance.RollingEbitda, 350_000);
        const float amount = 370_000;
        const int months = 60;
        var banks = IndustryBanks.Value;
        var quotes = banks.Select(bank => UnderwriteBank(bank, amount).Value).ToArray();
        var before = UnderwriteIndustryLoan(amount).Value.AnnualRate;
        var benchmark = RegionalBankBenchmark;
        S14Benchmark(.06m);
        S14Near(UnderwriteIndustryLoan(amount).Value.AnnualRate - before, .06, .00001, "pass-through of local benchmark");
        S14Pass(9, $"local benchmark={benchmark:P2}->{RegionalBankBenchmark:P2}; quote={before:P2}->{(before + .06):P2}");
        S14Benchmark(-.06m);
        S14Check(quotes.Select(r => r.AnnualRate).Distinct().Count() == 3 && quotes.Select(r => r.Available).Distinct().Count() == 3,
            "same-risk offers must differ");
        var card = new VBoxContainer();
        AddChild(card);
        DrawCustomBankLoan(card, () => 0, () => {});
        var picker = card.GetNode<OptionButton>("BankChoice");
        var input = card.GetNode<SpinBox>("BankAmount");
        var term = card.GetNode<SpinBox>("BankTerm");
        var details = card.GetNode<Label>("BankQuote");
        for (int i = 0; i < banks.Length; i++) {
            picker.Select(i); picker.EmitSignal(OptionButton.SignalName.ItemSelected, i);
            input.Value = Math.Min(amount, input.MaxValue); term.Value = months;
            S14Check(picker.GetItemText(i) == banks[i].Name && details.Text.Contains(banks[i].Name) &&
                details.Text.Contains(Loc.TrF("world_economy.bank.collateral", banks[i].MinimumCollateralRatio)) &&
                details.Text.Contains(Loc.Tr("loan.monthly_pay")), "bank terms are absent before signing");
        }
        S14Pass(14, string.Join(" | ", banks.Select((b, i) => $"{b.Name} {quotes[i].AnnualRate:P2} limit={quotes[i].Available:F2} collateral={b.MinimumCollateralRatio:P0}")));
        picker.Select(0); picker.EmitSignal(OptionButton.SignalName.ItemSelected, 0);
        input.Value = amount; term.Value = months;
        double opening = _res.Money;
        var sign = card.GetChildren().OfType<Button>().Last();
        S14Check(!sign.Disabled, "370000 loan cannot be signed");
        sign.EmitSignal(Button.SignalName.Pressed);
        S14Check(Loan.ExactPrincipal == 370_000m && Loan.RemainingMonths == months && Loan.LevelPayments, "loan terms after signing");
        S14Near(_res.Money - opening, amount, .01, "first draw posted to wallet");
        double payment = LoanSystem.LevelInstallment(amount, Loan.InterestRate, months);
        var signed = ReadStudioLoan(JsonDocument.Parse(BuildSaveJson()).RootElement);
        var rate = signed.InterestRate;
        decimal paidCapital = 0;
        for (int i = 0; i < months; i++) {
            signed.BillNext();
            var row = signed.Installments.Single();
            S14Near((double)row.Total, payment, .01, "level payment across the term");
            S14Near((double)row.Interest, (double)signed.ExactPrincipal * rate, .0001, "monthly interest");
            paidCapital += row.Capital;
            signed.ApplyPayment(row, player: false);
        }
        S14Check(paidCapital == 370_000m && signed.Payoff == 0, "loan does not amortize exactly");
        S14Pass(15, $"cash credit={_res.Money - opening:F2} term={months} payment={payment:F2} principal repaid={paidCapital:F2}");
        var fixedLoan = Loan;
        fixedLoan.BillNext();
        var original = fixedLoan.Installments.Single();
        var floatingLoan = new LoanSystem();
        S14Check(floatingLoan.SignTerms(amount, amount, rate, months, _ => (amount, rate * 12d), levelPayments: true), "floating fixture");
        floatingLoan.SetFloatingRate(benchmark);
        Loan = floatingLoan;
        floatingLoan.BillNext();
        var billed = floatingLoan.Installments.Single();
        floatingLoan = ReadStudioLoan(JsonDocument.Parse(BuildSaveJson()).RootElement);
        S14Check(floatingLoan.FloatingAnnualMargin.HasValue && floatingLoan.LevelPayments, "floating terms dropped on slot round trip");
        S14Benchmark(.06m);
        fixedLoan.RepriceFloatingRate(RegionalBankBenchmark);
        floatingLoan.RepriceFloatingRate(RegionalBankBenchmark);
        S14Check(floatingLoan.Installments.Single() == billed && fixedLoan.Installments.Single() == original, "prior invoices altered");
        fixedLoan.ApplyPayment(original, false); floatingLoan.ApplyPayment(billed, false);
        S14Near(fixedLoan.MonthlyPayment, payment, .01, "fixed loan changed after shock");
        S14Near(floatingLoan.InterestRate, rate + .005, .000001, "floating spread changed");
        S14Check(floatingLoan.MonthlyPayment > fixedLoan.MonthlyPayment, "floating payment did not react to shock");
        GD.Print($"S14_BANK_CRISIS fixed={fixedLoan.MonthlyPayment:F2} floating={floatingLoan.MonthlyPayment:F2} prior={billed.Total:F2}");
        card.QueueFree();
    }

    private sealed class S14Wallet : IExchangeWallet
    {
        public long Available { get; private set; } = 1_000_000;
        public bool Spend(long amount, string reason, string detail = null) { if (amount > Available) return false; Available -= amount; return true; }
        public void Credit(long amount, string reason, string detail = null) => Available += amount;
    }

    private void S14Shares()
    {
        _res.Money = 1_000_000;
        var wallet = new S14Wallet();
        var x = new ExchangeModel(wallet);
        x.S.Principal = 10_000;
        x.S.InterestUnits = 10_000;
        x.Fund(25_000, true);
        long margin = x.WithdrawableMargin, debt = x.Debt, balance = wallet.Available;
        S14Check(margin > 0 && margin < x.S.MarginCash, "debt headroom invalid");
        x.Fund(margin + 1, false);
        S14Check(wallet.Available == balance, "withdrawal above limit executed");
        x.Fund(margin, false);
        S14Check(wallet.Available == balance + margin && x.Debt == debt && (decimal)x.Assets / debt >= x.WithdrawalCoverage,
            "funds not credited or collateral ratio breached");
        int early = x.TicketLimit(0);
        x.S.Day += 365 * 30;
        S14Check(x.TicketLimit(0) > early, "limit did not rise with era");
        x.OfferStake(0, 51); x.OfferStake(1, 51);
        S14Check(x.S.Offers.Select(o => o.Target).Order().SequenceEqual(new[] { 0, 1 }), "second pending offer did not survive");
        S14Pass(20, $"debt={debt} withdraw={margin} retained={x.Assets} coverage={(decimal)x.Assets / debt:P2} tickets={early}->{x.TicketLimit(0)} offers={x.S.Offers.Count}");

        _devMgr.IsListed = true;
        _devMgr.SharesOutstanding = 140_000;
        _devMgr.SharePrice = 1f;
        _issuer.FirstListed = 1;
        _issuer.FounderShares = 100_000;
        int interval = IssuerIntervals.Value.DaysBetweenIssues;
        _settledBusinessDays = _calendar.Start(24);
        var ipo = IssuerIpoQuote(new IssuerFinancials(), IssuerBook.Size.Standard, 27m);
        S14Near(100d * ipo.Issued / ipo.Total, 27, .01, "custom IPO public fraction");
        for (int i = 0; i < 3; i++) {
            int month = IssuerMonth;
            _devMgr.MonthlyProfitLog.Clear();
            for (int offset = 0; offset < 12; offset++) _devMgr.MonthlyProfitLog.Add((month - offset, 50_000, 100));
            S14Check(IssuerAllowances(IssuerReadLedger()).Refinance >= 1000, "no room for issue " + (i + 1));
            int shares = IssuerShares;
            S14Check(IssuerExecute(IssuerAction.Refinance, 1000, out var message), message);
            S14Check(IssuerShares == shares + 1000 && !IssuerExecute(IssuerAction.Refinance, 1000, out _), "share count or cooldown");
            _settledBusinessDays += interval;
            GD.Print($"S14_ISSUE count={_issuer.Refinancings} day={_issuer.LastFinancing} shares={IssuerShares}");
        }
        var limits = IssuerAllowances(IssuerReadLedger());
        S14Check(limits.Dividend > 100_000 && IssuerExecute(IssuerAction.Dividend, 100_000, out _), "dividend surplus or execution");
        S14Check(IssuerExecute(IssuerAction.Buyback, 1000, out _) && IssuerShares == 142_000, "buyback execution");
        S14Pass(16, $"interval={interval} issues={_issuer.Refinancings} custom IPO=27%; dividend=100000 buyback=1000");
    }
}

public partial class GameManager
{
    private static IndustryHardwareProduct S14Product(int id, IndustryHardwareBlueprint board, int month) => new() {
        Id = id, Name = "S14 board " + id, LaunchMonth = month, Blueprint = board, TechRestorationGrade = .8
    };

    private void S14Hardware()
    {
        _res.Money = 2_000_000;
        var product = S14Product(1, new() { Form = IndustryDevice.Home, Price = 100 }, GameMonth);
        Hardware.Products.Add(product);
        var editor = new VBoxContainer();
        AddChild(editor);
        HwPrice(editor, product.Blueprint.Price, value => product.Blueprint.Price = value);
        editor.FindChildren("*", "SpinBox", true, false).OfType<SpinBox>().Single().Value = 8000;
        HwStockTarget(editor, product);
        editor.FindChildren("*", "SpinBox", true, false).OfType<SpinBox>().Last().Value = 137;
        var restored = JsonSerializer.Deserialize<IndustryHardwareProduct>(JsonSerializer.Serialize(product));
        S14Check(restored.Blueprint.Price == 8000 && restored.StockTarget == 137 &&
            editor.FindChildren("*", "HSlider", true, false).OfType<HSlider>().Single().Value == 8000, "precise inputs not persisted");
        S14Pass(17, $"price={restored.Blueprint.Price} stock={restored.StockTarget}");
        var vendors = RegionalFoundries();
        S14Check(vendors.Length >= 2, "no pair of foundries");
        var first = vendors[0]; var second = vendors[1];
        S14Check(SignFoundryCommitment(product, first, 10, 6, null), "first foundry signing");
        S14Check(SignFoundryCommitment(product, second, second.MonthlyUnits, 6, null), "second foundry signing");
        int start = GameMonth + 1;
        S14Check(FoundryCommittedUnits(first.Id, start, start + 6) == 10 &&
            FoundryCommittedUnits(second.Id, start, start + 6) == second.MonthlyUnits, "capacity shared across foundries");
        Engineering.FoundryCommitments.Add(new() { Foundry = first.Id, Start = start + 6, End = start + 12, Units = 15 });
        S14Check(FoundryCommittedUnits(first.Id, start, start + 12) == 15, "disjoint bookings were added");
        S14Check(!SignFoundryCommitment(product, first, first.MonthlyUnits - 14, 12, null) &&
            SignFoundryCommitment(product, first, first.MonthlyUnits - 15, 12, null), "peak blocking or available capacity off by one");
        var line = new IndustryHardwareLine();
        Hardware.Lines.Add(line);
        S14Check(InvestInLine(line, IndustryHardwareFactory.LinePrice(0, 1)), "ownership and base equipment");
        int oldCapacity = line.Capacity;
        double cash = _res.Money, investment = LineExpansionPrice(line);
        double basis = Kernel.Finance.Assets.Where(a => a.Owner == line.CapitalId).Sum(a => a.Cost);
        S14Check(ExpandHardwareLine(line) && line.Capacity > oldCapacity && Hardware.Lines.Count == 1 &&
            Math.Abs(Kernel.Finance.Assets.Where(a => a.Owner == line.CapitalId).Sum(a => a.Cost) - basis - investment) < .2, "paid expansion did not extend owned line");
        S14Near(cash - _res.Money, investment, .2, "expansion debit");
        S14Check(JsonSerializer.Deserialize<IndustryHardwareLine>(JsonSerializer.Serialize(line)).Capacity == line.Capacity, "expansion not persisted");
        S14Pass(18, $"{first.Id}=10 {second.Id}={second.MonthlyUnits} disjoint peak=15 capacity={oldCapacity}->{line.Capacity} debit={investment:F2}");

        var firstDeal = Engineering.FoundryCommitments[0];
        decimal locked = firstDeal.LockedUnitPrice;
        var history = Industry.Economy;
        history.Published = history.Published with { Next = history.Published.Next with {
            Incidents = [new(EconomyArea(HomeRegion), EconomyIncidentKind.Tariff, start - 1, start + 3, .20m)]
        } };
        Engineering.FoundryCommitments.RemoveRange(1, Engineering.FoundryCommitments.Count - 1);
        int units = 5;
        GameMonth = start;
        decimal invoice = F21FoundryUnit(first.Region, locked, firstDeal.ForeignUnit, start) * units;
        var (duty, freight) = FoundryLanding(HomeRegion, first.Region, invoice, product.Blueprint, true);
        var (portFee, _) = FoundryPort(product, first, start);
        decimal vat = F21InputVat(HomeRegion, first.Region, invoice, duty);
        double due = (double)(invoice * (1 - firstDeal.PrepaidShare) + duty + freight + portFee + vat);
        var delivery = FillFoundryCommitments(product, start, units);
        S14Check(delivery.Units == units && firstDeal.Used == units, "locked lot delivery");
        S14Near(delivery.Cost, due, .01, "paid a different price for the locked wafer");
        var released = S14Work("Price fixture", 0);
        var preview = _devMgr.PreviewReleasePriceChange(released, GameReleasePriceChange.SetDiscount(.25, 3));
        S14Check(preview != null && _devMgr.ApplyReleasePriceChange(released, preview), "released work rejected its promotion");
        var pricing = _devMgr.GetReleasePricing(released);
        S14Check(pricing.Current.SalePrice == 40 && pricing.NextSettlement.SalePrice == 30 &&
            pricing.NextSettlementMonth == GameMonth + 1 && pricing.NextSettlement.DiscountMonthsRemaining == 3,
            "promotion did not change the next settlement or rewrote the current price");
        S14Pass(13, $"6-month chip lock={locked:F2} units={delivery.Units} settled={delivery.Cost:F2} duty={duty:F2} work=40->30; interest: bank.log");

        product.ShippedUnits = 1;
        S14Check(HardwareFormReady(IndustryDevice.Handheld) && HardwareSource(new() { Form = IndustryDevice.Handheld, Architecture = 2 }) == product,
            "handheld must accept a shipped platform with another core");
        // Isolate the design validation from the years of research needed to qualify these parts.
        IndustryTech.FoundingWallCount = Math.Max(1, IndustryTech.FoundingWallCount);
        ProjectIndustryFoundingWalls(WorldTechnology, IndustryTech);
        IndustryTech.ProcessMaturity = 80;
        GameMonth = product.LaunchMonth + 24;
        product.Blueprint = product.Blueprint with { Architecture = 2, Memory = 1, Process = 1 };
        var slim = product.Blueprint with { Slim = true, Memory = 2, Process = 3 };
        var slimQuote = HardwareQuote(slim, HardwareEfficiency(slim), false);
        string error = HardwareDesignError(slim, slimQuote, product);
        S14Check(error.Length == 0, $"slim with upgraded memory rejected by design validation: {error}");
        var otherCore = slim with { Architecture = 1, Memory = 1 };
        S14Check(HardwareDesignError(otherCore, HardwareQuote(otherCore, HardwareEfficiency(otherCore), true), product) == "locked.slim",
            "slim accepted a different core");
        S14Pass(19, $"handheld source from another core; slim memory 1->2, process 1->3, design validated, BOM={slimQuote.UnitBom:F2}");
        editor.QueueFree();
    }

    private GameProject S14Work(string name, int month)
    {
        var project = new GameProject { Name = name, IsReleased = true, OriginalReleaseMonth = month,
            IPName = name, PriceModel = PriceModel.BuyToPlay, SuggestedPrice = 40 };
        _devMgr.Projects.Add(project);
        return project;
    }

    private void S14Renew()
    {
        int due = IndustryTechnologyState.ContractMonths(true) + 1;
        while (GameMonth < due - 1) {
            int last = GameMonth; OnMonthEnd(); S14Check(GameMonth == last + 1, $"fixture close {last + 1} failed");
        }
        var peer = MarketRivals.Firms.First(f => IndependentRival(f) && RivalStudio(f.Name) is {} s && CanOfferRivalTechnology(s));
        var buyer = RivalStudio(peer.Name);
        var tech = new IndustryTechContract(1, true, due - IndustryTechnologyState.ContractMonths(true), 1, peer.Name, 1);
        IndustryTech.License = tech;
        Industry.RenewGenerationLicense = false;
        GameMonth = due;
        S14Check(GenerationLicenseDueForRenewal() == null, "disabled generation contract queued renewal");
        var copy = JsonSerializer.Deserialize<IndustryTechnologyState>(JsonSerializer.Serialize(IndustryTech));
        double paid = 0;
        copy.AdvanceMonth(due, _ => false, (_, fee) => { paid += fee; return 1; }, _ => {});
        S14Check(copy.License == null && paid == 0, "disabled generation license failed to expire or wrong last invoice");
        GameMonth--;
        Industry.RenewGenerationLicense = true;
        var region = DipPair(RivalPlayer, peer.Name, true);
        region.UpperBuys.Dependency = .5;
        region.DiscountUntil = due;
        region.RenewDiscount = true;
        var peer2 = MarketRivals.Firms.First(f => f != peer && IndependentRival(f) && RivalStudio(f.Name) is {} s && CanOfferRivalTechnology(s));
        var disabled = DipPair(RivalPlayer, peer2.Name, true);
        disabled.UpperBuys.Dependency = .5;
        disabled.DiscountUntil = due;
        disabled.RenewDiscount = false;
        var open = S14Work("Catalogue on", 1);
        var shut = S14Work("Catalogue off", 1);
        open.DesktopId = "s14-catalogue-on";
        shut.DesktopId = "s14-catalogue-off";
        int signedMonth = due - CatalogueLicense.Term;
        open.CatalogueLicenses = [new("port", signedMonth, 50, due - 1)];
        shut.CatalogueLicenses = [new("port", signedMonth, 70, due - 1, false)];
        var oldCatalogue = JsonNode.Parse(JsonSerializer.Serialize(open.CatalogueLicenses[0])).AsObject();
        oldCatalogue.Remove(nameof(CatalogueLicense.AutoRenew));
        var oldTrade = JsonNode.Parse(JsonSerializer.Serialize(region)).AsObject();
        oldTrade.Remove(nameof(CompetitorRelation.RenewDiscount));
        var savedCampaign = JsonNode.Parse(CampusPersistence.WriteCampaign(Industry)).AsObject();
        savedCampaign.Remove(nameof(IndustryCampaignData.RenewGenerationLicense));
        var oldCampaign = CampusPersistence.ReadCampaign(JsonSerializer.SerializeToElement(savedCampaign));
        S14Check(oldCampaign.RenewGenerationLicense && oldCatalogue.Deserialize<CatalogueLicense>().AutoRenew &&
            oldTrade.Deserialize<CompetitorRelation>().RenewDiscount &&
            !JsonSerializer.Deserialize<CatalogueLicense>(JsonSerializer.Serialize(shut.CatalogueLicenses.Single())).AutoRenew &&
            !JsonSerializer.Deserialize<CompetitorRelation>(JsonSerializer.Serialize(disabled)).RenewDiscount,
            "renewal defaults or explicitly disabled terms did not survive serialization");
        const int negotiatedMonthlyFee = 20;
        IndustryTech.GenerationLicenses = [tech with { Generation = 2, StartedMonth = due - 12,
            TermMonths = 12, MonthlyFee = negotiatedMonthlyFee, BuyerCompanyId = CompetitorCompanyId(peer.Name) }];
        var negotiatedOff = JsonSerializer.Deserialize<IndustryTechnologyState>(JsonSerializer.Serialize(IndustryTech));
        double lastInvoice = 0;
        negotiatedOff.AdvanceMonth(due, _ => false, (_, fee) => { lastInvoice += fee; return 1; }, _ => {});
        S14Check(negotiatedOff.GenerationLicenses.Count == 0 && lastInvoice == negotiatedMonthlyFee,
            "opt-out must still pay the final invoice and expire the negotiated contract");
        OnMonthEnd();
        int royalty = IndustryTechnologyState.Royalty(tech.Generation, tech.Frontier);
        var captured = _res.Cashbook.LastOrDefault(r => r.Category == "engine_license" && r.Detail == buyer.Name && r.Amount == royalty);
        S14Check(GameMonth == due && IndustryTech.License is { StartedMonth: var began } && began == due - 1 && captured != null,
            "generation renewal failed at monthly close");
        S14Check(captured.AccountingMonth == due - 1 && KernelLastStatement?.Month == due,
            $"renewal must enter calendar month index {due - 1} and service close {due}; receipt index {captured.AccountingMonth}");
        S14Check(open.CatalogueLicenses.Single().Signed == due && shut.CatalogueLicenses.Single().Signed == signedMonth &&
            shut.CatalogueLicenses.Single().PaidThrough == due, "catalogue switches at expiry");
        S14Check(region.DiscountUntil == due + (int)DipRule("supplyMonths") && disabled.DiscountUntil <= due && DipRate(peer.Name) < 1 && DipRate(peer2.Name) == 1,
            "discount switches at expiry");
        int catalogueRoyalty = open.CatalogueLicenses.Single().MonthlyRoyalty;
        S14Check(IndustryTech.GenerationLicenses.Single().StartedMonth == due && _res.Cashbook.Count(r => r.Category == "engine_license" &&
            r.Detail == buyer.Name && r.AccountingMonth == due - 1 && r.Amount == negotiatedMonthlyFee) == 1,
            "negotiated renewal missed the final invoice or double billed the buyer");
        OnMonthEnd();
        S14Check(_res.Cashbook.Count(r => r.Category == "engine_license" && r.Detail == buyer.Name && r.AccountingMonth == due &&
            r.Amount == negotiatedMonthlyFee) == 1, "the first invoice of the new negotiated term was not charged");
        S14Check(_res.Cashbook.Any(r => r.Category == "publishing_royalty" && r.Detail == open.Name && r.AccountingMonth == due && r.Amount == catalogueRoyalty) &&
            !_res.Cashbook.Any(r => r.Category == "publishing_royalty" && r.Detail == shut.Name && r.AccountingMonth == due), "new term royalty not posted correctly");
        S14Pass(21, $"month={due} technology={royalty} ledger={captured.AccountingMonth} catalogue={catalogueRoyalty} next month={due + 1} discount until={region.DiscountUntil} negotiated={negotiatedMonthlyFee} per close; off and missing fields covered");
    }

    private void S14Rivals()
    {
        _res.Money = 1_000_000;
        var body = new VBoxContainer(); AddChild(body);
        BuildRivalComparison(body);
        var grid = body.FindChild("ComparisonTable", true, false) as GridContainer;
        S14Check(grid != null && grid.GetChildCount() == 20, "expected three rivals and the four metrics");
        var checks = grid.GetChildren().OfType<CheckBox>().ToArray();
        foreach (var check in checks) check.ButtonPressed = true;
        var button = body.FindChild("ComparePatentSuit", true, false) as Button;
        var preview = body.FindChild("CompareCostPreview", true, false) as Label;
        var result = body.FindChild("CompareResult", true, false) as Label;
        S14Check(checks.Length == 3 && button is { Disabled: false } && preview != null && result != null, "batch action unavailable");
        var firms = checks.Select(c => c.Text).ToArray();
        var quotes = firms.Select(name => { var (frame, peer) = PlayerDiplomacySuit(name); return Empire.QuotePatentSuit(frame, peer, false).TotalDue; }).ToArray();
        double total = quotes.Sum();
        for (int i = 0; i < firms.Length; i++) S14Check(preview.Text.Contains($"{firms[i]} · ¥{quotes[i]:N2}"), "missing row quote");
        S14Check(preview.Text.Contains($"¥{total:N2}"), "missing batch quote");
        double opening = _res.Money;
        button.EmitSignal(Button.SignalName.Pressed);
        S14Check(firms.All(name => result.Text.Contains("✓ " + name) && Empire.Cases.Any(c => c.Target == name)), "three firms must receive the same action");
        S14Near(opening - _res.Money, total, .2, "batch receipts differ from quote");
        S14Check(result.Text.Contains($"¥{total:N2}"), "missing total paid");
        S14Pass(22, $"rows={firms.Length} amounts={string.Join(",", quotes.Select(q => q.ToString("F2")))} total={total:F2}");
        body.QueueFree();
    }
}
