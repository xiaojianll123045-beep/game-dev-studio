using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

internal static class SettingsSheet
{
    private const float ContentInset = 15;
    internal static DragPanel Build(Vector2 viewport, Action close, Action audioChanged,
        Action<int> languageChanged, string[] controls = null, Action<int> changeUiScale = null)
    {
        var size = new Vector2(590, 592).Min(viewport - new Vector2(32, 32));
        var panel = new DragPanel { Name = "SettingsSheet", Position = ((viewport - size) / 2).Round(),
            Size = size, MinimumWindowSize = new(400, 280), DragZoneHeight = 46, ClipContents = true };
        Action done = () => { GlobalSettings.Save(); close(); };
        var body = WorkspaceUi.SheetBody(panel, Loc.Tr("set.title").TrimStart('⚙', '\uFE0F', ' '), done, out var scroll);
        scroll.FollowFocus = true;
        scroll.OffsetLeft = ContentInset;
        scroll.OffsetRight = -ContentInset;

        var languageCard = Section(body, "set.general_section");
        var language = new Button { Name = "SettingsLanguage", AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
            Alignment = HorizontalAlignment.Left, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        WorkspaceUi.ButtonStyle(language);
        language.CustomMinimumSize = new(0, 44);
        languageCard.AddChild(language);
        if (Services.GameManager is {} game && GodotObject.IsInstanceValid(game) && game.IsInsideTree())
        {
            game.AddWorkplacePolicy(languageCard);
            game.AddCareerDifficultySetting(languageCard);
        }
        else GameManager.AddOpeningDifficultySetting(languageCard, () => {
            var error = new AcceptDialog { OkButtonText = Loc.Tr("ui.ok"), DialogText = Loc.Tr("save.write_failed") };
            panel.AddChild(error);
            error.Confirmed += error.QueueFree;
            error.Canceled += error.QueueFree;
            error.PopupCentered();
        });

        var display = Section(body, "set.video_section");
        var modes = new HFlowContainer { Name = "SettingsDisplayMode" };
        var group = new ButtonGroup();
        var resolution = new Button { Name = "SettingsResolution",
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        WorkspaceUi.ButtonStyle(resolution);
        var hint = WorkspaceUi.Text(GlobalSettings.DisplayHint, 12, WorkspaceUi.Muted);
        var modeButtons = new Dictionary<int, Button>();
        void ApplyMode(int mode)
        {
            GlobalSettings.DisplayMode = mode;
            modeButtons[mode].ButtonPressed = true;
            GlobalSettings.ApplyDisplay(panel.GetWindow());
            GlobalSettings.Save();
        }
        foreach (var (index, label) in GlobalSettings.DisplayModes)
        {
            var choice = new Button { Name = $"Mode{index}", Text = Loc.Tr(label),
                ToggleMode = true, ButtonGroup = group, ButtonPressed = index == GlobalSettings.DisplayMode };
            choice.AddThemeFontSizeOverride("font_size", 13);
            void Style() => WorkspaceUi.ButtonStyle(choice, primary: choice.ButtonPressed);
            Style();
            choice.Toggled += selected =>
            {
                Style();
                if (!selected || GlobalSettings.DisplayMode == index) return;
                ApplyMode(index);
            };
            modeButtons.Add(index, choice);
            modes.AddChild(choice);
        }
        Row(scroll, display, "set.display", modes);
        Row(scroll, display, "set.resolution", resolution);
        display.AddChild(hint);
        if (changeUiScale != null)
        {
            var percents = GlobalSettings.UiScalePercents;
            var scale = Option("SettingsUiScale", Array.ConvertAll(percents, percent => $"{percent}%"),
                Array.IndexOf(percents, GlobalSettings.SelectedUiScalePercent()));
            scale.ItemSelected += index =>
            {
                scale.GetPopup().Hide();
                changeUiScale(percents[(int)index]);
                GlobalSettings.Save();
            };
            Row(scroll, display, "set.ui_scale", scale);
        }
        var fps = Option("SettingsFps", Array.ConvertAll(GlobalSettings.FpsOptions,
            value => value == 0 ? Loc.Tr("set.fps_unlimited") : Loc.TrF("set.fps_fmt", value)),
            Math.Max(0, Array.IndexOf(GlobalSettings.FpsOptions, GlobalSettings.FpsCap)));
        fps.ItemSelected += index =>
        {
            Engine.MaxFps = GlobalSettings.FpsCap = GlobalSettings.FpsOptions[index];
            GlobalSettings.Save();
        };
        Row(scroll, display, "set.fps", fps);
        Toggle(scroll, display, "set.vsync", GlobalSettings.VSync, enabled =>
        {
            GlobalSettings.VSync = enabled;
            DisplayServer.WindowSetVsyncMode(enabled ? DisplayServer.VSyncMode.Enabled : DisplayServer.VSyncMode.Disabled);
        });

        var campus = Option("CampusQuality", new[] { Loc.Tr("campus.standard"), Loc.Tr("campus.high") }, GlobalSettings.CampusQuality-1);
        campus.ItemSelected += index => { GlobalSettings.CampusQuality = (int)index+1; GlobalSettings.Save(); };
        Row(scroll, display, "campus.view", campus);
        Toggle(scroll, display, "set.crt_scanlines", GlobalSettings.CrtScanlines, enabled => GlobalSettings.CrtScanlines = enabled);

        var notifications = Section(body, "set.notifications");
        PopupPreference(scroll, notifications, "SettingsPageGuides", "set.page_guides", "set.page_guides_auto",
            GlobalSettings.WindowGuidesEnabled, enabled => GlobalSettings.WindowGuidesEnabled = enabled);
        PopupPreference(scroll, notifications, "SettingsReportPopups", "set.report_popups", "set.report_popups_auto",
            GlobalSettings.ReportPopupsEnabled, enabled => GlobalSettings.ReportPopupsEnabled = enabled);

        var audio = Section(body, "set.audio_section");
        Toggle(scroll, audio, "set.sound", GlobalSettings.SoundEnabled, enabled => { GlobalSettings.SoundEnabled = enabled; audioChanged(); });
        Volume(scroll, audio, "set.sound_volume", GlobalSettings.SoundVolume, value => { GlobalSettings.SoundVolume = value; audioChanged(); });
        Toggle(scroll, audio, "set.music", GlobalSettings.MusicEnabled, enabled => { GlobalSettings.MusicEnabled = enabled; audioChanged(); });
        Volume(scroll, audio, "set.music_volume", GlobalSettings.MusicVolume, value => { GlobalSettings.MusicVolume = value; audioChanged(); });

        var saves = Section(body, "set.save_section");
        var interval = new SpinBox { Name = "SettingsAutoSave", MinValue = 1, MaxValue = 24, Step = 1,
            Value = GlobalSettings.AutoSaveIntervalMonths, Editable = GlobalSettings.AutoSaveEnabled };
        interval.ValueChanged += value => { GlobalSettings.AutoSaveIntervalMonths = (int)value; GlobalSettings.Save(); };
        Toggle(scroll, saves, "set.autosave", GlobalSettings.AutoSaveEnabled, enabled =>
        {
            GlobalSettings.AutoSaveEnabled = enabled;
            interval.Editable = enabled;
        });
        Row(scroll, saves, "set.autosave_interval", interval);
        var clearCache = WorkspaceUi.ActionButton(Loc.Tr("cache.clear"), () => ConfirmClearCache(panel), caution: true);
        clearCache.Name = "SettingsClearCache";
        saves.AddChild(clearCache);
        var custom = ModBridge.GetCustomSettings();
        if (controls != null || custom.Count > 0)
        {
            var mods = Section(body, "set.mod_section");
            if (controls != null)
            {
                var sandbox = Option("SettingsSandbox", new[] { Loc.Tr("sandbox.mode_open"), Loc.Tr("sandbox.mode_strict"), Loc.Tr("sandbox.mode_absolute") }, (int)ModSandbox.Mode);
                sandbox.ItemSelected += index => ModSandbox.SetDefaultMode((ModSandbox.SandboxMode)index);
                Row(scroll, mods, "sandbox.mode_label", sandbox);
            }
            foreach (var setting in custom)
            {
                if (!ModBridge.SettingRendererAlive(setting.render)) continue;
                mods.AddChild(WorkspaceUi.Text(Loc.Tr(setting.label), 14));
                try { setting.render.Call(mods, 34f); }
                catch (Exception ex) { GD.PrintErr($"[ModSetting] {setting.id} render error: {ex.Message}"); }
            }
        }
        AttachVisualPreferences(body, scroll);
        var keys = Section(body, "desk.controls");
        var pickers = new System.Collections.Generic.Dictionary<string, OptionButton>();
        void BindKey(string action, string caption)
        {
            var choices = DeskShortcuts.Choices;
            var picker = Option("Shortcut_" + action, Array.ConvertAll(choices, key => key == Key.None ? Loc.Tr("set.autosave_off") : OS.GetKeycodeString(key)),
                Array.IndexOf(choices, DeskShortcuts.Bindings[action]));
            pickers.Add(action, picker);
            picker.ItemSelected += index =>
            {
                DeskShortcuts.Bindings[action] = choices[index];
                RefreshChoices();
                GlobalSettings.Save();
            };
            Row(scroll, keys, caption, picker);
        }
        void RefreshChoices()
        {
            foreach (var (id, picker) in pickers)
                for (int i = 1; i < DeskShortcuts.Choices.Length; i++)
                    picker.SetItemDisabled(i, DeskShortcuts.Bindings[id] != DeskShortcuts.Choices[i] && DeskShortcuts.Bindings.ContainsValue(DeskShortcuts.Choices[i]));
        }
        BindKey(DeskShortcuts.Month, "interface.month.step");
        BindKey(DeskShortcuts.AlternateMonth, "interface.month.alternate");
        BindKey(DeskShortcuts.Cards, "card.drawer_title");
        BindKey(DeskShortcuts.QuickSave, "interface.save.quick");
        RefreshChoices();
        if (controls != null)
            foreach (var key in controls)
                if (!key.TrimStart().StartsWith("C ", StringComparison.Ordinal)) keys.AddChild(WorkspaceUi.Text(key, 13, WorkspaceUi.Muted));

        var closeButton = WorkspaceUi.ActionButton(Loc.Tr("menu.close"), done, primary: true);
        panel.AddChild(closeButton);
        closeButton.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomRight);
        closeButton.OffsetLeft = -126;
        closeButton.OffsetRight = -18;
        closeButton.OffsetTop = -47;
        closeButton.OffsetBottom = -12;
        scroll.OffsetBottom = -58;
        LanguageBrowser.Attach(panel, scroll, closeButton, language, languageChanged);
        AttachResolutionPage(panel, scroll, closeButton, resolution, hint, ApplyMode, modeButtons[0]);
        return panel;
    }

    private static void ConfirmClearCache(DragPanel panel)
    {
        var confirm = new ConfirmationDialog { Title = Loc.Tr("cache.clear"), DialogText = Loc.Tr("cache.confirm"),
            OkButtonText = Loc.Tr("ui.confirm"), CancelButtonText = Loc.Tr("ui.cancel"), DialogAutowrap = true };
        panel.AddChild(confirm);
        confirm.Canceled += confirm.QueueFree;
        confirm.Confirmed += () =>
        {
            confirm.QueueFree();
            bool cleared = WorldAnnualCacheStore.ClearHistory();
            var result = new AcceptDialog { Title = Loc.Tr("cache.clear"), OkButtonText = Loc.Tr("ui.ok"),
                DialogText = cleared ? Loc.Tr("cache.done") : Loc.Tr("cache.failed"), DialogAutowrap = true };
            panel.AddChild(result);
            result.Confirmed += result.QueueFree;
            result.Canceled += result.QueueFree;
            result.PopupCenteredClamped(new Vector2I(460, 160));
        };
        confirm.PopupCenteredClamped(new Vector2I(460, 180));
    }

    private static void AttachVisualPreferences(VBoxContainer body, ScrollContainer scroll)
    {
        var slot = WorkspaceUi.Stack();
        slot.Name = "VisualPreferences";
        slot.Hide();
        body.AddChild(slot);
        ModVisualRegistry.Preference[] rendered = [];
        var editors = new Dictionary<string, (Control Control, Action Sync)>(StringComparer.Ordinal);
        StudioVisualPresentation.Observe(slot, () =>
        {
            var preferences = ModVisualRegistry.Preferences();
            // A value change updates existing editors without disrupting keyboard focus or scroll position.
            if (preferences.SequenceEqual(rendered))
            {
                foreach (var editor in editors.Values) editor.Sync();
                return;
            }
            var focus = slot.GetViewport().GuiGetFocusOwner();
            string focusedId = editors.FirstOrDefault(pair => pair.Value.Control == focus).Key;
            rendered = preferences;
            editors.Clear();
            StudioVisualPresentation.Clear(slot);
            slot.Visible = preferences.Length > 0;
            var groups = new Dictionary<(ModVisualRegistry.Owner, string), VBoxContainer>();
            foreach (var setting in preferences)
            {
                var schema = setting.Schema;
                string groupKey = ModVisualRegistry.Str(schema, "group_key");
                var groupId = (groupKey.Length == 0 ? null : setting.Owner, groupKey);
                if (!groups.TryGetValue(groupId, out var card))
                {
                    card = WorkspaceUi.Card(slot);
                    WorkspaceUi.Heading(card, groupKey.Length == 0 ? Loc.Tr("set.mod_section") : ModVisualRegistry.Text(setting.Owner, groupKey));
                    groups.Add(groupId, card);
                }
                string title = ModVisualRegistry.Text(setting.Owner, ModVisualRegistry.Str(schema, "label_key", setting.Id));
                Control editor;
                Action sync;
                if (ModVisualRegistry.Str(schema, "kind") == "bool")
                {
                    var change = new CheckBox { Text = Loc.Tr("set.sound_enable"), CustomMinimumSize = new(0, 32) };
                    Theme.StyleToggle(change);
                    sync = () => change.SetPressedNoSignal(ModVisualRegistry.GetPreference(setting.Id).AsBool());
                    change.Toggled += value => { if (!ModVisualRegistry.SetPreference(setting.Id, value)) sync(); };
                    editor = change;
                }
                else
                {
                    var options = ModVisualRegistry.Value(schema, "options").AsGodotArray();
                    var keys = new string[options.Count];
                    var titles = new string[options.Count];
                    for (int i = 0; i < options.Count; i++)
                    {
                        var option = options[i].AsGodotDictionary();
                        keys[i] = ModVisualRegistry.Str(option, "id");
                        titles[i] = ModVisualRegistry.Text(setting.Owner, ModVisualRegistry.Str(option, "label_key", keys[i]));
                    }
                    var change = Option("VisualChoice", titles, -1);
                    sync = () => change.Select(Array.IndexOf(keys, ModVisualRegistry.GetPreference(setting.Id).AsString()));
                    change.ItemSelected += index => { if (!ModVisualRegistry.SetPreference(setting.Id, keys[(int)index])) sync(); };
                    editor = change;
                }
                editor.AccessibilityName = title;
                editor.AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled;
                editor.SetMeta("preference_id", setting.Id);
                editors.Add(setting.Id, (editor, sync));
                Row(scroll, card, title, editor, localized: true);
                string noteKey = ModVisualRegistry.Str(schema, "note_key");
                if (noteKey.Length > 0)
                {
                    string note = ModVisualRegistry.Text(setting.Owner, noteKey);
                    editor.AccessibilityDescription = note;
                    var caption = WorkspaceUi.Text(note, 12, WorkspaceUi.Muted);
                    caption.AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled;
                    card.AddChild(caption);
                }
                sync();
            }
            if (focusedId != null && editors.TryGetValue(focusedId, out var replacement) && replacement.Control.IsVisibleInTree())
                replacement.Control.GrabFocus();
        });
    }

    private static void AttachResolutionPage(DragPanel panel, ScrollContainer settings, Button close, Button entry,
        Label hint, Action<int> applyMode, Button windowed)
    {
        // Keep the long list inside the sheet, away from popup window edges and shadows.
        var page = new PanelContainer { Name = "ResolutionPage", Visible = false };
        panel.AddChild(page);
        page.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        page.OffsetLeft = ContentInset;
        page.OffsetRight = -ContentInset;
        page.OffsetTop = settings.OffsetTop;
        page.OffsetBottom = -16;
        settings.Resized += () => page.OffsetTop = settings.OffsetTop;

        void Back()
        {
            page.Hide();
            settings.Show();
            close.Show();
            if (entry.IsVisibleInTree()) entry.GrabFocus();
        }
        UiEscape.Bind(page, Back);
        var body = WorkspaceUi.Stack(9);
        page.AddChild(body);
        var toolbar = new HBoxContainer();
        body.AddChild(toolbar);
        var back = WorkspaceUi.ActionButton(Loc.Tr("ui.back"), Back);
        toolbar.AddChild(back);
        var heading = WorkspaceUi.Text(Loc.Tr("set.resolution"), 20);
        heading.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        heading.AutowrapMode = TextServer.AutowrapMode.Off;
        heading.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        heading.VerticalAlignment = VerticalAlignment.Center;
        toolbar.AddChild(heading);

        var scroll = new ScrollContainer { Name = "ResolutionScroll", FollowFocus = true,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        body.AddChild(scroll);
        var list = WorkspaceUi.Stack(4);
        scroll.AddChild(list);
        var full = new Button { Name = "ResolutionFullscreen", TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        list.AddChild(full);
        list.AddChild(WorkspaceUi.Text(Loc.Tr("set.window"), 14, WorkspaceUi.Muted));
        var choices = new Dictionary<int, Button>();
        for (int i = GlobalSettings.AutomaticResolution; i < GlobalSettings.ResNames.Length; i++)
        {
            int index = i;
            bool automatic = index == GlobalSettings.AutomaticResolution;
            var choice = new Button { Name = automatic ? "ResolutionAuto" : $"Resolution{index}",
                Text = automatic ? Loc.Tr("r2.u01.auto") : GlobalSettings.ResNames[index],
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
            choices.Add(index, choice);
            list.AddChild(choice);
            choice.Pressed += () =>
            {
                GlobalSettings.Resolution = index;
                Back();
                applyMode(0);
                Refresh();
            };
        }
        Button Current() => GlobalSettings.IsFullscreen ? full : choices[GlobalSettings.Resolution];
        void Refresh()
        {
            if (!panel.IsInsideTree()) return;
            var root = panel.GetTree().Root;
            var pixels = GlobalSettings.DesktopSize(root.CurrentScreen);
            string desktop = $"{pixels.X}x{pixels.Y}";
            full.Text = $"{Loc.Tr("set.fullscreen")}  ·  {desktop}";
            entry.Text = GlobalSettings.IsFullscreen ? desktop : GlobalSettings.Resolution == GlobalSettings.AutomaticResolution
                ? Loc.Tr("r2.u01.auto") : GlobalSettings.ResNames[GlobalSettings.Resolution];
            hint.Text = GlobalSettings.DisplayHint;
            if (!GlobalSettings.IsFullscreen)
                hint.Text += $"  {Loc.Tr("set.window")}  {root.Size.X}x{root.Size.Y}";
        }
        full.Pressed += () => { Back(); applyMode(2); Refresh(); };
        panel.TreeEntered += () =>
        {
            var root = panel.GetTree().Root;
            root.SizeChanged += Refresh;
            panel.TreeExiting += () => root.SizeChanged -= Refresh;
            Refresh();
        };
        panel.VisibilityChanged += Refresh;
        windowed.Toggled += _ => Callable.From(Refresh).CallDeferred();
        entry.Pressed += () =>
        {
            Refresh();
            var root = panel.GetTree().Root;
            bool framed = root.Mode == Window.ModeEnum.Windowed;
            var frame = framed ? (root.GetSizeWithDecorations() - root.Size).Max(Vector2I.Zero) : Vector2I.Zero;
            var available = DisplayServer.ScreenGetUsableRect(root.CurrentScreen).Size - frame;
            foreach (var (index, button) in choices)
            {
                if (index == GlobalSettings.AutomaticResolution) continue;
                var size = GlobalSettings.Resolutions[index];
                var fit = GlobalSettings.FitWindow(size, available);
                button.Text = GlobalSettings.ResNames[index];
                if (fit != size || (!framed && (size.X >= available.X || size.Y >= available.Y)))
                    button.Text += framed ? $"  →  {fit.X}x{fit.Y}" : $"  →  {Loc.Tr("r2.u01.auto")}";
            }
            settings.Hide();
            close.Hide();
            page.Show();
            var current = Current();
            WorkspaceUi.ButtonStyle(full, primary: current == full);
            foreach (var choice in choices.Values) WorkspaceUi.ButtonStyle(choice, primary: choice == current);
            current.GrabFocus();
            scroll.CallDeferred(ScrollContainer.MethodName.EnsureControlVisible, current);
        };
        panel.VisibilityChanged += () => { if (!panel.Visible && page.Visible && !panel.IsMinimized) Back(); };
    }

    private static VBoxContainer Section(VBoxContainer body, string key)
    {
        var card = WorkspaceUi.Card(body);
        WorkspaceUi.Heading(card, Loc.Tr(key));
        return card;
    }

    private static OptionButton Option(string name, string[] options, int index)
    {
        var option = new OptionButton { Name = name, FitToLongestItem = false,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        foreach (var item in options) option.AddItem(item);
        option.Selected = index;
        WorkspaceUi.ButtonStyle(option);
        return option;
    }

    private static void PopupPreference(ScrollContainer scroll, VBoxContainer card, string name, string label, string automatic, bool enabled, Action<bool> apply)
    {
        var option = Option(name, new[] { Loc.Tr(automatic), Loc.Tr("set.never_prompt") }, enabled ? 0 : 1);
        option.ItemSelected += index => { apply(index == 0); GlobalSettings.Save(); };
        option.TextOverrunBehavior = TextServer.OverrunBehavior.NoTrimming;
        var font = option.GetThemeFont("font");
        int fontSize = option.GetThemeFontSize("font_size");
        float textWidth = Mathf.Max(font.GetStringSize(option.GetItemText(0), fontSize: fontSize).X,
            font.GetStringSize(option.GetItemText(1), fontSize: fontSize).X);
        float preferredWidth = Mathf.Ceil(textWidth) + option.GetThemeStylebox("normal").GetMinimumSize().X
            + option.GetThemeIcon("arrow").GetWidth() + option.GetThemeConstant("h_separation");
        option.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        Row(scroll, card, label, option, preferredWidth);
    }

    private static void Row(ScrollContainer scroll, VBoxContainer card, string key, Control value, float preferredWidth = 160, bool localized = false)
    {
        var row = new BoxContainer { CustomMinimumSize = new(0, 34) };
        var label = WorkspaceUi.Text(localized ? key : Loc.Tr(key), 14);
        if (localized) label.AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled;
        label.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(label);
        value.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        row.AddChild(value);
        card.AddChild(row);

        var font = label.GetThemeFont("font");
        float labelWidth = Mathf.Max(132, Mathf.Ceil(font.GetStringSize(label.Text, fontSize: label.GetThemeFontSize("font_size")).X));
        var panel = scroll.GetParent<DragPanel>();
        float cardPadding = card.GetParent<PanelContainer>().GetThemeStylebox("panel").GetMinimumSize().X;
        void FitRow()
        {
            // Use the window's available width even when this row's minimum widens the scroll area.
            float scrollBarWidth = scroll.GetVScrollBar().GetCombinedMinimumSize().X;
            float available = panel.Size.X - 2 * ContentInset - cardPadding - scrollBarWidth;
            float valueWidth = Mathf.Max(preferredWidth, value.GetCombinedMinimumSize().X);
            bool stacked = available < labelWidth + 12 + valueWidth;
            row.Vertical = stacked;
            row.AddThemeConstantOverride("separation", stacked ? 4 : 12);
            label.CustomMinimumSize = new(stacked ? 0 : labelWidth, 0);
        }
        panel.Resized += FitRow;
        row.TreeExiting += () => panel.Resized -= FitRow;
        FitRow();
    }

    private static void Toggle(ScrollContainer scroll, VBoxContainer card, string key, bool initial, Action<bool> apply)
    {
        var toggle = new CheckBox { Name = key.Replace('.', '_'), ButtonPressed = initial, Text = Loc.Tr("set.sound_enable"), CustomMinimumSize = new(0, 32) };
        Theme.StyleToggle(toggle);
        toggle.Toggled += enabled => { apply(enabled); GlobalSettings.Save(); };
        Row(scroll, card, key, toggle);
    }

    private static void Volume(ScrollContainer scroll, VBoxContainer card, string key, float initial, Action<float> apply)
    {
        var group = new HBoxContainer();
        group.AddThemeConstantOverride("separation", 12);
        var slider = new HSlider { MinValue = 0, MaxValue = 100, Value = initial, CustomMinimumSize = new(96, 22),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        var percent = WorkspaceUi.Text($"{initial:0}%", 13, WorkspaceUi.Muted);
        percent.AutowrapMode = TextServer.AutowrapMode.Off;
        percent.CustomMinimumSize = new(56, 0);
        percent.HorizontalAlignment = HorizontalAlignment.Right;
        percent.VerticalAlignment = VerticalAlignment.Center;
        slider.ValueChanged += value =>
        {
            percent.Text = $"{value:0}%";
            apply((float)value);
            GlobalSettings.Save();
        };
        group.AddChild(slider);
        group.AddChild(percent);
        Row(scroll, card, key, group);
    }
}
