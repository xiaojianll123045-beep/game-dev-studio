using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    private sealed record CashbookTopic(string Id, string[] Categories, bool IncomeOnly = false, string Dlc = null)
    {
        public bool Includes(ResourceManager.CashEntry entry) =>
            (!IncomeOnly || entry.Amount > 0) && Array.IndexOf(Categories, entry.Category) >= 0 &&
            (Id != "game" || entry.Category != "marketing" || !string.IsNullOrWhiteSpace(entry.Detail)) &&
            (Id != "group" || entry.ReasonKey != "cashbook.tx.share_dividend") &&
            (Id != "securities" || entry.ReasonKey != "cashbook.tx.subsidiary_dividend");
    }

    private static readonly CashbookTopic[] CashbookTopics = {
        new("game", ["release_winter", "project_marketing", "stage_planning", "marketing", "game_sales", "skin_dlc", "post_release",
            "liveops", "event_production", "ost", "collector", "deluxe"]),
        new("contracts", ["outsource", "emergency_contract"], IncomeOnly: true),
        new("software", ["software", "software_production", "software_service", "software_launch", "software_permit"]),
        new("voice", ["voice_license", "voice_production"]),
        new("publisher", ["publishing", "publishing_propose", "publishing_royalty"]),
        new("engine", ["engine", "engine_license", "engine_maintenance", "engine_eco"]),
        new("hosting", ["server", "server_hosting"]),
        new("liveops", ["liveops"]),
        new("events", ["event_production", "story", "engine_license", "award_prize", "bundle", "collab", "collector", "deluxe", "education", "mod_workshop", "movie_rights", "ost", "strategy_guide", "subscription", "textbook"]),
        new("securities", ["buy_stock", "stock", "dividend", "corporate_dividend", "ipo"]),
        new("bills", ["salary", "rent", "engine_maintenance", "loan_payment"]),
        new("records", ["record_draw"]),
        new("lottery", ["lottery_purchase", "lottery_prize"]),
        new("loan", ["loan", "loan_payment", "loan_payoff"]),
        new("franchise", ["franchise_receipts", "franchise_operations"], Dlc: FranchiseSlot),
        new("foundry", ["platform_receipts", "platform_operations"], Dlc: FoundrySlot),
        new("group", ["corporate_investment", "corporate_dividend", "corporate_recovery"], Dlc: CorporateDlcId),
    };

    private static string CashbookReason(ResourceManager.CashEntry entry)
    {
        if (!string.IsNullOrEmpty(entry.ReasonKey))
        {
            string label = Loc.Tr(entry.ReasonKey);
            if (label != entry.ReasonKey) return label;
        }
        string key = "cashbook.tx." + entry.Category;
        string category = Loc.Tr(key);
        return category != key ? category : Loc.Tr(entry.Amount < 0 ? "cashbook.other_expense" : "cashbook.other_income");
    }

    private Action AddCashbook(VBoxContainer parent, string initialTopic, string exactDetail = null)
    {
        const int pageSize = 8;
        var card = new PanelContainer { Name = "Cashbook" };
        card.AddThemeStyleboxOverride("panel", BusinessSurface(DeskPaper, 12, 10));
        parent.AddChild(card);
        var content = new VBoxContainer();
        content.AddThemeConstantOverride("separation", 7);
        card.AddChild(content);

        var toolbar = WorkspaceUi.Actions();
        content.AddChild(toolbar);
        var title = MkPLabel(Loc.Tr("cashbook.title"), 17, DeskInk);
        title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        toolbar.AddChild(title);
        var topicPicker = new OptionButton { Name = "CashbookTopic" };
        topicPicker.AddItem(Loc.Tr("cashbook.topic.all"));
        var topics = CashbookTopics.Where(topic => topic.Dlc == null || topic.Id == initialTopic ||
            DlcManager.Loaded.Any(pack => pack.Id == topic.Dlc) || _res.Cashbook.Any(entry => topic.Includes(entry) &&
                (entry.Category != "corporate_dividend" || entry.ReasonKey == "cashbook.tx.subsidiary_dividend"))).ToArray();
        foreach (var topic in topics) topicPicker.AddItem(Loc.Tr("cashbook.topic." + topic.Id));
        topicPicker.Select(Array.FindIndex(topics, topic => topic.Id == initialTopic) + 1);
        StyleBusinessPicker(topicPicker);
        toolbar.AddChild(topicPicker);
        var filter = new OptionButton { Name = "CashbookFilter" };
        foreach (string key in new[] { "all", "expense", "income" })
            filter.AddItem(Loc.Tr("cashbook.filter." + key));
        StyleBusinessPicker(filter);
        toolbar.AddChild(filter);

        var operations = WorkspaceUi.ActionButton(LiveOpsSystem.DeskTitle, _liveOpsSys.ShowDesk);
        operations.Name = "ManageLiveOps";
        content.AddChild(operations);

        var scope = WorkspaceUi.Stack(4);
        scope.Name = "CashbookTitleScope";
        scope.Visible = !string.IsNullOrWhiteSpace(exactDetail);
        content.AddChild(scope);
        var scopeTitle = WorkspaceUi.Text(Loc.TrF("cashbook.for_title", exactDetail), 15, DeskInk);
        scope.AddChild(scopeTitle);
        scope.AddChild(WorkspaceUi.Text(Loc.Tr("cashbook.title_note"), 12, DeskMuted));
        var clearScope = MkPButton(Loc.Tr("cashbook.show_activity"), 0, 28);
        clearScope.Name = "CashbookClearTitle";
        clearScope.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        BusinessButtonColors(clearScope, BusinessFieldFill, DeskInk);
        scope.AddChild(clearScope);

        var search = new LineEdit { Name = "CashbookSearch", PlaceholderText = Loc.Tr("cashbook.search"), ClearButtonEnabled = true };
        StyleBusinessInput(search);
        search.AddThemeColorOverride("clear_button_color", DeskSlate);
        search.AddThemeColorOverride("clear_button_color_pressed", DeskInk);
        content.AddChild(search);

        var summary = WorkspaceUi.Text("", 14, DeskInk);
        summary.Name = "CashbookSummary";
        content.AddChild(summary);
        var list = new VBoxContainer { Name = "CashbookRows" };
        list.AddThemeConstantOverride("separation", 3);
        content.AddChild(list);

        var navigation = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        content.AddChild(navigation);
        var newer = MkPButton(Loc.Tr("cashbook.newer"), 88, 28);
        var older = MkPButton(Loc.Tr("cashbook.older"), 88, 28);
        BusinessButtonColors(newer, BusinessFieldFill, DeskInk);
        BusinessButtonColors(older, BusinessFieldFill, DeskInk);
        newer.Name = "CashbookNewer";
        older.Name = "CashbookOlder";
        var counter = MkPLabel("", 12, DeskMuted);
        navigation.AddChild(newer);
        navigation.AddChild(counter);
        navigation.AddChild(older);
        var note = MkPLabel(Loc.TrF("cashbook.note", ResourceManager.CashbookLimit), 12, DeskMuted);
        note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        content.AddChild(note);

        bool compact = false;
        void AddRow(string day, string reason, string amount, string balance, Color ink, Color background, bool header = false)
        {
            if (compact && header) return;
            var surface = new PanelContainer();
            surface.AddThemeStyleboxOverride("panel", BusinessSurface(background, 8, 4, 4));
            list.AddChild(surface);
            if (compact)
            {
                var stack = WorkspaceUi.Stack(2);
                surface.AddChild(stack);
                stack.AddChild(WorkspaceUi.Text(reason, 14, DeskInk));
                var values = WorkspaceUi.Actions();
                stack.AddChild(values);
                values.AddChild(MkPLabel(day, 12, DeskMuted));
                values.AddChild(MkPLabel(amount, 13, ink));
                values.AddChild(MkPLabel(Loc.TrF("cashbook.balance_value", balance), 12, DeskMuted));
                return;
            }
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 8);
            surface.AddChild(row);
            var date = MkPLabel(day, 13, DeskMuted);
            date.CustomMinimumSize = new(72, 0);
            row.AddChild(date);
            var label = MkPLabel(reason, 13, DeskInk);
            label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            if (!header)
            {
                label.MouseFilter = Control.MouseFilterEnum.Pass;
                label.TooltipText = reason;
            }
            row.AddChild(label);
            foreach (var (text, color) in new[] { (amount, ink), (balance, DeskInk) })
            {
                var number = MkPLabel(text, 13, color);
                number.CustomMinimumSize = new(118, 0);
                number.HorizontalAlignment = HorizontalAlignment.Right;
                row.AddChild(number);
            }
        }

        int page = 0;
        int renderedRevision = -1;
        void Render()
        {
            renderedRevision = _res.CashbookRevision;
            var topic = topicPicker.Selected > 0 ? topics[topicPicker.Selected - 1] : null;
            operations.Visible = topic?.Id == "liveops";
            string query = search.Text.Trim();
            var entries = _res.Cashbook.Reverse().Where(entry => topic == null || topic.Includes(entry))
                .Where(entry => !scope.Visible || string.Equals(entry.Detail, exactDetail, StringComparison.Ordinal))
                .Where(entry => query.Length == 0 || (entry.Detail?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    CashbookReason(entry).Contains(query, StringComparison.OrdinalIgnoreCase)).Where(entry => filter.Selected switch
            {
                1 => entry.Amount < 0,
                2 => entry.Amount > 0,
                _ => true
            }).ToArray();
            double received = entries.Where(e => e.Amount > 0).Sum(e => (double)e.Amount);
            double spent = entries.Where(e => e.Amount < 0).Sum(e => -(double)e.Amount);
            summary.Visible = entries.Length > 0;
            summary.Text = Loc.TrF("cashbook.filtered_totals", entries.Length, received, spent, received - spent);
            int pageCount = Math.Max(1, (entries.Length + pageSize - 1) / pageSize);
            page = Math.Clamp(page, 0, pageCount - 1);
            navigation.Visible = pageCount > 1;
            newer.Disabled = page == 0;
            older.Disabled = page + 1 == pageCount;
            counter.Text = $"{page + 1} / {pageCount}";

            foreach (var child in list.GetChildren())
            {
                list.RemoveChild(child);
                child.QueueFree();
            }
            if (entries.Length == 0)
            {
                string empty = query.Length > 0 ? "cashbook.no_search_results" : scope.Visible ? "cashbook.no_title_entries" : "cashbook.empty";
                list.AddChild(WorkspaceUi.Text(Loc.Tr(empty), 14, DeskMuted));
                return;
            }
            AddRow(Loc.Tr("cashbook.day"), Loc.Tr("cashbook.reason"), Loc.Tr("cashbook.amount"), Loc.Tr("cashbook.balance"),
                DeskInk, BusinessFieldFill, header: true);
            int index = 0;
            foreach (var entry in entries.Skip(page * pageSize).Take(pageSize))
            {
                string reason = CashbookReason(entry);
                if (!string.IsNullOrWhiteSpace(entry.Detail)) reason = Loc.TrF("cashbook.detail", reason, entry.Detail);
                AddRow(Loc.TrF("cashbook.day_fmt", entry.Day), reason,
                    $"{(entry.Amount < 0 ? "−" : "+")}¥{Math.Abs(entry.Amount):N0}", $"¥{entry.Balance:N0}",
                    entry.Amount < 0 ? new Color("963e35") : DeskTeal, index++ % 2 == 0 ? new Color("f3f3eb") : DeskPaper);
            }
        }

        void ClearTitleScope()
        {
            exactDetail = null;
            scope.Hide();
            page = 0;
            Render();
        }
        list.Resized += () =>
        {
            bool narrow = list.Size.X < 550;
            if (narrow == compact) return;
            compact = narrow;
            Render();
        };
        clearScope.Pressed += ClearTitleScope;
        topicPicker.ItemSelected += _ => ClearTitleScope();
        search.TextChanged += _ => { page = 0; Render(); };
        filter.ItemSelected += _ => { page = 0; Render(); };
        newer.Pressed += () => { page--; Render(); };
        older.Pressed += () => { page++; Render(); };
        return () => { if (renderedRevision != _res.CashbookRevision) Render(); };
    }
}
