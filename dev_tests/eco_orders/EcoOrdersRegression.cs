#if DEBUG
using System;
using System.Linq;
using System.Text.Json;

// Include this partial only in an isolated game harness. Call after initializing campaign rules.
public partial class GameManager
{
    internal void RunEcoOrdersRegression()
    {
        static void Check(bool ok, string message) { if (!ok) throw new Exception("eco-orders: " + message); }
        int month = GameMonth;
        var industry = Industry;
        var research = _rivalProductResearch;
        try
        {
            Industry = new();
            _rivalProductResearch = new();
            GameMonth = 11;
            var order = new CommissionOrder(CommissionService.ConsolePort, 1001, 11, 13, 13)
                { F17Vendor = "fixture", F17Escrow = 1001 };
            Check(!F17AdvanceCommission(order, true) && order.F17MonthsWorked == 0, "signature month");
            GameMonth++;
            Check(!F17AdvanceCommission(order, false) && order.F17MonthsWorked == 0, "no capacity");
            Check(!F17AdvanceCommission(order, true) && !F17AdvanceCommission(order, true) && order.F17MonthsWorked == 1, "duplicate close");
            var saved = JsonSerializer.Serialize(new EcoProductOrder(-1, "buyer", EmpireKind.Compiler, order));
            order = JsonSerializer.Deserialize<EcoProductOrder>(saved).Order;
            GameMonth++;
            Check(order.F17Escrow == 1001 && F17AdvanceCommission(order, true), "reload and deliver");
            order.F17Failed = true;
            Check(!F17AdvanceCommission(order, true), "default is terminal");
            GameMonth += FixF17Balance.Value.VendorDelayLimit;
            Check(F17CommissionExpired(order), "deadline");
            var payment = new OutsourceContract { Payment = 1001, DepositPaid = OutsourceContract.DepositFor(1001) };
            Check(payment.DepositPaid == 500 && payment.FinalPaymentAfterDelay(1) == 425, "late rounding");
            Check(payment.FinalPaymentAfterDelay(7) == 0, "no negative tail");
            var project = new RivalProductResearchProject { CompanyId = "C", Id = "compiler", StartedMonth = 2,
                Kind = RivalProductKind.Compiler, RequiredPersonMonths = 10, CompletedPersonMonths = 9 };
            _rivalProductResearch.Active.Add(project);
            Industry.EcoProductJobs.Add(-1, new("buyer", "C", EmpireKind.Compiler, "compiler", 2, 8) { Signed = true });
            Check(!EcoDeliverProduct(-1, "other"), "wrong buyer");
            Check(EcoDeliverProduct(-1, "buyer") && project.CompletedPersonMonths == 10, "bounded progress");
            Check(!EcoDeliverProduct(-1, "buyer"), "duplicate receipt");
            var plan = new SoftwareProject { Progress = 40, Defects = 2 };
            _rivalProductResearch.Active.Add(new() { CompanyId = "C", Id = "pkg", StartedMonth = 2,
                Kind = RivalProductKind.Software, Software = plan, RequiredPersonMonths = 10, CompletedPersonMonths = 4 });
            Industry.EcoProductJobs.Add(-2, new("buyer", "C", EmpireKind.Software, "pkg", 2, 8) { Signed = true });
            Check(EcoDeliverProduct(-2, "buyer") && plan.Progress == 60 && plan.Defects < 2, "software delivered");
            Check(EcoProductTerms(EmpireKind.OS) == (3, 18000L) && EcoProductTerms(EmpireKind.Hardware) == (3, 18000L), "design terms");
            Check(EcoProductTerms(EmpireKind.Compiler) == (2, 12000L), "toolchain terms");
            Check(EcoDesignCredit(1, 3) == .25 && EcoDesignCredit(.125, 3) == .0625, "reserve final work");
            Check(!EcoDesignOpen(new() { TapeoutDueMonth = 20 }), "no tapeout overlap");
            Check(!EcoDesignOpen(new() { MaskSpent = 1 }), "no duplicate masks");
            Check(!EcoDesignOpen(new() { PublishedMonth = 19 }), "no published chip work");
        }
        finally { Industry = industry; _rivalProductResearch = research; GameMonth = month; }
        RunEcoCashCase(EmpireKind.OS, false);
        RunEcoCashCase(EmpireKind.Hardware, false);
        RunEcoCashCase(EmpireKind.Hardware, true);
        RunEcoCashCase(EmpireKind.OS, false, legacy: true);
        RunEcoCashCase(EmpireKind.Hardware, false, legacy: true);
        RunEcoCashCase(EmpireKind.Hardware, true, legacy: true);
    }

    private void RunEcoCashCase(EmpireKind kind, bool tapeout, bool legacy = false)
    {
        void Assert(bool ok, string stage) { if (!ok) throw new Exception($"eco-orders {kind} {stage}"); }
        int start = GameMonth;
        var journal = IndustryKernelMonthUndo.Begin(this);
        try
        {
            var seed = _competitor.OperatingStudios.First(s => F17IndependentCompany(s.Name) && s.EmployeeCount > 0 &&
                PopulationCompany(s.Name) is { Id: > 0, InRestructuring: false } && FindRivalFirm(s.Name) == null && F17VendorCapacity(s) > F17VendorBookings(s.Name));
            PopulationCompany(seed.Name).Divisions = new() { new() { Kind = kind } };
            var (months, fee) = EcoProductTerms(kind);
            var buyer = _competitor.OperatingStudios.Where(s => s != seed && F17IndependentCompany(s.Name) && F17BuyerCanFund(s, fee))
                .OrderByDescending(s => s.Wallet.Available).First();
            string owner = CompetitorAI.IndustryStudioId(buyer);
            const string id = "eco-order-integration";
            var os = new OsDevelopmentProject { Id = id, CompanyId = owner, RequiredPersonYears = 5, Status = OsProjectStatus.InDevelopment };
            var chip = new IndustryChipProject { Spec = new IndustryChipSpec(id, id, RivalTechCompany(buyer.Name), IndustryChipKind.FlagshipCpu,
                new(id, 1, false), new(id, IndustryInstructionSetMode.New), 1) };
            if (kind == EmpireKind.OS) OsProjects.Projects.Add(os); else HardwareDevelopment.Chips.Add(chip);
            var p = new RivalProductResearchProject { Id = id, CompanyId = owner, StartedMonth = start,
                Kind = kind == EmpireKind.OS ? RivalProductKind.OperatingSystem : RivalProductKind.Chip,
                RequiredPersonMonths = kind == EmpireKind.OS ? 60 : (decimal)chip.DesignPersonYears * 12 };
            _rivalProductResearch.Active.Add(p);
            var job = new EcoProductJob(buyer.Name, owner, kind, id, start, start);
            long work = --Industry.EcoOrderSequence;
            Industry.EcoProductJobs.Add(work, job);
            var before = _competitor.OperatingStudios.ToDictionary(s => s.Name, s => (Cash: s.Wallet.Available, Slots: F17VendorBookings(s.Name)));
            var bid = EcoProductBid(job, buyer);
            Assert(bid != null && bid.Fee > 0, "quote");
            Assert(!EcoSignProduct(work, job, buyer, bid, bid.Fee - 1, VentureDepth.Full), "buyer rejects");
            Assert(!EcoSignProduct(work, job, buyer, bid with { Scheduled = start }, bid.Fee, VentureDepth.Full) &&
                !job.Signed && buyer.Wallet.Available == before[buyer.Name].Cash, "stale quote");
            var quoted = RivalStudio(bid.F17Vendor);
            decimal estimate = EcoVendorWorkCost(quoted, months);
            Assert(bid.Fee >= estimate && !EcoVendorAccepts(quoted, bid.Fee - 1, months), "cost floor");
            Godot.GD.Print($"ECO_ORDER_BID {kind} vendor={quoted.Name} estimate={estimate:F2} ask={bid.Fee} ceiling={fee} spare={F17VendorCapacity(quoted)-F17VendorBookings(quoted.Name)}");
            if (legacy)
            {
                // Recreate the old fixed-price signature, then load the saved contract without repricing.
                Assert(fee == 18000 && bid.Fee != fee, "legacy contrast");
                buyer.PostCash(-fee, StudioCashKind.Contract, "commission/product/" + work, exact: -fee);
                job.Signed = true;
                var saved = new EcoProductOrder(work, buyer.Name, kind, bid with { Fee = fee, F17Escrow = fee });
                Industry.EcoProductOrders.Add(JsonSerializer.Deserialize<EcoProductOrder>(JsonSerializer.Serialize(saved)));
                Godot.GD.Print($"ECO_ORDER_RESTORE {kind} signed={fee} current={bid.Fee}");
            }
            else
            {
                Assert(EcoMatchProduct(work, job, buyer), "match");
                fee = bid.Fee;
            }
            var order = Industry.EcoProductOrders.Single(x => x.Work == work).Order;
            var vendor = RivalStudio(order.F17Vendor);
            decimal paid = before[buyer.Name].Cash - buyer.Wallet.Available;
            Assert(paid == fee && order.F17Escrow == fee && vendor.Wallet.Available == before[vendor.Name].Cash, "escrow");
            Assert(F17VendorBookings(vendor.Name) == before[vendor.Name].Slots + 1 && !F17VendorAssignments().Contains(order), "reservation");
            decimal cost = 0;
            if (tapeout) chip.TapeoutDueMonth = start + 1;
            for (int i = 1; i <= months && order.B07AwaitingDelivery; ++i)
            {
                GameMonth++;
                var assigned = F17VendorAssignments();
                Assert(assigned.Contains(order) && assigned.Count(x => x.F17Vendor == vendor.Name) <= F17VendorCapacity(vendor), "capacity");
                if (!tapeout) cost += (decimal)vendor.MonthlyStaffCost / vendor.EmployeeCount;
                EcoSettleProductOrders(assigned);
                var once = (buyer.Wallet, vendor.Wallet, order.F17Escrow, order.F17MonthsWorked, p.CompletedPersonMonths);
                EcoSettleProductOrders(assigned);
                Assert(once == (buyer.Wallet, vendor.Wallet, order.F17Escrow, order.F17MonthsWorked, p.CompletedPersonMonths), "duplicate settlement");
                if (!tapeout && i < months) Assert(order.F17Escrow == fee && order.F17MonthsWorked == i && p.CompletedPersonMonths == 0, "early payment");
            }
            EcoSettleProductOrders(F17VendorAssignments());
            decimal revenue = vendor.Wallet.Available - before[vendor.Name].Cash;
            Assert(before[buyer.Name].Cash - buyer.Wallet.Available == revenue && order.F17Escrow == 0 &&
                F17VendorBookings(vendor.Name) == before[vendor.Name].Slots, "cash conservation");
            Assert(chip.Stock == null && chip.MaskSpent == 0 && chip.PublishedMonth == null && chip.ProductionStartMonth == null, "manufacturing overlap");
            if (tapeout) Assert(order.F17Failed && revenue == 0 && chip.ArchitectureWork == 0, "refund");
            else Assert(order.Delivered && job.Delivered && revenue == fee && order.F17MonthsWorked == months && cost > 0 &&
                p.CompletedPersonMonths == months && (kind == EmpireKind.OS ? os.CompletedPersonYears : chip.ArchitectureWork) == months / 12d, "progress");
            Godot.GD.Print($"ECO_ORDER_CASE {kind} tapeout={tapeout} escrow={paid} months={order.F17MonthsWorked} revenue={revenue} cost={cost:F2} margin={revenue-cost:F2}");
        }
        finally { journal.Restore(); journal.Release(); GameMonth = start; }
    }
}
#endif
