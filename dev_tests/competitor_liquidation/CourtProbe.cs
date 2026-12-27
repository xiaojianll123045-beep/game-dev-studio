using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using System.Text.Json;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Godot;
using WorldEconomy;

public partial class CourtProbe : Node
{
    private const int OpeningYear = 2000;
    private const string OpeningRegion = "NA";
    private const ulong Seed = 198001;
    private const decimal OriginalPrincipal = 8_000_000m;
    private GameManager game;
    private const BindingFlags Flags = BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    private IndustryCampaignData Data => (IndustryCampaignData)typeof(GameManager).GetProperty("Industry",Flags).GetValue(game);
    private object Call(string name,params object[] args) => typeof(GameManager).GetMethods(Flags | BindingFlags.Static).Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(game,args);
    private AIStudio Studio(string name) => game.GetNode<CompetitorAI>("CompetitorAI").Studios.Single(s => s.Name == name);
    private static void FundFixture(AIStudio studio,float balance)
    {
        double delta=(double)balance-studio.Money;
        studio.PostCash(delta,delta>=0?StudioCashKind.PaidIn:StudioCashKind.Expense,"test/court-scenario");
    }
    private ResourceManager Cash => game.GetNode<ResourceManager>("ResourceManager");
    private void Check(bool ok,string what) { if (!ok) throw new InvalidOperationException(what); }
    private void Month()
    {
        int target = game.GameMonth + 1;
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        GD.Print($"COURT MONTH begin month={target}");
        Call("OnMonthEnd");
        Check(Data.Liquidation.Month == game.GameMonth, "missing normal monthly court close");
        GD.Print($"COURT MONTH end month={game.GameMonth} ms={elapsed.ElapsedMilliseconds}");
    }
    private void Save(string path) => Check((bool)Call("SaveGame",path),"save failed "+path);
    private void Load(string path) { Check((bool)Call("LoadGame",path),"load failed "+path); game.Paused=true; }
    public override async void _Ready()
    {
        try {
            using var assembly = File.OpenRead(ProjectSettings.GlobalizePath("res://.godot/mono/temp/bin/Debug/GameTycoon.dll"));
            using var reader = new PEReader(assembly,PEStreamOptions.LeaveOpen);
            var metadata = reader.GetMetadataReader();
            Check(metadata.GetGuid(metadata.GetModuleDefinition().Mvid)==typeof(GameManager).Module.ModuleVersionId,"loaded module identity");
            assembly.Position=0;
            GD.Print("COURT integratedAssembly=", Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(assembly)),
                " mvid=", typeof(GameManager).Module.ModuleVersionId);
            GD.Seed(Seed); GlobalSettings.EnsureLoaded(); GlobalSettings.NewGame=true; GlobalSettings.LoadGame=false;
            GlobalSettings.TutorialCompleted=true; GlobalSettings.AutoSaveEnabled=false; GlobalSettings.WindowGuidesEnabled=false;
            GlobalSettings.ReportPopupsEnabled=false;
            game=GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>(); game.Paused=true; game.Founder.HasCreated=true;
            var opening = WorldOpening.For(OpeningYear);
            game.SetCareerOpening(opening.Year, OpeningRegion, opening.Area(OpeningRegion).StandardCash);
            game.SetIndustryReplaySeed(Seed);
            await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame); GetTree().Root.AddChild(game); GetTree().CurrentScene=game;
            for(int i=0;i<120 && (game.Engines.Count==0 || game.UiLayer.FindChild("ToggleTime",true,false)==null);i++) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            Check(game.OpeningSnapshot?.Year == OpeningYear && game.CampaignStartYear == OpeningYear &&
                game.HomeRegion == OpeningRegion && game.Engines.Count > 0, "formal career did not initialize");
            game.Paused=true; game.CloseAll();
            var args = OS.GetCmdlineUserArgs();
            if (args.Length == 3) CheckOriginalPrincipal(args[0], args[2], fullWorkout: args[1] == "original");
            else if (args.Length == 2 && args[1] == "principal-fresh") CheckFreshPrincipal(args[0]);
            else if (args.Length == 2 && args[1] == "bank-ordinary") CheckOrdinaryBank(args[0]);
            else if (args.Length == 2 && args[1] == "bank-single") CheckSingleBank();
            else if (args.Length == 2) CheckLegacySaves(args[0], args[1]);
            else Run(args[0]);
            GD.Print("COURT PASS"); GetTree().Quit(0);
        } catch(Exception e) { GD.PrintErr("COURT FAIL month=",game?.GameMonth," ",e); GetTree().Quit(1); }
    }
    private void CheckCourtLanguages(int auction)
    {
        int initial=Loc.CurrentLang;
        var lot=Data.Liquidation.Auctions.Single(l=>l.Id==auction);
        try {
            for(int i=0;i<Loc.LangNames.Length;i++) {
                Loc.SetLang(i);
                var panel = new VBoxContainer(); game.BuildCompetitorLiquidation(panel);
                var labels=panel.FindChildren("*","Label",true,false).Cast<Label>().Select(l=>l.Text).ToHashSet();
                var keys = new[] {"lot_balance","lot_depreciation","highest_bid","your_bid"};
                var values = new object[][] { [lot.Book,lot.Liability,lot.Reserve,lot.ClosedAt-game.GameMonth], [lot.EndOfLife-game.GameMonth,lot.D0Penalty], [lot.Bids.Values.Max()], [lot.Bids[0]] };
                using var table=JsonDocument.Parse(Godot.FileAccess.GetFileAsString($"res://locales/industry/{Loc.LangNames[i]}.json"));
                for(int j=0;j<keys.Length;j++) {
                    string key="industry.competition."+keys[j];
                    string template=table.RootElement.GetProperty(key).GetString();
                    Check(Loc.Tr(key)==template && labels.Contains(string.Format(template,values[j])),"court label "+Loc.LangNames[i]+"/"+key);
                }
                panel.Free();
            }
        } finally {Loc.SetLang(initial);}
        GD.Print($"COURT UI languages={Loc.LangNames.Length} dynamicLabels={4*Loc.LangNames.Length} directLocaleKeyHits={4*Loc.LangNames.Length}");
    }

    private void CheckEquipmentLots(CompetitorCourtLot lot, IndustryHardwareLine line)
    {
        var finance=Data.Kernel.Finance;
        var original=finance.Assets.Single(a=>a.Owner==line.CapitalId);
        int oldMonth=game.GameMonth;
        // Replay both posting orders in one accounting window using the same production wallet and line ID.
        game.GameMonth = Math.Max(140,game.GameMonth+1);
        var journal=finance.Pending;
        double capex=journal.Capex, financing=journal.FinancingOut;
        float opening=Cash.Money;
        Check((bool)Call("InvestInLine",line,1024d,false),"ordinary pre-purchase");
        var quote=new CompetitorCourtLot{Key=lot.Key,EndOfLife=game.GameMonth+11};
        Check((bool)Call("PayCourtEquipment",quote,8192f),"judicial purchase");
        Check(!(bool)Call("PayCourtEquipment",quote,float.MaxValue),"unfunded purchase accepted");
        Check((bool)Call("InvestInLine",line,2048d,false),"ordinary post-purchase");
        var rows=finance.Assets.Where(a=>a.Owner==line.CapitalId && a.Start==game.GameMonth).ToArray();
        Check(rows.Length==2 && rows.Single(r=>r.RemainingLifeMonths==null).Cost==3072 && rows.Single(r=>r.RemainingLifeMonths==11).Cost==8192 && rows.All(r=>!r.OpticalTooling) && finance.Assets.Contains(original) && opening-Cash.Money==11264 && journal.Capex-capex==11264 && journal.FinancingOut==financing,"mixed basis");
        game.GameMonth++;
        Check((bool)Call("InvestInLine",line,4096d,false) && finance.Assets.Single(a=>a.Owner==line.CapitalId && a.Start==game.GameMonth).RemainingLifeMonths==null,"next window retained court life");
        GD.Print($"COURT basis sameMonth={game.GameMonth-1} newCost=3072 usedCost=8192 usedLife=11 priorSaleLife={original.RemainingLifeMonths} rejectedBid=true nextMonth={game.GameMonth} nextCost=4096 financingDelta=0");
        // Buy and refit a second physical line from the production hardware desk in the same month.
        Data.Hardware.Draft.Process=1;
        Check((bool)Call("BuyHardwareLine"),"factory purchase");
        var newLine=Data.Hardware.Lines.Last();
        var baseLot=finance.Assets.Single(a=>a.Owner==newLine.CapitalId);
        // Isolate the equipment accounting from the optical technology progression. The 2000
        // opening knows computer optical drives, while production disc tooling requires disc media.
        const string discMedia = "media.Disc";
        if (!(bool)Call("HardwareMediumAvailable", IndustryMedium.Disc)) {
            Check(game.WorldTechnology.IsAvailable("computer.optical"), "optical hardware missing from opening");
            game.WorldTechnology.Record(new(discMedia, null, WorldTechEvidenceKind.Snapshot,
                "test/court-optical-media", 0, "test/court-optical-media"));
        }
        Check((bool)Call("HardwareToolingAvailable", IndustryTooling.Disc), "optical accounting fixture has no eligible tooling");
        float beforeDisc=Cash.Money;
        Check((bool)Call("RetoolHardwareLine",newLine,IndustryTooling.Disc),"production disc purchase");
        var discLot=finance.Assets.Single(a=>a.Owner==newLine.CapitalId && a.OpticalTooling);
        Check(beforeDisc-Cash.Money==discLot.Cost && baseLot.Start==discLot.Start && !baseLot.OpticalTooling && discLot.RemainingLifeMonths==null && finance.Assets.Contains(baseLot),"disc refit tagged other payment");
        game.GameMonth=newLine.RetoolUntil;
        float beforeChange=Cash.Money;
        double openingDisposals=journal.DisposedBasis;
        Check((bool)Call("RetoolHardwareLine",newLine,IndustryTooling.Cartridge),"disc retirement on paid refit");
        var replacement=finance.Assets.Single(a=>a.Owner==newLine.CapitalId && a.Start==game.GameMonth);
        var receipt=finance.BasisVouchers.Single(v=>v.Owner==newLine.CapitalId && v.Disposed);
        double carrying=finance.CarryingValue(GameManager.KernelRules,discLot,game.GameMonth-1);
        Check(finance.Assets.Contains(baseLot) && finance.Assets.Contains(original) && !finance.Assets.Contains(discLot) && !replacement.OpticalTooling && replacement.Cost==beforeChange-Cash.Money && receipt.CarryingValue==carrying && journal.DisposedBasis-openingDisposals==carrying,"disc retirement changed another vintage");
        GD.Print($"COURT optical owner={newLine.CapitalId} factory={baseLot.Cost} discPaid={discLot.Cost} opticalTagged={discLot.OpticalTooling} replacementPaid={replacement.Cost} retiredBasis={carrying:R} originalFactoryRetained=true judicialLotRetained=true");
        game.GameMonth=oldMonth;
    }
    private (IndustryRivalFirm Seller, IndustryRivalFirm Buyer) OpenCourtActors()
    {
        // This case requires an existing retail hardware market to auction assets from its seller.
        foreach (var tech in new[] { "media.Cartridge", "device.Home" }) {
            if (!game.WorldTechnology.IsAvailable(tech)) {
                game.WorldTechnology.Record(new(tech, null, WorldTechEvidenceKind.Snapshot, "test/court-retail", 0, "test/court-retail/" + tech));
                GD.Print("COURT retail fixture qualified ", tech);
            }
        }
        const int actorDeadline = 12;
        while (game.GameMonth < actorDeadline) {
            Month();
            var firms = Data.Rivals.Firms.Where(firm => firm.Parent.Length == 0 && game.GetNode<CompetitorAI>("CompetitorAI").Studios.Any(studio => studio.Name == firm.Name && studio.IsOperating))
                .OrderBy(firm => game.CompetitorCompanyId(firm.Name)).ToArray();
            var seller = firms.FirstOrDefault(firm => {
                int company = game.CompetitorCompanyId(firm.Name);
                return firm.Manufacturing?.Models.Count > 0 &&
                    Data.Population.Active.Any(row => row.Id == company && row.Tier == CompetitorTier.Full) &&
                    game.CompetitorOperatesDepartment(company, EmpireKind.Hardware) &&
                    game.CompetitorOperatesDepartment(company, EmpireKind.Games);
            });
            if (seller == null) { if (game.GameMonth == actorDeadline) GD.Print($"COURT actor search firms={firms.Length} full={Data.Population.Active.Count(c=>c.Tier==CompetitorTier.Full)} skuFirms={firms.Count(f=>f.Manufacturing?.Models.Count>0)}"); continue; }
            var buyer = firms.FirstOrDefault(firm => {
                int company = game.CompetitorCompanyId(firm.Name);
                return firm != seller && Data.Diplomacy.Slot(firm.Name) >= 0 &&
                    game.CompetitorCanAcquireDepartment(company, EmpireKind.Fab) &&
                    game.CompetitorCanAcquireDepartment(company, EmpireKind.Hardware);
            });
            if (buyer == null) continue;
            GD.Print($"COURT opening={OpeningYear}/{OpeningRegion} seed={Seed} actorMonth={game.GameMonth} sellerSkus={seller.Manufacturing.Models.Count} shipped={seller.ShippedModels.Count}");
            return (seller, buyer);
        }
        throw new InvalidOperationException($"{OpeningYear}/{OpeningRegion} seed {Seed}: no operating Full Hardware/Games seller with SKU and independent eligible bidder by month {actorDeadline}");
    }
    private void CheckLegacySaves(string work, string archive)
    {
        using var legacy = ZipFile.OpenRead(archive);
        var failures = new List<Exception>();
        foreach (string file in new[] { "pending.json", "rights.json", "closed.json" }) {
            try {
                var entry = legacy.GetEntry(file) ?? throw new InvalidOperationException($"missing legacy entry {file}");
                string path = Path.Combine(work, "legacy-" + file);
                entry.ExtractToFile(path);
                Load(path);
                Check(game.CampaignStartYear == 1980, "legacy calendar changed");
                switch (file) {
                    case "pending.json":
                        var line = Data.Liquidation.Auctions.Single(lot => lot.Kind == CompetitorLotKind.Line);
                        var staged = line.PendingBids;
                        Check(game.GameMonth == 6 && line.Result == CompetitorLotResult.Open && line.Bids[0] == 65_536 &&
                            line.Bids[74] == 131_072 && staged?.SignedMonth == game.GameMonth && staged.Offers.Count > 0 &&
                            Data.Liquidation.Companies[line.Seller] is { BankPrincipal: 8_000_000, TermLoan: null }, "legacy pending case changed");
                        const int stagedBidder = 73, highBidder = 74;
                        string highBidderName = Data.Population.Active.Single(company => company.Id == highBidder).Name;
                        string equipmentSeller = Data.Population.Active.Single(company => company.Id == line.Seller).Name;
                        Check(staged.Offers[stagedBidder] == 24_200 && !line.Bids.ContainsKey(stagedBidder),
                            "legacy AI offer should be queued at opening");
                        Month();
                        Check(line.Result == CompetitorLotResult.Open && line.Bids[stagedBidder] == 24_200 &&
                            line.Bids[highBidder] == 131_072 && line.PendingBids?.SignedMonth != staged.SignedMonth,
                            "legacy AI offer was not registered next month, or displaced the higher existing offer");
                        GD.Print($"COURT legacyBid signed={staged.SignedMonth} registered={game.GameMonth} bidder={stagedBidder} offer={line.Bids[stagedBidder]:R} retainedHigh={line.Bids[highBidder]:R}");
                        Month();
                        var high = Studio(highBidderName);
                        var sellerBook = Data.Population.Active.Single(company => company.Id == line.Seller).CashBook;
                        int lineId = int.Parse(line.Key);
                        Check(line.Result == CompetitorLotResult.Sold && line.Winner == 0 && line.Paid == 65_536 &&
                            high.Money < line.Bids[highBidder] && (bool)Call("CourtBidder", highBidder, line) &&
                            !high.CashCompany.CashBook.Vouchers.Any(v => v.Month == game.GameMonth && v.Kind == StudioCashKind.Principal &&
                                v.Source == IndustryReplay.StudioKey(equipmentSeller)) &&
                            sellerBook.Vouchers.Count(v => v.Month == game.GameMonth && v.Kind == StudioCashKind.Disposal &&
                                v.Source == line.Id.ToString() && v.Amount == 65_536) == 1 &&
                            Data.Hardware.Lines.Count(asset => asset.CapitalId == lineId) == 1 &&
                            Data.Rivals.Firms.All(f => f.DivestedLines.All(asset => asset.CapitalId != lineId)),
                            "legacy default did not deliver the line and one matching payment to the funded fallback");
                        GD.Print($"COURT legacyPending award={line.Winner} paid={line.Paid:R} month={game.GameMonth} highBidderWallet={high.Money:R}");
                        break;
                    case "rights.json":
                        var ip = Data.Liquidation.Auctions.Single(lot => lot.Kind == CompetitorLotKind.IP);
                        var platform = Data.Liquidation.Auctions.Single(lot => lot.Kind == CompetitorLotKind.Platform);
                        var seller = Data.Population.Active.Single(row => row.Id == ip.Seller).Name;
                        Check(game.GameMonth == 8 && ip.Result == CompetitorLotResult.Open && platform.Result == CompetitorLotResult.Open &&
                            !game.CourtAllowsPlayerIP(ip.Title), "legacy open rights changed");
                        int staffBefore = Studio(seller).EmployeeCount;
                        var namedBefore = Data.Rivals.Scientists.Where(person => person.Employer == seller).Select(person => person.Name).ToHashSet();
                        int teamsBefore = Data.Population.ProcessTeams.Sum(team => team.Workers);
                        Cash.SetCashDuringPlay(64_000_000);
                        Check(game.BidCompetitorCourtLot(ip.Id, 0, 1_000_000) && game.BidCompetitorCourtLot(platform.Id, 0, 1_000_000), "legacy rights bid refused");
                        Month(); Month();
                        Check(ip.Winner == 0 && game.GetNode<GameDevManager>("GameDevManager").AcquiredIPs.Contains(ip.Title) &&
                            platform.Winner == 0 && game.CourtPlatformOwner(seller, int.Parse(platform.Key.Split('/')[1])) == 0, "legacy rights awards changed");
                        var release = Data.Population.Archive.Single(row => row.Id == ip.Seller);
                        int released = staffBefore - namedBefore.Count;
                        Check(release.Staff == staffBefore && namedBefore.Count > 0 && namedBefore.SetEquals(release.NamedStaff) &&
                            Data.Rivals.Scientists.All(person => person.Employer != seller) && released > 0 &&
                            Data.Population.ProcessTeams.Sum(team => team.Workers) - teamsBefore == released,
                            "legacy court did not release named staff and the engineering team");
                        GD.Print($"COURT legacyRights ip={ip.Winner} platform={platform.Winner} month={game.GameMonth} staffReleased={release.Staff} named={release.NamedStaff.Length} processWorkers={released}");
                        break;
                    case "closed.json":
                        const int sellerId = 12;
                        var closure = Data.Population.Archive.Single(row => row.Id == sellerId);
                        var closed = Data.Liquidation.Companies[sellerId];
                        Check(game.GameMonth == 10 && closed.Stage == CompetitorCourtStage.Archived && closed.BankPrincipal == 0 &&
                            closure.UnpaidDebt == 37_526_532 && closed.BadDebt == closure.UnpaidDebt && closure.Works.Length == 6, "legacy closed receipt changed");
                        var winners = Data.Liquidation.Auctions.Where(lot => lot.Seller == sellerId).Select(lot => (lot.Id, lot.Winner, lot.Paid)).ToArray();
                        Month();
                        Check(Data.Population.Archive.Single(row => row.Id == sellerId) == closure &&
                            Data.Liquidation.Auctions.Where(lot => lot.Seller == sellerId).Select(lot => (lot.Id, lot.Winner, lot.Paid)).SequenceEqual(winners),
                            "legacy close replayed settlement");
                        GD.Print($"COURT legacyClosed company={sellerId} badDebt={closed.BadDebt:R} works={closure.Works.Length} awardsStable={winners.Length}");
                        CheckRehire();
                        break;
                }
            } catch (Exception e) {
                GD.PrintErr($"COURT legacy failure file={file} {e}");
                failures.Add(e);
            }
        }
        if (failures.Count > 0) throw new AggregateException("old court slots", failures);
    }
    private static IEnumerable<Voucher> WorkingCapitalVouchers(string name, IEnumerable<Voucher> vouchers)
    {
        string actor = IndustryReplay.StudioKey(name);
        return vouchers.Where(v => v.Id.Actor == actor && v.Id.Business == "principal" && v.Id.Document == "working-capital");
    }

    private static IEnumerable<StudioCashVoucher> BankPrincipalVouchers(StudioCashBook book) =>
        book.Vouchers.Where(v => v.Kind == StudioCashKind.Principal && v.Source == "bank");

    private void CheckOriginalPrincipal(string work, string archive, bool fullWorkout)
    {
        string pending = Path.Combine(work, "original-8000000.json");
        using (var stream = new GZipStream(File.OpenRead(archive), CompressionMode.Decompress))
        using (var file = File.Create(pending)) stream.CopyTo(file);
        Load(pending);
        var account = Data.Liquidation.Companies.Single(c => c.Value.BankPrincipal == OriginalPrincipal && c.Value.TermLoan != null);
        int id = account.Key;
        int auction = Data.Liquidation.Auctions.Single(a => a.Seller == id && a.Kind == CompetitorLotKind.Line).Id;
        string name = Data.Population.Active.Single(c => c.Id == id).Name;
        var loan = account.Value.TermLoan;
        Check(loan.Installments.Count == 6 && loan.ExactPrincipal == OriginalPrincipal, "legacy principal or unpaid installment count changed");

        string replay = Path.Combine(work, "original-8000000-replay.json");
        Save(replay);
        using var original = JsonDocument.Parse(File.ReadAllText(pending));
        using var saved = SaveFileIO.Read(replay);
        var before = original.RootElement.GetProperty("industryCampaign");
        var after = saved.RootElement.GetProperty("industryCampaign");
        JsonElement Contract(JsonElement state) => state.GetProperty("Liquidation").GetProperty("Companies")
            .GetProperty(id.ToString()).GetProperty("InstalmentContract");
        JsonElement CashBook(JsonElement state) => state.GetProperty("Population").GetProperty("Active").EnumerateArray()
            .Single(company => company.GetProperty("Id").GetInt32() == id).GetProperty("CashBook");
        Check(JsonElement.DeepEquals(Contract(before), Contract(after)), "legacy terms or previously billed installments changed on load/save");
        Check(JsonElement.DeepEquals(CashBook(before), CashBook(after)), "legacy wallet vouchers changed on load/save");
        foreach (string field in new[] { "Published", "PreviousReports", "UnobservedReceipts" })
            Check(JsonElement.DeepEquals(before.GetProperty("Economy").GetProperty(field), after.GetProperty("Economy").GetProperty(field)),
                $"legacy regional {field} changed on load/save");
        Load(replay);
        CheckFundedRecovery(work, "original", name, id, auction, fullWorkout: fullWorkout);
    }

    private void CheckSingleBank()
    {
        var company = SelectSingleBankBorrower();
        int id = company.Id;
        var studio = Studio(company.Name);
        var firm = (IndustryRivalFirm)Call("CourtFirm", id);
        var kernel = Data.Kernel;
        var market = kernel.DynamicMarket;
        Check(game.GameMonth == 0 && kernel.Month == 0, "COURT BANK SINGLE requires a fresh opening month");
        game.GameMonth = 1;
        market.Version = DmCoreState.CurrentVersion;
        market.Enterprise = new DmEnterpriseState { EffectiveMonth = 1, LastCommittedMonth = 1 };
        market.Enterprise.Units.Month = 1;
        Call("BindTierOne", company, studio, false);
        studio.Payroll ??= new();
        void PostFixtureIncome(int month)
        {
            game.ReceiveStudioRevenue(studio, 64_000_000, StudioCashKind.Contract, $"test/bank-single/{month}", exact: 64_000_000m);
            Check(studio.FinanceBook.Period(month).Income >= 64_000_000, $"operating income did not post in month {month}");
        }
        PostFixtureIncome(1);
        Call("CloseAuditedStudioAccounts", studio, firm);
        kernel.Month = 1;
        const int principal = 120_000;
        Check(game.DrawCompetitorWorkingCapital(company.Name, principal),
            $"COURT BANK SINGLE underwriting rejected borrower={id} wallet={studio.Wallet.Available} income={studio.FinanceBook.Period(1).Income}");
        var contract = Data.Liquidation.Companies[id];
        long generation = contract.BankContractGeneration;
        string Key(long gen, int month) => FormattableString.Invariant($"rival-bank/{id}/{gen}/{month}");
        var risk = market.Enterprise.Risk;
        string firstKey = Key(generation, 2);
        var firstPending = risk.Pending[firstKey];
        Check(generation > 0 && contract.TermLoan.Installments.Count == 0 && firstPending.At.Month == 2,
            "first bank instruction must be stored before billing");
        // Round-trip the production save objects at their committed boundary. The fixture omits all-market work.
        void ReloadBank(int month)
        {
            contract = JsonSerializer.Deserialize<CompetitorWorkout>(JsonSerializer.Serialize(contract));
            Data.Liquidation.Companies[id] = contract;
            market.Enterprise = JsonSerializer.Deserialize<DmEnterpriseState>(JsonSerializer.Serialize(market.Enterprise));
            risk = market.Enterprise.Risk;
            market.Enterprise.Validate(month);
            Call("ValidateDmRivalBankSave", Data, month);
        }
        ReloadBank(1);
        Check(contract.BankContractGeneration == generation && risk.Pending[firstKey] == firstPending,
            "bank save objects lost their generation or pending instruction");
        int remainingMonths = contract.TermLoan.RemainingMonths;
        for (int month = 2; month <= remainingMonths + 1; month++)
        {
            game.GameMonth = month;
            GD.Print($"COURT BANK MONTH begin month={month} borrower={id}");
            Check(market.Enterprise.Begin(month, kernel.Month), "bank phase did not open");
            Call("SetDmFirmRiskPhase", MonthClosePhase.RivalSettlement);
            PostFixtureIncome(month);
            if (month == 2)
            {
                studio.Payroll.WageBalance += 1000m;
                studio.Payroll.RentBalance += 700m;
                studio.Payroll.F19SocialInsuranceDue += 500m;
            }
            int start = company.CashBook.Vouchers.Count;
            var beforeRegional = Data.Economy.Pending.Count;
            Call("CloseRivalCompanyFinance", company, studio, firm, contract);
            string key = Key(generation, month);
            Check(risk.Receipts.TryGetValue(key, out var receipt) && receipt.Unpaid == 0 && !risk.Pending.ContainsKey(key),
                $"ordinary bank instruction did not settle in month {month}");
            var entries = company.CashBook.Vouchers.Skip(start).ToList();
            var bankPayments = entries.Where(v => v.Source == "bank" && v.ExactAmount is < 0m &&
                v.Kind is StudioCashKind.Principal or StudioCashKind.Interest).ToArray();
            Check(bankPayments.Length > 0 && receipt.Due.Amount == -bankPayments.Sum(v => v.ExactAmount.Value) * 100m &&
                Data.Economy.Pending.Skip(beforeRegional).Where(v => v.Entry is Credit { Repaid: > 0 })
                    .Sum(v => ((Credit)v.Entry).Repaid) == -bankPayments.Where(v => v.Kind == StudioCashKind.Principal).Sum(v => v.ExactAmount.Value),
                $"bank receipt, wallet, and regional principal differ in month {month}");
            if (month == 2)
            {
                int wages = entries.FindIndex(v => v.Kind == StudioCashKind.Payroll && v.Source == "salary" && v.ExactAmount is < 0m);
                int rent = entries.FindIndex(v => v.Kind == StudioCashKind.Expense && v.Source == "rent" && v.ExactAmount is < 0m);
                int insurance = entries.FindIndex(v => v.Kind == StudioCashKind.Expense && v.Source == "salary" && v.ExactAmount is < 0m);
                Check(wages >= 0 && wages < rent && rent < insurance && insurance < entries.IndexOf(bankPayments[0]),
                    "wages, rent, and insurance did not clear before the bank");
            }
            Call("ScheduleDmRivalBankDue", id, contract);
            Call("CloseAuditedStudioAccounts", studio, firm);
            market.Enterprise.Units.Month = month;
            market.Enterprise.Commit(month);
            kernel.Month = month;
            GD.Print($"COURT BANK MONTH end month={month} principal={contract.BankPrincipal} receipt={key}");
        }
        int settledMonth = game.GameMonth;
        var firstReceipt = risk.Receipts[firstKey];
        var finalReceipt = risk.Receipts[Key(generation, settledMonth)];
        int beforeRejectedDraw = company.CashBook.Vouchers.Count;
        Check(contract.TermLoan == null && contract.BankPrincipal == 0 && contract.LastBankBill == settledMonth &&
            !game.DrawCompetitorWorkingCapital(company.Name, principal) &&
            company.CashBook.Vouchers.Count == beforeRejectedDraw, "settled bank slot accepted a second draw in the same month");
        ReloadBank(settledMonth);
        game.GameMonth++;
        Check(game.DrawCompetitorWorkingCapital(company.Name, principal), "production bank refused a next-month draw");
        contract = Data.Liquidation.Companies[id];
        Check(contract.BankContractGeneration == generation + 1 && risk.Pending.ContainsKey(Key(generation + 1, game.GameMonth + 1)) &&
            risk.Receipts[firstKey] == firstReceipt && risk.Receipts[finalReceipt.Due.Id] == finalReceipt,
            "new draw reused or changed a settled contract event");
        GD.Print($"COURT single bank PASS borrower={id} months={remainingMonths} oldGeneration={generation} newGeneration={contract.BankContractGeneration}");
    }

    private CompetitorLegalCompany SelectSingleBankBorrower()
    {
        var studios = game.GetNode<CompetitorAI>("CompetitorAI").Studios
            .ToDictionary(studio => studio.Name, StringComparer.Ordinal);
        CompetitorLegalCompany Pick(string source)
        {
            var active = Data.Population.Active.Where(company => company.Id > 0).OrderBy(company => company.Id).ToArray();
            var full = active.Where(company => company.Tier == CompetitorTier.Full).ToArray();
            var marketFirms = full.Select(company => (Company: company, Firm: (IndustryRivalFirm)Call("CourtFirm", company.Id)))
                .Where(row => row.Firm != null).ToArray();
            var independent = marketFirms.Where(row => row.Company.ParentId < 0 && string.IsNullOrEmpty(row.Firm.Parent))
                .Select(row => row.Company).ToArray();
            var operating = independent.Where(company => studios.GetValueOrDefault(company.Name) is { IsOperating: true }).ToArray();
            var eligible = operating.Where(company => studios[company.Name] is { IsAcquired: false } studio &&
                !game.ControlsCorporateStudio(studio) && !game.CourtFrozen(company.Name) &&
                Data.CompanyFinance.GetValueOrDefault(company.Id) is not { CanRaiseCapital: false } &&
                GameManager.RivalBankSlotAvailable(Data.Liquidation.Companies.GetValueOrDefault(company.Id), game.GameMonth)).ToArray();
            GD.Print($"COURT BANK SINGLE roster source={source} active={active.Length} full={full.Length} withFirm={marketFirms.Length} independent={independent.Length} operating={operating.Length} eligible={eligible.Length}");
            return eligible.FirstOrDefault();
        }

        Call("RegisterOpeningMarketRivals");
        if (Pick("opening") is { } opening) return opening;

        // Use a real operating studio and the production market and legal registration path.
        var operatingStudios = studios.Values.Where(studio => studio.IsOperating && studio.EmployeeCount > 0).ToArray();
        var independentStudios = operatingStudios.Where(studio => !studio.IsAcquired && !game.ControlsCorporateStudio(studio) &&
            !game.CourtFrozen(studio.Name)).ToArray();
        var unregistered = independentStudios.Where(studio => Data.Rivals.Firms.All(firm => firm.Name != studio.Name) &&
            Data.Population.Archive.All(company => company.Name != studio.Name) &&
            !Data.Population.Active.Any(company => company.Name == studio.Name && (company.ParentId >= 0 || company.SoftwareOnly)) &&
            Data.CompanyFinance.GetValueOrDefault(game.CompetitorCompanyId(studio.Name)) is not { CanRaiseCapital: false } &&
            GameManager.RivalBankSlotAvailable(Data.Liquidation.Companies.GetValueOrDefault(game.CompetitorCompanyId(studio.Name)),
                game.GameMonth)).OrderBy(studio => studio.Name, StringComparer.Ordinal).ToArray();
        GD.Print($"COURT BANK SINGLE registration studios={studios.Count} operatingWithStaff={operatingStudios.Length} independent={independentStudios.Length} unregistered={unregistered.Length}");
        var founder = unregistered.FirstOrDefault() ?? throw new InvalidOperationException("COURT BANK SINGLE has no eligible operating founder; see roster and registration counts");
        founder.PostCash(16_000_000, StudioCashKind.PaidIn, "test/bank-single/fixture-capital", exact: 16_000_000m);
        int lead = IndustryHardwareDesign.LeadMonths(IndustryBid.Economy);
        Check((bool)Call("CanFundOpeningOffice", founder, lead), "COURT BANK SINGLE funded founder did not meet opening office requirements");
        Call("AddRival", founder, "follower", "studio", game.GameMonth / 3, 0);
        return Pick("production-registration") ?? throw new InvalidOperationException("COURT BANK SINGLE registration produced no eligible borrower; see roster counts");
    }

    private string OrdinaryBankIneligibility(CompetitorLegalCompany company, AIStudio studio, IndustryRivalFirm firm)
    {
        int id = company.Id;
        if ((bool)Call("CanFinanceCompany", id, null) == false || company.ParentId >= 0 || firm?.Parent.Length > 0)
            return "not-independent-financeable";
        if (studio is not { Audited: true, Payroll: not null, EmployeeCount: > 0 })
            return "missing-audited-payroll";
        var finance = game.GetCompanyFinance(id);
        if (!finance.CanRaiseCapital || finance.StopsNewBankLoans) return "finance-phase-or-lending-suspension";
        var workout = Data.Liquidation.Companies.GetValueOrDefault(id);
        if (workout is { BankCalled: true } || workout is { CoverageBreach: true } ||
            !GameManager.RivalBankSlotAvailable(workout, game.GameMonth) ||
            workout is { Stage: not (CompetitorCourtStage.Monitoring or CompetitorCourtStage.Recovered) })
            return "court-or-bank-slot";
        return null;
    }

    private double TraceOrdinaryBankQuote(string role, int id, AIStudio studio, IndustryRivalFirm firm, float request)
    {
        var workout = Data.Liquidation.Companies.GetValueOrDefault(id);
        var finance = game.GetCompanyFinance(id);
        int through = game.KernelLastStatement?.Month ?? Data.Kernel.Month;
        var rows = (List<StudioFinanceMonth>)Call("ClosedStudioAccounts", studio, through);
        double ebitda = rows.Where(row => row.Month > through - 12).Sum(row => row.Income - row.OperatingCost) / 4;
        var (nav, debt) = ((double, double))Call("TierOneAssets", studio);
        var (rate, available, breach, stop) = ((double, double, bool, bool))Call("CourtCredit", studio, firm, workout ?? new CompetitorWorkout(), (double)request);
        var (_, _, credit, _, _) = ((double, double, double, bool, bool))Call("StudioCapitalQuote", studio, (double)request, through);
        var (surplus, service, _) = ((double, double, double))Call("CorporateDebtEvidence", id, studio, rate);
        bool privateEquityAllowed = (bool)Call("F22PrivateEquityDebtAllowed", id, studio, (double)request);
        var area = (Area)Call("BankArea", studio.Name);
        var region = (RegionalClose)Call("EconomicRegion", area.ToString());
        GD.Print(FormattableString.Invariant($"COURT BANK QUOTE role={role} company={id} month={game.GameMonth} through={through} requested={request:R} available={available:R} rawCredit={credit:R} rate={rate:R} region={area} creditEase={region?.CreditEase ?? 1m} ebitda={ebitda:R} nav={nav:R} debt={debt:R} wallet={studio.Wallet.Available} surplus={surplus:R} debtService={service:R} privateEquityAllowed={privateEquityAllowed}"));
        GD.Print($"COURT BANK STATUS role={role} company={id} stop={stop} breach={breach} priorBreach={workout?.CoverageBreach} bankPrincipal={workout?.BankPrincipal} termLoan={workout?.TermLoan != null} bankCalled={workout?.BankCalled} slotAvailable={GameManager.RivalBankSlotAvailable(workout, game.GameMonth)} court={workout?.Stage} finance={finance.Phase} lendingSuspended={finance.LendingSuspended} stopsNewBankLoans={finance.StopsNewBankLoans} recoveryStatements={finance.GoodStatements} eligibility={OrdinaryBankIneligibility(Data.Population.Active.Single(company => company.Id == id), studio, firm) ?? "eligible"}");
        return available;
    }

    private AIStudio DrawOrdinaryBankLoan(IndustryRivalFirm seller, IndustryRivalFirm buyer)
    {
        const float request = 120_000;
        const decimal income = 64_000_000m;
        const int preparedLimit = 8;
        var sellerStudio = Studio(seller.Name);
        int sellerId = game.CompetitorCompanyId(seller.Name);
        var studios = game.GetNode<CompetitorAI>("CompetitorAI").OperatingStudios.ToLookup(studio => studio.Name, StringComparer.Ordinal);
        var firms = Data.Rivals.Firms.ToDictionary(firm => firm.Name);
        var rejections = new SortedDictionary<string, int>(StringComparer.Ordinal);
        void Reject(string reason) => rejections[reason] = rejections.GetValueOrDefault(reason) + 1;
        string Summary() => string.Join(",", rejections.Select(pair => $"{pair.Key}={pair.Value}"));
        var prepared = new List<(CompetitorLegalCompany Company, AIStudio Studio)>();
        foreach (var company in Data.Population.Active.Where(company => company.Id > 0).OrderBy(company => company.Id))
        {
            if (company.Name == seller.Name || company.Name == buyer.Name) { Reject("court-role"); continue; }
            var studio = studios[company.Name].SingleOrDefault();
            string reason = OrdinaryBankIneligibility(company, studio, firms.GetValueOrDefault(company.Name));
            if (reason != null) { Reject(reason); continue; }
            if (prepared.Count == preparedLimit) { Reject("outside-fixture-limit"); continue; }
            prepared.Add((company, studio));
        }
        GD.Print($"COURT BANK roster month={game.GameMonth} prepared={string.Join(",", prepared.Select(row => row.Company.Id))} excluded={Summary()}");

        int incomeMonth = game.GameMonth + 1;
        foreach (var studio in prepared.Select(row => row.Studio).Prepend(sellerStudio))
            game.ReceiveStudioRevenue(studio, (float)income, StudioCashKind.Contract, "test/court-credit", exact: income);
        Month();
        Check(sellerStudio.FinanceBook.Months.Any(row => row.Month == incomeMonth && row.Income >= (double)income),
            "original seller contract receipt did not reach the closed month");
        decimal adjustment = new StudioWallet(100_000, 0).ChangeFrom(sellerStudio.Wallet);
        sellerStudio.PostCash((double)adjustment, StudioCashKind.Expense, "test/court-scenario", exact: adjustment);
        TraceOrdinaryBankQuote("original-seller", sellerId, sellerStudio, seller, (float)OriginalPrincipal);

        rejections.Clear();
        foreach (var (company, studio) in prepared)
        {
            var firm = firms.GetValueOrDefault(company.Name);
            string reason = OrdinaryBankIneligibility(company, studio, firm);
            double available = TraceOrdinaryBankQuote("candidate", company.Id, studio, firm, request);
            if (reason != null) { Reject(reason); continue; }
            Check(studio.FinanceBook.Months.Any(row => row.Month == incomeMonth && row.Income >= (double)income),
                $"ordinary bank fixture income was not closed for company {company.Id}");
            if (available < request) { Reject("quote-below-request"); continue; }

            var opening = studio.Wallet;
            var book = studio.CashCompany.CashBook;
            int firstVoucher = book.Vouchers.Count;
            int firstRegional = Data.Economy.Pending.Count;
            if (!game.DrawCompetitorWorkingCapital(company.Name, request))
            {
                Reject("production-underwriting-rejected");
                GD.Print($"COURT BANK applicant rejected company={company.Id} requested={request}");
                continue;
            }
            var workout = Data.Liquidation.Companies[company.Id];
            var draw = book.Vouchers.Skip(firstVoucher).Single(v => v.Kind == StudioCashKind.Loan && v.Source == "bank");
            Check(workout.BankPrincipal == (decimal)request && workout.TermLoan?.ExactPrincipal == (decimal)request &&
                studio.Wallet.ChangeFrom(opening) == (decimal)request && draw.ExactAmount == (decimal)request,
                "ordinary bank advance did not reach the contract and wallet as exact principal");
            var regional = WorkingCapitalVouchers(company.Name, Data.Economy.Pending.Skip(firstRegional)).Single();
            Check(regional.Entry is Credit credit && credit.Drawn == (decimal)request,
                "ordinary bank advance did not post a regional principal receipt");
            GD.Print($"COURT BANK advance company={company.Id} walletVoucher={firstVoucher} exact={draw.ExactAmount} regional={regional.Id} excluded={Summary()}");
            return studio;
        }
        throw new InvalidOperationException($"ordinary bank found no eligible borrower among {prepared.Count} prepared companies after close: {Summary()}");
    }

    private void CheckOrdinaryBank(string work)
    {
        GD.Print("COURT BANK MIGRATION begin");
        var (seller, buyer) = OpenCourtActors();
        var studio = DrawOrdinaryBankLoan(seller, buyer);
        string name = studio.Name;
        int id = game.CompetitorCompanyId(name);
        int dueMonth = game.GameMonth + 1;
        var workout = Data.Liquidation.Companies[id];
        long generation = workout.BankContractGeneration;
        string key = FormattableString.Invariant($"rival-bank/{id}/{generation}/{dueMonth}");
        var pending = Data.Kernel.DynamicMarket.Enterprise.Risk.Pending[key];
        Check(workout.TermLoan.Installments.Count == 0 && pending.At.Month == dueMonth, "AI advance did not register before the first bill");
        string save = Path.Combine(work, "ordinary-bank.json");
        Save(save);
        Load(save);
        studio = Studio(name);
        workout = Data.Liquidation.Companies[id];
        Check(workout.BankContractGeneration == generation && Data.Kernel.DynamicMarket.Enterprise.Risk.Pending[key] == pending,
            "AI bank generation or pending event changed on reload");
        FundFixture(studio, 12_000_000);
        studio.Payroll.WageBalance += 1000;
        studio.Payroll.F19SocialInsuranceDue += 500;
        Month();
        var risk = Data.Kernel.DynamicMarket.Enterprise.Risk;
        var receipt = risk.Receipts[key];
        var entries = studio.CashCompany.CashBook.Vouchers.Where(v => v.Month == dueMonth).ToList();
        int debit = entries.FindIndex(v => v.Source == "bank" && v.ExactAmount is < 0m && v.Kind == StudioCashKind.Interest);
        int wages = entries.FindIndex(v => v.Source == "salary" && v.ExactAmount is < 0m && v.Kind == StudioCashKind.Payroll);
        int insurance = entries.FindIndex(v => v.Source == "salary" && v.ExactAmount is < 0m && v.Kind == StudioCashKind.Expense);
        decimal bankPaid = -entries.Where(v => v.Source == "bank" && v.ExactAmount is < 0m &&
            v.Kind is StudioCashKind.Interest or StudioCashKind.Principal).Sum(v => v.ExactAmount.Value);
        Check(wages >= 0 && insurance > wages && debit > insurance && bankPaid > 0 && receipt.Unpaid == 0 &&
            receipt.Due.Amount - receipt.Unpaid == bankPaid * 100m && !risk.Pending.ContainsKey(key),
            "wages and insurance must post before the exact normal-bank payment");
        GD.Print($"COURT BANK ordinary payment company={id} receipt={key} due={receipt.Due.Amount} unpaid={receipt.Unpaid} paid={bankPaid} wagesIndex={wages} insuranceIndex={insurance} interestIndex={debit}");
        Save(save);
        Load(save);
        Check(Data.Kernel.DynamicMarket.Enterprise.Risk.Receipts[key] == receipt, "ordinary bank receipt changed on reload");
        workout = Data.Liquidation.Companies[id];
        // Simulate a replacement inside the same posting month while an old future instruction still exists.
        string oldNext = FormattableString.Invariant($"rival-bank/{id}/{generation}/{dueMonth + 1}");
        Check(Data.Kernel.DynamicMarket.Enterprise.Risk.Pending.ContainsKey(oldNext), "no original future event to retire");
        var replacement = new LoanSystem();
        Check(replacement.SignTerms(1200, 1200, .01f, underwrite: _ => (1200, .12)), "replacement terms");
        Check(!GameManager.RivalBankSlotAvailable(workout, dueMonth), "an old outstanding contract must block a new loan");
        workout.TermLoan = null;
        workout.BankPrincipal = 0;
        Check(!GameManager.RivalBankSlotAvailable(workout, dueMonth) &&
            GameManager.RivalBankSlotAvailable(workout, dueMonth + 1), "same-month reborrow must remain blocked after settlement");
        workout.TermLoan = replacement;
        workout.BankPrincipal = replacement.ExactPrincipal;
        Call("ScheduleDmRivalBankDue", id, workout);
        risk = Data.Kernel.DynamicMarket.Enterprise.Risk;
        string newNext = FormattableString.Invariant($"rival-bank/{id}/{workout.BankContractGeneration}/{dueMonth + 1}");
        Check(newNext != oldNext && !risk.Pending.ContainsKey(oldNext) && risk.Pending.ContainsKey(newNext) &&
            risk.Receipts[key] == receipt, "replacement reused the old contract instruction or receipt");
        CheckBankLifecycle(save, name, id, workout, newNext, receipt);
        GD.Print("COURT ordinary bank PASS");
    }

    private void CheckBankLifecycle(string save, string name, int id, CompetitorWorkout workout, string pendingId, DmFirmHardReceipt receipt)
    {
        int month = game.GameMonth;
        var risk = Data.Kernel.DynamicMarket.Enterprise.Risk;
        var pending = risk.Pending[pendingId];
        var loan = workout.TermLoan;
        var finance = Data.CompanyFinance[id];
        void Reject(string label)
        {
            try { Call("ValidateDmRivalBankSave", Data, month); }
            catch (TargetInvocationException error) when (error.InnerException is JsonException) { return; }
            throw new InvalidOperationException(label);
        }
        Call("ValidateDmRivalBankSave", Data, month);
        int lastBill = workout.LastBankBill;
        workout.LastBankBill = month + 1;
        Reject("future AI billing watermark accepted");
        workout.LastBankBill = lastBill;
        var futureLoan = new LoanSystem();
        Check(futureLoan.SignTerms(1200, 1200, .01f, underwrite: _ => (1200, .12)), "future fixture terms");
        futureLoan.BillNext(month + 1);
        var futureWorkout = new CompetitorWorkout { BankPrincipal = futureLoan.ExactPrincipal, TermLoan = futureLoan };
        Data.Liquidation.Companies[id] = futureWorkout;
        Reject("future identified AI installment accepted");
        Data.Liquidation.Companies[id] = workout;
        var legacyJson = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(workout)).AsObject();
        legacyJson.Remove("BankContractGeneration");
        var legacy = legacyJson.Deserialize<CompetitorWorkout>();
        var originalInstallments = legacy.TermLoan.Installments.ToArray();
        Check(legacy.BankContractGeneration == 0, "legacy fixture unexpectedly carries a contract generation");
        risk.ClearDue(pending);
        Data.Liquidation.Companies[id] = legacy;
        Call("ValidateDmRivalBankSave", Data, month);
        Check(legacy.BankContractGeneration == 0, "candidate validation mutated a legacy contract");
        Call("ScheduleDmRivalBankDue", id, legacy);
        var legacyDue = risk.Pending.Values.Single(row => row.Account.CompanyId == id && row.Source == pending.Source);
        Call("ScheduleDmRivalBankDue", id, legacy);
        Check(legacy.BankContractGeneration == 1 && legacy.TermLoan.Installments.SequenceEqual(originalInstallments) &&
            ReferenceEquals(risk.Pending[legacyDue.Id], legacyDue), "legacy initialization altered existing arrears or registered twice");
        risk.ClearDue(legacyDue);
        Data.Liquidation.Companies[id] = workout;
        pending = risk.QueueDue(pending.Id, pending.Account, pending.At, pending.Amount, pending.Source);
        risk.Pending.Remove(pendingId);
        string incorrectId = FormattableString.Invariant($"rival-bank/{id}/{workout.BankContractGeneration + 1}/{month + 1}");
        risk.Pending.Add(incorrectId, pending with { Id = incorrectId });
        Reject("foreign AI contract generation accepted");
        risk.Pending.Remove(incorrectId);
        risk.Pending.Add(pendingId, pending);
        Check(finance.StartWorkout(month - CompanyFinanceRules.RestructuringMonths, 1), "fixture failed to freeze bank debtor");
        Reject("frozen AI bank instruction accepted");
        Call("ApplyCompanyFinancePhase", id, Studio(name), CompanyFinancePhase.Restructuring);
        Check(!risk.Pending.ContainsKey(pendingId) && workout.TermLoan == loan && !workout.BankCalled,
            "freezing ordinary payments must preserve the bank claim until acceleration");
        var company = Data.Population.Active.Single(c => c.Id == id);
        Call("StartWorkout", company, Studio(name), Call("CourtFirm", id), workout);
        Check(workout.Stage == CompetitorCourtStage.Divestment && !risk.Pending.ContainsKey(pendingId) &&
            workout.TermLoan == loan && !workout.BankCalled, "divestment changed the uncalled contract");
        finance.Observe(month + 1, unpaid: false, bondDefault: false, valuation: 0, fundedForecast: true);
        Call("ApplyCompanyFinancePhase", id, Studio(name), CompanyFinancePhase.Healthy);
        var recovered = risk.Pending[pendingId];
        Call("ScheduleDmRivalBankDue", id, workout);
        Check(workout.Stage == CompetitorCourtStage.Recovered && ReferenceEquals(risk.Pending[pendingId], recovered),
            "recovery did not requeue exactly one existing-contract installment");
        Check(finance.StartWorkout(month, 1_000_000), "fixture failed to reopen restructuring");
        Call("StartWorkout", company, Studio(name), Call("CourtFirm", id), workout);
        risk.Pending.Add(pendingId, pending);
        Call("CallStudioPrincipal", name, workout);
        Call("CallStudioPrincipal", name, workout);
        Check(workout.BankCalled && workout.TermLoan == loan && !risk.Pending.ContainsKey(pendingId) &&
            risk.Receipts[receipt.Due.Id] == receipt, "acceleration changed existing loan or historical receipt");
        Call("ScheduleDmRivalBankDue", id, workout);
        Check(!risk.Pending.ContainsKey(pendingId), "an accelerated loan was rescheduled");
        // Exercise conversion while financial restructuring is active but the asset docket is not open.
        workout.Stage = CompetitorCourtStage.Monitoring;
        Check(game.TryChooseCompanyWorkout(id, CompanyWorkoutPlan.DebtForEquity) && workout.TermLoan == null &&
            workout.BankPrincipal == 0 && !risk.Pending.ContainsKey(pendingId), "conversion did not extinguish the loan without a new event");
        Save(save);
        Load(save);
        Load(save);
        Check(Data.Liquidation.Companies[id].BankCalled && Data.Liquidation.Companies[id].TermLoan == null &&
            Data.Kernel.DynamicMarket.Enterprise.Risk.Receipts[receipt.Due.Id] == receipt &&
            !Data.Kernel.DynamicMarket.Enterprise.Risk.Pending.ContainsKey(pendingId), "repeated reload resurrected accelerated instructions");
    }

    private void CheckFreshPrincipal(string work)
    {
        var (seller, _) = OpenCourtActors();
        string name = seller.Name;
        int id = game.CompetitorCompanyId(name);
        var studio = Studio(name);
        var signingCredit = DrawOriginalPrincipal(studio, seller);
        var account = Data.Liquidation.Companies[id];
        var line = new IndustryHardwareLine { CapitalId = ++Data.Kernel.Finance.LastLineId, Process = 1 };
        seller.DivestedLines.Add(line);
        var priorCredit = new List<Voucher>();
        int deadline = game.GameMonth + 6;
        while (game.GameMonth < deadline && account.Stage == CompetitorCourtStage.Monitoring) {
            FundFixture(studio, -8_000_000);
            Month();
            priorCredit.AddRange(WorkingCapitalVouchers(name, Data.Economy.Published.Applied));
        }
        Check(priorCredit.Contains(signingCredit), "fresh draw was not published by the regional close");
        var company = Data.Population.Active.Single(c => c.Id == id);
        Check(company.Tier == CompetitorTier.Full && studio.IsOperating && seller.Parent.Length == 0,
            "fresh court fixture lost the independent full-tier borrower before settlement");
        if (account.Stage == CompetitorCourtStage.Monitoring) {
            // Enter the production workout from a controlled point in the payment schedule.
            Call("StartWorkout", company, studio, seller, account);
        }
        Check(account.Stage == CompetitorCourtStage.Divestment, "fresh principal fixture did not enter divestment");
        int auction = Data.Liquidation.Auctions.Single(lot => lot.Seller == id && lot.Kind == CompetitorLotKind.Line &&
            lot.Key == line.CapitalId.ToString() && lot.Result == CompetitorLotResult.Open).Id;
        string pending = Path.Combine(work, "principal-fresh-pending.json");
        Save(pending);
        Load(pending);
        CheckFundedRecovery(work, "fresh", name, id, auction, priorCredit, fullWorkout: false);
    }

    private void CheckFundedRecovery(string work, string scenario, string name, int id, int auction,
        IReadOnlyList<Voucher> priorCredit = null, bool fullWorkout = true)
    {
        // The older docket has an established funded bid. The isolated fresh case uses a contract receipt.
        bool contractFunding = !fullWorkout && scenario == "fresh";
        int retained = Studio(name).Releases.Count;
        var recoveryWallet = Studio(name).CashCompany.CashBook;
        var recovery = Data.Liquidation.Companies[id];
        var rescueClaims = scenario == "original" ? Data.Diplomacy.Peers(id)
            .Select(lenderId => (Lender: Data.Diplomacy.Company(lenderId), Note: Data.Diplomacy.PairById(id, lenderId)))
            .Where(pair => pair.Lender != null && pair.Note is { KnightLoan: > 0 } && pair.Note.Borrower == name)
            .Select(pair => (pair.Lender.Name, pair.Note, Signed: pair.Note.KnightLoan)).ToArray() : [];
        if (scenario == "original") Check(rescueClaims.Length == 1 && rescueClaims[0].Signed == 65_536,
            "legacy rescue claim did not survive load");
        var loan = recovery.TermLoan;
        var region = recovery.BankRegion;
        var openingInstallments = loan.Installments.Select(row => row.Capital).ToArray();
        decimal openingBilled = openingInstallments.Sum();
        Check(loan.ExactPrincipal == OriginalPrincipal && recovery.BankPrincipal == OriginalPrincipal && recovery.BankRecovery == 0 &&
            !recovery.BankCalled && region.HasValue && openingBilled > 0 && openingBilled < OriginalPrincipal,
            "funded recovery needs an outstanding, partially billed original contract");

        var repaymentCredit = new List<Voucher>();
        var sale = Data.Liquidation.Auctions.Single(lot => lot.Id == auction);
        if (!contractFunding) {
            Cash.SetCashDuringPlay(100_000_000);
            Check(game.BidCompetitorCourtLot(auction, 0, 60_000_000), "recovery offer");
        }
        while (game.GameMonth < sale.ClosedAt) {
            if (contractFunding && game.GameMonth + 1 == sale.ClosedAt) {
                var borrower = Studio(name);
                game.ReceiveStudioRevenue(borrower, 60_000_000, StudioCashKind.Contract, "test/court-principal-funding");
                Check(borrower.Wallet.Available > loan.Payoff && recovery.TermLoan == loan && recovery.BankRecovery == 0,
                    "fresh contract receipt did not fund the pending court settlement");
            }
            Month();
            repaymentCredit.AddRange(WorkingCapitalVouchers(name, Data.Economy.Published.Applied));
        }
        Check(contractFunding || sale.Result == CompetitorLotResult.Sold && sale.Winner == 0 && sale.Paid > 0,
            "court did not fund the repayment from the player's winning bid");
        var creditVouchers = (priorCredit ?? Enumerable.Empty<Voucher>()).Concat(repaymentCredit).ToArray();
        Check(creditVouchers.All(v => v.Area == region && v.Entry is Credit { ContractBasis: true, WrittenOff: 0, Converted: 0, Prepaid: 0 }),
            "working capital used an unexpected region, receipt type, or disposition");
        var credit = creditVouchers.Select(v => (Credit)v.Entry).ToArray();
        decimal scheduled = credit.Sum(v => v.Due);
        decimal accelerated = credit.Sum(v => v.Accelerated);
        // The legacy snapshot retains its posted history. Its opening billed balance carries into the new close.
        decimal carriedBilled = priorCredit == null ? openingBilled : 0;
        Check(priorCredit == null || (credit.Sum(v => v.Drawn) == OriginalPrincipal && priorCredit
            .Select(v => ((Credit)v.Entry).Due).Where(due => due > 0).SequenceEqual(openingInstallments)),
            "fresh regional draw or individual scheduled principal disagrees with the saved contract");
        Check(credit.Count(v => v.Accelerated > 0) == 1 && carriedBilled + scheduled + accelerated == OriginalPrincipal,
            $"regional called principal differs: carried={carriedBilled:R} scheduled={scheduled:R} accelerated={accelerated:R}");

        var principalVouchers = BankPrincipalVouchers(recoveryWallet).ToArray();
        var regionalPayments = creditVouchers.Where(v => ((Credit)v.Entry).Repaid > 0)
            .Select(v => (Month: v.Id.Close, Paid: ((Credit)v.Entry).Repaid)).ToArray();
        Check(regionalPayments.Take(openingInstallments.Length).Select(v => v.Paid).SequenceEqual(openingInstallments),
            "court repayment changed the principal of previously billed installments");
        Check(principalVouchers.Length > 1 && principalVouchers.All(v => v.ExactAmount < 0) &&
            regionalPayments.SequenceEqual(principalVouchers.Select(v => (v.Month, Paid: -v.ExactAmount.Value))),
            "regional principal receipts do not match exact bank wallet debits by month and amount");
        decimal regionalPrincipal = credit.Sum(v => v.Repaid);
        decimal postedPrincipal = -principalVouchers.Sum(v => v.ExactAmount.Value);
        decimal walletPrincipal = 0;
        var wallet = new StudioWallet(recoveryWallet.Opening, recoveryWallet.OpeningRemainder);
        foreach (var voucher in recoveryWallet.Vouchers) {
            var next = wallet.Post(voucher.Amount, voucher.Round, voucher.ExactAmount);
            if (voucher.Kind == StudioCashKind.Principal && voucher.Source == "bank") {
                decimal debit = -next.ChangeFrom(wallet);
                Check(debit == -voucher.ExactAmount, $"wallet lost principal precision in month {voucher.Month}: {debit:R}");
                walletPrincipal += debit;
            }
            wallet = next;
        }
        Check(wallet == Studio(name).Wallet && wallet == recoveryWallet.ExpectedWallet && wallet == recoveryWallet.ReplayWallet(), "recovery voucher replay disagrees with live postings");
        Check(regionalPrincipal == OriginalPrincipal && postedPrincipal == OriginalPrincipal && walletPrincipal == OriginalPrincipal &&
            recovery.BankRecovery == OriginalPrincipal, "regional receipts, wallet principal and court recovery must reconcile to the signed principal");
        GD.Print($"COURT recoveryPrincipal scenario={scenario} signed={OriginalPrincipal:R} carriedBilled={carriedBilled:R} scheduled={scheduled:R} accelerated={accelerated:R} regionalRepaid={regionalPrincipal:R} posted={postedPrincipal:R} walletDebit={walletPrincipal:R} courtRecovered={recovery.BankRecovery:R} vouchers={principalVouchers.Length} funding={(contractFunding ? "contract" : "auction")} stage={recovery.Stage}");
        Check(recovery.BankCalled && recovery.BankPrincipal == 0 && recovery.TermLoan == null,
            $"bank contract remained open after funded court settlement: stage={recovery.Stage} principal={recovery.BankPrincipal:R}");
        IEnumerable<StudioCashVoucher> RescueVouchers(StudioCashBook book, string otherParty, decimal amount) =>
            book.Vouchers.Where(v => v.Kind == StudioCashKind.Principal && v.Source == IndustryReplay.StudioKey(otherParty) && v.ExactAmount == amount);
        foreach (var (lender, note, signed) in rescueClaims) {
            var borrowerDebit = RescueVouchers(recoveryWallet, lender, -(decimal)signed).Single();
            var lenderReceipt = RescueVouchers(Studio(lender).CashCompany.CashBook, name, (decimal)signed).Single();
            Check(note.KnightLoan == 0 && borrowerDebit.Month == game.GameMonth && lenderReceipt.Month == game.GameMonth &&
                !Data.Liquidation.Auctions.Any(a => a.Seller == id && a.Result == CompetitorLotResult.Open),
                "legacy court advanced before the bilateral rescue repayment and asset docket closed");
            GD.Print($"COURT rescueSettled debtor={id} lender={game.CompetitorCompanyId(lender)} debit={borrowerDebit.ExactAmount:R} receipt={lenderReceipt.ExactAmount:R} stage={recovery.Stage}");
        }
        if (fullWorkout && scenario == "fresh" && recovery.Stage == CompetitorCourtStage.Divestment) {
            // A later quarterly workout can leave ordinary title payments or factory invoices in flight.
            var manufacturer = Data.Rivals.Firms.Single(f => f.Name == name).Manufacturing;
            var studio = Studio(name);
            bool HasPendingReceipts() => studio.HasPendingTitlePayments() || manufacturer.Pipeline > 0 || manufacturer.Dealers.Invoices.Count > 0;
            Check(HasPendingReceipts() && !Data.Liquidation.Auctions.Any(a => a.Seller == id && a.Result == CompetitorLotResult.Open),
                "the funded case stayed in divestment without outstanding receivables");
            GD.Print($"COURT recoveryAwaitingReceipts month={game.GameMonth} stage={recovery.Stage} titlePayments={studio.HasPendingTitlePayments()} factoryPipeline={manufacturer.Pipeline} dealerInvoices={manufacturer.Dealers.Invoices.Count}");
            int deadline = game.GameMonth + 12;
            while (game.GameMonth < deadline && recovery.Stage == CompetitorCourtStage.Divestment) {
                Month();
                Check(!WorkingCapitalVouchers(name, Data.Economy.Published.Applied).Any() &&
                    BankPrincipalVouchers(recoveryWallet).SequenceEqual(principalVouchers), "waiting for receivables rebooked bank principal");
            }
        }
        if (fullWorkout) {
            var survivor = Data.Population.Active.Single(r => r.Id == id);
            Check(survivor.Tier == CompetitorTier.Specialist && survivor.SoftwareOnly && Studio(name).IsOperating &&
                recovery.Stage == CompetitorCourtStage.Recovered && Studio(name).Releases.Count >= retained,
                $"failed funded workout: stage={recovery.Stage} principal={recovery.BankPrincipal:R}");
            var toxic = Data.Liquidation.Auctions.Single(a => a.Seller == id && a.Reserve < 0);
            Check(toxic.Paid < 0 && toxic.Result == CompetitorLotResult.Sold, "negative reserve was not paid out of funded seller");
            GD.Print($"COURT toxic division book={toxic.Book:R} liability={toxic.Liability:R} signedPrice={toxic.Paid:R}");
            GD.Print($"COURT recovered company={id} tier={survivor.Tier} bankRepaid={recovery.BankRecovery:R} retainedReleases={retained} staff={Studio(name).EmployeeCount}");
        }

        var closingStage = recovery.Stage;
        // A recovered specialist retains its audited period without binding it to the live studio.
        IEnumerable<StudioCashVoucher> SavedPrincipalVouchers() =>
            BankPrincipalVouchers(Data.Population.Active.Single(company => company.Id == id).CashBook);
        string closed = Path.Combine(work, $"principal-{scenario}-closed.json");
        Save(closed);
        Load(closed);
        var finalCredit = repaymentCredit.Where(v => v.Id.Close == game.GameMonth);
        Check(WorkingCapitalVouchers(name, Data.Economy.Published.Applied).SequenceEqual(finalCredit),
            "closed regional credit vouchers changed on reload");
        Check(SavedPrincipalVouchers()
            .SequenceEqual(principalVouchers), "closed bank wallet vouchers changed on reload");
        Month();
        var reloaded = Data.Liquidation.Companies[id];
        Check(reloaded.Stage == closingStage && reloaded.BankPrincipal == 0 && reloaded.TermLoan == null &&
            reloaded.BankRecovery == OriginalPrincipal && !WorkingCapitalVouchers(name, Data.Economy.Published.Applied).Any() &&
            SavedPrincipalVouchers()
                .SequenceEqual(principalVouchers), "reloaded court replay posted a duplicate principal settlement");
        foreach (var (lender, _, signed) in rescueClaims) {
            int lenderId = game.CompetitorCompanyId(lender);
            var borrowerBook = Data.Population.Active.Single(company => company.Id == id).CashBook;
            Check(Data.Diplomacy.PairById(id, lenderId) is { KnightLoan: 0 } &&
                RescueVouchers(borrowerBook, lender, -(decimal)signed).Count() == 1 &&
                RescueVouchers(Studio(lender).CashCompany.CashBook, name, (decimal)signed).Count() == 1,
                "the court rescue repayment was lost or repeated after reload");
        }
        GD.Print($"COURT principalReload scenario={scenario} month={game.GameMonth} courtRecovered={reloaded.BankRecovery:R} newRegionalVouchers=0 newPrincipalVouchers=0");
    }
    private Voucher DrawOriginalPrincipal(AIStudio s, IndustryRivalFirm seller)
    {
        string name = seller.Name;
        const int principal = (int)OriginalPrincipal;
        // Post a controlled contract receipt to the operating wallet and let the normal close recognize it.
        // The current bank reads closed accounts and no longer underwrites from LastQuarterProfit.
        float openingWallet = s.Money;
        game.ReceiveStudioRevenue(s, 64_000_000, StudioCashKind.Contract, "test/court-credit");
        double receipt = (double)s.Money - openingWallet;
        int receiptMonth = game.GameMonth + 1;
        Month();
        var income = s.FinanceBook.Months.Single(row => row.Month == receiptMonth).Income;
        Check(income >= receipt && receipt >= 63_999_990, $"contract receipt did not reach the closed month: {income:R}");
        // Signing must start from the exact test balance even when earlier operating receipts left a wallet remainder.
        decimal adjustment = new StudioWallet(100_000, 0).ChangeFrom(s.Wallet);
        s.PostCash((double)adjustment, StudioCashKind.Expense, "test/court-scenario", exact: adjustment);
        var quote = ((double Rate, double Available, bool Breach, bool Stop))Call("CourtCredit", s, seller, new CompetitorWorkout(), 0d);
        TraceOrdinaryBankQuote("before-principal", game.CompetitorCompanyId(name), s, seller, principal);
        Check(game.DrawCompetitorWorkingCapital(name, principal) && s.Money == 100_000 + principal,
            $"bank draw did not post: available={quote.Available:R} breach={quote.Breach} wallet={s.Money:R}");
        var c = Data.Liquidation.Companies[game.CompetitorCompanyId(name)];
        Check(c.BankPrincipal == OriginalPrincipal && c.TermLoan?.ExactPrincipal == OriginalPrincipal, "signed loan principal");
        var draw = s.CashCompany.CashBook.Vouchers.Single(v => v.Kind == StudioCashKind.Loan && v.Source == "bank");
        Check(draw.ExactAmount == OriginalPrincipal, "fresh bank draw did not reach the wallet as exact principal");
        var signingCredit = WorkingCapitalVouchers(name, Data.Economy.Pending).Single();
        Check(signingCredit.Entry is Credit { Drawn: OriginalPrincipal }, "fresh draw did not post a regional principal receipt");
        GD.Print($"COURT bank id={game.CompetitorCompanyId(name)} closedIncome={income:R} available={quote.Available:R} funded={principal:R} cashAfterAdvance={s.Money:R}");
        return signingCredit;
    }

    private void Run(string work)
    {
        var (seller, buyer) = OpenCourtActors();
        string name = seller.Name, buyerName = buyer.Name;
        int id = game.CompetitorCompanyId(name), buyerId=game.CompetitorCompanyId(buyer.Name);
        Check(id>0 && buyerId>0 && id!=buyerId && game.CompetitorCompanyId("@player")==0,"company registry");
        GD.Print($"COURT parties seller={name}/{id} buyer={buyerName}/{buyerId} departments={string.Join(",",Data.Population.Active.Single(r=>r.Id==id).Divisions.Select(d=>d.Kind))}");
        AIStudio s = Studio(name);
        var signingCredit = DrawOriginalPrincipal(s, seller);
        var c = Data.Liquidation.Companies[id];
        var priorCredit = new List<Voucher>();
        void CloseBankMonth()
        {
            Month();
            priorCredit.AddRange(WorkingCapitalVouchers(name, Data.Economy.Published.Applied));
        }
        // The pressure posts in the next operating period. Underwriting at that close still sees the preceding statement.
        int firstPressureMonth = game.GameMonth + 1;
        int firstDenialMonth = (firstPressureMonth / 3 + 1) * 3;
        int workoutMonth = firstDenialMonth + 3;
        while (game.GameMonth < firstDenialMonth) {
            FundFixture(s,-8_000_000);
            CloseBankMonth();
            if (game.GameMonth == firstPressureMonth && game.GameMonth % 3 == 0) {
                var publishedQuote = ((double Rate, double Available, bool Breach, bool Stop))Call("CourtCredit", s, seller, c, 0d);
                Check(c.Denials == 0 && publishedQuote.Stop && publishedQuote.Available == 0,
                    "a stop published after the quarterly decision was counted before the bank could see it");
                GD.Print($"COURT creditPublished month={game.GameMonth} stop={publishedQuote.Stop} coverage={publishedQuote.Breach} available={publishedQuote.Available:R} quarterlyDenials={c.Denials}");
            }
        }
        var stopped = ((double Rate, double Available, bool Breach, bool Stop))Call("CourtCredit", s, seller, c, 0d);
        Check(c.Denials == 1 && c.Stage == CompetitorCourtStage.Monitoring && s.IsOperating &&
            stopped.Stop && stopped.Available == 0 && !game.DrawCompetitorWorkingCapital(name, 500),
            $"first credit refusal: stage={c.Stage} denials={c.Denials} available={stopped.Available:R}");
        GD.Print($"COURT creditDenied first={game.GameMonth} plannedWorkout={workoutMonth} stop={stopped.Stop} coverage={stopped.Breach} available={stopped.Available:R} billedPrincipal={c.BilledCapital:R}");
        while (game.GameMonth < workoutMonth - 1) CloseBankMonth();
        Data.Population.Active.Single(r=>r.Id==id).Divisions.Single(d=>d.Kind==EmpireKind.Hardware).Debt=1;
        var line=new IndustryHardwareLine { CapitalId=++Data.Kernel.Finance.LastLineId, Process=1 };
        seller.ProcessDensity[1]=0.35; int lineId=line.CapitalId; seller.DivestedLines.Add(line);
        // Seed an already paid factory shipment arriving at the judicial opening and dealer inventory already invoiced.
        var book = seller.Manufacturing;
        var sku = book.Models.Single(model => model.Id == seller.ModelQuarter + 1);
        Check(game.CompetitorOperatesDepartment(id, EmpireKind.Hardware) && game.CompetitorOperatesDepartment(id, EmpireKind.Games),
            "seller no longer operates both departments before the workout");
        sku.InTransit.Add(new(game.GameMonth+1,40000,4000000));
        book.Dealers.Deliver(sku.Id,"NA",4000,200,game.GameMonth,3);
        var classic=s.Releases.FirstOrDefault(); classic.Name="Court Archive"; classic.Sales=1000;
        var second=classic; second.Name="Court Archive II"; second.Sales=1200;
        s.Releases.Add(classic); s.Releases.Add(second);
        // An actual funded counterparty note, written into the diplomacy contract once.
        var note = Data.Diplomacy.PairById(Data.Diplomacy.CompanyId(buyerName),Data.Diplomacy.CompanyId(name),true);
        Check(note != null,"real lender pair missing"); FundFixture(Studio(buyerName),2_000_000);
        var rescueThreat = Data.Diplomacy.PairById(Data.Diplomacy.CompanyId(buyerName),0,true);
        rescueThreat.UpperBuys.Threat=1;
        float lenderOpening=Studio(buyerName).Money, debtorOpening=s.Money;
        var advance=(double)Call("DipKnight",name,"@player",65536d);
        Check(advance==65536 && note.KnightLoan==advance && note.Borrower==name && Studio(buyerName).Money==lenderOpening-advance && s.Money==debtorOpening+advance,"unfunded counterparty note");
        GD.Print($"COURT whiteKnight creditor={buyerId} cashOut={lenderOpening-Studio(buyerName).Money} borrowerCashIn={s.Money-debtorOpening} payable={note.KnightLoan}");
        book.Contract=new(sku.Id,game.GameMonth+1,game.GameMonth+7,100,80,.1,.35);
        book.BilledThrough=game.GameMonth;
        FundFixture(s,-32_000_000); CloseBankMonth();
        Check(priorCredit.Contains(signingCredit), "fresh draw was not published by the regional close");
        Check(c.Stage==CompetitorCourtStage.Divestment && c.Denials>=2 && c.Cleared>0,"second refusal / clearance missing: "+c.Stage+"/"+c.Denials+"/"+c.Cleared);
        int homeOrders=(int)Call("CourtDemand",sku.Blueprint.Form,1000); Check(homeOrders<1000 && (int)Call("CourtDemand",IndustryDevice.Touch,1000)==1000,"cross-form demand spill");
        Check(book.OnHand==0,"units kept after clearance");
        int modelQuarter = sku.Id - 1;
        Check(sku.FirstSale is { Units: > 0 } && seller.ShippedModels.TryGetValue(modelQuarter, out var shipped) &&
            shipped is { Players: > 0, ShippedUnits: > 0 }, "production settlement did not ship the selected SKU");
        GD.Print($"COURT shipment seller={id} sku={sku.Id} firstSale={sku.FirstSale.Month} units={sku.ShippedUnits} installedBase={seller.ShippedModels[modelQuarter].Players}");
        GD.Print($"COURT clearance units={c.Cleared} cash={c.ClearanceCash:R} dealerProtectionPaid={book.Dealers.ProtectionPaid:R} remainingStock={book.OnHand} sameFormOrders={homeOrders}/1000 otherFormOrders=1000");
        var lot=Data.Liquidation.Auctions.Single(a=>a.Kind==CompetitorLotKind.Line && a.Seller==id);
        int auction=lot.Id;
        var signed = lot.PendingBids;
        Check(lot.Bids.Count==0 && signed?.SignedMonth==game.GameMonth && signed.Offers.Count>0,"opening posted AI bids before next tick or failed to queue bids");
        string openingOrders=Path.Combine(work,"opening-orders.json"); Save(openingOrders); Load(openingOrders);
        lot=Data.Liquidation.Auctions.Single(a=>a.Id==auction);
        Check(lot.Bids.Count==0 && lot.PendingBids?.SignedMonth==signed.SignedMonth &&
            lot.PendingBids.Offers.OrderBy(b=>b.Key).SequenceEqual(signed.Offers.OrderBy(b=>b.Key)),"saved next-month court bids changed");
        Month();
        Check(signed.Offers.All(b=>lot.Bids.GetValueOrDefault(b.Key,float.NaN)==b.Value),"next tick did not post the frozen bids");
        GD.Print($"COURT nextTickBids opening={signed.SignedMonth} applied={game.GameMonth} offers={signed.Offers.Count}");
        Load(openingOrders);
        Cash.SetCashDuringPlay(64_000_000);
        FundFixture(Studio(buyerName),1_000_000);
        Check(!game.BidCompetitorCourtLot(auction,id,100000) && !game.BidCompetitorCourtLot(auction,int.MaxValue,100000),"seller or fictitious buyer admitted");
        Check(game.BidCompetitorCourtLot(auction,0,65536),"player bid refused");
        Check(game.BidCompetitorCourtLot(auction,buyerId,131072),"AI bid refused");
        string pending=Path.Combine(work,"pending.json"); Save(pending); Load(pending);
        Check(Data.Liquidation.Auctions.Single(a=>a.Id==auction).Bids[0]==65536 && Data.Liquidation.Auctions.Single(a=>a.Id==auction).Bids[buyerId]==131072,"missing saved bids");
        var panel = new VBoxContainer(); game.BuildCompetitorLiquidation(panel); Check(panel.GetChildCount()>1,"court panel"); panel.Free();
        CheckCourtLanguages(auction);
        // Remove the collateral from the seller: a stale docket must never deliver it or debit a bidder.
        seller=Data.Rivals.Firms.Single(f=>f.Name==name); seller.DivestedLines.RemoveAll(l=>l.CapitalId==lineId);
        lot=Data.Liquidation.Auctions.Single(a=>a.Id==auction); float opening=Cash.Money;
        game.GameMonth=lot.ClosedAt; Call("SettleCourtLot",lot); Check(lot.Result==CompetitorLotResult.Withdrawn && Cash.Money==opening && Data.Hardware.Lines.All(l=>l.CapitalId!=lineId),"stale collateral paid out");
        GD.Print($"COURT staleCollateral={lot.Result} playerWalletDelta={Cash.Money-opening:R}");
        Load(pending); seller=Data.Rivals.Firms.Single(f=>f.Name==name);
        // Independently verify the solvent AI branch and bilateral settlement from the same saved book.
        lot=Data.Liquidation.Auctions.Single(a=>a.Id==auction);
        float sellerBefore=Studio(name).Money, buyerBefore=Studio(buyerName).Money;
        game.GameMonth=lot.ClosedAt; Call("SettleCourtLot",lot);
        Check(lot.Winner==buyerId && lot.Paid==131072 && Studio(buyerName).Money==buyerBefore-131072 && Studio(name).Money==sellerBefore+131072 &&
            Data.Rivals.Firms.Single(f=>f.Name==buyerName).DivestedLines.Any(l=>l.CapitalId==lineId) && seller.DivestedLines.All(l=>l.CapitalId!=lineId),"AI cash or ownership");
        GD.Print($"COURT AI bought line={lineId} buyer={buyerId} debit={buyerBefore-Studio(buyerName).Money:R} sellerCredit={Studio(name).Money-sellerBefore:R}");
        var acquired = Data.Rivals.Firms.Single(f=>f.Name==buyerName);
        double ask = (double)Call("RivalDealPrice",acquired);
        var journal = Data.Kernel.Finance.Pending;
        float preAcquisition = Cash.Money;
        Cash.OpenMonthlyLedger();
        float operatingBefore = Cash.OperatingCashFlow;
        double paidBefore = journal.Payments, financingBefore = journal.FinancingOut, capexBefore = journal.Capex;
        Check(!(bool)Call("BuyRival",seller,"@player",false,null),"frozen seller acquired during court");
        Check((bool)Call("BuyRival",acquired,"@player",false,null),"acquisition rejected " + Call("RivalRestriction",acquired,"@player"));
        double cashPaid = (double)preAcquisition - Cash.Money;
        Check(Cash.Money==preAcquisition-(float)ask && journal.Payments-paidBefore==cashPaid && Cash.OperatingCashFlow==operatingBefore && journal.FinancingOut-financingBefore==cashPaid && journal.Capex==capexBefore && acquired.Parent=="@player" &&
            Data.Rivals.Firms.Count(f => f.DivestedLines.Any(l => l.CapitalId == lineId)) == 1 && Data.Hardware.Lines.All(l => l.CapitalId != lineId) &&
            (double)Call("CourtD0", acquired.DivestedLines.Single(l => l.CapitalId == lineId)) == lot.D0Penalty,$"M&A cash={cashPaid} ask={ask} operating={operatingBefore}->{Cash.OperatingCashFlow} posted={journal.Payments-paidBefore} financed={journal.FinancingOut-financingBefore} parent={acquired.Parent}");
        GD.Print($"COURT acquisition target={buyerId} playerPaid={cashPaid} financing={journal.FinancingOut-financingBefore} extraCapex={journal.Capex-capexBefore} lineOwners=1 frozenSellerBlocked=true");
        Load(pending);
        CheckFundedRecovery(work, "fresh", name, id, auction, priorCredit);
        Load(pending); lot=Data.Liquidation.Auctions.Single(a=>a.Id==auction);
        FundFixture(Studio(buyerName),0);
        Month(); Month();
        Check(lot.Winner==0 && lot.Paid==65536 && Data.Hardware.Lines.Any(l=>l.CapitalId==lineId),"defaulting high bidder displaced funded player: "+lot.Result+"/"+lot.Winner);
        var basis=Data.Kernel.Finance.Assets.Single(a=>a.Owner==lineId);
        int life=lot.EndOfLife-lot.ClosedAt;
        Check(basis.RemainingLifeMonths==life && Math.Abs((double)Call("CourtD0",Data.Hardware.Lines.Single(l=>l.CapitalId==lineId))-.15)<1e-10,"used asset life/D0");
        double lastBook=Data.Kernel.Finance.CarryingValue(GameManager.KernelRules,basis,basis.Start+life-1);
        Check(lastBook==0 && Math.Abs(Data.Kernel.Finance.CarryingValue(GameManager.KernelRules,basis,basis.Start)-basis.Cost*(1-1d/life))<1e-7,"depreciation did not expire on used schedule");
        string beforeLots=Path.Combine(work,"before-lots.json"); Save(beforeLots);
        CheckEquipmentLots(lot,Data.Hardware.Lines.Single(l=>l.CapitalId==lineId));
        Load(beforeLots); lot=Data.Liquidation.Auctions.Single(a=>a.Id==auction);
        var q=HardwareEngineeringPhysics.Evaluate(new(),0,false,false,1,1,0);
        var worn=HardwareEngineeringPhysics.Evaluate(new(),0,false,false,1,1,0,lot.D0Penalty);
        Check(worn.Defects>q.Defects && worn.Yield<q.Yield,"wafer did not degrade");
        GD.Print($"COURT highBidDefault=131072 playerPaid={lot.Paid:R} onePlayerLine={lineId} bookBasis={basis.Cost:R} remainingMonths={life} D0={q.Defects:F4}->{worn.Defects:F4} yield={q.Yield:F6}->{worn.Yield:F6}");
        var ip=Data.Liquidation.Auctions.First(a=>a.Seller==id && a.Kind==CompetitorLotKind.IP && a.Result==CompetitorLotResult.Open);
        var platform=Data.Liquidation.Auctions.Single(a=>a.Seller==id && a.Kind==CompetitorLotKind.Platform && a.Key==$"{id}/{modelQuarter}" && a.Result==CompetitorLotResult.Open);
        Check(!game.CourtAllowsPlayerIP(ip.Title),"unbought court IP usable by player");
        FundFixture(Studio(buyerName),2_000_000);
        float ipPrice=(float)(Math.Ceiling(ip.Reserve/1024)+100)*1024, platformPrice=(float)(Math.Ceiling(platform.Reserve/1024)+100)*1024;
        string rights=Path.Combine(work,"rights.json");Save(rights);
        Check(game.BidCompetitorCourtLot(ip.Id,0,ipPrice) && game.BidCompetitorCourtLot(platform.Id,buyerId,platformPrice),"reverse rights bid");
        Month();Month();
        var dev=game.GetNode<GameDevManager>("GameDevManager");
        Check(ip.Winner==0 && dev.AcquiredIPs.Contains(ip.Title) && game.CourtAllowsPlayerIP(ip.Title) && platform.Winner==buyerId && game.CourtPlatformOwner(name,int.Parse(platform.Key.Split('/')[1]))==buyerId,"reverse rights assignment");
        GD.Print($"COURT alternate IP entered player catalogue title={ip.Title} platformOwner={buyerId}");
        Load(rights); ip=Data.Liquidation.Auctions.Single(a=>a.Id==ip.Id);platform=Data.Liquidation.Auctions.Single(a=>a.Id==platform.Id);
        Check(game.BidCompetitorCourtLot(ip.Id,buyerId,ipPrice) && game.BidCompetitorCourtLot(platform.Id,0,platformPrice),"court IP/platform bid");
        s=Studio(name);
        int archiveDeadline = Data.Liquidation.Companies[id].Until + 1;
        while(game.GameMonth<archiveDeadline && Data.Liquidation.Companies[id].Stage!=CompetitorCourtStage.Archived) Month();
        var family=ip.Key.Split('/'); Check(game.CourtSequel(Studio(buyerName),(GameGenre)int.Parse(family[1]),(GameTheme)int.Parse(family[2]),game.GameMonth)!=null,"winning studio cannot use acquired family");
        Check(ip.Winner==buyerId && !game.CourtAllowsPlayerIP(ip.Title) && platform.Winner==0 && game.CourtPlatformOwner(name,int.Parse(platform.Key.Split('/')[1]))==0,"court IP/platform holder");
        book=Data.Rivals.Firms.Single(f=>f.Name==name).Manufacturing;
        var closure=Data.Population.Archive.Single(a=>a.Id==id); c=Data.Liquidation.Companies[id];
        Check(s.MarketRecord.Bankrupt && c.BadDebt>0 && s.MarketRecord.UnpaidDebtAtClosure==c.BadDebt && closure.UnpaidDebt==c.BadDebt && s.Money==0 && c.BankPrincipal==0,"bad debt mismatch");
        Check(c.LenderWriteOffs.GetValueOrDefault(buyerId)==65536 && c.ProtectionWriteOff>0 && Data.Diplomacy.Relations.All(r=>r?.Borrower!=name || r.KnightLoan==0),"unresolved or duplicated creditor balance");
        double components=c.StaffWriteOff+c.WarehouseWriteOff+c.OverdraftWriteOff+c.BankWriteOff+c.SupplierWriteOff+c.MarkdownWriteOff+c.ProtectionWriteOff+c.LenderWriteOffs.Values.Sum();
        Check(c.BadDebt==(float)components && c.SupplierWriteOff>0 && c.BankWriteOff>0 && c.MarkdownWriteOff>0 && c.WarehouseWriteOff==book.Warehouse.Accounts.Values.Sum(rows=>rows.Sum(r=>r.WrittenOff)) && book.Warehouse.Due==0 && c.MarkdownWriteOff==book.Dealers.MarkdownAccounts.Values.Sum(a=>a.WrittenOff) && book.Dealers.MarkdownDue==0 && book.Dealers.ProtectionDue==0 && book.PenaltyDue==0,"unpaid creditor totals");
        GD.Print($"COURT badDebt={c.BadDebt:R} overdraft={c.OverdraftWriteOff:R} bank={c.BankWriteOff:R} storage={c.WarehouseWriteOff:R} supplier={c.SupplierWriteOff:R} priceProtection={c.ProtectionWriteOff:R} MDF={c.MarkdownWriteOff:R} lender={c.LenderWriteOffs.Values.Sum():R} receivableMDF={book.Dealers.MarkdownDue}");
        Check(s.EmployeeCount==0 && closure.Staff>0 && closure.NamedStaff.Length>0 && Data.Rivals.Scientists.All(p=>p.Employer!=name),"talent stranded");
        var model=new IndustryStudioPlatform(0,name,int.Parse(platform.Key.Split('/')[1]),platform.Title,.5,0,1,.2,1,100);
        opening=Cash.Money;game.PayCourtPlatformRoyalty(model,512);Check(Cash.Money==opening+512,"royalty wrong payee");
        string final=Path.Combine(work,"closed.json");Save(final);Load(final);game.TickCompetitorLiquidation();
        var reloadedClosure=Data.Population.Archive.Single(a=>a.Id==id);
        Check(reloadedClosure.UnpaidDebt==closure.UnpaidDebt && reloadedClosure.Works.Length>0 && reloadedClosure.Works.SequenceEqual(closure.Works) &&
            game.GetNode<CompetitorAI>("CompetitorAI").Studios.All(studio=>studio.Name!=name) && Data.Hardware.Lines.Count(l=>l.CapitalId==lineId)==1 && Data.Liquidation.Auctions.Single(a=>a.Id==ip.Id).Winner==buyerId,"replayed close/ownership and historical catalogue");
        var liveBooks=game.AssertTierOneInvariants(true);
        GD.Print($"COURT replayedActiveWallets={liveBooks.Count} voucherCount={liveBooks.Sum(r=>r.Vouchers)}");
        var closedAccount=Data.Liquidation.Companies[id];
        var archivedBook=Data.Rivals.Firms.Single(f=>f.Name==name).Manufacturing;
        Check(closedAccount.MarkdownWriteOff==c.MarkdownWriteOff && archivedBook.Warehouse.WriteOff(game.GameMonth)==0 && archivedBook.Dealers.WriteOffMarkdown()==0 && archivedBook.Dealers.MarkdownPaid==book.Dealers.MarkdownPaid && closedAccount.BadDebt==c.BadDebt,"MDF reloaded write-off repeated");
        GD.Print($"COURT saved=pending.json,closed.json archiveRows=1 badDebt={closure.UnpaidDebt:R} staffReleased={closure.Staff} named={closure.NamedStaff.Length} lenderWriteOff={c.LenderWriteOffs[buyerId]} protectionWriteOff={c.ProtectionWriteOff:R} ipWinner={buyerId} platformWinner=0 royaltyPaid=512");
    }

    private void CheckRehire()
    {
        // The historical closed slot preserves the engineering team's original density receipt.
        // Give the hiring manufacturer a paid, unworn line so wear cannot mask a process gain.
        var team = Data.Population.ProcessTeams.Single();
        Check(team.Workers > 0 && Data.Empire.TalentPool >= team.Workers, "legacy hiring case has no engineering team");
        var worn = Data.Hardware.Lines.Single(asset => asset.Process == team.Process);
        var employer = Data.Rivals.Firms.Where(firm => firm.Manufacturing?.Models.Any(model =>
                model.Id == firm.ModelQuarter + 1 && model.Blueprint.Process == team.Process) == true &&
                (bool)Call("PopulationDeviceMaker", firm) && game.CompetitorCanAcquireDepartment(game.CompetitorCompanyId(firm.Name), EmpireKind.Fab))
            .OrderBy(firm => Studio(firm.Name).EmployeeCount).First();
        var usedBuyer = Data.Rivals.Firms.First(firm => firm != employer && (bool)Call("CanDivestTo", firm.Name) &&
            game.CompetitorCanAcquireDepartment(game.CompetitorCompanyId(firm.Name), EmpireKind.Fab));
        FundFixture(Studio(usedBuyer.Name), 2_000_000);
        Check((bool)Call("DivestRivalBusiness", usedBuyer.Name) && usedBuyer.DivestedLines.Contains(worn), "legacy used line was not divested");
        if (Data.Crisis.DateDigits == 0)
            Check((bool)Call("SetIndustryDateStandard", 4, "Court hiring line", true), "legacy date standard was not selected");
        Data.Hardware.Draft.Process = team.Process;
        Check((bool)Call("BuyHardwareLine"), "legacy hiring line purchase failed");
        var line = Data.Hardware.Lines.Single();
        Check(line != worn && (double)Call("CourtD0", line) == 0, "legacy hiring line has prior court wear");
        var studio = Studio(employer.Name);
        FundFixture(studio, 128_000_000);
        float buyerCash = studio.Money;
        float playerCash = Cash.Money;
        Check((bool)Call("DivestRivalBusiness", employer.Name) && employer.DivestedLines.Contains(line) &&
            !Data.Hardware.Lines.Contains(line) && (bool)Call("OwnRivalFab", employer) &&
            buyerCash - studio.Money > 0 && buyerCash - studio.Money == Cash.Money - playerCash,
            "legacy hiring manufacturer did not pay for its own fab");
        int staffBefore = 0;
        double priorDensity = 0;
        var sku = employer.Manufacturing.Models.Single(model => model.Id == employer.ModelQuarter + 1);
        Check(sku.Blueprint.Process == team.Process, "engineering team lacks a matching production SKU");
        IndustryHardwareQuote beforeQuote = null;
        // Retail refreshes orders earlier in the close. Set controlled demand at the boundary
        // after that refresh, calibrated to fund a vacancy for each released engineer.
        game.KernelAfterFinanceProbe = () => {
            int observedOrders = employer.Manufacturing.RetailOrders;
            int low = 0, high = 100_000;
            while (low < high) {
                int orders = (low + high) / 2;
                employer.Manufacturing.RetailOrders = orders;
                if (game.CompetitorPoolHires(employer, 100) < team.Workers) low = orders + 1;
                else high = orders;
            }
            employer.Manufacturing.RetailOrders = low;
            Check(game.CompetitorPoolHires(employer, 100) == team.Workers, "engineering vacancies unavailable at hiring time");
            staffBefore = studio.EmployeeCount;
            priorDensity = (double)Call("RivalProcessDensity", employer, team.Process);
            beforeQuote = (IndustryHardwareQuote)Call("RivalBoardQuote", employer, sku.Blueprint, sku);
            GD.Print($"COURT rehireSetup employer={game.CompetitorCompanyId(employer.Name)} marketOrders={observedOrders} fixtureOrders={low} vacancies={team.Workers}");
        };
        try { Month(); }
        finally { game.KernelAfterFinanceProbe = null; }

        var vouchers = studio.CashCompany.CashBook.Vouchers.Where(v => v.Month == game.GameMonth && v.Source == "regional-hires").ToArray();
        long fee = EmployeeStaffingCosts.Recruitment(team.Workers);
        Check(vouchers.Length == 1 && vouchers[0].ExactAmount == -fee && studio.EmployeeCount == staffBefore + team.Workers &&
            Data.Population.ProcessTeams.Count == 0, "engineering headcount, hiring fee or team retirement mismatch");
        double expected = HardwareEngineeringPhysics.Leak(priorDensity, team.Density, team.Workers / (double)studio.EmployeeCount, false);
        double transferred = employer.ProcessDensity.GetValueOrDefault(team.Process);
        var afterQuote = (IndustryHardwareQuote)Call("RivalBoardQuote", employer, sku.Blueprint, sku);
        GD.Print($"COURT rehire employer={game.CompetitorCompanyId(employer.Name)} sku={sku.Id} staff={staffBefore}->{studio.EmployeeCount} fee={fee} processWorkers={team.Workers} teamD0={team.Density:R} transferredD0={priorDensity:R}->{transferred:R} expectedD0={expected:R} ownWaferD0={beforeQuote.Wafer.Defects:R}->{afterQuote.Wafer.Defects:R} ownWaferYield={beforeQuote.Wafer.Yield:R}->{afterQuote.Wafer.Yield:R} sharedFoundryD0={beforeQuote.Foundry.Defects:R}->{afterQuote.Foundry.Defects:R}");
        Check(Math.Abs(expected - transferred) < 1e-10 && transferred < priorDensity &&
            afterQuote.Wafer.Defects < beforeQuote.Wafer.Defects && afterQuote.Wafer.Yield > beforeQuote.Wafer.Yield &&
            afterQuote.Foundry.Defects == beforeQuote.Foundry.Defects, "engineering transfer did not improve the owned fab's SKU wafer quote");
        var contract = studio.Payroll.Contracts.Single(row => row.Source == "talent-pool");
        Check(contract.Count == team.Workers && contract.Salary == Employee.StartingPay(1), "real monthly hire did not sign the shared starting-pay contract");
        string name = employer.Name;
        var wallet = studio.Wallet;
        var savedPayroll = JsonSerializer.Serialize(studio.Payroll);
        var savedAccounts = JsonSerializer.Serialize(studio.FinanceBook);
        var savedVouchers = studio.CashCompany.CashBook.Vouchers.ToArray();
        string path = Path.Combine(OS.GetCmdlineUserArgs()[0], "regional-after-hire.json");
        Save(path);
        Load(path);
        studio = Studio(name);
        Check(studio.Wallet == wallet && studio.Wallet == studio.CashCompany.CashBook.ReplayWallet() &&
            JsonSerializer.Serialize(studio.Payroll) == savedPayroll && JsonSerializer.Serialize(studio.FinanceBook) == savedAccounts &&
            studio.CashCompany.CashBook.Vouchers.SequenceEqual(savedVouchers) &&
            Data.Population.ProcessTeams.Count == 0 && Data.Rivals.Firms.Single(firm => firm.Name == name).ProcessDensity[team.Process] == transferred,
            "The career save did not replay the regional hire, office leases, accounts and process transfer");
        GD.Print($"COURT rehireReplay month={game.GameMonth} saved=regional-after-hire.json workers={contract.Count} salary={contract.Salary} exactFee={fee}");
    }
}
