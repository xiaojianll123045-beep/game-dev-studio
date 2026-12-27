#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class GameManager
{
    internal FixF17RivalCommission[] JointF17Orders(string buyer, long serial) => Industry.F17RivalCommissions
        .Where(row => row.Buyer == buyer && row.WorkSerial == serial).ToArray();

    internal bool JointF17Procured(string work) => Industry.F17ProcuredWork.Contains(work);
    internal bool JointF17Independent(string studio) => F17IndependentCompany(studio);
    internal int JointF17Capacity(AIStudio studio) => F17VendorCapacity(studio);
    internal FixF17RivalCommission[] JointF17LiveOrders() => Industry.F17RivalCommissions.ToArray();

    internal object JointF17RivalSurvey(AIStudio studio, AIStudio.AIGameRelease title, int remaining)
    {
        var service = F17RivalService;
        int duration = F17CommissionDuration(service);
        var bids = F17CommissionVendors().Where(v => v.Name != studio.Name)
            .Select(v => (Vendor: v, Order: F17QuoteNamedCommission(service, F17ServiceFee(service), GameMonth + duration, v)))
            .OrderBy(b => b.Order.Fee).ThenByDescending(b => b.Vendor.Reputation)
            .ThenBy(b => b.Vendor.Name, StringComparer.Ordinal).ToArray();
        return new
        {
            buyer = studio.Name, serial = title.WorkSerial,
            work = CompetitorAI.GetRivalWorkId(studio, title), remaining, duration,
            audited = studio.Audited, independent = F17IndependentCompany(studio.Name),
            canProcure = F17CanProcure(studio, title, remaining, duration),
            priorProcurement = JointF17Procured(CompetitorAI.GetRivalWorkId(studio, title)),
            busy = Industry.F17RivalCommissions.Any(c => c.Buyer == studio.Name),
            namedOffer = OutsourceTaskPool.Any(t => !t.Accepted && t.F17Client == studio.Name && t.F17Work == title.WorkSerial),
            protectedThisMonth = OutsourceTaskPool.Any(t => !t.Accepted && t.F17Client == studio.Name &&
                t.F17Work == title.WorkSerial && t.F17OfferMonth == GameMonth),
            cash = studio.Wallet.Available, reserve = studio.EmployeeCount * (decimal)PopRules.ReservePerWorker,
            bids = bids.Select(b => new { vendor = b.Vendor.Name, b.Vendor.Audited, b.Order.Fee,
                b.Order.F17Escrow, funded = F17BuyerCanFund(studio, b.Order.Fee),
                capacity = F17VendorCapacity(b.Vendor), bookings = F17VendorBookings(b.Vendor.Name) }).ToArray()
        };
    }

    internal object JointF17VendorSurvey(AIStudio studio) => new
    {
        studio.Name, studio.EmployeeCount, audited = studio.Audited, independent = F17IndependentCompany(studio.Name),
        games = PopulationPublishesGames(studio.Name), releases = studio.Releases.Count,
        capacity = F17VendorCapacity(studio), bookings = F17VendorBookings(studio.Name)
    };
    internal bool JointF17SlotOccupied(CommissionOrder order) => F17VendorOrders().Any(row => ReferenceEquals(row, order));
}

public partial class JointCareer
{
    private async Task ProbeF17Monthly()
    {
        await Open("f17-opening", careerYear: 2020);
        int month = 0;
        var tutorial = game.GetNode<TutorialManager>("TutorialManager");
        var dev = game.GetNode<GameDevManager>("GameDevManager");
        void ReportMarket(string stage) => Log("f17-monthly-opening-gate", new
        {
            stage, industry = game.HasIndustryCampaign, feature = ModAPI.IsFeatureEnabled(ModAPI.Features.OutsourceSystem),
            delivered = tutorial.FirstContractDelivered, published = dev.CompletedProjects.Any(project => project.IsReleased),
            compiler = game.WorldTechnology.IsAvailable("compiler"), market = game.CommissionMarketOpen
        });
        ReportMarket("before");
        Check(game.HasIndustryCampaign && ModAPI.IsFeatureEnabled(ModAPI.Features.OutsourceSystem), "F17 requires industry and the outsourcing feature");
        if (!game.CommissionMarketOpen)
        {
            if (!game.OutsourceTaskPool.Any(task => task.OpeningService != null)) await Step(++month);
            var task = game.OutsourceTaskPool.SingleOrDefault(offer => offer.OpeningService != null && !offer.Accepted);
            Check(task != null, "F17 opening service unavailable after monthly board refresh");
            var team = game.GetNode<TeamManager>("TeamManager").Teams.FirstOrDefault(candidate =>
                game.PreviewOutsourceDelivery(candidate, task).DisabledReason == null);
            Check(team != null, "F17 opening service has no eligible player team");
            var quote = game.PreviewOutsourceDelivery(team, task);
            Check(game.SignOutsourceDelivery(team, task, quote), "F17 opening service signing failed");
            int deadline = month + task.Duration + 3;
            while (!tutorial.FirstContractDelivered && month < deadline) await Step(++month);
            ReportMarket("opening-service");
            var receipts = game.ResMgr.Cashbook.Where(row => row.Category == "outsource" &&
                row.Detail == GameManager.ContractOfferTitle(task) && row.Amount == task.Reward).ToArray();
            Check(tutorial.FirstContractDelivered && game.CommissionMarketOpen && !game.OutsourceTaskPool.Contains(task) &&
                team.CurrentContract?.DeliveryTask != task && receipts.Length == 1,
                "F17 opening service did not unlock the market through one paid delivery");
            Log("f17-monthly-opening-delivery", new { task.OpeningService, task.Reward, receipt = receipts[0] });
        }
        Check(month <= 11, "F17 opening service exceeded the common M11 checkpoint");
        while (month < 11) await Step(++month);
        ReportMarket("checkpoint");
        Check(game.CommissionMarketOpen, "F17 market still closed at the common checkpoint");
        string openingHash = State(), opening = Checkpoint("f17-opening");
        await VerifyRivalCommission(opening, openingHash);
        await VerifyPlayerDelivery(opening, openingHash, cancel: false);
        await VerifyPlayerDelivery(opening, openingHash, cancel: true);
        await VerifyPlayerCommission(opening, openingHash);
    }

    private CompetitorAI F17Rivals => game.GetNode<CompetitorAI>("CompetitorAI");
    private AIStudio F17Studio(string name) => F17Rivals.Studios.Single(studio => studio.Name == name);
    private static StudioCashVoucher[] F17Cash(AIStudio studio, string source) => studio.CashCompany.CashBook.Vouchers
        .Where(row => row.Kind == StudioCashKind.Contract && row.Source == IndustryReplay.StudioKey(source)).ToArray();

    private StudioCashVoucher F17Posting(AIStudio studio, string source, decimal amount)
    {
        Check(studio.Audited, $"F17 party lacks an audited cashbook: {studio.Name}");
        var rows = F17Cash(studio, source);
        Check(rows.Length == 1 && (rows[0].ExactAmount ?? (decimal)rows[0].Amount) == amount,
            $"F17 cash mismatch: {studio.Name}/{source}: {rows.Length} rows, expected {amount}");
        return rows[0];
    }

    private async Task VerifyRivalCommission(string opening, string openingHash)
    {
        await Open("f17-rival", opening, 11);
        State(openingHash);
        int month = 11;
        FixF17RivalCommission signed = null;
        const int limit = 30;
        while (month < limit)
        {
            var realWorks = F17Rivals.UpcomingReleases.ToDictionary(
                row => (row.studio.Name, row.game.WorkSerial), row => row);
            var before = game.JointF17LiveOrders().Select(row => (row.Buyer, row.WorkSerial)).ToHashSet();
            Log("f17-monthly-rival-candidates", new { count = realWorks.Count,
                vendors = F17Rivals.OperatingStudios.OrderBy(studio => studio.Name, StringComparer.Ordinal)
                    .Select(studio => game.JointF17VendorSurvey(studio)).ToArray(),
                rows = realWorks.Values.OrderBy(row => row.studio.Name, StringComparer.Ordinal).ThenBy(row => row.game.WorkSerial)
                    .Select(row => game.JointF17RivalSurvey(row.studio, row.game, row.monthsUntil)).ToArray() });
            await Step(++month);
             var newOrders = game.JointF17LiveOrders().Where(row => row.Order.Signed == month && !before.Contains((row.Buyer, row.WorkSerial))).ToArray();
            var liveWorks = F17Rivals.UpcomingReleases.ToDictionary(row => (row.studio.Name, row.game.WorkSerial), row => row);
            Log("f17-monthly-rival-natural-signings", new { newOrders, beforeCount = before.Count });
            signed = newOrders.Where(row => realWorks.ContainsKey((row.Buyer, row.WorkSerial)) &&
                    liveWorks.TryGetValue((row.Buyer, row.WorkSerial), out var current) &&
                    current.monthsUntil >= row.Order.Due - row.Order.Signed + 1 &&
                    F17Studio(row.Buyer).Audited && F17Studio(row.Order.F17Vendor).Audited)
                .OrderBy(row => row.Buyer, StringComparer.Ordinal).ThenBy(row => row.WorkSerial).FirstOrDefault();
            if (signed != null) break;
        }
        Check(signed != null, "F17 no naturally signed audited order on an existing work in M12–M30; see candidate and signing evidence");
        string buyerName = signed.Buyer;
        long serial = signed.WorkSerial;
        var title = F17Rivals.UpcomingReleases.Single(row => row.studio.Name == buyerName && row.game.WorkSerial == serial).game;
        string work = CompetitorAI.GetRivalWorkId(F17Studio(buyerName), title);
        string vendor = signed.Order.F17Vendor, payment = $"commission/{buyerName}/{serial}", refund = $"commission/refund/{buyerName}/{serial}";
        long fee = signed.Order.F17Escrow;
        Check(vendor != buyerName && F17Studio(vendor).Audited && fee > 0 && signed.Order.Fee == fee && signed.Order.Service == CommissionService.Art &&
            signed.Order.Signed == month && game.JointF17Procured(work), "F17 rival signing terms or audited supplier missing");
        var debit = F17Posting(F17Studio(buyerName), "commission/" + work, -fee);
        Check(F17Cash(F17Studio(vendor), payment).Length == 0, "F17 rival supplier paid before delivery");
        Check(game.F17VendorBookings(vendor) is > 0 && game.F17VendorBookings(vendor) <= game.JointF17Capacity(F17Studio(vendor)),
            "F17 rival signing exceeded supplier capacity");
        Log("f17-monthly-rival-signed", new { buyerName, vendor, work, serial, signed.Order, debit, bookings = game.F17VendorBookings(vendor) });
        string progressHash = await Step(++month);
        var live = game.JointF17Orders(buyerName, serial).Single();
        Check(live.Order.F17MonthsWorked == 1 && live.Order.F17Escrow == fee && !live.Order.Delivered,
            "F17 rival mid-contract work or escrow missing");
        F17Posting(F17Studio(buyerName), "commission/" + work, -fee);
        Check(F17Cash(F17Studio(vendor), payment).Length == 0, "F17 rival supplier paid during escrow");
        string checkpoint = Checkpoint("f17-rival-mid");
        foreach (bool cancel in new[] { false, true })
        {
            await Open(cancel ? "f17-rival-refund" : "f17-rival-delivery", checkpoint, month);
            State(progressHash);
            var before = F17Rivals.UpcomingReleases.Single(row => row.studio.Name == buyerName && row.game.WorkSerial == serial);
            int beforeBookings = game.F17VendorBookings(vendor);
            var observedPayroll = new List<(string Studio, long Serial, int Month, float Salary, int GameStaff, int Employees, int Titles, double Share)>();
            Action<string, long, int, float, int, int, int, double> observePayroll = (studio, serialObserved, observedMonth, salary, gameStaff, employees, titles, share) =>
            {
                if (studio == buyerName && serialObserved == serial) observedPayroll.Add((studio, serialObserved, observedMonth, salary, gameStaff, employees, titles, share));
            };
            try
            {
                game.DebugProductionPayrollObserved += observePayroll;
                if (cancel) Check(F17Rivals.UpcomingReleases.Remove(before), "F17 rival cancellation fixture failed");
                await Step(month + 1);
            }
            finally { game.DebugProductionPayrollObserved -= observePayroll; }
            var terminal = F17Posting(F17Studio(cancel ? buyerName : vendor), cancel ? refund : payment, fee);
            if (!cancel)
            {
                var payrollVouchers = F17Studio(buyerName).CashCompany.CashBook.Vouchers
                    .Where(v => v.Month == month + 1 && v.Kind == StudioCashKind.Payroll && v.Source == "salary").ToArray();
                var beforePayroll = payrollVouchers.Sum(v => v.ExactAmount ?? (decimal)v.Amount);
                var allocatedPayroll = observedPayroll.Sum(x => x.Share);
                Check(observedPayroll.Count >= 1 && payrollVouchers.Length >= 1 && allocatedPayroll >= 0 &&
                    Math.Abs((double)(-beforePayroll) * observedPayroll[0].GameStaff / Math.Max(1, observedPayroll[0].Employees) /
                        Math.Max(1, observedPayroll[0].Titles) - allocatedPayroll) < 0.01,
                    "F17 payroll observation did not match the original salary voucher");
                F17CheckWorkEffect(buyerName, serial, before.game, fee, (decimal)allocatedPayroll);
            }
            Log("f17-monthly-rival-terminal", new { cancel, buyerName, vendor, work, serial, beforeBookings,
                afterBookings = game.F17VendorBookings(vendor), terminal });
            await Step(month + 2);
            Check(game.JointF17Orders(buyerName, serial).Length == 0, "F17 rival repeated the order after close");
            F17Posting(F17Studio(buyerName), "commission/" + work, -fee);
            F17Posting(F17Studio(cancel ? buyerName : vendor), cancel ? refund : payment, fee);
            Check(F17Cash(F17Studio(cancel ? vendor : buyerName), cancel ? payment : refund).Length == 0,
                "F17 rival posted the opposite terminal transaction in the following month");
        }
    }

    private async Task VerifyPlayerDelivery(string opening, string openingHash, bool cancel)
    {
        string branch = cancel ? "f17-player-delivery-refund" : "f17-player-delivery";
        await Open(branch, opening, 11);
        State(openingHash);
        TeamManager Teams() => game.GetNode<TeamManager>("TeamManager");
        int month = 11;
        OutsourceTask task = null;
        while (month <= 20)
        {
            task = game.OutsourceTaskPool.FirstOrDefault(offer => offer.F17Client != null && !offer.Accepted &&
                F17Studio(offer.F17Client).Audited && game.JointF17Independent(offer.F17Client) &&
                F17Rivals.UpcomingReleases.Any(row => row.studio.Name == offer.F17Client && row.game.WorkSerial == offer.F17Work &&
                    row.monthsUntil >= offer.Duration + 1));
            if (task != null || month == 20) break;
            await Step(++month);
        }
        Check(task != null, "F17 player delivery did not find a live named offer from an audited client");
        var team = Teams().Teams.FirstOrDefault(candidate => candidate.Task == TeamTask.None && candidate.CurrentContract == null &&
            candidate.CurrentProject == null && candidate.Members.Any(member => member.IsFounder));
        Check(team != null, "F17 player delivery fixture needs an idle founder team");
        team.AutoVacation = false;
        foreach (var member in team.Members) member.SetSkill(task.RequiredSkill, 10);
        string client = task.F17Client, title = GameManager.ContractOfferTitle(task);
        long serial = task.F17Work;
        decimal reward = (decimal)task.Reward;
        string debitSource = $"commission/{serial}", refundSource = $"commission/refund/{serial}";
        var quote = game.PreviewOutsourceDelivery(team, task);
        Check(quote.DisabledReason == null && game.SignOutsourceDelivery(team, task, quote), "F17 named player delivery signing failed");
        string work = CompetitorAI.GetRivalWorkId(F17Studio(client), F17Rivals.UpcomingReleases.Single(row =>
            row.studio.Name == client && row.game.WorkSerial == serial).game);
        Check(task.Accepted && task.F17ClientEscrow == task.Reward && team.Task == TeamTask.Outsource &&
            ReferenceEquals(team.CurrentContract?.DeliveryTask, task) && game.JointF17Procured(work) &&
            !game.SignOutsourceDelivery(team, task, quote), "F17 named player delivery doubled team or project allocation");
        var debit = F17Posting(F17Studio(client), debitSource, -reward);
        ResourceManager.CashEntry[] Payments() => game.ResMgr.Cashbook.Where(row => row.Category == "outsource" && row.Detail == title && row.Amount > 0).ToArray();
        int priorPayments = Payments().Length;
        string progressHash = await Step(++month);
        Check(task.Accepted && task.F17WorkDone > 0 && task.F17ClientEscrow == task.Reward && Payments().Length == priorPayments,
            "F17 player delivery did not preserve mid-contract work and escrow");
        float progress = task.F17WorkDone;
        string checkpoint = Checkpoint(branch + "-mid");
        await Open(branch + "-reload", checkpoint, month);
        State(progressHash);
        task = game.OutsourceTaskPool.Single(row => row.Accepted && row.F17Client == client && row.F17Work == serial);
        team = Teams().Teams.Single(candidate => ReferenceEquals(candidate.CurrentContract?.DeliveryTask, task));
        Check(task.F17WorkDone == progress && (decimal)task.F17ClientEscrow == reward && team.Task == TeamTask.Outsource &&
            Teams().Teams.Count(candidate => ReferenceEquals(candidate.CurrentContract?.DeliveryTask, task)) == 1 &&
            game.JointF17Orders(client, serial).Length == 0 && game.JointF17Procured(work), "F17 player delivery reload reallocated team or work");
        Log("f17-monthly-player-delivery-signed", new { cancel, client, work, serial, debit, reward, progress, team = team.Name });
        if (cancel) Teams().DisbandTeam(team);
        int deadline = month + task.Duration + FixF17Balance.Value.VendorDelayLimit + 1;
        AIStudio.AIGameRelease before = default;
        double allocatedPayroll = 0;
        void ObservePayroll(string studio, long workSerial, int postingMonth, float salary, int gameStaff, int employees, int titles, double share)
        {
            if (studio == client && workSerial == serial) allocatedPayroll += share;
        }
        try
        {
            game.DebugProductionPayrollObserved += ObservePayroll;
            do
            {
                var pending = F17Rivals.UpcomingReleases.SingleOrDefault(row => row.studio.Name == client && row.game.WorkSerial == serial);
                if (pending.studio != null) before = pending.game;
                allocatedPayroll = 0;
                await Step(++month);
            } while (!cancel && game.OutsourceTaskPool.Contains(task) && month < deadline);
        }
        finally { game.DebugProductionPayrollObserved -= ObservePayroll; }
        Check(!game.OutsourceTaskPool.Contains(task) && task.F17ClientEscrow == 0 && team.CurrentContract?.DeliveryTask != task,
            "F17 named player delivery left a task, team or escrow occupied");
        F17Posting(F17Studio(client), debitSource, -reward);
        var payments = Payments();
        if (cancel)
        {
            Check(payments.Length == priorPayments, "F17 cancelled player delivery paid the team");
            F17Posting(F17Studio(client), refundSource, reward);
        }
        else
        {
            Check(payments.Length == priorPayments + 1 && (decimal)payments[^1].Amount == reward &&
                F17Cash(F17Studio(client), refundSource).Length == 0, "F17 named player delivery did not pay once on acceptance");
            F17CheckWorkEffect(client, serial, before, reward, (decimal)allocatedPayroll);
        }
        Log("f17-monthly-player-delivery-terminal", new { cancel, client, work, serial, reward,
            payments = payments.Skip(priorPayments).ToArray(), refunds = F17Cash(F17Studio(client), refundSource) });
        await Step(month + 1);
        Check(Payments().Length == payments.Length && game.JointF17Orders(client, serial).Length == 0,
            "F17 named player delivery repeated after close");
        F17Posting(F17Studio(client), debitSource, -reward);
        if (cancel) F17Posting(F17Studio(client), refundSource, reward);
        else Check(F17Cash(F17Studio(client), refundSource).Length == 0, "F17 delivered task refunded in the following month");
    }

    private async Task VerifyPlayerCommission(string opening, string openingHash)
    {
        await Open("f17-player-commission", opening, 11);
        State(openingHash);
        const string work = "f17-player-commission", name = "F17 monthly player title";
        GameDevManager Dev() => game.GetNode<GameDevManager>("GameDevManager");
        var project = new GameProject { DesktopId = work, Name = name, Phase = DevPhase.Developing, EstimatedMonths = 8,
            Platform = Platform.PC, Genre = GameGenre.RPG, Theme = GameTheme.Fantasy };
         int month = 11;
         string vendor = null;
         FixF17CommissionQuote quote = default;
         Dev().Projects.Add(project);
         while (month < 30 && vendor == null)
         {
             await Step(++month);
             foreach (var candidate in game.CommissionMarketProviders())
             {
                 if (!F17Studio(candidate).Audited) continue;
                 var candidateQuote = game.PreviewCommissionMarket(project, CommissionService.Art, candidate);
                 if (candidateQuote.DisabledReason == null)
                 {
                     vendor = candidate;
                     quote = candidateQuote;
                     break;
                 }
             }
         }
         Check(vendor != null, "F17 player commission has no audited named provider");
         int bookings = game.F17VendorBookings(vendor);
        Check(quote.Provider == vendor && quote.DisabledReason == null && game.OrderCommissionMarket(project, quote), "F17 player art signing failed");
        var order = project.Commissions.Single();
        string source = "commission/" + work;
        ResourceManager.CashEntry[] Spend() => game.ResMgr.Cashbook.Where(row => row.Category == "module_outsourcing" &&
            row.Detail == name && row.Amount < 0).ToArray();
        Check(order.F17Vendor == vendor && order.F17Escrow == quote.ServiceFee && Spend().Length == 1 &&
            (decimal)Spend()[0].Amount == -quote.Total && F17Cash(F17Studio(vendor), source).Length == 0 &&
            game.F17VendorBookings(vendor) == bookings + 1 && !game.OrderCommissionMarket(project, quote) &&
            project.Commissions.Count == 1 && game.F17VendorBookings(vendor) == bookings + 1 && Spend().Length == 1,
            "F17 player signing failed to reserve exactly one slot and one debit");
        Log("f17-monthly-player-commission-signed", new { work, vendor, order, debit = Spend()[0], bookings });
         string progressHash = await Step(++month);
        Check(order.F17MonthsWorked == 1 && !order.Delivered && order.F17Escrow == quote.ServiceFee &&
            F17Cash(F17Studio(vendor), source).Length == 0, "F17 player commission mid-contract escrow or work missing");
        string checkpoint = Checkpoint("f17-player-commission-mid");
        await Open("f17-player-commission-reload", checkpoint, month);
        State(progressHash);
        project = Dev().Projects.Single(row => row.DesktopId == work);
        var restored = project.Commissions.Single();
        Check(restored == order && restored.F17Vendor == vendor && Spend().Length == 1 && game.JointF17SlotOccupied(restored), "F17 player commission reload did not preserve booking and debit");
        float graphicsBefore = project.GraphicsScore;
        await Step(++month);
        Check(restored.Delivered && restored.F17Escrow == 0 && !restored.F17Failed && !game.JointF17SlotOccupied(restored) &&
            project.ModuleProgressVisual == 1 &&
            project.GraphicsScore > graphicsBefore && Spend().Length == 1, "F17 player commission did not deliver art to the signed project");
        var credit = F17Posting(F17Studio(vendor), source, quote.ServiceFee);
        Log("f17-monthly-player-commission-terminal", new { work, vendor, restored, credit, project.GraphicsScore,
            project.ModuleProgressVisual, bookings = game.F17VendorBookings(vendor) });
        await Step(month + 1);
        F17Posting(F17Studio(vendor), source, quote.ServiceFee);
        Check(Spend().Length == 1 && project.Commissions.Count == 1, "F17 player commission repeated after close");
    }

    private void F17CheckWorkEffect(string buyer, long serial, AIStudio.AIGameRelease before, decimal fee, decimal allocatedPayroll)
    {
        var after = F17Rivals.UpcomingReleases.Single(row => row.studio.Name == buyer && row.game.WorkSerial == serial).game;
        double expectedReview = Math.Min(100, before.Score + FixF17Balance.Value.NamedWorkReviewGain);
        double expectedCost = (before.ProductionCost ?? 0) + (double)fee + (double)allocatedPayroll;
        // Monthly rival payroll is attributed to every active title by AttributeProductionPayroll;
        // compare the exact post-close cost, retaining the commission fee instead of assuming it is the only delta.
        Check(after.Score == expectedReview && Math.Abs((after.ProductionCost ?? 0) - expectedCost) < 0.01,
            "F17 accepted commission did not update its original work once");
    }
}
#endif
