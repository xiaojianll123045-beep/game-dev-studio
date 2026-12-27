using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class CompetitorAI
{
    // Owned buffers for the current close. Only ReservedTitles is written during proposal selection.
    private sealed class StudioTitleInputs
    {
        public readonly List<IndustryInfluenceRelease> PlayerDesigns = new();
        private readonly Dictionary<string, IndustryInfluenceWork> _observedDesigns = new(StringComparer.Ordinal);

        public void AddObservedReport(CompetitorGameReleaseReport report)
        {
            if (report.ObservedDesign() is not {} work) return;
            var release = new IndustryInfluenceRelease(work, null) { DiscoveryPercent = 100 };
            _observedDesigns.Add(work.WorkId, work);
            if (report.CompanyId == 0) PlayerDesigns.Add(release);
            else AddRivalDesign(release);
        }

        private IndustryInfluenceWork ObservedModule(IndustryInfluenceWork work, int module, bool publicReportsOnly = false)
        {
            if (!publicReportsOnly && work.StudioId != IndustryInfluence.PlayerStudioId) return work;
            return _observedDesigns.TryGetValue(work.WorkId, out var observed) && (observed.ModuleMask & module) != 0
                ? observed : null;
        }

        public void AddPromotedMarket(IndustryCultureMarket market, bool publicReportsOnly = false)
        {
            var origin = ObservedModule(market.Origin, market.ModuleId, publicReportsOnly);
            var witness = ObservedModule(market.Witness, market.ModuleId, publicReportsOnly);
            var alternate = ObservedModule(market.Alternate, market.ModuleId, publicReportsOnly);
            if (origin != null && witness != null && alternate != null)
                PromotedMarkets.Add(market with { Origin = origin, Witness = witness, Alternate = alternate });
        }

        public readonly List<IndustryInfluenceRelease> RivalDesigns = new();
        public readonly Dictionary<string, List<int>> OwnDesignPositions = new(StringComparer.Ordinal);
        private readonly List<List<int>> _designPositionBuffers = new();
        public void AddRivalDesign(IndustryInfluenceRelease release)
        {
            // The influence archive can restore player works from older saves.
            if (release.Work.StudioId == IndustryInfluence.PlayerStudioId) return;
            if (release.Credit is {} credit && (credit.Origin.StudioId == IndustryInfluence.PlayerStudioId ||
                credit.Source.StudioId == IndustryInfluence.PlayerStudioId)) {
                var origin = ObservedModule(credit.Origin, credit.ModuleId);
                var source = ObservedModule(credit.Source, credit.ModuleId);
                release = release with { Credit = origin == null || source == null ? null : new(origin, source, credit.ModuleId) };
            }
            if (!OwnDesignPositions.TryGetValue(release.Work.StudioId, out var positions)) {
                int index = OwnDesignPositions.Count;
                if (index == _designPositionBuffers.Count) _designPositionBuffers.Add(new());
                positions = _designPositionBuffers[index];
                OwnDesignPositions.Add(release.Work.StudioId, positions);
            }
            positions.Add(RivalDesigns.Count);
            RivalDesigns.Add(release);
        }
        public readonly HashSet<string> ReservedTitles = new(StringComparer.Ordinal);
        public readonly Dictionary<(GameGenre, GameTheme), int> NicheCounts = new();
        public readonly List<StudioEngineFacts> Engines = new();
        public readonly List<GameManager.StudioCourtRight> CourtRights = new();
        public GameGenre? PlayerGenre;
        public readonly List<IndustryCultureMarket> PromotedMarkets = new();
        public StudioTitleEligibility Eligibility;
        public GameManager.StudioPlatformOffer[] PlatformOffers;
        public int HookMonth;
        public int TitleLanguage;
        public bool AcceptsNewEngineLicenses;
        public double OpenSourceThreat;

        public void Clear()
        {
            PlayerDesigns.Clear();
            _observedDesigns.Clear();
            RivalDesigns.Clear();
            foreach (var positions in OwnDesignPositions.Values) positions.Clear();
            OwnDesignPositions.Clear();
            ReservedTitles.Clear();
            NicheCounts.Clear();
            Engines.Clear();
            CourtRights.Clear();
            PlayerGenre = null;
            PromotedMarkets.Clear();
            Eligibility = null;
            PlatformOffers = null;
        }
    }

    private sealed class StudioTitleEligibility
    {
        private static readonly GameTheme[] AllThemes = Enum.GetValues<GameTheme>();
        private readonly GameGenre[] genres;
        private readonly GameTheme[] themes;
        private readonly ulong root;
        private readonly GenreMarketObservation[] observations;
        private readonly double[][] pools = new double[2][];
        private double[] signals;
        private (GameGenre Genre, GameTheme Theme)[] niches;

        public StudioTitleEligibility(GameManager game)
        {
            genres = game.EraGenres();
            themes = Array.FindAll(AllThemes, theme => GameInitialUnlocks.IsThemeUnlocked(theme, game.WorldTechnology));
            observations = game.ReadGenreObservations();
            root = IndustryReplayState.Mix((game.ReplayStreams?.Seed ?? 0UL) ^ (ulong)(uint)game.GameMonth ^ 0xc87fea1d329b1054UL);
        }

        public bool CanSelectConcept => genres.Length != 0 && themes.Length != 0;
        internal ulong PoolSeed(int batch) => IndustryReplayState.Mix(root ^ (ulong)batch);
        internal int BuiltPools => (pools[0] == null ? 0 : 1) + (pools[1] == null ? 0 : 1);

        private double[] BuildSignals()
        {
            var result = new double[genres.Length];
            double peak = 0;
            foreach (var row in observations)
            {
                if (row.SampledReleases <= 0 || !Enum.TryParse<GameGenre>(row.Genre, out var genre)) continue;
                int i = Array.IndexOf(genres, genre);
                if (i < 0) continue;
                result[i] = .5 * row.LeadingLaunchUnits + .5 * row.AverageLaunchUnits;
                peak = Math.Max(peak, result[i]);
            }
            // Baseline tickets keep every unlocked genre reachable, even without reported sales.
            for (int i = 0; i < result.Length; ++i)
                result[i] = 1 + 6 * result[i] / Math.Max(1, peak);
            return result;
        }

        private double[] BuildPool(ulong seed)
        {
            var weights = signals ??= BuildSignals();
            var cumulative = new double[genres.Length];
            double total = 0;
            for (int i = 0; i < genres.Length; ++i)
            {
                double jitter = (IndustryReplayState.Mix(seed ^ (ulong)(i + 2)) >> 32) / 4294967296d;
                cumulative[i] = total += weights[i] * (.5 + jitter);
            }
            return cumulative;
        }

        private (GameGenre, GameTheme)[] RarePairs(Dictionary<(GameGenre, GameTheme), int> counts)
        {
            int best = int.MaxValue;
            var pairs = new List<(GameGenre, GameTheme)>();
            foreach (var genre in genres)
            foreach (var theme in themes)
            {
                int offered = counts.GetValueOrDefault((genre, theme));
                if (offered > best) continue;
                if (offered < best) { best = offered; pairs.Clear(); }
                pairs.Add((genre, theme));
            }
            return pairs.ToArray();
        }

        public bool TrySelectConcept(RandomNumberGenerator rng, AIStrategy strategy, GameGenre? playerGenre,
            Dictionary<(GameGenre, GameTheme), int> counts, ref AIStudio.AIGameRelease game, ref int duration,
            out GameGenre drawn, FixF23Difficulty difficulty = null)
        {
            drawn = default;
            if (!CanSelectConcept) return false;
            ulong ticket = IndustryReplayState.Mix(rng.Randi());
            int batch = (int)(ticket & 1UL);
            ulong seed = PoolSeed(batch);
            var cumulative = pools[batch] ??= BuildPool(seed);
            ulong roll = IndustryReplayState.Mix(ticket ^ seed);
            double target = (roll >> 32) / 4294967296d * cumulative[^1];
            int index = Array.BinarySearch(cumulative, target);
            game.Genre = genres[index < 0 ? ~index : index];
            game.Theme = themes[rng.RandiRange(0, themes.Length - 1)];
            if (strategy == AIStrategy.NicheHunter)
            {
                var options = niches ??= RarePairs(counts);
                (game.Genre, game.Theme) = options[(int)((uint)roll % (uint)options.Length)];
            }
            else if (playerGenre is GameGenre visible && Array.IndexOf(genres, visible) >= 0)
            {
                double follow = strategy switch { AIStrategy.Aggressive => .5, AIStrategy.Copycat => .35, _ => .12 };
                if ((uint)roll / 4294967296d < follow)
                {
                    game.Genre = visible;
                    if (strategy == AIStrategy.Aggressive)
                        duration = rng.RandiRange(difficulty?.MinProductionMonths ?? 6, difficulty?.MaxProductionMonths ?? 18);
                }
            }
            drawn = game.Genre;
            return true;
        }

        public IndustryInfluenceCredit SelectModules(string studioId, AIStrategy strategy, RandomNumberGenerator rng,
            IReadOnlyList<IndustryInfluenceRelease> playerWorks, IReadOnlyList<IndustryInfluenceRelease> rivalWorks,
            ref AIStudio.AIGameRelease game, IReadOnlyList<IndustryCultureMarket> markets, GameGenre drawnGenre,
            IReadOnlyList<int> ownPositions = null)
        {
            var genre = game.Genre;
            var theme = game.Theme;
            IndustryInfluenceCredit credit;
            if (genre != drawnGenre && markets.Count > 0) {
                // Promoted markets branch on genre. Advance the shared cursor along its original path,
                // and evaluate the actual genre from the same starting state on a private generator.
                using var local = new RandomNumberGenerator { Seed = rng.Seed, State = rng.State };
                var original = game;
                original.Genre = drawnGenre;
                PlanModules(studioId, strategy, rng, playerWorks, rivalWorks, ref original, markets, ownPositions);
                credit = PlanModules(studioId, strategy, local, playerWorks, rivalWorks, ref game, markets, ownPositions);
            } else {
                credit = PlanModules(studioId, strategy, rng, playerWorks, rivalWorks, ref game, markets, ownPositions);
            }
            // A copycat can learn a module from an old release even if its genre or theme is locked today.
            if (Array.IndexOf(genres, game.Genre) < 0) game.Genre = genre;
            if (Array.IndexOf(themes, game.Theme) < 0) game.Theme = theme;
            return credit;
        }
    }

    private readonly record struct StudioTitleCandidate(string IndustryId, int Reputation, int Fans,
        float Cash, EngineLicense License, bool CanBuyEngine, double ExpectedSales, double MonthlyPayroll,
        (double Performance, double Tools, double Install, bool StoreExclusive) PlatformPreference,
        int Seats, bool[] EligibleEngineSlots, float LicensedEngineBonus, GameManager.StudioPlatformOffer[] PlatformOffers);

    private readonly record struct StudioEngineFacts(EngineBizModel Model, float Fee, float Royalty,
        bool Available, double Productivity, float QualityBonus, int Generation, bool PerSeat)
    {
        internal double Weight(in StudioTitleCandidate studio)
        {
            if (!Available) return 0;
            double cash = Math.Max(0, studio.Cash);
            double upfront = Fee * (PerSeat ? studio.Seats : 1);
            if (upfront < 0 || upfront > cash) return 0;
            double cost = Model switch {
                EngineBizModel.Subscription => upfront * 9,
                EngineBizModel.Royalty => studio.ExpectedSales * Royalty,
                _ => upfront
            };
            double operatingValue = Productivity * (3 * studio.MonthlyPayroll + .20 * studio.ExpectedSales);
            double willingness = operatingValue / (operatingValue + cost);
            double liquidity = (cash - upfront) / (cash - upfront + 2 * studio.MonthlyPayroll);
            return (1 + Productivity) * willingness * willingness * (.2 + .8 * liquidity);
        }
    }

    private void FreezeIndustryStudioTitleInputs(StudioTitleInputs inputs, int month)
    {
        inputs.HookMonth = _gameMonth;
        inputs.TitleLanguage = Loc.CurrentLang;
        var reports = ObserveStudioConceptMarket(month).ToArray();
        foreach (var report in reports) {
            inputs.AddObservedReport(report);
            if (report.Theme is not { } theme) continue;
            var niche = (report.Genre, theme);
            inputs.NicheCounts[niche] = inputs.NicheCounts.GetValueOrDefault(niche) + 1;
        }
        // A brief can identify the genre even when its theme could not be classified.
        inputs.PlayerGenre = reports.GroupBy(report => report.Genre).OrderByDescending(group => group.Count())
            .FirstOrDefault()?.Key;
        foreach (var market in _industry.PromotedMarkets(month)) inputs.AddPromotedMarket(market, publicReportsOnly: true);
        inputs.Eligibility = new StudioTitleEligibility(_gm);
        foreach (var studio in Studios) {
            if (!studio.IsOperating) continue;
            foreach (var release in studio.Releases) inputs.ReservedTitles.Add(release.Name);
        }
        foreach (var pending in UpcomingReleases) inputs.ReservedTitles.Add(pending.game.Name);

        inputs.AcceptsNewEngineLicenses = ModAPI.IsFeatureEnabled(ModAPI.Features.EngineSystem);
        inputs.OpenSourceThreat = _gm.OpenSourceEngineThreat;
        foreach (var engine in _gm.Engines) {
            var model = engine.OfferedLicenseModel;
            float fee = engine.LicenseFee(1);
            float royalty = model == EngineBizModel.Royalty ? Math.Clamp(engine.RoyaltyRate, 0, 1) : 0;
            int generation = engine.OfferedGeneration;
            double quality = engine.PublishedVersion(generation)?.Quality ?? 0;
            double merit = Math.Max(0, quality);
            inputs.Engines.Add(new(model, fee, royalty,
                engine.AvailableForNewProjects,
                .12 + .88 * merit / (28 + merit), (float)(15 * quality / (20 + quality)), generation,
                model == EngineBizModel.Subscription && engine.LicensePerSeat));
        }
        _gm.FreezeStudioCourtRights(inputs.CourtRights);
        inputs.PlatformOffers = _gm.FreezeStudioPlatformOffers(month);
    }

    private IEnumerable<CompetitorGameReleaseReport> ObserveStudioConceptMarket(int month)
    {
        var level = GlobalSettings.AiDecisionDifficulty;
        if (level <= GlobalSettings.Difficulty.Relaxed) return Array.Empty<CompetitorGameReleaseReport>();
        bool industry = level == GlobalSettings.Difficulty.Hard;
        var reports = _gm.ObserveCompetitorGameReleases(month, industry ? null : 0)
            .Where(report => report.ReleaseMonth >= month - (industry ? 24 : 12))
            .OrderByDescending(report => report.ReleaseMonth).ThenByDescending(report => report.WorkId, StringComparer.Ordinal);
        return level == GlobalSettings.Difficulty.Normal ? reports.Take(1) : reports;
    }

    private StudioTitleCandidate FreezeIndustryStudioCandidate(AIStudio studio, AIStrategy strategy, StudioTitleInputs inputs, int month)
    {
        int employees = Math.Max(1, studio.EmployeeCount);
        bool canBuy = inputs.AcceptsNewEngineLicenses && !studio.HasPlayerEngine;
        double expected = 0;
        if (canBuy) {
            int count = Math.Min(4, studio.Releases.Count);
            for (int i = studio.Releases.Count - count; i < studio.Releases.Count; i++) expected += studio.Releases[i].Sales * 20d;
            expected = count == 0 ? employees * 24000d : expected / count;
        }
        return new(IndependentStudio(studio, _gm.RivalDecisionStudioNames) ? IndustryStudioId(studio) : null, studio.Reputation, studio.Fans,
            studio.Money, studio.License, canBuy, expected, studio.MonthlyStaffCost,
            inputs.PlatformOffers.Length == 0 ? default : _gm.StudioPlatformPreferences(studio, strategy),
            employees, canBuy ? _gm.Engines.Select((_, slot) => _gm.MayOfferEngine(studio, slot)).ToArray() : [],
            EngineQualityBonus(studio.License), _gm.F05EligibleStudioOffers(studio, inputs.PlatformOffers, month));
    }

    private static string SelectStudioCourtSequel(List<GameManager.StudioCourtRight> rights, int companyId, GameGenre genre, GameTheme theme, int month)
    {
        if (rights.Count == 0) return null;
        var family = $"/{(int)genre}/{(int)theme}";
        foreach (var right in rights)
            if (right.Holder == companyId && right.Key.EndsWith(family, StringComparison.Ordinal))
                return GameTitles.LimitName($"{right.Title} {month}");
        return null;
    }

    private static (int Slot, EngineBizModel? Model, float Fee, float Royalty, int Generation, float Bonus) SelectIndustryStudioEngine(
        in StudioTitleCandidate studio, StudioTitleInputs inputs, int companyId, int month, ulong seed)
    {
        var engines = inputs.Engines;
        if (studio.License is {} signed && signed.EngineSlot >= 0 && signed.EngineSlot < engines.Count)
            return (signed.EngineSlot, signed.Model, signed.Fee, signed.Royalty, signed.Generation, studio.LicensedEngineBonus);
        if (!studio.CanBuyEngine) return (-1, null, 0, 0, 0, 0);
        double total = 1 + inputs.OpenSourceThreat;
        for (int slot = 0; slot < engines.Count; slot++)
            if (studio.EligibleEngineSlots[slot]) total += engines[slot].Weight(studio);
        double choice = CompetitorBoardPolicy.Draw(seed, month, companyId, 21) * total;
        for (int i = 0; i < engines.Count; i++) {
            if (!studio.EligibleEngineSlots[i]) continue;
            var engine = engines[i];
            choice -= engine.Weight(studio);
            if (choice >= 0) continue;
            return (i, engine.Model, engine.Fee, engine.Royalty, engine.Generation, engine.QualityBonus);
        }
        return (-1, null, 0, 0, 0, 0);
    }
}

public partial class GameManager
{
    internal readonly record struct StudioCourtRight(int Holder, string Key, string Title);

    internal void FreezeStudioCourtRights(List<StudioCourtRight> rights)
    {
        if (!HasIndustryCampaign || Court.Auctions.Count == 0) return;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = Court.Auctions.Count - 1; i >= 0; i--) {
            var lot = Court.Auctions[i];
            if (lot.Kind == CompetitorLotKind.IP && lot.Result == CompetitorLotResult.Sold && seen.Add(lot.Key))
                rights.Add(new(lot.Winner, lot.Key, lot.Title));
        }
    }

    internal static IndustryStudioDistribution SelectIndustryStudioDistribution(string studio, int fans,
        (double Performance, double Tools, double Install, bool StoreExclusive) preference, StudioPlatformOffer[] offers)
    {
        if (offers.Length == 0) return null;
        int best = -1, second = -1;
        double score = double.NegativeInfinity, nextScore = double.NegativeInfinity;
        for (int i = 0; i < offers.Length; i++) {
            double value = StudioPlatformScore(offers[i], preference);
            if (best < 0 || value > score) {
                second = best;
                nextScore = score;
                best = i;
                score = value;
            } else if (second < 0 || value > nextScore) {
                second = i;
                nextScore = value;
            }
        }
        double general = 1.65 + .12 * Math.Log10(1d + Math.Max(0, fans));
        var selected = offers[best];
        if (score < general) return new(null, false, score, AlternativeName: selected.Name);
        double alternative = Math.Max(general, nextScore);
        bool firstParty = selected.SystemId == null && selected.ProductId == 0 && selected.Maker == studio;
        return new(selected.Sign(score), firstParty && selected.AllowsExclusive && score - alternative >= .60, alternative,
            AlternativeName: second >= 0 && nextScore > general ? offers[second].Name : null);
    }
}
