#if DEBUG
using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class RailProbe : Node
{
    public override async void _Ready()
    {
        var tree = GetTree();
        try
        {
            if (!SteamManager.QaIsolationActive || SteamManager.Initialized)
                throw new InvalidOperationException("RailProbe requires the isolated Debug profile (GDT_QA_NO_STEAM=1).");

            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = 1;
            Loc.Init();
            GlobalSettings.NewGame = GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.WindowGuidesEnabled = false;
            GlobalSettings.ReportPopupsEnabled = GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            GlobalSettings.CustomSavePath = "";
            StudioSaveLibrary.ActivePath = null;

            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.SetIndustryReplaySeed(701);
            game.Founder.HasCreated = true;
            game.Paused = true;
            const int year = 1980;
            game.SetCareerOpening(year, "NA", WorldOpening.For(year).Area("NA").StandardCash);
            await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            tree.Root.AddChild(game);
            tree.CurrentScene = game;
            await game.RunRailProbe();
            GD.Print($"RAIL_PROBE_PASS year={year} month={game.GameMonth}");
            tree.Quit(0);
        }
        catch (Exception ex)
        {
            GD.PrintErr("RAIL_PROBE_FAIL " + ex);
            tree.Quit(1);
        }
    }
}

public partial class GameManager
{
    internal async Task RunRailProbe()
    {
        const string prefix = "Rail QA ";
        static void Check(bool ok, string detail)
        {
            if (!ok) throw new InvalidOperationException(detail);
        }
        async Task Frames(int count = 3)
        {
            for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        async Task Until(Func<bool> condition, string detail, ulong timeoutMs = 3000)
        {
            ulong start = Time.GetTicksMsec();
            while (!condition() && Time.GetTicksMsec() - start < timeoutMs) await Frames(1);
            Check(condition(), detail);
        }

        await Until(() => Alive(_desktopShell) && Alive(_studioMessages) && Alive(_inboxButton) && CanUseDeskWindows,
            "Real desktop did not open", 30000);
        Check(!IndustryHeadless && CampaignStartYear == 1980 && GameMonth == 0, "Wrong opening or UI mode");
        SetStudioClockPaused(true);
        CloseAll();
        await Frames(12);
        if (_tutorialOfferOpen) AnswerTutorialOffer(false);
        await Frames(4);
        Check(!_uiLayer.HasNode("StudioDesk"), "Legacy HUD is still present");
        // Keep the real UI and its timers running. Control the event expiry tick explicitly for the stale-click case.
        SetProcess(false);

        T Require<T>(Node root, string name) where T : Control => root.FindChild(name, true, false) as T
            ?? throw new InvalidOperationException("Missing desktop control " + name);
        var decisions = Require<ScrollContainer>(_studioMessages, "DecisionScroll");
        var news = Require<ScrollContainer>(_studioMessages, "NewsScroll");
        var decisionRows = Require<VBoxContainer>(decisions, "DecisionRows");
        var newsRows = Require<VBoxContainer>(news, "NewsRows");
        var pending = Require<Label>(_studioMessages, "DecisionPending");
        Check(decisions != news && decisions.GetGlobalRect().End.X <= news.GetGlobalRect().Position.X,
            "Decision and news scrolls must be distinct and arranged left to right in English");

        var viewport = GetViewport();
        Vector2 pointer = Vector2.Zero;
        void Move(Vector2 point)
        {
            viewport.PushInput(new InputEventMouseMotion { Position = point, GlobalPosition = point, Relative = point - pointer }, true);
            pointer = point;
        }
        static Vector2 Center(Control control) => control.GetGlobalTransformWithCanvas() * (control.Size / 2);
        async Task Click(Button button, MouseButton mouse = MouseButton.Left)
        {
            Check(button.IsVisibleInTree() && !button.Disabled, "Unavailable button " + button.AccessibilityName + button.Text);
            for (Node node = button.GetParent(); node != null; node = node.GetParent())
                if (node is ScrollContainer scroll) scroll.EnsureControlVisible(button);
            await Frames();
            Vector2 point = Center(button);
            Move(point);
            await Until(() => { Move(Center(button)); return viewport.GuiGetHoveredControl() == button; },
                $"Button hit test failed for {button.AccessibilityName}{button.Text} at {point}, hit={viewport.GuiGetHoveredControl()?.GetPath()}");
            point = Center(button);
            foreach (bool down in new[] { true, false })
            {
                var mask = down ? (mouse == MouseButton.Right ? MouseButtonMask.Right : MouseButtonMask.Left) : 0;
                viewport.PushInput(new InputEventMouseButton { ButtonIndex = mouse, ButtonMask = mask, Pressed = down,
                    Position = point, GlobalPosition = point }, true);
            }
            await Frames();
        }
        async Task LeaveRail()
        {
            viewport.GuiGetFocusOwner()?.ReleaseFocus();
            Move(new Vector2(16, 16));
            await Until(() => _desktopShell.GetNodeOrNull<Panel>("RailPreview")?.IsVisibleInTree() != true, "Preview did not close");
        }
        static Button[] Cards(VBoxContainer rows) => rows.GetChildren().OfType<Button>()
            .Where(b => b.IsVisibleInTree() && b.AccessibilityName?.StartsWith(prefix, StringComparison.Ordinal) == true).ToArray();
        static bool Named(Button button, string title) => button.AccessibilityName.Contains(prefix + title, StringComparison.Ordinal);
        static Button Card(VBoxContainer rows, string title) => Cards(rows).Single(b => Named(b, title));
        static bool HasCard(VBoxContainer rows, string title) => Cards(rows).Any(b => Named(b, title));
        static bool InOrder(VBoxContainer rows, params string[] expected)
        {
            var cards = Cards(rows);
            return cards.Length == expected.Length && cards.Zip(expected, Named).All(match => match);
        }

        StudioEvent Decision(string id, Action apply, Func<bool> valid = null)
        {
            string key = "rail-qa-decision-" + id;
            QueueStudioEvent(key, valid, prefix + id, "Decision detail for " + id, DeskTeal, StudioOption("Apply " + id, apply));
            return _studioEvents.Single(item => item.Key == key);
        }
        StudioEvent Report(string id, string subtype)
        {
            var item = new StudioEvent(prefix + id, "Report detail for " + id, DeskTeal, [], "rail-qa-report-" + id, null)
            { ReportType = "insurance", ReportSubtype = subtype, FactMonth = GameMonth };
            EnqueueStudioEvent(item);
            Check(_studioEvents.Contains(item), "Report was not queued: " + id);
            return item;
        }

        await LeaveRail();
        int olderApplied = 0, newerApplied = 0, staleApplied = 0;
        var older = Decision("Decision A", () => olderApplied++);
        var paid = Report("Report A", "paid");
        var newer = Decision("Decision B", () => newerApplied++);
        var denied = Report("Report B", "denied");
        await Frames(5);
        GD.Print($"rows D={string.Join(",",decisionRows.GetChildren().OfType<Button>().Select(b=>b.AccessibilityName))}, N={string.Join(",",newsRows.GetChildren().OfType<Button>().Select(b=>b.AccessibilityName))} visible={_studioMessages.IsVisibleInTree()} dirty={_studioMessagesDirty}");
        await Until(() => InOrder(decisionRows, "Decision B", "Decision A") && InOrder(newsRows, "Report B", "Report A"),
            "Mixed events must be routed to the correct columns, newest first");
        Check(_studioMessageButtons.TryGetValue(newer, out var mapped) && mapped == Card(decisionRows, "Decision B"),
            "Decision-to-button mapping for the tutorial is stale");
        Check(Card(newsRows, "Report A").AccessibilityDescription.Contains(Loc.Tr("rail.finance")) &&
              Card(newsRows, "Report A").AccessibilityDescription.Contains(Loc.Tr("rail.good")) &&
              Card(newsRows, "Report B").AccessibilityDescription.Contains(Loc.Tr("rail.finance")) &&
              Card(newsRows, "Report B").AccessibilityDescription.Contains(Loc.Tr("rail.bad")),
            "Insurance labels must distinguish paid from denied");
        GD.Print("RAIL_PROBE_MAP split=ok newestFirst=ok financeGoodBad=ok");

        var held = Card(decisionRows, "Decision B");
        Move(Center(held));
        Check(viewport.GuiGetHoveredControl() == held, "Hover did not reach the decision card");
        await Until(() => _desktopShell.GetNodeOrNull<Panel>("RailPreview")?.IsVisibleInTree() == true, "Hover did not open preview");
        var preview = _desktopShell.GetNode<Panel>("RailPreview");
        Check(preview.FindChildren("*", "Label", true, false).OfType<Label>().Any(label => label.Text.Contains(prefix + "Decision B")),
            "Preview did not show the hovered event");
        var heldRect = held.GetGlobalRect();
        bool valid = true;
        var stale = Decision("Decision C", () => staleApplied++, () => valid);
        var payable = Report("Report C", "payable");
        await Until(() => pending.IsVisibleInTree() && pending.Text == Loc.TrF("rail.new", 1) &&
            InOrder(newsRows, "Report C", "Report B", "Report A"), "Hover must buffer only the decision column");
        Check(InOrder(decisionRows, "Decision B", "Decision A") && held == Card(decisionRows, "Decision B") &&
            heldRect == held.GetGlobalRect(), "Hovered card moved or was replaced");
        Move(Center(preview));
        var hovered = viewport.GuiGetHoveredControl();
        Check(hovered != null && (hovered == preview || preview.IsAncestorOf(hovered)), "Hover did not reach the preview");
        await ToSignal(GetTree().CreateTimer(.35, ignoreTimeScale: true), SceneTreeTimer.SignalName.Timeout);
        Check(Alive(preview) && preview.IsVisibleInTree() && pending.IsVisibleInTree() && !HasCard(decisionRows, "Decision C"),
            "Moving from card to preview must retain the freeze");
        await LeaveRail();
        await Until(() => !pending.IsVisibleInTree() && InOrder(decisionRows, "Decision C", "Decision B", "Decision A"),
            "Leaving the preview must flush the buffer in newest-first order");
        GD.Print("RAIL_PROBE_FREEZE card=ok preview=ok independent=ok thaw=ok");

        valid = false;
        await Click(Card(decisionRows, "Decision C"));
        Check(_openStudioEvent == null && staleApplied == 0, "Stale card opened or applied after its validity changed");
        ExpireStudioEvents();
        await LeaveRail();
        await Until(() => InOrder(decisionRows, "Decision B", "Decision A"), "Expired decision remained on the rail");
        Check(!_studioEvents.Contains(stale) && !_studioMessageButtons.ContainsKey(stale), "Expired decision was not cleared");

        await Click(Card(decisionRows, "Decision B"));
        Check(_openStudioEvent == newer && Alive(_studioEventDetail) && newerApplied == 0 && olderApplied == 0,
            "Decision clicked through to the wrong event or applied prematurely");
        var option = _studioEventDetail.FindChildren("*", "Button", true, false).OfType<Button>().Single(b => b.Text == "Apply Decision B");
        await Frames(6);
        await Click(option);
        await LeaveRail();
        await Until(() => InOrder(decisionRows, "Decision A"), "Resolved decision remained on the rail");
        Check(newerApplied == 1 && olderApplied == 0 && _studioEvents.Contains(older) && !_studioEvents.Contains(newer),
            "Decision did not apply exactly once or removed a different event");

        await Click(Card(newsRows, "Report C"), MouseButton.Right);
        await LeaveRail();
        await Until(() => InOrder(newsRows, "Report B", "Report A"), "Single right-click read did not clear the report");
        Check(_openStudioEvent == null && !_studioEvents.Contains(payable), "Single read unexpectedly opened or retained the report");
        await Click(Card(newsRows, "Report B"));
        Check(_openStudioEvent == denied && Alive(_studioEventDetail), "News card did not open the corresponding report");
        await Frames(6);
        await Click(Require<Button>(_studioEventDetail, "AcknowledgeReport"));
        await LeaveRail();
        await Until(() => InOrder(newsRows, "Report A"), "Acknowledged report remained on the rail");
        Check(!_studioEvents.Contains(denied) && _studioEvents.Contains(paid), "Report acknowledgement cleared the wrong event");

        Check(MarkStudioReportsRead() >= 1, "Bulk read reported no changes");
        await Until(() => InOrder(newsRows) && InOrder(decisionRows, "Decision A"), "Bulk read must leave decisions intact");
        Check(!_studioEvents.Contains(paid) && _studioEvents.Contains(older) && olderApplied == 0 && GameMonth == 0,
            "Unexpected inbox or clock state after bulk read");
        GD.Print("RAIL_PROBE_ACTIONS invalid=ok decision=ok news=ok singleRead=ok bulkRead=ok");

        await Click(Require<Button>(_studioMessages, "RailHistory"));
        var history = Require<Control>(_uiLayer, "RailHistoryWindow");
        var archived = history.FindChildren("Summary", "Button", true, false).OfType<Button>()
            .Select(button => button.AccessibilityName).ToArray();
        foreach (var item in new[] { paid, denied, payable, newer, stale })
            Check(archived.Any(title => title?.Contains(item.ShortTitle, StringComparison.Ordinal) == true),
                "History is missing " + item.ShortTitle);
        Check(!archived.Any(title => title?.Contains(older.ShortTitle, StringComparison.Ordinal) == true),
            "History includes a pending decision");
        GD.Print("RAIL_PROBE_HISTORY read=ok resolved=ok expired=ok");
    }
}
#endif
