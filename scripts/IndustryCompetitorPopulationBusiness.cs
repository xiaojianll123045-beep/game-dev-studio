using System;
using System.Collections.Generic;
using System.Linq;

public sealed record CompetitorPackageQualification(int Started, int Due, double Paid, int Chiplets, double Yield, double PackagedUnitCost)
{
    internal bool Valid => Started >= 0 && Due > Started && double.IsFinite(Paid) && Paid > 0 &&
        (Chiplets == 0 ? Yield == 0 && PackagedUnitCost == 0 : Chiplets >= 2 && Yield is > 0 and <= 1 && double.IsFinite(PackagedUnitCost) && PackagedUnitCost > 0);
}

public sealed partial record EmpireTransferredHolding
{
    public CompetitorPackageQualification PackageStudy { get; init; }
}

public partial class GameManager
{
    private static readonly EmpireKind[] PerformanceUnits = [EmpireKind.Hardware, EmpireKind.Games];
    private static readonly EmpireKind[] FablessUnits = [EmpireKind.Games, EmpireKind.Hardware];
    private static readonly EmpireKind[] EcosystemUnits = [EmpireKind.OS, EmpireKind.Software, EmpireKind.Store, EmpireKind.Cloud];
    private static readonly EmpireKind[] IntegratedUnits = [EmpireKind.Hardware, EmpireKind.Fab, EmpireKind.Compiler];
    private static readonly EmpireKind[] FoundryUnits = [EmpireKind.Fab, EmpireKind.AdvancedPackaging];
    private static readonly EmpireKind[] PatentUnits = [EmpireKind.Legal, EmpireKind.ArchitectureLab];

    public CompetitorSpecies? CompetitorPopulationSpecies(int companyId) => BoardFor(companyId)?.Species;

    // No free plant, hardware design, retail title or patent is created by diversification.
    internal static bool GroupService(EmpireKind kind) => kind is EmpireKind.Software or EmpireKind.Engine or EmpireKind.Cloud or EmpireKind.Store;

    private bool GroupCanClose(CompetitorLegalCompany c, IndustryRivalFirm firm, EmpireKind kind) =>
        GroupService(kind) && c.Divisions.Count > 1 && c.Divisions.Count(d => d.Kind == kind) == 1 &&
        BoardFor(c.Id) is {} board && !SpeciesDepartments(board.Species).Contains(kind) &&
        (kind != EmpireKind.Store || firm == null || firm.DistributionAccounts <= 0 && firm.DistributionEntitlements <= 0) &&
        (kind != EmpireKind.Software || firm == null || firm.EnterpriseAccounts <= 0) &&
        firm?.EmpireHoldings.Exists(h => h.Kind == kind) != true && !EcoVendorHasBusiness(c.Name) &&
        c.Divisions.Find(d => d.Kind == kind) is { PendingWorkoutSale: false, Commission: null, Hubs.Count: <= 1 } &&
        !Court.Auctions.Any(l => l.Result == CompetitorLotResult.Open && l.Seller == c.Id) &&
        !Population.LicenseOrders.Any(order => order.SellerId == c.Id && order.Department == kind);

    private static EmpireKind[] SpeciesDepartments(CompetitorSpecies species) => species switch {
        CompetitorSpecies.PERF_HARDWARE_JUNKIE or CompetitorSpecies.FAST_FOLLOWER_CLONER => PerformanceUnits,
        CompetitorSpecies.BLUE_OCEAN_TOYMASTER => FablessUnits,
        CompetitorSpecies.ECOSYSTEM_HEGEMON => EcosystemUnits,
        CompetitorSpecies.IDM_SILICON_TITAN => IntegratedUnits,
        CompetitorSpecies.PURE_FOUNDRY_GIANT => FoundryUnits,
        CompetitorSpecies.PURE_IP_NPE => PatentUnits,
        _ => throw new ArgumentOutOfRangeException(nameof(species)) };

    private static bool PermitsDepartment(CompetitorSpecies species, EmpireKind kind) => species switch {
        CompetitorSpecies.PURE_IP_NPE => kind is EmpireKind.Legal or EmpireKind.ArchitectureLab,
        CompetitorSpecies.PURE_FOUNDRY_GIANT => kind is EmpireKind.Fab or EmpireKind.AdvancedPackaging,
        CompetitorSpecies.BLUE_OCEAN_TOYMASTER or CompetitorSpecies.FAST_FOLLOWER_CLONER => kind is not (EmpireKind.Fab or EmpireKind.AdvancedPackaging),
        _ => true };

    // Only admission, migration and promotion provision an organization. Current-format loads preserve even an empty estate.
    private void AttachPopulationDivisions(CompetitorLegalCompany c, AIStudio studio = null, bool fromAnnual = false, IndustryRivalFirm annualFirm = null)
    {
        var firm = fromAnnual ? annualFirm : MarketRivals.Firms.Find(f => f.Name == c.Name);
        studio ??= RivalStudio(c.Name);
        var species = (BoardFor(c.Id) ?? EnsureCompetitorBoard(studio,firm)).Species;
        BindPopulationCompiler(c,species);
        var template = SpeciesDepartments(species);
        var core = PopulationDepartment(c.Asset);
        if (!PermitsDepartment(species,core)) core = template[0];
        // A promoted single-studio operator keeps its team. New businesses require paid investment.
        bool gamePromotion = c.OrganizationBound && c.Asset == "studio" && c.Divisions.Exists(d => d.Kind == EmpireKind.Games);
        EmpireKind[] units = c.SoftwareOnly || gamePromotion ? [EmpireKind.Games] : c.Tier == CompetitorTier.Specialist ? [core] : template;
        if (!c.OrganizationBound) {
            // Older saves generated Games and Hardware indiscriminately. Court receipts distinguish real transferred teams.
            var acquired = new HashSet<EmpireKind>();
            foreach (var lot in Court.Auctions) {
                if (lot.Result != CompetitorLotResult.Sold || lot.Kind is not (CompetitorLotKind.Division or CompetitorLotKind.Patent) ||
                    !int.TryParse(lot.Key,out var k)) continue;
                var kind = (EmpireKind)k;
                if (lot.Seller == c.Id) { acquired.Remove(kind); if (!c.SoldDivisions.Contains(kind)) c.SoldDivisions.Add(kind); }
                if (lot.Winner == c.Id) { acquired.Add(kind); c.SoldDivisions.Remove(kind); }
            }
            // Keep independently acquired/migrated departments. Only the old template's generated rows are replaced.
            var oldCore = PopulationDepartment(c.Asset);
            if (species == CompetitorSpecies.PURE_IP_NPE && c.Asset == "patent" && !c.SoldDivisions.Contains(oldCore) &&
                !acquired.Contains(oldCore) && !c.Divisions.Exists(d => d.Kind == EmpireKind.Legal) && c.Divisions.Find(d => d.Kind == oldCore) is {} patent)
                patent.Kind = EmpireKind.Legal;
            c.Divisions.RemoveAll(d => !acquired.Contains(d.Kind) && (c.SoldDivisions.Contains(d.Kind) ||
                !units.Contains(d.Kind) && (d.Kind == oldCore || d.Kind is EmpireKind.Games or EmpireKind.Hardware)));
            if (species == CompetitorSpecies.PURE_IP_NPE && c.Asset == "patent" && c.SoldDivisions.Contains(EmpireKind.Hardware)) {
                if (!c.SoldDivisions.Contains(EmpireKind.Legal)) c.SoldDivisions.Add(EmpireKind.Legal);
            }
        }
        string officeRegion = (c.RegisteredOffice ?? ResolveCompanyOffice(c)).Region;
        foreach (var kind in units) {
            if (kind == EmpireKind.Compiler && !c.CompilerEstateBound) continue; // An outstanding old-key auction still owns this team.
            if (!c.SoldDivisions.Contains(kind) && !c.Divisions.Exists(d => d.Kind == kind) && firm?.EmpireHoldings.Exists(h => h.Kind == kind) != true)
                c.Divisions.Add(new() { Kind = kind, Hub = officeRegion, Hubs = [officeRegion] });
        }
        c.OrganizationBound = true;
        SyncPopulationJobs(c,studio,firm);
    }

    // IDM templates and compiler specialists previously used Engine. A pending sale must still find its original department key.
    private void BindPopulationCompiler(CompetitorLegalCompany c, CompetitorSpecies species)
    {
        const EmpireKind compiler = EmpireKind.Compiler;
        if (c.CompilerEstateBound ||
            (species != CompetitorSpecies.IDM_SILICON_TITAN && !(c.Tier == CompetitorTier.Specialist && c.Asset == "compiler"))) return;
        var team = c.Divisions.Find(d => d.Kind == EmpireKind.Engine);
        var receipts = Court.Auctions.Where(l => l.Kind == CompetitorLotKind.Division && l.Key == CourtNumber((int)EmpireKind.Engine));
        if (receipts.Any(l => l.Result == CompetitorLotResult.Open && l.Seller == c.Id)) return;
        bool sold = c.SoldDivisions.Contains(EmpireKind.Engine) || receipts.Any(l => l.Result == CompetitorLotResult.Sold && l.Seller == c.Id);
        bool purchased = receipts.Any(l => l.Result == CompetitorLotResult.Sold && l.Winner == c.Id);
        if (sold && !c.Divisions.Exists(d => d.Kind == compiler) && !c.SoldDivisions.Contains(compiler)) c.SoldDivisions.Add(compiler);
        if (team != null && !sold && !purchased && !c.Divisions.Exists(d => d.Kind == compiler) &&
            !c.SoldDivisions.Contains(compiler) && (c.Tier == CompetitorTier.Full || c.Asset == "compiler")) team.Kind = compiler;
        c.CompilerEstateBound = true;
    }

    public bool CompetitorOperatesDepartment(int companyId, EmpireKind kind)
    {
        if (companyId == 0) return Empire.Has(kind) || kind == EmpireKind.Games;
        var c = PopulationById(companyId);
        if (c == null || BoardFor(companyId) is not {} board || !PermitsDepartment(board.Species,kind)) return false;
        if (kind == EmpireKind.ArchitectureLab && EmbeddedPatentLab(c)) return true;
        if (c.Divisions.Exists(d => d.Kind == kind)) return true;
        var f = FindRivalFirm(c.Name);
        return f != null && (f.EmpireHoldings.Exists(h => h.Kind == kind) || kind == EmpireKind.Fab && f.DivestedLines.Count > 0);
    }
    private bool PopulationDeviceMaker(IndustryRivalFirm f) => !HardwareVenturePreparing(f.Name) && (f.AcquiredPlayerHardware
        ? !CourtFrozen(f.Name) && RivalStudio(f.Name) is { IsOperating: true } &&
            f.EmpireHoldings.Any(holding => holding.RetainedStaff > 0 && holding.Kind is EmpireKind.Hardware or EmpireKind.Fab)
        : IndependentRival(f) && CompetitorOperatesDepartment(CompetitorCompanyId(f.Name),EmpireKind.Hardware));
    internal bool PopulationPublishesGames(string name) => !HasIndustryCampaign || PopulationCompany(name) is not {} c || CompetitorOperatesDepartment(c.Id,EmpireKind.Games);
    public bool CompetitorCanAcquireDepartment(int companyId, EmpireKind kind) => companyId == 0 ||
        PopulationById(companyId) is {} c && !c.InRestructuring && BoardFor(c.Id) is {} b &&
        PermitsDepartment(b.Species,kind) && (!c.SoftwareOnly || kind is EmpireKind.Games or EmpireKind.Compiler or EmpireKind.OS || GroupService(kind));
    private bool PopulationCanAcquire(string name, EmpireKind kind) => PopulationCompany(name) is not {} c || CompetitorCanAcquireDepartment(c.Id,kind);
    // Use the shared route price, duration, reticle and wafer model. Qualification never creates a retail SKU.
    private void AdvancePopulationPackaging(CompetitorLegalCompany c, IndustryRivalFirm firm)
    {
        var d = c.Divisions.Find(d => d.Kind == EmpireKind.AdvancedPackaging);
        if (d == null || d.Staff == 0 || !CompetitorOperatesDepartment(c.Id,EmpireKind.AdvancedPackaging)) return;
        if (d.PackageStudy is not { Chiplets: 0 } study || GameMonth < study.Due) return;
        var design = RivalModelBlueprint(firm, RivalQuarter) with { FabTier = 3, Chiplet = true };
        var wafer = RivalBoardQuote(firm, design).Wafer;
        if (wafer.GoodPerWafer <= 0 || !MaskFits(design)) return;
        d.PackageStudy = study with { Chiplets = wafer.Chiplets, Yield = wafer.Yield, PackagedUnitCost = wafer.Packaged };
        d.Success++;
    }
    public CompetitorPackageQualification CompetitorPopulationPackaging(int companyId)
    {
        var c = PopulationById(companyId);
        if (c == null) return null;
        return c.Divisions.Find(d => d.Kind == EmpireKind.AdvancedPackaging)?.PackageStudy ?? MarketRivals.Firms.Find(f => f.Name == c.Name)?.EmpireHoldings
            .Find(h => h.Kind == EmpireKind.AdvancedPackaging && h.PackageStudy != null)?.PackageStudy;
    }

    private bool PopulationCanInstall(string name,int tier)
    {
        if (!PopulationCanAcquire(name,EmpireKind.Fab)) return false;
        var c = PopulationCompany(name);
        if (c == null) return true;
        if (BoardFor(c.Id)?.Species == CompetitorSpecies.PURE_FOUNDRY_GIANT && tier == 3 && CompetitorPopulationPackaging(c.Id) is not { Chiplets: > 1 }) return false;
        return CompetitorOperatesDepartment(c.Id,EmpireKind.Fab) || BoardFor(c.Id)?.Species == CompetitorSpecies.PERF_HARDWARE_JUNKIE;
    }
    private readonly record struct PopulationProjectPermissions(uint Departments, bool Integrated, bool StaffedCompiler, bool Research, bool DeviceDesign)
    {
        public bool Has(EmpireKind kind) => (Departments & (1u << (int)kind)) != 0;

        public bool Allows(string move,string target) => move switch {
            "sdk" or "research" when !Research => false,
            "generation" or "slim" when !DeviceDesign => false,
            "generation" or "slim" or "discount" => Has(EmpireKind.Hardware),
            "flagship" => Has(EmpireKind.Games) && Has(EmpireKind.Hardware),
            "sellrights" => Has(EmpireKind.Games),
            "fab" or "lease" => Has(EmpireKind.Fab),
            "launcher" => Has(EmpireKind.Store),
            "sdk" when target != "eda" && Integrated => StaffedCompiler,
            "sdk" => Has(EmpireKind.Engine) || Has(EmpireKind.OS) || Has(EmpireKind.Hardware) || target != "eda" && StaffedCompiler,
            "research" => Has(EmpireKind.AdvancedPackaging) || Has(EmpireKind.Engine) || Has(EmpireKind.Hardware) || Has(EmpireKind.OS) || Has(EmpireKind.ArchitectureLab),
            _ => true
        };
    }

    private PopulationProjectPermissions ReadPopulationProjectPermissions(IndustryRivalFirm firm,int id,bool signed = false)
    {
        if (PopulationById(id) is not {} company || BoardFor(id) is not {} board) return default;
        uint departments = 0;
        void Add(EmpireKind kind) {
            if (PermitsDepartment(board.Species,kind)) departments |= 1u << (int)kind;
        }
        foreach (var division in company.Divisions) Add(division.Kind);
        foreach (var holding in firm.EmpireHoldings) Add(holding.Kind);
        if (firm.DivestedLines.Count > 0) Add(EmpireKind.Fab);
        if (EmbeddedPatentLab(company)) Add(EmpireKind.ArchitectureLab);
        return new(departments,board.Species == CompetitorSpecies.IDM_SILICON_TITAN,
            (departments & (1u << (int)EmpireKind.Compiler)) != 0 && CompetitorDepartmentStaff(firm,EmpireKind.Compiler) > 0,
            signed || EcoCanResearch(RivalStudio(firm.Name)),signed || EcoCanResearch(RivalStudio(firm.Name),EmpireKind.Hardware));
    }

    private bool PopulationProjectAllowed(IndustryRivalFirm firm,string move,string target) =>
        EntrantCanUseLegacyCommerceProject(firm, move, target) && (move == "copy"
            ? PopulationChannelAllowed(firm.Name,target)
            : ReadPopulationProjectPermissions(firm,CompetitorCompanyId(firm.Name),signed:true).Allows(move,target));

    private bool PopulationChannelAllowed(string name,string idea)
    {
        if (PopulationCompany(name) is not {} c || c.Id == 0) return true;
        bool Has(EmpireKind kind) => CompetitorOperatesDepartment(c.Id,kind);
        return idea switch { "store" => Has(EmpireKind.Store), "f2p" => Has(EmpireKind.Games) || Has(EmpireKind.Store),
            "subscription" => Has(EmpireKind.Software) || Has(EmpireKind.Cloud) || Has(EmpireKind.Games),
            _ => Has(EmpireKind.Games) || Has(EmpireKind.Store) || Has(EmpireKind.Software) };
    }
}
