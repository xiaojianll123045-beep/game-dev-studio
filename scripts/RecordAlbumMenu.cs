using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class RecordAlbumMenu : Panel
{
    internal static string TextIn(string zh, string en) => Loc.CurrentLang == 0 ? zh : en;
    private static string ChooseTrackHint => TextIn("选一首作为主菜单音乐。", "Choose your main menu music.");
    internal static string MenuTitle => TextIn("唱片收藏", "Record collection");

    private readonly Dictionary<string, Button> _choices = new();
    private Label _hint;

    internal void Fit(Vector2 viewport) => Size = (viewport - new Vector2(24, 24)).Min(new Vector2(620, 332 + 46 * RecordCollection.TrackIds.Length));

    internal void Build(string selected, Func<string, bool> select)
    {
        SetMeta("menu_dismissible", true);
        AddThemeStyleboxOverride("panel", StudioMenuHome.Box(StudioMenuHome.Paper, StudioMenuHome.Ink, 2));
        var column = new VBoxContainer();
        AddChild(column);
        column.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        column.OffsetLeft = 24; column.OffsetRight = -24;
        column.OffsetTop = 20; column.OffsetBottom = -20;
        column.AddThemeConstantOverride("separation", 10);

        var header = new HBoxContainer();
        column.AddChild(header);
        var title = LabelFor(MenuTitle, 30, StudioMenuHome.Ink);
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        header.AddChild(title);
        int owned = RecordCollection.TrackIds.Count(RecordCollection.Owns);
        header.AddChild(LabelFor($"{owned} / {RecordCollection.TrackIds.Length}", 21, StudioMenuHome.Teal));
        _hint = LabelFor(ChooseTrackHint, 16, StudioMenuHome.Ink);
        _hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        column.AddChild(_hint);

        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, FollowFocus = true,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        column.AddChild(scroll);
        var rows = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        rows.AddThemeConstantOverride("separation", 4);
        scroll.AddChild(rows);
        foreach (var id in RecordCollection.TrackIds.Prepend(""))
        {
            var row = new HBoxContainer { CustomMinimumSize = new(0, 42) };
            rows.AddChild(row);
            var label = LabelFor(RecordCollection.Title(id), 18, StudioMenuHome.Ink);
            label.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            row.AddChild(label);
            var button = MenuManager.SheetButton("", false, () => {
                if (select(id))
                {
                    RefreshChoices(id);
                    _hint.Text = ChooseTrackHint;
                }
                else _hint.Text = TextIn("这首唱片暂时无法播放。", "This track could not be played.");
            });
            button.Name = id == "" ? "Original" : id;
            button.CustomMinimumSize = new(100, 36);
            button.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            button.AddThemeStyleboxOverride("disabled", StudioMenuHome.Box(new Color("e6e3d9"), StudioMenuHome.Line));
            button.AddThemeColorOverride("font_disabled_color", new Color("536260"));
            row.AddChild(button);
            _choices.Add(id, button);
        }
        RefreshChoices(selected);
        column.AddChild(new ColorRect { Color = StudioMenuHome.Line, CustomMinimumSize = new(0, 1) });
        var ending = LabelFor(RecordCollection.Complete ? TextIn("旅行纪念片", "Holiday film") :
            TextIn("亲自集齐两张唱片，解锁旅行纪念片。", "Collect both records to unlock the holiday film."), 17, StudioMenuHome.Ink);
        ending.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        column.AddChild(ending);
        var footer = new HBoxContainer();
        column.AddChild(footer);
        var replay = MenuManager.SheetButton(TextIn("重播旅行 CG", "Replay holiday film"), true, () => TravelEnding.Show(this));
        replay.Name = "Replay";
        replay.Disabled = !RecordCollection.Complete;
        replay.CustomMinimumSize = new(0, 42);
        replay.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        replay.AddThemeStyleboxOverride("disabled", StudioMenuHome.Box(new Color("e6e3d9"), StudioMenuHome.Line));
        replay.AddThemeColorOverride("font_disabled_color", new Color("536260"));
        footer.AddChild(replay);
        var close = MenuManager.SheetButton(TextIn("返回", "Back"), false, QueueFree);
        close.CustomMinimumSize = new(80, 42);
        footer.AddChild(close);
    }

    private void RefreshChoices(string selected)
    {
        foreach (var (id, button) in _choices)
        {
            bool owned = id.Length == 0 || RecordCollection.Owns(id);
            button.Disabled = !owned || selected == id;
            button.Text = !owned ? TextIn("未收藏", "Locked") : selected == id ? TextIn("已选用", "Selected") : TextIn("选用", "Select");
        }
    }

    internal static Label LabelFor(string text, int size, Color color)
    {
        var label = new Label { Text = text, MouseFilter = MouseFilterEnum.Ignore, VerticalAlignment = VerticalAlignment.Center };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        return label;
    }
}
