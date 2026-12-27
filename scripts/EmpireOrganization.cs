using System;
using System.Collections.Generic;
using System.Linq;

public sealed partial class EmpireState
{
    internal static double RegionalPayroll(int staff, double wageIndex, double principal, double stockPay = 0, double layoffScar = 0) =>
        staff * 850d * wageIndex * (1 + .65 * principal) * (1 - stockPay) * (1 + .12 * layoffScar);

    public int CutSequence {get;set;} public int UsedCompanyCuts {get;set;}
    public int LastCompanyShock {get;set;} = -12;
    public double ResearchResult {get;set;} public double ProcessLeak {get;set;} public int TalentPool {get;set;}
    public double EquipmentOrders {get;set;} public int EmbargoUntil {get;set;}
    public int Count(EmpireFrame f) => Divisions.Sum(d=>d.Staff) + (f.StudioHeadcount ?? f.StudioCrew);
    public bool IsDelegated(EmpireFrame f, EmpireDivision d) => !d.Zoom && (d.DelegationChoice ?? (d.Auto || Tier(f) == 3));
    public bool SetDelegation(EmpireFrame f, EmpireDivision d)
    {
        if (!Divisions.Contains(d)) return false;
        d.DelegationChoice = !IsDelegated(f, d);
        if (d.DelegationChoice == true) d.Zoom = false;
        return true;
    }
    public int Tier(EmpireFrame f) => Count(f)>=10000 ? 3 : Count(f)>=100 ? 2 : 1;
    public double Friction(EmpireFrame f, EmpireDivision d)
    {
        int people = Count(f);
        bool lead = HasLead(f, d);
        double spanFriction = people >= 40 ? TalentHrRules.ExcessSpanFriction(d.Staff, TalentHrRules.Span(lead ? 20 : 0)) : 0;
        double basis = Math.Clamp(.022 * Math.Log(1 + people / 500d) + .12 * d.Debt -
            (lead ? .05 : 0) - (f.Month < d.ReorgUntil ? .06 : 0) + spanFriction, 0, .65);
        return f.SpatialFriction?.Invoke(d,basis) ?? basis;
    }
    public double QuotaCap(EmpireFrame f) => f.Listed && f.Charter is {} terms ? terms.ExplorationCap :
        f.Listed && f.InvestorKpi ? EmpireExploration.BoardCap : .30;
    public double EffectiveQuota(EmpireFrame f, EmpireDivision d) => Math.Min(d.Quota, QuotaCap(f));
    public int MinimumRigor(EmpireFrame f) => f.Listed && f.Charter is {} terms ? terms.MinimumRigor : f.Listed || f.InvestorKpi ? 1 : 0;
    public int EffectiveRigor(EmpireFrame f, EmpireDivision d) => Math.Max(MinimumRigor(f), d.Rigor);
    public int MaintenanceStaff(EmpireDivision d) => d.Kind == EmpireKind.Software && Find(EmpireKind.Software) == d ? Products.Where(p => !p.Frozen).Sum(p => p.Locked) : 0;
    private int AfterMaintenance(EmpireDivision d) => Math.Max(0, d.Staff - MaintenanceStaff(d));
    public (double Delivery, double Protected) DivisionPeople(EmpireFrame f, EmpireDivision d)
    {
        var people = EmpireExploration.SplitStaff(AfterMaintenance(d), EffectiveQuota(f, d));
        // Studio employees have their own protected hours. Only their commercial hours can assist Games.
        double remaining = people.Delivery * (1 - (f.ResearchReservation?.Invoke(d.Kind) ?? 0));
        double climate = (f.ClimateLaborShare?.Invoke(d) ?? 1) * TalentHrRules.ScaleEfficiency(Count(f));
        return (remaining * climate + (d.Kind == EmpireKind.Games && Find(EmpireKind.Games) == d ? f.StudioCrew : 0), people.Protected * climate);
    }
    public int Available(EmpireFrame f, EmpireDivision d) => (int)Math.Floor(DivisionPeople(f, d).Delivery);
    public (double Delivery, double Protected) DivisionBudget(EmpireFrame f, EmpireDivision d)
    {
        int weights = Divisions.Sum(unit => unit.Weight);
        double cash = weights > 0 ? Math.Floor((double)Budget * d.Weight / weights) : 0;
        return EmpireExploration.Split(cash * d.BudgetEfficiency, EffectiveQuota(f, d));
    }
    internal static readonly IReadOnlyList<EmpireKind> PlayerDepartments = Array.AsReadOnly(new[] {
        EmpireKind.Games, EmpireKind.Engine, EmpireKind.OS, EmpireKind.Hardware, EmpireKind.Fab,
        EmpireKind.Cloud, EmpireKind.Store, EmpireKind.Legal, EmpireKind.Software, EmpireKind.Compiler,
        EmpireKind.AdvancedPackaging, EmpireKind.ArchitectureLab });

    private void EnsureDivisionIds()
    {
        DivisionSequence = Math.Max(DivisionSequence, Divisions.Select(d => d.Id).DefaultIfEmpty(0).Max());
        foreach (var division in Divisions.Where(d => d.Id == 0)) division.Id = checked(++DivisionSequence);
    }

    private bool OwnsDivisionAsset(EmpireDivision d, EmpireAsset asset) => asset.Kind == d.Kind &&
        (asset.DivisionId == 0 ? Find(d.Kind) == d : asset.DivisionId == d.Id);

    public Dictionary<int, EmpireDivisionDirection> ProductDirections { get; set; } = new();
    internal EmpireDivisionDirection ProductDirection(EmpireDivision division)
    {
        EnsureDivisionIds();
        if (!ProductDirections.TryGetValue(division.Id, out var direction)) ProductDirections[division.Id] = direction = new();
        return direction;
    }

    public Dictionary<int, List<EmpireRoute>> MergedRoutes { get; set; } = new();
    public Dictionary<int, List<EmpireCommission>> MergedCommissions { get; set; } = new();

    internal IEnumerable<EmpireRoute> ActiveRoutes(EmpireDivision d) =>
        (d.Route == null ? Enumerable.Empty<EmpireRoute>() : new[] { d.Route }).Concat(
            MergedRoutes.TryGetValue(d.Id, out var routes) ? routes : Enumerable.Empty<EmpireRoute>());

    internal IEnumerable<EmpireCommission> ActiveCommissions(EmpireDivision d) =>
        (d.Commission == null ? Enumerable.Empty<EmpireCommission>() : new[] { d.Commission }).Concat(
            MergedCommissions.TryGetValue(d.Id, out var orders) ? orders : Enumerable.Empty<EmpireCommission>());

    public bool CanMergeDivisions(EmpireDivision target, EmpireDivision source) => target != source &&
        target != null && source != null && Divisions.Contains(target) && Divisions.Contains(source) && target.Kind == source.Kind;

    public bool MergeDivisions(EmpireFrame f, EmpireDivision target, EmpireDivision source)
    {
        if (!CanMergeDivisions(target, source)) return false;
        EnsureDivisionIds();
        for (int i = 0; i < Assets.Count; i++)
            if (OwnsDivisionAsset(source, Assets[i])) Assets[i] = Assets[i] with { DivisionId = target.Id };
        for (int i = 0; i < Layoffs.Count; i++)
            if (Layoffs[i].DivisionId == source.Id) Layoffs[i] = Layoffs[i] with { DivisionId = target.Id };
        int staff = target.Staff + source.Staff;
        if (staff > 0) {
            target.Debt = (target.Debt * target.Staff + source.Debt * source.Staff) / staff;
            target.Principal = (target.Principal * target.Staff + source.Principal * source.Staff) / staff;
        }
        target.Staff = staff;
        target.Target = (int)Math.Min(200000L, (long)target.Target + source.Target);
        target.Knowledge = Math.Max(target.Knowledge, source.Knowledge);
        target.Labs = Math.Min(1, target.Labs + source.Labs);
        target.PatentHistory = Math.Max(target.PatentHistory, source.PatentHistory);
        target.Compliance += source.Compliance;
        target.PackageStudy ??= source.PackageStudy;
        if (ProductDirections.Remove(source.Id, out var direction) &&
            (!ProductDirections.TryGetValue(target.Id, out var currentDirection) || currentDirection.IsDefault))
            ProductDirections[target.Id] = direction;
        var routes = ActiveRoutes(target).Concat(ActiveRoutes(source)).ToList();
        var orders = ActiveCommissions(target).Concat(ActiveCommissions(source)).ToList();
        target.Route = orders.Count == 0 ? routes.FirstOrDefault() : null;
        target.Commission = orders.FirstOrDefault();
        MergedRoutes.Remove(source.Id);
        MergedRoutes.Remove(target.Id);
        MergedCommissions.Remove(source.Id);
        MergedCommissions.Remove(target.Id);
        if (routes.Count > (target.Route == null ? 0 : 1))
            MergedRoutes[target.Id] = routes.Skip(target.Route == null ? 0 : 1).ToList();
        if (orders.Count > 1) MergedCommissions[target.Id] = orders.Skip(1).ToList();
        target.Success += source.Success;
        target.Failed += source.Failed;
        target.ExecutedDeliveries += source.ExecutedDeliveries;
        target.FulfilledOrders += source.FulfilledOrders;
        target.LastFulfilled = Math.Max(target.LastFulfilled, source.LastFulfilled);
        target.Hubs = target.Hubs.Union(source.Hubs, StringComparer.Ordinal).ToList();
        if (!target.NamedDirection && source.NamedDirection) {
            target.NamedDirection = true;
            target.NamedLeadId = source.NamedLeadId;
        }
        if (Find(target.Kind) == source) {
            int index = Divisions.IndexOf(source);
            Divisions.Remove(target);
            Divisions[index] = target;
        } else Divisions.Remove(source);
        f.MergeCampusDivisions?.Invoke(target, source);
        Note(f.Month, EmpireSeverity.Chronicle, "merge", target.Kind.ToString(), target.Staff);
        return true;
    }

    public bool Found(EmpireFrame f, EmpireKind kind)
    {
        if (!PlayerDepartments.Contains(kind) || f.AcquisitionRestrictsBusiness?.Invoke(kind) == true || !f.Pay(15000,"software")) return false;
        EnsureDivisionIds();
        var division = new EmpireDivision { Kind = kind, Target = 5, Id = checked(++DivisionSequence) };
        Divisions.Add(division); PendingOpex+=15000;
        f.HouseCampusDivision?.Invoke(division);
        Note(f.Month,EmpireSeverity.Chronicle,"found",kind.ToString()); return true;
    }
    public bool Policy(EmpireFrame f, EmpireDivision d, int rigor, double quota)
    {
        if (!Divisions.Contains(d) || rigor is <0 or >2 || !EmpireExploration.Valid(quota) ||
            (rigor < MinimumRigor(f) || quota != d.Quota && quota > QuotaCap(f))) return false;
        if (rigor > d.Rigor)
        {
            d.Debt += .06 * (f.CampusDebtMultiplier?.Invoke(d) ?? 1);
            StandingDelta -= 1;
            d.Staff -= (int)Math.Floor(EmpireExploration.SplitStaff(AfterMaintenance(d), EffectiveQuota(f, d)).Delivery / 30);
        }
        if(d.Rigor==2 && (rigor<2 || quota>d.Quota)) d.TrustUntil=f.Month+21;
        d.Rigor=rigor; d.Quota=quota; return true;
    }
    public bool Reallocate(EmpireFrame f, EmpireDivision d, int weight)
    {
        if(!Divisions.Contains(d) || weight is <0 or >10 || d.Weight==weight) return false;
        // Only the increased slice loses efficiency. Keep the haircut through the remaining fiscal year.
        if(f.Month%12!=0 && weight>d.Weight) d.BudgetEfficiency=(d.Weight*d.BudgetEfficiency+(weight-d.Weight)*.82)/weight;
        d.Weight=weight; return true;
    }
    public bool GrantDirection(EmpireFrame f,EmpireDivision d,bool assign){
        if(!Divisions.Contains(d)||assign && Divisions.Count(x=>x.NamedDirection)>=f.NamedLeads)return false;
        int id=assign?f.AdviserIds.FirstOrDefault(i=>Divisions.All(unit=>unit.NamedLeadId!=i)):0;
        if(assign && f.AdviserIds.Count>0 && id==0)return false;
        d.NamedDirection=assign;d.NamedLeadId=id;return true;
    }
    private bool HasLead(EmpireFrame f,EmpireDivision d)=>d.NamedDirection && (d.NamedLeadId==0 || f.AdviserIds.Contains(d.NamedLeadId)) && Divisions.Where(x=>x.NamedDirection).OrderBy(x=>x.Kind).Take(f.NamedLeads).Contains(d);
    public bool TakeControl(EmpireDivision d)
    {
        if(!Divisions.Contains(d)) return false;
        d.Zoom=!d.Zoom; return true;
    }
    public bool StartRoute(EmpireFrame f, EmpireDivision d, bool frontier, bool parallel=false)
    {
        if (!CanStartRoute(f, d, frontier, parallel)) return false;
        double quota = frontier ? EffectiveQuota(f, d) : 0;
        int id = ++Serial;
        double variance = .27 * (1 - .30 * d.Knowledge) * (HasLead(f, d) ? .8 : 1) * (1 - .5 * quota);
        double scope = frontier ? 3 * (1 + quota * (2 - EffectiveRigor(f, d)) / 2) : 1;
        d.Route = new() { Id = id, Frontier = frontier, Difficulty = RouteDraw(f.Seed, id, 1, variance),
            Alternate = parallel ? RouteDraw(f.Seed, id, 3, variance) : 0, Target = scope };
        Note(f.Month,EmpireSeverity.Chronicle,"project",d.Kind.ToString(),id); return true;
    }
    public bool CanStartRoute(EmpireFrame f, EmpireDivision d, bool frontier, bool parallel = false)
    {
        if (!Divisions.Contains(d) || ActiveRoutes(d).Any() || ActiveCommissions(d).Any() || d.Weight == 0 || Budget <= 0) return false;
        var people = DivisionPeople(f, d);
        double total = people.Delivery + people.Protected;
        if (!frontier) return !parallel && people.Delivery >= 3;
        return total >= 12 && (EffectiveQuota(f, d) == 0 || people.Protected > 0) &&
            (!parallel || d.Zoom && Tier(f) == 3 && total >= 24);
    }
    public bool InvestLab(EmpireFrame f, EmpireDivision d)
    {
        if(!Divisions.Contains(d) || d.Labs>=1 || !f.Pay(40000,"division_capex")) return false;
        Assets.Add(new(d.Kind,EmpireAssetClass.Equipment,40000,f.Month,d.Hub,d.Id)); PendingCapex+=40000;
        d.Labs=Math.Min(1,d.Labs+.15); return true;
    }
    public double SalePrice(EmpireFrame f, EmpireDivision d) => Assets.Where(a=>OwnsDivisionAsset(d,a)).Sum(a=>BookValue(a,f.Month)) +
        4000*d.Success+12000*d.Knowledge-35000*d.Debt-d.Compliance-(d.Kind==EmpireKind.Software && Find(d.Kind)==d ? Products.Sum(p=>p.Locked*1500+Y2kExposure(f,p)):0);
    public bool DisposeDivision(EmpireFrame f, EmpireDivision d, bool sell, EmpireTerms terms, EmpireSaleOffer offer = null)
    {
        if (!Divisions.Contains(d) || d.Kind==EmpireKind.Legal && Cases.Count>0) return false;
        double quote = 0;
        if (sell) {
            offer ??= f.DivestitureOffers?.Invoke(d).FirstOrDefault();
            quote = offer?.Amount ?? SalePrice(f,d);
            bool accepted = offer == null ? f.AcceptDivestiture?.Invoke(d,quote) == true : f.CloseDivestitureOffer?.Invoke(d,offer) == true;
            if (!accepted) return false;
        }
        if(!sell && d.Staff>0 && !Layoff(f,d,d.Staff,terms)) return false;
        if(quote>0) f.Receive(quote,"division_sale");
        if(d.Kind==EmpireKind.Software && Find(d.Kind)==d){ if(!sell) StandingDelta-=Products.Count; Products.Clear(); }
        if(d.Kind==EmpireKind.Cloud && Find(d.Kind)==d){ HostingOrders.Clear(); CloudClients=0; CloudStage=0; CloudRegion="NA"; }
        if(d.Kind==EmpireKind.Legal && !Divisions.Any(other => other != d && other.Kind == d.Kind)) { StandardHolder=false; LegalTutor=false; }
        if(sell) f.DivestitureClosed?.Invoke(quote);
        if(sell && quote<0) Antitrust=Math.Min(1,Antitrust+.1);
        Assets.RemoveAll(a=>OwnsDivisionAsset(d,a)); Divisions.Remove(d);
        ProductDirections.Remove(d.Id);
        MergedRoutes.Remove(d.Id);
        MergedCommissions.Remove(d.Id);
        f.VacateCampusDivision?.Invoke(d);
        Note(f.Month,EmpireSeverity.Chronicle,sell?"sold":"dissolved",d.Kind.ToString(),quote); return true;
    }
    public static double Severance(int staff, EmpireTerms terms) => EmployeeStaffingCosts.Severance(staff, terms);
    public long QuoteLayoff(EmpireFrame f, EmpireDivision d, int amount, EmpireTerms terms) =>
        EmployeeStaffingCosts.Severance(amount, terms, EmpireLegalRules.For(f.Year, d?.Hub ?? f.LegalRegion, Count(f)));

    public bool Layoff(EmpireFrame f, EmpireDivision d, int amount, EmpireTerms terms)
    {
        if(!Divisions.Contains(d) || amount<=0 || amount>d.Staff || !Enum.IsDefined(terms)) return false;
        long compensation = QuoteLayoff(f, d, amount, terms);
        if(!f.Pay(compensation,"salary")) return false;
        PendingOpex+=compensation;
        RecordCut(f,d,amount,terms,Count(f),d.Staff);
        d.Staff-=amount; d.Target=Math.Min(d.Target,d.Staff);return true;
    }
    public void RecordCut(EmpireFrame f,EmpireDivision d,int amount,EmpireTerms terms,int companyBefore,int unitBefore) =>
        RecordCut(f, d, d.Kind, amount, terms, companyBefore, unitBefore);
    public int UnassignedUsedCuts { get; set; }
    public void RecordCut(EmpireFrame f, EmpireKind kind, int amount, EmpireTerms terms, int companyBefore, int unitBefore) =>
        RecordCut(f, Find(kind), kind, amount, terms, companyBefore, unitBefore);

    private void RecordCut(EmpireFrame f, EmpireDivision d, EmpireKind kind, int amount, EmpireTerms terms, int companyBefore, int unitBefore)
    {
        Layoffs.RemoveAll(x => x.Month <= f.Month - EmpireLegalRules.LayoffWindowMonths);
        Layoffs.Add(new(f.Month,kind,amount,companyBefore,unitBefore,++CutSequence,d?.Id ?? 0) { CountedInWave = false });
        // Older saves recorded consumed cohorts through company and division sequence markers.
        var company = Layoffs.Where(x => !(x.CountedInWave ??
            (x.Sequence <= Math.Max(UsedCompanyCuts, Find(x.Kind)?.UsedCuts ?? UnassignedUsedCuts)))).ToArray();
        var unit = company.Where(x => x.DivisionId == 0 ? x.Kind == kind && Find(kind) == d : x.DivisionId == d?.Id).ToArray();
        int companyBaseline = company.Max(x => x.CompanyBefore);
        int divisionCompanyBaseline = unit.Max(x => x.CompanyBefore);
        bool total = EmpireLegalRules.For(f.Year, f.LegalRegion, companyBaseline)
            .IsCompanyWave(company.Sum(x => (long)x.Count), companyBaseline);
        bool local = EmpireLegalRules.For(f.Year, d?.Hub ?? f.LegalRegion, divisionCompanyBaseline)
            .IsDivisionWave(unit.Sum(x => (long)x.Count), unit.Max(x => x.UnitBefore));
        TalentPool+=amount;TalentUntil=Math.Max(TalentUntil,f.Month+18);
        if(total || local){
            var wave = total ? company : unit;
            int displaced = wave.Sum(x => x.Count);
            var consumed = wave.Select(x => x.Sequence).ToHashSet();
            for (int i = 0; i < Layoffs.Count; i++)
                if (consumed.Contains(Layoffs[i].Sequence)) Layoffs[i] = Layoffs[i] with { CountedInWave = true };
            if (total) LastCompanyShock = f.Month;
            if (d != null) d.LastShock = f.Month;
            int duration=terms switch{EmpireTerms.Minimum=>48,EmpireTerms.Standard=>24,_=>12};
            Scar=Math.Min(3,Scar+duration/60d); ScarUntil=Math.Max(ScarUntil,f.Month+duration); StandingDelta-=duration/8d;
            if(kind is EmpireKind.Fab or EmpireKind.OS or EmpireKind.Hardware && terms!=EmpireTerms.Buyout) ProcessLeak=Math.Min(1,ProcessLeak+Math.Min(.12,displaced*.001));
            int stars=Math.Min(3,1+displaced/1000); Alumni.Add(new(f.Month,kind,displaced,terms,stars) { DepartmentKnowledge=d?.Knowledge, ArchitectureKnowledge=f.ArchitecturePerformance });
            if(Has(EmpireKind.OS)||Has(EmpireKind.Store)) LockIn=Math.Min(1,LockIn+Math.Log(1+displaced)*.003);
            Note(f.Month,EmpireSeverity.Chronicle,"alumni",kind.ToString(),displaced);
        }
    }
    private void OrganizationMonth(EmpireFrame f, ref double opex)
    {
        if(f.Month>=ScarUntil) Scar=0;
        Layoffs.RemoveAll(x => x.Month <= f.Month - EmpireLegalRules.LayoffWindowMonths);
        int weights=Divisions.Sum(d=>d.Weight), total=Count(f);
        foreach(var d in Divisions.OrderBy(d=>d.Kind)){
            if(f.Month%12==0) d.BudgetEfficiency=1;
            int room=Math.Max(0,200000-total);
            int hires=Math.Min(room,Math.Max(0,(int)Math.Ceiling((d.Target-d.Staff)*Math.Clamp(f.Reputation * (f.CampusHiringFactor?.Invoke(d) ?? 1) / 65,.3,1.3)/(3*(1+Scar)))));
            if (f.CampusHiringBlocked?.Invoke(d) == true) hires=0;
            double wageIndex=f.WorkplaceWageIndex?.Invoke(d) ?? f.Rules.Regions.First(r=>r.Id==d.Hub).Labor;
            double stockPay = f.Listed ? Sbc : 0;
            double wage = RegionalPayroll(1, wageIndex, d.Principal, stockPay, Scar);
            double employerCost = wage + (f.F19EmployerContribution?.Invoke(wage, d.Hub) ?? 0);
            double payroll = (d.Staff + hires) * employerCost;
            bool paidPayroll = payroll <= 0 || f.Pay(payroll, "salary");
            if (!paidPayroll) { Arrears += d.Staff * employerCost; hires=0; StandingDelta-=.4; }
            else { d.Staff+=hires; total+=hires; if (hires > 0) f.HiringSignal?.Invoke(d.Kind); }
            opex += d.Staff * employerCost;
            double spend=weights>0 ? Math.Floor((double)Budget*d.Weight/weights) : 0;
            if(spend>0 && !f.Pay(spend,"industry_budget")) spend=0;
            opex += spend;
            double quota = EffectiveQuota(f, d);
            int rigor = EffectiveRigor(f, d);
            var cash = EmpireExploration.Split(spend * d.BudgetEfficiency, quota);
            var people = DivisionPeople(f, d);
            // Quarterly demand cannot repurpose the protected share. It learns even while the division delivers a product.
            d.Funding.Add(cash.Delivery + cash.Protected);
            if (d.Funding.Count > 36) d.Funding.RemoveAt(0);
            if (paidPayroll && spend > 0)
            {
                double steady = d.Funding.Sum() / 36;
                double commercial = people.Delivery > 0 ? Math.Log(1 + steady * (1 - quota) / 10000) : 0;
                double exploration = Math.Min(1, people.Protected / 3) * Math.Log(1 + cash.Protected / 10000) *
                    (1 + d.Labs) * (f.Month < d.TrustUntil ? .55 : 1);
                double evidence = (commercial + exploration) * (1 + d.Principal) * (1 + Math.Log(1 + d.Success + .5 * d.Failed));
                d.Knowledge += .001 * Math.Min(1000, evidence) * (1 - d.Knowledge);
                if (evidence > 0 && d.PatentHistory < 1 && f.Month % 3 == 0) f.PatentSignal?.Invoke(d.Kind);
                d.PatentHistory = Math.Min(1, d.PatentHistory + evidence * (Has(EmpireKind.Legal) ? .002 : .00025));
            }
            if(IsDelegated(f,d) && paidPayroll && spend>0){
                if (d.Route == null && d.Commission == null && f.Month >= d.NextCycle)
                {
                    var proposals = Proposals(f, d).Where(proposal => CanStartRoute(f, d, proposal.Frontier));
                    var choice = d.Strategy == EmpireStrategy.Delivery ? proposals.FirstOrDefault() : proposals.LastOrDefault();
                    if (choice != null) Approve(f, d, choice);
                }
                if(d.Commission==null && Tier(f)==3 && d.Kind==EmpireKind.Fab && f.Month%12==0 && f.ProcureEquipment!=null && f.LiquidCash>1000000)
                    BuyPlant(f,d,EmpireAssetClass.Equipment,d.Hub);
                if(d.Commission==null && Tier(f)==3 && d.Kind==EmpireKind.Cloud && CloudLoad>.9 && f.Month%3==0 && f.LiquidCash>1000000)
                    ExpandCloud(f,d.Hub,Math.Max(1,CloudStage));
            }
            double crowdLoss = d.CampusTurnoverRemainder + (f.CampusTurnover?.Invoke(d) ?? 0);
            int crowdExits = (int)Math.Floor(crowdLoss);
            d.CampusTurnoverRemainder = crowdLoss - crowdExits;
            int rigorExits = rigor == 2 && f.Month % 3 == 0 ? (int)(EmpireExploration.SplitStaff(AfterMaintenance(d), quota).Delivery / 80 * (f.CampusBurnFactor?.Invoke(d) ?? 1)) : 0;
            int burned = Math.Min(d.Staff, crowdExits + rigorExits);
            if (burned > 0) {
                d.Staff -= burned; total -= burned; StandingDelta -= .12;
                people = DivisionPeople(f, d);
            }

            if (!paidPayroll) continue;
            var routes = ActiveRoutes(d).ToArray();
            var readyOrders = new List<EmpireCommission>();
            foreach (var r in routes)
            {
                if (r.TechnologyId is { } pendingTechnology && f.CanProveTechnology?.Invoke(pendingTechnology) == false) continue;
                bool protectedRoute = r.Frontier && quota > 0;
                int laneCount = routes.Count(route => (route.Frontier && quota > 0) == protectedRoute);
                double routeCash = (protectedRoute ? cash.Protected : cash.Delivery) / laneCount;
                double routePeople = (protectedRoute ? people.Protected : people.Delivery) / laneCount;
                if (routeCash <= 0 || routePeople <= 0) continue;
                double secondCost = (protectedRoute ? spend * quota : spend) / laneCount;
                bool paired = r.Alternate > 0 && f.Pay(secondCost, "industry_budget");
                if (paired) { opex += secondCost; routePeople *= .5; }
                double effort = Math.Min(Math.Pow(routeCash / 10000, .66), routePeople / 12d) * (1 - Friction(f, d)) * (.85 + .15 * rigor);
                double work = effort * (1 + d.Knowledge) * (1 + d.Labs) * .09;
                if (d.Kind == EmpireKind.Hardware) work *= SoftwareEffect(1, 1.20, SoftwareHookGrade(f.Rules, "tapeout"));
                if (d.Kind == EmpireKind.Engine) work *= SoftwareEffect(1, 1.12, SoftwareHookGrade(f.Rules, "assets"));
                if(d.Hub=="EU" && d.Kind==EmpireKind.Engine || d.Hub=="NA" && r.Frontier)work*=1.06;
                if (r.Frontier)
                    work *= (protectedRoute ? 1 : .12) * (f.Month < d.TrustUntil ? .55 : 1) * (d.Zoom ? 1 : .5);
                if(Cases.Any(c=>c.Mad)) work*=.75;
                r.Progress+=work/r.Difficulty; if(paired) r.SecondProgress+=work/r.Alternate;
                double progress=Math.Max(r.Progress,r.SecondProgress);
                if(!r.Reviewed && progress>=r.Target*.5){
                    r.Reviewed=true; if(HasLead(f,d)) r.Difficulty=1+(r.Difficulty-1)*.8;
                    if(r.Frontier && r.Difficulty>1.22 && d.Labs<.4){r.Progress*=.45; d.Failed++; Note(f.Month,EmpireSeverity.Brief,"rework",d.Kind.ToString());}
                }
                if(progress<r.Target || Math.Max(r.Progress,r.SecondProgress)<r.Target) continue;
                if (r.TechnologyId is { } technology && f.DeliverTechnology != null)
                    f.DeliverTechnology(technology, r.Id);
                d.DeliveredBom=r.Bom;d.DeliveredPerformance=r.Performance;d.Success++; d.Debt=Math.Clamp(d.Debt+(1-d.Rigor)*.03*(d.Rigor < 1 ? f.CampusDebtMultiplier?.Invoke(d) ?? 1 : 1),0,2); ResearchResult+=r.Frontier?.06:.015;
                bool commissioned = d.UsesCommission && IsDelegated(f, d);
                if (commissioned) readyOrders.Add(new(r.Id, f.Month));
                Note(f.Month, EmpireSeverity.Chronicle, commissioned ? "design_ready" : "delivered", d.Kind.ToString(), r.Id);
                if (d.Route == r) d.Route = null;
                else if (MergedRoutes.TryGetValue(d.Id, out var merged)) merged.Remove(r);
                d.NextCycle = f.Month + 1;
            }
            if (MergedRoutes.TryGetValue(d.Id, out var remaining) && remaining.Count == 0) MergedRoutes.Remove(d.Id);
            foreach (var order in readyOrders)
            {
                if (d.Commission == null && d.Route == null) d.Commission = order;
                else {
                    if (!MergedCommissions.TryGetValue(d.Id, out var pending)) MergedCommissions[d.Id] = pending = new();
                    pending.Add(order);
                }
            }
        }
    }
}
public sealed record EmpireProposal(bool Frontier,string Zh,string En,int Months,double Bom,double Performance,double Work);
public sealed partial class EmpireState
{
    public IEnumerable<EmpireProposal> Proposals(EmpireFrame f,EmpireDivision d){
        double redesign=Math.Pow(.85,d.Revision);int delay=d.Revision*2;
        yield return new(false,"量产方案","Production",6+delay,.90*redesign,1.03,.8+delay*.05);
        yield return new(false,"性能方案","Performance",10+delay,1.07*redesign,1.15,1.15+delay*.05);
        if(Tier(f)>=2 || d.Zoom)yield return new(true,"预研试产","Pilot",18+delay,1.30*redesign,1.45,3+delay*.05);
    }
    public bool Approve(EmpireFrame f,EmpireDivision d,EmpireProposal proposal){
        if(!Proposals(f,d).Contains(proposal)||!StartRoute(f,d,proposal.Frontier))return false;
        d.Route.Target *= proposal.Work / (proposal.Frontier ? 3 : 1);d.Route.Bom=proposal.Bom;d.Route.Performance=proposal.Performance;d.Revision=0;return true;
    }
    public bool Reorganize(EmpireFrame f,EmpireDivision d){
        if(!Divisions.Contains(d)||Count(f)<10000||f.Month<d.ReorgMonth+24||!f.Pay(25000,"salary"))return false;
        d.ReorgMonth=f.Month;d.ReorgUntil=f.Month+24;d.Debt*=.7;PendingOpex+=25000;StandingDelta-=2;return true;
    }
    public bool OpenHub(EmpireFrame f,EmpireDivision d,string region){
        if(!Divisions.Contains(d)||!f.Rules.Regions.Any(r=>r.Id==region)||d.Hubs.Contains(region)||!f.Pay(30000,"division_capex"))return false;
        d.Hubs.Add(region);PendingCapex+=30000;Assets.Add(new(d.Kind,EmpireAssetClass.Shell,30000,f.Month,region,d.Id));return true;
    }
    public bool EdaEmbargo(EmpireFrame f){if(!ActiveHook(f,"tapeout")||EmbargoStart>=0)return false;
        EmbargoStart=f.Month;EmbargoUntil=f.Month+48;Antitrust=Math.Min(1,Antitrust+.2);StandingDelta-=2;return true;}
}
