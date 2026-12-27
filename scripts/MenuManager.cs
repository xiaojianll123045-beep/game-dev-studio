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
	private bool _networkResumeOffered;

	private float _uiScale = 1.0f;

	// ── UI 缩放：Control.Scale + PivotOffset，所有子控件自动等比缩放 ──

	public override void _Ready()
	{
		if (AnnualWorker.IsWorkerLaunch())
		{
			ProcessMode = ProcessModeEnum.Disabled;
			AddChild(new AnnualWorker());
			return;
		}
		GetNode<SteamManager>("/root/SteamRuntime").StartMenu(this, StartMenu);
	}

	private void StartMenu()
	{
#if DEBUG
		bool trace = SteamManager.QaIsolationActive && OS.GetEnvironment("GDT_MENU_TRACE") == "1";
		long.TryParse(OS.GetEnvironment("GDT_LAUNCH_TICKS"), out long launch);
		void Stamp(string stage) { if (trace) GD.Print($"MENU {stage} ms={Time.GetTicksMsec()} wallMs={(launch > 0 ? System.Diagnostics.Stopwatch.GetElapsedTime(launch).TotalMilliseconds : 0):F0}"); }
		Stamp("entry");
#endif
		if (StudioCareerBoot.Active(GetTree()))
		{
			// A new menu instance supersedes any pending one-frame preparation from an older menu instance.
			_sceneEntryGeneration++;
			StudioCareerBoot.Finish(GetTree(), failed: true);
		}
		StudioSaveLibrary.ActivePath = null;
		DiscardPreparedLoad();
		StudioSaveLibrary.ClearRejected();
		if (GlobalSettings.MultiplayerCareerSaves)
		{
			GlobalSettings.MultiplayerCareerSaves = false;
			if (StudioMultiplayer.Instance?.InRoom == true) StudioMultiplayer.Instance.Leave();
		}
		if (WorkshopUploadWindow.TryLaunch(this)) return;
		if (!SteamManager.RequireGameLicense(this)) return;
		SoundManager.HandleWindowClose(this);
		AddChild(new UiKeyboard());

		// ═══════════ 沙箱—必须第一个初始化，在所有系统之前 ═══════════
		ModSandbox.Init();

		_canvas = new CanvasLayer();
		AddChild(_canvas);
		var menuBridge = new ModBridge();
		_canvas.AddChild(menuBridge);
		Engine.RegisterSingleton("ModBridge", menuBridge);

		GlobalSettings.EnsureLoaded();
		// The menu now performs the one full save read before main.tscn exists. Start the existing idempotent
		// JSON metadata warmup here so it can run while the menu is visible instead of starting only in
		// GameManager._Ready after the critical read. It only starts the existing background worker; an
		// unfinished warmup leaves SaveFileIO's normal lazy fallback untouched.
		if (GlobalSettings.AutoSaveEnabled && !GlobalSettings.MultiplayerCareerSaves)
			CampusPersistence.WarmCampaignMetadata();
		RecordCollection.LoadProfile();

		Loc.Init();
#if DEBUG
		Stamp("locale");
#endif
		StudioSaveLibrary.CleanEmptyIronmanDrafts();
		LoadMenuTranslations();
#if DEBUG
		Stamp("dlc");
#endif
		if (!DlcManager.HasScanned) DlcManager.ScanAll();
		RefreshManifestText();
		DlcManager.RegisterMenuScripts(menuBridge);

		ApplyMenuUiScale(GlobalSettings.SelectedUiScalePercent());
		GlobalSettings.ApplyAll(GetWindow());
#if DEBUG
		Stamp("build");
#endif
		BuildUI();
#if DEBUG
		Stamp("saves");
#endif
		RefreshSaveActions();
#if DEBUG
		Stamp("entryAnimation");
#endif
		_home.PlayEntry();
		var window = GetWindow();
		// Initial focus can arrive after the synchronous preview, before the first frame.
		bool leftMenu = false;
		void LostFocus() => leftMenu = true;
		void RegainedFocus()
		{
			if (!leftMenu) return;
			leftMenu = false;
			RefreshSaveActions();
		}
		window.FocusExited += LostFocus;
		window.FocusEntered += RegainedFocus;
		TreeExiting += () => { window.FocusExited -= LostFocus; window.FocusEntered -= RegainedFocus; };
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
		if (_loadFailed)
		{
			_loadFailed = false;
			ShowLoadFailure(_ironmanLoadFailed ? "ironman.unplayable" : "save.load_failed");
			_ironmanLoadFailed = false;
		}


		// 主菜单 BGM（受全局音乐设置控制）
		_menuMusic = new AudioStreamPlayer { Name = "MenuMusic", VolumeDb = -6f, Bus = "Master" };
		AddChild(_menuMusic);
		_menuMusic.Finished += ApplyMusicVol;
		string id = RecordCollection.Selected;
		if (string.IsNullOrEmpty(id) || !SetMenuTrack(id, false)) SetMenuTrack("", false);
#if DEBUG
		Stamp("ready");
		if (trace && DisplayServer.GetName() != "headless")
		{
			bool first = true;
			void Drawn()
			{
				if (first) { Stamp("drawn"); first = false; }
				if (_home.EntryPlaying) return;
				Stamp("settled");
				Detach();
			}
			void Detach()
			{
				TreeExiting -= Detach;
				RenderingServer.FramePostDraw -= Drawn;
			}
			RenderingServer.FramePostDraw += Drawn;
			TreeExiting += Detach;
		}
		if (trace) GetTree().ProcessFrame += FirstMenuFrame;
		void FirstMenuFrame()
		{
			GetTree().ProcessFrame -= FirstMenuFrame;
			Stamp("frame");
			if (DisplayServer.GetName() != "headless") return;
			if (_settingsPanel != null || _aboutPanel != null) throw new System.InvalidOperationException("Eager menu panels");
			OnSettings();
			var settings = _settingsPanel;
			settings.Hide();
			OnSettings();
			if (!settings.IsVisibleInTree() || settings != _settingsPanel) throw new System.InvalidOperationException("Settings reopen");
			settings.Hide();
			OnAbout();
			var about = _aboutPanel;
			about.Hide();
			OnAbout();
			if (!about.IsVisibleInTree() || about != _aboutPanel) throw new System.InvalidOperationException("About reopen");
			about.Hide();
			Stamp("panelsPass");
		}
#endif
	}

	private bool _extensionMenuMusicActive;
	internal bool SetExtensionMenuMusic(AudioStream track)
	{
		if (_menuMusic == null || !IsInstanceValid(_menuMusic)) return false;
		if (track == null && _extensionMenuMusicActive)
		{
			if (!SetMenuTrack(_menuTrack, false)) return false;
			_extensionMenuMusicActive = false;
			return true;
		}
		if (track != null)
		{
			_menuMusic.Stream = track;
			_extensionMenuMusicActive = true;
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
		if (!IsInstanceValid(_menuMusic) || !_menuMusic.IsInsideTree() || _menuMusic.Stream == null) return;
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
		if (_ui == null || StudioCareerBoot.Active(GetTree()) || StudioArcade.RouteInput(@event, GetViewport())) return;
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
		if (_ui == null || StudioArcade.IsPlaying) return;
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
		body.AddChild(WorkspaceUi.ActionButton(Loc.Tr("menu.exit"), () => SoundManager.QuitWithAudio(this)));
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
		if (_activePanel is StudioSaveFolder folder && folder.CancelRename()) return;
		if (_activePanel == _settingsPanel)
		{
			if (LanguageBrowser.BackIfOpen(_settingsPanel)) return;
			_settingsPanel.Hide();
			GlobalSettings.Save();
		}
		else if (_activePanel == _loadPanel || _activePanel == _aboutPanel) _activePanel.Hide();
		else if (_activePanel == _thanksPanel) { _thanksPanel.QueueFree(); _thanksPanel = null; }
		else if (_activePanel.IsInGroup(UiEscape.Pages)) UiEscape.Dismiss(_activePanel);
		else _activePanel.QueueFree();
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
		foreach (var language in translations) Loc.MergeBuiltInDictionary(language.Key, language.Value);
	}

	// Manifests are cached across scene reloads. Refresh display strings without rerunning DLC scripts.
	private static void RefreshManifestText()
	{
		foreach (var d in DlcManager.Loaded) (d.Name, d.Description) = DlcText.Manifest(d.Folder, d.Id);
		foreach (var m in ModManager.LoadedMods) (m.Name, m.Description) = ModManifest.ReadDisplayText(m.Folder, "mod", m.Id);
	}

	private void BuildUI()
	{
		UiTheme.Attach(GetWindow());
		_ui = new Control();
		_canvas.AddChild(_ui);
		_ui.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
		_home = new StudioMenuHome { Name = "StudioMenu" };
		_ui.AddChild(_home);
		_home.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
		_home.Build(CreateAndOpenStudio, OnContinue, RefreshSaveActions, OnLoadGame, OnSettings, ShowModList, ShowDlcList, ShowRecordAlbum,
			OnAbout, () => SoundManager.QuitWithAudio(this), () => StudioArcade.ShowPicker(_ui), ShowMultiplayer, ShowFeaturedAchievement, ShowMenuCompany);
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
		_settingsPanel = _aboutPanel = null;
	}

	private void CenterPanels()
	{
		foreach (var child in _ui.GetChildren())
			if (child is Panel panel)
			{
				if (panel is RecordAlbumMenu album) album.Fit(_ui.Size);
				if (panel is StudioMultiplayerWindow multiplayer) multiplayer.Fit(_ui.Size);
				panel.Position = ((_ui.Size - panel.Size) / 2).Round();
			}
	}

	private void ShowMultiplayer()
	{
		if (StudioMultiplayer.Instance == null || !IsInstanceValid(_ui) || !IsInsideTree()) return;
		if (_ui.GetNodeOrNull<StudioMultiplayerWindow>("MultiplayerRoom") is { } open && !open.IsQueuedForDeletion())
		{
			open.ShowOrRestore();
			_ui.MoveChild(open, -1);
			QueuePanelSync();
			return;
		}
		var panel = new StudioMultiplayerWindow { Name = "MultiplayerRoom", MinimumWindowSize = new(400, 330) };
		_ui.AddChild(panel);
		panel.Fit(_ui.Size);
		panel.Build();
		// ResumeOffice defaults to true even when the connection screen has no save picker.
		if (!StudioMultiplayer.Instance.InRoom)
			_networkResumeOffered = panel.FindChild("office_save", true, false) is OptionButton;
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

	private void RefreshSaveActions()
	{
		if (!IsInstanceValid(_home) || !_home.IsInsideTree()) return;
#if DEBUG
		if (SteamManager.QaIsolationActive && OS.GetEnvironment("GDT_MENU_LEGACY") == "1")
		{
			var old = ResolveContinueSave();
			_home.SetSaveAvailable(old.Path != null, old.Unavailable == null ? null : Loc.Tr(old.Unavailable));
			_home.SetCompany(ReadMenuCompany(old.Path));
			GD.Print($"MENU preview legacy={old.Path != null}");
			return;
		}
#endif
		// Preview only: read the lightweight metadata summary. OnContinue prepares the chosen
		// career with one full SaveFileIO.ReadForLoad before switching scenes.
		string company = null;
		string path = StudioSaveLibrary.FindLatestPlayable(candidate =>
		{
			if (StudioSaveLibrary.IsIronmanPath(candidate) || StudioSaveLibrary.B10IsAcquisitionCheckpoint(candidate))
				return SaveFileIO.TryInspectSummary(candidate, out _, out _, out _);
			company = ReadMenuCompany(candidate);
			return company != null;
		});
		string unavailable = path == null ? "save.empty" : null;
		if (StudioSaveLibrary.IsIronmanPath(path) && !SaveFileIO.TryInspectSummary(path, out _, out _, out _))
		{
			path = null;
			unavailable = "ironman.unplayable";
		}
		_home.SetSaveAvailable(path != null, unavailable == null ? null : Loc.Tr(unavailable));
		_home.SetCompany(company ?? ReadMenuCompany(path));
#if DEBUG
		if (SteamManager.QaIsolationActive && OS.GetEnvironment("GDT_MENU_TRACE") == "1") GD.Print($"MENU preview available={path != null} company={company != null}");
#endif
	}

	private static string ReadMenuCompany(string path)
	{
		if (path == null) return null;
		try
		{
			using var save = SaveFileIO.ReadMetadata(path);
			if (!StudioSaveLibrary.IsIronmanPath(path))
			{
				if (IronmanJournal.HasMarker(save.RootElement)) return null;
				_ = SaveFileIO.ReadFormatVersion(save.RootElement);
				_ = SavedStudioClock.Read(save.RootElement);
			}
			if (save.RootElement.TryGetProperty("founder", out var founder) && founder.ValueKind == System.Text.Json.JsonValueKind.Object &&
				founder.TryGetProperty("company", out var company) && company.ValueKind == System.Text.Json.JsonValueKind.String)
			{
				string name = company.GetString()?.Trim();
				if (!string.IsNullOrEmpty(name)) return name;
			}
			return Loc.Tr("desk.studio_default");
		}
		catch (Exception e) when (e is System.IO.IOException or System.IO.InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException or FormatException or OverflowException or System.Collections.Generic.KeyNotFoundException)
		{
			// The save may have been moved/replaced since the Continue scan. Leave no stale entry.
			return null;
		}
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
		if (top == null)
		{
			RefreshSaveActions();
			_home.RestoreFocus();
			_home.PlayEntry(returning: true);
			return;
		}
		// Place the backdrop directly below the active sheet, including nested sheets.
		_ui.MoveChild(_scrim, top.GetIndex() - (_scrim.GetIndex() < top.GetIndex() ? 1 : 0));
		foreach (var panel in panels)
			panel.FocusBehaviorRecursive = panel == top ? Control.FocusBehaviorRecursiveEnum.Inherited : Control.FocusBehaviorRecursiveEnum.Disabled;
		var first = top.FindChildren("*", "Control", true, false).OfType<Control>().FirstOrDefault(c =>
			c.IsVisibleInTree() && c.GetFocusModeWithOverride() == Control.FocusModeEnum.All && c is not BaseButton { Disabled: true });
		first?.GrabFocus();
	}

	private void ApplyMenuUiScale(int percent)
	{
		GlobalSettings.UIScale = percent / 100f;
		GetWindow().ContentScaleFactor = GlobalSettings.UIScale;
	}

	private void BuildSettingsPanel(float cx, float cy)
	{
		_settingsPanel = SettingsSheet.Build(new Vector2(cx * 2, cy * 2), () => _settingsPanel.Hide(), ApplyMusicVol, index =>
		{
			if (index == Loc.PreferenceIndex) return;
			int previous = Loc.CurrentLang;
			Loc.SelectPreference(index);
			GlobalSettings.Save();
			if (previous == Loc.CurrentLang) return;

			RefreshManifestText();
			// Only the controls are localized. Keep the active DLC host and music alive.
			_ui.Hide();
			_canvas.RemoveChild(_ui);
			_ui.QueueFree();
			_activePanel = _loadPanel = _thanksPanel = null;
			BuildUI();
			OnSettings();
		}, changeUiScale: ApplyMenuUiScale);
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
		StudioVisualPresentation.Mount(community, "menu_thanks");
		BrandCreditsUi.Mount(body);
		body.AddChild(WorkspaceUi.Text("Godot 4.7 Mono  ·  C# .NET 8.0", 12, WorkspaceUi.Muted));
	}

	// 特别鸣谢 ─ 弹出独立页面
	private List<(string name, string role, string contact)> _LoadThanksList()
	{
		var list = new List<(string name, string role, string contact)>();
		try
		{
			string lang = Loc.CurrentLangCode;
			if (FileAccess.FileExists("res://locales/thanks.json"))
			{
				using var tf = FileAccess.Open("res://locales/thanks.json", FileAccess.ModeFlags.Read);
				if (tf != null)
				{
					var raw = tf.GetAsText();
					using var doc = System.Text.Json.JsonDocument.Parse(raw);
					if (doc.RootElement.TryGetProperty(lang, out var arr) || doc.RootElement.TryGetProperty("en", out arr))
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
		var viewport = new Vector2(cx * 2, cy * 2);
		var size = new Vector2(460, Mathf.Min(500, 86 + list.Count * 78)).Min(viewport - new Vector2(32, 32));
		var panel = new DragPanel { Name = "SpecialThanks", Position = ((viewport - size) / 2).Round(),
			Size = size, MinimumWindowSize = new(320, 180), DragZoneHeight = 46, ClipContents = true };
		_thanksPanel = panel;
		_ui.AddChild(panel);
		var body = WorkspaceUi.SheetBody(panel, Loc.Tr("about.thanks"), () =>
		{
			panel.QueueFree();
			if (_thanksPanel == panel) _thanksPanel = null;
		}, out _);
		foreach (var (name, role, contact) in list)
		{
			var card = WorkspaceUi.Card(body);
			var details = string.IsNullOrEmpty(contact) ? role : string.IsNullOrEmpty(role) ? contact : $"{role}  ·  {contact}";
			if (name == "Sezerbey")
			{
				const string uri = "https://m.youtube.com/@sezerbeyTV";
				var link = new LinkButton { Text = name, Uri = uri, TooltipText = uri,
					AccessibilityName = name, FocusMode = Control.FocusModeEnum.All,
					SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin };
				foreach (string color in new[] { "font_color", "font_focus_color", "font_hover_color", "font_pressed_color" })
					link.AddThemeColorOverride(color, WorkspaceUi.Accent);
				link.AddThemeFontSizeOverride("font_size", UiTheme.Size("section"));
				var box = WorkspaceUi.Stack(UiTheme.Metric("gap_tight"));
				box.AddChild(link);
				box.AddChild(WorkspaceUi.Text(details, UiTheme.Size("body"), WorkspaceUi.Muted));
				card.AddChild(box);
			}
			else WorkspaceUi.Heading(card, name, details);
		}
		StudioVisualPresentation.Mount(body, "credits_thanks");
	}
	private void ShowThanksPanel(float cx, float cy)
	{
		_RebuildThanksPanel(cx, cy);
	}

	private void EnterNetworkOffice()
	{
		var room = StudioMultiplayer.Instance;
		if (!IsInsideTree() || StudioCareerBoot.Active(GetTree()) || GlobalSettings.MultiplayerCareerSaves || room?.State?.Phase != StudioMatchPhase.Office) return;
		if (!room.IsHost) {
			if (room.OfficeSeatSnapshotReady) {
				GlobalSettings.MultiplayerCareerSaves = true;
				StartCareer(null, false);
				return;
			}
			if (_ui.GetNodeOrNull<StudioMultiplayerWindow>("MultiplayerRoom") == null) ShowMultiplayer();
			return;
		}
		string save = room.ResumeOffice ? LatestCareerSave() : null;
		if (room.ResumeOffice && _networkResumeOffered && save == null)
		{
			FailNetworkCareerStart();
			ShowLoadFailure();
			return;
		}

		GlobalSettings.MultiplayerCareerSaves = true;
		if (save != null) LoadSave(save);
		else OnNewGame();
	}

	private void FailNetworkCareerStart()
	{
		GlobalSettings.MultiplayerCareerSaves = false;
		StudioMultiplayer.Instance?.Leave("connect_failed");
		if (_ui.GetNodeOrNull<StudioMultiplayerWindow>("MultiplayerRoom") is { } panel && !panel.IsQueuedForDeletion())
		{
			_ui.RemoveChild(panel);
			panel.QueueFree();
			ShowMultiplayer();
		}
		RefreshSaveActions();
	}

	internal static string LatestCareerSave() => Enumerable.Range(0, 6).Select(GlobalSettings.CareerSlotPath)
		.Concat(StudioMultiplayer.HostHandoffSaves()).Where(FileAccess.FileExists).OrderByDescending(path => System.IO.File.GetLastWriteTimeUtc(ProjectSettings.GlobalizePath(path)))
		.FirstOrDefault(IsPlayableNetworkSave);

	private static bool IsPlayableNetworkSave(string path)
	{
		try
		{
			using var file = SaveFileIO.ReadForLoad(path, out var clock, out _);
			return clock.Calendar.IsIndustry && !IronmanJournal.HasMarker(file.RootElement);
		}
		catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException or System.IO.InvalidDataException
			or System.Text.Json.JsonException or InvalidOperationException or ArgumentException or FormatException
			or KeyNotFoundException or OverflowException or NotSupportedException)
		{
			return false;
		}
	}

	private void OnNewGame()
	{
		if (GlobalSettings.MultiplayerCareerSaves || !StudioSaveLibrary.IsIronmanPath(GlobalSettings.LastNamedSave))
		{
			StartCareer(null, false);
			return;
		}
		var confirm = new ConfirmationDialog { Title = Loc.Tr("menu.new_game"), DialogText = Loc.Tr("ironman.new_career"), Exclusive = true,
			OkButtonText = Loc.Tr("menu.new_game"), CancelButtonText = Loc.Tr("ui.cancel") };
		AddChild(confirm);
		confirm.Confirmed += () => { confirm.QueueFree(); StartCareer(null, false); };
		confirm.Canceled += confirm.QueueFree;
		confirm.PopupCentered();
		confirm.GetCancelButton().GrabFocus();
	}

	/// <summary>找到最近修改的存档文件（含自动存档），返回路径</summary>
	private static string FindLatestSave() => StudioSaveLibrary.FindLatestPlayable();

	private static (string Path, string Unavailable) ResolveContinueSave()
	{
		string path = FindLatestSave();
		if (path == null) return (null, "save.empty");
		if (!StudioSaveLibrary.IsIronmanPath(path) || SaveFileIO.TryInspectSummary(path, out _, out _, out _)) return (path, null);
		// Keep an unfinished ironman career visible as an error instead of switching careers silently.
		return (null, "ironman.unplayable");
	}

	private void OnContinue()
	{
		if (StudioCareerBoot.Active(GetTree())) return;
		string[] candidates = StudioSaveLibrary.PlayableCandidatePaths(out bool pinnedIronman);
		if (candidates.Length == 0)
		{
			_home.SetSaveAvailable(false, Loc.Tr("save.empty"));
			ShowLoadFailure("save.empty");
			return;
		}
		// A pinned ironman career is surfaced as an error, never silently replaced by an older save.
		if (pinnedIronman && !SaveFileIO.TryInspectSummary(candidates[0], out _, out _, out _))
		{
			_home.SetSaveAvailable(false, Loc.Tr("ironman.unplayable"));
			ShowLoadFailure("ironman.unplayable");
			return;
		}
		_home.SetSaveAvailable(true, null);
		StartLoadCandidates(candidates, pinnedIronman);
	}

	private void LoadSave(string path) => StartCareer(path, true);

	private void CreateAndOpenStudio()
	{
		if (GlobalSettings.MultiplayerCareerSaves) CreateStudio(false);
		else ChooseSimulation(CreateStudio);
	}

	private void ChooseSimulation(Action<bool> selected)
	{
		var dialog = new ConfirmationDialog { Name = "SimulationModeDialog", Transient = true, Exclusive = true,
			Title = Loc.UiText("模拟模式", "Simulation mode"), OkButtonText = Loc.Tr("ui.confirm"), CancelButtonText = Loc.Tr("ui.cancel") };
		AddChild(dialog);
		var body = WorkspaceUi.Stack();
		dialog.AddChild(body);
		var picker = new OptionButton { Name = "SimulationMode", AccessibilityName = dialog.Title, FitToLongestItem = false };
		body.AddChild(picker);
		GameManager.StyleBusinessPicker(picker);
		picker.AddItem(Loc.UiText("自由模拟", "Free simulation"));
		picker.AddItem(Loc.UiText("历史模拟", "Historical simulation"));
		picker.Select(0);
		var description = WorkspaceUi.Text("");
		description.CustomMinimumSize = new Vector2(360, 0);
		description.Size = new Vector2(360, 0);
		body.AddChild(description);
		void Explain(long index) => description.Text = index == 1
			? Loc.UiText("按开局年份载入历史技术目录和产业快照。", "Start from the historical technology catalog and industry snapshot for the selected year.")
			: Loc.UiText("逐年模拟企业研发与市场变化，生成开局时的产业和技术。", "Simulate company research and market changes year by year to generate the opening industry and technology.");
		Explain(0);
		picker.ItemSelected += Explain;
		dialog.Confirmed += () => { bool historical = picker.Selected == 1; dialog.QueueFree(); selected(historical); };
		dialog.Canceled += dialog.QueueFree;
		dialog.PopupCenteredClamped(new Vector2I(460, 220));
		picker.GrabFocus();
	}

	private void CreateStudio(bool historical)
	{
		try { StartCareer(StudioSaveLibrary.Create(), false, historical); }
		catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or ArgumentException) { OnLoadGame(); (_loadPanel as StudioSaveFolder)?.ShowError(Loc.Tr("save.write_failed")); }
	}

	private void StartCareer(string path, bool load, bool? historical = null)
	{
		if (StudioCareerBoot.Active(GetTree())) return;
		if (!load && !GlobalSettings.MultiplayerCareerSaves && !historical.HasValue)
		{
			ChooseSimulation(mode => StartCareer(path, false, mode));
			return;
		}
		if (StudioMultiplayer.Instance is { IsHost: false, State.Phase: StudioMatchPhase.Office } guest &&
			(load || path != null || !GlobalSettings.MultiplayerCareerSaves || !guest.OfficeSeatSnapshotReady)) return;
		DiscardPreparedLoad();
		if (load)
		{
			StartLoadCandidates(new[] { path }, StudioSaveLibrary.IsIronmanPath(path));
			return;
		}
		StudioCareerBoot.Start(this, () =>
		{
			bool draft = false;
			if (!string.IsNullOrWhiteSpace(path)) _ = SaveFileIO.Inspect(path, out _, out draft);
			if ((path == null || draft) && TryEnterLoadedScene(path, false, historical)) return true;
			if (GlobalSettings.MultiplayerCareerSaves) FailNetworkCareerStart();
			else RefreshSaveActions();
			if (IsInstanceValid(_loadPanel)) RebuildLoadPanel();
			ShowLoadFailure("save.load_failed");
			return false;
		});
	}

	// One staged career is owned by the menu only between a successful full validation and GameManager.LoadGame.
	// Both sides run on the scene thread; the slot is always cleared before another prepare or scene switch.
	private sealed class PreparedCareerLoad : IDisposable
	{
		private SaveFileIO.LoadData _data;
		private readonly string _fullPath;
		private readonly long _length;
		private readonly long _writeTicks;
		internal readonly SavedStudioClock Clock;
		internal readonly IndustryCampaignData Industry;

		internal PreparedCareerLoad(string fullPath, long length, long writeTicks, SaveFileIO.LoadData data, SavedStudioClock clock, IndustryCampaignData industry)
		{
			_data = data;
			Clock = clock;
			Industry = industry;
			_fullPath = fullPath;
			_length = length;
			_writeTicks = writeTicks;
		}

		// Capture the file identity before reading so a replacement during the read cannot be mistaken for the data we hold.
		internal static bool TryCaptureStamp(string path, out string fullPath, out long length, out long ticks)
		{
			fullPath = null;
			length = 0;
			ticks = 0;
			if (string.IsNullOrWhiteSpace(path)) return false;
			try
			{
				fullPath = StudioSaveLibrary.FullPath(path);
				var file = new System.IO.FileInfo(fullPath);
				if (!file.Exists) return false;
				length = file.Length;
				ticks = file.LastWriteTimeUtc.Ticks;
				return true;
			}
			catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
			{
				fullPath = null;
				return false;
			}
		}

		internal bool Matches(string path)
		{
			if (string.IsNullOrWhiteSpace(path)) return false;
			try
			{
				if (!string.Equals(StudioSaveLibrary.FullPath(path), _fullPath, StringComparison.OrdinalIgnoreCase)) return false;
				var file = new System.IO.FileInfo(_fullPath);
				return file.Exists && file.Length == _length && file.LastWriteTimeUtc.Ticks == _writeTicks;
			}
			catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { return false; }
		}

		internal SaveFileIO.LoadData DetachData()
		{
			var data = _data;
			_data = null;
			return data;
		}

		public void Dispose()
		{
			var data = _data;
			_data = null;
			data?.Dispose();
		}
	}

	private static PreparedCareerLoad _preparedLoad;
	private static int _sceneEntryGeneration;

	private static void DiscardPreparedLoad()
	{
		var staged = _preparedLoad;
		_preparedLoad = null;
		staged?.Dispose();
	}

	private static bool DiscardPreparedIfCurrent(PreparedCareerLoad staged)
	{
		if (staged == null || !ReferenceEquals(_preparedLoad, staged)) return false;
		_preparedLoad = null;
		staged.Dispose();
		return true;
	}

	/// <summary>GameManager 取走菜单已完整校验并读出的存档；仅场景主线程调用一次，路径或文件指纹不符则丢弃回退。</summary>
	internal static SaveFileIO.LoadData TakePreparedLoad(string path, out SavedStudioClock clock, out IndustryCampaignData industry)
	{
		clock = default;
		industry = null;
		var staged = _preparedLoad;
		_preparedLoad = null;
		if (staged == null) return null;
		if (!staged.Matches(path))
		{
			staged.Dispose();
			return null;
		}
		clock = staged.Clock;
		industry = staged.Industry;
		return staged.DetachData();
	}

	private bool TryEnterLoadedScene(string path, bool load, bool? historical = null)
	{
		if (GetTree().ChangeSceneToFile("res://scenes/main.tscn") != Error.Ok) return false;
		GlobalSettings.LoadGame = load;
		GlobalSettings.NewGame = !load;
		GameManager.PendingHistoricalOpening = !load && !GlobalSettings.MultiplayerCareerSaves && historical == true;
		_loadPathOverride = load ? path : null;
		if (!GlobalSettings.MultiplayerCareerSaves && path != null)
		{
			StudioSaveLibrary.ActivePath = path;
			if (!load) StudioSaveLibrary.RecordOpen(path);
		}
		return true;
	}

	// Keep the prepared slot alive across one real engine frame so the full validation and the synchronous
	// main-scene load cannot land in the same frame. Only the normal prepared branch schedules this; ironman,
	// multiplayer and new-career paths keep their original immediate scene entry.
	private bool ScheduleLoadedSceneAfterFrame(string path, PreparedCareerLoad staged)
	{
		try
		{
			var tree = GetTree();
			if (!IsInstanceValid(tree) || !IsInstanceValid(this) || !IsInsideTree())
			{
				DiscardPreparedIfCurrent(staged);
				return false;
			}
			int generation = ++_sceneEntryGeneration;
			void Continue()
			{
				tree.ProcessFrame -= Continue;
				try { ContinuePreparedScene(path, staged, generation, tree); }
				catch (Exception ex)
				{
					if (generation == _sceneEntryGeneration)
					{
						DiscardPreparedIfCurrent(staged);
						try { if (IsInstanceValid(tree)) StudioCareerBoot.Finish(tree, failed: true); } catch (Exception) { }
					}
					GD.PushError($"[Boot] Prepared scene enter failed: {ex}");
				}
			}
			tree.ProcessFrame += Continue;
			return true;
		}
		catch (Exception ex)
		{
			DiscardPreparedIfCurrent(staged);
			try
			{
				if (IsInstanceValid(this) && IsInsideTree())
				{
					RefreshSaveActions();
					if (IsInstanceValid(_loadPanel)) RebuildLoadPanel();
					ShowLoadFailure("save.load_failed");
				}
			}
			catch (Exception) { }
			GD.PushError($"[Boot] Prepared scene wait failed: {ex}");
			return false;
		}
	}

	private void ContinuePreparedScene(string path, PreparedCareerLoad staged, int generation, SceneTree tree)
	{
		// A newer scheduled entry owns the slot and layer; a stale callback must not clean or enter for it.
		if (generation != _sceneEntryGeneration) return;
		if (!ReferenceEquals(_preparedLoad, staged))
		{
			// The slot was cleared without a newer scheduled entry (for example a menu re-entry): close our orphan layer.
			DiscardPreparedIfCurrent(staged);
			if (IsInstanceValid(tree)) StudioCareerBoot.Finish(tree, failed: true);
			return;
		}
		if (!IsInstanceValid(tree) || !IsInstanceValid(this) || !IsInsideTree() || tree.CurrentScene != this || !StudioCareerBoot.Active(tree))
		{
			DiscardPreparedIfCurrent(staged);
			if (IsInstanceValid(tree)) StudioCareerBoot.Finish(tree, failed: true);
			return;
		}
		if (!staged.Matches(path))
		{
			FailPreparedSceneEntry(staged, tree);
			return;
		}
		if (TryEnterLoadedScene(path, true)) return;
		FailPreparedSceneEntry(staged, tree);
	}

	private void FailPreparedSceneEntry(PreparedCareerLoad staged, SceneTree tree)
	{
		DiscardPreparedIfCurrent(staged);
		RefreshSaveActions();
		if (IsInstanceValid(_loadPanel)) RebuildLoadPanel();
		ShowLoadFailure("save.load_failed");
		if (IsInstanceValid(tree)) StudioCareerBoot.Finish(tree, failed: true);
	}

	// Continue and picker loads show the boot layer first, then try candidates in the original preference order.
	// Each normal career is read and fully validated exactly once here; GameManager consumes that same data.
	// Corrupt newest saves fail preparation and fall through to older saves/recovery backups.
	private void StartLoadCandidates(string[] candidates, bool pinnedIronman)
	{
		if (StudioCareerBoot.Active(GetTree())) return;
		DiscardPreparedLoad();
		StudioCareerBoot.Start(this, () =>
		{
			string lastPath = null;
			foreach (string candidate in candidates ?? Array.Empty<string>())
			{
				if (string.IsNullOrWhiteSpace(candidate)) continue;
				lastPath = candidate;
				if (StudioSaveLibrary.IsIronmanPath(candidate) || GlobalSettings.MultiplayerCareerSaves)
				{
					// Ironman recovery metadata and multiplayer handoff keep their existing full paths.
					bool draft = false;
					bool valid = GlobalSettings.MultiplayerCareerSaves
						? IsPlayableNetworkSave(candidate)
						: SaveFileIO.Inspect(candidate, out _, out draft);
					if (!valid || draft) continue;
					if (TryEnterLoadedScene(candidate, true)) return true;
					continue;
				}
				SaveFileIO.LoadData data = null;
				if (!PreparedCareerLoad.TryCaptureStamp(candidate, out string stampPath, out long stampLength, out long stampTicks)) continue;
				try
				{
					data = SaveFileIO.ReadForLoad(candidate, out var clock, out var industry, splitRecruitment: true);
					if (data == null) continue;
					var staged = new PreparedCareerLoad(stampPath, stampLength, stampTicks, data, clock, industry);
					data = null; // ownership moved to staged
					if (!staged.Matches(candidate))
					{
						// The file changed while it was being read: never stage data under the newer file's fingerprint.
						staged.Dispose();
						continue;
					}
					_preparedLoad = staged;
					if (ScheduleLoadedSceneAfterFrame(candidate, staged)) return true;
					DiscardPreparedIfCurrent(staged);
					return false;
				}
				catch (Exception ex)
				{
					DiscardPreparedLoad();
					data?.Dispose();
					bool draftCandidate = false;
					_ = SaveFileIO.TryInspectSummary(candidate, out _, out draftCandidate, out _);
					if (!draftCandidate)
					{
						// A 21-byte empty draft is not a corrupt career. Mark real read/validation failures so the
						// picker stops offering that file; transient IO errors are reported but not cached as corrupt.
						if (ex is not System.IO.IOException && ex is not UnauthorizedAccessException) StudioSaveLibrary.MarkUnreadable(candidate);
						GD.PrintErr($"[LOAD] Prepare {candidate}: {ex.Message}");
					}
				}
			}
			if (GlobalSettings.MultiplayerCareerSaves) FailNetworkCareerStart();
			else RefreshSaveActions();
			if (IsInstanceValid(_loadPanel)) RebuildLoadPanel();
			ShowLoadFailure(pinnedIronman || (lastPath != null && StudioSaveLibrary.IsIronmanPath(lastPath)) ? "ironman.unplayable" : "save.load_failed");
			return false;
		});
	}

	private static string _loadPathOverride;
	private static bool _loadFailed;
	private static bool _ironmanLoadFailed;
	internal static void ReportLoadFailure(bool ironman = false)
	{
		_loadFailed = true;
		_ironmanLoadFailed = ironman;
	}

	private void ShowLoadFailure(string key = "save.load_failed")
	{
		var dialog = new AcceptDialog { OkButtonText = Loc.Tr("ui.ok"), DialogText = Loc.Tr(key) };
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
		if (_loadPanel is StudioSaveFolder folder && IsInstanceValid(folder) && !folder.IsQueuedForDeletion())
		{
			folder.Refresh(); folder.ShowOrRestore(); _ui.MoveChild(folder, -1); QueuePanelSync(); return;
		}
		RebuildLoadPanel();
	}
	private void RebuildLoadPanel()
	{
		if (IsInstanceValid(_loadPanel) && !_loadPanel.IsQueuedForDeletion()) { _loadPanel.Hide(); _loadPanel.QueueFree(); }
		var folder = new StudioSaveFolder { Name = "SaveFolder", Size = new Vector2(690, 430).Min(_ui.Size - new Vector2(28, 28)), MinimumWindowSize = new(338, 245), DragZoneHeight = 46 };
		_loadPanel = folder; _ui.AddChild(folder);
		folder.Build(entry => StartCareer(entry.Path, !entry.Draft), folder.Hide, deleteEntry: (entry, onError, onDeleted) =>
			CareerDeleteDialog.Show(folder, entry.Name, entry.Month, current: false, () =>
			{
				if (!CareerDeleteDialog.TryDelete(entry, onError)) return;
				RefreshSaveActions();
				onDeleted();
			}));
		GameManager.RegisterMenuGuide(folder, "save_folder", Loc.Tr("tut.window.save_folder.title"),
			Loc.CurrentLang == 0
				? "1. 接着玩：在「存档」里单击一行，先看底部的游戏日期、资金和债务，确认是想接续的进度，再点「读取」或双击该行。读取成功后会进入这份生涯。找不到文件时先清空搜索框。「最近使用」按修改或打开时间排列，请用底部摘要核对游戏内日期。\n\n" +
				  "2. 开新局：点「新建存档」，列表会新增并选中一份空档。双击空档或点「读取」，在「模拟模式」选好模式并确认，再完成开局设置。空档只是开局入口，还没有经营进度。\n\n" +
				  "3. 存进度：普通单人生涯中，按 Esc 打开暂停菜单，点「保存进度」，选好目标再点「保存」。保存成功后窗口会关闭。若底部提示保存失败，进度还没写入，请稍后重试或改用新档。选已有档会覆盖旧进度，想保留旧档就先点「新建存档」。自动存档不能在这个窗口里手动覆盖。铁人生涯的「保存进度」会写入本生涯的检查点，不打开选档窗口。\n\n" +
				  "4. 管理文件：选中后点「改名」或按 F2，按 Enter 确认后列表会显示新名字，按 Esc 可取消。提示名称无效或已被使用时，换一个名称。部分检查点不能改名。点「删除生涯档」后先核对确认框里的档名和游戏月份，删除不可恢复。成功后条目会从列表消失，失败时窗口底部会显示「未能删除文件。」\n\n" +
				  "如果「读取」是灰色，先选中一行，再看底部摘要。有效进度和新建空档可以打开，损坏或无法识别的文件不能打开。若弹出无法读取的提示，可返回列表试试其他有效存档。"
				: Loc.Tr("home.instructions"));
		CenterPanels();
	}
	private void ShowMenuCompany(string name)
	{
		if (StudioCareerBoot.Active(GetTree()) || string.IsNullOrWhiteSpace(name)) return;
		const string panelName = "MenuCompanyProfile";
		if (_ui.GetNodeOrNull<DragPanel>(panelName) is { } existing && !existing.IsQueuedForDeletion())
		{
			existing.ShowOrRestore();
			_ui.MoveChild(existing, -1);
			QueuePanelSync();
			return;
		}
		var sheet = new DragPanel { Name = panelName, Size = new Vector2(440, 300).Min(_ui.Size - new Vector2(32, 32)),
			MinimumWindowSize = new(315, 185), DragZoneHeight = 46, ClipContents = true };
		_ui.AddChild(sheet);
		var body = WorkspaceUi.SheetBody(sheet, Loc.Tr("ui.company_name"), sheet.QueueFree, out _);
		var identity = WorkspaceUi.Card(body);
		var company = WorkspaceUi.Title(name);
		company.AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled;
		identity.AddChild(company);
		StudioVisualPresentation.Mount(identity, "company_profile");
		StudioVisualPresentation.Mount(body, "company_card");
		CenterPanels();
	}

	private void ShowFeaturedAchievement() => ShowDesktopNote("FeaturedAchievement", Loc.Tr("ach.talent_zero_feature"), Loc.Tr("ach.talent_zero") + "\n\n" + Loc.Tr("ach.talent_zero_desc"));
	private void ShowDesktopNote(string name, string title, string text)
	{
		if (_ui.GetNodeOrNull<DragPanel>(name) is { } existing && !existing.IsQueuedForDeletion()) { existing.ShowOrRestore(); _ui.MoveChild(existing,-1); QueuePanelSync(); return; }
		var note = new DragPanel { Name = name, Size = new Vector2(510, 320).Min(_ui.Size - new Vector2(28, 28)), MinimumWindowSize = new(315, 230), DragZoneHeight = 46 };
		_ui.AddChild(note);
		var body = WorkspaceUi.SheetBody(note, title, note.QueueFree, out _);
		body.AddChild(WorkspaceUi.Text(text, 16));
		var actions = WorkspaceUi.Actions(); body.AddChild(actions);
		actions.AddChild(WorkspaceUi.ActionButton(Loc.Tr("menu.close"), note.QueueFree));
		CenterPanels();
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

	/// <summary>读取存档文件的简要摘要（年/月/资金/债务）</summary>
	private static string ReadSaveSlotSummary(string path)
	{
		SaveFileIO.TryGetSummary(path, out string summary);
		return summary;
	}

	private void OnSettings()
	{
		if (_settingsPanel == null) BuildSettingsPanel(_ui.Size.X / 2, _ui.Size.Y / 2);
		(_settingsPanel as DragPanel)?.ShowOrRestore();
	}

	private void OnAbout()
	{
		if (_aboutPanel == null) BuildAboutPanel(_ui.Size.X / 2, _ui.Size.Y / 2);
		(_aboutPanel as DragPanel)?.ShowOrRestore();
	}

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
				var review = new Button { Name = "ReviewModContent", Text = Loc.Tr("mod_risk.title"),
					Visible = enabled && ModManager.NeedsRiskConfirm(mod) };
				actions.AddChild(review);
				int request = 0;
				bool CurrentRow() => IsInstanceValid(toggle) && toggle.IsInsideTree() && !panel.IsQueuedForDeletion()
					&& ModManager.LoadedMods.Contains(mod);
				void SetEnabled(bool active)
				{
					ModManager.SetEnabled(mod, active);
					toggle.SetPressedNoSignal(active);
					name.AddThemeColorOverride("font_color", active ? WorkspaceUi.Ink : WorkspaceUi.Muted);
					review.Visible = false;
				}
				void RequestReview()
				{
					if (!CurrentRow()) return;
					int ticket = ++request;
					var revision = ModManager.ContentRevision(mod);
					if (revision == null) return;
					ShowModRiskConfirm(mod, () =>
					{
						if (request != ticket || !CurrentRow()) return;
						request++;
						if (ModManager.ConfirmContent(mod, revision)) SetEnabled(true);
					}, () => { if (request == ticket) request++; });
				}
				review.Pressed += RequestReview;
				toggle.Toggled += value =>
				{
					if (!CurrentRow()) return;
					request++;
					if (value && ModManager.NeedsRiskConfirm(mod))
					{
						toggle.SetPressedNoSignal(false);
						RequestReview();
					}
					else SetEnabled(value);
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
				if (!dlc.VisualOnly) continue;
			}
			bool canLoad = dlc.VisualOnly ? DlcManager.VisualFilesReady(dlc) :
				(SupporterCosmetics.IsPack(dlc.Id) && FileAccess.FileExists(DlcManager.CatalogPath(dlc))) || dlc.LoadedScript != null || (dlc.Type == "minigame" && dlc.LoadedScene != null);
			bool isFoundry = dlc.Id == GameManager.FoundrySlot;
			if (!canLoad && !isFoundry && !dlc.VisualOnly) continue;
			bool Allowed() => !dlc.VisualOnly || DlcEntitlements.Allowed(dlc.CosmeticSku);
			Label visualStatus = null;
			if (dlc.VisualOnly)
			{
				visualStatus = LUI.Label("", 12, new Color("765026"));
				visualStatus.AutowrapMode = TextServer.AutowrapMode.WordSmart;
				details.AddChild(visualStatus);
			}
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
				if (!Allowed() || dlc.Rejection != null) return;
				if (DlcManager.IsDlcEnabled(dlc.Id)) DlcManager.DisableDlc(dlc.Id);
				else if (dlc.VisualOnly ? DlcManager.VisualFilesReady(dlc) : canLoad) DlcManager.EnableDlc(dlc.Id);
			});
			void UpdateToggle()
			{
				bool entitled = Allowed();
				bool enabled = entitled && DlcManager.IsDlcEnabled(dlc.Id);
				bool ready = dlc.VisualOnly ? DlcManager.VisualFilesReady(dlc) : canLoad;
				toggle.Text = Loc.Tr(enabled ? "dlc.disable" : "dlc.enable");
				toggle.Disabled = !entitled || dlc.Rejection != null || (!ready && !enabled);
				if (visualStatus != null)
				{
					visualStatus.Text = dlc.Rejection != null ? "" : // already shown above
						!ready ? Loc.Tr("dlc.content_unavailable") :
						DlcManager.VisualEntryFailed(dlc) ? Loc.Tr("modui.dlc.load_failed") + " [F9]" :
						entitled ? "" : !DlcEntitlements.Configured(dlc.CosmeticSku) ? Loc.Tr("dlc.entitlement_unavailable") + " [F9]" :
						Loc.Tr(SteamManager.Initialized ? "dlc.not_owned_or_installed" : "dlc.start_steam");
					visualStatus.Visible = visualStatus.Text.Length > 0;
					toggle.AccessibilityDescription = visualStatus.Text;
				}
				if (activation != null)
				{
					string key = !canLoad ? "modui.dlc.load_failed" : enabled ? "modui.foundry.enabled" : "modui.foundry.disabled";
					activation.Text = Loc.Tr(key);
				}
			}
			toggle.Pressed += UpdateToggle;
			toggle.CustomMinimumSize = new(90, 32);
			toggle.SizeFlagsVertical = Control.SizeFlags.ShrinkBegin;
			row.AddChild(toggle);
			if (dlc.VisualOnly) StudioVisualPresentation.Observe(toggle, UpdateToggle);
			else UpdateToggle();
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

		if (totalRisks == 0)
		{
			var dialog = new ConfirmationDialog { Name = "ModContentConsent", Title = $"{Loc.Tr("mod_risk.title")} · {mod.Name}",
				DialogText = Loc.Tr("mod_risk.final_msg_safe"), DialogAutowrap = true,
				OkButtonText = Loc.Tr("mod_risk.confirm"), CancelButtonText = Loc.Tr("mod_risk.cancel"),
				Transient = true, Exclusive = true };
			bool finished = false;
			void Finish(Action result)
			{
				if (finished) return;
				finished = true;
				dialog.Hide();
				dialog.QueueFree();
				result();
			}
			dialog.Confirmed += () => Finish(onAccept);
			dialog.Canceled += () => Finish(onDecline);
			dialog.CloseRequested += () => Finish(onDecline);
			_ui.AddChild(dialog);
			dialog.PopupCenteredClamped(new Vector2I(500, 290), .94f);
			dialog.GetCancelButton().GrabFocus();
			return;
		}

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
