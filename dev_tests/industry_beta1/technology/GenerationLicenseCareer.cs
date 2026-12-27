#if DEBUG
using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Godot;

public partial class GenerationLicenseCareer : Node
{
    public override async void _Ready()
    {
        try {
            string output = OS.GetCmdlineUserArgs().Single();
            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = 1;
            Loc.Init();
            GlobalSettings.IndustryCareerStarted = GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = false;
            GlobalSettings.TutorialCompleted = true;
            GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
            GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            GlobalSettings.CustomSavePath = "";
            StudioSaveLibrary.ActivePath = null;
            const ulong seed = 198001;
            GD.Seed(seed);
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.SetCareerOpening(2000, "NA", "5000000");
            game.SetIndustryReplaySeed(seed);
            game.Founder.HasCreated = game.Paused = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int i = 0; i < 180 && game.Engines.Count == 0; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            game.CheckGenerationLicenseCareer(output);
            GetTree().CurrentScene = this;
            game.QueueFree();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GD.Print("GENERATION_LICENSE_PASS");
            GetTree().Quit();
        } catch (Exception error) { GD.PrintErr("GENERATION_LICENSE_FAIL " + error); GetTree().Quit(1); }
    }
}

public partial class GameManager
{
    internal void CheckGenerationLicenseCareer(string output)
    {
        static void Check(bool ok, string detail) {
            if (!ok) throw new InvalidOperationException(detail);
            GD.Print("GENERATION_LICENSE_CHECK " + detail);
        }
        _tutorialMgr.SkipAll();
        OnMonthEnd();
        OpenFile("app:industry");
        Button ButtonWith(string text) => GetTree().Root.FindChildren("*", "Button", true, false).OfType<Button>()
            .Last(b => b.Text == text && b.IsVisibleInTree() && !b.Disabled);
        ButtonWith(Loc.Tr("industry.tab.technology")).EmitSignal(BaseButton.SignalName.Pressed);
        int generation = IndustryTech.Generation - 1;
        int fee = IndustryTechnologyState.Royalty(generation, false);
        int term = IndustryTechnologyState.ContractMonths(false);
        int flagshipFee = IndustryTechnologyState.Royalty(generation + 1, true);
        string opening = Path.Combine(output, "opening.json");
        Check(SaveGame(opening), "save before licensing");
        ButtonWith(TechFormat("license_frontier", generation + 1, flagshipFee, IndustryTechnologyState.ContractMonths(true)))
            .EmitSignal(BaseButton.SignalName.Pressed);
        OnMonthEnd();
        Check(IndustryTech.License is { Frontier: true, BuyerCompanyId: > 0 } flagship && IndustryTech.TotalRoyalties == flagshipFee &&
            PopulationById(flagship.BuyerCompanyId.Value).CashBook.Vouchers.Any(v => v.Kind == StudioCashKind.Royalty && v.Amount == -flagshipFee) &&
            _res.Cashbook.Any(e => e.ReasonKey == "industry.tech.tx.royalty" && e.Detail == flagship.Buyer && e.Amount == flagshipFee),
            $"frontier desk and monthly close settle {flagshipFee} on both sides");
        CloseAll();
        Check(LoadGame(opening), "reload before signing previous generation");
        OpenFile("app:industry");
        ButtonWith(Loc.Tr("industry.tab.technology")).EmitSignal(BaseButton.SignalName.Pressed);
        ButtonWith(TechFormat("license_previous", generation, fee, term)).EmitSignal(BaseButton.SignalName.Pressed);
        var signed = IndustryTech.License;
        Check(signed is { Frontier: false, BuyerCompanyId: > 0 } && signed.BuyerCompanyId == CompetitorCompanyId(signed.Buyer) &&
            signed.Generation == generation && IndustryTech.TotalRoyalties == 0, "ordinary desk signs previous generation with company ID");
        CloseAll();
        string slot = Path.Combine(output, "signed.json");
        Check(SaveGame(slot), "save signed contract");
        using var savedSlot = SaveFileIO.Read(slot);
        var old = JsonObject.Create(savedSlot.RootElement);
        var technology = old["industryCampaign"]["Technology"].AsObject();
        technology["License"].AsObject().Remove("BuyerCompanyId");
        technology.Remove("LastSettledMonth");
        technology["TotalRoyalties"] = 23;
        string legacy = Path.Combine(output, "legacy.json");
        File.WriteAllText(legacy, old.ToJsonString());
        Check(LoadGame(legacy) && IndustryTech.LastSettledMonth == GameMonth && IndustryTech.TotalRoyalties == 23, "name-only save keeps historical receipts and saved month");
        AIStudio Buyer() => RivalStudio(signed.Buyer);
        IndustryRivalFirm Firm() => FindRivalFirm(signed.Buyer);
        int Receipts() => _res.Cashbook.Count(e => e.ReasonKey == "industry.tech.tx.royalty" && e.Detail == signed.Buyer);
        float buyerCash = Buyer().Money, playerCash = _res.Money;
        double buyerPerformance = Firm().Performance;
        KernelAfterFinanceProbe = () => throw new InvalidOperationException("generation license rollback");
        try { OnMonthEnd(); throw new InvalidOperationException("missing month fault"); }
        catch (InvalidOperationException ex) when (ex.Message == "generation license rollback") { }
        finally { KernelAfterFinanceProbe = null; }
        Check(GameMonth == signed.StartedMonth && IndustryTech.License.BuyerCompanyId == null &&
            IndustryTech.TotalRoyalties == 23 && Receipts() == 0 && buyerCash == Buyer().Money && playerCash == _res.Money &&
            Firm().Performance == buyerPerformance, "month rollback restores both wallets, contract identity and performance");
        OnMonthEnd();
        Check(IndustryTech.License.BuyerCompanyId == signed.BuyerCompanyId && IndustryTech.TotalRoyalties == 23 + fee && Receipts() == 1 &&
            _res.Cashbook.Last(e => e.ReasonKey == "industry.tech.tx.royalty").Amount == fee &&
            PopulationById(signed.BuyerCompanyId.Value).CashBook.Vouchers.Any(v => v.Month == GameMonth && v.Kind == StudioCashKind.Royalty && v.Source == RivalPlayer && v.Amount == -fee),
            $"normal monthly close migrates buyer and posts matching {fee} debit and credit");
        string paid = Path.Combine(output, "paid.json");
        Check(SaveGame(paid) && LoadGame(paid) && IndustryTech.License.BuyerCompanyId == signed.BuyerCompanyId, "migrated ID survives save and reload");
        TickIndustryTechnology();
        Check(Receipts() == 1 && IndustryTech.TotalRoyalties == 23 + fee, "same-month retry adds no royalty");

        void CloseProbe(int due, string label, int gap = 1) {
            var buyer = Buyer(); var firm = Firm();
            float payer = buyer.Money, seller = _res.Money, expense = buyer.QuarterLicenseExpense;
            double royalties = IndustryTech.TotalRoyalties;
            int before = Receipts();
            var license = IndustryTech.License;
            firm.Performance = signed.BuyerTarget * .25;
            firm.Sdk = signed.LicensedSdk * .25;
            double perf = firm.Performance, sdk = firm.Sdk;
            var world = WorldTechnology.Snapshot();
            GameMonth += gap;
            TickIndustryTechnology();
            Check(buyer.Money == payer - due && _res.Money == seller + due && buyer.QuarterLicenseExpense == expense + due &&
                IndustryTech.TotalRoyalties == royalties + due && Receipts() == before + (due > 0 ? 1 : 0) &&
                firm.Performance == perf + (due > 0 ? (license.BuyerTarget - perf) * .012 : 0) &&
                firm.Sdk == sdk + (due > 0 ? (license.LicensedSdk - sdk) * .012 : 0) && WorldTechnology.Snapshot().SequenceEqual(world), label);
        }
        float available = Buyer().Money;
        Buyer().PostCash(-available, StudioCashKind.Expense, "fixture/reserve");
        CloseProbe(0, "unaffordable month pays and delivers zero");
        Buyer().PostCash(available, StudioCashKind.PaidIn, "fixture/restore");
        IndustryTech.License = IndustryTech.License with { Buyer = "obsolete display name" };
        CloseProbe(fee, "solvent buyer resumes by ID without charging skipped months", 2);
        IndustryTech.License = IndustryTech.License with { Buyer = signed.Buyer, BuyerCompanyId = int.MaxValue };
        CloseProbe(0, "unknown ID cannot debit the studio named in the contract");
        IndustryTech.License = signed with { BuyerCompanyId = null, Buyer = "" };
        CloseProbe(0, "anonymous legacy agreement earns zero");
        IndustryTech.License = signed with { BuyerTarget = 0 };
        CloseProbe(0, "missing performance target delivers nothing");
        IndustryTech.License = signed;
        Firm().Parent = RivalPlayer;
        CloseProbe(0, "acquired buyer no longer settles");
        Firm().Parent = "";
        GameMonth = signed.StartedMonth + term - 2;
        IndustryTech.LastSettledMonth = GameMonth;
        CloseProbe(fee / 24, "last payable month settles its tapered fee");
        CloseProbe(0, "expiry month pays and delivers zero");
        Check(IndustryTech.License == null && IndustryTech.LastLicensedGeneration == generation, "expired generation stays exhausted");
    }
}
#endif
