using Godot;
using System;

public partial class GameManager
{
    internal void ShowRecordShop()
    {
        var panel = MakePanel(StoreFinanceText.RecordShop);
        panel.Name = "RecordShop";
        panel.Size = panel.Size.Min(new Vector2(670, 590));
        panel.Position = ((GetViewport().GetVisibleRect().Size - panel.Size) / 2).Round();
        var scroll = AddScroll(panel);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        scroll.FollowFocus = true;
        var body = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 9);
        scroll.AddChild(body);
        AddWindowGuide(body, "records");
        var headline = BusinessLabel(body, StoreFinanceText.Collection);
        headline.AddThemeFontSizeOverride("font_size", 24);
        var account = BusinessLabel(body, "", "");
        BusinessLabel(body, StoreFinanceText.RecordRules);
        var receiptSurface = new PanelContainer();
        receiptSurface.AddThemeStyleboxOverride("panel", BusinessSurface(DeskInk, 10, 10));
        body.AddChild(receiptSurface);
        var results = new VBoxContainer(); receiptSurface.AddChild(results);
        var player = BusinessLabel(results, StoreFinanceText.Ready);
        var rival = BusinessLabel(results, StoreFinanceText.Waiting);
        player.AddThemeColorOverride("font_color", DeskPaper);
        rival.AddThemeColorOverride("font_color", DeskMint);
        bool confirm = false, revealing = false;
        Button buy = null, cancel = null;
        var library = new Label[RecordCollection.TrackIds.Length];
        bool Active() => GodotObject.IsInstanceValid(panel) && !panel.IsQueuedForDeletion() && IsTopManagementPanel(panel);
        string Receipt(string id, bool fresh) => RecordCollection.Title(id) + (fresh ? BusinessText(" · 新唱片", " · New") : BusinessText(" · 重复", " · Duplicate"));
        void Refresh() {
            account.Text = StoreFinanceText.RecordAccount is string format
                ? string.Format(format, _res.Money, ShopCount, RecordCollection.TrackIds.Length, _rivalRecords.Count, RecordCollection.TrackIds.Length)
                : BusinessText($"公司资金 ¥{_res.Money:N0}    ·    唱片 {ShopCount}/{RecordCollection.TrackIds.Length}    ·    对手 {_rivalRecords.Count}/{RecordCollection.TrackIds.Length}", Loc.InlineFormat($"Company ¥{_res.Money:N0}    ·    Collection {ShopCount}/{RecordCollection.TrackIds.Length}    ·    Rival {_rivalRecords.Count}/{RecordCollection.TrackIds.Length}"));
            buy.Text = confirm ? BusinessText("确认支付 ¥10,000,000", "Confirm payment of ¥10,000,000") : StoreFinanceText.DrawRecord;
            buy.Disabled = _res.Money < RecordDrawPrice || revealing;
            cancel.Visible = confirm;
            for (int i = 0; i < library.Length; i++) {
                string id = RecordCollection.TrackIds[i];
                library[i].Text = $"{(ShopOwns(id) ? "●" : "○")}  {RecordCollection.Title(id)}";
            }
        }
        void Buy() {
            if (!Active() || revealing || _res.Money < RecordDrawPrice) return;
            if (!confirm) { confirm = true; Refresh(); return; }
            confirm = false;
            if (!TryDrawRecords(out var round)) { Refresh(); return; }
            revealing = true;
            player.Text = BusinessText("你抽到了  ", "Your pick  ") + Receipt(round.Player, round.PlayerNew);
            rival.Text = BusinessText("AI 对手正在翻唱片……", "Your AI rival is flipping through the crate…");
            Refresh();
            var timer = new Timer { OneShot = true, WaitTime = .65 }; panel.AddChild(timer);
            timer.Timeout += () => {
                revealing = false;
                rival.Text = BusinessText("AI 抽到了  ", "AI rival picked  ") + Receipt(round.Rival, round.RivalNew);
                Refresh(); timer.QueueFree();
            };
            timer.Start();
        }
        buy = BusinessButton(body, "抽唱片", "Draw a record", Buy); buy.Name = "DrawRecord";
        cancel = BusinessButton(body, Loc.Tr("ui.cancel"), () => { confirm = false; Refresh(); }); cancel.Name = "CancelRecord";

        // Rows remain reachable by the same scroll container on short viewports.
        var shelf = new VBoxContainer(); body.AddChild(shelf);
        for (int i = 0; i < library.Length; i++) library[i] = BusinessLabel(shelf, "", "");
        long displayedCash = (long)_res.Money;
        var walletTimer = new Timer { WaitTime = .4 }; panel.AddChild(walletTimer);
        walletTimer.Timeout += () => {
            long cash = (long)_res.Money;
            if (cash == displayedCash || !Active()) return;
            displayedCash = cash;
            if (_res.Money < RecordDrawPrice) confirm = false;
            Refresh();
        };
        walletTimer.Start();
        Refresh();
    }
}
