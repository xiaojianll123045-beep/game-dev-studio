using System;
using System.Linq;
using Godot;
using System.Collections.Generic;

public partial class GameManager
{
    private static string CapacityLabel(string key) => Loc.Tr("industry_model.tech." + key);

    private void DrawOrganizationPreview(Container parent, IEnumerable<ResearchOrganizationView> projected, Action<string> openLeads)
    {
        var current = GetResearchOrganizationPreview().ToDictionary(d => d.DomainId);
        foreach (var d in projected)
        {
            if (!current.TryGetValue(d.DomainId, out var prior)) prior = d;
            string title = TopologyText("domain." + d.DomainId);
            var card = WorkspaceUi.Card(parent);
            card.Name = ("ResearchOrganization_" + d.DomainId).ValidateNodeName();
            WorkspaceUi.Heading(card, title, $"¥{prior.PortfolioPaid:N0} → ¥{d.PortfolioPaid:N0}   ·   {CapacityLabel("effective")} {prior.EffectiveInvestment:N1} → {d.EffectiveInvestment:N1}");
            card.AddChild(WorkspaceUi.Text($"{CapacityLabel("capacity")} {prior.Capacity:N2} → {d.Capacity:N2}   ·   {CapacityLabel("modules")} {d.ModuleCount:N0}"));
            card.AddChild(WorkspaceUi.Text($"{CapacityLabel("productive_hours")} {d.ProductiveHours:N1} h / {CapacityLabel("reserved_hours")} {d.ReservedHours:N1} h"));
            if (d.Specialist is {} project)
                card.AddChild(WorkspaceUi.Text($"{ResearchEta(project.Name, project.Months)} · {CapacityLabel("additional")} ¥{project.EstimatedPayment:N0} · {CapacityLabel("capacity")} {project.MonthlyWork:N2}\n{CapacityLabel("specialist_only")}"));
            if (d.ReservedHours > 0) card.AddChild(WorkspaceUi.Progress((double)d.ProductiveHours / (double)d.ReservedHours));
            var losses = new[] { ("role_mismatch", d.RoleMismatchHours), ("coordination", d.CoordinationHours),
                ("training", d.TrainingHours), ("rework", d.ReworkHours), ("debt_hours", d.DebtHours) };
            var costs = losses.Where(x => x.Item2 > 0).OrderByDescending(x => x.Item2)
                .Select(x => $"{CapacityLabel(x.Item1)} {x.Item2:N1} h").ToList();
            if (d.Debt > 0) costs.Add($"{CapacityLabel("debt")} {d.Debt:P1}");
            if (costs.Count > 0) card.AddChild(WorkspaceUi.Text(string.Join(" · ", costs), 13, WorkspaceUi.Warn));
            var staff = WorkspaceUi.ActionButton(Loc.TrF("research_portfolio.choose_leads", title), () => {
                openLeads(d.DomainId);
            });
            staff.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            card.AddChild(staff);
        }
    }
}
