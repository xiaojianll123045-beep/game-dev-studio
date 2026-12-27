using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;

public static partial class DmExposureDecision
{
    private readonly struct Scratch<T> : IDisposable
    {
        internal readonly T[] Rows;
        internal Scratch(int count) => Rows = count == 0 ? Array.Empty<T>() : System.Buffers.ArrayPool<T>.Shared.Rent(count);
        public void Dispose()
        {
            if (Rows is { Length: > 0 }) System.Buffers.ArrayPool<T>.Shared.Return(Rows,
                System.Runtime.CompilerServices.RuntimeHelpers.IsReferenceOrContainsReferences<T>());
        }
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRow { public double Weight, Suffix; public ulong Seed; public long Take; public int Offset, Length, Kind, Index; }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NativeBatch(ref NativeRow rows, int size, long count, ref ushort ids, int length, ulong prefix, ulong domain, long start);
    [StructLayout(LayoutKind.Sequential)]
    internal struct Slice { internal long Count, Offset, Remaining; internal int Member, Action; }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int SliceBatch(ref long sizes, int members, int actions, ref Slice output, int capacity);
    [StructLayout(LayoutKind.Sequential)]
    internal struct ObservationDraw
    {
        internal ulong Reach, Awareness, Consider, Position, Domain;
        internal double ReachChance, NoticeChance, Fit, Value, Fatigue, Trust;
        internal long Reached, Aware, Considered, Start;
    }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private delegate int ObserveBatch(ref ObservationDraw row, long count, [MarshalAs(UnmanagedType.LPWStr)] string scope, int length);
    private static ObserveBatch ObserveNative;
    private static ObserveBatch ObserveFollowup;
    private static NativeBatch AllocateFollowup;
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate double TendencyBatch(double quality, double fit, double pull, double fatigue, double cost, double time, double trust);
    private static TendencyBatch Tendency;
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int PoolBatch(ulong seed, int count, int skip, ref int output, int limit);
    internal static PoolBatch Pool { get; private set; }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int ResearchBatch(ulong seed, ref double scores, int count);
    internal static ResearchBatch ResearchBands { get; private set; }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int ProjectBatch(ulong seed, ref double scores, ref int meta, int count, ref int top, int cap);
    internal static ProjectBatch Projects { get; private set; }
#if DEBUG
    internal static readonly bool VerifyProjects = Environment.GetEnvironmentVariable("GDT_PROJECTS") == "verify";
#endif
    internal static readonly bool VerifySlices = Environment.GetEnvironmentVariable("GDT_NATIVE_SLICES") == "verify";
    [StructLayout(LayoutKind.Sequential)]
    private struct Arc { public long Start, Considered, Saving; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Edge { public long Position; public ulong Mask; }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int SweepBatch(ref Arc rows, int size, long count, ref Edge edges, int capacity);
    private static SweepBatch Sweep;
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int WideBatch(ref Arc rows, int n, long total, ref Edge edges, int size, ref ulong words, int wordCount, ref int changes, int changeCount);
    private static WideBatch Wide;
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int LedgerBatch(ref long data, int count, ref long result);
    internal static LedgerBatch Ledger { get; private set; }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int ProfileBatch(ref byte bytes, int length, ref int offsets, int count, ref int ids);
    internal static ProfileBatch GroupProfiles { get; private set; }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int HouseholdBatch(ref long sizes, int n, long first, long rest, out long offset);
    internal static HouseholdBatch HouseholdCut { get; private set; }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    internal delegate long HistoryBatch(long n, long owners, long draws, ulong seed, [MarshalAs(UnmanagedType.LPWStr)] string key, int length);
    internal static HistoryBatch HistoryDraw { get; private set; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct Threat { public double Share, Last, Same, Other; }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int ThreatBatch(ref Threat rows, int count, double share, double growth);
    internal static ThreatBatch QuarterThreat { get; private set; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct Partner { public double Priority, Share; public int Id, Index; }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int RankBatch(ref Partner rows, int count, int limit);
    internal static RankBatch Rank { get; private set; }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int SaveScanner(ref byte data, int length, ref byte stack, int limit, ref int level);
    internal static SaveScanner ScanSave { get; private set; }
    private static nint NativeModule;
    internal static readonly SliceBatch SplitBatch = LoadSlices();
    private static SliceBatch LoadSlices()
    {
        if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64) return null;
        var path = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(DmExposureDecision).Assembly.Location) ?? AppContext.BaseDirectory, "DmAllocation.dll");
        if (System.Runtime.Intrinsics.X86.Avx2.IsSupported)
        {
            string optimized = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path)!, "DmAllocationAvx2.dll");
            if (System.IO.File.Exists(optimized)) path = optimized;
        }
#if DEBUG
        if (SteamManager.QaIsolationActive)
        {
            if (Environment.GetEnvironmentVariable("GDT_NATIVE_SLICES") == "off") return null;
        }
#endif
        if (!System.IO.Path.IsPathFullyQualified(path) || !System.IO.File.Exists(path))
        {
            if (VerifySlices) throw new DllNotFoundException(path);
            return null;
        }
        var module = NativeLibrary.Load(path);
        NativeModule = module;
        string observeEntry = "dm_observe_v1";
        if (DecisionMode == "grid") observeEntry = "dm_observe_grid_v1";
        if (DecisionMode == "fuzzy")
        {
            observeEntry = "dm_observe_fuzzy_v1";
            ObserveFollowup = Marshal.GetDelegateForFunctionPointer<ObserveBatch>(NativeLibrary.GetExport(module, "dm_observe_grid_v1"));
            AllocateFollowup = Marshal.GetDelegateForFunctionPointer<NativeBatch>(NativeLibrary.GetExport(module, "dm_range_v1"));
            Tendency = Marshal.GetDelegateForFunctionPointer<TendencyBatch>(NativeLibrary.GetExport(module, "dm_tendency_v1"));
            Pool = Marshal.GetDelegateForFunctionPointer<PoolBatch>(NativeLibrary.GetExport(module, "dm_pool_v1"));
            ResearchBands = Marshal.GetDelegateForFunctionPointer<ResearchBatch>(NativeLibrary.GetExport(module, "dm_research_v1"));
            Projects = Marshal.GetDelegateForFunctionPointer<ProjectBatch>(NativeLibrary.GetExport(module, "dm_projects_v1"));
        }
        ObserveNative = Marshal.GetDelegateForFunctionPointer<ObserveBatch>(NativeLibrary.GetExport(module, observeEntry));
        HistoryDraw = Marshal.GetDelegateForFunctionPointer<HistoryBatch>(NativeLibrary.GetExport(module, "dm_history_v1"));
        ScanSave = Marshal.GetDelegateForFunctionPointer<SaveScanner>(NativeLibrary.GetExport(module, "dm_save_scan_v1"));
        Rank = Marshal.GetDelegateForFunctionPointer<RankBatch>(NativeLibrary.GetExport(module, "dm_rank_v1"));
        QuarterThreat = Marshal.GetDelegateForFunctionPointer<ThreatBatch>(NativeLibrary.GetExport(module, "dm_threat_v1"));
        HouseholdCut = Marshal.GetDelegateForFunctionPointer<HouseholdBatch>(NativeLibrary.GetExport(module, "dm_households_v1"));
        Ledger = Marshal.GetDelegateForFunctionPointer<LedgerBatch>(NativeLibrary.GetExport(module, "dm_ledger_v1"));
        GroupProfiles = Marshal.GetDelegateForFunctionPointer<ProfileBatch>(NativeLibrary.GetExport(module, "dm_profiles_v1"));
        Sweep = Marshal.GetDelegateForFunctionPointer<SweepBatch>(NativeLibrary.GetExport(module, "dm_sweep_v1"));
        Wide = Marshal.GetDelegateForFunctionPointer<WideBatch>(NativeLibrary.GetExport(module, "dm_wide_v1"));
        var batch = Marshal.GetDelegateForFunctionPointer<SliceBatch>(NativeLibrary.GetExport(module, "dm_slices_v3"));
        Godot.GD.Print($"NATIVE SLICES v3 verify={VerifySlices} library={System.IO.Path.GetFileName(path)}");
        return batch;
    }
    private static string DecisionMode => SelectedMode.Value;
    private static class SelectedMode
    {
        internal static readonly string Value = ReadMode();
        private static string ReadMode()
        {
#if DEBUG
            if (VerifySlices) return "on";
            if (SteamManager.QaIsolationActive && Environment.GetEnvironmentVariable("GDT_NATIVE_ALLOC") is string mode && (mode == "on" || mode == "off" || mode == "verify" || mode == "range" || mode == "grid" || mode == "fuzzy")) return mode;
#endif
            return "fuzzy";
        }
    }
    private static class NativeAllocator
    {
        internal static readonly string Mode = DecisionMode;
        internal static readonly NativeBatch Run = Load();
        private static NativeBatch Load()
        {
            if (Mode == "off") return null;
            var module = NativeModule;
            if (module == 0 && Mode != "verify") return null;
            if (module == 0) throw new DllNotFoundException("Native allocation requires the project library");
#if DEBUG
            if (Mode == "fuzzy" && SteamManager.QaIsolationActive && Environment.GetEnvironmentVariable("GDT_SINGLE_DRAW") == "1")
            {
                Godot.GD.Print("NATIVE ALLOC mode=single-draw");
                return Marshal.GetDelegateForFunctionPointer<NativeBatch>(NativeLibrary.GetExport(module, "dm_single_draw_v1"));
            }
#endif
            var fn = Marshal.GetDelegateForFunctionPointer<NativeBatch>(NativeLibrary.GetExport(module, Mode == "fuzzy" ? "dm_fuzzy_v1" : Mode is "range" or "grid" ? "dm_range_v1" : "dm_allocate_v2"));
            Godot.GD.Print($"NATIVE ALLOC mode={Mode}");
            return fn;
        }
    }
#if DEBUG
    internal sealed class RetailProfileTiming
    {
        internal long NativeTicks, EmptyTicks, NativeCalls;
        internal sealed class Stage(string name)
        {
            internal string Name { get; } = name;
            internal long Ticks, Bytes;

            internal void Finish((long Ticks, long Bytes) start)
            {
                Ticks += System.Diagnostics.Stopwatch.GetTimestamp() - start.Ticks;
                Bytes += GC.GetAllocatedBytesForCurrentThread() - start.Bytes;
            }
        }

        internal readonly Stage Prepare = new("Prepare"), ProfileKeys = new("ProfileKeys"),
            Group = new("Group"), Pull = new("PullShared"), Observe = new("CandidateObserve"),
            Choose = new("IntervalChoice"), CandidateFilter = new("IntervalChoice.CandidateFilter"),
            DeviceMotivation = new("IntervalChoice.DeviceMotivation"),
            PositiveSort = new("IntervalChoice.OptimizedPositiveSort"),
            ChoiceSeed = new("IntervalChoice.OptimizedChoiceSeed"), Commit = new("Commit");
        internal long BuyerLayers, Representatives, ProfileKeyCalls, Profiles, Candidates, Quotes, Intervals, Choices,
            MatchingLayers, AppliedSlices, Households;

        internal static (long Ticks, long Bytes) Start() =>
            (System.Diagnostics.Stopwatch.GetTimestamp(), GC.GetAllocatedBytesForCurrentThread());
    }
#endif

    private static readonly (int Quota, DmExposureSource[] Sources)[] Quotas =
    {
        (3, new[] { DmExposureSource.Following }),
        (3, new[] { DmExposureSource.Preference }),
        (2, new[] { DmExposureSource.Advertisement }),
        (2, new[] { DmExposureSource.Media, DmExposureSource.PlatformChart }),
        (2, new[] { DmExposureSource.Social, DmExposureSource.PlatformRecommendation, DmExposureSource.Exhibition }),
        (1, new[] { DmExposureSource.PhysicalShelf, DmExposureSource.PlatformStore }),
        (2, new[] { DmExposureSource.Exploration })
    };

    private sealed class Candidate(DmExposureTarget target, DmExposureListing[] sharedQuotes = null)
    {
        internal ActionTotal PurchaseAction { get; set; }
        internal Dictionary<ActionTotal, ActionTotal> TargetedSaves;
        internal long LastBundleEligibilityStart = -1;
        internal DmExposureTarget Target { get; } = target;
        internal readonly List<DmExposureListing> PulledQuotes = sharedQuotes == null ? new() : null;
        internal ReadOnlySpan<DmExposureListing> Quotes => sharedQuotes == null
            ? (ReadOnlySpan<DmExposureListing>)CollectionsMarshal.AsSpan(PulledQuotes) : sharedQuotes;
        internal long Reached, Aware, Considered, Start, Eligible, Selected, BundleSelected;
        internal DmExposureBlock Block;
        internal bool PublicReach;
        internal DmExposureOrderOption[] Options = Array.Empty<DmExposureOrderOption>();
        internal double Fit, Fatigue;
        internal string Scope => Target.ScopeId;
        internal DmExposureOffer Offer => ExposureOffer ?? Quotes[0].Offer;
        internal DmExposureOffer ExposureOffer;
        internal string SaveTargetOfferId;
        internal bool Active(long index, long total) => Distance(index, total) < Considered;
        internal bool ReachedAt(long index, long total) => Distance(index, total) < Reached;
        private long Distance(long index, long total) => index >= Start ? index - Start : total - Start + index;
    }

    private sealed class ActionTotal(string id, DmExposureActionKind kind, Candidate candidate = null,
        DmExposureOrderOption[] options = null, DmExposureAlternative alternative = null, Candidate included = null)
    {
        internal string Id { get; } = id;
        internal DmExposureActionKind Kind { get; } = kind;
        internal Candidate Candidate { get; } = candidate;
        internal Candidate Included { get; } = included;
        internal DmExposureOrderOption[] Options { get; } = options ?? Array.Empty<DmExposureOrderOption>();
        internal DmExposureAlternative Alternative { get; } = alternative;
        internal string SaveTargetOfferId;
        internal long Count;
        internal double Probability;
    }

    public static DmExposureResult Decide(DmExposurePools pools, DmExposureBuyer buyer, int round,
        Func<DmExposureOffer, DmExposureEligibility> liveCheck, IEnumerable<DmExposureAlternative> alternatives = null,
        Func<DmExposureOrderOption, DmExposureEligibility> bundleCheck = null) =>
        DecideWithCandidates(pools, buyer, round, liveCheck, alternatives, bundleCheck, null);

    // Share immutable definitions only. Counts, target selection and probabilities belong to each buyer.
    private static readonly (string Key, DmExposureAlternative Option)[] RetailDefaults =
        new DmExposureAlternative[] {
            new("other-entertainment", DmExposureActionKind.OtherActivity, .35),
            new("dm/default/wait", DmExposureActionKind.Wait, .25),
            new("dm/default/save", DmExposureActionKind.Save, .12),
            new("dm/default/none", DmExposureActionKind.NoConsumption, .35)
        }.Select(option => (DmExposurePools.Key("alternative", option.Id), option)).ToArray();

    private static (ActionTotal Action, double Weight)[] RetailAlternatives()
    {
        var rows = new (ActionTotal, double)[RetailDefaults.Length];
        for (int i = 0; i < rows.Length; i++)
        {
            var (key, option) = RetailDefaults[i];
            rows[i] = (new ActionTotal(key, option.Kind, alternative: option), option.Weight);
        }
        return rows;
    }

    internal static DmExposureListing[][] PullShared(DmExposurePools pools, DmExposureBuyer buyer, int round) =>
        Pull(pools, buyer, round).Select(candidate => candidate.PulledQuotes.ToArray()).ToArray();

    internal static DmExposureResult DecideWithCandidates(DmExposurePools pools, DmExposureBuyer buyer, int round,
        Func<DmExposureOffer, DmExposureEligibility> liveCheck, IEnumerable<DmExposureAlternative> alternatives,
        Func<DmExposureOrderOption, DmExposureEligibility> bundleCheck, DmExposureListing[][] sharedCandidates,
        Action<DmExposureOffer, long, long> observeWalletBlock = null
#if DEBUG
        , RetailProfileTiming timing = null, bool reference = false
#endif
        )
    {
        ArgumentNullException.ThrowIfNull(pools);
        ArgumentNullException.ThrowIfNull(buyer);
        ArgumentNullException.ThrowIfNull(liveCheck);
        var settings = pools.Settings;
        if (round < 0 || round >= settings.RoundLimit) throw new ArgumentOutOfRangeException(nameof(round));
        if (buyer.Count < 0 || buyer.WalletMinor < 0 || buyer.HardwareSavingsMinor < 0 || buyer.Minutes < 0 ||
            string.IsNullOrWhiteSpace(buyer.StableId) || string.IsNullOrWhiteSpace(buyer.EconomyId) ||
            string.IsNullOrWhiteSpace(buyer.SeatId) || !double.IsFinite(buyer.Attention))
            throw new ArgumentException("Invalid exposure buyer", nameof(buyer));

#if DEBUG
        var observeStart = timing == null ? default : RetailProfileTiming.Start();
#else
        const bool reference = false;
#endif
        if (!reference) pools = pools.WithDecisionSeedPrefixes(buyer, round);
        Candidate[] candidates;
        if (sharedCandidates == null) candidates = Pull(pools, buyer, round);
        else if (reference) candidates = sharedCandidates.Select(quotes =>
        {
            var candidate = new Candidate(new(quotes[0].Offer.LicenseScopeId, buyer.SeatId));
            candidate.PulledQuotes.AddRange(quotes);
            return candidate;
        }).ToArray();
        else
        {
            candidates = new Candidate[sharedCandidates.Length];
            for (int i = 0; i < candidates.Length; i++)
            {
                var quotes = sharedCandidates[i];
                candidates[i] = new(new(quotes[0].Offer.LicenseScopeId, buyer.SeatId), quotes);
            }
        }
        // Overlay randomized circular consideration intervals. Every interval has a single
        // executable choice set, so nobody can select a purchase they did not consider.
        var referenceBoundaries = reference ? new SortedSet<long> { 0, buyer.Count } : null;
        int capacity = reference ? 0 : checked(2 + 4 * candidates.Length);
        bool nativeSweep = !reference && Sweep != null && candidates.Length > 0;
        bool wide = nativeSweep && candidates.Length > 64;
        Span<Edge> edges = wide ? new Edge[capacity] : stackalloc Edge[nativeSweep ? capacity : 0];
        Span<Arc> arcs = wide ? new Arc[candidates.Length] : stackalloc Arc[nativeSweep ? candidates.Length : 0];
        Span<ulong> words = wide ? new ulong[(candidates.Length + 63) / 64] : stackalloc ulong[1];
        int[] changes = wide ? new int[2 * candidates.Length] : null;
        int delta = 0;
        int nextArc = 0;
        if (nativeSweep && !VerifySlices) capacity = 0;
        Span<long> boundaries = capacity <= 64 ? stackalloc long[capacity] : new long[capacity];
        int boundaryCount = 0;
        if (!reference && capacity != 0)
        {
            boundaries[boundaryCount++] = 0;
            boundaries[boundaryCount++] = buyer.Count;
        }
        DmExposureOrderOption[] eligibleScratch = null;
        foreach (var candidate in candidates)
        {
#if DEBUG
            if (timing != null) {
                timing.Candidates++;
                timing.Quotes += candidate.Quotes.Length;
            }
#endif
            Observe(pools, buyer, round, candidate, liveCheck, observeWalletBlock, reference, ref eligibleScratch);
            if (nativeSweep)
            {
                arcs[nextArc++] = new Arc { Start = candidate.Start, Considered = candidate.Considered,
                    Saving = candidate.SaveTargetOfferId == null ? 0 : candidate.Reached };
                if (!VerifySlices) continue;
            }
            AddBoundaries(referenceBoundaries, boundaries, ref boundaryCount, candidate, candidate.Considered, buyer.Count);
            if (candidate.SaveTargetOfferId != null)
                AddBoundaries(referenceBoundaries, boundaries, ref boundaryCount, candidate, candidate.Reached, buyer.Count);
        }
        if (!reference) boundaries[..boundaryCount].Sort();
        if (nativeSweep)
        {
            int used = wide ? Wide(ref arcs[0], arcs.Length, buyer.Count, ref edges[0], edges.Length,
                ref words[0], words.Length, ref changes[0], changes.Length) :
                Sweep(ref arcs[0], arcs.Length, buyer.Count, ref edges[0], edges.Length);
            if (used < 2) throw new InvalidOperationException("Invalid native arc range");
            if (VerifySlices)
            {
                int cursor = 0;
                for (int j = 0; j < boundaryCount; j++)
                    if ((j == 0 || boundaries[j] != boundaries[j-1]) && (cursor >= used || edges[cursor++].Position != boundaries[j]))
                        throw new InvalidOperationException("Sweep boundary mismatch");
                if (cursor != used) throw new InvalidOperationException("Sweep boundary count mismatch");
            }
            boundaryCount = used;
        }

#if DEBUG
        timing?.Observe.Finish(observeStart);
        var chooseStart = timing == null ? default : RetailProfileTiming.Start();
#endif
        bool standard = !reference && settings.MaxOtherActions > 0 && alternatives is DmExposureAlternative[] { Length: 1 } single &&
            single[0] == RetailDefaults[0].Option && settings.DefaultWaitWeight == RetailDefaults[1].Option.Weight &&
            settings.DefaultSaveWeight == RetailDefaults[2].Option.Weight && settings.DefaultNoConsumptionWeight == RetailDefaults[3].Option.Weight;
        var totals = new Dictionary<string, ActionTotal>(standard ? 7 : 0, StringComparer.Ordinal);
        var nonOrders = standard ? RetailAlternatives() : Alternatives(buyer, settings, alternatives).Select(option =>
            (Action: new ActionTotal(reference ? DmExposurePools.Key(new[] { "alternative", option.Id }) :
                DmExposurePools.Key("alternative", option.Id), option.Kind, alternative: option),
             Weight: Math.Min(option.Weight, 1000))).ToArray();
        foreach (var entry in nonOrders) totals.Add(entry.Action.Id, entry.Action);
        foreach (var candidate in candidates)
        {
            if (candidate.Options.Length == 0) continue;
            var action = new ActionTotal(reference ? DmExposurePools.Key(new[] { "purchase", candidate.Scope }) :
                DmExposurePools.Key("purchase", candidate.Scope), DmExposureActionKind.Purchase, candidate, candidate.Options);
            totals.Add(action.Id, action);
            if (!reference) candidate.PurchaseAction = action;
        }
        var bundles = BuildBundles(candidates, buyer, settings, bundleCheck);
        foreach (var action in bundles) totals.Add(action.Id, action);
        // Stable insertion order for small pools. Retain the original sort for wide pools and QA.
        bool smallSavings = !reference && candidates.Length <= 32;
        Span<int> savingsOrder = stackalloc int[smallSavings ? candidates.Length : 0];
        int savingsCount = 0;
        if (smallSavings) for (int i = 0; i < candidates.Length; i++)
        {
            var item = candidates[i];
            if (item.SaveTargetOfferId == null) continue;
            int j = savingsCount++;
            double score = Interest(item);
            while (j > 0)
            {
                var prior = candidates[savingsOrder[j - 1]];
                int order = Interest(prior).CompareTo(score);
                if (order == 0) order = item.Offer.PriceMinor.CompareTo(prior.Offer.PriceMinor);
                if (order == 0) order = string.CompareOrdinal(item.SaveTargetOfferId, prior.SaveTargetOfferId);
                if (order >= 0) break;
                savingsOrder[j] = savingsOrder[j - 1];
                j--;
            }
            savingsOrder[j] = i;
        }
        var savingsTargets = smallSavings ? null : candidates.Where(candidate => candidate.SaveTargetOfferId != null)
            .OrderByDescending(Interest).ThenBy(candidate => candidate.Offer.PriceMinor)
            .ThenBy(candidate => candidate.SaveTargetOfferId, StringComparer.Ordinal).ToArray();
        if (!smallSavings) savingsCount = savingsTargets.Length;

        var aggregateMotivation = new Dictionary<string, double>(StringComparer.Ordinal);
        using var activeLease = reference ? default : new Scratch<Candidate>(candidates.Length);
        var activeScratch = activeLease.Rows;
        DeviceMotivationScratch motivationScratch = null;
        int choiceCapacity = nonOrders.Length + candidates.Length + bundles.Length;
        var choiceScratch = reference ? null : new List<(ActionTotal Action, double Weight)>(choiceCapacity);
        using var positiveLease = reference ? default : new Scratch<(ActionTotal Action, double Weight, int Index)>(choiceCapacity);
        using var suffixLease = reference ? default : new Scratch<double>(choiceCapacity);
        var positiveScratch = positiveLease.Rows;
        var suffixScratch = suffixLease.Rows;
        long start = 0;
        using var referenceEnds = reference ? referenceBoundaries.Skip(1).GetEnumerator() : null;
        int boundaryIndex = 1;
        while (reference ? referenceEnds.MoveNext() : boundaryIndex < boundaryCount)
        {
            long end = reference ? referenceEnds.Current : nativeSweep ? edges[boundaryIndex++].Position : boundaries[boundaryIndex++];
            if (end == start) continue;
            long count = end - start;
#if DEBUG
            var filterStart = timing == null ? default : RetailProfileTiming.Start();
#endif
            Candidate[] active;
            int activeCount;
            if (reference)
            {
                active = candidates.Where(candidate => candidate.Active(start, buyer.Count)).ToArray();
                activeCount = active.Length;
            }
            else if (nativeSweep)
            {
                ulong value = edges[boundaryIndex - 2].Mask;
                if (!wide) words[0] = value;
                else while (delta < (int)value)
                {
                    int id = changes[delta++];
                    words[id >> 6] ^= 1UL << (id & 63);
                }
                active = activeScratch;
                activeCount = 0;
                for (int w = 0; w < words.Length; w++)
                {
                    ulong mask = words[w];
                    while (mask != 0)
                    {
                        active[activeCount++] = candidates[64 * w + System.Numerics.BitOperations.TrailingZeroCount(mask)];
                        mask &= mask - 1;
                    }
                }
                if (VerifySlices)
                {
                    int expected = 0;
                    foreach (var item in candidates)
                        if (item.Active(start, buyer.Count) && (expected >= activeCount || active[expected++] != item))
                            throw new InvalidOperationException("Sweep candidate mismatch");
                    if (expected != activeCount) throw new InvalidOperationException("Sweep candidate count mismatch");
                }
            }
            else {
                activeCount = 0;
                foreach (var candidate in candidates)
                    if (candidate.Active(start, buyer.Count)) activeScratch[activeCount++] = candidate;
                active = activeScratch;
            }
#if DEBUG
            timing?.CandidateFilter.Finish(filterStart);
            var motivationStart = timing == null ? default : RetailProfileTiming.Start();
#endif
            var motivation = reference ? DeviceMotivation(buyer, settings, active) :
                DeviceMotivationWithScratch(buyer, settings, active.AsSpan(0, activeCount), ref motivationScratch);
#if DEBUG
            timing?.DeviceMotivation.Finish(motivationStart);
#endif
            double share = count / (double)buyer.Count;
            foreach (var pair in motivation) aggregateMotivation[pair.Key] = aggregateMotivation.GetValueOrDefault(pair.Key) + pair.Value * share;
            var choices = choiceScratch ?? new List<(ActionTotal Action, double Weight)>();
            choices.Clear();
            Candidate savingsTarget = null;
            for (int s = 0; s < savingsCount; s++)
            {
                var candidate = smallSavings ? candidates[savingsOrder[s]] : savingsTargets[s];
                if (candidate.ReachedAt(start, buyer.Count))
                {
                    savingsTarget = candidate;
                    break;
                }
            }
            foreach (var (action, weight) in nonOrders)
            {
                if (action.Kind != DmExposureActionKind.Save || savingsTarget == null)
                {
                    choices.Add((action, weight));
                    continue;
                }
                var targetedSaves = reference ? null : (savingsTarget.TargetedSaves ??= new());
                if (targetedSaves != null && targetedSaves.TryGetValue(action, out var cachedSave))
                {
                    choices.Add((cachedSave, weight));
                    continue;
                }
                string id = reference ? DmExposurePools.Key(new[] { "save", action.Alternative.Id, savingsTarget.SaveTargetOfferId }) :
                    DmExposurePools.Key("save", action.Alternative.Id, savingsTarget.SaveTargetOfferId);
                if (!totals.TryGetValue(id, out var targetedSave))
                {
                    targetedSave = new(id, DmExposureActionKind.Save, alternative: action.Alternative)
                    {
                        SaveTargetOfferId = savingsTarget.SaveTargetOfferId
                    };
                    totals.Add(id, targetedSave);
                }
                targetedSaves?.Add(action, targetedSave);
                choices.Add((targetedSave, weight));
            }
            for (int i = 0; i < activeCount; i++)
            {
                var candidate = active[i];
                if (candidate.Options.Length == 0) continue;
                var action = reference ? totals[DmExposurePools.Key(new[] { "purchase", candidate.Scope })] : candidate.PurchaseAction;
                double pull = DevicePull(buyer, action.Options[0].Offer, motivation, motivationScratch);
                choices.Add((action, PurchaseWeight(buyer, candidate, action.Options[0], pull)));
            }
            foreach (var bundle in bundles)
            {
                if (!bundle.Candidate.Active(start, buyer.Count) || !bundle.Included.Active(start, buyer.Count)) continue;
                double pull = DevicePull(buyer, bundle.Options[0].Offer, motivation, motivationScratch) + 0.35 * Interest(bundle.Included);
                choices.Add((bundle, PurchaseWeight(buyer, bundle.Candidate, bundle.Options[0], pull)));
            }
#if DEBUG
            if (timing != null) {
                timing.Intervals++;
                timing.Choices += choices.Count;
            }
#endif
            if (reference) Allocate(pools, buyer, round, start, count, share, choices);
            else AllocateWithScratch(pools, buyer, round, start, count, share, choices, positiveScratch, suffixScratch
#if DEBUG
                , timing
#endif
                );
            start = end;
        }

        DmExposureAction[] actions;
        DmExposureObservation[] observations;
        if (reference)
        {
            actions = totals.Values.Where(IncludeAction).OrderBy(action => action.Kind).ThenBy(action => action.Id, StringComparer.Ordinal)
                .Select(MaterializeAction).ToArray();
            observations = candidates.Select(MaterializeObservation).ToArray();
        }
        else
        {
            int actionCount = 0;
            foreach (var action in totals.Values)
                if (IncludeAction(action)) actionCount++;
            actions = new DmExposureAction[actionCount];
            int index = 0;
            foreach (var action in totals.Values)
                if (IncludeAction(action)) actions[index++] = MaterializeAction(action);
            Array.Sort(actions, ResultActionOrder);
            observations = new DmExposureObservation[candidates.Length];
            for (int i = 0; i < candidates.Length; i++) observations[i] = MaterializeObservation(candidates[i]);
        }

        DmExposureObservation MaterializeObservation(Candidate item) => new(item.Target, item.Offer.ProductId, buyer.Count,
            item.Reached, item.Aware, item.Considered, item.Eligible, item.Selected, item.Block, item.PublicReach, item.BundleSelected);
#if DEBUG
        timing?.Choose.Finish(chooseStart);
#endif
        return new(Array.AsReadOnly(actions), Array.AsReadOnly(observations), new ReadOnlyDictionary<string, double>(aggregateMotivation));
    }

    private static bool IncludeAction(ActionTotal action) =>
        action.Count > 0 || action.Probability > 0 || action.Kind == DmExposureActionKind.NoConsumption;

    private static DmExposureAction MaterializeAction(ActionTotal action) =>
        new(action.Id, action.Kind, action.Count, action.Probability, action.Candidate?.Target,
            Array.AsReadOnly(action.Options), action.Alternative) { SaveTargetOfferId = action.SaveTargetOfferId };

    private static readonly IComparer<DmExposureAction> ResultActionOrder =
        Comparer<DmExposureAction>.Create(static (left, right) =>
        {
            int kind = ((int)left.Kind).CompareTo((int)right.Kind);
            return kind != 0 ? kind : StringComparer.Ordinal.Compare(left.Id, right.Id);
        });

    private static void AddBoundaries(SortedSet<long> reference, Span<long> boundaries, ref int count,
        Candidate candidate, long length, long total)
    {
        if (length == 0 || length == total) return;
        long tail = total - candidate.Start;
        long end = length < tail ? candidate.Start + length : length - tail;
        if (reference != null)
        {
            reference.Add(candidate.Start);
            reference.Add(end);
        }
        else
        {
            boundaries[count++] = candidate.Start;
            boundaries[count++] = end;
        }
    }

    private static void AllocateWithScratch(DmExposurePools pools, DmExposureBuyer buyer, int round, long start, long count, double share,
        List<(ActionTotal Action, double Weight)> choices,
        (ActionTotal Action, double Weight, int Index)[] positive, double[] remainingWeights
#if DEBUG
        , RetailProfileTiming timing
#endif
        )
    {
        foreach (var (action, _) in choices)
            if (action.Kind == DmExposureActionKind.Purchase) action.Candidate.Eligible += count;
        foreach (var (action, _) in choices)
        {
            if (action.Kind != DmExposureActionKind.Bundle) continue;
            CountBundleEligibility(action.Candidate);
            CountBundleEligibility(action.Included);
        }

        void CountBundleEligibility(Candidate candidate)
        {
            if (candidate.Options.Length != 0 || candidate.LastBundleEligibilityStart == start) return;
            candidate.LastBundleEligibilityStart = start;
            candidate.Eligible += count;
        }
#if DEBUG
        var sortStart = timing == null ? default : RetailProfileTiming.Start();
#endif
        int positiveCount = 0;
        ActionTotal fallback = null;
        for (int i = 0; i < choices.Count; i++)
        {
            var (action, weight) = choices[i];
            if (weight > 0) positive[positiveCount++] = (action, weight, i);
            if (action.Kind == DmExposureActionKind.NoConsumption) fallback ??= action;
        }
        if (positiveCount == 0)
        {
#if DEBUG
            timing?.PositiveSort.Finish(sortStart);
#endif
            fallback.Count += count;
            fallback.Probability += share;
            return;
        }
        var native = round > 0 && AllocateFollowup != null ? AllocateFollowup : NativeAllocator.Run;
        bool compare = native != null && NativeAllocator.Mode == "verify";
#if DEBUG
        timing?.PositiveSort.Finish(sortStart);
#endif
        Span<NativeRow> rows = native == null ? Span<NativeRow>.Empty : positiveCount <= 64 ? stackalloc NativeRow[positiveCount] : new NativeRow[positiveCount];
        if (native != null)
        {
            int length = 0;
            for (int j = 0; j < positiveCount; ++j) length = checked(length + positive[j].Action.Id.Length);
            using var text = length > 1024 ? new Scratch<ushort>(length) : default;
            Span<ushort> ids = length > 1024 ? text.Rows : stackalloc ushort[Math.Max(1, length)];
            int offset = 0;
            for (int j = 0; j < positiveCount; ++j)
            {
                var entry = positive[j];
                string id = entry.Action.Id;
                MemoryMarshal.Cast<char, ushort>(id.AsSpan()).CopyTo(ids[offset..]);
                rows[j] = new() { Weight = entry.Weight, Kind = (int)entry.Action.Kind, Index = entry.Index, Offset = offset, Length = id.Length };
                offset += id.Length;
            }
#if DEBUG
            long mark = System.Diagnostics.Stopwatch.GetTimestamp();
            if (timing != null) timing.NativeCalls++;
#endif
            if (native(ref rows[0], positiveCount, count, ref ids[0], length, pools.ChoicePrefix, pools.ChoiceDomain, start) != 1)
                throw new InvalidOperationException("Invalid native allocation");
#if DEBUG
            if (timing != null) timing.NativeTicks += System.Diagnostics.Stopwatch.GetTimestamp() - mark;
#endif
        }
        if (native == null || compare) Array.Sort(positive, 0, positiveCount, PositiveChoiceOrder);
        if (native == null || compare)
            // Overwrite every used entry in the same reverse addition order as Allocate.
            for (int i = positiveCount - 1; i >= 0; i--)
                remainingWeights[i] = positive[i].Weight + (i + 1 == positiveCount ? 0 : remainingWeights[i + 1]);
        long remaining = count;
        for (int i = 0; i < positiveCount; i++)
        {
            int original = native == null || compare ? positive[i].Index : rows[i].Index;
            var (action, weight) = choices[original];
            long take = remaining;
            if ((native == null || compare) && i < positiveCount - 1)
            {
#if DEBUG
                var seedStart = timing == null ? default : RetailProfileTiming.Start();
#endif
                ulong seed = pools.SeedChoice(start, action.Id);
                if (compare && rows[i].Seed != seed) throw new InvalidOperationException("Choice seed mismatch");
                var random = new DmExposureRandom(seed);
#if DEBUG
                timing?.ChoiceSeed.Finish(seedStart);
#endif
                take = random.Binomial(remaining, Math.Min(1, weight / remainingWeights[i]));
            }
            if (native != null)
            {
                if (compare && (original != rows[i].Index || take != rows[i].Take || remainingWeights[i] != rows[i].Suffix))
                    throw new InvalidOperationException($"Native allocation mismatch start={start} i={i} expected={take} actual={rows[i].Take}");
                take = rows[i].Take;
                remainingWeights[i] = rows[i].Suffix;
            }
            action.Count += take;
            action.Probability += share * (weight / remainingWeights[0]);
            remaining -= take;
            if (action.Kind == DmExposureActionKind.Bundle)
            {
                action.Candidate.BundleSelected += take;
                action.Included.BundleSelected += take;
            }
            if (action.Candidate != null) action.Candidate.Selected += take;
            if (action.Included != null) action.Included.Selected += take;
        }
    }

#if DEBUG
    internal static (string ReferenceDomain, string OptimizedDomain, ulong ReferenceSeed, ulong OptimizedSeed)
        CompareChoiceSeed(DmExposurePools pools, DmExposureBuyer buyer, int round, long start, string actionId)
    {
        string startKey = DmExposurePools.Number(start);
        string referenceDomain = DmExposurePools.Key("dm-exposure", "choice", DmExposurePools.Number(pools.Month),
            buyer.EconomyId, buyer.StableId, buyer.SeatId, DmExposurePools.Number(round), DmExposurePools.Key(startKey, actionId));
        string optimizedDomain = BuildChoiceDomain(pools.Month, buyer, round, start, actionId);
        return (referenceDomain, optimizedDomain, pools.Seed("choice", buyer, round, startKey, actionId),
            pools.WithDecisionSeedPrefixes(buyer, round).SeedChoice(start, actionId));
    }
#endif

    private static string BuildChoiceDomain(int month, DmExposureBuyer buyer, int round, long start, string actionId)
    {
        int monthLength = ChoiceNumberLength(month), roundLength = ChoiceNumberLength(round), startLength = ChoiceNumberLength(start);
        int innerLength = checked(ChoiceFrameLength(startLength) + ChoiceFrameLength(actionId?.Length ?? -1));
        // "11:dm-exposure6:choice" is the fixed prefix of the original outer key.
        const string prefix = "11:dm-exposure6:choice";
        int length = checked(prefix.Length + ChoiceFrameLength(monthLength) + ChoiceFrameLength(buyer.EconomyId?.Length ?? -1) +
            ChoiceFrameLength(buyer.StableId?.Length ?? -1) + ChoiceFrameLength(buyer.SeatId?.Length ?? -1) +
            ChoiceFrameLength(roundLength) + ChoiceFrameLength(innerLength));
        return string.Create(length, (month, buyer, round, start, actionId, monthLength, roundLength, startLength, innerLength),
            static (destination, state) =>
            {
                prefix.AsSpan().CopyTo(destination);
                var tail = destination[prefix.Length..];
                WriteChoiceLength(ref tail, state.monthLength);
                WriteChoiceNumber(ref tail, state.month);
                WriteChoiceField(ref tail, state.buyer.EconomyId);
                WriteChoiceField(ref tail, state.buyer.StableId);
                WriteChoiceField(ref tail, state.buyer.SeatId);
                WriteChoiceLength(ref tail, state.roundLength);
                WriteChoiceNumber(ref tail, state.round);
                WriteChoiceLength(ref tail, state.innerLength);
                WriteChoiceLength(ref tail, state.startLength);
                WriteChoiceNumber(ref tail, state.start);
                WriteChoiceField(ref tail, state.actionId);
            });
    }

    private static int ChoiceFrameLength(int length) => length < 0 ? 2 : checked(ChoiceNumberLength(length) + 1 + length);

    private static int ChoiceNumberLength(long value)
    {
        // Divide negative numbers in place so long.MinValue never needs negation.
        int length = value < 0 ? 2 : 1;
        while ((value /= 10) != 0) length++;
        return length;
    }

    private static void WriteChoiceNumber(ref Span<char> tail, long value)
    {
        if (!value.TryFormat(tail, out int written, provider: CultureInfo.InvariantCulture))
            throw new InvalidOperationException("Choice domain length mismatch");
        tail = tail[written..];
    }

    private static void WriteChoiceLength(ref Span<char> tail, int length)
    {
        WriteChoiceNumber(ref tail, length);
        tail[0] = ':';
        tail = tail[1..];
    }

    private static void WriteChoiceField(ref Span<char> tail, string value)
    {
        if (value == null)
        {
            "-:".AsSpan().CopyTo(tail);
            tail = tail[2..];
            return;
        }
        WriteChoiceLength(ref tail, value.Length);
        value.AsSpan().CopyTo(tail);
        tail = tail[value.Length..];
    }

    private static readonly IComparer<(ActionTotal Action, double Weight, int Index)> PositiveChoiceOrder =
        Comparer<(ActionTotal Action, double Weight, int Index)>.Create(static (left, right) =>
        {
            int kind = ((int)left.Action.Kind).CompareTo((int)right.Action.Kind);
            if (kind != 0) return kind;
            int id = StringComparer.Ordinal.Compare(left.Action.Id, right.Action.Id);
            // Match LINQ stable ordering even when both sort keys are equal.
            return id != 0 ? id : left.Index.CompareTo(right.Index);
        });

    private static Candidate[] Pull(DmExposurePools pools, DmExposureBuyer buyer, int round)
    {
        var settings = pools.Settings;
        var views = new[] { (string)null }.Concat(Keys(buyer.AccessiblePlatforms, settings.MaxAccessiblePlatforms)).ToArray();
        var follow = Keys(buyer.FollowKeys, settings.MaxMatchKeys);
        var preference = Keys(buyer.PreferenceKeys, settings.MaxMatchKeys);
        var tickets = Quotas.Select(quota => Tickets(quota.Sources).GetEnumerator()).ToArray();
        var candidates = new Dictionary<DmExposureTarget, Candidate>();
        int attempts = settings.AttentionSlots + settings.MaxExtraPulls;
        int scheduled = 0;
        for (int i = 0; i < Quotas.Length; i++)
        {
            int quota = Math.Min(Quotas[i].Quota, settings.AttentionSlots - scheduled);
            scheduled += quota;
            int filled = 0;
            int future = settings.AttentionSlots - scheduled;
            while (filled < quota && attempts > future && tickets[i].MoveNext())
            {
                attempts--;
                if (Add(tickets[i].Current)) filled++;
            }
        }
        // Fixed source order for spare slots. A repeated shared license never consumes another slot.
        for (int i = 0; i < Quotas.Length && attempts > 0 && candidates.Count < settings.AttentionSlots; i++)
            while (attempts > 0 && candidates.Count < settings.AttentionSlots && tickets[i].MoveNext())
            {
                attempts--;
                Add(tickets[i].Current);
            }
        foreach (var queue in tickets) queue.Dispose();
        return candidates.Values.OrderBy(item => item.Scope, StringComparer.Ordinal).ToArray();

        bool Add(DmExposureListing row)
        {
            var target = new DmExposureTarget(row.Offer.LicenseScopeId, buyer.SeatId);
            bool added = !candidates.TryGetValue(target, out var candidate);
            if (added)
            {
                if (candidates.Count >= settings.AttentionSlots) return false;
                candidates[target] = candidate = new(target);
            }
            var quotes = candidate.PulledQuotes;
            int existing = 0;
            while (existing < quotes.Count && quotes[existing].Offer.OfferId != row.Offer.OfferId) existing++;
            if (existing < quotes.Count)
            {
                var previous = quotes[existing];
                if (previous.ViewPlatformId != null && row.ViewPlatformId == null ||
                    (previous.ViewPlatformId == null) == (row.ViewPlatformId == null) && row.Coverage > previous.Coverage)
                    quotes[existing] = row;
            }
            else if (quotes.Count < settings.QuoteAlternatives) quotes.Add(row);
            else if (row.ViewPlatformId == null && quotes.TrueForAll(static quote => quote.ViewPlatformId != null))
                quotes[^1] = row;
            return added;
        }

        IEnumerable<DmExposureListing> Tickets(DmExposureSource[] sources)
        {
            var slices = new List<(DmExposureListing[] Entries, int Offset)>();
            foreach (var source in sources)
            foreach (string view in views)
            {
                var matches = source == DmExposureSource.Following ? follow : source == DmExposureSource.Preference
                    ? preference.Append(null).ToArray() : new[] { (string)null };
                foreach (string match in matches)
                {
                    var entries = pools.Get(buyer.EconomyId, view, source, match);
                    if (entries.Length == 0) continue;
                    var random = new DmExposureRandom(pools.Seed("pull", buyer, round, view, DmExposurePools.Number((int)source), match));
                    slices.Add((entries, (int)random.Below(entries.Length)));
                }
            }
            // Interleave public and platform views. A round never sweeps the active catalog.
            for (int depth = 0; depth < settings.PoolCapacity; depth++)
            foreach (var slice in slices)
                if (depth < slice.Entries.Length) yield return slice.Entries[(slice.Offset + depth) % slice.Entries.Length];
        }
    }

    private static string[] Keys(IReadOnlyList<string> keys, int max) =>
        (keys ?? Array.Empty<string>()).Take(max).Where(key => !string.IsNullOrWhiteSpace(key))
            .Distinct(StringComparer.Ordinal).OrderBy(key => key, StringComparer.Ordinal).ToArray();
}
