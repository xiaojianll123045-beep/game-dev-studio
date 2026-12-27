#if DEBUG
using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;
using ResearchPortfolio;

public partial class GameManager
{
    internal PortfolioBook JointTeamsBook => ReadCurrentPortfolio();
    internal void JointTeamsAdvanceDays(float portion)
    {
        MonthProgress = portion;
        AdvanceBusinessThrough(_calendar.Start(GameMonth) + _calendar.DayIndex(GameMonth, portion));
    }

    internal object JointHardwarePoolPath()
    {
        const int month = 108;
        GameMonth = month;
        var studio = FundPopulationStartup(EmpireKind.Hardware, null, "QA Hardware Pool", 0, null, externalCapital: 5_000_000);
        Require(studio != null, "hardware staffing fixture funded");
        AddRival(studio, "silicon", "hardware", 0, IndustryYear);
        var firm = FindRivalFirm(studio.Name);
        int wageCap = CompetitorPoolHardwareWageCap(studio);
        Require(wageCap > 0, "market wage ceiling expected");
        firm.Price = 20_000;
        firm.LastUnitCost = 1;
        var current = new IndustryHardwareProduct { Id = 1, Blueprint = new() { Form = IndustryDevice.Home, Price = firm.Price } };
        var old = new IndustryHardwareProduct { Id = 2, Inventory = 10000, Blueprint = current.Blueprint,
            InTransit = [new(month + 1, 10000, 0)] };
        current.BinBook.Stock = 10000;
        current.BinBook.Pending.Add(new(month + 1, 10000, 0));
        firm.Manufacturing = new() { MarketMonth = month, Quarter = month / 3, Models = [current, old],
            RecentRetail = [Retail(1000, 0)] };
        firm.Manufacturing.Dealers.Shelves.Add(new(old.Id, HomeRegion, 10000, 1));
        int capacity = ReadCompetitorProductionCapacity(firm, studio);
        int offered = CompetitorPoolHires(firm, 1);
        Require(capacity == 0 && offered == 1, "actual pool hire path must not subtract old or cut-grade stock and pipeline");
        current.InTransit.Add(new(month + 1, 10000, 0));
        Require(CompetitorPoolHires(firm, 1) == 0, "timely same-SKU flagship pipeline covers demand");
        current.InTransit.Clear();
        firm.Manufacturing.RecentRetail[0] = Retail(1000, 1000);
        Require(CompetitorPoolHires(firm, 1) == 0, "observed CutOrders alone do not warrant a flagship hire");
        firm.Manufacturing.RecentRetail[0] = Retail(1000, 0);
        var company = PopulationCompany(firm.Name);
        var originalDivisions = company.Divisions;
        int originalHeadcount = studio.EmployeeCount;
        var hardware = originalDivisions.Single(d => d.Kind == EmpireKind.Hardware);
        string originalOrder = string.Join(",", originalDivisions.Select(d => $"{d.Kind}={d.Staff}"));
        int retained = firm.EmpireHoldings.Sum(h => h.RetainedStaff);
        int oneCapacity, twoCapacity;
        try
        {
            // Promotion can add other divisions. Fix the order for this two-division contrast.
            company.Divisions = [new() { Kind = EmpireKind.Games, Hub = hardware.Hub }, hardware];
            Require(originalHeadcount == 0 && retained == 0, "two-division fixture needs an empty initial roster");
            studio.EmployeeCount = 1;
            int oneGames = CompetitorDepartmentStaff(firm, EmpireKind.Games);
            int oneHardware = CompetitorDepartmentStaff(firm, EmpireKind.Hardware);
            oneCapacity = ReadCompetitorProductionCapacity(firm, studio);
            studio.EmployeeCount = 2;
            int twoGames = CompetitorDepartmentStaff(firm, EmpireKind.Games);
            int twoHardware = CompetitorDepartmentStaff(firm, EmpireKind.Hardware);
            twoCapacity = ReadCompetitorProductionCapacity(firm, studio);
            studio.EmployeeCount = originalHeadcount;

            int oneHire = CompetitorPoolHires(firm, 1);
            int twoHires = CompetitorPoolHires(firm, 2);
            string evidence = $"original=[{originalOrder}], retained={retained}, wageCap={wageCap}, " +
                $"one=(games:{oneGames}, hardware:{oneHardware}, capacity:{oneCapacity}, hires:{oneHire}), " +
                $"two=(games:{twoGames}, hardware:{twoHardware}, capacity:{twoCapacity}, hires:{twoHires})";
            Require(oneGames == 1 && oneHardware == 0 && oneCapacity == 0 &&
                twoGames == 1 && twoHardware == 1 && twoCapacity > 0,
                $"expected actual Games/Hardware allocation and capacity for one and two seats: {evidence}");
            Require(oneHire == 0 && twoHires == 2,
                $"next general hire goes to another division; two hires create real hardware output: {evidence}");
        }
        finally
        {
            studio.EmployeeCount = originalHeadcount;
            company.Divisions = originalDivisions;
        }
        int unaffordableBid = wageCap;
        int profitableBid = 0;
        // Find the same real vacancy's marginal price crossing at its market wage ceiling.
        firm.Price = firm.LastUnitCost + 1;
        while (firm.Price < 20_000 && CompetitorPoolHires(firm, 1, Math.Max(1, wageCap / 4)) == 0)
            firm.Price = firm.LastUnitCost + 2 * (firm.Price - firm.LastUnitCost);
        if (CompetitorPoolHires(firm, 1) != 0)
        {
            double low = firm.LastUnitCost, high = firm.Price;
            for (int attempt = 0; attempt < 32; attempt++)
            {
                double mid = (low + high) / 2;
                firm.Price = mid;
                if (CompetitorPoolHires(firm, 1) > 0) high = mid;
                else low = mid;
            }
            firm.Price = low;
        }
        if (CompetitorPoolHires(firm, 1, Math.Max(1, wageCap / 4)) > 0) profitableBid = Math.Max(1, wageCap / 4);
        Require(profitableBid > 0 && CompetitorPoolHires(firm, 1) == 0,
            "a vacancy profitable at a lower bid is declined at the market wage ceiling");
        var market = new TalentMarket(701UL);
        var person = market.AddReleased(new(0, "QA Hardware Bid", TalentMarketDomain.Hardware, 0, 10,
            0, month, month, TalentSource.Released), month);
        var ourJob = market.Post(studio.Name, TalentMarketDomain.Hardware, 0, 8, 1, wageCap, 100, month, _ => true);
        var rivalJob = market.Post("QA Competing Bid", TalentMarketDomain.Hardware, 0, 8, 1, wageCap + 1, 100, month, _ => true);
        var rivalBid = market.Offer(rivalJob.Id, person.Id, wageCap + 1, wageCap, month, _ => true);
        var ourBid = market.Offer(ourJob.Id, person.Id, wageCap, wageCap, month, _ => true);
        Require(rivalBid?.State == TalentOfferState.Ready && ourBid?.State == TalentOfferState.Rejected &&
            !market.AcceptCounter(ourJob.Id, person.Id, month), "competing offer cannot push the vacancy over its ceiling");
        return new { capacity, offered, stock = old.Inventory, cut = current.BinBook.Stock,
            originalOrder, retained, oneCapacity, twoCapacity,
            unaffordableBid, profitableBid, priceAtWageCheck = firm.Price, contestedOffer = ourBid.State.ToString() };

        static void Require(bool ok, string label) { if (!ok) throw new InvalidOperationException(label); }
        static CompetitorRetailMonth Retail(int orders, int cut) => new(month, [new(1, orders, 0, cut, 0, 0, 0)], new(), new());
    }
}

public partial class JointCareer
{
    private const string JointTeamsDomain = "compilers_and_development_tools";
    private const long JointTeamsBudget = 100_000;

    private void ProbeHardwareHiringWindow()
    {
        const int month = 108;
        static CompetitorRetailMonth Retail(int m, int orders) => new(m, [new(1, orders, 0, 0, 0, 0, 0)], new(), new());
        var book = new CompetitorManufacturingBook { MarketMonth = month, Quarter = month / 3, RetailOrders = 999,
            RecentRetail = [Retail(month, 6)] };
        void Demand(long orders, int months, string label, int at = month, int model = 1) =>
            Check(GameManager.CompetitorHiringDemand(book, at, model) == (orders, months), label);
        Demand(6, 1, "first observed month, not a quarter");
        book.RecentRetail.Insert(0, Retail(month - 1, 10));
        Demand(16, 2, "second observed month and no stale aggregate");
        book.RecentRetail.Insert(0, Retail(month - 2, 6));
        Demand(22, 3, "r25 Sky Synth: observed 6/10/6, not 48-unit factory order");
        Demand(0, 1, "previous SKU orders do not count for a different SKU", model: 2);
        book.RecentRetail[1] = Retail(month - 1, 0);
        Demand(12, 3, "a real listed zero-order month is included");
        book.RecentRetail[2] = Retail(month, 0);
        Demand(6, 3, "listed current month has zero orders, not missing data");
        book.RecentRetail[2] = new(month, [], new(), new());
        Demand(0, 1, "actual stop-sale cannot reuse former orders");
        book.RecentRetail.RemoveAt(1);
        book.RecentRetail[^1] = Retail(month, 6);
        Demand(6, 1, "retail restart after a gap cannot reuse orders that precede the gap");
        Demand(0, 0, "previous close cannot stand in for missing current observation", month + 1);
        const string oldSave = "{\"MarketMonth\":108,\"Quarter\":36,\"RetailOrders\":90}";
        book = System.Text.Json.JsonSerializer.Deserialize<CompetitorManufacturingBook>(oldSave);
        Demand(90, 3, "same-close legacy quarter retains quarter units");
        Demand(0, 0, "stale legacy quarter cannot hire", month + 1);
        book.QuarterCloseMonth = month;
        Demand(0, 0, "missing monthly data in a migrated book cannot guess at order volume");

        bool CanHire(double demand, int capacity, double margin, decimal monthly, decimal runway) =>
            GameManager.CompetitorPoolHireAffordable(demand, capacity, margin, monthly, 6000, 3, 2000, runway);
        Check(!CanHire(22 / 3d, 80, 109 - 55.21, 4000, 5492668.5m),
            "r25 Sky Synth has cash and potential capacity but insufficient commercially saleable margin");
        Check(!CanHire(80, 0, 100, 4000, 5000000), "cash cannot replace constrained marginal production capacity");
        Check(!CanHire(80, 80, 100, 4000, 19999), "marginal profit cannot replace insufficient payroll runway");
        Check(CanHire(80, 80, 100, 4000, 20000), "genuine unmet demand, capacity and funded runway pass");
        Check(!CanHire(80, 80, 70, 4000, 5000000), "contribution cannot cover incremental hiring and occupancy costs");
        Log("teams-hardware-hiring", new { observedOrders = new[] { 6, 10, 6 }, factoryOrder = 48, actualCapacity = 0,
            hypotheticalCapacity = 80, maxSaleableMonthlyMargin = 7 * (109 - 55.21), cash = 5492668.5m, passes = 17 });
    }

    private async Task Probeteams()
    {
        ProbeHardwareHiringWindow();
        await Open("teams-hardware-pool");
        Log("teams-hardware-pool", game.JointHardwarePoolPath());
        await Open("teams-setup");
        var employees = game.GetNode<EmployeeManager>("EmployeeManager");
        var rooms = game.GetNode<RoomManager>("RoomManager");
        if (rooms.FreeWorkstations == 0)
        {
            bool placed = false;
            for (int y = 0; y < rooms.GridSize.Y && !placed; y++)
                for (int x = 0; x < rooms.GridSize.X && !placed; x++)
                    placed = rooms.PlaceFurniture(OfficeFurniture.WorkstationId, new Vector2I(x, y), 0);
            Check(placed && rooms.FreeWorkstations > 0, "teams fixture requires one extra workstation");
        }
        var employee = new Employee { Name = "QA Compiler Engineer", Salary = 40_000, Satisfaction = 90 };
        employee.Talent.PrimaryDomain = TalentDomain.Language;
        employee.Talent.SetAbility(TalentAbility.Program, 55);
        employee.Talent.SetAbility(TalentAbility.Compiler, 55);
        employee.Talent.SetAbility(TalentAbility.LanguageDesign, 55);
        employee.Talent.EvaluateRank();
        Check(employees.HireAtPrice(employee, 0) == EmployeeManager.DrawStatus.Ready, "fixture hire refused");
        int employeeId = employee.Id;
        var team = game.GetNode<TeamManager>("TeamManager").CreateTeam("QA Compiler Module", [employee]);
        var policy = new ResearchPolicy(0, game.GameMonth + 1, BudgetMode.Fixed, JointTeamsBudget, Ratio.Zero,
            [..game.JointTeamsBook.Policy.Domains.Select(row => row with { Share = row.DomainId == JointTeamsDomain ? Ratio.One : Ratio.Zero })],
            [new LeadAssignment(new LeadId("team", team.DesktopId), JointTeamsDomain, new Ratio(3, 4))]);
        Check(game.TrySetResearchPortfolio(policy, game.GameMonth), "official research plan rejected");
        Check(game.B06TryStartPlayerLanguageResearch(new LanguageResearchPlan {
            Name = "Joint Compiler Probe", Tier = LanguageResearchTier.Lightweight, Primary = LanguageOrientation.System
        }, out var project), "official product project rejected");
        string projectId = project.Id;
        string checkpoint = Checkpoint("teams-common");

        ResearchOrganizationView Preview() => game.GetResearchOrganizationPreview().Single(row => row.DomainId == JointTeamsDomain);
        LanguageResearchProject Project() => game.LanguageResearch.Projects.Single(row => row.Id == projectId);
        void CheckHours(ResearchOrganizationView row)
        {
            double[] losses = [row.RoleMismatchHours, row.CoordinationHours, row.TrainingHours, row.ReworkHours, row.DebtHours];
            Check(row.ReservedHours > 0 && row.ProductiveHours > 0 && row.ProductiveHours < row.ReservedHours &&
                row.ReworkHours > 0 && losses.All(x => x >= 0) &&
                Math.Abs(row.ReservedHours - row.ProductiveHours - losses.Sum()) < 1e-7, "teams nonzero hours must partition once");
        }

        async Task<(ResearchOrganizationView Preview, decimal Work, int Debt, decimal Wages, long Payment)> Run(bool matched, bool fault)
        {
            await Open(matched ? "teams-matched" : "teams-mismatched", checkpoint, 0);
            if (!matched)
            {
                // Hold wages, booking, general Program skill and rank constant. Only one role skill changes.
                game.GetNode<EmployeeManager>("EmployeeManager").Employees.Single(e => e.Id == employeeId)
                    .Talent.SetAbility(TalentAbility.LanguageDesign, 0);
            }
            game.JointTeamsAdvanceDays(.5f);
            var locked = game.JointTeamsBook.Labor;
            Check(locked?.CloseMonth == 1 && !locked.Organization.IsDefaultOrEmpty &&
                locked.Hours.Any(worker => worker.NetHours.Numerator.Sign > 0), "daily labor was not frozen and accumulated");
            var view = Preview();
            CheckHours(view);
            string before = State();
            Check(Preview() == view && view.Specialist is { MonthlyWork: > 0 } && view.PortfolioPaid == JointTeamsBudget,
                "specialist forecast is not positive, stable or nominally funded");
            State(before);
            int startDay = game.BusinessDay;
            (decimal Wages, decimal Research) Debits()
            {
                var entries = game.ResMgr.Cashbook.Where(e => e.Day >= startDay && e.Amount < 0).ToArray();
                return (-entries.Where(e => e.Category == "salary" && e.ReasonKey != "fix.f19.social_insurance")
                        .Sum(e => e.ExactPosting ?? (decimal)e.Amount),
                    -entries.Where(e => e.ReasonKey == "industry.tech.tx.lab").Sum(e => e.ExactPosting ?? (decimal)e.Amount));
            }
            var originalDebit = Debits();
            int hits = 0;
            if (fault)
            {
                var error = new InvalidOperationException("teams-after-research");
                game.KernelAfterChronicleProbe = () => {
                    Check(game.JointTeamsBook.Organization?.CloseMonth == 1 && Project().CompletedPersonMonths > 0 && Debits().Wages > 0,
                        "fault occurred before org, paid wages and project progress");
                    hits++;
                    throw error;
                };
                try { game.StepIndustryMonth(); throw new InvalidOperationException("teams fault not propagated"); }
                catch (InvalidOperationException e) when (ReferenceEquals(e, error)) { }
                finally { game.KernelAfterChronicleProbe = null; }
                await Frame();
                Clock(0); State(before);
                Check(hits == 1 && Project().CompletedPersonMonths == 0 && game.JointTeamsBook.Organization == null && Debits() == originalDebit,
                    "rollback leaked progress, debt or ledger debit");
            }
            await Step(1);
            var close = game.JointTeamsBook.Closed.Single(row => row.CloseMonth == 1);
            var applied = close.Domains.Single(row => row.DomainId == JointTeamsDomain);
            var posted = close.Workers.Single(row => row.WorkerId == employeeId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Check(posted.ResearchHours.CompareTo(posted.NetHours * new Ratio(3, 4)) == 0 &&
                (posted.ResearchHours + posted.DevelopmentHours).CompareTo(posted.NetHours) == 0 &&
                applied.ResearchHours.CompareTo(posted.ResearchHours) == 0 && applied.ResearchHours.Numerator.Sign > 0,
                "posted labor did not reserve exactly 75% or spent hours twice");
            var (wages, debit) = Debits();
            var result = Project();
            int debt = game.JointTeamsBook.Organization.Debt[JointTeamsDomain];
            var nextWorker = game.GetNode<EmployeeManager>("EmployeeManager").Employees.Single(e => e.Id == employeeId);
            var nextBefore = Preview();
            Log("teams-debt-carry", new { matched, debt, initialPreview = nextBefore, nextWorker.SickDays, nextWorker.PersonalLeaveDays,
                nextWorker.TrainingLeaveMonths, nextWorker.OnVacation, nextWorker.Fatigue, nextWorker.TeamName });
            // Debt cannot take hours from someone not at work. Restore ordinary availability for the controlled second-period comparison.
            nextWorker.SickDays = nextWorker.PersonalLeaveDays = nextWorker.TrainingLeaveMonths = 0;
            nextWorker.OnVacation = false;
            var next = Preview();
            Check(debt > 0 && next.ReservedHours > 0 && next.Debt == debt / 1000d && next.DebtHours > 0,
                $"actual debt {debt}‰ missing from month 2: reserve={next.ReservedHours}, view={next.Debt}, maintenance={next.DebtHours}");
            Check(result.CompletedPersonMonths > 0 && result.Spent > 0 && wages > 0 && debit == applied.PortfolioPaid &&
                applied.PortfolioPaid < JointTeamsBudget && (debit == 0 || debit < result.Spent),
                "project did not advance or incremental research debit double counted payroll / booked the nominal cap");
            Log("teams-close", new { matched, hits, view, actualHours = GameManager.ResearchNumber(applied.ResearchHours),
                work = result.CompletedPersonMonths, grossProjectCost = result.Spent, wages, debit, debt });
            return (view, result.CompletedPersonMonths, debt, wages, applied.PortfolioPaid);
        }

        var good = await Run(true, false);
        var poor = await Run(false, true);
        Check(good.Preview.ReservedHours == poor.Preview.ReservedHours && good.Wages == poor.Wages &&
            poor.Preview.RoleMismatchHours > good.Preview.RoleMismatchHours && poor.Preview.ReworkHours > good.Preview.ReworkHours &&
            poor.Preview.Capacity < good.Preview.Capacity && poor.Preview.Specialist.MonthlyWork < good.Preview.Specialist.MonthlyWork &&
            poor.Work < good.Work && poor.Debt > good.Debt, "wrong skill at equal hours/wages must reduce actual output and increase debt");
        Log("teams-comparison", new { good.Work, worseWork = poor.Work, good.Debt, worseDebt = poor.Debt, good.Wages,
            betterPayment = good.Payment, poorerPayment = poor.Payment });
    }
}
#endif
