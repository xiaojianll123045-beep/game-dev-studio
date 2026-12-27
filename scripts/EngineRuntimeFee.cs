using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

// The save receipt is also the structured event payload. Company IDs and the engine slot
// survive renaming, localization, and changes in the active competitor list.
public sealed record EngineRuntimeFeeEvent(int Month, int EngineSlot, long ActiveInstalls,
    float Amount, int[] AffectedCompanyIds, bool Published = false, bool CommercialVerified = false) : IJsonOnDeserialized
{
    internal const string Id = "EVT_ENGINE_RUNTIME_FEE";

    void IJsonOnDeserialized.OnDeserialized()
    {
        if (Month < 0 || EngineSlot < 0 || ActiveInstalls < 0 || !float.IsFinite(Amount) || Amount < 0 ||
            AffectedCompanyIds is not { Length: > 0 } || AffectedCompanyIds[0] <= 0)
            throw new JsonException("Invalid Runtime Fee receipt");
        for (int i = 1; i < AffectedCompanyIds.Length; i++)
            if (AffectedCompanyIds[i] <= AffectedCompanyIds[i - 1])
                throw new JsonException("Invalid Runtime Fee company ID order");
    }
}

public sealed record RuntimeEngineSwitchOrder(int CompanyId, string Company, int EffectiveMonth,
    int EngineSlot, EngineBizModel Model, float Fee, float Royalty);

public partial class IndustryCampaignData
{
    public EngineRuntimeFeeEvent RuntimeFee { get; set; }
    public double OpenSourceEngineThreat { get; set; }
    public List<RuntimeEngineSwitchOrder> RuntimeEngineSwitches { get; set; } = new();
}

public partial class GameManager
{
    internal const int RuntimeFeeInstallWindowMonths = 24;
    internal const float RuntimeFeePerInstall = 1f;
    private const double RuntimeFeeThreatIncrease = .35;
    private const float RuntimeFeeBrandLoss = .40f;
    private const double RuntimeFeeLockInLoss = .45;

    private static bool IsCommercialEngineLicense(EngineLicense license) =>
        license switch
        {
            { Model: EngineBizModel.Buyout or EngineBizModel.Subscription, Fee: > 0 } => float.IsFinite(license.Fee),
            { Model: EngineBizModel.Royalty, Royalty: > 0 } => float.IsFinite(license.Royalty),
            _ => false,
        };

    private List<(AIStudio Studio, int Id, long Installs)> RuntimeFeeCustomers(GameEngine engine)
    {
        var result = new List<(AIStudio, int, long)>();
        if (!HasIndustryCampaign || _closingMonth || _competitor == null || Industry.RuntimeFee != null ||
            !ModAPI.IsFeatureEnabled(ModAPI.Features.EngineSystem) || !Empire.Has(EmpireKind.Engine) ||
            engine is not { IsDeveloping: false, IsDeprecated: false, Generation: > 0 }) return result;
        int slot = Engines.IndexOf(engine);
        if (slot < 0) return result;
        var activeNames = Industry.Population.Active.Select(company => company.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var studio in _competitor.OperatingStudios)
        {
            if (!studio.HasPlayerEngine || studio.License?.EngineSlot != slot ||
                !IsCommercialEngineLicense(studio.License) || ControlsCorporateStudio(studio) ||
                !activeNames.Contains(studio.Name)) continue;
            int companyId = Industry.CompanyRegister.Find(IndustryReplay.StudioKey(studio.Name));
            if (companyId <= 0) continue;
            long installs = RuntimeFeeActiveInstalls(studio, slot, GameMonth);
            if (installs > 0) result.Add((studio, companyId, installs));
        }
        result.Sort((left, right) => left.Item2.CompareTo(right.Item2));
        return result;
    }

    private static long RuntimeFeeActiveInstalls(AIStudio studio, int slot, int month)
    {
        long installs = 0;
        foreach (var release in studio.Releases)
        {
            int age = month - release.ReleaseMonth;
            if (release.EngineSlot == slot && age >= 0 && age < RuntimeFeeInstallWindowMonths)
                installs += Math.Max(0, release.Sales);
        }
        return installs;
    }

    private bool HasCommercialRuntimeFeeInstalls(EngineRuntimeFeeEvent receipt) => receipt.ActiveInstalls > 0 && receipt.Amount > 0 &&
        (receipt.CommercialVerified || _competitor.OperatingStudios.Any(studio =>
            studio.License is { } license && license.EngineSlot == receipt.EngineSlot &&
            IsCommercialEngineLicense(license) && !ControlsCorporateStudio(studio) &&
            Array.BinarySearch(receipt.AffectedCompanyIds, Industry.CompanyRegister.Find(IndustryReplay.StudioKey(studio.Name))) >= 0 &&
            RuntimeFeeActiveInstalls(studio, receipt.EngineSlot, receipt.Month) > 0));

    internal EngineRuntimeFeeEvent RuntimeFeeReceipt => HasIndustryCampaign ? Industry.RuntimeFee : null;
    internal double OpenSourceEngineThreat => HasIndustryCampaign ? Industry.OpenSourceEngineThreat : 0;

    internal (int Customers, long Installs, float Amount) PreviewRuntimeFee(GameEngine engine)
    {
        var customers = RuntimeFeeCustomers(engine);
        return (customers.Count, customers.Sum(customer => customer.Installs),
            (float)customers.Sum(customer => (double)(customer.Installs * RuntimeFeePerInstall)));
    }

    internal bool ApplyRuntimeFee(GameEngine engine)
    {
        var customers = RuntimeFeeCustomers(engine);
        if (customers.Count == 0) return false;
        RefreshDiplomats();
        var affected = customers.Select(customer => customer.Id).ToArray();
        long totalInstalls = 0;
        double totalDue = 0;
        foreach (var customer in customers)
        {
            float fee = customer.Installs * RuntimeFeePerInstall;
            customer.Studio.PostCash(-fee, StudioCashKind.Royalty, "player-engine/runtime-fee");
            customer.Studio.QuarterLicenseExpense += fee;
            totalInstalls += customer.Installs;
            totalDue += fee;

            DipBreach(RivalPlayer, customer.Studio.Name);
            if (Diplomacy.PairById(0, customer.Id) is { } relation)
                relation.Trust = Math.Max(-1, Math.Min(-.30, relation.Trust - .60));
        }
        float amount = (float)totalDue;
        _res.EarnEngineRevenue(engine, amount);
        _devMgr.PublisherReputation = Math.Max(0, _devMgr.PublisherReputation - RuntimeFeeBrandLoss);
        Empire.LockIn = Math.Max(0, Empire.LockIn - RuntimeFeeLockInLoss);
        Industry.OpenSourceEngineThreat = Math.Min(1, OpenSourceEngineThreat + RuntimeFeeThreatIncrease);
        if (Diplomacy.Company(0) is { } player)
            player.AbuseUntil = Math.Max(player.AbuseUntil, GameMonth + 9);
        Industry.RuntimeFee = new(GameMonth, Engines.IndexOf(engine), totalInstalls, amount, affected, CommercialVerified: true);
        return true;
    }

    private bool RuntimeFeeCoalitionVictim(int targetId, int peerId) => targetId == 0 &&
        Industry.RuntimeFee is { } receipt && Array.BinarySearch(receipt.AffectedCompanyIds, peerId) >= 0;

    private readonly record struct RuntimeEngineCustomerSnapshot(int CompanyId, string Name, bool AffectedByFee);

    private static bool ShouldSwitchRuntimeEngine(RuntimeEngineCustomerSnapshot customer, int seed, int effectiveMonth, double probability)
    {
        double chance = customer.AffectedByFee ? probability * 2 : probability;
        return RivalDraw(seed, effectiveMonth, $"engine-open-source/{customer.CompanyId}", 1_000_000) < chance * 1_000_000;
    }

    private void PlanRuntimeEngineSwitches()
    {
        double threat = OpenSourceEngineThreat;
        if (threat <= 0 || !ModAPI.IsFeatureEnabled(ModAPI.Features.EngineSystem)) return;
        var orders = Industry.RuntimeEngineSwitches;
        if (orders.Count != 0) return;
        double probability = .08 * threat;
        if (Diplomacy.Company(0)?.OpenAccess == true) probability *= 2;
        var receipt = Industry.RuntimeFee;
        int effective = GameMonth + 1;
        int seed = MarketRivals.Seed;
        foreach (var studio in _competitor.OperatingStudios) {
            var license = studio.License;
            if (!IsCommercialEngineLicense(license) || ControlsCorporateStudio(studio)) continue;
            string name = studio.Name;
            int id = Industry.CompanyRegister.Find(IndustryReplay.StudioKey(name));
            if (id <= 0) continue;
            var customer = new RuntimeEngineCustomerSnapshot(id, name, receipt != null && Array.BinarySearch(receipt.AffectedCompanyIds, id) >= 0);
            if (ShouldSwitchRuntimeEngine(customer, seed, effective, probability))
                orders.Add(new(customer.CompanyId, customer.Name, effective, license.EngineSlot, license.Model, license.Fee, license.Royalty));
        }
        orders.Sort(static (a, b) => a.CompanyId.CompareTo(b.CompanyId));
    }

    internal void ApplyRuntimeEngineSwitches(int month)
    {
        if (!HasIndustryCampaign) return;
        var orders = Industry.RuntimeEngineSwitches;
        if (orders.Count == 0) return;
        if (ModAPI.IsFeatureEnabled(ModAPI.Features.EngineSystem))
            foreach (var order in orders) {
                if (order.EffectiveMonth != month || RivalStudio(order.Company) is not {} studio || ControlsCorporateStudio(studio) ||
                    Industry.CompanyRegister.Find(IndustryReplay.StudioKey(studio.Name)) != order.CompanyId ||
                    studio.License is not {} license || license.EngineSlot != order.EngineSlot || license.Model != order.Model ||
                    license.Fee != order.Fee || license.Royalty != order.Royalty) continue;
                if (DipPair(studio.Name, RivalPlayer, true) is { } relation)
                    CompleteDiplomacySubstitution(studio.Name, RivalPlayer, relation);
                else {
                    studio.License = null;
                    studio.HasPlayerEngine = false;
                }
            }
        orders.RemoveAll(order => order.EffectiveMonth <= month);
    }

    private static void ValidateRuntimeFee(IndustryCampaignData state, JsonElement root, int month)
    {
        int engineCount = root.TryGetProperty("engines", out var engines) && engines.ValueKind == JsonValueKind.Array
            ? engines.GetArrayLength() : 0;
        int previousId = 0;
        foreach (var order in state.RuntimeEngineSwitches ?? throw new JsonException("Missing Runtime Fee switch queue")) {
            if (order == null || order.CompanyId <= previousId || string.IsNullOrEmpty(order.Company) ||
                order.EffectiveMonth != state.LastMonth + 1 || order.EngineSlot < 0 || order.EngineSlot >= engineCount ||
                order.Model is not (EngineBizModel.Buyout or EngineBizModel.Subscription or EngineBizModel.Royalty) ||
                !float.IsFinite(order.Fee) || order.Fee < 0 || !float.IsFinite(order.Royalty) || order.Royalty is < 0 or > 1)
                throw new JsonException("Invalid open-source engine switch order");
            previousId = order.CompanyId;
        }
        if (!double.IsFinite(state.OpenSourceEngineThreat) || state.OpenSourceEngineThreat is < 0 or > 1 ||
            state.RuntimeFee is { } receipt && (receipt.Month > month || receipt.EngineSlot >= engineCount))
            throw new JsonException("Invalid Runtime Fee campaign state");
    }

    private void CollectRuntimeFeeEvent()
    {
        if (KernelPhase != IndustryKernelPhase.Chronicle || Industry.RuntimeFee is not { Published: false } receipt) return;
        bool commercial = HasCommercialRuntimeFeeInstalls(receipt);
        var verified = receipt with { CommercialVerified = commercial };
        if (commercial && !Industry.Milestones.Any(entry => entry.Id == EngineRuntimeFeeEvent.Id))
        {
            AddMonthEvent(EngineRuntimeFeeEvent.Id, IndustryMonthEventCategory.EngineContract,
                IndustryMonthEventLevel.Amber, verified);
            RecordIndustryMilestone(EngineRuntimeFeeEvent.Id, "industry.runtime_fee.event_title");
        }
        RecognizeSettledAward(() =>
        {
            // An account write failure keeps the durable receipt available for the next close.
            bool settled = _achMgr?.ConsumeRuntimeFeeEvent(verified) ?? !commercial;
            Industry.RuntimeFee = verified with { Published = settled };
        });
    }
}

