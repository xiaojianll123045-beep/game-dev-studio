using System;
using System.Linq;
using Godot;

// Engine slots are append-only and already persisted in project order. Games keep their own
// royalty terms so later deals cannot change the settlement on an earlier production.
internal sealed record EngineLicense(int EngineSlot, EngineBizModel Model, float Fee, float Royalty, int PaidThrough, int Generation = 0, bool PerSeat = false);

public partial class AIStudio
{
    internal EngineLicense License { get; set; }
    internal float QuarterLicenseExpense { get; set; }
}

public partial class CompetitorAI
{
    internal static float EngineQualityBonus(GameEngine engine)
    {
        double quality = engine.QualityScore;
        return (float)(15 * quality / (20 + quality));
    }

    private float EngineQualityBonus(EngineLicense license)
    {
        var version = license == null ? null : _gm.Engines.ElementAtOrDefault(license.EngineSlot)?.PublishedVersion(license.Generation);
        double quality = version?.Quality ?? 0;
        return (float)(15 * quality / (20 + quality));
    }

    internal static double OfferWeight(GameEngine engine, AIStudio studio, double expectedSalesIncome, bool mandatoryAccess = false)
    {
        if (!engine.AvailableForNewProjects || engine.OfferedLicenseModel == EngineBizModel.Closed && !mandatoryAccess) return 0;
        double cash = Math.Max(0, studio.Money);
        double monthlyPayroll = Math.Max(1, studio.EmployeeCount) * 4000d;
        double upfront = engine.LicenseFee(studio.EmployeeCount);
        if (upfront < 0 || upfront > cash) return 0;
        double cost = engine.OfferedLicenseModel switch { EngineBizModel.Subscription => upfront * 9,
            EngineBizModel.Royalty => expectedSalesIncome * Math.Clamp(engine.RoyaltyRate, 0, 1), _ => upfront };
        double merit = Math.Max(0, engine.QualityScore);
        double productivity = .12 + .88 * merit / (28 + merit);
        double operatingValue = productivity * (3 * monthlyPayroll + .20 * expectedSalesIncome);
        double willingness = operatingValue / (operatingValue + cost);
        double liquidity = (cash - upfront) / (cash - upfront + 2 * monthlyPayroll);
        return (1 + productivity) * willingness * willingness * (.2 + .8 * liquidity);
    }

    internal static double ExpectedEngineReceipts(AIStudio studio) => studio.Releases.TakeLast(4)
        .Select(r => r.Sales * 20d).DefaultIfEmpty(Math.Max(1, studio.EmployeeCount) * 24000d).Average();

    internal bool TryMigrateRivalEngine(AIStudio buyer, int month)
    {
        if (buyer.License is not { } current || !_gm.MayOfferEngine(buyer, current.EngineSlot)) return false;
        var engine = _gm.Engines[current.EngineSlot];
        if (engine.OfferedGeneration <= current.Generation || engine.PublishedVersion(current.Generation) is not { } previous ||
            engine.PublishedVersion(engine.OfferedGeneration) is not { } next || previous.Technical == null || next.Technical == null ||
            !previous.Technical.Exports.All(export => _gm.ExportCompatible(previous.Technical, next.Technical, export.SystemId, export.SystemMajor))) return false;
        var rules = FixF07Economy.Rules;
        var model = engine.OfferedLicenseModel;
        bool perSeat = model == EngineBizModel.Subscription && engine.LicensePerSeat;
        float rate = perSeat ? engine.SubscriptionPrice : engine.LicenseFee(buyer.EmployeeCount);
        float royalty = model == EngineBizModel.Royalty ? Math.Clamp(engine.RoyaltyRate, 0, 1) : 0;
        var candidate = new EngineLicense(current.EngineSlot, model, rate, royalty, month, next.Generation, perSeat);
        float fee = _gm.DiplomacyEnginePrice(buyer, ContractFee(buyer, candidate));
        int changed = previous.Modules.Except(next.Modules).Count() + next.Modules.Except(previous.Modules).Count();
        double validation = Math.Ceiling(buyer.MonthlyStaffCost * (rules.MigrationValidationShare + rules.MigrationChangedModuleShare * changed));
        double receipts = ExpectedEngineReceipts(buyer) * rules.MigrationRoyaltyHorizon;
        double value = Math.Max(0, next.Quality - previous.Quality) / (20 + Math.Max(0, next.Quality)) * receipts;
        double contractDelta = fee + (royalty - current.Royalty) * receipts;
        if (!double.IsFinite(fee + validation) || fee < 0 || value <= validation + contractDelta ||
            !_gm.TryFundRivalEngineMigration(buyer, fee, validation, current.EngineSlot)) return false;
        RegisterEngineLicense(buyer, engine, candidate);
        return true;
    }

    private void CheckEnginePurchase(AIStudio studio)
    {
        if (!ModAPI.IsFeatureEnabled(ModAPI.Features.EngineSystem) ||
            studio.HasPlayerEngine || !studio.IsOperating) return;
        double expected = ExpectedEngineReceipts(studio);
        var weights = _gm.Engines.Select((engine, slot) => _gm.MayOfferEngine(studio, slot) ? OfferWeight(engine, studio, expected, _gm.CareerEngineMandatoryAccess(studio, slot)) : 0).ToArray();
        // Weight one belongs to continuing with the studio's own tools.
        double choice = IndustryReplay.For("engine-license").NextDouble() *
            (1 + _gm.OpenSourceEngineThreat + weights.Sum());
        for (int i = 0; i < weights.Length; i++)
        {
            choice -= weights[i];
            if (choice < 0) { SignEngineLicense(studio, i, _gameMonth); return; }
        }
    }

    internal bool SignEngineLicense(AIStudio buyer, int slot, int month)
    {
        if (!_gm.MayOfferEngine(buyer, slot) || !buyer.IsOperating || buyer.HasPlayerEngine) return false;
        var engine = _gm.Engines[slot];
        var model = engine.OfferedLicenseModel;
        bool perSeat = model == EngineBizModel.Subscription && engine.LicensePerSeat;
        float rate = perSeat ? engine.SubscriptionPrice : engine.LicenseFee(buyer.EmployeeCount);
        float due = _gm.DiplomacyEnginePrice(buyer, rate * (perSeat ? Math.Max(1, buyer.EmployeeCount) : 1));
        if (!float.IsFinite(due) || due < 0 || due > buyer.Money ||
            model != EngineBizModel.OpenSource && !_gm.AcceptF24EngineTerms(buyer, slot, month, due)) return false;
        RegisterEngineLicense(buyer, engine, new(slot, model, rate,
            model == EngineBizModel.Royalty ? Math.Clamp(engine.RoyaltyRate, 0, 1) : 0, month, engine.OfferedGeneration, perSeat));
        return true;
    }

    internal void RegisterSponsoredEngine(AIStudio studio, GameEngine engine, int slot, int month) =>
        RegisterEngineLicense(studio, engine, new(slot, EngineBizModel.Buyout, 0, 0, month, engine.Generation));

    private void RegisterEngineLicense(AIStudio buyer, GameEngine engine, EngineLicense contract)
    {
        buyer.License = contract;
        buyer.HasPlayerEngine = true;
        RecordEngineModules(buyer, engine, contract);
        if (contract.Fee > 0) PayEngineFee(buyer, engine, ContractFee(buyer, contract));
        engine.LicenseCount++;
        Services.AchievementManager?.TrackLicense(engine, 1);
    }

    private static float ContractFee(AIStudio buyer, EngineLicense contract) =>
        contract.Fee * (contract.PerSeat ? Math.Max(1, buyer.EmployeeCount) : 1);

    private void RecordEngineModules(AIStudio buyer, GameEngine engine, EngineLicense contract)
    {
        if (engine.PublishedVersion(contract.Generation) is not { } version) return;
        string recipient = GameManager.RivalTechCompany(buyer.Name);
        string receipt = FormattableString.Invariant($"{GameManager.B07EngineReceiptPrefix}{contract.Model}/{contract.EngineSlot}/{version.Generation}/{contract.PaidThrough}");
        foreach (var id in version.Modules.Distinct(StringComparer.Ordinal))
            if (_gm.WorldTechnology.IsAvailable(id) &&
                !(contract.Model == EngineBizModel.OpenSource && _gm.DeliverPublicEngineComponent(recipient, id)))
                _gm.WorldTechnology.Record(new(id, recipient, WorldTechEvidenceKind.Acquisition, "technology_license",
                    contract.PaidThrough, receipt + "/" + recipient, GameManager.PlayerTechCompany,
                    LicenseEndMonth: contract.Model == EngineBizModel.Subscription ? contract.PaidThrough + 1 : null));
    }

    private void RenewEngineLicense(AIStudio buyer, int month)
    {
        if (buyer.License is not { } contract || contract.Model == EngineBizModel.OpenSource || contract.PaidThrough >= month ||
            !(_gm.HasIndustryCampaign || contract.Model == EngineBizModel.Subscription)) return;
        bool subscription = contract.Model == EngineBizModel.Subscription;
        var engine = _gm.Engines.ElementAtOrDefault(contract.EngineSlot);
        float fee = subscription ? ContractFee(buyer, contract) : 0;
        float due = _gm.DiplomacyEnginePrice(buyer, fee);
        if (engine == null || contract.Model == EngineBizModel.Closed && !_gm.CareerEngineMandatoryAccess(buyer, contract.EngineSlot) ||
            subscription && (engine.IsDeprecated && !(month < engine.SupportEndsMonth) || due > buyer.Money ||
                !_gm.CareerEngineMandatoryAccess(buyer, contract.EngineSlot) &&
                !_gm.EnginePressureAllows(_gm.EnginePressureProduct(contract.EngineSlot) with { OpenSource = false }, GameManager.RivalTechCompany(buyer.Name))) ||
            !_gm.AcceptF24EngineTerms(buyer, contract.EngineSlot, month, due))
        {
            buyer.License = null;
            buyer.HasPlayerEngine = false;
            return;
        }
        if (!subscription) return;
        if (fee > 0) PayEngineFee(buyer, engine, fee);
        buyer.License = contract with { PaidThrough = month };
        RecordEngineModules(buyer, engine, buyer.License);
    }

    private void SettleGameRoyalty(AIStudio studio, AIStudio.AIGameRelease game, float proceeds)
    {
        if (game.ExternalEngine != null)
        {
            float fee = _gm.PayExternalEngineRoyalty(game.ExternalEngine, proceeds, game.Name);
            if (fee > 0)
            {
                decimal amount = (decimal)fee;
                studio.PostCash(-(double)amount, StudioCashKind.Royalty, game.ExternalEngine.OfferId, exact: -amount);
                studio.QuarterLicenseExpense += fee;
            }
            return;
        }
        if (game.RoyaltyRate > 0 && _gm.HasIndustryCampaign &&
            _gm.PayAcquiredEngineRoyalty(GetRivalWorkId(studio, game), proceeds, game.RoyaltyRate, studio.Name, studio)) return;
        if (game.RoyaltyRate > 0 && game.EngineSlot >= 0 && game.EngineSlot < _gm.Engines.Count) {
            double rate = _gm.HasIndustryCampaign ? _gm.CareerEnginePressure(studio, game.EngineSlot).RoyaltyPercent(game.RoyaltyRate * 100) / 100 : game.RoyaltyRate;
            float royalty = _gm.F24EngineRoyalty(studio, game.EngineSlot, (float)(proceeds * rate));
            if (royalty > 0) PayEngineFee(studio, _gm.Engines[game.EngineSlot], royalty);
        }
    }

    private void PayEngineFee(AIStudio buyer, GameEngine engine, float fee)
    {
        fee=_gm.DiplomacyEnginePrice(buyer,fee);
        buyer.PostCash(-(fee), StudioCashKind.Royalty, "player-engine");
        buyer.QuarterLicenseExpense += fee;
        _res.EarnEngineRevenue(engine, fee);
        _gm.DiplomacyEnginePayment(buyer,fee);
        _gm.BookCareerEnginePressureRevenue(buyer, fee);
    }
}

public partial class GameManager
{
    internal const int IndustryIndieGrant = 100_000;

    internal GameEngine IndustryIndieFundingEngine => Engines.Find(IsIndustryIndieEngine);

    private static bool IsIndustryIndieEngine(GameEngine engine) =>
        engine is { IsStarterEngine: false, IsDeveloping: false, IsDeprecated: false, Generation: > 0 };

    private AIStudio IndustryIndieFundingCandidate() => _competitor?.OperatingStudios
        .Where(studio => !studio.IsListed && !studio.FundedByPlayer && !studio.HasPlayerEngine &&
            !ControlsCorporateStudio(studio) && _devMgr.HasPublishingCandidate(studio) && !_devMgr.AvailableDeals.Any(deal => deal.StudioName == studio.Name) &&
            !_devMgr.PublishedProjects.Any(project => !project.IsReleased && project.StudioName == studio.Name))
        .OrderByDescending(studio => studio.Reputation).ThenBy(studio => studio.Name, StringComparer.Ordinal).FirstOrDefault();

    private bool IndustryIndieFundingUnlocked(GameEngine engine) => HasIndustryCampaign &&
        ModAPI.IsFeatureEnabled(ModAPI.Features.EngineSystem) && ModAPI.IsFeatureEnabled(ModAPI.Features.PublishingSystem) &&
        IsIndustryIndieEngine(engine) && Engines.Contains(engine) && _devMgr.CompletedProjects.Count >= 2;

    internal bool CanFundIndustryIndie(GameEngine engine) => IndustryIndieFundingUnlocked(engine) &&
        IndustryIndieFundingCandidate() is { } studio && MayOfferEngine(studio, Engines.IndexOf(engine));

    // The finance action performs the grant once. Its callback enqueues an offer for the same studio in the existing publishing center.
    internal bool TryFundIndustryIndie(GameEngine engine, Action<AIStudio> offerPublishing)
    {
        if (offerPublishing == null || !IndustryIndieFundingUnlocked(engine) || IndustryIndieFundingCandidate() is not { } studio ||
            !MayOfferEngine(studio, Engines.IndexOf(engine)) || !_res.SpendMoney(IndustryIndieGrant, "engine_eco", studio.Name)) return false;
        studio.PostCash(IndustryIndieGrant, StudioCashKind.Grant, "player-indie-fund");
        studio.FundedByPlayer = true;
        studio.FundedMonth = GameMonth;
        _competitor.RegisterSponsoredEngine(studio, engine, Engines.IndexOf(engine), GameMonth);
        offerPublishing(studio);
        ShowToast(Loc.Tr("interface.investment.fund"), Loc.TrF("interface.investment.grant", studio.Name, IndustryIndieGrant),
            new Color(0.5f, 0.7f, 0.3f));
        return true;
    }
}

public partial class IndustryCampaignData
{
    public bool RenewGenerationLicense { get; set; } = true;
}

public partial class GameManager
{
    private static void AddContractAutoRenew(Godot.Container parent, bool enabled, System.Action<bool> change)
    {
        var toggle = new Godot.CheckButton { Text = Loc.Tr("world_economy.contract.auto_renew"), ButtonPressed = enabled };
        Theme.StyleToggle(toggle, WorkspaceUi.Ink);
        toggle.Toggled += change.Invoke;
        parent.AddChild(toggle);
    }

    private IndustryTechContract GenerationLicenseDueForRenewal() =>
        HasIndustryCampaign && Industry.RenewGenerationLicense && IndustryTech.License is {} license &&
        GameMonth - license.StartedMonth == IndustryTechnologyState.ContractMonths(license.Frontier) ? license : null;

    private void RenewGenerationLicense(IndustryTechContract due)
    {
        if (due == null || IndustryTech.License != null || IndustryTech.LastSettledMonth != GameMonth) return;
        var renewal = due with { StartedMonth = GameMonth - 1, BuyerCompanyId = due.BuyerCompanyId ?? CompetitorCompanyId(due.Buyer) };
        int fee = IndustryTechnologyState.Royalty(renewal.Generation, renewal.Frontier);
        if (SettleGenerationLicense(renewal, fee) is not double performance) return;
        IndustryTech.License = renewal;
        IndustryTech.TotalRoyalties += fee;
        IndustryTech.RivalPerformance = Math.Max(IndustryTech.RivalPerformance, performance);
    }
}
