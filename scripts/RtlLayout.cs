using Godot;

/// <summary>
/// 将手动定位的控件坐标解释为逻辑的左到右坐标。
/// 容器类控件继续由 Godot 的布局方向负责排列。
/// </summary>
internal static class RtlLayout
{
    internal static float LogicalX(Control parent, float x, float width)
        => parent != null && parent.IsLayoutRtl() ? parent.Size.X - x - width : x;

    internal static void Place(Control parent, Control child, float x, float y, float width, float height)
    {
        child.Size = new Vector2(Mathf.Round(width), Mathf.Round(height));
        child.Position = new Vector2(Mathf.Round(LogicalX(parent, x, child.Size.X)), Mathf.Round(y));
        child.SetMeta("rtl_layout_applied", true);
    }

    internal static void Position(Control parent, Control child, Vector2 logicalPosition)
    {
        child.Position = new Vector2(
            Mathf.Round(LogicalX(parent, logicalPosition.X, child.Size.X)),
            Mathf.Round(logicalPosition.Y));
        child.SetMeta("rtl_layout_applied", true);
    }

    internal static Vector2 ClampPosition(Vector2 position, Vector2 size, Vector2 viewport, float margin)
    {
        Vector2 max = (viewport - size - new Vector2(margin, margin)).Max(new Vector2(margin, margin));
        return position.Clamp(new Vector2(margin, margin), max);
    }

    internal static void MirrorDirectChildren(Control parent)
    {
        if (parent == null || !parent.IsLayoutRtl()) return;
        foreach (Node node in parent.GetChildren())
        {
            if (node is not Control child || child.HasMeta("rtl_layout_applied")) continue;
            if (child is Container || child.AnchorLeft != 0 || child.AnchorRight != 0) continue;
            if (child.Size.X <= 0) continue;
            child.Position = new Vector2(Mathf.Round(parent.Size.X - child.Position.X - child.Size.X), child.Position.Y);
            child.SetMeta("rtl_layout_applied", true);
        }
    }
}
