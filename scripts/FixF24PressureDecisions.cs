using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

public sealed record F24PressurePreview(PressureBlock Block, string Reason, int Points, int RemainingPoints, int EffectiveMonth);
public sealed record F24RegulatoryAction(bool Available, string Reason, decimal Cost, int DueMonth);
public sealed record F24AnnouncedPressure(PressureProduct Product, PressureTarget Target, PressureMeasure Measure,
    PressureMarketKey Market, int AnnouncedMonth, int EffectiveMonth);

public partial class IndustryCampaignData
{
    public int F24RegulationMonth { get; set; } = -1;
    public List<F24AnnouncedPressure> F24Announcements { get; set; } = new();
    public bool F24JoinAiComplaints { get; set; }
}

public partial class GameManager
{
    private PressureProduct CareerPressureProduct(PressureProductKind kind, string id) => kind switch {
        PressureProductKind.Engine when int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out int index) &&
            index < Engines.Count && Engines[index] is { IsDeveloping: false, IsDeprecated: false, Generation: > 0 } engine =>
            new(PlayerTechCompany, kind, id, engine.BizModel == EngineBizModel.OpenSource),
        PressureProductKind.System when OsProjects.FindProduct(id) is { LatestVersion: not null } os => OsPressureProduct(os),
        PressureProductKind.Language when TechAvailability.GetLanguagePublisher(id) is { } publisher && TechAvailability.IsLanguageAvailable(id) =>
            B06LanguagePressureProduct(id, publisher),
        PressureProductKind.Hardware when PublishedChip(id) is { } chip => ChipPressureProduct(chip),
        PressureProductKind.Hardware when Hardware.Products.Any(p => p.ShippedUnits > 0 && !p.Retired && RivalHardwareId(p) == id) =>
            new(PlayerTechCompany, kind, id),
        _ => null
    };

    private bool CurrentlyUsesPressureProduct(PressureProduct product, string target)
    {
        var studio = PressureStudio(target);
        bool player = PlayerPressureId(target);
        string researchOwner = player ? PlayerTechCompany : studio == null ? null : CompetitorAI.IndustryStudioId(studio);
        if (researchOwner == null) return false;
        bool UsesSoftware(SoftwareProject plan) => plan?.ProductLine is { } line && (product.Kind == PressureProductKind.Language
            ? line.LanguageId == product.ProductId : line.Targets.Any(t => t.SystemId == product.ProductId));
        return product.Kind switch {
            PressureProductKind.Engine => studio?.License?.EngineSlot.ToString(CultureInfo.InvariantCulture) == product.ProductId,
            PressureProductKind.Hardware => HardwareDevelopment.Orders.Any(o => PressureLegalId(o.BuyerId) == PressureLegalId(target) && o.ChipId == product.ProductId) ||
                (studio != null && studio.Releases.Any(release => release.Distribution?.Model is { ProductId: > 0 } model &&
                    Hardware.Products.Any(p => p.Id == model.ProductId && RivalHardwareId(p) == product.ProductId))),
            _ => product.Kind == PressureProductKind.Language && F11Commerce.Licenses.Any(receipt =>
                    receipt.Buyer == researchOwner && receipt.Language == product.ProductId && receipt.Seller == product.OwnerId &&
                    receipt.Expires > GameMonth) ||
                (player ? UsesSoftware(_software.Current) || _devMgr.Projects.Any(p => !p.IsReleased && p.WizardPlan is { } plan &&
                    (product.Kind == PressureProductKind.Language ? plan.LanguageId == product.ProductId : plan.SystemIds.Contains(product.ProductId)))
                : _rivalProductResearch.Active.Any(p => p.CompanyId == researchOwner && UsesSoftware(p.Software))) ||
                product.Kind == PressureProductKind.System && HardwareDevelopment.HardwareSystemSales.Any(s => s.Month >= GameMonth - 12 &&
                    s.SystemId == product.ProductId && s.HardwareOwner != null && PressureLegalId(s.HardwareOwner) == PressureLegalId(target))
        };
    }

    private (double Points, int Months, int? Started) PressureDisplacement(string owner, string target, PressureMarketKey market)
    {
        if (market == null) return default;
        var rows = Pressure.MarketMonths.Where(m => m.Snapshot.Market == market).ToLookup(m => m.Month);
        double Share(int month, string id) => rows[month].FirstOrDefault(r => r.Snapshot.OwnerId == id)?.Snapshot.Share ?? 0;
        int months = 0;
        while (rows.Contains(GameMonth - months) && rows.Contains(GameMonth - months - 1) &&
            Share(GameMonth - months, owner) > Share(GameMonth - months - 1, owner) &&
            Share(GameMonth - months, target) < Share(GameMonth - months - 1, target)) months++;
        if (months == 0) return default;
        double points = 100 * Math.Min(Share(GameMonth - months, target) - Share(GameMonth, target),
            Share(GameMonth, owner) - Share(GameMonth - months, owner));
        return (points, months, GameMonth - months + 1);
    }

    private PressureTarget CareerPressureTarget(PressureProduct product, string id, PressureMarketKey market) =>
        new(id, CurrentlyUsesPressureProduct(product, id), PressureDisplacement(product.OwnerId, id, market).Points > 0);

    public F24PressurePreview PreviewCareerPressure(PressureProductKind kind, string productId, string companyId,
        PressureMeasure measure, PressureMarketKey market, bool announce = false)
    {
        var product = HasIndustryCampaign && !ModDecisionReadOnly ? CareerPressureProduct(kind, productId) : null;
        string id = product == null || string.IsNullOrWhiteSpace(companyId) ? null : PressureProductOwner(companyId, kind);
        int level = (int)GlobalSettings.GameDifficulty;
        int month = GameMonth + (announce ? 1 : 0);
        if (product == null || !PlayerPressureId(product.OwnerId) || market == null || PressureStudio(id) == null)
            return new(PressureBlock.Invalid, Loc.Tr("world_economy.pressure.Invalid"), 0, 0, month);
        if (product.Kind == PressureProductKind.System && F24OsOemOwner(productId, market) != null)
            return new(PressureBlock.Remedy, Loc.Tr("world_economy.pressure.Remedy"), 0, 0, month);
        var target = CareerPressureTarget(product, id, market);
        var block = announce && Industry.F24Announcements.Any(a => a.Product == product && a.Target.CompanyId == id && a.Measure.Action == measure?.Action)
            ? PressureBlock.Limit : Pressure.Check(product, target, measure, month, level, market);
        return new(block, block == PressureBlock.None ? "" : Loc.Tr("world_economy.pressure." + block),
            block == PressureBlock.None ? Pressure.QuotePoints(product, target.CompanyId, measure, month, market) : 0,
            Pressure.RemainingPoints(product.OwnerId, id, month, level), month);
    }

    public bool TryCareerPressure(PressureProductKind kind, string productId, string companyId, PressureMeasure measure,
        PressureMarketKey market, bool announce = false)
    {
        var quote = PreviewCareerPressure(kind, productId, companyId, measure, market, announce);
        if (quote.Block != PressureBlock.None) return false;
        var product = CareerPressureProduct(kind, productId);
        var target = CareerPressureTarget(product, PressureProductOwner(companyId, kind), market);
        if (!announce) return ApplyPlatformPressure(product, target, measure, market) == PressureBlock.None;
        return AnnounceCareerPressure(product, target, measure, market);
    }

    private bool AnnounceCareerPressure(PressureProduct product, PressureTarget target, PressureMeasure measure, PressureMarketKey market)
    {
        if (Industry.F24Announcements.Any(a => a.Product == product && a.Target.CompanyId == target.CompanyId && a.Measure.Action == measure.Action)) return false;
        var order = new F24AnnouncedPressure(product, target, measure, market, GameMonth, GameMonth + 1);
        Industry.F24Announcements.Add(order);
        ReactToAnnouncedPressure(order);
        return true;
    }

    public F24RegulatoryAction PreviewCareerPressureComplaint(string companyId, PressureMarketKey market, IEnumerable<string> partners = null)
    {
        if (!HasIndustryCampaign || ModDecisionReadOnly || market == null || string.IsNullOrWhiteSpace(companyId))
            return new(false, Loc.Tr("world_economy.pressure.Invalid"), 0, GameMonth);
        string holder = PressureProductOwner(companyId, market.ProductClass is "hardware" or "chip" ? PressureProductKind.Hardware : PressureProductKind.System);
        var ids = partners?.Distinct(StringComparer.Ordinal).ToArray();
        var filers = CareerPressureFilers(market, ids);
        bool eligible = HasIndustryCampaign && !ModDecisionReadOnly && UsesUnifiedPressureAntitrust && IndustryEndlessRuleEnabled("antitrust") &&
            (ids == null || filers.Length == ids.Length + 1) &&
            Pressure.CanFileComplaint(GameMonth, IndustryYear, (int)GlobalSettings.GameDifficulty, holder, market, filers, F24ObservedMarketMonth);
        return new(eligible, eligible ? "" : Loc.Tr("world_economy.pressure.Invalid"), 0, GameMonth);
    }

    private int F24ObservedMarketMonth => Math.Max(0, Industry.F24RegulationMonth);

    public bool SetAutomaticParticipationInPressureComplaints(bool enabled)
    {
        if (!HasIndustryCampaign || ModDecisionReadOnly) return false;
        Industry.F24JoinAiComplaints = enabled;
        return true;
    }

    private PressureCompany[] CareerPressureFilers(PressureMarketKey market, IEnumerable<string> partners)
    {
        var chosen = (partners ?? Array.Empty<string>()).Select(PressureLegalId).ToHashSet(StringComparer.Ordinal);
        return CareerPressureCompanies(market).Where(c => c.IsPlayer || chosen.Contains(PressureLegalId(c.Id)) &&
            GlobalSettings.AiDecisionDifficulty >= GlobalSettings.Difficulty.Challenging).ToArray();
    }

    public bool TryCareerPressureComplaint(string companyId, PressureMarketKey market, IEnumerable<string> partners = null)
    {
        var ids = partners?.ToArray();
        if (!PreviewCareerPressureComplaint(companyId, market, ids).Available) return false;
        var holder = PressureProductOwner(companyId, market.ProductClass is "hardware" or "chip" ? PressureProductKind.Hardware : PressureProductKind.System);
        return FilePlatformPressureComplaint(holder, market, CareerPressureFilers(market, ids));
    }

    private IEnumerable<AiTacticCandidate> PressureResponseOptions(PressureEntry entry)
    {
        if (PressureStudio(entry.TargetId) is not { } studio || !CurrentlyUsesPressureProduct(entry.Product, entry.TargetId)) yield break;
        if (entry.Product.Kind == PressureProductKind.Engine && studio.License != null) {
            yield return new("engine-migration", AiTacticAction.SwitchPlatform, 1);
            yield return new("engine-migration", AiTacticAction.UseExistingAlternative, 1);
        }
        if (entry.Product.Kind is PressureProductKind.System or PressureProductKind.Language && CanStartPressureResearch(studio, entry.Product.Kind))
            yield return new("replacement", AiTacticAction.StartReplacementResearch, 1);
    }

    private bool CanStartPressureResearch(AIStudio studio, PressureProductKind kind) => ReplacementPressureResearch(studio, kind) != null;

    private RivalResearchOption ReplacementPressureResearch(AIStudio studio, PressureProductKind kind)
    {
        string owner = CompetitorAI.IndustryStudioId(studio);
        var active = _rivalProductResearch.Active.Where(p => p.CompanyId == owner).ToArray();
        var line = kind == PressureProductKind.Language ? AiResearchLine.Language : AiResearchLine.OperatingSystem;
        decimal budget = Math.Max(0, RivalResearchAvailableCash(studio) - active.Sum(p => RemainingRivalResearchBudget(studio, p)));
        return BuildRivalResearchOptions(studio, owner, IndustryYear, active, budget,
            FixF23ResearchSignals(studio, (int)GlobalSettings.AiDecisionDifficulty))
            .FirstOrDefault(option => option.Candidate.Line == line && option.Budget <= budget);
    }

    private bool ExecutePressureResponse(PressureEntry entry, AiTacticCandidate action)
    {
        if (PressureStudio(entry.TargetId) is not { } studio) return false;
        if (action.Action == AiTacticAction.StartReplacementResearch) {
            var option = ReplacementPressureResearch(studio, entry.Product.Kind);
            var project = option?.Start();
            if (project == null) return false;
            _rivalProductResearch.Active.Add(project);
            RegisterRivalFundingProject(studio, project);
            return true;
        }
        if (entry.Product.Kind != PressureProductKind.Engine || studio.License is not { } license ||
            Industry.RuntimeEngineSwitches.Any(o => o.Company == studio.Name)) return false;
        int id = CompetitorCompanyId(studio.Name);
        if (id <= 0) return false;
        Industry.RuntimeEngineSwitches.Add(new(id, studio.Name, GameMonth + 1, license.EngineSlot, license.Model, license.Fee, license.Royalty));
        Industry.RuntimeEngineSwitches.Sort((a, b) => a.CompanyId.CompareTo(b.CompanyId));
        return true;
    }

    private void ReactToAnnouncedPressure(F24AnnouncedPressure order)
    {
        if (PressureStudio(order.Target.CompanyId) == null) return;
        var incident = new PressureEntry(0, order.AnnouncedMonth, IndustryYear, order.Product, order.Target.CompanyId, 0, false, order.Market);
        var context = new AiTacticalContext((int)GlobalSettings.AiDecisionDifficulty, GameMonth, MarketRivals.Seed,
            incident.TargetId, AiCompanyPersonality.Platform);
        var threat = new AiThreat(AiThreatKind.Pressure, order.Product.OwnerId, order.EffectiveMonth, true, 0, 0, null, 0, true) {
            Id = order.Product.ProductId, PressureNoticeMonth = order.AnnouncedMonth
        };
        foreach (var action in PressureState.PlanAnnouncedPressure(context, threat, PressureResponseOptions(incident)))
            ExecutePressureResponse(incident, action);
    }

    private void RunCareerPressureDecisions(PressureMarketSnapshot[] markets)
    {
        int level = (int)GlobalSettings.AiDecisionDifficulty;
        var observations = Pressure.Entries.Where(e => e.Market != null && e.Month <= GameMonth)
            .DistinctBy(e => (e.Product, e.TargetId, e.Market)).Select(e => {
                var loss = PressureDisplacement(e.Product.OwnerId, e.TargetId, e.Market);
                return new PressureObservation(e.TargetId, e.Product, loss.Points, loss.Months, false, loss.Started,
                    PlayerPressureId(e.TargetId), Market: e.Market);
            }).ToArray();
        RunPressureResponses(MarketRivals.Seed, observations, (entry, _) => PressureResponseOptions(entry),
            response => ExecutePressureResponse(response.Incident, response.Action));
        foreach (var order in Industry.F24Announcements.Where(a => a.EffectiveMonth <= GameMonth).ToArray()) {
            Industry.F24Announcements.Remove(order);
            var product = CareerPressureProduct(order.Product.Kind, order.Product.ProductId);
            if (product == null || product.OwnerId != order.Product.OwnerId ||
                product.Kind == PressureProductKind.System && F24OsOemOwner(product.ProductId, order.Market) != null) continue;
            var target = CareerPressureTarget(product, order.Target.CompanyId, order.Market);
            if (PlayerPressureId(product.OwnerId)) ApplyPlatformPressure(product, target, order.Measure, order.Market);
            else Pressure.Apply(product, target, order.Measure, GameMonth, IndustryYear, level, order.Market);
        }
        if (level <= 1) return;
        foreach (var market in markets.Where(m => m.Share > 0)) {
            ApplyShareDisplacementResponses(market, markets, level);
            if (level < 3 || PlayerPressureId(market.OwnerId) || market.Market.ProductClass != "system") continue;
            var product = OsProjects.Products.Where(p => p.CompanyId == market.OwnerId && p.LatestVersion != null)
                .Select(OsPressureProduct).FirstOrDefault(p => !p.OpenSource && CurrentlyUsesPressureProduct(p, PlayerTechCompany));
            if (product == null) continue;
            var target = CareerPressureTarget(product, PlayerTechCompany, market.Market);
            if (!target.UsesProduct || !Pressure.AvailableMeasures(product, target, GameMonth, level, market.Market).Any(m => m.Action == PressureAction.Refuse)) continue;
            AnnounceCareerPressure(product, target, new(PressureAction.Refuse), market.Market);
        }
    }

    private void ApplyShareDisplacementResponses(PressureMarketSnapshot leader, PressureMarketSnapshot[] markets, int level)
    {
        foreach (var rival in markets.Where(m => m.Market == leader.Market && m.OwnerId != leader.OwnerId)) {
            var loss = PressureDisplacement(leader.OwnerId, rival.OwnerId, leader.Market);
            if (loss.Started == null || PressureStudio(rival.OwnerId) is not { } studio) continue;
            var scope = leader.Market;
            var threat = new AiThreat(AiThreatKind.ShareDisplacement, leader.OwnerId, loss.Started.Value,
                false, loss.Points, loss.Months, loss.Started, loss.Months) { Id = $"{scope}/{loss.Started}" };
            var context = new AiTacticalContext(level, GameMonth, MarketRivals.Seed, rival.OwnerId, AiCompanyPersonality.Platform);
            var product = new PressureProduct(leader.OwnerId, scope.ProductClass == "language" ? PressureProductKind.Language : PressureProductKind.System, "");
            var options = new List<AiTacticCandidate>();
            var firm = scope.ProductClass == "hardware" ? FindRivalFirm(studio.Name) : null;
            if (firm != null && IndependentRival(firm) && RivalQuarter - firm.LastCounter >= 4 && RivalReducedPrice(firm, "discount") < firm.Price)
                options.Add(new("discount", AiTacticAction.Discount, 1));
            if (scope.ProductClass is "language" or "system" && CanStartPressureResearch(studio, product.Kind))
                options.Add(new("replacement", AiTacticAction.StartReplacementResearch, 1));
            foreach (var action in IndustryAiBrain.ChooseTactics(context, threat, options))
                if (action.Action == AiTacticAction.Discount && firm != null) ResolveRivalMove(firm, "discount", RivalQuarter);
                else ExecutePressureResponse(new(0, GameMonth, IndustryYear, product, rival.OwnerId, 0, false), action);
        }
    }
}
