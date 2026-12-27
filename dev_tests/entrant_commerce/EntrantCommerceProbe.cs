#if DEBUG
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;

public partial class EntrantCommerceProbe : Node
{
    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    public override async void _Ready()
    {
        try {
            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = 1;
            Loc.Init();
            GlobalSettings.NewGame = true;
            GlobalSettings.TutorialCompleted = true;
            GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = GlobalSettings.AutoSaveEnabled = false;
            GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            StudioSaveLibrary.ActivePath = null;
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.SetIndustryReplaySeed(42423921);
            game.Founder.HasCreated = true;
            game.Paused = true;
            await Frame();
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int i = 0; i < 240 && game.Engines.Count == 0; i++) await Frame();
            game.Paused = true;
            game.CloseAll();
            game.CheckEntrantCommerce();
            GD.Print("ENTRANT_COMMERCE_PASS");
            GetTree().Quit();
        } catch (Exception error) {
            GD.PrintErr("ENTRANT_COMMERCE_FAIL " + error);
            GetTree().Quit(1);
        }
    }
}

public partial class GameManager
{
    internal void CheckEntrantCommerce()
    {
        static void Check(bool condition, string detail)
        {
            if (!condition) throw new InvalidOperationException(detail);
        }

        var old = JsonSerializer.Deserialize<IndustryRivalFirm>("""
            {"EntrantKey":2,"DistributionAccounts":125,"DistributionEntitlements":200,"EnterpriseAccounts":35,
             "Sdk":0.5,"Adopted":["store","subscription","f2p"]}
            """);
        Check(old.EntrantCommerce == null && old.DistributionAccounts == 125 && old.DistributionEntitlements == 200 &&
            old.EnterpriseAccounts == 35 && old.Sdk == .5 && old.Adopted.Count == 3, "legacy distribution changed");
        GameMonth = 1;
        Industry.Competitors.ArrivalMonths[2] = GameMonth;
        ObserveMarketEntrants(0, false);
        var firm = MarketRivals.Firms.Single(f => f.EntrantKey == 2);
        var studio = RivalStudio(firm.Name);
        var legal = PopulationCompany(firm.Name);
        var commerce = firm.EntrantCommerce;
        SettleEntrantCommerce();
        Check(commerce != null && commerce.Channels.Trials.Count == 0 && commerce.Enterprise == null &&
            commerce.Server == ServerTier.None && firm.DistributionAccounts == 0 && firm.DistributionEntitlements == 0 &&
            firm.EnterpriseAccounts == 0 && firm.Sdk == 0 && firm.Adopted.Count == 0, "entry state was not empty");
        Check(!EntrantCanUseLegacyCommerceProject(firm, "copy", "store") && !EntrantCanUseLegacyCommerceProject(firm, "sdk", "") &&
            EntrantCanUseLegacyCommerceProject(old, "copy", "store"), "legacy routes bypass entrant settlement");

        // Fix staffing and market inputs. The scenario exercises the production signature, quote, commit and voucher paths.
        studio.EmployeeCount = 60;
        SyncPopulationJobs(legal, studio, firm);
        GameMonth++;
        var closedBeforeSigning = studio.Wallet;
        Sign();
        Check(!commerce.Orders.Any(o => o.Activity == "server" || o.Activity == "store" || o.Activity == "f2p"),
            "mid-game date bypassed digital technology requirements");
        commerce.Orders.Clear();
        var f2p = IndustryCommerceConcept.All.Single(idea => idea.Id == "f2p");
        var subscription = IndustryCommerceConcept.All.Single(idea => idea.Id == "subscription");
        var cloud = IndustryCommerceConcept.All.Single(idea => idea.Id == "cloud");
        Check(!CommerceWindow(f2p) && !CommerceWindow(subscription) && !CommerceWindow(cloud) &&
            !HostingTierAvailable(ServerTier.Cloud), "missing world technologies leave all modern routes closed");
        Teach("network.fixed_broadband");
        Teach("media.Digital");
        Teach("commerce.digital_payments");
        Check(CommerceWindow(f2p) && CommerceWindow(subscription) && !CommerceWindow(cloud) &&
            !HostingTierAvailable(ServerTier.Cloud), "digital payments open commerce but not cloud without virtualization");
        Teach("virt");
        Check(CommerceWindow(cloud) && HostingTierAvailable(ServerTier.Cloud), "virtualization opens cloud in the same month");
        Teach("office");
        Teach("compiler");
        AddTitle(false, 1);
        AddTitle(false, 2);
        AddTitle(false, 3);
        Sign();
        Check(commerce.Orders.Any(o => o.Activity == "games") && commerce.Orders.Any(o => o.Activity == "sdk") &&
            commerce.Orders.Any(o => o.Activity == "enterprise") && studio.Wallet == closedBeforeSigning && firm.Sdk == 0,
            "planning did not leave assets and cash unchanged");
        SettleEntrantCommerce();
        Check(studio.Wallet == closedBeforeSigning && commerce.Server == ServerTier.None, "same-month order settled early");
        GameMonth++;
        SettleEntrantCommerce();
        Check(PopulationPublishesGames(studio.Name) && commerce.Server == ServerTier.None &&
            commerce.Enterprise?.Products.Single().Users == 0 && firm.Sdk > 0 && firm.DistributionAccounts == 0,
            "department, enterprise and SDK did not settle in sequence");
        CheckDebit("commerce/games/setup", 15000);
        CheckDebit("commerce/enterprise", EmpireState.SoftwareLaunchCost(EmpireRules.Value.Products.Single(p => p.Id == "office")));
        Check(legal.CashBook.Vouchers.Any(v => v.Month == GameMonth && v.Source == IndustryReplay.StudioKey("commerce/sdk") && v.Amount < 0), "SDK debit missing");
        Sign();
        Check(commerce.Orders.Any(o => o.Activity == "server"), "funded game department did not sign server");
        GameMonth++;
        SettleEntrantCommerce();
        Check(commerce.Server == ServerTier.Basic, "the server order did not settle");
        CheckDebit("commerce/server/setup", ServerData.Data[ServerTier.Basic].PurchaseCost);
        var freeTitle = AddTitle(true, 4);
        Check(EntrantCanLaunchFreeTitle(studio) && freeTitle is { PriceModel: PriceModel.Free, OnlineServices: true }, "free title cannot use paid hosting");
        Sign();
        Check(commerce.Orders.Any(o => o.Activity == "store") && commerce.Orders.Any(o => o.Activity == "f2p") &&
            !commerce.Orders.Any(o => o.Activity == "subscription"), "store, f2p or subscription signed out of sequence");
        GameMonth++;
        SettleEntrantCommerce();
        Check(firm.Adopted.SetEquals(["store", "f2p"]) && firm.DistributionAccounts == 0,
            "paid setup granted accounts before service");
        CheckDebit("commerce/store/setup", IndustryCommerceConcept.All.Single(c => c.Id == "store").Setup);
        CheckDebit("commerce/f2p/setup", IndustryCommerceConcept.All.Single(c => c.Id == "f2p").Setup);
        GameMonth++;
        SettleEntrantCommerce();
        Check(firm.DistributionAccounts >= 100 && firm.DistributionEntitlements >= firm.DistributionAccounts && firm.EnterpriseAccounts > 0 &&
            commerce.Channels.Trials["f2p"].Customers > 0, "shared quotations did not acquire accounts from real sale inputs");
        Sign();
        Check(commerce.Orders.Any(o => o.Activity == "subscription"), "funded shop and catalogue did not permit subscription");
        var saved = JsonSerializer.Serialize(firm);
        var restored = JsonSerializer.Deserialize<IndustryRivalFirm>(saved);
        Check(JsonSerializer.Serialize(restored) == saved, "assets or signed orders changed on round-trip");
        MarketRivals.Firms[MarketRivals.Firms.IndexOf(firm)] = restored;
        firm = restored;
        commerce = restored.EntrantCommerce;
        GameMonth++;
        SettleEntrantCommerce();
        Check(firm.Adopted.Contains("subscription"), "restored order did not settle");
        CheckDebit("commerce/subscription/setup", IndustryCommerceConcept.All.Single(c => c.Id == "subscription").Setup);
        int vouchers = legal.CashBook.Vouchers.Count;
        SettleEntrantCommerce();
        Check(legal.CashBook.Vouchers.Count == vouchers && studio.Wallet == legal.CashBook.ReplayWallet(),
            "repeat close double-posted or cash ledger does not replay");
        GD.Print($"ENTRANT_COMMERCE_RESULT distribution={firm.DistributionAccounts:F2} enterprise={firm.EnterpriseAccounts} sdk={firm.Sdk:F6} vouchers={vouchers}");

        void Sign()
        {
            KernelPhase = IndustryKernelPhase.Rivals;
            try { IndexRivalDecisionRoster(); SignEntrantCommerce(new()); }
            finally { KernelPhase = null; }
        }

        void Teach(string id)
        {
            if (WorldTechnology.IsAvailable(id)) return;
            foreach (string pre in WorldTechCatalog.PrerequisitesFor(id)) Teach(pre);
            WorldTechnology.Record(new(id, PlayerTechCompany, WorldTechEvidenceKind.Actual, "ai_research", GameMonth, "test/" + id));
        }

        GameProject AddTitle(bool free, int serial)
        {
            var title = new AIStudio.AIGameRelease {
                Name = "Catalogue " + serial, WorkSerial = serial, ReleaseMonth = GameMonth, Sales = 10000, Score = 70,
                MarketSales = new() { Account = new(), FreeToPlay = free, Quality = 70, Review = 70, Lifetime = 18 }
            };
            for (int month = GameMonth; month <= GameMonth + 12; month++) {
                title.MarketSales.Account.Receipts.Add(new(month, month - GameMonth, 1, 1, 1, 0, 1, 1, 1, 1,
                    10000, 100000, 75000, "", 1));
            }
            studio.Releases.Add(title);
            return new StudioGameSeller(this, _competitor, studio, title).Product();
        }

        void CheckDebit(string source, double amount) => Check(legal.CashBook.Vouchers.Any(v => v.Month == GameMonth &&
            v.Source == IndustryReplay.StudioKey(source) && v.ExactAmount == -(decimal)amount), "missing paid quote " + source);
    }
}
#endif
