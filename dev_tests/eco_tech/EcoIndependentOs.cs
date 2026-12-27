#if DEBUG
using System;
using System.Linq;
using System.Collections.Generic;

public partial class GameManager
{
    // Disposable M0 audit world only. Supply a desktop fixture and a single retail order.
    internal void DebugEcoIndependentOs()
    {
        var studio = _competitor.Studios.Where(s => s.IsOperating && TechDepartmentActive(s, EmpireKind.OS))
            .OrderByDescending(RivalResearchAvailableCash).First();
        string seller = CompetitorAI.IndustryStudioId(studio);
        string region = StudioOfficeRegion(studio) ?? HomeRegion;
        var model = new IndustryHardwareProduct { Id = 998412, Name = "Audit desktop", ShippedUnits = 100000,
            Blueprint = new() { Form = IndustryDevice.Desktop, Architecture = 2, Memory = 4 } };
        Hardware.Products.Add(model);
        string hardware = RivalHardwareId(model);
        var sales = HardwareDevelopment.HardwareSystemSales;
        int index = sales.Count;
        sales.Add(new(0, null, 0, hardware, IndustryDevice.Desktop, region, model.ShippedUnits, 50) { HardwareOwner = ProductResearchCompany });
        GameMonth = 1;
        TechAvailability.AdvanceMonth(CalendarYearAt(1), 1);
        RivalResearchOption Quote(decimal cash) => BuildRivalResearchOptions(studio, seller, CalendarYearAt(1), [], cash,
            new Dictionary<AiResearchLine, double>()).FirstOrDefault(p => p.Candidate.Id == "os/independent/" + hardware);
        if (Quote(0) != null) throw new Exception("unfunded OS candidate");
        model.Blueprint.FirmwareLock = true;
        decimal cash = RivalResearchAvailableCash(studio);
        if (Quote(cash) != null) throw new Exception("locked device selected");
        model.Blueprint.FirmwareLock = false;
        var quote = Quote(cash) ?? throw new Exception($"no independent quote cash={cash} region={region}");
        DebugRecruitOs(studio, quote);
        quote = Quote(RivalResearchAvailableCash(studio)) ?? throw new Exception("OS no longer affordable after recruitment");
        if (RivalResearchAvailableCash(studio) < quote.Budget) throw new Exception("independent OS cash");
        var roster = RivalResearchRoster(studio, TalentMarketDomain.Systems).Where(p => F19Work(p).Course == null).ToArray();
        if (!RivalResearchCanContribute(RivalProductKind.OperatingSystem, roster)) throw new Exception("independent OS zero kernel work");
        var project = quote.Start() ?? throw new Exception("independent OS TryStartOsProject failed");
        decimal before = studio.Wallet.Available;
        _rivalProductResearch.Active.Add(project);
        for (int i = 0; i < 600 && OsProjects.FindProduct(project.Id) == null; i++)
        {
            GameMonth++;
            TechAvailability.AdvanceMonth(CalendarYearAt(GameMonth), GameMonth);
            var crews = RivalResearchCrews(studio, [project], true).First(row => row.Domain == TalentMarketDomain.Systems);
            AdvanceRivalOperatingSystems(seller, studio, crews.Projects, crews.Crews, crews.Roster);
            if (i == 0 || i == 59 || i % 120 == 119) Godot.GD.Print($"ECO_OS_WORK month={GameMonth} work={project.CompletedPersonMonths}/{project.RequiredPersonMonths} cash={studio.Wallet.Available}");
        }
        var os = OsProjects.FindProduct(project.Id) ?? throw new Exception("OS publication failed");
        decimal paid = before - studio.Wallet.Available;
        var studios = RivalResearchStudios();
        if (paid <= 0 || !MarketOsChannelOpen(os, studios, OsDistributionChannel.Retail, region)) throw new Exception("research payment or channel failed");
        double price = os.License.UnitFee;
        var listing = new OsMarketListing(os.Id, hardware, seller, OsDistributionChannel.Retail, price, 0, 1,
            MarketDeviceForm.Computer, hardware, 1, 1, price, index);
        long opening = HouseholdAvailableCents(region, GameMonth, HouseholdUse.Software);
        decimal till = studio.Wallet.Available;
        long units = FulfillF12OsOrder(listing, region, GameMonth, new(1, 1, 0, price, price, 1), 1, sales[index], studios, [index], _ => 0);
        decimal income = studio.Wallet.Available - till;
        long charge = opening - HouseholdAvailableCents(region, GameMonth, HouseholdUse.Software);
        double reachable = ReadEcosystemInstallBase(GameMonth).GetValueOrDefault((region, os.Id, 1));
        Godot.GD.Print($"ECO_OS seller={seller} quote={quote.Budget} paid={paid} retail={units} income={income} charge={charge} reachable={reachable}");
        if (units != 1 || income <= 0 || charge != EcoTechCheckout.RetailCents(1, price) || reachable <= 0 ||
            sales[index].Units != model.ShippedUnits - 1) throw new Exception("post-install retail reconciliation");
    }
}
#endif
