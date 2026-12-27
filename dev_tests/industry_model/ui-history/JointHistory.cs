#if DEBUG
using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class JointCareer
{
    private async Task ProbeUiHistory()
    {
        async Task ReadyDesktop()
        {
            for (int i = 0; i < 16; i++) await Frame();
            if (VisibleControls().Any(c => c.Name == "DeclineTutorial")) await Click("DeclineTutorial");
            Check(!VisibleControls().Any(c => c.Name == "TutorialOffer"), "offer still open");
        }
        await Open("gui");
        await ReadyDesktop();
        for (int m = 1; m <= 4; m++) await Step(m);
        var manager = game.GetNode<EmployeeManager>("EmployeeManager");
        var rooms = game.GetNode<RoomManager>("RoomManager");
        if (rooms.FreeWorkstations == 0)
        {
            bool placed = false;
            for (int y = 0; y < rooms.GridSize.Y && !placed; y++)
                for (int x = 0; x < rooms.GridSize.X && !placed; x++)
                    placed = rooms.PlaceFurniture(OfficeFurniture.WorkstationId, new Vector2I(x, y), 0);
            Check(placed && rooms.FreeWorkstations > 0, "no workstation for transfer");
        }
        // Fixture: eight prior jobs, including same-month changes. Actual ninth job starts at hire.
        var prior = CareerExperience.Empty;
        for (int i = 0; i < 8; i++) prior = prior.Join("Studio " + i, i % 2 == 0 ? "NA" : "EU", i / 2);
        var founder = manager.Employees.Single(e => e.IsFounder);
        var employee = new Employee { Name = founder.Name, Salary = 40000, Satisfaction = 90 };
        employee.Hr.Career = prior;
        Check(manager.HireAtPrice(employee, 0) == EmployeeManager.DrawStatus.Ready, "transfer hire failed");
        game.RecordPlayerCareerWork(employee, 1);
        int id = employee.Id;
        var source = employee.Hr.Career.History;
        Check(source.Length == 8 && source.Take(7).SequenceEqual(prior.Leave(4).History.Skip(1)) &&
            source[^1] is { Employer: TalentMarket.Player, Started: 4, Ended: -1 }, "ninth hire did not replace oldest job");
        // A legacy employee with no saved job history must not acquire invented former employers.
        founder.Hr.Career = null;
        Log("legacy-empty-input", new { employee = founder.Id, careerWasNull = founder.Hr.Career == null, historyLength = 0 });
        string path = Checkpoint("history-transfer");
        await Open("gui", path, 4);
        await ReadyDesktop();
        manager = game.GetNode<EmployeeManager>("EmployeeManager");
        employee = manager.Employees.Single(e => e.Id == id);
        founder = manager.Employees.Single(e => e.IsFounder);
        Check(employee.Hr.Career.History.SequenceEqual(source), "transfer changed on reload");
        var staff = game.ReadCareerMobility().Staff;
        var legacy = staff.Single(s => s.EmployeeId == founder.Id);
        var worker = staff.Single(s => s.EmployeeId == id);
        Check(worker.Name == legacy.Name && worker.EmployeeId != legacy.EmployeeId, "same-name fixture missing");
        int expectedLegacyStart = Math.Max(0, game.GameMonth - founder.MonthsEmployed);
        Check(legacy.History.Length == 1 && legacy.History[0] is { Employer: TalentMarket.Player, Ended: -1 } &&
            legacy.History[0].Started == expectedLegacyStart, "empty history invented past jobs");
        Check(legacy.History.All(job => job.Employer == TalentMarket.Player), "legacy empty input gained former employer");
        Log("legacy-empty-output", new { employee = legacy.EmployeeId, input = "null", historyLength = legacy.History.Length,
            history = legacy.History, onlyCurrentPlayerTenure = legacy.History.Length == 1 && legacy.History[0].Employer == TalentMarket.Player,
            expectedLegacyStart });
        Check(worker.History.SequenceEqual(source), "public history diverged from save");
        string before = State();
        await Click("app:industry");
        Target("IndustryChronicle");
        await Click("Chronicle_timeline");
        var entries = game.IndustryChronicleEntries();
        Check(entries.Count > 0 && Target("ChronicleRows").FindChildren("*", "Label", true, false).OfType<Label>()
            .Any(l => l.Text.StartsWith(Loc.TrF("industry.date", game.CalendarYearAt(entries[0].Month), entries[0].Month % 12 + 1) + " · ", StringComparison.Ordinal)), "nonempty yearbook did not render");
        await Click("Chronicle_talent");
        string[] Order() => VisibleControls().Where(c => c.Name.ToString().StartsWith("ChronicleHistory", StringComparison.Ordinal)).Select(c => c.Name.ToString()).ToArray();
        var order = Order();
        string Date(int m) => Loc.TrF("industry.date", game.CalendarYearAt(m), m % 12 + 1);
        foreach (var row in new[] { legacy, worker })
        {
            string toggle = "ChronicleHistory" + row.EmployeeId;
            await Click(toggle);
            var expanded = Target("ChronicleTenures" + row.EmployeeId);
            var actual = expanded.GetChildren().OfType<Label>().Select(l => l.Text).ToArray();
            var expected = row.History.Reverse().Select(job => {
                string company = job.Employer == TalentMarket.Player ? game.Founder.CompanyName : job.Employer;
                if (string.IsNullOrWhiteSpace(company)) company = "—";
                string region = string.IsNullOrWhiteSpace(job.Region) ? "" : " · " + GameManager.U01RegionName(job.Region);
                return $"{Date(job.Started)} → {(job.Ended == -1 ? "…" : Date(job.Ended))} · {company}{region}";
            }).ToArray();
            Log("history-lines", new { row.EmployeeId, row.History, actual, expected, order });
            Check(actual.SequenceEqual(expected) && order.SequenceEqual(Order()) &&
                VisibleControls().Count(c => c.Name.ToString().StartsWith("ChronicleTenures", StringComparison.Ordinal)) == 1, "wrong employee, order or tenure label");
            await Click(toggle);
            Check(!VisibleControls().Any(c => c.Name == "ChronicleTenures" + row.EmployeeId) && order.SequenceEqual(Order()), "collapse failed");
        }
        Check(!VisibleControls().Any(c => c.Name == "ChronicleRaise" + founder.Id), "founder can self-raise");
        State(before);
        var cash = game.ResMgr.Money;
        double ownership = game.ReadPlayerCorporateCapital().FounderFraction;
        string raise = "ChronicleRaise" + id;
        await Click(raise);
        var submit = VisibleControls().OfType<Button>().Single(b => b.Text == Loc.Tr("pay_request.submit"));
        await Click(submit.Name.ToString());
        var approved = game.ReadCareerMobility().Staff.Single(s => s.EmployeeId == id);
        Check(approved.Salary == 44000 && employee.LastVoluntaryRaiseMonth == game.GameMonth &&
            game.ResMgr.Money == cash && game.ReadPlayerCorporateCapital().FounderFraction == ownership, "raise failed or changed cash/equity immediately");
        string accepted = State();
        // The original quote is now stale: the second click must recheck the cooldown and explain rejection.
        await Click(raise);
        var feedback = Target(raise).GetParent().GetChildren().OfType<Label>().Single(l => l.Text == Loc.Tr("industry_model.history.rejected"));
        var rejected = game.ReadCareerMobility().Staff.Single(s => s.EmployeeId == id);
        var cashAfter = game.ResMgr.Money;
        double ownershipAfter = game.ReadPlayerCorporateCapital().FounderFraction;
        Log("ui-history", new { nonEmpty = entries.Count, id, before, accepted, cash, cashAfter, ownership, ownershipAfter,
            salaries = new[] { worker.Salary, approved.Salary, rejected.Salary }, knowledge = new[] { worker.Knowledge, approved.Knowledge, rejected.Knowledge }, feedback.Text });
        Check(feedback.IsVisibleInTree() && rejected.Salary == approved.Salary && worker.Knowledge == approved.Knowledge &&
            rejected.Knowledge == approved.Knowledge && cash == cashAfter && ownership == ownershipAfter, "rejected raise changed staff or accounts");
        State(accepted);
        await Click("ChronicleRefresh");
        Check(Target(raise) is Button { Disabled: true }, "raise cooldown not reflected on refresh");
    }
}
#endif
