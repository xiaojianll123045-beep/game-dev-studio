using System;
using System.Collections.Generic;
using Godot;

/// <summary>The title screen. Only emits existing menu actions; saves and settings belong to MenuManager.</summary>
public partial class StudioMenuHome : Control
{
	internal static readonly Color Paper = new("f4efe3"), Ink = new("1d3441"), Teal = new("21675f");
	internal static readonly Color Line = new("bcbcaf"), Amber = new("dda34c");
	private readonly List<Button> _tools = new();
	private StudioMenuWorkbench _art;
	private VBoxContainer _actions;
	private HBoxContainer _saveActions;
	private Label _masthead, _version, _title;
	private Button _newGame, _resume, _load;
	private Rect2 _body;
	private float _headerRule, _footerRule;
	private Button _lastAction;

	internal enum Glyph { Play, Resume, Folder, Settings, Mods, Dlc, Records, Endings, About, Exit, Gamepad, Console, Multiplayer }

	internal void Build(Action newGame, Action resume, Action load, Action settings, Action mods,
		Action dlc, Action records, Action endings, Action about, Action quit, Action minigames, Action multiplayer, Action rebirth)
	{
		MouseFilter = MouseFilterEnum.Ignore;
		_art = new StudioMenuWorkbench { Name = "Workbench", MouseFilter = MouseFilterEnum.Ignore, ClipContents = true };
		AddChild(_art);
		_masthead = TextLabel(Loc.Tr("menu.subtitle"), 16, Ink);
		_masthead.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_version = TextLabel("v" + ProjectSettings.GetSetting("application/config/version").AsString(), 14, Teal);
		_version.HorizontalAlignment = HorizontalAlignment.Right;
		_actions = new VBoxContainer { Name = "GameActions", Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = MouseFilterEnum.Ignore };
		_actions.AddThemeConstantOverride("separation", 12);
		AddChild(_actions);
		_title = TextLabel(Loc.Tr("menu.title"), 62, Ink, _actions);
		_title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_title.AddThemeConstantOverride("line_spacing", -5);
		_title.AddThemeFontOverride("font", new SystemFont {
			FontNames = new[] { "DM Serif Text", "Georgia", "Noto Serif CJK SC", "STSong", "SimSun", "serif" },
			FontWeight = 700
		});
		var rule = new Control { CustomMinimumSize = new(0, 10), MouseFilter = MouseFilterEnum.Ignore };
		_actions.AddChild(rule);
		rule.AddChild(new ColorRect { Size = new(38, 3), Position = new(0, 3), Color = Amber, MouseFilter = MouseFilterEnum.Ignore });
		BuildFeaturedAchievement();
		_resume = ActionButton(Loc.Tr("menu.continue"), Glyph.Resume, resume, primary: true);
		_saveActions = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
		_saveActions.AddThemeConstantOverride("separation", 10);
		_actions.AddChild(_saveActions);
		_newGame = ActionButton(Loc.Tr("menu.new_game"), Glyph.Play, newGame);
		_load = ActionButton(Loc.Tr("menu.load_game"), Glyph.Folder, load);
		if (rebirth != null)
		{
			var restart = ActionButton(Loc.Tr("legacy.rebirth_menu"), Glyph.Play, rebirth);
			restart.Name = "Rebirth";
			restart.TooltipText = Loc.Tr("legacy.rebirth_help");
			restart.CustomMinimumSize = new(0, 42);
			restart.Reparent(_actions, keepGlobalTransform: false);
		}
		_tools.Add(ActionButton(Loc.Tr("multiplayer.title"), Glyph.Multiplayer, multiplayer, utility: true));
		_tools.Add(ActionButton(Loc.Tr("menu.settings"), Glyph.Settings, settings, utility: true));
		_tools.Add(ActionButton(Loc.Tr("mod.title"), Glyph.Mods, mods, utility: true));
		_tools.Add(ActionButton(Loc.Tr("menu.dlc"), Glyph.Dlc, dlc, utility: true));
		if (minigames != null) _tools.Add(ActionButton(Loc.Tr("menu.minigames"), Glyph.Gamepad, minigames, utility: true));
		_tools.Add(ActionButton(RecordAlbumMenu.MenuTitle, Glyph.Records, records, utility: true));
		_tools.Add(ActionButton(Loc.Tr("ending.album"), Glyph.Endings, endings, utility: true));
		_tools.Add(ActionButton(Loc.Tr("modui.console.menu"), Glyph.Console, ModConsole.Toggle, utility: true));
		_tools.Add(ActionButton(Loc.Tr("menu.about"), Glyph.About, about, utility: true));
		_tools.Add(ActionButton(Loc.Tr("menu.exit"), Glyph.Exit, quit, utility: true));
		Resized += Arrange;
		// Localized title wrapping updates container minima after the first layout pass.
		_actions.MinimumSizeChanged += Arrange;
		Arrange();
	}

	private void BuildFeaturedAchievement()
	{
		var card = new PanelContainer { Name = "FeaturedAchievement", MouseFilter = MouseFilterEnum.Ignore };
		var frame = Box(Ink, Ink, 0);
		frame.BorderWidthLeft = 4;
		frame.BorderColor = Amber;
		frame.ContentMarginLeft = 15;
		frame.ContentMarginRight = 12;
		frame.ContentMarginTop = frame.ContentMarginBottom = 8;
		card.AddThemeStyleboxOverride("panel", frame);
		_actions.AddChild(card);
		var lines = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
		lines.AddThemeConstantOverride("separation", 1);
		card.AddChild(lines);
		TextLabel(Loc.Tr("ach.talent_zero_feature"), 13, Amber, lines).AutowrapMode = TextServer.AutowrapMode.WordSmart;
		TextLabel(Loc.Tr("ach.talent_zero"), 22, Paper, lines).AutowrapMode = TextServer.AutowrapMode.WordSmart;
		var desc = TextLabel(Loc.Tr("ach.talent_zero_desc"), 14, Paper, lines);
		desc.AutowrapMode = TextServer.AutowrapMode.WordSmart;
	}

	internal void SetSaveAvailable(bool canContinue, bool hasFiles)
	{
		_resume.Disabled = !canContinue;
		_load.Disabled = !hasFiles;
		_resume.FocusMode = canContinue ? FocusModeEnum.All : FocusModeEnum.None;
		_load.FocusMode = hasFiles ? FocusModeEnum.All : FocusModeEnum.None;
	}

	internal void RestoreFocus() => (_lastAction is { Disabled: false } ? _lastAction : _resume.Disabled ? _newGame : _resume).GrabFocus();

	private Label TextLabel(string text, int size, Color color, Control parent = null)
	{
		var label = new Label { Text = text, MouseFilter = MouseFilterEnum.Ignore, VerticalAlignment = VerticalAlignment.Center };
		label.AddThemeFontSizeOverride("font_size", size);
		label.AddThemeColorOverride("font_color", color);
		(parent ?? this).AddChild(label);
		return label;
	}

	internal static StyleBoxFlat Box(Color fill, Color edge, int border = 1)
	{
		var style = new StyleBoxFlat { BgColor = fill, BorderColor = edge };
		style.SetBorderWidthAll(border);
		style.SetCornerRadiusAll(4);
		return style;
	}

	private Button ActionButton(string text, Glyph glyph, Action callback, bool primary = false, bool utility = false)
	{
		var button = new Button { Name = glyph.ToString(), Text = text, Alignment = HorizontalAlignment.Left,
			MouseDefaultCursorShape = CursorShape.PointingHand, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
		if (!utility) button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		var textColor = primary ? Paper : Ink;
		button.AddThemeFontSizeOverride("font_size", primary ? 22 : utility ? 16 : 18);
		button.AddThemeColorOverride("font_color", textColor);
		button.AddThemeColorOverride("font_focus_color", textColor);
		button.AddThemeColorOverride("font_hover_color", textColor);
		button.AddThemeColorOverride("font_pressed_color", textColor);
		button.AddThemeColorOverride("font_disabled_color", new Color("72786f"));
		void State(string state, Color fill, Color border, int width = 1)
		{
			var style = Box(fill, border, width);
			int leading = utility ? 38 : 48, trailing = primary ? 46 : 10;
			style.ContentMarginLeft = Loc.IsRTL ? trailing : leading;
			style.ContentMarginRight = Loc.IsRTL ? leading : trailing;
			button.AddThemeStyleboxOverride(state, style);
		}
		State("normal", primary ? Teal : utility ? Colors.Transparent : new Color("fbf7ed"), primary ? Teal : Line, utility ? 0 : 1);
		State("hover", primary ? new Color("28796c") : new Color("e2e9dc"), Teal);
		State("pressed", primary ? Ink : new Color("c6d9cb"), Ink);
		State("disabled", new Color("e9e6dc"), new Color("cdcdc0"));
		var focus = Box(Colors.Transparent, new Color("a76c22"), 2);
		focus.SetExpandMarginAll(2);
		button.AddThemeStyleboxOverride("focus", focus);
		button.Pressed += () => { _lastAction = button; callback(); };
		button.CustomMinimumSize = new(0, primary ? 64 : utility ? 42 : 52);
		button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		Control parent = utility ? this : primary ? _actions : _saveActions;
		parent.AddChild(button);
		var icon = new Symbol { Kind = glyph, Tint = primary ? Paper : Teal, MouseFilter = MouseFilterEnum.Ignore };
		button.AddChild(icon);
		icon.SetAnchorsAndOffsetsPreset(LayoutPreset.CenterLeft);
		icon.OffsetLeft = utility ? 10 : 16; icon.OffsetRight = icon.OffsetLeft + 20;
		icon.OffsetTop = -10; icon.OffsetBottom = 10;
		if (primary)
		{
			var arrow = new Label { Text = Loc.IsRTL ? "←" : "→", TextDirection = TextDirection.Ltr, MouseFilter = MouseFilterEnum.Ignore, VerticalAlignment = VerticalAlignment.Center };
			arrow.AddThemeFontSizeOverride("font_size", 23);
			arrow.AddThemeColorOverride("font_color", Paper);
			button.AddChild(arrow);
			arrow.SetAnchorsAndOffsetsPreset(LayoutPreset.RightWide);
			arrow.OffsetLeft = -40; arrow.OffsetRight = -10;
		}
		return button;
	}

	private void Place(Control control, float x, float y, float w, float h)
	{
		control.Size = new(Mathf.Round(w), Mathf.Round(h));
		control.Position = new(Mathf.Round(IsLayoutRtl() ? Size.X - x - control.Size.X : x), Mathf.Round(y));
	}

	private void Arrange()
	{
		if (_title == null || Size.X <= 0 || Size.Y <= 0) return;
		float pad = Mathf.Clamp(Size.X * .047f, 24, 76);
		float width = Mathf.Min(Size.X - 2 * pad, 1480);
		float x = (Size.X - width) / 2, right = x + width;
		_headerRule = Mathf.Clamp(Size.Y * .11f, 60, 90);
		bool stacked = Size.Y > Size.X;
		// Measure localized labels, including the optional minigame button, before reserving footer space.
		var toolRects = new List<Rect2>();
		float cursor = 0, row = 0;
		foreach (var button in _tools)
		{
			float w = Mathf.Ceil(button.GetThemeFont("font").GetStringSize(button.Text, fontSize: 16).X) + 52;
			if (cursor > 0 && cursor + w > width) { cursor = 0; row += 44; }
			toolRects.Add(new Rect2(cursor, row, w, 42));
			cursor += w + 8;
		}
		_footerRule = Size.Y - 82 - row;
		_body = new(x, _headerRule, width, _footerRule - _headerRule);
		Place(_masthead, x + 44, 0, width - 140, _headerRule);
		Place(_version, right - 90, 0, 90, _headerRule);
		float gap = Mathf.Clamp(width * .05f, 22, 82);
		float actionWidth = stacked ? width : Mathf.Min(490, width * .402f);
		float artX = stacked ? x : x + actionWidth + gap;
		float artTop = _headerRule + 24;
		float artHeight = stacked ? _body.Size.Y * .48f : _body.Size.Y - 48;
		Place(_art, artX, artTop, right - artX, artHeight);

		int fs = (int)Mathf.Clamp(actionWidth * (Loc.CurrentLang == 0 ? .14f : .112f), 38, 70);
		// Prefer a natural word or hyphen break over splitting a long compound at an arbitrary glyph.
		var font = _title.GetThemeFont("font");
		float widest = font.GetMultilineStringSize(_title.Text, HorizontalAlignment.Left, actionWidth, fs, -1,
			TextServer.LineBreakFlag.WordBound | TextServer.LineBreakFlag.Mandatory).X;
		if (widest > actionWidth) fs = Mathf.Max(Mathf.RoundToInt(fs * .85f), Mathf.FloorToInt(fs * actionWidth / widest));
		if (_title.GetThemeFontSize("font_size") != fs) _title.AddThemeFontSizeOverride("font_size", fs);
		float actionTop = stacked ? artTop + artHeight : _headerRule;
		Place(_actions, x, actionTop, actionWidth, _footerRule - actionTop);

		for (int i = 0; i < _tools.Count; i++)
		{
			var rect = toolRects[i];
			float left = i == _tools.Count - 1 ? right - rect.Size.X : x + rect.Position.X;
			Place(_tools[i], left, _footerRule + 16 + rect.Position.Y, rect.Size.X, rect.Size.Y);
		}
		QueueRedraw();
	}

	public override void _Draw()
	{
		DrawRect(new Rect2(Vector2.Zero, Size), Paper);
		if (_title == null) return;
		float x = _body.Position.X, end = _body.End.X;
		DrawLine(new(x, _headerRule), new(end, _headerRule), Ink, 2);
		DrawLine(new(x, _footerRule), new(end, _footerRule), Line, 1);
		// A stack of game cartridges, used as the small masthead mark.
		if (IsLayoutRtl()) x = end - 31;
		float y = _headerRule / 2;
		Vector2[] tile = { new(x, y - 6), new(x + 15, y - 15), new(x + 31, y - 6), new(x + 15, y + 3) };
		DrawColoredPolygon(tile, Teal);
		for (int i = 1; i <= 2; i++)
			DrawPolyline(new[] { new Vector2(x, y - 5 + i * 5), new(x + 15, y + 4 + i * 5), new(x + 31, y - 5 + i * 5) }, i == 1 ? Ink : Teal, 2.5f, true);
	}

	private partial class Symbol : Control
	{
		public Glyph Kind;
		public Color Tint;
		public override void _Draw()
		{
			var color = GetParent<Button>().Disabled ? new Color("80877f") : Tint;
			void Stroke(params Vector2[] points) => DrawPolyline(points, color, 1.7f, true);
			void Ring(float x, float y, float r) => DrawArc(new(x,y), r, 0, Mathf.Tau, 24, color, 1.6f, true);
			switch (Kind)
			{
				case Glyph.Play: DrawColoredPolygon(new Vector2[] { new(4,2), new(18,10), new(4,18) }, color); break;
				case Glyph.Resume: Stroke(new(2,9), new(2,4), new(7,4)); DrawArc(new(10,11), 7, -2.6f, 2.6f, 26, color, 1.7f, true); Stroke(new(10,7), new(10,11), new(13,13)); break;
				case Glyph.Folder: Stroke(new(2,6), new(2,3), new(8,3), new(10,6), new(18,6), new(18,16), new(2,16), new(2,6), new(18,6)); break;
				case Glyph.Settings: for (int i = 0; i < 3; i++) { int h = 4 + i*6, knob = i == 1 ? 13 : 7; Stroke(new(2,h), new(knob-2,h)); Stroke(new(knob+2,h), new(18,h)); Ring(knob,h,2); } break;
				case Glyph.Mods: Stroke(new(2,6),new(10,2),new(18,6),new(10,10),new(2,6),new(2,14),new(10,18),new(18,14),new(18,6)); Stroke(new(10,10),new(10,18)); break;
				case Glyph.Dlc: Stroke(new(2,7),new(10,3),new(18,7),new(10,11),new(2,7)); Stroke(new(2,11),new(10,15),new(18,11)); Stroke(new(2,15),new(10,19),new(18,15)); break;
				case Glyph.Records: Ring(10,10,8); Ring(10,10,2); DrawArc(new(10,10), 5, -2.9f, -1.5f, 8, color, 1.5f, true); break;
                case Glyph.Endings:
                    Stroke(new(2,5), new(18,5), new(18,16), new(2,16), new(2,5));
                    DrawColoredPolygon(new Vector2[] { new(8,7), new(14,10.5f), new(8,14) }, color);
                    break;
				case Glyph.About: Ring(10,10,8); Stroke(new(10,9),new(10,15)); DrawCircle(new(10,6),1,color); break;
				case Glyph.Exit: Stroke(new(9,3),new(3,3),new(3,17),new(9,17)); Stroke(new(8,10),new(18,10),new(14,6)); Stroke(new(18,10),new(14,14)); break;
				case Glyph.Multiplayer: Ring(5,5,2); Ring(15,5,2); Ring(10,15,2); Stroke(new(6,8),new(9,12)); Stroke(new(14,8),new(11,12)); Stroke(new(8,5),new(12,5)); break;
				case Glyph.Console: Stroke(new(2,3),new(18,3),new(18,17),new(2,17),new(2,3)); Stroke(new(5,7),new(8,10),new(5,13)); Stroke(new(10,13),new(15,13)); break;
				case Glyph.Gamepad: Stroke(new(3,6),new(17,6),new(19,15),new(16,16),new(13,13),new(7,13),new(4,16),new(1,15),new(3,6)); Stroke(new(4,9),new(8,9)); DrawCircle(new(14,9),1,color); break;
			}
		}
	}
}
