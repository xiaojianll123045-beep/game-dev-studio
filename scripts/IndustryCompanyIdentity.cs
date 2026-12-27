using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

internal static class IndustryCompetitorSpec
{
    internal const string Path = "res://scripts/industry_competitor/competitor_balance.json";
    private static readonly Lazy<JsonElement> Rules = new(() => {
        using var document = JsonDocument.Parse(Godot.FileAccess.GetFileAsString(Path));
        if (document.RootElement.GetProperty("schema").GetInt32() != 1)
            throw new JsonException("Unsupported competitor balance schema");
        return document.RootElement.Clone();
    });
    internal static JsonElement Section(string key) => Rules.Value.GetProperty(key);
}

public partial class IndustryCampaignData
{
    public IndustryCompanyRegister CompanyRegister { get; set; } = new();
}

// The immutable key at position i identifies company i+1. Zero belongs to the player.
// A merger or liquidation leaves its entry in place for historic orders and contracts.
public sealed class IndustryCompanyRegister : IJsonOnDeserialized
{
    private List<string> keys = new();
    private Dictionary<string, int> ids = new(StringComparer.Ordinal);
    private readonly HashSet<int> brandCombinations = new();
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonInclude]
    public Dictionary<string, int> BrandNames { get; private set; }

    public List<string> Companies {
        get => keys;
        set {
            if (value is null) throw new JsonException("Missing company registry");
            var map = new Dictionary<string, int>(value.Count, StringComparer.Ordinal);
            for (int i = 0; i < value.Count; i++) {
                if (string.IsNullOrWhiteSpace(value[i]) || !map.TryAdd(value[i], i + 1))
                    throw new JsonException("Invalid company registry key");
            }
            keys = value;
            ids = map;
        }
    }
    internal int Find(string key) => ids.GetValueOrDefault(key, -1);
    internal int FindBrand(string key) => BrandNames?.GetValueOrDefault(key) ?? 0;
    internal bool HasBrandCombination(int combination) => brandCombinations.Contains(combination);

    void IJsonOnDeserialized.OnDeserialized()
    {
        if (BrandNames == null) return;
        foreach (var (key, code) in BrandNames)
        {
            int combination = BrandNameCodec.CombinationIndex(code);
            if (string.IsNullOrWhiteSpace(key) || combination < 0 || !brandCombinations.Add(combination))
                throw new JsonException("Invalid company brand identity");
        }
    }

    internal void RecordBrand(string key, int code)
    {
        if (code == 0 || FindBrand(key) == code) return;
        int combination = BrandNameCodec.CombinationIndex(code);
        if (combination < 0 || FindBrand(key) != 0 || !brandCombinations.Add(combination))
            throw new InvalidOperationException("Conflicting company brand identity");
        (BrandNames ??= new(StringComparer.Ordinal)).Add(key, code);
    }

    internal void Register(string key)
    {
        if (ids.TryAdd(key, keys.Count + 1)) keys.Add(key);
    }
}

public partial class GameManager
{
    private IndustryCompanyRegister _registeredCompanies;
    private AIStudio _lastRegisteredCompany;
    private int _registeredCompanyCount = -1;

    internal int CompetitorCompanyId(string studioName)
    {
        if (studioName == RivalPlayer) return 0;
        if (string.IsNullOrEmpty(studioName) || _competitor == null) return -1;
        if (KernelPhase == IndustryKernelPhase.Rivals && _rivalDecisionStudios.TryGetValue(studioName, out var closed)) return closed.Id;
        string key = IndustryReplay.StudioKey(studioName);
        var register = Industry.CompanyRegister;
        int id = register.Find(key);
        if (id >= 0 || KernelPhase == IndustryKernelPhase.Rivals) return id;
        // Studio order is persisted. Allocate the entire admission group in source order, regardless of who requests an ID first.
        RegisterIndustryCompanies(true);
        return register.Find(key);
    }

    private void RegisterIndustryCompanies(bool force = false)
    {
        var studios = _competitor.Studios;
        var latest = studios.Count == 0 ? null : studios[^1];
        var register = Industry.CompanyRegister;
        if (!force && ReferenceEquals(_registeredCompanies, register) && studios.Count == _registeredCompanyCount && ReferenceEquals(_lastRegisteredCompany, latest)) return;
        foreach (var studio in studios) register.Register(IndustryReplay.StudioKey(studio.Name));
        _registeredCompanies = register;
        _registeredCompanyCount = studios.Count;
        _lastRegisteredCompany = latest;
    }
}
