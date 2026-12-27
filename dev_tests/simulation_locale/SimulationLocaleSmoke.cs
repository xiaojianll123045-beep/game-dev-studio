#if DEBUG
using Godot;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

public partial class SimulationLocaleSmoke : Node
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private const string GameName = "Moon {X}";
    private static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException(label);
    }

    public override async void _Ready()
    {
        try
        {
            GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = false;
            GlobalSettings.AutoSaveEnabled = false;
            var gm = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            gm.Founder.HasCreated = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(gm);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            gm.Paused = true;
            gm.GetNode<SoundManager>("SoundManager").StopBgm();
            var story = gm.GetNode<StoryEvents>("StoryEvents");
            foreach (string tech in new[] { "network.fixed_broadband", "media.Digital", "commerce.digital_payments" })
                if (!gm.WorldTechnology.IsAvailable(tech))
                    gm.WorldTechnology.Record(new(tech, null, WorldTechEvidenceKind.Snapshot, "simulation_locale", 0, "simulation-locale/" + tech));
            var ip = new IPUniverse("moon", GameName);
            ip.AddGame(GameName, 85, "ACT", "Fantasy", false);
            var sprint = new SprintSystemEx();
            var community = new CommunitySystemEx();
            try
            {
                for (int lang = 0; lang < 2; lang++)
                {
                    Loc.SetLang(lang);
                    bool en = lang == 1;
                    void Native(string text)
                    {
                        Check(!string.IsNullOrEmpty(text) && !text.StartsWith("sim.") && !text.StartsWith("evt."), text);
                        Check(Regex.IsMatch(text, @"[\u3400-\u9fff]") != en, "wrong language: " + text);
                    }
                    var dict = JsonSerializer.Deserialize<Dictionary<string,string>>(FileAccess.GetFileAsString($"res://locales/simulation/{Loc.CurrentLangCode}.json"));
                    foreach (var entry in dict) Check(Loc.Tr(entry.Key) == entry.Value, "lookup: " + entry.Key);
                    Native(ip.WorldDescription);
                    Check(ip.Genres.SetEquals(new[] { "ACT" }) && ip.Themes.SetEquals(new[] { "Fantasy" }) && ip.Name == GameName, "localized IP data keys");
                    var market = new MarketTrend("trend.cyberpunk") { BoostedThemes = new() { GameTheme.SciFi }, PenalizedThemes = new() { GameTheme.Mystery } };
                    string detail = market.SpawnNotice().Message();
                    Native(detail);
                    Check(detail.Contains(GameTheme.SciFi.Name()) && detail.Contains(GameTheme.Mystery.Name()), "theme trend lost its tags");
                    var conflict = sprint.GetConflicts(new() { "core_combat", "tech_perf" }).Single();
                    Check(conflict.Item1 == "core_combat" && conflict.Item2 == "tech_perf", "localized task IDs");
                    Native(conflict.Item3);
                    Native(new MarketHypeCycle { Popularity = .9f }.PopularityLabel);
                    var project = new GameProject { Name = GameName, FinalScore = 88, LaunchBugEventTriggered = true, Sales = 60000, BugCount = 45, Genre = GameGenre.ACT, Theme = GameTheme.Fantasy };
                    story.SetTriggeredEvents(new());
                    var pool = story.BuildReleasePool(project, Services.GameDevManager);
                    foreach (var entry in pool.Where(e => e.Title != null))
                    {
                        Native(entry.Title);
                        Native(entry.Description);
                        Check(!entry.Description.Contains("{proj.") && !entry.Description.Contains("{0}"), entry.Id + " placeholder");
                    }
                    var initial = new[] { "server_crash", "review_war", "day1_patch", "piracy", "goty_nom", "refund_wave", "streamer", "port_req", "modding", "dlc_plan", "engine_backlash", "crunch_protest" };
                    void OfferOnly(string id) => story.SetTriggeredEvents(pool.Select(e => e.Id).Concat(initial).Where(s => s != id).ToList());
                    void ChooseRelease(string id, string titleKey, string descKey, string optionPrefix, string logKey, int choice)
                    {
                        OfferOnly(id);
                        Check(story.PickReleaseEvent(project, Services.GameDevManager) == Loc.Tr(titleKey), id + " title");
                        var events = (IList)typeof(GameManager).GetField("_studioEvents", Private).GetValue(gm);
                        var inbox = events[events.Count - 1];
                        string message = (string)inbox.GetType().GetProperty("Message").GetValue(inbox);
                        Check(message.Contains(GameName) && message == Loc.TrF(descKey, GameName), id + " game name");
                        var options = (GameManager.StudioEventOption[])inbox.GetType().GetProperty("Options").GetValue(inbox);
                        Check(options.Length == 3 && options.Select(o => o.Label).Distinct().Count() == 3, id + " options");
                        for (int index = 0; index < 3; index++)
                        {
                            string key = id == "streamer" && index == 2 ? "popup.fan_ignore" : optionPrefix + (char)('A' + index);
                            Check(options[index].Label == Loc.Tr(key), key);
                            Native(options[index].Label);
                        }
                        Check(options[choice].Apply() && project.DevLog.Last() == Loc.Tr(logKey), id + " outcome");
                        Check(story.GetTriggeredEvents().Contains(id), id + " tracking");
                    }
                    ChooseRelease("streamer", "sim.release.streamer.title", "sim.release.streamer.desc", "sim.release.streamer.opt", "sim.release.streamer.logA", 0);
                    int sales = project.Sales;
                    ChooseRelease("review_bomb", "evt.review_bomb.title", "evt.review_bomb.desc", "evt.review_bomb.opt", "sim.release.review_bomb.logC", 2);
                    Check(project.Sales == (int)(sales * .90f), "review bomb settlement");
                    OfferOnly("engine_backlash");
                    var rival = Services.CompetitorAI.Studios.First();
                    rival.HasPlayerEngine = true;
                    project.SynergyBonus = 0;
                    Check(story.PickReleaseEvent(project, Services.GameDevManager) == null, "synergy prerequisite");
                    project.SynergyBonus = 3;
                    Check(story.PickReleaseEvent(project, Services.GameDevManager) == Loc.Tr("sim.release.engine_backlash.title"), "synergy event unavailable");
                    story.GainInspirationFragment(1);
                    var fragment = story.Fragments.Last();
                    Native(fragment.Source);
                    Check(fragment.EffectDesc == Loc.TrF("sim.inspiration.effect", fragment.Bonus), "fragment bonus mismatch");
                    story.ConsumeFragment(project, story.Fragments.Count - 1);
                    Native(project.DevLog.Last());
                    Services.GameDevManager.CompletedProjects.Add(project);
                    community.GenerateMediaReview();
                    Native(community.PendingReviews.Last().Verdict);
                    Native(community.PendingReviews.Last().Excerpt);
                    var swan = (BlackSwanEvent)typeof(BlackSwanManager).GetMethod("CreatePlatformBoom", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
                    Check(swan.Id == "platform_boom", "swan ID");
                    foreach (string text in new[] { swan.Title, swan.Description, swan.ChoiceATitle, swan.ChoiceBTitle, swan.ChoiceADesc, swan.ChoiceBDesc }) Native(text);
                    Native(Loc.TrF("interface.card.million_body", GameName));
                    GD.Print($"SIMLOCALE PASS {Loc.CurrentLangCode} ({dict.Count} keys, {pool.Count} eligible release events)");
                }
            }
            finally { community.Free(); sprint.Free(); }
            gm.GetNode<SoundManager>("SoundManager").StopBgm();
            gm.QueueFree();
            await ToSignal(GetTree().CreateTimer(.5), SceneTreeTimer.SignalName.Timeout);
            GetTree().Quit();
        }
        catch (Exception ex) { GD.PrintErr("SIMLOCALE FAIL " + ex); GetTree().Quit(1); }
    }
}
#endif
