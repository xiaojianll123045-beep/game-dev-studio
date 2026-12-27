using System;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;

public partial class U02Window : Node
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private SceneTree _tree;
    private string _folder;
    private string _language;

    public override async void _Ready()
    {
        _tree = GetTree();
        _tree.CreateTimer(240).Timeout += () => _tree.Quit(2);
        try
        {
            var args = OS.GetCmdlineUserArgs();
            if (args.Length != 3) throw new ArgumentException("Pass language, screenshot folder, and isolated user directory.");
            (_language, _folder) = (args[0], args[1]);
            var userDir = System.IO.Path.GetFullPath(OS.GetUserDataDir());
            var allowed = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(args[2]));
            GD.Print($"U02 USERDIR {userDir}");
            if (!userDir.StartsWith(allowed + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("User data directory is not isolated.");

            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = Array.IndexOf(Loc.LangNames, _language);
            if (GlobalSettings.Language < 0) throw new ArgumentException(_language);
            GlobalSettings.DisplayMode = 0;
            GlobalSettings.UIScale = 1;
            GlobalSettings.WindowGuidesEnabled = false;
            GlobalSettings.SoundEnabled = false;
            GlobalSettings.MusicEnabled = false;
            GlobalSettings.LoadGame = false;
            GlobalSettings.NewGame = false;
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            if (GetWindow().Size != new Vector2I(1280, 720)) GetWindow().Size = new Vector2I(1280, 720);
            await Frames(2);
            // Survive the normal career scene transition as a callback-only root sibling.
            if (_tree.CurrentScene == this) _tree.CurrentScene = null;
            var menu = GD.Load<PackedScene>("res://scenes/menu.tscn").Instantiate<MenuManager>();
            _tree.Root.AddChild(menu);
            _tree.CurrentScene = menu;
            await Frames(36);
            Press(menu, "Play");
            var game = await WaitFor(() => _tree.CurrentScene as GameManager, "Career scene");
            var opening = await WaitFor(() => game.FindChild("CareerOpening", true, false) as ConfirmationDialog, "CareerOpening");
            opening.GetOkButton().EmitSignal(BaseButton.SignalName.Pressed);
            var founder = await WaitFor(() => game.FindChild("FounderStart", true, false) as Button, "FounderStart");
            founder.EmitSignal(BaseButton.SignalName.Pressed);
            await Frames(4);
            if (game.FindChild("FounderUnusedPointsConfirm", true, false) is ConfirmationDialog confirm && confirm.Visible)
                confirm.GetOkButton().EmitSignal(BaseButton.SignalName.Pressed);
            await WaitFor(() => game.FindChild("OpenOfficeBuilder", true, false), "Office HUD");
            await Frames(20);
            if (game.FindChild("DeclineTutorial", true, false) is Button tutorial && tutorial.IsVisibleInTree()) tutorial.EmitSignal(BaseButton.SignalName.Pressed);
            await WaitFor(() => StudioCareerBoot.Active(_tree) ? null : game, "career startup overlay to close");
            game.SetStudioClockPaused(true);
            game.ShowIndustryDistribution();
            await Snap("发行渠道-改后", game);
            Press(game, "U02Tab3");
            Services.ResourceManager.Money = 1;
            Press(game, "U02Tab0");
            Press(game, "U02Tab3");
            var lowCashRegion = RegionalMarket.Regions.First(r => !game.FixF02PreviewGameChannel(r, true).Open);
            if (game.FindChild("U02Channel" + lowCashRegion, true, false) is not Button { Disabled: true }) throw new InvalidOperationException("Insufficient funds should disable activation");
            GD.Print("U02 INSUFFICIENT " + game.FixF02PreviewGameChannel(lowCashRegion, true).BlockReason);
            Services.ResourceManager.Money = 1_000_000;
            Press(game, "U02Tab0");
            Press(game, "U02Tab3");
            await Snap("游戏地区账户", game);
            var region = RegionalMarket.Regions.First(r => !game.FixF02PreviewGameChannel(r, true).Open);
            var before = Services.ResourceManager.Money;
            var quote = game.FixF02PreviewGameChannel(region, true);
            Press(game, "U02Channel" + region);
            var after = Services.ResourceManager.Money;
            if (!game.GameRegionAccess("0", region, game.GameMonth) || before - after != quote.DueNow) throw new InvalidOperationException("Opening did not settle the displayed quote");
            Press(game, "U02Channel" + region);
            if (game.GameRegionAccess("0", region, game.GameMonth)) throw new InvalidOperationException("Closed channel still grants access");
            Press(game, "U02Channel" + region);
            if (Services.ResourceManager.Money != after || !game.GameRegionAccess("0", region, game.GameMonth)) throw new InvalidOperationException("Same-month reactivation failed");
            GD.Print($"U02 CHANNEL {region} {before} -> {after}; close and reopen {Services.ResourceManager.Money}");
            await ExercisePlatform(game);
            GD.Print($"U02 COMPLETE {_language}");
            _tree.Quit();
        }
        catch (Exception error)
        {
            GD.PushError("U02 FAILURE " + error);
            _tree.Quit(1);
        }
    }

    private async Task ExercisePlatform(GameManager game)
    {
        var data = (IndustryCampaignData)typeof(GameManager).GetProperty("Industry", PrivateInstance).GetValue(game);
        var model = new IndustryHardwareProduct { Id = 804, Name = "Atlas", LaunchMonth = game.GameMonth,
            Blueprint = new() { Form = IndustryDevice.Home, FirmwareLock = true }, Inventory = 2000,
            PlayerUnits = 5000, ShippedUnits = 5000, FirstSale = new() { Month = game.GameMonth, Players = 5000, Units = 5000 } };
        data.Hardware.Products.Add(model);
        data.Commerce.Trials["store"] = new() { Started = game.GameMonth, Joined = game.GameMonth, LastOperated = game.GameMonth };
        Press(game, "U02Tab4");
        await Snap("平台套件与权利金", game);
        var kit = (SpinBox)game.FindChild("U02KitPrice", true, false);
        kit.Value += 1;
        Press(game, "U02ApplySdk");
        var target = GameManager.ModelSdkTarget(game.ResolveOwnTarget(model.Id));
        var sdk = game.PreviewPlatformSdk("player", target);
        if (sdk.Terms.KitPrice != kit.Value) throw new InvalidOperationException("SDK terms did not change");
        var rate = (SpinBox)game.FindChild("U02RoyaltyRate", true, false);
        rate.Value = 1;
        Press(game, "U02ApplyRoyalty");
        if (Math.Abs(game.PublishedGameRoyalty(game.ResolveOwnTarget(model.Id)) - .01) > .00001) throw new InvalidOperationException("Royalty did not change");
        var approval = (Button)game.FindChild("U02PermissionRegionTrue", true, false);
        await Reveal(approval); await Snap("地区许可", game);
        Press(game, "U02PermissionRegionTrue");
        if (!data.F05RegionalPermissions.Any(r => r.Approved)) throw new InvalidOperationException("Region approval missing");
        GD.Print($"U02 PLATFORM kit={sdk.Terms.KitPrice} rate=1% permissions={data.F05RegionalPermissions.Count}");
        Press(game, "U02Tab0");
        var picker = (OptionButton)game.FindChild("U02BidPlan", true, false);
        picker.Select(1); picker.EmitSignal(OptionButton.SignalName.ItemSelected, 1L);
        var bid = (Button)game.FindChild("U02PlaceBid", true, false);
        await Reveal(bid); await Snap("硬件经销账期", game);
        Press(game, "U02PlaceBid");
        var channels = (IndustryDistributionState)typeof(GameManager).GetProperty("Channels", PrivateInstance).GetValue(game);
        if (!channels.Bids.Any(b => b.HardwarePlan == FixF13DealerPlan.Immediate)) throw new InvalidOperationException("Immediate bid missing");
        GD.Print($"U02 DEALER {channels.Bids.Last().HardwarePlan} {channels.Bids.Last().Budget}");
        Services.ResourceManager.Money = 50_000_000;
        var rivalStudios = (CompetitorAI)typeof(GameManager).GetField("_competitor", PrivateInstance).GetValue(game);
        foreach (var eligible in rivalStudios.OperatingStudios) eligible.Money = 50_000_000;
        Press(game, "U02Tab1");
        if (game.FindChild("U02OriginalTitle", true, false) is LineEdit title)
        {
            title.Text = "Meridian"; title.EmitSignal(LineEdit.SignalName.TextChanged, title.Text);
            var start = (Button)game.FindChild("U02StartOriginal", true, false);
            await Reveal(start);
            for (var node = start.GetParent(); node != null; node = node.GetParent())
                if (node is ScrollContainer scroll) scroll.ScrollVertical = 0;
            await Snap("第二方委制", game);
            if (!start.Disabled) { Press(game, "U02StartOriginal"); GD.Print($"U02 ORDER {game.ListOriginalProducts(EmpireFrame.Player).Length}"); }
            else GD.Print("U02 ORDER BLOCKED " + start.Text);
        }
        var competitor = (CompetitorAI)typeof(GameManager).GetField("_competitor", PrivateInstance).GetValue(game);
        var applicant = competitor.OperatingStudios.First();
        applicant.Money = 1_000_000;
        var release = new AIStudio.AIGameRelease { Name = "Meridian II", WorkSerial = 804, ReleaseMonth = game.GameMonth };
        applicant.Releases.Add(release);
        var submission = new GameProject { DesktopId = CompetitorAI.GetRivalWorkId(applicant, release), Name = release.Name, Platform = Platform.PC, Phase = DevPhase.ReadyToRelease, DevProgress = 1 };
        var storefront = typeof(GameManager).GetMethod("F02QuoteStore", PrivateInstance);
        var send = typeof(GameManager).GetMethod("F02Submit", PrivateInstance);
        void Submit(bool rework)
        {
            var q = (FixF02ReviewQuote)storefront.Invoke(game, new object[] { submission, applicant, "0", rework, false });
            if (!(bool)send.Invoke(game, new object[] { q, applicant, "publishing" })) throw new InvalidOperationException("Store application setup failed");
        }
        var initialPolicy = game.FixF02GetStorePolicy();
        if (!game.FixF02SetStorePolicy(initialPolicy with { Months = 2, MaxDefects = 8 })) throw new InvalidOperationException("Set up manual review period");
        Submit(false);
        void Commerce() => typeof(GameManager).GetMethod("ShowIndustryDesk", PrivateInstance).Invoke(game, new object[] { "commerce" });
        Commerce();
        if (game.FindChild("U02ReviewFee", true, false) is SpinBox fee)
        {
            await Reveal(fee); await Snap("商店审核政策", game);
            var old = game.FixF02GetStorePolicy(); fee.Value++;
            Press(game, "U02SavePolicy");
            if (game.FixF02GetStorePolicy().Certification != old.Certification + 1) throw new InvalidOperationException("Policy not applied");
            GD.Print($"U02 POLICY {old.Certification} -> {game.FixF02GetStorePolicy().Certification}");
            var accept = (Button)game.FindChild("U02StoreApprove", true, false);
            await Reveal(accept); await Snap("商店作品审核", game);
            Press(game, "U02StoreReturn");
            var returned = game.FixF02StoreApplications().Single(r => r.Quote.Work == submission.DesktopId);
            if (returned.At(game.GameMonth) != FixF02ReviewStatus.Rejected) throw new InvalidOperationException("Return not recorded");
            Submit(true);
            // Refresh through the policy action on the same workspace after the studio resubmits.
            ((SpinBox)game.FindChild("U02ReviewFee", true, false)).Value++;
            Press(game, "U02SavePolicy");
            Press(game, "U02StoreApprove");
            Press(game, "U02StoreDelist");
            var delisted = game.FixF02StoreApplications().Single(r => r.Quote.Work == submission.DesktopId);
            if (delisted.At(game.GameMonth) != FixF02ReviewStatus.Delisted) throw new InvalidOperationException("Delisting not recorded");
            GD.Print($"U02 REVIEW returned -> resubmitted -> approved -> {delisted.At(game.GameMonth)}; attempts {delisted.Quote.Attempt}");
        }
    }

    private async Task Reveal(Control control)
    {
        await Frames(5);
        for (var p = control.GetParent(); p != null; p = p.GetParent())
            if (p is ScrollContainer scroll) scroll.EnsureControlVisible(control);
    }

    private static void Press(Node scope, string name)
    {
        if (scope.FindChild(name, true, false) is not BaseButton button)
            throw new InvalidOperationException($"Button {name} not found under {scope.Name}");
        if (button.Disabled) throw new InvalidOperationException($"Button {name} disabled: {button.TooltipText}");
        button.EmitSignal(BaseButton.SignalName.Pressed);
    }

    private async Task<T> WaitFor<T>(Func<T> get, string description) where T : class
    {
        for (int i = 0; i < 300; i++)
        {
            if (get() is { } result) return result;
            await Frames(1);
        }
        throw new InvalidOperationException("Timed out waiting for " + description);
    }

    private async Task Frames(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(_tree, SceneTree.SignalName.ProcessFrame);
    }

    private async Task Snap(string screen, Node source)
    {
        await Frames(10);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        string path = System.IO.Path.Combine(_folder, $"{_language}-{screen}.png");
        var image = GetViewport().GetTexture().GetImage();
        var status = image.SavePng(path);
        GD.Print($"U02 SCREEN {_language} {screen} {image.GetWidth()}x{image.GetHeight()} {status} {Loc.CurrentLangCode}");
        if (status != Error.Ok) throw new InvalidOperationException(path);
        foreach (var label in source.FindChildren("*", "Label", owned: false).OfType<Label>())
        {
            if (!label.IsVisibleInTree() || string.IsNullOrWhiteSpace(label.Text)) continue;
            int line = label.GetLineCount();
            int visible = label.GetVisibleLineCount();
            if (line > visible)
                GD.Print($"U02 CLIP {_language} {screen} {label.Name} {visible}/{line} {label.GetGlobalRect()} {label.Text.Replace('\n', ' ')}");
            if (label.Text is "Disparado" || System.Text.RegularExpressions.Regex.IsMatch(label.Text, @"\{\d+(:[^}]*)?\}"))
                GD.Print($"U02 TOKEN {_language} {screen} {label.Name} {label.Text}");
        }
    }
}
