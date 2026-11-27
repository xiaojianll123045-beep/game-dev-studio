using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class MenuManager : Node
{
	private CanvasLayer _canvas;
	private Panel _settingsPanel, _aboutPanel, _thanksPanel, _loadPanel;
	private Control _ui;
	private StudioMenuHome _home;
	private ColorRect _scrim;
	private Panel _activePanel;
	private Window _menuWindow;
	private Vector2I _oldCanvasSize;
	private Window.ContentScaleAspectEnum _oldCanvasAspect;
	private OptionButton _modeBtn, _resBtn;
	private CheckBox _vsyncCb;
	private AudioStreamPlayer _menuMusic;
	private string _menuTrack = "";

	private int _resIdx = 4;
	private int _modeIdx = 1;
	private int _fpsCap = 0;
	private bool _vsync = true;
	private float _uiScale = 1.0f;

	// ── UI 缩放：Control.Scale + PivotOffset，所有子控件自动等比缩放 ──

	public override void _Ready()
	{
		// ═══════════ 沙箱—必须第一个初始化，在所有系统之前 ═══════════
		ModSandbox.Init();

		_canvas = new CanvasLayer();
		AddChild(_canvas);
		_ui = new Control();
		_ui.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
		_canvas.AddChild(_ui);
		// 预注册 ModBridge 单例让 DLC 脚本能在菜单时注册设置项
		if (Engine.HasSingleton("ModBridge") == false)
		{
			var tempBridge = new ModBridge();
			Engine.RegisterSingleton("ModBridge", tempBridge);
			_canvas.AddChild(tempBridge);  // 加入场景树让子节点能启动 Timer
		}

		GlobalSettings.Load();
		RecordCollection.LoadProfile();
		EndingAlbum.QueueSteamAchievements();

		Loc.Init();
		LoadMenuTranslations();
		RefreshManifestText();

		_uiScale = 1.0f; // UI 缩放已隐藏
		_resIdx = GlobalSettings.Resolution;
		_modeIdx = GlobalSettings.DisplayMode;
		_fpsCap = GlobalSettings.FpsCap;
		_vsync = GlobalSettings.VSync;
		GlobalSettings.ApplyAll();
		_menuWindow = GetWindow();
		_oldCanvasSize = _menuWindow.ContentScaleSize;
		_oldCanvasAspect = _menuWindow.ContentScaleAspect;
		_menuWindow.ContentScaleSize = new(960, 720);
		_menuWindow.ContentScaleAspect = Window.ContentScaleAspectEnum.Expand;
		BuildUI();
		if (_loadFailed)
		{
			_loadFailed = false;
			ShowLoadFailure();
		}


		// 主菜单 BGM（受全局音乐设置控制）
		_menuMusic = new AudioStreamPlayer { Name = "MenuMusic", VolumeDb = -6f, Bus = "Master" };
		AddChild(_menuMusic);
		_menuMusic.Finished += ApplyMusicVol;
		string id = RecordCollection.Selected;
		if (string.IsNullOrEmpty(id) || !SetMenuTrack(id, false)) SetMenuTrack("", false);
	}

	private bool SetMenuTrack(string id, bool save)
	{
		if (id.Length > 0 && !RecordCollection.Owns(id)) return false;
		string path = RecordCollection.PathFor(id);
		var stream = ResourceLoader.Exists(path) ? GD.Load<AudioStream>(path) : null;
		if (stream == null) { GD.PushWarning($"Menu music unavailable: {path}"); return false; }
		if (save && !RecordCollection.Select(id)) return false;
		_menuMusic.Stream = stream;
		_menuTrack = id;
		ApplyMusicVol();
		return true;
	}

	public override void _Notification(int what)
	{
		if (what == NotificationUnpaused) ApplyMusicVol();
	}

	private void ApplyMusicVol()
	{
		if (_menuMusic?.Stream == null) return;
		if (GlobalSettings.MusicEnabled && GlobalSettings.SoundEnabled && GlobalSettings.MusicVolume > 0)
		{
			float mv = GlobalSettings.MusicVolume / 100f * 80f - 80f;
			_menuMusic.VolumeDb = mv;
			if (!_menuMusic.Playing) _menuMusic.Play();
		}
		else { _menuMusic.Stop(); }
	}

	public override void _Input(InputEvent @event)
	{
		if (@event is not InputEventKey { Keycode: Key.Escape } key) return;
		if (_menuLogOverlay == null)
		{
			SyncPanels(); // A sheet may open or queue deletion before the deferred focus update.
			if (_activePanel == null) return;
		}
		if (key.Pressed && !key.Echo)
		{
			if (_menuLogOverlay != null) CloseMenuLog();
			else CloseTopPanel();
		}
		GetViewport().SetInputAsHandled();
	}

	public override void _UnhandledInput(InputEvent @event)
	{
		var args = ModMethodOverride.Args(("event", @event));
		ModMethodOverride.CallVoid("menumanager_unhandled_input", args, () =>
		{
			if (@event is InputEventKey { Keycode: Key.F9, Pressed: true }) ShowMenuModLog();
		});
	}

	private void CloseTopPanel()
	{
		if (_activePanel == null || !GodotObject.IsInstanceValid(_activePanel)) return;
		if (_activePanel == _settingsPanel) { _settingsPanel.Hide(); GlobalSettings.Save(); }
		else if (_activePanel == _loadPanel || _activePanel == _aboutPanel) _activePanel.Hide();
		else if (_activePanel == _thanksPanel) { _thanksPanel.QueueFree(); _thanksPanel = null; }
		else if (_activePanel.HasMeta("menu_dismissible")) _activePanel.QueueFree();
	}

	private Label MkLabel(string text, float x, float y, float w, float h, float fs, Color color, HorizontalAlignment ha = HorizontalAlignment.Left)
	{
		var l = new Label { Text = text, Position = new(x, y), Size = new(w, h), HorizontalAlignment = ha };
		l.AddThemeFontSizeOverride("font_size", (int)fs);
		l.AddThemeColorOverride("font_color", color);
		return l;
	}

	private Panel MkPanel(float x, float y, float w, float h)
	{
		var p = new Panel { Position = new(x, y), Size = new(w, h) };
		p.AddThemeStyleboxOverride("panel", StudioMenuHome.Box(StudioMenuHome.Paper, StudioMenuHome.Ink));
		return p;
	}

	private static StyleBoxFlat MakeStyle(Color bg, Color border) => new()
	{
		BgColor = new(bg, 0.75f),
		BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1,
		BorderColor = new(border, 0.5f),
		CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4,
		CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4
	};

	private static StyleBoxFlat MkOptBg() => new()
	{
		BgColor = new Color(0.97f, 0.96f, 0.94f, 0.95f),
		BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1,
		BorderColor = new Color(0.55f, 0.55f, 0.55f, 0.4f),
		CornerRadiusTopLeft = 3, CornerRadiusTopRight = 3,
		CornerRadiusBottomLeft = 3, CornerRadiusBottomRight = 3
	};

	public override void _ExitTree()
	{
		if (GodotObject.IsInstanceValid(_menuMusic))
		{
			_menuMusic.Finished -= ApplyMusicVol;
			_menuMusic.Stop();
			_menuMusic.Stream = null;
		}
		if (GodotObject.IsInstanceValid(_menuWindow))
		{
			_menuWindow.ContentScaleSize = _oldCanvasSize;
			_menuWindow.ContentScaleAspect = _oldCanvasAspect;
		}
	}

	private static void LoadMenuTranslations()
	{
		using var file = FileAccess.Open("res://locales/studio_menu.json", FileAccess.ModeFlags.Read);
		if (file == null) return;
		var translations = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(file.GetAsText());
		foreach (var language in translations) Loc.MergeDictionary(language.Key, language.Value);
	}

	// Manifests are cached across scene reloads. Refresh display strings without rerunning DLC scripts.
	private static void RefreshManifestText()
	{
		(string name, string description) Read(string folder, string kind, string id)
		{
			string path = $"{folder}/{kind}_{Loc.CurrentLangCode}.json";
			if (!FileAccess.FileExists(path)) path = $"{folder}/{kind}.json";
			using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
			if (file == null) return (id, "");
			try
			{
				using var doc = System.Text.Json.JsonDocument.Parse(file.GetAsText());
				var root = doc.RootElement;
				string Field(string key, string fallback) => root.TryGetProperty(key, out var value) &&
					value.ValueKind == System.Text.Json.JsonValueKind.String ? value.GetString() : fallback;
				return (Field("name", id), Field("description", ""));
			}
			catch (System.Text.Json.JsonException) { return (id, ""); }
		}
		foreach (var d in DlcManager.Loaded) (d.Name, d.Description) = Read(d.Folder, "dlc", d.Id);
		foreach (var m in ModManager.LoadedMods) (m.Name, m.Description) = Read(m.Folder, "mod", m.Id);
	}

	private void BuildUI()
	{
		if (DlcManager.Loaded.Count == 0) DlcManager.ScanAll();
		var games = new List<DlcManifest>();
		if (DlcManager.EnabledDlcCount > 0 && GodotObject.IsInstanceValid(Services.GameManager))
			games.AddRange(DlcManager.ActiveMinigames.Where(d => DlcManager.IsDlcEnabled(d.Id)));

		_home = new StudioMenuHome { Name = "StudioMenu" };
		_ui.AddChild(_home);
		_home.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
		_home.Build(OnNewGame, OnContinue, OnLoadGame, OnSettings, ShowModList, ShowDlcList, ShowRecordAlbum,
			OnAbout, () => GetTree().Quit(), games.Count == 0 ? null : () => {
				if (games.Count == 1) LaunchMinigameFromMenu(games[0]);
				else ShowMinigamePicker(games);
			});
		RefreshSaveActions();
		_home.RestoreFocus();

		_scrim = new ColorRect { Color = new Color(0.08f, 0.16f, 0.19f, .52f), Visible = false };
		_ui.AddChild(_scrim);
		_scrim.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
		_ui.ChildEnteredTree += child => {
			if (child is not Panel panel) return;
			panel.VisibilityChanged += QueuePanelSync;
			panel.TreeExiting += QueuePanelSync;
			QueuePanelSync();
		};
		_ui.Resized += CenterPanels;
		var center = _ui.Size / 2;
		BuildSettingsPanel(center.X, center.Y);
		BuildAboutPanel(center.X, center.Y);
	}

	private void CenterPanels()
	{
		foreach (var child in _ui.GetChildren())
			if (child is Panel panel)
			{
				if (panel is RecordAlbumMenu album) album.Fit(_ui.Size);
				panel.Position = ((_ui.Size - panel.Size) / 2).Round();
			}
	}

	private void ShowRecordAlbum()
	{
		var album = new RecordAlbumMenu { Name = "RecordAlbum" };
		_ui.AddChild(album);
		album.Build(_menuTrack, id => SetMenuTrack(id, true));
		CenterPanels();
	}

	private void RefreshSaveActions()
	{
		bool canContinue = FindLatestSave() != null;
		bool hasFiles = canContinue || FileAccess.FileExists(GlobalSettings.GetAutoSavePath()) ||
			Enumerable.Range(1, 5).Any(slot => FileAccess.FileExists(GlobalSettings.GetSlotReadPath(slot)));
		_home.SetSaveAvailable(canContinue, hasFiles);
	}
	private void QueuePanelSync() => Callable.From(SyncPanels).CallDeferred();

	private void SyncPanels()
	{
		if (!IsInsideTree() || !_ui.IsInsideTree()) return;
		var panels = _ui.GetChildren().OfType<Panel>().Where(p => p.Visible && !p.IsQueuedForDeletion()).ToList();
		var top = panels.LastOrDefault();
		if (top == _activePanel) return;
		_activePanel = top;
		_scrim.Visible = top != null;
		_home.FocusBehaviorRecursive = top == null ? Control.FocusBehaviorRecursiveEnum.Inherited : Control.FocusBehaviorRecursiveEnum.Disabled;
		if (top == null) { RefreshSaveActions(); _home.RestoreFocus(); return; }
		// Place the backdrop directly below the active sheet, including nested sheets.
		_ui.MoveChild(_scrim, top.GetIndex() - (_scrim.GetIndex() < top.GetIndex() ? 1 : 0));
		foreach (var panel in panels)
			panel.FocusBehaviorRecursive = panel == top ? Control.FocusBehaviorRecursiveEnum.Inherited : Control.FocusBehaviorRecursiveEnum.Disabled;
		var first = top.FindChildren("*", "Control", true, false).OfType<Control>().FirstOrDefault(c =>
			c.IsVisibleInTree() && c.GetFocusModeWithOverride() == Control.FocusModeEnum.All && c is not BaseButton { Disabled: true });
		first?.GrabFocus();
	}

	private void AddSettingRow(Panel parent, string label, float x, float y)
	{
		var l = new Label { Text = label, Position = new(x, y + 1), Size = new(90, 20) };
		l.AddThemeFontSizeOverride("font_size", 11);
		l.AddThemeColorOverride("font_color", new Color(0.15f, 0.18f, 0.22f));
		parent.AddChild(l);
	}

	private void BuildSettingsPanel(float cx, float cy)
	{
		float pw = 540, ph = 660;
		var dp = new DragPanel { Position = new(cx - pw / 2, cy - ph / 2), Size = new(pw, ph) };
		dp.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = Colors.White, CornerRadiusTopLeft = 8, CornerRadiusTopRight = 8, CornerRadiusBottomLeft = 8, CornerRadiusBottomRight = 8, BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1, BorderColor = new Color(0.3f, 0.3f, 0.3f, 0.3f) });
		_settingsPanel = dp;
		_settingsPanel.Visible = false;
		_ui.AddChild(_settingsPanel);

		// 标题栏
		var titleLbl = LUI.Label(Loc.Tr("set.title"), 16, new Color(0.10f, 0.14f, 0.22f));
		titleLbl.Position = new(20, 8);
		_settingsPanel.AddChild(titleLbl);

		// 可滚动内容区域（标题与关闭按钮之间）
		var scroll = new ScrollContainer { Position = new(20, 42), Size = new(pw - 40, ph - 42 - 56) };
		_settingsPanel.AddChild(scroll);

		// 内容根布局
		var root = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
		root.AddThemeConstantOverride("separation", 12);
		scroll.AddChild(root);
		// 上下边距（用空控件撑开）
		root.AddChild(new Control { CustomMinimumSize = new(0, 8) });

		// 每行高度固定 28px（OptionButton 等控件的最小合理高度）
		const float rowH = 34;

		// ── 显示设置 ──
		_modeBtn = MkOpt(new[] { Loc.Tr("set.window"), Loc.Tr("set.borderless"), Loc.Tr("set.fullscreen") }, _modeIdx);
		_modeBtn.ItemSelected += (long i) => ApplyDisplayMode((int)i);
		AddSettingRowLayout(root, Loc.Tr("set.display"), _modeBtn, rowH);
		var hint = new Label { Text = Loc.Tr("set.display_hint"), CustomMinimumSize = new(0, 18), MouseFilter = Control.MouseFilterEnum.Ignore };
		hint.AddThemeFontSizeOverride("font_size", 10);
		hint.AddThemeColorOverride("font_color", new Color(0.6f, 0.3f, 0.3f));
		{ var hb = RowHBox(18); hb.Add(new Control { CustomMinimumSize = new(16, 0) }); hb.Add(hint); root.AddChild(hb); }

		_resBtn = MkOpt(GlobalSettings.ResNames, _resIdx);
		_resBtn.ItemSelected += (long i) => ApplyResolution((int)i);
		AddSettingRowLayout(root, Loc.Tr("set.resolution"), _resBtn, rowH);

		// 帧率
		var fpsSlider = new HSlider { MinValue = 0, MaxValue = GlobalSettings.FpsOptions.Length - 1, Step = 1, CustomMinimumSize = new(0, rowH) };
		int initFpsIdx = System.Array.IndexOf(GlobalSettings.FpsOptions, _fpsCap);
		if (initFpsIdx < 0) initFpsIdx = 0;
		fpsSlider.Value = initFpsIdx;
		var fpsLabel = LUI.Label(_fpsCap == 0 ? Loc.Tr("set.fps_off") : $"{_fpsCap} FPS", 11, Colors.Black, rowH);
		fpsSlider.ValueChanged += (v) =>
		{
			int i = (int)v; _fpsCap = GlobalSettings.FpsOptions[i];
			fpsLabel.Text = _fpsCap == 0 ? Loc.Tr("set.fps_unlimited") : Loc.TrF("set.fps_fmt", _fpsCap);
			Engine.MaxFps = _fpsCap; GlobalSettings.FpsCap = _fpsCap;
		};
		{ var hb = RowHBox(rowH); hb.Add(LUI.Label(Loc.Tr("set.fps"), 11, Colors.Black, rowH)); hb.Add(fpsSlider, 1); hb.Add(fpsLabel); root.AddChild(hb); }

		// 垂直同步
		_vsyncCb = new CheckBox { Text = Loc.Tr("set.vsync_enable"), ButtonPressed = _vsync };
		_vsyncCb.AddThemeFontSizeOverride("font_size", 11);
		_vsyncCb.AddThemeColorOverride("font_color", new Color(0.10f, 0.14f, 0.22f));
		_vsyncCb.Toggled += (on) => { _vsync = on; DisplayServer.WindowSetVsyncMode(on ? DisplayServer.VSyncMode.Enabled : DisplayServer.VSyncMode.Disabled); GlobalSettings.VSync = on; };
		{ var hb = RowHBox(rowH); hb.Add(LUI.Label(Loc.Tr("set.vsync"), 11, Colors.Black, rowH)); hb.Add(_vsyncCb); hb.Add(new Control(), 1); root.AddChild(hb); }

		// 分隔线
		root.AddChild(new ColorRect { Color = new Color(0.70f, 0.72f, 0.75f, 0.25f), CustomMinimumSize = new(0, 1) });

		// ── UI 缩放（已隐藏，功能保留但背景缩放问题暂未修复）──
		//float[] scales = { 0.5f, 0.6f, 0.7f, 0.8f, 0.9f, 1.0f, 1.1f, 1.2f, 1.3f, 1.5f, 1.7f, 2.0f };
		//string[] scaleNames = { "0.5x", "0.6x", "0.7x", "0.8x", "0.9x", "1.0x", "1.1x", "1.2x", "1.3x", "1.5x", "1.7x", "2.0x" };
		//int selScale = 5;
		//for (int si = 0; si < scales.Length; si++)
		//	if (Mathf.Abs(scales[si] - _uiScale) < 0.05f) selScale = si;
		//var scaleOpt = MkOpt(scaleNames, selScale);
		//scaleOpt.ItemSelected += (long i) => { _uiScale = scales[i]; GlobalSettings.UIScale = _uiScale; _ui.Scale = new Vector2(_uiScale, _uiScale); GlobalSettings.Save(); };
		//AddSettingRowLayout(root, Loc.Tr("set.ui_scale"), scaleOpt, rowH);

		// 语言
		var langOpt = new OptionButton();
		foreach (string label in Loc.PreferenceLabels) langOpt.AddItem(label);
		langOpt.Selected = Loc.PreferenceIndex;
		langOpt.AddThemeFontSizeOverride("font_size", 11);
		langOpt.CustomMinimumSize = new(200, rowH);
		langOpt.ItemSelected += i => {
			Loc.SelectPreference((int)i);
			GlobalSettings.Save();
			GetTree().ReloadCurrentScene();
		};
		AddSettingRowLayout(root, Loc.Tr("set.lang"), langOpt, rowH);

		// ── 音效开关 ──
		var soundCb = new CheckBox { Text = Loc.Tr("set.sound_enable"), ButtonPressed = GlobalSettings.SoundEnabled };
		soundCb.AddThemeFontSizeOverride("font_size", 11);
		soundCb.AddThemeColorOverride("font_color", Colors.Black);
		soundCb.AddThemeColorOverride("font_hover_color", new Color(0.4f, 0.4f, 0.4f));
		soundCb.AddThemeColorOverride("font_hover_pressed_color", new Color(0.4f, 0.4f, 0.4f));
		soundCb.AddThemeColorOverride("font_pressed_color", Colors.Black);
		soundCb.AddThemeColorOverride("font_focus_color", Colors.Black);
		soundCb.Toggled += (on) => { GlobalSettings.SoundEnabled = on; ApplyMusicVol(); GlobalSettings.Save(); };
		{ var hb = RowHBox(rowH); hb.Add(LUI.Label(Loc.Tr("set.sound"), 11, Colors.Black, rowH)); hb.Add(soundCb); hb.Add(new Control(), 1); root.AddChild(hb); }

		// 音效音量
		{
			var slider = new HSlider { MinValue = 0, MaxValue = 100, Value = GlobalSettings.SoundVolume, CustomMinimumSize = new(150, 0) };
			slider.ValueChanged += (v) => { GlobalSettings.SoundVolume = (float)v; GlobalSettings.Save(); };
			{ var hb = RowHBox(rowH); hb.Add(LUI.Label(Loc.Tr("set.sound_volume"), 11, Colors.Black, rowH)); hb.Add(slider); hb.Add(new Control(), 1); root.AddChild(hb); }
		}

		// 音乐开关
		{
			var musicCb = new CheckBox { Text = Loc.Tr("set.music_enable"), ButtonPressed = GlobalSettings.MusicEnabled };
			musicCb.AddThemeFontSizeOverride("font_size", 11);
			musicCb.AddThemeColorOverride("font_color", Colors.Black);
			musicCb.AddThemeColorOverride("font_hover_color", new Color(0.4f, 0.4f, 0.4f));
			musicCb.AddThemeColorOverride("font_hover_pressed_color", new Color(0.4f, 0.4f, 0.4f));
			musicCb.AddThemeColorOverride("font_pressed_color", Colors.Black);
			musicCb.AddThemeColorOverride("font_focus_color", Colors.Black);
			musicCb.Toggled += (on) => { GlobalSettings.MusicEnabled = on; ApplyMusicVol(); GlobalSettings.Save(); };
			{ var hb = RowHBox(rowH); hb.Add(LUI.Label(Loc.Tr("set.music"), 11, Colors.Black, rowH)); hb.Add(musicCb); hb.Add(new Control(), 1); root.AddChild(hb); }
		}

		// 音乐音量
		{
			var slider = new HSlider { MinValue = 0, MaxValue = 100, Value = GlobalSettings.MusicVolume, CustomMinimumSize = new(150, 0) };
			slider.ValueChanged += (v) => { GlobalSettings.MusicVolume = (float)v; ApplyMusicVol(); GlobalSettings.Save(); };
			{ var hb = RowHBox(rowH); hb.Add(LUI.Label(Loc.Tr("set.music_volume"), 11, Colors.Black, rowH)); hb.Add(slider); hb.Add(new Control(), 1); root.AddChild(hb); }
		}

		// ── Mod 自定义设置项 ──
		foreach (var cs in ModBridge.GetCustomSettings())
		{
			root.AddChild(new ColorRect { Color = new Color(0.70f, 0.72f, 0.75f, 0.25f), CustomMinimumSize = new(0, 1) });
			root.AddChild(LUI.Label(cs.label, 12, new Color(0.10f, 0.14f, 0.22f), 30));
			try { cs.render.Call(root, rowH); } catch (Exception ex) { GD.PrintErr($"[ModSetting] {cs.id} render error: {ex.Message}"); }
		}

		// 分隔线 + 存档设置标题
		root.AddChild(new ColorRect { Color = new Color(0.70f, 0.72f, 0.75f, 0.25f), CustomMinimumSize = new(0, 1) });
		root.AddChild(LUI.Label(Loc.Tr("set.save_section"), 12, new Color(0.10f, 0.14f, 0.22f), rowH + 4));

		// 存档位
		var slotOpt = new OptionButton();
		for (int i = 1; i <= 5; i++) slotOpt.AddItem(GlobalSettings.SaveSlotLabel(i));
		slotOpt.Selected = GlobalSettings.SaveSlot - 1;
		slotOpt.AddThemeFontSizeOverride("font_size", 11); slotOpt.CustomMinimumSize = new(200, rowH);
		slotOpt.ItemSelected += (long i) => GlobalSettings.SaveSlot = (int)i + 1;
		AddSettingRowLayout(root, Loc.Tr("set.save_slot"), slotOpt, rowH);

		// 自动存档
		var autoOpt = new OptionButton();
		foreach (var n in GlobalSettings.AutoSaveNames) autoOpt.AddItem(GlobalSettings.AutoSaveDisplayName(n));
		int autoIdx = System.Array.IndexOf(GlobalSettings.AutoSaveValues, GlobalSettings.AutoSaveIntervalMonths);
		autoOpt.Selected = autoIdx < 0 ? 0 : autoIdx;
		autoOpt.AddThemeFontSizeOverride("font_size", 11); autoOpt.CustomMinimumSize = new(200, rowH);
		autoOpt.ItemSelected += (long i) => { GlobalSettings.AutoSaveIntervalMonths = GlobalSettings.AutoSaveValues[i]; GlobalSettings.AutoSaveEnabled = i > 0; };
		AddSettingRowLayout(root, Loc.Tr("set.autosave"), autoOpt, rowH);

		// 存档路径
		var pathEdit = new LineEdit { Text = GlobalSettings.CustomSavePath, PlaceholderText = Loc.Tr("set.save_path_hint"), CustomMinimumSize = new(0, rowH) };
		pathEdit.AddThemeFontSizeOverride("font_size", 10);
		pathEdit.TextChanged += (txt) => GlobalSettings.CustomSavePath = txt.Trim();
		{ var hb = RowHBox(rowH); hb.Add(LUI.Label(Loc.Tr("set.save_path"), 11, Colors.Black, rowH)); hb.Add(pathEdit, 1); root.AddChild(hb); }
		root.AddChild(LUI.Label(Loc.Tr("set.path_hint"), 8, new Color(0.4f, 0.45f, 0.55f), 16));
		// 底部撑开
		root.AddChild(new Control { CustomMinimumSize = new(0, 12) });

		// 关闭按钮（固定在面板底部，在 ScrollContainer 之外）
		float bw = 120, bh = 34;
		var closeBtn = new Button { Text = Loc.Tr("set.cancel"), Flat = true };
		closeBtn.AddThemeFontSizeOverride("font_size", 13);
		closeBtn.AddThemeColorOverride("font_color", Colors.Black);
		closeBtn.AddThemeColorOverride("font_hover_color", new Color(0.4f, 0.4f, 0.4f));
		closeBtn.AddThemeStyleboxOverride("normal", new StyleBoxFlat { BgColor = new Color(0.90f, 0.89f, 0.86f), CornerRadiusTopLeft = 6, CornerRadiusTopRight = 6, CornerRadiusBottomLeft = 6, CornerRadiusBottomRight = 6, BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1, BorderColor = new Color(0.45f, 0.5f, 0.55f, 0.3f) });
		closeBtn.Size = new(bw, bh);
		closeBtn.Position = new((pw - bw) / 2, ph - bh - 12);
		closeBtn.Pressed += () => { _settingsPanel.Hide(); GlobalSettings.Save(); };
		_settingsPanel.AddChild(closeBtn);
	}

	private static LinearLayout RowHBox(float h)
	{
		var hb = LUI.HBox(8);
		hb.CustomMinimumSize = new(0, h);
		return hb;
	}

	private void AddSettingRowLayout(Control parent, string labelText, Control widget, float rowH)
	{
		var row = LUI.HBox(8);
		row.CustomMinimumSize = new(0, rowH);
		row.Add(LUI.Label(labelText, 11, Colors.Black, rowH));
		widget.CustomMinimumSize = new(widget.CustomMinimumSize.X > 0 ? widget.CustomMinimumSize.X : 200, rowH);
		row.Add(widget);
		row.Add(new Control(), 1);
		parent.AddChild(row);
	}

	private OptionButton MkOpt(string[] names, int selected)
	{
		var opt = new OptionButton();
		foreach (var n in names) opt.AddItem(n);
		opt.Selected = selected;
		opt.AddThemeFontSizeOverride("font_size", 11);
		opt.AddThemeColorOverride("font_color", Colors.White);
		opt.AddThemeStyleboxOverride("normal", new StyleBoxFlat { BgColor = new Color(0.15f, 0.18f, 0.22f), CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4 });
		opt.CustomMinimumSize = new(200, 26);
		return opt;
	}

	private void BuildAboutPanel(float cx, float cy)
	{
		float pw = 700, ph = 600;
		_aboutPanel = MkPanel(cx - pw / 2, cy - ph / 2, pw, ph);
		_aboutPanel.Visible = false;
		_ui.AddChild(_aboutPanel);

		_aboutPanel.AddChild(MkLabel(Loc.Tr("menu.about"), pw / 2 - 50, 10, 100, 24, 16, new Color(0.10f, 0.14f, 0.22f), HorizontalAlignment.Center));
		_aboutPanel.AddChild(new ColorRect { Position = new(20, 38), Size = new(pw - 40, 1), Color = new Color(0.70f, 0.72f, 0.75f, 0.25f), MouseFilter = Control.MouseFilterEnum.Ignore });

		string[] lines = {
			Loc.Tr("about.dev"),
			Loc.Tr("about.qq"),
			Loc.Tr("about.email"),
			Loc.Tr("about.group"),
			Loc.Tr("about.github"),
			Loc.Tr("about.ai_credit"),
		};
		float ly = 44;
		foreach (var line in lines)
		{
			var lbl = new RichTextLabel { Position = new(40, ly), Size = new(pw - 80, 24), BbcodeEnabled = true,
				SelectionEnabled = true, FocusMode = Control.FocusModeEnum.Click };
			lbl.Text = "[center]" + line + "[/center]";
			lbl.AddThemeFontSizeOverride("normal_font_size", 14);
			lbl.AddThemeColorOverride("default_color", StudioMenuHome.Ink);
			lbl.AddThemeColorOverride("selection_color", new Color(0.6f, 0.7f, 0.9f, 0.3f));
			lbl.MetaClicked += meta => OS.ShellOpen(meta.ToString());
			_aboutPanel.AddChild(lbl);
			ly += 25;
		}

		_aboutPanel.AddChild(MkLabel(Loc.Tr("about.music_credit"), 40, ly, pw - 80, 28, 18,
			StudioMenuHome.Ink, HorizontalAlignment.Center));
		ly += 34;
		var credits = new GridContainer { Columns = 3, Position = new(50, ly), Size = new(pw - 100, 0) };
		credits.AddThemeConstantOverride("h_separation", 24);
		credits.AddThemeConstantOverride("v_separation", 4);
		_aboutPanel.AddChild(credits);
		var focus = StudioMenuHome.Box(Colors.Transparent, StudioMenuHome.Teal, 2);
		focus.SetExpandMarginAll(2);

		void AddCreditLink(string track, string caption, string url)
		{
			var link = new LinkButton { Text = caption, Uri = url, TooltipText = url,
				AccessibilityName = $"{track} — {caption}", FocusMode = Control.FocusModeEnum.All,
				SizeFlagsVertical = Control.SizeFlags.ShrinkCenter };
			link.AddThemeFontSizeOverride("font_size", 16);
			foreach (string state in new[] { "font_color", "font_focus_color", "font_hover_color", "font_pressed_color" })
				link.AddThemeColorOverride(state, StudioMenuHome.Teal);
			link.AddThemeStyleboxOverride("focus", focus);
			credits.AddChild(link);
		}

		void AddTrack(string title, string isrc)
		{
			var credit = new Label { Text = $"{title} — Kevin MacLeod", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
			credit.AddThemeFontSizeOverride("font_size", 17);
			credit.AddThemeColorOverride("font_color", StudioMenuHome.Ink);
			credits.AddChild(credit);
			AddCreditLink(title, Loc.Tr("about.music_source"), $"https://incompetech.com/music/royalty-free/index.html?isrc={isrc}");
			AddCreditLink(title, "CC BY 4.0", "https://creativecommons.org/licenses/by/4.0/");
		}

		AddTrack("Casa Bossa Nova", "USUAN1600012");
		AddTrack("Thinking Music", "USUAN1600060");
		ly += credits.GetCombinedMinimumSize().Y + 10;

		// 特别鸣谢 → 按钮，点击打开独立页面
		var thanksBtn = new Button { Text = Loc.Tr("about.thanks"), Position = new(pw / 2 - 80, ly + 6), Size = new(160, 28), CustomMinimumSize = new(160, 28), Flat = true };
		thanksBtn.AddThemeFontSizeOverride("font_size", 12);
		thanksBtn.AddThemeColorOverride("font_color", Colors.Black);
		thanksBtn.AddThemeColorOverride("font_focus_color", Colors.Black);
		thanksBtn.AddThemeColorOverride("font_hover_color", Colors.Black);
		thanksBtn.AddThemeColorOverride("font_pressed_color", Colors.Black);
		thanksBtn.AddThemeColorOverride("font_hover_pressed_color", Colors.Black);
		thanksBtn.AddThemeStyleboxOverride("normal", MakeStyle(new(0.90f, 0.89f, 0.86f), new(0.45f, 0.5f, 0.55f)));
		thanksBtn.AddThemeStyleboxOverride("hover", MakeStyle(new(0.80f, 0.79f, 0.76f), new(0.3f, 0.4f, 0.55f)));
		thanksBtn.Pressed += () => { if (_aboutPanel != null) _aboutPanel.Visible = false; ShowThanksPanel(_ui.Size.X / 2, _ui.Size.Y / 2); };
		_aboutPanel.AddChild(thanksBtn);
		ly += 38;

		ly += 6;
		var tip = new Label { Text = Loc.Tr("about.copy_tip"), Position = new(pw / 2 - 130, ly), Size = new(260, 18) };
		tip.AddThemeFontSizeOverride("font_size", 10);
		tip.AddThemeColorOverride("font_color", new Color(0.4f, 0.5f, 0.6f));
		tip.HorizontalAlignment = HorizontalAlignment.Center;
		_aboutPanel.AddChild(tip);

		var devotion = new RichTextLabel { BbcodeEnabled = true, Position = new(20, ly + 24), Size = new(pw - 40, ph - 82 - (ly + 24)), AutowrapMode = TextServer.AutowrapMode.Word };
		devotion.Text = "[center]" + Loc.Tr("about.devotion") + "[/center]";
		devotion.AddThemeFontSizeOverride("normal_font_size", 13);
		devotion.AddThemeColorOverride("default_color", new Color(0.40f, 0.45f, 0.50f));
		devotion.AddThemeColorOverride("meta_color", new Color(0.2f, 0.4f, 0.8f));
		devotion.MetaClicked += (meta) => OS.ShellOpen(meta.ToString());
		_aboutPanel.AddChild(devotion);

		_aboutPanel.AddChild(MkLabel("Godot 4.7 Mono  |  C# .NET 8.0", pw / 2 - 150, ph - 78, 300, 18, 10, new Color(0.20f, 0.25f, 0.32f), HorizontalAlignment.Center));
		_aboutPanel.AddChild(MkLabel(Loc.Tr("menu.esc_close"), pw / 2 - 100, ph - 56, 200, 16, 9, new Color(0.25f, 0.30f, 0.36f), HorizontalAlignment.Center));

		var closeBtn = new Button { Text = Loc.Tr("menu.close"), Position = new(pw / 2 - 50, ph - 36), Size = new(100, 28), CustomMinimumSize = new(100, 28), Flat = true };
		closeBtn.AddThemeFontSizeOverride("font_size", 12);
		closeBtn.AddThemeColorOverride("font_color", new Color(0.15f, 0.18f, 0.22f));
		closeBtn.AddThemeColorOverride("font_hover_color", new Color(0.40f, 0.40f, 0.40f));
		closeBtn.AddThemeStyleboxOverride("normal", MakeStyle(new(0.90f, 0.89f, 0.86f), new(0.45f, 0.5f, 0.55f)));
		closeBtn.AddThemeStyleboxOverride("hover", MakeStyle(new(0.80f, 0.79f, 0.76f), new(0.3f, 0.4f, 0.55f)));
		closeBtn.Pressed += () => _aboutPanel.Visible = false;
		_aboutPanel.AddChild(closeBtn);
	}

	// 特别鸣谢 ─ 弹出独立页面
	private List<(string name, string role, string contact)> _LoadThanksList()
	{
		var list = new List<(string name, string role, string contact)>();
		try
		{
			string lang = Loc.CurrentLang == 0 ? "zh" : "en";
			if (FileAccess.FileExists("res://locales/thanks.json"))
			{
				using var tf = FileAccess.Open("res://locales/thanks.json", FileAccess.ModeFlags.Read);
				if (tf != null)
				{
					var raw = tf.GetAsText();
					var doc = System.Text.Json.JsonDocument.Parse(raw);
					if (doc.RootElement.TryGetProperty(lang, out var arr))
					{
						foreach (var item in arr.EnumerateArray())
						{
							string n = item.TryGetProperty("name", out var nn) ? nn.GetString() ?? "" : "";
							string r = item.TryGetProperty("role", out var rr) ? rr.GetString() ?? "" : "";
							string c = item.TryGetProperty("contact", out var cc) ? cc.GetString() ?? "" : "";
							if (!string.IsNullOrEmpty(n)) list.Add((n, r, c));
						}
					}
				}
			}
		}
		catch { }
		return list;
	}
	private void _RebuildThanksPanel(float cx, float cy)
	{
		if (_thanksPanel != null) { _thanksPanel.QueueFree(); _thanksPanel = null; }
		var list = _LoadThanksList();
		if (list.Count == 0) return;
		float pw = 460, ph = 60 + list.Count * 52;
		if (ph > 500) ph = 500;
		_thanksPanel = new Panel { Position = new(cx - pw / 2, cy - ph / 2), Size = new(pw, ph) };
		var ps = new StyleBoxFlat { BgColor = new Color(0.98f, 0.975f, 0.97f) };
		ps.SetCornerRadiusAll(8);
		ps.ShadowColor = new Color(0, 0, 0, 0.18f);
		ps.ShadowSize = 8;
		ps.ShadowOffset = new(0, 2);
		_thanksPanel.AddThemeStyleboxOverride("panel", ps);
		_thanksPanel.Visible = true;
		_ui.AddChild(_thanksPanel);
		_thanksPanel.AddChild(MkLabel(Loc.Tr("about.thanks"), pw / 2 - 60, 12, 120, 22, 14, Colors.Black, HorizontalAlignment.Center));
		var sep = new ColorRect { Position = new(30, 38), Size = new(pw - 60, 1), Color = new Color(0.50f, 0.55f, 0.65f, 0.2f), MouseFilter = Control.MouseFilterEnum.Ignore };
		_thanksPanel.AddChild(sep);
		float ew = pw - 80, ex = (pw - ew) / 2;
		float ly = 50;
		int idx = 0;
		foreach (var t in list)
		{
			var rowBg = new ColorRect { Position = new(ex - 4, ly), Size = new(ew + 8, 44), Color = idx % 2 == 0 ? new Color(1, 1, 1, 0.5f) : new Color(0, 0, 0, 0.02f), MouseFilter = Control.MouseFilterEnum.Ignore };
			_thanksPanel.AddChild(rowBg);
			var tn = new Label { Text = t.name, Position = new(ex, ly + 2), Size = new(ew, 20), MouseFilter = Control.MouseFilterEnum.Ignore };
			tn.AddThemeFontSizeOverride("font_size", 13);
			tn.AddThemeColorOverride("font_color", Colors.Black);
			_thanksPanel.AddChild(tn);
			ly += 18;
			bool hasExtra = !string.IsNullOrEmpty(t.role) || !string.IsNullOrEmpty(t.contact);
			if (hasExtra)
			{
				var extra = "";
				if (!string.IsNullOrEmpty(t.role)) extra += t.role;
				if (!string.IsNullOrEmpty(t.contact)) extra += (extra.Length > 0 ? "  ·  " : "") + t.contact;
				var te = new Label { Text = extra, Position = new(ex, ly), Size = new(ew, 16) };
				te.AddThemeFontSizeOverride("font_size", 9);
				te.AddThemeColorOverride("font_color", Colors.Black);
				te.MouseFilter = Control.MouseFilterEnum.Ignore;
				_thanksPanel.AddChild(te);
				ly += 18;
			}
			ly += 8; idx++;
		}
		var closeX = new Button { Text = "×", Position = new(pw - 30, 6), Size = new(24, 24), Flat = true };
		closeX.AddThemeFontSizeOverride("font_size", 16);
		closeX.AddThemeColorOverride("font_color", new Color(0.45f, 0.50f, 0.60f));
		closeX.AddThemeColorOverride("font_hover_color", new Color(0.12f, 0.15f, 0.22f));
		closeX.AddThemeStyleboxOverride("normal", new StyleBoxEmpty());
		closeX.AddThemeStyleboxOverride("hover", new StyleBoxEmpty());
		closeX.Pressed += () => { _thanksPanel.QueueFree(); _thanksPanel = null; };
		_thanksPanel.AddChild(closeX);
	}
	private void ShowThanksPanel(float cx, float cy)
	{
		_RebuildThanksPanel(cx, cy);
	}

	private void ApplyDisplayMode(int idx)
	{
		_modeIdx = idx;
		GlobalSettings.DisplayMode = idx;
		if (idx == 2)
			DisplayServer.WindowSetMode(DisplayServer.WindowMode.Fullscreen);
		else if (idx == 1)
		{
			DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
			DisplayServer.WindowSetFlag(DisplayServer.WindowFlags.Borderless, true);
		}
		else
		{
			DisplayServer.WindowSetFlag(DisplayServer.WindowFlags.Borderless, false);
			DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
		}
		GlobalSettings.Save();
		ApplyResolution(_resIdx);
	}

	private void ApplyResolution(int idx)
	{
		_resIdx = idx;
		GlobalSettings.Resolution = idx;
		GlobalSettings.Save();
		var res = GlobalSettings.Resolutions[idx];
		DisplayServer.WindowSetSize(res);
		var screen = DisplayServer.ScreenGetSize();
		DisplayServer.WindowSetPosition(new Vector2I((screen.X - res.X) / 2, (screen.Y - res.Y) / 2));
	}

	private void OnNewGame() { GlobalSettings.NewGame = true; GlobalSettings.LoadGame = false; GetTree().ChangeSceneToFile("res://scenes/main.tscn"); }

	/// <summary>找到最近修改的存档文件（含自动存档），返回路径</summary>
	private static string FindLatestSave()
	{
		string bestPath = null;
		ulong bestTime = 0;

		void Check(string path)
		{
			if (!FileAccess.FileExists(path)) return;
			ulong t = FileAccess.GetModifiedTime(path);
			if ((bestPath == null || t > bestTime) && SaveFileIO.TryGetSummary(path, out _)) { bestTime = t; bestPath = path; }
		}

		for (int s = 1; s <= 5; s++) Check(GlobalSettings.GetSlotReadPath(s));
		Check(GlobalSettings.GetAutoSavePath());
		return bestPath;
	}

	private void OnContinue()
	{
		string latest = FindLatestSave();
		if (latest == null) { RefreshSaveActions(); return; }
		LoadSave(latest);
	}

	private void LoadSave(string path)
	{
		if (!SaveFileIO.TryGetSummary(path, out _))
		{
			RebuildLoadPanel();
			ShowLoadFailure();
			return;
		}
		if (GetTree().ChangeSceneToFile("res://scenes/main.tscn") != Error.Ok)
		{
			ShowLoadFailure();
			return;
		}
		GlobalSettings.LoadGame = true;
		GlobalSettings.NewGame = false;
		_loadPathOverride = path;
	}

	private static string _loadPathOverride;
	private static bool _loadFailed;
	internal static void ReportLoadFailure() => _loadFailed = true;

	private void ShowLoadFailure()
	{
		var dialog = new AcceptDialog { DialogText = Loc.Tr("save.load_failed") };
		AddChild(dialog);
		dialog.Canceled += dialog.QueueFree;
		dialog.Confirmed += dialog.QueueFree;
		dialog.PopupCentered();
	}

	/// <summary>GameManager 调用此方法获取「继续」或「读取」指定的存档路径</summary>
	public static string GetLoadPathOverride()
	{
		var p = _loadPathOverride;
		_loadPathOverride = null;
		return p;
	}

	private void OnLoadGame()
	{
		RebuildLoadPanel();
	}

	private void BuildLoadPanel(float cx, float cy)
	{
		const float pw = 552, ph = 464;
		_loadPanel = MkPanel(cx - pw / 2, cy - ph / 2, pw, ph);
		_ui.AddChild(_loadPanel);
		_loadPanel.AddChild(MkLabel(Loc.Tr("ui.load_title"), 24, 12, pw - 48, 36, 23, StudioMenuHome.Ink));
		_loadPanel.AddChild(new ColorRect { Position = new(24, 56), Size = new(pw - 48, 2), Color = StudioMenuHome.Teal });
		BuildSlotRow(Loc.Tr("set.autosave_slot"), GlobalSettings.GetAutoSavePath(), 0);
		for (int slot = 1; slot <= 5; slot++)
			BuildSlotRow(GlobalSettings.GetSaveSlotName(slot), GlobalSettings.GetSlotReadPath(slot), slot);
		var close = SheetButton(Loc.Tr("menu.close"), false, () => _loadPanel.Hide());
		close.Position = new(pw - 114, ph - 53);
		close.Size = new(90, 34);
		_loadPanel.AddChild(close);
	}

	internal static Button SheetButton(string text, bool primary, Action action)
	{
		var button = new Button { Text = text, MouseDefaultCursorShape = Control.CursorShape.PointingHand };
		var ink = primary ? StudioMenuHome.Paper : StudioMenuHome.Ink;
		foreach (var key in new[] { "font_color", "font_focus_color", "font_hover_color", "font_pressed_color" })
			button.AddThemeColorOverride(key, ink);
		button.AddThemeFontSizeOverride("font_size", 14);
		button.AddThemeStyleboxOverride("normal", StudioMenuHome.Box(primary ? StudioMenuHome.Teal : StudioMenuHome.Paper, StudioMenuHome.Line));
		button.AddThemeStyleboxOverride("hover", StudioMenuHome.Box(primary ? new Color("28796c") : new Color("e2e9dc"), StudioMenuHome.Teal));
		button.AddThemeStyleboxOverride("pressed", StudioMenuHome.Box(primary ? StudioMenuHome.Ink : new Color("c6d9cb"), StudioMenuHome.Ink));
		button.AddThemeStyleboxOverride("focus", StudioMenuHome.Box(Colors.Transparent, StudioMenuHome.Amber, 2));
		button.Pressed += action;
		return button;
	}

	private void BuildSlotRow(string label, string path, int slot)
	{
		float y = 66 + slot * 55;
		bool exists = FileAccess.FileExists(path);
		var name = MkLabel(label, 24, y, 318, exists ? 24 : 46, 16, exists ? StudioMenuHome.Ink : new Color("626f6c"));
		name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
		_loadPanel.AddChild(name);
		if (exists)
		{
			bool canLoad = SaveFileIO.TryGetSummary(path, out string text);
			var summary = MkLabel(text, 24, y + 22, 318, 23, 12, StudioMenuHome.Teal);
			summary.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
			summary.TooltipText = summary.Text;
			_loadPanel.AddChild(summary);
			if (slot > 0)
			{
				var rename = SheetButton(Loc.Tr("menu.rename"), false, () => ShowRenameSlotDialog(slot));
				rename.Position = new(352, y + 6); rename.Size = new(78, 34);
				_loadPanel.AddChild(rename);
			}
			var load = SheetButton(Loc.Tr("ui.load_btn"), true, () => LoadSave(path));
			load.Disabled = !canLoad;
			load.Position = new(440, y + 6); load.Size = new(88, 34);
			_loadPanel.AddChild(load);
		}
		else _loadPanel.AddChild(MkLabel(Loc.Tr("save.empty"), 352, y, 176, 46, 14, new Color("626f6c"), HorizontalAlignment.Right));
		_loadPanel.AddChild(new ColorRect { Position = new(24, y + 49), Size = new(504, 1), Color = StudioMenuHome.Line });
	}

	private void ShowRenameSlotDialog(int slot)
	{
		var center = _ui.Size / 2;
		var dlg = MkPanel(center.X - 188, center.Y - 88, 376, 176);
		dlg.SetMeta("menu_dismissible", true);
		_ui.AddChild(dlg);
		dlg.AddChild(MkLabel(Loc.TrF("ui.rename_save", slot), 24, 14, 328, 29, 18, StudioMenuHome.Ink));
		var input = new LineEdit { Text = GlobalSettings.GetSaveSlotName(slot), Position = new(24, 55), Size = new(328, 36) };
		dlg.AddChild(input);
		void SaveName()
		{
			GlobalSettings.SetSaveSlotName(slot, input.Text);
			GlobalSettings.Save();
			dlg.QueueFree();
			RebuildLoadPanel();
		}
		var cancel = SheetButton(Loc.Tr("ui.cancel"), false, dlg.QueueFree);
		cancel.Position = new(168, 118); cancel.Size = new(86, 34);
		dlg.AddChild(cancel);
		var confirm = SheetButton(Loc.Tr("ui.confirm"), true, SaveName);
		confirm.Position = new(264, 118); confirm.Size = new(88, 34);
		dlg.AddChild(confirm);
		input.TextSubmitted += _ => SaveName();
		input.SelectAll();
	}

	private void RebuildLoadPanel()
	{
		if (_loadPanel != null) { _loadPanel.Hide(); _loadPanel.QueueFree(); }
		var cx = GetViewport().GetVisibleRect().Size.X / 2;
		var cy = GetViewport().GetVisibleRect().Size.Y / 2;
		BuildLoadPanel(cx, cy);
		_loadPanel.Visible = true;
	}

	/// <summary>读取存档文件的简要摘要（年/月/资金/债务）</summary>
	private static string ReadSaveSlotSummary(string path)
	{
		SaveFileIO.TryGetSummary(path, out string summary);
		return summary;
	}

	private void OnSettings() { if (_settingsPanel != null) _settingsPanel.Visible = true; }
	private void OnAbout() { if (_aboutPanel != null) _aboutPanel.Visible = true; }

	// ══════════════════ Mod 列表 ══════════════════

	private void ShowModList()
	{
		ModManager.Init();
		float pw = 520, ph = 560;
		var dp = new DragPanel { Position = new((GetViewport().GetVisibleRect().Size.X - pw) / 2, (GetViewport().GetVisibleRect().Size.Y - ph) / 2), Size = new(pw, ph) };
		dp.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = Colors.White, CornerRadiusTopLeft = 8, CornerRadiusTopRight = 8, CornerRadiusBottomLeft = 8, CornerRadiusBottomRight = 8 });
		dp.SetMeta("menu_dismissible", true);
		_ui.AddChild(dp);

		var title = LUI.Label(Loc.Tr("mod.title"), 16, new Color(0.10f, 0.14f, 0.22f));
		title.Position = new(20, 10);
		dp.AddChild(title);

		var closeBtn = new Button { Text = "✕", Position = new(pw - 40, 8), Size = new(30, 28), Flat = true };
		closeBtn.AddThemeFontSizeOverride("font_size", 16);
		closeBtn.AddThemeColorOverride("font_color", Colors.Black);
		closeBtn.AddThemeColorOverride("font_hover_color", new Color(0.4f, 0.4f, 0.4f));
		closeBtn.Pressed += () => dp.QueueFree();
		dp.AddChild(closeBtn);

		// 自定义加载顺序开关
		var orderToggle = new CheckBox { Text = Loc.Tr("mod.custom_order"), ButtonPressed = ModManager.UseCustomLoadOrder, Position = new(20, 36), Size = new(200, 20) };
		orderToggle.AddThemeFontSizeOverride("font_size", 11);
		orderToggle.AddThemeColorOverride("font_color", new Color(0.3f, 0.35f, 0.45f));
		dp.AddChild(orderToggle);

		// 重置顺序按钮
		var resetOrderBtn = new Button { Text = Loc.Tr("mod.reset_order"), Flat = true, Position = new(pw - 120, 34), Size = new(80, 24) };
		resetOrderBtn.AddThemeFontSizeOverride("font_size", 10);
		resetOrderBtn.AddThemeColorOverride("font_color", new Color(0.4f, 0.5f, 0.7f));
		resetOrderBtn.AddThemeColorOverride("font_hover_color", new Color(0.2f, 0.3f, 0.5f));
		resetOrderBtn.Visible = ModManager.UseCustomLoadOrder;
		dp.AddChild(resetOrderBtn);

		// Keep actions reachable even with a long subscription list.
		var botClose = new Button { Text = Loc.Tr("set.cancel"), Flat = true, Position = new(pw / 2 - 50, ph - 50), Size = new(100, 32) };
		botClose.AddThemeFontSizeOverride("font_size", 12);
		botClose.AddThemeColorOverride("font_color", Colors.Black);
		botClose.AddThemeColorOverride("font_hover_color", new Color(0.4f, 0.4f, 0.4f));
		botClose.Pressed += () => dp.QueueFree();
		dp.AddChild(botClose);

		var scroll = new ScrollContainer { Position = new(0, 62), Size = new(pw, ph - 118), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
		var content = new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
		dp.AddChild(scroll);
		scroll.AddChild(content);

		// 用于存储当前行控件的引用，便于刷新
		var modRows = new System.Collections.Generic.List<Control>();

		// 构建 Mod 列表的函数
		Action rebuildModList = null;
		rebuildModList = () =>
		{
			// 清除旧行
			foreach (var row in modRows)
				row.QueueFree();
			modRows.Clear();

			float y = 0;
			var mods = ModManager.LoadedMods;
			if (mods.Count == 0)
			{
				var empty = LUI.Label(Loc.Tr("mod.no_mods"), 12, new Color(0.4f, 0.45f, 0.55f));
				empty.Position = new(20, y);
				empty.Size = new(pw - 40, 30);
				content.AddChild(empty);
				modRows.Add(empty);
			}
			else
			{
				// 如果启用自定义顺序，按优先级排序显示
				var displayMods = mods.ToList();
				if (ModManager.UseCustomLoadOrder)
				{
					displayMods.Sort((a, b) =>
					{
						int orderA = ModManager.GetLoadOrder(a.Id);
						int orderB = ModManager.GetLoadOrder(b.Id);
						return orderA.CompareTo(orderB);
					});
				}

				for (int idx = 0; idx < displayMods.Count; idx++)
				{
					var m = displayMods[idx];
					float rowH = 36;
					var typeStr = m.IsLanguage ? Loc.Tr("mod.lang") : m.HasScripts ? Loc.Tr("mod.script") : Loc.Tr("mod.data");
					bool enabled = ModManager.IsEnabled(m);

					var rowPanel = new Panel { Position = new(0, y), Size = new(pw, 50) };
					rowPanel.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = new Color(0.98f, 0.98f, 0.99f, 0.5f) });
					content.AddChild(rowPanel);
					modRows.Add(rowPanel);

					// 自定义顺序的上下箭头
					if (ModManager.UseCustomLoadOrder)
					{
						var upBtn = new Button { Text = "▲", Position = new(4, 4), Size = new(22, 20), Flat = true };
						upBtn.AddThemeFontSizeOverride("font_size", 10);
						upBtn.AddThemeColorOverride("font_color", idx > 0 ? new Color(0.3f, 0.5f, 0.8f) : new Color(0.7f, 0.7f, 0.7f));
						upBtn.AddThemeColorOverride("font_hover_color", new Color(0.2f, 0.4f, 0.7f));
						upBtn.Disabled = idx == 0;
						int currentIdx = idx;
						upBtn.Pressed += () =>
						{
							if (currentIdx > 0)
							{
								// 交换顺序
								var modA = displayMods[currentIdx];
								var modB = displayMods[currentIdx - 1];
								int orderA = ModManager.GetLoadOrder(modA.Id);
								int orderB = ModManager.GetLoadOrder(modB.Id);
								ModManager.SetLoadOrder(modA.Id, orderB);
								ModManager.SetLoadOrder(modB.Id, orderA);
								rebuildModList();
							}
						};
						rowPanel.AddChild(upBtn);

						var downBtn = new Button { Text = "▼", Position = new(4, 26), Size = new(22, 20), Flat = true };
						downBtn.AddThemeFontSizeOverride("font_size", 10);
						downBtn.AddThemeColorOverride("font_color", idx < displayMods.Count - 1 ? new Color(0.3f, 0.5f, 0.8f) : new Color(0.7f, 0.7f, 0.7f));
						downBtn.AddThemeColorOverride("font_hover_color", new Color(0.2f, 0.4f, 0.7f));
						downBtn.Disabled = idx == displayMods.Count - 1;
						downBtn.Pressed += () =>
						{
							if (currentIdx < displayMods.Count - 1)
							{
								// 交换顺序
								var modA = displayMods[currentIdx];
								var modB = displayMods[currentIdx + 1];
								int orderA = ModManager.GetLoadOrder(modA.Id);
								int orderB = ModManager.GetLoadOrder(modB.Id);
								ModManager.SetLoadOrder(modA.Id, orderB);
								ModManager.SetLoadOrder(modB.Id, orderA);
								rebuildModList();
							}
						};
						rowPanel.AddChild(downBtn);

						// 显示序号
						var orderLbl = LUI.Label($"{idx + 1}", 9, new Color(0.5f, 0.55f, 0.65f));
						orderLbl.Position = new(28, 16);
						orderLbl.Size = new(20, 18);
						rowPanel.AddChild(orderLbl);
					}

					float nameX = ModManager.UseCustomLoadOrder ? 50 : 20;
					float nameH = rowH;
					var nameLbl = LUI.Label($"{m.Name} ({typeStr})", 12, enabled ? new Color(0.10f, 0.14f, 0.22f) : new Color(0.5f, 0.5f, 0.5f));
					nameLbl.TooltipText = m.Id + "\n" + m.Folder;
					nameLbl.Position = new(nameX, 2);
					nameLbl.Size = new(300, rowH);
					rowPanel.AddChild(nameLbl);

					// 依赖/冲突摘要
					var infoParts = new System.Collections.Generic.List<string>();
					if (m.Dependencies.Count > 0) infoParts.Add($"↓{string.Join(",", m.Dependencies)}");
					if (m.OptionalDependencies.Count > 0) infoParts.Add($"?{string.Join(",", m.OptionalDependencies)}");
					if (m.Conflicts.Count > 0) infoParts.Add($"✗{string.Join(",", m.Conflicts)}");
					if (infoParts.Count > 0)
					{
						var depLbl = LUI.Label(string.Join(" ", infoParts), 8, new Color(0.4f, 0.45f, 0.55f));
						depLbl.Position = new(nameX, 16);
						depLbl.Size = new(340, 14);
						rowPanel.AddChild(depLbl);
						nameH = 50;
					}

					// 加载错误提示
					var modErrors = ModManager.LoadErrors.FindAll(e => e.Contains($"[{m.Name}]"));
					if (modErrors.Count > 0)
					{
						var errLbl = LUI.Label(modErrors[0], 8, new Color(0.9f, 0.3f, 0.2f));
						errLbl.Position = new(nameX, infoParts.Count > 0 ? 30 : 16);
						errLbl.Size = new(340, 14);
						rowPanel.AddChild(errLbl);
						nameH = 64;
					}

					var toggle = new CheckBox { ButtonPressed = enabled, Position = new(pw - 60, 4) };
					var mRef = m;
					toggle.Toggled += (b) =>
					{
						if (b && ModManager.NeedsRiskConfirm(mRef))
						{
							// 风险确认
							ShowModRiskConfirm(mRef, () =>
							{
								// Downloads and unsubscribes can replace this row during confirmation.
								if (!IsInstanceValid(toggle) || !ModManager.LoadedMods.Contains(mRef)) return;
								ModManager.ConfirmedRiskyMods.Add(mRef.Id);
								ModManager.SetEnabled(mRef, true);
								nameLbl.AddThemeColorOverride("font_color", new Color(0.10f, 0.14f, 0.22f));
							}, () => { if (IsInstanceValid(toggle)) toggle.SetPressedNoSignal(false); });
							return;
						}
						ModManager.SetEnabled(mRef, b);
						if (b) nameLbl.AddThemeColorOverride("font_color", new Color(0.10f, 0.14f, 0.22f));
						else nameLbl.AddThemeColorOverride("font_color", new Color(0.5f, 0.5f, 0.5f));
					};
					rowPanel.AddChild(toggle);

					// 沙箱配置按钮（齿轮图标）
					var sandBtn = new Button { Text = "🔧", Position = new(pw - 88, 4), Size = new(26, 26), Flat = true };
					sandBtn.AddThemeFontSizeOverride("font_size", 12);
					sandBtn.AddThemeColorOverride("font_color", new Color(0.4f, 0.45f, 0.55f));
					sandBtn.AddThemeColorOverride("font_hover_color", new Color(0.2f, 0.25f, 0.35f));
					string mId = m.Id;
					string mName = m.Name;
					sandBtn.Pressed += () => ShowModSandboxPanel(dp, mId, mName);
					rowPanel.AddChild(sandBtn);

					if (!string.IsNullOrEmpty(m.Description))
					{
						var desc = LUI.Label(m.Description, 9, new Color(0.4f, 0.45f, 0.55f));
						desc.Position = new(nameX, nameH > 36 ? nameH - 14 : 18);
						desc.Size = new(pw - 100, 14);
						rowPanel.AddChild(desc);
						nameH = Mathf.Max(nameH, 48);
					}

					y += nameH + 4;
				}
			}

			content.CustomMinimumSize = new(0, y + 36);
		};

		// 自定义顺序开关事件
		orderToggle.Toggled += (b) =>
		{
			ModManager.UseCustomLoadOrder = b;
			resetOrderBtn.Visible = b;
			// 为新启用的自定义模式初始化优先级
			if (b)
			{
				for (int i = 0; i < ModManager.LoadedMods.Count; i++)
				{
					var mod = ModManager.LoadedMods[i];
					if (!ModManager.LoadOrderConfig.ContainsKey(mod.Id))
						ModManager.SetLoadOrder(mod.Id, i);
				}
			}
			ModManager.SaveLoadOrderConfig();
			rebuildModList();
		};

		// 重置顺序按钮事件
		resetOrderBtn.Pressed += () =>
		{
			ModManager.ResetLoadOrder();
			orderToggle.ButtonPressed = false;
			resetOrderBtn.Visible = false;
			rebuildModList();
		};

		ModManager.CatalogChanged += rebuildModList;
		dp.TreeExiting += () => ModManager.CatalogChanged -= rebuildModList;

		// 初始构建列表
		rebuildModList();
	}

	private void ShowModSandboxPanel(Control parent, string modId, string modName)
	{
		float pw = 360, ph = 320;
		var vp = GetViewport().GetVisibleRect().Size;
		var dp = new DragPanel { Position = new((vp.X - pw) / 2, (vp.Y - ph) / 2), Size = new(pw, ph) };
		dp.AddThemeStyleboxOverride("panel", new StyleBoxFlat
		{
			BgColor = Colors.White,
			BorderWidthLeft = 2, BorderWidthTop = 2, BorderWidthRight = 2, BorderWidthBottom = 2,
			BorderColor = new Color(0.3f, 0.5f, 0.8f, 0.5f),
			CornerRadiusTopLeft = 10, CornerRadiusTopRight = 10,
			CornerRadiusBottomLeft = 10, CornerRadiusBottomRight = 10
		});
		dp.SetMeta("menu_dismissible", true);
		_ui.AddChild(dp);

		// 标题行
		var titleBar = new ColorRect { Color = new Color(0.15f, 0.4f, 0.7f, 0.08f), Position = new(0, 0), Size = new(pw, 38) };
		dp.AddChild(titleBar);
		var title = new Label { Text = "🔧 " + Loc.Tr("sandbox.per_mod_title") + ": " + modName, Position = new(16, 8), Size = new(pw - 50, 26) };
		title.AddThemeFontSizeOverride("font_size", 14);
		title.AddThemeColorOverride("font_color", new Color(0.10f, 0.14f, 0.22f));
		dp.AddChild(title);
		var closeBtn = new Button { Text = "✕", Position = new(pw - 36, 5), Size = new(28, 28), Flat = true };
		closeBtn.AddThemeFontSizeOverride("font_size", 16);
		closeBtn.AddThemeColorOverride("font_color", Colors.Black);
		closeBtn.AddThemeColorOverride("font_hover_color", new Color(0.4f, 0.4f, 0.4f));
		closeBtn.Pressed += () => dp.QueueFree();
		dp.AddChild(closeBtn);

		float y = 50;
		var cfg = ModSandbox.GetModConfig(modId);

		// 🔒 沙箱等级
		var modeTitle = new Label { Text = "🔒 " + Loc.Tr("sandbox.mode_label"), Position = new(16, y), Size = new(pw - 32, 20) };
		modeTitle.AddThemeFontSizeOverride("font_size", 12);
		modeTitle.AddThemeColorOverride("font_color", new Color(0.15f, 0.4f, 0.7f));
		dp.AddChild(modeTitle);
		y += 22;

		// 各模式对应的颜色
		Color[] modeColors = { new Color(0.3f, 0.7f, 0.35f), new Color(0.15f, 0.4f, 0.7f), new Color(0.85f, 0.3f, 0.2f) };
		Color[] modeBgColors = { new Color(0.25f, 0.55f, 0.3f), new Color(0.15f, 0.18f, 0.22f), new Color(0.65f, 0.2f, 0.15f) };
		Color[] modeHoverColors = { new Color(0.35f, 0.65f, 0.4f), new Color(0.25f, 0.28f, 0.32f), new Color(0.75f, 0.3f, 0.25f) };

		// 颜色指示条
		var colorBar = new ColorRect { Color = modeColors[(int)cfg.Mode], Position = new(16, y), Size = new(4, 26) };
		dp.AddChild(colorBar);

		string[] modeLabels = { Loc.Tr("sandbox.mode_open"), Loc.Tr("sandbox.mode_strict"), Loc.Tr("sandbox.mode_absolute") };
		var modeOpt = new OptionButton();
		foreach (var m in modeLabels) modeOpt.AddItem(m);
		modeOpt.Selected = (int)cfg.Mode;
		modeOpt.Position = new(24, y);
		modeOpt.Size = new(pw - 40, 26);
		modeOpt.AddThemeFontSizeOverride("font_size", 11);
		modeOpt.AddThemeColorOverride("font_color", Colors.White);
		modeOpt.AddThemeColorOverride("font_hover_color", new Color(0.9f, 0.9f, 0.95f));
		modeOpt.AddThemeColorOverride("font_hover_pressed_color", new Color(0.9f, 0.9f, 0.95f));
		modeOpt.AddThemeStyleboxOverride("normal", new StyleBoxFlat { BgColor = modeBgColors[(int)cfg.Mode], CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4 });
		modeOpt.AddThemeStyleboxOverride("hover", new StyleBoxFlat { BgColor = modeHoverColors[(int)cfg.Mode], CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4 });
		dp.AddChild(modeOpt);
		y += 30;

		// 模式说明（颜色匹配）
		string[] modeDescs = {
			Loc.Tr("sandbox.mode_open_desc"),
			Loc.Tr("sandbox.mode_strict_desc"),
			Loc.Tr("sandbox.mode_absolute_desc")
		};
		var descLabel = new Label { Text = modeDescs[(int)cfg.Mode], Position = new(24, y), Size = new(pw - 40, 28) };
		descLabel.AddThemeFontSizeOverride("font_size", 9);
		descLabel.AddThemeColorOverride("font_color", modeColors[(int)cfg.Mode]);
		descLabel.AutowrapMode = TextServer.AutowrapMode.Word;
		dp.AddChild(descLabel);
		modeOpt.ItemSelected += (long i) =>
		{
			cfg.Mode = (ModSandbox.SandboxMode)(int)i;
			descLabel.Text = modeDescs[(int)i];
			descLabel.AddThemeColorOverride("font_color", modeColors[(int)i]);
			colorBar.Color = modeColors[(int)i];
			modeOpt.AddThemeStyleboxOverride("normal", new StyleBoxFlat { BgColor = modeBgColors[(int)i], CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4 });
		};
		y += 32;

		// 分隔线
		dp.AddChild(new ColorRect { Color = new Color(0.70f, 0.72f, 0.75f, 0.3f), Position = new(16, y), Size = new(pw - 32, 1) });
		y += 12;

		// 📂 白名单
		var wlTitle = new Label { Text = "📂 " + Loc.Tr("sandbox.whitelist"), Position = new(16, y), Size = new(pw - 32, 20) };
		wlTitle.AddThemeFontSizeOverride("font_size", 12);
		wlTitle.AddThemeColorOverride("font_color", new Color(0.15f, 0.4f, 0.7f));
		dp.AddChild(wlTitle);
		y += 22;

		// 已有白名单项（只读展示）
		float listY = y;
		float listH = 0;
		foreach (var p in cfg.Whitelist)
		{
			var pLabel = new Label { Text = "  • " + p, Position = new(20, listY), Size = new(pw - 52, 16) };
			pLabel.AddThemeFontSizeOverride("font_size", 10);
			pLabel.AddThemeColorOverride("font_color", new Color(0.3f, 0.55f, 0.3f));
			dp.AddChild(pLabel);
			listY += 16;
			listH += 16;
		}
		y = listY + 4;

		// 新增路径输入
		var addEdit = new LineEdit { Text = "", Position = new(16, y), Size = new(pw - 110, 24), PlaceholderText = Loc.Tr("sandbox.whitelist_hint") };
		addEdit.AddThemeFontSizeOverride("font_size", 11);
		dp.AddChild(addEdit);
		var addBtn = new Button { Text = "+", Position = new(pw - 88, y), Size = new(28, 24), Flat = true };
		addBtn.AddThemeFontSizeOverride("font_size", 14);
		addBtn.AddThemeColorOverride("font_color", new Color(0.2f, 0.55f, 0.3f));
		addBtn.AddThemeColorOverride("font_hover_color", new Color(0.4f, 0.4f, 0.4f));
		addBtn.AddThemeStyleboxOverride("normal", new StyleBoxFlat { BgColor = Colors.White, CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4, BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1, BorderColor = new Color(0.5f, 0.5f, 0.5f, 0.3f) });
		dp.AddChild(addBtn);
		var clearBtn = new Button { Text = Loc.Tr("sandbox.clear_all"), Position = new(pw - 56, y), Size = new(40, 24), Flat = true };
		clearBtn.AddThemeFontSizeOverride("font_size", 9);
		clearBtn.AddThemeColorOverride("font_color", new Color(0.8f, 0.3f, 0.3f));
		clearBtn.AddThemeColorOverride("font_hover_color", new Color(0.4f, 0.4f, 0.4f));
		dp.AddChild(clearBtn);

		// ── 按钮逻辑 ──
		System.Action refreshPanel = () => { dp.QueueFree(); ShowModSandboxPanel(parent, modId, modName); };

		addBtn.Pressed += () =>
		{
			string p = addEdit.Text.Trim();
			if (!string.IsNullOrEmpty(p))
			{
				cfg.Whitelist.Add(p);
				ModSandbox.SaveModConfig(modId);
				refreshPanel();
			}
		};
		addEdit.TextChanged += (t) => { };
		addEdit.ExpandToTextLength = false;

		clearBtn.Pressed += () =>
		{
			cfg.Whitelist.Clear();
			ModSandbox.SaveModConfig(modId);
			refreshPanel();
		};

		// 沙箱免责提示
		float disclaimerY = ph - 78;
		dp.AddChild(new ColorRect { Color = new Color(0.70f, 0.72f, 0.75f, 0.3f), Position = new(16, disclaimerY - 6), Size = new(pw - 32, 1) });
		var disclaimer = new Label
		{
			Text = Loc.Tr("sandbox.disclaimer"),
			Position = new(16, disclaimerY),
			Size = new(pw - 32, 28)
		};
		disclaimer.AddThemeFontSizeOverride("font_size", 8);
		disclaimer.AddThemeColorOverride("font_color", new Color(0.5f, 0.55f, 0.6f));
		disclaimer.AutowrapMode = TextServer.AutowrapMode.Word;
		dp.AddChild(disclaimer);

		// 保存并关闭按钮
		float btnY = ph - 44;
		var saveBtn = new Button
		{
			Text = Loc.Tr("sandbox.save"),
			Position = new(pw / 2 - 60, btnY),
			Size = new(120, 30),
			Flat = true
		};
		saveBtn.AddThemeFontSizeOverride("font_size", 13);
		saveBtn.AddThemeColorOverride("font_color", Colors.White);
		saveBtn.AddThemeColorOverride("font_hover_color", Colors.White);
		saveBtn.AddThemeStyleboxOverride("normal", new StyleBoxFlat { BgColor = new Color(0.2f, 0.55f, 0.3f), CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4 });
		saveBtn.AddThemeStyleboxOverride("hover", new StyleBoxFlat { BgColor = new Color(0.25f, 0.65f, 0.35f), CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4 });
		saveBtn.Pressed += () => { ModSandbox.SaveModConfig(modId); dp.QueueFree(); };
		dp.AddChild(saveBtn);
	}

	private void ShowDlcList()
	{
		if (DlcManager.Loaded.Count == 0) DlcManager.ScanAll();
		float pw = 480, ph = 500;
		var vp = GetViewport().GetVisibleRect().Size;
		var dp = new DragPanel { Position = new((vp.X - pw) / 2, (vp.Y - ph) / 2), Size = new(pw, ph) };
		dp.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = Colors.White, CornerRadiusTopLeft = 8, CornerRadiusTopRight = 8, CornerRadiusBottomLeft = 8, CornerRadiusBottomRight = 8 });
		dp.SetMeta("menu_dismissible", true);
		_ui.AddChild(dp);

		var title = LUI.Label(Loc.Tr("menu.dlc"), 16, new Color(0.10f, 0.14f, 0.22f));
		title.Position = new(20, 12);
		dp.AddChild(title);

		var dlcs = DlcManager.Loaded;
		float y = 50;

		if (dlcs.Count == 0)
		{
			var empty = LUI.Label(Loc.Tr("dlc.none"), 12, new Color(0.4f, 0.45f, 0.55f));
			empty.Position = new(20, y);
			empty.Size = new(pw - 40, 30);
			dp.AddChild(empty);
		}
		else
		{
			foreach (var d in dlcs)
			{
				float rowH = 40;

				var nameLbl = LUI.Label($"{d.Name} v{d.Version}", 13, new Color(0.10f, 0.14f, 0.22f));
				nameLbl.Position = new(20, y + 2);
				nameLbl.Size = new(pw - 180, rowH);
				dp.AddChild(nameLbl);

				if (!string.IsNullOrEmpty(d.Author))
				{
					var authLbl = LUI.Label(d.Author, 9, new Color(0.5f, 0.5f, 0.55f));
					authLbl.Position = new(20, y + 18);
					authLbl.Size = new(pw - 180, 14);
					dp.AddChild(authLbl);
				}

				if ((d.Type == "minigame" || d.LoadedScript != null) && (d.LoadedScene != null || d.LoadedScript != null))
				{
					bool enabled = DlcManager.IsDlcEnabled(d.Id);
					var toggleBtn = new Button { Text = enabled ? Loc.Tr("dlc.disable") : Loc.Tr("dlc.enable"), Position = new(pw - 110, y + 4), Size = new(90, 30) };
					toggleBtn.AddThemeFontSizeOverride("font_size", 12);
					toggleBtn.AddThemeColorOverride("font_color", Colors.White);
					toggleBtn.AddThemeColorOverride("font_hover_color", new Color(0.8f, 0.8f, 0.8f));
					if (enabled)
					{
						toggleBtn.AddThemeStyleboxOverride("normal", new StyleBoxFlat { BgColor = new Color(0.6f, 0.2f, 0.2f), CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4 });
						toggleBtn.AddThemeStyleboxOverride("hover", new StyleBoxFlat { BgColor = new Color(0.5f, 0.15f, 0.15f), CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4 });
					}
					else
					{
						toggleBtn.AddThemeStyleboxOverride("normal", new StyleBoxFlat { BgColor = new Color(0.2f, 0.5f, 0.3f), CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4 });
						toggleBtn.AddThemeStyleboxOverride("hover", new StyleBoxFlat { BgColor = new Color(0.15f, 0.4f, 0.25f), CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4 });
					}
					var captured = d;
					Button btnRef = toggleBtn;
					toggleBtn.Pressed += () => {
						bool now = !DlcManager.IsDlcEnabled(captured.Id);
						if (now) DlcManager.EnableDlc(captured.Id);
						else DlcManager.DisableDlc(captured.Id);
						btnRef.Text = now ? Loc.Tr("dlc.disable") : Loc.Tr("dlc.enable");
						var style = now
							? new StyleBoxFlat { BgColor = new Color(0.6f, 0.2f, 0.2f), CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4 }
							: new StyleBoxFlat { BgColor = new Color(0.2f, 0.5f, 0.3f), CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4 };
						btnRef.AddThemeStyleboxOverride("normal", style);
						btnRef.AddThemeStyleboxOverride("hover", style);
					};
					dp.AddChild(toggleBtn);
				}

				if (!string.IsNullOrEmpty(d.Description))
				{
					var desc = LUI.Label(d.Description, 9, new Color(0.4f, 0.45f, 0.55f));
					desc.Position = new(20, y + (string.IsNullOrEmpty(d.Author) ? 18 : 32));
					desc.Size = new(pw - 80, 14);
					dp.AddChild(desc);
					rowH = Mathf.Max(rowH, 50);
				}

				y += rowH + 6;
			}
		}

		var botClose = new Button { Text = Loc.Tr("set.cancel"), Flat = true, Position = new(pw / 2 - 50, Mathf.Max(y + 20, ph - 50)), Size = new(100, 32) };
		botClose.AddThemeFontSizeOverride("font_size", 12);
		botClose.AddThemeColorOverride("font_color", Colors.Black);
		botClose.AddThemeColorOverride("font_hover_color", new Color(0.4f, 0.4f, 0.4f));
		botClose.Pressed += () => dp.QueueFree();
		dp.AddChild(botClose);
	}

	private void LaunchMinigameFromMenu(DlcManifest dlc)
	{
		if (dlc.LoadedScript != null)
		{
			var n = new Node { Name = "MG_" + dlc.Id };
			n.SetScript(dlc.LoadedScript);
			_ui.AddChild(n);
			DlcManager.MarkRunning(dlc.Id, n);
			try { n.Call("OnLoad", Services.GameManager, new Variant()); } catch { }
		}
	}

	private void ShowMinigamePicker(IReadOnlyList<DlcManifest> games)
	{
		var modGames = DlcManager.ModMinigames.ToList();
		var menu = new PopupMenu();
		int i = 0;
		foreach (var g in games)
		{
			menu.AddItem($"{g.Name} v{g.Version}", i);
			menu.SetItemTooltip(i, g.Description);
			i++;
		}
		int dlcCount = i;
		foreach (var m in modGames)
		{
			menu.AddItem(m.Name, i);
			i++;
		}
		menu.Position = (Vector2I)(GetViewport().GetMousePosition());
		menu.IdPressed += (long id) =>
		{
			if (id >= 0 && id < dlcCount)
				LaunchMinigameFromMenu(games[(int)id]);
			else if (id >= dlcCount && id < dlcCount + modGames.Count)
			{
				var cb = modGames[(int)id - dlcCount].LaunchFunc;
				cb.Call();
			}
			menu.QueueFree();
		};
		_ui.AddChild(menu);
		menu.Popup();
	}

	private void ShowModRiskConfirm(ModManifest mod, Action onAccept, Action onDecline)
	{
		var scan = ModSecurityScanner.ScanMod(mod.Folder, mod.Id);
		int totalRisks = scan.Patterns.Count + (scan.DllFiles.Count > 0 ? 1 : 0) + (scan.ScriptFiles.Count > 0 ? 1 : 0);

		if (totalRisks == 0) { onAccept(); return; }

		var parts = new System.Collections.Generic.List<string>();

		int riskTypes = (scan.Patterns.Count > 0 ? 1 : 0) + (scan.DllFiles.Count > 0 ? 1 : 0) + (scan.ScriptFiles.Count > 0 ? 1 : 0);
		if (riskTypes >= 3) parts.Add(Loc.Tr("mod_risk.summary_3"));
		else if (riskTypes == 2) parts.Add(Loc.Tr("mod_risk.summary_2"));
		else parts.Add(Loc.Tr("mod_risk.summary_1"));

		if (scan.Patterns.Count > 0)
		{
			parts.Add($"\n⚠️ {Loc.Tr("mod_risk.danger_patterns")}:");
			for (int pi = 0; pi < Mathf.Min(scan.Patterns.Count, 10); pi++)
			{
				var p = scan.Patterns[pi];
				parts.Add($"   {p.File}:{p.Line}: {p.Code} ← {p.Reason}");
			}
		}
		if (scan.DllFiles.Count > 0)
		{
			parts.Add($"\n⚠️ {Loc.Tr("mod_risk.dll_found")}:");
			foreach (var dll in scan.DllFiles) parts.Add($"   - {dll}");
			parts.Add($"   {Loc.Tr("mod_risk.dll_warn")}");
		}
		if (scan.ScriptFiles.Count > 0)
		{
			parts.Add($"\n⚠️ {Loc.Tr("mod_risk.script_files")}:");
			foreach (var sf in scan.ScriptFiles) parts.Add($"   - {sf}");
			parts.Add($"   {Loc.Tr("mod_risk.script_warn")}");
		}
		parts.Add($"\n{Loc.Tr("mod_risk.disclaimer")}");

		ShowRiskyModDetails(mod, scan, riskTypes, string.Join("\n", parts), onAccept, onDecline);
	}

	private void ShowRiskyModDetails(ModManifest mod, ScanResult scan, int riskTypes, string msg, Action onAccept, Action onDecline)
	{
		var vp = GetViewport().GetVisibleRect().Size;
		var S = (Func<float, float>)(v => v * _uiScale);
		float pw = S(500), ph = S(420);
		Color accent = riskTypes >= 3 ? new Color(0.9f, 0.15f, 0.15f) : riskTypes == 2 ? new Color(0.95f, 0.4f, 0.1f) : new Color(0.95f, 0.55f, 0.1f);

		var dp = new DragPanel { Position = new(vp.X / 2 - pw / 2, vp.Y / 2 - ph / 2), Size = new(pw, ph) };
		dp.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = new Color(1, 1, 1), CornerRadiusTopLeft = 10, CornerRadiusTopRight = 10, CornerRadiusBottomLeft = 10, CornerRadiusBottomRight = 10, BorderWidthLeft = 2, BorderWidthTop = 2, BorderWidthRight = 2, BorderWidthBottom = 2, BorderColor = accent });
		_ui.AddChild(dp);

		float y = S(14);
		var title = new Label { Text = $"⚠️ {Loc.Tr("mod_risk.title")}: {mod.Name}", Position = new(S(16), y), Size = new(pw - S(32), S(28)) };
		title.AddThemeFontSizeOverride("font_size", 15); title.AddThemeColorOverride("font_color", new Color(0.8f, 0.15f, 0.15f));
		dp.AddChild(title);
		y += S(32);

		var scroll = new ScrollContainer { Position = new(S(16), y), Size = new(pw - S(32), ph - y - S(56)) };
		scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
		var msgLabel = new Label { Text = msg };
		msgLabel.AddThemeFontSizeOverride("font_size", 10);
		msgLabel.AddThemeColorOverride("font_color", new Color(0.12f, 0.14f, 0.18f));
		msgLabel.AutowrapMode = TextServer.AutowrapMode.Word;
		msgLabel.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
		scroll.AddChild(msgLabel);
		dp.AddChild(scroll);

		float btnY = ph - S(44);
		var acceptBtn = new Button { Text = Loc.Tr("mod_risk.confirm_risk"), Position = new(S(16), btnY), Size = new(S(200), S(34)) };
		acceptBtn.AddThemeFontSizeOverride("font_size", 12);
		acceptBtn.AddThemeColorOverride("font_color", new Color(0.9f, 0.2f, 0.2f));
		acceptBtn.AddThemeColorOverride("font_hover_color", new Color(0.6f, 0.05f, 0.05f));
		acceptBtn.AddThemeStyleboxOverride("normal", MakeBtnStyle(new Color(1f, 0.95f, 0.95f), new Color(0.9f, 0.3f, 0.2f)));
		acceptBtn.AddThemeStyleboxOverride("hover", MakeBtnStyle(new Color(1f, 0.85f, 0.85f), new Color(0.9f, 0.2f, 0.1f)));
		acceptBtn.Pressed += () => { dp.QueueFree(); ShowModFurtherConfirm(mod, scan, riskTypes, onAccept, onDecline); };
		dp.AddChild(acceptBtn);

		var openBtn = new Button { Text = Loc.Tr("mod_risk.open_folder"), Position = new(S(220), btnY), Size = new(S(130), S(34)), Flat = true };
		openBtn.AddThemeFontSizeOverride("font_size", 11);
		openBtn.AddThemeColorOverride("font_color", new Color(0.2f, 0.3f, 0.6f));
		openBtn.AddThemeColorOverride("font_hover_color", new Color(0.4f, 0.5f, 0.8f));
		var modFolder = mod.Folder;
		openBtn.Pressed += () => { string abs = ProjectSettings.GlobalizePath(modFolder); OS.ShellShowInFileManager(abs); };
		dp.AddChild(openBtn);

		var declineBtn = new Button { Text = Loc.Tr("mod_risk.reject"), Position = new(pw - S(124), btnY), Size = new(S(110), S(34)), Flat = true };
		declineBtn.AddThemeFontSizeOverride("font_size", 12);
		declineBtn.AddThemeColorOverride("font_color", new Color(0.4f, 0.4f, 0.4f));
		declineBtn.AddThemeColorOverride("font_hover_color", new Color(0.8f, 0.2f, 0.2f));
		declineBtn.Pressed += () => { dp.QueueFree(); onDecline(); };
		dp.AddChild(declineBtn);
	}

	private void ShowModFurtherConfirm(ModManifest mod, ScanResult scan, int riskTypes, Action onAccept, Action onDecline)
	{
		if (riskTypes >= 3)
		{
			var vp = GetViewport().GetVisibleRect().Size;
			var dp = new DragPanel { Position = new(vp.X / 2 - 200, vp.Y / 2 - 80), Size = new(400, 160) };
			dp.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = new Color(1, 1, 1), CornerRadiusTopLeft = 10, CornerRadiusTopRight = 10, CornerRadiusBottomLeft = 10, CornerRadiusBottomRight = 10, BorderWidthLeft = 2, BorderWidthTop = 2, BorderWidthRight = 2, BorderWidthBottom = 2, BorderColor = new Color(0.9f, 0.2f, 0.2f) });
			_ui.AddChild(dp);

			var title = new Label { Text = Loc.Tr("mod_risk.troll_title"), Position = new(16, 14), Size = new(368, 26) };
			title.AddThemeFontSizeOverride("font_size", 15); title.AddThemeColorOverride("font_color", new Color(0.8f, 0.15f, 0.15f));
			dp.AddChild(title);

			var msg = new Label { Text = Loc.Tr("mod_risk.troll_msg"), Position = new(16, 44), Size = new(368, 60) };
			msg.AddThemeFontSizeOverride("font_size", 11); msg.AddThemeColorOverride("font_color", new Color(0.15f, 0.15f, 0.2f));
			msg.AutowrapMode = TextServer.AutowrapMode.Word;
			dp.AddChild(msg);

			var okBtn = new Button { Text = Loc.Tr("mod_risk.troll_confirm"), Position = new(16, 114), Size = new(190, 34) };
			okBtn.AddThemeFontSizeOverride("font_size", 12); okBtn.AddThemeColorOverride("font_color", new Color(0.9f, 0.2f, 0.2f));
			okBtn.AddThemeColorOverride("font_hover_color", new Color(0.6f, 0.05f, 0.05f));
			okBtn.AddThemeStyleboxOverride("normal", MakeBtnStyle(new Color(1f, 0.95f, 0.95f), new Color(0.9f, 0.3f, 0.2f)));
			okBtn.AddThemeStyleboxOverride("hover", MakeBtnStyle(new Color(1f, 0.85f, 0.85f), new Color(0.9f, 0.2f, 0.1f)));
			okBtn.Pressed += () => { dp.QueueFree(); ShowModTimedConfirm(mod, riskTypes, onAccept, onDecline); };
			dp.AddChild(okBtn);

			var cancelBtn = new Button { Text = Loc.Tr("mod_risk.cancel"), Position = new(220, 114), Size = new(130, 34), Flat = true };
			cancelBtn.AddThemeFontSizeOverride("font_size", 12);
			cancelBtn.AddThemeColorOverride("font_color", new Color(0.4f, 0.4f, 0.4f));
			cancelBtn.AddThemeColorOverride("font_hover_color", new Color(0.8f, 0.2f, 0.2f));
			cancelBtn.Pressed += () => { dp.QueueFree(); onDecline(); };
			dp.AddChild(cancelBtn);
		}
		else
		{
			ShowModTimedConfirm(mod, riskTypes, onAccept, onDecline);
		}
	}

	private StyleBoxFlat MakeBtnStyle(Color bg, Color border)
	{
		return new StyleBoxFlat { BgColor = bg, BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1, BorderColor = border, CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4 };
	}

	private void ShowModTimedConfirm(ModManifest mod, int riskTypes, Action onAccept, Action onDecline)
	{
		var vp = GetViewport().GetVisibleRect().Size;
		var S = (Func<float, float>)(v => v * _uiScale);
		float pw = S(500), ph = S(240);

		var dp = new DragPanel { Position = new(vp.X / 2 - pw / 2, vp.Y / 2 - ph / 2), Size = new(pw, ph) };
		dp.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = new Color(1, 1, 1), CornerRadiusTopLeft = 10, CornerRadiusTopRight = 10, CornerRadiusBottomLeft = 10, CornerRadiusBottomRight = 10, BorderWidthLeft = 2, BorderWidthTop = 2, BorderWidthRight = 2, BorderWidthBottom = 2, BorderColor = new Color(0.9f, 0.3f, 0.2f) });
		_ui.AddChild(dp);

		var title = new Label { Text = Loc.Tr("mod_risk.final_title"), Position = new(S(16), S(12)), Size = new(pw - S(32), S(26)) };
		title.AddThemeFontSizeOverride("font_size", 15); title.AddThemeColorOverride("font_color", new Color(0.8f, 0.15f, 0.15f));
		dp.AddChild(title);

		float msgY = S(44), msgW = pw - S(32), msgH = ph - S(96);
		var sc = new ScrollContainer { Position = new(S(16), msgY), Size = new(msgW, msgH) };
		sc.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
		var msg = new Label { Text = Loc.TrF("mod_risk.final_msg_fmt", riskTypes) };
		msg.AddThemeFontSizeOverride("font_size", 10); msg.AddThemeColorOverride("font_color", new Color(0.12f, 0.14f, 0.18f));
		msg.AutowrapMode = TextServer.AutowrapMode.Word;
		msg.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
		sc.AddChild(msg);
		dp.AddChild(sc);

		int remain = 5;
		float btnY = ph - S(40);
		var confirmBtn = new Button { Text = Loc.TrF("mod_risk.timed_btn", remain), Position = new(S(16), btnY), Size = new(S(300), S(30)), Disabled = true };
		confirmBtn.AddThemeFontSizeOverride("font_size", 12);
		confirmBtn.AddThemeColorOverride("font_color", new Color(0.5f, 0.5f, 0.5f));
		confirmBtn.AddThemeStyleboxOverride("normal", MakeBtnStyle(new Color(0.9f, 0.9f, 0.9f), new Color(0.6f, 0.6f, 0.6f)));
		confirmBtn.AddThemeStyleboxOverride("hover", MakeBtnStyle(new Color(0.85f, 0.85f, 0.85f), new Color(0.5f, 0.5f, 0.5f)));
		dp.AddChild(confirmBtn);

		var cancelBtn = new Button { Text = Loc.Tr("mod_risk.cancel"), Position = new(pw - S(110), btnY), Size = new(S(100), S(30)), Flat = true };
		cancelBtn.AddThemeFontSizeOverride("font_size", 12);
		cancelBtn.AddThemeColorOverride("font_color", new Color(0.4f, 0.4f, 0.4f));
		cancelBtn.AddThemeColorOverride("font_hover_color", new Color(0.8f, 0.2f, 0.2f));
		cancelBtn.Pressed += () => { dp.QueueFree(); onDecline(); };
		dp.AddChild(cancelBtn);

		var timer = new Timer { WaitTime = 1, OneShot = false };
		dp.AddChild(timer);
		timer.Timeout += () =>
		{
			remain--;
			if (remain > 0)
			{
				confirmBtn.Text = Loc.TrF("mod_risk.timed_btn", remain);
			}
			else
			{
				timer.Stop(); timer.QueueFree();
				confirmBtn.Text = Loc.Tr("mod_risk.timed_ready");
				confirmBtn.Disabled = false;
				confirmBtn.AddThemeColorOverride("font_color", new Color(0.9f, 0.2f, 0.2f));
				confirmBtn.AddThemeColorOverride("font_hover_color", new Color(0.6f, 0.05f, 0.05f));
				confirmBtn.AddThemeStyleboxOverride("normal", MakeBtnStyle(new Color(1f, 0.95f, 0.95f), new Color(0.9f, 0.3f, 0.2f)));
				confirmBtn.AddThemeStyleboxOverride("hover", MakeBtnStyle(new Color(1f, 0.85f, 0.85f), new Color(0.9f, 0.2f, 0.1f)));
				confirmBtn.Pressed += () => { dp.QueueFree(); onAccept(); };
			}
		};
		timer.Start();
	}

	private static AudioStream LoadWavFallback(string path)
	{
		if (!FileAccess.FileExists(path)) return null;
		var f = FileAccess.Open(path, FileAccess.ModeFlags.Read);
		if (f == null) return null;
		int len = (int)f.GetLength();
		var buf = f.GetBuffer(len);
		f.Close();
		if (len < 44) return null;

		int sr = buf[24] | (buf[25] << 8) | (buf[26] << 16) | (buf[27] << 24);
		int ch = buf[22] | (buf[23] << 8);
		int bits = buf[34] | (buf[35] << 8);
		int pos = 12, dSize = 0;
		while (pos < len - 8)
		{
			int csz = buf[pos+4] | (buf[pos+5] << 8) | (buf[pos+6] << 16) | (buf[pos+7] << 24);
			if (buf[pos]=='d' && buf[pos+1]=='a' && buf[pos+2]=='t' && buf[pos+3]=='a') { dSize = csz; break; }
			pos += 8 + csz;
		}
		pos += 8;
		if (dSize <= 0 || pos >= len) return null;
		int pcmLen = Mathf.Min(dSize, len - pos);
		var pcm = new byte[pcmLen];
		System.Buffer.BlockCopy(buf, pos, pcm, 0, pcmLen);

		return new AudioStreamWav
		{
			Data = pcm, LoopMode = AudioStreamWav.LoopModeEnum.Disabled,
			Format = bits == 8 ? AudioStreamWav.FormatEnum.Format8Bits : AudioStreamWav.FormatEnum.Format16Bits,
			MixRate = sr, Stereo = ch >= 2
		};
	}

	private CanvasLayer _menuLogOverlay;
	private Control _beforeLogFocus;
	private void CloseMenuLog()
	{
		_menuLogOverlay?.QueueFree();
		_menuLogOverlay = null;
		_ui.FocusBehaviorRecursive = Control.FocusBehaviorRecursiveEnum.Inherited;
		if (GodotObject.IsInstanceValid(_beforeLogFocus) && _beforeLogFocus.IsVisibleInTree()) _beforeLogFocus.GrabFocus();
		_beforeLogFocus = null;
	}
	private void ShowMenuModLog()
	{
		if (_menuLogOverlay != null) { CloseMenuLog(); return; }
		string text = DlcManager.ReadLog();
		if (string.IsNullOrEmpty(text)) text = Loc.Tr("menu.mod_log_empty");

		_menuLogOverlay = new CanvasLayer { Layer = 128 };
		AddChild(_menuLogOverlay);
		_beforeLogFocus = GetViewport().GuiGetFocusOwner();
		_ui.FocusBehaviorRecursive = Control.FocusBehaviorRecursiveEnum.Disabled;
		var shade = new ColorRect { Color = new Color(0.08f, 0.16f, 0.19f, .52f) };
		_menuLogOverlay.AddChild(shade);
		shade.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
		var vp = GetViewport().GetVisibleRect().Size;
		var panel = new Panel { Position = new(40, 40), Size = new(vp.X - 80, vp.Y - 80) };
		panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = new Color(0.08f, 0.08f, 0.12f, 0.95f), CornerRadiusTopLeft = 8, CornerRadiusTopRight = 8, CornerRadiusBottomLeft = 8, CornerRadiusBottomRight = 8 });
		_menuLogOverlay.AddChild(panel);

		var title = new Label { Text = Loc.Tr("menu.mod_log_title") + "  [F9]", Position = new(20, 12), Size = new(300, 30) };
		title.AddThemeFontSizeOverride("font_size", 16);
		title.AddThemeColorOverride("font_color", new Color(0.8f, 0.9f, 1f));
		panel.AddChild(title);

		float sw = vp.X - 100;
		var scroll = new ScrollContainer { Position = new(10, 50), Size = new(sw, panel.Size.Y - 70) };
		panel.AddChild(scroll);
		var label = new Label();
		label.Text = text;
		label.AutowrapMode = TextServer.AutowrapMode.Arbitrary;
		label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
		label.CustomMinimumSize = new(sw - 20, 0);
		label.AddThemeFontSizeOverride("font_size", 11);
		label.AddThemeColorOverride("font_color", new Color(0.7f, 0.8f, 0.9f));
		scroll.AddChild(label);

		var close = new Button { Text = Loc.Tr("menu.close"), Position = new(panel.Size.X - 100, 10), Size = new(80, 28) };
		close.AddThemeFontSizeOverride("font_size", 12);
		close.Pressed += CloseMenuLog;
		panel.AddChild(close);
		close.GrabFocus();
	}
}
