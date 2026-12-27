#if DEBUG
using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

public partial class UnitUiProbe
{
    private const string CountryCoverageFlag = "--country-coverage";
    private const string ResearchPrefix = "dm.ui.";
    private const int CoverageMonth = 12;
    private PopupMenu coveragePopup;

    private async Task CheckCountryCoverage()
    {
        Need(game.GameMonth == 0, "research fixture starts from a fresh career");
        GD.Print("UNIT_UI_SCOPE country-coverage authorized research reports and country filters; no simulated month close");
        int originalMonth = game.GameMonth;
        game.GameMonth = CoverageMonth;
        try
        {
            await CheckCoverageCase("USA sample with CAN gap", () => MultiCountryEvidence("qa-us-only", false));
            await CheckCoverageCase("USA and CAN samples without country estimates", () => MultiCountryEvidence("qa-both", true));
            await CheckCoverageCase("fully covered USA zero with interval and prior-year comparison", SingleCountryZero);
            await CheckCoverageCase("ungranted and revoked research reports stay hidden", RestrictedCoverage);
        }
        finally
        {
            await CloseWindows();
            game.GameMonth = originalMonth;
        }
        GD.Print($"UNIT_UI_COUNTRY_RESULT checks={checks}/4 failures={failures.Count} [{string.Join(" | ", failures)}]");
        GetTree().Quit(failures.Count == 0 && checks == 4 ? 0 : 1);
    }

    private Task CheckCoverageCase(string name, Func<Task> test) => Check(name, async () =>
    {
        await ResetCoverageDesk();
        try { await test(); }
        finally { await ResetCoverageDesk(); }
    });

    private async Task ResetCoverageDesk()
    {
        if (PopupOpen(coveragePopup)) await PressPopup(coveragePopup, Key.Escape);
        coveragePopup = null;
        var focus = GetViewport().GuiGetFocusOwner();
        if (GodotObject.IsInstanceValid(focus)) focus.ReleaseFocus();
        await CloseWindows();
        await Settle();
        Need(!game.FindChildren("DmResearch", "", true, false).OfType<Control>().Any(CoverageControlAlive),
            "fixture reset must close all former research desks");
    }

    private async Task MultiCountryEvidence(string key, bool bothCovered)
    {
        using var fixture = new CountryEvidenceFixture(game, key, ["USA", "CAN"], bothCovered ? ["USA", "CAN"] : ["USA"], 61, 23);
        var desk = await OpenEvidence(fixture);
        var card = await ExpandEvidence(desk, fixture);
        AssertNumbers(card, fixture);
        await SelectResearchOption(desk, "Dm_region", EconomicRegionCatalog.Label("NA"));
        foreach (string country in new[] { "USA", "CAN", "USA" })
        {
            await SelectResearchOption(desk, "Dm_country", country);
            card = EvidenceCard(desk, fixture);
            string coverageKey = country == "USA" || bothCovered ? "coverage" : "gaps";
            string title = $"{country} · {ResearchText("unknown")} · {ResearchText(coverageKey)}  {country}";
            Need(Labels(card).First().Text == title, $"{country}: title names only local coverage or gap and marks estimate unknown");
            Need(HasField(card, "confidence", ResearchText("unknown")), $"{country}: aggregate confidence is suppressed");
            card = await ExpandEvidence(desk, fixture);
            Need(Labels(card).Count(label => label.Text == title) >= 2, $"{country}: expanded details repeat the local coverage status");
            Need(HasField(card, "region", "CAN, USA"), $"{country}: details retain the original two-country report scope");
            AssertNoNumbers(card, fixture);
            await Capture($"country-{key}-{country.ToLowerInvariant()}");
        }
        await SelectResearchOption(desk, "Dm_region", ResearchText("global"));
        Need(Find<OptionButton>(desk, "Dm_country").Selected == 0, "switching back to the global region clears the country filter");
        AssertNumbers(await ExpandEvidence(desk, fixture), fixture);
    }

    private async Task SingleCountryZero()
    {
        using var fixture = new CountryEvidenceFixture(game, "qa-usa-zero", ["USA"], ["USA"], 0, 41);
        var desk = await OpenEvidence(fixture);
        await SelectResearchOption(desk, "Dm_region", EconomicRegionCatalog.Label("NA"));
        await SelectResearchOption(desk, "Dm_country", "USA");
        var card = await ExpandEvidence(desk, fixture);
        Need(fixture.Current.Estimate == 0 && fixture.Current.Lower.HasValue && fixture.Current.Upper > 0,
            "the real sampler published a zero estimate with a nonempty interval");
        AssertNumbers(card, fixture);
        Need(HasField(card, "confidence", ResearchText("strong")) && HasField(card, "region", "USA"),
            "the valid zero retains representative confidence and its single-country scope");
        await Capture("country-usa-valid-zero");
        await SelectResearchOption(desk, "Dm_country", "CAN");
        Need(!EvidenceCards(desk, fixture).Any() && Labels(desk).Any(l => l.Text == $"CAN · {ResearchText("unknown")}"),
            "switching to Canada removes the USA-only card and shows local unknown");
        AssertNoNumbers(desk, fixture);
        await SelectResearchOption(desk, "Dm_country", "USA");
        AssertNumbers(await ExpandEvidence(desk, fixture), fixture);
    }

    private async Task RestrictedCoverage()
    {
        using var fixture = new CountryEvidenceFixture(game, "qa-private", ["USA"], ["USA"], 37, 16, grant: false);
        var desk = await OpenCoverageDesk();
        await ResearchButton(desk, "Dm_filters");
        await SelectResearchOption(desk, "Dm_region", EconomicRegionCatalog.Label("NA"));
        foreach (var country in new[] { "USA", "CAN" })
        {
            await SelectResearchOption(desk, "Dm_country", country);
            AssertNoAccess(desk, fixture);
        }
        fixture.Grant();
        await ResearchButton(desk, "Dm_refresh");
        await SelectResearchOption(desk, "Dm_source", fixture.Key);
        await SelectResearchOption(desk, "Dm_country", "USA");
        AssertNumbers(await ExpandEvidence(desk, fixture), fixture);
        fixture.Revoke();
        await ResearchButton(desk, "Dm_refresh");
        AssertNoAccess(desk, fixture);
        await Capture("country-usa-revoked");
    }

    private async Task<Control> OpenEvidence(CountryEvidenceFixture fixture)
    {
        Need(fixture.Readable(), $"authorization gate returned both real reports for {fixture.Key}");
        var desk = await OpenCoverageDesk();
        await ResearchButton(desk, "Dm_filters");
        await SelectResearchOption(desk, "Dm_source", fixture.Key);
        return desk;
    }

    private Task<Control> OpenCoverageDesk() => OpenResearchDesk(async () =>
    {
        await CoverageClick(() => FindCoverageControl<Button>(game, "DesktopStart"), "DesktopStart", resetScroll: false);
    });

    private async Task ResearchButton(Node root, string name)
    {
        await CoverageClick(() => FindCoverageControl<Button>(root, name), name, resetScroll: name != "Dm_evidence");
    }

    private Task SelectResearchOption(Node desk, string name, string item) =>
        SelectResearchOption(() => desk, name, item);

    private async Task SelectResearchOption(Func<Node> locateRoot, string name, string item)
    {
        OptionButton Locate() => FindCoverageControl<OptionButton>(locateRoot(), name);
        var picker = Locate();
        if (picker.Selected == ResearchItemIndex(picker, item)) return;
        int previous = picker.Selected;
        ulong clickedId = await CoverageClick(Locate, name, resetScroll: true, routeMouseRelease: true);
        picker = Locate();
        Need(picker.GetInstanceId() == clickedId && picker.Selected == previous,
            $"{name}: window-dispatched click preserves the live selector and its original selection ({previous})");
        coveragePopup = picker.GetPopup();
        Need(PopupOpen(coveragePopup), $"{name}: window-dispatched click opens the popup before keyboard confirmation");
        int index = ResearchItemIndex(picker, item);
        await ReachResearchItem(coveragePopup, name, item, index);
        await PressPopup(coveragePopup, Key.Enter);
        await Presented();
        var selected = Locate();
        int selectedIndex = ResearchItemIndex(selected, item);
        GD.Print($"UNIT_UI_RESEARCH_SELECTION selector={name} expected={item} selected={selected.Selected} expectedIndex={selectedIndex}");
        Need(selected.Selected == selectedIndex, $"redrawn {name} retains {item} after viewport input");
    }

    private async Task ReachResearchItem(PopupMenu popup, string name, string item, int target)
    {
        int count = popup.ItemCount;
        Need(target >= 0 && target < count && popup.GetItemText(target) == item &&
            !popup.IsItemDisabled(target) && !popup.IsItemSeparator(target),
            $"{name}: popup contains an enabled {item} at index {target}");
        int initial = popup.GetFocusedItem();
        var initialBounds = new Rect2I(popup.Position, popup.Size);
        bool tryWrap = true;
        int steps = 0;
        while (PopupOpen(popup) && popup.GetFocusedItem() != target && steps <= count)
        {
            int current = popup.GetFocusedItem();
            int distance = target - current;
            Key direct = distance > 0 ? Key.Down : Key.Up;
            bool wrap = tryWrap && current >= 0 && Math.Abs(distance) > count / 2;
            Key key = wrap ? (direct == Key.Down ? Key.Up : Key.Down) : direct;
            await PressPopup(popup, key);
            steps++;
            if (!PopupOpen(popup)) break;
            int next = popup.GetFocusedItem();
            if (steps == 1 || next == current || Math.Abs(next - current) > 1)
                GD.Print($"UNIT_UI_RESEARCH_NAV_KEY selector={name} window={popup.GetWindowId()} key={key} from={current} to={next}");
            if (next < 0 && current < 0 && key == Key.Down)
            {
                await PressPopup(popup, Key.Up);
                steps++;
                if (!PopupOpen(popup)) break;
                next = popup.GetFocusedItem();
            }
            if (next == current && wrap) tryWrap = false;
            else if (next == current) break;
        }
        bool open = PopupOpen(popup);
        int focused = open ? popup.GetFocusedItem() : -1;
        string focusedItem = focused >= 0 && focused < count ? popup.GetItemText(focused) : "<none>";
        GD.Print($"UNIT_UI_RESEARCH_NAV selector={name} item={item} index={target} count={count} " +
            $"initialFocus={initial} finalFocus={focused} finalItem={focusedItem} bounds={initialBounds} " +
            $"popupOpen={open} steps={steps}");
        Need(open && focused == target, $"{name} highlights {item}: stopped on {focusedItem} ({focused}), popupOpen={open}");
    }

    private static int ResearchItemIndex(OptionButton picker, string item) =>
        Enumerable.Range(0, picker.ItemCount).Single(i => picker.GetItemText(i) == item);

    private static bool CoverageControlAlive(Control control) => GodotObject.IsInstanceValid(control) &&
        control.IsInsideTree() && !control.IsQueuedForDeletion() && control.IsVisibleInTree();

    private static T FindCoverageControl<T>(Node root, string name) where T : Control =>
        root.FindChildren(name, "", true, false).OfType<T>().Single(CoverageControlAlive);

    private void TraceResearchPicker(OptionButton picker, string name, ulong clickedId, string phase)
    {
        var focus = GetViewport().GuiGetFocusOwner();
        string focusPath = GodotObject.IsInstanceValid(focus) && focus.IsInsideTree() ? focus.GetPath().ToString() : "<none>";
        if (!CoverageControlAlive(picker))
        {
            GD.Print($"UNIT_UI_PICKER_INPUT target={name} id={clickedId} phase={phase} picker=gone focus={focusPath}");
            return;
        }
        var popup = picker.GetPopup();
        string popupState = PopupOpen(popup)
            ? $"open window={popup.GetWindowId()} position={popup.Position} focusedItem={popup.GetFocusedItem()}" : "closed";
        GD.Print($"UNIT_UI_PICKER_INPUT target={name} id={picker.GetInstanceId()} clickedId={clickedId} phase={phase} " +
            $"selected={picker.Selected} focus={focusPath} popup={popupState}");
    }

    private async Task<ulong> CoverageClick(Func<Control> locate, string name, bool resetScroll, bool routeMouseRelease = false)
    {
        var target = locate();
        if (resetScroll && name != "DesktopStart")
        {
            var scroll = Ancestor<ScrollContainer>(target);
            scroll.ScrollHorizontal = 0;
            scroll.ScrollVertical = 0;
            await Presented();
        }
        if (name != "DesktopStart")
        {
            target = locate();
            Ancestor<ScrollContainer>(target).EnsureControlVisible(target);
        }
        await Settle();
        target = locate();
        var bounds = Box(target);
        var visible = VisibleArea(target);
        Need(CoverageControlAlive(target) && visible.Size.X >= 12 && visible.Size.Y >= 12,
            $"UNIT_UI_LAYOUT_CLIPPED target={name} bounds={bounds} visible={visible}");
        var hits = new System.Collections.Generic.List<string>();
        foreach (float vertical in new[] { .5f, .25f, .75f })
        foreach (float horizontal in new[] { .5f, .25f, .75f, .1f, .9f })
        {
            var point = visible.Position + visible.Size * new Vector2(horizontal, vertical);
            using var motion = new InputEventMouseMotion { Position = point, GlobalPosition = point };
            GetViewport().PushInput(motion, true);
            await Frames(1);
            if (locate() != target || Box(target) != bounds)
                throw new InvalidOperationException($"UNIT_UI_CONTROL_MOVED target={name} before click; probe observation is stale");
            var hovered = GetViewport().GuiGetHoveredControl();
            string hit = hovered?.GetPath().ToString() ?? "<none>";
            hits.Add($"{point}={hit}");
            if (hovered != target && (hovered == null || !target.IsAncestorOf(hovered))) continue;
            ulong clickedId = target.GetInstanceId();
            int delivered = 0;
            void Observe(InputEvent input)
            {
                if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true }) delivered++;
            }
            target.GuiInput += Observe;
            try
            {
                if (target is OptionButton picker)
                {
                    TraceResearchPicker(picker, name, clickedId, "before-down");
                    DispatchResearchMouseEdge(point, down: true, windowDispatch: routeMouseRelease);
                    try
                    {
                        await Frames(1);
                        TraceResearchPicker(picker, name, clickedId, "after-down");
                    }
                    finally
                    {
                        ReleaseResearchMouse(picker, name, point, routeMouseRelease);
                    }
                    await Frames(1);
                    TraceResearchPicker(picker, name, clickedId, "after-release");
                }
                else
                {
                    PushMouseButton(point, true);
                    PushMouseButton(point, false);
                }
            }
            finally
            {
                if (GodotObject.IsInstanceValid(target)) target.GuiInput -= Observe;
            }
            await Presented();
            if (target is OptionButton)
                TraceResearchPicker(locate() as OptionButton, name, clickedId, "after-presented");
            GD.Print($"UNIT_UI_RESEARCH_CLICK target={name} point={point} hit={hit} delivered={delivered}");
            Need(delivered == 1, $"verified pointer target {name} received {delivered} presses");
            return clickedId;
        }
        throw new InvalidOperationException($"UNIT_UI_LAYOUT_OBSTRUCTED target={name} bounds={bounds} visible={visible} hits={string.Join(" | ", hits)}");
    }

    private static string ResearchText(string key) => Loc.Tr(ResearchPrefix + key);
    private static bool HasField(Node root, string key, string value) => HasText(root, ResearchText(key) + "  " + value);

    private static PanelContainer[] EvidenceCards(Node desk, CountryEvidenceFixture fixture) =>
        desk.FindChildren("Dm_evidence", "Button", true, false).OfType<Button>()
            .Where(button => button.IsVisibleInTree() && !button.IsQueuedForDeletion())
            .Select(button => Ancestor<PanelContainer>(button)).Where(card => HasText(card, fixture.Key)).ToArray();

    private static PanelContainer EvidenceCard(Node desk, CountryEvidenceFixture fixture) => EvidenceCards(desk, fixture).Single();

    private async Task<PanelContainer> ExpandEvidence(Node desk, CountryEvidenceFixture fixture)
    {
        await CoverageClick(() => FindCoverageControl<Button>(EvidenceCard(desk, fixture), "Dm_evidence"),
            "Dm_evidence", resetScroll: false);
        return EvidenceCard(desk, fixture);
    }

    private static string Percent(double? value) => value.HasValue ? value.Value.ToString("P1") : throw new InvalidOperationException("Missing numeric fixture value");
    private static string Interval(DmSurveyReportView report) => $"{Percent(report.Lower)} – {Percent(report.Upper)}";

    private static void AssertNumbers(PanelContainer card, CountryEvidenceFixture fixture)
    {
        string current = Percent(fixture.Current.Estimate);
        string prior = Percent(fixture.Prior.Estimate);
        string finding = Loc.Tr(fixture.Current.Finding);
        Need(Labels(card).First().Text == $"{finding} · {current}", "report headline displays its authorized estimate including numeric zero");
        Need(HasField(card, "interval", Interval(fixture.Current)) && HasField(card, "access", ResearchText("authorized")),
            "expanded authorized report displays the precise interval and access state");
        Need(Labels(card).Any(label => label.Text.StartsWith(ResearchText("change") + "  ", StringComparison.Ordinal) &&
            label.Text.EndsWith($"{prior} · → · {current}", StringComparison.Ordinal)),
            "the comparable prior-year report reaches the actual comparison row");
    }

    private static void AssertNoNumbers(Node root, CountryEvidenceFixture fixture)
    {
        var values = new[] { Percent(fixture.Current.Estimate), Percent(fixture.Prior.Estimate) };
        // Local redaction must not render statistics in any report label, including hidden detail nodes.
        var labels = Labels(root, visibleOnly: false);
        Need(!labels.Any(label => values.Any(v => label.Text.Contains(v, StringComparison.Ordinal)) ||
            label.Text.StartsWith(ResearchText("interval") + "  ", StringComparison.Ordinal) ||
            label.Text.StartsWith(ResearchText("change") + "  ", StringComparison.Ordinal) ||
            label.Text.StartsWith(ResearchText("sample") + "  ", StringComparison.Ordinal)),
            "country filter keeps aggregate estimates, sample size, intervals and prior-year comparisons out of report labels");
    }

    private static void AssertNoAccess(Node desk, CountryEvidenceFixture fixture)
    {
        Need(!fixture.AnyReadable() && !EvidenceCards(desk, fixture).Any(), "neither ungranted or revoked report is readable or rendered");
        Need(!Labels(desk, visibleOnly: false).Any(l => l.Text.Contains(fixture.Key, StringComparison.Ordinal)),
            "private report metadata is removed from the research desk");
        AssertNoNumbers(desk, fixture);
    }

    private sealed class CountryEvidenceFixture : IDisposable
    {
        private const string Metric = "dm.survey.metric.demand";
        private const string Seller = "qa-country-research-supplier";
        private readonly GameManager game;
        private readonly DmSurveyState book;
        private readonly string buyer;
        public string Key { get; }
        public DmSurveyReportView Current { get; }
        public DmSurveyReportView Prior { get; }

        public CountryEvidenceFixture(GameManager game, string key, string[] economies, string[] sampled, int currentPositive, int priorPositive, bool grant = true)
        {
            this.game = game;
            Key = key;
            book = game.DynamicMarket.Survey;
            buyer = game.DmSurveySessionCompany;
            Prior = Publish(0, priorPositive);
            Current = Publish(CoverageMonth, currentPositive);
            Need(Current.CoveredEconomies.Order(StringComparer.Ordinal).SequenceEqual(sampled.Order(StringComparer.Ordinal)) &&
                Current.MissingEconomies.Order(StringComparer.Ordinal).SequenceEqual(economies.Except(sampled).Order(StringComparer.Ordinal)) &&
                Current.Estimate.HasValue && Current.Lower.HasValue && Current.Upper.HasValue,
                "sampling created a publishable numeric fixture with the intended coverage and interval");
            if (grant) Grant();

            DmSurveyReportView Publish(int month, int positive)
            {
                var scope = new DmSurveyScope(Metric, economies, Category: key);
                var terms = new DmSurveyTerms(scope, DmSurveyMethod.Probability, month, month, month, month, month, month, month,
                    100, .10, 1, 1, 0);
                var samples = sampled.SelectMany(economy => Enumerable.Range(0, 100).Select(i =>
                    new DmSurveySample($"{key}-{economy}-{month}-{i}", key, null, economy, Metric, month, month, i < positive,
                        DmSurveyMethod.Probability, "qa-country-frame", "qa-country-eligible", Category: key, AuthorizedCompany: Seller,
                        RepresentativeFrame: true, PopulationWeight: 100, GeographyVersion: "qa-country-v1"))).ToArray();
                string id = $"{key}-{month}";
                var report = DmSurveySampling.Summarize(id, terms, samples, month);
                book.Reports.Add(id, new(report, Seller, false, false, true, samples));
                return report;
            }
        }

        public bool Readable()
        {
            var reports = game.GetDmSurveyReports(buyer, null, CoverageMonth);
            return reports.Any(r => r.Id == Current.Id) && reports.Any(r => r.Id == Prior.Id);
        }

        public bool AnyReadable() => game.GetDmSurveyReports(buyer, null, CoverageMonth)
            .Any(report => report.Id == Current.Id || report.Id == Prior.Id);

        public void Grant()
        {
            foreach (var report in new[] { Prior, Current })
                book.Grants.Add(new(report.Id, buyer, null, report.PublishedMonth, null, false, Key));
        }

        public void Revoke()
        {
            for (int i = 0; i < book.Grants.Count; i++)
                if (book.Grants[i].SourceId == Key) book.Grants[i] = book.Grants[i] with { RevokedMonth = CoverageMonth };
        }

        public void Dispose()
        {
            book.Reports.Remove(Current.Id);
            book.Reports.Remove(Prior.Id);
            book.Grants.RemoveAll(grant => grant.SourceId == Key);
        }
    }
}
#endif
