using System;
using System.Collections.Generic;
using System.Linq;

public partial class IndustryCampaignData { public EmpireState Empire {get;set;}=new(); }
public partial class GameManager
{
    private EmpireState Empire => Industry.Empire ??= new();
    private static Lazy<EmpireScenario> EmpireRules=new(()=>EmpireScenario.Load(Godot.FileAccess.GetFileAsString("res://scripts/EmpireScenario.json")));
    // Called by the scenario loader after mod order is resolved and before starting a new campaign.
    internal static void LoadEmpireScenario(string json){var rules=EmpireScenario.Load(json);EmpireRules=new(()=>rules);}
    internal EmpireKind[] EmpireDesktopDivisions()=>HasIndustryCampaign ? Empire.Divisions.OrderBy(d=>d.Kind).Select(d=>d.Kind).ToArray() : Array.Empty<EmpireKind>();

    private static void ProjectLegacyEmpireSoftware(WorldTechState state, EmpireState empire)
    {
        if (empire?.Products == null) return;
        foreach (var product in empire.Products)
        {
            var definition = EmpireRules.Value.Products.FirstOrDefault(prototype => prototype.Id == product.Id);
            if (definition == null || WorldTechCatalog.PrerequisitesFor(definition.RequiredTech) == null) continue;
            state.Record(new(definition.RequiredTech, PlayerTechCompany, WorldTechEvidenceKind.Legacy,
                "legacy_software_launch", null, "legacy/software/" + product.Id));
        }
    }
    private bool CanProveEmpireTechnology(string id) =>
        WorldTechCatalog.PrerequisitesFor(id) is { } needs && needs.All(WorldTechnology.IsAvailable);

    private EmpireFrame EmpireContext()
    {
        int closed=GameMonth-1; var units=Hardware.Products.Where(p=>p.LastSale?.Month==GameMonth).ToArray();
        double hardware=units.Sum(p=>p.LastSale.HardwareGross);
        double physical=_devMgr.ReleasedGameSources().Where(p=>p.Platform is Platform.All or Platform.Console && CommerceMedium(p)!="download")
            .Sum(p=>Math.Max(0,p.Market?.Receipts.LastOrDefault(r=>r.Month==closed)?.Net??0))*(1-Distribution.LastShare);
        // Tenant companies can rent capabilities already shipping in rival machines.
        int externalGeneration = MarketRivals.Firms.Where(IndependentRival)
            .SelectMany(firm => firm.ShippedModels.Where(model => model.Value.Players > 0)
                .Select(model => firm.ModelBlueprints.GetValueOrDefault(model.Key)?.Architecture ?? 1))
            .DefaultIfEmpty().Max();
        bool tenant=!Empire.Has(EmpireKind.OS);
        var f=new EmpireFrame { Month=GameMonth,Year=IndustryYear,LegalRegion=HomeRegion,Seed=Crisis.Seed!=0?Crisis.Seed:MarketRivals.Seed,
            IsTechnologyAvailable=WorldTechnology.IsAvailable, ResearchReservation=ResearchDivisionReserved,
            SoftwareTechnologyGrade=id => OwnedSoftwareTechnologyGrade(PlayerTechCompany, id),
            ShipSoftwareTechnology=(product, tech) => RecordEnterpriseSoftwareShipment(PlayerTechCompany, product, tech),
            SoftwareDateDigits=id => WorldTechnology.DateStandard(PlayerTechCompany, "enterprise/" + id),
            CanResearchTechnology=id => !WorldTechnology.HasAcquired(PlayerTechCompany, id) && CanProveEmpireTechnology(id),
            CanProveTechnology=CanProveEmpireTechnology,
            DeliverTechnology=(id, project) => WorldTechnology.Record(new(id, PlayerTechCompany, WorldTechEvidenceKind.Actual,
                "player_research", GameMonth, FormattableString.Invariant($"software_prototype/{project}"))),
            Rules=OpeningRegionalRules,RegionalDemand=EconomyDemand,MemoryIndex=id=>EconomyQuote(id,WorldEconomy.Product.Chips),TradeRisk=EconomicTradeRisk,StudioHeadcount=_empMgr.Employees.Count,StudioCrew=(int)Math.Floor(Math.Max(0, EmpireExploration.SplitStaff(_empMgr.Employees.Sum(e => WorkplaceRate(e, SkillType.Program)) * IndustryServiceLifeResearchShare, StudioExplorationQuota(IndustryDepartment.Production)).Delivery - _empMgr.Employees.Sum(e=>StudioResearchNet(e)*ResearchEmployeeReserved(e)))),NamedLeads=_empMgr.Employees.Count(e=>e.CanMentor||e.IsChiefArchitect),
            Listed=_devMgr.IsListed,Charter=_issuer?.Charter,InvestorKpi=IndustryExplorationKpiLocked,Debt=Math.Max(0,IndustryCompanyDebt-Empire.RescueDebt-Empire.Arrears),Reputation=Gov.EmployerStanding,SharePrice=_devMgr.SharePrice,
            PhysicalRevenue=physical,TotalRevenue=Math.Max(physical,Math.Max(0,_devMgr.MonthlyProfitLog.LastOrDefault().revenue)),
            HardwareRevenue=hardware + Channels.F13Wholesale.Where(r => r.Month == closed).Sum(r => r.Revenue),
            HardwareCost=units.Sum(p=>IndustryHardwareMarkets.SettledBasis(p, p.LastSale)+p.LastSale.WriteDown) +
                Channels.F13Wholesale.Where(r => r.Month == closed).Sum(r => r.Basis) +
                Channels.F13BadDebts.Where(r => r.Month == closed).Sum(r => r.Amount) +
                Hardware.Products.Sum(p => p.F13Service.Retail.Where(b => b.Month == closed).Sum(b => b.WarrantyReserve)),
            ResolveHardwareIncident=recall => ResolveHardwareDefect(HardwareDefectModel,recall),
            Broadband=EraOnline,Payments=DigitalPaymentsAvailable,Isolation=IndustryOsIsolation || tenant && WorldTechnology.IsAvailable("os.Ring"),
            VirtualHardware=IndustryOsVirtualization || tenant && WorldTechnology.IsAvailable("os.Virtual"),Tensor=CommerceHasGpuCluster,
            OemReady=IndustryOsOemReady, SecureKernel=IndustryOsSecurity, EnterpriseReach=IndustryOsEnterpriseReach, EnterpriseBidCompetition=EnterpriseEntrantCompetition(), LiquidCash=GovernanceCash,
            ArchitecturePerformance=IndustryTech.ArchitecturePerformance, Architecture=Math.Max(QualifiedHardwareGeneration,externalGeneration),Compiler=PublishedCompilerAvailable,
            ShippedServer=Hardware.Products.Any(p=>p.ShippedUnits>0 && p.Blueprint.Form==IndustryDevice.BaseStation),
            EfficientServer=Hardware.Products.Any(p=>p.ShippedUnits>0 && p.Blueprint.Form==IndustryDevice.BaseStation && p.Blueprint.Risc),
            IdleServers=CommerceCapacity, ProcureEquipment=ProcureDivisionEquipment, CompanyValuation=CapitalDivisionValuation, AccrueInterest=n=>Kernel.Finance.Pending.InterestAccrual+=n, Pay=PayDivisionCash,
            Receive=ReceiveDivisionCash,TransferToRival=(id,n)=>{if(RivalStudio(id) is {} s)s.PostCash((float)n, StudioCashKind.Escrow, "court");} };
        CampusSpatial Local(EmpireDivision d) => CampusStats(CampusOwner(d));
        double Welfare(EmpireDivision d) => Local(d).Amenity;
        f.WorkplaceWageIndex=WorkplaceWageIndex;
        f.F19EmployerContribution = (wage, region) => F19SocialInsurance(wage, region, GameMonth);
        f.SpatialFriction = (d,basis) => {
            var s = Local(d);
            string owner = CampusOwner(d);
            double link = Estate.Connectivity(CR, owner, CampusPeer(owner), d.Hub);
            link=DivisionWorkplaceLink(d,CampusPeer(owner),link);
            double relief = Math.Min(CR.MaxCollaborationRelief, CR.CollabRelief * s.Collaboration * link);
            return Math.Clamp(basis * (1 - relief) + CR.CrowdFriction * Math.Max(0, s.Crowding - 1), 0, CR.MaxOrgFriction);
        };
        f.ClimateLaborShare = ClimateDivisionShare;
        f.HouseCampusDivision = HouseCampusDivision;
        f.VacateCampusDivision = d => VacateCampusDivision(CampusOwner(d));
        f.MergeCampusDivisions = MergeCampusDivisions;
        f.CampusFlightFactor = d => 1 - Math.Min(CR.MaxRetentionRelief, CR.Retention * Welfare(d));
        f.CampusBurnFactor = d => 1 - CR.AmenityBurnRelief * Welfare(d);
        f.CampusHiringBlocked = d => Local(d).Crowding > CR.RecruitBlock;
        f.CampusDebtMultiplier = d => 1 + CR.CrowdDebt * Math.Max(0, Local(d).Crowding - 1);
        f.CampusTurnover = d => d.Staff * CR.CrowdBurn * Math.Max(0, Local(d).Crowding - 1);
        f.CampusHiringFactor = d => 1 + CR.EmployerBonus * Welfare(d) + (Estate.HeritageFloor > 0 ? Math.Min(CR.MaxLandmarkRep, CR.LandmarkRep) : 0);
        f.HiringSignal = kind => RecordCompetitorRecruitment(RivalPlayer,kind.ToString());
        f.PatentSignal = kind => RecordCompetitorPatent(RivalPlayer,kind.ToString());
        f.AdviserIds = _empMgr.Employees.Where(e => e.CanMentor || e.IsChiefArchitect).Select(e => e.Id)
            .Concat(_empMgr.Departures.Where(e => e.Adviser).Select(e => e.Id)).Distinct().Order().Take(30).ToList();
        f.NamedLeads=f.AdviserIds.Count;
        foreach (var rival in MarketRivals.Firms.Where(IndependentRival).OrderBy(r => r.Name, StringComparer.Ordinal))
            f.Opponents.Add(EstimateDiplomacyOpponent(RivalPlayer, rival.Name));
        f.Opponents.Add(new("IP Trust", .78, 0, 60000, true));
        f.OutsideControl = CapitalControlled;
        f.CanBuyControl = CanBuyCapitalControl;
        f.BuyControl = BuyCapitalControl;
        f.AcquisitionRestrictsBusiness = kind => AcquisitionBusinessBlockReason(kind) != null;
        f.PayLegalFiling = PayEmpireLegalFiling;
        f.ReceiveSoftwareSettlement = ReceiveEmpireSoftwareSettlement;
        f.InjunctionBondShare = DipRule("bondShare");
        f.PatentDamagesShare = DipRule("damagesShare");
        f.PatentFilingCost = DipRule("filingCost");
        f.ReleaseBond = ReleaseDiplomacyBond;
        f.WriteOffBond = bond => Kernel.Finance.Pending.DisposedBasis += bond;
        f.DivestitureOffers=d=>ListEmpireOffers(f,d);
        f.CloseDivestitureOffer=(d,offer)=>ListEmpireOffers(f,d).Contains(offer) && SellEmpireHolding(f,d,offer.Amount,offer.Buyer);
        f.DivestitureClosed = quote => Frontiers.LastDivestiturePrice = quote;
        f.RelevantMarketShare = Math.Max(DipShare(RivalPlayer), LifecycleRelatedShare("0"));
        f.UnifiedPressureAntitrust = UsesUnifiedPressureAntitrust;
        f.ExecuteAntitrustRemedy = remedy => EnforceEmpireAntitrust(f, remedy);
        f.RentToRivals = CollectEmpireHosting;
        f.FundKnight=(bidder,amount)=>DipKnight(RivalPlayer,bidder,amount);
        f.ReturnKnightPrincipal=amount=>{if(Diplomacy.RescueLender.Length>0) DipIncome(Diplomacy.RescueLender,(float)amount,"corporate_recovery");Diplomacy.RescueLender="";};
        f.CollectDamages=(id,due)=>{var target=RivalStudio(id);if(target==null)return 0;float paid=FrontierPatentPayment(target.Money,_res.Money,due);target.PostCash(-(paid), StudioCashKind.Contract, "court-damages");return paid;};
        f.SuitFiled=id=>DipBreach(RivalPlayer,id);
        f.PatentReview = id => { var preview = PreviewTechnologyPatentReview(RivalPlayer, id); return preview.Reason == null ? preview.Order : null; };
        f.StartPatentReview = StartTechnologyPatentReview;
        f.LegacyPatentReviewPending = () => PatentReviewPending(RivalPlayer, LegacyIpTrust);
        f.LegalCaseSettled = (caseResult, ruling) =>
        {
            var decision = AwardDecision(ruling);
            if (caseResult.Mad) RecognizeSettledAward(() => _achMgr?.TryUnlockV231("ach_patent_mad_draw", decision));
            else if (!caseResult.Wins && caseResult.Bond > 0)
                RecognizeSettledAward(() => _achMgr?.TryUnlockV231("ach_injunction_bond_lost", decision));
        };
        f.OpenBilateralCase=id=>DipPair(RivalPlayer,id)?.CaseUntil>GameMonth;
        f.UnilateralTerms=RecordDiplomacyTerms;
        f.StandardRoyaltiesPaid = Crisis.Standards.SelectMany(w => w.PatentInvoices)
            .Where(i => i.CollectedMonth == f.Month).Sum(i => i.Paid);
        var player = DipOpponent(RivalPlayer);
        f.MadCounter = target => IndustryPatentLaw.MutualDeterrence(player.Exposure, player.Patents, target, DipRule("madThreshold"));
        f.ProfitableSuit=t=>DipSuitQuote(player,t,false,DiplomacyLegalPolicy(RivalPlayer)).Profit>DipRule("suitThreshold");
        f.PatentClaims = (target, injunction) => TechnologyPatentClaims(RivalPlayer, target, injunction);
        f.BroadPatentStandstill = target => BroadPatentStandstill(RivalPlayer, target);
        foreach(var company in Industry.Population.Active.Where(c=>c.Id!=0 && DipNpe(c.Name))) {
            f.Opponents.RemoveAll(o=>o.Id==company.Name);f.Opponents.Add(EstimateDiplomacyOpponent(RivalPlayer, company.Name));f.NamedNpe=true;
        }
        return f;
    }
    private bool PayEmpireLegalFiling(double fee, double bond)
    {
        // One wallet transaction makes a filing atomic. Only its refundable portion is a deposit.
        double opening = _res.Money;
        if (!PayDivisionCash(fee + bond, "software")) return false;
        Kernel.Finance.Pending.FinancingOut += (opening - _res.Money) * bond / (fee + bond);
        return true;
    }

    private bool SellEmpireHolding(EmpireFrame f,EmpireDivision d,double quote,string buyerName)
    {
        var buyer=MarketRivals.Firms.Find(r=>r.Name==buyerName && IndependentRival(r) && PopulationCanAcquire(r.Name,d.Kind) && RivalStudio(r.Name).Wallet.Available >= (decimal)Math.Max(0,quote));
        if(buyer==null || quote<0 && !f.Pay(-quote,"software"))return false;
        var studio = RivalStudio(buyer.Name);
        studio.PostCash(-quote, StudioCashKind.Disposal, d.Kind.ToString(), exact: -(decimal)quote);
        studio.EmployeeCount += d.Staff;
        double liability=35000*d.Debt+d.Compliance, sales=0;
        if(d.Kind==EmpireKind.Software && Empire.Find(d.Kind)==d){liability+=Empire.Products.Sum(p=>p.Locked*1500+EmpireState.Y2kExposure(f,p));sales=Empire.Products.Sum(p=>p.LastSales);}
        if(d.Kind==EmpireKind.Cloud && Empire.Find(d.Kind)==d)sales+=Empire.LastCloudSales;
        IndustryOsRights osRights = null;
        if (d.Kind == EmpireKind.OS && Empire.Find(d.Kind)==d) {
            osRights = OsProduct.TransferRights(out double collectedFees);
            if (collectedFees > 0) _res.EarnMoney((float)collectedFees, "engine_license", null, "industry.os.cash.oem");
        }
        buyer.EmpireHoldings.Add(new(d.Kind,f.Month,d.Staff,d.Knowledge,liability,sales) {
            FabRegion = d.Kind == EmpireKind.Fab ? d.Hub : null,
            PackageStudy = d.PackageStudy,
            OperatingSystemRights = osRights
        });
        buyer.Sdk=Math.Min(1,buyer.Sdk+.08*d.Knowledge);return true;
    }
    private void SettleEmpire()
    {
        var f=EmpireContext();
        if(Empire.LastMonth >= 0 && Empire.LastMonth < GameMonth-1 && Kernel.Month == GameMonth-1) Empire.LastMonth=GameMonth-1;
        foreach(var d in Empire.Divisions.Where(d=>d.NamedLeadId!=0 && !f.AdviserIds.Contains(d.NamedLeadId))){d.NamedDirection=false;d.NamedLeadId=0;}
        if(!Empire.Close(f))return;
        ObservePlayerAcquisitionDeadline(Empire.Value(f));
        foreach (var unit in Empire.Divisions.OrderBy(d => d.Kind)) {
            bool delegated = Empire.IsDelegated(f,unit);
            if (unit.UsesCommission) {
                var primaryRoute = unit.Route;
                var outstanding = new List<EmpireCommission>();
                foreach (var order in Empire.ActiveCommissions(unit).ToArray()) {
                    unit.Commission = order;
                    bool paidHosting = order.Step == EmpireOrderStep.Hosting &&
                        Empire.HostingOrders.Any(contract => contract.Route == order.Route && contract.Received > 0);
                    if (paidHosting || EmpireOrderCompleted(order) || delegated && FulfillEmpireCommission(f, unit, order)) {
                        unit.ExecutedDeliveries++;
                        unit.FulfilledOrders++;
                        unit.LastFulfilled = GameMonth;
                        Empire.Note(GameMonth, EmpireSeverity.Chronicle, "order_fulfilled", unit.Kind.ToString(), order.Route);
                    } else outstanding.Add(unit.Commission);
                }
                unit.Commission = primaryRoute == null ? outstanding.FirstOrDefault() : null;
                if (unit.Commission != null) outstanding.RemoveAt(0);
                if (outstanding.Count == 0) Empire.MergedCommissions.Remove(unit.Id);
                else Empire.MergedCommissions[unit.Id] = outstanding;
            } else if (delegated && unit.Success > unit.ExecutedDeliveries && DispatchEmpireDelivery(f,unit)) unit.ExecutedDeliveries=unit.Success;
        }
        if(!IndustryGroupActive && Gov.DelegatedProjects.Count>0)AdvanceGovernanceProjects();
        if(f.Listed && GameMonth%3==0 && Empire.LastCliffQuarter!=GameMonth/3 &&
            (Empire.Products.Any(p=>p.CliffUntil>GameMonth) || Distribution.Trials.Values.Any(t=>t.CliffUntil>GameMonth))){
            _devMgr.SharePrice=Math.Max(.01f,_devMgr.SharePrice*.96f);Gov.EnforcedUntil=Math.Max(Gov.EnforcedUntil,GameMonth+3);Empire.LastCliffQuarter=GameMonth/3;
        }
        Gov.EmployerStanding=Math.Clamp(Gov.EmployerStanding+Empire.StandingDelta,0,100);
        _devMgr.PlayerTrust=Math.Clamp(_devMgr.PlayerTrust+(float)Empire.StandingDelta*.45f,0,100); Empire.StandingDelta=0;
        while (Empire.AlumniProcessed < Empire.Alumni.Count) QueuePlayerPopulationWave(Empire.Alumni[Empire.AlumniProcessed++]);
        if (Empire.TalentPool > 0 && f.Month <= Empire.TalentUntil) {
            int offered = Math.Min(100, Empire.TalentPool);
            var employers = MarketRivals.Firms.Where(IndependentRival).Select(firm =>
                (Firm:firm, Vacancies:CompetitorPoolHires(firm, offered)))
                .Where(b => b.Vacancies > 0).OrderByDescending(b => b.Vacancies).ThenBy(b => CompetitorCompanyId(b.Firm.Name));
            foreach (var offer in employers) {
                if (RivalStudio(offer.Firm.Name) is not {} studio) continue;
                var domain = TalentMarketDomain.Hardware;
                int cap = CompetitorPoolHardwareWageCap(studio);
                QueueRivalRecruitment(studio.Name, domain, 0, 8, offer.Vacancies, cap);
            }
        }
        if(f.Month>Empire.TalentUntil)Empire.TalentPool=0; Empire.ProcessLeak*=.94;
        // Industry pacing publishes group notices during the chronicle phase of the same close.
    }
    private bool DeliverDelegatedGame(EmpireFrame f, EmpireDivision division, EmpireDivisionDirection direction)
    {
        if (Gov.LastDelegationYear == IndustryYear) return false;
        var genres = EraGenres();
        if (genres.Length == 0 || !Enum.GetValues<GameTheme>().Any(theme => GameInitialUnlocks.IsThemeUnlocked(theme, WorldTechnology))) return false;
        var type = division.Strategy == EmpireStrategy.Quality ? PostReleaseType.Port :
            division.Strategy == EmpireStrategy.Delivery ? PostReleaseType.SkinDLC : PostReleaseType.Sequel;
        if (!direction.HasGamePreset)
        {
            if (!StartDelegatedProduction(type)) return false;
            if (!string.IsNullOrWhiteSpace(direction.NamePattern) && _devMgr.Projects.FirstOrDefault(p => p.DesktopId == Gov.DelegatedProjects.Last()) is {} project)
                project.Name = direction.Name(f.Year, division.Success, project.Name);
            return true;
        }
        var crew = _teamMgr.Teams.FirstOrDefault(team => _devMgr.CanTakeProject(team) && team.Captain != null);
        if (crew == null) return false;
        var reference = _devMgr.CompletedProjects.Where(project => project.IsReleased).OrderByDescending(project => project.Revenue).FirstOrDefault();
        var platform = direction.Platform ?? reference?.Platform ?? Enum.GetValues<Platform>().FirstOrDefault(EraPlatform);
        var theme = direction.Theme ?? reference?.Theme ?? Enum.GetValues<GameTheme>().FirstOrDefault(item => GameInitialUnlocks.IsThemeUnlocked(item, WorldTechnology));
        if (!EraPlatform(platform) || !GameInitialUnlocks.IsThemeUnlocked(theme, WorldTechnology)) return false;
        var genre = reference != null && EraGenre(reference.Genre) ? reference.Genre : genres[0];
        float scale = reference?.Scale ?? ProjectScopeRules.Settings.MinimumPercent / 100f;
        float months = Math.Max(1, reference?.EstimatedMonths ?? 3);
        double price = ProductPricing.Round(ProductPricing.GameRecommendation(scale) * direction.PriceFactor);
        var design = new DesignBlueprint { Engineering = DesignBlueprint.Rules.Starter };
        if (_devMgr.QuoteProjectEconomics(scale, null, design).ContractValue > GovernanceCash - Gov.CashReserve) return false;
        string fallback = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0} {1}-{2}", genre.Name(), f.Year, division.Success);
        var game = _devMgr.CreateProject(false, direction.Name(f.Year, division.Success, fallback), genre, theme, platform, months,
            MarketingStrategy.LowKey, 0, scale, customPrice: price, blueprint: design);
        if (game == null) return false;
        Gov.LastDelegationYear = IndustryYear;
        Gov.DelegatedProjects.Add(game.DesktopId);
        _devMgr.StartDevelopment(game, crew);
        RecordIndustryMilestone("governance-delegate-" + IndustryYear, "industry.gov.history.delegate", crew.Name, game.Name);
        return true;
    }

    private bool DispatchEmpireDelivery(EmpireFrame f,EmpireDivision d)
    {
        switch(d.Kind){
            case EmpireKind.Games:
                return DeliverDelegatedGame(f, d, Empire.ProductDirection(d));
            case EmpireKind.Software:
                var direction = Empire.ProductDirection(d);
                var prototypes = f.Rules.Products.Where(a => Empire.Products.All(p => p.Id != a.Id));
                var prototype = string.IsNullOrEmpty(direction.SoftwareId)
                    ? prototypes.FirstOrDefault(a => Empire.PrototypeReady(f, a))
                    : prototypes.FirstOrDefault(a => a.Id == direction.SoftwareId);
                if (prototype == null) return true;
                return Empire.Launch(f, prototype.Id, d.Hub, d, direction);
            case EmpireKind.Store:
                var idea=IndustryCommerceConcept.All.First(i=>i.Id=="store");
                return CommerceTrial("store")?.Joined>=0 || JoinIndustryCommerce(idea);
            case EmpireKind.Compiler:
            case EmpireKind.Engine:
                IndustryTech.CompilerMaturity=Math.Min(100,IndustryTech.CompilerMaturity+.45*d.DeliveredPerformance);return true;
            case EmpireKind.AdvancedPackaging: case EmpireKind.ArchitectureLab:
                var route = TechRoadmap.Route(d.Kind == EmpireKind.ArchitectureLab ? "chiplets" : d.Strategy == EmpireStrategy.Quality ? "stack" : "maturenode");
                if (route == null || !IndustryRouteKernelReady(route) || !IndustryTech.StartRoute(route.Id,GameMonth,cost => PayIndustryRoute(route,cost))) return false;
                RecordIndustryMilestone("technology-order:" + TechRoadmap.ByRoute[route.Id].Id,"industry.tech.order." + route.Id);
                return true;
            case EmpireKind.Hardware:
                var previous=Hardware.Products.LastOrDefault(p=>p.ShippedUnits>0);
                var draft=Hardware.Draft;string name=Hardware.DraftName;
                try {
                    var startingPoint = d.DelegatedSlim || d.DelegatedRiskProduction ? draft : previous?.Blueprint ?? draft;
                    Hardware.Draft=startingPoint with {Slim=d.DelegatedSlim, RiskProduction=d.DelegatedRiskProduction,Vf=d.Strategy==EmpireStrategy.Quality?0:1};
                    Hardware.DraftName=d.DelegatedHardwareName(f.Year);
                    if (Hardware.DraftName.Length is 0 or >60) return false;
                    var quote=HardwareQuote(Hardware.Draft,HardwareEfficiency(Hardware.Draft),HardwareCross(previous,Hardware.Draft));
                    return GovernanceCash>=quote.Nre && CommissionHardware();
                }finally{Hardware.Draft=draft;Hardware.DraftName=name;}
            default:return false;
        }
    }
    private string EmpireAdviserName(int id) => _empMgr.Employees.Find(e => e.Id == id)?.DisplayName ??
        _empMgr.Departures.FindLast(e => e.Id == id && e.Adviser)?.DisplayName ?? "";
    internal string EmpireReplayDigest()=>Empire.ReplayDigest(name=>name=="IP Trust"?-2:MarketRivals.Firms.FindIndex(r=>r.Name==name));
    internal (EmpireKind Kind, int Unit, int Company)? EmpireStaffBeforeDismissal(Employee employee)
    {
        if (!HasIndustryCampaign) return null;
        EmpireKind UnitOf(Employee person) {
            var assigned = Empire.Divisions.Find(d => d.NamedLeadId == person.Id && d.NamedDirection);
            if (assigned != null) return assigned.Kind;
            return StaffDepartment(person) switch {
                IndustryDepartment.Plant when Empire.Has(EmpireKind.Hardware) => EmpireKind.Hardware,
                IndustryDepartment.Plant when Empire.Has(EmpireKind.Fab) => EmpireKind.Fab,
                IndustryDepartment.Research when Empire.Has(EmpireKind.Engine) => EmpireKind.Engine,
                _ => EmpireKind.Games
            };
        }
        var kind = UnitOf(employee);
        int unit = (Empire.Find(kind)?.Staff ?? 0) + _empMgr.Employees.Count(person => UnitOf(person) == kind);
        return (kind, unit, Empire.Divisions.Sum(d => d.Staff) + _empMgr.Employees.Count);
    }
    internal long QuoteEmployeeDismissal((EmpireKind Kind, int Unit, int Company)? staffing)
    {
        var terms = EmployeeStaffingCosts.OrdinarySeveranceTerms;
        if (staffing is not { } before) return EmployeeStaffingCosts.Severance(1, terms);
        var policy = EmpireLegalRules.For(IndustryYear, Empire.Find(before.Kind)?.Hub ?? HomeRegion, before.Company);
        return EmployeeStaffingCosts.Severance(1, terms, policy);
    }
    internal void RecordEmpireStaffExit(EmpireKind specialty,int amount,EmpireTerms terms,int divisionBefore,int companyBefore){
        if(!HasIndustryCampaign || amount<=0 || amount>divisionBefore || amount>companyBefore)return;
        int aggregatePool = Empire.TalentPool;
        Empire.RecordCut(EmpireContext(),specialty,amount,terms,companyBefore,divisionBefore);
        // Player roster departures already enter the named recruitment stock.
        Empire.TalentPool = aggregatePool;
    }
    internal double EmpireResearchCapacity => Industry.Empire?.Divisions.Select(d=>d.Knowledge*(1+d.Labs)).DefaultIfEmpty().Max()??0;
    private double DivisionResearchLab(EmpireDivision d) => Math.Max(d.Labs, CampusStats(CampusOwner(d), d.Hub).Lab);
    internal double EmpireFrontierEngineers => HasIndustryCampaign ? Empire.Divisions.Where(d => DivisionResearchLab(d) > 0).Sum(d =>
        EmpireExploration.SplitStaff(d.Staff - Empire.MaintenanceStaff(d), Empire.EffectiveQuota(new EmpireFrame { Listed = _devMgr.IsListed, InvestorKpi = IndustryExplorationKpiLocked, Charter = _issuer?.Charter }, d)).Protected) : 0;
    internal bool EmpireFrontierReady => HasIndustryCampaign && Empire.Divisions.Any(d=>d.Knowledge>=.25 && DivisionResearchLab(d)>=.30 && d.Staff>=12);
    internal double EmpireTapeoutFactor => EmpireState.SoftwareEffect(1, 1.20, OsToolGrade("tapeout"));
    internal double EmpireRegionalToolRisk => HasIndustryCampaign && Empire.Find(EmpireKind.Fab) is {} fab
        ? EconomicTradeRisk(fab.Hub) : 0;
    internal double EmpireRegionalHardwareDemand(string region,int form)=>HasIndustryCampaign && Empire.Markets.TryGetValue(region,out var market) && form is >=0 and <3? market.Orders[form]:0;
    internal double EmpireMemoryPriceIndex => HasIndustryCampaign ? EconomyQuote(Empire.Find(EmpireKind.Hardware)?.Hub??HomeRegion,WorldEconomy.Product.Chips) : 1;
    internal double EmpireShipmentPerformance => HasIndustryCampaign?Empire.MicrocodePerformance:1;
    private double EmpirePrivatizationPrice => CapitalQuote(0).Cap*1.25*IssuerPublicShares/Math.Max(1,IssuerShares);
    private bool EmpireGoPrivate(){
        if(CapitalControlled || !_devMgr.IsListed || _issuer.Pending!=IssuerBook.Application.None)return false;
        IssuerReconcile();double cash=EmpirePrivatizationPrice;if(IssuerPublicShares<=0||cash<=0||!EmpireContext().Pay(cash,"buy_stock"))return false;
        _devMgr.SharesOutstanding=IssuerFounderShares; _devMgr.IsListed=false; _devMgr.SharePrice=0;
        _issuer.Delisted=BusinessDay;_issuer.Retry=BusinessDay+365;_issuer.WarningSince=_issuer.CureSince=0;_companyListNeedRebuild=true;
        Gov.CapitalMonth=-1;ClearLeadershipBoardKpi();Empire.Sbc=Empire.Strike=0;Empire.BidUntil=-1;IssuerQuoteChanged?.Invoke();Empire.Note(GameMonth,EmpireSeverity.Chronicle,"private","",cash);Frontiers.WentPrivate=true;return true;
    }
    private bool EmpireDefend(EmpireFrame f,bool knight)
    {
        if (!_devMgr.IsListed || !Empire.Defend(f,knight)) return false;
        ClearDefendedPlayerTender();
        if (!knight) {
            int issued=Math.Min(1000000, Math.Min(int.MaxValue-IssuerShares,Math.Max(1,IssuerShares/20)));
            _devMgr.SharesOutstanding+=issued; _issuer.FounderShares+=issued;
            _companyListNeedRebuild=true; IssuerQuoteChanged?.Invoke();
        }
        return true;
    }

}
