using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

public partial class IndustryCampaignData
{
    [JsonPropertyName("campus_managed_costs")]
    public Dictionary<int, CampusManagementSpending> CampusManagedCosts { get; set; } = new();
    [JsonPropertyName("campus_managed_confirmed")]
    public HashSet<int> CampusManagedConfirmed { get; set; } = new();
    [JsonPropertyName("campus_managed_buildings")]
    public Dictionary<int, int> CampusManagedBuildings { get; set; } = new();
}

public partial class GameManager
{
    private static readonly (CampusManagedRule Rule, string Key)[] ManagementLabels = [
        (CampusManagedRule.Expansion, "expand"), (CampusManagedRule.Climate, "climate"),
        (CampusManagedRule.Fire, "fire"), (CampusManagedRule.Computers, "computers")
    ];

    internal void RecordCampusManagementPayment(int site, CampusManagedRule rule, double paid)
    {
        if (paid <= 0) return;
        Industry.CampusManagedCosts ??= new();
        if (!Industry.CampusManagedCosts.TryGetValue(site, out var book)) Industry.CampusManagedCosts[site] = book = new();
        book.Record(GameMonth, rule, paid);
    }

    private void RecordManagedConstructionPayment(int site, double fireShare, double paid)
    {
        double firePaid = paid * fireShare;
        RecordCampusManagementPayment(site, CampusManagedRule.Fire, firePaid);
        RecordCampusManagementPayment(site, CampusManagedRule.Expansion, paid - firePaid);
    }

    private static double ManagedComputerBudget(CampusManagement choices) => choices.ComputerMonthlyBudget ??
        (ConstructionPolicy.ManagedComputerMonthlyBudget > 0 ? ConstructionPolicy.ManagedComputerMonthlyBudget : PC.DefaultBudget);

    private double RemainingManagedComputerBudget(CampusTitle site) => Math.Max(0, ManagedComputerBudget(site.Management) -
        (Industry.CampusManagedCosts?.GetValueOrDefault(site.Id)?.ThisMonth(GameMonth, CampusManagedRule.Computers) ?? 0));

    private string CampusManagementLabel(int title, CampusManagedRule rule, string key)
    {
        double paid = Industry.CampusManagedCosts?.GetValueOrDefault(title)?.LastMonth(GameMonth, rule) ?? 0;
        return Loc.TrF("campus_edit.last_month_cost", Loc.Tr("campus_build.auto." + key), paid);
    }

    private void ConfirmCampusManagement(CampusTier tier, Action apply)
    {
        var floor = SelectedFloor;
        var site = Estate.Sites().FirstOrDefault(s => s.Id == floor?.TitleId);
        if (tier != CampusTier.AUTO_ARCHITECT || ActiveCampusTier == tier) { apply(); return; }
        ConfirmCampusManagement(site, apply);
    }

    private void ConfirmCampusManagement(CampusTitle site, Action apply)
    {
        int id = site?.Id ?? 0;
        Industry.CampusManagedConfirmed ??= new();
        if (Industry.CampusManagedConfirmed.Contains(id))
        {
            apply();
            return;
        }
        EditManagementChoices(site, () => { Industry.CampusManagedConfirmed.Add(id); apply(); });
    }

    private void EditManagementChoices(CampusTitle site, Action confirm)
    {
        var choices = site?.Management ?? new CampusManagement();
        var dialog = new ConfirmationDialog { Title = CText("AUTO_ARCHITECT"),
            OkButtonText = Loc.Tr("ui.confirm"), CancelButtonText = Loc.Tr("ui.cancel") };
        var stack = WorkspaceUi.Stack(8);
        dialog.AddChild(stack);
        foreach (var (rule, key) in ManagementLabels)
        {
            bool enabled = rule switch { CampusManagedRule.Expansion => choices.Expand, CampusManagedRule.Fire => choices.Fire,
                CampusManagedRule.Climate => choices.Climate, _ => choices.Computers };
            var toggle = new CheckButton { Text = CampusManagementLabel(site?.Id ?? 0, rule, key), ButtonPressed = enabled };
            toggle.Toggled += value => choices = rule switch {
                CampusManagedRule.Expansion => choices with { Expand = value }, CampusManagedRule.Fire => choices with { Fire = value },
                CampusManagedRule.Climate => choices with { Climate = value }, _ => choices with { Computers = value }
            };
            stack.AddChild(toggle);
        }
        if (site != null)
        {
            var budget = new SpinBox { Name = "CampusComputerMonthlyBudget", MinValue = 0, Step = .01, AllowGreater = true,
                Value = ManagedComputerBudget(choices), Prefix = Loc.Tr("campus_build.auto.computers") + " · " +
                    Loc.Tr("research_portfolio.budget_fixed") + " (¥) " };
            budget.ValueChanged += value => { if (double.IsFinite(value)) choices = choices with { ComputerMonthlyBudget = value }; };
            stack.AddChild(budget);
        }
        AddChild(dialog);
        dialog.Confirmed += () => {
            if (site != null && Estate.Sites().Contains(site)) site.Management = choices;
            dialog.QueueFree();
            confirm();
        };
        dialog.Canceled += () => { dialog.QueueFree(); DrawCampusTools(); };
        dialog.PopupCentered();
    }

    private void AddManagedCampusTools(Container body, CampusFloor floor)
    {
        var site = Estate.Sites().FirstOrDefault(s => s.Id == floor.TitleId);
        if (site == null) return;
        var row = CampusActions(body);
        CampusAction(row, CText("AUTO_ARCHITECT"), () => EditManagementChoices(site, CampusChanged));
        var level = site.Layout.Levels.Find(l => l.Id == floor.PlanLevel);
        if (level == null || site.Layout.HostLease != null) return;
        CampusAction(row, Loc.Tr("campus_build.action.plan_expansion"), () => {
            Industry.CampusManagedBuildings ??= new();
            Industry.CampusManagedBuildings[site.Id] = level.Building;
            try
            {
                var old = site.Layout;
                var draft = ExtendManagedBuildingAt(site, old, level.Building);
                string quote = ConstructionQuoteLabel(site, old, draft);
                var dialog = new ConfirmationDialog { Title = Loc.Tr("campus_build.action.plan_expansion"),
                    DialogText = quote, OkButtonText = Loc.Tr("ui.confirm"), CancelButtonText = Loc.Tr("ui.cancel") };
                AddChild(dialog);
                dialog.Canceled += dialog.QueueFree;
                dialog.Confirmed += () => {
                    dialog.QueueFree();
                    try { SubmitConstructionCore(site, old, draft, false, null, null, out _, out _, managed: true); Feedback(true); }
                    catch (CampusPlanError error) { Feedback(false, BuildReason(error)); }
                };
                dialog.PopupCentered();
            }
            catch (CampusPlanError error) { Feedback(false, BuildReason(error)); }
        }, site.Work == 0);
    }

    private CampusBuildPlan ExtendManagedBuildingAt(CampusTitle site, CampusBuildPlan original, int building)
    {
        var levels = original.Levels.Where(l => l.Building == building).ToList();
        if (levels.Count == 0) throw new CampusPlanError("floor");
        var levelIds = levels.Select(l => l.Id).ToHashSet();
        var rooms = original.Spaces.Where(r => levelIds.Contains(r.Level)).ToList();
        var roomIds = rooms.Select(r => r.Id).ToHashSet();
        var focused = new CampusBuildPlan { Levels = levels, Spaces = rooms,
            Openings = original.Openings.Where(e => roomIds.Contains(e.From) && (e.To == 0 || roomIds.Contains(e.To))).ToList(),
            LastLevel = original.NextLevel - 1, LastSpace = original.NextSpace - 1, LastOpening = original.NextOpening - 1 };
        ExtendManagedBuilding(site, focused);
        if (focused.Levels.Count <= levelIds.Count) throw new CampusPlanError("alignment");
        var candidate = original.Copy();
        candidate.Levels.AddRange(focused.Levels.Where(l => !levelIds.Contains(l.Id)));
        candidate.Spaces.AddRange(focused.Spaces.Where(s => !roomIds.Contains(s.Id)));
        candidate.Openings.AddRange(focused.Openings.Where(e => e.Id >= original.NextOpening));
        candidate.Terminals.AddRange(focused.Terminals.Where(t => !roomIds.Contains(t.Space)));
        return candidate;
    }
}
