using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Godot;

public partial class AtlasYearProbe
{
    private async Task CheckPooledOpening()
    {
        const ulong seed = 701;
        const string pooled = WorldAnnualEngine.PooledRulesVersion;
        const string exact = WorldAnnualEngine.RulesVersion;
        Require(WorldAnnualEngine.PooledOpeningFirstYear == 1981, "first pooled year is 1981");
        Require(WorldAnnualEngine.PrepareCareerOpening(1980, seed).RulesVersion == exact, "1980 routes to exact V5");
        Require(WorldAnnualEngine.PrepareCareerOpening(1990, seed).RulesVersion == pooled, "first playable year after 1981 routes to V6");
        Require(WorldAnnualEngine.PrepareCareerOpening(2010, seed, new string('A', 64)).RulesVersion == exact, "data mod uses V5");
        Require(WorldAnnualEngine.PrepareCareerOpening(2010, seed, hasScenarioMods: true).RulesVersion == exact, "scenario script mod uses V5");
        GD.Print("LATE_OPENING ROUTING threshold=1981 early=1980/V5 firstPlayable=1990/V6 dataMod=V5 scriptScenarioMod=V5");

        foreach (int year in new[] { 1990, 2010, 2030 })
        {
            var request = WorldAnnualEngine.PrepareCareerOpening(year, seed);
            var exactRequest = WorldAnnualEngine.Prepare(year, seed);
            Require(request.RulesVersion == pooled &&
                WorldAnnualEngine.CacheNumericFingerprint(pooled) != WorldAnnualEngine.CacheNumericFingerprint(exact), "isolated V6 input and cache fingerprints");
            var clock = Stopwatch.StartNew();
            var first = WorldAnnualEngine.GenerateOpening(request, useCache: true);
            long elapsed = clock.ElapsedMilliseconds;
            var repeat = WorldAnnualEngine.GenerateOpening(request);
            var otherSeed = WorldAnnualEngine.GenerateOpening(WorldAnnualEngine.PrepareCareerOpening(year, seed + 1));
            string digest = AnnualOsCandidateDigest(first);
            Require(digest == AnnualOsCandidateDigest(repeat), "same seed gives identical serialized full candidate");
            Require(first.SnapshotHash != otherSeed.SnapshotHash, "different seed changes the snapshot");
            Require(first.Years.Length == year - 1960 && first.Years[0].Year == 1960 && first.Years[^1].Year == year - 1, "complete historical observations through the cutoff");
            WorldAnnualEngine.SaveWorkerOpening(request, first, CancellationToken.None);
            var hit = WorldAnnualEngine.TryLoadWorkerOpening(request, CancellationToken.None);
            Require(hit != null && AnnualOsCandidateDigest(hit) == digest, "final-candidate cache hit preserves complete world");
            Require(WorldAnnualEngine.TryLoadWorkerOpening(exactRequest, CancellationToken.None) == null, "V5 cannot see V6 candidate");
            GD.Print($"LATE_OPENING POOL year={year} seed={seed} rules={first.RulesVersion} ms={elapsed} sha={digest} snapshot={first.SnapshotHash} alternate={otherSeed.SnapshotHash}");
            CheckAnnualOsSnapshot(first);
            CheckAnnualOsSnapshot(otherSeed);
        }
        int start = 0;
        var prior = WorldAnnualEngine.PrepareCareerOpening(1990, seed);
        var late = WorldAnnualEngine.PrepareCareerOpening(2010, seed);
        var earlier = WorldAnnualEngine.GenerateOpening(prior, useCache: true);
        var fresh = WorldAnnualEngine.GenerateOpening(late);
        var again = WorldAnnualEngine.GenerateOpening(late, progress => { if (start == 0 && progress.Stage == WorldAnnualStage.Environment) start = progress.Year; }, useCache: true);
        Require(start == 1960 && AnnualOsCandidateDigest(again) == AnnualOsCandidateDigest(fresh), "V6 currently does not restore cross-year checkpoints");
        GD.Print($"LATE_OPENING CHECKPOINT_DISABLED start={start} seed={seed} previous={earlier.Cutoff.Year}");
        var (game, _, _) = await BootCareer(1990, seed, 1, earlier, injectOpening: true);
        CheckAnnualOsMarket(game, earlier);
        var tutorial = game.GetNode<TutorialManager>("TutorialManager");
        var workflow = new NewGameWorkflow(game,
            () => tutorial.GetAvailableGenres().Where(genre => GameInitialUnlocks.IsGenreUnlocked(genre, game.WorldTechnology)).ToArray(),
            () => tutorial.GetAvailableThemes().Where(theme => GameInitialUnlocks.IsThemeUnlocked(theme, game.WorldTechnology)).ToArray());
        var draft = workflow.CreateDraft(out _);
        var languages = workflow.Languages(draft).Count(row => row.Reason == null);
        var engines = workflow.Engines(draft).Count(row => row.Reason == null);
        GD.Print($"LATE_OPENING WIZARD year=1990 seed={seed} languages={languages} engines={engines} selectedLanguage={draft.LanguageId} selectedTargets={string.Join(',', draft.SystemIds)}");
        Require(languages > 0 && engines > 0 && draft.SystemIds.Count > 0 && workflow.Estimate(draft)?.TotalPersonMonths > 0, "normal wizard can select and estimate a game");
        var issue = workflow.Submit(draft);
        Require(issue == null, $"normal wizard can sign a game: {issue}");
        var development = game.GetNode<GameDevManager>("GameDevManager");
        var signed = development.Projects.Single(row => row.WizardPlan != null);
        const string slot = "user://pooled-signed-save.json";
        Require(game.ApplySaveSlot(slot, true) && game.ApplySaveSlot(slot, false), "V6 signed game saves and loads");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        CheckIdentity(game, earlier);
        Require(development.Projects.Any(row => row.DesktopId == signed.DesktopId && row.WizardPlan != null), "V6 restores signed title");
        game.CloseIndustryHeadlessMonth();
        Require(game.GameMonth == 1 && game.AnnualHistory.RulesVersion == pooled, "V6 playable simulation advances one month");
        GD.Print($"LATE_OPENING SIGNED_RELOADED_ADVANCED id={signed.DesktopId} year=1990 month={game.GameMonth}");
    }

    private async Task CheckV5FixtureOnNewBuild(string originalPath)
    {
        const int year = 2010;
        const ulong seed = 701;
        const string expectedHash = "B56D06B4EB06817AF4DC2E09581F182A99677BEE71D6ABF51993C6E909A847C8";
        string fixtureRoot = Path.GetFullPath(".godot/atlas-year-qa") + Path.DirectorySeparatorChar;
        string path = Path.GetFullPath(originalPath);
        Require(path.StartsWith(fixtureRoot, StringComparison.OrdinalIgnoreCase), "fixture must be isolated");
        using (var file = File.OpenRead(path))
            Require(Convert.ToHexString(SHA256.HashData(file)) == "9F7D3E3DF09536E94644BD2EF5814FED1FD388D03CFE81ED3404797EF5863507", "exact old-DLL V5 fixture hash");
        var (game, _, _) = await BootCareer(year, seed, 1, null, historical: true);
        Require(game.ApplySaveSlot(path, false), "new DLL reads V5 save through production loader");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var history = game.AnnualHistory;
        Require(!game.IsHistoricalOpening && history is { RulesVersion: AnnualV5, StartYear: year, WorldSeed: seed, SnapshotHash: expectedHash } && game.GameMonth == 0, "old V5 world identity and date retained");
        Require(history.Snapshot.OperatingSystems.Installations.Sum(row => row.Units) == 227239641, "old V5 installed units retained");
        var snapshot = history.Snapshot;
        var opening = new WorldAnnualCandidate(new DateOnly(year, 1, 1), snapshot, history.Years, history.RulesVersion,
            history.DataFingerprint, history.ModFingerprint, history.WorldSeed, history.GenerationId, history.SnapshotHash);
        CheckIdentity(game, opening);
        CheckAnnualOsMarket(game, opening);
        GD.Print($"LATE_OPENING OLD_V5_LOADED year={year} seed={seed} hash={history.SnapshotHash}");
    }
}
