using Godot;

// Inherited by controls inside the industry window. Explicit styles on a hardware control stay local.
internal static class IndustryWorkspaceTheme
{
    internal static void Apply(Control window)
    {
        if (window.HasMeta("industry_layout_bound")) return;
        window.SetMeta("industry_layout_bound", true);
        // The page is rebuilt in place. Follow newly attached containers in this window only.
        void FitFields(Node child)
        {
            if (child is Container group) group.ChildEnteredTree += FitFields;
            if (child is Button toggle && toggle is CheckButton or CheckBox)
            {
                if (toggle.GetParent() is HFlowContainer && toggle.CustomMinimumSize.X <= 0)
                    toggle.CustomMinimumSize = new(Mathf.Clamp(toggle.GetMinimumSize().X, 50, 264), toggle.CustomMinimumSize.Y);
                toggle.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            }
            if (child is OptionButton { FitToLongestItem: true } picker && picker.GetParent() is HFlowContainer) FitPicker(window, picker);
        }
        window.ChildEnteredTree += FitFields;
    }

    private static void FitPicker(Control window, OptionButton picker)
    {
        var menu = picker.GetPopup();
        var originalMin = picker.CustomMinimumSize;
        var originalMax = picker.CustomMaximumSize;
        float preferred = 0;
        void Fit()
        {
            // Page insets (30), visible scrollbar (12) and card padding (28).
            float inset = 2 * (UiTheme.Metric("window_inset") + UiTheme.Metric("pad_card_x"));
            float available = Mathf.Max(1, window.Size.X - inset - window.GetThemeStylebox("scroll", "VScrollBar").GetMinimumSize().X);
            if (originalMax.X > 0) available = Mathf.Min(available, originalMax.X);
            picker.CustomMaximumSize = new(available, originalMax.Y);
            bool wrap = preferred > available;
            // Keep a stable width for the offers. At the width cap, the native Button
            // measures the height of the selected text, including programmatic changes.
            picker.FitToLongestItem = !wrap;
            picker.CustomMinimumSize = new(wrap ? available : originalMin.X, originalMin.Y);
            picker.AutowrapMode = wrap ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off;
        }
        void Measure()
        {
            var font = picker.GetThemeFont("font");
            int size = picker.GetThemeFontSize("font_size");
            float longest = 0;
            for (int i = 0; i < picker.ItemCount; i++)
                longest = Mathf.Max(longest, font.GetStringSize(picker.GetItemText(i), fontSize: size).X);
            preferred = longest + picker.GetThemeStylebox("normal").GetMinimumSize().X
                + picker.GetThemeIcon("arrow").GetWidth() + picker.GetThemeConstant("h_separation");
            Fit();
        }
        Measure();
        menu.MenuChanged += Measure;
        picker.ThemeChanged += Measure;
        window.Resized += Fit;
        picker.TreeExiting += () => { window.Resized -= Fit; menu.MenuChanged -= Measure; picker.ThemeChanged -= Measure; };
    }

    internal static void FitAction(Button button)
    {
        Node owner = button.GetParent();
        while (owner != null && !owner.HasMeta("industry_layout_bound")) owner = owner.GetParent();
        if (owner == null && !(button.GetParent() is HFlowContainer &&
            button.AutowrapMode != TextServer.AutowrapMode.Off)) return;
        // FlowContainer starts a wrapping Button at its padding-only minimum. Size each chip
        // from the shaped caption, then let genuinely long captions wrap at a usable width.
        if (button.GetParent() is HFlowContainer && button.CustomMinimumSize.X <= 0)
        {
            var width = button.GetThemeFont("font").GetStringSize(button.Text, fontSize: button.GetThemeFontSize("font_size")).X;
            width += button.GetThemeStylebox("normal").GetMinimumSize().X;
            button.CustomMinimumSize = new(Mathf.Clamp(Mathf.Ceil(width), button.GetThemeConstant("min_action_width", "IndustryWorkspace"), 264), button.CustomMinimumSize.Y);
        }
        button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
    }
}
