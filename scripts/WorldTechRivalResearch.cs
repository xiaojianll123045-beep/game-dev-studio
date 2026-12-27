using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

// A custom mask can also be a signed process experiment. The mask and its wafer lot
// settle separately. Keep the lot result on the paid study even if its SKU is retired.
public sealed partial class IndependentResearchProject
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string ProcessTarget { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public RivalProcessLot ProcessLot { get; set; }
}

public sealed record RivalProcessLot(int Month, int Units, double Cost);

public sealed record RivalFrontierStudy(string Company, string Wall, string Route, int PilotSigned, int PilotClosed,
    double PilotPaid, int? ValidationSigned = null, int? ValidationClosed = null, double ValidationPaid = 0);

public sealed record RivalFrontierAttempt(string Wall, string Route, bool Validation, int SignedMonth, int ClosedMonth,
    double Budget, double Paid, double EffectiveWork, double RequiredWork, double SignedDifficulty, bool Succeeded);

public sealed partial class IndustryRivalFirm
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public RivalFrontierStudy FrontierStudy { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<RivalFrontierAttempt> FrontierAttempts { get; set; }
}

public sealed partial class IndustryFrontierRace
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public RivalFrontierStudy FundedResearch { get; set; }
}

public partial class GameManager
{
    private const string RivalFrontierReceiptPrefix = "research/frontier/";

    private static string ProcessTechnology(IndustryHardwareBlueprint mask) => FormattableString.Invariant($"process.{mask.NodeNm}nm");

    private CompetitorGenerationQuote? QuoteRivalProcessTrial(IndustryRivalFirm firm, IndustryHardwareBlueprint design, double wallet)
    {
        if (!OwnRivalFab(firm)) return null;
        // Quote an exact physical mask using the same NRE and stepping rules as the ordinary proposal.
        // Start at the current mask and advance beyond the finest qualified node, including intermediate masks.
        int last = HardwareEngineeringBalance.DefaultMaskIndex(8);
        int next = last + 1;
        while (next > 0) {
            int nm = (int)HardwareEngineeringBalance.At("nodeNm", next - 1);
            if (WorldTechnology.IsAvailable(FormattableString.Invariant($"process.{nm}nm"))) break;
            next--;
        }
        if (next > last || next < design.MaskIndex) return null;
        int tier = 1;
        while (HardwareEngineeringBalance.DefaultMaskIndex(tier) < next) tier++;
        var mask = design with { Process = tier, IntermediateMaskIndex = next == HardwareEngineeringBalance.DefaultMaskIndex(tier) ? null : next };
        var trial = QuoteCompetitorMask(firm, mask);
        return !trial.Reused && trial.FitsWallet(wallet) ? trial with { ProcessTarget = ProcessTechnology(mask) } : null;
    }

    private void ConfirmRivalProcessTrial(IndustryRivalFirm firm, IndustryCompetitorProject order)
    {
        if (order.Legacy || !order.Target.StartsWith("process.", StringComparison.Ordinal)) return;
        var model = firm.Manufacturing?.Models.Find(p => p.Id == firm.ModelQuarter + 1);
        if (model?.MaskResearchProjectId is not {} id || Industry.IndependentResearch?.Projects.GetValueOrDefault(id) is not {} study ||
            study.SignedMonth != order.SignedMonth || study.CompanyId != RivalTechCompany(firm.Name) || study.CompletedMonth != GameMonth ||
            !PaidRivalMask(study) || order.Target != ProcessTechnology(model.Blueprint)) return;
        study.ProcessTarget = order.Target;
    }

    private static bool PaidRivalMask(IndependentResearchProject study) => study.Method == "custom_mask" &&
        study.TechId == "hardware_design" && study.Status == "completed" && study.CompletedMonth.HasValue &&
        study.Payments.Exists(p => p.Purpose == "nre" && p.Resource == "cash" && p.Charge > 0 && (p.BeforeRemainder.HasValue || p.After < p.Before));

    private void ReceiveRivalProcessLot(IndustryRivalFirm firm, IndustryHardwareProduct model)
    {
        var study = model.MaskResearchProjectId is {} id ? Industry.IndependentResearch?.Projects.GetValueOrDefault(id) : null;
        var lot = study?.ProcessTarget is {} target && study.ProcessLot == null && PaidRivalMask(study) &&
            study.CompanyId == RivalTechCompany(firm.Name) && target == ProcessTechnology(model.Blueprint)
            ? model.InTransit.Find(l => l.OwnLine && l.Units > 0 && l.Cost > 0 && l.DueMonth <= GameMonth && l.DueMonth > study.CompletedMonth)
            : null;
        int before = model.Inventory;
        var intake = IndustryHardwareFactory.Receive(model, GameMonth);
        if (intake.Units > 0) PostFoundryIntake(IndustryReplay.StudioKey(firm.Name), BankArea(firm.Name), model.Id, intake);
        if (lot == null || model.Inventory - before < lot.Units) return;
        WorldTechnology.Record(ProcessLotEvidence(study, GameMonth));
        study.ProcessLot = new(GameMonth, lot.Units, lot.Cost);
    }

    private static WorldTechEvidence ProcessLotEvidence(IndependentResearchProject study, int month) =>
        new(study.ProcessTarget, study.CompanyId, WorldTechEvidenceKind.Actual, "ai_research", month, study.EvidenceId + "/process-lot");

    private bool CloseRivalFrontierResearch(IndustryRivalFirm firm, IndustryCompetitorGovernance board, IndustryCompetitorProject order)
    {
        bool validation = board.WallPhase == 1;
        string selected = !validation && board.ParallelRoute.Length > 0 && order.SignedPilotRoute == board.ParallelRoute
            ? board.ParallelRoute : board.PilotRoute;
        string owner = RivalTechCompany(firm.Name);
        var pilot = firm.FrontierStudy;
        bool eligible = board.WallPhase is 0 or 1 && order.Move == "research" && order.FundFromNextMonth && !order.Legacy && order.Budget > 0 &&
            order.Spent >= order.Budget && order.PaidResearchCash >= order.Budget &&
            order.PaidResearchMonths > 0 && GameMonth >= order.Due && order.Target == board.PilotWall &&
            FrontierConfig.Routes.TryGetValue(selected, out var route) && route.Wall == order.Target &&
            (!validation || pilot != null && pilot.Company == owner && pilot.Route == selected && pilot.Wall == order.Target &&
                pilot.PilotClosed <= order.SignedMonth && pilot.ValidationClosed == null);
        if (eligible)
        {
            double work = order.FundByPortfolio ? order.PortfolioEffectiveInvestment : order.PaidResearchCash;
            if (!validation) work += order.Budget * PoachingResearchProgress(owner, selected);
            double requiredWork = order.Budget * IndustryFrontierResearch.FrontierWallDifficulty(WorldTechnology, order.Target, order.SignedMonth);
            double difficulty = SignedPaidFrontierDifficulty(selected, board.CompanyId, order.SignedMonth, validation);
            bool succeeded = IndustryPaidResearch.Qualifies(work, requiredWork, difficulty);
            var attempts = firm.FrontierAttempts ??= new();
            if (attempts.Exists(a => a.SignedMonth == order.SignedMonth)) return false;
            attempts.Add(new(order.Target, selected, validation, order.SignedMonth, GameMonth,
                order.Budget, order.PaidResearchCash, work, requiredWork, difficulty, succeeded));
            if (succeeded)
            {
                firm.FrontierStudy = validation
                    ? pilot with { ValidationSigned = order.SignedMonth, ValidationClosed = GameMonth, ValidationPaid = order.PaidResearchCash }
                    : new(owner, order.Target, selected, order.SignedMonth, GameMonth, order.PaidResearchCash);
                board.PilotRoute = selected;
                board.ParallelRoute = "";
                board.WallPhase = validation ? 2 : 1;
                if (validation) { firm.Stage = 1; firm.StageQuarter = RivalQuarter; }
                CreditRivalPaidResearch(firm.Name, ProjectResearchDomain(order), order.PaidResearchCash, work);
                return true;
            }
        }
        // A failed validation can be re-signed. The paid pilot and its route remain available.
        return false;
    }

    private bool CanSettleRivalFrontierStrike(IndustryRivalFirm firm, IndustryFrontierRace race) =>
        race.FundedResearch is { ValidationClosed: int closed } study && closed <= GameMonth &&
        study.Wall == race.Wall && study.Company == RivalTechCompany(firm.Name);

    private static void AttachRivalFrontierResearch(IndustryRivalFirm firm, IndustryFrontierRace race)
    {
        if (race.StrikeMonth >= 0 || race.Beaten || firm.FrontierStudy is not { ValidationClosed: not null } study ||
            race.Wall != study.Wall || race.Studio != firm.Name) return;
        race.FundedResearch = study;
        firm.FrontierStudy = null;
    }

    private static WorldTechEvidence[] RivalFrontierEvidence(RivalFrontierStudy study, int month)
    {
        string receipt = FormattableString.Invariant($"{RivalFrontierReceiptPrefix}{study.Company}/{study.PilotSigned}/{study.ValidationSigned}");
        return [new("frontier.wall." + study.Wall, study.Company, WorldTechEvidenceKind.Actual, "ai_research", month, receipt),
            new(study.Route, study.Company, WorldTechEvidenceKind.Actual, "ai_research", month, receipt)];
    }

    private void RecordRivalFrontierStrike(IndustryRivalFirm firm, IndustryFrontierRace race)
    {
        if (CanSettleRivalFrontierStrike(firm, race))
            RecordIndustryEvidence(WorldTechnology, RivalFrontierEvidence(race.FundedResearch, race.StrikeMonth));
    }

    private static void ValidateRivalResearch(IndustryCampaignData data, WorldTechState state, int month)
    {
        var evidence = state.ToSave().Evidence;
        var recorded = evidence.Where(row => row.EvidenceId.StartsWith(RivalFrontierReceiptPrefix, StringComparison.Ordinal) ||
            row.EvidenceId.StartsWith("research/", StringComparison.Ordinal) && row.EvidenceId.EndsWith("/discovery/process-lot", StringComparison.Ordinal)).ToHashSet();
        var masks = evidence.Where(row => row.TechId == "hardware_design" && row.Source == "ai_research" && row.Kind == WorldTechEvidenceKind.Actual).ToHashSet();
        void Require(WorldTechEvidence row) {
            if (!recorded.Remove(row)) throw new JsonException("Missing or conflicting rival research receipt");
        }
        if (data.IndependentResearch is {} book) foreach (var study in book.Projects.Values) {
            if (study.ProcessTarget == null && study.ProcessLot == null) continue;
            if (study.ProcessTarget == null || !study.ProcessTarget.StartsWith("process.", StringComparison.Ordinal) ||
                WorldTechCatalog.BuiltIn.Find(study.ProcessTarget)?.Domain != ProcessDomain || !PaidRivalMask(study) ||
                study.CompletedMonth > month || !masks.Contains(new(study.TechId, study.CompanyId, WorldTechEvidenceKind.Actual,
                    "ai_research", study.CompletedMonth, study.EvidenceId))) throw new JsonException("Invalid process research mask");
            if (study.ProcessLot is not {} lot) continue;
            if (lot.Month <= study.CompletedMonth || lot.Month > month || lot.Units <= 0 || !double.IsFinite(lot.Cost) || lot.Cost <= 0)
                throw new JsonException("Invalid process research lot");
            Require(ProcessLotEvidence(study, lot.Month));
        }
        bool ValidAttempt(string firm, RivalFrontierStudy study, bool validation, int signed, int closed, double paid)
        {
            var attempts = data.Rivals.Firms.Find(f => f.Name == firm)?.FrontierAttempts;
            // Legacy pilot and validation receipts remain valid. New receipts must link to their settled attempt.
            if (attempts is not { Count: > 0 } || attempts[0] is { } first && signed < first.SignedMonth) return true;
            return attempts.Any(a => a is { Succeeded: true } && a.SignedMonth == signed && a.ClosedMonth == closed &&
                a.Paid == paid && a.Wall == study.Wall && a.Route == study.Route && a.Validation == validation);
        }
        bool Valid(RivalFrontierStudy s, string firm) => s.Company == SavedRivalTechCompany(data, firm) &&
            s.Route != null && FrontierConfig.Routes.TryGetValue(s.Route, out var route) && route.Wall == s.Wall &&
            s.PilotSigned >= 0 && s.PilotClosed > s.PilotSigned && s.PilotClosed <= month &&
            double.IsFinite(s.PilotPaid) && s.PilotPaid > 0 && double.IsFinite(s.ValidationPaid) &&
            ValidAttempt(firm, s, false, s.PilotSigned, s.PilotClosed, s.PilotPaid) &&
            (s.ValidationSigned == null && s.ValidationClosed == null && s.ValidationPaid == 0 || s.ValidationPaid > 0 && s.ValidationSigned >= s.PilotClosed &&
                s.ValidationClosed > s.ValidationSigned && s.ValidationClosed <= month &&
                ValidAttempt(firm, s, true, s.ValidationSigned.Value, s.ValidationClosed.Value, s.ValidationPaid));
        foreach (var firm in data.Rivals.Firms)
        {
            if (firm.FrontierAttempts is {} attempts)
            {
                int lastSigned = -1;
                foreach (var attempt in attempts)
                {
                    if (attempt == null || attempt.SignedMonth <= lastSigned || attempt.ClosedMonth <= attempt.SignedMonth ||
                        attempt.ClosedMonth > month || attempt.Route == null || !FrontierConfig.Routes.TryGetValue(attempt.Route, out var spec) ||
                        attempt.Wall != spec.Wall || !double.IsFinite(attempt.Budget) || attempt.Budget <= 0 ||
                        !double.IsFinite(attempt.Paid) || attempt.Paid < attempt.Budget ||
                        !double.IsFinite(attempt.EffectiveWork) || attempt.EffectiveWork < 0 ||
                        !double.IsFinite(attempt.RequiredWork) || attempt.RequiredWork <= 0 ||
                        !double.IsFinite(attempt.SignedDifficulty) || attempt.SignedDifficulty <= 0 ||
                        attempt.Succeeded != IndustryPaidResearch.Qualifies(attempt.EffectiveWork, attempt.RequiredWork, attempt.SignedDifficulty))
                        throw new JsonException("Invalid rival research attempt");
                    lastSigned = attempt.SignedMonth;
                }
            }
            if (firm.FrontierStudy is {} study && !Valid(study, firm.Name)) throw new JsonException("Invalid rival frontier study");
            if (firm.Manufacturing == null) continue;
            foreach (var model in firm.Manufacturing.Models) {
                if (model.MaskResearchProjectId is not {} id || data.IndependentResearch?.Projects.GetValueOrDefault(id)?.ProcessTarget is not {} target) continue;
                if (target != ProcessTechnology(model.Blueprint)) throw new JsonException("Process study disagrees with its physical mask");
            }
        }
        foreach (var race in data.Frontiers.Races) {
            if (race.FundedResearch is not {} study) continue;
            if (!Valid(study, race.Studio) || study.Wall != race.Wall || study.ValidationClosed == null ||
                race.StrikeMonth >= 0 && study.ValidationClosed > race.StrikeMonth) throw new JsonException("Invalid funded frontier race");
            if (race.StrikeMonth >= 0) foreach (var row in RivalFrontierEvidence(study, race.StrikeMonth)) Require(row);
        }
        if (recorded.Count != 0) throw new JsonException("Rival research receipt without settled project");
    }
}
