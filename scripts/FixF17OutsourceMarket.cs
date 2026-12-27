using System;
using System.Collections.Generic;
using System.Linq;

public sealed record FixF17CommissionQuote(CommissionService Service, string Provider, long ServiceFee, long ProductionCost,
    int Signed, int Due, int Scheduled, string DisabledReason)
{
    public long Total => ServiceFee + ProductionCost;
}

public sealed record FixF17DeliveryQuote(string Client, string Work, float Payment, int Duration, string DisabledReason);

public partial class IndustryCampaignData
{
    public HashSet<string> F17ProcuredWork { get; set; } = new(StringComparer.Ordinal);
}

public partial class GameManager
{
    private static long F17ServiceFee(CommissionService service) => service switch {
        CommissionService.Art => FixF17Balance.Value.ArtFee,
        CommissionService.Localization => FixF17Balance.Value.LocalizationFee,
        _ => ConsolePortServiceFee
    };

    private int F17VendorCapacity(AIStudio studio) => Math.Max(0,
        (studio.EmployeeCount + FixF17Balance.Value.VendorSlotsPerWorker - 1) / FixF17Balance.Value.VendorSlotsPerWorker -
        _competitor.UpcomingReleases.Count(row => row.studio == studio));

    private IEnumerable<CommissionOrder> F17VendorOrders() => CommissionProjects().SelectMany(p => p.Commissions)
        .Concat(Industry.F17RivalCommissions.Select(contract => contract.Order))
        .Concat(Industry.EcoProductOrders.Select(contract => contract.Order))
        .Where(order => order.B07AwaitingDelivery && order.F17Vendor != null);

    internal int F17VendorBookings(string name) => HasIndustryCampaign && _devMgr != null
        ? F17VendorOrders().Count(order => order.F17Vendor == name) : 0;

    public FixF17CommissionQuote PreviewCommissionMarket(GameProject project, CommissionService service, string provider = null)
    {
        if (!Enum.IsDefined(service)) return new(service, provider, 0, 0, GameMonth, GameMonth, GameMonth, Loc.Tr("fix.f17.terms"));
        long fee = F17ServiceFee(service);
        if (project == null || !CanCommission(project, service) || !CommissionProjects().Contains(project))
            return new(service, provider, fee, 0, GameMonth, GameMonth, GameMonth, Loc.Tr("fix.f17.unavailable"));
        var quote = QuoteCommission(project, service, provider: provider);
        long production = service == CommissionService.ConsolePort ? ConsolePortProductionCost(project) : 0;
        string reason = provider != null && quote.F17Vendor != provider ? Loc.Tr("fix.f17.unavailable") :
            _res.Money < quote.Fee ? Loc.Tr("fix.f17.funds") : null;
        return new(service, quote.F17Vendor, quote.Fee - production, production, quote.Signed, quote.Due, quote.Scheduled, reason);
    }

    public bool OrderCommissionMarket(GameProject project, FixF17CommissionQuote expected)
    {
        if (expected == null || expected.DisabledReason != null || PreviewCommissionMarket(project, expected.Service, expected.Provider) != expected) return false;
        return PlaceCommission(project, QuoteCommission(project, expected.Service, provider: expected.Provider));
    }

    private IEnumerable<AIStudio> F17CommissionVendors(CommissionService? service = null) => (_competitor?.OperatingStudios ?? []).Where(studio =>
            EcoCanSupplyServices(studio, service))
        .Select(studio => (studio, spare: F17VendorCapacity(studio) - F17VendorBookings(studio.Name)))
        .Where(row => row.spare > 0).OrderByDescending(row => row.spare)
        .ThenByDescending(row => row.studio.Reputation).ThenBy(row => row.studio.Name, StringComparer.Ordinal).Select(row => row.studio);

    public IReadOnlyList<string> CommissionMarketProviders() => CommissionMarketOpen
        ? F17CommissionVendors().Select(studio => studio.Name).ToArray() : [];

    private CommissionOrder F17SelectVendor(CommissionService service, long fee, int due, int anonymousSlot, string provider)
    {
        foreach (var company in F17CommissionVendors(service).Where(v => provider == null || v.Name == provider))
        {
            var quote = F17QuoteNamedCommission(service, fee, due, company);
            if (EcoVendorAccepts(company, quote.F17Escrow, due - GameMonth)) return quote;
        }
        return new(service, fee, GameMonth, due, anonymousSlot);
    }

    private CommissionOrder F17QuoteNamedCommission(CommissionService service, long fee, int due, AIStudio company)
    {
        long baseFee = service == CommissionService.ConsolePort ? ConsolePortServiceFee : fee;
        long serviceFee = service == CommissionService.ConsolePort ? baseFee :
            Math.Max(EcoVendorAsk(company, due - GameMonth),
                (long)Math.Ceiling(baseFee * (1 + F17VendorBookings(company.Name) * FixF17Balance.Value.VendorLoadPremium)));
        return new(service, fee - baseFee + serviceFee, GameMonth, due, due) {
            F17Vendor = company.Name, F17Escrow = serviceFee
        };
    }

    private HashSet<CommissionOrder> F17VendorAssignments() => F17VendorOrders()
        .Where(order => order.Signed < GameMonth)
        .GroupBy(order => order.F17Vendor, StringComparer.Ordinal)
        .Where(orders => F17IndependentCompany(orders.Key))
        .SelectMany(F17AssignVendorWork)
        .ToHashSet<CommissionOrder>(ReferenceEqualityComparer.Instance);

    private IEnumerable<CommissionOrder> F17AssignVendorWork(IGrouping<string, CommissionOrder> orders)
    {
        var vendor = RivalStudio(orders.Key);
        int capacity = F17VendorCapacity(vendor);
        // When every order fits, queue order cannot change which contracts progress.
        // Shared contention still uses the original priority for both player and rival orders.
        if (VentureDetail(vendor) != VentureDepth.Full && orders.Count() <= capacity) return orders;
        return orders.OrderBy(order => order.Signed).ThenBy(order => order.Scheduled).Take(capacity);
    }

    private bool F17CommissionReady(GameProject project, CommissionOrder order, bool assigned)
    {
        if (F17AdvanceCommission(order, assigned))
        {
            F17PayCommission(order, RivalPlayer, project.DesktopId);
            return true;
        }
        if (!F17CommissionExpired(order)) return false;
        F17CancelCommission(project, order);
        if (order.Service == CommissionService.ConsolePort)
        {
            // The service money comes back. Production expenditure already incurred stays sunk.
            _devMgr.Projects.Remove(project);
        }
        return false;
    }

    private bool F17AdvanceCommission(CommissionOrder order, bool assigned)
    {
        if (!assigned || !order.B07AwaitingDelivery || order.Signed >= GameMonth || order.F17Escrow <= 0) return false;
        if (order.F17LastWorked != GameMonth)
        {
            order.F17LastWorked = GameMonth;
            order.F17MonthsWorked++;
        }
        return GameMonth >= order.Scheduled && order.F17MonthsWorked >= order.Due - order.Signed;
    }

    private bool F17CommissionExpired(CommissionOrder order) => GameMonth >= order.Scheduled + FixF17Balance.Value.VendorDelayLimit;

    private void F17PayCommission(CommissionOrder order, string buyer, string source, EmpireKind kind = EmpireKind.Games)
    {
        if (!order.B07AwaitingDelivery || order.F17Escrow <= 0) return;
        ReceiveStudioRevenue(RivalStudio(order.F17Vendor), order.F17Escrow, StudioCashKind.Contract, "commission/" + source,
            gross: order.F17Escrow, exact: order.F17Escrow);
        EcoRecordVendorReceipt(order.F17Vendor, order.F17Escrow);
        EcoOrderTrace(kind, "delivered", buyer);
        EcoRecordOrder(order.F17Vendor, kind, order.F17Escrow, order.F17Escrow);
        order.F17Escrow = 0;
        order.Received = GameMonth;
        DipDelivered(buyer, order.F17Vendor);
    }

    private void F17CancelCommission(GameProject project, CommissionOrder order)
    {
        if (order.F17Escrow > 0)
        {
            _res.EarnMoney(order.F17Escrow, "module_outsourcing", project.Name);
            project.DevelopmentCost = Math.Max(0, project.DevelopmentCost - order.F17Escrow);
            order.F17Escrow = 0;
        }
        order.F17Failed = true;
    }

    internal void F17CancelProjectCommissions(GameProject project)
    {
        foreach (var order in project.Commissions.Where(order => !order.Delivered && order.F17Vendor != null)) F17CancelCommission(project, order);
    }

    internal bool F17OrdinaryDelivery(OutsourceTask task) => !task.GarageScrolling && !task.PhysicsBrief && task.OpeningService == null && !IsEmergencyContract(task);

    private (AIStudio studio, AIStudio.AIGameRelease game, int monthsUntil) F17ClientWork(OutsourceTask task) =>
        task.F17Work < 0 ? (EcoProductBuyer(task), default, EcoProductBuyer(task) == null ? 0 : task.Duration) :
        _competitor.UpcomingReleases.FirstOrDefault(row => row.studio.Name == task.F17Client && row.game.WorkSerial == task.F17Work);

    public FixF17DeliveryQuote PreviewOutsourceDelivery(Team team, OutsourceTask task)
    {
        if (task == null || !ModAPI.IsFeatureEnabled(ModAPI.Features.OutsourceSystem) || _gameOver || !OutsourceTaskPool.Contains(task) ||
            task.Accepted || EmergencyContractExpired(task) ||
            (!_teamMgr.CanTakeContract(team, task.RequiredSkill, task.RequiredLevel) && !CanSignExecutiveContract(team, task)) ||
            task.GarageScrolling && (!HasIndustryCampaign || GameMonth < ScrollingOfferMonth || GarageScrollingUnlocked))
            return new(task?.F17Client, task?.F17Title, task?.Reward ?? 0, task?.Duration ?? 0, Loc.Tr("fix.f17.unavailable"));
        if (task.F17Client != null)
        {
            var row = F17ClientWork(task);
            if (row.studio == null || task.F17Work >= 0 && !F17CanProcure(row.studio, row.game, row.monthsUntil, task.Duration))
                return new(task.F17Client, task.F17Title, task.Reward, task.Duration, Loc.Tr("fix.f17.unavailable"));
            if (task.F17Work > 0 ? !F17CanFundNewRivalCommission(row.studio, (decimal)task.Reward) :
                !F17BuyerCanFund(row.studio, (decimal)task.Reward))
                return new(task.F17Client, task.F17Title, task.Reward, task.Duration, Loc.Tr("fix.f17.funds"));
        }
        return new(task.F17Client, task.F17Title, task.Reward, task.Duration, null);
    }

    public bool SignOutsourceDelivery(Team team, OutsourceTask task, FixF17DeliveryQuote expected) => expected != null &&
        expected.DisabledReason == null && PreviewOutsourceDelivery(team, task) == expected && TryStartDeliveryContract(team, task);

    private void F17OfferNamedOutsource()
    {
        OfferLanguageServiceContract();
        if (!HasIndustryCampaign || _competitor == null || _gameOver) return;
        EcoOfferProductOrders();
        if (!CommissionMarketOpen) return;
        if (OutsourceTaskPool.Any(task => !task.Accepted && task.F17Client != null && task.F17Work >= 0)) return;
        int duration = F17CommissionDuration(CommissionService.Art);
        var row = _competitor.UpcomingReleases.Where(row => F17CanProcure(row.studio, row.game, row.monthsUntil, duration + 1) &&
            !OutsourceTaskPool.Any(task => task.F17Client == row.studio.Name && task.F17Work == row.game.WorkSerial) &&
            F17CanFundNewRivalCommission(row.studio, F17ServiceFee(CommissionService.Art)))
            .OrderBy(row => row.monthsUntil).ThenBy(row => row.studio.Name, StringComparer.Ordinal).ThenBy(row => row.game.WorkSerial).FirstOrDefault();
        if (row.studio == null) return;
        F17PublishNamedOutsource(new() {
            Name = Loc.Tr("industry.outsourcing.art"), Description = Loc.Tr("outsource.func_dev"),
            Reward = F17ServiceFee(CommissionService.Art), Duration = duration, Remaining = duration, RequiredSkill = SkillType.Art,
            RequiredLevel = FixF17Balance.Value.NamedWorkSkill, Difficulty = FixF17Balance.Value.NamedWorkDifficulty,
            F17Client = row.studio.Name, F17Title = row.game.Name, F17Work = row.game.WorkSerial, F17OfferMonth = GameMonth
        });
    }

    private void F17PublishNamedOutsource(OutsourceTask offer)
    {
        // Do not rotate a protected contract just to make space for a new offer.
        var open = OutsourceTaskPool.Where(task => !task.Accepted);
        int needed = open.Count() + 1 - OpenOfferLimit;
        if (needed > 0 && open.Count(task => !task.GarageScrolling && task.OpeningService == null && !IsEmergencyContract(task)) < needed)
            return;
        OutsourceTaskPool.Add(offer);
        TrimOutsourceOffers();
    }

    private bool F17EscrowClient(OutsourceTask task)
    {
        if (task.F17Client == null) return true;
        var row = F17ClientWork(task);
        if (task.F17Work > 0 && (row.studio == null || !F17CanFundNewRivalCommission(row.studio, (decimal)task.Reward)))
            return false;
        row.studio.PostCash(-task.Reward, StudioCashKind.Contract, "commission/" + task.F17Work, exact: -(decimal)task.Reward);
        task.F17ClientEscrow = task.Reward;
        if (task.F17Work >= 0) Industry.F17ProcuredWork.Add(CompetitorAI.GetRivalWorkId(row.studio, row.game));
        else Industry.EcoProductJobs[task.F17Work].Signed = true;
        EcoRecordOrder(RivalPlayer, EcoDeliveryKind(task), (decimal)OutsourceContract.DepositFor(task.Reward), 0);
        EcoOrderTrace(EcoDeliveryKind(task), "playerSigned", task.F17Client);
        return true;
    }

    internal void F17RefundDelivery(OutsourceTask task)
    {
        if (task.F17ClientEscrow <= 0) return;
        EcoRefundBuyer(task.F17Client, (long)task.F17ClientEscrow, "commission/refund/" + task.F17Work);
        EcoRecordOrder(RivalPlayer, EcoDeliveryKind(task), 0, 0, (decimal)task.F17ClientEscrow);
        EcoOrderTrace(EcoDeliveryKind(task), "playerRefund", task.F17Client);
        task.F17ClientEscrow = 0;
    }

    private bool F17DeliverClientWork(OutsourceTask task)
    {
        if (task.LocalizationTarget != null && HasIndustryCampaign) Industry.LanguageServiceProvider = true;
        if (task.F17Client == null) return true;
        int slot = _competitor.UpcomingReleases.FindIndex(row => row.studio.Name == task.F17Client && row.game.WorkSerial == task.F17Work);
        float deposit = task.EstimatedDuration > 0 ? OutsourceContract.DepositFor(task.Reward) : 0;
        float due = task.EstimatedDuration > 0 && task.AssignedTeam?.CurrentContract is { } contract
            ? contract.FinalPaymentAfterDelay(task.MonthsSpent - task.EstimatedDuration) : task.Reward;
        if (task.F17ClientEscrow != due || !F17IndependentCompany(task.F17Client)) return false;
        if (task.F17Work < 0)
        {
            if (!EcoDeliverProduct(task.F17Work, task.F17Client)) return false;
        }
        else if (slot >= 0) F17ApplyRivalCommission(slot, deposit + due);
        else if (task.EstimatedDuration == 0) return false;
        EcoRecordOrder(RivalPlayer, EcoDeliveryKind(task), (decimal)due, (decimal)(deposit + due));
        EcoRecordVendorReceipt(RivalPlayer, (long)(deposit + due));
        EcoOrderTrace(EcoDeliveryKind(task), "playerDelivered", task.F17Client);
        DipDelivered(task.F17Client, RivalPlayer);
        task.F17ClientEscrow = 0;
        return true;
    }

    private void F17ApplyRivalCommission(int slot, double amount)
    {
        var row = _competitor.UpcomingReleases[slot];
        row.game.Score = Math.Min(100, row.game.Score + FixF17Balance.Value.NamedWorkReviewGain);
        row.game.ProductionCost += amount;
        _competitor.UpcomingReleases[slot] = row;
    }

    private (bool complete, bool ready) F17AdvanceDelivery(OutsourceTask task, Team team)
    {
        int days = WorkMonthDays;
        if (task.F17SignedMonth < 0)
        {
            task.F17SignedMonth = Math.Max(1, GameMonth - task.MonthsSpent);
            task.F17WorkDone = task.MonthsSpent;
            task.F17QualityWork = task.RequiredLevel * task.F17WorkDone;
        }
        task.MonthsSpent++;
        float skill = team.ProductionSkill(task.RequiredSkill, days);
        if (task.LocalizationTarget is string language)
        {
            float expertise = LanguageServiceExpertise(team, language, days);
            skill = expertise > 0 ? skill + expertise : 0;
        }
        float relativeSkill = skill / Math.Max(1, task.RequiredLevel);
        float produced = Math.Clamp(relativeSkill, 0, 1) * team.MonthlyWorkShare(days);
        task.F17WorkDone += produced;
        task.F17QualityWork += skill * produced;
        team.OutsourceMonthsRemaining = Math.Max(0, (int)Math.Ceiling(task.Duration - task.F17WorkDone));
        bool ready = task.F17WorkDone + .0001f >= task.Duration;
        return (ready || task.MonthsSpent >= task.Duration + FixF17Balance.Value.VendorDelayLimit, ready);
    }
}
