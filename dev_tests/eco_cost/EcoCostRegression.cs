#if DEBUG
using System;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    public static void EcoCostRegression()
    {
        static void Check(bool pass, string label) { if (!pass) throw new InvalidOperationException("eco_cost/" + label); }
        var q = new EcoCostOffer("test", "hq", "", 0, 0, 0, 2, () => throw new InvalidOperationException("preview executed"))
            { Payroll = 500, Office = 50, LostOrders = 80, DelayLoss = 90 };
        EcoCostPlan Read(EcoCostOffer offer, int years = 0, int scenario = 0) =>
            EcoCostForecast.Estimate(offer, "rd", years, scenario, 7, _ => 1000);
        var allocation = Read(q);
        var branch = new EcoCostOffer("ind", "indNew", "IND", 500, 20, 0, 6, q.Execute)
            { OfficeSetup = 500, Office = 120, Recurring = true };
        Check(Read(branch, 10).FullCost == 2900 && Read(branch, 10).CashNet == -2900, "setup-once");
        var translation = EcoCostForecast.Estimate(new EcoCostOffer("fr", "proof", "", 50, 0, 300, 2, q.Execute)
            { Language = "fr", Payroll = 100, Purchase = 30, Rework = 20, Units = 30, ReturnDelay = 1 }, "language", 0, 0, 7, _ => 1000);
        Check(translation.Purchase == 30 && translation.Rework == 20 && translation.FullCost == 150, "qa-once");
        Check(translation.BreakEvenUnits == 15 && translation.Profit == 150 && translation.CashNet == 250, "translation");
        Check(allocation.CashNet == 0 && allocation.FullCost == 550 && allocation.OpportunityCost == 90, "ledgers");
        var hire = Read(q with { Upfront = 15, JoiningBonus = 30, Monthly = 250 });
        Check(hire.CashNet == -545 && hire.LowMonth == 2 && hire.Upfront == 15 && hire.JoiningBonus == 30, "bonus-once");
        var project = new EcoCostOffer("test", "invest", "", 100, 10, 100, 3, q.Execute) { ReturnDelay = 1, Units = 20 };
        var baseCase = Read(project);
        Check(baseCase.PaybackMonths == 3 && baseCase.LowMonth == 1 && baseCase.CashFloor == 890 &&
            baseCase.CashNet == 70 && baseCase.Npv < 70 && baseCase.BreakEvenUnits == 13, "monthly");
        foreach (int y in new[] { 1, 3, 5, 10 })
            Check(Read(project, y).CashNet == 70 && Read(project, y).Horizon == y * 12 &&
                Read(project, y, -1).Npv < baseCase.Npv && Read(project, y, 1).Npv > baseCase.Npv, "horizon");
        var old = JsonSerializer.Deserialize<ExecutivePolicy>("{}");
        var allowed = old with { AutoInvest = true, SingleLimit = 130, CashReserve = 890 };
        var partial = EcoCostForecast.Estimate(project, "rd", 0, 0, 7, i => i <= 1 ? 1000 : throw new Exception("unknown month"), 1);
        Check(partial.DebtKnownMonths == 1 && !EcoAuthorized(allowed, partial, project), "incomplete-debt");
        var longDebt = EcoCostForecast.Estimate(project, "rd", 10, 0, 7, i => i < 48 ? 1000 : 200);
        Check(longDebt.LowMonth == 48 && longDebt.DebtKnownMonths == 120 && longDebt.CashFloor == 270, "debt-48");
        Check(!EcoAuthorized(allowed, baseCase, project with { Acquisition = true }) &&
            EcoAuthorized(allowed with { AllowAcquisition = true }, baseCase, project with { Acquisition = true }), "acquisition");
        Check(!EcoAuthorized(old, baseCase, project) && EcoAuthorized(allowed, baseCase, project) &&
            !EcoAuthorized(allowed with { CashReserve = 891 }, baseCase, project) &&
            !EcoAuthorized(allowed with { SingleLimit = 129 }, baseCase, project), "delegation");
        Check(EcoInvestmentViable(1000, 900, 100, 10, 100, 3) && !EcoInvestmentViable(1000, 901, 100, 10, 100, 3)
            && !EcoInvestmentViable(1000, 0, 100, 100, 101, 3), "rival");
    }

    // The isolated caller owns the checkpoint, including the wallet and team roster.
    internal EcoCostPlan EcoCostPrepareSample(bool mixed)
    {
        _res.Money = 8_000_000;
        var team = ProducerTeam();
        if (team == null || team.CurrentContract != null)
        {
            var person = new Employee { Id = _empMgr.Employees.Select(x => x.Id).DefaultIfEmpty().Max() + 1, Name = "Eco worker" };
            _empMgr.Employees.Add(person);
            team = new Team { Name = "Eco crew", Members = new() { person } };
            _teamMgr.Teams.Insert(0, team);
        }
        string mode = mixed ? "mixed" : "hq";
        var project = new GameProject { Name = "Eco sample " + mode, DesktopId = "eco-sample-" + mode,
            Phase = mixed ? DevPhase.Developing : DevPhase.Planning };
        _devMgr.Projects.Add(project);
        if (mixed)
        {
            if (!CommissionMarketOpen) _devMgr.CompletedProjects.Add(new GameProject { Name = "Eco released", IsReleased = true });
            team.Task = TeamTask.DevelopGame;
            team.CurrentProject = project;
        }
        return EcoCostSnapshot().Plans.Single(x => x.Name == mode && x.CanExecute && x.Detail.StartsWith(project.Name, StringComparison.Ordinal));
    }

    // Run in an isolated career only. Bit 1 = dispatch, bit 2 = mixed order.
    internal int EcoCostCheckExecution()
    {
        int mask = 0;
        object Snapshot() => (_res.Money, _devMgr.Projects.Count, _devMgr.CompletedProjects.Count,
            _empMgr.Employees.Count, _teamMgr.Teams.Count, _teamMgr.Teams.Count(t => t.CurrentProject != null),
            _devMgr.Projects.Sum(p => p.Commissions.Count));
        foreach (string name in new[] { "hq", "mixed" })
        {
            var initial = Snapshot();
            var undo = IndustryKernelMonthUndo.Begin(this);
            try
            {
                var plan = EcoCostPrepareSample(name == "mixed");
                var project = _devMgr.Projects.Last();
                var crew = GameDevManager.ProductionTeam(project);
                object State() => (project.DevProgress, project.ModuleProgressVisual, project.DevelopmentCost,
                    GameDevManager.ProductionTeam(project), project.Commissions.Sum(x => x.F17Escrow),
                    crew?.Members.Count(GameDevManager.WorkingThisMonth), _res.Money, project.Commissions.Count);
                var before = State();
                var money = _res.Money;
                int Assigned() => _teamMgr.Teams.Count(t => t.CurrentProject != null);
                int Orders() => _devMgr.Projects.Sum(p => p.Commissions.Count);
                int teams = Assigned(), orders = Orders();
                if (TryExecuteEcoCost(plan with { Upfront = -1 }, out _) || !before.Equals(State()) || Assigned() != teams || Orders() != orders)
                    throw new InvalidOperationException("eco_cost/failed-dispatch");
                if (name == "mixed")
                {
                    _res.Money = 0;
                    var empty = State();
                    if (TryExecuteEcoCost(plan, out _) || !empty.Equals(State())) throw new InvalidOperationException("eco_cost/insufficient");
                    _res.Money = money;
                }
                if (!TryExecuteEcoCost(plan, out var reason) || TryExecuteEcoCost(plan, out _) ||
                    Assigned() != teams + (name == "hq" ? 1 : 0) || Orders() != orders + (name == "mixed" ? 1 : 0) ||
                    _res.Money != money - plan.Upfront)
                    throw new InvalidOperationException("eco_cost/retry/" + name + "/" + reason);
                mask |= name == "hq" ? 1 : 2;
            }
            finally { undo.Restore(); undo.Release(); }
            if (!initial.Equals(Snapshot())) throw new InvalidOperationException("eco_cost/restore/" + name);
            Godot.GD.Print("ECO COST executed and restored " + name);
        }
        return mask;
    }

    internal void EcoCostCheckPreview()
    {
        var before = (_res.Money, Industry.EcoPolicyMonth, GroupPolicy, _empMgr.Employees.Count);
        if (!GroupPolicy.AutoInvest) ApplyEcoCostPolicy();
        var locations = EcoCostSnapshot("office").Plans;
        foreach (var office in EcoOfficeOptions().Where(x => x.Area is "NA" or "IND"))
        {
            var row = locations.Single(x => x.Name == (office.Area == "NA" ? "naNew" : "indNew"));
            if (row.Monthly != (long)office.Monthly || row.Upfront != (long)office.Setup ||
                row.Source != office.WageSource + "|eco.office.rent." + office.RentSource)
                throw new InvalidOperationException("eco_cost/region/" + office.Area);
        }
        foreach (string business in EcoBusinesses)
        {
            var first = EcoCostSnapshot(business).Plans;
            var executable = first.FirstOrDefault(x => x.CanExecute);
            if (executable != null && TryExecuteEcoCost(executable with { Upfront = -1 }, out _))
                throw new InvalidOperationException("eco_cost/changed-price");
            if (first.Length == 0 || !first.SequenceEqual(EcoCostSnapshot(business).Plans) ||
                TryExecuteEcoCost(first[0] with { QuotedMonth = GameMonth - 1 }, out _))
                throw new InvalidOperationException("eco_cost/preview/" + business);
        }
        if (before != (_res.Money, Industry.EcoPolicyMonth, GroupPolicy, _empMgr.Employees.Count))
            throw new InvalidOperationException("eco_cost/preview-mutated");
    }
}
#endif
