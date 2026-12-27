using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;

public partial class GameManager
{
    private sealed record CashbookTopic(string Id, string[] Categories, bool IncomeOnly = false, string Dlc = null)
    {
        public bool Includes(ResourceManager.CashEntry entry) =>
            (!IncomeOnly || entry.Amount > 0) && Array.IndexOf(Categories, entry.Category) >= 0 &&
            (Id != "game" || entry.Category != "marketing" || !string.IsNullOrWhiteSpace(entry.Detail)) &&
            (Id != "y2k" || entry.ReasonKey is "industry.crisis.audit" or "industry.crisis.claims") &&
            (Id != "group" || entry.ReasonKey != "cashbook.tx.share_dividend") &&
            (Id != "securities" || entry.ReasonKey != "cashbook.tx.subsidiary_dividend");
    }

    private static readonly CashbookTopic[] CashbookTopics = {
        new("game", ["release_winter", "project_marketing", "project_development", "stage_planning", "playtest_rework", "module_outsourcing", "marketing", "game_sales", "skin_dlc", "post_release",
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
        new("company_insurance", ["insurance_premium", "insurance_recovery", "insurance_note"]),
        new("y2k", ["maintenance"]),
        new("bills", ["salary", "rent", "heating", "air_conditioning", "electricity", "lighting_electricity", "heating_fuel", "heating_service", "engine_maintenance", "loan_payment"]),
        new("records", ["record_draw"]),
        new("lottery", ["lottery_purchase", "lottery_prize"]),
        new("loan", ["loan", "loan_payment", "loan_payoff"]),
        new("franchise", ["franchise_receipts", "franchise_operations"], Dlc: FranchiseSlot),
        new("foundry", ["platform_receipts", "platform_operations"], Dlc: FoundrySlot),
        new("group", ["corporate_investment", "corporate_dividend", "corporate_recovery"], Dlc: CorporateDlcId),
    };

    private static string CashbookReason(ResourceManager.CashEntry entry)
    {
        if (entry.Category is "insurance_premium" or "insurance_recovery" or "insurance_note") return InsuranceName(entry.Category);
        if (!string.IsNullOrEmpty(entry.ReasonKey))
        {
            string label = Loc.Tr(entry.ReasonKey);
            if (label != entry.ReasonKey) return label;
        }
        string key = "cashbook.tx." + entry.Category;
        string category = Loc.Tr(key);
        return category != key ? category : Loc.Tr(entry.Amount < 0 ? "cashbook.other_expense" : "cashbook.other_income");
    }

    private static string CashbookMitigationAccident(ResourceManager.CashEntry entry)
    {
        if (entry is not { Category: "maintenance", Amount: < 0, Detail: { } detail }) return null;
        int marker = detail.LastIndexOf("/mitigation/", StringComparison.Ordinal);
        if (marker < 0 || !int.TryParse(detail.AsSpan(marker + "/mitigation/".Length), NumberStyles.None, CultureInfo.InvariantCulture, out _)) return null;
        var accident = detail[..marker];
        return accident.Split('/') switch
        {
            ["computer", _, "failure", _] or ["campus", _, "room", _, "month", _, "fire"] => accident,
            _ => null
        };
    }

    private string CashbookDisplayReason(ResourceManager.CashEntry entry)
    {
        if (CashbookMitigationAccident(entry) is { } accident)
        {
            string label = Loc.Tr("insurance.loss.mitigation");
            return _insurance.Incidents.TryGetValue(accident, out var incident)
                ? Loc.TrF("cashbook.detail", label, InsuranceIncidentLabel(incident.Facts)) : label;
        }
        string reason = CashbookReason(entry);
        if (string.IsNullOrWhiteSpace(entry.Detail)) return reason;
        string detail = entry.Detail;
        if (entry.Category == "insurance_recovery")
        {
            int separator = detail.IndexOf(" / ", StringComparison.Ordinal);
            if (separator > 0 && _insurance.Incidents.TryGetValue(detail[(separator + 3)..], out var incident))
                return Loc.TrF("cashbook.detail", reason, InsuranceClaimLabel(detail[..separator], incident.Facts));
            // If a retired incident has no surviving record, show only the policy identifier.
            return separator > 0 && detail.StartsWith("POL-", StringComparison.Ordinal)
                ? Loc.TrF("cashbook.detail", reason, detail[..separator]) : reason;
        }
        if (entry.Category == "workplace_medical" && detail.StartsWith("studio/workplace-injury/day/", StringComparison.Ordinal))
            return Loc.TrF("cashbook.detail", reason, Loc.Tr("insurance.site.studio"));
        if ((entry.Category is "construction" or "rent") && detail.Split('/') is
            ["campus", var campus, "room", _, "month", _, "natural_disaster", "expedite" or "idle-lease"])
            return Loc.TrF("cashbook.detail", entry.Category == "construction" ? Loc.Tr("campus_build.action.accelerate") : reason,
                InsuranceLocationName("campus/" + campus));
        if (entry is { Category: "research", ReasonKey: "industry.topology.source.reverse_engineering" } &&
            detail.StartsWith("teardown/", StringComparison.Ordinal)) return reason;
        return Loc.TrF("cashbook.detail", reason, detail);
    }

    private static List<List<ResourceManager.CashEntry>> CashbookDisplayGroups(ResourceManager.CashEntry[] entries)
    {
        var rows = new List<List<ResourceManager.CashEntry>>();
        var currentRuns = new Dictionary<string, List<ResourceManager.CashEntry>>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            string accident = CashbookMitigationAccident(entry);
            // Adjacency is by business day within this accident; unrelated postings may interleave.
            if (accident == null) rows.Add([entry]);
            else if (currentRuns.TryGetValue(accident, out var run) && run[^1].Day - entry.Day == 1)
                run.Add(entry);
            else
            {
                List<ResourceManager.CashEntry> start = [entry];
                currentRuns[accident] = start;
                rows.Add(start);
            }
        }
        return rows;
    }

    private static double CashbookDisplayedAmount(ResourceManager.CashEntry entry) => entry.ExactPosting is decimal amount
        ? (double)amount : entry.Amount;

    private static string CashbookAmountText(double amount, bool cents) => amount == 0 ? "¥0" :
        $"{(amount < 0 ? "−" : "+")}¥{Math.Abs(amount).ToString(cents ? "N2" : "N0")}";

    private static string CashbookBalanceText(ResourceManager.CashEntry entry, bool cents) =>
        "¥" + (entry.ExactBalance ?? entry.Balance.ToString(cents ? "N2" : "N0"));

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
        var title = WorkspaceUi.HintText(Loc.Tr("cashbook.title"), Loc.Tr("tut.window.ledger.body"), 17, DeskInk);
        title.AutowrapMode = TextServer.AutowrapMode.Off;
        title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        toolbar.AddChild(title);
        var topicPicker = new OptionButton { Name = "CashbookTopic" };
        topicPicker.AddItem(Loc.Tr("cashbook.topic.all"));
        var topics = CashbookTopics.Where(topic => topic.Dlc == null || topic.Id == initialTopic ||
            DlcManager.Loaded.Any(pack => pack.Id == topic.Dlc) || _res.Cashbook.Any(entry => topic.Includes(entry) &&
                (entry.Category != "corporate_dividend" || entry.ReasonKey == "cashbook.tx.subsidiary_dividend"))).ToArray();
        foreach (var topic in topics) topicPicker.AddItem(topic.Id == "company_insurance" ? InsuranceName("desk") : Loc.Tr("cashbook.topic." + topic.Id));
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

        var summary = WorkspaceUi.HintText("", Loc.TrF("cashbook.note", ResourceManager.CashbookLimit), 14, DeskInk);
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
        void AddRow(string day, string reason, string amount, string balance, Color ink, Color background,
            bool header = false, bool first = false, Action showDetails = null)
        {
            if (compact && header) return;
            var surface = new PanelContainer();
            surface.AddThemeStyleboxOverride("panel", BusinessSurface(background, 8, 4, 4));
            if (first) { surface.Name = "CashbookFirstPosting"; surface.AccessibilityName = $"{day} · {reason} · {amount} · {balance}"; }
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
                if (showDetails != null) stack.AddChild(WorkspaceUi.ActionButton(Loc.Tr("newgame.ui.details"), showDetails));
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
            if (showDetails != null) row.AddChild(WorkspaceUi.ActionButton(Loc.Tr("newgame.ui.details"), showDetails));
            foreach (var (text, color) in new[] { (amount, ink), (balance, DeskInk) })
            {
                var number = header && text == balance
                    ? WorkspaceUi.HintText(text, Loc.Tr("tut.window.ledger.body"), 13, color)
                    : MkPLabel(text, 13, color);
                number.AutowrapMode = TextServer.AutowrapMode.Off;
                number.CustomMinimumSize = new(118, 0);
                number.HorizontalAlignment = HorizontalAlignment.Right;
                row.AddChild(number);
            }
        }

        int page = 0;
        int renderedRevision = -1;
        int insuranceRevision = -1;
        void Render()
        {
            renderedRevision = _res.CashbookRevision;
            insuranceRevision = _insuranceRevision;
            var topic = topicPicker.Selected > 0 ? topics[topicPicker.Selected - 1] : null;
            operations.Visible = topic?.Id == "liveops";
            string query = search.Text.Trim();
            var history = _res.Cashbook.Reverse();
            if (topic == null || topic.Id == "company_insurance")
                history = history.Concat(InsuranceLedgerMemos().Reverse()).OrderByDescending(e => e.Day);
            var entries = history.Where(entry => topic == null || topic.Includes(entry))
                .Where(entry => !scope.Visible || string.Equals(entry.Detail, exactDetail, StringComparison.Ordinal))
                .Where(entry => query.Length == 0 || (entry.Detail?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    CashbookDisplayReason(entry).Contains(query, StringComparison.OrdinalIgnoreCase)).Where(entry => filter.Selected switch
            {
                1 => entry.Amount < 0,
                2 => entry.Amount > 0,
                _ => true
            }).ToArray();
            double received = entries.Where(e => e.Amount > 0).Sum(e => (double)e.Amount);
            double spent = entries.Where(e => e.Amount < 0).Sum(e => -(double)e.Amount);
            summary.Visible = entries.Length > 0;
            summary.Text = string.Format(StoreFinanceText.CashTotals, entries.Length, received, spent, received - spent);
            var displayRows = CashbookDisplayGroups(entries);
            int pageCount = Math.Max(1, (displayRows.Count + pageSize - 1) / pageSize);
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
            foreach (var group in displayRows.Skip(page * pageSize).Take(pageSize))
            {
                var entry = group[0]; // Newest posting, so it supplies the ending balance.
                string reason = CashbookDisplayReason(entry);
                bool mitigation = CashbookMitigationAccident(entry) != null;
                bool cents = mitigation || (entry.Category is "insurance_premium" or "insurance_recovery");
                string date = group.Count == 1 ? InsuranceDay(entry.Day) : $"{InsuranceDay(group[^1].Day)} – {InsuranceDay(entry.Day)}";
                Action showDetails = group.Count == 1 ? null : () =>
                {
                    var dialog = new AcceptDialog { OkButtonText = Loc.Tr("ui.ok"), Title = reason, DialogText = string.Join("\n", group.Select(posting =>
                        $"{InsuranceDay(posting.Day)} · {CashbookAmountText(CashbookDisplayedAmount(posting), true)} · " +
                        Loc.TrF("cashbook.balance_value", CashbookBalanceText(posting, true)))) };
                    dialog.Confirmed += dialog.QueueFree;
                    dialog.Canceled += dialog.QueueFree;
                    AddChild(dialog);
                    dialog.PopupCentered();
                };
                AddRow(date, reason, CashbookAmountText(group.Sum(CashbookDisplayedAmount), cents), CashbookBalanceText(entry, cents),
                    entry.Amount < 0 ? new Color("963e35") : DeskTeal, index % 2 == 0 ? new Color("f3f3eb") : DeskPaper,
                    first: index == 0, showDetails: showDetails);
                index++;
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
        return () => { if (renderedRevision != _res.CashbookRevision || insuranceRevision != _insuranceRevision) Render(); };
    }
}
