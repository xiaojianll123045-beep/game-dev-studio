using Godot;
using System;
using System.Linq;

internal sealed partial class NewGameWizard
{
    private void SetPrimaryLanguage(string id)
    {
        draft.ReserveLanguageIds.RemoveAll(x => x == id);
        inspectedLanguage = draft.LanguageId = id;
        if (id != "ASM" && draft.EngineId == WizardTechnology.DirectAssemblyId) draft.EngineId = null;
        RefreshTechnology(null);
    }

    private Button PrimaryButton(NewGameOption option)
    {
        bool current = draft.LanguageId == option.Id;
        var button = WorkspaceUi.ActionButton(current ? L("★ 当前首选", "★ Primary") : L("设为首选", "Set primary"), () =>
        {
            SetPrimaryLanguage(option.Id);
        }, true);
        button.Disabled = current || option.Reason != null;
        button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        return button;
    }

    private void SetReserve(string id, bool on)
    {
        if (on && id != draft.LanguageId && !draft.ReserveLanguageIds.Contains(id)) draft.ReserveLanguageIds.Add(id);
        if (!on) draft.ReserveLanguageIds.RemoveAll(x => x == id);
        inspectedLanguage = id;
        RefreshTechnology(null);
    }

    private static string SupportLabel(NewGameSupport status) => status switch
    {
        NewGameSupport.Full => Words.Full, NewGameSupport.Partial => Words.Partial,
        NewGameSupport.Unsupported => Words.Unsupported, _ => T("needSystem")
    };

    private static string CoverageLine(NewGameLanguageCoverageRow row)
    {
        string value = SupportLabel(row.Status);
        if (row.Status != NewGameSupport.NoTargets)
        {
            string share = row.CoveragePercent is double fraction ? Share(fraction) : "—";
            value += $" · {Words.Potential} {row.CoveredUnits:N0} ({share}) · {Words.Signable} {row.SignableUnits:N0}";
        }
        if (row.Efficiency is double efficiency) value += $" · {Words.Efficiency} ×{efficiency:0.##}";
        if (row.CanCompleteWithReserves) value += " · " + Words.Complete;
        if (!string.IsNullOrEmpty(row.LockReason)) value += "\n🔒 " + PublicText(row.LockReason);
        return value;
    }

    private void AddSystemLanguages(VBoxContainer body, string systemId)
    {
        var rows = host.ReadSystemLanguages(draft, systemId);
        if (rows.Count == 0) return;
        body.AddChild(WorkspaceUi.Text(T("language"), 17, WorkspaceUi.Accent));
        foreach (var row in rows.OrderByDescending(x => x.SignableUnits).ThenByDescending(x => x.CoveredUnits))
        {
            var option = row.Language;
            string isa = string.Join(" / ", row.SupportedIsaIds.Select(id => DisplayName("ISA", id)));
            string text = $"{Iso(option.Label)} · {SupportLabel(row.Status)}\nISA · {(isa.Length == 0 ? "—" : isa)}" +
                $"\n{Words.Potential} {row.CoveredUnits:N0} · {Words.Signable} {row.SignableUnits:N0}";
            body.AddChild(WorkspaceUi.Text(text, 14));
            if (!string.IsNullOrEmpty(row.Reason)) body.AddChild(WorkspaceUi.Text(PublicText(row.Reason), 13, WorkspaceUi.Warn));
            if (!string.IsNullOrEmpty(row.LockReason)) body.AddChild(WorkspaceUi.Text("🔒 " + PublicText(row.LockReason), 13, WorkspaceUi.Warn));
            var actions = WorkspaceUi.Actions(); body.AddChild(actions);
            var primary = PrimaryButton(option); primary.Name = "MarketPrimary_" + option.Id;
            primary.AutowrapMode = TextServer.AutowrapMode.Off; actions.AddChild(primary);
            bool chosen = draft.ReserveLanguageIds.Contains(option.Id);
            var reserve = new CheckBox { Name = "MarketReserve_" + option.Id, Text = L("预备语言", "Reserve language"),
                Disabled = option.Id == draft.LanguageId || option.Reason != null && !chosen, ButtonPressed = chosen };
            actions.AddChild(reserve); reserve.Toggled += on => SetReserve(option.Id, on);
        }
    }

    private void AddCoverage(NewGameLanguageCoverage coverage)
    {
        if (draft.SystemIds.Count == 0) return;
        var summaryLine = WorkspaceUi.Text($"{Words.Signable} · {coverage.CoveredUnits:N0} / {coverage.SelectedUnits:N0} · {Loc.Tr("world_dir.unit.active_devices")}\n{Words.DeviceScope}", 14, WorkspaceUi.Accent);
        summaryLine.Name = "SelectedCoverage"; languagePanel.AddChild(summaryLine);
        if (coverage.UncoveredSystems.Count == 0) return;
        var pane = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true, CustomMinimumSize = new(0, 130) };
        languagePanel.AddChild(pane);
        var body = WorkspaceUi.Stack(4); pane.AddChild(body);
        var missing = WorkspaceUi.ActionButton($"{Words.Uncovered} · {coverage.UncoveredSystems.Count}   ·   {Words.Edit} →", OpenTargets);
        missing.Name = "UncoveredSystems"; missing.AutowrapMode = TextServer.AutowrapMode.WordSmart; body.AddChild(missing);
        foreach (var rec in coverage.Recommendations)
        {
            string duration = rec.ExtraMonths is double months
                ? Loc.TrF("blueprint.months", months.ToString("+0.##;-0.##;0", U01Numbers.Culture))
                : PublicText(rec.EstimateReason);
            string targets = string.Join(" / ", rec.SystemIds.Select(id => DisplayName("OS", id)));
            string caption = $"{Words.Adopt} · {Iso(rec.Language.Label)}  +{rec.AddedUnits:N0} {Loc.Tr("world_dir.unit.active_devices")} · {duration}\n{targets}";
            var adopt = WorkspaceUi.ActionButton(caption, () => SetReserve(rec.Language.Id, true));
            adopt.Name = "AdoptReserve_" + rec.Language.Id; adopt.TooltipText = caption;
            adopt.AutowrapMode = TextServer.AutowrapMode.WordSmart; body.AddChild(adopt);
        }
        foreach (var target in coverage.UncoveredSystems)
            body.AddChild(WorkspaceUi.Text(Iso(target.Label) + " · " + PublicText(target.Reason), 13, WorkspaceUi.Warn));
    }
}
