using System;
using System.Globalization;
using System.Linq;
using Godot;

internal static class TechMandateUi
{
    internal static string Format(string zh, string en, params object[] values) =>
        string.Format(U01Numbers.Culture, Loc.UiText(zh, en), values);

    private static string Money(decimal value) => string.Format(U01Numbers.Culture, Loc.Tr("ui.money"), value);

    internal static string Kind(TechProposalKind kind) => kind switch
    {
        TechProposalKind.Conservative => Loc.UiText("保守", "Conservative"),
        TechProposalKind.Balanced => Loc.UiText("均衡", "Balanced"),
        TechProposalKind.Aggressive => Loc.UiText("激进", "Aggressive"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    internal static string Metrics(TechProposalMetrics m) =>
        Format("预计总成本 {0}（{1} – {2}） · 移植 {3}", "Total {0} ({1} – {2}) · Porting {3}",
            Money(m.TotalCost), Money(m.CostLow), Money(m.CostHigh), Money(m.PortCost)) + "\n" +
        Format("工期 {0:0.#} 个月（{1:0.#} – {2:0.#}） · 覆盖 {3:P1} · 语言 {4} · 风险 {5:P1}",
            "{0:0.#} months ({1:0.#} – {2:0.#}) · Coverage {3:P1} · Languages {4} · Risk {5:P1}",
            m.Months, m.MonthsLow, m.MonthsHigh, m.Coverage, m.LanguageCount, m.Risk);

    internal static void Editor(Container parent, TechAuthorizationPolicy initial, string caption,
        Action<TechAuthorizationPolicy, Label> apply, Action invalidate = null, GameManager company = null)
    {
        parent.AddChild(WorkspaceUi.Text(Loc.UiText("预算、工期、语言数和移植费填 0 表示不限。",
            "Enter 0 for no limit on budget, months, languages or porting cost."), 13, WorkspaceUi.Muted));
        var grid = new GridContainer { Columns = 2 };
        parent.AddChild(grid);
        var error = WorkspaceUi.Text("", 13, WorkspaceUi.Warn);
        LineEdit Field(string label, string value)
        {
            var title = WorkspaceUi.Text(label, 13);
            title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            grid.AddChild(title);
            var input = new LineEdit { AccessibilityName = label, Text = value,
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            input.TextChanged += _ => { error.Text = ""; invalidate?.Invoke(); };
            grid.AddChild(input);
            return input;
        }
        var culture = U01Numbers.Culture;
        var budget = Field(Loc.UiText("总预算上限", "Budget cap"), initial.MaxBudget.ToString(culture));
        var months = Field(Loc.UiText("最长工期（月）", "Month limit"), initial.MaxMonths.ToString(culture));
        var coverage = Field(Loc.UiText("最低覆盖率 (%)", "Min. coverage (%)"), (initial.MinCoverage * 100).ToString("0.####", culture));
        var count = Field(Loc.UiText("语言数量上限", "Language limit"), initial.MaxLanguages.ToString(culture));
        var ports = Field(Loc.UiText("移植费上限", "Porting cap"), initial.MaxPortCost.ToString(culture));
        var risk = Field(Loc.UiText("最高风险 (%)", "Max. risk (%)"), (initial.MaxRisk * 100).ToString("0.####", culture));
        parent.AddChild(error);
        void SubmitPolicy(bool saveDefault)
        {
            error.AddThemeColorOverride("font_color", WorkspaceUi.Warn);
            const NumberStyles whole = NumberStyles.Integer | NumberStyles.AllowThousands;
            const NumberStyles percent = NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite;
            if (!long.TryParse(budget.Text, whole, culture, out var b) || b < 0 ||
                !int.TryParse(months.Text, whole, culture, out var t) || t < 0 ||
                !double.TryParse(coverage.Text, percent, culture, out var c) || !(c >= 0 && c <= 100) ||
                !int.TryParse(count.Text, whole, culture, out var l) || l < 0 ||
                !long.TryParse(ports.Text, whole, culture, out var p) || p < 0 ||
                !double.TryParse(risk.Text, percent, culture, out var r) || !(r >= 0 && r <= 100))
            {
                error.Text = Loc.UiText("请输入非负整数，百分比范围为 0 到 100。",
                    "Use non-negative whole numbers and percentages from 0 to 100.");
                return;
            }
            error.Text = "";
            var policy = new TechAuthorizationPolicy { MaxBudget = b, MaxMonths = t, MinCoverage = c / 100,
                MaxLanguages = l, MaxPortCost = p, MaxRisk = r / 100 };
            if (!saveDefault) { apply(policy, error); return; }
            if (TechnicalAuthorization.SetPolicy(company, policy))
            {
                error.AddThemeColorOverride("font_color", WorkspaceUi.Accent);
                error.Text = Loc.UiText("已保存为新项目的默认授权条件。", "Saved as the default for new projects.");
            }
            else error.Text = Loc.UiText("公司默认条件保存失败。", "Could not save company defaults.");
        }
        parent.AddChild(WorkspaceUi.ActionButton(caption, () => SubmitPolicy(false), primary: true));
        if (company != null)
            parent.AddChild(WorkspaceUi.ActionButton(Loc.UiText("设为公司默认", "Set as company default"), () => SubmitPolicy(true)));
    }
}

internal sealed partial class NewGameWizard
{
    private TechAuthorizationPolicy proposedPolicy;

    private void AddDirectorEntry(Container parent)
    {
        if (host is not NewGameWorkflow workflow) return;
        var session = workflow.TechnologyMandate;
        if (page == 4 && (draft.SystemIds.Count > 1 || draft.StaggeredRelease))
        {
            var release = WorkspaceUi.Card(parent);
            var toggle = new CheckBox { Text = Loc.UiText("分批发行", "Staggered release"),
                ButtonPressed = draft.StaggeredRelease };
            release.AddChild(toggle);
            release.AddChild(WorkspaceUi.Text(Loc.UiText("勾选后先发行主系统版本，其余签约系统随后发行；不勾选则同步发行。",
                "Launch on the main system first, then on the remaining signed systems. Leave unchecked for a simultaneous launch."), 13, WorkspaceUi.Muted));
            toggle.Toggled += enabled => { draft.StaggeredRelease = enabled; Changed(); };
        }
        if (!Delegating)
        {
            session.Reset();
            return;
        }
        var card = WorkspaceUi.Card(parent, WorkspaceUi.Soft);
        card.Name = "TechnologyMandate";
        var approved = session.Approved;
        WorkspaceUi.Heading(card, Loc.UiText("技术授权", "Technology mandate"),
            Loc.UiText("比较方案后，核对制作安排并批准执行。", "Compare plans, review production, then approve execution."));
        var selected = WorkspaceUi.Stack();
        card.AddChild(selected);
        if (approved != null)
        {
            selected.AddChild(WorkspaceUi.Text(TechMandateUi.Format("已采纳 · {0} · {1}", "Selected · {0} · {1}",
                TechMandateUi.Kind(approved.Kind), approved.LeaderName), 14, WorkspaceUi.Accent));
            selected.AddChild(WorkspaceUi.Text(TechMandateUi.Metrics(approved.Metrics), 13));
        }
        var direct = WorkspaceUi.Text(Loc.UiText("你负责技术决策，团队继续负责制作。重新提案将恢复技术审批。",
            "You control technology while the team manages production. Requesting proposals restores approval requirements."), 13, WorkspaceUi.Accent);
        direct.Visible = session.IsDirect;
        card.AddChild(direct);
        var takeover = WorkspaceUi.ActionButton(Loc.UiText("亲自负责技术，保留制作委托", "Take over technology only"), () =>
        {
            if (busy || finished || !session.TakeOver()) return;
            page = 3;
            ChangePage();
        });
        takeover.Visible = !session.IsDirect;
        card.AddChild(takeover);
        var editor = WorkspaceUi.Stack();
        editor.Visible = !session.IsDirect && approved == null && page == 4;
        card.AddChild(WorkspaceUi.ActionButton(Loc.UiText("授权条件与方案对比", "Terms and proposals"),
            () => editor.Visible = !editor.Visible));
        card.AddChild(editor);
        var results = WorkspaceUi.Stack();
        TechMandateUi.Editor(editor, proposedPolicy ?? approved?.Policy ?? TechnicalAuthorization.Policy(workflow.Game),
            Loc.UiText("按条件重新提案", "Request proposals"), (policy, error) =>
        {
            WorkspaceUi.Clear(results);
            if (!budgetValid) { error.Text = T("badBudget"); return; }
            proposedPolicy = policy;
            var plans = session.Propose(draft, policy);
            selected.Visible = session.Approved != null;
            direct.Visible = session.IsDirect;
            takeover.Visible = !session.IsDirect;
            if (plans.Count == 0) error.Text = Loc.UiText("当前没有可用方案。", "No proposals are available.");
            foreach (var plan in plans)
            {
                var row = WorkspaceUi.Card(results);
                WorkspaceUi.Heading(row, TechMandateUi.Kind(plan.Kind), plan.LeaderName);
                if (plan.Metrics is { } metrics) row.AddChild(WorkspaceUi.Text(TechMandateUi.Metrics(metrics), 13));
                string Language(string id) => languages.FirstOrDefault(o => o.Id == id)?.Label ?? id;
                if (!string.IsNullOrEmpty(plan.PrimaryLanguage))
                {
                    var list = plan.ReserveLanguages.Prepend(plan.PrimaryLanguage).Select(Language);
                    row.AddChild(WorkspaceUi.Text(TechMandateUi.Format("目标系统 {0} · 首选及预备语言 {1}",
                        "Systems {0} · Primary and reserves {1}", plan.TargetLanguages.Count, string.Join(" · ", list)), 13));
                }
                if (plan.Issue != null)
                {
                    row.AddChild(WorkspaceUi.Text(plan.Issue.Message, 13, WorkspaceUi.Warn));
                    continue;
                }
                var feedback = WorkspaceUi.Text("", 13, WorkspaceUi.Warn);
                row.AddChild(feedback);
                row.AddChild(WorkspaceUi.ActionButton(Loc.UiText("采纳并核对制作安排", "Apply and review production"), () =>
                {
                    if (busy || finished || !row.IsInsideTree()) return;
                    if (!budgetValid) { feedback.Text = T("badBudget"); return; }
                    if (!session.Approve(plan, draft, out var problem))
                    {
                        feedback.Text = problem?.Message ?? Loc.Tr("newgame.flow.recheck");
                        return;
                    }
                    budgetText = draft.MarketingBudget.ToString(U01Numbers.Culture);
                    page = 4;
                    ChangePage();
                }, primary: true));
            }
        }, () => WorkspaceUi.Clear(results), company: workflow.Game);
        editor.AddChild(results);
    }
}
