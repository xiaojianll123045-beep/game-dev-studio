using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;

public partial class GameManager
{
    private static WorldTechSave FixLegacyEngineReceipts(JsonElement root, WorldTechSave state, IndustryCampaignData industry)
    {
        if (state?.Evidence == null || !root.TryGetProperty("competitors", out var studios)) return state;
        var subscriptions = new Dictionary<string, EngineLicense>(StringComparer.Ordinal);
        foreach (var studio in studios.EnumerateArray())
            if (studio.TryGetProperty("engineContract", out var json) && json.Deserialize<EngineLicense>() is { } contract)
                subscriptions[SavedRivalTechCompany(industry, studio.GetProperty("name").GetString())] = contract;
        WorldTechEvidence[] rows = null;
        int index = -1;
        foreach (var row in state.Evidence)
        {
            index++;
            if (row.LicenseEndMonth.HasValue || row.Source != "technology_license" ||
                !row.EvidenceId.StartsWith("engine_license/", StringComparison.Ordinal) || row.Month is not int start) continue;
            // The old receipt did not store the pricing model. An exact matching current contract
            // can establish a permanent right. Unmatched receipts cannot establish one by themselves.
            var contract = row.CompanyId == null ? null : subscriptions.GetValueOrDefault(row.CompanyId);
            if (contract != null && !row.EvidenceId.StartsWith($"engine_license/{row.CompanyId}/{contract.EngineSlot}/", StringComparison.Ordinal))
                contract = null;
            if (contract != null && contract.Model != EngineBizModel.Subscription) continue;
            rows ??= state.Evidence.ToArray();
            rows[index] = row with { LicenseEndMonth = Math.Max(start, contract?.PaidThrough ?? start) + 1 };
        }
        return rows == null ? state : state with { Evidence = rows };
    }

    internal PressureProduct EnginePressureProduct(int slot) => new(PlayerTechCompany, PressureProductKind.Engine,
        FormattableString.Invariant($"engine/{slot}"), Engines[slot].AvailableLicenseModel == EngineBizModel.OpenSource);

    internal bool EnginePressureAllows(PressureProduct product, string buyer) => product.OpenSource ||
        !HasIndustryCampaign || Pressure.GetEffects(product, buyer, GameMonth, null).CanLicense;

    internal bool MayOfferEngine(AIStudio buyer, int slot) => buyer != null && slot >= 0 && slot < Engines.Count &&
        Engines[slot] is { AvailableForNewProjects: true } engine &&
        (engine.OfferedLicenseModel == EngineBizModel.OpenSource || CareerEngineMandatoryAccess(buyer, slot) ||
            engine.OfferedLicenseModel != EngineBizModel.Closed && _techMgr.EngineOpenForLicense && !DiplomacyEngineReplaced(buyer) &&
            (!HasIndustryCampaign || CareerEnginePressure(buyer, slot).CanLicense) &&
            EnginePressureAllows(EnginePressureProduct(slot), RivalTechCompany(buyer.Name)));

    internal sealed record EngineRefusalQuote(PressureProduct Product, PressureTarget Target, PressureBlock Block)
    {
        public string Reason => Block == PressureBlock.None ? null : Loc.Tr("fix.f07.license_refused");
    }

    internal EngineRefusalQuote PreviewEngineRefusal(GameEngine engine, AIStudio buyer)
    {
        int slot = Engines.IndexOf(engine);
        if (!HasIndustryCampaign || ModDecisionReadOnly || slot < 0 || buyer?.IsOperating != true || !engine.HasPublishedVersion)
            return new(null, null, PressureBlock.Invalid);
        var product = EnginePressureProduct(slot);
        var target = new PressureTarget(RivalTechCompany(buyer.Name), buyer.License?.EngineSlot == slot, EngineVendorLostAdoption(buyer.Name, slot));
        return new(product, target, Pressure.Check(product, target, new(PressureAction.Refuse), GameMonth,
            (int)GlobalSettings.GameDifficulty, null));
    }

    internal bool TrySetEngineRefusal(GameEngine engine, AIStudio buyer, bool refuse)
    {
        var quote = PreviewEngineRefusal(engine, buyer);
        if (quote.Product == null) return false;
        var measure = new PressureMeasure(PressureAction.Refuse);
        return refuse ? quote.Block == PressureBlock.None &&
            ApplyPlatformPressure(quote.Product, quote.Target, measure, null) == PressureBlock.None :
            Pressure.Lift(quote.Product, quote.Target.CompanyId, measure, GameMonth);
    }

    internal EnginePurchaseQuote PreviewSeatSubscription(GameEngine engine, int seats, float pricePerSeat)
    {
        if (engine == null || !Engines.Contains(engine) || !engine.AvailableForNewProjects || ModDecisionReadOnly ||
            engine.AvailableLicenseModel == EngineBizModel.OpenSource || seats <= 0 || !float.IsFinite(pricePerSeat) ||
            pricePerSeat <= 0 || pricePerSeat > int.MaxValue)
            return new(null, 0, 0, "fix.f07.engine_unavailable");
        return new(null, 0, (long)Math.Ceiling(pricePerSeat * (double)seats), null);
    }

    internal bool TrySetSeatSubscription(GameEngine engine, float pricePerSeat)
    {
        if (!PreviewSeatSubscription(engine, 1, pricePerSeat).Allowed) return false;
        engine.BizModel = EngineBizModel.Subscription;
        engine.SubscriptionPrice = pricePerSeat;
        engine.LicensePerSeat = true;
        return true;
    }
}
