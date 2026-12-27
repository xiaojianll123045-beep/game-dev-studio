#if DEBUG
using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;

public partial class DmOpeningReplay : Node
{
    private const string Slot = "user://dm-opening-replay.json";
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static string Sha(string path) => Convert.ToHexString(SHA256.HashData(System.IO.File.ReadAllBytes(path)));

    private static string Capture(GameManager game, string output, int month)
    {
        var serializer = typeof(GameManager).GetMethod("SerializeSaveJson", PrivateInstance, null, [typeof(bool)], null);
        string raw = (string)serializer.Invoke(game, [false]);
        byte[] canonical = IndustryReplayWorld.Canonical(raw);
        string hash = Convert.ToHexString(SHA256.HashData(canonical));
        Require(hash == game.IndustryWorldHash(), "canonical bytes differ from live hash");
        System.IO.File.WriteAllBytes(Path.Combine(output, $"m{month}.world.json"), canonical);
        return hash;
    }

    public override async void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            Require(args.Length == 4, "expected mode, output, seed and checkpoint or dash");
            string mode = args[0], output = args[1], input = args[3];
            ulong seed = ulong.Parse(args[2], CultureInfo.InvariantCulture);
            bool load = mode == "load", save = mode == "save";
            Require((mode == "direct" || load || save) && load == (input != "-"), "invalid opening replay request");
            string profile = OS.GetEnvironment("APPDATA");
            string relative = Path.GetRelativePath(profile, OS.GetUserDataDir());
            Require(Path.IsPathFullyQualified(profile) && !Path.IsPathRooted(relative) && relative != ".." &&
                !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
                SteamManager.QaIsolationActive && !SteamManager.Initialized && DisplayServer.GetName() == "headless",
                "profile/Steam/display isolation");

            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = 1;
            Loc.Init();
            string slot = ProjectSettings.GlobalizePath(Slot);
            string checkpointSha = null;
            if (load)
            {
                System.IO.File.Copy(input, slot);
                checkpointSha = Sha(slot);
                Require(checkpointSha == Sha(input) && SaveFileIO.Inspect(Slot, out _, out bool draft) && !draft,
                    "M0 input checkpoint failed inspection");
            }
            GlobalSettings.NewGame = !load;
            GlobalSettings.LoadGame = load;
            GlobalSettings.SaveSlot = 1;
            GlobalSettings.CustomSavePath = load ? Slot : "";
            StudioSaveLibrary.ActivePath = load ? Slot : null;
            GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
            GlobalSettings.AutoSaveEnabled = GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
            GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.EnableIndustryHeadless();
            if (!load) game.SetIndustryReplaySeed(seed);
            game.Founder.HasCreated = !load;
            game.Paused = true;
            await Frame();
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int i = 0; i < 300 && (game.Engines.Count == 0 || game.UiLayer?.FindChild("ToggleTime", true, false) == null); i++)
                await Frame();
            Require(game.Engines.Count > 0 && game.HasIndustryCampaign && game.HasStudioClock &&
                game.GameMonth == 0 && game.Kernel.Month == 0 && game.CalendarYearAt(0) == 1980 &&
                game.SettledBusinessDays == 0 && game.ReplayStreams?.Seed == seed, "invalid M0 career boundary");
            game.SetProcess(false);
            game.Paused = true;
            await Frame();
            string openingHash = Capture(game, output, 0);
            string finalHash = null;
            if (save)
            {
                var saveGame = typeof(GameManager).GetMethod("SaveGame", PrivateInstance, null, [typeof(string)], null);
                Require((bool)saveGame.Invoke(game, [Slot]) && SaveFileIO.Inspect(Slot, out _, out bool draft) && !draft,
                    "M0 SaveGame or Inspect failed");
                Require(game.IndustryWorldHash() == openingHash && game.GameMonth == 0 && game.Kernel.Month == 0,
                    "M0 save changed the world");
                string checkpoint = Path.Combine(output, "checkpoint.json");
                System.IO.File.Copy(slot, checkpoint);
                checkpointSha = Sha(checkpoint);
            }
            else
            {
                Require(game.StepIndustryMonth() && game.GameMonth == 1 && game.Kernel.Month == 1 &&
                    game.SettledBusinessDays == 31, "production M1 close incomplete");
                finalHash = Capture(game, output, 1);
            }
            GD.Print("DM_OPENING_REPLAY " + JsonSerializer.Serialize(new { mode, seed, openingHash, finalHash, checkpointSha,
                mvid = typeof(GameManager).Assembly.ManifestModule.ModuleVersionId, month = game.GameMonth }));
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr("DM_OPENING_REPLAY_ERROR " + error);
            GetTree().Quit(1);
        }
    }
}
#endif
