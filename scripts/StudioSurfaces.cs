using Godot;

internal static class StudioSurfaces
{
    internal static Color Pine => UiTheme.Color("ink");
    internal static Color Mint => UiTheme.Color("well");
    internal static Color Ochre => UiTheme.Color("accent");
    internal static Color Ivory => UiTheme.Color("on_accent");
    internal static Color Ink => UiTheme.Color("ink");

    internal static VBoxContainer Section(Container parent, Color fill, int inset, Color? border=null)
    {
        var panel=new PanelContainer {SizeFlagsHorizontal=Control.SizeFlags.ExpandFill, MouseFilter=Control.MouseFilterEnum.Pass};
        var style = Theme.Panel(fill, border ?? UiTheme.Color("rule"), UiTheme.Metric("radius_control"), UiTheme.Metric("hairline"));
        style.ContentMarginLeft = style.ContentMarginRight = inset;
        style.ContentMarginTop = style.ContentMarginBottom = inset * .75f;
        panel.AddThemeStyleboxOverride("panel",style);parent.AddChild(panel);
        var body=WorkspaceUi.Stack(UiTheme.Metric("section_gap"));panel.AddChild(body);return body;
    }
    internal static void Rule(Container body,Color color)
    {
        body.AddChild(new ColorRect{Color=color,CustomMinimumSize=new(0,UiTheme.Metric("divider")),MouseFilter=Control.MouseFilterEnum.Ignore});
    }
    internal static StyleBoxFlat ButtonSurface(Color fill, Color line)
    {
        var style=Theme.Panel(fill,line,UiTheme.Metric("radius_control"),UiTheme.Metric("hairline"));
        style.ContentMarginLeft=style.ContentMarginRight=UiTheme.Metric("pad_x");style.ContentMarginTop=style.ContentMarginBottom=UiTheme.Metric("pad_y");
        return style;
    }
    internal static void ButtonSkin(Button button,bool strong=false,bool onDark=false)
    {
        UiTheme.Button(button, strong ? "UiPrimaryButton" : onDark ? "UiDarkButton" : button is OptionButton ? "OptionButton" : "Button");
        button.AddThemeFontSizeOverride("font_size", UiTheme.Size("action"));
    }
}

// A scalable factory-roof mark identifies the studio and the campus tools at both desktop densities.
internal partial class StudioBuildingMark : Control
{
    public StudioBuildingMark(){CustomMinimumSize=Vector2.One*UiTheme.Metric("mark_size");MouseFilter=MouseFilterEnum.Ignore;SizeFlagsVertical=SizeFlags.ShrinkCenter;}
    public override void _Draw()
    {
        float scale=Mathf.Min(Size.X,Size.Y)/48;DrawSetTransform((Size-Vector2.One*48*scale)/2,0,Vector2.One*scale);
        DrawStyleBox(global::Theme.Panel(UiTheme.Color("well"),UiTheme.Color("rule"),UiTheme.Metric("section_radius"),UiTheme.Metric("hairline")),new Rect2(0,0,48,48));
        Color shell=StudioSurfaces.Ochre,edge=UiTheme.Color("ink");
        Vector2[] side=[new(9,24),new(22,17),new(22,30),new(9,37)];DrawColoredPolygon(side,UiTheme.Color("subdued"));
        Vector2[] front=[new(9,24),new(17,19),new(24,23),new(32,18),new(39,22),new(39,32),new(24,40),new(9,32)];DrawColoredPolygon(front,shell);
        DrawPolyline([new(9,24),new(17,19),new(24,23),new(32,18),new(39,22)],edge,UiTheme.Metric("desk_mark_stroke"),true);
        DrawColoredPolygon([new(24,30),new(39,22),new(39,32),new(24,40)],UiTheme.Color("primary_hover"));
        for(int j=0;j<3;j++)DrawLine(new(12+j*4,27+j*2),new(12+j*4,30+j*2),StudioSurfaces.Ivory,UiTheme.Metric("desk_mark_stroke"),true);
        DrawLine(new(34,17),new(34,10),edge,2.3f,true);
    }
}
