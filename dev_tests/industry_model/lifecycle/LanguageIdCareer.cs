#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;

public partial class LanguageIdCareer : Node
{
    private const string Imported = "user://language-id-import.json";
    private const string Checkpoint = "user://language-id-checkpoint.json";
    private const string Prefix = "CUSTOM_LANG_";
    private const BindingFlags Access = BindingFlags.Instance | BindingFlags.NonPublic;

    public override async void _Ready()
    {
        int exit = 1;
        try
        {
            CheckExactReplayNumbers();
            var args = OS.GetCmdlineUserArgs();
            string profile = OS.GetEnvironment("APPDATA");
            Check(args.Length is (1 or 2) && Path.IsPathFullyQualified(profile) && SteamManager.QaIsolationActive &&
                !SteamManager.Initialized && DisplayServer.GetName() == "headless", "use one pre-fix slot and an isolated headless profile");
            string relative = Path.GetRelativePath(profile, OS.GetUserDataDir());
            Check(!Path.IsPathRooted(relative) && relative != ".." &&
                !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal), "user data is outside the isolated profile");
            string imported = ProjectSettings.GlobalizePath(Imported);
            Directory.CreateDirectory(Path.GetDirectoryName(imported));
            File.Copy(args[0], imported);
            Check(SaveFileIO.Inspect(Imported, out _, out bool draft) && !draft, "pre-fix career invalid");
            using var before = SaveFileIO.Read(Imported);
            var oldRows = before.RootElement.GetProperty("languageResearch").EnumerateArray()
                .Where(row => row.GetProperty("Id").GetString().StartsWith(Prefix, StringComparison.Ordinal))
                .Select(row => (Id: row.GetProperty("Id").GetString(), Language: row.GetProperty("LanguageId").GetString()))
                .ToArray();
            Check(oldRows.Length != 0, "fixture lacks pre-fix CUSTOM_LANG_ IDs");

            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = 1;
            Loc.Init();
            GlobalSettings.NewGame = false;
            GlobalSettings.LoadGame = true;
            GlobalSettings.SaveSlot = 1;
            GlobalSettings.CustomSavePath = Imported;
            StudioSaveLibrary.ActivePath = Imported;
            GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
            GlobalSettings.AutoSaveEnabled = GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
            GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.EnableIndustryHeadless();
            game.Paused = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int i = 0; i < 300 && (game.Engines.Count == 0 || game.UiLayer?.FindChild("ToggleTime", true, false) == null); i++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Check(game.HasIndustryCampaign && game.HasStudioClock && game.GameMonth > 0 && game.ReplayStreams != null, "career did not load");
            game.SetProcess(false);
            game.Paused = true;
            CheckOldIds();

            int month = game.GameMonth;
            var first = Start("Same month A");
            var second = Start("Same month B");
            Check(first.Id != second.Id, "same-month projects collided");
            Check(game.LanguageResearch.TryAbort(first.Id, first.CompanyId), "first project could not be aborted");
            var rebuilt = Start("Same month A");
            Check(rebuilt.Id != first.Id && rebuilt.Id != second.Id, "rebuilt project reused a reserved ID");
            Check(game.GameMonth == month, "creation unexpectedly advanced the clock");

            var save = typeof(GameManager).GetMethod("SaveGame", Access, null, [typeof(string)], null);
            var load = typeof(GameManager).GetMethod("LoadGame", Access, null, [typeof(string), typeof(bool)], null);
            Check((bool)save.Invoke(game, [Checkpoint]), "official save failed");
            Check(SaveFileIO.Inspect(Checkpoint, out _, out bool savedDraft) && !savedDraft, "checkpoint rejected by slot inspection");
            var direct = Start("Next from cursor");
            Check((bool)load.Invoke(game, [Checkpoint, false]), "official reload failed");
            CheckOldIds();
            Check(game.LanguageResearch.Projects.Single(row => row.Id == first.Id).State == LanguageResearchState.Aborted &&
                game.LanguageResearch.Projects.Any(row => row.Id == second.Id && row.IsActive) &&
                game.LanguageResearch.Projects.Any(row => row.Id == rebuilt.Id && row.IsActive), "same-month rows not restored");
            var resumed = Start("Next from cursor");
            Check(direct.Id == resumed.Id && game.GameMonth == month, "next project ID changed across reload");
            GD.Print($"LANGUAGE_ID_PASS old={string.Join(",", oldRows.Select(row => row.Id))} month={month} first={first.Id} second={second.Id} rebuilt={rebuilt.Id} next={resumed.Id}");
            CheckStarterEngineRoundTrip(game, save, load);
            CheckF17BoardTrim(game, save);
            if (args.Length == 2) CheckArchiveSalesOrder(game, load, args[1]);
            exit = 0;

            void CheckOldIds() => Check(oldRows.All(old => game.LanguageResearch.Projects.Any(project =>
                project.Id == old.Id && project.LanguageId == old.Language)), "a stored project or language ID changed");

            LanguageResearchProject Start(string name)
            {
                Check(game.LanguageResearch.TryStartLanguage(new LanguageResearchPlan { Name = name,
                    Tier = LanguageResearchTier.Lightweight, Primary = LanguageOrientation.System }, GameManager.PlayerTechCompany,
                    game.CalendarYearAt(game.GameMonth), game.GameMonth % 12 + 1, out var row), "production portfolio refused " + name);
                Check(row.Id.StartsWith(Prefix, StringComparison.Ordinal) && Guid.TryParseExact(row.Id.AsSpan(Prefix.Length), "N", out _) &&
                    row.Id == row.LanguageId, "generated ID is not a valid custom language identity");
                return row;
            }
        }
        catch (Exception failure) { GD.PrintErr("LANGUAGE_ID_FAIL " + failure); }
        GetTree().Quit(exit);
    }

    private static void CheckStarterEngineRoundTrip(GameManager game, MethodInfo save, MethodInfo load)
    {
        const string key = "usedStarterEngine", source = "user://starter-engine-source.json",
            legacy = "user://starter-engine-legacy.json", output = "user://starter-engine-roundtrip.json";
        var engine = game.Engines.Single();
        Check(engine.IsStarterEngine && engine.Generation == 1, "fixture requires one generation-1 starter engine");
        var dev = game.GetNode<GameDevManager>("GameDevManager");
        (string Id, bool? Value)[] rows = [("missing", null), ("null", null), ("true", true), ("false", false)];
        foreach (var (id, value) in rows)
        {
            string uid = Guid.NewGuid().ToString("N");
            var project = new GameProject { Name = "QA starter-engine-" + id, DesktopId = uid, PlatformCatalogId = uid,
                Platform = Platform.PC, Genre = GameGenre.RPG, Theme = GameTheme.Fantasy, Phase = DevPhase.Released,
                OriginalReleaseMonth = game.GameMonth, DesktopLaunchDay = game.BusinessDay };
            project.BindEngine(engine);
            project.UsedStarterEngine = value;
            project.MarkReleased();
            project.CaptureReleaseFacts();
            dev.Projects.Add(project);
            dev.CompletedProjects.Add(project);
        }
        Check((bool)save.Invoke(game, [source]), "official starter-engine fixture save failed");
        using var saved = SaveFileIO.Read(source);
        var payload = JsonNode.Parse(saved.RootElement.GetRawText());
        foreach (string section in new[] { "projects", "completed" })
        {
            foreach (var (id, value) in rows)
            {
                var row = payload[section].AsArray().OfType<JsonObject>()
                    .Single(item => (string)item["name"] == "QA starter-engine-" + id);
                Check(row.ContainsKey(key) && (bool?)row[key] == value, $"{section}/{id}: save did not preserve the explicit marker");
                if (id == "missing") Check(row.Remove(key) && !row.ContainsKey(key), "legacy fixture still has the marker");
            }
        }
        SaveFileIO.WriteAtomic(legacy, payload.ToJsonString());
        Check((bool)load.Invoke(game, [legacy, false]), "legacy marker fixture failed to load");
        CheckRestored();
        Check((bool)save.Invoke(game, [output]), "official save after migration failed");
        using var roundtrip = SaveFileIO.Read(output);
        foreach (string section in new[] { "projects", "completed" })
            foreach (var (id, value) in rows)
            {
                var row = roundtrip.RootElement.GetProperty(section).EnumerateArray()
                    .Single(item => item.GetProperty("name").GetString() == "QA starter-engine-" + id);
                var marker = row.GetProperty(key);
                Check((marker.ValueKind == JsonValueKind.Null ? (bool?)null : marker.GetBoolean()) == Expected(id, value),
                    $"{section}/{id}: saved round-trip marker differs");
            }
        Check((bool)load.Invoke(game, [output, false]), "round-trip marker fixture failed to reload");
        CheckRestored();
        GD.Print("STARTER_ENGINE_ROUNDTRIP_PASS missing=true explicit=null,true,false sections=projects,completed");

        static bool? Expected(string id, bool? value) => id == "missing" ? true : value;
        void CheckRestored()
        {
            foreach (var section in new[] { dev.Projects, dev.CompletedProjects })
                foreach (var (id, value) in rows)
                    Check(section.Single(item => item.Name == "QA starter-engine-" + id).UsedStarterEngine == Expected(id, value),
                        id + ": restored starter-engine marker differs");
        }
    }

    private static void CheckF17BoardTrim(GameManager game, MethodInfo save)
    {
        const string slot = "user://f17-board-trim.json";
        var original = game.OutsourceTaskPool;
        var ordinary = Enumerable.Range(0, GameManager.OpenOfferLimit - 1).Select(i => Offer("QA board " + i)).ToArray();
        var garage = Offer("QA board garage");
        garage.GarageScrolling = true;
        garage.Duration = garage.Remaining = 1;
        garage.Reward = GameManager.ScrollingContractCash;
        var signed = Offer("QA board accepted");
        signed.Accepted = true;
        var named = Offer("QA board named");
        named.F17Client = "QA board client";
        named.F17Title = "QA board project";
        named.F17Work = 1;
        named.F17OfferMonth = game.GameMonth;
        named.RequiredSkill = SkillType.Art;
        var publish = typeof(GameManager).GetMethod("F17PublishNamedOutsource", Access);
        Check(publish != null, "missing production named-offer entry point");
        try
        {
            // Keep the fixture board local to this isolated career and restore the original list afterwards.
            game.OutsourceTaskPool = [garage, ..ordinary, signed];
            Check(game.OutsourceTaskPool.Count(task => !task.Accepted) == GameManager.OpenOfferLimit, "fixture did not start with eight open offers");
            publish.Invoke(game, [named]);
            Check(game.OutsourceTaskPool.SequenceEqual(new[] { garage }.Concat(ordinary.Skip(1)).Append(signed).Append(named)),
                "named offer did not rotate exactly the oldest ordinary offer");
            Check(game.OutsourceTaskPool.Count(task => !task.Accepted) == GameManager.OpenOfferLimit && signed.Accepted,
                "open offer count or accepted task changed unexpectedly");
            Check((bool)save.Invoke(game, [slot]), "official save rejected the rotated board");
            Check(SaveFileIO.Inspect(slot, out _, out bool draft) && !draft, "rotated board failed official inspection");
            using var saved = SaveFileIO.Read(slot);
            var open = saved.RootElement.GetProperty("outsourceOffers").EnumerateArray().ToArray();
            Check(open.Length == GameManager.OpenOfferLimit && open.Count(row => row.GetProperty("GarageScrolling").GetBoolean()) == 1 &&
                open.Any(row => row.GetProperty("F17Client").GetString() == named.F17Client) &&
                open.All(row => !row.GetProperty("Accepted").GetBoolean() && row.GetProperty("Name").GetString() != ordinary[0].Name),
                "saved board lost a protected offer or retained the rotated offer");
            GD.Print("F17_BOARD_TRIM_PASS open=8 named=retained garage=retained accepted=retained rotated=oldest-ordinary saved=true");
        }
        finally { game.OutsourceTaskPool = original; }

        static OutsourceTask Offer(string name) => new() { Name = name, Duration = 2, Remaining = 2, Reward = 30000,
            RequiredSkill = SkillType.Program };
    }

    private static void CheckArchiveSalesOrder(GameManager game, MethodInfo load, string path)
    {
        const string slot = "user://archive-sales-order.json";
        File.Copy(path, ProjectSettings.GlobalizePath(slot));
        Check(SaveFileIO.Inspect(slot, out _, out bool draft) && !draft, "archive checkpoint failed inspection");
        var property = typeof(GameManager).GetProperty("Industry", Access);
        Check(property != null, "missing campaign state");
        var compact = Run(reuseSlot: false);
        var reused = Run(reuseSlot: true);
        Check(!compact.Input.SequenceEqual(reused.Input, StringComparer.Ordinal), "fixture did not perturb dictionary iteration");
        Check(compact.Before == reused.Before, "archive branches did not start from the same complete world");
        Check(compact.Checkout.SequenceEqual(reused.Checkout, StringComparer.Ordinal) && compact.After == reused.After,
            "archive dictionary layout changed checkout order or complete world hash");
        GD.Print($"ARCHIVE_SALES_ORDER_PASS month={game.GameMonth} keys={compact.Input.Length} checkedOut={string.Join(",", compact.Checkout)} world={compact.After}");

        (string[] Input, string Before, string[] Checkout, string After) Run(bool reuseSlot)
        {
            Check((bool)load.Invoke(game, [slot, false]), "official archive checkpoint reload failed");
            Check(game.HasStudioClock && game.GameMonth == 70 && game.ReplayStreams?.Seed == 1980, "expected live r24 seed 1980 M70 checkpoint");
            game.Paused = true;
            var world = (IndustryCampaignData)property.GetValue(game);
            var ordered = world.ArchivedOriginalSales.OrderBy(row => row.Key, StringComparer.Ordinal).ToArray();
            Check(ordered.Length == 3, "archive fixture must contain all three disputed titles");
            var sales = new Dictionary<string, ArchivedOriginalSale>(StringComparer.Ordinal);
            if (reuseSlot)
            {
                const string placeholder = "qa-empty-slot";
                sales.Add(placeholder, ordered[0].Value);
                foreach (var row in ordered.Take(ordered.Length - 1)) sales.Add(row.Key, row.Value);
                Check(sales.Remove(placeholder), "fixture did not leave a free slot");
                sales.Add(ordered[^1].Key, ordered[^1].Value);
            }
            else foreach (var row in ordered) sales.Add(row.Key, row.Value);
            world.ArchivedOriginalSales = sales;
            var input = sales.Keys.ToArray();
            string before = game.IndustryWorldHash();
            Check(game.StepIndustryMonth() && game.GameMonth == 71, "archive branch did not close M71");
            var checkout = game.GameConsumers.CheckedOut.ToArray();
            Check(checkout.Where(salesKey => input.Contains(salesKey, StringComparer.Ordinal))
                .SequenceEqual(ordered.Select(row => row.Key), StringComparer.Ordinal), "not all three archive works checked out in ordinal order");
            return (input, before, checkout, game.IndustryWorldHash());
        }
    }

    private static void CheckExactReplayNumbers()
    {
        // Exact projection of a scaled one leaves a scaled zero before normalization.
        var zero = new StudioWallet(0f, 0m).Post(1d, StudioCashRounding.Nearest, 1.0000000000m);
        Check(zero.Balance == 1f && zero.Remainder == 0m && decimal.GetBits(zero.Remainder)[3] == 0,
            "wallet kept a scaled zero that the save omits");
        var original = new StudioWallet(65536f, 0m);
        var left = original.Post(0.00156250d, StudioCashRounding.Nearest, 0.00156250m);
        var right = original.Post(0.00156251d, StudioCashRounding.Nearest, 0.00156251m);
        Check(left.Balance == original.Balance && right.Balance == original.Balance &&
            decimal.GetBits(left.Remainder).SequenceEqual(decimal.GetBits(0.00156250m)) &&
            decimal.GetBits(right.Remainder).SequenceEqual(decimal.GetBits(0.00156251m)), "wallet changed a nonzero remainder");
        static string Hash(StudioWallet wallet) => IndustryReplayWorld.Hash("{\"cashRemainder\":" +
            System.Text.Json.JsonSerializer.Serialize(wallet.Remainder) + "}");
        Check(Hash(left) == IndustryReplayWorld.Hash("{\"cashRemainder\":0.00156250}"), "hash changed the saved decimal representation");
        Check(Hash(left) != Hash(right), "a nonzero trailing digit did not change the hash");
        GD.Print("REPLAY_EXACT_NUMBER_PASS");
    }

    private static void Check(bool condition, string error)
    {
        if (!condition) throw new InvalidOperationException(error);
    }
}
#endif
