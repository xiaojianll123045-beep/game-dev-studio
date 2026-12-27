using Godot;

internal static class BrandCreditsUi
{
    private const string CreditsPath = "res://data/brand_names/credits.txt";

    internal static void Mount(VBoxContainer body)
    {
        var card = WorkspaceUi.Card(body, rail: WorkspaceUi.Accent);
        string heading = Loc.Tr("about.brand_heading");
        string caption = Loc.Tr("about.brand_licenses");
        WorkspaceUi.Heading(card, heading);

        var toggle = new Button
        {
            Name = "BrandCreditsToggle", Text = caption, ToggleMode = true,
            AccessibilityName = $"{heading} — {caption}", FocusMode = Control.FocusModeEnum.All,
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        WorkspaceUi.ButtonStyle(toggle);
        card.AddChild(toggle);

        // Keep the original notice selectable, including long URLs and literal markup.
        var reader = new TextEdit
        {
            Name = "BrandCreditsText", Visible = false, Editable = false,
            AccessibilityName = toggle.AccessibilityName, FocusMode = Control.FocusModeEnum.All,
            WrapMode = TextEdit.LineWrappingMode.Boundary, AutowrapMode = TextServer.AutowrapMode.WordSmart,
            CustomMinimumSize = new Vector2(0, Mathf.Max(180, UiTheme.Size("body") * 14)),
            CaretDrawWhenEditableDisabled = true
        };
        var paper = new StyleBoxFlat { BgColor = new Color("#fffdf7") };
        paper.SetContentMarginAll(10);
        paper.SetCornerRadiusAll(6);
        reader.AddThemeStyleboxOverride("read_only", paper);
        reader.AddThemeStyleboxOverride("normal", paper);
        var focus = new StyleBoxFlat { DrawCenter = false, BorderColor = new Color("#174e68") };
        focus.SetBorderWidthAll(2);
        focus.SetCornerRadiusAll(6);
        reader.AddThemeStyleboxOverride("focus", focus);
        var ink = new Color("#182b38");
        reader.AddThemeColorOverride("font_readonly_color", ink);
        reader.AddThemeColorOverride("font_color", ink);
        reader.AddThemeColorOverride("caret_color", ink);
        reader.AddThemeColorOverride("selection_color", new Color("#174e68"));
        reader.AddThemeColorOverride("font_selected_color", Colors.White);
        reader.AddThemeFontSizeOverride("font_size", UiTheme.Size("body"));
        reader.AddThemeConstantOverride("line_spacing", UiTheme.Metric("gap_tight"));
        card.AddChild(reader);

        toggle.Toggled += async expanded =>
        {
            reader.Visible = expanded;
            if (!expanded) return;
            if (reader.Text.Length == 0)
            {
                using var file = Godot.FileAccess.Open(CreditsPath, Godot.FileAccess.ModeFlags.Read);
                string notice = file?.GetAsText();
                reader.Text = string.IsNullOrWhiteSpace(notice) ? Loc.Tr("about.brand_unavailable") : notice;
            }
            // The new card height must reach the outer scrollbar before it can reveal the reader.
            reader.GrabFocus();
            var tree = reader.GetTree();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            if (GodotObject.IsInstanceValid(reader) && reader.IsVisibleInTree() && reader.HasFocus()
                && body.GetParent() is ScrollContainer scroll)
                scroll.EnsureControlVisible(reader);
        };
    }
}
