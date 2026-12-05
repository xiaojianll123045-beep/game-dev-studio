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
        _gm.RegisterLesson(p, "card_store", "page.cards");
        var sc = _gm.AddScroll(p);
        var vb = new VBoxContainer();
        sc.AddChild(vb);

        // Title with refresh info
        var header = new HBoxContainer();
        var titleL = new Label { Text = Loc.Tr("card.store_subtitle") };
        titleL.AddThemeFontSizeOverride("font_size", 12);
        titleL.AddThemeColorOverride("font_color", new Color(0.4f, 0.4f, 0.5f));
        header.AddChild(titleL);
        var refreshL = new Label { Text = "  " + Loc.TrF("card.next_refresh", _cs.MonthsUntilShopRefresh) };
        refreshL.AddThemeFontSizeOverride("font_size", 11);
        refreshL.AddThemeColorOverride("font_color", Theme.Gold);
        header.AddChild(refreshL);
        vb.AddChild(header);

        vb.AddChild(new HSeparator());

        var slotL = new Label { Text = Loc.TrF("card.paid_slots", _cs.PaidSlotUsed, CardSystem.PaidSlotCount) };
        slotL.AddThemeFontSizeOverride("font_size", 11);
        slotL.AddThemeColorOverride("font_color", Theme.Warning);
        vb.AddChild(slotL);

        // Shop inventory
        foreach (var card in _cs.ShopInventory)
        {
            var row = new HBoxContainer();
            var cardBtn = Theme.CreateButton($"{card.Icon} {Loc.Tr(card.NameKey)}");
            cardBtn.CustomMinimumSize = new(0, 36);
            cardBtn.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            cardBtn.AddThemeFontSizeOverride("font_size", 13);

            string priceStr = "";
            if (card.PriceMoney > 0) priceStr += $"¥{card.PriceMoney:N0}";
            if (card.PriceInspiration > 0) priceStr += $" {(priceStr.Length > 0 ? "+" : "")}{card.PriceInspiration}💡";
            var priceL = new Label { Text = priceStr, CustomMinimumSize = new(120, 0) };
            priceL.AddThemeFontSizeOverride("font_size", 12);
            priceL.AddThemeColorOverride("font_color", Theme.Gold);

            var stockL = new Label { Text = Loc.TrF("card.stock", card.Stock), CustomMinimumSize = new(60, 0) };
            stockL.AddThemeFontSizeOverride("font_size", 11);
            stockL.AddThemeColorOverride("font_color", Theme.TextMuted);

            var descL = new Label { Text = Loc.Tr(card.DescKey), CustomMinimumSize = new(200, 0) };
            descL.AddThemeFontSizeOverride("font_size", 10);
            descL.AddThemeColorOverride("font_color", Theme.TextSecondary);

            cardBtn.Pressed += () => {
                if (_cs.BuyFromShop(card)) {
                    _gm.ShowToast(Loc.Tr("card.bought"), Loc.Tr(card.NameKey), new Color(0.3f, 0.8f, 0.3f));
                    ShowStore(); // refresh
                } else {
                    _gm.ShowToast(Loc.Tr("card.cant_buy"), _cs.PaidSlotUsed >= CardSystem.PaidSlotCount ?
                        Loc.Tr("card.slots_full") : Loc.Tr("card.fail_money"), new Color(0.9f, 0.3f, 0.2f));
                }
            };

            row.AddChild(cardBtn); row.AddChild(priceL); row.AddChild(stockL);
            vb.AddChild(row);
            var descRow = new HBoxContainer();
            descRow.AddChild(descL);
            vb.AddChild(descRow);
            vb.AddChild(new HSeparator());
        }

        if (_cs.ShopInventory.Count == 0)
        {
            var empty = new Label { Text = Loc.Tr("card.shop_empty"), HorizontalAlignment = HorizontalAlignment.Center };
            empty.AddThemeFontSizeOverride("font_size", 14);
            empty.AddThemeColorOverride("font_color", Theme.TextMuted);
            vb.AddChild(empty);
        }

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
        rows.AddChild(WorkspaceUi.Text(Loc.TrF("card.free_slots", _cs.FreeSlots.Count, CardSystem.FreeSlotCount), 11, new Color(0.3f, 0.6f, 0.3f)));
        foreach (var card in _cs.FreeSlots) AddCardSlot(rows, card);
        rows.AddChild(WorkspaceUi.Text(Loc.TrF("card.paid_slots", _cs.PaidSlots.Count, CardSystem.PaidSlotCount), 11, new Color(0.6f, 0.3f, 0.1f)));
        foreach (var card in _cs.PaidSlots) AddCardSlot(rows, card);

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
        _gm.RegisterLesson(content, "card_drawer", "page.cards");
        rows.FindChildren("*", "Button", true, false).OfType<Button>().First().GrabFocus();

        _opening = _drawer.CreateTween().SetTrans(Tween.TransitionType.Quint).SetEase(Tween.EaseType.Out);
        _opening.TweenProperty(_drawer, "offset_left", -hw - cw, 0.25f);
        _opening.Parallel().TweenProperty(_drawer, "offset_right", 0f, 0.25f);
        _drawerOpen = true;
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
        string name = Loc.Tr(card.NameKey), description = Loc.Tr(card.DescKey);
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
        if (GodotObject.IsInstanceValid(_targetPopup)) return;
        bool research = card.EffectType == CardEffectType.Research;
        var targets = research ? System.Array.Empty<GameProject>() : _gm.GetNode<GameDevManager>("GameDevManager").Projects
            .Where(p => !p.IsReleased && p.Phase is not (DevPhase.Idle or DevPhase.ConceptPlanning) &&
                (card.EffectType != CardEffectType.Fun || p.PreviewGameplayGain(card.EffectValue) != 0)).ToArray();
        if (!research && targets.Length == 0)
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
        rows.AddChild(WorkspaceUi.Text(Loc.Tr(card.DescKey), 11, WorkspaceUi.Muted));

        foreach (var p in targets)
        {
            var btn = new Button { Text = $"🎮 {p.Name} ({p.Phase.Name()}) {p.DevProgress * 100:F0}%",
                AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new(0, 28) };
            btn.AddThemeFontSizeOverride("font_size", 12);
            btn.Pressed += () => {
                ApplyCard(card, p);
                CloseDrawer();
            };
            rows.AddChild(btn);
        }

        if (research)
        {
            var techMgr = _gm.GetNode<TechManager>("TechManager");
            rows.AddChild(WorkspaceUi.Text(Loc.Tr("card.research_terms"), 11, WorkspaceUi.Muted));
            var prepare = new Button { Disabled = techMgr.AiDiscount > 0, AutowrapMode = TextServer.AutowrapMode.WordSmart,
                CustomMinimumSize = new(0, 28) };
            prepare.Text = prepare.Disabled ? Loc.TrF("card.research_pending", techMgr.AiDiscount) : Loc.Tr("card.research_target");
            prepare.AddThemeFontSizeOverride("font_size", 12);
            prepare.Pressed += () => {
                if (_cs.TryUseResearchCard(card, techMgr))
                {
                    _gm.ShowToast(Loc.Tr("card.used"), Loc.TrF("card.research_pending", techMgr.AiDiscount), new Color(0.3f, 0.8f, 0.3f));
                    CloseDrawer();
                }
                else
                {
                    _gm.ShowToast(Loc.Tr("card.research_unavailable"), techMgr.AiDiscount > 0 ? Loc.TrF("card.research_pending", techMgr.AiDiscount) : "", new Color(0.9f, 0.6f, 0.2f));
                    Cancel();
                }
            };
            rows.AddChild(prepare);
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

    private static void ApplyCard(CardDefinition card, GameProject target)
    {
        float v = card.EffectValue;
        switch (card.EffectType)
        {
            case CardEffectType.Research: return; // Research cards can only arm a token discount.
            case CardEffectType.ProjectProgress:
                target.DevProgress = Mathf.Min(1f, target.DevProgress + v / 100f); break;
            case CardEffectType.Fun: target.AdjustGameplay(v); break;
            case CardEffectType.Graphics: target.GraphicsScore += v; break;
            case CardEffectType.Audio: target.AudioScore += v; break;
            case CardEffectType.Story: target.StoryScore += v; break;
            case CardEffectType.Stability: target.StabilityScore += v; break;
            case CardEffectType.AllAttributes:
                target.AdjustGameplay(v); target.GraphicsScore += v; target.AudioScore += v;
                target.StoryScore += v; target.StabilityScore += v; target.NetworkScore += v; target.AIScore += v; break;
            case CardEffectType.TechDebt:
                float d = Mathf.Abs(v);
                if (v < 0) target.TechDebt = Mathf.Max(0, target.TechDebt - d);
                else target.TechDebt = Mathf.Min(100, target.TechDebt + d); break;
            case CardEffectType.Sales:
                target.MonthlySalesBonus *= (1f + v / 100f); break;
            case CardEffectType.Score:
                target.FinalScore += v; break;
            case CardEffectType.Fatigue:
                float fv = Mathf.Abs(v);
                var tm = _gm.GetNode<TeamManager>("TeamManager");
                foreach (var team in tm.Teams)
                    if (team.CurrentProject == target)
                        foreach (var emp in team.Members)
                            emp.Fatigue = v < 0 ? Mathf.Max(0, emp.Fatigue - fv) : Mathf.Min(100, emp.Fatigue + fv); break;
            case CardEffectType.Memory:
                target.MemoryUsage = Mathf.Max(0, target.MemoryUsage + v); break;
            case CardEffectType.Legendary:
                target.AdjustGameplay(v); target.GraphicsScore += v; target.AudioScore += v;
                target.StoryScore += v; target.StabilityScore += v; target.NetworkScore += v; target.AIScore += v;
                target.DevProgress = Mathf.Min(1f, target.DevProgress + 0.3f); break;
        }

        _cs.DiscardCard(card);
        _gm.ShowToast(Loc.Tr("card.used"), Loc.Tr(card.NameKey) + " → " + target.Name, new Color(0.3f, 0.8f, 0.3f));
    }

    private static void CloseTargetPopup()
    {
        if (GodotObject.IsInstanceValid(_targetPopup))
        {
            _targetPopup.Hide();
            _targetPopup.QueueFree();
        }
        _targetPopup = null;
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
