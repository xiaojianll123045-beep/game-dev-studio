#if DEBUG
using Godot;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;

// Replay the commands recorded in QA's blue-replay.json through the real career scene.
public partial class IndustryReplayBlue : Node
{
    private GameManager game;
    private const BindingFlags Access = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    private void Command(int month, StreamWriter log)
    {
        if (month is 73 or 85 or 97) {
            var campaign = (IndustryCampaignData)typeof(GameManager).GetProperty("Industry", Access).GetValue(game);
            campaign.Hardware.DraftName = "Pilot";
            campaign.Hardware.Draft = new() { Form = IndustryDevice.Home, Price = 149 };
            var accepted = (bool)typeof(GameManager).GetMethod("CommissionHardware", Access).Invoke(game, null);
            log.WriteLine($"{month}\tcommission-hardware\t{accepted}");
        }
        if (month == 480) {
            var crew = game.GetNode<EmployeeManager>("EmployeeManager");
            if (crew.PendingTalent.Count != 0 || crew.DrawCandidates(1, out _) != EmployeeManager.DrawStatus.Ready)
                throw new InvalidOperationException("Public draw failed");
            bool signed = crew.SignCandidate(crew.PendingTalent.Single()) == EmployeeManager.DrawStatus.Ready;
            log.WriteLine($"{month}\tsign-candidate\t{signed}");
            if (!signed) throw new InvalidOperationException("Public signature failed");
        }
    }
    private static byte[] FinancialBooks(JsonElement save)
    {
        var kernel = save.GetProperty("industryCampaign").GetProperty("Kernel");
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer)) {
            writer.WriteStartObject();
            writer.WritePropertyName("Money"); save.GetProperty("meta").GetProperty("Money").WriteTo(writer);
            foreach (string key in new[]{"studioFinance", "studioSolvency", "debt", "loan", "corpActions"}) {
                writer.WritePropertyName(key); save.GetProperty(key).WriteTo(writer);
            }
            foreach (string key in new[]{"Finance", "Budget"}) {
                writer.WritePropertyName(key); kernel.GetProperty(key).WriteTo(writer);
            }
            writer.WriteEndObject();
        }
        return buffer.ToArray();
    }
    // Compare the full same-language slot too, including names, logs, UI preferences and every financial value.
    // A new process contributes wall-clock timestamps to boot.log and counts real play seconds.
    private static string FullSlotHash(JsonElement save)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer)) {
            writer.WriteStartObject();
            foreach (var field in save.EnumerateObject()) {
                writer.WritePropertyName(field.Name);
                if (field.Name is not ("studioDesktop" or "studioLegacy")) { field.Value.WriteTo(writer); continue; }
                writer.WriteStartObject();
                foreach (var property in field.Value.EnumerateObject()) {
                    if (field.Name == "studioLegacy" && property.NameEquals("PlaySeconds")) continue;
                    writer.WritePropertyName(property.Name);
                    if (field.Name != "studioDesktop" || !property.NameEquals("Items")) { property.Value.WriteTo(writer); continue; }
                    writer.WriteStartArray();
                    foreach (var entry in property.Value.EnumerateArray()) {
                        if (entry.GetProperty("Id").GetString() != "boot") { entry.WriteTo(writer); continue; }
                        writer.WriteStartObject();
                        foreach (var column in entry.EnumerateObject()) {
                            writer.WritePropertyName(column.Name);
                            if (column.NameEquals("Text")) writer.WriteStringValue(System.Text.RegularExpressions.Regex.Replace(
                                column.Value.GetString(), @"(?m)^\[\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\]", "[clock]"));
                            else column.Value.WriteTo(writer);
                        }
                        writer.WriteEndObject();
                    }
                    writer.WriteEndArray();
                }
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
        }
        return Convert.ToHexString(SHA256.HashData(buffer.GetBuffer().AsSpan(0, (int)buffer.Length)));
    }
    public override async void _Ready()
    {
        try {
            string dir = OS.GetCmdlineUserArgs().Single();
            const string slot = "user://kernel-origin.json";
            GlobalSettings.EnsureLoaded();
            GlobalSettings.NewGame = false; GlobalSettings.LoadGame = true; GlobalSettings.CustomSavePath = slot;
            StudioSaveLibrary.ActivePath = slot; GlobalSettings.TutorialCompleted = true;
            GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = GlobalSettings.AutoSaveEnabled = false;
            GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            File.Copy(Path.Combine(dir, "origin.json"), ProjectSettings.GlobalizePath(slot), true);
            GD.Seed(198001);
            game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.SetIndustryReplaySeed(198001); game.Founder.HasCreated = false; game.Paused = true;
            await Frame(); GetTree().Root.AddChild(game); GetTree().CurrentScene = game;
            for (int i=0; i<180 && (game.Engines.Count==0 || game.UiLayer.FindChild("ToggleTime", true, false)==null); i++) await Frame();
            if (game.Engines.Count==0 || !game.HasStudioClock || game.GameMonth!=0) throw new Exception("Origin failed to load");
            game.Paused = true; game.CloseAll(); Loc.SetLang(1);
            var close = typeof(GameManager).GetMethod("OnMonthEnd", Access).CreateDelegate<Action>(game);
            var save = typeof(GameManager).GetMethod("BuildSaveJson", Access).CreateDelegate<Func<string>>(game);
            using var commands = new StreamWriter(Path.Combine(dir, "commands.tsv")) { NewLine="\r\n", AutoFlush=true };
            using var months = new StreamWriter(Path.Combine(dir,"months.tsv")) { AutoFlush=true };
            months.WriteLine("month\tworld\tfullSlot\tfinance\tcash");
            for (int month=0; month<=600; month++) {
                if (month>0) { Command(month, commands); game.MonthProgress=0; close(); }
                if (game.GameMonth!=month || game.Kernel.Month!=month || !game.HasStudioClock) throw new Exception($"Career stopped at {month}");
                string raw = save();
                using var doc=JsonDocument.Parse(raw);
                var books=FinancialBooks(doc.RootElement);
                months.WriteLine(FormattableString.Invariant($"{month}\t{IndustryReplayWorld.Hash(raw)}\t{FullSlotHash(doc.RootElement)}\t{Convert.ToHexString(SHA256.HashData(books))}\t{doc.RootElement.GetProperty("meta").GetProperty("Money").GetRawText()}"));
                if (month is 0 or 479 or 480 or 502 or 504 or 600) {
                    File.WriteAllText(Path.Combine(dir,$"world-{month}.json"),raw);
                    File.WriteAllBytes(Path.Combine(dir,$"finance-{month}.json"),books);
                }
                if (month>0 && month%12==0) { game.CloseAll(); await Frame(); }
            }
            GD.Print("BLUE_REPLAY_DONE 600"); GetTree().Quit();
        } catch (Exception e) { GD.PrintErr("BLUE_REPLAY_FAILED " + e); GetTree().Quit(1); }
    }
}
#endif
