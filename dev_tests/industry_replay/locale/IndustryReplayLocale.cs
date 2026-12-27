#if DEBUG
using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

public partial class IndustryReplayLocale : Node
{
    private const BindingFlags Access = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    private static byte[] Finance(JsonElement save)
    {
        var fields = new Dictionary<string, JsonElement> { ["Money"] = save.GetProperty("meta").GetProperty("Money") };
        foreach (var key in new[] { "studioFinance", "studioSolvency", "debt", "loan", "corpActions" }) fields.Add(key, save.GetProperty(key));
        var kernel = save.GetProperty("industryCampaign").GetProperty("Kernel");
        foreach (var key in new[] { "Finance", "Budget" }) fields.Add(key, kernel.GetProperty(key));
        return JsonSerializer.SerializeToUtf8Bytes(fields);
    }

    private static void VerifyLegacyReports(GameManager game, string dir, Func<string> save)
    {
        using var saved = SaveFileIO.Read(Path.Combine(dir, "final-slot.json"));
        var raw = JsonObject.Create(saved.RootElement);
        var history = raw["industryCampaign"]["Milestones"].AsArray();
        // Competitor rules may no longer produce this 20:38-era warning on this route.
        // Exercise the actual archived records separately, after the unmodified monthly comparisons.
        var fixtures = JsonNode.Parse(Godot.FileAccess.GetFileAsString("res://dev_tests/industry_replay/locale/legacy-reports.json"));
        var alerts = raw["studioInbox"].AsArray();
        string speaker = (string)fixtures["en"]["milestone"]["Names"][0];
        const string year = "2017", quarter = "3";
        var old = new List<string>();
        foreach (int source in new[] { 0, 1 }) {
            var fixture = fixtures[source == 0 ? "zh" : "en"];
            foreach (var match in history.Where(x => (string)x["Id"] == "rival:warning1").ToArray()) history.Remove(match);
            history.Add(fixture["milestone"].DeepClone());
            foreach (var match in alerts.Where(x => (string)x["Notice"]?["BodyKey"] == "sim.longterm.health_body" ||
                (string)x["Title"] == (string)fixtures["zh"]["health"]["Title"] || (string)x["Title"] == (string)fixtures["en"]["health"]["Title"]).ToArray()) alerts.Remove(match);
            alerts.Add(fixture["health"].DeepClone());
            const string path = "user://legacy-notices.json";
            File.WriteAllText(ProjectSettings.GlobalizePath(path),raw.ToJsonString());
            Loc.SetLang(1-source);
            if (!(bool)typeof(GameManager).GetMethod("LoadGame",Access,null,[typeof(string)],null).Invoke(game,[path])) throw new Exception("Historic notice slot rejected");
            var restored = JsonNode.Parse(save());
            var notices = restored["studioInbox"].AsArray();
            if (!notices.Any(x => (string)x["Notice"]?["BodyKey"] == "sim.longterm.health_body")) throw new Exception("Literal health report lost");
            var milestone = restored["industryCampaign"]["Milestones"].AsArray().Single(x => (string)x["Id"] == "rival:warning1").Deserialize<IndustryMilestone>();
            if (!milestone.Names.SequenceEqual(new[]{speaker,year,quarter}) || GameManager.IndustryMilestoneText(milestone)!=Loc.TrF(milestone.Key,speaker,Loc.TrF(IndustryReplayLocalization.Quarter,year,quarter))) throw new Exception("Historic warning quarter lost");
            var events = (System.Collections.IEnumerable)typeof(GameManager).GetField("_studioEvents",Access).GetValue(game);
            var entry = events.Cast<object>().Single(e => Equals(e.GetType().GetProperty("Notice").GetValue(e),IndustryReplayNotice.Health));
            if (!Equals(entry.GetType().GetProperty("Message").GetValue(entry),Loc.Tr("sim.longterm.health_body")) || !Equals(entry.GetType().GetProperty("Title").GetValue(entry),Loc.Tr("sim.longterm.health_title"))) throw new Exception("Restored health display language");
            old.Add(GameManager.IndustryMilestoneText(milestone));
        }
        File.WriteAllText(Path.Combine(dir,"legacy-display.json"),JsonSerializer.Serialize(old));
    }

    public override async void _Ready()
    {
        try {
            var args = OS.GetCmdlineUserArgs();
            string dir = args[0], mode = args[1];
            bool noUi = mode == "no-ui";
            const string slot = "user://kernel-origin.json";
            GlobalSettings.EnsureLoaded();
            GlobalSettings.NewGame = false; GlobalSettings.LoadGame = true; GlobalSettings.CustomSavePath = slot;
            StudioSaveLibrary.ActivePath = slot; GlobalSettings.TutorialCompleted = true;
            GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = GlobalSettings.AutoSaveEnabled = false;
            GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            File.Copy(Path.Combine(dir,"origin.json"),ProjectSettings.GlobalizePath(slot),true);
            GD.Seed(198001);
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            if (noUi) game.EnableIndustryHeadless();
            game.SetIndustryReplaySeed(198001); game.Founder.HasCreated = false; game.Paused = true;
            await Frame(); GetTree().Root.AddChild(game); GetTree().CurrentScene = game;
            for (int i=0; i<180 && (game.Engines.Count==0 || !noUi && game.UiLayer.FindChild("ToggleTime",true,false)==null); i++) await Frame();
            if (game.GameMonth!=0 || game.Engines.Count==0 || !game.HasStudioClock) throw new Exception("QA slot failed to load");
            game.Paused = true; game.CloseAll(); Loc.SetLang(1);
            game.GetNode<ResourceManager>("ResourceManager").SetCashDuringPlay(100000000,"cash_adjustment");
            var close = noUi ? game.CloseIndustryHeadlessMonth : typeof(GameManager).GetMethod("OnMonthEnd", Access).CreateDelegate<Action>(game);
            var save = typeof(GameManager).GetMethod("BuildSaveJson", Access).CreateDelegate<Func<string>>(game);
            using var commands = new StreamWriter(Path.Combine(dir,"commands.tsv")) { NewLine="\r\n", AutoFlush=true };
            using var months = new StreamWriter(Path.Combine(dir,"months.tsv")) { NewLine="\n", AutoFlush=true };
            using var inboxLog = new StreamWriter(Path.Combine(dir,"inbox.jsonl"));
            months.WriteLine("month\tworld\tfinance\tcash");
            for (int month=0; month<=600; month++) {
                if (month==301 && mode=="switch") Loc.SetLang(0);
                if (month==480) {
                    commands.WriteLine($"{month}\tinput:hire-story-candidate\t0");
                    var crew = game.GetNode<EmployeeManager>("EmployeeManager");
                    bool hired = crew.HireEmployee(crew.GenerateRecruit());
                    commands.WriteLine($"{month}\thire-scripted-recruit\t{hired}");
                    if (!hired) throw new Exception("Story recruit failed");
                }
                if (month>0) { game.MonthProgress=0; close(); }
                if (game.GameMonth!=month || game.Kernel.Month!=month || !game.HasStudioClock) throw new Exception($"Incomplete month {month}");
                string raw = save();
                using var doc = JsonDocument.Parse(raw);
                byte[] world=IndustryReplayWorld.Canonical(raw), finance=Finance(doc.RootElement);
                months.WriteLine($"{month}\t{Hash(world)}\t{Hash(finance)}\t{doc.RootElement.GetProperty("meta").GetProperty("Money").GetRawText()}");
                inboxLog.WriteLine(doc.RootElement.GetProperty("studioInbox").GetRawText());
                if (month is 0 or 1 or 12 or 300 or 301 or 302 or 303 or 312 or 444 or 480 or 502 or 600) {
                    File.WriteAllBytes(Path.Combine(dir,$"world-{month}.json"), world);
                    File.WriteAllBytes(Path.Combine(dir,$"finance-{month}.json"), finance);
                }
                if (month==600) {
                    File.WriteAllText(Path.Combine(dir,"final-slot.json"),raw);
                    File.WriteAllText(Path.Combine(dir,"language.txt"),Loc.CurrentLang.ToString());
                }
                if (month>0 && month%12==0) { game.CloseAll(); await Frame(); }
            }
            VerifyLegacyReports(game, dir, save);
            GD.Print("LOCALE_REPLAY_DONE 600"); GetTree().Quit();
        } catch (Exception e) { GD.PrintErr("LOCALE_REPLAY_FAILED " + e); GetTree().Quit(1); }
    }
}
#endif
