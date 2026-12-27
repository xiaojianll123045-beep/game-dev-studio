using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

internal sealed partial class NewGameWizard : VBoxContainer
{
    private INewGameWizardHost host;
    private NewGameDraft draft;
    private ConsumerAppealDesk appeal;
    private Action close;
    private string notice, budgetText;
    private bool customName, finished, busy, budgetValid = true, designOpen, costsOpen, resourceOpen, summaryOpen;
    private int page = 1;
    internal int CurrentPage => page;
    internal event Action<int> PageChanged;
    private readonly Dictionary<string, Control> fields = new();
    private Label step, hint, pageNote, summaryValues, summaryNotes, feeValues;
    private Button back, next, detail;
    private HBoxContainer columns, stepBar;
    private readonly Label[] stepLabels = new Label[4];
    private readonly ColorRect[] stepRules = new ColorRect[4];
    private ScrollContainer scroll, side;
    private Label fieldError;
    private Label producerCash;
    private Label planBrief;
    private bool skippedMarketAndTechnology;
    private bool Delegating => host is NewGameWorkflow workflow && workflow.Leadership.Delegated;
    private VBoxContainer form, scrollBody, summary;
    private NewGameIssue issue, submitError;
    private NewGameQuote quote;
    private IReadOnlyList<NewGameSystem> systems;
    private IReadOnlyList<NewGameOption> languages, engines;
    private AdaptationEstimate estimate;
    private bool isaAvailable, pendingEstimate;
    private readonly Godot.Timer debounce = new() { OneShot = true };
    private (GameGenre Genre, GameTheme Theme)? appealInputs;
    private readonly Dictionary<string, AdaptationTargetResult> statuses = new(StringComparer.Ordinal);
    private static string T(string key, params object[] args) => NewGameWizardText.Get(key, args);
    private static string Iso(string value) => "⁨" + value + "⁩";

    internal static NewGameWizard Create(INewGameWizardHost host, Action close)
    {
        var view = new NewGameWizard { Name = "DevelopmentGameWizard", host = host, close = close,
            SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        view.draft = host.CreateDraft(out view.notice);
        view.budgetText = view.draft.MarketingBudget.ToString(U01Numbers.Culture);
        view.Build();
        return view;
    }

    private void Build()
    {
        // The enclosing workspace window owns the title and close control.
        AddChild(step = WorkspaceUi.Text("", UiTheme.Size("section")));
        step.Name = "WizardStep";
        stepBar = new HBoxContainer { Visible = false };
        stepBar.AddThemeConstantOverride("separation", 16);
        AddChild(stepBar);
        for (int i = 0; i < stepLabels.Length; i++)
        {
            var cell = WorkspaceUi.Stack(3);
            stepBar.AddChild(cell);
            cell.AddChild(stepLabels[i] = WorkspaceUi.Text("", UiTheme.Size("section")));
            cell.AddChild(stepRules[i] = new ColorRect { MouseFilter = MouseFilterEnum.Ignore, CustomMinimumSize = new(0, 2) });
        }
        columns = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        AddChild(columns);
        scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        columns.AddChild(scroll);
        scroll.AddChild(scrollBody = WorkspaceUi.Stack());
        form = WorkspaceUi.Card(scrollBody);
        if (host is NewGameWorkflow workflow) appeal = workflow.AddAppeal(scrollBody);
        side = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true, CustomMinimumSize = new(272, 0) };
        columns.AddChild(side);
        summary = WorkspaceUi.Card(side, WorkspaceUi.Soft);
        summary.AddChild(WorkspaceUi.HintText(T("estimate"), Loc.Tr("manual.first_game.purpose"), UiTheme.Size("section")));
        summary.AddChild(summaryValues = WorkspaceUi.Text(""));
        detail = WorkspaceUi.ActionButton(T("details"), () => { summaryOpen = !summaryOpen; LayoutSummary(); });
        summary.AddChild(detail);
        summary.AddChild(summaryNotes = WorkspaceUi.Text(""));
        AddChild(hint = WorkspaceUi.Text("", UiTheme.Size("body"), WorkspaceUi.Warn));
        var footer = new HBoxContainer();
        AddChild(footer);
        footer.AddChild(back = WorkspaceUi.ActionButton("", Back));
        back.Name = "WizardBack";
        pageNote = WorkspaceUi.Text("", 13, WorkspaceUi.Muted);
        pageNote.Name = "WizardTutorialHint";
        pageNote.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        pageNote.VerticalAlignment = VerticalAlignment.Center;
        footer.AddChild(pageNote);
        footer.AddChild(next = WorkspaceUi.ActionButton("", Advance, true));
        next.Name = "WizardPrimary";
        next.CustomMinimumSize = new(128, next.CustomMinimumSize.Y);
        AddChild(debounce);
        debounce.Timeout += FlushInput;
        VisibilityChanged += UpdateAppeal;
        Ready += () => { LayoutSummary(); UpdateAppeal(); next.GrabFocus(); };
        Resized += LayoutSummary;
        Render();
    }

    private void LayoutSummary()
    {
        bool narrow = Size.X < 768;
        // Six gaps precede the theme choices. Keep the full first row above the compact scroll edge.
        int gap = UiTheme.Metric("gap_card");
        if (narrow && page == 1) gap = Math.Max(0, gap - 1);
        if (form.GetThemeConstant("separation") != gap) form.AddThemeConstantOverride("separation", gap);
        var panel = (Control)summary.GetParent();
        // On narrow windows the estimate must not consume the first viewport: keep the
        // required form first and place the expandable quote after it in the same scroll.
        // Wide windows retain the side rail so the full quote remains visible beside the form.
        var parent = narrow ? (Container)scrollBody : side;
        if (panel.GetParent() != parent) panel.Reparent(parent, false);
        if (parent == scrollBody) scrollBody.MoveChild(panel, scrollBody.GetChildCount() - 1);
        panel.Visible = true;
        step.Visible = narrow;
        stepBar.Visible = !narrow;
        side.Visible = !narrow;
        detail.Visible = narrow;
        summaryNotes.Visible = !narrow || summaryOpen;
    }

    private void Render(string focus = null, bool reuseEstimate = false)
    {
        if (page != 4) skippedMarketAndTechnology = false;
        using var scope = (host as NewGameWorkflow)?.BeginPreview();
        CancelInput();
        fields.Clear();
        feeValues = null;
        producerCash = null;
        planBrief = null;
        fieldError = null;
        WorkspaceUi.Clear(form);
        displayNames.Clear();
        NewGamePreview preview = null;
        if (!reuseEstimate) preview = ReadEstimate(includeIsa: page is 2 or 3);
        int current = page;
        string Title(int n) => n switch { 1 => T("step1"), 2 => Words.Market, 3 => Words.Technology, _ => T("step3") };
        step.Text = $"{current}/4   {Title(current)}";
        for (int i = 0; i < stepLabels.Length; i++)
        {
            int number = i + 1;
            var label = stepLabels[i];
            label.Text = $"{Iso(number < current ? "✓" : number.ToString(U01Numbers.Culture))}  {Title(number)}";
            label.AddThemeColorOverride("font_color", number == current ? WorkspaceUi.Ink : WorkspaceUi.Muted);
            label.ThemeTypeVariation = number == current ? "UiHeading" : "Label";
            stepRules[i].Color = number == current ? WorkspaceUi.Accent : Colors.Transparent;
        }
        LayoutSummary();
        if (page == 1) Concept();
        else if (page == 2) Market();
        else if (page == 3) Technology();
        else Production();
        back.Text = T(page == 1 ? "cancel" : "back");
        next.Text = Delegating && page == 4 ? ProjectLeadership.Approve : T(page == 4 ? "confirm" : "next");
        pageNote.Text = GameManager.TutorialPageNote(page) + "  →  " + next.Text;
        RefreshLabels(preview);
        if (focus != null && fields.TryGetValue(focus, out var control)) control.GrabFocus();
    }

    private NewGamePreview ReadEstimate(bool includeIsa = false)
    {
        NewGamePreview preview = null;
        if (host is NewGameWorkflow workflow)
        {
            preview = workflow.Preview(draft, page, includeIsa, includeAllSystems: false);
            if (draft.RequireIsaExtensions && !preview.IsaOptimizedAvailable)
            {
                // The fallback build changes the signed quote and validation.
                draft.RequireIsaExtensions = false;
                preview = workflow.Preview(draft, page, includeIsa, includeAllSystems: false);
            }
            languages = preview.Languages;
            engines = preview.Engines;
            systems = preview.Systems;
            isaAvailable = preview.IsaOptimizedAvailable;
            estimate = preview.Estimate;
            quote = preview.Quote ?? new();
        }
        else
        {
            languages = host.Languages(draft);
            engines = host.Engines(draft);
            systems = host.Systems(draft);
            isaAvailable = (includeIsa || draft.RequireIsaExtensions) && host.IsaOptimizedBuildAvailable(draft);
            draft.RequireIsaExtensions &= isaAvailable;
            estimate = host.Estimate(draft, systems);
            quote = host.Quote(draft, estimate) ?? new();
        }
        statuses.Clear();
        if (estimate != null)
            foreach (var result in estimate.Targets) statuses[result.SystemId] = result;
        foreach (var system in systems)
            if (!statuses.ContainsKey(system.Target.SystemId))
                statuses[system.Target.SystemId] = system.Adaptation ?? ProjectAdaptationRules.Classify(
                    system.AssignedLanguageId ?? draft.LanguageId, draft.EngineId, system.Target);
        return preview;
    }

    private void CancelInput()
    {
        debounce.Stop();
        pendingEstimate = false;
    }

    private void QueueInput(bool estimateNeeded = true, double delay = .16)
    {
        submitError = null;
        fieldError?.Hide();
        pendingEstimate |= estimateNeeded;
        if (!IsInsideTree()) FlushInput();
        else debounce.Start(delay);
    }

    private void QueueSlider() => QueueInput(delay: .1);

    private void FlushInput()
    {
        if (pendingEstimate) Changed();
        else
        {
            CancelInput();
            using var scope = (host as NewGameWorkflow)?.BeginPreview();
            RefreshLabels();
        }
    }

    private void Changed()
    {
        using var scope = (host as NewGameWorkflow)?.BeginPreview();
        CancelInput();
        submitError = null;
        fieldError?.Hide();
        RefreshLabels(ReadEstimate());
    }

    private void UpdateAppeal()
    {
        if (appeal == null || !columns.IsVisibleInTree() || appealInputs == (draft.Genre, draft.Theme)) return;
        appealInputs = (draft.Genre, draft.Theme);
        appeal.Update(draft.Genre, draft.Theme, null);
    }

    private IEnumerable<string> WorkNotes(IEnumerable<AdaptationTargetResult> targets, bool detailCard = false)
    {
        var rows = targets.Where(t => t.IsaWork != null).ToArray();
        if (rows.Length == 0) yield break;
        var text = WizardIsaText.Current;
        var cores = rows.SelectMany(t => t.IsaWork.AssemblyCores.Select(c => (t.SystemId, Core: c)))
            .GroupBy(x => x.Core.IsaId, StringComparer.OrdinalIgnoreCase).ToArray();
        double api = rows.Sum(t => t.IsaWork.SystemIntegrationPersonMonths);
        double build = rows.Sum(t => t.IsaWork.IsaVerificationPersonMonths);
        if (cores.Length == 0 && api == 0 && build == 0) yield break;
        if (detailCard) yield return Loc.UiText("适配工作量（人月）", "Adaptation (person-months)");
        if (cores.Length > 0)
        {
            yield return $"{text.Cores} × {cores.Count(group => group.Any(x => !x.Core.Reused))}";
            yield return text.Reuse;
            foreach (var group in cores)
            {
                var owner = group.First().Core.OwnerSystemId;
                var names = group.Select(x => x.SystemId).Prepend(owner).Where(id => !string.IsNullOrEmpty(id))
                    .Distinct().Select(id => DisplayName("OS", id));
                yield return $"{DisplayName("ISA", group.Key)} · {group.Sum(x => x.Core.PersonMonths):N2} · {string.Join(" / ", names)}";
            }
        }
        yield return $"{text.Api} · {api:N2}   {text.Build} · {build:N2}";
    }

    private void RefreshLabels(NewGamePreview preview = null)
    {
        UpdateAppeal();
        var technology = TechIssue();
        string Value(string s) => string.IsNullOrWhiteSpace(s) ? T("pending") : Iso(s);
        summaryValues.Text = T("metrics", Value(technology == null ? quote.Duration : null),
            Value(technology == null && budgetValid ? quote.Cost : null), Value(technology == null ? quote.Quality : null));
        var notes = new List<string>();
        if (page >= 2)
        {
            var ids = draft.SystemIds.ToHashSet();
            var selected = systems.Where(s => ids.Contains(s.Target.SystemId)).ToArray();
            var valid = selected.Where(s => statuses[s.Target.SystemId].CanSelect && string.IsNullOrEmpty(s.LockedReason)).ToArray();
            notes.Add(T("techSummary", Iso(LanguageLabel()), Iso(EngineLabel()), selected.Length));
            if (draft.ReserveLanguageIds.Count > 0)
                notes.Add(Loc.UiText("预备语言", "Reserves") + " · " + string.Join(", ", draft.ReserveLanguageIds.Select(id => Iso(LanguageName(id)))));
            summaryValues.TooltipText = string.Join("\n", selected.Select(s => s.Label + " → " + LanguageName(s.AssignedLanguageId)));
            foreach (var group in valid.Where(s => !string.IsNullOrEmpty(s.AssignedLanguageId)).GroupBy(s => s.AssignedLanguageId))
                notes.Add($"{Iso(LanguageName(group.Key))} × {group.Count()}");
            if (host is NewGameWorkflow owner)
            {
                var snapshot = owner.PreviewAudienceMarket();
                IEnumerable<TechMarketTarget> Markets(NewGameSystem system)
                {
                    string id = system.Target.SystemId;
                    var isas = statuses[id].TargetIsaIds;
                    if (isas.Count > 0) return isas.Select(isa => new TechMarketTarget(SystemId: id, IsaId: isa));
                    if (draft.TargetIsasBySystem.TryGetValue(id, out var chosen))
                        return chosen.Select(isa => new TechMarketTarget(SystemId: id, IsaId: isa));
                    return [new TechMarketTarget(SystemId: id)];
                }
                var reach = snapshot.Coverage(valid.SelectMany(Markets));
                notes.Add(Loc.UiText("活跃设备覆盖", "Active devices reached") + $" · {reach.CoveredUnits:N0} ({Loc.Tr("ui.market_share")} {Share(reach.Share)})");
                notes.Add(Words.WeightedAudience + $" · {reach.EffectiveUnits:N0}");
            }
            if (technology != null) notes.Add(technology.Message);
            else
            {
                var rewrites = valid.Where(s => statuses[s.Target.SystemId].Status == AdaptationStatus.Rewrite).ToArray();
                if (rewrites.Length == 0) notes.Add(Loc.Tr(ProjectAdaptationRules.LowMigrationKey));
                else
                {
                    notes.Add(Loc.UiText("重写风险 · 目标数", "Rewrite risk · targets") + $" {rewrites.Length}");
                    foreach (var s in rewrites.Take(3))
                        notes.Add(draft.RewriteIds.Contains(s.Target.SystemId) ? Loc.TrF(ProjectAdaptationRules.IndependentRewriteKey, Iso(s.Label)) : T("rewriteSummary", Iso(s.Label)));
                }
                if (estimate != null) notes.Add(Loc.UiText("适配工作量（人月）", "Adaptation (person-months)") +
                    $" · {estimate.LowMigrationPersonMonths + estimate.SequentialRewritePersonMonths + estimate.IndependentRewritePersonMonths:N1}");
                if (estimate != null) notes.AddRange(WorkNotes(estimate.Targets));
            }
        }
        else summaryValues.TooltipText = "";
        if (page == 4)
        {
            var payment = T("payment", Value(quote.Upfront), Value(quote.Funds));
            notes.Add(payment);
            var note = skippedMarketAndTechnology && Delegating
                ? Loc.UiText("团队沿用现有市场与技术方案，请核对费用。", "The team will use the current market and technology choices. Check the costs.")
                : GameManager.TutorialPageNote(page);
            pageNote.Text = note + "  ·  " + payment.Replace("\n", "  ·  ") + "  →  " + next.Text;
        }
        summaryNotes.Text = string.Join("\n", notes);
        if (producerCash != null)
        {
            producerCash.Text = budgetValid ? (host as NewGameWorkflow)?.CashForecast ?? "" : "";
            producerCash.Visible = producerCash.Text.Length > 0;
        }
        if (feeValues != null) feeValues.Text = T("fees", Value(quote.DevelopmentCost), Value(budgetValid ? quote.MarketingCost : null));
        issue = submitError ?? (page switch {
            1 when string.IsNullOrWhiteSpace(draft.Name) => new("name", T("needName")),
            1 when !draft.Design.IsComplete => new("design", draft.Design.StatusText),
            3 => technology,
            4 when !budgetValid => new("budget", T("badBudget")),
            4 when !draft.Resources.IsComplete => new("resources", draft.Resources.StatusText),
            _ => null
        }) ?? (preview != null ? preview.Issue : host.Validate(draft, page));
        hint.Text = issue?.Message ?? notice ?? "";
        hint.Visible = hint.Text.Length > 0;
    }

    private void Advance()
    {
        if (busy || finished) return;
        using ((host as NewGameWorkflow)?.BeginPreview())
        {
            // Draft values are written synchronously. Flush pending work into this single live check.
            var displayed = quote;
            CancelInput();
            submitError = null;
            fieldError?.Hide();
            var preview = ReadEstimate();
            RefreshLabels(preview);
            if (issue != null) { RevealIssue(); return; }
            if (page < 4)
            {
                if (page == 1 && Delegating && TechIssue() == null && host.Validate(draft, 3) == null)
                {
                    skippedMarketAndTechnology = true;
                    page = 4;
                }
                else page++;
                ChangePage();
                return;
            }
            if (Delegating && host is NewGameWorkflow owner && planBrief != null)
            {
                string latest = owner.Leadership.Brief(owner.SuggestedTeam(draft));
                if (planBrief.Text != latest)
                {
                    planBrief.Text = latest;
                    hint.Text = Loc.Tr("career.roster_changed");
                    hint.Show();
                    return;
                }
            }
            if (displayed.Upfront != quote.Upfront || displayed.Cost != quote.Cost || displayed.Duration != quote.Duration)
            {
                hint.Text = Loc.Tr("newgame.flow.recheck");
                hint.Show();
                return;
            }
        }
        busy = true;
        next.Text = T("processing");
        try
        {
            submitError = host.Submit(draft);
            if (submitError == null) { finished = true; close(); return; }
            Render();
            RevealIssue();
        }
        finally { busy = false; }
    }

    private void RevealIssue()
    {
        if (page == 4 && issue.Field is "systems" or "engine" or "language" or "isaExtensions" or "middleware")
        {
            page = 3;
            Render();
            PageChanged?.Invoke(page);
        }
        if (page == 3 && issue?.Field == "systems")
        {
            OpenTargets();
            return;
        }
        if (issue == null) return;
        if (page == 3 && issue.Field is "isaExtensions" or "middleware" && !optionsOpen)
        { optionsOpen = true; Render(); }
        if (page == 3 && issue?.Field is "engine" or "language")
        {
            if (fields.TryGetValue(issue.Field, out var target)) target.GrabFocus();
            scroll.ScrollVertical = 0;
            return;
        }
        if (issue.Field is "design" or "ip" && !designOpen) { designOpen = true; Render(); }
        if (issue.Field == "resources" && !resourceOpen) { resourceOpen = true; Render(); }
        if (fields.TryGetValue(issue.Field, out var c))
        {
            var anchor = c.GetParent() is SpinBox spin ? (Control)spin : c;
            if (anchor.GetParent() is HFlowContainer flow) anchor = flow;
            var parent = anchor.GetParent();
            if (fieldError == null) fieldError = WorkspaceUi.Text("", UiTheme.Size("body"), WorkspaceUi.Warn);
            if (fieldError.GetParent() == null) parent.AddChild(fieldError);
            else if (fieldError.GetParent() != parent) fieldError.Reparent(parent, false);
            parent.MoveChild(fieldError, Math.Min(anchor.GetIndex() + 1, parent.GetChildCount() - 1));
            fieldError.Text = issue.Message;
            fieldError.Show();
            c.GrabFocus();
        }
    }

    private void ChangePage(bool reuseEstimate = false)
    {
        submitError = null;
        Render(reuseEstimate: reuseEstimate);
        scroll.ScrollVertical = 0;
        next.GrabFocus();
        PageChanged?.Invoke(page);
    }

    private void Back()
    {
        if (busy || finished) return;
        if (page == 1) { finished = true; close(); }
        else { page--; ChangePage(); }
    }

    public override void _UnhandledKeyInput(InputEvent ev)
    {
        if (!IsVisibleInTree() || !ev.IsActionPressed("ui_cancel") ||
            GetViewport().GuiGetFocusOwner() is not Control owner || !IsAncestorOf(owner)) return;
        GetViewport().SetInputAsHandled();
        Back();
    }
}
