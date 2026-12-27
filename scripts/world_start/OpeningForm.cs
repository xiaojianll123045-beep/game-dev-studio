using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;

public partial class GameManager
{
    private ConfirmationDialog _openingDialog;
    private void ShowOpeningForm(WorldOpening initial)
    {
        if (IsInstanceValid(_openingDialog)) return;
        _loadingOverlay?.Hide();
        StudioCareerBoot.Finish(GetTree());
        var backdrop = new ColorRect { Color = UiTheme.Color("well"), MouseFilter = Control.MouseFilterEnum.Ignore };
        _uiLayer.AddChild(backdrop);
        backdrop.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        var dialog = _openingDialog = new ConfirmationDialog { Name = "CareerOpening", Title = Loc.Tr("opening.title"),
            OkButtonText = Loc.Tr("opening.founder"), CancelButtonText = Loc.Tr("opening.back"), Exclusive = true,
            Borderless = true, Unresizable = true, DialogHideOnOk = false };
        // Embedded windows own their theme. Start with the localized fieldnotes resource and pad this sheet only.
        var theme = (Godot.Theme)UiTheme.Current.Duplicate();
        var sheet = UiTheme.Box("panel", "AcceptDialog");
        sheet.SetCornerRadiusAll(0);
        sheet.ShadowSize = 0;
        sheet.ContentMarginLeft = sheet.ContentMarginRight = 22;
        sheet.ContentMarginTop = sheet.ContentMarginBottom = 16;
        theme.SetStylebox("panel", "AcceptDialog", sheet);
        dialog.Theme = theme;
        _uiLayer.AddChild(dialog);
        dialog.TreeExiting += backdrop.QueueFree;
        var scroll = new ScrollContainer { Name = "OpeningScroll", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
        dialog.AddChild(scroll);
        var form = WorkspaceUi.Stack(14);
        // Leave room for the focus outline inside the scroll clip on both sides.
        var inset = new MarginContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        inset.AddThemeConstantOverride("margin_left", 5);
        inset.AddThemeConstantOverride("margin_right", 5);
        scroll.AddChild(inset);
        inset.AddChild(form);
        var title = WorkspaceUi.Title(dialog.Title);
        title.AddThemeFontSizeOverride("font_size", 30);
        form.AddChild(title);
        var fields = new BoxContainer();
        fields.AddThemeConstantOverride("separation", 10);
        form.AddChild(fields);
        void Field(string key, Control control)
        {
            string caption = Loc.Tr(key);
            var entry = WorkspaceUi.Card(fields, WorkspaceUi.Paper);
            entry.AddThemeConstantOverride("separation", 5);
            entry.AddChild(WorkspaceUi.Text(caption, 14, WorkspaceUi.Muted));
            entry.AddChild(control);
            control.AccessibilityName = caption;
            control.FocusMode = Control.FocusModeEnum.All;
            control.CustomMinimumSize = new(0, 38);
        }
        var year = new OptionButton { Name = "OpeningYear", FitToLongestItem = false };
        static bool IsPlayableYear(int y) => y is not (1960 or 1970);
        foreach (int y in WorldOpening.Years)
        {
            year.AddItem(y.ToString(CultureInfo.InvariantCulture), y);
            if (!IsPlayableYear(y)) year.SetItemDisabled(year.ItemCount - 1, true);
        }
        theme.SetColor("font_disabled_color", "PopupMenu", WorkspaceUi.Muted);
        int firstPlayable = Array.FindIndex(WorldOpening.Years, IsPlayableYear);
        year.Select(IsPlayableYear(initial.Year) ? year.GetItemIndex(initial.Year) : firstPlayable);
        Field("opening.year", year);
        var area = new OptionButton { Name = "OpeningRegion", FitToLongestItem = false };
        var markets = WorldAtlas.Markets.ToArray();
        foreach (string id in markets) {
            area.AddItem(WorldAtlas.Label(id));
            area.SetItemMetadata(area.ItemCount - 1, id);
        }
        int defaultMarket = Array.IndexOf(markets, WorldAtlas.MarketOf(EconomyData.Default("NA")));
        area.Select(defaultMarket);
        Field("opening.region", area);
        year.GetPopup().Theme = area.GetPopup().Theme = theme;
        var cash = new LineEdit { Name = "OpeningCapital", SelectAllOnFocus = true };
        StyleBusinessInput(cash);
        Field("opening.capital", cash);
        ((Container)cash.GetParent()).AddChild(WorkspaceUi.Text(
            Loc.TrF("opening.capital_limit", OpeningAmount.MaxStartingCash), 13, WorkspaceUi.Muted));
        var difficulty = BuildOpeningDifficulty();
        Field("design.difficulty.name", difficulty);
        AddDifficultyDescription((Container)difficulty.GetParent(), difficulty);
        var locations = new BoxContainer();
        locations.AddThemeConstantOverride("separation", 10);
        form.AddChild(locations);
        var search = new LineEdit { Name = "OpeningEconomySearch", ClearButtonEnabled = true,
            PlaceholderText = Loc.UiText("全球搜索：名称或代码", "Search worldwide by name or code"),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, CustomMinimumSize = new(0, 38) };
        search.AccessibilityName = search.PlaceholderText;
        StyleBusinessInput(search);
        locations.AddChild(search);
        var economy = new OptionButton { Name = "OpeningEconomy", FitToLongestItem = false,
            AccessibilityName = Loc.UiText("开局经济体", "Starting economy"),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, CustomMinimumSize = new(0, 38) };
        economy.GetPopup().Theme = theme;
        locations.AddChild(economy);
        area.AllowReselect = true;
        var locationNote = WorkspaceUi.Text("", 14, WorkspaceUi.Muted);
        locationNote.Name = "OpeningLocationNote";
        form.AddChild(locationNote);
        EconomyInfo[] matches = [];
        EconomyInfo selected = null;
        string selectedCode = null;
        var ironman = new CheckButton { Name = "OpeningIronman", Text = Loc.Tr("ironman.mode"),
            TooltipText = Loc.Tr("ironman.difficulty_locked"), Visible = !GlobalSettings.MultiplayerCareerSaves };
        int chosenDifficulty = difficulty.Selected;
        ironman.Toggled += enabled =>
        {
            if (enabled) chosenDifficulty = difficulty.Selected;
            difficulty.Select(enabled ? difficulty.GetItemIndex((int)GlobalSettings.Difficulty.Hard) : chosenDifficulty);
            difficulty.Disabled = enabled;
        };
        form.AddChild(ironman);

        var details = new BoxContainer();
        details.AddThemeConstantOverride("separation", 10);
        form.AddChild(details);
        var regionNotes = WorkspaceUi.Card(details);
        ((Control)regionNotes.GetParent()).SizeFlagsStretchRatio = 1.5f;
        regionNotes.AddChild(WorkspaceUi.Title(Loc.Tr("opening.ui.conditions")));
        var grid = new GridContainer { Columns = 2 };
        regionNotes.AddChild(grid);
        var metricIds = new[] { "Population", "InternetUsers", "ComputerUsers", "Low", "Middle", "High",
            "Hardware", "Software", "MarketMillions", "LaborIndex", "ChipCostFactor", "ExtraChipMonths", "PiracyIndex", "CommercialElectricity" };
        var metrics = metricIds.ToDictionary(id => id, id => {
            var cell = WorkspaceUi.Card(grid, UiTheme.Color("well"));
            cell.AddThemeConstantOverride("separation", 1);
            cell.AddChild(WorkspaceUi.Text(OpeningMetricTitle(id), 14, WorkspaceUi.Muted));
            var value = WorkspaceUi.Text("", 19);
            value.Name = "OpeningValue_" + id;
            cell.AddChild(value);
            var status = WorkspaceUi.Text("", 13, WorkspaceUi.Muted);
            status.Name = "OpeningStatus_" + id;
            cell.AddChild(status);
            return (value, status);
        });
        var careerNotes = WorkspaceUi.Card(details, UiTheme.Color("well"), WorkspaceUi.Accent);
        careerNotes.AddChild(WorkspaceUi.Title(Loc.Tr("opening.ui.business")));
        var activity = WorkspaceUi.Text("", 15);
        careerNotes.AddChild(activity);
        var hint = WorkspaceUi.Text("", 14, WorkspaceUi.Muted);
        careerNotes.AddChild(hint);
        var conditions = WorkspaceUi.Text(Loc.Tr("opening.unknown"), 13, WorkspaceUi.Muted);
        conditions.Name = "OpeningConditions";
        careerNotes.AddChild(conditions);
        var references = new Button { Name = "OpeningReferences", Text = Loc.Tr("opening.ui.references"),
            ToggleMode = true, SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin, FocusMode = Control.FocusModeEnum.All };
        WorkspaceUi.ButtonStyle(references);
        UiIcons.ForButton(references, "down", references.Text);
        UiIcons.Ink(references, WorkspaceUi.Ink);
        references.AddThemeColorOverride("icon_normal_color", WorkspaceUi.Ink);
        form.AddChild(references);
        var sources = WorkspaceUi.Stack(6);
        sources.Name = "OpeningSources";
        sources.Hide();
        form.AddChild(sources);
        WorldOpening snapshot = initial;
        OpeningRegion region = initial.Regions[0];
        OpeningUiReading[] readings = [];
        references.Toggled += expanded => {
            if (expanded) ShowSources();
            sources.Visible = expanded;
            references.Icon = UiIcons.Get(expanded ? "up" : "down", Colors.White);
        };
        var confirm = dialog.GetOkButton();
        var cancel = dialog.GetCancelButton();
        confirm.CustomMinimumSize = new(170, 40);
        cancel.CustomMinimumSize = new(0, 40);
        WorkspaceUi.ButtonStyle(confirm, true);
        WorkspaceUi.ButtonStyle(cancel);
        UiIcons.ForButton(confirm, "play", confirm.Text);

        // AcceptDialog inserts flexible spacers between its native buttons. Keep their signals and group them at the end.
        var actions = (HBoxContainer)confirm.GetParent();
        actions.Alignment = BoxContainer.AlignmentMode.End;
        actions.MoveChild(cancel, -1);
        actions.MoveChild(confirm, -1);
        actions.AddThemeConstantOverride("separation", 8);

        bool manuallyEntered = false;
        string acceptedCash = null;
        string confirmedCustom = null;
        string pendingCustom = null;
        var confirmCustom = new ConfirmationDialog { OkButtonText = Loc.Tr("ui.confirm"), CancelButtonText = Loc.Tr("ui.cancel"), Name = "OpeningCustomCapitalConfirm", Exclusive = true,
            Title = Loc.Tr("opening.capital"), Theme = theme };
        dialog.AddChild(confirmCustom);
        void AmountChanged(string text) {
            bool valid = OpeningAmount.TryReadStartingCash(text, out var amount);
            OpeningAmount.TryRead(region.StandardCash, out var standard);
            int comparison = amount.CompareTo(standard);
            confirm.Disabled = selectedCode == null || !valid || comparison != 0 && confirmedCustom != amount.ToString();
            hint.AddThemeColorOverride("font_color", valid ? WorkspaceUi.Muted : UiTheme.Color("danger"));
            hint.Text = !valid
                ? OpeningAmount.TryRead(text, out _) ? Loc.TrF("opening.capital_over_limit", OpeningAmount.MaxStartingCash) : Loc.Tr("opening.invalid")
                : Loc.Tr(comparison switch { < 0 => "opening.harder", > 0 => "opening.easier", _ => "opening.standard" });
        }
        void ShowSources() {
            foreach (var child in sources.GetChildren()) {
                sources.RemoveChild(child);
                child.QueueFree();
            }
            string place = selected == null ? area.Text : WorldAtlas.Label(selected.Market) + " · " + selected.Code;
            sources.AddChild(WorkspaceUi.Title(Loc.TrF("opening.ui.asOf", place, snapshot.AsOf)));
            if (selectedCode == null) return;
            sources.AddChild(WorkspaceUi.Text(Loc.Tr("opening.ui.baselines"), 14, WorkspaceUi.Muted));
            foreach (var reading in readings) {
                var entry = WorkspaceUi.Card(sources);
                entry.AddChild(WorkspaceUi.Text(OpeningMetricTitle(reading.Id), 16));
                entry.AddChild(WorkspaceUi.Text(reading.Value, 16));
                entry.AddChild(WorkspaceUi.Text(reading.Status, 13, WorkspaceUi.Muted));
                if (!string.IsNullOrWhiteSpace(reading.Sample)) {
                    string key = "opening.sample." + reading.Sample;
                    string sample = Loc.HasKey(key) ? Loc.Tr(key) : reading.Sample;
                    entry.AddChild(WorkspaceUi.Text(reading.Year is int y ? Loc.TrF("opening.ui.sampleYear", sample, y) : sample, 13, WorkspaceUi.Muted));
                } else if (reading.Year is int y) {
                    entry.AddChild(WorkspaceUi.Text(Loc.TrF("opening.ui.year", y), 13, WorkspaceUi.Muted));
                }
                if (!string.IsNullOrWhiteSpace(reading.Note)) entry.AddChild(WorkspaceUi.Text(reading.Note, 14));
                if (reading.Id is "CommercialElectricity" or "ElectricityUse" or "CommercialElectricityCny" or "LandPricePerM2" && !string.IsNullOrWhiteSpace(reading.Note))
                    FormatOpeningEvidence(entry.GetChild<Label>(-1), reading.Id);
                if (Loc.CurrentLangCode is ("meow" or "meow_zh" or "meow_ja") && !string.IsNullOrWhiteSpace(reading.Note))
                    GroupCatNoteUnits(entry.GetChild<Label>(-1));
                if (reading.Sources is { Length: > 0 })
                    foreach (string source in reading.Sources) AddOpeningSource(entry, source);
                else entry.AddChild(WorkspaceUi.Text(Loc.Tr("opening.ui.noSource"), 13, WorkspaceUi.Muted));
            }
        }
        void Refresh() {
            if (year.Selected < 0 || !IsPlayableYear(year.GetSelectedId())) year.Select(firstPlayable);
            snapshot = WorldOpening.For(year.GetSelectedId());
            if (selectedCode != null) region = snapshot.Area(EconomicRegionCatalog.ForEconomy(selectedCode));
            readings = selectedCode == null ? [] : OpeningReadings(snapshot, region, selected).ToArray();
            locationNote.Text = selected == null ? economy.Text :
                $"{WorldAtlas.Label(selected.Market)} · {AtlasTime.Name(selected, snapshot.Year, 1)} ({selected.Iso2}, {selected.Code})";
            if (selected is { Playable: false })
                locationNote.Text += Loc.UiText(" · 仅供查阅，无法在此开局", " · Reference only. Unavailable as a starting location.");
            else if (selected is { Estimated: true })
                locationNote.Text += " · " + Loc.Tr("opening.ui.estimate");
            if (selectedCode != null && AtlasTime.Note(selectedCode, snapshot.Year, 1) is { Length: > 0 } note)
                locationNote.Text += "\n" + note;
            details.Visible = references.Visible = selectedCode != null;
            sources.Visible = selectedCode != null && references.ButtonPressed;
            cash.Editable = selectedCode != null;
            foreach (var cell in metrics.Values) {
                cell.value.Text = "—";
                cell.status.Text = "";
            }
            // Earlier snapshots do not have a commercial tariff. Never carry the previous region's price across.
            metrics["CommercialElectricity"].value.Text = Loc.Tr("opening.ui.unavailable");
            metrics["CommercialElectricity"].status.Text = "";
            foreach (var reading in readings) {
                if (!metrics.TryGetValue(reading.Id, out var cell)) continue;
                cell.value.Text = reading.Value;
                cell.status.Text = reading.Status;
            }
            if (references.ButtonPressed) ShowSources();
            activity.Text = Loc.Tr("opening.play." + snapshot.ServiceKey);
            if (snapshot.Future) activity.Text += "\n" + Loc.Tr("opening.future");
            if (region.Hemisphere == "south") activity.Text += "\n" + Loc.Tr("opening.ui.southernWinter");
            activity.TooltipText = snapshot.ServiceSource;
            if (selectedCode == null) {
                if (!manuallyEntered) cash.Text = "";
                confirm.Disabled = true;
                return;
            }
            if (!manuallyEntered)
            {
                acceptedCash = region.StandardCash;
                cash.Text = acceptedCash;
            }
            AmountChanged(cash.Text);
            if (manuallyEntered) ReviewCapital();
        }
        void ChooseEconomy(int index)
        {
            economy.Select(index);
            selected = index >= 0 ? matches[index] : null;
            selectedCode = selected is { Playable: true } ? selected.Code : null;
            if (selected != null) {
                int market = Array.IndexOf(markets, selected.Market);
                area.Select(market);
                if (market < 0) area.Text = WorldAtlas.Label(selected.Market);
            } else {
                economy.Text = matches.Length == 0 ? Loc.UiText("未找到经济体", "No economy found")
                    : Loc.UiText("请选择经济体", "Select an economy");
            }
            Refresh();
        }
        void FilterEconomies(string text, string preferred = null)
        {
            string query = text.Trim();
            string NameAtStart(EconomyInfo info) => AtlasTime.Name(info, year.GetSelectedId(), 1);
            if (query.Length == 0 && area.Selected < 0) area.Select(defaultMarket);
            string market = area.Selected >= 0 ? markets[area.Selected] : null;
            const StringComparison ignoreCase = StringComparison.OrdinalIgnoreCase;
            matches = WorldAtlas.Countries.Where(e => query.Length == 0 ? e.Market == market
                : e.Code.Contains(query, ignoreCase) || e.Iso2.Contains(query, ignoreCase)
                    || e.Name.Contains(query, ignoreCase) || e.English.Contains(query, ignoreCase)
                    || OpeningEnglishName(e).Contains(query, ignoreCase) || NameAtStart(e).Contains(query, ignoreCase)).ToArray();
            economy.Clear();
            foreach (var e in matches) {
                string name = NameAtStart(e);
                string suffix = e.Playable ? "" : Loc.UiText(" · 仅供查阅", " · Reference only");
                economy.AddItem($"{name} ({e.Code}){suffix}");
                economy.SetItemMetadata(economy.ItemCount - 1, e.Code);
            }
            economy.Disabled = matches.Length == 0;
            int index = query.Length == 0 ? DefaultOpeningEconomy(matches, preferred)
                : Array.FindIndex(matches, e => e.Code == preferred);
            if (index < 0 && query.Length > 0)
                index = Array.FindIndex(matches, e => e.Code.Equals(query, ignoreCase) || e.Iso2.Equals(query, ignoreCase));
            if (index < 0 && query.Length > 0) {
                // A single historical name can span several modern economy codes.
                var exact = matches.Where(e => NameAtStart(e).Equals(query, ignoreCase) || e.Name.Equals(query, ignoreCase)
                    || e.English.Equals(query, ignoreCase) || OpeningEnglishName(e).Equals(query, ignoreCase)).ToArray();
                if (exact.Length == 1) index = Array.IndexOf(matches, exact[0]);
            }
            ChooseEconomy(matches.Length == 1 ? 0 : index);
        }
        year.ItemSelected += _ => {
            if (year.Selected < 0 || !IsPlayableYear(year.GetSelectedId())) year.Select(firstPlayable);
            if (selected != null && search.Text.Trim().Length > 0 &&
                AtlasTime.Name(selected, snapshot.Year, 1) != AtlasTime.Name(selected, year.GetSelectedId(), 1))
                search.Text = selected.Code;
            FilterEconomies(search.Text, selected?.Code);
        };
        economy.ItemSelected += index => ChooseEconomy((int)index);
        search.TextChanged += text => FilterEconomies(text, text.Trim().Length == 0 ? selectedCode : null);
        area.ItemSelected += _ => { search.Text = ""; FilterEconomies(""); };
        void ReviewCapital()
        {
            if (selectedCode == null || confirmCustom.Visible || !OpeningAmount.TryReadStartingCash(cash.Text, out var amount) ||
                !OpeningAmount.TryRead(region.StandardCash, out var standard)) return;
            int comparison = amount.CompareTo(standard);
            if (comparison == 0 || confirmedCustom == amount.ToString())
            {
                acceptedCash = cash.Text;
                return;
            }
            pendingCustom = amount.ToString();
            confirmCustom.DialogText = Loc.Tr(comparison < 0 ? "opening.harder" : "opening.easier");
            confirmCustom.PopupCentered();
        }
        // Let players finish typing a multi-digit amount before interrupting them.
        var capitalInput = new Timer { OneShot = true, WaitTime = .65 };
        dialog.AddChild(capitalInput);
        capitalInput.Timeout += ReviewCapital;
        cash.TextChanged += text => { manuallyEntered = true; AmountChanged(text); capitalInput.Start(); };
        cash.TextSubmitted += _ => ReviewCapital();
        void Continue()
        {
            if (!IsPlayableYear(snapshot.Year) || year.GetSelectedId() != snapshot.Year)
            {
                Refresh();
                return;
            }
            if (selectedCode == null || economy.Selected < 0 || economy.Selected >= matches.Length || area.Selected < 0 ||
                matches[economy.Selected] != selected || !selected.Playable || selected.Market != markets[area.Selected] ||
                !EconomicRegionCatalog.IsActive(EconomicRegionCatalog.ForEconomy(selectedCode)) || !OpeningAmount.TryReadStartingCash(cash.Text, out _)) return;
            capitalInput.Stop();
            confirm.Disabled = true;
            int startYear = snapshot.Year;
            string code = selectedCode, capital = cash.Text;
            var level = (GlobalSettings.Difficulty)difficulty.GetSelectedId();
            bool useIronman = ironman.ButtonPressed;
            var progress = new WorldAnnualProgressUi();
            System.Threading.CancellationTokenSource active = null;
            bool Alive() => IsInstanceValid(dialog) && dialog.IsInsideTree() && !dialog.IsQueuedForDeletion() &&
                dialog.Visible && IsInstanceValid(progress) && progress.IsInsideTree() && !progress.IsQueuedForDeletion();
            void ReturnToForm()
            {
                // Cancellation can also arrive while the final verification readout is visible.
                _preparedAnnualOpening = null;
                if (!Alive()) return;
                progress.Hide();
                progress.QueueFree();
                AmountChanged(cash.Text);
                confirm.GrabFocus();
            }
            async void Generate(bool retry)
            {
                if (active != null || !Alive()) return;
                using var attempt = new System.Threading.CancellationTokenSource();
                active = attempt;
                var token = attempt.Token;
                var tree = GetTree();
                try
                {
                    progress.Begin(startYear);
                    // Give even a cached or zero-year opening a visible preparation and verification frame.
                    await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                    token.ThrowIfCancellationRequested();
                    if (!Alive()) return;
                    await PrepareAnnualCareerOpeningAsync(startYear, value => {
                        if (active == attempt && !token.IsCancellationRequested) progress.Report(value);
                    }, token, retry);
                    token.ThrowIfCancellationRequested();
                    if (!Alive()) return;
                    await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                    token.ThrowIfCancellationRequested();
                }
                catch (OperationCanceledException)
                {
                    ReturnToForm();
                    return;
                }
                catch (Exception error)
                {
                    if (token.IsCancellationRequested) ReturnToForm();
                    else if (Alive()) progress.Fail(startYear, _annualOpeningSeed, error);
                    return;
                }
                finally { active = null; }

                if (!Alive()) return;
                await CommitOpening();
            }
            async System.Threading.Tasks.Task CommitOpening()
            {
                if (useIronman && !EnableIronmanOpening())
                {
                    conditions.Text = Loc.Tr("save.write_failed");
                    if (progress != null) ReturnToForm();
                    else { AmountChanged(cash.Text); confirm.GrabFocus(); }
                    return;
                }
                _openingDifficulty = level;
                SetCareerOpening(startYear, EconomicRegionCatalog.ForEconomy(code), capital, code);
                _committingOpening = true;
                try
                {
                    if (!await progress.Present(Loc.UiText("正在初始化市场…", "Preparing the market…"))) return;
                    await InitializeCareerAsync(progress);
                    progress?.Hide();
                    dialog.Hide();
                    dialog.QueueFree();
                    _openingDialog = null;
                }
                catch (Exception error)
                {
                    GD.PushError(error.ToString());
                    GlobalSettings.NewGame = false;
                    GetTree().ChangeSceneToFile("res://scenes/menu.tscn");
                }
                finally { _committingOpening = false; }
            }
            if (IsHistoricalOpening)
            {
                progress.Open(dialog, startYear, () => { }, ReturnToForm, () => { }, creating: true);
                _ = CommitOpening();
                return;
            }
            progress.TreeExiting += () => active?.Cancel();
            progress.Open(dialog, startYear, () => active?.Cancel(), ReturnToForm, () => Generate(true));
            Generate(false);
        }
        confirmCustom.Confirmed += () => {
            confirmedCustom = pendingCustom;
            acceptedCash = cash.Text;
            AmountChanged(cash.Text);
        };
        confirmCustom.Canceled += () => {
            cash.Text = acceptedCash ?? region.StandardCash;
            AmountChanged(cash.Text);
        };
        dialog.Confirmed += () => { if (!confirm.Disabled) Continue(); };
        dialog.Canceled += BackToMainMenu;
        // Size from the wrapped text, including longer observations after changing year or region.
        // Short scenarios keep the actions next to the notes. Long scenarios scroll above the actions.
        bool fitPending = false;
        void Fit()
        {
            fitPending = false;
            if (!IsInstanceValid(dialog) || !dialog.Visible || scroll.Size.Y < 1) return;
            Vector2 available = GetViewport().GetVisibleRect().Size;
            int width = (int)Mathf.Min(1000, available.X * .94f);
            locations.Vertical = fields.Vertical = width < 680;
            details.Vertical = width < 700;
            grid.Columns = width < 430 ? 1 : width >= 900 ? 3 : 2;
            float chrome = dialog.Size.Y - scroll.Size.Y;
            int height = Mathf.CeilToInt(Mathf.Min(available.Y * .92f, form.GetCombinedMinimumSize().Y + chrome + 2));
            var size = new Vector2I(width, height);
            if (dialog.Size != size) dialog.Size = size;
            dialog.MoveToCenter();
        }
        void ScheduleFit()
        {
            if (fitPending) return;
            fitPending = true;
            Callable.From(Fit).CallDeferred();
        }
        form.MinimumSizeChanged += ScheduleFit;
        scroll.Resized += ScheduleFit;
        GetViewport().SizeChanged += ScheduleFit;
        dialog.TreeExiting += () => GetViewport().SizeChanged -= ScheduleFit;
        FilterEconomies("");
        dialog.PopupCenteredClamped(new Vector2I(1000, 470), .94f);
        ScheduleFit();
        year.GrabFocus();
    }

    private sealed record OpeningUiReading(string Id, string Value, string Status, string Sample, int? Year, string Note, string[] Sources);

    private static IEnumerable<OpeningUiReading> OpeningReadings(WorldOpening snapshot, OpeningRegion region, EconomyInfo country)
    {
        var shown = new HashSet<string>();
        string estimate = Loc.Tr(snapshot.Future ? "opening.ui.scenario" : "opening.ui.estimate");
        foreach (var (id, value, unit) in new (string, double, string)[] {
            ("MarketMillions", region.MarketMillions, "million_people"), ("LaborIndex", region.LaborIndex, "ratio"),
            ("ChipCostFactor", region.ChipCostFactor, "ratio"), ("ExtraChipMonths", region.ExtraChipMonths, "months"),
            ("PiracyIndex", region.PiracyIndex, "ratio"), ("GridIndex", region.GridIndex, "index") }) {
            shown.Add(id);
            if (region.Data != null && region.Data.TryGetValue(id, out var metric)) yield return EvidenceReading(id, metric);
            else yield return new(id, OpeningReadingValue(id, value, unit), estimate, null, null, null, [region.Source]);
        }
        shown.UnionWith(["Population", "InternetUsers", "ComputerUsers", "Low", "Middle", "High", "Hardware", "Software"]);
        if (country is { Playable: true }) {
            string code = country.Code;
            var data = EconomyData.Get(code, snapshot.Year);
            var policy = EconomyTrade.Policy(code, snapshot.Year);
            OpeningUiReading Local(string id, string value, string detail = null, bool imports = false) =>
                new(id, value, (detail ?? code) + (country.Estimated ? " · " + Loc.Tr("opening.ui.estimate") : ""), code, snapshot.Year,
                    country.Estimated ? Loc.UiText("按可用资料和样本经济体估算。参考样本：", "Modeled using available data and reference economy: ") + country.Proxy : null,
                    country.Estimated ? [Loc.UiText("世界名录和年度经济模型", "World atlas and annual economic model")] : imports
                    ? [Loc.UiText("03 市场开放度与制度环境", "03 Market openness and institutions")]
                    : [Loc.UiText("02 经济体用户规模与三阶层付费能力", "02 Users and purchasing power by tier")]);
            yield return Local("Population", data.Population.ToString("N0"));
            yield return Local("InternetUsers", data.Internet.ToString("N0"));
            yield return Local("ComputerUsers", data.Computers.ToString("N0"));
            foreach (var (id, power, share) in new[] { ("Low", data.Low, data.LowShare),
                ("Middle", data.Middle, data.MiddleShare), ("High", data.High, data.HighShare) })
                yield return Local(id, power.ToString("0.###"), code + Loc.UiText(" · 占比 ", " · Share ") + share.ToString("0.##%"));
            yield return Local("Hardware", $"{policy.Hardware:0.##}/100", imports: true);
            yield return Local("Software", $"{policy.Software:0.##}/100", imports: true);
        }
        if (region.Data != null)
            foreach (var (id, metric) in region.Data)
                if (shown.Add(id)) yield return EvidenceReading(id, metric);
        foreach (var (id, row) in region.Observations) {
            if (!shown.Add(id)) continue;
            string unit = id switch { "Population" => "people", "Gdp" => "USD", "Internet" or "Growth" or "Inflation" or "ElectricityAccess" => "%", _ => "" };
            yield return new(id, OpeningReadingValue(id, row.Value, unit), Loc.Tr("opening.ui.observed"), row.Area, row.Year, null, [row.Source]);
        }
    }

    private static string OpeningMetricTitle(string id)
    {
        string key = "opening.metric." + id;
        return Loc.HasKey(key) ? Loc.Tr(key) : id switch {
            "InternetUsers" => Loc.UiText("网民人数", "Internet users"),
            "ComputerUsers" => Loc.UiText("电脑用户人数", "Computer users"),
            "Low" => Loc.UiText("低消费层付费能力", "Low spending power"),
            "Middle" => Loc.UiText("中层付费能力", "Middle-tier spending power"),
            "High" => Loc.UiText("富裕层付费能力", "Affluent spending power"),
            "Hardware" => Loc.UiText("硬件进口开放度", "Hardware import openness"),
            "Software" => Loc.UiText("软件进口开放度", "Software import openness"),
            _ => id
        };
    }

    private static int DefaultOpeningEconomy(EconomyInfo[] choices, string preferred)
    {
        int index = Array.FindIndex(choices, e => e.Code == preferred && e.Playable);
        if (index < 0) index = Array.FindIndex(choices, e => e.Playable &&
            e.Code == EconomicRegionCatalog.DefaultEconomy(EconomicRegionCatalog.ForEconomy(e.Code)));
        if (index < 0) index = Array.FindIndex(choices, e => e.Playable && !e.Estimated);
        return index >= 0 ? index : Array.FindIndex(choices, e => e.Playable);
    }

    private static string OpeningEnglishName(EconomyInfo info) => info.Code switch
    {
        "USA" => "United States", "CAN" => "Canada", "AUS" => "Australia", "CHN" => "Mainland China",
        "JPN" => "Japan", "KOR" => "South Korea", "TWN" => "Taiwan, China", "HKG" => "Hong Kong, China",
        "MAC" => "Macao, China", "DEU" => "Germany", "FRA" => "France", "GBR" => "United Kingdom",
        "NLD" => "Netherlands", "BEL" => "Belgium", "CHE" => "Switzerland", "AUT" => "Austria",
        "IRL" => "Ireland", "LUX" => "Luxembourg", "SWE" => "Sweden", "NOR" => "Norway",
        "DNK" => "Denmark", "FIN" => "Finland", "ISL" => "Iceland", "ITA" => "Italy",
        "ESP" => "Spain", "PRT" => "Portugal", "GRC" => "Greece", "CYP" => "Cyprus",
        "MLT" => "Malta", "POL" => "Poland", "CZE" => "Czech Republic", "HUN" => "Hungary",
        "ROU" => "Romania", "BGR" => "Bulgaria", "SVK" => "Slovakia", "HRV" => "Croatia",
        "SVN" => "Slovenia", "EST" => "Estonia", "LVA" => "Latvia", "LTU" => "Lithuania",
        "IND" => "India", "IDN" => "Indonesia", "VNM" => "Vietnam", "THA" => "Thailand",
        "MYS" => "Malaysia", "PHL" => "Philippines", "SGP" => "Singapore", "BRA" => "Brazil",
        "MEX" => "Mexico", "ARG" => "Argentina", "CHL" => "Chile", "TUR" => "Turkey",
        "SAU" => "Saudi Arabia", "ARE" => "United Arab Emirates", "EGY" => "Egypt", "ZAF" => "South Africa",
        _ => info.English
    };

    private static OpeningUiReading EvidenceReading(string id, OpeningMetric metric) => new(id,
        metric.Value is double value ? OpeningReadingValue(id, value, metric.Unit) : Loc.Tr("opening.ui.unavailable"),
        metric.Status == "scenario" && metric.IsEstimate ? Loc.Tr("opening.ui.scenarioEstimate") : Loc.Tr("opening.ui." + metric.Status), metric.Area, metric.Year,
        Loc.UiText(metric.NoteZh, metric.NoteEn), metric.Sources);

    private static string OpeningReadingValue(string id, double value, string unit)
    {
        if (id is "LaborIndex" or "ChipCostFactor") return OpeningRelativeCost(value);
        if (id == "ExtraChipMonths") return value switch {
            0 => Loc.Tr("opening.ui.onTime"), 1 => Loc.Tr("opening.ui.oneLater"), _ => Loc.TrF("opening.ui.later", value) };
        if (id == "CommercialElectricityCny")
            return Loc.TrF("opening.ui.unit", value.ToString("#,##0.########", CultureInfo.CurrentCulture), unit);
        return unit switch {
            "million_people" => Loc.TrF("opening.ui.million", value), "people" => Loc.TrF("opening.ui.people", value),
            "USD" => Loc.TrF("opening.ui.usd", value), "%" => Loc.TrF("opening.ui.percent", value),
            "ratio" => Loc.TrF("opening.ui.percent", 100 * value), "index" => Loc.TrF("opening.ui.points", value),
            "subscriptions/100 people" => Loc.TrF("opening.ui.subscriptionsPer100", value),
            "main stations/100 people" => Loc.TrF("opening.ui.mainStationsPer100", value),
            "USD/person" => Loc.TrF("opening.ui.usdPerPerson", value), "kWh/person" => Loc.TrF("opening.ui.kWhPerPerson", value),
            _ => Loc.TrF("opening.ui.unit", value, unit).TrimEnd()
        };
    }

    private static string OpeningRelativeCost(double factor)
    {
        double difference = Math.Round((factor - 1) * 100, 2, MidpointRounding.AwayFromZero);
        return difference == 0 ? Loc.Tr("opening.ui.sameCost")
            : Loc.TrF(difference > 0 ? "opening.ui.above" : "opening.ui.below", Math.Abs(difference));
    }

    private static readonly System.Text.RegularExpressions.Regex ElectricityUnitSpace = new(
        @"(?<=[0-9]) +(?=(?:kWh|JPY/(?:kWh|kVA))\b)");
    private const string EvidenceNumber = @"[0-9]+(?:[.,][0-9]+)*";
    private static readonly System.Text.RegularExpressions.Regex ElectricityLtrSpan = new(
        @"\([0-9., −+×]+\)[^()=؛.\n]*?÷ *" + EvidenceNumber +
        @"|[0-9]{4}-[0-9]{2}-[0-9]{2}|" + EvidenceNumber + @"(?: */ *" + EvidenceNumber + @")+(?:\u00a0(?:JPY/kWh|kWh))?|" +
        EvidenceNumber + @"(?:\u00a0(?:JPY/(?:kVA|kWh)|kWh)|%)");

    private const string PriceCurrency = @"(?:AUD|CNY|DEM|EUR|INR|JPY|NOK|USD)";
    private const string PriceUnit = @"(?:" + PriceCurrency + @"(?:/(?:" + PriceCurrency + @"|kWh|m²))?|m²)(?![\p{L}\p{N}])";
    private static readonly System.Text.RegularExpressions.Regex PriceUnitSpace = new(@"(?<=[0-9]) +(?=" + PriceUnit + @")");
    private const string PriceQuantity = EvidenceNumber + @"\u00a0" + PriceUnit;
    private static readonly System.Text.RegularExpressions.Regex PriceExpression = new(PriceQuantity + @"(?: *[×÷] *" + PriceQuantity + @")*");

    private static void FormatOpeningEvidence(Label label, string metric)
    {
        bool price = metric is "CommercialElectricityCny" or "LandPricePerM2";
        if (price && Loc.CurrentLangCode is not ("ar" or "de")) return;
        string original = label.Text;
        string display = (price ? PriceUnitSpace : ElectricityUnitSpace).Replace(original, "\u00a0");
        if (Loc.IsRTL)
            display = (price ? PriceExpression : ElectricityLtrSpan).Replace(display, match => "\u2066" + match.Value + "\u2069");
        if (display == original) return;

        // Keep the original translation available to accessibility and source-card lookup.
        // Only the shaped label uses nonbreaking unit spaces and isolated numeric expressions.
        string domain = $"opening.electricity.{label.GetInstanceId()}";
        var translation = new Translation { Locale = TranslationServer.GetLocale() };
        translation.AddMessage(original, display);
        TranslationServer.GetOrAddDomain(domain).AddTranslation(translation);
        label.SetTranslationDomain(domain);
        if (Loc.IsRTL) label.LayoutDirection = Control.LayoutDirectionEnum.Rtl;
        label.TreeExiting += () => TranslationServer.RemoveDomain(domain);
    }

    private static readonly System.Text.RegularExpressions.Regex CatNoteQuantity = new(
        @"(?<number>[0-9]+(?:[.,][0-9]+)*)(?<gap>[ \u00a0\u202f]*)(?<unit>" +
        @"(?:USD|CNY|INR|EUR|DEM|NOK|JPY|AUD)(?:/(?:USD|CNY|INR|EUR|DEM|NOK|JPY|AUD|kWh|kVA|m²))?" +
        @"|kWh|kVA|kW|m²|[%％]|千瓦时|千瓦時|千瓦|平方米|平方メートル|日元|美元|人民币|円|ドル)(?![A-Za-z])");

    private static string GroupCatNoteQuantity(System.Text.RegularExpressions.Match match)
    {
        // Preserve the catalog text. Keep the shaped number, currency and denominator on one line.
        string gap = match.Groups["gap"].Value;
        string unit = match.Groups["unit"].Value;
        string groupedUnit = unit.Contains('/') ? unit.Replace("/", "/\u2060") : unit;
        if (unit[0] > 0x3000) groupedUnit = string.Join("\u2060", unit.ToCharArray());
        return match.Groups["number"].Value + (gap.Length == 0 ? "\u2060" : gap.Replace(' ', '\u00a0')) + groupedUnit;
    }

    private static void GroupCatNoteUnits(Label label)
    {
        string original = label.Text;
        string display = CatNoteQuantity.Replace(original, GroupCatNoteQuantity);
        if (display == label.Tr(original)) return;
        string domain = $"opening.cat-units.{label.GetInstanceId()}";
        var translation = new Translation { Locale = TranslationServer.GetLocale() };
        translation.AddMessage(original, display);
        TranslationServer.GetOrAddDomain(domain).AddTranslation(translation);
        label.SetTranslationDomain(domain);
        label.TreeExiting += () => TranslationServer.RemoveDomain(domain);
    }

    private static void AddOpeningSource(VBoxContainer parent, string source)
    {
        if (Uri.TryCreate(source, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http") {
            var link = new LinkButton { Text = Loc.TrF("opening.ui.source", uri.Host), Uri = uri.AbsoluteUri,
                TooltipText = source, SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin, FocusMode = Control.FocusModeEnum.All };
            foreach (string color in new[] { "font_color", "font_focus_color", "font_hover_color", "font_pressed_color" })
                link.AddThemeColorOverride(color, WorkspaceUi.Accent);
            parent.AddChild(link);
            return;
        }
        // The legacy regional citation shares its references across all six parameters.
        const string legacyQualifier = " (simulation indices; historical calibration pending)";
        if (source?.EndsWith(legacyQualifier, StringComparison.Ordinal) == true) source = source[..^legacyQualifier.Length];
        parent.AddChild(WorkspaceUi.Text(string.IsNullOrWhiteSpace(source) ? Loc.Tr("opening.ui.noSource")
            : Loc.TrF("opening.ui.source", source), 13, WorkspaceUi.Muted));
    }
}
