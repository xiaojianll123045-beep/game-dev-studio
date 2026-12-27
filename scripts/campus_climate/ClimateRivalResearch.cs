using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using ResearchPortfolio;

public sealed record RivalClimateResearch(int LastPaidClose, double Credit);
public sealed record RivalClimateResearchOrder(int SignedClose, string EquipmentId, EmpireKind Lead, long Budget);

public partial class GameManager
{
    private const string RivalClimateOperation = "climate_research";

    private static long RivalClimateBudget(double quota)
    {
        // Use the protected exploration share of the existing AI research envelope.
        var action = CompetitorConfig.Value.Actions.First(row => row.Move == "research");
        return SignedResearchMoney(action.Cost / action.Months * quota);
    }

    private long RivalClimateCash(AIStudio studio) => Math.Max(0,
        SignedResearchMoney(Math.Min(CompetitorInvestmentCash(studio), (double)studio.Wallet.Available)));

#if DEBUG
    private Action<bool> RivalClimateDecisionProbe;
#endif

    private void PlanRivalClimateResearch()
    {
#if DEBUG
        RivalClimateDecisionProbe?.Invoke(false);
#endif
        // Read the Step 1–5 close immediately after the rival roster is frozen and before any
        // other Step 6 planner writes its orders. Only the queue is updated in this phase.
        if (NextClimateResearch() is not {} target) return;
        var orders = HeatBook.PendingRivalResearch;
        foreach (var firm in _rivalDecisionFirms.Values) {
            if (!IndependentRival(firm) || !IndustryDecisionRosterIncludes(firm.Name) ||
                _rivalDecisionDesks.GetValueOrDefault(firm.Name)?.Project != null ||
                PopulationCompany(firm.Name) is not { Id: > 0, InRestructuring: false } company ||
                orders.ContainsKey(company.Id)) continue;
            var studio = RivalStudio(firm.Name);
            var lead = RivalPaidResearchLead(company, ClimateResearchDomain);
            if (lead == null) continue;
            double quota = PopulationExplorationQuota(studio, lead);
            int staff = RivalPaidResearchStaff(company, studio, lead);
            if (EmpireExploration.SplitStaff(staff, quota).Protected == 0) continue;
            long budget = Math.Min(RivalClimateBudget(quota), RivalClimateCash(studio));
            if (budget > 0) orders.Add(company.Id, new(GameMonth, target.Id, lead.Kind, budget));
        }
#if DEBUG
        RivalClimateDecisionProbe?.Invoke(true);
#endif
    }

    private Dictionary<int, RivalClimateResearchOrder> TakeRivalClimateResearchOrders()
    {
        var orders = HeatBook.PendingRivalResearch;
        if (orders.Count != 0) HeatBook.PendingRivalResearch = new();
        return orders;
    }

    private void CloseRivalClimateResearch(IndustryRivalFirm firm, AIStudio studio, RivalClimateResearchOrder order)
    {
        // A checkpoint gap expires the order for the skipped close. The order can never
        // switch to another target, including after an earlier settlement publishes it today.
        if (order.SignedClose != GameMonth - 1 || studio is not { IsOperating: true } ||
            PopulationCompany(firm.Name) is not { Id: > 0, InRestructuring: false } company ||
            !ThermalData.Equipment.TryGetValue(order.EquipmentId, out var target) || !CanResearchClimateEquipment(target)) return;
        var previous = HeatBook.RivalResearch.GetValueOrDefault(company.Id);
        if (previous?.LastPaidClose >= GameMonth) return;

        var lead = company.Divisions.Find(division => division.Kind == order.Lead);
        if (lead == null) return;
        double quota = PopulationExplorationQuota(studio, lead);
        int staff = RivalPaidResearchStaff(company, studio, lead);
        int protectedStaff = EmpireExploration.SplitStaff(staff, quota).Protected;
        if (protectedStaff == 0) return;

        var openingWallet = studio.Wallet;
        long cash = Math.Min(RivalClimateBudget(quota), RivalClimateCash(studio));
        if (cash <= 0) return;
        var (plan, input) = BuildCompanyPortfolioTranche(company.Id, ClimateResearchDomain, order.Budget, cash, lead, protectedStaff);
        long paid = PortfolioMath.Quote(ResearchRules, plan, input).Payable;
        if (paid <= 0) return;

        studio.PostCash(-paid, StudioCashKind.Investment, RivalClimateOperation, exact: -paid);
        if (studio.Wallet.ChangeFrom(openingWallet) != -paid)
            throw new InvalidOperationException("Climate research payment disagrees with its voucher");
        RecordCompanyResearchDebit(company.Id, ClimateResearchDomain, RivalClimateOperation, order.SignedClose, paid);
        var allocation = PortfolioMath.Evaluate(ResearchRules, plan, input, paid, []).Domains.First(row => row.DomainId == ClimateResearchDomain);
        double credit = ApplyClimateResearch(target, (previous?.Credit ?? 0) + ResearchNumber(allocation.EffectiveInvestment),
            RivalTechCompany(firm.Name), "ai_research", GameMonth,
            FormattableString.Invariant($"research-portfolio/cooling/ai/{company.Id}/{GameMonth}/{target.Id}"));
        HeatBook.RivalResearch[company.Id] = new(GameMonth, credit);
    }

    private static void ValidateRivalClimateResearch(IndustryCampaignData campaign, int month)
    {
        int companies = campaign.CompanyRegister.Companies.Count;
        var research = campaign.Climate.RivalResearch;
        if (research == null || research.Any(entry => entry.Key <= 0 || entry.Key > companies ||
            entry.Value == null || entry.Value.LastPaidClose < 1 || entry.Value.LastPaidClose > month ||
            !double.IsFinite(entry.Value.Credit) || entry.Value.Credit < 0))
            throw new JsonException("Invalid rival climate research credit");
        var orders = campaign.Climate.PendingRivalResearch;
        if (orders == null || orders.Any(entry => entry.Key <= 0 || entry.Key > companies ||
            entry.Value is not { SignedClose: > 0, EquipmentId: not null, Budget: > 0 } order ||
            order.SignedClose != campaign.LastMonth || !ThermalData.Equipment.ContainsKey(order.EquipmentId) ||
            !Enum.IsDefined(order.Lead)))
            throw new JsonException("Invalid queued rival climate research");
    }
}
