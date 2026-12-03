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
	private AudioStreamPlayer _menuMusic;
	private AudioStream _unsharedMenuMusic;
	private AudioStreamMP3 _roomMusicSource;
	private double _musicSyncProbe;
	private string _menuTrack = "";

	private float _uiScale = 1.0f;

	// ── UI 缩放：Control.Scale + PivotOffset，所有子控件自动等比缩放 ──

	public override void _Ready()
	{
		if (GlobalSettings.MultiplayerCareerSaves)
		{
			GlobalSettings.MultiplayerCareerSaves = false;
			if (StudioMultiplayer.Instance?.InRoom == true) StudioMultiplayer.Instance.Leave();
		}
		if (WorkshopUploadWindow.TryLaunch(this)) return;
		if (!SteamManager.RequireGameLicense(this)) return;
		AddChild(new UiKeyboard());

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

		GlobalSettings.EnsureLoaded();
		RecordCollection.LoadProfile();
		EndingAlbum.QueueSteamAchievements();

		Loc.Init();
		LoadMenuTranslations();
		RefreshManifestText();

		_uiScale = 1.0f; // UI 缩放已隐藏
		GlobalSettings.ApplyAll(GetWindow());
		BuildUI();
		if (StudioMultiplayer.Instance is { } multiplayer)
		{
			void PromptInvite()
			{
				if (multiplayer.State?.Phase == StudioMatchPhase.Office && IsInsideTree())
					Callable.From(EnterNetworkOffice).CallDeferred();
				else if (multiplayer.PendingInvite != 0 && IsInsideTree()) CallDeferred(nameof(ShowMultiplayer));
			}
			multiplayer.Changed += PromptInvite;
			multiplayer.Changed += ApplyMusicVol;
			TreeExiting += () => { multiplayer.Changed -= PromptInvite; multiplayer.Changed -= ApplyMusicVol; };
			PromptInvite();
		}
		StudioBootIntro.PlayOnce(this);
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

	private AudioStream _extensionMenuOriginal;
	internal bool SetExtensionMenuMusic(AudioStream track)
	{
		if (_menuMusic == null || !IsInstanceValid(_menuMusic)) return false;
		if (track != null)
		{
			if (_extensionMenuOriginal == null) _extensionMenuOriginal = _menuMusic.Stream;
			_menuMusic.Stream = track;
		}
		else if (_extensionMenuOriginal != null)
		{
			_menuMusic.Stream = _extensionMenuOriginal;
			_extensionMenuOriginal = null;
		}
		ApplyMusicVol();
		return true;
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

	public override void _Process(double delta)
	{
		if (_roomMusicSource == null) return;
		_musicSyncProbe += delta;
		if (_musicSyncProbe < 1) return;
		_musicSyncProbe = 0;
		ApplyMusicVol();
	}

	private void ApplyMusicVol()
	{
		if (_menuMusic?.Stream == null) return;
		var room = StudioMultiplayer.Instance;
		var shared = room?.RoomMusic();
		if (shared != null && _menuMusic.Stream != shared)
		{
			if (_menuMusic.Stream != _roomMusicSource) _unsharedMenuMusic = _menuMusic.Stream;
			_menuMusic.Stream = shared;
		}
		else if (shared == null && _roomMusicSource != null)
		{
			if (_menuMusic.Stream == _roomMusicSource) _menuMusic.Stream = _unsharedMenuMusic;
			_unsharedMenuMusic = null;
		}
		_roomMusicSource = shared;
		if (GlobalSettings.MusicEnabled && GlobalSettings.SoundEnabled && GlobalSettings.MusicVolume > 0)
		{
			float mv = GlobalSettings.MusicVolume / 100f * 80f - 80f;
			_menuMusic.VolumeDb = mv;
			float length = (float)(shared?.GetLength() ?? 0);
			float position = length > 0 ? (float)(room.MusicPosition % length) : 0;
			if (!_menuMusic.Playing) _menuMusic.Play(position);
			else if (length > 0)
			{
				float distance = Mathf.Abs(_menuMusic.GetPlaybackPosition() - position);
				if (Mathf.Min(distance, Mathf.Abs(length - distance)) > 1.25f) _menuMusic.Seek(position);
			}
		}
		else { _menuMusic.Stop(); }
	}

	public override void _Input(InputEvent @event)
	{
		if (_ui == null || EndingScreening.IsShowing(GetTree()) || StudioArcade.RouteInput(@event, GetViewport())) return;
		UiKeyboard.ReleaseEditorOnOutsideClick(GetViewport(), @event);
		if (UiKeyboard.CancelComposition(GetViewport(), @event)) return;
		if (@event is not InputEventKey { Keycode: Key.Escape } key) return;
		if (_menuLogOverlay == null)
		{
			SyncPanels(); // A sheet may open or queue deletion before the deferred focus update.

		}
		if (key.Pressed && !key.Echo)
		{
			if (_menuLogOverlay != null) CloseMenuLog();
			else if (_activePanel != null || _ui.GetChildren().OfType<DragPanel>().Any(p => p.IsCompactCard && p.IsVisibleInTree() && !p.IsQueuedForDeletion())) CloseTopPanel();
			else ShowTitleOptions();
		}
		GetViewport().SetInputAsHandled();
	}

	public override void _UnhandledInput(InputEvent @event)
	{
		if (EndingScreening.IsShowing(GetTree()) || StudioArcade.IsPlaying) return;
		var args = ModMethodOverride.Args(("event", @event));
		ModMethodOverride.CallVoid("menumanager_unhandled_input", args, () =>
		{
			if (@event is InputEventKey { Keycode: Key.F9, Pressed: true }) ShowMenuModLog();
		});
	}

	private void ShowTitleOptions()
	{
		var panel = new DragPanel { Name = "TitleOptions", Size = new(420, 240), MinimumWindowSize = new(300, 210) };
		var body = WorkspaceUi.SheetBody(panel, Loc.Tr("menu.title"), panel.QueueFree, out _);
		body.AddChild(WorkspaceUi.ActionButton(Loc.Tr("ui.back"), panel.QueueFree, primary: true));
		body.AddChild(WorkspaceUi.ActionButton(Loc.Tr("menu.settings"), () => { OnSettings(); _ui.MoveChild(_settingsPanel, -1); }));
		body.AddChild(WorkspaceUi.ActionButton(Loc.Tr("menu.exit"), () => GetTree().Quit()));
		_ui.AddChild(panel);
		CenterPanels();
	}

	private void CloseTopPanel()
	{
		var compact = _ui.GetChildren().OfType<DragPanel>().LastOrDefault(p => p.IsCompactCard && p.IsVisibleInTree() && !p.IsQueuedForDeletion());
		if (compact != null && (_activePanel == null || compact.GetIndex() > _activePanel.GetIndex()))
		{
			UiEscape.Dismiss(compact);
			return;
		}
		if (_activePanel == null || !GodotObject.IsInstanceValid(_activePanel)) return;
		if (_activePanel == _settingsPanel) { _settingsPanel.Hide(); GlobalSettings.Save(); }
		else if (_activePanel == _loadPanel || _activePanel == _aboutPanel) _activePanel.Hide();
		else if (_activePanel == _thanksPanel) { _thanksPanel.QueueFree(); _thanksPanel = null; }
		else if (_activePanel.IsInGroup(UiEscape.Pages)) UiEscape.Dismiss(_activePanel);
		else _activePanel.QueueFree();
	}

	private Label MkLabel(string text, float x, float y, float w, float h, float fs, Color color, HorizontalAlignment ha = HorizontalAlignment.Left)
	{
		var l = new Label { Text = text, Position = new(x, y), Size = new(w, h), HorizontalAlignment = ha };
		l.AddThemeFontSizeOverride("font_size", (int)fs);
		l.AddThemeColorOverride("font_color", color);
		return l;
	}

	private DragPanel MkPanel(float x, float y, float w, float h)
	{
		var p = new DragPanel { Position = new(x, y), Size = new(w, h) };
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

	public override void _ExitTree()
	{
		if (GodotObject.IsInstanceValid(_menuMusic))
		{
			_menuMusic.Finished -= ApplyMusicVol;
			_menuMusic.Stop();
			_menuMusic.Stream = null;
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
		if (!DlcManager.HasScanned) DlcManager.ScanAll();

		_home = new StudioMenuHome { Name = "StudioMenu" };
		_ui.AddChild(_home);
		_home.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
		_home.Build(OnNewGame, OnContinue, OnLoadGame, OnSettings, ShowModList, ShowDlcList, ShowRecordAlbum, ShowEndingGallery,
			OnAbout, () => GetTree().Quit(), () => StudioArcade.ShowPicker(_ui), ShowMultiplayer,
			GameManager.CanRebirthFromEnding ? () =>
			{
				if (!GameManager.RebirthFromEnding(GetTree())) GD.PushWarning(Loc.Tr("legacy.rebirth_error"));
			} : null);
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
				if (panel is EndingGalleryMenu gallery) gallery.Fit(_ui.Size);
				if (panel is StudioMultiplayerWindow multiplayer) multiplayer.Fit(_ui.Size);
				panel.Position = ((_ui.Size - panel.Size) / 2).Round();
			}
	}

	private void ShowMultiplayer()
	{
		if (StudioMultiplayer.Instance == null || !IsInstanceValid(_ui) || !IsInsideTree()) return;
		if (_ui.GetNodeOrNull<StudioMultiplayerWindow>("MultiplayerRoom") is { } open && !open.IsQueuedForDeletion())
		{
			_ui.MoveChild(open, -1);
			QueuePanelSync();
			return;
		}
		var panel = new StudioMultiplayerWindow { Name = "MultiplayerRoom", MinimumWindowSize = new(400, 330) };
		_ui.AddChild(panel);
		panel.Fit(_ui.Size);
		panel.Build();
		CenterPanels();
		QueuePanelSync();
	}

	private void ShowRecordAlbum()
	{
		var album = new RecordAlbumMenu { Name = "RecordAlbum" };
		_ui.AddChild(album);
		album.Build(_menuTrack, id => SetMenuTrack(id, true));
		CenterPanels();
	}

	private void ShowEndingGallery()
	{
		// Recover already-earned routes from saves created before the profile tracked them.
		for (int slot = 1; slot <= 5; slot++) SaveFileIO.ImportEndingProgress(GlobalSettings.GetSlotReadPath(slot));
		SaveFileIO.ImportEndingProgress(GlobalSettings.GetAutoSavePath());
		EndingAlbum.QueueSteamAchievements();
		var gallery = new EndingGalleryMenu { Name = "EndingGallery" };
		_ui.AddChild(gallery);
		gallery.Build();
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
		var panels = _ui.GetChildren().OfType<Panel>().Where(p => p.Visible && !p.IsQueuedForDeletion() && p is not DragPanel { IsCompactCard: true }).ToList();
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

	private void BuildSettingsPanel(float cx, float cy)
	{
		_settingsPanel = SettingsSheet.Build(new Vector2(cx * 2, cy * 2), () => _settingsPanel.Hide(), ApplyMusicVol, index =>
		{
			Loc.SelectPreference(index);
			GlobalSettings.Save();
			GetTree().ReloadCurrentScene();
		});
		_settingsPanel.Hide();
		_ui.AddChild(_settingsPanel);
	}

	private void BuildAboutPanel(float cx, float cy)
	{
		var viewport = new Vector2(cx * 2, cy * 2);
		var size = new Vector2(680, 580).Min(viewport - new Vector2(36, 36));
		var panel = new DragPanel { Name = "AboutSheet", Position = ((viewport - size) / 2).Round(),
			Size = size, MinimumWindowSize = new(385, 260), DragZoneHeight = 46, ClipContents = true };
		_aboutPanel = panel;
		panel.Hide();
		_ui.AddChild(panel);
		var body = WorkspaceUi.SheetBody(panel, Loc.Tr("menu.about"), panel.Hide, out _);

		void AddRichText(VBoxContainer parent, string key)
		{
			var text = new RichTextLabel { Text = Loc.Tr(key), BbcodeEnabled = true,
				FitContent = true, ScrollActive = false, SelectionEnabled = true,
				AutowrapMode = TextServer.AutowrapMode.WordSmart };
			text.AddThemeFontSizeOverride("normal_font_size", 14);
			text.AddThemeColorOverride("default_color", WorkspaceUi.Ink);
			text.MetaClicked += meta => OS.ShellOpen(meta.AsString());
			parent.AddChild(text);
		}

		var contact = WorkspaceUi.Card(body);
		WorkspaceUi.Heading(contact, Loc.Tr("about.contact_heading"));
		foreach (string key in new[] { "dev", "qq", "email", "group", "github", "ai_credit" })
			AddRichText(contact, "about." + key);

		var music = WorkspaceUi.Card(body);
		WorkspaceUi.Heading(music, Loc.Tr("about.music_credit"));
		void AddTrack(string title, string isrc)
		{
			var row = WorkspaceUi.Stack(3);
			row.AddChild(WorkspaceUi.Text($"{title} — Kevin MacLeod", 15));
			var links = WorkspaceUi.Actions();
			void AddLink(string caption, string uri)
			{
				var link = new LinkButton { Text = caption, Uri = uri, TooltipText = uri,
					AccessibilityName = $"{title} — {caption}", FocusMode = Control.FocusModeEnum.All };
				foreach (string color in new[] { "font_color", "font_focus_color", "font_hover_color", "font_pressed_color" })
					link.AddThemeColorOverride(color, WorkspaceUi.Accent);
				links.AddChild(link);
			}
			AddLink(Loc.Tr("about.music_source"), $"https://incompetech.com/music/royalty-free/index.html?isrc={isrc}");
			AddLink("CC BY 4.0", "https://creativecommons.org/licenses/by/4.0/");
			row.AddChild(links);
			music.AddChild(row);
		}
		AddTrack("Casa Bossa Nova", "USUAN1600012");
		AddTrack("Thinking Music", "USUAN1600060");

		var community = WorkspaceUi.Card(body);
		WorkspaceUi.Heading(community, Loc.Tr("about.community_heading"));
		AddRichText(community, "about.devotion");
		var thanks = WorkspaceUi.ActionButton(Loc.Tr("about.thanks"), () => ShowThanksPanel(_ui.Size.X / 2, _ui.Size.Y / 2));
		Theme.ApplyButtonTextColor(thanks, Colors.Black);
		thanks.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
		community.AddChild(thanks);
		body.AddChild(WorkspaceUi.Text("Godot 4.7 Mono  ·  C# .NET 8.0", 12, WorkspaceUi.Muted));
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
		_thanksPanel = new DragPanel { Name = "SpecialThanks", Position = new(cx - pw / 2, cy - ph / 2), Size = new(pw, ph) };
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
		Theme.StyleToggle(closeX, WorkspaceUi.Ink);
		closeX.AddThemeStyleboxOverride("normal", new StyleBoxEmpty());
		closeX.AddThemeStyleboxOverride("hover", new StyleBoxEmpty());
		closeX.Pressed += () => { _thanksPanel.QueueFree(); _thanksPanel = null; };
		_thanksPanel.AddChild(closeX);
		var minimize = ((DragPanel)_thanksPanel).AddMinimizeButton(Loc.Tr("about.thanks"), closeX);
		Theme.StyleToggle(minimize, WorkspaceUi.Ink);
	}
	private void ShowThanksPanel(float cx, float cy)
	{
		_RebuildThanksPanel(cx, cy);
	}

	private void EnterNetworkOffice()
	{
		var room = StudioMultiplayer.Instance;
		if (!IsInsideTree() || GlobalSettings.MultiplayerCareerSaves || room?.State?.Phase != StudioMatchPhase.Office) return;
		GlobalSettings.MultiplayerCareerSaves = true;
		string save = room.ResumeOffice ? LatestCareerSave() : null;
		if (save != null) LoadSave(save);
		else OnNewGame();
		if (IsInsideTree() && GetTree().CurrentScene == this)
		{
			GlobalSettings.MultiplayerCareerSaves = false;
			room.Leave("connect_failed");
		}
	}

	internal static string LatestCareerSave() => Enumerable.Range(0, 6).Select(GlobalSettings.CareerSlotPath)
		.Where(FileAccess.FileExists).OrderByDescending(FileAccess.GetModifiedTime).FirstOrDefault(path => SaveFileIO.TryGetSummary(path, out _));

	private void OnNewGame() { GlobalSettings.NewGame = true; GlobalSettings.LoadGame = false; GetTree().ChangeSceneToFile("res://scenes/main.tscn"); }

	/// <summary>找到最近修改的存档文件（含自动存档），返回路径</summary>
	private static string FindLatestSave()
	{
		int last = GlobalSettings.LastPlayedSlot;
		if (last >= 0)
		{
			string preferred = last == 0 ? GlobalSettings.GetAutoSavePath() : GlobalSettings.GetSlotReadPath(last);
			if (FileAccess.FileExists(preferred) && SaveFileIO.TryGetSummary(preferred, out _)) return preferred;
		}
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
		if (_loadPanel is DragPanel { IsMinimized: true } card) card.RestoreWindow();
		else RebuildLoadPanel();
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
		AddLightSheetTitleButtons((DragPanel)_loadPanel, Loc.Tr("ui.load_title"), _loadPanel.Hide);
	}

	private static void AddLightSheetTitleButtons(DragPanel panel, string title, Action dismiss)
	{
		var close = panel.AddTitleButtons(title, dismiss);
		Theme.StyleToggle(close, StudioMenuHome.Ink);
		Theme.StyleToggle(panel.GetNode<Button>("WindowMinimize"), StudioMenuHome.Ink);
	}

	internal static Button SheetButton(string text, bool primary, Action action)
	{
		var button = new Button { Text = text, MouseDefaultCursorShape = Control.CursorShape.PointingHand };
		var ink = primary ? StudioMenuHome.Paper : StudioMenuHome.Ink;
		Theme.ApplyButtonTextColor(button, ink);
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

	private void OnSettings() => (_settingsPanel as DragPanel)?.ShowOrRestore();
	private void OnAbout() => (_aboutPanel as DragPanel)?.ShowOrRestore();

	// ══════════════════ Mod 列表 ══════════════════

	private void ShowModList()
	{
		ModManager.Init();
		var viewport = GetViewport().GetVisibleRect().Size;
		var size = new Vector2(600, 560).Min(viewport - new Vector2(24, 24));
		var panel = new DragPanel { Name = "ModList", Position = ((viewport - size) / 2).Round(),
			Size = size, MinimumWindowSize = new(360, 300), DragZoneHeight = 46, ClipContents = true };
		panel.SetMeta("menu_dismissible", true);
		_ui.AddChild(panel);

		var body = WorkspaceUi.SheetBody(panel, Loc.Tr("mod.title"), panel.QueueFree, out var scroll);
		foreach (string action in new[] { "WindowMinimize", "WindowClose" })
		{
			var button = panel.GetNode<Button>(action);
			button.AddThemeStyleboxOverride("focus", Theme.Panel(Colors.Transparent, StudioMenuHome.Amber, 4, 1));
		}
		scroll.OffsetBottom = -62;
		scroll.VerticalScrollMode = ScrollContainer.ScrollMode.Reserve;
		scroll.FollowFocus = true;

		var toolbar = WorkspaceUi.Actions();
		body.AddChild(toolbar);
		var orderToggle = new CheckBox { Text = Loc.Tr("mod.custom_order"), ButtonPressed = ModManager.UseCustomLoadOrder };
		orderToggle.AddThemeFontSizeOverride("font_size", 13);
		Theme.StyleToggle(orderToggle, WorkspaceUi.Ink);
		toolbar.AddChild(orderToggle);
		var resetOrder = WorkspaceUi.ActionButton(Loc.Tr("mod.reset_order"), () =>
		{
			ModManager.ResetLoadOrder();
			orderToggle.ButtonPressed = false;
		});
		resetOrder.Visible = orderToggle.ButtonPressed;
		toolbar.AddChild(resetOrder);
		var notice = CreateActivationNotice("modui.activation.mod");
		body.AddChild(notice);
		var rows = WorkspaceUi.Stack(6);
		body.AddChild(rows);

		var footer = new HBoxContainer();
		panel.AddChild(footer);
		footer.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
		footer.OffsetLeft = 15;
		footer.OffsetRight = -15;
		footer.OffsetTop = -49;
		footer.OffsetBottom = -13;
		footer.AddChild(WorkspaceUi.ActionButton(Loc.Tr("upload.title"), () => WorkshopUploadWindow.Open(panel), primary: true));
		footer.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
		footer.AddChild(WorkspaceUi.ActionButton(Loc.Tr("set.cancel"), panel.QueueFree));

		void RebuildRows()
		{
			if (panel.IsQueuedForDeletion()) return;
			int scrollPosition = scroll.ScrollVertical;
			foreach (Node child in rows.GetChildren())
			{
				rows.RemoveChild(child);
				child.QueueFree();
			}

			bool customOrder = ModManager.UseCustomLoadOrder;
			var mods = ModManager.LoadedMods.OrderBy(mod => customOrder ? ModManager.GetLoadOrder(mod.Id) : 0).ToList();
			if (mods.Count == 0) rows.AddChild(WorkspaceUi.Text(Loc.Tr("mod.no_mods"), 13, WorkspaceUi.Muted));
			for (int index = 0; index < mods.Count; index++)
			{
				var mod = mods[index];
				bool enabled = ModManager.IsEnabled(mod);
				var card = WorkspaceUi.Card(rows, WorkspaceUi.Paper);
				var row = new HBoxContainer { Name = "ModRow", MouseFilter = Control.MouseFilterEnum.Pass };
				row.AddThemeConstantOverride("separation", 12);
				card.AddChild(row);

				if (customOrder)
				{
					var order = WorkspaceUi.Stack(2);
					order.SizeFlagsHorizontal = Control.SizeFlags.Fill;
					order.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
					row.AddChild(order);
					int current = index;
					void AddMove(string caption, int target)
					{
						var move = new Button { Text = caption, CustomMinimumSize = new(26, 21),
							Disabled = target < 0 || target >= mods.Count };
						move.AddThemeFontSizeOverride("font_size", 10);
						Theme.StyleToggle(move, WorkspaceUi.Ink);
						move.Flat = true;
						move.Pressed += () =>
						{
							var other = mods[target];
							int priority = ModManager.GetLoadOrder(mod.Id);
							ModManager.SetLoadOrder(mod.Id, ModManager.GetLoadOrder(other.Id));
							ModManager.SetLoadOrder(other.Id, priority);
							RebuildRows();
						};
						order.AddChild(move);
					}
					AddMove("▲", current - 1);
					var number = WorkspaceUi.Text($"{index + 1}", 10, WorkspaceUi.Muted);
					number.HorizontalAlignment = HorizontalAlignment.Center;
					order.AddChild(number);
					AddMove("▼", current + 1);
				}

				var details = WorkspaceUi.Stack(4);
				details.Name = "ModDetails";
				details.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
				row.AddChild(details);
				string type = Loc.Tr(mod.IsLanguage ? "mod.lang" : mod.HasScripts ? "mod.script" : "mod.data");
				var name = WorkspaceUi.Text($"{mod.Name} ({type})", 14, enabled ? WorkspaceUi.Ink : WorkspaceUi.Muted);
				name.TooltipText = mod.Id + "\n" + mod.Folder;
				name.MouseFilter = Control.MouseFilterEnum.Pass;
				details.AddChild(name);
				if (!string.IsNullOrWhiteSpace(mod.Description))
					details.AddChild(WorkspaceUi.Text(mod.Description, 12, WorkspaceUi.Muted));

				var relations = new List<string>();
				if (mod.Dependencies.Count > 0) relations.Add($"↓{string.Join(", ", mod.Dependencies)}");
				if (mod.OptionalDependencies.Count > 0) relations.Add($"?{string.Join(", ", mod.OptionalDependencies)}");
				if (mod.Conflicts.Count > 0) relations.Add($"✗{string.Join(", ", mod.Conflicts)}");
				if (relations.Count > 0) details.AddChild(WorkspaceUi.Text(string.Join("  ", relations), 11, WorkspaceUi.Muted));
				string error = ModManager.LoadErrors.Find(e => e.Contains($"[{mod.Name}]"));
				if (error != null) details.AddChild(WorkspaceUi.Text(error, 11, WorkspaceUi.Warn));

				var actions = new HBoxContainer { Name = "ModActions", SizeFlagsVertical = Control.SizeFlags.ShrinkBegin };
				actions.AddThemeConstantOverride("separation", 8);
				row.AddChild(actions);
				var sandbox = new Button { Text = "⚙", Flat = true, CustomMinimumSize = new(28, 28),
					TooltipText = Loc.Tr("sandbox.per_mod_title") };
				Theme.StyleToggle(sandbox, WorkspaceUi.Ink);
				sandbox.Pressed += () => ShowModSandboxPanel(panel, mod.Id, mod.Name);
				actions.AddChild(sandbox);
				var toggle = new CheckBox { ButtonPressed = enabled, TooltipText = mod.Name };
				Theme.StyleToggle(toggle, WorkspaceUi.Ink);
				toggle.Toggled += value =>
				{
					void SetEnabled(bool active)
					{
						if (!IsInstanceValid(toggle) || !toggle.IsInsideTree() || !ModManager.LoadedMods.Contains(mod)) return;
						ModManager.SetEnabled(mod, active);
						toggle.SetPressedNoSignal(active);
						name.AddThemeColorOverride("font_color", active ? WorkspaceUi.Ink : WorkspaceUi.Muted);
					}

					if (value && ModManager.NeedsRiskConfirm(mod))
					{
						toggle.SetPressedNoSignal(false);
						ShowModRiskConfirm(mod, () =>
						{
							if (!IsInstanceValid(toggle) || !toggle.IsInsideTree() || !ModManager.LoadedMods.Contains(mod)) return;
							ModManager.ConfirmedRiskyMods.Add(mod.Id);
							SetEnabled(true);
						}, () => { });
						return;
					}
					SetEnabled(value);
				};
				actions.AddChild(toggle);
			}
			scroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, scrollPosition);
		}

		orderToggle.Toggled += enabled =>
		{
			ModManager.UseCustomLoadOrder = enabled;
			resetOrder.Visible = enabled;
			if (enabled)
			{
				for (int i = 0; i < ModManager.LoadedMods.Count; i++)
				{
					string id = ModManager.LoadedMods[i].Id;
					if (!ModManager.LoadOrderConfig.ContainsKey(id)) ModManager.SetLoadOrder(id, i);
				}
			}
			ModManager.SaveLoadOrderConfig();
			RebuildRows();
		};
		ModManager.CatalogChanged += RebuildRows;
		panel.TreeExiting += () => ModManager.CatalogChanged -= RebuildRows;
		RebuildRows();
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
		dp.AddMinimizeButton(title.Text, closeBtn);
		title.Size = new(pw - 92, 26);
		title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
		title.MouseFilter = titleBar.MouseFilter = Control.MouseFilterEnum.Ignore;

		float y = 50;
		var cfg = ModSandbox.ReadModConfig(modId);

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
		var modeOpt = new OptionButton { Name = "ModSandboxMode" };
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
			ModSandbox.SaveModConfig(cfg);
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
				ModSandbox.SaveModConfig(cfg);
				refreshPanel();
			}
		};
		addEdit.TextChanged += (t) => { };
		addEdit.ExpandToTextLength = false;

		clearBtn.Pressed += () =>
		{
			cfg.Whitelist.Clear();
			ModSandbox.SaveModConfig(cfg);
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
		saveBtn.Pressed += () => dp.QueueFree();
		dp.AddChild(saveBtn);
	}

	private static PanelContainer CreateActivationNotice(string key)
	{
		var notice = new PanelContainer { Name = "ActivationNotice", MouseFilter = Control.MouseFilterEnum.Ignore };
		var box = StudioMenuHome.Box(new Color("edf5f2"), new Color("cfdfd8"));
		box.ContentMarginLeft = box.ContentMarginRight = 12;
		box.ContentMarginTop = box.ContentMarginBottom = 8;
		notice.AddThemeStyleboxOverride("panel", box);
		var label = WorkspaceUi.Text(Loc.Tr(key), 12);
		label.VerticalAlignment = VerticalAlignment.Center;
		label.MouseFilter = Control.MouseFilterEnum.Ignore;
		notice.AddChild(label);
		return notice;
	}

	private static void AddActivationNotice(DragPanel panel, string key, float top)
	{
		var notice = CreateActivationNotice(key);
		panel.AddChild(notice);
		notice.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);
		notice.OffsetLeft = 20;
		notice.OffsetRight = -20;
		notice.OffsetTop = top;
		notice.OffsetBottom = top + 54;
	}

	private void ShowDlcList()
	{
		if (DlcManager.Loaded.Count == 0) DlcManager.ScanAll();
		float pw = 480, ph = 500;
		var vp = GetViewport().GetVisibleRect().Size;
		var dp = new DragPanel { Position = new((vp.X - pw) / 2, (vp.Y - ph) / 2), Size = new(pw, ph), MinimumWindowSize = new(pw, 300) };
		dp.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = Colors.White, CornerRadiusTopLeft = 8, CornerRadiusTopRight = 8, CornerRadiusBottomLeft = 8, CornerRadiusBottomRight = 8 });
		dp.SetMeta("menu_dismissible", true);
		_ui.AddChild(dp);

		var title = LUI.TrLabel("menu.dlc", 16, StudioMenuHome.Ink);
		title.Position = new(20, 12);
		title.MouseFilter = Control.MouseFilterEnum.Ignore;
		dp.AddChild(title);
		AddLightSheetTitleButtons(dp, title.Text, dp.QueueFree);
		AddActivationNotice(dp, "modui.activation.dlc", 44);

		var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
		dp.AddChild(scroll);
		scroll.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
		scroll.OffsetLeft = 20;
		scroll.OffsetRight = -20;
		scroll.OffsetTop = 110;
		scroll.OffsetBottom = -62;
		var list = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
		list.AddThemeConstantOverride("separation", 10);
		scroll.AddChild(list);

		if (DlcManager.Loaded.Count == 0)
			list.AddChild(LUI.TrLabel("dlc.none", 12, new Color("566372")));

		foreach (var dlc in DlcManager.Loaded)
		{
			var row = new HBoxContainer();
			row.AddThemeConstantOverride("separation", 12);
			list.AddChild(row);
			var details = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
			row.AddChild(details);

			var name = LUI.Label($"{dlc.Name} v{dlc.Version}", 13, StudioMenuHome.Ink);
			name.AutowrapMode = TextServer.AutowrapMode.WordSmart;
			details.AddChild(name);
			if (!string.IsNullOrEmpty(dlc.Author))
				details.AddChild(LUI.Label(dlc.Author, 10, new Color("566372")));
			if (!string.IsNullOrEmpty(dlc.Description))
			{
				var description = LUI.Label(dlc.Description, 11, new Color("566372"));
				description.AutowrapMode = TextServer.AutowrapMode.WordSmart;
				details.AddChild(description);
			}

			if (dlc.Rejection != null)
			{
				var reason = LUI.Label(Loc.TrF(dlc.Rejection, dlc.MinGameVersion), 12, new Color("765026"));
				reason.AutowrapMode = TextServer.AutowrapMode.WordSmart;
				details.AddChild(reason);
				continue;
			}
			bool canLoad = (SupporterCosmetics.IsPack(dlc.Id) && FileAccess.FileExists(DlcManager.CatalogPath(dlc))) || dlc.LoadedScript != null || (dlc.Type == "minigame" && dlc.LoadedScene != null);
			bool isFoundry = dlc.Id == GameManager.FoundrySlot;
			if (!canLoad && !isFoundry) continue;
			Label activation = null;
			if (isFoundry)
			{
				activation = LUI.Label("", 12, new Color(canLoad ? "245c53" : "765026"));
				activation.AutowrapMode = TextServer.AutowrapMode.WordSmart;
				details.AddChild(activation);
			}
			if (dlc.Id == "serene_music")
			{
				var restart = LUI.TrLabel("modui.activation.serene_disable", 11, new Color("765026"));
				restart.AutowrapMode = TextServer.AutowrapMode.WordSmart;
				details.AddChild(restart);
			}

			var toggle = SheetButton("", false, () =>
			{
				if (DlcManager.IsDlcEnabled(dlc.Id)) DlcManager.DisableDlc(dlc.Id);
				else DlcManager.EnableDlc(dlc.Id);
			});
			void UpdateToggle()
			{
				bool enabled = DlcManager.IsDlcEnabled(dlc.Id);
				toggle.Text = Loc.Tr(enabled ? "dlc.disable" : "dlc.enable");
				toggle.Disabled = !canLoad && !enabled;
				if (activation != null)
				{
					string key = !canLoad ? "modui.dlc.load_failed" : enabled ? "modui.foundry.enabled" : "modui.foundry.disabled";
					activation.Text = Loc.Tr(key);
				}
			}
			UpdateToggle();
			toggle.Pressed += UpdateToggle;
			toggle.CustomMinimumSize = new(90, 32);
			toggle.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;
			row.AddChild(toggle);
		}

		var close = SheetButton(Loc.Tr("set.cancel"), false, dp.QueueFree);
		dp.AddChild(close);
		if (DlcManager.Loaded.Count == 0) dp.MoveChild(close, 0); // SyncPanels focuses the first eligible control.
		close.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterBottom);
		close.OffsetLeft = -50;
		close.OffsetRight = 50;
		close.OffsetTop = -50;
		close.OffsetBottom = -18;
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
		var panel = new DragPanel { Position = new(40, 40), Size = new(vp.X - 80, vp.Y - 80) };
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

		var close = new Button { Text = "×", Position = new(panel.Size.X - 42, 10), Size = new(32, 28) };
		close.AddThemeFontSizeOverride("font_size", 12);
		close.Pressed += CloseMenuLog;
		panel.AddChild(close);
		panel.AddMinimizeButton(Loc.Tr("menu.mod_log_title"), close, shade);
		panel.PresentationChanged += () => _ui.FocusBehaviorRecursive = panel.IsMinimized
			? Control.FocusBehaviorRecursiveEnum.Inherited : Control.FocusBehaviorRecursiveEnum.Disabled;
		close.GrabFocus();
	}
}
