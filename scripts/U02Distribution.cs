using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    private sealed class U02DeskState
    {
        internal PlatformSdkTarget U02Target;
        internal string U02Company, U02Region, U02Studio, U02Title = "";
        internal int U02CommissionModel;
        internal GameGenre U02Genre;
        internal GameTheme U02Theme;
    }

    private static string U02Text(string key, params object[] args) => Loc.TrF("r2.u02." + key, args);
    private static string U02Region(string id) => Loc.Tr("opening.area." + id);
    private static string U02Status(bool value) => U02Text(value ? "active" : "inactive");
    private static void U02Line(Container parent, string text)
    {
        var label = WorkspaceUi.Text(text);
        if (parent is HFlowContainer)
        {
            var width = label.GetThemeFont("font").GetStringSize(text, fontSize: label.GetThemeFontSize("font_size")).X;
            label.CustomMinimumSize = new(Mathf.Clamp(Mathf.Ceil(width) + 2, 28, 260), 0);
        }
        parent.AddChild(label);
    }
    private static Button U02Button(Container parent, string text, Action click, string reason = null)
    {
        var button = WorkspaceUi.ActionButton(text, click);
        button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        button.Disabled = reason != null;
        button.TooltipText = reason ?? "";
        parent.AddChild(button);
        return button;
    }
    private static SpinBox U02Number(Container parent, string label, double value, double max, double step = 1, double min = 0)
    {
        var row = WorkspaceUi.Actions(); parent.AddChild(row);
        U02Line(row, label);
        var number = new SpinBox { MinValue = min, MaxValue = max, Step = step, Value = value };
        StyleBusinessNumber(number); row.AddChild(number);
        return number;
    }
    private static CheckBox U02Check(Container parent, string label, bool value)
    {
        var box = new CheckBox { Text = label, ButtonPressed = value, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        Theme.StyleToggle(box); parent.AddChild(box); return box;
    }
    internal void U02AddGameChannelEntry(Container parent) => U02Button(parent, U02Text("channels"), () => U02ShowDistribution(3));

    private void U02Channels(Container parent, Action<bool> act)
    {
        U02Line(parent, Loc.TrF("industry.commerce.balance", _res.Money));
        foreach (var region in RegionalMarket.Regions)
        {
            var quote = FixF02PreviewGameChannel(region, true);
            var card = WorkspaceUi.Card(parent);
            var row = WorkspaceUi.Actions(); card.AddChild(row);
            U02Line(row, U02Region(region));
            U02Line(row, U02Status(quote.Open));
            if (region == HomeRegion) { U02Line(row, U02Text("home")); continue; }
            var action = FixF02PreviewGameChannel(region, !quote.Enabled);
            var account = MarketLifecycle.Channels.Accounts.Find(a => a.OwnerId == F02Player && a.Kind == MarketChannelKind.Game && a.RegionId == region);
            U02Line(card, U02Text("entry", quote.Entry) + "  ·  " + Loc.TrF("ui.monthly", quote.Monthly) + "  ·  " + U02Text("paid") + " " + (account?.PaidThrough == GameMonth ? "✓" : "—"));
            U02Button(row, Loc.Tr(action.Enable ? "dlc.enable" : "dlc.disable") + $"  ¥{action.DueNow:N0}",
                () => act(action == FixF02PreviewGameChannel(region, action.Enable) && FixF02SetGameChannel(region, action.Enable)), action.BlockReason).Name = "U02Channel" + region;
            if (action.BlockReason != null) U02Line(card, action.BlockReason);
            if (quote.Enabled && !quote.Open)
                U02Button(row, DistributionText("renew") + $" · ¥{quote.DueNow:N0}",
                    () => act(quote == FixF02PreviewGameChannel(region, true) && FixF02SetGameChannel(region, true)), quote.BlockReason);
        }
        foreach (var a in FixF02DeveloperAccounts())
        {
            var card = WorkspaceUi.Card(parent);
            var q = FixF02PreviewDeveloperAccount(a.Route);
            WorkspaceUi.Heading(card, U02Text("account") + " · " + U02AccountName(a));
            U02Line(card, TargetDate(a.ExpiresMonth) + $" · ¥{q.Fee:N0}");
            U02Button(card, U02Text("renew") + " · " + U02Status(a.AutoRenew) + " → " + U02Status(!a.AutoRenew), () => act(FixF02SetDeveloperAccount(a.Route, !a.AutoRenew, false)), ModDecisionReadOnly ? q.BlockReason : null);
            if (a.ExpiresMonth <= GameMonth) U02Button(card, DistributionText("renew") + $" · ¥{q.Fee:N0}", () => act(q == FixF02PreviewDeveloperAccount(a.Route) && FixF02SetDeveloperAccount(a.Route, a.AutoRenew, true)), q.BlockReason);
        }
    }
    private string U02AccountName(FixF02Enrollment account)
    {
        var parts = account.Route.Split('/');
        string route = parts[0] switch { "store" => Loc.Tr("industry.commerce.store"), "console" => Platform.Console.Name(), "mobile" => Platform.Mobile.Name(), _ => Platform.PC.Name() };
        var studio = F02ChannelStudio(account.Recipient);
        string owner = studio?.Name ?? (account.Recipient == F02Player ? Loc.Tr("ui.your_company") : null);
        string model = null;
        if (parts.Length >= 4 && parts[^2] == "historical" && TechHistoryCatalog.Current.FindSystem(parts[^1]) is {} system)
            model = Loc.Tr(system.NameKey);
        else if (parts.Length >= 4 && int.TryParse(parts[^2], out int id) && int.TryParse(parts[^1], out int quarter))
            model = account.Recipient == F02Player ? ResolveOwnTarget(id)?.Name : RivalTargets().FirstOrDefault(t => t.Maker == studio?.Name && t.ModelQuarter == quarter)?.Name;
        return string.Join(" · ", new[] { route, owner, model }.Where(s => !string.IsNullOrWhiteSpace(s)));
    }

    private void U02Bid(Container card, EmpireRegion area, ChannelItem listing, DistributionBid pending, DistributionStandingBid standing,
        SpinBox amount, SpinBox maximum, CheckBox automatic, Action<bool> act)
    {
        var plan = standing?.HardwarePlan ?? pending?.HardwarePlan ?? FixF13DealerPlan.Standard;
        var picker = new OptionButton { Name = "U02BidPlan" }; card.AddChild(picker);
        picker.AddItem(Loc.Tr("dev.polish_standard")); picker.AddItem(U02Text("immediate")); picker.Select((int)plan);
        var preview = WorkspaceUi.Text(""); card.AddChild(preview);
        var submit = U02Button(card, Loc.Tr("ui.confirm"), () => act(pending == null ? PlaceHardwareDistributionBid(area.Id, listing.Id, (int)amount.Value, plan, automatic.ButtonPressed, (int)maximum.Value) : SetStandingBid(area.Id, listing.Category, listing.Id, (int)amount.Value, (int)maximum.Value, automatic.ButtonPressed, plan)));
        submit.Name = "U02PlaceBid";
        void Update()
        {
            var q = PreviewHardwareDistributionBid(area.Id, listing.Id, (int)amount.Value, plan, (int)maximum.Value);
            int orders = RegionalOrders(area, listing);
            var model = listing.Device;
            int stock = Channels.Shelves.Where(l => l.Device == model.Id && l.Region == area.Id).Sum(l => l.Units);
            int target = (int)Math.Floor(2 * Math.Min(5000, orders) * (1 - Math.Clamp(Distribution.RetailPressure, 0, 1)));
            int units = model.F13Service.Incident == null ? Math.Min(model.Inventory, Math.Max(0, target - stock)) : 0;
            double fee = FixF13DealerTerms.Commission(plan);
            double risk = plan == FixF13DealerPlan.Standard ? FixF13DealerTerms.OverdueShare(area.Id, (units + stock) / Math.Max(1d, orders)) : 0;
            string reason = pending == null ? q.Reason : maximum.Value < amount.Value ? Loc.Tr("fix.f13.invalid") : null;
            double gross = units * DealerPrice(model, area.Id);
            decimal net = Math.Round(((decimal)gross - F21RetailTax(area.Id, GameMonth, gross)) * (decimal)(1 - fee), 2);
            preview.Text = U02Text("bid", fee, FixF13DealerTerms.Months(area.Id, plan), net, risk) + (string.IsNullOrEmpty(reason) ? "" : "\n" + reason);
            submit.Disabled = pending == null ? !q.Allowed : reason != null;
            submit.Text = (pending == null ? Loc.Tr("ui.confirm") : DistributionText("auto_bid")) + $" · ¥{amount.Value:N0}";
        }
        picker.ItemSelected += i => { plan = (FixF13DealerPlan)i; Update(); };
        amount.ValueChanged += _ => Update(); maximum.ValueChanged += _ => Update(); Update();
    }
}
