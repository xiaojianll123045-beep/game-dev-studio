using System;
using System.Linq;
using Godot;

public partial class EndingGalleryMenu : Panel
{
    internal void Fit(Vector2 available) => Size = new(Mathf.Min(760, available.X - 48), Mathf.Min(610, available.Y - 48));

    internal void Build()
    {
        SetMeta("menu_dismissible", true);
        AddThemeStyleboxOverride("panel", StudioMenuHome.Box(StudioMenuHome.Paper, StudioMenuHome.Ink, 2));
        var column = new VBoxContainer();
        AddChild(column);
        column.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        column.OffsetLeft = 24; column.OffsetRight = -24;
        column.OffsetTop = 20; column.OffsetBottom = -20;
        column.AddThemeConstantOverride("separation", 10);

        var heading = new HBoxContainer();
        column.AddChild(heading);
        var title = RecordAlbumMenu.LabelFor(Loc.Tr("ending.album"), 30, StudioMenuHome.Ink);
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        heading.AddChild(title);
        var endings = VictoryManager.DisplayedEndings.ToArray();
        var unlocked = endings.Count(ending => EndingAlbum.Available(ending.Id));
        heading.AddChild(RecordAlbumMenu.LabelFor(Loc.TrF("ending.unlocked_count", unlocked, endings.Length), 17, StudioMenuHome.Teal));
        var hint = RecordAlbumMenu.LabelFor(Loc.Tr("ending.album_hint"), 16, StudioMenuHome.Ink);
        hint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        column.AddChild(hint);

        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, FollowFocus = true,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        column.AddChild(scroll);
        var rows = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        rows.AddThemeConstantOverride("separation", 6);
        scroll.AddChild(rows);
        AddCards(rows, ending => EndingAlbum.Available(ending.Id), watch: ending => ending.Id == VictoryManager.Travel
            ? TravelEnding.Show(this) : EndingScreening.TryShow(this, ending, EndingAlbum.Detail(ending.Id)));
        var back = MenuManager.SheetButton(Loc.Tr("menu.close"), false, QueueFree);
        back.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        column.AddChild(back);
    }

    internal static void AddCards(VBoxContainer list, Func<EndingDefinition, bool> available,
        Func<string, string> progress = null, Func<EndingDefinition, bool> watch = null)
    {
        foreach (var ending in VictoryManager.DisplayedEndings)
        {
            bool ready = available(ending);
            bool hidden = ending.Hidden && !ready;
            var card = new PanelContainer();
            var style = StudioMenuHome.Box(new Color("f9f6ed"), StudioMenuHome.Line);
            style.ContentMarginLeft = style.ContentMarginRight = 12;
            style.ContentMarginTop = style.ContentMarginBottom = 8;
            card.AddThemeStyleboxOverride("panel", style);
            list.AddChild(card);
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 12);
            card.AddChild(row);
            var description = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            row.AddChild(description);
            AddText(hidden ? Loc.Tr("ending.secret") : ending.Title, 18, StudioMenuHome.Ink);
            AddText(hidden ? Loc.Tr("ending.secret_hint") : ending.Description, 14, StudioMenuHome.Ink);

            if (watch == null)
            {
                string state = ready ? Loc.Tr("ending.routes_ready") : progress?.Invoke(ending.Id);
                if (!string.IsNullOrEmpty(state)) AddText(state, 13, StudioMenuHome.Teal);
                continue;
            }

            string ButtonText() => Loc.Tr(!ready ? "ending.locked" : EndingAlbum.Viewed(ending.Id) ? "ending.replay" : "ending.watch");
            Button button = null;
            button = MenuManager.SheetButton(ButtonText(), ready, () => { if (watch(ending)) button.Text = ButtonText(); });
            button.Name = ending.Id;
            button.Disabled = !ready;
            button.CustomMinimumSize = new(112, 38);
            button.SizeFlagsVertical = SizeFlags.ShrinkCenter;
            row.AddChild(button);

            void AddText(string text, int size, Color color)
            {
                var label = RecordAlbumMenu.LabelFor(text, size, color);
                label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                description.AddChild(label);
            }
        }
    }
}
