using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    private Action AddCashbook(VBoxContainer parent)
    {
        const int pageSize = 8;
        var card = new PanelContainer { Name = "Cashbook" };
        card.AddThemeStyleboxOverride("panel", BusinessSurface(DeskPaper, 12, 10));
        parent.AddChild(card);
        var content = new VBoxContainer();
        content.AddThemeConstantOverride("separation", 7);
        card.AddChild(content);

        var toolbar = new HBoxContainer();
        content.AddChild(toolbar);
        var title = MkPLabel(Loc.Tr("cashbook.title"), 17, DeskInk);
        title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        toolbar.AddChild(title);
        var filter = new OptionButton { Name = "CashbookFilter" };
        foreach (string key in new[] { "all", "expense", "income" })
            filter.AddItem(Loc.Tr("cashbook.filter." + key));
        StyleBusinessPicker(filter);
        toolbar.AddChild(filter);

        var list = new VBoxContainer { Name = "CashbookRows" };
        list.AddThemeConstantOverride("separation", 3);
        content.AddChild(list);

        var navigation = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        content.AddChild(navigation);
        var newer = MkPButton(Loc.Tr("cashbook.newer"), 88, 28);
        var older = MkPButton(Loc.Tr("cashbook.older"), 88, 28);
        BusinessButtonColors(newer, BusinessFieldFill, DeskInk);
        BusinessButtonColors(older, BusinessFieldFill, DeskInk);
        var counter = MkPLabel("", 12, DeskMuted);
        navigation.AddChild(newer);
        navigation.AddChild(counter);
        navigation.AddChild(older);
        var note = MkPLabel(Loc.TrF("cashbook.note", ResourceManager.CashbookLimit), 12, DeskMuted);
        note.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        content.AddChild(note);

        void AddRow(string day, string reason, string amount, string balance, Color ink, Color background, bool header = false)
        {
            var surface = new PanelContainer();
            surface.AddThemeStyleboxOverride("panel", BusinessSurface(background, 8, 4, 4));
            list.AddChild(surface);
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 8);
            surface.AddChild(row);
            var date = MkPLabel(day, 13, DeskMuted);
            date.CustomMinimumSize = new(72, 0);
            row.AddChild(date);
            var label = MkPLabel(reason, 13, DeskInk);
            label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            if (!header)
            {
                label.MouseFilter = Control.MouseFilterEnum.Pass;
                label.TooltipText = reason;
            }
            row.AddChild(label);
            foreach (var (text, color) in new[] { (amount, ink), (balance, DeskInk) })
            {
                var number = MkPLabel(text, 13, color);
                number.CustomMinimumSize = new(118, 0);
                number.HorizontalAlignment = HorizontalAlignment.Right;
                row.AddChild(number);
            }
        }

        int page = 0;
        int renderedRevision = -1;
        void Render()
        {
            renderedRevision = _res.CashbookRevision;
            var entries = _res.Cashbook.Reverse().Where(entry => filter.Selected switch
            {
                1 => entry.Amount < 0,
                2 => entry.Amount > 0,
                _ => true
            }).ToArray();
            int pageCount = Math.Max(1, (entries.Length + pageSize - 1) / pageSize);
            page = Math.Clamp(page, 0, pageCount - 1);
            navigation.Visible = pageCount > 1;
            newer.Disabled = page == 0;
            older.Disabled = page + 1 == pageCount;
            counter.Text = $"{page + 1} / {pageCount}";

            foreach (var child in list.GetChildren())
            {
                list.RemoveChild(child);
                child.QueueFree();
            }
            if (entries.Length == 0)
            {
                list.AddChild(MkPLabel(Loc.Tr("cashbook.empty"), 14, DeskMuted));
                return;
            }
            AddRow(Loc.Tr("cashbook.day"), Loc.Tr("cashbook.reason"), Loc.Tr("cashbook.amount"), Loc.Tr("cashbook.balance"),
                DeskInk, BusinessFieldFill, header: true);
            int index = 0;
            foreach (var entry in entries.Skip(page * pageSize).Take(pageSize))
            {
                string key = "cashbook.tx." + entry.Category;
                string reason = Loc.Tr(key);
                if (reason == key) reason = Loc.Tr(entry.Amount < 0 ? "cashbook.other_expense" : "cashbook.other_income");
                if (!string.IsNullOrWhiteSpace(entry.Detail)) reason = Loc.TrF("cashbook.detail", reason, entry.Detail);
                AddRow(Loc.TrF("cashbook.day_fmt", entry.Day), reason,
                    $"{(entry.Amount < 0 ? "−" : "+")}¥{Math.Abs(entry.Amount):N0}", $"¥{entry.Balance:N0}",
                    entry.Amount < 0 ? new Color("963e35") : DeskTeal, index++ % 2 == 0 ? new Color("f3f3eb") : DeskPaper);
            }
        }

        filter.ItemSelected += _ => { page = 0; Render(); };
        newer.Pressed += () => { page--; Render(); };
        older.Pressed += () => { page++; Render(); };
        return () => { if (renderedRevision != _res.CashbookRevision) Render(); };
    }
}
