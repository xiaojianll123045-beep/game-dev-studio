using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

internal static class MonthLookupList<T>
{
    internal static int Version(List<T> rows) => ListVersion(rows);

    // This is the .NET 9 List field used by its enumerator. It also detects a replacement
    // at an existing slot, such as a court transfer, without walking the list or throwing.
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_version")]
    private static extern ref int ListVersion(List<T> rows);
}

internal sealed class MonthLookup<T, TKey>(Func<T, TKey> key, IEqualityComparer<TKey> comparer = null,
    Action<T> observeIdentity = null, Func<T, IEnumerable<TKey>> aliases = null) where T : class
{
    private List<T> source;
    private int version, identityVersion;
    private long scannedRows;
    private Dictionary<TKey, (T First, bool Duplicate)> index;
    private readonly IEqualityComparer<TKey> equality = comparer ?? EqualityComparer<TKey>.Default;

    internal void Clear()
    {
        source = null;
        index = null;
        scannedRows = 0;
    }

    private void Add(TKey id, T row)
    {
        if (id is null || index.TryAdd(id, (row, false))) return;
        var first = index[id].First;
        if (!ReferenceEquals(first, row)) index[id] = (first, true);
    }

    private bool Matches(T row, TKey id)
    {
        if (equality.Equals(key(row), id)) return true;
        if (aliases != null)
            foreach (var alias in aliases(row))
                if (equality.Equals(alias, id)) return true;
        return false;
    }

    internal T Find(List<T> rows, TKey id, int currentIdentityVersion = 0, Func<T, bool> eligible = null)
    {
        if (rows.Count == 0)
        {
            if (source != null) Clear();
            return null;
        }
        int currentVersion = MonthLookupList<T>.Version(rows);
        if (!ReferenceEquals(source, rows) || version != currentVersion || identityVersion != currentIdentityVersion)
        {
            source = rows;
            version = currentVersion;
            identityVersion = currentIdentityVersion;
            scannedRows = 0;
            index = null;
        }
        // During bulk admissions or closures, repeated writes can leave only a few reads
        // between changes. Build only once scans have traversed this list's length twice.
        if (index == null && scannedRows >= 2L * rows.Count)
        {
            index = new(rows.Count, equality);
            foreach (var row in rows)
            {
                observeIdentity?.Invoke(row);
                Add(key(row), row);
                if (aliases != null)
                    foreach (var alias in aliases(row)) Add(alias, row);
            }
        }
        if (index != null && id is not null)
        {
            if (!index.TryGetValue(id, out var match)) return null;
            if (eligible == null || eligible(match.First)) return match.First;
            if (!match.Duplicate) return null;
        }
        int visited = 0;
        foreach (var row in rows)
        {
            visited++;
            if ((eligible == null || eligible(row)) && Matches(row, id))
            {
                scannedRows += visited;
                return row;
            }
        }
        scannedRows += visited;
        return null;
    }
}

public partial class GameManager
{
    private readonly MonthLookup<AIStudio, string> _liveStudioNames =
        new(static studio => studio.Name, StringComparer.Ordinal, static studio => studio.ObserveLookupIdentity());
    private readonly MonthLookup<AIStudio, string> _liveStudioIds =
        new(CompetitorAI.IndustryStudioId, StringComparer.Ordinal, static studio => studio.ObserveLookupIdentity());
    private readonly MonthLookup<IndustryRivalFirm, string> _liveRivalFirms =
        new(static firm => firm.Name, StringComparer.Ordinal, static firm => firm.ObserveLookupIdentity());
    private readonly MonthLookup<RivalSoftwareProduct, SoftwareRelease> _rivalSoftwareProducts =
        new(static product => product.Release, ReferenceEqualityComparer.Instance);
    private Dictionary<string, string> _lookupStudioKeys;
    private object _lookupAnnualSnapshot;
    private int _lookupStudioKeyCount;
    private MonthLookup<AIStudio, string> _pressureStudioAliases;
    private IndustryCompanyRegister _pressureLookupRegister;
    private List<string> _pressureLookupCompanies;
    private int _pressureLookupCompanyVersion;
    private int _pressureLookupIdentityVersion;
    private IndustryKernelPhase? _pressureLookupPhase;
    private bool _pressureLookupMissingRegistration;

    private void RefreshStudioLookupKeys()
    {
        var keys = ReplayStreams?.StudioKeys;
        var snapshot = AnnualHistory?.Snapshot;
        int count = keys?.Count ?? 0;
        if (ReferenceEquals(keys, _lookupStudioKeys) && ReferenceEquals(snapshot, _lookupAnnualSnapshot) &&
            count == _lookupStudioKeyCount) return;
        _lookupStudioKeys = keys;
        _lookupAnnualSnapshot = snapshot;
        _lookupStudioKeyCount = count;
        _liveStudioIds.Clear();
        _pressureStudioAliases?.Clear();
        _pressureLookupMissingRegistration = false;
    }

    private AIStudio FindLiveRivalStudioById(string id)
    {
        RefreshStudioLookupKeys();
        return _liveStudioIds.Find(_competitor.Studios, id, AIStudio.LookupIdentityVersion, static studio => studio.IsOperating);
    }

    private AIStudio FindLivePressureStudio(string id, IndustryCompanyRegister register)
    {
        RefreshStudioLookupKeys();
        var companies = register.Companies;
        int version = MonthLookupList<string>.Version(companies);
        int identityVersion = AIStudio.LookupIdentityVersion;
        if (!ReferenceEquals(register, _pressureLookupRegister) || !ReferenceEquals(companies, _pressureLookupCompanies) ||
            version != _pressureLookupCompanyVersion || identityVersion != _pressureLookupIdentityVersion || KernelPhase != _pressureLookupPhase)
        {
            _pressureLookupRegister = register;
            _pressureLookupCompanies = companies;
            _pressureLookupCompanyVersion = version;
            _pressureLookupIdentityVersion = identityVersion;
            _pressureLookupPhase = KernelPhase;
            _pressureLookupMissingRegistration = false;
            _pressureStudioAliases?.Clear();
        }
        _pressureStudioAliases ??= new(CompetitorAI.IndustryStudioId, StringComparer.Ordinal,
            static studio => studio.ObserveLookupIdentity(), LivePressureStudioAliases);
        if (_pressureLookupMissingRegistration) return ScanPressureStudio(id);
        var result = _pressureStudioAliases.Find(_competitor.Studios, id, identityVersion, static studio => studio.IsOperating);
        return _pressureLookupMissingRegistration ? ScanPressureStudio(id) : result;
    }

    private IEnumerable<string> LivePressureStudioAliases(AIStudio studio)
    {
        yield return RivalTechCompany(studio.Name);
        int legalId = studio.Name == RivalPlayer ? 0 : string.IsNullOrEmpty(studio.Name) ? -1 :
            _pressureLookupPhase == IndustryKernelPhase.Rivals && _rivalDecisionStudios.TryGetValue(studio.Name, out var closed) ? closed.Id :
            _pressureLookupRegister.Find(IndustryReplay.StudioKey(studio.Name));
        if (legalId >= 0) yield return legalId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        else if (_pressureLookupPhase != IndustryKernelPhase.Rivals && !string.IsNullOrEmpty(studio.Name))
            _pressureLookupMissingRegistration = true;
        yield return studio.Name;
    }

    private AIStudio FindLiveRivalStudio(string name) => _liveStudioNames.Find(_competitor.Studios, name,
        AIStudio.LookupIdentityVersion, static studio => studio.IsOperating);

    private IndustryRivalFirm FindLiveRivalFirm(string name) =>
        _liveRivalFirms.Find(MarketRivals.Firms, name, IndustryRivalFirm.LookupIdentityVersion);

#if DEBUG
    private static readonly bool VerifySettlementIndex = Environment.GetEnvironmentVariable("GDT_VERIFY_FIRMS") == "1";
#endif
    private IndustryRivalFirm FindSettlementFirm(string name)
    {
        var firm = FindLiveRivalFirm(name);
#if DEBUG
        if (VerifySettlementIndex && !ReferenceEquals(firm, MarketRivals.Firms.Find(row => row.Name == name)))
            throw new InvalidOperationException("Settlement firm mismatch: " + name);
#endif
        return firm;
    }
}
