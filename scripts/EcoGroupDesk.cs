using Godot;
using System;
using System.Linq;

public partial class GameManager
{
    private void FillEcoGroup(VBoxContainer body)
    {
        var campaign = Industry;
        int month = GameMonth, revision = _empireRevision;
        var frame = EmpireContext();
        var accounts = IndustryGroupAccounts(0);
        var top = WorkspaceUi.Card(body);
        ExecText(top, Loc.TrF("debt.available", GovernanceCash), true);
        var links = ExecRow(top);
        ExecAction(links, Loc.Tr("eco.desk.group.manage"), () => ShowEmpireDesk());
        ExecAction(links, Loc.Tr("eco.nav.policy"), () => ShowExecutiveDesk(7));
        ExecAction(links, Loc.Tr("eco.nav.compare"), () => ShowExecutiveDesk(9));
        void Commit(Func<EmpireFrame, bool> operation, Label status)
        {
            if (_gameOver || !ProducerAvailable || !ReferenceEquals(campaign, Industry) ||
                month != GameMonth || revision != _empireRevision || !operation(EmpireContext()))
            {
                status.Text = Loc.Tr("eco.desk.stale");
                return;
            }
            _empireRevision++;
            _renderExecutivePage?.Invoke(5);
        }

        ExecText(top, Loc.Tr("eco.desk.group.found"), true);
        var choices = ExecRow(top);
        var pending = ExecText(top, "");
        var actions = ExecRow(top);
        EmpireKind? selected = null;
        var confirm = ExecAction(actions, Loc.Tr("dlg.confirm"), () =>
        {
            if (selected is EmpireKind kind) Commit(f => Empire.Found(f, kind), pending);
        });
        confirm.Name = "EcoFoundConfirm";
        ExecAction(actions, Loc.Tr("dlg.cancel"), () => { selected = null; actions.Hide(); pending.Text = ""; });
        actions.Hide();
        foreach (var kind in EmpireState.PlayerDepartments)
        {
            string title = $"{EmpireName(kind)} · ¥{15000:N0}";
            var add = ExecAction(choices, title, () => { selected = kind; pending.Text = title; actions.Show(); });
            add.Name = "EcoFound" + kind;
            add.Disabled = GovernanceCash < 15000 || frame.AcquisitionRestrictsBusiness?.Invoke(kind) == true;
            if (add.Disabled) add.TooltipText = Loc.Tr("eco.desk.group.block");
        }

        if (accounts.Count == 0) ExecText(body, Loc.Tr("eco.desk.empty"));
        foreach (var kind in Empire.Divisions.Select(d => d.Kind).Union(accounts.Select(a => a.Department)).OrderBy(k => k))
        {
            var card = WorkspaceUi.Card(body);
            ExecText(card, EmpireName(kind), true);
            foreach (var a in accounts.Where(a => a.Department == kind).OrderByDescending(a => a.Month).Take(1))
                ExecText(card, Loc.TrF("eco.desk.group.account", TargetDate(a.Month), a.Staff, $"¥{a.Revenue:N0}",
                    $"¥{a.Cost:N0}", $"¥{a.Investment:N0}", $"¥{a.Profit:N0}", a.LossMonths));
            foreach (var d in Empire.Divisions.Where(d => d.Kind == kind))
            {
                var line = ExecText(card, $"#{d.Id} · " + Loc.TrF("eco.desk.group.staff", d.Staff));
                bool delegated = Empire.IsDelegated(frame, d);
                ExecAction(ExecRow(card), Loc.Tr(delegated ? "eco.desk.group.stop" : "eco.desk.group.delegate"),
                    () => Commit(f => Empire.IsDelegated(f, d) == delegated && Empire.SetDelegation(f, d), line));
            }
        }
    }

    private void FillEcoPolicy(VBoxContainer body)
    {
        var campaign = Industry;
        var saved = GroupPolicy;
        var draft = saved;
        ExecText(body, Loc.Tr("eco.desk.policy.intro"), true);
        var section = WorkspaceUi.Card(body);
        void Toggle(string key, bool enabled, Action<bool> set)
        {
            var row = new HBoxContainer();
            section.AddChild(row);
            var toggle = new CheckButton { Name = "EcoPolicy" + key, ButtonPressed = enabled,
                TooltipText = Loc.Tr("eco.desk.policy." + key) };
            Theme.StyleToggle(toggle, WorkspaceUi.Ink);
            toggle.Toggled += value => set(value);
            row.AddChild(toggle);
            var text = WorkspaceUi.Text(toggle.TooltipText, 14);
            text.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            text.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            row.AddChild(text);
        }
        LineEdit Field(string key, object value)
        {
            ExecText(section, Loc.Tr("eco.desk.policy." + key));
            var edit = new LineEdit { Name = "EcoField" + key, Text = value?.ToString() ?? "", MaxLength = 256 };
            section.AddChild(edit);
            return edit;
        }
        Toggle("invest", saved.AutoInvest, v => draft = draft with { AutoInvest = v });
        Toggle("orders", saved.AutoAcceptOrders, v => draft = draft with { AutoAcceptOrders = v });
        Toggle("cross", saved.AllowCrossIndustry, v => draft = draft with { AllowCrossIndustry = v });
        Toggle("acquire", saved.AllowAcquisition, v => draft = draft with { AllowAcquisition = v });
        var reserve = Field("reserve", saved.CashReserve);
        var loss = Field("loss", saved.MaxLoss);
        var payback = Field("payback", saved.MaxPaybackMonths);
        section = WorkspaceUi.Card(body);
        ExecText(section, Loc.Tr("eco.desk.policy.talent"), true);
        var modes = ExecRow(section);
        var group = new ButtonGroup();
        foreach (var (id, key) in new[] { (0, "cost"), (1, "quality"), (2, "train") })
        {
            var mode = ExecAction(modes, Loc.Tr("eco.desk.policy." + key), () => draft = draft with { TalentMode = id });
            mode.ToggleMode = true;
            mode.ButtonGroup = group;
            mode.ButtonPressed = saved.TalentMode == id;
        }
        Toggle("overseas", saved.AllowOverseas, v => draft = draft with { AllowOverseas = v });
        Toggle("remote", saved.AllowRemote, v => draft = draft with { AllowRemote = v });
        var premium = Field("premium", saved.WagePremiumPct);
        var overseas = Field("limit", saved.OverseasLimit);
        section = WorkspaceUi.Card(body);
        Toggle("outsource", saved.AllowOutsource, v => draft = draft with { AllowOutsource = v });
        Toggle("core", saved.ProtectCore, v => draft = draft with { ProtectCore = v });
        var savings = Field("savings", saved.MinSavingsPct);
        var delay = Field("delay", saved.DelayMonths);
        var single = Field("single", saved.SingleLimit);
        var vendor = Field("vendor", saved.PreferredVendor);
        section = WorkspaceUi.Card(body);
        Toggle("global", saved.GlobalLanguages, v => draft = draft with { GlobalLanguages = v });
        Toggle("internal", saved.InternalFirst, v => draft = draft with { InternalFirst = v });
        Toggle("overflow", saved.OutsourceOverflow, v => draft = draft with { OutsourceOverflow = v });
        var languages = Field("languages", saved.StrategicLanguages);
        var status = ExecText(body, "");
        status.Name = "EcoPolicyStatus";
        var actions = ExecRow(body);
        ExecAction(actions, Loc.Tr("dlg.confirm"), () =>
        {
            if (_gameOver || !ProducerAvailable || !ReferenceEquals(campaign, Industry) || saved != GroupPolicy)
            {
                status.Text = Loc.Tr("eco.desk.stale");
                return;
            }
            if (!long.TryParse(reserve.Text, out long r) || !long.TryParse(loss.Text, out long l) ||
                !long.TryParse(overseas.Text, out long o) || !long.TryParse(single.Text, out long s) ||
                !int.TryParse(premium.Text, out int p) || !int.TryParse(savings.Text, out int min) ||
                !int.TryParse(payback.Text, out int max) || !int.TryParse(delay.Text, out int d))
            {
                status.Text = Loc.Tr("eco.desk.policy.invalid");
                return;
            }
            var next = draft with { CashReserve = r, MaxLoss = l, OverseasLimit = o, SingleLimit = s,
                WagePremiumPct = p, MinSavingsPct = min, MaxPaybackMonths = max, DelayMonths = d,
                PreferredVendor = vendor.Text.Trim(), StrategicLanguages = languages.Text.Trim() };
            if (!TrySetExecutivePolicy(next, out string reason)) { status.Text = Loc.Tr("eco.cost.reason." + reason); return; }
            saved = draft = GroupPolicy;
            status.Text = Loc.Tr("eco.desk.policy.saved");
        }).Name = "EcoPolicyConfirm";
        ExecAction(actions, Loc.Tr("dlg.cancel"), () => _renderExecutivePage?.Invoke(7));
    }
}
