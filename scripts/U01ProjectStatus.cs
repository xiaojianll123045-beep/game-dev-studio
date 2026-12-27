using System.Linq;
using Godot;

public partial class GameDevPopup
{
    private void U01ProjectStatus(GameProject project)
    {
        if (project.QAWorksheet != null && !project.F06QAFixesScheduled)
        {
            foreach (var team in _teamMgr.Teams)
            {
                var quote = _devMgr.PreviewQAFixes(project, team);
                var button = WorkspaceUi.ActionButton($"{Loc.Tr("debt.task_fix_bugs")} · {team.Name} · {quote.Remaining} · ≈{quote.EstimatedMonthlyFixes:0.#}/{Loc.Tr("devmenu.months_unit")}", () => {
                    _devMgr.ScheduleQAFixes(project, team);
                    RenderStep3_Status();
                });
                button.Name = "U01Fix" + team.DesktopId;
                button.Disabled = quote.BlockedReason != null;
                button.TooltipText = quote.BlockedReason ?? "";
                button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                _content.AddChild(button);
                if (quote.BlockedReason != null) _content.AddChild(WorkspaceUi.Text(quote.BlockedReason));
            }
        }
        if (GameManager.F05NeedsCertification(project.PlatformTarget, GameManager.PlayerTechCompany))
        {
            var quote = _devMgr.PreviewF05Certification(project);
            var cert = quote.Certificate;
            bool current = cert != null && project.F05Certificate is {} prior && prior.Build == cert.Build && prior.Model == cert.Model && prior.Routes.SequenceEqual(cert.Routes);
            string routes = cert == null ? "" : string.Join(" · ", cert.Routes.Select(r => GameManager.U01RegionName(r.Region) + (string.IsNullOrEmpty(r.Publisher) ? "" : $" ({r.Publisher} {r.Fee:P0})")));
            var button = WorkspaceUi.ActionButton(Loc.TrF(current ? "industry.os.certified" : "industry.os.certify", project.Name, 0), () => {
                _devMgr.SubmitF05Certification(project, quote);
                RenderStep3_Status();
            });
            button.Name = "U01Certify";
            button.Disabled = current || quote.DisabledReason != null;
            _content.AddChild(button);
            _content.AddChild(WorkspaceUi.Text(quote.DisabledReason ?? routes));
        }
        if (!GameDevManager.IsMarketEdition(project)) return;
        var month = new SpinBox { MinValue = 0, MaxValue = 24, Value = 0, Prefix = "+", Suffix = Loc.Tr("devmenu.months_unit") };
        var summary = WorkspaceUi.Text("");
        void Update()
        {
            int date = _gm.GameMonth + (int)month.Value;
            summary.Text = _gm.ReleaseWindowText(date, project.Genre);
        }
        _content.AddChild(WorkspaceUi.Text(Loc.Tr("development.forecast.title")));
        month.Name = "U01Calendar";
        _content.AddChild(month);
        _content.AddChild(summary);
        month.ValueChanged += _ => Update();
        Update();
        // The host already has a production/release guide; keep it and offer a separate trade help link.
        var tradeHelp = WorkspaceUi.Actions();
        _content.AddChild(tradeHelp);
        _gm.RegisterDistributionGuide(tradeHelp, project);
        _gm.U01Trade(_content, project, RenderStep3_Status);
    }
}
