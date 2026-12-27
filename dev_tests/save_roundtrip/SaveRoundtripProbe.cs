#if DEBUG
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Godot;

public partial class SaveRoundtripProbe : Node
{
    private const string Scene = "res://dev_tests/save_roundtrip/save_roundtrip.tscn";
    private const string Manual = StudioSaveLibrary.Folder + "qa-gzip.json";
    private const string Plain = StudioSaveLibrary.Folder + "qa-plain.json";
    private const string Flat = StudioSaveLibrary.Folder + "qa-v1-flat.json";
    private const ulong Seed = 198001;

    public override async void _Ready()
    {
        try
        {
            CheckIsolation();
            var game = await StartCareer();
            RunRoundtrip(game);
            GD.Print("SAVE_ROUNDTRIP PASS");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr($"SAVE_ROUNDTRIP FAIL {error}");
            GetTree().Quit(1);
        }
    }

    private void CheckIsolation()
    {
        Check(SceneFilePath == Scene && DisplayServer.GetName() == "headless" &&
            SteamManager.QaIsolationActive && !SteamManager.Initialized, "start via the isolated Debug launcher");
        Check(Guid.TryParse(OS.GetEnvironment("GDT_SAVE_ROUNDTRIP_MVID"), out var mvid) &&
            mvid == typeof(GameManager).Module.ModuleVersionId, "loaded assembly matches launcher MVID");
        string root = StudioSaveLibrary.FullPath("res://.godot/save-roundtrip-qa");
        string profile = Path.GetFullPath(OS.GetEnvironment("APPDATA"));
        string relative = Path.GetRelativePath(root, profile);
        string userData = Path.GetFullPath(OS.GetUserDataDir());
        Check(Guid.TryParseExact(relative, "N", out _) &&
            userData.StartsWith(profile + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase),
            $"user data must resolve inside a fresh save-roundtrip profile: {OS.GetUserDataDir()}");
        Check(StudioSaveLibrary.List().Count == 0 && !File.Exists(Full("user://settings_dev.json")),
            "isolated user directory has no prior saves or settings");
    }

    private async Task<GameManager> StartCareer()
    {
        GlobalSettings.EnsureLoaded();
        GlobalSettings.Language = 1;
        Loc.Init();
        GlobalSettings.NewGame = GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
        GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.MultiplayerCareerSaves = false;
        GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
        GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
        GlobalSettings.CustomSavePath = "";
        GD.Seed(Seed);
        var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
        game.EnableIndustryHeadless();
        game.SetIndustryReplaySeed(Seed);
        const string economy = "USA";
        const int year = 1980;
        string region = EconomicRegionCatalog.ForEconomy(economy);
        game.SetCareerOpening(year, region, WorldOpening.For(year).Area(region).StandardCash, economy);
        game.Founder.HasCreated = true;
        game.Founder.CompanyName = "QA Save Roundtrip";
        game.Paused = true;
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().Root.AddChild(game);
        GetTree().CurrentScene = game;
        for (int frame = 0; frame < 300 && (game.AnnualHistory == null || game.Engines.Count == 0); frame++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Check(game.HasIndustryCampaign && game.HasStudioClock && game.AnnualHistory != null &&
            game.Engines.Count > 0 && game.ReplayStreams?.Seed == Seed && !game.IsIronmanCareer &&
            game.GameMonth == 0 && game.Kernel.Month == 0, "ordinary production career at M0");
        game.SetStudioClockPaused(true);
        game.SetProcess(false);
        game.CloseAll();
        return game;
    }

    private static void RunRoundtrip(GameManager game)
    {
        string[] ring = StudioSaveLibrary.RecoveryPaths();
        Check(ring.Length == 3 && ring.All(path => path.StartsWith("user://", StringComparison.Ordinal) && !File.Exists(Full(path))),
            "empty three-slot recovery ring under user://");
        Directory.CreateDirectory(Full(StudioSaveLibrary.Folder));
        GlobalSettings.AutoSaveIntervalMonths = 1;
        GlobalSettings.AutoSaveEnabled = true;
        game.CloseIndustryHeadlessMonth();
        var expected = game.SaveRoundtripCapture();
        Check(expected is { Month: 1, KernelMonth: 1, Money: > 0, ExactCash: not null, Engines: > 0 },
            $"nonempty M1 live state: {expected}");
        Check(game.SaveRoundtripManual(Manual), "ordinary manual save succeeds");

        SavedStudioClock clock;
        using (var manual = Inflate(Manual, Plain))
        {
            var manualRoot = manual.RootElement;
            Check(manualRoot.GetProperty("__version").GetInt32() == 2, "gzip preserves schema version 2");
            using (var readBack = SaveFileIO.Read(Manual))
                Check(JsonElement.DeepEquals(manualRoot, readBack.RootElement), "production gzip reader matches independent GZipStream JSON");
            using (var readBack = SaveFileIO.Read(Plain))
                Check(JsonElement.DeepEquals(manualRoot, readBack.RootElement), "production plain reader matches independent GZipStream JSON");
            WriteFlatV1(manualRoot);
            using (var legacy = SaveFileIO.Read(Flat))
                _ = SaveFileIO.LoadRoot(legacy.RootElement, out _, out _);
            clock = SavedStudioClock.Read(manualRoot);
        }
        using (var automatic = Inflate(ring[0]))
            Check(automatic.RootElement.GetProperty("meta").GetProperty("Month").GetInt32() == 1 &&
                !automatic.RootElement.TryGetProperty("uiPreviousRecoverySlot", out _), "first automatic save has no predecessor");

        string[] manualPaths = [Manual, Plain, Flat];
        var manualHashes = manualPaths.Select(FileSha).ToArray();
        var menuRows = StudioSaveLibrary.List(); // MenuManager opens StudioSaveFolder, which populates its rows here.
        var reference = menuRows.Single(row => row.Path == Manual);
        string date = GameManager.FormatStudioDate(clock.Calendar, clock.Month, clock.Calendar.DayIndex(clock.Month, clock.Progress));
        Check(reference.Summary == Loc.TrF("save.entry_fmt", date, expected.Money, expected.Debt) &&
            reference.Month == StudioSaveLibrary.FormatMonth(clock.Calendar, 1),
            $"menu summary uses saved date, cash and debt: {reference.Summary}");
        foreach (string path in manualPaths)
        {
            var row = menuRows.Single(entry => entry.Path == path);
            Check(row.Valid && !row.Draft && row.Summary == reference.Summary && row.Month == reference.Month,
                $"main-menu row agrees across formats: {path}, {row.Summary}, {row.Month}");
        }
        Check(MenuManager.SaveRoundtripContinue() == Manual, "Continue resolves the valid last-played manual gzip slot");
        GD.Print($"SAVE_ROUNDTRIP MANUAL gzip={new FileInfo(Full(Manual)).Length} plain={new FileInfo(Full(Plain)).Length} sha={manualHashes[0]} summary={reference.Summary}");

        // Simulate a profile upgraded in place: latest recovery predates compression.
        File.Copy(Full(Plain), Full(ring[0]), overwrite: true);
        var snapshots = new string[6];
        snapshots[1] = FileSha(ring[0]);
        CheckRing(ring, snapshots, [1, 0, 0]);
        int[][] rotation = [[2, 1, 0], [3, 1, 2], [4, 3, 2], [5, 3, 4]];
        foreach (var expectedSlots in rotation)
        {
            int month = expectedSlots[0];
            // Fix timestamps at the same value before replacing them to exercise the persisted ring index.
            foreach (string path in ring.Where(path => File.Exists(Full(path))))
                File.SetLastWriteTimeUtc(Full(path), new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            game.CloseIndustryHeadlessMonth();
            StudioSaveLibrary.DrainRecoveryWrites();
            Check(game.GameMonth == month && game.Kernel.Month == month, $"production month close M{month}");
            snapshots[month] = FileSha(ring[0]);
            CheckRing(ring, snapshots, expectedSlots);
            int predecessorIndex = Array.IndexOf(expectedSlots, month - 1);
            using (var latest = Inflate(ring[0]))
                Check(latest.RootElement.GetProperty("uiPreviousRecoverySlot").GetInt32() == predecessorIndex,
                    $"M{month} latest identifies its immediate predecessor at slot index {predecessorIndex}");
            if (month == 2)
            {
                var backup = StudioSaveLibrary.Find(ring[1]);
                Check(backup is { Valid: true, Draft: false } && backup.Summary == reference.Summary && backup.Month == reference.Month,
                    "main menu can inspect the old plain JSON after rotation into backup2");
            }
            Check(MenuManager.SaveRoundtripContinue() == ring[0], $"Continue chooses latest recovery M{month}");
        }

        var changed = game.SaveRoundtripCapture();
        Check(changed.Month == 5 && changed.WorldHash != expected.WorldHash, "reload starts from a different live world");
        foreach (string path in manualPaths)
        {
            Check(game.SaveRoundtripLoad(path), $"production career load: {path}");
            var actual = game.SaveRoundtripCapture();
            Check(actual == expected, $"roundtrip differs for {path}: expected {expected}, actual {actual}");
            GD.Print($"SAVE_ROUNDTRIP RELOADED {path} {actual}");
            if (path != Flat)
            {
                Check(game.SaveRoundtripLoad(ring[0]) && game.SaveRoundtripCapture() == changed,
                    $"restore the same M5 recovery before loading the next format after {path}");
            }
        }
        Check(manualPaths.Select(FileSha).SequenceEqual(manualHashes), "menu and reload preserve original slot bytes");
        CheckRing(ring, snapshots, [5, 3, 4]);
    }

    private static JsonDocument Inflate(string path, string plainPath = null)
    {
        using var file = File.OpenRead(Full(path));
        Check(file.ReadByte() == 0x1f && file.ReadByte() == 0x8b && file.ReadByte() == 8, $"gzip/deflate header: {path}");
        file.Position = 0;
        if (plainPath != null)
        {
            using var output = new FileStream(Full(plainPath), FileMode.CreateNew, System.IO.FileAccess.Write);
            using var gzip = new GZipStream(file, CompressionMode.Decompress, leaveOpen: true);
            gzip.CopyTo(output);
        }
        else
        {
            using var gzip = new GZipStream(file, CompressionMode.Decompress);
            return JsonDocument.Parse(gzip);
        }
        using var json = File.OpenRead(Full(plainPath));
        return JsonDocument.Parse(json);
    }

    private static void WriteFlatV1(JsonElement source)
    {
        var flat = JsonObject.Create(source);
        foreach (var pair in flat["meta"].AsObject()) flat.Add(pair.Key, pair.Value?.DeepClone());
        flat.Remove("meta");
        flat.Remove("__version"); // Old files without an explicit version are v1.
        using var file = new FileStream(Full(Flat), FileMode.CreateNew, System.IO.FileAccess.Write);
        using var writer = new Utf8JsonWriter(file);
        flat.WriteTo(writer);
    }

    private static void CheckRing(string[] paths, string[] snapshots, int[] months)
    {
        for (int i = 0; i < paths.Length; i++)
        {
            string path = paths[i];
            int month = months[i];
            if (month == 0)
            {
                Check(!File.Exists(Full(path)), $"unused recovery slot stays absent: {path}");
                continue;
            }
            Check(FileSha(path) == snapshots[month], $"recovery slot {i} must contain unchanged M{month} bytes: {path}");
            using var doc = SaveFileIO.Read(path);
            Check(SavedStudioClock.Read(doc.RootElement).Month == month, $"production reader finds M{month} at {path}");
        }
        GD.Print($"SAVE_ROUNDTRIP RING latest/backup2/backup3={string.Join("/", months)}");
    }

    private static string Full(string path) => StudioSaveLibrary.FullPath(path);

    private static string FileSha(string path)
    {
        using var stream = File.OpenRead(Full(path));
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}

public partial class GameManager
{
    internal sealed record SaveRoundtripState(string WorldHash, int Month, int KernelMonth, float Money, string ExactCash,
        float Debt, int Employees, int Engines);

    internal bool SaveRoundtripManual(string path) => SaveGame(path);
    internal bool SaveRoundtripLoad(string path) => LoadGame(path);
    internal SaveRoundtripState SaveRoundtripCapture() => new(IndustryReplayWorld.Hash(WriteReplayJsonUtf8), GameMonth, Kernel.Month,
        _res.Money, _res.ExactCash, GetNode<TechDebtManager>("TechDebtManager").ComputeTotalDebt(), _empMgr.Employees.Count, Engines.Count);
}

public partial class MenuManager
{
    internal static string SaveRoundtripContinue() => FindLatestSave();
}
#endif
