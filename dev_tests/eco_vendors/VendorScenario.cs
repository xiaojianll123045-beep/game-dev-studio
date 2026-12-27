#if DEBUG
using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class VendorScenario : Node
{
    public override async void _Ready()
    {
        try {
            if (!SteamManager.QaIsolationActive || SteamManager.Initialized || DisplayServer.GetName() != "headless") throw new Exception("Isolation required");
            GlobalSettings.EnsureLoaded(); GlobalSettings.Language = 1; Loc.Init();
            GlobalSettings.NewGame = true; GlobalSettings.LoadGame = false; GlobalSettings.CustomSavePath = ""; StudioSaveLibrary.ActivePath = null;
            GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
            GlobalSettings.AutoSaveEnabled = GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
            GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.EnableIndustryHeadless(); game.SetIndustryReplaySeed(701); game.Founder.HasCreated = true; game.Paused = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(game); GetTree().CurrentScene = game;
            for (int i = 0; i < 300 && (game.Engines.Count == 0 || game.UiLayer?.FindChild("ToggleTime", true, false) == null); i++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            game.SetProcess(false);
            var args = OS.GetCmdlineUserArgs();
            string mode = args.Length == 0 ? "standard" : args[0];
            if (args.Length > 1 || mode is not ("standard" or "research" or "research-monthly" or "research-retry" or "startup-buyer" or "startup-public-market"))
                throw new ArgumentException("Unknown vendor test mode: " + string.Join(",", args));
            GD.Print("VENDOR MODE " + mode);
            game.RunVendorScenario(mode);
            GD.Print("VENDOR PASS ", typeof(VendorScenario).Assembly.ManifestModule.ModuleVersionId.ToString());
            GetTree().Quit();
        } catch (Exception e) { GD.PrintErr("VENDOR FAIL " + e); GetTree().Quit(1); }
    }
}

public partial class CompetitorAI
{
    internal void VendorRiskClose(int month) { _gameMonth = month; ReviewCompanyMarket(); }
}

public partial class GameManager
{
    // Controlled demand and negotiated fees, using production escrow, delivery and review paths.
    internal void RunVendorScenario(string mode)
    {
        static void Check(bool ok, string why) { if (!ok) throw new Exception(why); }
        EnsureCompetitorPopulation();
        if (mode == "startup-buyer") {
            VerifyStartupCommissionBuyer();
            return;
        }
        if (mode == "startup-public-market") {
            VerifyStartupPublicMarket();
            return;
        }
        VerifyFirstTitleGate();
        if (mode is "research" or "research-monthly") VerifyResearchRecruitmentIdentity();
        var s = _competitor.OperatingStudios.Where(x => x.EmployeeCount == 4 && F17IndependentCompany(x.Name) && F17VendorCapacity(x) > 0 &&
            PopulationCompany(x.Name) is { Tier: CompetitorTier.Specialist, InRestructuring: false } && x.Money > 0)
            .OrderBy(x => x.MonthlyStaffCost).First();
        var c = PopulationCompany(s.Name);
        c.Asset = "software"; c.SoftwareOnly = false; c.PuzzleAcquired = false; c.OrganizationBound = true;
        c.Divisions = [new() { Kind = EmpireKind.Software, Staff = s.EmployeeCount }]; s.Releases.Clear();
        if (mode == "research-retry") {
            VerifyExpandedResearchRetry(s, c);
            return;
        }
        if (mode is "research" or "research-monthly") {
            Check(GameMonth == 0 && s.EmployeeCount == 4 && s.Releases.Count == 0 && c.Tier == CompetitorTier.Specialist &&
                c.Divisions.Count == 1 && c.Divisions[0].Kind == EmpireKind.Software && c.Divisions[0].Staff == 4, "initial research fixture");
            Check(EcoIsSpecialistVendor(s.Name) && EcoPeripheral(s) && F17VendorBookings(s.Name) == 0, "initial vendor qualification");
            string region = StudioOfficeRegion(s) ?? HomeRegion;
            decimal wallet = s.Wallet.Available;
            var orders = new List<StudioOfficeOrder>();
            var office = QuoteStudioHiringOffices(s, 1, orders);
            Check(office.MoveCost > 0 && office.MoveCost < wallet, "vendor cannot sign initial office lease");
            foreach (var lease in orders) s.SignOffices(lease);
            var remainder = QuoteStudioHiringOffices(s, 1);
            long seats = s.OfficeSeats ?? 0;
            decimal debited = wallet - s.Wallet.Available;
            GD.Print($"VENDOR LEASE region={region} seats={seats} move={office.MoveCost} debited={debited} cashBefore={wallet} cashAfter={s.Wallet.Available} rent={s.OfficeRent} hireMove={remainder.MoveCost} hireRent={remainder.Rent}");
            Check(Math.Abs(debited - office.MoveCost) < .000001m && seats >= 5 && remainder == (0m, 0m),
                "vendor lacks paid fifth workstation");
            GD.Print($"VENDOR initial company={c.Id} staff={s.EmployeeCount} divisions={c.Divisions.Count} releases={s.Releases.Count}");
        }
        var buyer = _competitor.OperatingStudios.Where(x => x != s && F17IndependentCompany(x.Name)).OrderByDescending(x => x.Money).First();
        long fee = F17ServiceFee(CommissionService.Art);
        decimal direct = EcoVendorWorkCost(s, 2);
        Check(direct > 1 && !EcoVendorAccepts(s, 1, 2) && EcoVendorAccepts(s, fee, 2), "bid cost gate");
        GD.Print($"VENDOR standard direct={direct} margin={fee-direct} below_cost=blocked");
        VerifyF17Bids();
        Check(OrdinaryTitleEligibility(s, c.Id, GameMonth) != null, "software vendor forced into games");
        int capacity = F17VendorCapacity(s);
        GD.Print($"VENDOR fixture staff={s.EmployeeCount} capacity={capacity} fee={fee} standard={F17ServiceFee(CommissionService.Art)}");
        CommissionOrder Sign(long id) {
            Check(F17CommissionVendors(CommissionService.Art).Contains(s), "not advertised");
            var work = new AIStudio.AIGameRelease { Name = "QA", WorkSerial = id };
            _competitor.UpcomingReleases.Add((buyer, work, 9));
            var o = F17QuoteNamedCommission(CommissionService.Art, fee, GameMonth + 2, s);
            Check(F17BuyerCanFund(buyer, o.Fee), "buyer runway");
            string source = "commission/" + CompetitorAI.GetRivalWorkId(buyer, work);
            decimal buyerBefore = buyer.Wallet.Available, vendorBefore = s.Wallet.Available;
            buyer.PostCash(-o.F17Escrow, StudioCashKind.Contract, source, exact: -o.F17Escrow);
            Industry.F17RivalCommissions.Add(new(buyer.Name, id, o));
            Check(F17VendorBookings(s.Name) == 1, "booking");
            if (mode is "research" or "research-monthly") {
                Check(buyerBefore - buyer.Wallet.Available == o.F17Escrow && s.Wallet.Available == vendorBefore, "escrow wallet transfer at signing");
                var debit = ContractVouchers(buyer, source).Single();
                Check(debit.ExactAmount == -o.F17Escrow, "buyer escrow voucher");
                GD.Print($"VENDOR ESCROW work={id} buyer={buyer.Name} debit={debit.ExactAmount} cashBefore={buyerBefore} cashAfter={buyer.Wallet.Available} vendorCash={vendorBefore}");
            }
            return o;
        }
        void Close(CommissionOrder o) {
            var opening = s.Wallet.Available;
            F17SettleRivalCommissions(F17VendorAssignments());
            F17SettleRivalCommissions(F17VendorAssignments());
            Check(s.Wallet.Available == opening + (o.Delivered ? o.Fee : 0), "cash conservation");
        }
        StudioCashVoucher[] ContractVouchers(AIStudio studio, string source) => studio.CashCompany.CashBook.Vouchers
            .Where(v => v.Kind == StudioCashKind.Contract && v.Source == IndustryReplay.StudioKey(source)).ToArray();
        const long researchWork = 901001;
        var order = Sign(researchWork);
        long escrow = order.F17Escrow;
        if (mode is "research" or "research-monthly") {
            EcoResearchRecruitment = (studio, domain, reserve, cap, matches) => {
                if (studio == s) GD.Print($"VENDOR FUNDED MATCH month={GameMonth} domain={domain} reserve={reserve} cap={cap} matches={matches}");
            };
            EcoPaidResearchRecruitment = (studio, vacancy, offer, reserve) => {
                if (studio != s) return;
                string type = reserve.HasValue ? "research" : "ordinary";
                GD.Print($"VENDOR PAID QUOTE month={GameMonth} job={vacancy.Id} type={type} domain={vacancy.Domain} cap={vacancy.WageCap} applicant={offer.ApplicantId} wage={offer.Salary} state={offer.State} cash={s.Wallet.Available} projectReserve={reserve} contractDelivered={order.Delivered}");
            };
        }
        string receiptSource = $"commission/{buyer.Name}/{researchWork}";
        void VerifyResearchReceipt() {
            var credit = ContractVouchers(s, receiptSource).Single();
            Check(order.Delivered && order.F17Escrow == 0 && credit.Month == order.Received && credit.ExactAmount == escrow, "vendor receipt voucher");
            var performance = EcoVendorPerformance(s.Name);
            Check(performance.Revenue >= escrow && performance.Delivered > 0, "vendor receipt statistics");
            GD.Print($"VENDOR RECEIPT work={researchWork} month={credit.Month} vendor={c.Id} amount={credit.ExactAmount} source={credit.Source}");
        }
        if (mode == "research-monthly") {
            Check(s.EmployeeCount == 4 && c.Divisions.Count == 1 && s.Releases.Count == 0, "monthly fixture");
            string owner = CompetitorAI.IndustryStudioId(s);
            decimal spend = EcoResearchFreeCash(s) - EcoResearchThreshold(s) + 1m;
            Check(spend > 0, "monthly fixture capital");
            s.PostCash(-(double)spend, StudioCashKind.Expense, "qa/operating-expense", exact: -spend);
            Check(!EcoResearchFunded(s), "monthly already funded");
            GD.Print($"VENDOR BEFORE mode={mode} free={EcoResearchFreeCash(s)} threshold={EcoResearchThreshold(s)} wallet={s.Wallet.Available}");
            var source = Recruitment.AddReleased(new TalentApplicant(0, "QA Vendor Architect", TalentMarketDomain.Software, 3, 20, 0, GameMonth,
                GameMonth, TalentSource.Released, Specialty: 1) { Region = StudioOfficeRegion(s) ?? HomeRegion }, order.Scheduled);
            GD.Print($"VENDOR AVAILABLE candidate={source.Id} arrival={source.Arrival} region={source.Region}");
            TalentHire signed = null;
            string firstProject = null;
            int joinedMonth = 0;
            for (int m = 1; m <= 12; m++) {
                bool deliveredBefore = order.Delivered;
                int staffBefore = s.EmployeeCount;
                decimal walletBefore = s.Wallet.Available, freeBefore = EcoResearchFreeCash(s), thresholdBefore = EcoResearchThreshold(s);
                int voucherCount = s.CashCompany.CashBook.Vouchers.Count;
                if (signed == null && m >= order.Scheduled && (m == order.Scheduled || EcoResearchFunded(s)))
                    TraceVendorRecruitment(s, "before-close", m);
                Check(StepIndustryMonth() && GameMonth == m && Kernel.Month == m, "monthly close " + m);
                if (!deliveredBefore && order.Delivered) {
                    Check(freeBefore < thresholdBefore, "funded before contract payment");
                    VerifyResearchReceipt();
                }
                if (!order.Delivered) Check(!EcoResearchFunded(s), "monthly funded without contract payment");
                var hire = Recruitment.Pending.FirstOrDefault(x => x.Company == s.Name && x.Person.Domain == TalentMarketDomain.Software && x.ProjectReserve != null);
                if (m >= source.Arrival && signed == null) {
                    var winner = Recruitment.Pending.FirstOrDefault(x => x.Person.Id == source.Id);
                    string employer = winner?.Company ?? _competitor.OperatingStudios.FirstOrDefault(x =>
                        Recruitment.Roster(x.Name).Any(person => person.Id == source.Id))?.Name;
                    GD.Print($"VENDOR MARKET RESULT month={m} applicant={source.Id} employer={employer} available={Recruitment.FindApplicant(source.Id) != null} reserved={winner?.ProjectReserve}");
                }
                if (signed == null && hire != null) {
                    Check(order.Delivered && c.Tier == CompetitorTier.Specialist && s.EmployeeCount == 4, "premature hire or promotion");
                    int fees = TalentMarket.PostingFee + TalentMarket.OfferFee;
                    var debit = s.CashCompany.CashBook.Vouchers.Skip(voucherCount).Single(v => v.Kind == StudioCashKind.Payroll &&
                        v.Source == IndustryReplay.StudioKey("recruitment") && v.ExactAmount == -fees);
                    Check(debit.Month == hire.SignedMonth && hire.Person.Salary > 0 && hire.ProjectReserve > 0, "paid research hire");
                    signed = hire;
                    GD.Print($"VENDOR SIGNED month={hire.SignedMonth} cashBeforeClose={walletBefore} cashAfterClose={s.Wallet.Available} fees={-debit.ExactAmount} id={hire.Person.Id} wage={hire.Person.Salary} reserve={hire.ProjectReserve}");
                }
                var project = ActiveRivalProductResearch().FirstOrDefault(x => x.CompanyId == owner && x.Kind == RivalProductKind.Software);
                if (order.Delivered && signed == null && EcoResearchFunded(s)) TraceVendorRecruitment(s);
                bool joined = signed != null && F19SignedRivalRoster(s).Any(x => x.Id == signed.Person.Id && x.Salary == signed.Person.Salary);
                if (joined && joinedMonth == 0) {
                    Check(m > signed.SignedMonth && s.EmployeeCount == staffBefore + 1, "research hire did not add a paid seat");
                    var contract = s.Payroll.Contracts.Single(x => x.Source == MarketContract(signed.Person.Id));
                    Check(contract.Count == 1 && contract.Salary == signed.Person.Salary &&
                        contract.Department == ContractDepartment(TalentMarketDomain.Software), "research payroll contract");
                    decimal wagesPaid = -s.CashCompany.CashBook.Vouchers.Skip(voucherCount)
                        .Where(v => v.Kind == StudioCashKind.Payroll && v.Source == IndustryReplay.StudioKey("salary"))
                        .Sum(v => v.ExactAmount ?? (decimal)v.Amount);
                    Check(wagesPaid >= (decimal)contract.Salary && s.Payroll.WageBalance == 0, "first research payroll unpaid");
                    joinedMonth = m;
                    GD.Print($"VENDOR JOINED month={m} id={signed.Person.Id} wage={contract.Salary} wagesPaid={wagesPaid} staffBefore={staffBefore} staffAfter={s.EmployeeCount}");
                }
                if (project != null && firstProject == null) {
                    Check(joined && project.StartedMonth == m && project.CompletedPersonMonths == 0, "premature software project");
                    firstProject = project.Id;
                }
                decimal work = project?.CompletedPersonMonths ?? 0m;
                GD.Print($"VENDOR MONTH m={m} company={c.Id} free={EcoResearchFreeCash(s)} threshold={EcoResearchThreshold(s)} delivered={order.Received} receipts={EcoVendorPerformance(s.Name).Revenue} hire={signed?.Person.Id} joined={joined} project={project?.Id} work={work} staff={s.EmployeeCount}");
                if (joined && project?.Id == firstProject && work > 0) {
                    Check(project.F19Contributors.GetValueOrDefault(signed.Person.Id) > 0, "first project lacks paid hire contribution");
                    Check(s.Releases.Count == 0 && c.Tier == CompetitorTier.Specialist && order.F17Escrow == 0, "monthly independence");
                    return;
                }
            }
            throw new Exception("monthly research did not advance");
        }
        bool research = mode == "research";
        for (int month = 1; month <= 7; month++) {
            GameMonth = month; s.BillStaff(month);
            if (month == 3 || month == 6) {
                long revenue = EcoVendorQuarterRevenue(s.Name, month - 1);
                s.LastQuarterProfit = revenue - s.CloseStaffQuarter();
                Check(revenue == fee && s.LastQuarterProfit > 0, "quarter margin");
                ReviewPopulationSpecialist(c, s);
                GD.Print($"VENDOR quarter={month} revenue={revenue} profit={s.LastQuarterProfit} tier={c.Tier}");
                Check((c.Tier == CompetitorTier.Full) == (month == 6), "promotion");
            }
            if (month == 3) order = Sign(901000 + month);
            if (month == 2 && research) {
                Check(s.EmployeeCount == 4 && s.Releases.Count == 0 && c.Divisions.Count == 1 && c.Tier == CompetitorTier.Specialist, "research fixture");
                decimal threshold = (decimal)EcoResearchThreshold(s);
                decimal spend = EcoResearchFreeCash(s) - threshold + 1m;
                Check(spend > 0, "fixture lacks opening capital");
                s.PostCash(-(double)spend, StudioCashKind.Expense, "qa/operating-expense", exact: -spend);
                decimal before = EcoResearchFreeCash(s);
                Check(!EcoResearchFunded(s) && before < threshold, "premature research");
                Close(order);
                decimal after = EcoResearchFreeCash(s);
                Check(order.Delivered && after - before == order.Fee && EcoResearchFunded(s), "settled cash unlock");
                VerifyResearchReceipt();
                GD.Print($"VENDOR research company={c.Id} employees=4 releases=0 threshold={threshold} freeBefore={before} receipt={order.Fee} freeAfter={after}");
                try { VerifyVendorResearchHiring(s); }
                catch { TraceVendorRecruitment(s); throw; }
                VerifyVendorResearchStart(s);
                var project = ActiveRivalProductResearch().Single(p => p.CompanyId == CompetitorAI.IndustryStudioId(s) && p.Kind == RivalProductKind.Software);
                string source = "QA research project " + project.Id;
                GameMonth++;
                TechAvailability.AdvanceMonth(CalendarYearAt(GameMonth), GameMonth);
                AdvanceRivalProductResearch();
                Check(project.CompletedPersonMonths > 0, source + " did not advance");
                GD.Print($"VENDOR MANUAL WORK month={GameMonth} project={project.Id} work={project.CompletedPersonMonths} staff={s.EmployeeCount}");
                Check(c.Tier == CompetitorTier.Specialist && s.Releases.Count == 0, "research required promotion");
                return;
            }
            Close(order);
            if (month == 2 || month == 5 || month == 7) Check(order.Delivered && order.F17Escrow == 0, "delivery");
            if (month == 5) order = Sign(901000 + month);
        }
        Check(EcoVendorPerformance(s.Name).Delivered == 3 && s.Releases.Count == 0 && F17VendorCapacity(s) == capacity &&
            F17CommissionVendors(CommissionService.Art).Contains(s), "continuity");
        GD.Print("VENDOR delivered=3 releases=0 capacity_after=" + F17VendorCapacity(s));
        c.InRestructuring = true; c.Divisions.RemoveAll(d => d.Kind != EmpireKind.Software);
        Check(CompleteCompetitorRestructuring(s.Name), "restructuring");
        for (int q = 1; q <= AIStudio.ExitQuarters; q++) {
            GameMonth += 3;
            s.PostCash(-Math.Max(10000d, s.Money + 10000d), StudioCashKind.Expense, "qa/operating-loss");
            _competitor.VendorRiskClose(GameMonth);
            if (q < AIStudio.ExitQuarters) Check(s.IsOperating, "premature exit");
        }
        Check(Population.Archive.Any(x => x.Id == c.Id) && PopulationById(c.Id) == null, "missing closure");
        GD.Print("VENDOR exit after quarters=" + AIStudio.ExitQuarters);
        var team = new Team { Name = "QA", Members = [new Employee { Name = "QA", Salary = 100 }] };
        _teamMgr.Teams.Clear(); // Isolate the paid team from the zero-salary founder.
        _teamMgr.Teams.Add(team);
        var task = new OutsourceTask { Name = "QA", F17Client = buyer.Name, F17Work = 901099, F17Title = "QA",
            RequiredSkill = SkillType.Art, RequiredLevel = 0, Duration = 2, Remaining = 2, Reward = 20000 };
        _competitor.UpcomingReleases.Add((buyer, new AIStudio.AIGameRelease { Name = "QA", WorkSerial = task.F17Work }, 9));
        OutsourceTaskPool.Add(task);
        Industry.GroupPolicy = new() { SingleLimit = 100000 }; EcoAutoAcceptOrders(); Check(!task.Accepted, "disabled");
        Industry.GroupPolicy = GroupPolicy with { AutoAcceptOrders = true, CashReserve = long.MaxValue };
        EcoAutoAcceptOrders(); Check(!task.Accepted, "reserve");
        Industry.GroupPolicy = GroupPolicy with { CashReserve = 0 };
        task.Reward = 1; EcoAutoAcceptOrders(); Check(!task.Accepted, "loss gate");
        task.Reward = 20000; EcoAutoAcceptOrders();
        Check(task.Accepted && task.F17ClientEscrow > 0, $"enabled {PreviewOutsourceDelivery(team, task).DisabledReason} eta={DeliveryEstimate(team,task)}");
        GD.Print("VENDOR disabled=blocked reserve=blocked loss=blocked enabled=accepted");
    }
    private void VerifyStartupCommissionBuyer()
    {
        var buyer = FundPopulationStartup(EmpireKind.Games, null, "QA first title commission buyer", 2, null, 500000, officeRegion: HomeRegion);
        if (buyer == null) throw new InvalidOperationException("startup commission buyer could not be formed");
        var company = PopulationCompany(buyer.Name);
        company.StartupGame = new("ADOS", 0, GameMonth + 24, 2);
        BindTierOne(company, buyer);
        buyer.Payroll?.Contracts.Clear();
        buyer.RegisterStaffContract("qa-commission-founders", 1000f, IndustryDepartment.Production, 2);
        const long serial = 901003;
        var title = new AIStudio.AIGameRelease { Name = "QA first title", WorkSerial = serial, Production = new(15) };
        _competitor.UpcomingReleases.Clear();
        _competitor.UpcomingReleases.Add((buyer, title, 12));
        string work = CompetitorAI.GetRivalWorkId(buyer, title);
        string source = IndustryReplay.StudioKey("commission/" + work);
        decimal reserve = EcoGameStartupReserve(buyer);
        decimal fee = F17ServiceFee(F17RivalService);
        if (reserve <= buyer.EmployeeCount * (decimal)PopRules.ReservePerWorker)
            throw new InvalidOperationException($"startup reserve {reserve} must exceed worker floor");

        void SetWallet(decimal cash) {
            decimal delta = cash - buyer.Wallet.Available;
            buyer.PostCash((double)delta, delta < 0 ? StudioCashKind.Expense : StudioCashKind.Grant, "qa/commission-budget", exact: delta);
        }
        StudioCashVoucher[] EscrowVouchers() => buyer.CashCompany.CashBook.Vouchers.Where(v =>
            v.Kind == StudioCashKind.Contract && v.Source == source).ToArray();
        int Bookings() => _competitor.OperatingStudios.Sum(s => F17VendorBookings(s.Name));

        SetWallet(reserve + fee - .01m);
        decimal before = buyer.Wallet.Available;
        int bookings = Bookings();
        int orders = Industry.F17RivalCommissions.Count;
        if (!F17BuyerCanFund(buyer, fee) || EcoGameStartupAllowsSpend(buyer, fee))
            throw new InvalidOperationException("fixture did not isolate startup budget at the standard fee");
        F17MatchRivalCommissions();
        if (buyer.Wallet.Available != before || Bookings() != bookings || Industry.F17RivalCommissions.Count != orders ||
            Industry.F17ProcuredWork.Contains(work) || EscrowVouchers().Length != 0)
            throw new InvalidOperationException("rejected commission consumed buyer cash or booked a vendor");
        GD.Print($"VENDOR BUYER stage=blocked reserve={reserve} fee={fee} cashBefore={before} cashAfter={buyer.Wallet.Available} orders={orders} bookings={bookings}");

        SetWallet(reserve + fee);
        string quotedVendor = null;
        QaBeforeF17RivalEscrow = (client, quotedWork, seller, escrow) => {
            if (client != buyer || quotedWork != serial || escrow != fee)
                throw new InvalidOperationException("unexpected final commission quote");
            quotedVendor = seller;
            SetWallet(reserve + fee - .01m);
        };
        try { F17MatchRivalCommissions(); }
        finally { QaBeforeF17RivalEscrow = null; }
        if (quotedVendor == null || buyer.Wallet.Available != reserve + fee - .01m || Bookings() != bookings ||
            Industry.F17RivalCommissions.Count != orders || Industry.F17ProcuredWork.Contains(work) || EscrowVouchers().Length != 0)
            throw new InvalidOperationException("stale quote committed escrow or took a vendor seat");
        GD.Print($"VENDOR BUYER stage=stale buyer={company.Id} work={work} seller={quotedVendor} escrow={fee} debit=0 bookings={Bookings()}");

        SetWallet(reserve + fee);
        before = buyer.Wallet.Available;
        F17MatchRivalCommissions();
        var signed = Industry.F17RivalCommissions.Single(x => x.Buyer == buyer.Name && x.WorkSerial == serial).Order;
        var vendor = RivalStudio(signed.F17Vendor);
        if (vendor?.Name != quotedVendor || before - buyer.Wallet.Available != fee || buyer.Wallet.Available != reserve || signed.F17Escrow != fee ||
            EscrowVouchers().Single().ExactAmount != -fee || Bookings() != bookings + 1 || !Industry.F17ProcuredWork.Contains(work))
            throw new InvalidOperationException("exactly funded commission did not book and debit once");
        GD.Print($"VENDOR BUYER stage=signed buyer={company.Id} work={work} seller={vendor.Name} escrow={fee} paid={fee} remaining={buyer.Wallet.Available} bookings={Bookings()}");

        SetWallet(1m);
        decimal vendorBefore = vendor.Wallet.Available;
        for (GameMonth = signed.Signed + 1; GameMonth <= signed.Scheduled; GameMonth++)
            F17SettleRivalCommissions(F17VendorAssignments());
        F17SettleRivalCommissions(F17VendorAssignments());
        if (!signed.Delivered || signed.F17Escrow != 0 || vendor.Wallet.Available - vendorBefore != fee ||
            buyer.Wallet.Available != 1m || EscrowVouchers().Length != 1 || Bookings() != bookings)
            throw new InvalidOperationException("existing commission did not settle once from escrow");
        GD.Print($"VENDOR BUYER stage=delivered buyer={company.Id} work={work} seller={vendor.Name} escrow={fee} credited={vendor.Wallet.Available - vendorBefore} buyerCash={buyer.Wallet.Available}");

        company.StartupGame = null;
        title.WorkSerial++;
        _competitor.UpcomingReleases[0] = (buyer, title, 12);
        decimal ordinary = fee + buyer.EmployeeCount * (decimal)PopRules.ReservePerWorker;
        SetWallet(ordinary);
        F17MatchRivalCommissions();
        if (!Industry.F17RivalCommissions.Any(x => x.Buyer == buyer.Name && x.WorkSerial == title.WorkSerial) ||
            buyer.Wallet.Available != ordinary - fee)
            throw new InvalidOperationException("unprotected buyer did not retain its ordinary funding gate");
        GD.Print($"VENDOR BUYER stage=ordinary paid={fee} remaining={buyer.Wallet.Available}");

        company.StartupGame = new("ADOS", 0, GameMonth + 24, 2);
        title.WorkSerial++;
        _competitor.UpcomingReleases[0] = (buyer, title, 12);
        reserve = EcoGameStartupReserve(buyer);
        var team = new Team { Name = "QA art supplier", Members = [new Employee { Name = "QA artist", Salary = 100 }] };
        _teamMgr.Teams.Clear();
        _teamMgr.Teams.Add(team);
        var task = new OutsourceTask { Name = "QA art", F17Client = buyer.Name, F17Work = title.WorkSerial, F17Title = title.Name,
            F17OfferMonth = GameMonth, RequiredSkill = SkillType.Art, RequiredLevel = 0, Duration = 2, Remaining = 2, Reward = (float)fee };
        OutsourceTaskPool.Add(task);
        SetWallet(reserve + fee);
        var offer = PreviewOutsourceDelivery(team, task);
        if (offer.DisabledReason != null) throw new InvalidOperationException($"player supplier fixture unavailable: {offer.DisabledReason}");
        SetWallet(reserve + fee - .01m);
        before = buyer.Wallet.Available;
        if (PreviewOutsourceDelivery(team, task).DisabledReason != Loc.Tr("fix.f17.funds") ||
            SignOutsourceDelivery(team, task, offer) || F17EscrowClient(task) || buyer.Wallet.Available != before ||
            task.F17ClientEscrow != 0 || task.Accepted || task.AssignedTeam != null || team.CurrentContract != null ||
            Industry.F17ProcuredWork.Contains(CompetitorAI.GetRivalWorkId(buyer, title)))
            throw new InvalidOperationException("player supplier rejection debited escrow or locked its team");
        GD.Print($"VENDOR BUYER stage=player-blocked buyer={company.Id} work={title.WorkSerial} seller=player escrow={fee} debit=0 teamLocked=false");
        SetWallet(reserve + fee);
        if (!SignOutsourceDelivery(team, task, offer) || buyer.Wallet.Available != reserve ||
            !task.Accepted || task.AssignedTeam != team || team.CurrentContract == null ||
            task.F17ClientEscrow + OutsourceContract.DepositFor(task.Reward) != task.Reward)
            throw new InvalidOperationException("player supplier exact funding did not sign and escrow");
        GD.Print($"VENDOR BUYER stage=player-signed buyer={company.Id} work={title.WorkSerial} seller=player escrow={fee} paid={fee} remaining={buyer.Wallet.Available}");
    }

    private void VerifyStartupPublicMarket()
    {
        static void Check(bool ok, string reason) { if (!ok) throw new InvalidOperationException(reason); }
        _tutorialMgr.RestoreProgress(0, true, true);
        Check(CommissionMarketOpen, "public commission market must be open");
        var buyer = FundPopulationStartup(EmpireKind.Games, null, "QA public commission buyer", 2, null, 500000, officeRegion: HomeRegion);
        Check(buyer != null, "public buyer was not formed");
        var company = PopulationCompany(buyer.Name);
        company.StartupGame = new("ADOS", 0, GameMonth + 24, 2);
        BindTierOne(company, buyer);
        buyer.Payroll?.Contracts.Clear();
        buyer.RegisterStaffContract("qa-public-market-founders", 1000f, IndustryDepartment.Production, 2);
        var title = new AIStudio.AIGameRelease { Name = "QA public title", WorkSerial = 901010, Production = new(15) };
        _competitor.UpcomingReleases.Clear();
        _competitor.UpcomingReleases.Add((buyer, title, 12));
        OutsourceTaskPool.RemoveAll(task => !task.Accepted && task.F17Client != null);
        _teamMgr.Teams.Clear();

        Team Supplier(string name, SkillType skill) {
            var member = new Employee { Name = name, Salary = 100 };
            member.SetSkill(skill, FixF17Balance.Value.NamedWorkSkill);
            var team = new Team { Name = name, Members = [member] };
            _teamMgr.Teams.Add(team);
            return team;
        }
        void SetWallet(decimal cash) {
            decimal delta = cash - buyer.Wallet.Available;
            buyer.PostCash((double)delta, delta < 0 ? StudioCashKind.Expense : StudioCashKind.Grant, "qa/public-market-budget", exact: delta);
        }
        StudioCashVoucher[] Debits(long work) => buyer.CashCompany.CashBook.Vouchers.Where(v =>
            v.Kind == StudioCashKind.Contract && v.Source == IndustryReplay.StudioKey("commission/" + work)).ToArray();
        bool Artwork(OutsourceTask task) => task.F17Client == buyer.Name && task.F17Work == title.WorkSerial;

        decimal artworkFee = F17ServiceFee(CommissionService.Art);
        decimal reserve = EcoGameStartupReserve(buyer);
        decimal ordinaryFloor = buyer.EmployeeCount * (decimal)PopRules.ReservePerWorker;
        Check(reserve > ordinaryFloor, $"public buyer startup reserve {reserve} must exceed ordinary floor {ordinaryFloor}");
        SetWallet(reserve + artworkFee - .01m);
        var opening = buyer.Wallet;
        F17OfferNamedOutsource();
        Check(!OutsourceTaskPool.Any(Artwork) && buyer.Wallet == opening && Debits(title.WorkSerial).Length == 0,
            "underfunded game reached the public board or lost cash");
        GD.Print($"VENDOR PUBLIC stage=offer-blocked buyer={company.Id} work={title.WorkSerial} seller=player escrow={artworkFee} wallet={opening.Available} offers=0 debits=0");

        SetWallet(reserve + artworkFee);
        opening = buyer.Wallet;
        F17OfferNamedOutsource();
        var art = OutsourceTaskPool.Single(Artwork);
        Check(art.F17OfferMonth == GameMonth && art.RequiredSkill == SkillType.Art && (decimal)art.Reward == artworkFee &&
            buyer.Wallet == opening && Debits(art.F17Work).Length == 0, "public artwork offer booked cash or has the wrong identity");
        var artist = Supplier("QA public artist", SkillType.Art);
        var quote = PreviewOutsourceDelivery(artist, art);
        Check(quote.DisabledReason == null, $"public artwork preview failed: {quote.DisabledReason}");
        GD.Print($"VENDOR PUBLIC stage=preview buyer={company.Id} work={art.F17Work} seller=player escrow={art.Reward} offerMonth={art.F17OfferMonth} enabled=true");

        SetWallet(reserve + artworkFee - .01m);
        opening = buyer.Wallet;
        Check(PreviewOutsourceDelivery(artist, art).DisabledReason == Loc.Tr("fix.f17.funds") &&
            !SignOutsourceDelivery(artist, art, quote) && buyer.Wallet == opening && Debits(art.F17Work).Length == 0 &&
            !art.Accepted && art.AssignedTeam == null && art.F17ClientEscrow == 0 && artist.Task == TeamTask.None &&
            artist.CurrentContract == null && !Industry.F17ProcuredWork.Contains(CompetitorAI.GetRivalWorkId(buyer, title)),
            "stale public artwork quote debited or locked the supplier");
        GD.Print($"VENDOR PUBLIC stage=sign-blocked buyer={company.Id} work={art.F17Work} seller=player escrow={art.Reward} wallet={opening.Available} debits=0 teamLocked=false");

        SetWallet(reserve + artworkFee);
        Check(SignOutsourceDelivery(artist, art, quote) && art.Accepted && art.AssignedTeam == artist &&
            buyer.Wallet.Available == reserve && Debits(art.F17Work).Single().ExactAmount == -artworkFee &&
            !SignOutsourceDelivery(artist, art, quote) && Debits(art.F17Work).Length == 1,
            "public artwork exact funding did not sign and debit once");
        GD.Print($"VENDOR PUBLIC stage=signed buyer={company.Id} work={art.F17Work} seller=player escrow={art.Reward} paid={artworkFee} remaining={buyer.Wallet.Available}");

        GameMonth++;
        var software = new RivalProductResearchProject { CompanyId = CompetitorAI.IndustryStudioId(buyer), Id = "qa-public-software",
            StartedMonth = GameMonth, Kind = RivalProductKind.Software, RequiredPersonMonths = 5 };
        _rivalProductResearch.Active.Add(software);
        decimal softwareFee = EcoProductTerms(EmpireKind.Software).Fee;
        SetWallet(ordinaryFloor + softwareFee);
        opening = buyer.Wallet;
        Check(EcoGameStartupProtected(buyer) && !EcoGameStartupAllowsSpend(buyer, softwareFee) && F17BuyerCanFund(buyer, softwareFee),
            "software must pass only the ordinary floor at the exact price");
        F17OfferNamedOutsource();
        var product = OutsourceTaskPool.Single(task => task.F17Client == buyer.Name && task.F17Work < 0);
        var job = Industry.EcoProductJobs[product.F17Work];
        Check(job.Project == software.Id && job.Kind == EmpireKind.Software && product.F17OfferMonth == GameMonth &&
            product.RequiredSkill == SkillType.Program && (decimal)product.Reward == softwareFee && buyer.Wallet == opening &&
            Debits(product.F17Work).Length == 0, "software offer did not reach the board at the ordinary floor");
        var programmer = Supplier("QA public programmer", SkillType.Program);
        var softwareQuote = PreviewOutsourceDelivery(programmer, product);
        Check(softwareQuote.DisabledReason == null, $"public software preview failed: {softwareQuote.DisabledReason}");
        SetWallet(ordinaryFloor + softwareFee - .01m);
        opening = buyer.Wallet;
        Check(PreviewOutsourceDelivery(programmer, product).DisabledReason == Loc.Tr("fix.f17.funds") &&
            !SignOutsourceDelivery(programmer, product, softwareQuote) && buyer.Wallet == opening && Debits(product.F17Work).Length == 0 &&
            !job.Signed && !product.Accepted && programmer.CurrentContract == null, "software bypassed its ordinary floor");
        SetWallet(ordinaryFloor + softwareFee);
        Check(SignOutsourceDelivery(programmer, product, softwareQuote) && job.Signed && product.Accepted &&
            product.AssignedTeam == programmer && buyer.Wallet.Available == ordinaryFloor &&
            Debits(product.F17Work).Single().ExactAmount == -softwareFee, "software did not sign at its ordinary floor");
        GD.Print($"VENDOR PUBLIC stage=software-signed buyer={company.Id} work={product.F17Work} seller=player escrow={product.Reward} ordinaryFloor={ordinaryFloor} startupReserve={EcoGameStartupReserve(buyer)} paid={softwareFee} remaining={buyer.Wallet.Available} ordinaryShortfallBlocked=true");
    }

    private void VerifyExpandedResearchRetry(AIStudio studio, CompetitorLegalCompany company)
    {
        const TalentMarketDomain domain = TalentMarketDomain.Software;
        const RivalProductKind role = RivalProductKind.Software;
        company.Asset = "games";
        company.Divisions[0].Kind = EmpireKind.Games;
        var orders = new List<StudioOfficeOrder>();
        QuoteStudioHiringOffices(studio, 1, orders);
        foreach (var order in orders) studio.SignOffices(order);
        GameMonth = 2;
        decimal wallet = studio.Wallet.Available;
        if (!EcoPeripheral(studio) || !EcoOpenResearchUnit(studio, EmpireKind.Software) || EcoPeripheral(studio) ||
            company.Divisions.Count != 2 || wallet - studio.Wallet.Available != 15000m)
            throw new InvalidOperationException("paid second research department was not opened");
        string owner = CompetitorAI.IndustryStudioId(studio);
        var subject = new Dictionary<string, AIStudio> { [owner] = studio };
        void Plan() => PlanResearchForStudios(subject, new RivalResearchInstalledMarket(this, GameMonth));
        bool HasReservedDemand() => _rivalTalentDemand.Any(d => d.Company == studio.Name && d.ResearchRole == role);
        Plan();
        if (!HasReservedDemand())
            throw new InvalidOperationException("new research department did not request its first hire");
        // The first recruitment window expires without processing the request.
        _rivalTalentDemand.RemoveAll(d => d.Company == studio.Name && d.ResearchRole == role);
        if (Recruitment.Pending.Any(h => h.Company == studio.Name && h.Person.Domain == domain))
            throw new InvalidOperationException("sealed first round already hired");
        GD.Print($"VENDOR RETRY first month={GameMonth} divisions={company.Divisions.Count} setup={wallet - studio.Wallet.Available} signed=false");
        GameMonth++;
        Recruitment.AddReleased(new TalentApplicant(0, "QA Expansion Engineer", domain, 3, 20, 0, GameMonth,
            GameMonth, TalentSource.Released, Specialty: 1) { Region = StudioOfficeRegion(studio) ?? HomeRegion }, GameMonth);
        Plan();
        if (EcoPeripheral(studio) || !HasReservedDemand())
            throw new InvalidOperationException("expanded specialist did not retry its reserved software hire");
        int vouchers = studio.CashCompany.CashBook.Vouchers.Count;
        TickTalentMarket();
        var hire = Recruitment.Pending.Single(h => h.Company == studio.Name && h.Person.Domain == domain && h.ProjectReserve > 0);
        var fee = studio.CashCompany.CashBook.Vouchers.Skip(vouchers).Single(v =>
            v.Kind == StudioCashKind.Payroll && v.Source == IndustryReplay.StudioKey("recruitment"));
        if (fee.ExactAmount != -(TalentMarket.PostingFee + TalentMarket.OfferFee))
            throw new InvalidOperationException("expanded specialist recruitment fee mismatch");
        GD.Print($"VENDOR RETRY signed month={GameMonth} id={hire.Person.Id} fees={-fee.ExactAmount} reserve={hire.ProjectReserve}");
        GameMonth++;
        StartTalentMarketHires();
        if (F19SignedRivalRoster(studio).All(p => p.Id != hire.Person.Id))
            throw new InvalidOperationException("expanded specialist did not start its reserved hire");
        var contract = studio.Payroll.Contracts.Single(c => c.Source == MarketContract(hire.Person.Id));
        vouchers = studio.CashCompany.CashBook.Vouchers.Count;
        studio.BillStaff(GameMonth);
        decimal wages = -studio.CashCompany.CashBook.Vouchers.Skip(vouchers).Where(v =>
            v.Kind == StudioCashKind.Payroll && v.Source == IndustryReplay.StudioKey("salary"))
            .Sum(v => v.ExactAmount ?? (decimal)v.Amount);
        if (contract.Salary != hire.Person.Salary || wages < (decimal)contract.Salary || studio.Payroll.WageBalance != 0)
            throw new InvalidOperationException("expanded specialist research payroll remains unpaid");
        GD.Print($"VENDOR RETRY joined month={GameMonth} id={hire.Person.Id} wage={contract.Salary} payroll={wages} divisions={company.Divisions.Count}");
        Plan();
        var project = ActiveRivalProductResearch().Single(p => p.CompanyId == owner && p.Kind == role);
        GameMonth++;
        TechAvailability.AdvanceMonth(CalendarYearAt(GameMonth), GameMonth);
        AdvanceRivalProductResearch();
        decimal contribution = project.F19Contributors.GetValueOrDefault(hire.Person.Id);
        if (project.CompletedPersonMonths <= 0 || contribution <= 0)
            throw new InvalidOperationException("expanded specialist research hire did not advance the project");
        GD.Print($"VENDOR RETRY work month={GameMonth} project={project.Id} work={project.CompletedPersonMonths} contribution={contribution}");
    }

    private static void VerifyResearchRecruitmentIdentity()
    {
        var market = new TalentMarket(701);
        var domain = TalentMarketDomain.Software;
        var person = market.RegisterStaff("origin", new TalentApplicant(0, "QA Software", domain, 3, 20, 2500, 0, 0,
            TalentSource.Opening) { Region = "EM" });
        var originalKey = MarketContract(person.Id);
        market.UpdateIncumbent("origin", person with { Contract = originalKey });
        if (!market.ResignIncumbent("origin", person.Id, 1, p => p.Contract == originalKey) ||
            market.FindApplicant(person.Id)?.Contract != null || market.Roster("origin").Count != 0)
            throw new InvalidOperationException("software candidate was not released from the first payroll");
        foreach (string company in new[] { "competitor", "next" }) {
            int salary = company == "next" ? 3500 : 3300;
            var job = market.Post(company, domain, 0, 20, 1, 4000, 90, 1, _ => true);
            if (market.Offer(job.Id, person.Id, salary, 3000, 1, _ => true)?.State != TalentOfferState.Ready)
                throw new InvalidOperationException("second employer offer failed");
        }
        market.CloseOffers(1);
        market.StartHires(2, _ => false);
        if (market.Pending.Single().Company != "next" || market.FindApplicant(person.Id) != null)
            throw new InvalidOperationException("pending candidate became available during budget recheck");
        market.StartHires(2, h => h.Person.Id == person.Id, h => h.Person with { Contract = MarketContract(h.Person.Id) });
        if (market.Pending.Count != 0 || market.Roster("next").Single().Contract != originalKey ||
            market.Roster("origin").Count != 0 || market.Roster("competitor").Count != 0)
            throw new InvalidOperationException("software candidate must have exactly one current employer");
        GD.Print($"VENDOR REHIRE applicant={person.Id} payrollKey={originalKey} first=origin next=next simultaneous=false");
    }

    private void TraceVendorRecruitment(AIStudio studio, string stage = "after-close", int? marketMonth = null)
    {
        const int fees = TalentMarket.PostingFee + TalentMarket.OfferFee;
        var domain = TalentMarketDomain.Software;
        string region = StudioOfficeRegion(studio) ?? HomeRegion;
        decimal reserve = EcoFirstResearchReserve(studio);
        decimal cash = RivalResearchAvailableCash(studio);
        int wageCap = (int)Math.Clamp((cash - reserve - fees) / 3m, 0m, int.MaxValue);
        int attraction = Math.Min(100, MarketAttraction(domain, wageCap, studio) + 20);
        var job = new TalentVacancy(0, studio.Name, domain, 0, TalentProgression.MaximumRank, 1, wageCap,
            attraction, GameMonth - TalentMarket.OfferMonths, false, true);
        var applicants = Recruitment.Applicants.Where(x => x.Name == "QA Vendor Architect").ToArray();
        var matches = Recruitment.Matches(job, marketMonth ?? GameMonth).Select(x => x.Id).ToHashSet();
        var office = QuoteStudioHiringOffices(studio, 1);
        long localSeats = studio.Payroll?.Offices?.Where(x => x.Region == region).Sum(x => x.Seats) ?? 0;
        GD.Print($"VENDOR RECRUIT stage={stage} month={GameMonth} employer={WorkforceEmployer(studio)} reputation={studio.Reputation} attraction={attraction} cap={wageCap} cash={cash} wallet={studio.Wallet.Available} reserve={reserve} applicantCount={applicants.Length} matches={matches.Count} region={region} localSeats={localSeats} move={office.MoveCost} rent={office.Rent} payroll={studio.MonthlyStaffCost} unpaid={studio.SeniorPayrollDue} debt={RivalResearchDebtDue(studio)}");
        foreach (var person in applicants) {
            int market = MarketWage(person, region);
            int salary = Math.Max(market, Recruitment.QuoteOffer(job, person, market));
            bool canFund = CanFundSystemsOffer(studio, salary, reserve, fees, domain);
            decimal spendable = studio.Wallet.Available - reserve;
            decimal? required = WorkforceRequiredCash(studio, new WorkforceOpportunity(3, spendable, 0m), domain, salary, fees);
            int bestCompetingSalary = Recruitment.Offers.Where(x => x.ApplicantId == person.Id && x.State == TalentOfferState.Ready)
                .Select(x => x.Salary).DefaultIfEmpty().Max();
            GD.Print($"VENDOR APPLICANT id={person.Id} match={matches.Contains(person.Id)} market={market} salary={salary} strongest={bestCompetingSalary} relocation={CareerMobility.RelocationPremium(person.Region, region, person.Rank)} required={required} spendable={spendable} canFund={canFund} contributes={RivalResearchCanContribute(RivalProductKind.Software, [person])}");
        }
    }

    private void VerifyFirstTitleGate()
    {
        var sample = new CompetitorOperatingClose(64235.69921875, 14297.099609375, 0, 0, 0);
        int starterMonths = CompetitorAI.B10MinimumTitleDuration(CompetitorAI.EcoStarterConcept("QA", 5), null, 1982, .84);
        if (Math.Abs(sample.Shortfall(22, 7750) - 258050.4921875) > .001 || starterMonths <= 5 || sample.Shortfall(starterMonths, 7750) <= 0)
            throw new Exception("125 wage reserve");
        GD.Print($"VENDOR company=125 minimum={starterMonths} shortfall={sample.Shortfall(22, 7750)}");
        var studio = _competitor.OperatingStudios.First(x => PopulationCompany(x.Name) is { Id: > 0 } c &&
            F17IndependentCompany(x.Name) && OrdinaryTitleEligibility(x, c.Id, GameMonth) == null);
        var company = PopulationCompany(studio.Name);
        var original = (company.Tier, studio.Releases, studio.Money);
        int count = Industry.F17RivalCommissions.Count;
        try {
            studio.Releases = new();
            foreach (var tier in new[] { CompetitorTier.Specialist, CompetitorTier.Full }) {
                company.Tier = tier;
                int month = GameMonth + (company.Id % 3 == GameMonth % 3 ? 1 : 0);
                if (OrdinaryTitleEligibility(studio, company.Id, month) != null) throw new Exception("first title blocked " + tier);
                studio.Money = 0;
                if (OrdinaryTitleEligibility(studio, company.Id, month) == null) throw new Exception("unfunded title " + tier);
                studio.Money = original.Money;
                int staff = CompetitorGameStaff(studio);
                for (int i = 0; i < staff; i++) Industry.F17RivalCommissions.Add(new("QA", 200000 + i,
                    new(CommissionService.Art, 30000, GameMonth, GameMonth + 2, GameMonth + 2) { F17Vendor = studio.Name, F17Escrow = 30000 }));
                if (OrdinaryTitleEligibility(studio, company.Id, month) == null) throw new Exception("double-booked title " + tier);
                Industry.F17RivalCommissions.RemoveRange(count, Industry.F17RivalCommissions.Count - count);
            }
            GD.Print("VENDOR first title both tiers eligible; no cash and staff committed blocked");
        } finally {
            (company.Tier, studio.Releases, studio.Money) = original;
            Industry.F17RivalCommissions.RemoveRange(count, Industry.F17RivalCommissions.Count - count);
        }
    }

    private void VerifyF17Bids()
    {
        int duration = F17CommissionDuration(F17RivalService);
        var vendors = F17CommissionVendors(F17RivalService).ToArray();
        var bids = new F17BidBook(this, duration, vendors);
        int previous = Industry.F17RivalCommissions.Count, checkedBuyers = 0;
        try {
            foreach (var buyer in _competitor.OperatingStudios.OrderByDescending(s => s.Money)) {
                var quote = vendors.Where(vendor => vendor.Name != buyer.Name && F17VendorBookings(vendor.Name) < F17VendorCapacity(vendor))
                    .Select(vendor => (Vendor: vendor, Order: F17QuoteNamedCommission(F17RivalService, F17ServiceFee(F17RivalService), GameMonth + duration, vendor)))
                    .Where(bid => F17BuyerCanFund(buyer, bid.Order.Fee) &&
                        EcoVendorAccepts(bid.Vendor, bid.Order.F17Escrow, duration))
                    .OrderBy(bid => bid.Order.Fee)
                    .ThenByDescending(bid => EcoIsSpecialistVendor(bid.Vendor.Name) || EcoVendorHasBusiness(bid.Vendor.Name))
                    .ThenBy(bid => EcoVendorQuarterRevenue(bid.Vendor.Name, GameMonth))
                    .ThenByDescending(bid => bid.Vendor.Reputation)
                    .ThenBy(bid => bid.Vendor.Name, StringComparer.Ordinal).FirstOrDefault();
                var winner = bids.Select(buyer);
                if (winner?.Vendor != quote.Vendor || winner?.Order != quote.Order) throw new Exception("Bid mismatch: " + buyer.Name);
                checkedBuyers++;
                if (winner == null) continue;
                Industry.F17RivalCommissions.Add(new(buyer.Name, 800000 + checkedBuyers, winner.Order));
                bids.Signed(winner.Vendor);
            }
            int signed = Industry.F17RivalCommissions.Count - previous;
            if (signed < 1) throw new Exception("No bids compared");
            GD.Print($"VENDOR equivalent buyers={checkedBuyers} sellers={vendors.Length} signed={signed}");
        } finally { Industry.F17RivalCommissions.RemoveRange(previous, Industry.F17RivalCommissions.Count - previous); }
    }

}
#endif
