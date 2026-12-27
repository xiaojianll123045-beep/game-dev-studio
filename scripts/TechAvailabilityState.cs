using System;
using System.Collections.Generic;
using System.Linq;

public sealed record LanguageDeploymentTerms(decimal EaseOfUse, decimal RelevantMonthlyPayroll, decimal LicenseFee);

public sealed partial class TechAvailabilityState
{
    public const string PlayerCompanyId = "player";
    private const string AssemblyLanguageId = "ASM";
    // numeric/数值稿.md §1.5，语言部署到本公司。
    private const decimal TrainingEfficiency = 0.7m;

    private readonly Dictionary<string, TechAvailabilitySave.Publication> _languages = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, TechAvailabilitySave.Publication> _systems = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _openingEngineVersions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, int>> _languageReadyMonths = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _systemDeployments = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string[]> _deployedSystemCache = new(StringComparer.Ordinal);
    private Func<string, string, LanguageDeploymentTerms> _deploymentTerms;
    private Func<string, string, decimal, bool> _tryPayDeployment;

    public int CalendarYear { get; private set; }
    public int Month { get; private set; } = -1;
    public IReadOnlyCollection<string> AvailableLanguageIds => _languages.Keys;
    public IReadOnlyCollection<string> AvailableSystemIds => _systems.Keys;

    public void InitializeNewCareer(int calendarYear)
    {
        if (calendarYear <= 0) throw new ArgumentOutOfRangeException(nameof(calendarYear));
        LanguageCommerce = new();
        _languages.Clear();
        _systems.Clear();
        _openingEngineVersions.Clear();
        _languageReadyMonths.Clear();
        _systemDeployments.Clear();
        _sdkRights.Clear();
        _sdkOffers.Clear();
        CalendarYear = calendarYear;
        Month = 0;

        AddOpeningCatalog(calendarYear);
        SeedHistoricalLanguageTraining();
    }

    internal void SeedHistoricalLanguageTraining()
    {
        if (Month != 0) return;
        foreach (var language in _languages.Keys)
            if (language != AssemblyLanguageId && IsOpeningLanguageAvailable(language) &&
                GetLanguageReadyMonth(PlayerCompanyId, language) == null)
                AddLanguageDeployment(PlayerCompanyId, language, 0);
    }

    public void AdvanceMonth(int calendarYear, int month)
    {
        if (Month < 0 || month <= Month || calendarYear < CalendarYear) return;
        CalendarYear = calendarYear;
        Month = month;
    }

    public bool IsOpeningLanguageAvailable(string id) => ValidId(id) && _languages.GetValueOrDefault(id)?.Opening == true;
    public bool IsOpeningSystemAvailable(string id) => ValidId(id) && _systems.GetValueOrDefault(id)?.Opening == true;
    public bool IsOpeningEngineVersionAvailable(string id) => ValidId(id) && _openingEngineVersions.Contains(id);

    // Compatibility names for research callers: these now check the recipe, not the historical date.
    public bool IsHistoricalLanguageEligible(string id) => ValidId(id) &&
        TechHistoryCatalog.Current.FindLanguage(id.ToUpperInvariant())?.PersonYears != null;
    public bool IsHistoricalSystemEligible(string id) => ValidId(id) &&
        TechHistoryCatalog.Current.FindSystem(id.ToUpperInvariant())?.PersonYears != null;

    public bool IsLanguageAvailable(string id) => ValidId(id) && _languages.ContainsKey(id);
    public bool IsSystemAvailable(string id) => ValidId(id) && _systems.ContainsKey(id);
    public string GetLanguagePublisher(string id) => ValidId(id) ? _languages.GetValueOrDefault(id)?.CompanyId : null;
    public string GetSystemPublisher(string id) => ValidId(id) ? _systems.GetValueOrDefault(id)?.CompanyId : null;
    public int? GetLanguageReleaseMonth(string id) => ValidId(id) ? _languages.GetValueOrDefault(id)?.ReleaseMonth : null;
    public int? GetSystemReleaseMonth(string id) => ValidId(id) ? _systems.GetValueOrDefault(id)?.ReleaseMonth : null;

    // 仅由研发项目确认完成后调用。目录之外的 ID 由该产品模块登记和维护。
    public bool PublishLanguage(string companyId, string id)
    {
        if (Month < 0 || !ValidId(companyId) || !ValidId(id)) return false;
        var entry = TechHistoryCatalog.Current.FindLanguage(id.ToUpperInvariant());
        if (entry != null && entry.PersonYears == null) return false;
        id = entry?.Id ?? id;
        if (!_languages.TryAdd(id, new(id, companyId, Month))) return false;
        // lang-os §1.4，自研语言首发即视为作者公司已部署。
        AddLanguageDeployment(companyId, id, Month);
        return true;
    }

    public bool PublishSystem(string companyId, string id)
    {
        if (Month < 0 || !ValidId(companyId) || !ValidId(id)) return false;
        var entry = TechHistoryCatalog.Current.FindSystem(id.ToUpperInvariant());
        id = entry?.Id ?? id;
        return _systems.TryAdd(id, new(id, companyId, Month));
    }

    public bool IsSystemDeployedBy(string companyId, string id) => IsSystemAvailable(id) && ValidId(companyId) &&
        _systemDeployments.TryGetValue(companyId, out var systems) && systems.Contains(id);

    // 系统部署/SDK 接通后由相应业务模块登记。
    public bool RecordSystemDeployment(string companyId, string id)
    {
        if (!IsSystemAvailable(id) || !ValidId(companyId)) return false;
        if (!_systemDeployments.TryGetValue(companyId, out var systems))
            _systemDeployments.Add(companyId, systems = new(StringComparer.OrdinalIgnoreCase));
        bool added = systems.Add(id);
        if (added) _deployedSystemCache.Remove(companyId);
        return added;
    }

    internal IReadOnlyList<string> DeployedSystemsBy(string companyId)
    {
        if (!_deployedSystemCache.TryGetValue(companyId, out var result))
            _deployedSystemCache[companyId] = result = _systemDeployments.GetValueOrDefault(companyId)?.OrderBy(x => x, StringComparer.Ordinal).ToArray() ?? [];
        return result;
    }

    internal IReadOnlyDictionary<string, string[]> AvailableSystemsByPublisher()
    {
        var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, publication) in _systems)
            if (publication.CompanyId is { Length: > 0 } owner)
            {
                if (!result.TryGetValue(owner, out var list)) result.Add(owner, list = new());
                list.Add(id);
            }
        return result.ToDictionary(pair => pair.Key, pair => pair.Value.OrderBy(id => id, StringComparer.Ordinal).ToArray(), StringComparer.OrdinalIgnoreCase);
    }

    public bool IsLanguageDeployedBy(string companyId, string id)
    {
        // 汇编问世后是行业通用技能，后来成立的公司也可以使用。
        if (string.Equals(id, AssemblyLanguageId, StringComparison.OrdinalIgnoreCase))
            return ValidId(companyId) && IsLanguageAvailable(AssemblyLanguageId);
        return GetLanguageReadyMonth(companyId, id) is int ready && ready <= Month;
    }

    public int? GetLanguageReadyMonth(string companyId, string id) => IsLanguageAvailable(id) && ValidId(companyId) &&
        _languageReadyMonths.TryGetValue(companyId, out var languages) && languages.TryGetValue(id, out int ready) ? ready : null;

    internal int LanguageDeploymentCount(string id) => _languageReadyMonths.Values.Count(company =>
        company.TryGetValue(id, out int ready) && ready <= Month);

    public decimal LanguageTrainingEfficiency(string companyId, string id) =>
        GetLanguageReadyMonth(companyId, id) is int ready && ready > Month ? TrainingEfficiency : 1m;

    // 数据提供方负责选择相关员工，并判断授权/协议；返回 null 表示当前没有有效报价。
    public void ConfigureLanguageDeployment(Func<string, string, LanguageDeploymentTerms> terms,
        Func<string, string, decimal, bool> tryPay)
    {
        _deploymentTerms = terms;
        _tryPayDeployment = tryPay;
    }

    public bool DeployLanguage(string companyId, string id)
    {
        if (!CanBeginDeployment(companyId, id) || _deploymentTerms == null || _tryPayDeployment == null) return false;
        return DeployLanguage(companyId, id, _deploymentTerms(companyId, id), fee => _tryPayDeployment(companyId, id, fee));
    }

    // 调用方已有授权、培训名单和公司付款接口时，可直接传入本次报价。
    public bool DeployLanguage(string companyId, string id, LanguageDeploymentTerms terms, Func<decimal, bool> tryPay)
    {
        if (tryPay == null || !TryQuoteLanguageDeployment(companyId, id, terms, out decimal cost, out int readyMonth)) return false;
        AddLanguageDeployment(companyId, id, readyMonth);
        bool paid = false;
        try { return paid = tryPay(cost); }
        finally
        {
            if (!paid) RemoveLanguageDeployment(companyId, id);
        }
    }

    internal bool TryQuoteLanguageDeployment(string companyId, string id, LanguageDeploymentTerms terms, out decimal cost, out int readyMonth)
    {
        cost = 0m;
        readyMonth = Month;
        if (!CanBeginDeployment(companyId, id) || terms == null ||
            terms.EaseOfUse < 0m || terms.EaseOfUse > 100m || terms.RelevantMonthlyPayroll < 0m || terms.LicenseFee < 0m)
            return false;

        // numeric/数值稿.md §1.5：培训期按月结完成，用不早于公式结果的第一个整月。
        decimal trainingMonths = Math.Clamp(3m - terms.EaseOfUse / 50m, 1m, 3m);
        int interval = (int)Math.Ceiling(trainingMonths);
        decimal halfPayroll = terms.RelevantMonthlyPayroll / 2m;
        if (Month > int.MaxValue - interval || terms.LicenseFee > decimal.MaxValue - halfPayroll) return false;
        readyMonth = Month + interval;
        cost = halfPayroll + terms.LicenseFee;
        return true;
    }

    private bool CanBeginDeployment(string companyId, string id) =>
        Month >= 0 && ValidId(companyId) && IsLanguageAvailable(id) &&
        !string.Equals(id, AssemblyLanguageId, StringComparison.OrdinalIgnoreCase) && GetLanguageReadyMonth(companyId, id) == null;

    private void AddLanguageDeployment(string companyId, string id, int readyMonth)
    {
        if (!_languageReadyMonths.TryGetValue(companyId, out var languages))
            _languageReadyMonths.Add(companyId, languages = new(StringComparer.OrdinalIgnoreCase));
        languages.Add(id, readyMonth);
    }

    private void RemoveLanguageDeployment(string companyId, string id)
    {
        if (!_languageReadyMonths.TryGetValue(companyId, out var languages)) return;
        languages.Remove(id);
        if (languages.Count == 0) _languageReadyMonths.Remove(companyId);
    }

    internal static bool ValidId(string id) => !string.IsNullOrWhiteSpace(id) && id.AsSpan().Trim().Length == id.Length;

    internal void CopyDeploymentBindingsFrom(TechAvailabilityState previous) =>
        ConfigureLanguageDeployment(previous._deploymentTerms, previous._tryPayDeployment);

    internal TechAvailabilitySave CaptureSave() => new()
    {
        LanguageCommerce = LanguageCommerce,
        Languages = _languages.Values.ToArray(),
        Systems = _systems.Values.ToArray(),
        OpeningEngineVersions = _openingEngineVersions.OrderBy(id => id, StringComparer.Ordinal).ToArray(),
        LanguageDeployments = _languageReadyMonths.SelectMany(company => company.Value.Select(p =>
            new TechAvailabilitySave.LanguageDeployment(company.Key, p.Key, p.Value))).ToArray(),
        SystemDeployments = _systemDeployments.SelectMany(company => company.Value.Select(id =>
            new TechAvailabilitySave.SystemDeployment(company.Key, id))).ToArray(),
        SdkReceipts = _sdkRights.Values.ToArray(),
        SdkOffers = _sdkOffers.Values.ToArray()
    };

    internal static TechAvailabilityState FromSave(TechAvailabilitySave save, int year, int month, int? startYear = null)
    {
        if (year <= 0 || month < 0) throw TechAvailabilitySave.Invalid();
        var state = new TechAvailabilityState { CalendarYear = year, Month = month };
        if (save == null)
        {
            if (startYear is not int openingYear) throw TechAvailabilitySave.Invalid();
            state.AddOpeningCatalog(openingYear);
            return state;
        }
        if (save.Languages == null || save.Systems == null || save.LanguageDeployments == null || save.SystemDeployments == null)
            throw TechAvailabilitySave.Invalid();
        state.LanguageCommerce = save.LanguageCommerce ?? new();
        bool legacy = save.OpeningEngineVersions == null;
        ReadPublications(state._languages, save.Languages, month, legacy && startYear.HasValue
            ? id => IsLanguageInOpening(id, startYear.Value) : null, allowOwnedOpening: true);
        ReadPublications(state._systems, save.Systems, month, legacy && startYear.HasValue
            ? id => IsSystemInOpening(id, startYear.Value) : null);
        if (legacy && startYear is int savedOpeningYear)
            state.AddOpeningEngineVersions(savedOpeningYear);
        else foreach (var id in save.OpeningEngineVersions ?? [])
            if (!ValidId(id) || !state._openingEngineVersions.Add(id)) throw TechAvailabilitySave.Invalid();
        foreach (var entry in save.LanguageDeployments)
        {
            if (entry == null || !state.IsLanguageAvailable(entry.Id) || !ValidId(entry.CompanyId) ||
                entry.ReadyMonth < 0 || (long)entry.ReadyMonth > (long)month + 3 ||
                state.GetLanguageReadyMonth(entry.CompanyId, entry.Id) != null)
                throw TechAvailabilitySave.Invalid();
            state.AddLanguageDeployment(entry.CompanyId, entry.Id, entry.ReadyMonth);
        }
        foreach (var entry in save.SystemDeployments)
        {
            if (entry == null || !state.RecordSystemDeployment(entry.CompanyId, entry.Id))
                throw TechAvailabilitySave.Invalid();
        }
        state.RestoreSdk(save);
        return state;
    }

    private static void ReadPublications(Dictionary<string, TechAvailabilitySave.Publication> target,
        TechAvailabilitySave.Publication[] publications, int month, Func<string, bool> legacyOpening, bool allowOwnedOpening = false)
    {
        foreach (var entry in publications)
        {
            if (entry == null || !ValidId(entry.Id) || entry.CompanyId != null && !ValidId(entry.CompanyId) ||
                entry.ReleaseMonth < 0 || entry.ReleaseMonth > month ||
                entry.ReleaseMonth.HasValue && entry.CompanyId == null ||
                entry.Opening && entry.CompanyId != null && (!allowOwnedOpening || entry.ReleaseMonth != 0))
                throw TechAvailabilitySave.Invalid();
            // Older rows without a publisher or a date may be in active use. Keep them,
            // but only label them opening evidence when they pass the original cutoff.
            var restored = entry.CompanyId == null && legacyOpening?.Invoke(entry.Id) == true
                ? entry with { Opening = true } : entry;
            if (!target.TryAdd(restored.Id, restored)) throw TechAvailabilitySave.Invalid();
        }
    }
}
