using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

public enum IndustryKernelPhase { Macro, Production, Market, Finance, Organization, Rivals, Chronicle }
public sealed record IndustryKernelWorld(int Month, int HealthyHeads, double LargestShare, long PlayerShipments,
    long RivalShipments, double Performance, double Trust, double Accounts, int Staff, int Walls, int Highlights);
public sealed record IndustryKernelEvent(int Month, int Kind, int Sequence, double Value);
public sealed class IndustryKernelState : IJsonOnSerializing
{
    [JsonIgnore] internal bool Interrupted { get; set; }
    [JsonIgnore] internal int? InFlight { get; set; }
    void IJsonOnSerializing.OnSerializing()
    {
        if (InFlight.HasValue) throw new InvalidOperationException("Cannot save an interrupted industry close");
    }
    public List<int> SkippedThrough { get; set; } = [];
    internal void SkipUnobserved(int through, IndustryKernelRules rules)
    {
        // Legacy/checkpoint jumps have no per-month commands or sales. Age retained balances without booking fictional cash.
        int missing = through - Month;
        foreach (var pair in Devices) pair.Value.AgeThrough(through, rules);
        Finance.Assets.RemoveAll(a => through >= a.Start + a.LifeMonths(rules) - 1);
        for (int i = 0; i < Math.Min(36, missing); i++) Finance.RollingIncome[(through - i - 1) % 36] = 0;
        for (int i = 0; i < Math.Min(12, missing); i++) {
            int slot = (through - i - 1) % 12;
            Finance.RollingEbitda[slot] = Finance.RollingRecurring[slot] = Finance.RollingCoreProfit[slot] = 0;
        }
        if (Budget.End > Month) {
            double fraction = Math.Max(0, Budget.End - through) / (double)(Budget.End - Month);
            for (int i = 0; i < Budget.Remaining.Length; i++) Budget.Remaining[i] *= fraction;
        }
        Budget.LastMonth = Month = through;
        SkippedThrough.Add(through);
    }
    public int Month { get; set; }
    public int FirstObserved { get; set; } = 1;
    public DmCoreState DynamicMarket { get; set; } = new();
    public IndustryKernelFinance Finance { get; set; } = new();
    public IndustryKernelBudget Budget { get; set; } = new();
    public List<IndustryKernelWorld> World { get; set; } = [];
    public List<IndustryKernelEvent> Events { get; set; } = [];
    public SortedDictionary<int, IndustryKernelCohorts> Devices { get; set; } = new();
    public static IndustryKernelState FromMonth(int month) => new() { Month = month, FirstObserved = month + 1, Budget = new() { LastMonth = month } };
    // This state contains numeric identities only. Display labels, artifact paths and timings never enter a replay digest.
    private static readonly JsonSerializerOptions DigestJson = new() {
        Converters = { new DmGenreArrivalLegacyJsonConverter() },
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { ProjectEmptySurveyFields } }
    };

    private static void ProjectEmptySurveyFields(JsonTypeInfo info)
    {
        foreach (var property in info.Properties)
        {
            Func<object, object, bool> include = (info.Type, property.Name) switch
            {
                var (type, name) when type == typeof(DmSurveyState) && name == nameof(DmSurveyState.CheckoutContacts) =>
                    (_, value) => value is not List<DmUnitSurveyContact> { Count: 0 },
                var (type, name) when type == typeof(DmSurveyState) && name == nameof(DmSurveyState.CheckoutResponses) =>
                    (_, value) => value is not Dictionary<string, DmUnitSurveyResponse> { Count: 0 },
                var (type, name) when type == typeof(DmBusinessState) && name == nameof(DmBusinessState.InterviewAuthorizations) =>
                    (_, value) => value is not Dictionary<long, DmBusinessInterview> { Count: 0 },
                var (type, name) when type == typeof(DmSurveyState) && name == nameof(DmSurveyState.CheckoutResponseSequence) ||
                    type == typeof(DmBusinessState) && name == nameof(DmBusinessState.InterviewAuthorizationSequence) =>
                    (_, value) => value is not 0L,
                var (type, name) when type == typeof(DmBusinessInterview) &&
                    name is nameof(DmBusinessInterview.Authorization) or nameof(DmBusinessInterview.FromMonth) or nameof(DmBusinessInterview.RevokedMonth) =>
                    (_, value) => value != null,
                var (type, name) when type == typeof(DmSurveySample) && name == nameof(DmSurveySample.InterviewAuthorization) =>
                    (_, value) => value != null,
                _ => null
            };
            if (include != null) property.ShouldSerialize = include;
        }
    }

    internal string Digest()
    {
        using var hash = SHA256.Create();
        using var sink = new CryptoStream(Stream.Null, hash, CryptoStreamMode.Write);
        JsonSerializer.Serialize(sink, this, DigestJson);
        sink.FlushFinalBlock();
        return Convert.ToHexString(hash.Hash);
    }
    internal void Record(int month, int kind, double value) => Events.Add(new(month, kind, Events.Count, value));
}

public partial class IndustryCampaignData
{
    public IndustryKernelState Kernel { get; set; } = new();
}
