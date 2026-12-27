using System;
using System.Collections.Generic;
using System.Linq;

public enum F24CooperationKind { CollectiveMigration, JointResearch }
public sealed record F24CooperationOffer(int PlayerIncident, int PartnerIncident, string Partner, F24CooperationKind Kind,
    string Alternative, decimal PlayerCost, decimal PartnerCost, int DueMonth);
public sealed record F24RegionalPreload(string Owner, string Hardware, PressureMarketKey Market, IndustryHardwarePreload Preload);

public partial class IndustryCampaignData
{
    public List<F24CooperationOffer> F24CooperationInvitations { get; set; } = new();
    public List<F24RegionalPreload> F24RegionalPreloads { get; set; } = new();
}

public partial class GameManager
{
    public IReadOnlyList<F24CooperationOffer> CareerPressureInvitations() => !HasIndustryCampaign ? [] :
        Industry.F24CooperationInvitations.Select(o => PreviewCareerPressureCooperation(o.PlayerIncident, o.Partner, o.Kind, o.Alternative))
            .Where(o => o != null).ToArray();

    private bool F24StillAffected(PressureEntry entry) => entry.Month <= GameMonth &&
        (GameMonth - entry.Month < 12 || !Pressure.GetEffects(entry.Product, entry.TargetId, GameMonth, entry.Market).CanLicense);

    private IEnumerable<F24RegionalPreload> F24MigrationTargets(PressureEntry entry, AIStudio studio, OsProduct alternative)
    {
        if (entry.Product.Kind != PressureProductKind.System || entry.Market.ProductClass != "system" ||
            alternative?.LatestVersion is not { } version || alternative.Id == entry.Product.ProductId || version.ReleasedMonth > GameMonth) yield break;
        string owner = studio == null ? PlayerTechCompany : RivalTechCompany(studio.Name);
        var firm = studio == null ? null : FindRivalFirm(studio.Name);
        var products = studio == null ? Hardware.Products : firm?.Manufacturing?.Models;
        if (products == null) yield break;
        var market = entry.Market;
        foreach (var model in products.Where(p => !p.Retired && !p.Runout && MarketForm(p.Blueprint.Form).ToString() == market.DeviceForm)) {
            string id = firm == null ? RivalHardwareId(model) : RivalRegionalModel(firm, model);
            var current = F24ShipmentPreload(owner, id, market, model.Blueprint.Preload);
            if (current?.SystemId != entry.Product.ProductId) continue;
            foreach (var channel in OsBuyerChannels(MarketBuyer.Manufacturer))
            {
                bool available = channel == OsDistributionChannel.Oem
                    ? PreviewOsOemAgreement(alternative.Id, version.Major, id, owner, market, model.Blueprint).Available
                    : CanDistributeOs(alternative.Id, version.Major, id, owner, channel, market, model.Blueprint);
                if (!available) continue;
                yield return new(owner, id, market, new(alternative.Id, version.Major, id, channel));
                break;
            }
        }
    }

    private bool F24MigrationLicenseAffordable(F24RegionalPreload target)
    {
        var preload = target.Preload;
        var quote = QuoteOsChannel(OsProjects.FindProduct(preload.SystemId), preload.MajorVersion, preload.HardwareTargetId,
            target.Owner, preload.Channel, target.Market, GameMonth, OsHardwareBlueprint(target.Hardware));
        if (quote == null || quote.UnitFee >= (double)decimal.MaxValue) return false;
        decimal fee = QuoteOsBatch(quote, target.Market, GameMonth, 1, quote.UnitFee, out _, out _);
        return F24AvailableCash(target.Owner, fee) >= fee;
    }

    private IndustryHardwarePreload F24ShipmentPreload(string owner, string model, PressureMarketKey market, IndustryHardwarePreload fallback) =>
        Industry.F24RegionalPreloads.FindLast(p => p.Owner == owner && p.Hardware == model && p.Market == market)?.Preload ?? fallback;

    private static bool F24JointResearchDomain(PressureProductKind kind, string domain) => kind switch {
        PressureProductKind.System => domain is PortfolioOs or PortfolioTools or "software_engineering_methods",
        PressureProductKind.Language or PressureProductKind.Engine => domain is PortfolioTools or "software_engineering_methods",
        _ => false
    };

    public F24CooperationOffer PreviewCareerPressureCooperation(int playerIncident, string partner, F24CooperationKind kind, string alternative)
    {
        if (!HasIndustryCampaign || _gameOver || ModDecisionReadOnly || GlobalSettings.AiDecisionDifficulty < GlobalSettings.Difficulty.Challenging ||
            PressureStudio(partner) is not { IsOperating: true } studio || ControlsCorporateStudio(studio) || string.IsNullOrEmpty(alternative)) return null;
        var entry = Pressure.Entries.Find(e => e.Id == playerIncident && PlayerPressureId(e.TargetId));
        if (entry?.Market == null || !F24StillAffected(entry)) return null;
        var partnerEntry = Pressure.Entries.LastOrDefault(e => e.Product == entry.Product && e.Market == entry.Market &&
            PressureStudio(e.TargetId) == studio && F24StillAffected(e));
        if (partnerEntry == null) return null;
        string id = CompetitorAI.IndustryStudioId(studio);
        if (kind == F24CooperationKind.CollectiveMigration) {
            var system = OsProjects.FindProduct(alternative);
            var playerTargets = F24MigrationTargets(entry, null, system).ToArray();
            var partnerTargets = F24MigrationTargets(partnerEntry, studio, system).ToArray();
            if (playerTargets.Length == 0 || partnerTargets.Length == 0 ||
                !playerTargets.Concat(partnerTargets).All(F24MigrationLicenseAffordable)) return null;
            return new(entry.Id, partnerEntry.Id, id, kind, alternative, 0, 0, GameMonth);
        }
        if (kind != F24CooperationKind.JointResearch || !F24JointResearchDomain(entry.Product.Kind, WorldTechCatalog.BuiltIn.Find(alternative)?.Domain) ||
            AvailableDirectedJointResearch(studio, alternative) is not { } research) return null;
        return new(entry.Id, partnerEntry.Id, id, kind, alternative, (decimal)research.PlayerCost, (decimal)research.PartnerCost, research.Due);
    }

    public bool TryCareerPressureCooperation(int playerIncident, string partner, F24CooperationKind kind, string alternative)
    {
        if (_closingMonth || PreviewCareerPressureCooperation(playerIncident, partner, kind, alternative) is not { } quote) return false;
        var studio = PressureStudio(quote.Partner);
        if (kind == F24CooperationKind.JointResearch) {
            if (!ProposeDirectedJointResearch(studio, alternative, GameMonth)) return false;
        } else {
            var system = OsProjects.FindProduct(alternative);
            var targets = F24MigrationTargets(Pressure.Entries.Find(e => e.Id == playerIncident), null, system)
                .Concat(F24MigrationTargets(Pressure.Entries.Find(e => e.Id == quote.PartnerIncident), studio, system)).ToArray();
            foreach (var target in targets.Where(target => target.Preload.Channel == OsDistributionChannel.Oem))
                if (!SignOsOemAgreement(target.Preload.SystemId, target.Preload.MajorVersion, target.Preload.HardwareTargetId,
                        target.Owner, target.Market, OsHardwareBlueprint(target.Hardware))) return false;
            foreach (var target in targets) {
                Industry.F24RegionalPreloads.RemoveAll(p => p.Owner == target.Owner && p.Hardware == target.Hardware && p.Market == target.Market);
                Industry.F24RegionalPreloads.Add(target);
            }
        }
        Industry.F24CooperationInvitations.RemoveAll(o => o.PlayerIncident == playerIncident && o.Partner == quote.Partner && o.Kind == kind);
        return true;
    }

    private void PlanF24PressureInvitations()
    {
        Industry.F24CooperationInvitations.Clear();
        if ((int)GlobalSettings.AiDecisionDifficulty < 4) return;
        var entries = Pressure.Entries.Where(e => e.Market != null && F24StillAffected(e)).ToArray();
        foreach (var entry in entries.Where(e => PlayerPressureId(e.TargetId))) {
            foreach (var partner in entries.Where(e => e.Product == entry.Product && e.Market == entry.Market && !PlayerPressureId(e.TargetId)).Select(e => e.TargetId).Distinct()) {
                if (PressureStudio(partner) is not { IsOperating: true } studio) continue;
                var migration = OsProjects.Products.OrderBy(p => p.Id, StringComparer.Ordinal)
                    .Select(os => PreviewCareerPressureCooperation(entry.Id, partner, F24CooperationKind.CollectiveMigration, os.Id)).FirstOrDefault(o => o != null);
                if (migration != null) Industry.F24CooperationInvitations.Add(migration);
                var research = DirectedJointTargets(studio).Where(tech => F24JointResearchDomain(entry.Product.Kind, WorldTechCatalog.BuiltIn.Find(tech)?.Domain))
                    .Select(tech => PreviewCareerPressureCooperation(entry.Id, partner, F24CooperationKind.JointResearch, tech)).FirstOrDefault(o => o != null);
                if (research != null) Industry.F24CooperationInvitations.Add(research);
            }
        }
    }
}
