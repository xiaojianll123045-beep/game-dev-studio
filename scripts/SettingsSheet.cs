using System;
using Godot;

internal static class SettingsSheet
{
    internal static DragPanel Build(Vector2 viewport, Action close, Action audioChanged,
        Action<int> languageChanged, string[] controls = null)
    {
        var size = new Vector2(590, 592).Min(viewport - new Vector2(32, 32));
        var panel = new DragPanel { Name = "SettingsSheet", Position = ((viewport - size) / 2).Round(),
            Size = size, MinimumWindowSize = new(400, 280), DragZoneHeight = 46, ClipContents = true };
        Action done = () => { GlobalSettings.Save(); close(); };
        var body = WorkspaceUi.SheetBody(panel, Loc.Tr("set.title"), done, out var scroll);

        var languageCard = Section(body, "set.general_section");
        var language = new Button { Name = "SettingsLanguage", AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
            Alignment = HorizontalAlignment.Left, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        WorkspaceUi.ButtonStyle(language);
        language.CustomMinimumSize = new(0, 44);
        languageCard.AddChild(language);

        var display = Section(body, "set.video_section");
        var modes = new HFlowContainer { Name = "SettingsDisplayMode" };
        var group = new ButtonGroup();
        var resolution = Option("SettingsResolution", GlobalSettings.ResNames, GlobalSettings.Resolution);
        var hint = WorkspaceUi.Text(GlobalSettings.DisplayHint, 12, WorkspaceUi.Muted);
        resolution.Disabled = GlobalSettings.UsesDesktopResolution;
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
                GlobalSettings.DisplayMode = index;
                resolution.Disabled = GlobalSettings.UsesDesktopResolution;
                hint.Text = GlobalSettings.DisplayHint;
                GlobalSettings.ApplyDisplay(panel.GetWindow());
                GlobalSettings.Save();
            };
            modes.AddChild(choice);
        }
        resolution.ItemSelected += index =>
        {
            resolution.GetPopup().Hide();
            GlobalSettings.Resolution = (int)index;
            GlobalSettings.ApplyDisplay(panel.GetWindow());
            GlobalSettings.Save();
        };
        Row(display, "set.display", modes);
        Row(display, "set.resolution", resolution);
        display.AddChild(hint);
        var fps = Option("SettingsFps", Array.ConvertAll(GlobalSettings.FpsOptions,
            value => value == 0 ? Loc.Tr("set.fps_unlimited") : Loc.TrF("set.fps_fmt", value)),
            Math.Max(0, Array.IndexOf(GlobalSettings.FpsOptions, GlobalSettings.FpsCap)));
        fps.ItemSelected += index =>
        {
            Engine.MaxFps = GlobalSettings.FpsCap = GlobalSettings.FpsOptions[index];
            GlobalSettings.Save();
        };
        Row(display, "set.fps", fps);
        Toggle(display, "set.vsync", GlobalSettings.VSync, enabled =>
        {
            GlobalSettings.VSync = enabled;
            DisplayServer.WindowSetVsyncMode(enabled ? DisplayServer.VSyncMode.Enabled : DisplayServer.VSyncMode.Disabled);
        });

        var notifications = Section(body, "set.notifications");
        PopupPreference(notifications, "SettingsPageGuides", "set.page_guides", "set.page_guides_auto",
            GlobalSettings.WindowGuidesEnabled, enabled => GlobalSettings.WindowGuidesEnabled = enabled);
        PopupPreference(notifications, "SettingsReportPopups", "set.report_popups", "set.report_popups_auto",
            GlobalSettings.ReportPopupsEnabled, enabled => GlobalSettings.ReportPopupsEnabled = enabled);

        var audio = Section(body, "set.audio_section");
        Toggle(audio, "set.sound", GlobalSettings.SoundEnabled, enabled => { GlobalSettings.SoundEnabled = enabled; audioChanged(); });
        Volume(audio, "set.sound_volume", GlobalSettings.SoundVolume, value => { GlobalSettings.SoundVolume = value; audioChanged(); });
        Toggle(audio, "set.music", GlobalSettings.MusicEnabled, enabled => { GlobalSettings.MusicEnabled = enabled; audioChanged(); });
        Volume(audio, "set.music_volume", GlobalSettings.MusicVolume, value => { GlobalSettings.MusicVolume = value; audioChanged(); });

        var saves = Section(body, "set.save_section");
        var autoSave = Option("SettingsAutoSave", Array.ConvertAll(GlobalSettings.AutoSaveNames, Loc.Tr),
            GlobalSettings.AutoSaveEnabled ? Math.Max(0, Array.IndexOf(GlobalSettings.AutoSaveValues, GlobalSettings.AutoSaveIntervalMonths)) : 0);
        autoSave.ItemSelected += index =>
        {
            GlobalSettings.AutoSaveIntervalMonths = GlobalSettings.AutoSaveValues[index];
            GlobalSettings.AutoSaveEnabled = index > 0;
            GlobalSettings.Save();
        };
        Row(saves, "set.autosave", autoSave);
        var custom = ModBridge.GetCustomSettings();
        if (controls != null || custom.Count > 0)
        {
            var mods = Section(body, "set.mod_section");
            if (controls != null)
            {
                var sandbox = Option("SettingsSandbox", new[] { Loc.Tr("sandbox.mode_open"), Loc.Tr("sandbox.mode_strict"), Loc.Tr("sandbox.mode_absolute") }, (int)ModSandbox.Mode);
                sandbox.ItemSelected += index => ModSandbox.SetDefaultMode((ModSandbox.SandboxMode)index);
                Row(mods, "sandbox.mode_label", sandbox);
            }
            foreach (var setting in custom)
            {
                if (!ModBridge.SettingRendererAlive(setting.render)) continue;
                mods.AddChild(WorkspaceUi.Text(Loc.Tr(setting.label), 14));
                try { setting.render.Call(mods, 34f); }
                catch (Exception ex) { GD.PrintErr($"[ModSetting] {setting.id} render error: {ex.Message}"); }
            }
        }
        if (controls != null)
        {
            var keys = Section(body, "desk.controls");
            foreach (var key in controls) keys.AddChild(WorkspaceUi.Text(key, 13, WorkspaceUi.Muted));
        }

        var closeButton = WorkspaceUi.ActionButton(Loc.Tr("menu.close"), done, primary: true);
        panel.AddChild(closeButton);
        closeButton.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomRight);
        closeButton.OffsetLeft = -126;
        closeButton.OffsetRight = -18;
        closeButton.OffsetTop = -47;
        closeButton.OffsetBottom = -12;
        scroll.OffsetBottom = -58;
        LanguageBrowser.Attach(panel, scroll, closeButton, language, languageChanged);
        return panel;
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

    private static void PopupPreference(VBoxContainer card, string name, string label, string automatic, bool enabled, Action<bool> apply)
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
        Row(card, label, option, preferredWidth);
    }

    private static void Row(VBoxContainer card, string key, Control value, float preferredWidth = 160)
    {
        var row = new BoxContainer { CustomMinimumSize = new(0, 34) };
        var label = WorkspaceUi.Text(Loc.Tr(key), 14);
        label.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(label);
        value.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        row.AddChild(value);
        card.AddChild(row);

        var font = label.GetThemeFont("font");
        float labelWidth = Mathf.Max(132, Mathf.Ceil(font.GetStringSize(label.Text, fontSize: label.GetThemeFontSize("font_size")).X));
        void FitRow()
        {
            bool stacked = card.Size.X < labelWidth + 12 + preferredWidth;
            row.Vertical = stacked;
            row.AddThemeConstantOverride("separation", stacked ? 4 : 12);
            label.CustomMinimumSize = new(stacked ? 0 : labelWidth, 0);
        }
        card.Resized += FitRow;
        FitRow();
    }

    private static void Toggle(VBoxContainer card, string key, bool initial, Action<bool> apply)
    {
        var toggle = new CheckBox { Name = key.Replace('.', '_'), ButtonPressed = initial, Text = Loc.Tr("set.sound_enable"), CustomMinimumSize = new(0, 32) };
        Theme.StyleToggle(toggle);
        toggle.Toggled += enabled => { apply(enabled); GlobalSettings.Save(); };
        Row(card, key, toggle);
    }

    private static void Volume(VBoxContainer card, string key, float initial, Action<float> apply)
    {
        var group = new HBoxContainer();
        group.AddThemeConstantOverride("separation", 8);
        var slider = new HSlider { MinValue = 0, MaxValue = 100, Value = initial,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
        var percent = WorkspaceUi.Text($"{initial:0}%", 13, WorkspaceUi.Muted);
        percent.CustomMinimumSize = new(43, 0);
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
        Row(card, key, group);
    }
}
