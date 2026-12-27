using Godot;
using System;
using System.Collections.Generic;

// Both desktops browse files with this view. The callers supply locations, commands and file data.
internal sealed class StudioExplorerView
{
    internal readonly HBoxContainer Navigation = new();
    internal readonly HFlowContainer Commands = WorkspaceUi.Actions();
    internal readonly LineEdit Address = new() { Name = "FileAddress", StructuredTextBidiOverride = TextServer.StructuredTextParser.File };
    internal readonly LineEdit Search = new() { Name = "FileSearch", ClearButtonEnabled = true };
    internal readonly StudioFileTree List;
    internal readonly Control Surface = new() { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Pass };
    internal readonly Label Status = WorkspaceUi.Text("", 13, WorkspaceUi.Ink);
    private readonly PanelContainer _places = new();
    private readonly VBoxContainer _links = WorkspaceUi.Stack(3);
    private readonly MenuButton _placesMenu = new();
    private readonly List<(string Id, Button Button, Action Open, StyleBox Idle)> _locations = new();
    private readonly CenterContainer _empty = new() { Name = "FolderEmpty", MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Label _emptyText = WorkspaceUi.Text("", 14, WorkspaceUi.Muted);
    private readonly VBoxContainer _emptyContents = WorkspaceUi.Stack(6);
    internal static Texture2D Icon(string symbol) => UiIcons.File(symbol);

    internal StudioExplorerView(VBoxContainer body, string listName, bool multiple)
    {
        body.AddThemeConstantOverride("separation", 7);
        var path = new HBoxContainer(); body.AddChild(path);
        path.AddChild(Navigation);
        foreach (var field in new[] { Address, Search })
        {
            GameManager.StyleBusinessInput(field);
            field.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            path.AddChild(field);
        }
        Address.SizeFlagsStretchRatio = 2;
        body.AddChild(Commands);
        _placesMenu.TooltipText = Loc.UiText("资源管理器", "File Explorer");
        WorkspaceUi.ButtonStyle(_placesMenu);
        _placesMenu.AccessibilityName = _placesMenu.TooltipText;
        UiIcons.ForButton(_placesMenu, "list");
        _placesMenu.GetPopup().IdPressed += id => _locations[(int)id].Open();
        Commands.AddChild(_placesMenu);
        var main = new HBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        body.AddChild(main);
        _places.CustomMinimumSize = new(148, 0);
        _places.AddThemeStyleboxOverride("panel", Plate(WorkspaceUi.Soft, 7, 9));
        main.AddChild(_places); _places.AddChild(_links);
        main.AddChild(Surface);
        List = new StudioFileTree { Name = listName, HideRoot = true, HideFolding = true, ColumnTitlesVisible = true, AllowReselect = true,
            SelectMode = multiple ? Tree.SelectModeEnum.Multi : Tree.SelectModeEnum.Row };
        AddView(List); StyleList(multiple);
        _emptyContents.MouseFilter = Control.MouseFilterEnum.Ignore;
        var icon = new TextureRect { Texture = Icon("folder"), CustomMinimumSize = new(44, 44), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, MouseFilter = Control.MouseFilterEnum.Ignore };
        _emptyContents.AddChild(icon);
        void FitEmptyMessage() => _emptyText.CustomMinimumSize = new(Mathf.Clamp(Surface.Size.X - 24, 0, 360), 0);
        Surface.Resized += FitEmptyMessage;
        FitEmptyMessage();
        _emptyText.HorizontalAlignment = HorizontalAlignment.Center;
        _emptyText.MouseFilter = Control.MouseFilterEnum.Ignore;
        _emptyContents.AddChild(_emptyText); _empty.AddChild(_emptyContents); AddView(_empty); _empty.OffsetTop = 30; _empty.Hide();
        var footer = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        footer.AddThemeStyleboxOverride("panel", Plate(UiTheme.Color("well"), 10, 4));
        body.AddChild(footer); footer.AddChild(Status); Status.Name = "FileStatus";
        void Fit()
        {
            bool wide = body.Size.X >= 710;
            _places.Visible = multiple && wide; _placesMenu.Visible = multiple && !wide;
        }
        body.Resized += Fit; Fit();
    }

    internal void AddView(Control view)
    {
        Surface.AddChild(view); view.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        if (_empty.GetParent() == Surface) Surface.MoveChild(_empty, -1);
    }
    internal void SetEmpty(string message)
    {
        _empty.Visible = !string.IsNullOrEmpty(message); _emptyText.Text = message ?? "";
    }
    internal Button AddEmptyAction(string text, Action action)
    {
        var button = WorkspaceUi.ActionButton(text, action, true);
        button.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
        _emptyContents.AddChild(button);
        return button;
    }
    internal Button AddPlace(string id, string title, string symbol, Action open)
    {
        var b = WorkspaceUi.ActionButton(title, open); b.Icon = Icon(symbol);
        b.AddThemeConstantOverride("icon_max_width", 20); b.AddThemeConstantOverride("h_separation", 8);
        b.Alignment = Loc.IsRTL ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        b.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis; b.TooltipText = title;
        _placesMenu.GetPopup().AddItem(title, _locations.Count);
        _locations.Add((id, b, open, b.GetThemeStylebox("normal"))); _links.AddChild(b); return b;
    }
    internal void MarkPlace(string id)
    {
        foreach (var place in _locations)
            place.Button.AddThemeStyleboxOverride("normal", place.Id == id ? place.Button.GetThemeStylebox("pressed") : place.Idle);
    }
    internal void Column(int index, string title, int ratio)
    {
        List.SetColumnTitle(index, title); List.SetColumnTitleAlignment(index, Loc.IsRTL ? HorizontalAlignment.Right : HorizontalAlignment.Left);
        List.SetColumnExpandRatio(index, ratio); List.SetColumnClipContent(index, true);
    }
    private static StyleBoxFlat Plate(Color color, int x, int y)
    {
        var style = Theme.Panel(color, null, 5);
        style.ContentMarginLeft = style.ContentMarginRight = x; style.ContentMarginTop = style.ContentMarginBottom = y;
        return style;
    }
    private void StyleList(bool multiple)
    {
        List.AddThemeStyleboxOverride("panel", Theme.Panel(WorkspaceUi.Paper, UiTheme.Color("rule"), 5, 1));
        StyleBox selected = multiple ? new StyleBoxEmpty() : Plate(UiTheme.Color("well"), 0, 0);
        foreach (var state in new[] { "selected", "selected_focus", "hovered_selected", "hovered_selected_focus" }) List.AddThemeStyleboxOverride(state, selected);
        List.AddThemeStyleboxOverride("cursor_unfocused", new StyleBoxEmpty());
        List.AddThemeStyleboxOverride("cursor", new StyleBoxFlat { DrawCenter = false, BorderWidthBottom = 1, BorderColor = WorkspaceUi.Accent });
        List.AddThemeStyleboxOverride("hovered", Plate(WorkspaceUi.Soft, 0, 0));
        foreach (var state in new[] { "title_button_normal", "title_button_hover", "title_button_pressed" })
            List.AddThemeStyleboxOverride(state, Plate(state == "title_button_normal" ? UiTheme.Color("well") : UiTheme.Color("hover"), 9, 6));
        foreach (var state in new[] { "font_color", "font_selected_color", "font_hovered_color", "font_hovered_selected_color", "title_button_color", "drop_position_color" }) List.AddThemeColorOverride(state, WorkspaceUi.Ink);
        List.AddThemeConstantOverride("v_separation", 6); List.AddThemeConstantOverride("h_separation", 0);
        List.AddThemeConstantOverride("inner_item_margin_left", 7); List.AddThemeConstantOverride("inner_item_margin_right", 7);
        List.AddThemeConstantOverride("icon_h_separation", 8);
        List.AddThemeFontSizeOverride("font_size", 14); List.AddThemeFontSizeOverride("title_button_font_size", 13);
    }
}
