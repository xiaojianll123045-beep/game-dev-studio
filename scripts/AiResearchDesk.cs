using Godot;
using System;
using System.Collections.Generic;

public partial class GameManager
{
    internal void ShowAiResearchDesk() => OpenAiResearchDesk(false);

    private void OpenAiResearchDesk(bool startNewResearch)
    {
        // OpenDeskChild owns the return destination. Keep this same panel while changing tabs.
        var panel = MakePanel(BusinessText("AI 研发工作台", "AI Research Desk"));
        panel.Name = "AiResearchDesk";
        panel.Size = panel.Size.Min(new Vector2(840, 610));
        panel.Position = ((GetViewport().GetVisibleRect().Size - panel.Size) / 2).Round();
        SetupEmpSelectAllKeys(panel, null);
        new AiDeskView(this, panel).Build(startNewResearch);
    }

    private sealed class AiDeskView(GameManager game, DragPanel panel)
    {
        private TechManager Tech => game._techMgr;
        private const int Capsules = 0, Assistants = 1, Research = 2;
        private static readonly Color[] PrizeColors = { new("8cbcec"), new("d4abdf"), DeskMint, new("9cdfe3"), DeskGold };
        private static string T(string zh, string en) => BusinessText(zh, en);
        private static string AssistantName(int i) => i switch { 0 => T("星火", "Spark"), 1 => T("棱镜", "Prism"), _ => T("回声", "Echo") };
        private static string Specialty(int i) => i switch { 0 => T("程序 / 网络", "Programming / Network"), 1 => T("美术 / 音频", "Art / Audio"), _ => "AI" };
        private static string Prize(int i) => i switch {
            3 => T("强化石 ×1", "Enhancement stone ×1"),
            4 => T("升级包 ×1", "Upgrade pack ×1"),
            _ => AssistantName(i) + T($"词元 +{TechManager.AiTokenReward}", Loc.InlineFormat($" tokens +{TechManager.AiTokenReward}"))
        };

        private readonly VBoxContainer[] pages = new VBoxContainer[3];
        private readonly Button[] tabs = new Button[3];
        private readonly int[] scrollPositions = new int[3];
        private readonly Queue<string> draws = new();
        private readonly Dictionary<string, (VBoxContainer body, Label detail, Button action, Label receipt)> rows = new();
        private readonly Button[] select = new Button[3], upgrade = new Button[3];
        private readonly Label[] balances = new Label[3];
        private ScrollContainer scroll;
        private Button power, draw, stone, owned, available;
        private Label account, prize, history, wallet, inventory, researchStatus, discounts, empty, assistantMessage;
        private VBoxContainer list;
        private StyleBoxFlat resultSurface;
        private Tween reveal;
        private int tab, drawCount;
        private bool useStone, firstUnlocks;
        private string lastTechId, researchMessage;
        private bool Active => GodotObject.IsInstanceValid(panel) && !panel.IsQueuedForDeletion() && game.IsTopManagementPanel(panel);

        private static VBoxContainer Stack(Control parent, int gap = 6)
        {
            var box = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            box.AddThemeConstantOverride("separation", gap);
            parent.AddChild(box);
            return box;
        }

        private static VBoxContainer Card(Control parent, Color fill)
        {
            var surface = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            surface.AddThemeStyleboxOverride("panel", BusinessSurface(fill, 12, 10));
            parent.AddChild(surface);
            return Stack(surface);
        }

        private static Label Line(Control parent, string text = "", int size = 15, Color? ink = null)
        {
            var label = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart, MouseFilter = Control.MouseFilterEnum.Ignore };
            Theme.ApplyLabel(label, size, ink ?? DeskInk);
            parent.AddChild(label);
            return label;
        }

        private Button ActionButton(Control parent, string name, string text, Action action, bool choice = false)
        {
            var button = Theme.CreateButton(text, () => { if (Active) action(); });
            button.Name = name;
            button.ToggleMode = choice;
            BusinessButtonColors(button, new Color("dfeae2"), DeskInk);
            if (choice) {
                button.AddThemeStyleboxOverride("pressed", BusinessSurface(DeskTeal, 9, 5));
                button.AddThemeStyleboxOverride("hover_pressed", BusinessSurface(DeskTeal, 9, 5));
                button.AddThemeColorOverride("font_pressed_color", Colors.White);
                button.AddThemeColorOverride("font_hover_pressed_color", Colors.White);
            }
            button.AddThemeStyleboxOverride("disabled", BusinessSurface(new Color("e7e7de"), 9, 5));
            button.AddThemeColorOverride("font_disabled_color", DeskMuted);
            button.CustomMinimumSize = new(0, 32);
            parent.AddChild(button);
            return button;
        }

        internal void Build(bool startNewResearch)
        {
            var nav = new HBoxContainer();
            panel.AddChild(nav);
            nav.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);
            nav.OffsetTop = 47; nav.OffsetLeft = 12; nav.OffsetRight = -12;
            string[] captions = { T("扭蛋", "Capsules"), T("助手", "Assistants"), T("研发", "Research") };
            string[] names = { "CapsuleTab", "AssistantTab", "ResearchTab" };
            for (int i = 0; i < tabs.Length; i++) {
                int index = i;
                tabs[i] = ActionButton(nav, names[i], captions[i], () => ShowTab(index), true);
                tabs[i].SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            }
            scroll = game.AddScroll(panel);
            scroll.Name = "AiDeskScroll";
            scroll.OffsetTop = 86;
            scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
            scroll.FollowFocus = true;
            var sheet = Stack(scroll, 9);
            var status = Card(sheet, new Color("e2e9df"));
            var controls = new HFlowContainer(); status.AddChild(controls);
            power = ActionButton(controls, "AiEnabled", "", () => { Tech.AiEnabled = !Tech.AiEnabled; Refresh(); }, true);
            account = Line(status);
            for (int i = 0; i < pages.Length; i++) pages[i] = Stack(sheet, 9);
            BuildCapsules(); BuildAssistants(); BuildResearch();
            firstUnlocks = startNewResearch;
            ShowTab(startNewResearch ? Research : Capsules);
            var timer = new Timer { WaitTime = .3 }; panel.AddChild(timer);
            timer.Timeout += () => { if (Active) Refresh(); };
            timer.Start();
        }

        private void ShowTab(int next)
        {
            scrollPositions[tab] = scroll.ScrollVertical;
            tab = next;
            string topic = next == Capsules ? "ai_capsules" : next == Assistants ? "ai_assistants" : "research";
            game.RegisterLesson(panel, topic, next == Research ? "tut.window.research" : "page." + topic);
            for (int i = 0; i < pages.Length; i++) {
                pages[i].Visible = i == tab;
                tabs[i].SetPressedNoSignal(i == tab);
            }
            Refresh();
            scroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, scrollPositions[tab]);
        }

        private void BuildCapsules()
        {
            var hero = Card(pages[Capsules], DeskInk);
            resultSurface = (StyleBoxFlat)hero.GetParent<PanelContainer>().GetThemeStylebox("panel");
            Line(hero, T("研发扭蛋", "Research capsule"), 21, DeskPaper);
            prize = Line(hero, T("等待首次抽取", "Ready for your first draw"), 18, DeskMint);
            prize.Name = "CapsuleResult";
            draw = ActionButton(hero, "DrawAiCapsule", T($"抽一次  ·  ¥{TechManager.AiDrawPrice:N0}", Loc.InlineFormat($"Draw one  ·  ¥{TechManager.AiDrawPrice:N0}")), Draw);
            wallet = Line(hero, "", 14, DeskPaper);
            var pool = Card(pages[Capsules], DeskPaper);
            Line(pool, T("奖池概率", "Prize odds"), 18);
            for (int i = 0; i < PrizeColors.Length; i++) {
                var row = new HBoxContainer(); pool.AddChild(row);
                row.AddChild(new ColorRect { Color = PrizeColors[i], CustomMinimumSize = new(5, 0), MouseFilter = Control.MouseFilterEnum.Ignore });
                Line(row, Prize(i)).SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                var odds = new Label { Text = i < 3 ? "32%" : "2%" }; Theme.ApplyLabel(odds, 15, DeskInk); row.AddChild(odds);
            }
            history = Line(pool, "", 14, DeskMuted); history.Name = "CapsuleHistory"; history.Hide();
        }

        private void Draw()
        {
            bool paid = Tech.DrawAiCapsule(out int kind);
            if (!Active) return;
            if (paid) {
                string receipt = $"#{++drawCount}  {Prize(kind)}";
                prize.Text = receipt;
                prize.AddThemeColorOverride("font_color", PrizeColors[kind]);
                draws.Enqueue(receipt); if (draws.Count > 4) draws.Dequeue();
                history.Text = T("最近抽取", "Recent draws") + "\n" + string.Join("\n", draws);
                history.Show();
                // The receipt is final before the highlight starts. A subsequent draw just restarts it.
                reveal?.Kill();
                resultSurface.BgColor = DeskInk.Lerp(PrizeColors[kind], .38f);
                reveal = panel.CreateTween();
                reveal.TweenProperty(resultSurface, "bg_color", DeskInk, .32).SetTrans(Tween.TransitionType.Sine);
            } else {
                prize.Text = T("未能抽取，请检查资金和库存。", "Draw unavailable. Check cash and inventory.");
                prize.AddThemeColorOverride("font_color", DeskGold);
            }
            Refresh();
        }

        private void BuildAssistants()
        {
            var page = pages[Assistants];
            inventory = Line(page);
            Line(page, T("助手专长与科技主技能匹配时，成功率增加 8 个百分点。", "Matching the technology’s primary skill adds 8 percentage points to the success chance."), 14, DeskMuted);
            for (int i = 0; i < select.Length; i++) {
                int index = i;
                var card = Card(page, DeskPaper);
                Line(card, AssistantName(i) + "   ·   " + Specialty(i), 18);
                balances[i] = Line(card);
                var actions = new HFlowContainer(); card.AddChild(actions);
                select[i] = ActionButton(actions, "SelectAi" + i, "", () => { Tech.AiSelected = index; Refresh(); }, true);
                upgrade[i] = ActionButton(actions, "UpgradeAi" + i, T("升级 · 1 个包", "Upgrade · 1 pack"), () => {
                    bool ok = Tech.UpgradeAi(index);
                    assistantMessage.Text = ok ? AssistantName(index) + T($"已升至 {Tech.AiLevel(index)} 级。", Loc.InlineFormat($" reached level {Tech.AiLevel(index)}.")) : T("未能升级。", "Upgrade unavailable.");
                    Refresh();
                });
            }
            assistantMessage = Line(page, "", 14, DeskTeal);
        }

        private void BuildResearch()
        {
            var page = pages[Research];
            var settings = Card(page, DeskPaper);
            researchStatus = Line(settings);
            discounts = Line(settings, "", 14, DeskTeal);
            stone = ActionButton(settings, "UseAiStone", "", () => { useStone = stone.ButtonPressed && Tech.AiStones > 0; Refresh(); }, true);
            Line(settings, T("旧档中的研发进度可抵扣首次尝试的词元费用。已解锁技术每升一级，游戏开发速度增加 0.5%，合计最多 20%。", "Existing research progress lowers the first attempt’s token cost. Each upgrade to an unlocked technology adds 0.5% game development speed, up to 20% total."), 14, DeskMuted);
            var filters = new HFlowContainer(); page.AddChild(filters);
            owned = ActionButton(filters, "UnlockedTech", T("已解锁", "Unlocked"), () => Filter(false), true);
            available = ActionButton(filters, "FirstResearch", T("可首次研发", "New research"), () => Filter(true), true);
            empty = Line(page, "", 14, DeskMuted);
            list = Stack(page);
        }

        private void Filter(bool first)
        {
            firstUnlocks = first;
            Refresh();
        }

        private void Attempt(TechInfo tech)
        {
            var outcome = Tech.AttemptAiResearch(tech.Id, useStone);
            if (!Active) return;
            lastTechId = tech.Id;
            researchMessage = outcome switch {
                AiAttemptResult.Succeeded => T($"研发成功，已达 {Tech.Mastery(tech.Id)} 级。", Loc.InlineFormat($"Research succeeded. Now level {Tech.Mastery(tech.Id)}.")),
                AiAttemptResult.Failed => T("研发失败，等级未变。", "Research failed. Level unchanged."),
                _ => T("未能开始研发，请检查开关和库存。", "Attempt unavailable. Check research settings and inventory.")
            };
            bool moved = firstUnlocks && outcome == AiAttemptResult.Succeeded;
            if (moved) firstUnlocks = false;
            Refresh();
            if (moved) scroll.CallDeferred(ScrollContainer.MethodName.EnsureControlVisible, rows[tech.Id].body);
        }

        private void Refresh()
        {
            bool enabled = Tech.AiEnabled;
            int who = Tech.AiSelected;
            power.SetPressedNoSignal(enabled);
            power.Text = enabled ? T("AI 研发已开启", "AI research on") : T("AI 研发已关闭", "AI research off");
            account.Text = $"{AssistantName(who)}  ·  " + T($"{Tech.AiLevel(who)} 级  ·  {Tech.AiTokens(who):N0} 词元", Loc.InlineFormat($"Level {Tech.AiLevel(who)}  ·  {Tech.AiTokens(who):N0} tokens"));
            if (tab == Capsules) {
                draw.Disabled = game._res.Money < TechManager.AiDrawPrice;
                wallet.Text = T($"公司资金 ¥{game._res.Money:N0}", Loc.InlineFormat($"Company cash ¥{game._res.Money:N0}")) + (draw.Disabled ? T("  ·  资金不足", "  ·  Insufficient funds") : "");
            } else if (tab == Assistants) {
                inventory.Text = T($"升级包 ×{Tech.AiPacks:N0}   ·   强化石 ×{Tech.AiStones:N0}", Loc.InlineFormat($"Upgrade packs ×{Tech.AiPacks:N0}   ·   Enhancement stones ×{Tech.AiStones:N0}"));
                for (int i = 0; i < select.Length; i++) {
                    balances[i].Text = T($"等级 {Tech.AiLevel(i)}/{TechManager.MaxAiLevel}   ·   {Tech.AiTokens(i):N0} 词元", Loc.InlineFormat($"Level {Tech.AiLevel(i)}/{TechManager.MaxAiLevel}   ·   {Tech.AiTokens(i):N0} tokens"));
                    select[i].SetPressedNoSignal(who == i);
                    select[i].Text = who == i ? T("使用中", "Selected") : T("选择", "Select");
                    upgrade[i].Disabled = Tech.AiPacks < 1 || Tech.AiLevel(i) >= TechManager.MaxAiLevel;
                }
            } else RefreshResearch();
        }

        private void RefreshResearch()
        {
            // Keep the chosen odds when the last stone is spent. Switching to an ordinary roll is explicit.
            stone.SetPressedNoSignal(useStone);
            stone.Disabled = Tech.AiStones == 0 && !useStone;
            stone.Text = (useStone ? T("强化石已开启", "Use a stone: on") : T("强化石已关闭", "Use a stone: off")) + T($"  ·  持有 {Tech.AiStones:N0}", Loc.InlineFormat($"  ·  {Tech.AiStones:N0} owned"));
            discounts.Visible = Tech.AiDiscount > 0;
            if (discounts.Visible) discounts.Text = T($"研发卡已就绪：下次费用已减 {Tech.AiDiscount}%。", Loc.InlineFormat($"Research card ready. Next cost includes a {Tech.AiDiscount}% discount."));
            researchStatus.Text = T($"研发加成  ·  游戏开发速度 +{Tech.MasterySpeedBonus * 100:0.#}%", Loc.InlineFormat($"Research bonus  ·  Game development speed +{Tech.MasterySpeedBonus * 100:0.#}%"));
            owned.SetPressedNoSignal(!firstUnlocks); available.SetPressedNoSignal(firstUnlocks);
            int shown = 0;
            foreach (var tech in TechTreeData.AllTech.Values) {
                int level = Tech.Mastery(tech.Id);
                bool show = firstUnlocks ? level == 0 && TechTreeData.PrerequisiteMet(tech.Prerequisite, Tech.ResearchedTech) : level > 0;
                if (!rows.TryGetValue(tech.Id, out var row)) {
                    if (!show) continue;
                    var body = Card(list, DeskPaper);
                    Line(body, tech.Name + "   ·   " + tech.PrimarySkill.Name(), 17);
                    var detail = Line(body);
                    var action = ActionButton(body, "Attempt_" + tech.Id, "", () => Attempt(tech));
                    var receipt = Line(body, "", 14, DeskTeal);
                    row = (body, detail, action, receipt); rows.Add(tech.Id, row);
                }
                row.body.GetParent<Control>().Visible = show;
                if (!show) continue;
                shown++;
                bool max = level >= TechManager.MaxMastery;
                int cost = Tech.ResearchCost(tech.Id);
                row.detail.Text = max ? T($"{level} 级 · 已满级", Loc.InlineFormat($"Level {level} · Mastered")) :
                    T($"{level} → {level + 1} 级   ·   {cost} 词元   ·   成功率 {Tech.ResearchChance(tech.Id, useStone)}%", Loc.InlineFormat($"Level {level} → {level + 1}   ·   {cost} tokens   ·   {Tech.ResearchChance(tech.Id, useStone)}% success"));
                row.action.Visible = !max;
                row.action.Disabled = !Tech.CanAiResearch(tech.Id, useStone);
                if (!Tech.AiEnabled) row.action.Text = T("AI 研发已关闭", "AI research is off");
                else if (useStone && Tech.AiStones == 0) row.action.Text = T("强化石已用尽", "Out of enhancement stones");
                else if (Tech.AiTokens(Tech.AiSelected) < cost) row.action.Text = T("所选助手词元不足", "Not enough assistant tokens");
                else row.action.Text = level == 0 ? T("首次研发", "Research") : T("升级技术", "Upgrade technology");
                row.receipt.Visible = lastTechId == tech.Id;
                if (row.receipt.Visible) row.receipt.Text = researchMessage;
            }
            empty.Visible = shown == 0;
            if (empty.Visible) empty.Text = firstUnlocks ? T("暂无满足前置条件的新技术。", "No new technologies meet the prerequisites.") : T("尚未解锁技术。可在“可首次研发”中开始。", "No technologies unlocked yet. Choose New research to start.");
        }
    }
}
