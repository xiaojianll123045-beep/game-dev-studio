#if DEBUG
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Godot;

public partial class EntrantCapitalCareer : Node
{
    private const BindingFlags Access = BindingFlags.Instance | BindingFlags.NonPublic;
    private const int EntryKey = 2;
    private GameManager _game;
    private object Call(string name, params object[] args) => typeof(GameManager).GetMethods(Access)
        .Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(_game, args);
    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    private static void Check(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }

    public override async void _Ready()
    {
        try {
            var args = OS.GetCmdlineUserArgs();
            string directory = args[0], mode = args[1];
            string slot = "user://entrant-capital.json";
            bool load = mode != "new";
            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = 1;
            Loc.Init();
            GlobalSettings.NewGame = !load;
            GlobalSettings.LoadGame = load;
            GlobalSettings.CustomSavePath = load ? slot : "";
            StudioSaveLibrary.ActivePath = load ? slot : null;
            GlobalSettings.TutorialCompleted = true;
            GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = GlobalSettings.AutoSaveEnabled = false;
            GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            if (load) File.Copy(Path.Combine(directory, mode + ".json"), ProjectSettings.GlobalizePath(slot), true);
            _game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            _game.SetIndustryReplaySeed(42423921);
            _game.Founder.HasCreated = !load;
            _game.Paused = true;
            await Frame();
            GetTree().Root.AddChild(_game);
            GetTree().CurrentScene = _game;
            for (int i = 0; i < 240 && (_game.Engines.Count == 0 || _game.UiLayer.FindChild("ToggleTime", true, false) == null); i++) await Frame();
            Check(_game.Engines.Count > 0 && _game.GameMonth == (load ? 1 : 0), "career did not open");
            _game.Paused = true;
            _game.CloseAll();
            var industry = (IndustryCampaignData)typeof(GameManager).GetProperty("Industry", Access).GetValue(_game);
            var ai = _game.GetNode<CompetitorAI>("CompetitorAI");
            var opening = industry.Competitors.EntryFunding[EntryKey];
            if (!load) {
                Check(industry.EntrantCapital == null && opening.Month == -1 && opening.Transferred == 0 && opening.Remaining > 0,
                    "parent cash should be present before entry");
                AdvanceMonth();
                industry.Competitors.ArrivalMonths[EntryKey] = _game.GameMonth;
                Call("ObserveMarketEntrants", _game.GameMonth - 1, false);
            }
            var firm = industry.Rivals.Firms.Single(f => f.EntrantKey == EntryKey);
            var studio = ai.Studios.Single(s => s.Name == firm.Name);
            var company = industry.Population.Active.Single(c => c.Name == studio.Name);
            var reserve = industry.Competitors.EntryFunding[EntryKey];
            var cashBook = company.CashBook;
            var paid = cashBook.Vouchers.Single(v => v.Kind == StudioCashKind.PaidIn);
            var wallet = studio.Wallet;
            var reserveBeforeRetry = industry.Competitors.EntryFunding[EntryKey];
            Call("ObserveMarketEntrants", _game.GameMonth - 1, false);
            Check(studio.Wallet == wallet && cashBook.Vouchers.Count(v => v.Kind == StudioCashKind.PaidIn) == 1 &&
                industry.Competitors.EntryFunding[EntryKey] == reserveBeforeRetry, "duplicate entry debit or credit");

            if (mode == "legacy") {
                Check(industry.EntrantCapital == null && firm.EntrantRecruitment == null && firm.EntrantCommerce == null,
                    "legacy funding or orders were replayed");
                Check(company.ParentId == -1 && firm.DistributionAccounts == 125 && firm.EnterpriseAccounts == 35 &&
                    firm.Sdk == .5 && firm.Adopted.Contains("subscription") && studio.EmployeeCount == 60 && paid.ExactAmount == null,
                    "legacy entry state was replaced");
                Check(studio.Wallet.Available == (decimal)reserve.Transferred, "legacy wallet changed on restore");
            } else {
                var transfer = industry.EntrantCapital.Journal.Single();
                decimal contribution = (decimal)reserve.Transferred;
                Check(reserve.Month == _game.GameMonth && opening.Opening == reserve.Transferred && reserve.Remaining == 0 &&
                    cashBook.Opening == 0 && studio.Wallet.Available == contribution && paid.ExactAmount == contribution,
                    "parent debit and subsidiary cash are not equal");
                Check(transfer.ParentId == company.ParentId && transfer.ParentId == company.Funding.InvestorId &&
                    transfer.SubsidiaryId == company.Id && transfer.EntrantKey == EntryKey && transfer.Month == reserve.Month,
                    "capital was posted to the wrong counterparty");
                Check(transfer.Postings.Length == 4 && transfer.Postings.Where(p => p.Account == EntrantCapitalAccount.Cash)
                    .Sum(p => p.Debit - p.Credit) == 0 && transfer.Postings.GroupBy(p => p.CompanyId)
                    .All(group => group.Sum(p => p.Debit) == contribution && group.Sum(p => p.Credit) == contribution) &&
                    transfer.SubsidiaryEquity == contribution && transfer.SubsidiaryLiability == 0, "unbalanced capital journal");
                Check(studio.EmployeeCount == 0 && studio.Fans == 0 && studio.Reputation == 0 &&
                    firm.EntrantRecruitment is { Hired: 0 } && firm.EntrantCommerce != null &&
                    firm.DistributionAccounts == 0 && firm.EnterpriseAccounts == 0 && firm.DistributionEntitlements == 0 &&
                    firm.Sdk == 0 && firm.Adopted.Count == 0 && firm.EmpireHoldings.Count == 0 && firm.DivestedLines.Count == 0,
                    "entry used unearned staff, accounts or capabilities");
                if (!load) SaveFixtures(slot, directory, studio.Name);
                GD.Print("ENTRANT_CAPITAL_RECEIPT " + JsonSerializer.Serialize(transfer));
            }
            if (load) {
                AdvanceMonth();
                Check(cashBook.Vouchers.Count(v => v.Kind == StudioCashKind.PaidIn) == 1 &&
                    (mode == "legacy" ? industry.EntrantCapital == null && firm.EntrantRecruitment == null :
                        industry.EntrantCapital.Journal.Count == 1), "another close replayed startup funding");
            }
            GD.Print("ENTRANT_CAPITAL_PASS " + mode);
            GetTree().Quit();
        } catch (Exception error) {
            GD.PrintErr("ENTRANT_CAPITAL_FAIL " + error);
            GetTree().Quit(1);
        }
    }

    private void AdvanceMonth()
    {
        int month = _game.GameMonth + 1;
        _game.MonthProgress = 0;
        Call("OnMonthEnd");
        Check(_game.GameMonth == month && _game.Kernel.Month == month, "month did not close");
    }

    private void SaveFixtures(string slot, string directory, string name)
    {
        Check((bool)Call("SaveGame", slot), "capital save rejected");
        string file = ProjectSettings.GlobalizePath(slot);
        File.Copy(file, Path.Combine(directory, "resume.json"), true);
        using var savedSlot = SaveFileIO.Read(slot);
        var damaged = JsonObject.Create(savedSlot.RootElement);
        damaged["industryCampaign"]["EntrantCapital"]["Journal"][0]["Postings"][1]["Credit"] = 1;
        const string invalid = "user://entrant-capital-invalid.json";
        File.WriteAllText(ProjectSettings.GlobalizePath(invalid), damaged.ToJsonString());
        Check(!SaveFileIO.Inspect(invalid, out _, out _), "accepted an unbalanced posting");
        var legacy = JsonObject.Create(savedSlot.RootElement);
        var campaign = legacy["industryCampaign"].AsObject();
        campaign.Remove("EntrantCapital");
        File.WriteAllText(ProjectSettings.GlobalizePath(invalid), legacy.ToJsonString());
        Check(!SaveFileIO.Inspect(invalid, out _, out _), "accepted a new subsidiary with missing capital journal");
        var company = campaign["Population"]["Active"].AsArray().Single(c => (string)c["Name"] == name);
        company["ParentId"] = -1;
        company["CashBook"]["Vouchers"][0].AsObject().Remove("ExactAmount");
        var firm = campaign["Rivals"]["Firms"].AsArray().Single(f => (string)f["Name"] == name).AsObject();
        firm.Remove("EntrantRecruitment");
        firm.Remove("EntrantCommerce");
        firm["DistributionAccounts"] = 125;
        firm["EnterpriseAccounts"] = 35;
        firm["Sdk"] = .5;
        firm["Adopted"] = new JsonArray(JsonValue.Create("subscription"));
        var studio = legacy["competitors"].AsArray().Single(s => (string)s["name"] == name);
        studio["empCount"] = 60;
        File.WriteAllText(Path.Combine(directory, "legacy.json"), legacy.ToJsonString());
    }
}
#endif
