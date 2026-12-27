#if DEBUG
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Godot;

public partial class IndustryReplayCareer : Node
{
    private GameManager game;
    private const BindingFlags Access = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private object Call(string name, params object[] args) => typeof(GameManager).GetMethods(Access).Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(game, args);
    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    public override async void _Ready()
    {
        try {
            var vector = new IndustryReplayState { Seed = 701 };
            if (vector.Get("vector").Word() != 0xeea46a21c6600bc8UL || vector.Get("vector").Word() != 0xa449b54c156e4052UL) throw new Exception("Replay format 1 vector mismatch");
            vector.Get("unrelated").NextBytes(new byte[17]);
            var restored = JsonSerializer.Deserialize<IndustryReplayState>(JsonSerializer.Serialize(vector));
            if (restored.Get("vector").Word() != 0x47486e4c2ea79f10UL) throw new Exception("Replay format 1 resume mismatch");
            var args = OS.GetCmdlineUserArgs();
            string dir = args[0], mode = args[1], slot = "user://replay-slot.json";
            bool legacy = mode.StartsWith("legacy-", StringComparison.Ordinal);
            bool resume = mode == "resume" || legacy;
            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = mode == "fresh-locale" ? 2 : 1;
            Loc.Init();
            GlobalSettings.NewGame = !resume; GlobalSettings.LoadGame = resume;
            GlobalSettings.CustomSavePath = resume ? slot : "";
            StudioSaveLibrary.ActivePath = resume ? slot : null;
            GlobalSettings.TutorialCompleted = true;
            GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = GlobalSettings.AutoSaveEnabled = false;
            GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            if (legacy) {
                using var saved = SaveFileIO.Read(Path.Combine(dir, "checkpoint.json"));
                var old = JsonObject.Create(saved.RootElement);
                old["industryCampaign"].AsObject().Remove("Replay"); old.AsObject().Remove("replaySimulation");
                old["teams"][0].AsObject().Remove("desktopId");
                File.WriteAllText(ProjectSettings.GlobalizePath(slot), old.ToJsonString());
            } else if (resume) File.Copy(Path.Combine(dir, "checkpoint.json"), ProjectSettings.GlobalizePath(slot), true);
            game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.SetIndustryReplaySeed(mode is "changed" or "legacy-b" or "resume" ? 702UL : 701UL);
            game.Founder.HasCreated = !resume; game.Paused = true;
            await Frame(); GetTree().Root.AddChild(game); GetTree().CurrentScene = game;
            for (int i = 0; i < 180 && (game.Engines.Count == 0 || game.UiLayer.FindChild("ToggleTime", true, false) == null); i++) await Frame();
            if (game.Engines.Count == 0 || !game.HasStudioClock || game.GameMonth != (resume ? 3 : 0)) throw new Exception("Career did not open at checkpoint");
            game.Paused = true; game.CloseAll();
            while (true) {
                await Frame();
                game.MonthProgress = 0;
                string json = (string)Call("BuildSaveJson");
                if (game.IndustryWorldHash() != IndustryReplayWorld.Hash(json)) throw new Exception("Save/hash consumed simulation draws");
                File.WriteAllBytes(Path.Combine(dir, $"{mode}-{game.GameMonth}.json"), IndustryReplayWorld.Canonical(json));
                GD.Print($"REPLAY_MONTH {mode} {game.GameMonth} {game.IndustryWorldHash()}");
                if (game.GameMonth == 3 && mode == "baseline") {
                    string before = game.IndustryWorldHash();
                    if (!(bool)Call("SaveGame", slot) || !SaveFileIO.Inspect(slot, out _, out _) || before != game.IndustryWorldHash()) throw new Exception("Save/inspect consumed live state");
                    File.Copy(ProjectSettings.GlobalizePath(slot), Path.Combine(dir, "checkpoint.json"), true);
                }
                if (game.GameMonth == 7) break;
                if (mode == "locale") Loc.SetLang(game.GameMonth % 2 == 0 ? 2 : 1);
                if (mode == "noise") {
                    for (int i=0;i<25;i++) { _ = GD.Randf(); _ = GameTitles.Generate(GameTheme.Fantasy); }
                    game.GetNode<MarketTrendManager>("MarketTrendManager").PredictHypes(12);
                    game.GetNode<ModBridge>("ModBridge").corporate_demand_factor(0, 0, 20, 75, .35);
                    new DevMenu(game).UpdateScorePanel();
                    _ = new SoftwareProject { Name = "Draft" };
                }
                var crew = game.GetNode<EmployeeManager>("EmployeeManager");
                if (game.GameMonth is 2 or 5 && crew.DrawCandidates(1, out _) != EmployeeManager.DrawStatus.Ready)
                    throw new Exception("Public draw failed");
                if (game.GameMonth == 3 && crew.SignCandidate(crew.PendingTalent.Single()) != EmployeeManager.DrawStatus.Ready)
                    throw new Exception("Saved candidate could not sign");
                if (game.GameMonth == 6 && !crew.PassCandidate(crew.PendingTalent.Single()))
                    throw new Exception("Second candidate could not pass");
                if (game.GameMonth is 1 or 4) {
                    var dev = game.GetNode<GameDevManager>("GameDevManager");
                    var p = dev.CreateProject("Replay " + game.GameMonth, GameGenre.SIM, GameTheme.Modern, Platform.PC, 8, MarketingStrategy.LowKey, 0, .35f);
                    if (p == null || !Guid.TryParseExact(p.DesktopId, "N", out _) || !Guid.TryParseExact(p.PlatformCatalogId, "N", out _))
                        throw new Exception("Project command failed");
                    if (!game.PublishRivalTaunt(game.GetNode<CompetitorAI>("CompetitorAI").Studios[0].Name)) throw new Exception("Post command failed");
                }
                int old = game.GameMonth;
                Call("OnMonthEnd");
                if (game.GameMonth != old+1 || game.Kernel.Month != game.GameMonth) throw new Exception("Month did not close");
            }
            GD.Print("REPLAY_PASS " + mode); GetTree().Quit();
        } catch (Exception ex) { GD.PrintErr("REPLAY_FAIL " + ex); GetTree().Quit(1); }
    }
}
#endif
