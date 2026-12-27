#if DEBUG
using System;
using System.Linq;
using System.Reflection;
using Godot;

// Runs against the full game assembly. Set up the same capable reference board for every trial.
public partial class ResearchValidationSmoke : Node
{
    public override async void _Ready()
    {
        try
        {
            GlobalSettings.EnsureLoaded();
            GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = false;
            GlobalSettings.AutoSaveEnabled = GlobalSettings.ReportPopupsEnabled = false;
            GlobalSettings.TutorialCompleted = true;
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.Founder.HasCreated = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(game);
            for (int i = 0; i < 12; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            game.Paused = true;
            CheckResearch(game);
            GD.Print("OS PROJECT VALIDATION PASS");
            GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private void CheckResearch(GameManager game)
    {
        var campaign = (IndustryCampaignData)typeof(GameManager).GetProperty("Industry", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(game);
        var hardware = campaign.Hardware;
        var lab = hardware.Engineering;
        game.IndustryTech.FoundingWallCount = TechRoadmap.Walls.Length;
        hardware.Draft = new() { Architecture = 5, Memory = 3, Accelerator = IndustryAccelerator.Graphics, SecurityChip = true };
        var projects = game.GetNode<GameDevManager>("GameDevManager").Projects;
        var rules = IndustryOsRules.Read(Godot.FileAccess.GetFileAsString("res://scripts/HardwareEngineering/hw_os_balance.json"));
        GameManager.ProjectIndustryFoundingWalls(game.WorldTechnology, game.IndustryTech);
        foreach (var n in HardwareEngineeringBalance.Nodes.Value)
            game.WorldTechnology.Record(new(n.TechnologyId, "studio/control", WorldTechEvidenceKind.Snapshot, "fixture", 0, "fixture/" + n.Id));
        var begin = typeof(GameManager).GetMethod("BeginPortfolioOsResearch", BindingFlags.NonPublic | BindingFlags.Instance);

        GameProject Sign(string name, int compute = 10, int debt = 0, bool port = false)
        {
            var project = new GameProject { Name = name, Phase = DevPhase.Planning, TechDebt = debt,
                PostRelease = port ? PostReleaseType.Port : PostReleaseType.None,
                Blueprint = new() { AcceptedComputeUsed = compute, AcceptedComputeLimit = 100, AcceptedStorageUsed = 10, AcceptedStorageLimit = 100 } };
            project.SignProductionPerformance(game, signEdition: true);
            Require(project.PerformanceSpec != null, "Missing signed meters for " + name);
            return project;
        }
        var healthy = Sign("Control");
        var memory = Sign("Over RAM budget");
        memory.MemoryCardAdjustment = memory.PlatformMemoryLimit;
        var slow = Sign("Below frame target", compute: 100, debt: 85);
        var port = Sign("Port in production", port: true);
        var released = Sign("Released port", port: true);
        released.MarkReleased();
        Require(!healthy.MemoryOverLimit && !healthy.FpsBelowTarget && !port.MemoryOverLimit && !port.FpsBelowTarget, "Invalid control project");
        Require(memory.MemoryOverLimit && !memory.FpsBelowTarget && !slow.MemoryOverLimit && slow.FpsBelowTarget, "Project meters failed to isolate RAM and FPS pressure");
        GD.Print($"OS PROJECT METERS ramGB={memory.MemoryUsage:F4}/{memory.PlatformMemoryLimit:F4} fps={slow.FpsEstimate:F2}/{slow.PlatformFpsTarget:F2}");

        int Start(string nodeName, int abiDepth, params GameProject[] active)
        {
            projects.Clear();
            projects.AddRange(active);
            var node = HardwareEngineeringBalance.Nodes.Value.Single(n => n.Id == nodeName);
            lab.ResearchId = "";
            lab.ResearchDue = -1;
            lab.AbiDepth = abiDepth;
            Require((bool)begin.Invoke(game, new object[] { node, hardware.Draft }) && lab.ResearchId == nodeName,
                "Funded project could not start validation for " + nodeName);
            return lab.ResearchDue - game.GameMonth;
        }

        foreach (var (id, match, unrelated) in new[] { ("Paging", memory, slow), ("Wide", memory, port),
            ("Preempt", slow, memory), ("Smp", slow, port), ("Hal", port, memory), ("Graphics", port, slow), ("Sandbox", port, slow) })
        {
            int full = rules.Features[id].Months;
            int control = Start(id, 0, healthy), wrong = Start(id, 0, unrelated), actual = Start(id, 0, match);
            Require(control == full && wrong == full && actual == Math.Max(1, full - rules.ProjectValidationCredit), "Unexpected project credit for " + id);
            GD.Print($"OS RESEARCH {id} control={control} unrelated={wrong} matching={actual}");
        }
        foreach (var id in new[] { "Timer", "Ring", "Virtual" })
            Require(Start(id, 0, memory, slow, port) == rules.Features[id].Months, "Unexpected credit for " + id);
        int inactive = Start("Hal", 0, released);
        int stacked = Start("Hal", 0, port, Sign("Second active port", port: true));
        int layered = Start("Hal", rules.LayersPerDelay, port);
        Require(inactive == rules.Features["Hal"].Months && stacked == inactive - rules.ProjectValidationCredit && layered == stacked + 1, "Released, concurrent or ABI control failed");
        GD.Print($"OS RESEARCH CONTROLS unaffected=Timer,Ring,Virtual releasedHal={inactive} concurrentHal={stacked} abiHal={layered}");
    }
}
#endif
