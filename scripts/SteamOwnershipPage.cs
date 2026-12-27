using Godot;
using StudioTheme = global::Theme;

public partial class SteamOwnershipPage : Control
{
    public override void _Ready()
    {
        GlobalSettings.EnsureLoaded();
        Loc.Init();
        UiTheme.Attach(GetWindow());

        var background = new ColorRect { Color = UiTheme.Color("ink"), MouseFilter = MouseFilterEnum.Ignore };
        AddChild(background);
        background.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var splashPath = ProjectSettings.GetSetting("application/boot_splash/image").AsString();
        var art = new TextureRect
        {
            Texture = GD.Load<Texture2D>(splashPath),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            MouseFilter = MouseFilterEnum.Ignore
        };
        background.AddChild(art);
        art.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var layout = new MarginContainer();
        layout.AddThemeConstantOverride("margin_bottom", 42);
        AddChild(layout);
        layout.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var card = new PanelContainer
        {
            CustomMinimumSize = new(620, 0),
            SizeFlagsHorizontal = SizeFlags.ShrinkCenter,
            SizeFlagsVertical = SizeFlags.ShrinkEnd
        };
        var style = StudioTheme.Panel(StudioTheme.BgCard, StudioTheme.AccentLight, 16, 1, 8);
        style.ContentMarginLeft = style.ContentMarginRight = 36;
        style.ContentMarginTop = style.ContentMarginBottom = 32;
        card.AddThemeStyleboxOverride("panel", style);
        layout.AddChild(card);

        var content = new VBoxContainer();
        content.AddThemeConstantOverride("separation", 16);
        card.AddChild(content);

        var title = new Label { Text = Loc.Tr("steam.ownership_title") };
        title.AddThemeFontSizeOverride("font_size", UiTheme.Size("title"));
        title.ThemeTypeVariation = "UiHeading";
        title.AddThemeColorOverride("font_color", StudioTheme.TextTitle);
        content.AddChild(title);

        var message = new Label
        {
            Text = Loc.Tr("steam.ownership_message"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        message.AddThemeFontSizeOverride("font_size", 19);
        message.AddThemeColorOverride("font_color", StudioTheme.TextPrimary);
        content.AddChild(message);

        var quit = StudioTheme.CreateButton(Loc.Tr("menu.exit"), () => GetTree().Quit(), primary: true);
        quit.CustomMinimumSize = new(132, 42);
        quit.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        quit.AddThemeFontSizeOverride("font_size", 17);
        content.AddChild(quit);
        quit.GrabFocus();
    }
}
