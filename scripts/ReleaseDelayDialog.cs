using System;
using Godot;

public partial class GameManager
{
    internal void OpenReleaseDelayDialog(GameProject project, Action refresh)
    {
        if (!_devMgr.CanDelayRelease(project)) return;
        var window = MakeWorkspaceWindow(Loc.Tr("proj.delay_title"), new(680, 510), new(400, 290));
        var content = WorkspaceUi.Stack();
        AddScroll(window).AddChild(content);
        content.AddChild(ReleaseCatalogue.Title(project, 18));
        content.AddChild(WorkspaceUi.Text(Loc.Tr("proj.delay_trust_warn")));
        content.AddChild(WorkspaceUi.Text(Loc.Tr("proj.delay_duration")));
        var duration = new SpinBox { Name = "DelayMonths", MinValue = 1, MaxValue = 6, Step = 1, Value = 1 };
        StyleBusinessNumber(duration);
        content.AddChild(duration);
        var reason = new OptionButton { Name = "DelayReason" };
        StyleBusinessPicker(reason);
        for (int i = 0; i < GameDevManager.DelayReasons.Length; i++) reason.AddItem(Loc.Tr(GameDevManager.DelayReasons[i]), i);
        reason.Select(0);
        content.AddChild(reason);
        var preview = WorkspaceUi.Text("");
        content.AddChild(preview);
        var comparison = WorkspaceUi.Text("");
        content.AddChild(comparison);
        var buttons = WorkspaceUi.Actions();
        content.AddChild(buttons);
        var confirm = WorkspaceUi.ActionButton(Loc.Tr("proj.btn_delay_confirm"), () =>
        {
            if (!_devMgr.DelayRelease(project, (int)duration.Value, reason.GetSelectedId())) return;
            CloseManagementPanel(window);
            refresh?.Invoke();
        }, primary: true, caution: true);
        buttons.AddChild(confirm);
        void Update()
        {
            var quote = _devMgr.PreviewReleaseDelay(project, (int)duration.Value, reason.GetSelectedId());
            confirm.Disabled = quote.BlockedReason != null;
            comparison.Text = confirm.Disabled ? "" :
                BusinessText("本月 · ", "Now · ") + ReleaseWindowText(GameMonth, project.Genre) + "\n" +
                BusinessText("延期 · ", "Delayed · ") + ReleaseWindowText(quote.ReleaseMonth, project.Genre);
            preview.Text = quote.BlockedReason ?? CommissionDate(quote.ReleaseMonth) +
                $" · {Loc.Tr("desk.trust")} −{quote.TrustLoss:0.#} · {Loc.Tr("dev.marketing")} {quote.MarketingHype:0.#} · {Loc.Tr("development.forecast.title")} {quote.MarketExpectation:0.#} · {Loc.Tr("ui.score")} {quote.PromisedScore:0.#}";
        }
        duration.ValueChanged += _ => Update();
        reason.ItemSelected += _ => Update();
        Update();
        buttons.AddChild(WorkspaceUi.ActionButton(Loc.Tr("ui.cancel"), () => CloseManagementPanel(window)));
    }
}
