#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;

public partial class ParityCareer : Node
{
    private const ulong Seed = 198001;
    private const int Months = 600;
    private const int ReloadMonth = 300;
    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    public override async void _Ready()
    {
        try {
            var args = OS.GetCmdlineUserArgs();
            string output = args[0];
            string mode = args[1];
            bool catchUp = mode == "catch-up";
            bool reload = mode == "reload";
            if (!catchUp && !reload && mode != "continuous") throw new ArgumentException(mode);
            string input = catchUp ? args[2] : "";
            bool ageFixture = !catchUp && args[2] == "founder-age-19";
            if (!catchUp && !ageFixture && args[2] != "default") throw new ArgumentException(args[2]);
            string profile = Path.Combine(output, "profile");
            string relativeUserData = Path.GetRelativePath(profile, OS.GetUserDataDir());
            if (Path.IsPathRooted(relativeUserData) || relativeUserData == ".." ||
                relativeUserData.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                throw new InvalidOperationException($"Godot user data falls outside the run profile: {OS.GetUserDataDir()}");
            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = 1;
            Loc.Init();
            GlobalSettings.IndustryCareerStarted = true;
            GlobalSettings.NewGame = !catchUp;
            GlobalSettings.LoadGame = catchUp;
            GlobalSettings.AutoSaveEnabled = false;
            GlobalSettings.MultiplayerCareerSaves = false;
            GlobalSettings.TutorialCompleted = true;
            GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
            GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            GlobalSettings.CustomSavePath = input;
            StudioSaveLibrary.ActivePath = null;
            GD.Seed(Seed);

            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.EnableIndustryHeadless();
            if (!catchUp) game.SetIndustryReplaySeed(Seed);
            game.Paused = true;
            await Frame();
            GetTree().Root.AddChild(game);
            game.PrepareParityFounderPresentation();
            GetTree().CurrentScene = game;
            for (int frame = 0; frame < 180 && game.Engines.Count == 0; frame++) await Frame();
            if (catchUp) {
                game.ObserveParityLicense(output, input, args[3]);
            } else {
                var start = game.FindChild("FounderStart", true, false) as Button;
                if (start == null || start.Disabled || game.Founder.HasCreated)
                    throw new InvalidOperationException("The standard founder form did not initialize.");
                start.EmitSignal(BaseButton.SignalName.Pressed);
                game.Paused = true;
                var fixture = ageFixture ? game.InitializeParityYoungerFounder() : null;
                await Frame();
                ParityEvidence.WriteFile(output, "setup.json", new {
                    seed = Seed, language = GlobalSettings.Language, opening = "default FounderStart button",
                    userData = OS.GetUserDataDir(), game.CampaignStartYear, game.Founder.CompanyName,
                    reloadAt = reload ? ReloadMonth : (int?)null, fixture
                });
                game.ObserveParityCareer(output, Months, reload ? ReloadMonth : null);
            }
            GetTree().CurrentScene = this;
            game.QueueFree();
            await Frame();
            GD.Print("PARITY_CAPTURE_COMPLETE");
            GetTree().Quit();
        } catch (Exception error) {
            GD.PrintErr($"PARITY_CAPTURE_FAILED {error}");
            GetTree().Quit(1);
        }
    }
}

internal static class ParityEvidence
{
    internal static string Sha(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    internal static string Sha(string text) => Sha(Encoding.UTF8.GetBytes(text));
    internal static StreamWriter Journal(string output, string name) => new(Path.Combine(output, name)) { AutoFlush = true };
    internal static void Append(StreamWriter log, object row) => log.WriteLine(JsonSerializer.Serialize(row));
    internal static void WriteFile(string output, string name, object data) =>
        File.WriteAllText(Path.Combine(output, name), JsonSerializer.Serialize(data));
}

public partial class GameManager
{
    // Headless mode omits these layers. The production founder form still requires them during boot.
    internal void PrepareParityFounderPresentation() => CreatePresentationLayers();

    internal object InitializeParityYoungerFounder()
    {
        if (GameMonth != 0 || Kernel.Month != 0 || Industry.LastMonth != 0 || !Founder.HasCreated ||
            _empMgr.Employees.Count != 1 || _empMgr.Employees.Single() is not { IsFounder: true, BirthMonth: -300 } founder)
            throw new InvalidOperationException("The 19-year-old fixture requires the standard month-zero founder.");
        int? original = founder.BirthMonth;
        founder.BirthMonth = -19 * 12;
        return new {
            id = "founder-age-19", field = "employees[founder].birthMonth", employeeId = founder.Id,
            original, fixtureValue = founder.BirthMonth, appliedAtMonth = GameMonth,
            ageYears = founder.AgeYears(GameMonth), retirementDueMonth = founder.BirthMonth + Employee.RetirementAge * 12,
            productionDefault = false
        };
    }

    internal void ObserveParityCareer(string output, int months, int? reloadMonth)
    {
        // The driver exposes the clock and the production save/load methods. It has no business command dispatcher.
        using var commands = ParityEvidence.Journal(output, "player-commands.jsonl");
        using var timeline = ParityEvidence.Journal(output, "months.jsonl");
        using var receipts = ParityEvidence.Journal(output, "receipts.jsonl");
        using var actions = ParityEvidence.Journal(output, "driver.jsonl");
        bool IsResearchCompletion(WorldTechEvidence row) => GameMonth > 0 && row.Month == GameMonth &&
            row.Kind == WorldTechEvidenceKind.Actual && row.SourceCompanyId == null &&
            (row.Source is "ai_research" or "player_research");
        int cursor = 0;
        for (int expected = 0; expected <= months; expected++) {
            if (expected > 0) {
                bool closed = StepIndustryMonth();
                ParityEvidence.Append(actions, new { action = "StepIndustryMonth", expected, actual = GameMonth,
                    kernel = Kernel.Month, last = Industry.LastMonth, closed, terminalDefault = TerminalDefault, _gameOver });
                if (!closed) throw new InvalidOperationException($"The production month clock rejected month {expected} at {GameMonth}.");
            }
            if (expected != GameMonth || GameMonth != Kernel.Month || GameMonth != Industry.LastMonth ||
                Kernel.InFlight.HasValue || Kernel.Interrupted || !HasStudioClock || TerminalDefault ||
                !Founder.HasCreated || _empMgr.Employees.Count == 0 || !HasIndustryCampaign)
                throw new InvalidOperationException($"Career or player continuity failed at {expected} ({GameMonth}/{Kernel.Month}/{Industry.LastMonth}, default={TerminalDefault}, gameOver={_gameOver}, roster={_empMgr.Employees.Count}).");

            string raw = SerializeSaveJson(includeCampusLayout: false);
            byte[] world = IndustryReplayWorld.Canonical(raw);
            using var canonical = JsonDocument.Parse(world);
            var state = WorldTechnology.ToSave().Evidence;
            if (state.Count < cursor) throw new InvalidOperationException("World-technology receipt cursor went backwards.");
            var additions = state.Skip(cursor).ToArray();
            var origins = additions.Select(row => row.TechId).Distinct(StringComparer.Ordinal)
                .Select(techId => WorldTechnology.FirstEvidence(techId)).Where(row => row != null).ToArray();
            var catchUpOrigins = origins.Where(row => row.Month == GameMonth && row.Kind == WorldTechEvidenceKind.Actual &&
                row.Source == "ai_research" && additions.Contains(row)).ToArray();
            bool captureResearch = additions.Any(IsResearchCompletion) || catchUpOrigins.Length > 0;
            string checkpoint = expected == 0 ? "opening.json" : expected == months ? "final.json" :
                expected == reloadMonth ? "midpoint.json" : captureResearch ? $"observed-research-{expected:D3}.json" : null;
            if (checkpoint != null) SaveParityCheckpoint(output, checkpoint, actions);
            foreach (var (row, index) in additions.Select((row, index) => (row, index))) {
                ParityEvidence.Append(receipts, new {
                    observedMonth = expected, cursor = cursor + index, receipt = row,
                    canonicalIdKnown = WorldTechCatalog.PrerequisitesFor(row.TechId) != null,
                    firstOriginAtObservation = origins.FirstOrDefault(origin => origin.TechId == row.TechId),
                    researchCompletionSlot = IsResearchCompletion(row) ? checkpoint : null,
                    openingPlayerHolding = expected == 0 && WorldTechnology.HasAcquired(PlayerTechCompany, row.TechId)
                });
            }
            cursor = state.Count;
            var streams = ReplayStreams ?? throw new InvalidOperationException("The production replay streams are unavailable.");
            ParityEvidence.Append(timeline, new {
                month = expected, kernelMonth = Kernel.Month, lastMonth = Industry.LastMonth,
                worldSha256 = ParityEvidence.Sha(world), preciseSlotProjectionSha256 = ParityEvidence.Sha(raw),
                sectionSha256 = ParitySectionHashes(canonical.RootElement), receiptCount = cursor,
                playerCompanyId = PlayerTechCompany, playerCash = _res.Money, staff = _empMgr.Employees.Count,
                companies = ParityCompanies(), replaySeed = streams.Seed, streams.Positions, checkpoint
            });
            foreach (var origin in catchUpOrigins) ObserveParityCatchUp(output, checkpoint, origin);
            if (expected % 50 == 0) GD.Print($"PARITY_MONTH {expected}");
            if (expected == reloadMonth) {
                bool loaded = LoadGame(Path.Combine(output, checkpoint));
                ParityEvidence.Append(actions, new { action = "LoadGame", slot = checkpoint, expected, loaded,
                    actual = GameMonth, worldSha256 = loaded ? IndustryWorldHash().ToLowerInvariant() : null });
                if (!loaded || expected != GameMonth || !state.SequenceEqual(WorldTechnology.ToSave().Evidence))
                    throw new InvalidOperationException($"Production reload failed to preserve month or technology evidence at {expected}.");
            }
        }
    }

    private void SaveParityCheckpoint(string output, string slot, StreamWriter actions)
    {
        string path = Path.Combine(output, slot);
        if (!SaveGame(path)) throw new IOException($"Production save failed: {path}");
        using var save = SaveFileIO.Read(path);
        if (SavedStudioClock.Read(save.RootElement).Month != GameMonth)
            throw new InvalidOperationException($"Written slot {slot} has a different clock.");
        ParityEvidence.Append(actions, new { action = "SaveGame", slot, month = GameMonth,
            sha256 = ParityEvidence.Sha(File.ReadAllBytes(path)) });
    }

    private object ParityCompanies() => new {
        player = new { id = PlayerTechCompany, name = Founder.CompanyName },
        registered = Industry.CompanyRegister.Companies.Select((key, index) => new { id = index + 1, key }),
        studios = _competitor.Studios.Select(s => new { id = RivalTechCompany(s.Name), s.Name, s.IsOperating, s.IsAcquired }),
        activeLegalIds = Population.Active.Select(c => c.Id),
        archivedLegalIds = Population.Archive.Select(c => c.Id)
    };

    private static SortedDictionary<string, string> ParitySectionHashes(JsonElement canonical)
    {
        var hashes = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var field in canonical.EnumerateObject()) {
            if (field.Name is "industryCampaign" or "replaySimulation") {
                foreach (var section in field.Value.EnumerateObject())
                    hashes.Add($"{field.Name}/{section.Name}", ParityEvidence.Sha(section.Value.GetRawText()));
            } else hashes.Add(field.Name, ParityEvidence.Sha(field.Value.GetRawText()));
        }
        return hashes;
    }

    private void ObserveParityCatchUp(string output, string slot, WorldTechEvidence origin)
    {
        var seller = _competitor.Studios.FirstOrDefault(s => RivalTechCompany(s.Name) == origin.CompanyId);
        var quotes = seller == null ? [] : RivalTechnologyQuotes(seller).Where(q => q.TechId == origin.TechId).ToArray();
        var samples = ListRivalTeardownSamples().Where(s => s.SourceCompanyId == origin.CompanyId && s.TechId == origin.TechId).ToArray();
        ParityEvidence.WriteFile(output, $"catch-up-{GameMonth:D3}-{ParityEvidence.Sha(origin.EvidenceId)[..12]}.json", new {
            month = GameMonth, slot, origin, playerHasAcquisitionEvidence = WorldTechnology.HasAcquired(PlayerTechCompany, origin.TechId),
            playerCash = _res.Money, playerDue = StudioDue, sellerCash = seller?.Money, quotes, samples
        });
    }
}
#endif
