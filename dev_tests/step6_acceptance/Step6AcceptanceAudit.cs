using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

internal sealed class Step6AcceptanceAudit
{
    internal readonly List<string> Failures = new();
    internal readonly int[] BoardReviewsBySlot = new int[3];
    internal readonly int[] FullBoardReviewsBySlot = new int[3];
    internal readonly List<object> Examples = new();
    internal Dictionary<string, string> AtEntry;
    internal int FrozenMonths, FactorySigned, FactoryActivated, FactoryOrdersWithUnitsActivated;
    internal int BoardActivated, DiplomacySigned, ResourceSigned, WaferAwardsActivated, EquipmentBidsActivated;

    internal void Check(bool valid, int month, string message)
    {
        if (!valid) Failures.Add($"month {month}: {message}");
    }

    internal void Example(string kind, int companyId, int signedMonth, int activeMonth)
    {
        if (Examples.Count < 24 && Examples.Count(example => example.ToString().StartsWith($"{{ kind = {kind},", StringComparison.Ordinal)) < 6)
            Examples.Add(new { kind, companyId, signedMonth, activeMonth });
    }

    internal object Result(bool requireCoverage)
    {
        var gaps = new List<string>();
        if (FactoryActivated == 0) gaps.Add("No factory plan activated at N+1");
        if (FactoryOrdersWithUnitsActivated == 0) gaps.Add("No factory order with positive units activated at N+1");
        if (BoardActivated == 0) gaps.Add("No board review activated at N+1");
        if (FullBoardReviewsBySlot.Any(count => count == 0)) gaps.Add("Quarterly full-company reviews did not cover all three slots");
        return new {
            passed = Failures.Count == 0 && (!requireCoverage || gaps.Count == 0), failures = Failures, coverageGaps = gaps,
            frozenMonths = FrozenMonths, boardReviewsBySlot = BoardReviewsBySlot, fullBoardReviewsBySlot = FullBoardReviewsBySlot,
            boardActivated = BoardActivated, factorySigned = FactorySigned, factoryActivated = FactoryActivated,
            factoryOrdersWithUnitsActivated = FactoryOrdersWithUnitsActivated, diplomacySigned = DiplomacySigned,
            resourceSigned = ResourceSigned, waferAwardsActivated = WaferAwardsActivated, equipmentBidsActivated = EquipmentBidsActivated,
            examples = Examples
        };
    }
}

public partial class GameManager
{
    internal Step6AcceptanceAudit AcceptanceAudit;
    internal long AcceptanceStepTicks;
    internal int AcceptancePhaseCount, AcceptancePhasePopulation;

    // Read mutable values into separate digests so failures name the contaminated ledger.
    private Dictionary<string, string> Step6AcceptanceState()
    {
        static string Digest<T>(T value) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
        return new(StringComparer.Ordinal) {
            ["player money and cashbook"] = Digest(new { _res.Money, _res.Cashbook, _res.CashbookRevision }),
            ["AI money and cashbooks"] = Digest(_competitor.Studios.Select(studio => new {
                studio.Name, studio.Money, studio.CashRemainder, studio.CashCompany?.CashBook,
                studio.EmployeeCount, studio.Payroll, studio.LastQuarterRevenue, studio.LastQuarterProfit
            })),
            ["wafer supply and equipment auctions"] = Digest(new { MarketRivals.Wafers, Engineering.EquipmentAuctions }),
            ["yield and process learning"] = Digest(new {
                Engineering.WaferStarts, Engineering.FoundryStarts, Engineering.RivalDensity, Engineering.PoachedProcess,
                MarketRivals.ProcessStaff, MarketRivals.ObservedOwnStarts,
                actors = MarketRivals.Firms.Select(firm => new {
                    firm.Name, firm.ProcessDensity, firm.Manufacturing?.WaferStarts,
                    yield = StoredRivalBlueprint(firm, firm.ModelQuarter) is {} board ? RivalModelWafer(firm, board).Yield : (double?)null
                })
            }),
            ["factory and sales state"] = Digest(MarketRivals.Firms.Select(firm => new {
                firm.Name, firm.Price, firm.Performance, firm.MarketShare, firm.LastOrders, firm.DivestedLines, firm.Manufacturing,
                firm.ShippedModels, firm.ModelQuarter
            })),
            ["player accounts, active technology and research"] = Digest(new {
                _devMgr.PlayerTrust, Industry.Hardware, Industry.Technology, Industry.Commerce, Industry.Frontiers,
                Industry.RuntimeFee, Industry.OpenSourceEngineThreat, HeatBook.RivalResearch
            }),
            ["governance and active diplomacy"] = Digest(new { Industry.CompetitorBoards, Industry.Diplomacy, Population.Active }),
            ["finance, devices and court auction book"] = Digest(new {
                Kernel.Devices, Kernel.Finance,
                auction = Court.Auctions.Select(lot => new { lot.Id, lot.Result, lot.ClosedAt, lot.Seller, lot.Winner, lot.Paid, lot.Bids })
            }),
            ["employment and active release pipeline"] = Digest(new {
                employees = _empMgr.Employees.Select(employee => new { employee.Id, employee.Salary, employee.ConsideringOffer }),
                releases = _competitor.UpcomingReleases.Select(job => new { job.studio.Name, job.monthsUntil, title = job.game.Name })
            })
        };
    }

    private void Step6AcceptanceBeforePlanning()
    {
        if (AcceptanceAudit is not {} audit) return;
        audit.Check(KernelPhase == IndustryKernelPhase.Rivals, GameMonth, "planner entered outside Step 6");
        audit.Check(Industry.FactoryPlans.Count == 0 && Industry.CompetitorBoardReviews.Count == 0 &&
            Industry.RivalResourceOrders == null && Industry.DiplomacyOrders == null,
            GameMonth, "an earlier decision stayed pending after the due month");
        audit.AtEntry = Step6AcceptanceState();
    }

    private void Step6AcceptanceAfterPlanning(long ticks)
    {
        AcceptanceStepTicks += ticks;
        AcceptancePhaseCount++;
        AcceptancePhasePopulation = Population.Active.Count(company => company.Id > 0 &&
            company.Tier is (CompetitorTier.Full or CompetitorTier.Specialist) &&
            RivalStudio(company.Name) is { IsOperating: true } studio && !ControlsCorporateStudio(studio));
        if (AcceptanceAudit is not {} audit) return;
        foreach (var (key, digest) in Step6AcceptanceState())
            audit.Check(audit.AtEntry[key] == digest, GameMonth, $"Step 6 rewrote {key}");
        audit.AtEntry = null;
        audit.FrozenMonths++;

        var factoryCompanies = new HashSet<int>();
        foreach (var plan in Industry.FactoryPlans)
        {
            audit.FactorySigned++;
            var firm = MarketRivals.Firms.Find(firm => firm.Name == plan.Company);
            audit.Check(factoryCompanies.Add(plan.CompanyId) && plan.SignedMonth == GameMonth &&
                CompetitorCompanyId(plan.Company) == plan.CompanyId && firm?.Manufacturing is {} book &&
                book.PlanMonth < GameMonth && (plan.Order == null || plan.Order.Month == GameMonth), GameMonth,
                $"invalid or already active factory plan for company {plan.CompanyId}");
        }
        var reviewed = new HashSet<int>();
        foreach (var review in Industry.CompetitorBoardReviews)
        {
            CheckQuarterSlot(audit, review.CompanyId, "board review");
            audit.Check(reviewed.Add(review.CompanyId) && review.SignedMonth == GameMonth &&
                BoardFor(review.CompanyId) is {} board && board.LastReview < GameMonth, GameMonth,
                $"invalid or already active board review for company {review.CompanyId}");
            audit.BoardReviewsBySlot[GameMonth % 3]++;
            if (PopulationById(review.CompanyId)?.Tier == CompetitorTier.Full)
                audit.FullBoardReviewsBySlot[GameMonth % 3]++;
        }
        if (Industry.DiplomacyOrders is {} diplomacy)
        {
            audit.DiplomacySigned++;
            audit.Check(diplomacy.SignedMonth == GameMonth, GameMonth, "diplomacy order signed for another month");
            foreach (var coalition in diplomacy.Coalitions) CheckQuarterSlot(audit, coalition.Target, "coalition");
            foreach (var suit in diplomacy.Suits) CheckQuarterSlot(audit, suit.Plaintiff, "lawsuit");
            foreach (var substitution in diplomacy.Substitutions) CheckQuarterSlot(audit, substitution.Buyer, "substitution");
            if (diplomacy.Defend) CheckQuarterSlot(audit, 0, "player defense review");
        }
        if (Industry.RivalResourceOrders is {} resources)
        {
            audit.ResourceSigned++;
            audit.Check(resources.EffectiveMonth == GameMonth + 1, GameMonth, "resource order due outside N+1");
        }
    }

    private void CheckQuarterSlot(Step6AcceptanceAudit audit, int companyId, string action) =>
        audit.Check(companyId >= 0 && companyId % 3 == GameMonth % 3, GameMonth,
            $"{action} for company {companyId} ran outside its quarterly slot");

    private void Step6AcceptanceApplyFactoryPlans()
    {
        if (AcceptanceAudit is not {} audit) { ApplyCompetitorFactoryPlans(); return; }
        var due = Industry.FactoryPlans.ToArray();
        ApplyCompetitorFactoryPlans();
        audit.Check(Industry.FactoryPlans.Count == 0, GameMonth, "factory queue did not clear in production");
        foreach (var plan in due)
        {
            audit.Check(plan.SignedMonth == GameMonth - 1, GameMonth, $"factory plan {plan.CompanyId} missed N+1");
            var firm = MarketRivals.Firms.Find(firm => firm.Name == plan.Company);
            if (firm?.Manufacturing is not {} book || CompetitorCompanyId(firm.Name) != plan.CompanyId) continue;
            bool active = book.PlanMonth == plan.SignedMonth && book.Order == plan.Order && book.ObservedSales == plan.ObservedSales &&
                book.Ewma == plan.Ewma && book.UnfilledEwma == plan.UnfilledEwma && book.Boom == plan.Boom;
            audit.Check(active, GameMonth, $"factory plan {plan.CompanyId} did not enter the live book at N+1");
            if (!active || plan.SignedMonth != GameMonth - 1) continue;
            audit.FactoryActivated++;
            if (plan.Order is { Units: > 0 })
            {
                audit.FactoryOrdersWithUnitsActivated++;
                audit.Example("factory order", plan.CompanyId, plan.SignedMonth, GameMonth);
            }
        }
    }

    private void Step6AcceptanceApplyBoardReviews()
    {
        if (AcceptanceAudit is not {} audit) { ApplyCompetitorBoardReviews(); return; }
        var queued = Industry.CompetitorBoardReviews.ToArray();
        var due = queued.Where(review => BoardFor(review.CompanyId) is {} board && board.Succession == review.Succession &&
            board.LastReview < review.SignedMonth && PopulationById(review.CompanyId) is { InRestructuring: false } company &&
            RivalStudio(company.Name) is { IsAcquired: false } studio && !ControlsCorporateStudio(studio)).ToArray();
        ApplyCompetitorBoardReviews();
        audit.Check(Industry.CompetitorBoardReviews.Count == 0, GameMonth, "board review queue did not clear in macro");
        foreach (var review in queued)
            audit.Check(review.SignedMonth == GameMonth - 1, GameMonth, $"board review {review.CompanyId} missed N+1");
        foreach (var review in due)
        {
            var board = BoardFor(review.CompanyId);
            bool active = board.LastReview == review.SignedMonth && board.MarketCapPeak == review.MarketCapPeak &&
                board.DrawdownQuarters == review.DrawdownQuarters && board.LaunchQuarter == review.LaunchQuarter &&
                board.ApprovedPivot == review.ApprovedPivot && board.PivotNpv == review.PivotNpv && board.WallOrder == review.WallOrder &&
                (review.ChannelReach == null || board.ChannelReach.SequenceEqual(review.ChannelReach));
            audit.Check(active, GameMonth, $"board review {review.CompanyId} did not enter the live board at N+1");
            if (active && review.SignedMonth == GameMonth - 1)
            {
                audit.BoardActivated++;
                audit.Example("board review", review.CompanyId, review.SignedMonth, GameMonth);
            }
        }
    }

    private void Step6AcceptanceApplyResourceOrders()
    {
        if (AcceptanceAudit is not {} audit || Industry.RivalResourceOrders is not {} order)
        {
            ApplyIndustryRivalResourceOrders();
            return;
        }
        var auction = CurrentEquipmentAuction;
        var existingBids = auction?.Bids.Select(bid => bid.Buyer).ToHashSet(StringComparer.Ordinal);
        var missingWaferQuarters = Enumerable.Range(RivalQuarter, 4)
            .Where(quarter => !MarketRivals.Wafers.Any(award => award.Quarter == quarter)).ToArray();
        bool expectWafers = order.Wafers.Length != 0 && FrontierWaferSupplyAvailable;
        ApplyIndustryRivalResourceOrders();
        audit.Check(order.EffectiveMonth == GameMonth && Industry.RivalResourceOrders == null, GameMonth,
            "resource order missed its N+1 macro application");
        if (expectWafers)
        {
            foreach (int quarter in missingWaferQuarters)
            {
                bool added = MarketRivals.Wafers.Any(award => award.Quarter == quarter &&
                    award.Units.Values.Sum() == award.MonthlyCapacity);
                audit.Check(added, GameMonth, $"wafer order did not activate an allocation for quarter {quarter}");
                if (added) audit.WaferAwardsActivated++;
            }
        }
        if (auction == null || auction.Year != order.AuctionYear) return;
        foreach (var bid in auction.Bids.Where(bid => !existingBids.Contains(bid.Buyer)))
        {
            bool signed = order.Equipment.Any(offer => offer.Company == bid.Buyer && offer.Region == bid.Region &&
                offer.Tier == bid.Tier && offer.Price == bid.Price);
            audit.Check(signed, GameMonth, $"equipment bid for {bid.Buyer} lacked a signed N decision");
            if (signed) audit.EquipmentBidsActivated++;
        }
    }
}
