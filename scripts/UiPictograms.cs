using System;
using System.Text;
using Godot;

// Presentation only. Controls redraw when their captions change, including same-width substitutions.
internal static class UiPictograms
{
    private const string Bound = "ui_pictograms_bound";
    private const string OwnIcon = "ui_pictogram_texture";

    internal static void Attach(Node node)
    {
        if (node is LineEdit or TextEdit || node.HasMeta(Bound)) return;
        if (node is PopupMenu menu)
        {
            menu.SetMeta(Bound, true);
            menu.AboutToPopup += () => CleanMenu(menu);
            CleanMenu(menu);
            return;
        }
        if (node is Window window)
        {
            window.SetMeta(Bound, true);
            void Title() { string raw = window.Title, clean = Clean(raw); if (raw != clean) window.Title = clean; }
            window.AboutToPopup += Title;
            Title();
            return;
        }
        if (node is not Control c) return;
        if (c is not (Label or Button or RichTextLabel or ItemList or LinkButton))
        {
            CleanTip(c);
            return;
        }
        c.SetMeta(Bound, true);
        Refresh(c);
        // Draw can run after Godot shaped the original text. Invalidate once after that draw.
        c.Draw += () =>
        {
            if (Refresh(c)) c.CallDeferred(CanvasItem.MethodName.QueueRedraw);
        };
    }

    private static void CleanTip(Control c)
    {
        string raw = c.TooltipText, clean = Clean(raw);
        if (raw != clean) c.TooltipText = clean;
    }

    private static void CleanMenu(PopupMenu menu)
    {
        for (int i = 0; i < menu.ItemCount; i++)
        {
            string original = menu.GetItemText(i);
            string caption = Clean(original);
            if (original == caption) continue;
            if (caption.Length == 0 && menu.GetItemIcon(i) == null)
                menu.SetItemIcon(i, UiIcons.Get(Icon(original), UiTheme.Color("ink")));
            menu.SetItemText(i, caption);
        }
    }

    private static bool Refresh(Control c)
    {
        CleanTip(c);
        if (c is ItemList list)
        {
            bool changed = false;
            for (int i = 0; i < list.ItemCount; i++)
            {
                string item = list.GetItemText(i), text = Clean(item);
                if (item == text) continue;
                if (text.Length == 0 && list.GetItemIcon(i) == null)
                    list.SetItemIcon(i, UiIcons.Get(Icon(item), UiTheme.Color("ink")));
                list.SetItemText(i, text);
                changed = true;
            }
            return changed;
        }
        if (c is OptionButton option) CleanMenu(option.GetPopup());
        string raw = c switch
        {
            Label l => l.Text, Button b => b.Text, RichTextLabel r => r.Text, LinkButton link => link.Text, _ => ""
        };
        if (string.IsNullOrEmpty(raw)) return false;
        string clean = Clean(raw);
        if (c is Button && (raw.Trim() is ("➕" or "➖" or "✖") ||
            (raw != clean && clean.Trim() is ("✓" or "×" or "!" or "?")))) clean = "";
        if (c is Button action && action.HasMeta(OwnIcon))
        {
            if (action.Icon == action.GetMeta(OwnIcon).AsGodotObject()) action.Icon = null;
            action.RemoveMeta(OwnIcon);
        }
        if (raw == clean) return false;
        switch (c)
        {
            case Label label: label.Text = clean; break;
            case RichTextLabel rich: rich.Text = clean; break;
            case LinkButton link: link.Text = clean; break;
            case Button button when clean.Length == 0 && button.Icon == null:
                UiIcons.ForButton(button, Icon(raw));
                button.SetMeta(OwnIcon, button.Icon);
                break;
            case Button button: button.Text = clean; break;
        }
        return true;
    }

    private static string Icon(string raw) => (Rune.TryGetRuneAt(raw.TrimStart(), 0, out var r) ? r.Value : 0) switch
    {
        0x2600 or 0x1F31E => "sun",
        0x263E or 0x1F319 or 0x1F31B => "moon",
        0x1F30D or 0x1F30E or 0x1F30F or 0x1F310 => "globe",
        0x1F501 or 0x1F504 or 0x1F503 or 0x267B => "refresh",
        0x1F4A1 or 0x1F9E0 => "idea",
        0x1F3C6 or 0x1F3C5 or 0x1F947 or 0x1F451 => "award",
        0x2615 => "coffee",
        0x1F509 or 0x1F50A or 0x1F508 or 0x1F3B5 or 0x1F3B6 => "sound",
        0x1F507 => "mute",
        0x26A0 or 0x1F6A8 or 0x2757 or 0x203C or 0x2753 => "alert",
        0x23F8 => "pause",
        0x25B6 or 0x23EF => "play",
        0x23F9 => "stop",
        0x23ED or 0x23E9 => "next",
        0x23EE or 0x23EA or 0x25C0 => "back",
        0x2605 or 0x2B50 or 0x1F31F or 0x2728 or 0x1F48E => "star",
        0x1F4C5 or 0x1F5D3 or 0x1F4C6 => "calendar",
        0x2709 or 0x1F4E7 or 0x1F4E9 or 0x1F4E8 => "mail",
        0x2696 => "scale",
        0x1F513 => "unlocked",
        0x2699 => "gear",
        0x1F680 => "rocket",
        0x2764 or 0x2665 => "heart",
        0x1F4CC or 0x1F4CD => "pin",
        0x1F514 or 0x1F4E2 or 0x1F4E3 => "bell",
        0x270F or 0x270D or 0x1F4DD => "edit",
        0x231A or 0x23F1 or 0x23F3 or 0x1F552 => "clock",
        0x1F441 or 0x1F440 => "eye",
        0x274C or 0x274E or 0x2716 => "close",
        0x2795 => "plus",
        0x2796 => "minus",
        0x1F527 or 0x1F6E0 or 0x1F528 or 0x2692 => "tools",
        0x1F9EA or 0x1F52C => "research",
        0x2611 or 0x2705 or 0x2714 => "checked",
        0x1F3E6 or 0x1F3DB or 0x1F4B0 or 0x1F4B5 or 0x1F4B3 => "bank",
        0x1F3E0 or 0x1F3E1 => "home",
        0x1F3AE or 0x1F579 => "game",
        0x1F4CA or 0x1F4C8 or 0x1F4C9 => "market",
        0x1F4C1 or 0x1F4C2 or 0x1F5C2 => "folder",
        0x1F4C4 or 0x1F4CB or 0x1F4C3 or 0x1F4DC or 0x1F4F0 => "text",
        0x1F3E2 or 0x1F3EC => "office",
        0x1F465 or 0x1F464 or 0x1F9D1 or 0x1F91D => "people",
        0x1F4DA or 0x1F4D6 => "library",
        0x1F5D1 => "trash",
        0x1F4BE => "disk",
        0x1F4AC or 0x1F5E8 => "social",
        0x1F4BB or 0x1F5A5 => "pc",
        0x1F512 => "locked",
        0x1F50D or 0x1F50E => "search",
        0x2B06 or 0x23EB => "up",
        0x2B07 or 0x23EC => "down",
        _ => "project"
    };

    // Keep mathematical operators, plain arrows, CJK extensions and script-specific joiners.
    private static bool Picture(int n) => n is
        0x2139 or 0x231A or 0x231B or 0x2328 or 0x23CF or >= 0x23E9 and <= 0x23F3 or
        >= 0x23F8 and <= 0x23FA or 0x25B6 or 0x25C0 or >= 0x2600 and <= 0x2605 or
        0x260E or 0x2611 or >= 0x2614 and <= 0x2615 or 0x2618 or 0x261D or 0x2620 or
        0x2622 or 0x2623 or 0x2626 or 0x262A or 0x262E or 0x262F or >= 0x2638 and <= 0x263A or
        0x263E or 0x2640 or 0x2642 or >= 0x2648 and <= 0x2653 or 0x265F or 0x2660 or 0x2663 or
        0x2665 or 0x2666 or 0x2668 or 0x267B or 0x267F or >= 0x2692 and <= 0x2697 or 0x2699 or
        0x269B or 0x269C or 0x26A0 or 0x26A1 or 0x26A7 or 0x26AA or 0x26AB or 0x26B0 or 0x26B1 or
        0x26BD or 0x26BE or 0x26C4 or 0x26C5 or 0x26C8 or 0x26CE or 0x26CF or 0x26D1 or 0x26D3 or
        0x26D4 or 0x26E9 or 0x26EA or >= 0x26F0 and <= 0x26F5 or >= 0x26F7 and <= 0x26FA or 0x26FD or
        0x2702 or 0x2705 or >= 0x2708 and <= 0x270D or 0x270F or 0x2712 or 0x2714 or
        0x271D or 0x2721 or 0x2728 or 0x2744 or 0x2747 or 0x274C or 0x274E or >= 0x2753 and <= 0x2757 or
        0x2763 or 0x2764 or 0x27B0 or 0x27BF or >= 0x2B05 and <= 0x2B07 or 0x27A1 or 0x2B50 or 0x2B55 or
        0x1F004 or 0x1F0CF or >= 0x1F170 and <= 0x1F251 or >= 0x1F300 and <= 0x1F6FF or
        >= 0x1F7E0 and <= 0x1F7FF or >= 0x1F900 and <= 0x1FAFF;

    internal static string Clean(string value)
    {
        if (string.IsNullOrEmpty(value)) return value;
        StringBuilder result = null;
        int keep = 0;
        bool removed = false;
        for (int i = 0; i < value.Length; )
        {
            if (value[i] < 0x2000) { removed = false; i++; continue; }
            if (!Rune.TryGetRuneAt(value, i, out var rune)) { i++; continue; }
            int n = rune.Value, next = i + rune.Utf16SequenceLength;
            bool pictogram = Picture(n);
            if (!pictogram && n is not (0xFE0E or 0xFE0F or 0x20E3) &&
                !(removed && n is 0x200D or >= 0xE0020 and <= 0xE007F))
            {
                removed = false;
                i = next;
                continue;
            }
            result ??= new StringBuilder(value.Length);
            result.Append(value, keep, i - keep);
            // A status carrier must not silently lose the success/failure distinction.
            if (n is 0x2705 or 0x2611 or 0x2714) result.Append('✓');
            else if (n is 0x274C or 0x274E) result.Append('×');
            else if (n is 0x26A0 or 0x2757) result.Append('!');
            else if (n is 0x2753 or 0x2754) result.Append('?');
            if (pictogram && (result.Length == 0 || result[^1] is ' ' or '\n' or '\t'))
            {
                int skip = next;
                while (skip < value.Length && value[skip] is '\uFE0F' or '\uFE0E') skip++;
                if (skip < value.Length && value[skip] == ' ') next = skip + 1;
            }
            keep = i = next;
            removed = removed || pictogram;
        }
        if (result == null) return value;
        string clean = result.Append(value, keep, value.Length - keep).ToString();
        return string.IsNullOrWhiteSpace(clean) ? "" : clean;
    }
}
