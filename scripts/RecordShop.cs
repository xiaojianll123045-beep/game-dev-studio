using Godot;
using System;

public partial class GameManager
{
    internal void ShowRecordShop()
    {
        var panel = MakePanel(BusinessText("唱片店", "Record shop"));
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
        var headline = BusinessLabel(body, "唱片收藏", "The record collection");
        headline.AddThemeFontSizeOverride("font_size", 24);
        var account = BusinessLabel(body, "", "");
        BusinessLabel(body, "每轮 ¥10,000,000。你先抽一张，AI 对手随后抽一张。两首各有 50% 概率，可重复。抽到新曲就能在主菜单换歌。", "¥10,000,000 per round. Pick a record, then your AI rival picks one. Each of the two records has a 50% chance. Duplicates are possible. Every new record unlocks its menu theme.");
        var receiptSurface = new PanelContainer();
        receiptSurface.AddThemeStyleboxOverride("panel", BusinessSurface(DeskInk, 10, 10));
        body.AddChild(receiptSurface);
        var results = new VBoxContainer(); receiptSurface.AddChild(results);
        var player = BusinessLabel(results, "等待你抽取唱片", "Ready for your pick");
        var rival = BusinessLabel(results, "AI 对手等待中", "AI rival on standby");
        player.AddThemeColorOverride("font_color", DeskPaper);
        rival.AddThemeColorOverride("font_color", DeskMint);
        bool confirm = false, revealing = false;
        Button buy = null, cancel = null;
        Label ticket = null;
        var library = new Label[RecordCollection.TrackIds.Length];
        bool Active() => GodotObject.IsInstanceValid(panel) && !panel.IsQueuedForDeletion() && IsTopManagementPanel(panel);
        string Receipt(string id, bool fresh) => RecordCollection.Title(id) + (fresh ? BusinessText(" · 新唱片", " · New") : BusinessText(" · 重复", " · Duplicate"));
        void Refresh() {
            account.Text = BusinessText($"公司资金 ¥{_res.Money:N0}    ·    唱片 {RecordCollection.Count}/{RecordCollection.TrackIds.Length}    ·    对手 {_rivalRecords.Count}/{RecordCollection.TrackIds.Length}", Loc.InlineFormat($"Company ¥{_res.Money:N0}    ·    Collection {RecordCollection.Count}/{RecordCollection.TrackIds.Length}    ·    Rival {_rivalRecords.Count}/{RecordCollection.TrackIds.Length}"));
            buy.Text = confirm ? BusinessText("确认支付 ¥10,000,000", "Confirm payment of ¥10,000,000") : BusinessText("抽唱片 · ¥10,000,000", "Draw a record · ¥10,000,000");
            buy.Disabled = _res.Money < RecordDrawPrice || revealing;
            cancel.Visible = confirm;
            ticket.Visible = RecordCollection.Complete;
            for (int i = 0; i < library.Length; i++) {
                string id = RecordCollection.TrackIds[i];
                library[i].Text = $"{(RecordCollection.Owns(id) ? "●" : "○")}  {RecordCollection.Title(id)}";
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
                if (round.EndingUnlocked) player.Text += BusinessText("\n唱片已集齐。你的旅行车票到了！", "\nCollection complete. Your train ticket has arrived!");
                Refresh(); timer.QueueFree();
            };
            timer.Start();
        }
        buy = BusinessButton(body, "抽唱片", "Draw a record", Buy); buy.Name = "DrawRecord";
        cancel = BusinessButton(body, "取消", "Cancel", () => { confirm = false; Refresh(); }); cancel.Name = "CancelRecord";

        // Rows remain reachable by the same scroll container on short viewports.
        var shelf = new VBoxContainer(); body.AddChild(shelf);
        for (int i = 0; i < library.Length; i++) library[i] = BusinessLabel(shelf, "", "");
        ticket = BusinessLabel(body, "旅行结局已解锁，回到主菜单的「结局图鉴」即可观看。", "The holiday film is unlocked. Watch it in the Ending album on the main menu.");
        ticket.Name = "TravelTicket";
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
