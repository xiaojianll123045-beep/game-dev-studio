using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

internal static partial class WorldAnnualEngine
{
    // Runtime continuation data for the annual cache. The cache binds it to the input and Mod fingerprints.
    internal sealed record Checkpoint
    {
        public required int ClosedYear { get; init; }
        public required string RulesVersion { get; init; }
        [JsonIgnore(Condition = JsonIgnoreCondition.Never)] // Legacy rules deliberately store a null registration.
        public required string RegistrationFingerprint { get; init; }
        public required ReplayCheckpoint Replay { get; init; }
        public required WorldAnnualRegion[] Regions { get; init; }
        public required BudgetCheckpoint[] Budgets { get; init; }
        public required WorldAnnualFirm[] Firms { get; init; }
        public required WorldAnnualProduct[] Products { get; init; }
        public required WorldAnnualTechnology[] Technologies { get; init; }
        public required WorldAnnualProject[] Projects { get; init; }
        public required WorldAnnualContract[] Contracts { get; init; }
        public required WorldAnnualEvent[] PendingEvents { get; init; }
        public required WorldAnnualLoan[] Loans { get; init; }
        public required WorldAnnualExternalAccount[] Accounts { get; init; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public WorldAnnualServicePool[] ServicePools { get; init; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public LanguageCheckpoint LanguageEvolution { get; init; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public OsCheckpoint OsEvolution { get; init; }
        public required Dictionary<string, int> Seats { get; init; }
        public required int[] BrandCombinations { get; init; }
        public required Dictionary<string, int> ReleaseSerials { get; init; }
        public required Dictionary<string, int> ResearchSerials { get; init; }
        public required string[] PublicKnowledge { get; init; }
        public required KnowledgeCheckpoint[] KnowledgeDates { get; init; }
        public required int AdmissionYear { get; init; }
        public required SectorAmount[] SalesByIndustry { get; init; }
        public required SectorAmount[] PreviousSales { get; init; }
        public required SectorAmount[] ConsumerGaps { get; init; }
    }

    internal sealed record ReplayCheckpoint(int Version, ulong Seed, Dictionary<string, ulong> Positions,
        Dictionary<string, string> StudioKeys);
    internal sealed record KnowledgeCheckpoint(string Company, string Tech, DateOnly Date);
    internal sealed record SectorAmount(string AreaId, string Industry, decimal Amount);
    internal sealed record BudgetCheckpoint(string RegionId, decimal Household, decimal Institution,
        long HouseholdHardwareRemaining, long HardwareSales, long GameSales, int GameReleases,
        long[] HardwareByQuarter, long[] GamesByQuarter, int[] GameReleasesByQuarter,
        decimal HouseholdSpent, decimal InstitutionSpent, decimal WagesPaid, long StaffPaid);

    private sealed partial class Simulation
    {
        private int checkpointClosedYear;

        private WorldAnnualServicePool[] CaptureServicePools() => servicePools.Count == 0 ? null :
            servicePools.Values.OrderBy(row => row.EconomyId, StringComparer.Ordinal).ToArray();

        internal Checkpoint CaptureCheckpoint()
        {
            if (checkpointClosedYear < FirstYear)
                throw new InvalidOperationException("An annual checkpoint requires a closed year.");

            return new()
            {
                ClosedYear = checkpointClosedYear,
                RulesVersion = rulesVersion,
                RegistrationFingerprint = registration?.Fingerprint,
                Replay = new(random.Version, random.Seed, CopyMap(random.Positions), CopyMap(random.StudioKeys)),
                Regions = regionalState.Values.ToArray(),
                Budgets = Regions.Select(id => CaptureBudget(id, budgets[id])).ToArray(),
                Firms = firms.Values.ToArray(),
                // Stock updates use copy-on-write. Technology prerequisites never mutate after publication.
                Products = products.Values.ToArray(),
                Technologies = technologies.ToArray(),
                Projects = projects.Values.ToArray(),
                Contracts = contracts.Values.ToArray(),
                PendingEvents = events.UnorderedItems.Select(item => item.Element).Order(EventOrder).ToArray(),
                Loans = loans.Values.ToArray(),
                Accounts = accounts.Values.ToArray(),
                ServicePools = CaptureServicePools(),
                LanguageEvolution = CaptureLanguageCheckpoint(),
                OsEvolution = CaptureOsCheckpoint(),
                Seats = CopyMap(seats),
                BrandCombinations = brandCombinations.ToArray(),
                ReleaseSerials = CopyMap(releaseSerials),
                ResearchSerials = CopyMap(researchSerials),
                PublicKnowledge = publicKnowledge.ToArray(),
                KnowledgeDates = knowledgeDates.Select(row => new KnowledgeCheckpoint(row.Key.Company, row.Key.Tech, row.Value)).ToArray(),
                AdmissionYear = admissionYear,
                SalesByIndustry = CaptureAmounts(salesByIndustry),
                PreviousSales = CaptureAmounts(previousSales),
                ConsumerGaps = CaptureAmounts(consumerGaps)
            };
        }

        // Restore into a fresh Simulation constructed with initializeBaseline: false.
        // If validation fails, discard that instance and fall back to normal generation.
        internal void RestoreCheckpoint(Checkpoint checkpoint)
        {
            ArgumentNullException.ThrowIfNull(checkpoint);
            if (regionalState.Count != 0 || checkpointClosedYear != 0)
                throw new InvalidOperationException("An annual checkpoint requires an uninitialized simulation.");
            if (checkpoint.ClosedYear < FirstYear || checkpoint.ClosedYear >= WorldOpening.Years[^1] ||
                checkpoint.RulesVersion != rulesVersion || checkpoint.RegistrationFingerprint != registration?.Fingerprint ||
                checkpoint.Replay == null || checkpoint.Replay.Version != random.Version || checkpoint.Replay.Seed != random.Seed ||
                checkpoint.AdmissionYear != (rulesVersion == LegacyRulesVersion ? 0 : checkpoint.ClosedYear))
                throw Invalid("checkpoint", "incompatible simulation identity or closing year");
            ValidateServicePools(checkpoint.ServicePools, checkpoint.ClosedYear, registration != null, "checkpoint/servicePools");

            // The RNG stream cache is initially empty. Named streams recreate their origins from the seed
            // and advance from the restored positions when first used.
            CopyEntries(random.Positions, checkpoint.Replay.Positions);
            CopyEntries(random.StudioKeys, checkpoint.Replay.StudioKeys);
            LoadRows(regionalState, checkpoint.Regions, row => row.RegionId);
            LoadRows(firms, checkpoint.Firms, row => row.Id);
            LoadRows(products, checkpoint.Products, row => row.Id, CopyProduct);
            foreach (var row in RequireRows(checkpoint.Technologies)) technologies.Add(CopyTechnology(row));
            LoadRows(projects, checkpoint.Projects, row => row.CompanyId);
            LoadRows(contracts, checkpoint.Contracts, row => row.Id);
            LoadRows(loans, checkpoint.Loans, row => row.Id);
            LoadRows(accounts, checkpoint.Accounts, row => row.Id);
            if (checkpoint.ServicePools != null)
                LoadRows(servicePools, checkpoint.ServicePools, row => row.EconomyId);

            CopyEntries(seats, checkpoint.Seats);
            brandCombinations.UnionWith(RequireRows(checkpoint.BrandCombinations));
            CopyEntries(releaseSerials, checkpoint.ReleaseSerials);
            CopyEntries(researchSerials, checkpoint.ResearchSerials);
            publicKnowledge.UnionWith(RequireRows(checkpoint.PublicKnowledge));
            foreach (var row in RequireRows(checkpoint.KnowledgeDates))
                knowledgeDates.Add((row.Company, row.Tech), row.Date);
            RestoreLanguages(checkpoint.LanguageEvolution);
            RestoreOperatingSystems(checkpoint.OsEvolution, checkpoint.ClosedYear);

            admissionYear = checkpoint.AdmissionYear;
            // PrepareIndustryMarkets rolls the just-closed sales into previousSales. AdmitIndustry
            // consumes the saved household gaps before DecideIndustry clears them.
            RestoreAmounts(salesByIndustry, checkpoint.SalesByIndustry);
            RestoreAmounts(previousSales, checkpoint.PreviousSales);
            RestoreAmounts(consumerGaps, checkpoint.ConsumerGaps);
            foreach (var row in RequireRows(checkpoint.Budgets))
            {
                if (!environments.TryGetValue((checkpoint.ClosedYear, row.RegionId), out var environment))
                    throw Invalid("checkpoint/budgets", "missing closing-year environment");
                budgets.Add(row.RegionId, RestoreBudget(environment, row));
            }
            if (regionalState.Count != Regions.Length || budgets.Count != Regions.Length ||
                Regions.Any(id => !regionalState.ContainsKey(id) || !budgets.ContainsKey(id)))
                throw Invalid("checkpoint/regions", "incomplete region or budget records");

            RebuildCheckpointIndexes(checkpoint);
            // Admission budgets, staffing, license queues, platform selection, route access and
            // production work are year/date-local. Their normal next-year entry points rebuild them.
            checkpointClosedYear = checkpoint.ClosedYear;
        }

        private void RebuildCheckpointIndexes(Checkpoint checkpoint)
        {
            foreach (var product in products.Values)
            {
                if (!firms.TryGetValue(product.CompanyId, out var owner))
                    throw Invalid("checkpoint/products", "missing owner");
                if (!owner.Active) continue;
                if (!productIdsByOwner.TryGetValue(owner.Id, out var owned))
                    productIdsByOwner.Add(owner.Id, owned = new());
                owned.Add(product.Id);
            }
            foreach (var contract in contracts.Values)
                pendingBySeller[contract.SellerId] = pendingBySeller.GetValueOrDefault(contract.SellerId) + 1;

            var close = new DateOnly(checkpoint.ClosedYear, 12, 31);
            var eventIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in RequireRows(checkpoint.PendingEvents))
            {
                if (string.IsNullOrEmpty(item.Id) || item.DueOn <= close || !eventIds.Add(item.Id))
                    throw Invalid("checkpoint/events", "invalid or duplicate pending event");
                events.Enqueue(item, item);
            }
        }

        private static BudgetCheckpoint CaptureBudget(string id, RegionBudget budget) => new(id, budget.Household,
            budget.Institution, budget.HouseholdHardwareRemaining, budget.HardwareSales, budget.GameSales, budget.GameReleases,
            (long[])budget.HardwareByQuarter.Clone(), (long[])budget.GamesByQuarter.Clone(), (int[])budget.GameReleasesByQuarter.Clone(),
            budget.HouseholdSpent, budget.InstitutionSpent, budget.WagesPaid, budget.StaffPaid);

        private static RegionBudget RestoreBudget(WorldAnnualEnvironment environment, BudgetCheckpoint row)
        {
            var budget = new RegionBudget(environment)
            {
                Household = row.Household,
                Institution = row.Institution,
                HouseholdHardwareRemaining = row.HouseholdHardwareRemaining,
                HardwareSales = row.HardwareSales,
                GameSales = row.GameSales,
                GameReleases = row.GameReleases,
                HouseholdSpent = row.HouseholdSpent,
                InstitutionSpent = row.InstitutionSpent,
                WagesPaid = row.WagesPaid,
                StaffPaid = row.StaffPaid
            };
            CopyQuarters(row.HardwareByQuarter, budget.HardwareByQuarter);
            CopyQuarters(row.GamesByQuarter, budget.GamesByQuarter);
            CopyQuarters(row.GameReleasesByQuarter, budget.GameReleasesByQuarter);
            return budget;
        }

        private static void CopyQuarters<T>(T[] source, T[] destination)
        {
            if (source == null || source.Length != destination.Length)
                throw Invalid("checkpoint/budgets", "invalid quarterly record");
            Array.Copy(source, destination, source.Length);
        }

        private static SectorAmount[] CaptureAmounts(Dictionary<(string, string), decimal> amounts) =>
            amounts.Select(row => new SectorAmount(row.Key.Item1, row.Key.Item2, row.Value)).ToArray();

        private static void RestoreAmounts(Dictionary<(string, string), decimal> destination, SectorAmount[] amounts)
        {
            foreach (var row in RequireRows(amounts)) destination.Add((row.AreaId, row.Industry), row.Amount);
        }

        private static WorldAnnualProduct CopyProduct(WorldAnnualProduct row) => row with { Stocks = RequireRows(row.Stocks).ToArray() };
        private static WorldAnnualTechnology CopyTechnology(WorldAnnualTechnology row) =>
            row with { Prerequisites = RequireRows(row.Prerequisites).ToArray() };

        private static Dictionary<string, T> CopyMap<T>(Dictionary<string, T> source) => new(source, StringComparer.Ordinal);

        private static void CopyEntries<T>(Dictionary<string, T> destination, Dictionary<string, T> source)
        {
            if (source == null) throw Invalid("checkpoint", "missing map");
            foreach (var row in source) destination.Add(row.Key, row.Value);
        }

        private static void LoadRows<T>(Dictionary<string, T> destination, T[] rows, Func<T, string> key, Func<T, T> copy = null)
            where T : class
        {
            foreach (var row in RequireRows(rows)) destination.Add(key(row), copy == null ? row : copy(row));
        }

        private static T[] RequireRows<T>(T[] rows)
        {
            if (rows == null || (!typeof(T).IsValueType && Array.IndexOf(rows, default(T)) >= 0))
                throw Invalid("checkpoint", "missing records");
            return rows;
        }
    }
}
