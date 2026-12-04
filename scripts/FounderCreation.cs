using System;
using Godot;

public partial class GameManager
{
    private void BuildFounderCreationScreen()
    {
        Founder.Name = DeskText("founder_default");
        Founder.CompanyName = DeskText("studio_default");
        _founderOverlay = new ColorRect { Name = "FounderCreation", Color = new Color("dce5dfee"), MouseFilter = Control.MouseFilterEnum.Stop };
        var overlay = _founderOverlay;
        _uiLayer.AddChild(overlay);
        overlay.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        IsAnyModalOpen = true;
        overlay.TreeExiting += () => IsAnyModalOpen = false;
        UiEscape.Bind(overlay, BackToMainMenu);

        var frame = new Panel { Name = "FounderForm" };
        Theme.ApplyPanel(frame, new Color("f4f2eb"), new Color("b7c9c0"), 12, 1, 6);
        overlay.AddChild(frame);
        var layout = WorkspaceUi.Stack(0); frame.AddChild(layout);
        layout.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var header = new PanelContainer(); layout.AddChild(header);
        var band = BusinessSurface(WorkspaceUi.Ink, 17, 12);
        band.CornerRadiusBottomLeft = band.CornerRadiusBottomRight = 0;
        header.AddThemeStyleboxOverride("panel", band);
        var titleRow = new HBoxContainer(); header.AddChild(titleRow);
        var title = WorkspaceUi.Text(Loc.Tr("founder.title"), 23, Colors.White);
        title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill; titleRow.AddChild(title);
        var points = WorkspaceUi.Text("", 15, new Color("a9e5cb")); titleRow.AddChild(points);
        points.AutowrapMode = TextServer.AutowrapMode.Off;
        var scroll = new ScrollContainer { Name = "FounderScroll", SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
        layout.AddChild(scroll);
        var pad = new MarginContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill }; scroll.AddChild(pad);
        foreach (string side in new[] { "left", "right", "top", "bottom" }) pad.AddThemeConstantOverride("margin_" + side, 14);
        var columns = new BoxContainer(); columns.AddThemeConstantOverride("separation", 14); pad.AddChild(columns);
        var skills = WorkspaceUi.Card(columns); ((Control)skills.GetParent()).SizeFlagsStretchRatio = 1.3f;
        skills.AddChild(WorkspaceUi.Text(Loc.Tr("founder.skills_heading"), 18));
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
                b.AccessibilityName = label.Text + " " + symbol; b.CustomMinimumSize = new(32, 30);
                b.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter; row.AddChild(b); return b;
            }
            minus[i] = Step("−", -1); plus[i] = Step("+", 1);
            if (i + 1 != names.Length) { var rule = new ColorRect { Color = new Color("e1e7df"), CustomMinimumSize = new(0, 1), MouseFilter = Control.MouseFilterEnum.Ignore }; skills.AddChild(rule); }
        }
        void Refresh()
        {
            points.Text = Loc.TrF("founder.points", Founder.UnusedPoints);
            for (int i = 0; i < names.Length; i++) {
                int level = GetSkillRef(i); levels[i].Text = $"{level}/10"; bars[i].Value = level * 10;
                minus[i].Disabled = level <= (i == 6 ? 1 : 0); plus[i].Disabled = level >= 10 || Founder.UnusedPoints == 0;
            }
        }
        Refresh();
        var sideColumn = WorkspaceUi.Stack(12); columns.AddChild(sideColumn);
        var identity = WorkspaceUi.Card(sideColumn);
        identity.AddChild(WorkspaceUi.Text(Loc.Tr("founder.identity"), 18));
        LineEdit Field(string caption, string value, string node)
        {
            identity.AddChild(WorkspaceUi.Text(Loc.Tr(caption), 13, WorkspaceUi.Muted));
            var field = new LineEdit { Name = node, Text = value, AccessibilityName = Loc.Tr(caption) };
            StyleBusinessInput(field); identity.AddChild(field); return field;
        }
        var nameInput = Field("founder.name", Founder.Name, "FounderNameInput");
        var compInput = Field("founder.company", Founder.CompanyName, "FounderCompanyInput");
        var traits = WorkspaceUi.Card(sideColumn);
        traits.AddChild(WorkspaceUi.Text(Loc.Tr("founder.trait_title"), 18));
        var grid = new GridContainer { Columns = 2 }; traits.AddChild(grid);
        grid.AddThemeConstantOverride("h_separation", 6); grid.AddThemeConstantOverride("v_separation", 6);
        var description = WorkspaceUi.Text(Founder.GetTraitDescription(), 13, WorkspaceUi.Accent);
        var group = new ButtonGroup();
        foreach (var trait in Enum.GetValues<FounderTrait>())
        {
            var choice = new Button { Name = "FounderTrait" + (int)trait, Text = Loc.Tr("founder.trait_" + (int)trait),
                ToggleMode = true, ButtonGroup = group, ButtonPressed = Founder.Trait == trait, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            WorkspaceUi.ButtonStyle(choice); choice.AddThemeFontSizeOverride("font_size", 13);
            var selected = BusinessSurface(WorkspaceUi.Accent, 6, 6);
            choice.AddThemeStyleboxOverride("pressed", selected); choice.AddThemeStyleboxOverride("hover_pressed", selected);
            choice.AddThemeColorOverride("font_pressed_color", Colors.White); choice.AddThemeColorOverride("font_hover_pressed_color", Colors.White);
            choice.Pressed += () => { Founder.Trait = trait; description.Text = Founder.GetTraitDescription(); };
            grid.AddChild(choice);
        }
        traits.AddChild(description);
        var footer = new PanelContainer(); layout.AddChild(footer);
        var footStyle = BusinessSurface(DeskPaper, 10, 10); footStyle.CornerRadiusTopLeft = footStyle.CornerRadiusTopRight = 0;
        footer.AddThemeStyleboxOverride("panel", footStyle);
        var startBtn = new Button { Name = "FounderStart", Text = "▶ " + Loc.Tr("founder.start"), SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd, CustomMinimumSize = new(170, 35) };
        WorkspaceUi.ButtonStyle(startBtn, true); footer.AddChild(startBtn);
        void Fit()
        {
            var size = overlay.Size;
            float inset = size.X < 600 ? 6 : 20;
            frame.Size = new(Math.Min(908, size.X - 2 * inset), Math.Min(600, size.Y - 2 * inset));
            frame.Position = ((size - frame.Size) / 2).Round();
            columns.Vertical = frame.Size.X < 664;
            var skillPanel = (Control)skills.GetParent();
            // On small screens, put name and studio before point allocation in reading order.
            if (columns.Vertical && sideColumn.GetIndex() != 0) columns.MoveChild(sideColumn, 0);
            else if (!columns.Vertical && skillPanel.GetIndex() != 0) columns.MoveChild(skillPanel, 0);
        }
        overlay.Resized += Fit; Fit();
        startBtn.Pressed += () =>
        {
            if (Founder.HasCreated) return;
            Founder.Name = string.IsNullOrWhiteSpace(nameInput.Text) ? DeskText("founder_default") : nameInput.Text;
            Founder.CompanyName = string.IsNullOrWhiteSpace(compInput.Text) ? DeskText("studio_default") : compInput.Text;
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
            if (Founder.Trait == FounderTrait.Business)
                _res.SetCashDuringPlay(_res.Money * Founder.GetStartingMoneyMultiplier(), "founder_funding");
            _empMgr.ApplyFounderSkills();
            Founder.HasCreated = true;
            _roomMgr.RefreshNameplates();
            _achMgr.TrackFounderNames();
            _founderOverlay.QueueFree(); _founderOverlay = null;
            _soundMgr?.PlayGameBgm();
            StartTutorialDeferred();
            RefreshHUD();
            // 恢复全部 HUD 可见
            for (int i = 0; i < _uiLayer.GetChildCount(); i++)
                if (_uiLayer.GetChild(i) is Control c)
                    c.Visible = true;
            ApplyDesktopView();
            CorpActions.Init(this, _competitor);
        };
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
