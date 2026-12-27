using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

public enum OriginalProductAgreement { CoProduction, PlatformCommission, LicensedSequel, LicensedPort }

public sealed record OriginalProductContinuation(string Producer, string Contractor, string Publisher, int Month);

public sealed partial record OriginalProductOrder(string Sponsor, string Developer, string Publisher, string Title, GameGenre Genre,
    GameTheme Theme, OriginalProductAgreement Agreement, IndustryStudioPlatform Platform, int Signed, int TargetMonth,
    double SponsorCost, double DeveloperCost, double SponsorRevenueShare, double SponsorWork, double DeveloperWork,
    int ExclusiveMonths, int Milestones = 0, double SponsorProgress = 0, double DeveloperProgress = 0,
    int? Closed = null, long WorkSerial = 0, int? LastWorkMonth = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public OriginalProductContinuation Continuation { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string AssignedOwner { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string SourceId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string CoLicensor { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double CoLicenseShare { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IndustryStudioPlatform PortTarget { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string ReleasedWorkId { get; init; }

    public string RightsOwner => AssignedOwner ?? Sponsor;
    public string CoOwner => AssignedOwner == null && Agreement == OriginalProductAgreement.CoProduction ? Developer : null;
    internal string Producer => Continuation?.Producer ?? Sponsor;
    internal string Contractor => Continuation?.Contractor ?? Developer;
    internal string ReleasePublisher => Continuation?.Publisher ?? Publisher;
    internal long Deadline(int grace) => Math.Max(TargetMonth, Continuation?.Month ?? TargetMonth) + (long)grace;
    public bool Delivered => WorkSerial > 0;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? PendingWorkSerial { get; init; }
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal GameTradeInventory EcoLaunchMedia { get; init; }
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal string EcoMediaPublisher { get; init; }
    public string Id => FormattableString.Invariant($"original/{Signed}/{Uri.EscapeDataString(Sponsor)}/{Uri.EscapeDataString(Developer)}/{Uri.EscapeDataString(Title)}");
}

public partial class IndustryCampaignData
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<OriginalProductOrder> OriginalProductOrders { get; set; }
}

public partial class CompetitorAI
{
    internal static long ReserveOriginalWorkSerial(AIStudio studio) => ReserveWorkSerial(studio);

    internal AIStudio.AIGameRelease OriginalMediaProduct(AIStudio studio, OriginalProductOrder order, int month) =>
        new AIStudio.AIGameRelease {
            TradeBeforeRelease = order.EcoMediaPublisher == studio.Name ? order.EcoLaunchMedia : null,
            Name = order.Title, Genre = order.Genre, Theme = order.Theme, WorkSerial = order.PendingWorkSerial.Value, EngineSlot = -1,
            Score = _gm.OriginalPortSourceScore(order) ?? (float)Math.Clamp(studio.Reputation * .5 + 45, 20, 95),
            ProductionCost = order.SponsorCost + order.DeveloperCost,
            Distribution = order.Platform != null ? new(order.Platform, true, 0, Until: checked(month + order.ExclusiveMonths - 1)) :
                order.PortTarget != null ? new(order.PortTarget, true, 0) : null
        };

    internal void ReleaseContractOriginal(AIStudio studio, OriginalProductOrder order, int month, Func<bool> acceptDelivery)
    {
        var game = OriginalMediaProduct(studio, order, month);
        _gm.SignRivalSoftwareImplementation(studio, ref game);
        ShipScheduledGame((studio, game, 0), month, acceptDelivery: acceptDelivery);
    }
}

public partial class GameManager
{
    private bool OriginalPartyEligible(string name) => name == RivalPlayer || CanOfferRivalTechnology(RivalStudio(name));
    private double OriginalPartyCash(string name) => name == RivalPlayer ? GovernanceCash :
        RivalStudio(name) is {} studio ? CompetitorInvestmentCash(studio) : 0;

    internal IndustryStudioPlatform[] ListCommissionPlatforms(string company)
    {
        if (!HasIndustryCampaign || !OriginalPartyEligible(company)) return [];
        var targets = company == RivalPlayer ? DesignTargets.Where(p => !p.Retired && !IndustryCommercialEdition(p.Blueprint)).Select(SignOwnTarget) :
            RivalTargets().Where(t => t.Maker == company);
        return targets.Where(t => IndustryHardwareDesign.IsPlatform(t.Specification.Form) &&
            (t.Own ? !IndustryRivalAccessOrder : !DipOpenAccess(t.Maker))).Select(QuoteOriginalPlatform).ToArray();
    }

    private IndustryStudioPlatform QuoteOriginalPlatform(IndustryPlatformTarget target) => new(target.ProductId, target.Maker,
        target.ModelQuarter, target.Name, target.Sdk, IndustryTech.PortingCostFor(target.Sdk), Math.Max(1, target.ComputeLimit),
        target.Own && CommerceOperating("store") && IndustryCommerceModel.Compatible(Distribution.Platform, target.Platform) ? Distribution.Fee / 100d : .20,
        1, InstalledPlayers(target, GameMonth));

    internal (OriginalProductOrder Order, string Reason) PreviewOriginalProduct(string sponsor, string developer, string title,
        GameGenre genre, GameTheme theme, OriginalProductAgreement agreement, IndustryStudioPlatform platform = null)
    {
        if (!HasIndustryCampaign || _gameOver || ModDecisionReadOnly || sponsor == developer || string.IsNullOrWhiteSpace(title) ||
            !Enum.IsDefined(agreement) || !Enum.IsDefined(genre) || !Enum.IsDefined(theme) ||
            !OriginalPartyEligible(sponsor) || !OriginalPartyEligible(developer)) return (null, Loc.Tr("fix.f16.unavailable"));
        title = GameTitles.LimitName(title.Trim());
        string publisher = developer == RivalPlayer ? sponsor : developer;
        if (publisher == RivalPlayer || !PopulationPublishesGames(publisher) ||
            (Industry.OriginalProductOrders ?? []).Any(r => r.ReleasePublisher == publisher && r.Title == title && (r.Closed == null || r.Delivered || r.Signed == GameMonth)) ||
            !OriginalPublisherHasTitleSlot(publisher, title))
            return (null, Loc.Tr("fix.f16.unavailable"));
        bool commission = agreement == OriginalProductAgreement.PlatformCommission;
        if (commission ? platform == null || !ListCommissionPlatforms(sponsor).Contains(platform) : platform != null)
            return (null, Loc.Tr("fix.f16.unavailable"));
        var rules = F16Development.Value;
        var (sponsorWork, developerWork, total, share, sponsorCost) = OriginalTerms(commission);
        int due = checked(GameMonth + FixF16Rules.ProjectMonths(developerWork, rules.ProductTeam));
        var order = new OriginalProductOrder(sponsor, developer, publisher, title, genre, theme, agreement, platform, GameMonth, due,
            sponsorCost, total - sponsorCost, share, sponsorWork, developerWork, commission ? rules.ExclusiveMonths : 0);
        if (!OriginalCapacityAvailable(order.Sponsor, order.SponsorWork) || !OriginalCapacityAvailable(order.Developer, order.DeveloperWork))
            return (order, Loc.Tr("fix.f16.no_capacity"));
        return (order, OriginalPartyCash(sponsor) >= order.SponsorCost && OriginalPartyCash(developer) >= order.DeveloperCost
            ? null : Loc.Tr("fix.f16.insufficient_cash"));
    }

    internal bool StartOriginalProduct(OriginalProductOrder signed)
    {
        if (signed == null || signed.Signed != GameMonth) return false;
        var (order, reason) = PreviewOriginalProduct(signed.Sponsor, signed.Developer, signed.Title, signed.Genre, signed.Theme,
            signed.Agreement, signed.Platform);
        if (reason != null || order != signed) return false;
        (Industry.OriginalProductOrders ??= []).Add(order);
        return true;
    }

    internal (double SunkCost, double ReleasedCommitment, string Reason) PreviewOriginalCancellation(string who, string id)
    {
        if (!HasIndustryCampaign || _gameOver || ModDecisionReadOnly) return (0, 0, Loc.Tr("fix.f16.unavailable"));
        var order = (Industry.OriginalProductOrders ?? []).Find(r => r.Id == id && r.Closed == null);
        if (order == null ||
            who != order.Producer && who != order.Contractor) return (0, 0, Loc.Tr("fix.f16.unavailable"));
        double cost = who == order.Producer ? order.SponsorCost : order.DeveloperCost;
        double paid = Math.Floor(cost * order.Milestones / 3);
        return (paid, cost - paid, null);
    }

    internal bool CancelOriginalProduct(string who, string id, int quoteMonth)
    {
        if (_closingMonth || quoteMonth != GameMonth || PreviewOriginalCancellation(who, id).Reason != null) return false;
        var orders = Industry.OriginalProductOrders;
        int index = orders.FindIndex(r => r.Id == id && r.Closed == null);
        orders[index] = orders[index] with { Closed = GameMonth };
        return true;
    }

    private double ReservedOriginalProductStaff(string who) => (Industry.OriginalProductOrders ?? []).Count(r => r.Closed == null &&
        (r.Producer == who && r.SponsorProgress < r.SponsorWork || r.Contractor == who && r.DeveloperProgress < r.DeveloperWork)) * F16Development.Value.ProductTeam;

    private bool OriginalCapacityAvailable(string who, double work) => work <= 0 ||
        CollaborationCapacity(PatentParty(who)) - ReservedResearchCollaboration(PatentParty(who)) - ReservedOriginalProductStaff(who) >= F16Development.Value.ProductTeam;

    private double OriginalMonthlyWork(OriginalProductOrder order, string who, List<OriginalProductOrder> orders)
    {
        int prior = orders.TakeWhile(r => r.Id != order.Id).Count(r => r.Closed == null &&
            (r.Producer == who && r.SponsorProgress < r.SponsorWork || r.Contractor == who && r.DeveloperProgress < r.DeveloperWork));
        string company = PatentParty(who);
        return Math.Clamp(CollaborationCapacity(company) - ReservedResearchCollaboration(company) - prior * F16Development.Value.ProductTeam,
            0, F16Development.Value.ProductTeam);
    }

    private bool PayOriginalMilestone(OriginalProductOrder order, int milestone)
    {
        double sponsor = StageAmount(order.SponsorCost, milestone);
        double developer = StageAmount(order.DeveloperCost, milestone);
        if (OriginalPartyCash(order.Producer) < sponsor || OriginalPartyCash(order.Contractor) < developer) return false;
        if (sponsor > 0 && !DipExpense(order.Producer, (float)sponsor, "project_development", order.Id)) return false;
        if (developer > 0 && !DipExpense(order.Contractor, (float)developer, "project_development", order.Id))
            throw new InvalidOperationException("Original product milestone failed after signing both payments.");
        if (sponsor > 0 && order.Agreement != OriginalProductAgreement.CoProduction)
            DipIncome(order.Contractor, (float)sponsor, "publishing_royalty", order.Id);
        return true;
    }

    private static double StageAmount(double total, int next) => Math.Floor(total * next / 3) - Math.Floor(total * (next - 1) / 3);

    private void SettleOriginalProducts()
    {
        Industry.OriginalDispositionConsents?.RemoveAll(c => c.Quote.Month != GameMonth);
        if (Industry.OriginalProductOrders is not {} orders) return;
        for (int i = 0; i < orders.Count; i++) {
            var r = orders[i];
            if (r.Closed.HasValue || r.Signed >= GameMonth || r.LastWorkMonth >= GameMonth) continue;
            if (GameMonth > r.Deadline(F16Development.Value.GraceMonths)) {
                orders[i] = r with { Closed = GameMonth };
                continue;
            }
            if (!OriginalProductionEligible(r) || GameMonth >= r.TargetMonth) {
                TryAiOriginalTakeover(r);
                r = orders[i];
                if (!OriginalProductionEligible(r)) continue;
            }
            r = r with {
                SponsorProgress = FixF16Rules.CreditWork(r.SponsorProgress, OriginalMonthlyWork(r, r.Producer, orders), r.SponsorWork),
                DeveloperProgress = FixF16Rules.CreditWork(r.DeveloperProgress, OriginalMonthlyWork(r, r.Contractor, orders), r.DeveloperWork),
                LastWorkMonth = GameMonth
            };
            orders[i] = r;
            double progress = Math.Min(r.SponsorWork == 0 ? 1 : r.SponsorProgress / r.SponsorWork, r.DeveloperProgress / r.DeveloperWork);
            int acceptable = (int)Math.Floor(progress * 3);
            for (int stage = r.Milestones + 1; stage <= Math.Min(2, acceptable); stage++) {
                if (!PayOriginalMilestone(r, stage)) break;
                r = r with { Milestones = stage };
                orders[i] = r;
            }
            if (r.Milestones == 2 && acceptable < 3 && RivalStudio(r.ReleasePublisher) is { IsOperating: true } maker &&
                r.EcoLaunchMedia == null && !CourtFrozen(maker.Name))
            {
                double remaining = Math.Max(r.SponsorWork - r.SponsorProgress, r.DeveloperWork - r.DeveloperProgress);
                int eta = (int)Math.Ceiling(remaining / Math.Max(1, F16Development.Value.ProductTeam));
                if (eta > 0 && eta <= MaxGameMediaLead)
                {
                    double due = (maker.Name == r.Producer ? StageAmount(r.SponsorCost, 3) : 0) +
                        (maker.Name == r.Contractor ? StageAmount(r.DeveloperCost, 3) : 0);
                    decimal reserve = (decimal)(due + maker.SeniorPayrollDue + maker.MonthlyStaffCost * eta);
                    if (maker.Wallet.Available > reserve)
                    {
                        r = r with { PendingWorkSerial = r.PendingWorkSerial ?? CompetitorAI.ReserveOriginalWorkSerial(maker) };
                        var product = _competitor.OriginalMediaProduct(maker, r, GameMonth + eta);
                        var media = _devMgr.PrepareStudioLaunchMedia(maker, product, eta, reserve);
                        if (media?.Orders.Count > 0) r = r with { EcoLaunchMedia = media, EcoMediaPublisher = maker.Name };
                        orders[i] = r;
                    }
                }
            }
            if (r.Milestones != 2 || acceptable < 3 || !OriginalCanShip(r) || !OriginalPublisherHasTitleSlot(r.ReleasePublisher, r.Title)) continue;
            var publisher = RivalStudio(r.ReleasePublisher);
            if (!r.PendingWorkSerial.HasValue) {
                r = r with { PendingWorkSerial = CompetitorAI.ReserveOriginalWorkSerial(publisher) };
                orders[i] = r;
            }
            _competitor.ReleaseContractOriginal(publisher, r, GameMonth, () => {
                if (!PayOriginalMilestone(r, 3)) return false;
                U03BindOriginalPublisher(r);
                // Opening the sales account can credit revenue immediately.
                var game = new AIStudio.AIGameRelease { WorkSerial = r.PendingWorkSerial.Value };
                orders[i] = r with { Milestones = 3, Closed = GameMonth, WorkSerial = game.WorkSerial,
                    PendingWorkSerial = null, EcoLaunchMedia = null, EcoMediaPublisher = null,
                    ReleasedWorkId = CompetitorAI.GetRivalWorkId(publisher, game) };
                return true;
            });
        }
    }

#if DEBUG
    internal OriginalProductOrder EcoOriginalOrder(string publisher, long serial) =>
        HasIndustryCampaign ? ReleasedOriginal(publisher, serial) : null;
#endif

    internal void SettleOriginalProductRevenue(AIStudio publisher, long serial, float received)
    {
        if (!HasIndustryCampaign || received <= 0 || ReleasedOriginal(publisher.Name, serial) is not {} deal) return;
        if (deal.U03UsesPlayerPublisher) return; // The publishing account already allocated the net receipt.
        string producerPayee = deal.SourceId != null && deal.SponsorCost == 0 ? deal.Sponsor : deal.Producer;
        PayOriginalShare(publisher, producerPayee, received * (deal.SponsorRevenueShare - deal.CoLicenseShare), deal.Id);
        if (deal.CoLicensor != null) PayOriginalShare(publisher, deal.CoLicensor, received * deal.CoLicenseShare, deal.Id);
        PayOriginalShare(publisher, deal.Contractor, received * (1 - deal.SponsorRevenueShare), deal.Id);
    }

    private static (double, double, double, double, double) OriginalTerms(bool commission)
    {
        var rules = F16Development.Value;
        double work = rules.ProductManMonths;
        double sponsorWork = commission ? 0 : work / 2;
        double total = Math.Ceiling(work * TechRoadmap.Balance.BudgetUnit);
        double share = commission ? rules.CommissionSponsorShare : rules.JointProductLeadShare;
        return (sponsorWork, work - sponsorWork, total, share, Math.Ceiling(total * share));
    }

    private void PlanAiOriginalProducts()
    {
        if (GameMonth % 12 != 0 || ModDecisionReadOnly) return;
        PlanAiOriginalDerivatives();
        var participants = PortResearchPartners().ToArray();
        var publishers = participants.Where(s => PopulationPublishesGames(s.Name)).ToArray();
        var platforms = RivalTargets().Where(t => IndustryHardwareDesign.IsPlatform(t.Specification.Form))
            .ToLookup(t => t.Maker, StringComparer.Ordinal);
        var ready = new Dictionary<(string, bool),bool>();
        bool CanCommit(string name, double cost, double work) {
            double cash = OriginalPartyCash(name);
            return cash >= cost && cost <= cash * F16Development.Value.ProductCashRisk && OriginalCapacityAvailable(name, work);
        }
#if DEBUG
        int checkedPairs = 0, previews = 0, signed = 0, rejected = 0, probes = 0;
        bool verify = SteamManager.QaIsolationActive && Environment.GetEnvironmentVariable("GDT_ORIGINAL_CHECK") == "1";
#endif
        foreach (var sponsor in participants) {
            if ((Industry.OriginalProductOrders ?? []).Any(r => r.Closed == null && (r.Producer == sponsor.Name || r.Contractor == sponsor.Name))) continue;
            var platform = platforms[sponsor.Name].Where(t => t.Own ? !IndustryRivalAccessOrder : !DipOpenAccess(t.Maker))
                .Select(QuoteOriginalPlatform).FirstOrDefault();
            var (leadWork, devWork, budget, _, leadCost) = OriginalTerms(platform != null);
            bool funded = CanCommit(sponsor.Name, leadCost, leadWork);
#if DEBUG
            if (verify && checkedPairs < 100 && !Equals(platform, ListCommissionPlatforms(sponsor.Name).FirstOrDefault()))
                throw new InvalidOperationException("Original platform order mismatch");
            if (!funded) rejected++;
            if (!funded && (!verify || probes >= 32)) continue;
#else
            if (!funded) continue;
#endif
            var agreement = platform == null ? OriginalProductAgreement.CoProduction : OriginalProductAgreement.PlatformCommission;
            var random = new Random(unchecked((int)Industry.Replay.DomainSeed("original/" + sponsor.Name + "/" + GameMonth)));
            var genres = Enum.GetValues<GameGenre>(); var themes = Enum.GetValues<GameTheme>();
            var theme = themes[random.Next(themes.Length)];
            string title = GameTitles.Generate(theme, random, Loc.CurrentLang);
            foreach (var developer in publishers) {
                if (developer == sponsor) continue;
                var genre = genres[random.Next(genres.Length)];
                var key = (developer.Name, platform != null);
                if (!ready.TryGetValue(key, out bool available))
                    ready[key] = available = CanCommit(developer.Name, budget - leadCost, devWork);
#if DEBUG
                checkedPairs++;
                if (!funded || !available) {
                    if (verify && probes < 32) {
                        probes++;
                        var (test, why) = PreviewOriginalProduct(sponsor.Name, developer.Name, title, genre, theme, agreement, platform);
                        if (why == null && test.SponsorCost <= OriginalPartyCash(sponsor.Name) * F16Development.Value.ProductCashRisk &&
                            test.DeveloperCost <= OriginalPartyCash(developer.Name) * F16Development.Value.ProductCashRisk)
                            throw new InvalidOperationException("Original rejected valid pair");
                    }
                    if (!funded) break;
                    continue;
                }
                previews++;
#else
                if (!available) continue;
#endif
                var (order, reason) = PreviewOriginalProduct(sponsor.Name, developer.Name, title, genre, theme, agreement, platform);
                if (reason != null || order.SponsorCost > OriginalPartyCash(sponsor.Name) * F16Development.Value.ProductCashRisk ||
                    order.DeveloperCost > OriginalPartyCash(developer.Name) * F16Development.Value.ProductCashRisk) continue;
                if (StartOriginalProduct(order)) {
                    foreach (var name in new[] { sponsor.Name, developer.Name }) {
                        ready.Remove((name,true)); ready.Remove((name,false));
                    }
#if DEBUG
                    signed++;
#endif
                    break;
                }
            }
        }
#if DEBUG
        if (RivalCloseSample != null) Godot.GD.Print($"ORIGINAL PLAN parties={participants.Length} publishers={publishers.Length} rejected={rejected} pairs={checkedPairs} previews={previews} signed={signed} probes={probes}");
#endif
    }
}
