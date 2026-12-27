using Godot;
using System;
using System.Linq;
using System.Collections.Generic;

public partial class DevMenu
{
    private static string U03Text(string key) => Loc.Tr("r2.u03." + key);
    private static string U03Money(double value) => $"¥{value:N0}";
    private static string U03Months(int value) => $"{value} {Loc.Tr("ui.month_unit")}";
    private string U03End(int month) => U03Text("until") + " · " + Loc.TrF("industry.date", _gm.CalendarYearAt(month), month % 12 + 1);

    private static Button U03Link(Container body, string name, string text, Action action)
    {
        var button = WorkspaceUi.ActionButton(text, action);
        button.Name = "U03" + name;
        body.AddChild(button);
        return button;
    }

    private void U03Page(string guideKey, string title, Action back, Action<VBoxContainer> draw)
    {
        ShowPage("U03Operations", guideKey);
        _pageHost.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        U03Link(_content, "Back", Loc.Tr("ui.back"), back);
        var body = WorkspaceUi.Card(_content);
        WorkspaceUi.Heading(body, title);
        draw(body);
        _pageHost.ScrollVertical = 0;
    }

    private static OptionButton U03Pick(Container parent, IEnumerable<string> labels, Action update = null)
    {
        var picker = new OptionButton { FitToLongestItem = false, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        GameManager.StyleBusinessPicker(picker);
        foreach (var label in labels) picker.AddItem(label);
        picker.Disabled = picker.ItemCount == 0;
        picker.ItemSelected += _ => update?.Invoke();
        parent.AddChild(picker);
        return picker;
    }

    // The callback retains the quote that was displayed. Expired quotes refresh without charging.
    private sealed record U03Quote(string Details, string Reason, Func<bool> Confirm);
    private static Action U03Offer(Container body, Func<U03Quote> preview, Action refresh, string action = null)
    {
        var detail = WorkspaceUi.Text("");
        body.AddChild(detail);
        U03Quote quote = null;
        var button = U03Link(body, "Confirm", action ?? Loc.Tr("ui.confirm"), () => {
            if (quote?.Reason != null || quote?.Confirm == null) return;
            quote.Confirm();
            refresh();
        });
        void Update()
        {
            quote = preview();
            detail.Text = string.Join("\n", new[] { quote.Details, quote.Reason }.Where(s => !string.IsNullOrEmpty(s)));
            button.Disabled = quote.Reason != null || quote.Confirm == null;
        }
        Update();
        return Update;
    }

    private void U03EngineLinks(GameEngine engine)
    {
        U03Link(_content, "Clients", U03Text("clients"), () => U03Clients(engine));
        U03Link(_content, "Versions", U03Text("versions"), () => U03Versions(engine));
    }

    private AIStudio[] U03Studios() => _gm.GetNode<CompetitorAI>("CompetitorAI").Studios.Where(s => s.IsOperating)
        .OrderBy(s => s.Name, StringComparer.CurrentCulture).ToArray();

    private void U03Clients(GameEngine engine, string selected = null)
    {
        U03Page("engine_clients", engine.Name + " · " + U03Text("clients"), RenderEngineBiz, body => {
            var studios = U03Studios();
            Action update = null;
            var picker = U03Pick(body, studios.Select(s => s.Name), () => update?.Invoke());
            if (studios.Length > 0) picker.Selected = Math.Max(0, Array.FindIndex(studios, s => s.Name == selected));
            AIStudio Buyer() => studios.ElementAtOrDefault(picker.Selected);
            void Refresh() => U03Clients(engine, Buyer()?.Name);
            var eligibility = WorkspaceUi.Text("");
            body.AddChild(eligibility);
            bool lift = false;
            var refusal = U03Link(body, "Refusal", "", () => { _gm.TrySetEngineRefusal(engine, Buyer(), !lift); Refresh(); });
            WorkspaceUi.Heading(body, Loc.Tr("eng.Subscription"));
            var price = new SpinBox { MinValue = 1, MaxValue = int.MaxValue, Step = 1, Value = Math.Max(1, engine.SubscriptionPrice) };
            body.AddChild(price);
            Action seatUpdate = null;
            var unit = U03Pick(body, new[] { U03Text("seat"), Loc.Tr("server.monthly_cost") }, () => seatUpdate?.Invoke());
            unit.Selected = engine.BizModel == EngineBizModel.Subscription && !engine.LicensePerSeat ? 1 : 0;
            seatUpdate = U03Offer(body, () => {
                bool perSeat = unit.Selected == 0;
                int seats = perSeat ? Math.Max(1, Buyer()?.EmployeeCount ?? 1) : 1;
                float rate = (float)price.Value;
                var q = _gm.PreviewSeatSubscription(engine, seats, rate);
                return new($"{U03Money(rate)} × {seats} = {U03Money(q.Monthly)} / {Loc.Tr("ui.month_unit")}", q.Reason, () => {
                    if (!_gm.TrySetSeatSubscription(engine, rate)) return false;
                    engine.LicensePerSeat = perSeat;
                    return true;
                });
            }, Refresh);
            update = () => {
                var q = _gm.PreviewEngineRefusal(engine, Buyer());
                lift = q.Product != null && _gm.Pressure.Restrictions.Any(r => r.Product.ProductId == q.Product.ProductId && r.Product.OwnerId == q.Product.OwnerId && r.TargetId == q.Target.CompanyId && r.Measure.Action == PressureAction.Refuse);
                refusal.Text = Loc.Tr(lift ? "interface.window.restore" : "evt.salary_refuse");
                refusal.Disabled = !lift && q.Block != PressureBlock.None;
                string facts = q.Target == null ? "" : $"{U03Text("using")} {(q.Target.UsesProduct ? "✓" : "—")}   ·   {U03Text("loss")} {(q.Target.LostShareToProduct ? "✓" : "—")}";
                eligibility.Text = refusal.Disabled ? facts + "\n" + Loc.Tr("world_economy.pressure." + q.Block) : facts;
                seatUpdate();
            };
            price.ValueChanged += _ => seatUpdate();
            update();
        });
    }

    private string U03System(string id) => TechHistoryCatalog.Current.FindSystem(id) is {} s ? Loc.Tr(s.NameKey) : _gm.OsProjects.FindProduct(id)?.Name ?? id;

    private void U03Versions(GameEngine engine)
    {
        void Refresh() => U03Versions(engine);
        U03Page("engine_versions", engine.Name + " · " + U03Text("versions"), RenderEngineBiz, body => {
            foreach (var prior in engine.PriorVersions)
                body.AddChild(WorkspaceUi.Text(prior.VersionTag + " · " + EngineAssignments(prior.Technical)));
            var tech = engine.TechnicalRelease;
            body.AddChild(WorkspaceUi.Text($"{engine.VersionTag} · {EngineImplementation(tech?.LanguageId)}\n{EngineAssignments(tech)}"));
            EngineExportForm(body, engine, Refresh);
            WorkspaceUi.Heading(body, Loc.Tr("software.line.stop_maintenance"));
            U03Offer(body, () => {
                var q = _gm.PreviewEngineRetirement(engine);
                return new($"{U03End(q.SupportEnds ?? engine.SupportEndsMonth ?? _gm.GameMonth)} · −{U03Money(q.MonthlySavings)} / {Loc.Tr("ui.month_unit")}", q.Reason, () => _gm.PreviewEngineRetirement(engine) == q && _gm.TryRetireEngine(engine));
            }, Refresh);
        });
    }

    private void U03Ports(Container body, GameProject source, Action refresh)
    {
        var teams = _teamMgr.Teams.OrderByDescending(_devMgr.CanTakeProject).ToArray();
        var preferred = PreferredSystemPortTeam(source);
        if (_devMgr.PreviewGameSystemPorts(source, preferred ?? teams.FirstOrDefault()).Count == 0) return;
        var section = WorkspaceUi.Card(body);
        WorkspaceUi.Heading(section, U03Text("export"), Loc.Tr("newgame.ui.team"));
        var crew = U03Pick(section, teams.Select(t => t.Name));
        if (preferred != null) crew.Selected = Array.IndexOf(teams, preferred);
        var quotes = WorkspaceUi.Stack();
        section.AddChild(quotes);
        GameDevManager.GameSystemPortPreview prior = null;
        void Draw()
        {
            WorkspaceUi.Clear(quotes);
            var team = teams.ElementAtOrDefault(crew.Selected);
            var options = _devMgr.PreviewGameSystemPorts(source, team).ToArray();
            if (options.Length == 0) { quotes.AddChild(WorkspaceUi.Text(Loc.Tr("fix.f06.port_unavailable"))); return; }
            Action update = null;
            var picker = U03Pick(quotes, options.Select(SystemPortLabel), () => update?.Invoke());
            picker.Select(Math.Max(0, Array.FindIndex(options, q => SamePortTarget(q, prior))));
            update = U03Offer(quotes, () => {
                var q = options[picker.Selected];
                prior = q;
                return new(Loc.TrF("development.project.followup_quote", q.Fee, q.Months) + " · " + Loc.TrF("automation.cost", q.Engineering?.LaborCost ?? 0),
                    q.BlockedReason, () => ConfirmSystemPort(source, q, team) != null);
            }, refresh);
        }
        crew.ItemSelected += _ => Draw();
        Draw();
    }
}
