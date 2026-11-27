#if DEBUG
using System;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using Godot;

public partial class StarterAchievementSmoke : Node
{
    public override async void _Ready()
    {
        try
        {
            GlobalSettings.TutorialCompleted = GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = false;
            var gm = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            gm.Founder.HasCreated = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(gm);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            gm.Paused = true;
            var dev = Services.GameDevManager;
            var manager = Services.AchievementManager;
            int cases = 0;
            void Check(bool ok, string msg) { cases++; if (!ok) throw new InvalidOperationException(msg); }
            bool Earned() { manager.OnGameReleased(); return manager.Unlocked.Contains("challenge_no_engine"); }
            GameProject Project(string name, GameEngine engine = null) => dev.CreateProject(false, name, GameGenre.RPG, GameTheme.Modern,
                Platform.Console, 8, MarketingStrategy.LowKey, 0, selectedEngine: engine);
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
            var build = typeof(GameManager).GetMethod("BuildSaveJson", flags);
            var load = typeof(GameManager).GetMethod("LoadGame", flags, new[] { typeof(string) });
            const string slot = "user://qa-starter-achievement.json";
            void Load(JsonObject json) {
                using (var f = FileAccess.Open(slot, FileAccess.ModeFlags.Write)) f.StoreString(json.ToJsonString());
                load.Invoke(gm, new object[] {slot});
            }
            Check(!Earned(), "empty catalogue earned Caveman");
            var starter = gm.Engines.Single();
            var custom = new GameEngine { Name = starter.Name, Generation = 1 };
            gm.Engines.Add(custom);
            var first = Project("Echoes");
            Check(first.UsedStarterEngine == true && first.EngineName == starter.Name, "default project omitted the starter");
            first.IsReleased = true; first.FinalScore = 71; first.PublishedReviewScore = first.ReleaseReviewScore;
            dev.CompletedProjects.Add(first);
            Check(!Earned(), "71-point starter game");
            var other = Project("Same-name engine", custom);
            other.IsReleased = true; other.FinalScore = 98;
            dev.CompletedProjects.Add(other);
            Check(!Earned(), "combined score and engine from different projects");
            first.FinalScore = 99;
            Check(!Earned(), "later score changes rewrote the published 71");
            var qualifying = Project("Boundary");
            starter.Generation = 2;
            Check(qualifying.UsedStarterEngine == true && Project("Upgraded").UsedStarterEngine == false, "engine version was not captured at creation");
            qualifying.FinalScore = 79.6f; qualifying.IsReleased = true;
            qualifying.PublishedReviewScore = qualifying.ReleaseReviewScore;
            qualifying.PostRelease = PostReleaseType.SkinDLC;
            dev.CompletedProjects.Add(qualifying);
            Check(!Earned(), "DLC used as a full game");
            qualifying.PostRelease = PostReleaseType.None;
            Check(qualifying.ReleaseReviewScore == 80 && Earned(), "displayed 80 on a qualifying release did not earn Caveman");
            var save = JsonNode.Parse((string)build.Invoke(gm, null)).AsObject();
            manager.Unlocked.Clear(); Load(save);
            Check(manager.Unlocked.Contains("challenge_no_engine") && dev.CompletedProjects[0].ReleaseReviewScore == 71
                && dev.CompletedProjects.Last().UsedStarterEngine == true, "saved award, review or engine identity lost");
            save.Remove("achievements");
            save.Remove("projectLinks");
            foreach (string list in new[] { "projects", "completed" })
                foreach (var item in save[list].AsArray()) item.AsObject().Remove("usedStarterEngine");
            Load(save);
            Check(!Earned(), "legacy slot with an ambiguous or upgraded engine granted Caveman");
            GD.Print($"STARTER ACHIEVEMENT PASS ({cases} checks)"); GetTree().Quit();
        }
        catch (Exception e) { GD.PrintErr($"STARTER ACHIEVEMENT FAIL {e}"); GetTree().Quit(1); }
    }
}
#endif
