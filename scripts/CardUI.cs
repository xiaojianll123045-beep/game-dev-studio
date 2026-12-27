using Godot;
using System.Linq;

public static class CardUI
{
    private static GameManager _gm;
    private static CardSystem _cs;
    public static System.Action OnClickSound;
    private static Control _drawer;          // 整个组件（把手+内容一体滑动）
    private static bool _drawerOpen;
    private static Tween _opening;
    private static Control _drawerOpener;
    private static Panel _activeStorePanel;
    private static Panel _targetPopup;
    private static CardDefinition _targetCard;
    private const float HANDLE_W = 48;

    public static void Init(GameManager gm)
    {
        ResetDrawer();
        _gm = gm;
        _cs = gm.CardSys;
    }

    public static void ResetDrawer()
    {
        if (GodotObject.IsInstanceValid(_drawer)) _drawer.QueueFree();
        _drawer = null;
        _opening = null;
        _drawerOpener = null;
        _drawerOpen = false;
        CloseTargetPopup();
    }

    public static void ShowStore()
    {
        if (_activeStorePanel != null && GodotObject.IsInstanceValid(_activeStorePanel))
            _activeStorePanel.QueueFree();
        var p = _gm.MakePanel(Loc.Tr("card.store_title"));
        RegisterCardGuide(p, "card_store", Loc.Tr("card.store_title"),
            "先看卡牌效果、价格和库存（× 后面的数字），再点带卡名的按钮买入一张。价格可能是资金（¥）、灵感（💡），或两项都有。标出的每项都要够。\n\n" +
            "看到「购买成功」和卡名后，库存减一，售罄的卡会从商店消失。回到工作台点「卡牌」，在抽屉的「卡槽」里查看新买的牌。买入后要到抽屉选项目才能使用。\n\n" +
            "买入时立即扣除标价所需的资源。资金支出可在「收支明细」查到「购买卡牌」。只花灵感时，查看顶栏的「灵感」余额即可。\n\n" +
            $"遇到「无法购买」，先查库存、资金和灵感，再看「卡槽」是否已满（最多 {CardSystem.PaidSlotCount} 张）。用掉一张购买牌可腾出一格。每轮刷新之间最多买一张传说卡。如果售罄或达到传说卡限购，看「下次刷新」还要等几个月。");
        var sc = _gm.AddScroll(p);
        sc.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        sc.FollowFocus = true;
        var vb = WorkspaceUi.Stack();
        sc.AddChild(vb);
        var header = WorkspaceUi.Stack(3);
        header.AddChild(WorkspaceUi.Text(Loc.Tr("card.store_subtitle"), 13));
        var refreshL = WorkspaceUi.Text("", 12, WorkspaceUi.Accent);
        var slotL = WorkspaceUi.Text("", 12, WorkspaceUi.Muted);
        header.AddChild(refreshL);
        header.AddChild(slotL);
        vb.AddChild(header);

        var cards = _cs;
        var stockRows = WorkspaceUi.Stack();
        vb.AddChild(stockRows);
        void UpdateShop(bool inventoryChanged)
        {
            if (!GodotObject.IsInstanceValid(p) || p.IsQueuedForDeletion()) return;
            refreshL.Text = Loc.TrF("card.next_refresh", cards.MonthsUntilShopRefresh);
            slotL.Text = Loc.TrF("card.paid_slots", cards.PaidSlotUsed, CardSystem.PaidSlotCount);
            if (!inventoryChanged) return;
            WorkspaceUi.Clear(stockRows);
            // Shop inventory
            foreach (var card in cards.ShopInventory)
            {
                var offer = WorkspaceUi.Card(stockRows);
                var cardBtn = new Button { Text = $"{card.Icon} {Loc.Tr(card.NameKey)}",
                    AutowrapMode = TextServer.AutowrapMode.WordSmart, TooltipText = Loc.Tr("ui.buy") };
                cardBtn.AddThemeFontSizeOverride("font_size", 13);
                WorkspaceUi.ButtonStyle(cardBtn, primary: true);

                string priceStr = "";
                if (card.PriceMoney > 0) priceStr += $"¥{card.PriceMoney:N0}";
                if (card.PriceInspiration > 0) priceStr += $" {(priceStr.Length > 0 ? "+" : "")}{card.PriceInspiration}💡";
                var terms = new HBoxContainer();
                terms.AddThemeConstantOverride("separation", 10);
                var priceL = WorkspaceUi.Text(priceStr.Trim(), 13, WorkspaceUi.Accent);
                priceL.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                terms.AddChild(priceL);
                terms.AddChild(WorkspaceUi.Text(Loc.TrF("card.stock", card.Stock), 12, WorkspaceUi.Muted));
                string description = CardDescription(card);
                cardBtn.AccessibilityDescription = $"{description} · {priceL.Text}";

                cardBtn.Pressed += () => {
                    if (_cs.BuyFromShop(card)) {
                        _gm.ShowToast(Loc.Tr("card.bought"), Loc.Tr(card.NameKey), new Color(0.3f, 0.8f, 0.3f));
                    } else {
                        string reason = _cs.PaidSlotUsed >= CardSystem.PaidSlotCount ? "card.slots_full" :
                            card.PriceInspiration > 0 && _gm.ResMgr.Inspiration < card.PriceInspiration
                                ? "devpop.inspire_low" : "card.fail_money";
                        _gm.ShowToast(Loc.Tr("card.cant_buy"), Loc.Tr(reason), new Color(0.9f, 0.3f, 0.2f));
                    }
                };

                offer.AddChild(WorkspaceUi.Text(description, 13));
                offer.AddChild(terms);
                offer.AddChild(cardBtn);
            }

            if (cards.ShopInventory.Count == 0)
            {
                var empty = new Label { Text = Loc.Tr("card.shop_empty"), HorizontalAlignment = HorizontalAlignment.Center };
                empty.AddThemeFontSizeOverride("font_size", 14);
                empty.AddThemeColorOverride("font_color", Theme.TextMuted);
                stockRows.AddChild(empty);
            }
        }
        UpdateShop(true);
        cards.ShopUpdated += UpdateShop;
        p.TreeExiting += () => cards.ShopUpdated -= UpdateShop;

        _activeStorePanel = p;
    }

    public static void ToggleDrawer()
    {
        if (_drawerOpen) { CloseDrawer(); return; }
        OpenDrawer();
    }

    public static void OpenDrawer()
    {
        if (_drawerOpen) return;
        if (_drawer != null && GodotObject.IsInstanceValid(_drawer))
        {
            _drawer.Visible = true; _drawerOpen = true; return;
        }

        float us = _gm.UIScale;
        float hw = HANDLE_W * us;
        float cw = 220 * us;
        _drawerOpener = _gm.GetViewport().GuiGetFocusOwner();
        _drawer = new Control();
        _gm.UiLayer.AddChild(_drawer);
        _drawer.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.RightWide);
        _drawer.OffsetLeft = -hw;
        _drawer.OffsetRight = cw;
        _drawer.OffsetTop = 66 * us;
        _drawer.OffsetBottom = -62 * us;

        var handle = new Panel();
        _drawer.AddChild(handle);
        handle.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.LeftWide);
        handle.OffsetRight = hw;
        var hs = new StyleBoxFlat { BgColor = new Color(0.2f, 0.4f, 0.8f, 0.15f), CornerRadiusTopLeft = 6, CornerRadiusBottomLeft = 6, BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthBottom = 1, BorderColor = new Color(0.2f, 0.4f, 0.8f, 0.3f) };
        handle.AddThemeStyleboxOverride("panel", hs);
        var il = new Label { Text = "🃏", AnchorTop = 0.2f, AnchorBottom = 0.2f, OffsetRight = hw, OffsetBottom = 28 * us, HorizontalAlignment = HorizontalAlignment.Center };
        il.AddThemeFontSizeOverride("font_size", (int)(20 * us)); handle.AddChild(il);
        var hl = new Label { Text = Loc.Tr("card.drawer_title"), AutowrapMode = TextServer.AutowrapMode.WordSmart, AnchorTop = 0.2f, AnchorBottom = 0.2f, OffsetTop = 30 * us, OffsetRight = hw, OffsetBottom = 70 * us, HorizontalAlignment = HorizontalAlignment.Center };
        hl.AddThemeFontSizeOverride("font_size", (int)(10 * us)); hl.AddThemeColorOverride("font_color", new Color(0.2f, 0.3f, 0.6f));
        handle.AddChild(hl);
        var hhs = new StyleBoxFlat { BgColor = new Color(0.3f, 0.5f, 0.8f, 0.25f), CornerRadiusTopLeft = 6, CornerRadiusBottomLeft = 6, BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthBottom = 1, BorderColor = new Color(0.3f, 0.5f, 0.8f, 0.5f) };
        handle.MouseEntered += () => handle.AddThemeStyleboxOverride("panel", hhs);
        handle.MouseExited += () => handle.AddThemeStyleboxOverride("panel", hs);
        handle.GuiInput += (ie) => { if (ie is InputEventMouseButton mb && mb.Pressed && mb.ButtonIndex == MouseButton.Left) CloseDrawer(); };
        var content = new Panel();
        _drawer.AddChild(content);
        content.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        content.OffsetLeft = hw;
        content.AddThemeStyleboxOverride("panel", Theme.Panel(new Color(0.97f, 0.96f, 0.94f, 0.95f), new Color(0.2f, 0.4f, 0.8f, 0.25f), 8, 1));
        var layout = WorkspaceUi.Stack(5);
        content.AddChild(layout);
        layout.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        layout.OffsetLeft = layout.OffsetTop = 8;
        layout.OffsetRight = layout.OffsetBottom = -8;

        var header = new HBoxContainer { CustomMinimumSize = new(0, 30) };
        layout.AddChild(header);
        var title = WorkspaceUi.Text(Loc.Tr("card.drawer_title"), 14);
        title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        header.AddChild(title);
        header.AddChild(new Control { CustomMinimumSize = new(34, 0), MouseFilter = Control.MouseFilterEnum.Ignore }); // Tutorial help
        var rows = ScrollRows(layout);
        var freeHand = WorkspaceUi.Stack(4);
        rows.AddChild(freeHand);
        var drawer = _drawer;
        var cards = _cs;
        void RefreshFreeHand()
        {
            if (_drawer != drawer) return;
            bool expired = _targetCard?.IsFreeCard == true && !cards.HasCard(_targetCard);
            var focus = drawer.GetViewport().GuiGetFocusOwner();
            bool focusWasInHand = focus != null && freeHand.IsAncestorOf(focus);
            if (expired) CloseTargetPopup();
            WorkspaceUi.Clear(freeHand);
            freeHand.AddChild(WorkspaceUi.Text(Loc.TrF("card.free_slots", cards.FreeSlots.Count, CardSystem.FreeSlotCount), 11, new Color(0.3f, 0.6f, 0.3f)));
            foreach (var card in cards.FreeSlots) AddCardSlot(freeHand, card);
            if (expired || focusWasInHand)
                freeHand.FindChildren("*", "Button", true, false).OfType<Button>().FirstOrDefault()?.GrabFocus();
        }
        RefreshFreeHand();
        cards.FreeSlotsRefreshed += RefreshFreeHand;
        drawer.TreeExiting += () => cards.FreeSlotsRefreshed -= RefreshFreeHand;
        var paidHand = WorkspaceUi.Stack(4);
        rows.AddChild(paidHand);
        void RefreshPaidHand()
        {
            WorkspaceUi.Clear(paidHand);
            paidHand.AddChild(WorkspaceUi.Text(Loc.TrF("card.paid_slots", cards.PaidSlots.Count, CardSystem.PaidSlotCount), 11, new Color(0.6f, 0.3f, 0.1f)));
            foreach (var card in cards.PaidSlots) AddCardSlot(paidHand, card);
        }
        RefreshPaidHand();
        drawer.SetMeta("refresh_after_use", Callable.From(() =>
        {
            RefreshFreeHand();
            RefreshPaidHand();
            rows.FindChildren("*", "Button", true, false).OfType<Button>().FirstOrDefault()?.GrabFocus();
        }));

        var store = new Button { Text = Loc.Tr("card.open_store"), AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new(0, 30) };
        store.AddThemeFontSizeOverride("font_size", 12);
        store.Pressed += () => { CloseDrawer(); ShowStore(); };
        rows.AddChild(store);
        var close = new Button { Text = Loc.Tr("card.close_drawer"), AutowrapMode = TextServer.AutowrapMode.WordSmart, Flat = true };
        close.AddThemeFontSizeOverride("font_size", 11);
        close.AddThemeColorOverride("font_color", new Color(0.7f, 0.3f, 0.3f));
        close.Pressed += CloseDrawer;
        rows.AddChild(close);
        UiEscape.Bind(_drawer, close);
        RegisterCardGuide(content, "card_drawer", "卡牌抽屉",
            "「免费」和「卡槽」分别显示免费牌和购买牌的持有数量。年初会换掉剩余的免费牌，购买牌继续保留。要买牌，点「打开商店」。\n\n" +
            "先看卡面效果，再点要用的牌。在「使用」窗口点项目名称就会应用。进度牌的目标行会显示使用前后的进度。要退出选目标，点「取消」，牌仍留在抽屉。\n\n" +
            "看到「卡牌已使用！」和「卡名 → 项目名」，表示效果已应用。卡牌随即从抽屉移除，使用时无需再花资金或灵感。\n\n" +
            "提示「没有可用目标」时，先看项目是否已经发售，或正处于「空闲」「立项策划」。进度牌只列出处于「开发」且进度还能增加的项目，单项玩法牌只列出玩法还能变化的项目。加最终得分的牌只可用于本体、续作、重制版、移植版或年度版。");
        rows.FindChildren("*", "Button", true, false).OfType<Button>().First().GrabFocus();

        _opening = _drawer.CreateTween().SetTrans(Tween.TransitionType.Quint).SetEase(Tween.EaseType.Out);
        _opening.TweenProperty(_drawer, "offset_left", -hw - cw, 0.25f);
        _opening.Parallel().TweenProperty(_drawer, "offset_right", 0f, 0.25f);
        _drawerOpen = true;
    }

    private static void RegisterCardGuide(Control host, string id, string title, string simplifiedChineseBody)
    {
        if (Loc.CurrentLangCode == "zh")
            _gm.RegisterPageTutorial(host, id, title, simplifiedChineseBody);
        else
            _gm.RegisterLesson(host, id, "page.cards");
    }

    private static VBoxContainer ScrollRows(VBoxContainer layout)
    {
        var scroll = new CardListScroll { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill, FollowFocus = true };
        layout.AddChild(scroll);
        var rows = WorkspaceUi.Stack(4);
        scroll.AddChild(rows);
        return rows;
    }

    private static void AddCardSlot(Container parent, CardDefinition card)
    {
        var slot = new MarginContainer();
        parent.AddChild(slot);
        var face = new PanelContainer();
        slot.AddChild(face);
        var style = Theme.Panel(new Color(0.95f, 0.94f, 0.90f, 0.9f), RarityColor(card.Rarity, 0.4f), 6, 1);
        style.SetContentMarginAll(4);
        face.AddThemeStyleboxOverride("panel", style);
        var labels = WorkspaceUi.Stack(2);
        face.AddChild(labels);
        string name = Loc.Tr(card.NameKey), description = CardDescription(card);
        labels.AddChild(WorkspaceUi.Text($"{card.Icon} {name}", 12, new Color(0.08f, 0.12f, 0.22f)));
        labels.AddChild(WorkspaceUi.Text(description, 11, WorkspaceUi.Muted));
        // The labels size the card. A flat button over them handles pointer, keyboard and focus.
        var use = new Button { Flat = true, AccessibilityName = name, AccessibilityDescription = description };
        var highlight = Theme.Panel(new Color(0.2f, 0.4f, 0.8f, 0.09f), radius: 6);
        use.AddThemeStyleboxOverride("hover", highlight);
        use.AddThemeStyleboxOverride("pressed", highlight);
        slot.AddChild(use);
        use.Pressed += () => StartCardUsage(card, use);
    }

    private static void StartCardUsage(CardDefinition card, Button slot)
    {
        if (GodotObject.IsInstanceValid(_targetPopup) || !_cs.HasCard(card)) return;
        if (card.EffectType == CardEffectType.Research) return;
        var projects = Services.GameDevManager.Projects;
        float ProgressAfter(GameProject project) => project.Phase == DevPhase.Developing
            ? GameDevManager.PreviewProductionProgress(project, ProgressGain(card)) : project.DevProgress;
        bool CanApplyTo(GameProject project) => !project.IsReleased &&
            project.Phase is not (DevPhase.Idle or DevPhase.ConceptPlanning) && card.EffectType switch
            {
                CardEffectType.Fun => project.PreviewGameplayGain(card.EffectValue) != 0,
                CardEffectType.ProjectProgress => ProgressAfter(project) > project.DevProgress,
                CardEffectType.Score => GameDevManager.IsMarketEdition(project),
                _ => true
            };
        var targets = projects.Where(CanApplyTo).ToArray();
        if (targets.Length == 0)
        {
            _gm.ShowToast(Loc.Tr("card.no_target"), "", new Color(0.9f, 0.6f, 0.2f));
            return;
        }

        // Show target selection popup
        var popup = new Panel { AnchorLeft = 0.25f, AnchorTop = 0.25f, AnchorRight = 0.75f, AnchorBottom = 0.75f };
        popup.AddThemeStyleboxOverride("panel", new StyleBoxFlat {
            BgColor = new Color(0.97f, 0.96f, 0.94f, 0.97f),
            BorderWidthLeft = 2, BorderWidthTop = 2, BorderWidthRight = 2, BorderWidthBottom = 2,
            BorderColor = new Color(0.2f, 0.4f, 0.8f, 0.5f),
            CornerRadiusTopLeft = 8, CornerRadiusTopRight = 8, CornerRadiusBottomLeft = 8, CornerRadiusBottomRight = 8 });
        _targetPopup = popup;
        _targetCard = card;
        _gm.UiLayer.AddChild(popup);

        var layout = WorkspaceUi.Stack(6);
        popup.AddChild(layout);
        layout.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        layout.OffsetLeft = 15;
        layout.OffsetRight = -15;
        layout.OffsetTop = 10;
        layout.OffsetBottom = -10;
        var rows = ScrollRows(layout);
        rows.AddChild(WorkspaceUi.Text(Loc.TrF("card.select_target", Loc.Tr(card.NameKey)), 15));
        rows.AddChild(WorkspaceUi.Text(CardDescription(card), 11, WorkspaceUi.Muted));

        foreach (var p in targets)
        {
            float after = ProgressAfter(p);
            string progress = $"{p.DevProgress * 100:0.#}%";
            if (after > p.DevProgress) progress += $" → {after * 100:0.#}%";
            if (card.EffectType == CardEffectType.Memory)
                progress = p.PerformanceSpec == null ? Loc.Tr(card.DescKey) : $"{p.MemoryGaugeText()}  ·  {card.EffectValue:0.##}%";
            var btn = new Button { Text = $"🎮 {p.Name} ({p.Phase.Name()}) {progress}",
                AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new(0, 28) };
            btn.AddThemeFontSizeOverride("font_size", 12);
            btn.Pressed += () => {
                if (!GodotObject.IsInstanceValid(_targetPopup) || _targetPopup != popup) return;
                if (!projects.Contains(p) || !CanApplyTo(p))
                {
                    _gm.ShowToast(Loc.Tr("card.no_target"), p.Name, new Color(0.9f, 0.6f, 0.2f));
                    Cancel();
                    return;
                }
                if (ApplyCard(card, p)) FinishCardUse();
            };
            rows.AddChild(btn);
        }

        void Cancel()
        {
            CloseTargetPopup();
            slot.GrabFocus();
        }
        var cb = new Button { Text = Loc.Tr("dlg.cancel"), AutowrapMode = TextServer.AutowrapMode.WordSmart, Flat = true };
        cb.AddThemeFontSizeOverride("font_size", 11);
        cb.AddThemeColorOverride("font_color", new Color(0.7f, 0.3f, 0.3f));
        cb.Pressed += Cancel;
        UiEscape.Bind(popup, cb);
        layout.AddChild(cb);
        var first = rows.GetChildren().OfType<Button>().FirstOrDefault(b => !b.Disabled) ?? cb;
        cb.FocusNext = cb.GetPathTo(first);
        first.FocusPrevious = first.GetPathTo(cb);
        first.GrabFocus();
    }

    private static string CardDescription(CardDefinition card)
    {
        if (card.EffectType != CardEffectType.Memory || !_gm.HasIndustryCampaign) return Loc.Tr(card.DescKey);
        return Services.GameDevManager.Projects.Any(p => !p.IsReleased && p.PerformanceSpec == null)
            ? "RAM ↓" : $"RAM ↓ {System.Math.Abs(card.EffectValue):0.##}%";
    }

    private static float ProgressGain(CardDefinition card) => card.EffectType switch
    {
        CardEffectType.ProjectProgress => card.EffectValue / 100f,
        CardEffectType.Legendary => .3f,
        _ => 0f
    };

    private static bool ApplyCard(CardDefinition card, GameProject target)
    {
        if (card.EffectType == CardEffectType.Research || !_cs.TryDiscardCard(card)) return false;
        float v = card.EffectValue;
        switch (card.EffectType)
        {
            case CardEffectType.ProjectProgress:
                Services.GameDevManager.CreditProductionProgress(target, ProgressGain(card)); break;
            case CardEffectType.Fun: target.AdjustGameplay(v); break;
            case CardEffectType.Graphics: target.GraphicsScore += v; break;
            case CardEffectType.Audio: target.AudioScore += v; break;
            case CardEffectType.Story: target.StoryScore += v; break;
            case CardEffectType.Stability: target.StabilityScore += v; break;
            case CardEffectType.AllAttributes:
                target.AdjustGameplay(v); target.GraphicsScore += v; target.AudioScore += v;
                target.StoryScore += v; target.StabilityScore += v; target.NetworkScore += v; target.AIScore += v; break;
            case CardEffectType.TechDebt:
                target.ApplyCappedDebtChange(v); break;
            case CardEffectType.Sales:
                target.MonthlySalesBonus *= (1f + v / 100f); break;
            case CardEffectType.Score:
                target.ReviewCardBonus += v; break;
            case CardEffectType.Fatigue:
                float fv = Mathf.Abs(v);
                var tm = _gm.GetNode<TeamManager>("TeamManager");
                foreach (var team in tm.Teams)
                    if (team.CurrentProject == target)
                        foreach (var emp in team.Members)
                            emp.Fatigue = v < 0 ? Mathf.Max(0, emp.Fatigue - fv) : Mathf.Min(100, emp.Fatigue + fv); break;
            case CardEffectType.Memory:
                target.ApplyMemoryAdjustment(v, v);
                break;
            case CardEffectType.Legendary:
                target.AdjustGameplay(v); target.GraphicsScore += v; target.AudioScore += v;
                target.StoryScore += v; target.StabilityScore += v; target.NetworkScore += v; target.AIScore += v;
                if (target.Phase == DevPhase.Developing)
                    Services.GameDevManager.CreditProductionProgress(target, ProgressGain(card));
                break;
        }

        _gm.ShowToast(Loc.Tr("card.used"), Loc.Tr(card.NameKey) + " → " + target.Name, new Color(0.3f, 0.8f, 0.3f));
        return true;
    }

    private static void FinishCardUse()
    {
        CloseTargetPopup();
        _drawer.GetMeta("refresh_after_use").AsCallable().Call();
    }

    private static void CloseTargetPopup()
    {
        if (GodotObject.IsInstanceValid(_targetPopup))
        {
            _targetPopup.Hide();
            _targetPopup.QueueFree();
        }
        _targetPopup = null;
        _targetCard = null;
    }

    public static void CloseDrawer()
    {
        CloseTargetPopup();
        if (_drawer == null || !GodotObject.IsInstanceValid(_drawer))
        {
            _drawerOpen = false; return;
        }
        var closing = _drawer;
        _opening?.Kill();
        _opening = null;
        closing.FocusBehaviorRecursive = Control.FocusBehaviorRecursiveEnum.Disabled;
        closing.MouseBehaviorRecursive = Control.MouseBehaviorRecursiveEnum.Disabled;
        if (GodotObject.IsInstanceValid(_drawerOpener) && _drawerOpener.IsVisibleInTree()) _drawerOpener.GrabFocus();
        _drawerOpener = null;
        closing.RemoveFromGroup(UiEscape.Pages);
        _drawer = null;
        var tween = closing.CreateTween();
        tween.SetEase(Tween.EaseType.In);
        tween.SetTrans(Tween.TransitionType.Quint);
        tween.TweenProperty(closing, "offset_left", 0f, 0.2f);
        tween.Parallel().TweenProperty(closing, "offset_right", closing.Size.X, 0.2f);
        tween.TweenCallback(Callable.From(closing.QueueFree));
        _drawerOpen = false;
    }

    private static Color RarityColor(CardRarity r, float alpha) => r switch
    {
        CardRarity.Common => new Color(0.6f, 0.6f, 0.6f, alpha),
        CardRarity.Rare => new Color(0.2f, 0.5f, 0.9f, alpha),
        CardRarity.Epic => new Color(0.7f, 0.3f, 0.8f, alpha),
        CardRarity.Legendary => new Color(0.9f, 0.7f, 0.1f, alpha),
        _ => new Color(0.6f, 0.6f, 0.6f, alpha)
    };
}

// GameManager handles office zoom before GUI input. Claim only wheel events over this list.
internal partial class CardListScroll : ScrollContainer
{
    public override void _Input(InputEvent input)
    {
        if (input is not InputEventMouseButton { ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wheel) return;
        var viewport = GetViewport();
        var hovered = viewport.GuiGetHoveredControl();
        if (hovered != this && (hovered == null || !IsAncestorOf(hovered))) return;
        if (wheel.Pressed)
        {
            var bar = GetVScrollBar();
            int direction = wheel.ButtonIndex == MouseButton.WheelDown ? 1 : -1;
            bar.Value += direction * bar.Page / 8 * wheel.Factor;
        }
        viewport.SetInputAsHandled();
    }
}
