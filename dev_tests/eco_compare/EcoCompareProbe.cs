#if DEBUG
using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

public partial class GameManager
{
    // Called by the isolated executive desk fixture after opening page 9.
    internal async Task EcoCompareProbe()
    {
        static void Require(bool ok, string why)
        {
            if (!ok) throw new InvalidOperationException("EcoCompare: " + why);
        }
        Control Root() => _executiveWindow.FindChild("EcoCompare", true, false) as Control
            ?? throw new InvalidOperationException("EcoCompare missing");
        Button Find(string name) => Root().FindChild(name, true, false) as Button
            ?? throw new InvalidOperationException("EcoCompare missing " + name);
        void Press(string name)
        {
            var button = Find(name);
            Require(button.IsVisibleInTree() && !button.Disabled, name);
            button.EmitSignal(BaseButton.SignalName.Pressed);
        }
        var initial = (_res.Money, _res.ExactCash, OutsourceTaskPool.Count(t => t.Accepted),
            Industry.OfficeNetwork?.Offices.Count, CommissionProjects().Sum(p => p.Commissions.Count));
        foreach (string tab in new[] { "cost", "office", "translation", "purchase", "orders" }) {
            Press("Compare_" + tab);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Require(_compareFilters.Tab == tab, "wrong tab " + tab);
            var host = Root();
            var text = host.FindChildren("*", "Label", true, false).OfType<Label>().Select(x => x.Text)
                .Concat(host.FindChildren("*", "Button", true, false).OfType<Button>().Select(x => x.Text)).ToArray();
            Require(!text.Any(x => x.Contains("eco.") || x.Contains("GNI:") || x.Contains("REGION:") || x.Contains("POLICY:PCT")), "raw keys on " + tab);
            GD.Print($"ECO_COMPARE_TAB lang={Loc.CurrentLang} tab={tab} rtl={host.IsLayoutRtl()} width={host.Size.X} text={text.Length}");
            if (tab == "cost") {
                var grid = host.FindChild("ThreeLedgers", true, false) as GridContainer;
                var plans = EcoCostSnapshot(_compareFilters.Business, _compareFilters.Years, _compareFilters.Scenario).Plans;
                Require(grid?.Columns == 4 && grid.GetChildCount() == 4 * (plans.Length + 1), "ledger rows");
                var shown = plans.FirstOrDefault(p => p.Id == _compareFilters.Plan) ?? plans.First();
                string suffix = shown.DebtKnownMonths < shown.Horizon ? "debtPartial" : "debt";
                string debt = Loc.TrF("eco.compare." + suffix, shown.DebtKnownMonths, Loc.TrF("ui.money", shown.DebtPayments));
                var label = host.FindChildren("*", "Label", true, false).OfType<Label>().First(x => x.Text == debt);
                Require(label.Size.X <= host.Size.X + 1 && label.IsVisibleInTree(), "debt width");
                GD.Print($"ECO_COMPARE_DEBT lang={Loc.LangNames[Loc.CurrentLang]} actual={suffix} width={label.Size.X} lines={label.GetLineCount()} text={label.Text}");
                var other = WorkspaceUi.Text(Loc.TrF("eco.compare." + (suffix == "debt" ? "debtPartial" : "debt"), 12, Loc.TrF("ui.money", 125000)));
                host.AddChild(other); other.Size = label.Size;
                GD.Print($"ECO_COMPARE_DEBT_SIM lang={Loc.LangNames[Loc.CurrentLang]} width={other.Size.X} lines={other.GetLineCount()} text={other.Text}");
                host.RemoveChild(other); other.QueueFree();
                for (int i = 0; i < plans.Length; i++) {
                    var p = plans[i];
                    if (!p.CanExecute) Require(Find("Plan" + i).Text.Contains(Loc.Tr("eco.cost.reason." + p.Reason)), "missing reason " + p.Id);
                    long[] values = { p.CashNet, p.FullCost, p.OpportunityCost };
                    for (int j = 0; j < values.Length; j++)
                        Require(grid.GetChild<Label>(4 * (i + 1) + j + 1).Text == Loc.TrF("ui.money", values[j]), "ledger value");
                }
                for (int i = 0; i < plans.Length; i++) {
                    var plan = plans[i];
                    if (plan.Name is not ("hq" or "internal" or "mixed")) continue;
                    Press("Plan" + i);
                    Require(Find("ExecuteCost").Disabled == !plan.CanExecute, "execute state " + plan.Name);
                    if (plan.CanExecute) { Press("ExecuteCost"); Press("Cancel"); }
                    GD.Print($"ECO_COMPARE_PLAN id={plan.Id} executable={plan.CanExecute} reason={plan.Reason} debt={plan.DebtKnownMonths}/{plan.Horizon} payments={plan.DebtPayments}");
                }
                Press("Plan0");
                Require(Find("ExecuteCost").Disabled == !plans[0].CanExecute, "cost availability");
            }
            if (tab == "translation") {
                var game = new GameProject { Name = "Eco localization fixture", DesktopId = "eco-compare-fixture", Phase = DevPhase.Developing };
                _devMgr.Projects.Add(game);
                try {
                    _compareFilters.Project = game.ExistingDesktopId;
                    Press("Compare_translation");
                    var region = (_executiveWindow.FindChild("EcoCompare", true, false).FindChild("Region", true, false) as OptionButton).Selected;
                    string area = RegionalMarket.Regions.ElementAt(region);
                    string language = GameLocalizationLanguages(area).First();
                    int staff = _teamMgr.Teams.Count(t => t.Members.Any(e => ServiceLanguages(e).Contains(language)));
                    var quote = PreviewGameLocalization(game, new(area, language));
                    Require(Find("Translate" + staff).Disabled == !quote.CanOrder, "translation availability");
                    if (quote.CanOrder) { Press("Translate" + staff); Press("Cancel"); }
                    Press("Recruit");
                    int bids = Root().FindChildren("Hire*", "Button", true, false).Count;
                    GD.Print($"ECO_COMPARE_LANGUAGE region={area} target={language} teams={staff} candidates={bids} external={quote.Fee} available={quote.CanOrder} net={quote.EstimatedNet}");
                    Press("Recruit");
                } finally {
                    _devMgr.Projects.Remove(game); _compareFilters.Project = null;
                }
            }
            if (tab == "office") {
                foreach (string area in new[] { "NA", "IND" }) {
                    Press("Site_" + area);
                    var quote = EcoOfficeOptions(_compareFilters.Seats).Single(x => x.Area == area);
                    GD.Print($"ECO_COMPARE_QUOTE area={area} setup={quote.Setup} rent={quote.Monthly} source={quote.RentSource} wage={quote.WageSource} index={quote.WageIndex}");
                    Require(Find("OpenOffice").Disabled == !quote.CanOpen, "office availability");
                    if (quote.CanOpen) { Press("OpenOffice"); Press("Cancel"); }
                }
            }
        }
        Require(initial == (_res.Money, _res.ExactCash, OutsourceTaskPool.Count(t => t.Accepted),
            Industry.OfficeNetwork?.Offices.Count, CommissionProjects().Sum(p => p.Commissions.Count)), "preview changed state");
        if (Loc.IsRTL && GameMonth == 0) {
            Press("Compare_office");
            Press("Site_IND");
            var q = EcoOfficeOptions(_compareFilters.Seats).Single(x => x.Area == "IND");
            if (q.CanOpen) {
                float before = _res.Money;
                Press("OpenOffice"); Press("Confirm");
                var lease = Industry.OfficeNetwork.Offices["IND"];
                Require(lease.Monthly == q.Monthly && Find("OpenOffice").Disabled, "lease terms");
                Require(Math.Abs(_res.Money - (before - (float)q.Setup)) <= Math.Max(0.01f, Math.Abs(MathF.BitIncrement(before) - before)), "office debit");
                var balance = (_res.Money, _res.ExactCash);
                Require(!TryOpenEcoOffice(q, out _) && balance == (_res.Money, _res.ExactCash), "double debit");
                GD.Print($"ECO_COMPARE_OPEN area=IND before={before:R} setup={q.Setup} after={_res.Money:R} rent={lease.Monthly} duplicate=rejected");
            } else GD.Print($"ECO_COMPARE_OPEN skipped={q.Reason}");
        }
        Press("Compare_cost");
        GD.Print($"ECO_COMPARE_PASS lang={Loc.CurrentLang} tabs=5");
    }
}

#endif
