#if DEBUG
using System;
using System.Linq;
using System.Collections.Generic;

public partial class GameManager
{
    partial void DebugEcoDeviceAfterLaunch(IndustryRivalFirm firm, AIStudio studio, IndustryHardwareProduct model, OsProduct product);

    private void DebugRecruitOs(AIStudio studio, RivalResearchOption option)
    {
        if (option == null || !option.Candidate.StaffingShortfall) return;
        if (option.Start() != null) throw new Exception("OS started without specialist");
        string region = StudioOfficeRegion(studio) ?? HomeRegion;
        int kernel = TalentProgression.Abilities(TalentDomain.System).ToList().IndexOf(TalentAbility.Kernel);
        var general = new TalentApplicant(0, "General QA", TalentMarketDomain.Systems, 0, 15, 0, GameMonth, GameMonth, TalentSource.Released);
        if (RivalResearchCanContribute(RivalProductKind.OperatingSystem, [general]) ||
            !RivalResearchCanContribute(RivalProductKind.OperatingSystem, [general with { Specialty = kernel }]))
            throw new Exception("kernel qualification mismatch");
        Godot.GD.Print("ECO_KERNEL general=0 kernel=1");
        Recruitment.AddReleased(new TalentApplicant(0, "OS QA", TalentMarketDomain.Systems, 0, 15, 0, GameMonth,
            GameMonth, TalentSource.Released, Specialty: kernel) { Region = region }, GameMonth);
        var quotes = new HashSet<(int Job, long Person)>();
        var prior = EcoRecruitQuote;
        var book = studio.CashCompany.CashBook.Vouchers;
        int first = book.Count;
        decimal before = studio.Wallet.Available;
        PrepareRivalNativeOsHire(studio, [option], RivalResearchAvailableCash(studio), new());
        EcoRecruitQuote = (s, job, person) => {
            if (s == studio && !quotes.Add((job, person))) throw new Exception("duplicate paid offer");
        };
        try { TickTalentMarket(); } finally { EcoRecruitQuote = prior; }
        decimal fee = before - studio.Wallet.Available;
        var pending = Recruitment.Pending.Where(h => h.Company == studio.Name && h.Person.Domain == TalentMarketDomain.Systems).ToArray();
        var fees = book.Skip(first).Where(v => v.Source == IndustryReplay.StudioKey("recruitment")).ToArray();
        int jobs = quotes.Select(q => q.Job).Distinct().Count();
        decimal expected = jobs * TalentMarket.PostingFee + quotes.Count * TalentMarket.OfferFee;
        if (quotes.Count == 0 || fee != expected || fees.Sum(v => (decimal)-v.Amount) != expected ||
            fees.Any(v => v.Amount != -6000 && v.Amount != -TalentMarket.PostingFee && v.Amount != -TalentMarket.OfferFee))
            throw new Exception($"fee mismatch quotes={quotes.Count} paid={fee} vouchers={fees.Length}");
        decimal signed = studio.Wallet.Available;
        StartTalentMarketHires();
        var staff = RivalResearchRoster(studio, TalentMarketDomain.Systems).Where(p => F19Work(p).Course == null).ToArray();
        decimal move = -book.Skip(first).Where(v => v.Source == IndustryReplay.StudioKey("office_move")).Sum(v => (decimal)v.Amount);
        int bonus = pending.Sum(h => h.SigningBonus);
        if (pending.Length == 0 || signed - studio.Wallet.Available != move + bonus || !RivalResearchCanContribute(RivalProductKind.OperatingSystem, staff))
            throw new Exception($"systems recruitment failed pending={pending.Length} staff={staff.Length} move={move} bonus={bonus}");
        foreach (var hire in pending)
        {
            string source = MarketContract(hire.Person.Id);
            var contract = studio.Payroll.Contracts.Single(c => c.Source == source && c.Department == IndustryDepartment.Research);
            if (contract.Count != 1 || contract.Salary != hire.Person.Salary || staff.Count(p => p.Id == hire.Person.Id) != 1 ||
                !quotes.Any(q => q.Person == hire.Person.Id)) throw new Exception("contract mismatch");
            Godot.GD.Print($"ECO_HIRE firm={studio.Name} quotes={quotes.Count} fees={fee} move={move} bonus={bonus} source={source} salary={contract.Salary} staff={staff.Length}");
        }
        decimal balance = studio.Wallet.Available;
        int entries = book.Count;
        TickTalentMarket();
        StartTalentMarketHires();
        if (book.Count != entries || studio.Wallet.Available != balance) throw new Exception("duplicate hiring debit");
    }

    internal void DebugEcoConsoleLaunch()
    {
        if (!ManufacturingFirms().Any() && GameMonth == 0) StepIndustryMonth();
        if (Recruitment.LastClose >= GameMonth)
        {
            GameMonth = Recruitment.LastClose + 1;
            TechAvailability.AdvanceMonth(CalendarYearAt(GameMonth), GameMonth);
        }
        var makers = ManufacturingFirms().ToArray();
        int models = 0, projects = 0;
        Godot.GD.Print($"ECO_CONSOLE makers={makers.Length}");
        foreach (var firm in makers)
        {
            var studio = RivalStudio(firm.Name);
            if (studio == null) continue;
            string owner = CompetitorAI.IndustryStudioId(studio);
            var model = FactoryModel(firm);
            if (model == null || !firm.Manufacturing.Models.Contains(model) || model.ShippedUnits != 0 ||
                !ConsoleDevice(model.Blueprint.Form) || !RivalCatalogMaskReady(firm, model.Blueprint)) continue;
            models++;
            string direction = "os/custom/" + RivalRegionalModel(firm, model);
            var option = BuildRivalResearchOptions(studio, owner, CalendarYearAt(GameMonth), [], RivalResearchAvailableCash(studio),
                new Dictionary<AiResearchLine, double>()).FirstOrDefault(row => row.Candidate.Id == direction);
            Godot.GD.Print($"ECO_CONSOLE firm={firm.Name} budget={option?.Budget} cash={RivalResearchAvailableCash(studio)} short={option?.Candidate.StaffingShortfall}");
            if (option != null) projects++;
            Godot.GD.Print($"ECO_CONSOLE models={models} projects={projects}");
            DebugRecruitOs(studio, option);
            if (option?.Start() is not { } project) continue;
            if (FindSdkListing(SystemSdkTarget(project.Id, 1)) != null) throw new Exception("SDK before release");
            decimal opening = studio.Wallet.Available;
            _rivalProductResearch.Active.Add(project);
            for (int i = 0; i < 600 && OsProjects.FindProduct(project.Id) == null; i++)
            {
                GameMonth++;
                TechAvailability.AdvanceMonth(CalendarYearAt(GameMonth), GameMonth);
                var crews = RivalResearchCrews(studio, [project], true).First(row => row.Domain == TalentMarketDomain.Systems);
                AdvanceRivalOperatingSystems(owner, studio, crews.Projects, crews.Crews, crews.Roster);
                if (i == 0 || i == 59 || i % 120 == 119) Godot.GD.Print($"ECO_CONSOLE_WORK month={GameMonth} work={project.CompletedPersonMonths}/{project.RequiredPersonMonths} cash={studio.Wallet.Available}");
            }
            var product = OsProjects.FindProduct(project.Id) ?? throw new Exception("console research stalled");
            var sdk = FindSdkListing(SystemSdkTarget(product.Id, 1));
            if (model.ShippedUnits != 0 || sdk == null || sdk.SalesEnded || sdk.Seller != owner || opening <= studio.Wallet.Available)
                throw new Exception("console SDK, shipment or payment mismatch");
            Godot.GD.Print($"ECO_CONSOLE seller={owner} months={GameMonth} spent={opening-studio.Wallet.Available} shipped=0 sdk={sdk.Name}");
            DebugEcoDeviceAfterLaunch(firm, studio, model, product);
            return;
        }
        throw new Exception($"no funded console maker makers={makers.Length} models={models} projects={projects}");
    }
}
#endif
