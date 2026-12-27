#if DEBUG
using System;
using System.IO;
using System.Linq;
using Godot;

public partial class OpenSourceCareer : Node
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
            game.SetIndustryReplaySeed(seed);
            game.Founder.HasCreated = game.Paused = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int i = 0; i < 180 && game.Engines.Count == 0; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            game.CheckOpenSourceCareer(output);
            GD.Print("OPEN_SOURCE_CAREER_PASS");
            GetTree().Quit();
        } catch (Exception error) { GD.PrintErr("OPEN_SOURCE_CAREER_FAIL " + error); GetTree().Quit(1); }
    }
}

public partial class GameManager
{
    internal void CheckOpenSourceCareer(string output)
    {
        static void Check(bool ok, string what) {
            if (!ok) throw new InvalidOperationException(what);
            GD.Print("OPEN_SOURCE_CHECK " + what);
        }
        Button ButtonWith(string text) => GetTree().Root.FindChildren("*", "Button", true, false).OfType<Button>()
            .Last(b => b.Text == text && b.IsVisibleInTree());
        var studio = _competitor.OperatingStudios.First();
        string rival = RivalTechCompany(studio.Name);
        int bonus = OpenSourceBalance.Value.DeveloperFansPerTechnology;
        int fans = _fanMgr.CasualFans;
        ShowOpenSourceDesk();
        Check(_fanMgr.CasualFans == fans && !WorldTechnology.ToSave().Evidence.Any(WorldTechOpenSource.IsPublication), "preview has no effect");
        ButtonWith(OpenSourceText("publish")).EmitSignal(Button.SignalName.Pressed);
        var first = WorldTechnology.ToSave().Evidence.Single(WorldTechOpenSource.IsPublication);
        Check(first.TechId == "2d_v1" && first.CompanyId == PlayerTechCompany && _fanMgr.CasualFans == fans + bonus, "publish button settles named opening stock once");
        ButtonWith(OpenSourceText("deliver")).EmitSignal(Button.SignalName.Pressed);
        Check(WorldTechnology.ToSave().Evidence.Any(row => row.TechId == "2d_v1" && row.Source == WorldTechOpenSource.Adoption && row.SourceCompanyId == PlayerTechCompany), "free delivery from the catalog creates recipient evidence");
        Check(!PublishOpenTechnology(PlayerTechCompany, "2d_v1") && _fanMgr.CasualFans == fans + bonus, "duplicate release does not pay");
        Check(!PublishOpenTechnology(PlayerTechCompany, "unknown") && !AdoptOpenTechnology("nonexistent", "2d_v1"), "unknown technology and recipient rejected");

        var origin = new WorldTechEvidence("physics_v1", rival, WorldTechEvidenceKind.Actual, "ai_research", GameMonth, "fixture/physics");
        WorldTechnology.Record(origin);
        WorldTechnology.Record(new(origin.TechId, PlayerTechCompany, WorldTechEvidenceKind.Acquisition, "license", GameMonth, "fixture/use", rival));
        Check(!PublishOpenTechnology(PlayerTechCompany, origin.TechId) && !AdoptOpenTechnology(PlayerTechCompany, origin.TechId), "use license cannot publish and unpublished code cannot be adopted");
        WorldTechnology.Record(new(origin.TechId, PlayerTechCompany, WorldTechEvidenceKind.Acquisition, "acquisition_title", GameMonth, "fixture/title", rival));
        Check(PublishOpenTechnology(PlayerTechCompany, origin.TechId) && WorldTechnology.FirstEvidence(origin.TechId) == origin, "acquired title may publish without replacing the inventor");

        WorldTechnology.Record(new("memory_v1", rival, WorldTechEvidenceKind.Actual, "ai_research", GameMonth, "fixture/memory"));
        int rivalFans = studio.Fans;
        var undo = IndustryKernelMonthUndo.Begin(this);
        try {
            Check(PublishOpenTechnology(rival, "memory_v1") && studio.Fans == rivalFans + bonus && !_techMgr.IsResearched("memory_v1"), "rival earns publication benefit before adoption");
            Check(AdoptOpenTechnology(PlayerTechCompany, "memory_v1") && _techMgr.IsResearched("memory_v1"), "recipient can actually use public technology");
            undo.Restore();
        } finally { undo.Release(); }
        Check(studio.Fans == rivalFans && !_techMgr.IsResearched("memory_v1"), "month rollback restores grant and adoption");
        Check(PublishOpenTechnology(rival, "memory_v1") && AdoptOpenTechnology(PlayerTechCompany, "memory_v1") && !AdoptOpenTechnology(PlayerTechCompany, "memory_v1"), "retry settles once");

        WorldTechnology.Record(new("audio_v1", PlayerTechCompany, WorldTechEvidenceKind.Actual, "player_research", GameMonth, "fixture/audio"));
        var engine = Engines[0];
        engine.BizModel = EngineBizModel.Closed;
        engine.AppliedTechs.Add("audio_v1");
        Check(!PublishOpenEngineTechnology(engine, researchEnding: false), "closed engine cannot publish");
        fans = _fanMgr.CasualFans;
        engine.BizModel = EngineBizModel.OpenSource;
        Check(PublishOpenEngineTechnology(engine, researchEnding: false) && _fanMgr.CasualFans == fans + bonus &&
            WorldTechnology.ToSave().Evidence.Any(row => row.TechId == "audio_v1" && row.Source == WorldTechOpenSource.Engine), "open engine publishes its component and pays the normal reward");
        engine.BizModel = EngineBizModel.Closed;
        engine.BizModel = EngineBizModel.OpenSource;
        Check(!PublishOpenEngineTechnology(engine, researchEnding: false) && _fanMgr.CasualFans == fans + bonus, "closing and reopening cannot farm the reward");
        Check(GetTree().GetFirstNodeInGroup("studio_ending_screening") == null, "open publication must not start a screening");
        fans = _fanMgr.CasualFans;
        Check(_competitor.SignEngineLicense(studio, 0, GameMonth) && WorldTechnology.ToSave().Evidence.Any(row =>
            row.TechId == "audio_v1" && row.Source == WorldTechOpenSource.Adoption && row.CompanyId == rival), "signed open-engine contract adopts its public source");
        Check(!WorldTechnology.ToSave().Evidence.Any(row => row.TechId == "audio_v1" && row.Source == "technology_license" && row.CompanyId == rival), "public component has no duplicate license receipt");

        foreach (string id in new[] { "os.Timer", "os.Preempt", "os.Hal" })
            WorldTechnology.Record(new(id, PlayerTechCompany, WorldTechEvidenceKind.Actual, "player_research", GameMonth, "fixture/kernel/" + id));
        var flags = HardwareEngineeringPlugin.Timer | HardwareEngineeringPlugin.Preempt | HardwareEngineeringPlugin.Hal;
        OsProduct.GuiKit = OsProduct.GuiEnabled = true;
        OsProduct.Kernel = HardwareEngineeringKernel.Balanced;
        OsProduct.Plugins = flags;
        var board = new IndustryHardwareBlueprint { Architecture = 2 };
        var rules = OsBalance.Value;
        Check(!OsProduct.Publish(GameMonth, IndustryOsDistribution.OpenCore, board, flags, rules.CompilerMaturity, true, rules, _ => false) &&
            !PublishOpenCoreTechnology(OsProduct.Release), "failed OS publication cannot grant rights or fans");
        _res.Money = 5_000_000;
        Check(OsProduct.Publish(GameMonth, IndustryOsDistribution.OpenCore, board, flags, rules.CompilerMaturity, true, rules, OsPay), "paid OS image publication succeeds");
        var image = OsProduct.Release;
        Check(!PublishOpenCoreTechnology(image with { }) && PublishOpenCoreTechnology(image) && !PublishOpenCoreTechnology(image) &&
            _fanMgr.CasualFans == fans + 3 * bonus, "only the committed image can publish its three kernel plugins");
        AdoptOpenCoreTechnology(image, rival);
        Check(WorldTechnology.HasAcquired(rival, "os.Timer") && !WorldTechnology.HasAcquired(rival, "os.Graphics"), "OS adoption scoped to shipped plugins");

        string path = Path.Combine(output, "open-source-career.json");
        int expectedFans = _fanMgr.CasualFans;
        var rows = WorldTechnology.Snapshot();
        Check(SaveGame(path) && LoadGame(path) && rows.SequenceEqual(WorldTechnology.Snapshot()), "production save and load preserve publication, adoption, and origin");
        Check(!PublishOpenTechnology(PlayerTechCompany, origin.TechId) && !AdoptOpenTechnology(PlayerTechCompany, "memory_v1") && _fanMgr.CasualFans == expectedFans, "reload cannot duplicate benefits");

        // A qualified lab and a rival's shipped mask are fixture inputs. The actual desk,
        // certification and shipment observation must perform the release and adoption.
        IndustryTech.FoundingWallCount = TechRoadmap.Walls.Length;
        ProjectIndustryFoundingWalls(WorldTechnology, IndustryTech);
        IndustryTech.CompilerMaturity = rules.CompilerMaturity;
        WorldTechnology.Record(new("os.Paging", PlayerTechCompany, WorldTechEvidenceKind.Actual, "player_research", GameMonth, "fixture/paging"));
        Hardware.Draft = board;
        OsProduct.Target = "draft";
        OsProduct.Plugins |= HardwareEngineeringPlugin.Paging;
        var lab = WorkspaceUi.Stack(); AddChild(lab); BuildIndustryOperatingSystem(lab);
        var publish = lab.FindChildren("*", "Button", true, false).OfType<Button>().Single(b => b.Text == OsText("model.OpenCore"));
        Check(!publish.Disabled, "qualified lab can ship the updated core");
        publish.EmitSignal(Button.SignalName.Pressed);
        Check(OsProduct.Release.Revision == 2 && WorldTechnology.ToSave().Evidence.Any(r => r.TechId == "os.Paging" && r.Source == WorldTechOpenSource.Core), "OS lab button registers only at publication");
        var firm = new IndustryRivalFirm { Name = _competitor.OperatingStudios.First(s => PopulationFullOperator(s.Name) && !ControlsCorporateStudio(s)).Name };
        MarketRivals.Firms.Add(firm);
        firm.ShippedModels[0] = new(GameMonth, 10);
        string device = OsRivalId(firm.Name, 0), adopter = RivalTechCompany(firm.Name);
        Check(OsProduct.Certify(GameMonth, device, 10, board, rules, OsPay), "driver certification succeeds");
        ObserveOperatingSystemContracts();
        Check(!WorldTechnology.HasAcquired(adopter, "os.Paging"), "certification and unchanged shipments do not create adoption");
        firm.ShippedModels[0] = new(GameMonth, 10000);
        ObserveOperatingSystemContracts();
        Check(OsProduct.PendingOpen > 0 && WorldTechnology.HasAcquired(adopter, "os.Paging"), "positive OEM open-core installs deliver the source to that manufacturer");
    }
}
#endif
