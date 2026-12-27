using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;

// Headless contract check for the 55-item V2.3.1 achievement catalogue.
// Use an isolated profile because the Runtime Fee fixture exercises the real unlock path.
public partial class AchievementV231Contract : Node
{
    private static void Check(bool yes, string reason) { if (!yes) throw new InvalidOperationException(reason); }

    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    public override async void _Ready()
    {
        try
        {
            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = 1;
            Loc.Init();
            var all = AchievementV231Catalog.All;
            Check(all.Count == AchievementV231Catalog.ExpectedCount, "catalogue size");
            Check(AchievementV231Catalog.Categories.Sum(c => c.ExpectedCount) == 55, "category total");

            var wired = File.ReadAllText(ProjectSettings.GlobalizePath("res://scripts/IndustryMonthEventsDesk.cs"));
            var runtimeFee = File.ReadAllText(ProjectSettings.GlobalizePath("res://scripts/EngineRuntimeFee.cs"));
            var tracker = File.ReadAllText(ProjectSettings.GlobalizePath("res://scripts/AchievementActions.cs"));
            var endgame = File.ReadAllText(ProjectSettings.GlobalizePath("res://scripts/IndustryEndgame.cs"));
            var progress = File.ReadAllText(ProjectSettings.GlobalizePath("res://scripts/AchievementV231Progress.cs"));
            var bound = new HashSet<string>(StringComparer.Ordinal);
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(wired, "Award(?:Frontier)?\\(\"(ach_[a-z0-9_]+)\""))
                bound.Add(m.Groups[1].Value);
            if (wired.Contains("CollectRuntimeFeeEvent();", StringComparison.Ordinal) &&
                runtimeFee.Contains("ConsumeRuntimeFeeEvent(verified)", StringComparison.Ordinal) &&
                tracker.Contains("SettleReceipt(this, \"ach_runtime_betrayal\",", StringComparison.Ordinal))
                bound.Add("ach_runtime_betrayal");
            if (endgame.Contains("PublishFrontierSchool();") && endgame.Contains("RecordFrontierSchool(this, _achMgr, school)") &&
                progress.Contains("PublishUnlock(manager, game, SixPathsId)")) bound.Add("ach_six_paths_master");
            if (endgame.Contains("neuralPenalty != null) PublishAfterMonth")) bound.Add("ach_ai_blurry_mess");
            var law = File.ReadAllText(ProjectSettings.GlobalizePath("res://scripts/EmpireCampaign.cs"));
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(law, "TryUnlockV231\\(\"(ach_[a-z0-9_]+)\""))
                bound.Add(m.Groups[1].Value);
            Check(all.Select((entry, index) => AchievementV231SteamIds.ApiName(entry.Id) == (1001 + index).ToString()).All(match => match), "Steam mapping sequence");
            var unbound = all.Select(a => a.Id).Where(id => !bound.Contains(id)).ToArray();
            Check(unbound.Length == 0, "unbound achievements: " + string.Join(",", unbound));

            foreach (var language in new[] { 0, 1, 3, 11 })
            {
                Loc.SetLang(language);
                foreach (var a in all)
                {
                    Check(!string.IsNullOrWhiteSpace(a.Title) && !a.Title.StartsWith("ach.", StringComparison.Ordinal),
                        "raw title key " + a.Id + " lang " + language);
                    Check(!string.IsNullOrWhiteSpace(a.Lore), "empty lore " + a.Id + " lang " + language);
                }
                foreach (var c in AchievementV231Catalog.Categories)
                    Check(!string.IsNullOrWhiteSpace(c.DisplayName) && !c.DisplayName.StartsWith("ACHIEVEMENT_V231", StringComparison.Ordinal),
                        "raw category key " + c.Id + " lang " + language);
            }

            const IndustryMonthEventCategory quarter = IndustryMonthEventCategory.Quarter;
            string quarterKey = quarter.ToString();
            bool wasMuted = GlobalSettings.MutedMonthEventCategories.Remove(quarterKey);
            try
            {
                var events = new IndustryMonthEvents();
                events.BeginMonth(120);
                var report = new IndustryMonthEvent("quarter:120", quarter, IndustryMonthEventLevel.Amber, 120);
                Check(events.IsAmberEnabled(quarter) && events.ShouldDisplay(report, true), "quarter report displays by default");
                events.SetAmber(quarter, false);
                Check(!events.ShouldDisplay(report, true) && !events.ShouldDisplay(report, false), "quarter report can be muted in both clock modes");
                Check(GlobalSettings.MutedMonthEventCategories.Contains(quarterKey) && !new IndustryMonthEvents().IsAmberEnabled(quarter),
                    "quarter mute persisted to settings mirror and is read by a new dispatcher");
                events.SetAmber(quarter, true);
                Check(events.Collect(report) && events.TakeForDisplay(true).Single() == report && events.TakeForDisplay(true).Length == 0,
                    "unmuted quarterly report displays exactly once");
            }
            finally
            {
                if (wasMuted) GlobalSettings.MutedMonthEventCategories.Add(quarterKey);
                else GlobalSettings.MutedMonthEventCategories.Remove(quarterKey);
            }

            const string runtime = "ach_runtime_betrayal", sixPaths = AchievementV231Progress.SixPathsId;
            const ulong steamUser = 76561198000000001;
            if (OS.GetCmdlineUserArgs().Contains("--steam-confirmation-reload"))
            {
                Check(!AchievementV231Progress.UnconfirmedSteamAchievements(steamUser).Intersect(new[] { runtime, sixPaths }).Any(),
                    "both successful Steam confirmations survive a fresh process and intervening profile writes");
                Check(AchievementV231Progress.UnconfirmedSteamAchievements(steamUser + 1).Intersect(new[] { runtime, sixPaths }).Count() == 2,
                    "both local awards remain unconfirmed for another Steam account");
                GD.Print("STEAM_PROFILE_RESTART_PASS");
            }
            bool finalSchool = OS.GetCmdlineUserArgs().Contains("--final-frontier-school");
            if (finalSchool || OS.GetCmdlineUserArgs().Contains("--isolated-runtime-fee"))
            {
                GlobalSettings.IndustryCareerStarted = GlobalSettings.NewGame = true;
                GlobalSettings.LoadGame = false;
                GlobalSettings.CustomSavePath = "";
                StudioSaveLibrary.ActivePath = null;
                GlobalSettings.TutorialCompleted = true;
                GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = GlobalSettings.AutoSaveEnabled = false;
                GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
                Loc.SetLang(1);
                GD.Seed(42);
                var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
                game.EnableIndustryHeadless(); game.SetIndustryReplaySeed(42);
                game.Founder.HasCreated = true; game.Paused = true;
                await Frame();
                GetTree().Root.AddChild(game);
                GetTree().CurrentScene = game;
                for (int i = 0; i < 180 && game.Engines.Count == 0; i++) await Frame();
                Check(game.HasIndustryCampaign && game.HasStudioClock && game.Engines.Count > 0, "industry career initialization");
                if (!finalSchool)
                {
                    game.AssertRuntimeFeeContract();
                    game.AssertCampusFeeFile();
                    GD.Print("RUNTIME_FEE_CONTRACT_PASS");
                    Check(AchievementV231Progress.UnconfirmedSteamAchievements(steamUser).Contains(runtime), "locally stored award awaits Steam");
                    AchievementV231Progress.ConfirmSteamAchievements(steamUser, new[] { runtime, sixPaths });
                }
                game.AssertFrontierSchoolContract(finalSchool);
                if (finalSchool)
                {
                    game.AssertFrontierShipmentContract();
                    game.AssertLegalAchievementContract();
                    game.AssertCampusAwardFiles();
                    var awaitingSteam = AchievementV231Progress.UnconfirmedSteamAchievements(steamUser);
                    Check(!awaitingSteam.Contains(runtime) && awaitingSteam.Contains(sixPaths), "only earned awards can be confirmed");
                    AchievementV231Progress.ConfirmSteamAchievements(steamUser, new[] { sixPaths });
                }
                GetTree().CurrentScene = this;
                game.QueueFree(); await Frame();
            }
            GD.Print("ACHIEVEMENT_V231_CONTRACT_PASS ids=" + all.Count + " wired=" + bound.Count);
            GetTree().Quit();
        }
        catch (Exception e)
        {
            GD.PrintErr("ACHIEVEMENT_V231_CONTRACT_FAIL " + e);
            GetTree().Quit(1);
        }
    }
}
