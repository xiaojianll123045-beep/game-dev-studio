using Godot;
using System;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

public partial class S13Probe : Node
{
    private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private GameManager game;
    private EmpireState state;
    private static object Call(object target, string name, params object[] args) =>
        (target as Type ?? target.GetType()).GetMethods(Flags).Single(m => m.Name == name && m.GetParameters().Length == args.Length)
            .Invoke(target is Type ? null : target, args);
    private static T Read<T>(object target, string name) => (T)target.GetType().GetProperty(name, Flags).GetValue(target);
    private static void Check(bool ok, string check)
    {
        if (!ok) throw new InvalidOperationException(check);
        GD.Print("CHECK " + check);
    }
    private async Task Wait(Func<bool> ready)
    {
        for (int frame = 0; frame < 1200 && !ready(); frame++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (!ready()) throw new TimeoutException("Career scene did not start");
    }
    private EmpireFrame Context() => (EmpireFrame)Call(game, "EmpireContext");
    private T[] Controls<T>() where T : Control => GetTree().Root.FindChildren("*", "", true, false).OfType<T>()
        .Where(node => !node.IsQueuedForDeletion() && node.IsVisibleInTree()).ToArray();
    private static void Pass(int item) => GD.Print($"S13 PASS {item}");

    private void Divisions()
    {
        var f = Context();
        var first = state.Find(EmpireKind.Games);
        var estate = Read<IndustryCampaignData>(game, "Industry").Campus;
        f.HouseCampusDivision(first);
        Check(state.Found(f, EmpireKind.Games), "second Games division founded");
        var second = state.Divisions.Last();
        Check(first.Id != second.Id && estate.Floors.Any(x => x.Division == $"unit:{first.Id}") &&
            estate.Floors.Any(x => x.Division == $"unit:{second.Id}"), "two independent campus owners");
        first.Staff = 10;
        second.Staff = 20;
        second.Knowledge = .7;
        Check(state.InvestLab(f, second), "source lab bought");
        var inFlight = new EmpireRoute { Id = ++state.Serial, Difficulty = 1, Progress = .35 };
        second.Route = inFlight;
        Check(state.MergeDivisions(f, first, second), "same-type divisions merged");
        Check(first.Staff == 30 && first.Knowledge == .7 && first.Route == inFlight &&
            state.Assets.Any(a => a.DivisionId == first.Id) && estate.Floors.All(x => x.Division != $"unit:{second.Id}"),
            "employees, technology, project progress, laboratory and floors transferred");
        Check(state.Found(f, EmpireKind.Games), "replacement Games unit founded");
        var removed = state.Divisions.Last();
        Check(state.DisposeDivision(f, removed, false, EmpireTerms.Standard) &&
            estate.Floors.All(x => x.Division != $"unit:{removed.Id}") && estate.Floors.Any(x => x.Division == $"unit:{first.Id}"),
            "vacancy isolated by unit ID");
        foreach (var type in new[] { EmpireKind.Compiler, EmpireKind.AdvancedPackaging, EmpireKind.ArchitectureLab })
            Check(state.Found(f, type), "founded " + type);
        Pass(1);
    }

    private void Delegation()
    {
        var f = Context();
        if (state.Divisions.Count < 3) foreach (var type in new[] { EmpireKind.Engine, EmpireKind.Hardware }) state.Found(f, type);
        var units = state.Divisions.Take(3).ToArray();
        units[0].Staff = 10000;
        Check(units.All(d => state.IsDelegated(f, d)), "10,000 staff defaults to delegation");
        foreach (var d in units) Check(state.SetDelegation(f, d) && !state.IsDelegated(f, d), "manual control unit " + d.Id);
        Check(units.All(d => !state.IsDelegated(Context(), d)), "three units remain manual");
        Pass(2);
    }

    private void HardwareDirection()
    {
        var f = Context();
        if (state.Find(EmpireKind.Hardware) == null) Check(state.Found(f, EmpireKind.Hardware), "hardware division founded");
        var d = state.Find(EmpireKind.Hardware);
        d.Auto = true;
        d.DelegatedRiskProduction = false;
        d.DelegatedNamePattern = "Pilot {year}-{sequence}";
        d.Success = 4;
        var hardware = Read<IndustryHardwareState>(game, "Hardware");
        game.GetNode<GameDevManager>("GameDevManager").CompletedProjects.Add(new GameProject { IsReleased = true, Revenue = 1000 });
        hardware.Draft = new() { Form = IndustryDevice.Arcade, Price = 399, RiskProduction = true, Slim = true };
        Check(state.IsDelegated(f, d), "hardware unit delegated");
        var oldDraft = hardware.Draft;
        var oldName = hardware.DraftName;
        int before = hardware.Products.Count;
        var planned = oldDraft with { RiskProduction = false, Slim = false, Vf = 1 };
        var quote = Call(game, "HardwareQuote", planned, Call(game, "HardwareEfficiency", planned), false);
        var error = Call(game, "HardwareDesignError", planned, quote, null);
        Check((bool)Call(game, "DispatchEmpireDelivery", f, d), "delegated hardware commissioned, design validation=" + error);
        var product = hardware.Products.Last();
        Check(hardware.Products.Count == before + 1 && !product.Blueprint.RiskProduction && !product.Blueprint.Slim &&
            product.Name == $"Pilot {f.Year}-4" && hardware.Draft == oldDraft && hardware.DraftName == oldName,
            "product honors direction/name and preserves studio draft");
        Pass(3);
    }

    private void Listing()
    {
        var dev = game.GetNode<GameDevManager>("GameDevManager");
        var rejected = new IssuerCovenant(0, .30);
        var accepted = new IssuerCovenant(0, .05);
        var cash = game.ResMgr.Money;
        var refused = new object[] { null, IssuerBook.Size.Standard, 25m, rejected };
        Check(!(bool)Call(game, "IssuerApply", refused) && game.ResMgr.Money == cash &&
            refused[0]?.ToString().Contains("10") == true, "investors counter at 10% before audit payment");
        var book = (IssuerBook)typeof(GameManager).GetField("_issuer", Flags).GetValue(game);
        game.GameMonth = 24;
        var clock = (StudioCalendar)typeof(GameManager).GetField("_calendar", Flags).GetValue(game);
        typeof(GameManager).GetField("_settledBusinessDays", Flags).SetValue(game, clock.Start(24));
        var completed = dev.CompletedProjects;
        completed.Add(new GameProject { IsReleased = true, Revenue = 1000 });
        completed.Add(new GameProject { IsReleased = true, Revenue = 1000 });
        var issuerMonth = Read<int>(game, "IssuerMonth");
        dev.MonthlyProfitLog.Clear();
        for (int i = 0; i < 12; i++) dev.MonthlyProfitLog.Add((issuerMonth-i, 100_000_000, 20_000_000));
        var application = new object[] { null, IssuerBook.Size.Standard, 25m, accepted };
        Check((bool)Call(game, "IssuerApply", application), "filed negotiated 5% covenant: " + application[0]);
        Call(game, "IssuerReview", Call(game, "IssuerReadLedger"));
        Call(game, "IssuerReview", Call(game, "IssuerReadLedger"));
        Check(dev.IsListed && book.Charter == accepted, "negotiated terms recorded in IPO charter");
        Check(game.SetLeadershipAxes(IndustryDepartment.Production, 0, .05, false), "legacy leadership saves 5% and low rigor");
        var f = Context();
        var division = state.Find(EmpireKind.Games);
        Check(state.Policy(f, division, 0, .05), "division accepts 5% covenant");
        for (int quarter = 1; quarter <= 2; quarter++) {
            game.GameMonth += 3;
            Call(game, "TickGovernanceBoard");
            Check(game.StudioExplorationQuota(IndustryDepartment.Production) == .05 && state.EffectiveQuota(Context(), division) == .05,
                $"5% retained after quarterly review {quarter}");
        }
        var rules = EmpireAntitrustRules.Config.Value;
        f = Context();
        var markets = Read<IndustryRivalsData>(game, "MarketRivals");
        markets.PerformanceShare = markets.ValueShare = Math.Min(1, rules.Threshold + .10);
        f = Context();
        state.Antitrust = 0;
        Call(state, "AntitrustMonth", f);
        Check(state.AntitrustDeadline == f.Month + rules.ComplianceMonths && state.History.Last().Code == "antitrust_order", "market share triggered legal compliance order");
        f.Month = state.AntitrustDeadline;
        Call(state, "AntitrustMonth", f);
        Check(state.AntitrustDeadline < 0 && state.InjunctionBar && state.PoolUntil == f.Month + rules.ReviewMonths &&
            Read<IndustryCampaignData>(game, "Industry").Commerce.Platform == "open" && state.Licenses.Count > 0,
            "expired order opens licenses and platform access");
        Pass(4);
    }

    private void Counsel()
    {
        var f = Context();
        var peer = f.Opponents.First(o => !o.Npe);
        var quote = state.QuotePatentSuit(f, peer, false);
        Check(!state.Has(EmpireKind.Legal) && quote.Eligible && quote.OutsideCounsel && quote.Fee > 0, "outside counsel offered without Legal division");
        game.ShowEmpireDesk("legal");
        Check(Controls<Button>().Any(b => b.Text.Contains(Loc.Tr("world_economy.legal.outside")) && b.Text.Contains(quote.Fee.ToString("N0"))), "legal UI displays outside counsel fee");
        Check(state.FileSuit(f, peer, false) && state.Cases.Last().OutsideCounsel == true, "outside firm files suit");
        Pass(5);
    }

    private async Task Divestiture()
    {
        var f = Context();
        Check(state.Found(f, EmpireKind.Games), "sale unit founded");
        var unit = state.Divisions.Last();
        unit.Knowledge = .8;
        var offers = f.DivestitureOffers(unit);
        Check(offers.Select(o => o.Buyer).Distinct().Count() >= 2, "two or more independently quoted buyers");
        var best = offers.MaxBy(o => o.Amount);
        game.ShowEmpireDesk("org");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var unitTab = Controls<Button>().Single(b => b.HasMeta("division_id") && b.GetMeta("division_id").AsInt32() == unit.Id);
        unitTab.EmitSignal(Button.SignalName.Pressed);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var rows = Controls<HFlowContainer>().Where(r => r.HasMeta("sale_buyer")).ToArray();
        Check(rows.Length == offers.Length, $"division desk renders all buyer quotes ({rows.Length}/{offers.Length}) " +
            string.Join(" / ", Controls<Button>().Select(b => b.Text).Where(t => t.Contains("#") || t.Contains("Sell"))));
        var row = rows.Single(r => r.GetMeta("sale_buyer").AsString() == best.Buyer);
        var amount = row.GetChildren().OfType<SpinBox>().Single();
        amount.Value = best.Amount + 13;
        row.GetChildren().OfType<Button>().Last().EmitSignal(Button.SignalName.Pressed);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var armed = Controls<HFlowContainer>().Single(r => r.HasMeta("sale_buyer") && r.GetMeta("sale_buyer").AsString() == best.Buyer)
            .GetChildren().OfType<Button>().Last();
        Check(armed.GetParent().GetChildren().OfType<SpinBox>().Single().Value == best.Amount + 13, "counteroffer draft survives confirmation redraw");
        armed.EmitSignal(Button.SignalName.Pressed);
        Check(unit.CounterofferUsed && unit.AcceptedCounteroffer?.Amount == best.Amount + 13 &&
            !(bool)Call(game, "CounterEmpireOffer", f, unit, best.Buyer, best.Amount + 20), "AI accepted one counteroffer and refused a second");
        var buyer = (AIStudio)Call(game, "RivalStudio", best.Buyer);
        var buyerBefore = buyer.Wallet;
        var playerBefore = decimal.Parse(game.ResMgr.ExactCash ?? game.ResMgr.Money.ToString("R", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        Check(state.DisposeDivision(Context(), unit, true, EmpireTerms.Standard, unit.AcceptedCounteroffer), "sale closes with selected buyer");
        var buyerDelta = buyer.Wallet.ChangeFrom(buyerBefore);
        var playerDelta = decimal.Parse(game.ResMgr.ExactCash, CultureInfo.InvariantCulture) - playerBefore;
        Check(playerDelta == -buyerDelta && playerDelta == (decimal)(best.Amount + 13), $"cash synchronized player={playerDelta} buyer={buyerDelta}");
        Pass(6);
    }

    private void LegalEras()
    {
        var f = Context();
        var peer = f.Opponents.First(o => !o.Npe);
        f.Year = 1960;
        double old = state.QuotePatentSuit(f, peer, false).Fee;
        f.Year = 2020;
        double recent = state.QuotePatentSuit(f, peer, false).Fee;
        f.LegalRegion = f.LegalRegion == "NA" ? "EA" : "NA";
        double other = state.QuotePatentSuit(f, peer, false).Fee;
        Check(old != recent && recent != other, $"same company legal fees 1960={old:F2} 2020={recent:F2} other region={other:F2}");
        Pass(7);
    }

    public override async void _Ready()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        try {
            var tree = GetTree();
            tree.NodeAdded += n => { if (n is GameManager manager) manager.Paused = true; };
            Loc.Init();
            Loc.SetLang(1);
            GlobalSettings.MusicEnabled = false;
            var local = ProjectSettings.GlobalizePath("user://");
            Check(System.IO.Path.GetFullPath(local).StartsWith(OS.GetEnvironment("S13_PROFILE"), StringComparison.OrdinalIgnoreCase), "isolated profile");
            game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.SetIndustryReplaySeed(198001);
            game.SetCareerOpening(1990, "NA", "250000000");
            game.Founder.HasCreated = true;
            game.Founder.CompanyName = "S13 Acceptance Studio";
            game.Paused = true;
            tree.Root.AddChild(game);
            tree.CurrentScene = game;
            await Wait(() => game.HasStudioClock && game.UiLayer != null && game.Engines.Count > 0);
            game.SetProcess(false);
            game.Paused = true;
            Loc.SetLang(1);
            GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
            game.CloseAll();
            Call(game, "RegisterOpeningMarketRivals");
            state = Read<IndustryCampaignData>(game, "Industry").Empire;
            int item = int.Parse(OS.GetEnvironment("S13_CASE"));
            switch (item) {
                case 1: Divisions(); break;
                case 2: Delegation(); break;
                case 3: HardwareDirection(); break;
                case 4: Listing(); break;
                case 5: Counsel(); break;
                case 6: await Divestiture(); break;
                case 7: LegalEras(); break;
                case 8: Taxes(); break;
                default: throw new ArgumentOutOfRangeException(nameof(item));
            }
            SoundManager.QuitWithAudio(game);
        }
        catch (Exception error) { GD.PrintErr("S13 FAIL " + error); GetTree().Quit(1); }
    }

    private void Taxes()
    {
        int month = game.GameMonth + 1;
        while ((month - 1) % 12 != 0) month++;
        var world = Read<IndustryCampaignData>(game, "Industry");
        var finance = world.Kernel.Finance;
        var amount = 1_000_000d;
        var studio = ((CompetitorAI)typeof(GameManager).GetField("_competitor", Flags).GetValue(game)).OperatingStudios.First();
        var region = Read<string>(game, "HomeRegion");
        for (int period = 0; period < 4; period++) {
            game.GameMonth = month + period;
            world.Kernel.Month = game.GameMonth - 1;
            finance.Pending = new();
            if (period == 0 || period == 2 || period == 3) {
                game.ResMgr.EarnMoney((float)amount, "software");
                studio.OpenOperatingBooks(game.GameMonth);
                studio.PostCash(amount, StudioCashKind.Sale, "s13-sales");
            } else {
                Check(game.ResMgr.SpendMoney(1_500_000, "salary"), "loss expense posted");
                studio.PostCash(-1_500_000, StudioCashKind.Payroll, "s13-wages");
            }
            decimal customs = 0;
            if (period == 0) {
                var product = new IndustryHardwareProduct { Id = 99, Name = "S13 import",
                    Blueprint = new() { Form = IndustryDevice.Arcade, Price = 399, Bid = IndustryBid.Economy } };
                var foundry = (RegionalFoundry)Call(game, "SpotFoundry", product.Blueprint.Bid);
                Check(foundry.Region != region && (decimal)Call(game, "FoundryImportDuty", region, 10_000m) == 0,
                    "domestic chip invoices exempt and spot supplier is cross-region");
                var quote = (IndustryHardwareQuote)Call(game, "HardwareQuote", product.Blueprint, 1d, false);
                var purchase = ((int Units, double Cost))Call(game, "FillSpotFoundry", product, game.GameMonth, 10, quote.Foundry);
                customs = state.PendingCustomsDuty;
                Check(purchase.Units == 10 && customs > 0 && purchase.Cost > (double)customs, $"paid actual spot order, units={purchase.Units} duty={customs}");
            }
            Call(game, "CloseStudioCorporateTaxes");
            var cash = game.ResMgr.Money;
            Call(game, "CloseCapitalBooks");
            var row = finance.Statements.Last();
            Check(row.Month == game.GameMonth && row.Closing == game.ResMgr.Money && finance.Pending.Payments == 0,
                "settlement posted to same finance close " + row.Month);
            Check(row.CustomsDuty == customs, "customs amount in same period statement " + row.CustomsDuty);
            var ai = studio.FinanceBook.Months.Find(x => x.Month == game.GameMonth);
            if (period == 0) Check(row.IncomeTax == row.IncomeTaxPaid && row.IncomeTaxPaid > 0 && row.Closing < cash && ai.IncomeTaxPaid > 0, "profitable player and AI pay tax");
            if (period == 1 || period == 2) Check(row.IncomeTaxPaid == 0 && ai.IncomeTaxPaid == 0 && row.Closing == cash, "loss and subsequent offset profit leave cash unchanged");
            if (period == 3) Check(row.IncomeTaxPaid > 0 && ai.IncomeTaxPaid > 0 && row.IncomeTaxPaid < row.IncomeTax, "profit after loss offset pays only unapplied balance");
            if (period == 0) {
                state.LastMonth = game.GameMonth - 1;
                Check(state.Close(Context()) && state.Books.Last().CustomsDuty == customs && state.Books.Last().IncomeTaxPaid == row.IncomeTaxPaid, "Empire books agree with kernel cash statement");
                Check(((string)Call(game, "CapitalReportText")).Contains(Loc.Tr("world_economy.tax.customs")), "office finance report shows landed duty");
                game.ShowEmpireDesk("world");
                Check(Controls<Label>().Any(l => l.Text.Contains(Loc.Tr("world_economy.tax.income")) && l.Text.Contains(Loc.Tr("world_economy.tax.customs"))), "finance desk displays both tax lines");
            }
        }
        Pass(8);
    }
}
