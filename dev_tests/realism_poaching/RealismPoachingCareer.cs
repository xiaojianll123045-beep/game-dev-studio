#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Godot;

public partial class RealismPoachingCareer : Node
{
    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    public override async void _Ready()
    {
        try
        {
            string output = OS.GetCmdlineUserArgs().Single();
            Directory.CreateDirectory(output);
            // Match the fixed-seed opening used by the existing world_tech_poaching career.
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
            if (game.Engines.Count == 0) throw new InvalidOperationException("Career did not finish opening");
            game.CheckRealismPoaching(output);
            GetTree().CurrentScene = this;
            game.QueueFree();
            await Frame();
            GD.Print("REALISM_POACHING_PASS");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr("REALISM_POACHING_FAIL " + error);
            GetTree().Quit(1);
        }
    }
}

public partial class GameManager
{
    internal void CheckRealismPoaching(string output)
    {
        static void Check(bool pass, string step)
        {
            if (!pass) throw new InvalidOperationException(step);
            GD.Print("REALISM_POACHING_CHECK " + step);
        }

        static void Share(double actual, double expected, string step) =>
            Check(Math.Abs(actual - expected) < 1e-6, FormattableString.Invariant($"{step} (expected {expected:R}, got {actual:R})"));

        const string aiTech = "cross_v1";
        const string playerTech = "verified";
        const string candidateName = "Poaching Regression Scientist";
        const string contract = "scientist/" + candidateName;
        _tutorialMgr.SkipAll();
        _res.Money = 5_000_000;
        OnMonthEnd();
        int month = GameMonth;
        var studios = _competitor.OperatingStudios.Where(CanOfferRivalTechnology).Where(s => s.EmployeeCount >= 2)
            .OrderBy(s => s.Name, StringComparer.Ordinal).Take(2).ToArray();
        Check(studios.Length == 2, "opening has two independent employers");
        var (seller, buyer) = (studios[0], studios[1]);
        string sellerName = seller.Name, buyerName = buyer.Name;
        string sellerKey = TechParty(seller), buyerKey = TechParty(buyer);
        buyer.Money = 5_000_000;
        seller.LastQuarterProfit = -1;  // Makes this employed candidate eligible in the talent market.
        seller.SignStaff(contract, 21_000, IndustryDepartment.Research);
        var scientist = new IndustryRivalScientist { Name = candidateName, Employer = sellerName, Start = RivalQuarter, Career = 120 };
        MarketRivals.Scientists.Add(scientist);
        int sellerStaff = seller.EmployeeCount, buyerStaff = buyer.EmployeeCount, playerStaff = _empMgr.Employees.Count;
        Check(_roomMgr.FreeWorkstations > 0 || _roomMgr.OrderIndustryWorkstation(), "player has a workstation for the hire");
        Check(CanHireRivalScientist(scientist), "employed candidate meets talent-market requirements");

        var aiOrigin = new WorldTechEvidence(aiTech, sellerKey, WorldTechEvidenceKind.Actual, "fixture_research", month, "fixture/poach/ai");
        var playerOrigin = new WorldTechEvidence(playerTech, PlayerTechCompany, WorldTechEvidenceKind.Actual, "fixture_research", month, "fixture/poach/player");
        Check(WorldTechnology.Record(aiOrigin) && WorldTechnology.Record(playerOrigin), "both research origins recorded");
        var aiFirst = WorldTechnology.FirstEvidence(aiTech);
        var playerFirst = WorldTechnology.FirstEvidence(playerTech);
        Check(!WorldTechnology.HasAcquired(PlayerTechCompany, aiTech) && !WorldTechnology.HasAcquired(buyerKey, playerTech),
            "neither buyer owns the source technology at baseline");
        double expected = JsonNode.Parse(Godot.FileAccess.GetFileAsString("res://scripts/world_tech/poaching.json"))["researchFraction"].GetValue<double>();
        Check(expected is > 0 and < 1, "JSON specifies a partial research share");
        double required = TechTreeData.AllTech[aiTech].RequiredManMonths;
        float priorPlayerWork = _techMgr.ResearchProgress.GetValueOrDefault(aiTech);
        double priorRivalShare = PoachingResearchProgress(buyerKey, playerTech);
        Check((priorPlayerWork / required + expected) < 1 && priorRivalShare + expected < 1, "both research grants fit below completion");

        Check(TryHireRivalScientist(scientist), "player hires through the talent market");
        var employee = _empMgr.Employees.Single(e => e.Id == scientist.EmployeeId);
        int id = employee.Id;
        Check(seller.EmployeeCount == sellerStaff - 1 && seller.Payroll.Contracts.All(c => c.Source != contract) &&
            _empMgr.Employees.Count == playerStaff + 1 && scientist.Employer == RivalPlayer &&
            employee.Name == candidateName && employee.IsChiefArchitect, "AI releases its payroll seat and player receives the scientist");
        Share((_techMgr.ResearchProgress[aiTech] - priorPlayerWork) / required, expected, "player receives configured research work");
        var hireCredit = Industry.PoachingResearchCredits.Single();
        var hireReceipts = WorldTechnology.Snapshot();
        float hiredWork = _techMgr.ResearchProgress[aiTech];
        var playerCash = _res.Money;
        Check(!TryHireRivalScientist(scientist) && GameMonth == month && _res.Money == playerCash &&
            _empMgr.Employees.Count == playerStaff + 1 && seller.EmployeeCount == sellerStaff - 1 &&
            Industry.PoachingResearchCredits.SequenceEqual(new[] { hireCredit }) && WorldTechnology.Snapshot().SequenceEqual(hireReceipts) &&
            _techMgr.ResearchProgress[aiTech] == hiredWork, "same-month recruitment replay changes no cash, roster or research");

        var team = _teamMgr.CreateTeam("Poaching Regression Lab", new List<Employee> { employee }, employee);
        Check(team.Members.Contains(employee) && team.Captain == employee, "scientist has a player team and captaincy before leaving");
        employee.MonthsEmployed = 12;
        Gov.EliteService[id] = 12;
        MarketRivals.ProcessStaff[id] = new(1, 1);
        const float outsidePay = 45_000;
        Check(OfferStaffRetention(employee, PayReason.Rival, buyerName, outsidePay), "rival offer opens a retention negotiation");
        var request = _studioEvents.Single(e => e.Key == $"resignation:{id}");
        var submit = request.Options.Single(option => option.Label == Loc.Tr("pay_request.submit"));
        var form = new VBoxContainer();
        try
        {
            request.BuildForm(form);
            var input = form.FindChildren("SalaryRaiseAmount", "LineEdit", true, false).OfType<LineEdit>().Single();
            input.Text = "0";
            input.EmitSignal(LineEdit.SignalName.TextChanged, input.Text);
            Check(submit.Available?.Invoke() == true && submit.Apply(), "submit the current salary and let the rival sign the scientist");
        }
        finally { form.Free(); }

        var project = new IndustryCompetitorProject("research", "compiler", month, month + 3, 100_000, 80_000, 0, false)
            { SignedPilotRoute = playerTech };
        void CheckSettled()
        {
            var currentSeller = RivalStudio(sellerName);
            var currentBuyer = RivalStudio(buyerName);
            var currentScientist = MarketRivals.Scientists.Single(s => s.Name == candidateName);
            Check(GameMonth == month && _empMgr.Employees.Count == playerStaff && !_empMgr.Employees.Any(e => e.Id == id) &&
                !_teamMgr.Teams.Any(t => t.Members.Any(e => e.Id == id) || t.Captain?.Id == id) &&
                !Gov.EliteService.ContainsKey(id) && !MarketRivals.ProcessStaff.ContainsKey(id) &&
                _empMgr.Departures.Count(d => d.Id == id && d.Month == month && d.TeamName == team.Name) == 1,
                "player loses the employee, team role and employee-specific registers");
            var paid = currentBuyer.Payroll.Contracts.Single(c => c.Source == contract);
            var moved = Industry.PoachedStaff.Single(s => s.Contract == contract);
            var profile = DeserializeEmp(moved.Person);
            Check(currentSeller.EmployeeCount == sellerStaff - 1 && currentSeller.Payroll.Contracts.All(c => c.Source != contract) &&
                currentBuyer.EmployeeCount == buyerStaff + 1 && paid.Count == 1 && paid.Salary == outsidePay && paid.Department == IndustryDepartment.Research &&
                currentScientist.Employer == buyerName && currentScientist.EmployeeId == 0 && moved.Studio == buyerName &&
                profile.Id == id && profile.Name == candidateName && profile.IsChiefArchitect &&
                profile.GetSkillLevel(SkillType.Program) == employee.GetSkillLevel(SkillType.Program) && profile.Salary == outsidePay &&
                string.IsNullOrEmpty(profile.TeamName) && !profile.IsCaptain && profile.MonthsEmployed == 0 && profile.PendingRaise == null && !profile.ConsideringOffer,
                "AI receives the same person and one payroll contract, without the old employer's team or offer state");

            var credits = Industry.PoachingResearchCredits;
            Check(credits.Count == 2 && credits.All(c => c.EmployeeId == id && c.Month == month) && credits.Contains(hireCredit) &&
                hireCredit.Seller == sellerKey && hireCredit.Buyer == PlayerTechCompany && hireCredit.TechId == aiTech,
                "same career and month contain exactly one research grant in each direction");
            var departure = credits.Single(c => c.Seller == PlayerTechCompany && c.Buyer == buyerKey && c.TechId == playerTech);
            Share(hireCredit.Fraction, expected, "player ledger matches the JSON share");
            Share(departure.Fraction, hireCredit.Fraction, "AI and player ledger shares are equal");
            Share((_techMgr.ResearchProgress[aiTech] - priorPlayerWork) / required, expected, "player research delta is preserved");
            Share(PoachingResearchProgress(buyerKey, playerTech) - priorRivalShare, expected, "AI receives configured research work");
            Share(RivalPoachingResearchWork(currentBuyer, project) / project.Budget - priorRivalShare, expected, "AI can apply the share to its matching project");
            Check(RivalPoachingResearchWork(currentBuyer, project with { SignedPilotRoute = "carbon" }) == 0 &&
                !WorldTechnology.HasAcquired(PlayerTechCompany, aiTech) && !WorldTechnology.HasAcquired(buyerKey, playerTech),
                "research credit neither completes the technology nor contributes to a different project");
            var receipts = WorldTechnology.Snapshot().Where(r => r.Source == "poaching").ToArray();
            Check(receipts.Length == 2 && credits.All(c => receipts.Count(r => r.Kind == WorldTechEvidenceKind.PartialProgress &&
                    r.TechId == c.TechId && r.CompanyId == c.Buyer && r.SourceCompanyId == c.Seller && r.Month == c.Month) == 1) &&
                WorldTechnology.FirstEvidence(aiTech) == aiFirst && WorldTechnology.FirstEvidence(playerTech) == playerFirst,
                "each grant has one partial receipt and both technology origins survive");
        }

        CheckSettled();
        var buyerCash = buyer.Money;
        var settledReceipts = WorldTechnology.Snapshot();
        Check(!submit.Apply() && !OfferStaffRetention(employee, PayReason.Rival, buyerName, outsidePay) &&
            buyer.Money == buyerCash && WorldTechnology.Snapshot().SequenceEqual(settledReceipts),
            "same-month inbox replay changes no cash or evidence");
        CheckSettled();

        string slot = Path.Combine(output, "settled.json");
        Check(SaveGame(slot) && LoadGame(slot), "settled career saves and reloads");
        CheckSettled();
        Check(WorldTechnology.Snapshot().SequenceEqual(settledReceipts), "full technology evidence survives reload");

        using var savedSlot = SaveFileIO.Read(slot);
        var payload = JsonObject.Create(savedSlot.RootElement);
        var campaign = payload["industryCampaign"].AsObject();
        Check(campaign.Remove("PoachingResearchCredits"), "settled save contains the research ledger");
        string missingCredit = Path.Combine(output, "missing-credit.json");
        System.IO.File.WriteAllText(missingCredit, payload.ToJsonString());
        Check(!LoadGame(missingCredit), "versioned receipt without its research ledger is rejected");

        // Recreate the old receipt shape from the original fixture and preserve the historical player work.
        campaign.Remove("PoachedStaff");
        foreach (var row in payload["worldTech"]["evidence"].AsArray().Where(r => (string)r["source"] == "poaching"))
            row["evidenceId"] = (string)row["companyId"] == PlayerTechCompany ? $"hire/legacy/{id}" : $"departure/legacy/{id}";
        string legacy = Path.Combine(output, "legacy.json");
        System.IO.File.WriteAllText(legacy, payload.ToJsonString());
        Check(LoadGame(legacy) && Industry.PoachedStaff == null && Industry.PoachingResearchCredits == null &&
            PoachingResearchProgress(buyerKey, playerTech) == 0, "legacy receipts reload as history without new credits or roster rows");
        Share((_techMgr.ResearchProgress[aiTech] - priorPlayerWork) / required, expected, "legacy player work survives migration");
    }
}
#endif
