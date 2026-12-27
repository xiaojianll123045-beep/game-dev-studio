using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class GameManager
{
    private void BuildFounderCreationScreen()
    {
        Founder.ResetStartingFreePoints(GlobalSettings.GameDifficulty);
        Founder.Name = DeskText("founder_default");
        Founder.CompanyName = DeskText("studio_default");
        _founderOverlay = new ColorRect { Name = "FounderCreation", Color = UiTheme.Color("canvas"), MouseFilter = Control.MouseFilterEnum.Stop };
        var overlay = _founderOverlay;
        _uiLayer.AddChild(overlay);
        overlay.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        IsAnyModalOpen = true;
        overlay.TreeExiting += () => IsAnyModalOpen = false;
        UiEscape.Bind(overlay, BackToMainMenu);

        var frame = new Panel { Name = "FounderForm" };
        Theme.ApplyPanel(frame, UiTheme.Color("well"), UiTheme.Color("rule"), UiTheme.Metric("radius_window"), UiTheme.Metric("hairline"), 6);
        overlay.AddChild(frame);
        var layout = WorkspaceUi.Stack(0); frame.AddChild(layout);
        layout.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var header = new PanelContainer(); layout.AddChild(header);
        var band = BusinessSurface(WorkspaceUi.Paper, 16, 6);
        band.CornerRadiusBottomLeft = band.CornerRadiusBottomRight = 0;
        header.AddThemeStyleboxOverride("panel", band);
        var titleRow = new HBoxContainer(); header.AddChild(titleRow);
        var title = WorkspaceUi.Title(Loc.Tr("founder.title"), WorkspaceUi.Ink, "title");
        title.AddThemeFontSizeOverride("font_size", 22);
        title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill; titleRow.AddChild(title);
        var points = WorkspaceUi.Title("", WorkspaceUi.Accent);
        points.Name = "FounderPoints";
        points.HorizontalAlignment = HorizontalAlignment.Right;
        points.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        points.AddThemeFontSizeOverride("font_size", 16);
        titleRow.AddChild(points);
        if (_opening != null)
        {
            var summary = new HBoxContainer();
            summary.AddThemeConstantOverride("separation", 1);
            layout.AddChild(summary);
            foreach (var (caption, value) in new[] {
                ("opening.year", _opening.Year.ToString()), ("opening.region", Loc.Tr("opening.area." + HomeRegion)),
                ("opening.capital", _opening.Capital) })
            {
                var panel = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
                panel.AddThemeStyleboxOverride("panel", BusinessSurface(WorkspaceUi.Paper, 16, 4, 0));
                summary.AddChild(panel);
                var cell = WorkspaceUi.Stack(0); panel.AddChild(cell);
                cell.AddChild(WorkspaceUi.Text(Loc.Tr(caption), 12, WorkspaceUi.Muted));
                var figure = WorkspaceUi.Title(value);
                figure.AddThemeFontSizeOverride("font_size", 15);
                figure.AutowrapMode = TextServer.AutowrapMode.Off;
                figure.ClipText = true;
                figure.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
                figure.TooltipText = value;
                cell.AddChild(figure);
            }
        }
        // The two headings and the point balance must never move with a focused field.
        var pad = new MarginContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        layout.AddChild(pad);
        foreach (string side in new[] { "left", "right", "top", "bottom" }) pad.AddThemeConstantOverride("margin_" + side, 10);
        var body = WorkspaceUi.Stack(6); pad.AddChild(body);
        var headings = new HBoxContainer(); body.AddChild(headings);
        var columns = new HBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill }; body.AddChild(columns);
        headings.AddThemeConstantOverride("separation", 10);
        columns.AddThemeConstantOverride("separation", 10);
        var tabs = new ButtonGroup();
        var pages = new ScrollContainer[2];
        var pageTabs = new Button[2];
        var titles = new Label[2];
        bool compact = false;
        int currentPage = 0;
        void ShowPage(int index)
        {
            currentPage = index;
            for (int i = 0; i < pages.Length; i++)
            {
                pages[i].Visible = !compact || index == i;
                pageTabs[i].Visible = compact;
                titles[i].Visible = !compact;
            }
            pageTabs[index].ButtonPressed = true;
        }
        for (int i = 0; i < pages.Length; i++)
        {
            int page = i;
            string heading = Loc.Tr(i == 0 ? "founder.identity" : "founder.skills_heading");
            titles[i] = WorkspaceUi.Title(heading);
            titles[i].SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            headings.AddChild(titles[i]);
            var tab = new Button { Text = heading, ToggleMode = true, ButtonGroup = tabs,
                AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            WorkspaceUi.ButtonStyle(tab);
            var selectedTab = BusinessSurface(WorkspaceUi.Accent, 8, 5);
            tab.AddThemeStyleboxOverride("pressed", selectedTab);
            tab.AddThemeStyleboxOverride("hover_pressed", selectedTab);
            tab.AddThemeColorOverride("font_pressed_color", Colors.White);
            tab.AddThemeColorOverride("font_hover_pressed_color", Colors.White);
            tab.Pressed += () => ShowPage(page);
            pageTabs[i] = tab;
            headings.AddChild(tab);
            pages[i] = new ScrollContainer { Name = i == 0 ? "FounderScroll" : "FounderSkillScroll",
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
                FollowFocus = i != 0 };
            columns.AddChild(pages[i]);
        }
        var sideColumn = WorkspaceUi.Stack(8);
        pages[0].AddChild(sideColumn);
        var skills = WorkspaceUi.Card(pages[1]);
        skills.AddThemeConstantOverride("separation", 4);
        var allocations = new Dictionary<TalentAbility, int>();
        var extraRows = new List<(TalentAbility Ability, Label Value, Button Down, Button Up)>();
        string[] names = { "founder.prog", "founder.art", "founder.audio", "founder.net", "founder.ai", "skill.Planning", "founder.mgmt" };
        var minus = new Button[names.Length]; var plus = new Button[names.Length];
        var levels = new Label[names.Length]; var bars = new ProgressBar[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            int skill = i;
            var row = new HBoxContainer(); row.AddThemeConstantOverride("separation", 9); skills.AddChild(row);
            var descriptor = WorkspaceUi.Stack(1); row.AddChild(descriptor);
            var label = WorkspaceUi.Text(Loc.Tr(names[i]), 14); descriptor.AddChild(label);
            descriptor.AddChild(WorkspaceUi.Text(Loc.Tr("founder.use_" + i), 12, WorkspaceUi.Muted));
            var meter = WorkspaceUi.Stack(3); meter.CustomMinimumSize = new(43, 0);
            meter.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter; meter.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter; row.AddChild(meter);
            levels[i] = WorkspaceUi.Text("", 14, WorkspaceUi.Accent); levels[i].AutowrapMode = TextServer.AutowrapMode.Off;
            levels[i].HorizontalAlignment = HorizontalAlignment.Center; meter.AddChild(levels[i]);
            bars[i] = WorkspaceUi.Progress(0); bars[i].CustomMinimumSize = new(0, 4); meter.AddChild(bars[i]);
            Button Step(string symbol, int delta)
            {
                var b = WorkspaceUi.ActionButton(symbol, () => {
                    int next = GetSkillRef(skill) + delta;
                    if (next < (skill == 6 ? 1 : 0) || next > 10 || delta > Founder.UnusedPoints) return;
                    SetSkillRef(skill, next); Founder.UnusedPoints -= delta; Refresh();
                });
                b.Name = (delta > 0 ? "FounderPlus" : "FounderMinus") + skill;
                b.AccessibilityName = label.Text + " " + symbol;
                UiIcons.ForButton(b, delta > 0 ? "plus" : "minus");
                UiIcons.Ink(b, WorkspaceUi.Ink);
                b.AddThemeColorOverride("icon_normal_color", WorkspaceUi.Ink);
                b.CustomMinimumSize = new(32, 30);
                b.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter; row.AddChild(b); return b;
            }
            minus[i] = Step("−", -1); plus[i] = Step("+", 1);
            if (i + 1 != names.Length) { var rule = new ColorRect { Color = UiTheme.Color("rule"), CustomMinimumSize = new(0, 1), MouseFilter = Control.MouseFilterEnum.Ignore }; skills.AddChild(rule); }
        }
        var domains = new[] { TalentDomain.Game, TalentDomain.None, TalentDomain.None };
        var choices = new[] { TalentDomain.Game, TalentDomain.Hardware, TalentDomain.System, TalentDomain.Language, TalentDomain.Software };
        var selectors = new OptionButton[domains.Length];
        var extra = WorkspaceUi.Stack(4);
        skills.AddChild(extra);
        void RebuildDomains()
        {
            for (int i = 0; i < selectors.Length; i++)
                foreach (var domain in choices)
                    selectors[i].SetItemDisabled(selectors[i].GetItemIndex((int)domain), domains[i] != domain && domains.Contains(domain));

            var active = domains.SelectMany(d => TalentProgression.Abilities(d)).Where(TalentProgression.IsNonGameAbility).ToHashSet();
            foreach (var ability in allocations.Keys.Where(a => !active.Contains(a)).ToArray())
            {
                Founder.UnusedPoints += allocations[ability];
                allocations.Remove(ability);
            }
            WorkspaceUi.Clear(extra);
            extraRows.Clear();
            extra.Visible = active.Count > 0;
            if (extra.Visible) extra.AddChild(WorkspaceUi.Text(Loc.Tr("founder.spec.domain_skills"), 15, WorkspaceUi.Accent));
            foreach (var domain in domains.Where(d => d != TalentDomain.None && d != TalentDomain.Game))
            {
                extra.AddChild(WorkspaceUi.Text(TalentProfile.DomainLabel(domain), 14, WorkspaceUi.Accent));
                foreach (var ability in TalentProgression.Abilities(domain).Where(active.Remove))
                {
                    var row = new HBoxContainer(); extra.AddChild(row);
                    string caption = TalentProfile.AbilityLabel(ability);
                    var label = WorkspaceUi.Text(caption, 14);
                    label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                    row.AddChild(label);
                    var value = WorkspaceUi.Text("", 14, WorkspaceUi.Accent);
                    value.AutowrapMode = TextServer.AutowrapMode.Off;
                    row.AddChild(value);
                    Button Adjust(string symbol, int delta)
                    {
                        var button = WorkspaceUi.ActionButton(symbol, () =>
                        {
                            int next = allocations.GetValueOrDefault(ability) + delta;
                            if (next is < 0 or > 4 || delta > Founder.UnusedPoints) return;
                            if (next == 0) allocations.Remove(ability);
                            else allocations[ability] = next;
                            Founder.UnusedPoints -= delta;
                            Refresh();
                        });
                        button.Name = (delta > 0 ? "FounderPlus" : "FounderMinus") + ability;
                        button.AccessibilityName = caption + " " + symbol;
                        UiIcons.ForButton(button, delta > 0 ? "plus" : "minus");
                        UiIcons.Ink(button, WorkspaceUi.Ink);
                        button.CustomMinimumSize = new(32, 30);
                        row.AddChild(button);
                        return button;
                    }
                    extraRows.Add((ability, value, Adjust("−", -1), Adjust("+", 1)));
                }
            }
            Refresh();
        }
        void Refresh()
        {
            foreach (var (ability, value, down, up) in extraRows)
            {
                int allocated = allocations.GetValueOrDefault(ability);
                value.Text = $"{allocated * 10}/40";
                down.Disabled = allocated == 0;
                up.Disabled = allocated >= 4 || Founder.UnusedPoints <= 0;
            }
            points.Text = Loc.TrF("founder.points", Founder.UnusedPoints);
            for (int i = 0; i < names.Length; i++) {
                int level = GetSkillRef(i); levels[i].Text = $"{level}/10"; bars[i].Value = level * 10;
                minus[i].Disabled = level <= (i == 6 ? 1 : 0); plus[i].Disabled = level >= 10 || Founder.UnusedPoints == 0;
            }
        }
        var identity = WorkspaceUi.Card(sideColumn);
        var fields = new GridContainer(); identity.AddChild(fields);
        fields.AddThemeConstantOverride("h_separation", 10);
        LineEdit Field(string caption, string value, string node)
        {
            var cell = WorkspaceUi.Stack(4); fields.AddChild(cell);
            cell.AddChild(WorkspaceUi.Text(Loc.Tr(caption), 13, WorkspaceUi.Muted));
            var field = new LineEdit { Name = node, MaxLength = StudioIdentityNameLimit, Text = value, AccessibilityName = Loc.Tr(caption) };
            StyleBusinessInput(field); cell.AddChild(field); return field;
        }
        var nameInput = Field("founder.name", Founder.Name, "FounderNameInput");
        var compInput = Field("founder.company", Founder.CompanyName, "FounderCompanyInput");
        var nameError = WorkspaceUi.Text("", 13, WorkspaceUi.Warn);
        nameError.Name = "FounderIdentityError";
        nameError.Visible = false;
        identity.AddChild(nameError);
        nameInput.TextChanged += _ => nameError.Visible = false;
        compInput.TextChanged += _ => nameError.Visible = false;
        var specs = WorkspaceUi.Card(sideColumn);
        var secondary = new GridContainer();
        secondary.AddThemeConstantOverride("h_separation", 10);
        for (int i = 0; i < domains.Length; i++)
        {
            int slot = i;
            string caption = i == 0 ? Loc.Tr("founder.spec.primary") : Loc.Tr("founder.spec.secondary") + " " + i;
            if (i == 1) specs.AddChild(secondary);
            var cell = WorkspaceUi.Stack(4);
            if (i == 0) specs.AddChild(cell); else secondary.AddChild(cell);
            cell.AddChild(WorkspaceUi.Text(caption, 13, WorkspaceUi.Muted));
            var picker = new OptionButton { Name = "FounderDomain" + i, FitToLongestItem = false, ClipText = true, AccessibilityName = caption };
            StyleBusinessPicker(picker);
            selectors[i] = picker;
            cell.AddChild(picker);
            if (i != 0) picker.AddItem(Loc.Tr("founder.spec.none"), choices.Length);
            foreach (var domain in choices) picker.AddItem(TalentProfile.DomainLabel(domain), (int)domain);
            picker.Select(0);
            picker.TooltipText = picker.GetItemText(0);
            picker.ItemSelected += index =>
            {
                picker.TooltipText = picker.GetItemText((int)index);
                int id = picker.GetItemId((int)index);
                domains[slot] = id == choices.Length ? TalentDomain.None : (TalentDomain)id;
                RebuildDomains();
            };
        }
        RebuildDomains();
        var traits = WorkspaceUi.Card(sideColumn);
        traits.AddChild(WorkspaceUi.Title(Loc.Tr("founder.trait_title")));
        var grid = new GridContainer { Columns = 2 }; traits.AddChild(grid);
        grid.AddThemeConstantOverride("h_separation", 6); grid.AddThemeConstantOverride("v_separation", 6);
        string TraitDescription() => _opening != null && Founder.Trait == FounderTrait.Business
            ? Loc.Tr("opening.business") + "\n" + Loc.Tr("workui.corp.credit") +
                $" ×{OpeningBusinessCreditMultiplier:0.##}" : Founder.GetTraitDescription();
        var description = WorkspaceUi.Text(TraitDescription(), 13, WorkspaceUi.Accent);
        var group = new ButtonGroup();
        foreach (var trait in Enum.GetValues<FounderTrait>())
        {
            var choice = new Button { Name = "FounderTrait" + (int)trait, Text = Loc.Tr("founder.trait_" + (int)trait),
                AutowrapMode = TextServer.AutowrapMode.WordSmart, FocusMode = Control.FocusModeEnum.All,
                ToggleMode = true, ButtonGroup = group, ButtonPressed = Founder.Trait == trait, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            WorkspaceUi.ButtonStyle(choice); choice.AddThemeFontSizeOverride("font_size", 13);
            var selected = BusinessSurface(WorkspaceUi.Accent, 6, 6);
            choice.AddThemeStyleboxOverride("pressed", selected); choice.AddThemeStyleboxOverride("hover_pressed", selected);
            choice.AddThemeColorOverride("font_pressed_color", Colors.White); choice.AddThemeColorOverride("font_hover_pressed_color", Colors.White);
            choice.Pressed += () => { Founder.Trait = trait; description.Text = TraitDescription(); };
            grid.AddChild(choice);
        }
        traits.AddChild(description);
        var footer = new PanelContainer(); layout.AddChild(footer);
        var footStyle = BusinessSurface(WorkspaceUi.Paper, 10, 10); footStyle.CornerRadiusTopLeft = footStyle.CornerRadiusTopRight = 0;
        footer.AddThemeStyleboxOverride("panel", footStyle);
        var actions = new HBoxContainer();
        footer.AddChild(actions);
        var back = new Button { Name = "FounderBack", Text = Loc.Tr("opening.back"), FocusMode = Control.FocusModeEnum.All };
        WorkspaceUi.ButtonStyle(back);
        back.Pressed += BackToMainMenu;
        actions.AddChild(back);
        actions.AddSpacer(false);
        var startBtn = new Button { Name = "FounderStart", Text = Loc.Tr("founder.start"), SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd, CustomMinimumSize = new(170, 35) };
        WorkspaceUi.ButtonStyle(startBtn, true);
        UiIcons.ForButton(startBtn, "play", startBtn.Text); actions.AddChild(startBtn);
        void Fit()
        {
            var size = overlay.Size;
            float inset = size.X < 760 || size.Y < 600 ? 6 : 20;
            frame.Size = new(Mathf.Clamp(size.X - 2 * inset, 1, 1060), Mathf.Clamp(size.Y - 2 * inset, 1, 720));
            frame.Position = ((size - frame.Size) / 2).Round();
            var focus = overlay.GetViewport().GuiGetFocusOwner();
            if (focus != null && pages[1].IsAncestorOf(focus)) currentPage = 1;
            else if (focus != null && pages[0].IsAncestorOf(focus)) currentPage = 0;
            compact = frame.Size.X < 760;
            ShowPage(currentPage);
            var wrap = compact ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off;
            back.AutowrapMode = startBtn.AutowrapMode = wrap;
            back.SizeFlagsHorizontal = compact ? Control.SizeFlags.ExpandFill : Control.SizeFlags.Fill;
            startBtn.SizeFlagsHorizontal = compact ? Control.SizeFlags.ExpandFill : Control.SizeFlags.ShrinkEnd;
            startBtn.CustomMinimumSize = new(compact ? 0 : 170, 35);
            float pageWidth = compact ? frame.Size.X - 20 : (frame.Size.X - 30) / 2;
            fields.Columns = secondary.Columns = pageWidth >= 430 ? 2 : 1;
            grid.Columns = pageWidth >= 450 ? 3 : pageWidth >= 330 ? 2 : 1;
        }
        overlay.Resized += Fit;
        Fit();
        // During HUD setup the overlay is hidden and restored. Do not let follow_focus
        // scroll an unmeasured viewport to the first edit, or steal focus on later restores.
        bool initialized = false;
        void FocusIdentity()
        {
            if (initialized || !IsInstanceValid(nameInput) || !nameInput.IsVisibleInTree()) return;
            initialized = true;
            nameInput.GrabFocus();
            pages[0].ScrollVertical = 0;
            pages[0].FollowFocus = true;
        }
        overlay.VisibilityChanged += () => { if (overlay.IsVisibleInTree()) Callable.From(FocusIdentity).CallDeferred(); };
        Callable.From(FocusIdentity).CallDeferred();
        var confirmUnused = new ConfirmationDialog { CancelButtonText = Loc.Tr("ui.cancel"), Name = "FounderUnusedPointsConfirm", Exclusive = true,
            Title = Loc.Tr("ui.confirm"), OkButtonText = Loc.Tr("founder.start") };
        overlay.AddChild(confirmUnused);
        confirmUnused.Confirmed += StartCareer;
        startBtn.Pressed += () =>
        {
            if (Founder.UnusedPoints <= 0) StartCareer();
            else
            {
                confirmUnused.DialogText = Loc.TrF("founder.points", Founder.UnusedPoints);
                confirmUnused.PopupCentered();
            }
        };
        async void StartCareer()
        {
            if (Founder.HasCreated || _committingOpening) return;
            string founderName = NormalizeStudioIdentityName(nameInput.Text);
            string companyName = NormalizeStudioIdentityName(compInput.Text);
            var invalid = founderName.Length == 0 && !string.IsNullOrWhiteSpace(nameInput.Text) ? nameInput :
                companyName.Length == 0 && !string.IsNullOrWhiteSpace(compInput.Text) ? compInput : null;
            if (invalid != null)
            {
                nameError.Text = Loc.TrF("studio.identity.invalid_name", StudioIdentityNameLimit);
                nameError.Visible = true;
                ShowPage(0);
                invalid.GrabFocus();
                pages[0].ScrollVertical = 0;
                return;
            }
            _committingOpening = true;
            var busy = new WorldAnnualProgressUi();
            try
            {
                busy.Open(GetWindow(), CalendarYearAt(0), () => { }, () => { }, () => { }, creating: true);
                if (!await busy.Present(Loc.UiText("正在组建团队…", "Setting up your team…"))) return;
                await FinishCareer(founderName, companyName, busy);
            }
            finally
            {
                _committingOpening = false;
                if (IsInstanceValid(busy)) { busy.Hide(); busy.QueueFree(); }
            }
        }
        async System.Threading.Tasks.Task FinishCareer(string founderName, string companyName, WorldAnnualProgressUi busy)
        {
            Founder.Name = founderName.Length == 0 ? DeskText("founder_default") : founderName;
            Founder.CompanyName = companyName.Length == 0 ? DeskText("studio_default") : companyName;
            if (_empMgr.Employees.FirstOrDefault(e => e.IsFounder) is { } founderEmployee)
                founderEmployee.Name = Founder.Name;
            if (Founder.Trait == FounderTrait.Balanced)
            {
                Founder.Programming = Math.Min(10, Founder.Programming + 1);
                Founder.Art = Math.Min(10, Founder.Art + 1);
                Founder.Audio = Math.Min(10, Founder.Audio + 1);
                Founder.Network = Math.Min(10, Founder.Network + 1);
                Founder.AI = Math.Min(10, Founder.AI + 1);
                Founder.Planning = Math.Min(10, Founder.Planning + 1);
                Founder.Management = Math.Min(10, Founder.Management + 1);
            }
            if (_opening == null && Founder.Trait == FounderTrait.Business)
                _res.SetCashDuringPlay(_res.Money * Founder.GetStartingMoneyMultiplier(), "founder_funding");
            (Founder.PrimaryDomain, Founder.SecondaryDomain1, Founder.SecondaryDomain2) = (domains[0], domains[1], domains[2]);
            Founder.InitialNonGameAbilityPoints.Clear();
            foreach (var pair in allocations) Founder.InitialNonGameAbilityPoints[pair.Key] = pair.Value;
            _empMgr.ApplyFounderSkills();
            _teamMgr.CompleteStartingTeamRoles();
            Founder.HasCreated = true;
            _roomMgr.RefreshNameplates();
            _achMgr.TrackFounderNames();
            _founderOverlay.QueueFree(); _founderOverlay = null;
            _soundMgr?.PlayGameBgm();
            RefreshHUD();
            // 恢复全部 HUD 可见
            for (int i = 0; i < _uiLayer.GetChildCount(); i++)
                if (_uiLayer.GetChild(i) is Control c)
                    c.Visible = true;
            ApplyDesktopView();
            if (!await busy.Present(Loc.UiText("正在初始化公司和市场…", "Preparing your company and market…"))) return;
            CorpActions.Init(this, _competitor);
            InstallOpeningEconomy();
            CaptureOpeningPresets();
            bool save = !GlobalSettings.MultiplayerCareerSaves && StudioSaveLibrary.ActivePath != null;
            if (save && !await busy.Present(Loc.UiText("正在写入首份存档…", "Writing your first save…"))) return;
            bool failed = save && !SaveGame();
            busy.Hide();
            StartTutorialDeferred();
            if (failed)
                ShowPopup(Loc.Tr("ui.save_title"), Loc.Tr("save.write_failed"), Theme.Danger);
        }
        int GetSkillRef(int idx) => idx switch
        {
            0 => Founder.Programming, 1 => Founder.Art, 2 => Founder.Audio,
            3 => Founder.Network, 4 => Founder.AI, 5 => Founder.Planning, 6 => Founder.Management,
            _ => 0
        };
        void SetSkillRef(int idx, int v)
        {
            switch (idx)
            {
                case 0: Founder.Programming = v; break; case 1: Founder.Art = v; break;
                case 2: Founder.Audio = v; break; case 3: Founder.Network = v; break;
                case 4: Founder.AI = v; break; case 5: Founder.Planning = v; break; case 6: Founder.Management = v; break;
            }
        }
    }
}
