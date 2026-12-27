using System;
using Godot;

// The host renders validated descriptors as plain, non-interactive UI; mods never supply controls or markup.
internal static class StudioVisualPresentation
{
    internal static VBoxContainer Mount(Control parent, string surface)
    {
        var slot = WorkspaceUi.Stack(UiTheme.Metric("gap_tight"));
        slot.Name = "Visual_" + surface;
        slot.MouseFilter = Control.MouseFilterEnum.Ignore;
        slot.Hide();
        parent.AddChild(slot);
        Observe(slot, () =>
        {
            Clear(slot);
            foreach (var entry in ModVisualRegistry.Presentations(surface))
            {
                var descriptor = entry.Descriptor;
                string kind = ModVisualRegistry.Str(descriptor, "kind");
                string title = ModVisualRegistry.Text(entry.Owner, ModVisualRegistry.Str(descriptor, "label_key"));
                string detailKey = ModVisualRegistry.Str(descriptor, "sublabel_key");
                string detail = detailKey.Length == 0 ? "" : ModVisualRegistry.Text(entry.Owner, detailKey);
                if (string.IsNullOrWhiteSpace(title)) continue;

                bool badge = kind == "badge";
                var color = ModVisualRegistry.Value(descriptor, "accent_color");
                Color accent = color.VariantType == Variant.Type.Color ? color.AsColor() : WorkspaceUi.Accent;
                accent.A = 1;
                var panel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
                panel.SetMeta("presentation_id", entry.Id);
                var style = global::Theme.Panel(WorkspaceUi.Paper, accent, badge ? 10 : 4, 1);
                if (slot.IsLayoutRtl()) style.BorderWidthRight = 4;
                else style.BorderWidthLeft = 4;
                style.ContentMarginLeft = style.ContentMarginRight = 10;
                style.ContentMarginTop = style.ContentMarginBottom = badge ? 4 : 8;
                panel.AddThemeStyleboxOverride("panel", style);
                var text = WorkspaceUi.Stack(2);
                text.MouseFilter = Control.MouseFilterEnum.Ignore;
                text.AddChild(PlainLabel(title, badge ? 13 : 15, WorkspaceUi.Ink));
                if (!string.IsNullOrWhiteSpace(detail)) text.AddChild(PlainLabel(detail, 12, WorkspaceUi.Muted));
                panel.AddChild(text);
                slot.AddChild(panel);
            }
            slot.Visible = slot.GetChildCount() > 0;
        });
        return slot;
    }

    private static Label PlainLabel(string text, int size, Color color)
    {
        var label = WorkspaceUi.Text(text, size, color);
        label.MouseFilter = Control.MouseFilterEnum.Ignore;
        label.AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled;
        return label;
    }

    internal static void Clear(Container parent)
    {
        foreach (var child in parent.GetChildren())
        {
            parent.RemoveChild(child);
            child.QueueFree();
        }
    }

    internal static void Observe(Control target, Action refresh)
    {
        int? revision = null;
        bool queued = false;
        void RefreshIfCurrent()
        {
            if (!GodotObject.IsInstanceValid(target) || !target.IsInsideTree() || target.IsQueuedForDeletion() ||
                revision == ModVisualRegistry.Revision) return;
            revision = ModVisualRegistry.Revision;
            refresh();
        }
        void Changed()
        {
            if (queued) return;
            queued = true;
            Callable.From(() =>
            {
                queued = false;
                RefreshIfCurrent();
            }).CallDeferred();
        }
        target.TreeEntered += () =>
        {
            ModVisualRegistry.Changed += Changed;
            Changed(); // A parent may still be entering the tree, so defer adding children.
        };
        target.TreeExiting += () =>
        {
            ModVisualRegistry.Changed -= Changed;
            revision = null;
        };
        if (!target.IsInsideTree()) return;
        ModVisualRegistry.Changed += Changed;
        RefreshIfCurrent();
    }
}
