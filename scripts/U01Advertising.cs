using System;
using Godot;

public partial class GameManager
{
    internal void U01Advertising(Container parent, GameProject project, Action refresh)
    {
        if (!GameDevManager.IsMarketEdition(project)) return;
        var card = WorkspaceUi.Card(parent);
        card.AddChild(WorkspaceUi.Text(Loc.Tr("design.engineering.position")));
        var audience = new OptionButton();
        foreach (string key in new[] { "r2.u01.auto", "workui.ach.all", "fan.diehard", "fan.casual", "design.narrative.name", "design.social.name" })
            audience.AddItem(Loc.Tr(key));
        audience.Select((int)project.F04AdAudience);
        audience.Name = "U01Audience";
        card.AddChild(audience);
        var budget = new SpinBox { MaxValue = int.MaxValue, Prefix = "¥", Visible = project.IsReleased };
        card.AddChild(budget);
        var terms = WorkspaceUi.Text("");
        card.AddChild(terms);
        GameAdQuote quote = null;
        var apply = WorkspaceUi.ActionButton(Loc.Tr("ui.confirm"), () => { OrderGameAdvertising(project, quote); refresh(); });
        apply.Name = "U01AdConfirm";
        card.AddChild(apply);
        void Update()
        {
            quote = PreviewGameAdvertising(project, (GameAdAudience)audience.Selected, (long)budget.Value);
            terms.Text = CommissionDate(quote.Month) + " · " + Loc.TrF("ui.money", quote.Fee) + $" · {Loc.Tr("dev.marketing")} {quote.EffectiveBudget:0.###} " + quote.DisabledReason;
            apply.Disabled = !quote.CanOrder || !project.IsReleased && quote.Audience == project.F04AdAudience;
        }
        audience.ItemSelected += _ => Update();
        budget.ValueChanged += _ => Update();
        Update();
    }
}
