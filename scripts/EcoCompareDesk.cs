using Godot;
using System;
using System.Linq;

public partial class GameManager
{
    private readonly CompareFilters _compareFilters = new();

    // Keep choices, never a quote or a reference to a previous campaign.
    private sealed class CompareFilters
    {
        internal string Tab = "cost", Business = "rd", Plan, Area = "IND", Region, Language;
        internal int Years, Scenario, Seats = 8, Benefits, VendorPage;
        internal bool Remote, Voice, Qa = true, Overflow, Recruit;
        internal TalentMarketDomain Domain;
        internal CommissionService Service;
        internal string Project, TeamId;
    }

    private void BuildEcoCompareDesk(VBoxContainer body)
    {
        var host = WorkspaceUi.Stack(6);
        host.Name = "EcoCompare";
        body.AddChild(host);
        new CompareView(this, host).Draw();
    }

    private sealed partial class CompareView
    {
        private readonly GameManager gm;
        private readonly VBoxContainer host;
        private readonly CompareFilters state;
        private int generation;

        internal CompareView(GameManager game, VBoxContainer content)
        {
            gm = game; host = content; state = gm._compareFilters;
        }

        private static string C(string key, params object[] args) => Loc.TrF("eco.compare." + key, args);
        private static string Money(object value) => Loc.TrF("ui.money", value);
        private static void Line(Container parent, string text, Color? color = null)
        {
            if (!string.IsNullOrEmpty(text)) parent.AddChild(WorkspaceUi.Text(text, color: color));
        }

        private static HFlowContainer Row(Container parent)
        {
            var row = WorkspaceUi.Actions(); parent.AddChild(row); return row;
        }

        private void ButtonFor(Container parent, string name, string title, Action click, bool active = false, bool enabled = true)
        {
            int drawn = generation;
            var button = WorkspaceUi.ActionButton(title, () => {
                if (enabled && drawn == generation && host.IsInsideTree() && host.IsVisibleInTree()) click();
            }, active);
            button.Name = name; button.Disabled = !enabled;
            parent.AddChild(button);
        }

        private void Pick<T>(Container parent, string name, T[] items, Func<T,string> label, T selected, Action<T> change)
        {
            int drawn = generation;
            var menu = new OptionButton { Name = name, FitToLongestItem = false, ClipText = true,
                CustomMinimumSize = new(142, 0), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            WorkspaceUi.ButtonStyle(menu);
            foreach (var item in items) menu.AddItem(label(item));
            menu.Select(Array.IndexOf(items, selected));
            menu.TooltipText = label(selected);
            menu.ItemSelected += index => {
                if (drawn != generation || index < 0 || index >= items.Length) return;
                change(items[index]); Draw();
            };
            parent.AddChild(menu);
        }

        private void Toggle(Container parent, string name, string title, bool value, Action<bool> change)
        {
            ButtonFor(parent, name, (value ? "✓ " : "○ ") + title, () => { change(!value); Draw(); }, value);
        }

        private void Commit(Container card, string name, string title, string reason, Func<bool> run,
            Func<string> failure = null, bool bid = false)
        {
            Line(card, reason, WorkspaceUi.Warn);
            var row = Row(card);
            ButtonFor(row, name, title, () => {
                WorkspaceUi.Clear(row);
                ButtonFor(row, "Confirm", Loc.Tr("dlg.confirm"), () => {
                    bool ok = !gm._gameOver && !gm.ModDecisionReadOnly && run();
                    string why = ok ? null : failure?.Invoke();
                    Draw(ok ? C(bid ? "bidSent" : "done") : string.IsNullOrEmpty(why) ? C("stale") : why, !ok);
                }, true);
                ButtonFor(row, "Cancel", Loc.Tr("dlg.cancel"), () => Draw());
            }, true, string.IsNullOrEmpty(reason));
        }

        internal void Draw(string receipt = null, bool failed = false)
        {
            generation++;
            WorkspaceUi.Clear(host);
            var nav = Row(host);
            foreach (string tab in new[] { "cost", "office", "translation", "purchase", "orders" })
                ButtonFor(nav, "Compare_" + tab, tab == "cost" ? Loc.Tr("eco.nav.compare") : C(tab),
                    () => { state.Tab = tab; Draw(); }, state.Tab == tab);
            Line(host, receipt, failed ? WorkspaceUi.Warn : WorkspaceUi.Accent);
            switch (state.Tab) {
                case "office": Offices(); break;
                case "translation": Translation(); break;
                case "purchase": Purchase(); break;
                case "orders": Orders(); break;
                default: Costs(); break;
            }
        }

        private void Costs()
        {
            var filters = Row(host);
            Pick(filters, "Business", new[] { "rd", "engine", "os", "chip", "factory", "server", "publish", "talent", "office", "language" },
                x => Loc.Tr("eco.cost.business." + x), state.Business, x => state.Business = x);
            Pick(filters, "Horizon", new[] { 0, 1, 3, 5, 10 }, x => x == 0 ? C("project") : C("years", x), state.Years, x => state.Years = x);
            Pick(filters, "Scenario", new[] { -1, 0, 1 }, x => C(x < 0 ? "low" : x > 0 ? "high" : "base"), state.Scenario, x => state.Scenario = x);
            var plans = gm.EcoCostSnapshot(state.Business, state.Years, state.Scenario).Plans;
            if (!plans.Any()) { Line(host, C("empty")); return; }
            var selected = plans.FirstOrDefault(x => x.Id == state.Plan) ?? plans.First();
            Line(host, C("targets", selected.Work, selected.Quality, selected.Deadline));
            Line(host, C("rules"), WorkspaceUi.Muted);
            var grid = new GridContainer { Name = "ThreeLedgers", Columns = 4 };
            host.AddChild(grid);
            void Cell(string text, Color? color = null)
            {
                var cell = WorkspaceUi.Text(text, color: color);
                cell.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill; grid.AddChild(cell);
            }
            foreach (var key in new[] { "plan", "cash", "full", "opportunity" }) Cell(C(key), WorkspaceUi.Muted);
            int index = 0;
            static string PlanTitle(string name) => Loc.Tr((name is "office" or "open" ? "eco.compare." : "eco.cost.plan.") + name);
            foreach (var plan in plans) {
                bool current = selected.Id == plan.Id;
                var title = PlanTitle(plan.Name);
                if (plan.Name is "office" or "open") title += " · " + plan.Detail;
                if (!plan.CanExecute) title += "\n" + CostError(plan.Reason);
                var choice = new Button { Name = "Plan" + index++, Text = title,
                    AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
                WorkspaceUi.ButtonStyle(choice, current);
                choice.Pressed += () => { state.Plan = plan.Id; Draw(); };
                grid.AddChild(choice);
                Color? ink = current ? WorkspaceUi.Accent : null;
                Cell(Money(plan.CashNet), ink); Cell(Money(plan.FullCost), ink); Cell(Money(plan.OpportunityCost), ink);
            }
            var card = WorkspaceUi.Card(host, WorkspaceUi.Soft);
            WorkspaceUi.Heading(card, PlanTitle(selected.Name), selected.Detail);
            Line(card, C("flow", Money(selected.Upfront), Money(selected.Monthly), selected.Months, Money(selected.CashFloor)));
            if (selected.JoiningBonus > 0) {
                Line(card, C("benefits", Money(selected.JoiningBonus)));
                Line(card, C("bidTerms"), WorkspaceUi.Muted);
            }
            Line(card, C("timing", selected.Horizon, Money(selected.MonthlyReturn), selected.LowMonth));
            bool incomplete = selected.DebtKnownMonths < selected.Horizon;
            Line(card, C(incomplete ? "debtPartial" : "debt", selected.DebtKnownMonths, Money(selected.DebtPayments)),
                incomplete ? WorkspaceUi.Warn : WorkspaceUi.Muted);
            Line(card, string.Join(" · ", (selected.Source ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries)
                .Select(Source)), WorkspaceUi.Muted);
            if (state.Business == "language") Line(card, C("breakEven", selected.BreakEvenUnits < 0 ? "—" : selected.BreakEvenUnits.ToString("N0")));
            Line(card, C("costs", Money(selected.Payroll), Money(selected.Office), Money(selected.Training), Money(selected.Purchase), Money(selected.Rework)));
            Line(card, C("loss", Money(selected.LostOrders), Money(selected.DelayLoss), Money(selected.CapitalCost)));
            Line(card, C("return", Money(selected.Investment), Money(selected.UnitCost), Money(selected.Savings), Money(selected.Profit)));
            Line(card, C("risk", Money(selected.Npv), selected.PaybackMonths < 0 ? C("unpaid") : C("months", selected.PaybackMonths), selected.RiskPct + "%"));
            string error = null;
            Commit(card, "ExecuteCost", C("execute"), selected.CanExecute ? null : CostError(selected.Reason),
                () => gm.TryExecuteEcoCost(selected, out error), () => CostError(error));
        }

        private static string CostError(string id) => Loc.Tr("eco.cost.reason." + (string.IsNullOrEmpty(id) ? "unavailable" : id));
        private static string OfficeError(string id) => string.IsNullOrEmpty(id) ? null : Loc.Tr("eco.office.reason." + id);

        private void Offices()
        {
            var options = gm.EcoOfficeOptions(state.Seats);
            if (!options.Any()) { Line(host, C("empty")); return; }
            var filters = Row(host);
            Pick(filters, "Seats", new[] { 1, 4, 8, 16, 32, 64, 128, 256, 500 },
                x => C("seats") + " × " + x, state.Seats, x => state.Seats = x);
            var sites = Row(host);
            foreach (var q in options)
                ButtonFor(sites, "Site_" + q.Area, AreaLabel(q.Area) + " · " + Money(q.Monthly),
                    () => { state.Area = q.Area; Draw(); }, state.Area == q.Area);
            var office = options.FirstOrDefault(x => x.Area == state.Area) ?? options.First();
            var card = WorkspaceUi.Card(host);
            WorkspaceUi.Heading(card, AreaLabel(office.Area) + " · " + C("seats") + " × " + office.Seats, C("reserved", office.Pending));
            Line(card, C("officeCost", Money(office.Setup), Money(office.Monthly)));
            Line(card, C("officeTeam", office.Staff, office.Remote, office.WageIndex.ToString("P1"), office.Collaboration.ToString("P1")));
            Line(card, Source(office.WageSource) + " · " + Source("eco.office.rent." + office.RentSource), WorkspaceUi.Muted);
            string error = null;
            Commit(card, "OpenOffice", C("open"), office.CanOpen ? null : OfficeError(office.Reason),
                () => gm.TryOpenEcoOffice(office, out error), () => OfficeError(error));
            var hiring = Row(host);
            Pick(hiring, "Domain", Enum.GetValues<TalentMarketDomain>(), MarketDomainLabel, state.Domain, x => state.Domain = x);
            Toggle(hiring, "Remote", Loc.Tr("eco.cost.plan.remote"), state.Remote, x => state.Remote = x);
            Applicants(office, null);
        }

        private static string AreaLabel(string area) => area == "IND" ? C("india") : EconomicRegionCatalog.IsActive(area) || area == "EM" ? CampusRegionName(area) : area;

        private static string Source(string id)
            => id.StartsWith("GNI:", StringComparison.Ordinal) || id.StartsWith("REGION:", StringComparison.Ordinal)
                ? Loc.TrF("eco.source.wage", SourceValue(id)) : SourceValue(id);

        private static string SourceValue(string id)
        {
            if (id.StartsWith("eco.office.rent.", StringComparison.Ordinal)) return Loc.TrF("eco.source.rent", Loc.Tr(id));
            if (id == "POLICY:PCT") return Loc.Tr("eco.source.policy");
            var parts = id.Split(':');
            if (parts.Length != 3) return id;
            string key = parts[0] == "GNI" ? "eco.source.gni" : "eco.source.region";
            return Loc.TrF(key, AreaLabel(parts[1]), parts[2]);
        }

        private void Applicants(EcoOfficeQuote office, string language)
        {
            Pick(Row(host), "Benefits", new[] { 0, 10, 25, 50, 75, 100 }, x => C("benefits", x + "%"), state.Benefits, x => state.Benefits = x);
            var domain = office == null ? TalentMarketDomain.Languages : state.Domain;
            bool remote = state.Remote && office != null;
            var bids = gm.EcoHireQuotes(office?.Area, domain, state.Benefits);
            Line(host, C("bidTerms"), WorkspaceUi.Muted);
            int shown = 0;
            foreach (var bid in bids) {
                var person = gm.EcoHireApplicant(bid.ApplicantId);
                if (person == null || language != null && !gm.ServiceLanguages(person).Contains(language)) continue;
                var card = WorkspaceUi.Card(host);
                WorkspaceUi.Heading(card, person.Name + " · " + AreaLabel(bid.Region), C("offer", Money(bid.Salary), Money(bid.Fees), Money(bid.Benefits)));
                Line(card, C("source", SourceValue(bid.WageSource), SourceValue(bid.BenefitSource)), WorkspaceUi.Muted);
                string reason = office != null && !remote && !office.Open ? "closed" :
                    office != null && !remote && office.Staff + office.Pending >= office.Seats ? "full" :
                    gm._res.Money < (long)bid.Fees + bid.Benefits + bid.Salary ? "cash" : null;
                string error = null;
                Commit(card, "Hire" + shown++, C("bid"), OfficeError(reason),
                    () => office == null ? gm.TryEcoHire(bid) : gm.TryEcoOfficeHire(office.Area, bid, remote, out error),
                    () => OfficeError(error), true);
            }
            if (shown == 0) Line(host, C("empty"));
        }
    }
}
