using System;
using System.Linq;
using Godot;

public partial class DevMenu
{
    private Team PreferredSystemPortTeam(GameProject source) => _teamMgr.PickDefaultTeam(DefaultTeamWorkKind.Port,
        _gm.Automation, team => _devMgr.CanTakeProject(team) &&
            _devMgr.PreviewGameSystemPorts(source, team).Any(quote => quote.BlockedReason == null));

    private string SystemPortLabel(GameDevManager.GameSystemPortPreview row)
    {
        if (string.IsNullOrEmpty(row.IsaId)) return row.Label;
        var isa = NewGameWizard.PublicText(_gm.WizardInstructionSetName(row.IsaId));
        return row.Label + (row.Major > 0 ? $" · v{row.Major}" : "") + " · " + isa;
    }

    private static bool SamePortTarget(GameDevManager.GameSystemPortPreview a, GameDevManager.GameSystemPortPreview b) =>
        b != null && a.SystemId == b.SystemId && a.Major == b.Major && a.IsaId == b.IsaId;

    private GameProject ConfirmSystemPort(GameProject source, GameDevManager.GameSystemPortPreview shown, Team team)
    {
        var current = _devMgr.PreviewGameSystemPorts(source, team).FirstOrDefault(q => SamePortTarget(q, shown));
        if (current == null || current.BlockedReason != null || current.Fee != shown.Fee || current.Months != shown.Months ||
            current.Engineering?.LaborCost != shown.Engineering?.LaborCost) return null;
        return _devMgr.CreateGameSystemPort(source, shown.SystemId, shown.Major, shown.IsaId, team);
    }

    private void U01Ports(Container card, GameProject source, Action refresh)
    {
        if (source.WizardPlan == null || _teamMgr.Teams.Count == 0) return;
        var crew = new OptionButton();
        var teams = _teamMgr.Teams.ToArray();
        foreach (var team in teams) crew.AddItem(team.Name);
        var preferred = PreferredSystemPortTeam(source);
        int selected = preferred == null ? Array.FindIndex(teams, _devMgr.CanTakeProject) : Array.IndexOf(teams, preferred);
        crew.Select(Math.Max(0, selected));
        var target = new OptionButton { FitToLongestItem = false };
        var terms = WorkspaceUi.Text("");
        GameDevManager.GameSystemPortPreview[] quotes = [];
        var start = WorkspaceUi.ActionButton(Loc.Tr("development.post.start"), () => {
            if (target.Selected >= 0 && ConfirmSystemPort(source, quotes[target.Selected], teams[crew.Selected]) is {} project)
            { Close(); _gm.OpenProjectWorkspace(project); }
            else refresh();
        });
        void Preview()
        {
            var q = target.Selected >= 0 ? quotes[target.Selected] : null;
            start.Disabled = q == null || q.BlockedReason != null;
            terms.Text = q == null ? Loc.Tr("fix.f06.port_unavailable") : q.Platform.Name() + " · " +
                Loc.TrF("development.project.followup_quote", q.Fee, q.Months) + (q.Engineering is {} e ? $" · {e.PersonMonths:0.#} {Loc.Tr("r2.u01.person_months")} · ¥{e.LaborCost:N0}" : "") + " " + q.BlockedReason;
        }
        void Update()
        {
            var prior = quotes.ElementAtOrDefault(target.Selected);
            quotes = _devMgr.PreviewGameSystemPorts(source, teams[crew.Selected]).ToArray();
            target.Clear();
            foreach (var q in quotes) target.AddItem(SystemPortLabel(q));
            if (quotes.Length > 0) target.Select(Math.Max(0, Array.FindIndex(quotes, q => SamePortTarget(q, prior))));
            Preview();
        }
        target.Name = "U01SystemPort";
        terms.Name = "U01SystemPortTerms";
        card.AddChild(WorkspaceUi.Text(Loc.Tr("industry.tab.os")));
        foreach (var node in new Control[] { crew, target, terms, start }) card.AddChild(node);
        crew.ItemSelected += _ => Update();
        target.ItemSelected += _ => Preview();
        Update();
    }
}
