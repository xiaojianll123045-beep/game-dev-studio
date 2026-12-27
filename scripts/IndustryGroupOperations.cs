using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

internal sealed partial class GameSalesAccount
{
    // Cash after publishing, original rights and engine payments. Never derive this from a sale date.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<int,decimal> GroupNetByMonth { get; set; }

    internal void RecordGroupNet(int month,decimal net)
    {
        if (net == 0) return;
        var booked = GroupNetByMonth ??= new();
        booked[month] = booked.GetValueOrDefault(month) + net;
        if (booked.Count > 2) booked.Remove(booked.Keys.Min());
    }
}

public sealed record IndustryGroupAccount(int Month, EmpireKind Department, int Staff, double Revenue,
    double Cost, double Investment, int LossMonths)
{
    [JsonIgnore] public double Profit => Revenue - Cost;
    public int ConfirmedLossMonths { get; init; }
    public double UnattributedRevenue { get; init; }
}
public enum IndustryGroupAction { Expand, Train, Close }
public sealed record IndustryGroupDecision(int Month, IndustryGroupAction Action, EmpireKind Department, int Paid);

public sealed partial class CompetitorLegalCompany
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IndustryGroupAccount[] GroupAccounts { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IndustryGroupDecision GroupDecision { get; set; }
}

public partial class GameManager
{
    private const int GroupSetupCost = 15000; // EmpireState.Found
    public IReadOnlyList<IndustryGroupAccount> IndustryGroupAccounts(int companyId) =>
        HasIndustryCampaign && PopulationById(companyId)?.GroupAccounts is {} rows ? rows : Array.Empty<IndustryGroupAccount>();

    // Attribute named transactions first. Common costs follow headcount. The primary
    // unit absorbs residual receipts and rounding, never a second cash posting.
    internal static IndustryGroupAccount[] SplitGroupMonth(int month, EmpireKind primary,
        SortedDictionary<EmpireKind,int> staff, Dictionary<EmpireKind,double> receipts,
        double income, double expense, double factory, double capex, IndustryGroupDecision decision,
        IndustryGroupAccount[] prior)
    {
        if (!staff.ContainsKey(primary)) primary = staff.Keys.First();
        int people = staff.Values.Sum();
        double remaining = income, common = expense;
        double identified = staff.Keys.Sum(k => Math.Max(0,receipts.GetValueOrDefault(k)));
        double unresolved = Math.Max(0,income - identified);
        double hardware = staff.ContainsKey(EmpireKind.Hardware) ? Math.Min(Math.Max(0,expense),Math.Max(0,factory)) : 0;
        int direct = decision?.Month == month && staff.ContainsKey(decision.Department) ? decision.Paid : 0;
        common -= hardware + direct;
        var rows = new List<IndustryGroupAccount>(staff.Count);
        double allocated = 0, invested = 0;
        foreach (var (kind,count) in staff.OrderBy(p => p.Key == primary)) {
            double revenue = kind == primary ? remaining : Math.Min(Math.Max(0,remaining),Math.Max(0,receipts.GetValueOrDefault(kind)));
            remaining -= revenue;
            double share = people == 0 ? 0 : (double)count / people;
            double cost = kind == primary ? common - allocated : common * share;
            allocated += cost;
            if (kind == EmpireKind.Hardware) cost += hardware;
            double investment = kind == primary ? capex - invested : capex * share;
            invested += investment;
            if (decision?.Department == kind) { investment += direct; cost += direct; }
            int losses = revenue < cost ? 1 + (prior?.FirstOrDefault(r => r.Department == kind && r.Month == month - 1)?.LossMonths ?? 0) : 0;
            // If the entire unresolved balance could rescue this unit, do not count
            // the month towards closure. Conflicting receipts also break the streak.
            int confirmed = identified <= income + .01 && revenue + unresolved < cost
                ? 1 + (prior?.FirstOrDefault(r => r.Department == kind && r.Month == month - 1)?.ConfirmedLossMonths ?? 0) : 0;
            rows.Add(new(month,kind,count,revenue,cost,Math.Max(0,investment),losses) {
                ConfirmedLossMonths = confirmed, UnattributedRevenue = kind == primary ? unresolved : 0 });
        }
        return rows.ToArray();
    }

    private static EmpireKind? GroupVoucherDepartment(StudioCashVoucher voucher)
    {
        bool Prefix(string prefix) => voucher.Source.StartsWith(prefix,StringComparison.Ordinal);
        return voucher.Kind switch {
            StudioCashKind.Sale or StudioCashKind.Contract when Prefix("software/") || Prefix("software-custom/") => EmpireKind.Software,
            StudioCashKind.Royalty when Prefix("regional/") => EmpireKind.OS,
            StudioCashKind.Royalty when Prefix("language/") => EmpireKind.Compiler,
            StudioCashKind.Royalty when Prefix("acquired-engine/") => EmpireKind.Engine,
            StudioCashKind.Royalty when voucher.Source == "commerce/enterprise" => EmpireKind.Software,
            StudioCashKind.Royalty when voucher.Source == "commerce/cloud" => EmpireKind.Cloud,
            StudioCashKind.Royalty when voucher.Source is "commerce/pass" or "commerce/liveops/ads" => EmpireKind.Games,
            StudioCashKind.Royalty when Prefix("chip-ip/") || Prefix("architecture-license/") => EmpireKind.ArchitectureLab,
            StudioCashKind.Royalty when voucher.Source == "player-patent" => EmpireKind.Legal,
            StudioCashKind.Contract when Prefix("eco-foundry/") => EmpireKind.Fab,
            StudioCashKind.Sale or StudioCashKind.Port or StudioCashKind.PublishedSale => EmpireKind.Games,
            _ => null // Commission receipts are identified by EcoOrderReceipts only.
        };
    }

    private void CloseIndustryGroupMonth()
    {
        if (!HasIndustryCampaign || GameMonth < 1) return;
        var flows = new Dictionary<(string,EmpireKind),decimal>();
        foreach (var flow in Industry.EcoOrderFlows) {
            if (flow.Month != GameMonth) continue;
            var key = (flow.Company,flow.Kind);
            flows[key] = flows.GetValueOrDefault(key) + flow.Receipts;
        }
        var firms = MarketRivals.Firms.ToDictionary(f => f.Name,StringComparer.Ordinal);
        foreach (var c in Population.Active) {
            if (c.InRestructuring || c.GroupAccounts is { Length: > 0 } old && old[0].Month >= GameMonth) continue;
            bool player = c.Id == 0;
            var studio = player ? null : RivalStudio(c.Name);
            double income, expense, factory = 0, capex = 0, hardware;
            if (player) {
                if (KernelLastStatement is not {} statement || statement.Month != GameMonth) continue;
                income = statement.Income;
                expense = income - statement.Profit + statement.DisposalGain + statement.InsuranceRecovery - (double)statement.IncomeTax;
                hardware = statement.WholesaleRevenue;
                capex = Math.Max(0,statement.Capex);
            } else {
                if (studio is not { IsOperating: true } || studio.FinanceBook?.Months.FindLast(m => m.Month == GameMonth) is not {} book) continue;
                income = book.Income; expense = book.StatementCost;
                hardware = book.HardwareReceipts; factory = book.FactoryPaid - book.InventoryChange + book.F13HardwareExpense;
            }
            var staff = player ? new SortedDictionary<EmpireKind,int>() : PopulationStaffTotals(c,studio.EmployeeCount,firms.GetValueOrDefault(c.Name));
            if (player) foreach (var job in CompetitorPopulationJobs(0)) staff[job.Department] = staff.GetValueOrDefault(job.Department) + job.Staff;
            if (player) staff.TryAdd(EmpireKind.Games,0);
            if (staff.Count == 0) continue;
            var receipts = new Dictionary<EmpireKind,double>();
            string name = player ? RivalPlayer : c.Name;
            foreach (var kind in staff.Keys) receipts[kind] = (double)flows.GetValueOrDefault((name,kind));
            if (!staff.ContainsKey(EmpireKind.Games) && staff.ContainsKey(EmpireKind.Software))
                receipts[EmpireKind.Software] += (double)flows.GetValueOrDefault((name,EmpireKind.Games));
            if (staff.ContainsKey(EmpireKind.Hardware)) receipts[EmpireKind.Hardware] += hardware;
            if (player && staff.ContainsKey(EmpireKind.Software)) receipts[EmpireKind.Software] += Empire.Products.Sum(p => p.LastSales);
            if (!player && c.CashBook is {} cash) {
                for (int i = cash.Vouchers.Count - 1; i >= 0 && cash.Vouchers[i].Month == GameMonth; i--) {
                    var v = cash.Vouchers[i];
#if DEBUG
                    if (v.Kind == StudioCashKind.Royalty && v.Amount > 0 && Godot.OS.GetEnvironment("ECO_BASE_TRACE") == "1") {
                        var sourceUnit = GroupVoucherDepartment(v);
                        Godot.GD.Print("ECO_GROUP_ROYALTY " + JsonSerializer.Serialize(new { c.Id, v.Month, v.Source, v.Amount,
                            Department = sourceUnit?.ToString(), Present = sourceUnit.HasValue && staff.ContainsKey(sourceUnit.Value) }));
                    }
#endif
                    if (v.Amount > 0 && GroupVoucherDepartment(v) is {} department && staff.ContainsKey(department))
                        receipts[department] += v.ExactAmount is decimal exact ? (double)exact : v.Amount;
                }
            }
            c.GroupAccounts = SplitGroupMonth(GameMonth,player ? EmpireKind.Games : PopulationDepartment(c.Asset),
                staff,receipts,income,expense,factory,capex,c.GroupDecision,c.GroupAccounts);
        }
    }

    // Use the last closed cross-section only. Zero-sales firms count in the estimate.
    private Dictionary<EmpireKind,double> GroupMarket(int month) => Population.Active
        .Where(c => c.Id != 0 && !c.InRestructuring && c.GroupAccounts != null)
        .SelectMany(c => c.GroupAccounts).Where(r => r.Month == month && r.Staff > 0)
        .GroupBy(r => r.Department).ToDictionary(g => g.Key,g => g.Sum(r => r.Revenue) / g.Sum(r => (double)r.Staff));

    private sealed record GroupDesign(IndustryHardwareBlueprint Board, int Quarter, double Performance, int Cost);

    private static bool ExecuteGroupChange(CompetitorLegalCompany c, AIStudio studio, IndustryRivalFirm firm,
        int month, EmpireKind kind, bool committed, bool open, string region = null, GroupDesign design = null)
    {
        if (committed || c.GroupDecision?.Month > month - 6 || c.InRestructuring) return false;
        bool device = kind == EmpireKind.Hardware;
        if (!GroupService(kind) && !(open && kind is EmpireKind.OS or EmpireKind.Compiler or EmpireKind.Hardware)) return false;
        if (device && (firm == null || design is not { Cost: > 0, Board: not null, Performance: > 0 } || design.Cost > int.MaxValue - GroupSetupCost ||
            firm.ShippedModels.Count != 0 || firm.Manufacturing?.Mask != null || firm.Manufacturing?.Models.Count > 0)) return false;
        if (open) {
            int paid = GroupSetupCost + (device ? design.Cost : 0);
            int team = (studio.EmployeeCount - (firm?.EmpireHoldings.Sum(h => h.RetainedStaff) ?? 0)) / (1 + c.Divisions.Count);
            if (team < 5 || studio.Wallet.Available < paid || string.IsNullOrEmpty(region) ||
                c.SoldDivisions.Contains(kind) || c.Divisions.Exists(d => d.Kind == kind)) return false;
            studio.PostCash(-paid,StudioCashKind.Expense,device ? "group/hardware-design" : "group/setup",exact: -paid);
            if (device) {
                firm.ModelQuarter = design.Quarter;
                firm.ModelBlueprints[design.Quarter] = design.Board;
                firm.Price = design.Board.Price;
                firm.Performance = design.Performance;
            }
            c.Divisions.Add(new() { Kind = kind, Hub = region, Hubs = [region], Target = team });
            c.GroupDecision = new(month,IndustryGroupAction.Expand,kind,paid);
        } else {
            if (c.Divisions.Count <= 1 || c.GroupAccounts?.Any(r => r.Month == month - 1 && r.Department == kind && r.ConfirmedLossMonths >= 6) != true ||
                c.Divisions.Count(d => d.Kind == kind) != 1) return false;
            c.Divisions.RemoveAll(d => d.Kind == kind);
            c.GroupDecision = new(month,IndustryGroupAction.Close,kind,0);
        }
        SyncPopulationJobs(c,studio,firm);
        return true;
    }

    private static bool GroupGameSales(AIStudio studio,int month) => studio.Releases.Sum(title =>
        title.MarketSales?.Account?.GroupNetByMonth?.GetValueOrDefault(month) ?? 0m) > 0;

    private static double GroupReserve(double policy, double expense, double wages, double arrears, double debt) =>
        Math.Max(policy,Math.Max(expense,wages) * 3) + arrears + debt;

    private double GroupCashReserve(AIStudio studio,IndustryGroupAccount[] rows) =>
        GroupReserve(PopRules.ReservePerWorker * (double)studio.EmployeeCount,rows.Sum(r => r.Cost),
            (double)studio.MonthlyStaffCost,(double)studio.SeniorPayrollDue,(double)RivalResearchDebtDue(studio));

    internal decimal EcoResearchFreeCash(AIStudio studio)
    {
        if (studio is not { IsOperating: true } || PopulationCompany(studio.Name) is not { Id: > 0, InRestructuring: false } c ||
            CourtFrozen(c.Id) || ControlsCorporateStudio(studio)) return 0m;
        // Closing costs include setup/training already debited from the wallet. Only recurring spending needs cover.
        double expense = c.GroupAccounts?.Where(r => r.Month == GameMonth - 1).Sum(r => r.Cost - r.Investment) ?? 0;
        if (c.CashBook is {} cash) {
            for (int i = cash.Vouchers.Count - 1; i >= 0 && cash.Vouchers[i].Month >= GameMonth - 1; i--) {
                var v = cash.Vouchers[i];
                if (v.Month == GameMonth - 1 && v.Kind == StudioCashKind.Payroll && v.Source == "recruitment" && v.Amount < 0)
                    expense += v.Amount; // One-time posting and offer fees are not next month’s payroll.
            }
        }
        double reserve = GroupReserve(PopRules.ReservePerWorker * (double)studio.EmployeeCount,expense,
            (double)studio.MonthlyStaffCost,(double)studio.SeniorPayrollDue,(double)RivalResearchDebtDue(studio));
        if (EcoGameStartupProtected(studio)) return 0m; // The paid-in first-title commitment already owns these funds.
        return Math.Max(0m,studio.Wallet.Available - (decimal)Math.Ceiling(reserve));
    }

    internal bool EcoOpenResearchUnit(AIStudio studio,EmpireKind kind)
    {
        if (studio is not { IsOperating: true } || PopulationCompany(studio.Name) is not { Id: > 0, InRestructuring: false } c ||
            CourtFrozen(c.Id) || ControlsCorporateStudio(studio)) return false;
        if (CompetitorOperatesDepartment(c.Id,kind)) return true;
        if (kind is not (EmpireKind.Engine or EmpireKind.Software or EmpireKind.OS or EmpireKind.Compiler or EmpireKind.ArchitectureLab) ||
            c.GroupDecision?.Month == GameMonth || c.SoldDivisions.Contains(kind) || c.Divisions.Exists(d => d.Kind == kind) ||
            !CompetitorCanAcquireDepartment(c.Id,kind) || EcoResearchFreeCash(studio) < GroupSetupCost ||
            F17VendorBookings(c.Name) > 0 || !EcoResearchFunded(studio)) return false;
        string region = (c.RegisteredOffice ?? ResolveCompanyOffice(c)).Region;
        studio.PostCash(-GroupSetupCost,StudioCashKind.Expense,"group/research-setup",exact: -GroupSetupCost);
        c.Divisions.Add(new() { Kind = kind, Hub = region, Hubs = [region], Target = 1 });
        c.GroupDecision = new(GameMonth,IndustryGroupAction.Expand,kind,GroupSetupCost);
        SyncPopulationJobs(c,studio,FindRivalFirm(c.Name));
        return true;
    }

    // Eligibility only. No hiring, spending, board allocation or market mutation here.
    private bool CanSelfFundGameGroup(CompetitorLegalCompany company, AIStudio studio)
    {
        if (company.Asset != "studio" || company.InRestructuring || company.Founded + 6 > GameMonth ||
            studio is not { IsOperating: true } || company.GroupAccounts is not { Length: > 0 } rows ||
            rows[0].Month != GameMonth - 1 || !rows.Any(r => r.Department == EmpireKind.Games && r.Profit > 0 && r.Staff >= 10) ||
            rows.Sum(r => r.Profit) <= 0 || F17VendorBookings(company.Name) > 0) return false;
        if (!GroupGameSales(studio,GameMonth - 1)) return false;
        double reserve = GroupCashReserve(studio,rows);
        return (double)studio.Wallet.Available >= reserve + GroupSetupCost &&
            CompetitorConfig.Value.Wallet(studio.Money,studio.EmployeeCount) >= GroupSetupCost;
    }

    private void ApplyIndustryGroupInvestments(int promotedId = 0)
    {
        if (GameMonth < 2) return;
        var market = GroupMarket(GameMonth - 1);
        var committedNames = F17VendorOrders().Select(order => order.F17Vendor).ToHashSet(StringComparer.Ordinal);
        var gaps = Industry.EcoOrderFlows.Where(x => x.Month == GameMonth - 1).GroupBy(x => x.Kind)
            .ToDictionary(items => items.Key,items => items.Sum(x => x.Gap));
#if DEBUG
        bool traceGroup = Godot.OS.GetEnvironment("ECO_BASE_TRACE") == "1";
#endif
        foreach (var c in Population.Active) {
            if (promotedId != 0 && c.Id != promotedId) continue;
#if DEBUG
            if (traceGroup && c.Id > 0 && c.GroupAccounts?.Any(a => a.Month == GameMonth - 1 && a.Department == EmpireKind.Games && a.Profit > 0) == true)
                Godot.GD.Print("ECO_GROUP_GATE " + JsonSerializer.Serialize(new { GameMonth, c.Id, Tier = c.Tier.ToString(), c.SoftwareOnly,
                    c.Founded, c.InRestructuring, Scheduled = c.Id % 3 == GameMonth % 3, Firm = FindRivalFirm(c.Name) != null,
                    Staff = RivalStudio(c.Name)?.EmployeeCount, c.GroupDecision, market }));
#endif
            if (c.Id == 0 || c.InRestructuring ||
                c.Founded + 6 > GameMonth || c.Divisions.Count == 0 || promotedId == 0 && c.Id % 3 != GameMonth % 3 ||
                c.GroupDecision?.Month > GameMonth - 6 || c.GroupAccounts is not { Length: > 0 } rows ||
                rows[0].Month != GameMonth - 1 || !CanExecuteDiplomacyOrder(c.Id) ||
                RivalStudio(c.Name) is not { IsOperating: true } studio) continue;
            var firm = FindRivalFirm(c.Name);
            if (firm != null && firm.Parent.Length != 0) continue;
            bool committed = committedNames.Contains(c.Name);
            var exit = promotedId != 0 ? null : rows.Where(r => r.ConfirmedLossMonths >= 6 && r.Department != PopulationDepartment(c.Asset))
                .OrderBy(r => r.Profit).FirstOrDefault(r => GroupCanClose(c,firm,r.Department));
            if (exit != null && ExecuteGroupChange(c,studio,firm,GameMonth,exit.Department,committed,false)) continue;
            if (rows.Sum(r => r.Profit) <= 0) continue;
            double cash = (double)studio.Wallet.Available;
            double reserve = GroupCashReserve(studio,rows);
            int people = studio.EmployeeCount - (firm?.EmpireHoldings.Sum(h => h.RetainedStaff) ?? 0);
            int team = people / (1 + c.Divisions.Count);
            double wage = Math.Max(1,RivalRegionalStartingPay(studio));
            if (!committed && team >= 5 && c.Divisions.Count < 6 && !EcoVendorHasBusiness(c.Name) &&
                cash >= reserve + GroupSetupCost && CompetitorConfig.Value.Wallet(studio.Money,studio.EmployeeCount) >= GroupSetupCost) {
                string region = (c.RegisteredOffice ?? ResolveCompanyOffice(c)).Region;
                bool gameProfit = rows.Any(r => r.Department == EmpireKind.Games && r.Profit > 0 && r.Staff > 0) && GroupGameSales(studio,GameMonth - 1);
                if (firm != null && gameProfit && EcoCanResearch(studio) && !c.SoldDivisions.Contains(EmpireKind.Hardware) && !CompetitorOperatesDepartment(c.Id,EmpireKind.Hardware) &&
                    CompetitorCanAcquireDepartment(c.Id,EmpireKind.Hardware) && team >= PopRules.Founders) {
                    double funds = Math.Min(cash - reserve,CompetitorConfig.Value.Wallet(studio.Money,studio.EmployeeCount)) - GroupSetupCost;
                    var appraisal = HardwareVentureCandidates(GameMonth - 1, region, committedCapital: (decimal)Math.Min(funds, 1e15),
                        requireFirstModelPreload: false).FirstOrDefault();
#if DEBUG
                    if (traceGroup) Godot.GD.Print("ECO_GROUP_QUOTE " + JsonSerializer.Serialize(new { GameMonth, c.Id, region, team, cash, reserve, funds, Analysis = appraisal?.Analysis }));
#endif
                    var offer = appraisal?.Analysis.Viable == true && appraisal.Analysis.PaybackHeadroom >= GroupSetupCost ? appraisal : null;
                    if (offer != null) {
                        var quote = RivalBoardQuote(firm,offer.Design);
                        double designFee = Math.Ceiling(quote.Nre);
                        if (!quote.ThermalBlocked && !quote.VolumeBlocked && quote.Foundry is { GoodPerWafer: > 0 } &&
                            designFee > 0 && designFee <= int.MaxValue - GroupSetupCost && funds >= designFee + (double)offer.Analysis.BatchCash &&
                            ExecuteGroupChange(c,studio,firm,GameMonth,EmpireKind.Hardware,committed,true,region,
                                new(offer.Design,RivalQuarter,offer.Performance,(int)designFee))) continue;
                    }
                }
                var candidate = market.Where(p => (GroupService(p.Key) || p.Key is EmpireKind.OS or EmpireKind.Compiler) && CompetitorCanAcquireDepartment(c.Id,p.Key) &&
                    !c.SoldDivisions.Contains(p.Key) && !CompetitorOperatesDepartment(c.Id,p.Key))
                    .Where(p => p.Value > wage)
                    .OrderByDescending(p => gaps.GetValueOrDefault(p.Key)).ThenByDescending(p => p.Value).ThenBy(p => p.Key).FirstOrDefault();
                if (candidate.Value > 0 && EcoInvestmentViable(cash,reserve,GroupSetupCost,team * wage,team * candidate.Value,24)) {
                    if (ExecuteGroupChange(c,studio,firm,GameMonth,candidate.Key,committed,true,region)) continue;
                }
            }
            if (promotedId != 0 || !EcoCanResearch(studio)) continue;
            var best = rows.Where(r => r.Staff > 0 && r.Profit > 0).OrderByDescending(r => r.Profit)
                .FirstOrDefault(r => c.Divisions.Exists(d => d.Kind == r.Department && d.Staff > 0 && d.Knowledge < 1));
            if (best == null) continue;
            int fee = (int)Math.Min(GroupSetupCost,Math.Ceiling(wage * best.Staff));
            if (cash < reserve + fee || CompetitorConfig.Value.Wallet(studio.Money,studio.EmployeeCount) < fee ||
                !EcoInvestmentViable(cash,reserve,fee,0,best.Profit * .05,24)) continue;
            var unit = c.Divisions.Find(d => d.Kind == best.Department);
            studio.PostCash(-fee,StudioCashKind.Expense,"group/training",exact: -fee);
            unit.Knowledge = Math.Min(1,unit.Knowledge + .05);
            c.GroupDecision = new(GameMonth,IndustryGroupAction.Train,unit.Kind,fee);
        }
    }

    internal IEnumerable<EcoCostOffer> EcoGroupOffers(string business)
    {
        if (!HasIndustryCampaign || business is not ("rd" or "server" or "publish")) yield break;
        var kind = business switch { "rd" => EmpireKind.Engine, "server" => EmpireKind.Cloud, _ => EmpireKind.Store };
        if (Empire.Has(kind) || EmpireContext().AcquisitionRestrictsBusiness?.Invoke(kind) == true) yield break;
        int month = GameMonth;
        long monthly = (long)Math.Ceiling(5d * Employee.StartingPay(0));
        long revenue = (long)Math.Clamp(GroupMarket(Kernel.Month).GetValueOrDefault(kind) * 5,0,1e12);
        yield return new EcoCostOffer("group/" + kind,"invest",kind.ToString(),GroupSetupCost,monthly,revenue,24,
            () => HasIndustryCampaign && GameMonth == month && !Empire.Has(kind) && GovernanceCash >= GroupSetupCost && Empire.Found(EmpireContext(),kind))
            { Payroll = monthly * 24, Recurring = true, Work = 5, Source = "group" };
    }

    private static void ValidateIndustryGroups(IndustryCampaignData data,int month)
    {
        foreach (var company in data.Population.Active) {
            if (company.GroupAccounts is {} rows) {
                var kinds = new HashSet<EmpireKind>();
                if (rows.Length == 0 || rows.Any(r => r == null || r.Month <= 0 || r.Month > month || r.Month != rows[0].Month ||
                    !Enum.IsDefined(r.Department) || !kinds.Add(r.Department) || r.Staff < 0 || r.Investment < 0 ||
                    !double.IsFinite(r.Revenue) || !double.IsFinite(r.Cost) || !double.IsFinite(r.Investment) || !double.IsFinite(r.Profit) ||
                    r.ConfirmedLossMonths < 0 || r.ConfirmedLossMonths > r.LossMonths ||
                    !double.IsFinite(r.UnattributedRevenue) || r.UnattributedRevenue < 0 || r.UnattributedRevenue > Math.Max(0,r.Revenue) + .01 ||
                    r.LossMonths < 0 || r.LossMonths > r.Month || (r.LossMonths > 0) != (r.Profit < 0)))
                    throw new JsonException("Invalid group accounts");
            }
            if (company.GroupDecision is {} d && (company.Id == 0 || d.Month <= 0 || d.Month > month ||
                !Enum.IsDefined(d.Action) || !Enum.IsDefined(d.Department) || d.Paid < 0 ||
                (d.Action == IndustryGroupAction.Close) != (d.Paid == 0) || d.Action == IndustryGroupAction.Train && d.Paid > GroupSetupCost ||
                d.Action == IndustryGroupAction.Expand && (d.Department == EmpireKind.Hardware ? d.Paid <= GroupSetupCost : d.Paid != GroupSetupCost)))
                throw new JsonException("Invalid group decision");
        }
    }
}
