using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;

public partial class GameManager
{
    private static readonly Lazy<CompetitorIntelRules> IntelConfig = new(() => {
        var rules = IndustryCompetitorSpec.Section("intelligence").Deserialize<CompetitorIntelRules>();
        if (rules.QuarterMonths <= 0 || rules.DisclosureDelay < 1 || rules.GameReleaseDelay < 1 ||
            !double.IsFinite(rules.GameThemeAccuracy) || rules.GameThemeAccuracy is < 0 or > 1 ||
            !double.IsFinite(rules.PrivateCashBand) || rules.PrivateCashBand is < 0 or >= 1 ||
            !double.IsFinite(rules.SalesCashMultiple) || rules.SalesCashMultiple <= 0)
            throw new JsonException("Invalid market intelligence rules");
        return rules;
    });
    private IndustryCompetitorIntelligence Intel => Industry.Intelligence;
    private int IntelSeed => MarketRivals.Seed != 0 ? MarketRivals.Seed : Crisis.Seed;

    private CompetitorBelief ReadPlayerPlanningDisclosure(int companyId) =>
        Intel.Observe(companyId, 0, GameMonth, IntelSeed, !_devMgr.IsListed, IntelConfig.Value);

    private double? ReadPublicCompetitorBenchmark(int target) =>
        Intel.Observe(-1, target, GameMonth, IntelSeed, false, IntelConfig.Value)?.EstimatedPerformance;

    // Consumers get a dated observation. Only the issuer adapter below sees the accounting ledger.
    internal CompetitorBelief ObserveCompetitorIntelligence(string observer, string target, bool forcePrivate = false)
    {
        if (!HasIndustryCampaign) return null;
        int viewer = CompetitorCompanyId(observer), issuer = CompetitorCompanyId(target);
        if (viewer < 0 || issuer < 0) return null;
        bool listed = issuer == 0 ? _devMgr.IsListed : RivalStudio(target)?.IsListed == true;
        return Intel.Observe(viewer, issuer, GameMonth, IntelSeed, forcePrivate || !listed, IntelConfig.Value);
    }
    internal void SetCompetitorIntelligencePrivate(string target, bool forced)
    {
        int id = CompetitorCompanyId(target);
        if (id < 0) return;
        Intel.Register(id).ForcedPrivate = forced;
        Intel.Listing(id,id == 0 ? _devMgr.IsListed : RivalStudio(target)?.IsListed == true);
    }
    private float CompanyDirectoryCash(AIStudio studio) => !HasIndustryCampaign || ControlsCorporateStudio(studio) ? studio.Money :
        (float)(ObserveCompetitorIntelligence(RivalPlayer,studio.Name)?.EstimatedCash ?? IntelConfig.Value.PrivatePrior);
    private bool ObservedPlayerHardwareDiscount(double threshold) =>
        Intel.ReleasedRetailQuote(0, GameMonth, IntelConfig.Value)?.MinimumPriceRatio is {} ratio && ratio < threshold;

    private double? PublicRetailPriceRatio(IndustryHardwareBlueprint blueprint, double price) =>
        IndustryCommercialEdition(blueprint) ? null : price / IndustryHardwareDesign.Envelope(blueprint.Form).Price;

    private bool PublishFiling(int id, bool listed)
    {
        Intel.Listing(id,listed);
        return Intel.Find(id).Listed && GameMonth % IntelConfig.Value.QuarterMonths == 0;
    }
    // Compatibility entry point for legacy probes and callers outside the
    // organization close. CloseIndustryOrganizations passes its close-scoped
    // index through the overload below.
    internal void TickCompetitorIntelligence() =>
        TickCompetitorIntelligence(BuildSettlementFirmIndex());

    internal void TickCompetitorIntelligence(IReadOnlyDictionary<string, IndustryRivalFirm> settlementFirms)
    {
        if (!HasIndustryCampaign || _competitor == null || GameMonth <= Intel.Month) return;
        var r = IntelConfig.Value;
        CollectCompetitorGameReleases(r);
        var sales = Hardware.Products.Where(p => p.LastSale?.Month == GameMonth).ToArray();
        bool sameQuarter = Intel.Month >= 0 && GameMonth == Intel.Month + 1 && Intel.Month % r.QuarterMonths != 0;
        var prior = sameQuarter ? Intel.HardwareQuarter : new CompetitorSegment("Hardware",0,0);
        Intel.HardwareQuarter = new("Hardware",prior.Revenue + sales.Sum(p => p.LastSale.HardwareGross),
            prior.Ebitda + sales.Sum(p => p.LastSale.HardwareGross - IndustryHardwareMarkets.SettledBasis(p, p.LastSale) - p.LastSale.WriteDown) - Industry.Warehouse.Expense(GameMonth,GameMonth));
        var store = sameQuarter ? Intel.StoreQuarter : new CompetitorSegment("Store",0,0);
        var regional = Channels.StoreSettlement(GameMonth);
        var commerce = Industry.Commerce;
        double fees = regional.Commission, cost = regional.Bandwidth;
        if (commerce.LastMonth == GameMonth) {
            fees += commerce.LastFeeIncome;
            cost += commerce.LastTrafficCost;
        }
        Intel.StoreQuarter = new("Store",store.Revenue + fees,store.Ebitda + fees - cost);
        // The graphics-interface consortium collects licences in cash after delivery.
        double royalties = Crisis.Standards.Where(w => w.Medium == "bus").SelectMany(w => w.PatentInvoices)
            .Where(i => i.CollectedMonth == GameMonth).Sum(i => i.Paid);
        double api = (sameQuarter ? Intel.GraphicsQuarter.Revenue : 0) + royalties;
        Intel.GraphicsQuarter = new("GraphicsAPI",api,api);
        var own = Hardware.Products.Where(p => p.ShippedUnits > 0).ToArray();
        var onSale = own.Where(p => !p.Retired).ToArray();
        var last = onSale.MaxBy(p => p.FirstSale?.Month ?? p.LaunchMonth);
        double? minimumPriceRatio = onSale.Min(p => PublicRetailPriceRatio(p.Blueprint, p.Blueprint.Price));
        double price = last?.Blueprint.Price ?? 0;
        CompetitorFiling filing = null;
        if (PublishFiling(0,_devMgr.IsListed)) {
            var q = Kernel.Finance.Statements.Where(x => x.Month > GameMonth - r.QuarterMonths && x.Month <= GameMonth).ToArray();
            double income = q.Sum(x => x.Income), ebitda = q.Sum(x => x.Profit - x.DisposalGain + x.Depreciation + x.Interest);
            filing = new(GameMonth,_res.Money,income,ebitda,q.LastOrDefault() is { Assets: > 0 } close ? close.Debt / close.Assets : null,
                _devMgr.SharePrice * _devMgr.SharesOutstanding,Hardware.Products.Sum(p => (double)p.Inventory),PlayerIntelSegments(income,ebitda)) {
                PatentRevenue = EconomicHistory.PatentRevenue(IndustryEconomicHistory.Player, GameMonth, r.QuarterMonths)
            };
        }
        Intel.Close(0,GameMonth,price,own.Sum(p => p.ShippedUnits),own.Where(p => p.LastSale?.Month == GameMonth).Sum(p => p.LastSale.HardwareGross),
            filing,r,minimumPriceRatio: minimumPriceRatio);
        bool platformSales = sales.Any(p => HardwareSegment(p.Blueprint) == 0);
        var playerGames = _devMgr.ReleasedGameSources().Select(game => game.Market?.Receipts.LastOrDefault())
            .Where(receipt => receipt?.Month == GameMonth).ToArray();
        Intel.RecordMarketSample(0, GameMonth, sales.Sum(p => p.LastSale.HardwareGross) + playerGames.Sum(receipt => receipt.Gross),
            sales.Sum(p => (long)p.LastSale.Units) + playerGames.Sum(receipt => (long)receipt.Units), platformSales ? IndustryRivalPlayerShare : null,
            r, sales.Sum(p => p.LastSale.HardwareGross));
        RecordPlayerMarketObservations(r);
        ResolveCompetitorPromise(RivalPlayer,null,0);
        foreach (var studio in _competitor.OperatingStudios) {
            int id = CompetitorCompanyId(studio.Name);
            UpdateRivalResearchAllocation(id, studio);
            var firm = SettlementFirm(settlementFirms, studio.Name);
            CloseAuditedStudioAccounts(studio, firm);
            bool onShelf = firm != null && firm.ShippedModels.ContainsKey(firm.ModelQuarter);
            double turnover = firm?.EntrantRetailGross ?? 0;
            filing = null;
            if (PublishFiling(id,studio.IsListed) && RivalFinancialFiling(id,studio,firm,ReadStudioAuditQuarter(studio)) is {} accounts)
                filing = accounts with { PatentRevenue = EconomicHistory.PatentRevenue(CompetitorAI.IndustryStudioId(studio), GameMonth, r.QuarterMonths) };
            Intel.Close(id,GameMonth,onShelf ? firm.Price : 0,firm?.ShippedModels.Values.Sum(m => m.TotalShipped) ?? 0,
                turnover,filing,r,minimumPriceRatio:
                onShelf ? PublicRetailPriceRatio(RivalModelBlueprint(firm, firm.ModelQuarter), firm.Price) : null);
            var receipt = firm?.Manufacturing?.RecentRetail.LastOrDefault();
            var games = studio.Releases.Select(game => game.MarketSales?.Account?.Receipts.LastOrDefault())
                .Where(sale => sale?.Month == GameMonth).ToArray();
            Intel.RecordMarketSample(id, GameMonth, (firm?.EntrantRetailMonth == GameMonth ? turnover : 0) + games.Sum(sale => sale.Gross),
                (receipt?.Month == GameMonth ? receipt.Products.Sum(p => (long)p.Units) : 0) + games.Sum(sale => (long)sale.Units),
                firm == null ? null : SettledPlatformShare(firm, GameMonth), r,
                firm?.EntrantRetailMonth == GameMonth ? turnover : 0);
            ResolveCompetitorPromise(studio.Name,null,0);
        }
        Intel.Month = GameMonth;
    }
    private CompetitorFiling RivalFinancialFiling(int id, AIStudio studio, IndustryRivalFirm firm)
    {
        // A warehouse close may refresh a previously sealed filing in the same month.
        if (studio.Audited && studio.FinanceBook?.Months.Find(m => m.Month == GameMonth) is {} row && row.ClosingInventory.HasValue)
            row.WarehouseExpense = firm?.Manufacturing?.Warehouse.Expense(GameMonth, GameMonth) ?? 0;
        return RivalFinancialFiling(id, studio, firm, ReadStudioAuditQuarter(studio)) ?? Intel.Find(id)?.Filings.LastOrDefault();
    }
    private CompetitorFiling RivalFinancialFiling(int id, AIStudio studio, IndustryRivalFirm firm, CompetitorAuditSummary audited)
    {
        if (studio.Audited) {
            if (audited == null) return null;
            var balance = TierOneAssets(studio);
            double totalAssets = Math.Max(0, studio.Money) + balance.Nav;
            return new CompetitorFiling(GameMonth, studio.Money, audited.Revenue, audited.Ebitda,
                totalAssets > 0 ? balance.Debt / totalAssets : null, studio.MarketCap, firm?.Manufacturing?.OnHand ?? 0,
                [new("Hardware", audited.HardwareReceipts, audited.HardwareContribution),
                 new("Other", audited.Revenue - audited.HardwareReceipts, audited.Ebitda - audited.HardwareContribution)]) { Audit = audited };
        }
        double hw = firm?.EntrantRetailGross ?? 0;
        double margin = firm?.RetailMargin ?? 0;
        var workout = Court.Companies.GetValueOrDefault(id);
        double debt = Math.Max(0,-studio.Money) + (double)(workout?.BankPrincipal ?? 0) + CourtLoans(studio.Name).Sum(x => x.Contract.KnightLoan);
        var factory = firm?.Manufacturing;
        margin -= factory?.Warehouse.Expense(GameMonth-IntelConfig.Value.QuarterMonths+1,GameMonth) ?? 0;
        debt += factory?.Warehouse.Due ?? 0;
        double stock = factory?.OnHand ?? 0;
        double assets = Math.Max(0,studio.Money) + (firm?.DivestedLines.Sum(l => CourtLineValue(l).Book) ?? 0) + (factory?.Models.Sum(p => p.InventoryValue + p.BinBook.TotalInventoryValue + p.InTransit.Sum(l => l.Cost)) ?? 0) + (factory?.Dealers.Invoices.Sum(i => i.Amount) ?? 0);
        return new(GameMonth,studio.Money,studio.LastQuarterRevenue + hw,studio.LastQuarterProfit + margin,assets > 0 ? debt/assets : null,studio.MarketCap,stock,
            [new("Games",studio.LastQuarterRevenue,studio.LastQuarterProfit),new("Hardware",hw,margin)]);
    }
    private CompetitorSegment[] PlayerIntelSegments(double revenue, double ebitda)
    {
        var hw = Intel.HardwareQuarter;
        var store = Intel.StoreQuarter;
        var api = Intel.GraphicsQuarter;
        return [hw,store,api,new("Other",revenue-hw.Revenue-store.Revenue-api.Revenue,ebitda-hw.Ebitda-store.Ebitda-api.Ebitda)];
    }
    private CompetitorFiling ReleasedPlayerFiling(int close) => Intel.ReleasedFiling(0, close, _devMgr.IsListed, IntelConfig.Value);
    private double ObservedStoreIncome(int close) => ReleasedPlayerFiling(close)?.Segments.FirstOrDefault(s => s.Division == "Store")?.Ebitda ?? 0;
    private double CompetitorWait(string maker) => HasIndustryCampaign ? Intel.Waiting(CompetitorCompanyId(maker),GameMonth,IntelConfig.Value) : 0;
    private void ResolveCompetitorPromise(string maker, string product, double performance)
    {
        double loss = Intel.Resolve(CompetitorCompanyId(maker),GameMonth,product,performance,IntelConfig.Value);
        if (loss <= 0) return;
        if (maker == RivalPlayer) {
            _devMgr.PublisherReputation = Math.Max(0,_devMgr.PublisherReputation - (float)loss);
            _devMgr.PlayerTrust = Math.Max(0,_devMgr.PlayerTrust - (float)(100 * loss));
        } else if (RivalStudio(maker) is {} studio) studio.Reputation = Math.Max(0,studio.Reputation - (int)Math.Round(100 * loss));
    }
    internal void RecordCompetitorRecruitment(string maker, string specialty, int? openings = null)
    {
        int id = CompetitorCompanyId(maker);
        if (id >= 0 && !string.IsNullOrWhiteSpace(specialty))
            Intel.Record(id,new("jobs",specialty,GameMonth,GameMonth+Math.Max(1, IntelConfig.Value.DisclosureDelay)) { JobOpenings = openings });
    }
    internal void RecordCompetitorPatent(string maker, string route) => RecordCompetitorPatent(maker,route,null);

    private void RecordCompetitorPatent(string maker, string route, IndustryCompetitorProject project)
    {
        int id = CompetitorCompanyId(maker);
        if (id < 0 || string.IsNullOrWhiteSpace(route)) return;
        var r = IntelConfig.Value;
        int delay = r.PatentDelayMin + (int)(IndustryCompetitorIntelligence.Draw(IntelSeed,id,id,GameMonth,6) * (1+r.PatentDelayMax-r.PatentDelayMin));
        Intel.Record(id,new("patent",route,GameMonth,GameMonth+delay) {
            Project = project?.EvidenceKey(),
            ResearchCommitment = project is { Budget: > 0 } ? project.Budget : null
        });
    }
    private void RecordStudioAssistantResearchSignal(string maker, string technology, string project)
    {
        int issuer = CompetitorCompanyId(maker);
        if (issuer <= 0 || RivalStudioResearchRules.AiDrawPrice <= 0) return;
        Intel.Record(issuer, new("patent", technology, GameMonth, GameMonth + Math.Max(1, IntelConfig.Value.DisclosureDelay)) {
            Project = project, ResearchCommitment = RivalStudioResearchRules.AiDrawPrice
        });
    }

    internal bool RecordCompetitorExpo(string maker, int due, double compute, string feature)
    {
        var r = IntelConfig.Value;
        int id = CompetitorCompanyId(maker), lead = due - GameMonth;
        if (id < 0 || lead < r.ExpoLeadMin || lead > r.ExpoLeadMax || !(compute > 0) || !double.IsFinite(compute) ||
            Intel.Find(id)?.Signals.Exists(s => s.Channel == "expo" && GameMonth-s.Month < r.ExpoInterval) == true) return false;
        Intel.Record(id,new("expo","generation",GameMonth,GameMonth,compute,Feature:feature));
        return true;
    }
    private void RecordCompetitorShipment(string maker, string model, double compute)
    {
        Intel.Record(CompetitorCompanyId(maker),new("reverse",model,GameMonth,GameMonth+IntelConfig.Value.ReverseDelay,compute));
        ResolveCompetitorPromise(maker,model,compute);
    }
    internal void RecordCompetitorPoach(string buyer, string maker, double d0, string department)
    {
        int id = CompetitorCompanyId(maker), viewer = CompetitorCompanyId(buyer);
        if (id != viewer && id >= 0 && viewer >= 0 && double.IsFinite(d0) && d0 > 0) Intel.Record(id,new("poach",department,GameMonth,GameMonth,d0,viewer));
    }
    private void ObserveCompetitorReport(IndustryRivalReport report, int? jobOpenings)
    {
        var firm = MarketRivals.Firms.Find(f => f.Name == report.Studio);
        if (firm == null) return;
        switch (report.Channel) {
            case "jobs":
                RecordCompetitorRecruitment(firm.Name, report.Subject == "acquire" ? "corporate" : report.Subject, jobOpenings);
                if (report.Subject == "sdk" && Industry.Competitors.Firms.Find(d => d.Name == firm.Name)?.Project is { Move: "sdk" } sdk)
                    RecordCompetitorPatent(firm.Name, "sdk", sdk);
                break;
            case "patent" when report.Subject is "research" or "generation" or "fab":
                var signed = Industry.Competitors.Firms.Find(d => d.Name == firm.Name)?.Project;
                if (signed?.Move != report.Subject || signed.EvidenceKey() != report.Evidence) signed = null;
                var route = BoardFor(CompetitorCompanyId(firm.Name))?.PilotWall;
                RecordCompetitorPatent(firm.Name,string.IsNullOrEmpty(route) ? RivalWall(firm) : route,signed);
                break;
            case "result" when report.Subject == "defer" && report.Evidence.Length > 0:
                Intel.WithdrawUnreleasedResearch(CompetitorCompanyId(firm.Name),report.Evidence,GameMonth);
                break;
            case "expo" when report.Subject == "generation":
                var project = Industry.Competitors.Firms.Find(d => d.Name == firm.Name)?.Project;
                if (project == null || project.Move != "generation") break;
                var r = IntelConfig.Value;
                double demo = Math.Max(firm.Performance,RivalBenchmark(report.Due));
                RecordCompetitorExpo(firm.Name,project.Due,demo,firm.Type);
                if (IndependentRival(firm) && firm.ShippedModels.Count > 0)
                    Intel.Announce(CompetitorCompanyId(firm.Name),project.EvidenceKey(),GameMonth,project.Due,demo*r.ClaimPremium,r);
                break;
            case "insider":
                RecordCompetitorPoach(RivalPlayer,firm.Name,RivalProcessDensity(firm,RivalModelBlueprint(firm,firm.ModelQuarter).Process),"Hardware");
                break;
        }
    }
}
