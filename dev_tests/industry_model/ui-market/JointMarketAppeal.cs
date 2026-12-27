#if DEBUG
using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;
using System.Text.Json;

// Exercise the real physical allocation policy on a controlled order. This is a quote,
// not a world tick; only a copy is installed below as the fixture's historic receipt.
public partial class GameDevManager
{
    internal (GameTradeClose Close, GameTradeInventory Inventory) JointAppealStock(GameProject title, int month)
    {
        var terms = GameReleasePricing.At(title, title.Market, month);
        return QuoteGameTrade(title, title.Market, [new GameRegionOrder(_gm.HomeRegion, Platform.PC, 80, terms.SalePrice)],
            null, null, 80, 0, 0, terms, month, null, null);
    }
}

public partial class JointCareer
{
    private async Task Probeuimarket()
    {
        Check(DisplayServer.GetName() != "headless", "real renderer required");
        await Open("gui");
        for (int i = 0; i < 16; i++) await Frame();
        if (VisibleControls().Any(c => c.Name == "DeclineTutorial")) await Click("DeclineTutorial");
        await Step(1);
        for (int i = 0; i < 6; i++) await Frame();
        var dev = game.GetNode<GameDevManager>("GameDevManager");
        var month = game.GameMonth - 1;
        var title = new GameProject { DesktopId = "joint_market_244", Name = "Joint Market 244", Platform = Platform.PC,
            IsReleased = true, MonthsOnMarket = 1, OriginalReleaseMonth = month, SuggestedPrice = 22, FinalScore = 74,
            Genre = GameInitialUnlocks.StartGenres.First(), Theme = GameInitialUnlocks.StartThemes.First(),
            Market = new GameSalesAccount { Demand = 100_000, DistributionCapacity = 100_000, UnitValue = 22, BaseReferencePrice = 40, ReferencePrice = 40 } };
        var account = title.Market;
        var stock = new GameTradeInventory { Mix = GameTradeMix.PhysicalOnly, AutoReorder = false, GenericPcMedium = IndustryMedium.Disk };
        var sku = game.TradeSkuFor(stock, Platform.PC, null, month);
        (GameTradeClose Close, GameTradeInventory Inventory) Allocate(int copies)
        {
            account.TradeInventory = stock.Copy();
            account.TradeInventory.MoveStock(sku, copies);
            var result = dev.JointAppealStock(title, month);
            Check(account.TradeInventory.OnHand(sku) == copies, "trade quote mutated source inventory");
            return result;
        }
        var limited = Allocate(7);
        var ample = Allocate(120);
        int paid = limited.Close.Lines.Sum(l => l.Paid), full = ample.Close.Lines.Sum(l => l.Paid);
        int shortage = limited.Close.Lines.Sum(l => l.Stockout);
        Log("appeal_stock_quote", new { orders = 80, limitedStock = 7, fullStock = 120, paid, full, shortage });
        Check(paid is > 0 and <= 7 && shortage > 0 && full > paid, "physical stock did not constrain sales");
        account.TradeInventory = limited.Inventory;
        account.TradeInventory.MoveStock(sku, 11); // replenishment for the preview immutability check
        account.LastMonth = month;
        account.Receipts.Add(new GameSalesReceipt(month, 0, 1, 1, 1, 0, 1, 1, 1, 1, paid,
            limited.Close.Lines.Sum(l => l.Gross), (float)limited.Close.Net, null, 0)
            { Pricing = GameReleasePricing.At(title, account, month), Trade = limited.Close });
        dev.Projects.Add(title);
        dev.CompletedProjects.Add(title);
        Check(dev.GetReleasePricing(title) != null, "fixture cannot open pricing");
        string Ledger() => JsonSerializer.Serialize(new { cash = game.ResMgr.Money, dev.TotalRevenue, title.Revenue,
            title.Sales, inventory = account.TradeInventory, account.Gross, receipts = account.Receipts.Count, title.OriginalListPrice });
        string before = Ledger();
        void Unchanged(string stage)
        {
            var after = Ledger();
            Log("appeal_ledger", new { stage, before, after, plans = account.PricePlans?.Count ?? 0 });
            Check(before == after && account.PricePlans is not { Count: > 0 }, stage + " preview changed cash, price or inventory");
        }
        async Task SettleUi() { for (int i = 0; i < 5; i++) await Frame(); }
        async Task Tap(Control c, string alias)
        {
            var previous = c.Name.ToString();
            c.Name = alias;
            await Click(alias);
            if (GodotObject.IsInstanceValid(c) && c.IsInsideTree()) c.Name = previous;
        }
        async Task TypePrice(LineEdit edit, string digits, bool enter)
        {
            if (enter) await Click("GamePrice"); // SpinBox owns an internal LineEdit, not a scene child.
            else await Click("ReleasePriceValue");
            Check(edit.HasFocus(), "click did not focus price");
            edit.SelectAll();
            void KeyStroke(Key code, uint unicode)
            {
                foreach (bool down in new[] { true, false })
                    edit.GetViewport().PushInput(new InputEventKey { Keycode = code, Unicode = unicode, Pressed = down }, true);
            }
            foreach (char digit in digits)
            {
                KeyStroke((Key)digit, digit);
                await Frame();
                Check(edit.HasFocus(), "focus lost while typing " + digits);
            }
            Check(edit.Text == digits && edit.CaretColumn == digits.Length, "price text/caret mismatch: " + edit.Text);
            Log("appeal_input", new { edit.Text, edit.CaretColumn, focus = edit.HasFocus(), enter });
            if (enter) KeyStroke(Key.Enter, 0);
            await SettleUi();
        }
        string Text(string id) => ((Label)Target(id)).Text;
        double[] ReadBands(string page, string stage, bool invalid = false)
        {
            var host = Target(page);
            string[] names = ["low", "middle", "high"];
            var labels = names.Select(n => Text("Appeal_" + n)).ToArray();
            var points = new double[3];
            for (int i = 0; i < 3; i++)
            {
                var bar = host.FindChild("AppealBar_" + names[i], true, false) as ProgressBar;
                Check(bar != null && bar.IsVisibleInTree() != invalid, stage + " band visibility " + names[i]);
                points[i] = bar.Value;
                Check(labels[i].StartsWith(Loc.Tr("industry_model.appeal." + names[i])) &&
                    labels[i].Contains(invalid ? "—" : $"≈{bar.Value:0}/100") && labels[i].Split('·').Length >= 3,
                    stage + " label/bar/reason mismatch " + labels[i]);
            }
            Log("appeal_bands", new { page, stage, labels, points, evidence = Text("AppealEvidence"), region = ((OptionButton)Target("AppealRegion")).Selected });
            return points;
        }
        async Task ChangeRegion(string page)
        {
            var picker = (OptionButton)Target("AppealRegion");
            int initial = picker.Selected;
            async Task Choose(int index)
            {
                if (page == "RepriceAppeal")
                {
                    // FollowFocus can move a bottom-edge control between mouse down and up.
                    for (Node n = picker.GetParent(); n != null; n = n.GetParent())
                        if (n is ScrollContainer scroll)
                        {
                            scroll.ScrollVertical += Mathf.RoundToInt(picker.GetGlobalRect().GetCenter().Y - scroll.GetGlobalRect().GetCenter().Y);
                            await SettleUi();
                            break;
                        }
                }
                picker = (OptionButton)Target("AppealRegion");
                ulong id = picker.GetInstanceId();
                var area = picker.GetGlobalRect();
                int downs = 0;
                void Down() => downs++;
                picker.ButtonDown += Down;
                await Click("AppealRegion");
                await SettleUi();
                if (GodotObject.IsInstanceValid(picker)) picker.ButtonDown -= Down;
                picker = (OptionButton)Target("AppealRegion");
                var menu = picker.GetPopup();
                Log("appeal_region_open", new { page, index, id, current = picker.GetInstanceId(), downs,
                    before = area.ToString(), after = picker.GetGlobalRect().ToString(), focus = picker.HasFocus(), menu.Visible });
                Check(menu.Visible, "region popup not visible");
                // Embedded popup handling runs in the host's window dispatch, before child GUI input.
                var host = picker.GetWindow();
                bool embedded = menu.IsEmbedded();
                var viewport = embedded ? host : menu;
                var bounds = viewport.GetVisibleRect();
                var rect = embedded ? new Rect2(menu.Position, menu.Size) : menu.GetVisibleRect();
                Check(rect.Size.Y > 0 && menu.ItemCount > 0, "region popup has no geometry");
                Vector2 p = rect.Position + new Vector2(rect.Size.X * .5f, rect.Size.Y * (index + .5f) / menu.ItemCount);
                Check(bounds.HasPoint(p) && rect.HasPoint(p), $"popup point {p} outside {bounds} / {rect}");
                long pressed = -1, selected = -1;
                int received = 0;
                void Pressed(long row) => pressed = row;
                void Selected(long row) => selected = row;
                void Received(InputEvent input) { if (input is InputEventMouse) received++; }
                menu.WindowInput += Received;
                menu.IndexPressed += Pressed;
                picker.ItemSelected += Selected;
                var route = viewport.GetWindowId();
                void Send(InputEventMouse input)
                {
                    input.WindowId = route;
                    if (embedded) host.PushInput(input, true);
                    else Input.ParseInputEvent(input);
                }
                Send(new InputEventMouseMotion { Position = p, GlobalPosition = p, Relative = Vector2.Down * 12 });
                await Frame();
                int focused = menu.GetFocusedItem();
                foreach (bool down in new[] { true, false })
                {
                    Send(new InputEventMouseButton { ButtonIndex = MouseButton.Left,
                        Position = p, GlobalPosition = p, ButtonMask = down ? MouseButtonMask.Left : 0, Pressed = down });
                    await Frame();
                }
                await SettleUi();
                if (menu.Visible && pressed < 0 && selected < 0)
                {
                    // Window input goes through Godot's event dispatcher, including the active popup.
                    Log("appeal_mouse_miss", new { page, embedded, route, received, focused, index, point = p.ToString() });
                    menu.GrabFocus();
                    await Frame();
                    async Task KeyPress(Key key)
                    {
                        foreach (bool down in new[] { true, false })
                        {
                            Input.ParseInputEvent(new InputEventKey { WindowId = route, Keycode = key, PhysicalKeycode = key, Pressed = down });
                            await Frame();
                        }
                        Log("appeal_key", new { page, key = key.ToString(), current = menu.GetFocusedItem(), selected });
                    }
                    for (int step = 0; menu.Visible && menu.GetFocusedItem() != index && step <= menu.ItemCount; step++)
                        await KeyPress(Key.Down);
                    if (menu.Visible && menu.GetFocusedItem() == index) await KeyPress(Key.Enter);
                    await SettleUi();
                }
                menu.WindowInput -= Received;
                menu.IndexPressed -= Pressed;
                picker.ItemSelected -= Selected;
                Log("appeal_popup", new { page, index, embedded, route, received, focused, pressed, callback = selected, actual = picker.Selected, menu.Visible,
                    point = p.ToString(), bounds = bounds.ToString(), popup = rect.ToString() });
                Check(pressed == index && selected == index && picker.Selected == index && !menu.Visible,
                    $"{page} region {index} got {picker.Selected}, pressed {pressed}, callback {selected}");
            }
            await Choose((initial + 1) % picker.ItemCount);
            ReadBands(page, "other-region");
            await Choose(initial);
        }
        async Task ChooseDirections(Control root, bool draft)
        {
            var groups = root.FindChildren("*", "Button", true, false).OfType<Button>()
                .Where(b => b.IsVisibleInTree() && b.ButtonGroup != null && b.ToggleMode)
                .GroupBy(b => b.ButtonGroup).Take(2).Select(g => g.ToArray()).ToArray();
            Check(groups.Length == 2, "genre/theme groups missing");
            for (int i = 0; i < 2; i++)
            {
                var button = groups[i].FirstOrDefault(b => !b.ButtonPressed) ?? groups[i].First();
                await Tap(button, "JointDirection" + i);
                Check(button.ButtonPressed, "direction not selected");
                if (draft) ReadBands("ConceptAppeal", "direction-" + i);
            }
        }

        // The collapsed shelf and expanded desktop are separate sets of real buttons.
        // Prefer the shelf launcher adjacent to ChooseDevelopmentType (StudioCompanyDock).
        var chooser = VisibleControls().SingleOrDefault(c => c.Name == "ChooseDevelopmentType");
        if (chooser != null)
        {
            var launcher = chooser.GetParent().GetChild<Button>(chooser.GetIndex() - 1);
            Check(launcher.Name.ToString().StartsWith("Launch_"), "development shelf button missing");
            await Click(launcher.Name.ToString());
        }
        else await Click("app:dev");
        if (VisibleControls().Any(c => c.Name == "DevelopmentNewProject")) await Click("DevelopmentNewProject");
        else if (VisibleControls().Any(c => c.Name == "ChooseDevelopmentType"))
        {
            await Click("ChooseDevelopmentType");
            await SettleUi();
            string projectLabel = Loc.Tr("devmenu.new_project_btn");
            // DevMenu.AddMenuBtn renders its title in a child Label, not Button.Text.
            var project = Target("DevelopmentCards").GetChildren().OfType<Button>()
                .SingleOrDefault(b => b.IsVisibleInTree() && b.AccessibilityName == projectLabel);
            Check(project != null, "development menu project button missing: " + projectLabel);
            await Tap(project, "JointNewProject");
        }
        await SettleUi();
        var concept = Target("ConceptAppeal");
        ReadBands("ConceptAppeal", "draft");
        Check(Text("AppealEvidence").Contains(Loc.Tr("industry_model.appeal.draft")), "unpriced draft presented as free");
        await ChooseDirections(concept.GetParent().GetParent() as Control, true);
        await ChangeRegion("ConceptAppeal");
        Unchanged("concept");
        var wizard = concept.GetParent();
        while (wizard != null && wizard is not DragPanel) wizard = wizard.GetParent();
        Check(wizard != null, "wizard window missing");
        await Tap((Control)wizard.FindChild("WindowClose", true, false), "JointCloseConcept");
        var popup = new GameDevPopup(game);
        popup.Show();
        popup.RenderStep0_SelectProject();
        await SettleUi();
        var launch = Target("ProjectDirectionNext").GetParent().GetParent() as Control;
        await ChooseDirections(launch, false);
        await Click("ProjectDirectionNext");
        await SettleUi();
        var spin = (SpinBox)Target("GamePrice");
        await TypePrice(spin.GetLineEdit(), "5", true);
        Check(spin.Value == 5, "launch price did not commit");
        var cheap = ReadBands("ReleaseAppeal", "launch-low");
        await ChangeRegion("ReleaseAppeal");
        await TypePrice(spin.GetLineEdit(), "99999", true);
        Check(spin.Value == 99999, "launch high price did not commit");
        var costly = ReadBands("ReleaseAppeal", "launch-high");
        Check(cheap.Sum() > costly.Sum(), "launch bars did not respond to price");
        Unchanged("launch");
        popup.Close();
        await SettleUi();
        await Click("app:industry");
        await Click("IndustrySection_market");
        await Click("MarketTab_buyers");
        var charts = Target("MarketAnalysis").FindChildren("*", "ProgressBar", true, false).OfType<ProgressBar>()
            .Where(bar => bar.IsVisibleInTree() && bar.Value > 0).ToArray();
        var retail = game.ConsumerMarketSummary().Single(r => r.Region == game.HomeRegion && r.Month == month);
        Check(retail.Purchases == paid && charts.Length >= 2, "nonempty project and regional charts required");
        Log("appeal_nonempty_market", new { paid, retail.Purchases, bars = charts.Select(b => b.Value).ToArray() });
        Check(Target("MarketAnalysis").IsAncestorOf(Target("OpenReleasePricing")), "pricing entry outside market");
        await Click("OpenReleasePricing");
        await SettleUi();
        var field = (LineEdit)Target("ReleasePriceValue");
        await TypePrice(field, "1000001", false);
        ReadBands("RepriceAppeal", "invalid", true);
        Check(((Button)Target("ReleasePriceConfirm")).Disabled && Text("ReleasePricePreview") == Loc.Tr("development.release_price.edit_hint"), "invalid quote accepted or silent");
        Unchanged("invalid");
        await TypePrice(field, "99999", false);
        var high = ReadBands("RepriceAppeal", "reprice-high");
        await TypePrice(field, "8", false);
        var low = ReadBands("RepriceAppeal", "reprice-low");
        Check(low.Sum() > high.Sum() && field.HasFocus(), "repricing did not refresh in place");
        await ChangeRegion("RepriceAppeal");
        Unchanged("reprice");
        await Click("ReleasePriceConfirm");
        var status = dev.GetReleasePricing(title);
        string next = Text("ReleasePricingNext");
        Check(status.Current.SalePrice == 22 && status.NextSettlement.SalePrice == 8 && account.PricePlans?.Count == 1 &&
            Ledger() == before && next.Contains('8'), "confirmed price must schedule one plan without immediate settlement");
        Log("appeal_confirmed", new { next, status.Current, status.NextSettlement, status.NextSettlementMonth, ledger = Ledger() });
        // Replenish after the preview assertions, then require a real monthly booking at the submitted price.
        account.TradeInventory.MoveStock(sku, 20_000);
        int effective = status.NextSettlementMonth;
        await Step(effective);
        await Step(effective + 1);
        var receipt = account.Receipts.SingleOrDefault(r => r.Month == effective);
        int sold = receipt?.Trade?.Lines.Sum(line => line.Paid) ?? 0;
        Log("appeal_next_sale", new { effective, sold, price = receipt?.Pricing?.SalePrice, gross = receipt?.Gross, net = receipt?.Net,
            ledger = Ledger(), history = account.Receipts.Select(r => new { r.Month, r.Units, r.Gross, price = r.Pricing?.SalePrice }).ToArray() });
        Check(receipt?.Pricing?.SalePrice == 8 && sold > 0 && receipt.Gross > 0, "effective month lacks paid orders at confirmed price");
    }
}
#endif
