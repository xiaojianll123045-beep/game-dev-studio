using Godot;
using System;
using System.IO;
using System.Linq;
using System.Text.Json;

using System.Threading.Tasks;

public partial class S03Probe : Node
{
    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    public override async void _Ready()
    {
        try {
            string evidence = OS.GetCmdlineUserArgs().Single();
            Require(Path.GetFullPath(OS.GetUserDataDir()).StartsWith(Path.GetFullPath(evidence) + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase), "Godot user profile escaped the test directory");
            GlobalSettings.EnsureLoaded();
            GlobalSettings.IndustryCareerStarted = GlobalSettings.NewGame = GlobalSettings.TutorialCompleted = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.WindowGuidesEnabled = false;
            GlobalSettings.ReportPopupsEnabled = GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            GlobalSettings.CustomSavePath = "";
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();

            game.SetIndustryReplaySeed(198001);
            game.SetCareerOpening(1980, "NA", WorldOpening.For(1980).Area("NA").StandardCash);
            game.Paused = game.Founder.HasCreated = true;
            game.Founder.CompanyName = "Staffing Regression";
            await Frame();
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int i = 0; i < 200 && (!game.HasStudioClock || game.Engines.Count == 0); i++) await Frame();
            game.SetProcess(false);
            game.VerifyS03();
            game.VerifyStaffRevision();
            GetTree().CurrentScene = this;
            game.QueueFree();
            await Frame();
            GD.Print("STAFF_REVISION_PASS");
            GetTree().Quit();
        } catch (Exception error) {
            GD.PrintErr(error);
            GetTree().Quit(1);
        }
    }

    internal static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    internal static void Record(string check, object data) => GD.Print("STAFF_REVISION " + JsonSerializer.Serialize(new { check, data }));
}

public partial class GameManager
{
    internal void VerifyStaffRevision()
    {
        static void Require(bool ok, string message) => S03Probe.Require(ok, message);
        static void Pass(string name) => GD.Print("STAFF_REVISION " + name);
        Employee[] roster = Enumerable.Range(101, 10).Select(id => new Employee { Id = id, Name = "Test " + id, Salary = 30000 }).ToArray();
        foreach (var staff in roster)
        {
            staff.SetSkill(SkillType.Art, 3);
            staff.SetSkill(SkillType.Program, 1);
            _empMgr.Employees.Add(staff);
        }
        var veteran = roster[0];
        int raiseMonth = GameMonth;
        ApplyStaffRaise(veteran, 33000);
        Require(veteran.Salary == 33000 && veteran.Satisfaction > roster[1].Satisfaction && veteran.Loyalty > roster[1].Loyalty &&
            veteran.RaiseProtectionActive(GameMonth) && veteran.NextPayReviewMonth == raiseMonth + 1, "A01 raise effects");
        var bonus = roster[1];
        float beforeBonus = bonus.Satisfaction;
        ApplyStaffBonus(bonus, 5000);
        float initialBenefit = bonus.Satisfaction - beforeBonus;
        bonus.Satisfaction = beforeBonus;
        ApplyStaffBonus(bonus, 10000);
        Require(initialBenefit > 0 && bonus.Satisfaction - beforeBonus < 2 * initialBenefit, "A01 bonus diminishing returns");
        Pass("A01 raise, protection, cooldown and diminishing bonus");

        _devMgr.MonthlyProfitLog.Add((GameMonth - 1, 0, 1));
        _devMgr.MonthlyProfitLog.Add((GameMonth, 0, 1));
        var cut = roster[2];
        float beforeCut = cut.Satisfaction;
        Require(StaffCanOfferCut() && StaffAcceptsCut(cut, 27000), "A02 distressed studio may propose a 10% cut");
        ApplyStaffCut(cut, 27000);
        Require(cut.Salary == 27000 && cut.Satisfaction < beforeCut && _empMgr.Employees.Contains(cut), "A02 accepted cut settles");
        Pass("A02 ten-percent cut, lower satisfaction, employee stays");

        GameMonth++;
        foreach (var staff in roster) Require(OfferStaffRetention(staff, PayReason.Fatigue), "A04 quote not queued");
        var group = _studioEvents.Where(item => item.Key == $"salary-review:{GameMonth}").ToArray();
        Require(group.Length == 1 && PendingSalaryGroup(GameMonth).Length == 10 && group[0].OpensAutomatically && Paused, "A04 one paused list");
        Pass("A04 ten salary requests, one paused list");
        foreach (var staff in roster) staff.PendingRaise = null;

        Require(veteran.DispositionText(true).Contains(Loc.Tr("staff.loyalty")) && veteran.DispositionText(true).Contains(Loc.Tr("staff.raise")) &&
            veteran.DispositionText(false).Contains(Loc.Tr("staff.ambition")), "A05 dispositions and reasons");
        using var serialized = JsonDocument.Parse(SerializeEmp(veteran));
        var loaded = DeserializeEmp(serialized.RootElement);
        Require(loaded.Loyalty == veteran.Loyalty && loaded.LastVoluntaryRaiseMonth == veteran.LastVoluntaryRaiseMonth &&
            loaded.LastLoyaltyCause == "staff.raise", "A05 disposition save round trip");
        Pass("A05 localized bands and change reason survive save round trip");

        var experienced = roster[3];
        float initialLoyalty = experienced.Loyalty;
        for (int month = 0; month < 120; month++) ProcessStaffDisposition(experienced);
        Require(experienced.Loyalty > initialLoyalty, "A06 tenure improves loyalty");
        experienced.ProjectsCompleted = experienced.HighScoreProjects = 2;
        float priorAmbition = experienced.Ambition;
        ProcessStaffDisposition(experienced);
        Require(experienced.Ambition > priorAmbition, "A06 successes improve ambition");
        for (int month = 0; month < 12; month++) ProcessStaffDisposition(experienced);
        Require(experienced.LastAmbitionCause == "staff.project_drought", "A06 drought lowers ambition");
        Pass("A06 tenure, successful projects and project drought");

        var team = _teamMgr.CreateTeam("Staff revision team", roster.Take(5).ToList(), null);
        for (int month = 0; month < 4; month++) team.UpdateChemistry();
        var oldPairs = team.Chemistry.ToArray();
        _teamMgr.RemoveFromTeam(team, roster[4]);
        _teamMgr.AddToTeam(team, roster[5]);
        Require(team.Chemistry.Count == 6 && team.Chemistry.All(pair => oldPairs.Contains(pair)), "A07 remaining pairs should persist");
        Pass("A07 six unchanged pairs after replacing a member");

        veteran.MonthsEmployed = 120;
        float morale = bonus.Satisfaction;
        long severance = StaffDismissalCost(veteran, EmpireTerms.Standard);
        Require(severance > 0 && _empMgr.DismissEmployee(veteran, EmpireTerms.Standard) && bonus.Satisfaction < morale, "A08 layoff costs and affects coworkers");
        Pass("A08 severance and senior employee layoff lowers coworker satisfaction");

        Require(EmployeeManager.DirectedTrainingChance(bonus, SkillType.Art) > EmployeeManager.DirectedTrainingChance(bonus, SkillType.Program),
            "A09 primary training is more likely");
        Require(_res.TrainEmployee(bonus, TalentAbility.Art, serviceAgreement: true) && bonus.TrainingCompensation(GameMonth) == ResourceManager.TrainingFee,
            "A09 service agreement ties up actual training fee");
        int trainingFee = bonus.TrainingCompensation(GameMonth);
        _empMgr.FireEmployee(bonus);
        Require(_res.Cashbook.Any(row => row.Category == "staff.training_repayment" && row.Amount == trainingFee), "A09 voluntary repayment");
        Pass("A09 primary training odds and voluntary retirement-free repayment");

        _res.Money = Math.Max(_res.Money, 2 * EmployeeManager.RecruitmentPrice(200, null));
        int quality = StaffRecruitmentQuality();
        Require(_empMgr.DrawCandidatesWithRandom(200, max => max - 1, out var rejected) == EmployeeManager.DrawStatus.Ready && rejected.Count == 200,
            "A10 two hundred candidates");
        Require(_empMgr.PassAllCandidates() == 200 && quality == StaffRecruitmentQuality(), "A10 passing does not change the odds");
        Require(_empMgr.DrawCandidatesWithRandom(50, max => max - 1, out var art, SkillType.Art) == EmployeeManager.DrawStatus.Ready &&
            art.Count == 50 && art.All(e => e.Profession == SkillType.Art) &&
            EmployeeManager.RecruitmentPrice(50, SkillType.Art) > EmployeeManager.RecruitmentPrice(50, null), "A10 targeted batch");
        Pass("A10 50 artists, price premium, and odds unchanged after 200 passes");

        Require(_roomMgr.FreeWorkstations == 0, "A11 fixture should have no spare workstations");
        var waiting = art[0];
        Require(_empMgr.SignCandidate(waiting) == EmployeeManager.DrawStatus.Ready && !_empMgr.Employees.Contains(waiting) &&
            waiting.SignedForStartMonth == GameMonth, "A11 waiting candidate is signed and remains outside payroll");
        using var waitingJson = JsonDocument.Parse(SerializeEmp(waiting));
        Require(DeserializeEmp(waitingJson.RootElement).SignedForStartMonth == GameMonth, "A11 waiting candidate persisted");
        GameMonth += 3;
        _empMgr.StartWaitingHires();
        Require(!_empMgr.PendingTalent.Contains(waiting), "A11 queue expiry");
        Pass("A11 sign when full, persist the queue, and expire after 3 months");

        Require(SchedulePersonalLeave(cut, 5) && cut.PersonalLeaveDays == 5 && team.Members.Where(e => e != cut).All(e => e.PersonalLeaveDays == 0), "A12 single employee leave");
        Pass("A12 single employee receives five days");

        float offer = MarketPoachingOffer(cut);
        cut.Salary *= 2;
        Require(offer == MarketPoachingOffer(cut), "A13 incumbency pay must not change market offer");
        Pass("A13 office-mode market offer independent of incumbent pay");
        var policy = StaffPolicy.Current;
        var junior = new Employee { Id = 90, Name = "Junior", Salary = 12000 };
        junior.SetSkill(SkillType.Art, 2);
        var senior = new Employee { Id = 91, Name = "Senior", Salary = 12000 };
        senior.SetSkill(SkillType.Art, 8);
        junior.Salary = policy.EstimateWage(junior, 1);
        Require(!SalaryRequest.MonthlyReasons(junior, policy.EstimateWage(junior, 1)).HasFlag(PayReason.Skill) &&
            SalaryRequest.MonthlyReasons(senior, policy.EstimateWage(senior, 1)).HasFlag(PayReason.Skill) &&
            StaffPolicy.RegionalIndex(1960, "NA") != StaffPolicy.RegionalIndex(2020, "NA") &&
            StaffPolicy.RegionalIndex(2020, "NA") != StaffPolicy.RegionalIndex(2020, "EA"), "A14 wage table regions, dates and levels");
        Pass("A14 dates, regions, job levels and dissatisfaction");
        _empMgr.PassAllCandidates();
        var rival = _competitor.OperatingStudios.First(e => e.EmployeeCount > 1);
        int staffCount = rival.EmployeeCount;
        Require(_empMgr.AddPoachingCandidate(rival) && _empMgr.PendingTalent.Single().RecruitmentOrigin == rival.Name &&
            rival.EmployeeCount == staffCount - 1, "A15 rival employee is a candidate");
        Pass("A15 rival staff departure and candidate with source");
        int previousNotices = _studioToasts.Count;
        PublishStaffHealthSummary(roster.Skip(2).Take(3).ToArray(), []);
        var summary = _studioToasts.Skip(previousNotices).Single(notice => notice.Title == Loc.Tr("staff.health_summary"));
        Require(summary.Message.Contains("(3)") && roster.Skip(2).Take(3).All(e => summary.Message.Contains(e.DisplayName)), "A16 one notice, names and count");
        Pass("A16 three sick employees, one named summary");
        Require(_res.TeamBuilding(team), "A17 first team building");
        float beforeRepeat = cut.Satisfaction;
        Require(!_res.TeamBuilding(team) && cut.Satisfaction == beforeRepeat, "A17 second event cannot change morale");
        Pass("A17 repeat has no effect");

        var founder = _empMgr.Employees.Single(e => e.IsFounder);
        founder.BirthMonth = GameMonth - 70 * 12;
        RetireDueStaff();
        Require(_empMgr.Employees.Contains(founder), "A19 founder stays until successor selected");
        Require(_legacySys.TryChooseHeir(HeirType.ProductVisionary) && !_empMgr.Employees.Contains(founder), "A19 completes founder handoff");
        Pass("A19 founder remains through pending succession and leaves when completed");
    }
}