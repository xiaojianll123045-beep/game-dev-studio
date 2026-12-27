#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Godot;

public partial class PoachingCareer : Node
{
    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    public override async void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            string output = args[0];
            Directory.CreateDirectory(output);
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
            game.EnableIndustryHeadless();
            game.SetIndustryReplaySeed(seed);
            game.Founder.HasCreated = game.Paused = true;
            await Frame();
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int frame = 0; frame < 180 && game.Engines.Count == 0; frame++) await Frame();
            game.CheckPoachingCareer(output);
            GetTree().CurrentScene = this;
            game.QueueFree();
            await Frame();
            GD.Print("POACHING_PASS");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr("POACHING_FAIL " + error);
            GetTree().Quit(1);
        }
    }
}

public partial class GameManager
{
    internal void CheckPoachingCareer(string output)
    {
        static void Check(bool pass, string step)
        {
            if (!pass) throw new InvalidOperationException(step);
            GD.Print("POACHING_CHECK " + step);
        }
        _tutorialMgr.SkipAll();
        _res.Money = 5_000_000;
        OnMonthEnd();
        const string aiTech = "cross_v1", playerTech = "verified";
        var studios = _competitor.OperatingStudios.Where(CanOfferRivalTechnology).Where(s => s.EmployeeCount >= 2)
            .OrderBy(s => s.Name, StringComparer.Ordinal).Take(2).ToArray();
        Check(studios.Length == 2, "two rival employers");
        var (seller, buyer) = (studios[0], studios[1]);
        string sellerKey = TechParty(seller), buyerKey = TechParty(buyer);
        if (buyer.Wallet.Available < 5_000_000m)
            buyer.PostCash(5_000_000d - (double)buyer.Wallet.Available, StudioCashKind.PaidIn, "fixture/poaching");
        string candidateName = "Poaching Regression Scientist";
        string contract = "scientist/" + candidateName;
        seller.SignStaff(contract, 21_000, IndustryDepartment.Research);
        var incumbent = Recruitment.AdoptIncumbent(seller.Name, GameMonth, TalentMarketDomain.Languages, 4, 21_000, candidateName, contract);
        Check(Recruitment.UpdateIncumbent(seller.Name, incumbent with { ResearchAccess = [new(sellerKey, aiTech)] }),
            "rival scientist has documented access to the source research");
        var scientist = new IndustryRivalScientist { Name = candidateName, Employer = seller.Name, Start = RivalQuarter, Career = 120 };
        MarketRivals.Scientists.Add(scientist);
        var aiOrigin = new WorldTechEvidence(aiTech, sellerKey, WorldTechEvidenceKind.Actual, "fixture_research", GameMonth, "fixture/poach/ai");
        var playerOrigin = new WorldTechEvidence(playerTech, PlayerTechCompany, WorldTechEvidenceKind.Actual, "fixture_research", GameMonth, "fixture/poach/player");
        WorldTechnology.Record(aiOrigin);
        WorldTechnology.Record(playerOrigin);
        int sellerStaff = seller.EmployeeCount, buyerStaff = buyer.EmployeeCount;
        double expected = TalentHrRules.DiffusionIncrement(0, 0);
        float priorPlayerWork = _techMgr.ResearchProgress.GetValueOrDefault(aiTech);
        float requiredWork = TechTreeData.AllTech[aiTech].RequiredManMonths;
        Check(!WorldTechnology.CanUse(PlayerTechCompany, aiTech) && !WorldTechnology.CanUse(buyerKey, playerTech) &&
            priorPlayerWork / requiredWork + expected < 1, "both transfers start below research completion");
        static bool Near(double a, double b) => Math.Abs(a - b) < 0.000001;

        Check(_roomMgr.FreeWorkstations > 0 || _roomMgr.OrderIndustryWorkstation(), "player has a workstation for the hire");
        Check(SignIndustryScientist(scientist, 180_000), "player signs rival scientist");
        var employee = _empMgr.Employees.Single(e => e.Id == scientist.EmployeeId);
        int id = employee.Id;
        Check(seller.EmployeeCount == sellerStaff - 1 && seller.Payroll.Contracts.All(c => c.Source != "scientist/" + candidateName) &&
            scientist.Employer == RivalPlayer && employee.IsChiefArchitect, "AI staffing and payroll contract removed");
        Check(Near((_techMgr.ResearchProgress[aiTech] - priorPlayerWork) / requiredWork, expected) &&
            !WorldTechnology.HasAcquired(PlayerTechCompany, aiTech), "player receives configured work only");

        var team = _teamMgr.CreateTeam("Poaching Regression Lab", new List<Employee> { employee }, employee);
        Check(team.Members.Contains(employee), "assign hired employee to a player team");
        AttestPlayerResearchers(playerTech, new[] { employee });
        Gov.EliteService[id] = 12;
        MarketRivals.ProcessStaff[id] = new(1, 1);
        Crisis.Deals.Add(new() { Kind = "finance", Month = GameMonth });
        Check(OfferStaffRetention(employee, PayReason.Rival, buyer.Name, 45_000), "ordinary rival salary offer queued");
        var request = _studioEvents.Single(e => e.Key == $"salary-review:{GameMonth}");
        var form = new VBoxContainer();
        try
        {
            request.BuildForm(form);
            var card = form.FindChildren("*", "Label", true, false).OfType<Label>()
                .Single(label => label.Text == employee.DisplayName).GetParent();
            var decline = card.GetChildren().OfType<Button>().Single(button => button.Text == Loc.Tr("evt.salary_refuse"));
            // The first poaching outcome from this detached seed is below the minimum success chance.
            using var outcome = new IndustryReplay.Detached(8);
            decline.EmitSignal(BaseButton.SignalName.Pressed);
        }
        finally { form.Free(); }
        Crisis.Deals.RemoveAt(Crisis.Deals.Count - 1);
        Check(!_empMgr.Employees.Any(e => e.Id == id) && !_teamMgr.Teams.Any(t => t.Members.Any(e => e.Id == id)) &&
            !Gov.EliteService.ContainsKey(id) && !MarketRivals.ProcessStaff.ContainsKey(id), "player roster, team and employee-specific records removed");
        Check(buyer.EmployeeCount == buyerStaff + 1 && buyer.Payroll.Contracts.Any(c => c.Source == "scientist/" + candidateName) &&
            scientist.Employer == buyer.Name && scientist.EmployeeId == 0 && Industry.PoachedStaff.Single().Person.GetProperty("id").GetInt32() == id,
            "AI receives the same person and a payroll contract");
        var project = new IndustryCompetitorProject("research", "compiler", GameMonth - 1, GameMonth + 3, 100_000, 80_000, 0, false) { SignedPilotRoute = playerTech };
        Check(Near(PoachingResearchProgress(buyerKey, playerTech), expected) && Near(RivalPoachingResearchWork(buyer, project) / project.Budget, expected) &&
            RivalPoachingResearchWork(buyer, project with { SignedPilotRoute = "carbon" }) == 0 &&
            !WorldTechnology.HasAcquired(buyerKey, playerTech), "AI project receives equal work only for the matching technology");
        GD.Print($"POACHING_FRACTION player={PoachingResearchProgress(PlayerTechCompany, aiTech):P0} ai={PoachingResearchProgress(buyerKey, playerTech):P0}");
        Check(WorldTechnology.FirstEvidence(aiTech) == aiOrigin && WorldTechnology.FirstEvidence(playerTech) == playerOrigin &&
            Industry.PoachingResearchCredits.Count == 2 && WorldTechnology.ToSave().Evidence.Count(e => e.Source == PoachingEvidenceSource) == 2,
            "one partial receipt per transfer and origins remain intact");
        Check(!TrySettleIndustryPoachingDeparture(employee, buyer, buyer.Name, 45_000, 0) && Industry.PoachingResearchCredits.Count == 2,
            "repeat departure cannot add progress or payroll");

        string current = Path.Combine(output, "settled.json");
        Check(SaveGame(current) && LoadGame(current), "settled career saves and loads");
        Check(Near((_techMgr.ResearchProgress[aiTech] - priorPlayerWork) / requiredWork, expected) &&
            Near(PoachingResearchProgress(buyerKey, playerTech), expected) && Industry.PoachedStaff.Single().Contract == "scientist/" + candidateName,
            "both credits and transferred person survive reload");
        using var savedSlot = SaveFileIO.Read(current);
        var payload = JsonObject.Create(savedSlot.RootElement);
        payload["industryCampaign"].AsObject().Remove("PoachingResearchCredits");
        string tampered = Path.Combine(output, "missing-credit.json");
        System.IO.File.WriteAllText(tampered, payload.ToJsonString());
        Check(!LoadGame(tampered), "versioned receipt without its credit is rejected");
        payload["industryCampaign"].AsObject().Remove("PoachedStaff");
        foreach (var row in payload["worldTech"]["evidence"].AsArray().Where(r => (string)r["source"] == "poaching").ToArray())
            row["evidenceId"] = (string)row["companyId"] == PlayerTechCompany ? "hire/legacy/" + id : "departure/legacy/" + id;
        string legacy = Path.Combine(output, "legacy.json");
        System.IO.File.WriteAllText(legacy, payload.ToJsonString());
        Check(LoadGame(legacy) && Industry.PoachedStaff == null && Industry.PoachingResearchCredits == null &&
            Near((_techMgr.ResearchProgress[aiTech] - priorPlayerWork) / requiredWork, expected) &&
            PoachingResearchProgress(buyerKey, playerTech) == 0, "legacy receipt remains history and existing player work is preserved");
    }
}
#endif
