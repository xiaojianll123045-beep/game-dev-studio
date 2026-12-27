using Godot;
using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;

public partial class DiplomacyCareer : Node
{
    public override async void _Ready() {
        try {
            GlobalSettings.EnsureLoaded(); GlobalSettings.NewGame=true; GlobalSettings.LoadGame=false;
            GlobalSettings.TutorialCompleted=true;GlobalSettings.WindowGuidesEnabled=GlobalSettings.ReportPopupsEnabled=GlobalSettings.AutoSaveEnabled=false;
            GD.Seed(198001); var g=GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            g.EnableIndustryHeadless();g.SetIndustryReplaySeed(198001);g.Founder.HasCreated=true;g.Paused=true;
            await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().Root.AddChild(g);GetTree().CurrentScene=g;
            for(int i=0;i<180 && g.Engines.Count==0;i++) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            g.Paused = true;
            bool patentOnly = OS.GetCmdlineUserArgs().Contains("--patent-only");
            g.DiplomacyCareerChecks(patentOnly);
            GD.Print(patentOnly ? "DIPLOMACY PATENT PASS" : "DIPLOMACY PASS");
            GetTree().Quit();
        } catch(Exception ex) { GD.PushError(ex.ToString());GetTree().Quit(1); }
    }
}

public partial class GameManager
{
    private static void DipCheck(bool ok,string why) { if(!ok) throw new Exception(why); }
    private static void ChooseDipItem(OptionButton picker, int index)
    {
        picker.Select(index);
        picker.EmitSignal(OptionButton.SignalName.ItemSelected, (long)index);
    }

    private static byte[] SavedDipBytes(string path)
    {
        using var save = JsonDocument.Parse(Godot.FileAccess.GetFileAsBytes(path));
        return System.Text.Encoding.UTF8.GetBytes(save.RootElement.GetProperty("industryCampaign").GetProperty("Diplomacy").GetRawText());
    }

    private void CheckDiplomacyBrowsing(bool unlocked, string path)
    {
        var dip = Industry.Diplomacy;
        DipCheck(dip.Actors[0] is { Id: 0, Name: RivalPlayer }, "player bound by campaign lifecycle");
        int opponents = dip.Actors.Count(a => a is { Id: > 0 });
        int empty = dip.Actors.Count(a => a is { Id: > 0 } && dip.Pair(0, dip.Slot(a.Name)) == null);
        DipCheck(opponents > 1 && (unlocked || empty > 0), $"fresh bilateral fixture: opponents={opponents}, empty={empty}");
        byte[] baseline = JsonSerializer.SerializeToUtf8Bytes(dip);
        DipCheck(SaveGame(path) && SavedDipBytes(path).SequenceEqual(baseline) && LoadGame(path), "establish on-disk browsing baseline");
        byte[] campaign = JsonSerializer.SerializeToUtf8Bytes(Industry);
        void Check(string step) {
            DipCheck(baseline.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(Industry.Diplomacy)), "bilateral write on " + step);
            DipCheck(campaign.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(Industry)), "campaign or replay write on " + step);
        }
        Check("reload");
        string world = IndustryWorldHash();
        Control body;
        if (unlocked) {
            if (_uiLayer == null) CreatePresentationLayers();
            ShowIndustryDesk("rivals");
            body = _openPanels.Peek();
        } else {
            var stack = new VBoxContainer();
            AddChild(stack);
            BuildIndustryRivals(stack);
            body = stack;
        }
        var chooser = (OptionButton)body.FindChild("CompetitorSection", true, false);
        Check("rivals page");
        ChooseDipItem(chooser, 3);
        Check("first diplomacy page");
        var picker = (OptionButton)body.FindChild("DiplomacyCompany", true, false);
        DipCheck(picker.ItemCount == opponents, "all roster entries visible");
        foreach (int i in Enumerable.Range(0, opponents).Concat(Enumerable.Range(0, opponents).Reverse())) {
            ChooseDipItem(picker, i);
            Check("diplomacy selection " + i);
        }
        ChooseDipItem(chooser, 1);
        Check("company directory opening");
        DipCheck(body.FindChild("CompetitorDirectoryView", true, false) is OptionButton { ItemCount: 4 }, "directory view selector");
        var directory = (OptionButton)body.FindChild("CompetitorDirectoryView", true, false);
        for (int view = 0; view < directory.ItemCount; view++) {
            ChooseDipItem(directory, view);
            Check("company directory view " + view);
        }
        var rosterNames = CompetitorPopulationCompanies().Select(c => PopulationDirectoryName(c, Founder.CompanyName)).ToArray();
        var firstCard = body.FindChild("CompetitorDirectoryCompanyCard", true, false);
        DipCheck(firstCard != null, "full directory has a company card");
        var cards = firstCard.GetParent();
        string[] VisibleCompanies() => cards.GetChildren().OfType<PanelContainer>()
            .Select(card => card.GetChild<VBoxContainer>(0).GetChild<VBoxContainer>(0).GetChild<Label>(0).Text).ToArray();
        var seen = new List<string>();
        int pageCount = (rosterNames.Length + CompetitorDirectoryPageSize - 1) / CompetitorDirectoryPageSize;
        for (int page = 0; page < pageCount; page++) {
            var visible = VisibleCompanies();
            DipCheck(visible.Length == Math.Min(CompetitorDirectoryPageSize, rosterNames.Length - seen.Count), "directory page size " + page);
            seen.AddRange(visible);
            var next = body.FindChild("CompetitorDirectoryNext", true, false) as Button;
            DipCheck(page + 1 < pageCount ? next is { Disabled: false } : next == null || next.Disabled, "directory next button " + page);
            if (page + 1 < pageCount) {
                next.EmitSignal(BaseButton.SignalName.Pressed);
                Check("directory next page " + (page + 1));
            }
        }
        DipCheck(seen.Order(StringComparer.Ordinal).SequenceEqual(rosterNames.Order(StringComparer.Ordinal)), "full directory shows the active roster exactly once");
        if (pageCount > 1) {
            var previous = (Button)body.FindChild("CompetitorDirectoryPrevious", true, false);
            DipCheck(previous is { Disabled: false }, "directory previous button");
            previous.EmitSignal(BaseButton.SignalName.Pressed);
            Check("directory previous page");
            DipCheck(VisibleCompanies().SequenceEqual(seen.Skip((pageCount - 2) * CompetitorDirectoryPageSize).Take(CompetitorDirectoryPageSize)), "previous page restores its cards");
        }
        var search = (LineEdit)body.FindChild("CompetitorDirectorySearch", true, false);
        string query = seen[^1];
        search.Text = query;
        search.EmitSignal(LineEdit.SignalName.TextChanged, query);
        Check("directory company search");
        DipCheck(VisibleCompanies().Order(StringComparer.Ordinal).SequenceEqual(rosterNames
            .Where(name => name.Contains(query, StringComparison.CurrentCultureIgnoreCase)).Order(StringComparer.Ordinal)), "directory searches the full roster");
        search.Text = "~dip-no-match~";
        search.EmitSignal(LineEdit.SignalName.TextChanged, search.Text);
        Check("directory empty search");
        DipCheck(VisibleCompanies().Length == 0, "directory empty search hides company cards");
        int companies = seen.Count;
        ChooseDipItem(chooser, 3);
        Check("return to diplomacy");
        DipCheck(IndustryWorldHash() == world, "replay world hash changed by browsing");
        if (unlocked) CloseManagementPanel((Panel)body);
        else { RemoveChild(body); body.Free(); }
        DipCheck(SaveGame(path) && baseline.SequenceEqual(SavedDipBytes(path)), "on-disk bytes after browsing");
        DipCheck(LoadGame(path), "reload after browsing");
        Check("reload after browsing");
        string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(baseline));
        GD.Print($"DIPLOMACY readonly month={GameMonth}, rivals={opponents}, selections={2*opponents}, empty={empty}, directory={companies}, bytes={baseline.Length}, sha256={hash}, campaign/replay identical");
    }

    private void CheckIndustrialExposure(string npe, string industrial)
    {
        var shell = PopulationCompany(npe);
        string id = CompetitorAI.IndustryStudioId(RivalStudio(npe));
        int month = GameMonth;
        int window = IntelConfig.Value.QuarterMonths;
        double threshold = DipRule("madThreshold");
        var observation = Intel.Register(shell.Id);
        var oldObserved = observation.MarketPatentRevenue;
        int oldMonth = observation.LastMonth;
        var book = EconomicHistory.Closed.Single(m => m.Month == month);
        var oldReceipts = book.Companies.GetValueOrDefault(id);
        double wallet = DipBalance(npe);
        var legacy = JsonSerializer.Deserialize<EconomicCompanyRevenue>(
            "{\"Id\":\"legacy-npe\",\"Name\":\"Legacy NPE\",\"Receipts\":85000}");
        DipCheck(legacy is { Receipts: 85000, EnjoinableReceipts: 0, NonOperatingReceipts: 0 }, "old receipt has no invented industrial split");
        var signed = JsonSerializer.Deserialize<CompetitorSuitTerms>(
            "{\"Counter\":false,\"Probability\":0.8,\"Damages\":650,\"Bond\":250}");
        DipCheck(signed is { FilingFee: null, Damages: 650, Bond: 250 }, "old signed terms retain the old fee path and exact amounts");
        DipCheck(shell.Tier == CompetitorTier.Specialist && EmbeddedPatentLab(shell), "NPE retains its specialist legal core and embedded lab");
        observation.LastMonth = month;
        try {
            book.Companies.Remove(id);
            DipCheck(DipOpponent(npe) is { Exposure: 0, WindowRevenue: 0 }, "no booked revenue yields zero exposure");
            book.Credit(id, npe, 85000); // Paid IP license.
            book.Credit(id, npe, 25000, operatingShare: 0); // Court recovery.
            var licensingOnly = EconomicHistory.PatentRevenue(id, month, window);
            observation.MarketPatentRevenue = licensingOnly;
            DipCheck(licensingOnly == new PatentRevenueWindow(85000, 0) &&
                DipOpponent(npe) is { Exposure: 0, WindowRevenue: 85000 } &&
                EstimateDiplomacyOpponent(industrial, npe) is { Exposure: 0, WindowRevenue: > 0 },
                "license-only specialist has nonzero operating revenue and zero product receipts in both views");
            book.Credit(id, npe, 14999, 1);
            DipCheck(DipOpponent(npe).Exposure < threshold, "just below the strict NPE exposure boundary");
            book.Credit(id, npe, 1, 1);
            DipCheck(DipOpponent(npe).Exposure == threshold, "0.15 equality, which is outside the strict NPE criterion");
            book.Credit(id, npe, 10000, 1);
            var mixed = DipOpponent(npe);
            DipCheck(mixed.Exposure > threshold && mixed.EnjoinableRevenue == 25000,
                "real exposure can exceed the threshold even with an NPE board identity");
            DipCheck(EstimateDiplomacyOpponent(industrial, npe).Exposure == 0,
                "unreleased accounting changes cannot update the observation");
            var mix = EconomicHistory.PatentRevenue(id, month, window);
            var roundTrip = JsonSerializer.Deserialize<EconomicCompanyRevenue>(JsonSerializer.Serialize(book.Companies[id]));
            DipCheck(roundTrip == book.Companies[id] && mix == new PatentRevenueWindow(110000, 25000), "receipt split and total survive round trip");
            observation.MarketPatentRevenue = mix;
            var observed = EstimateDiplomacyOpponent(industrial, npe);
            DipCheck(Math.Abs(observed.Exposure - mixed.Exposure) < 1e-12, "dated market observation uses the same attributed ratio");

            var industrialPeer = new EmpireOpponent(industrial, 1, 1, 900000) { EstimatedCash = 1000000 };
            var licensor = new EmpireOpponent(npe, 1, 0, 85000, true) { EstimatedCash = 1000000 };
            var attack = DipSuitQuote(licensor, industrialPeer, false);
            var reverse = DipSuitQuote(industrialPeer, licensor, false);
            var mad = DipSuitQuote(industrialPeer, industrialPeer, false);
            DipCheck(attack.CounterLethality == 0 && !attack.Counter && attack.Profit > DipRule("suitThreshold") &&
                reverse.CounterLethality == 1 && !reverse.Counter && reverse.Damages == 0 && reverse.Profit < 0 &&
                mad.Counter && mad.FilingFee == 35000, "asymmetric counter risk and bilateral MAD");
            DipCheck(IndustryPatentLaw.MutualDeterrence(threshold, 1, industrialPeer, threshold) &&
                !IndustryPatentLaw.MutualDeterrence(Math.BitDecrement(threshold), 1, industrialPeer, threshold),
                "the retaliation threshold includes exact equality");
            DipCheck(DipSuitQuote(licensor, industrialPeer, true).Bond == 1125000 &&
                DipSuitQuote(industrialPeer, licensor, true).Bond == 0 &&
                DipSuitQuote(industrialPeer, mixed with { EstimatedCash = 1000000 }, false).Damages > 0,
                "shared bond and damages formulas follow product evidence even for a mixed NPE");
            var frame = EmpireContext();
            var pureTarget = licensor with { Id = "QA license-only target" };
            frame.Opponents.Add(pureTarget);
            DipCheck(!Empire.FileSuit(frame, pureTarget, true), "player cannot file a zero-product injunction");
            DipCheck(DipBalance(npe) == wallet, "reading and quoting do not mutate the specialist wallet");
        } finally {
            observation.MarketPatentRevenue = oldObserved;
            observation.LastMonth = oldMonth;
            if (oldReceipts == null) book.Companies.Remove(id);
            else book.Companies[id] = oldReceipts;
        }
    }

    internal void DiplomacyCareerChecks(bool patentOnly = false) {
        static void SetFixtureCash(AIStudio firm, float target) => firm.PostCash((double)target - firm.Money, StudioCashKind.PaidIn, "diplomacy-test-capital");
        void Months(int n) {for(int i=0;i<n;i++) CloseIndustryHeadlessMonth();}
        void Reload(string file) {
            string path="user://"+file+".json";string before=JsonSerializer.Serialize(Diplomacy);
            DipCheck(SaveGame(path),"save "+file);DipCheck(LoadGame(path),"reload "+file);
            DipCheck(JsonSerializer.Serialize(Diplomacy)==before,"bilateral register changed on reload "+file);
        }
        Loc.SetLang(1);
        CheckSparseDiplomacyRegister();
        CheckDiplomacyBrowsing(false, "user://browse-opening.json");
        // A campaign saved before the diplomacy section existed must bind on load, before the first view.
        var oldSave = System.Text.Json.Nodes.JsonNode.Parse(Godot.FileAccess.GetFileAsBytes("user://browse-opening.json"));
        oldSave["industryCampaign"].AsObject().Remove("Diplomacy");
        SaveFileIO.WriteAtomic("user://pre-diplomacy.json", oldSave.ToJsonString());
        DipCheck(LoadGame("user://pre-diplomacy.json") && SavedDipBytes("user://browse-opening.json").SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(Industry.Diplomacy)), "bind old-save actors on load before first browse");
        GD.Print("DIPLOMACY legacy save without diplomacy: actors bound on load, identical to opening register");
        Months(1); _res.EarnMoney(12000000,"software");
        var firms=MarketRivals.Firms.Where(IndependentRival).OrderBy(f=>CompetitorCompanyId(f.Name)).ToArray();
        DipCheck(firms.Length>=3,"expected 3 independent rival firms, found "+firms.Length);
        foreach(var f in firms) SetFixtureCash(RivalStudio(f.Name), 3500000);
        var deviceMakers = firms.Where(PopulationDeviceMaker).ToArray();
        DipCheck(deviceMakers.Length >= 2, "MAD and standard fixtures need two independent device makers");
        var industrial = deviceMakers[0];
        string rival = industrial.Name, friend = deviceMakers[1].Name;
        // Admit a legal specialist with no prior relationships so the AI has one explicit target.
        const string npe = "Patent QA";
        var patentHolder = new AIStudio { Name = npe, Money = 500000, EmployeeCount = 2, Reputation = 40, FoundedMonth = GameMonth };
        _competitor.Studios.Add(patentHolder);
        int npeId = CompetitorCompanyId(npe);
        var patentCompany = AdmitPopulationCompany(npeId, npe, GameMonth, CompetitorTier.Specialist, "npe");
        DipCheck(BoardFor(npeId)?.Species == CompetitorSpecies.PURE_IP_NPE &&
            patentCompany.Divisions.Any(d => d.Kind == EmpireKind.Legal), "NPE species and legal specialist department");
        RefreshDiplomats();
        DipCheck(Diplomacy.Actors[0].Id == 0 && Diplomacy.Relations.Length == Diplomacy.PairCount &&
            Diplomacy.Relations.All(r => r != null) && DipPair(rival, npe) == null && !Diplomacy.Peers(npeId).Any(),
            "contiguous sparse relation view and no implicit relationships for a new actor");
        _devMgr.MonthlyProfitLog.RemoveAll(x=>x.month==GameMonth);_devMgr.MonthlyProfitLog.Add((GameMonth,900000,12000));
        Hardware.Products.Add(new(){Id=1,Name="QA Home",Blueprint=new(){Form=IndustryDevice.Home,Price=149},ShippedUnits=100,PlayerUnits=100,
            FirstSale=new(){Month=GameMonth,Players=100},LastSale=new(){Month=GameMonth,HardwareGross=900000}});
        Empire.Divisions.Add(new(){Kind=EmpireKind.Legal,Staff=110,PatentHistory=.65});
        industrial.LastOrders=10000;industrial.Price=150;industrial.Sdk=.95;
        // Frozen press and retail observations, separate from the target's internal books.
        foreach (int companyId in new[] { 0, CompetitorCompanyId(rival) }) {
            var disclosure = Intel.Register(companyId);
            disclosure.LastMonth = GameMonth;
            disclosure.MarketTurnover = 900000;
            disclosure.MarketPatentRevenue = new PatentRevenueWindow(900000, 900000);
            disclosure.Sales = 6000;
            Intel.Record(companyId, new("patent", "public-patent-1", GameMonth - 1, GameMonth));
            Intel.Record(companyId, new("patent", "public-patent-2", GameMonth, GameMonth));
        }
        var legalBook = EconomicHistory.Closed.Single(m => m.Month == GameMonth);
        legalBook.Credit(IndustryEconomicHistory.Player, Founder.CompanyName, 900000, 1);
        legalBook.Credit(CompetitorAI.IndustryStudioId(RivalStudio(rival)), rival, 900000, 1);
        CheckIndustrialExposure(npe, rival);
        var plaintiff = DipOpponent(rival);
        var mad = DipSuitQuote(plaintiff, EstimateDiplomacyOpponent(rival, RivalPlayer), false);
        var troll = DipSuitQuote(DipOpponent(npe), EstimateDiplomacyOpponent(npe, RivalPlayer), false);
        DipCheck(mad.Counter && mad.Profit <= DipRule("suitThreshold"), $"MAD EV {mad}");
        DipCheck(!troll.Counter && troll.Profit > DipRule("suitThreshold"), $"NPE EV {troll}");
        BoardFor(CompetitorCompanyId(rival)).Dna[3] = 1;
        DipPair(RivalPlayer, rival, true);
        var claim = DipPair(RivalPlayer, npe, true);
        float lawyer = patentHolder.Money;
        DipCheck(Industry.DiplomacyOrders == null, "opening fixture has no unsettled diplomacy orders");
        Industry.DiplomacyDecisionQuarter = -1;
        PlanIndustryDiplomacyOrders();
        var orders = Industry.DiplomacyOrders;
        var pleading = orders?.Suits.SingleOrDefault(o => o.Plaintiff == npeId);
        DipCheck(pleading is { Defendant: 0, Freeze: false, Terms.Counter: false } && pleading.Terms.Damages == troll.Damages &&
            orders.Suits.All(o => o.Plaintiff != CompetitorCompanyId(rival) || o.Defendant != 0), "NPE alone targets the player despite MAD");
        Industry.DiplomacyOrders = orders with { Coalitions = new(), Suits = new() { pleading }, Defend = false, Knight = null };
        ApplyIndustryDiplomacyOrders();
        DipCheck(claim.CaseUntil == 0 && patentHolder.Money == lawyer && Industry.DiplomacyOrders?.SignedMonth == GameMonth,
            "NPE planning and same-month opening leave the filing and cash pending");
        float cash = _res.Money, peer = RivalStudio(rival).Money;
        DipCheck(FileDiplomacySuit(RivalPlayer, rival, true, true), "player injunction filing");
        var suit = Empire.Cases.Single(c => c.Target == rival);
        DipCheck(suit.Mad && suit.Bond > 0 && cash - _res.Money >= suit.Bond && RivalStudio(rival).Money < peer, "escrow/counterclaim burn");
        GD.Print($"DIPLOMACY MAD_EV={mad.Profit:N0}, NPE_EV={troll.Profit:N0}, bond={suit.Bond:N0}, player_debit={cash-_res.Money:N0}, peer_debit={peer-RivalStudio(rival).Money:N0}");
        int signingMonth = GameMonth;
        Reload("npe-pending");
        DipCheck(Industry.DiplomacyOrders?.Suits.Single() == pleading, "NPE pleading terms survive save and reload");
        Months(1);
        claim = DipPair(RivalPlayer, npe);
        DipCheck(GameMonth == signingMonth + 1 && claim is { Counter: false } && claim.Plaintiff == npe &&
            claim.CaseUntil == GameMonth + 3 * DipRule("suitQuarters") && claim.Damages == pleading.Terms.Damages && RivalStudio(npe).Money < lawyer,
            "next-month NPE filing posts the signed claim and charges the plaintiff");
        GD.Print($"DIPLOMACY NPE signed month={signingMonth}, filed month={GameMonth}, damages={claim.Damages:N0}");
        Reload("mad");
        var reloadedClaim = DipPair(RivalPlayer, npe);
        double settlementDue = Math.Ceiling(reloadedClaim.Damages * DipRule("settlementShare"));
        decimal defendantCash = _res.AvailableForBank(decimal.MaxValue);
        var npeBefore = RivalStudio(npe).Wallet;
        DipCheck(SettleDiplomacyClaim(npe) && !SettleDiplomacyClaim(npe),
            $"named NPE settlement exactly once (cash={defendantCash}, collector={npeBefore}, due={settlementDue:R})");
        decimal debit = defendantCash - _res.AvailableForBank(decimal.MaxValue);
        decimal credit = RivalStudio(npe).Wallet.ChangeFrom(npeBefore);
        DipCheck(debit == (decimal)settlementDue && debit == credit, $"named NPE transfer: due={settlementDue}, paid={debit}, credit={credit}");
        GD.Print($"DIPLOMACY NPE settlement paid={debit:N0}, collector credit={credit:N0}");
        if (patentOnly) {
            Reload("npe-settled");
            DipCheck(defendantCash - _res.AvailableForBank(decimal.MaxValue) == debit &&
                RivalStudio(npe).Wallet.ChangeFrom(npeBefore) == credit && !SettleDiplomacyClaim(npe),
                "named NPE payment and closed claim persist after reload");
            return;
        }
        // Existing format vote, hardware generation and title queue. All purchase assertions use the production methods.
        var std=new IndustryFrontierStandard{Medium="disc",Sponsor=rival,Opened=GameMonth,Deadline=GameMonth+12};std.Partners[friend]=1;Crisis.Standards.Add(std);
        float a=_res.Money,b=RivalStudio(friend).Money;double trust=DipPair(RivalPlayer,friend)?.Trust ?? 0;
        DipCheck(NegotiateIndustryStandard(std,friend,"grant") && _res.Money==a-16000 && RivalStudio(friend).Money==b+16000 && DipPair(RivalPlayer,friend).Trust>trust && std.Support==1,"standard vote and grant");
        GD.Print($"DIPLOMACY standard payment={a-_res.Money:N0}, received={RivalStudio(friend).Money-b:N0}, support={std.Support}, trust={DipPair(RivalPlayer,friend).Trust:F2}");
        string publisherName=Industry.Population.Active.First(c=>c.Tier==CompetitorTier.Specialist && !DipNpe(c.Name) && PopulationPublishesGames(c.Name)).Name;
        var publisher=RivalStudio(publisherName);var work=new AIStudio.AIGameRelease{Name="QA Exclusive",Sales=24000,Score=83,ReleaseMonth=GameMonth+2,WorkSerial=++publisher.LastWorkSerial,EngineSlot=-1};
        int publisherId = CompetitorCompanyId(publisherName);
        string workId = CompetitorAI.GetRivalWorkId(publisher, work);
        _competitor.UpcomingReleases.Add((publisher,work,2));
        var timed=DistributionSignings(DistributionRights.Timed).Single(o=>o.Title==work.Name);
        var full=DistributionSignings(DistributionRights.Exclusive).Single(o=>o.Title==work.Name);
        var models=StudioPlatforms(publisher,GameMonth).ToArray();
        var larger=full.Platform with {Installed=full.Platform.Installed+50000};
        double largeAsk=DiplomacyAsk(publisher,work,larger,models.Select(m=>m==full.Platform?larger:m).ToArray(),false);
        DipCheck(largeAsk<full.Cost,"small installed base raises opportunity cost");
        DipCheck(timed.Cost>0 && Math.Abs(timed.Cost-.6*full.Cost)<=1,"timed discount");a=_res.Money;b=publisher.Money;
        Reload("unsigned-title");
        publisher=RivalStudio(publisherName);
        byte[] beforeSigning = SavedDipBytes("user://unsigned-title.json");
        using (var signingPage = new VBoxContainer()) {
            AddChild(signingPage);
            try {
                BuildIndustryRivals(signingPage);
                ChooseDipItem(signingPage.GetNode<OptionButton>("CompetitorSection"), 3);
                var sellers = (OptionButton)signingPage.FindChild("DiplomacyCompany", true, false);
                int seller = Enumerable.Range(0, sellers.ItemCount).Single(i => sellers.GetItemText(i) == publisherName);
                ChooseDipItem(sellers, seller);
                var live = DistributionSignings(DistributionRights.Exclusive).Single(o =>
                    o.Studio == publisherName && o.Key == full.Key && o.Platform.ProductId == full.Platform.ProductId);
                string caption = Loc.TrF("industry.competition.permanent_exclusive", live.Title, live.Cost);
                DipCheck(signingPage.FindChildren("*", "Button", true, false).OfType<Button>().Any(button =>
                    button.IsVisibleInTree() && button.Text == caption && button.Disabled == (GovernanceCash < live.Cost)),
                    $"permanent exclusive UI: {publisherName}, {live.Platform.Name}, {caption}");
                GD.Print($"DIPLOMACY UI permanent exclusive visible=True, live quote={live.Cost}");
            } finally { RemoveChild(signingPage); }
        }
        DipCheck(beforeSigning.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(Diplomacy)), "reading live offers inserted a bilateral entry");
        decimal signingBuyerWallet = _res.AvailableForBank(decimal.MaxValue);
        var signingSellerWallet = publisher.Wallet;
        DipCheck(SignDistributionTitle(full.Key, full.Platform.ProductId, DistributionRights.Exclusive), "permanent exclusive signing");
        DipCheck(DipPair(RivalPlayer, publisherName).Pacts(GameMonth).HasFlag(CompetitorPact.Exclusive), "permanent exclusive recorded in bilateral register");
        decimal signingDebit = signingBuyerWallet - _res.AvailableForBank(decimal.MaxValue);
        decimal signingCredit = publisher.Wallet.ChangeFrom(signingSellerWallet);
        DipCheck(signingDebit == full.Cost && signingCredit == full.Cost,
            $"permanent exclusive wallets: quote={full.Cost}, debit={signingDebit}, credit={signingCredit}");
        Reload("permanent-title");
        DipCheck(_competitor.UpcomingReleases.Single(t=>t.game.Name==work.Name).game.Distribution is {Exclusive:true,Until:-1},"permanent rights after reload");
        DipCheck(!beforeSigning.SequenceEqual(SavedDipBytes("user://permanent-title.json")) &&
            signingBuyerWallet - _res.AvailableForBank(decimal.MaxValue) == signingDebit &&
            RivalStudio(publisherName).Wallet.ChangeFrom(signingSellerWallet) == signingCredit,
            "signed register, both wallets and exclusive survive reload");
        GD.Print($"DIPLOMACY permanent exclusive paid and collected={full.Cost:N0}, bilateral and both wallets persisted");
        DipCheck(LoadGame("user://unsigned-title.json"),"restore unsigned work");
        publisher=RivalStudio(publisherName);
        DipCheck(SignDistributionTitle(timed.Key,timed.Platform.ProductId,DistributionRights.Timed) && !SignDistributionTitle(timed.Key,timed.Platform.ProductId,DistributionRights.Timed),"sign exactly once");
        DipCheck(Math.Abs((a-_res.Money)-(publisher.Money-b))<1,"exclusive cash conservation");
        Reload("exclusive"); DipCheck(_competitor.UpcomingReleases.Any(x=>x.game.Name==work.Name && x.game.Distribution is {Exclusive:true,Until:>=0}),"exclusive reload");
        int timedUntil = timed.Launch + (int)DipRule("exclusiveMonths") - 1;
        AIStudio.AIGameRelease TimedRelease(AIStudio issuer) => issuer.Releases.Single(r => CompetitorAI.GetRivalWorkId(issuer, r) == workId);
        var signedDeal = _competitor.UpcomingReleases.Single(q => q.studio.Name == publisherName && CompetitorAI.GetRivalWorkId(q.studio, q.game) == workId).game.Distribution;
        DipCheck(signedDeal is { Exclusive: true } && signedDeal.Until == timedUntil && signedDeal.Model.ProductId == timed.Platform.ProductId &&
            Channels.StudioSignings.Contains(timed.Key) && DipPair(RivalPlayer, publisherName).Pacts(GameMonth).HasFlag(CompetitorPact.Exclusive), "timed contract, model and bilateral pact on reload");
        GD.Print($"DIPLOMACY exclusive permanent={full.Cost}, larger_base={largeAsk}, timed={timed.Cost}, paid={a-_res.Money}, title={work.Name}");
        var foundry=Industry.Population.Active.FirstOrDefault(c=>c.Name==NewDiplomacyFoundry());
        DipCheck(foundry!=null,"missing foundry");a=_res.Money;b=RivalStudio(foundry.Name).Money;
        DipCheck(EngineeringSignContract(Hardware.Products[0], GovernanceCash) && Diplomacy.Foundry==foundry.Name,"foundry assignment");
        double deposit=a-_res.Money;DipCheck(Math.Abs(deposit-(RivalStudio(foundry.Name).Money-b))<=1,"deposit wallets");
        a=_res.Money;b=RivalStudio(foundry.Name).Money;
        DipCheck(BreakDiplomacyContract(foundry.Name) && !BreakDiplomacyContract(foundry.Name),"terminate exactly once");
        DipCheck(a>_res.Money && Math.Abs((a-_res.Money)-(RivalStudio(foundry.Name).Money-b))<=1,"termination clearing");
        GD.Print($"DIPLOMACY take-or-pay deposit={deposit:N0}, break fee={a-_res.Money:N0}, supplier credit={RivalStudio(foundry.Name).Money-b:N0}");
        _devMgr.IsListed=true;Empire.Bidder=rival;Empire.BidUntil=GameMonth+3;Empire.BidPrice=100000;
        var k=DipPair(friend,rival,true);DipBuyer(friend,rival,k).Threat=.95;
        var lender = RivalStudio(friend);
        var rescue = EmpireContext();
        double principal = Empire.KnightPrincipal(rescue);
        SetFixtureCash(lender, Math.Max(lender.Money, (float)Math.Ceiling(principal * 2)));
        a=_res.Money;b=lender.Money;
        DipCheck(EmpireDefend(EmpireContext(),true) && Diplomacy.RescueLender==friend && Empire.BidUntil<0,"knight funded");
        double loan=Empire.RescueDebt;DipCheck(b-RivalStudio(friend).Money==loan && _res.Money-a==loan,"knight funding wallets");
        Reload("rescue");DipCheck(Empire.Repay(EmpireContext()) && _res.Money==a && RivalStudio(friend).Money==b,"return real principal");
        GD.Print($"DIPLOMACY knight={friend}, principal={loan:N0}, lender recovered={RivalStudio(friend).Money:N0}");
        _devMgr.IsListed=false;
        var monopoly = Diplomacy.Actors[0];
        monopoly.DominantQuarters = 2;
        foreach (var f in firms) DipBuyer(f.Name, RivalPlayer, DipPair(f.Name, RivalPlayer, true)).Threat = .85;
        var beforeComplaint = firms.Sum(f => (double)RivalStudio(f.Name).Money);
        double pressure = Empire.Antitrust;
        monopoly.AbuseUntil = 0;
        var complaint = ReadDiplomacyCoalition(0, ActiveDiplomacyMajors());
        DipCheck(complaint is { Complaints.Length: >= 2, Victims.Length: 0 }, "joint complaint generated a signed coalition order");
        Industry.DiplomacyOrders = new(GameMonth, new() { complaint }, new(), false);
        ApplyIndustryDiplomacyOrders();
        DipCheck(firms.Sum(f => (double)RivalStudio(f.Name).Money) == beforeComplaint && Empire.Antitrust == pressure &&
            Industry.DiplomacyOrders?.Coalitions.Single() == complaint, "joint complaint remains pending with no same-month spending or pressure");
        Months(1);
        double lobbying = 0;
        foreach (int filer in complaint.Complaints) {
            var company = PopulationById(filer);
            DipCheck(DipPair(company.Name, RivalPlayer)?.ComplaintUntil == GameMonth + 12, "signed filer enters complaint cooldown");
            var charge = company.CashBook.Vouchers.Single(v => v.Month == GameMonth && v.Kind == StudioCashKind.Expense &&
                v.Source == "software" && v.Amount == -DipRule("complaintCost"));
            lobbying -= charge.Amount;
        }
        DipCheck(lobbying == complaint.Complaints.Length * DipRule("complaintCost") && Empire.Antitrust > pressure && MarketRivals.Complainant.Length > 0,
            "next-month joint filing posts the signed costs and opens statutory proceedings");
        GD.Print($"DIPLOMACY joint complaint count={complaint.Complaints.Length}, filed month={GameMonth}, real spend={lobbying:N0}, antitrust={pressure:F2}->{Empire.Antitrust:F2}");
        Empire.Products.Add(new(){Id="eda",Region="NA",Users=100});Empire.LockIn=.8;
        foreach(var f in firms) if(RivalStudio(f.Name) is {} company) SetFixtureCash(company, 50000000);
        // Opening supply receipts represent EDA customers exposed to the embargo.
        foreach (var firm in firms) DipSupply(firm.Name, RivalPlayer, 24000, 16000, .8);
        DipCheck(Empire.EdaEmbargo(EmpireContext()),"EDA embargo command");
        int start = GameMonth;
        int firstPoolSigning = (start / 3 + 1) * 3;
        bool saved = false;
        double midpoint = 0, completedPool = 0;
        int deferredCopies = 0;
        IndustryStudioDistribution portReceipt = null;
        int portSales = 0;
        bool substitutionStartedNextMonth = false;
        while(GameMonth<start+66) {
            var substitution = substitutionStartedNextMonth ? null : Industry.DiplomacyOrders?.Substitutions
                .FirstOrDefault(order => order.Supplier == 0);
            CompetitorSupplySide SubstitutionSide() => Diplomacy.PairById(substitution.Buyer, substitution.Supplier)?.UpperBuys;
            if (substitution != null) {
                DipCheck(Industry.DiplomacyOrders.SignedMonth == GameMonth && SubstitutionSide() is { ResearchDue: 0, FundedQuarters: 0 },
                    "supplier substitution signs before starting or paying for research");
            }
            Months(1);
            if (substitution != null) {
                var side = SubstitutionSide();
                DipCheck(side is { FundedQuarters: 1 } && side.ResearchDue == substitution.ResearchQuarters,
                    "next-month substitution starts the signed research term and funds exactly one quarter");
                substitutionStartedNextMonth = true;
                GD.Print($"DIPLOMACY substitution signed month={GameMonth - 1}, started month={GameMonth}, buyer={substitution.Buyer}, quarters={side.ResearchDue}");
            }
            if (GameMonth == timedUntil || GameMonth == timedUntil + 1) {
                var owner = RivalStudio(publisherName);
                DipCheck(owner != null && PopulationCompany(publisherName)?.Id == publisherId, $"publisher must be operating at contract boundary, month {GameMonth}");
                var released = TimedRelease(owner);
                var deal = released.Distribution;
                DipCheck(deal is { Exclusive: true } && deal.Until == timedUntil && deal.Model == signedDeal.Model, "signed release retains its model and term");
                if (GameMonth == timedUntil) {
                    DipCheck(deal.Deferred > 0 && deal.GenericCopies == 0 && deal.PortMonth < 0, "no port during the last exclusive month");
                    deferredCopies = deal.Deferred;
                } else {
                    DipCheck(deal.PortMonth == GameMonth && deal.Deferred == 0 && deal.GenericCopies == deferredCopies, "all deferred copies released when timed window opens");
                    portReceipt = deal;
                    portSales = released.Sales;
                    Reload("timed-port");
                    DipCheck(TimedRelease(RivalStudio(publisherName)).Distribution == portReceipt && Channels.StudioSignings.Contains(timed.Key),
                        "opened port, exact copies, model, term and signing survive reload");
                }
            }
            if(GameMonth==suit.Due) {
                var refund=_res.Cashbook.LastOrDefault(e=>e.Category=="corporate_recovery" && Math.Abs(e.Amount-suit.Bond)<=1);
                DipCheck(refund!=null && Empire.Licenses.GetValueOrDefault(rival)>GameMonth,
                    $"MAD verdict month {GameMonth}, case active {Empire.Cases.Any(c=>c.Target==rival)}, license end {Empire.Licenses.GetValueOrDefault(rival)}, recoveries {string.Join(",",_res.Cashbook.Where(e=>e.Category=="corporate_recovery").Select(e=>e.Amount))}");
                GD.Print($"DIPLOMACY MAD verdict month={GameMonth}, escrow={suit.Bond:N0}, wallet refund={refund.Amount:0.##}, cross-license through month={Empire.Licenses[rival]}");
            }
            var observed = Diplomacy.Actors[0];
            int q = Math.Max(0, (GameMonth - firstPoolSigning + 2) / 3);
            DipCheck(observed.PoolProgress == Math.Min(16, q), $"funded progress at month {GameMonth} (expected quarters={Math.Min(16, q)}, actual={observed.PoolProgress})");
            if (GameMonth == firstPoolSigning) {
                DipCheck(observed.PoolPaid == 0 && Industry.DiplomacyOrders?.Coalitions.Any(o => o.Target == 0 && o.Victims.Length >= 2) == true,
                    "first funded quarter remains a signed order until next month");
            }
            if (GameMonth % 3 == 1 && q > 0) {
                GD.Print($"DIPLOMACY pool month={GameMonth} count={observed.PoolProgress} active={Industry.Population.Active.Count} total={observed.PoolPaid:N0}");
                if (q == 16) completedPool = observed.PoolPaid;
            }
            if (completedPool > 0) DipCheck(observed.PoolPaid == completedPool, "no further pool contributions after completion");
            if(!saved && Diplomacy.Actors[0].PoolProgress==8){midpoint=Diplomacy.Actors[0].PoolPaid;Reload("pool-q8");saved=true;}
        }
        var pool=Diplomacy.Actors[0];DipCheck(saved && pool.PoolProgress==16 && pool.PoolClosed-pool.PoolStart==15 && pool.OpenAccess && pool.PoolPaid>midpoint,$"16 funded quarters, start={pool.PoolStart}, end={pool.PoolClosed}, progress={pool.PoolProgress}, paid={pool.PoolPaid}, active={Industry.Population.Active.Count}");
        DipCheck(Empire.InjunctionBar && Empire.EmbargoUntil-Empire.EmbargoStart==48,"embargo duration/remedy");
        var lost=Diplomacy.Actors.Where(x=>x!=null && x.Name!=RivalPlayer && DipReplaced(x.Name,RivalPlayer)).ToArray();
        var projects=lost.Select(c=>DipBuyer(c.Name,RivalPlayer,DipPair(c.Name,RivalPlayer))).ToArray();
        DipCheck(projects.Length>0 && projects.All(side=>side.ResearchDue>=DipRule("researchQuartersMin") && side.ResearchDue<=DipRule("researchQuartersMax") && side.FundedQuarters==side.ResearchDue && side.Dependency==0),"each completed replacement funded all quarters and ended dependency");
        var replacedCustomers = lost.Select(c => RivalStudio(c.Name)).ToArray();
        var balancesAfterReplacement = replacedCustomers.Select(customer => customer.Money).ToArray();
        CollectEmpireHosting(10000);
        DipCheck(replacedCustomers.Select(customer => customer.Money).SequenceEqual(balancesAfterReplacement),
            "completed customers stop paying");
        GD.Print($"DIPLOMACY substitution clients={projects.Length}, funded quarters={string.Join(",",projects.Select(p=>p.FundedQuarters))}, quarterly R&D per client={DipRule("researchQuarterCost"):N0}");
        DipCheck(substitutionStartedNextMonth, "embargo exercised a signed next-month supplier substitution");
        DipCheck(Empire.Licenses.ContainsKey(rival),"MAD cross-license disposition");
        CompetitorLegacyWork ArchivedPort() => Population.Archive.Single(c => c.Id == publisherId).Works
            .SingleOrDefault(receipt => receipt.Id == workId);
        var archivedPort = ArchivedPort();
        Reload("pool-final");
        DipCheck(DipReplaced(lost[0].Name,RivalPlayer), "lost order after reload");
        var publisherClosure = Population.Archive.Single(c => c.Id == publisherId);
        DipCheck(!Population.LegacyHistory.ContainsKey(publisherName), "named specialist kept separate from the migrated regional long tail");
        DipCheck(RivalStudio(publisherName) == null && PopulationCompany(publisherName) == null &&
            publisherClosure.Name == publisherName && publisherClosure.Closed > timedUntil + 1,
            "closed publisher has a matching archival record after the port");
        var restoredPort = ArchivedPort();
        DipCheck(Channels.StudioSignings.Contains(timed.Key), "signing survives the pool-final reload");
        GD.Print($"DIPLOMACY title={workId}, issuer={publisherName}, signedUntil={timedUntil}, port={portReceipt.PortMonth}, deferred copies released={deferredCopies}, closure={publisherClosure.Closed}, regional long tail={Population.LegacyHistory.Count}");
        GD.Print($"DIPLOMACY embargo={Empire.EmbargoUntil-Empire.EmbargoStart} months, pool_q={pool.PoolStart}..{pool.PoolClosed}, Q8_paid={midpoint:N0}, Q16_paid={pool.PoolPaid:N0}, lock_in={Empire.LockIn:F2}, substituted={lost.Length}, timed_port_month={portReceipt.PortMonth}");
        var won=Crisis.Standards.Single(w=>w.Medium=="disc");DipCheck(won.Result=="won","existing standard decision");
        var invoice=new IndustryFrontierPatentInvoice((GameMonth-1)/3,GameMonth-1,friend,[new(0,1600,100)],won.RoyaltyShare);
        won.PatentInvoices.Add(invoice);a=_res.Money;b=RivalStudio(friend).Money;
        CollectFrontierStandardInvoices(won); CollectFrontierStandardInvoices(won);
        DipCheck(_res.Money-a==invoice.Paid && b-RivalStudio(friend).Money==invoice.Paid && invoice.Paid==1600,"single royalty receipt");
        GD.Print($"DIPLOMACY standard royalty paid={b-RivalStudio(friend).Money:N0}, player credit={_res.Money-a:N0}");
        Reload("royalty");
        DipCheck(LoadGame("user://mad.json"),"restore outset for forfeiture");
        var defendant=MarketRivals.Firms.Single(f=>f.Name==friend);
        defendant.LastOrders=8000;defendant.Price=100;
        var defendantDisclosure = Intel.Register(CompetitorCompanyId(friend));
        // Pick public receipts that produce a whole-money bond under either estimate band.
        double gameReceipts = RivalStudio(friend).Releases.Where(game => game.ReleaseMonth > GameMonth - IntelConfig.Value.QuarterMonths)
            .Sum(game => Math.Max(0, game.Sales) * 20d);
        defendantDisclosure.MarketTurnover = 800016 - gameReceipts;
        defendantDisclosure.Sales = 8000;
        Empire.Find(EmpireKind.Legal).PatentHistory=0;
        int caseSeed=EmpireContext().Seed;
        while(EmpireState.Draw(caseSeed,Empire.Serial+1,61)<.95) Empire.Serial++;
        DipCheck(FileDiplomacySuit(RivalPlayer,friend,true,true),"file contested injunction");
        var failed=Empire.Cases.Single(c=>c.Target==friend);
        DipCheck(!failed.Wins && !failed.Mad && failed.Bond>0,"seeded injunction loses without MAD");
        Months(failed.Due-GameMonth-1);Reload("before-forfeiture");
        var verdict=EmpireContext();verdict.Month=failed.Due;
        var postBond=verdict.WriteOffBond;var payDefendant=verdict.ReleaseBond;
        double disposed=0,receivedBond=0;
        verdict.WriteOffBond=value=>{double prior=Kernel.Finance.Pending.DisposedBasis;postBond(value);disposed+=Kernel.Finance.Pending.DisposedBasis-prior;};
        verdict.ReleaseBond=(name,sum)=>{
            // This exact opening balance crosses a float precision boundary upon receipt of the award.
            if (name == friend && sum > 0) {
                int exponent = Math.ILogB(sum) + 1;
                float boundary = MathF.ScaleB(1f, exponent);
                float lowerGrid = MathF.ScaleB(1f, exponent - 24);
                SetFixtureCash(RivalStudio(friend), boundary - (float)Math.Floor(sum / 2) - lowerGrid);
            }
            double opening=DipBalance(name);payDefendant(name,sum);if(name==friend)receivedBond+=DipBalance(name)-opening;};
        DipCheck(Empire.Close(verdict) && !Empire.Close(verdict),"one verdict per month");
        double remaining=Empire.CourtEscrowDue.GetValueOrDefault(friend);
        DipCheck(disposed==failed.Bond && remaining>0 && receivedBond+remaining==failed.Bond && Empire.Cases.All(c=>c.Target!=friend),$"forfeited escrow conserved: award={failed.Bond:R}, disposed={disposed:R}, credited={receivedBond:R}, pending={remaining:R}");
        Months(1);Reload("after-forfeiture");
        DipCheck(remaining==Empire.CourtEscrowDue.GetValueOrDefault(friend),"escrow remainder persisted");
        if(remaining>0) {
            // The escrow has already been funded. A smaller wallet can receive the fractional balance exactly.
            SetFixtureCash(RivalStudio(friend), 1000);
            double prior=DipBalance(friend);
            ReleaseDiplomacyBond(friend,0);ReleaseDiplomacyBond(friend,0);
            DipCheck(DipBalance(friend)-prior==remaining && !Empire.CourtEscrowDue.ContainsKey(friend),"outstanding fraction paid once");
        }
        GD.Print($"DIPLOMACY lost injunction month={failed.Due}, bond written off={disposed:N0}, first wallet credit={receivedBond:#,##0.###}, remainder paid after reload={remaining:0.###}");
        DipCheck(LoadGame("user://exclusive.json"),"restore pre-embargo business fixture");
        // This branch starts in the hardware era so the ordinary month-end drives both orders and delivery.
        foreach(var f in MarketRivals.Firms.Where(IndependentRival)) SetFixtureCash(RivalStudio(f.Name), 50000000);
        _res.EarnMoney(20000000,"software");
        Months((1986-IndustryYear)*12-GameMonth%12);
        DipCheck(IndustryYear==1986,"ordinary career reached hardware entry year");
        var part=new IndustryHardwareProduct { Id=2,Name="QA graphics",Blueprint=new(){Form=IndustryDevice.GraphicsCard},FirstSale=new(){Month=GameMonth},StockTarget=60};
        Hardware.Products.Add(part);
        // An IDM or performance hardware company can make devices and also run its own fab.
        var foundryFirm = MarketRivals.Firms.Where(f => PopulationDeviceMaker(f) && f.ShippedModels.Count > 0 &&
            !DipReplaced(f.Name, RivalPlayer) && BoardFor(CompetitorCompanyId(f.Name))?.Species is
                CompetitorSpecies.IDM_SILICON_TITAN or CompetitorSpecies.PERF_HARDWARE_JUNKIE)
            .OrderBy(f => CompetitorCompanyId(f.Name)).FirstOrDefault();
        DipCheck(foundryFirm != null, "reciprocal contract fixture needs a shipping device maker whose species can operate a fab");
        var integrated = PopulationCompany(foundryFirm.Name);
        if (!OwnRivalFab(foundryFirm)) integrated.Divisions.Add(new() { Kind = EmpireKind.Fab });
        DipCheck(OwnRivalFab(foundryFirm) && AvailableDiplomacyFoundry(integrated), "integrated buyer can supply the player from its optional fab");
        foundryFirm.LastOrders = MarketRivals.Firms.Max(f => f.LastOrders) + 1;
        a = _res.Money;
        DipCheck(EngineeringSignContract(part, GovernanceCash, selectedSupplier: integrated.Name) && EngineeringSignDesignWin(part, true), "reciprocal chip contract");
        var customer = Engineering.DesignWinBuyer;
        var rel = DipPair(RivalPlayer, customer);
        DipCheck(customer == integrated.Name && customer == Diplomacy.Foundry &&
            rel?.Pacts(GameMonth).HasFlag(CompetitorPact.DesignWin | CompetitorPact.TakeOrPay) == true,
            "same integrated device maker signs both pacts");
        var secondSource = MarketRivals.Firms.SingleOrDefault(f => f.Name != customer && OwnRivalFab(f) &&
            DipPair(RivalPlayer, f.Name)?.Pacts(GameMonth).HasFlag(CompetitorPact.SecondSource) == true);
        DipCheck(secondSource != null, "second-source pact requires a distinct fab operator");
        double foundryDeposit=a-_res.Money;
        DipCheck(foundryDeposit>0 && rel.LowerBuys.QuarterPaid>=foundryDeposit,"deposit belongs to player-as-buyer");
        Months(1);
        DipCheck(Engineering.DesignWinTransit.Count>0,"monthly hardware phase placed a prepaid design order");
        int due=Engineering.DesignWinTransit.Min(l=>l.DueMonth);
        Reload("design-in-transit");
        Months(due-GameMonth);
        rel=DipPair(RivalPlayer,customer);
        DipCheck(Engineering.DesignWinReceipts>0 && (rel.UpperBuys.QuarterPaid>0 || rel.UpperBuys.Dependency>0),
            $"design receipt at month {GameMonth}, due {due}, units {Engineering.DesignWinUnits}, receipts {Engineering.DesignWinReceipts}, customer paid {rel.UpperBuys.QuarterPaid}, dependency {rel.UpperBuys.Dependency}");
        GD.Print($"DIPLOMACY design-win delivery_month={GameMonth}, units={Engineering.DesignWinUnits}, player receipts={Engineering.DesignWinReceipts:N0}, reverse foundry deposit={foundryDeposit:N0}, same counterparty={customer}, second source={secondSource.Name}");
        Reload("design-win");
        var oem=MarketRivals.Firms.Single(f=>f.Name==customer);
        var model=oem.ShippedModels.MaxBy(m=>m.Value.Players);
        string device=OsRivalId(oem.Name,model.Key);
        OsProduct.GuiKit=true;
        OsProduct.Release=new(HardwareEngineeringKernel.Balanced, HardwareEngineeringPlugin.Preempt|HardwareEngineeringPlugin.Hal,true,IndustryOsDistribution.Oem,1,GameMonth,OsProduct.DriverGeneration);
        OsProduct.Drivers[device]=new(){Generation=OsProduct.DriverGeneration, Month=GameMonth, Observed=Math.Max(0,model.Value.Players-2000)};
        var manufacturer=RivalStudio(customer);
        float oemOpening=manufacturer.Money;
        ObserveOperatingSystemContracts();
        double oemPaid=oemOpening-manufacturer.Money;
        long licensed=OsProduct.BilledLicensedUnits;
        DipCheck(licensed>0 && oemPaid>0 && oemPaid==OsProduct.CollectedOemFees,"OEM cash charged for observed preloads");
        ObserveOperatingSystemContracts();
        DipCheck(oemOpening-manufacturer.Money==oemPaid,"same OEM shipment charged once");
        Reload("oem-pending");Months(1);
        DipCheck(OsProduct.Statement.Royalties==oemPaid && _res.Cashbook.Any(e=>e.ReasonKey=="industry.os.cash.oem" && e.Amount==oemPaid),"OEM settlement matches buyer debit and player receipt");
        GD.Print($"DIPLOMACY OEM preloads={licensed}, manufacturer paid={oemPaid:N0}, player royalty={OsProduct.Statement.Royalties:N0}");
        Reload("oem-posted");
        CheckDiplomacyBrowsing(true, "user://browse-unlocked.json");
        DipCheck(LoadGame("user://unsigned-title.json"),"open subpage with an available legal opponent");
        using (var body = new VBoxContainer()) {
            try {
                BuildIndustryRivals(body);
                ChooseDipItem(body.GetNode<OptionButton>("CompetitorSection"), 3);
                var selector = (OptionButton)body.FindChild("DiplomacyCompany", true, false);
                ChooseDipItem(selector, Enumerable.Range(0, selector.ItemCount).Single(i => selector.GetItemText(i) == friend));
                bool enabled = body.FindChildren("*", "Button", true, false).OfType<Button>().Any(button =>
                    !button.Disabled && button.Text == Loc.UiText("专利起诉", "File patent suit"));
                GD.Print($"DIPLOMACY UI OBSERVATION patent filing button enabled={enabled}");
            } catch (Exception ex) {
                GD.Print($"DIPLOMACY UI OBSERVATION patent filing panel: {ex.Message}");
            }
        }
        float beforeUi = _res.Money;
        DipCheck(FileDiplomacySuit(RivalPlayer, friend, false, true) && beforeUi > _res.Money, "direct patent filing posted cash");
        string caseJson = JsonSerializer.Serialize(Empire.Cases.Single(c => c.Target == friend));
        float chargedCash = _res.Money;
        Reload("ui-filed");
        DipCheck(_res.Money == chargedCash && JsonSerializer.Serialize(Empire.Cases.Single(c => c.Target == friend)) == caseJson, "posted filing and wallet survived reload");
        GD.Print($"DIPLOMACY direct filing target={friend}, fee={beforeUi-chargedCash:N0}, cash and case identical on reload");
        // Isolated observation on a pending year-end, after all business and save assertions.
        Gov.FiscalYear = IndustryYear;
        Gov.ApprovedYear = IndustryYear-1;
        Gov.FiscalClosePending = true;
        int fiscalEnd = (Gov.FiscalYear-CampaignStartYear)*12;
        _devMgr.MonthlyProfitLog.RemoveAll(row => row.month == fiscalEnd);
        _devMgr.MonthlyProfitLog.Add((fiscalEnd, 12000, 2000));
        using var governance = new VBoxContainer();
        var beforeGovernance = JsonSerializer.SerializeToUtf8Bytes(Gov);
        BuildIndustryGovernance(governance);
        DipCheck(beforeGovernance.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(Gov)), "browsing governance with posted income leaves the pending fiscal year intact");
        MonthEndPhase_ProfitLogging();
        DipCheck(!Gov.FiscalClosePending && Gov.PriorSurplus == 10000 && Gov.AnnualLimit == 10000 && Gov.CashReserve == 1500,
            "profit posting finalizes the fiscal year without opening governance");
        GD.Print($"DIPLOMACY governance browse read-only, fiscal closing posted surplus={Gov.PriorSurplus}, limit={Gov.AnnualLimit}, reserve={Gov.CashReserve}");
        // Check after the independent branches so a missing historical receipt cannot hide their results.
        DipCheck(archivedPort != null && restoredPort != null &&
            JsonSerializer.SerializeToUtf8Bytes(archivedPort).SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(restoredPort)) &&
            restoredPort.Title == work.Name && restoredPort.Month == timed.Launch && restoredPort.Sales == portSales &&
            restoredPort.Distribution == portReceipt,
            $"timed-port receipt missing or changed in the closure archive: work={workId}, issuer={publisherName}, closure={publisherClosure.Closed}, expected port month={portReceipt.PortMonth}, copies={deferredCopies}");
        GD.Print($"DIPLOMACY archived timed-port receipt verified before and after reload, work={workId}, sales={restoredPort.Sales}, port={restoredPort.Distribution.PortMonth}");
    }

    private static void CheckSparseDiplomacyRegister()
    {
        var data = new CompetitorDiplomacyData();
        data.RefreshCompanies(Enumerable.Range(0,300).Select(id => (id,$"Sparse {id:000}")).Reverse());
        DipCheck(data.Actors.Length == 300 && data.Actors.Select(a=>a.Id).SequenceEqual(Enumerable.Range(0,300)), "300-company stable ID roster");
        DipCheck(data.PairCount == 0 && data.Relations.Length == 0, "300-company initialization must not build a dense matrix");
        DipCheck(data.PairById(1,299) == null && data.PairById(-1,2,true) == null && data.PairById(4,4,true) == null, "reads and invalid IDs do not allocate");
        var high = data.PairById(299,7,true);
        var low = data.PairById(0,3,true);
        var middle = data.PairById(101,17,true);
        high.LowerBuys.Dependency = .25;
        middle.UpperBuys.Threat = .75;
        DipCheck(data.Relations.SequenceEqual(new[]{low,high,middle}), "contiguous array follows sorted key order");
        DipCheck(data.OrderedPairs.Select(p=>(p.Key.Lower,p.Key.Upper)).SequenceEqual(new[]{(0,3),(7,299),(17,101)}), "ascending (min_id,max_id) array");
        DipCheck(ReferenceEquals(high,data.PairById(7,299)) && high.LowerBuys.Dependency == .25 && !middle.UpperBuys.HasHistory,
            "stable reverse lookup and lower/upper buyer orientation");
        DipCheck(data.Peers(7).SequenceEqual(new[]{299}) && data.Peers(299).SequenceEqual(new[]{7}), "ordered sparse adjacency");
        string before = JsonSerializer.Serialize(data);
        var restored = JsonSerializer.Deserialize<CompetitorDiplomacyData>(before);
        DipCheck(JsonSerializer.Serialize(restored) == before && restored.PairCount == 3 && restored.Relations.All(r=>r!=null), "sparse save reload is byte-identical");
        data.ReclaimNeutralPairs(12);
        DipCheck(data.PairCount == 1 && data.OrderedPairs.Single().Key == (7,299) && data.PairById(0,3) == null, "neutral lazy reclaim preserves real history");
        data.RefreshCompanies(Enumerable.Range(0,299).Select(id => (id,$"Sparse {id:000}")));
        DipCheck(data.PairCount == 0 && data.Peers(299).Count() == 0, "retired company releases incident pairs");
        var legacyActors = Enumerable.Range(0,44).Select(i=>new CompetitorDiplomat { Id = i==0 ? 0 : 100-i, Name=$"Legacy {i}" }).ToArray();
        var legacyRelations = new CompetitorRelation[284];
        legacyRelations[18] = new CompetitorRelation { Trust = .5, LowerBuys = new(){ Dependency=.4 } };
        legacyRelations[256] = new CompetitorRelation { LowerBuys = new(){ QuarterDue=800 }, UpperBuys = new(){ Threat=.9 } };
        legacyRelations[2] = new CompetitorRelation { LowerBuys = new(){ Threat=.8 } };
        string legacy = JsonSerializer.Serialize(new { Actors=legacyActors, Relations=legacyRelations });
        var migrated = JsonSerializer.Deserialize<CompetitorDiplomacyData>(legacy);
        DipCheck(migrated.PairCount == 2 && migrated.OrderedPairs.Select(p=>p.Key).SequenceEqual(new[]{(0,84),(98,99)}), "legacy 284-slot migration and key ordering");
        var major = migrated.OrderedPairs.Single(p=>p.Key == (98,99)).Value;
        var specialist = migrated.OrderedPairs.Single(p=>p.Key == (0,84)).Value;
        DipCheck(major.Trust == .5 && major.UpperBuys.Dependency == .4 && specialist.LowerBuys.QuarterDue == 800 &&
            specialist.LowerBuys.Threat == 0 && specialist.UpperBuys.Threat == 0, "legacy buyer orientation retained; transient threat reset; neutral edge reclaimed");
        GD.Print("DIPLOMACY sparse companies=300, initial_pairs=0, sparse_pairs=3, neutral_reclaim=2, legacy_slots=284, migrated_pairs=2, deterministic_order=PASS");
    }
}
