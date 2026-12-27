#if DEBUG
using System;
using System.Linq;
using System.Text.Json;
using Godot;

public partial class GameManager
{
    internal void ProbeHardwarePreparationCareer()
    {
        const string region = "NA";
        void Check(bool ok, string reason) { if (!ok) throw new InvalidOperationException(reason); }
        Check(HasIndustryCampaign && GameMonth == 0 && _competitor != null && Engines.Count > 0, "initialized isolation fixture");
        _res.SetCashDuringPlay(1000000, "cash_adjustment");
        var board = new IndustryHardwareBlueprint { Form = IndustryDevice.Home, Architecture = 5, Memory = 16, Price = 400 };
        var system = new OsProduct { Id = "probe-career-oem", Name = "Controlled console OS", CompanyId = ProductResearchCompany,
            Architecture = OsArchitecture.Monitor, License = new(OsLicensePolicy.OemLicense, 10) };
        system.Versions.Add(new() { Major = 1, ReleasedMonth = GameMonth, Hardware = [OsTargetFromBlueprint("qa/reference", board)],
            CommercialOffer = FixF12OsOffer.FromLicense(system.License), CertificationPolicy = new(true, 150) });
        OsProjects.Products.Add(system);
        Check(TechAvailability.PublishSystem(system.CompanyId, system.Id), "published supplier fixture");
        var market = new PressureMarketKey(region, "Console", "system");

        (string Maker, string Model) Found()
        {
            string maker = NextHardwareVentureMaker(), target = RivalMarketModelId(maker, RivalQuarter);
            var people = Enumerable.Range(0, PopRules.Founders).Select(i => Recruitment.AddReleased(new(0, "QA Founder " + i,
                i < 2 ? TalentMarketDomain.Systems : TalentMarketDomain.Hardware, 16, 85, 1200, GameMonth, GameMonth, TalentSource.Released), GameMonth)).ToArray();
            var route = QuoteHardwarePreparationLicense(system, system.FindVersion(1), board, RivalTechCompany(maker), target, market,
                GameMonth, GameMonth + 12, 250000, 300);
            Check(route is { UnitFee: 10 }, "purchasable live route");
            var cash = new HardwareEntryAnalysis(region, GameMonth, 2, 2, 2, 0, 2, people.Length, 4800, 100, 100, 1, 100,
                1000, 100000, 250000, 10, true, 2, 2, 2, 2, 2, 2, null, 0, 0, 0, 1, GameMonth, GameMonth, 1,
                OnsiteMultiplier: OnsiteDemandMultiplier(region, GameMonth - 1)) {
                Device = board.Form, FirstModel = target, BatchPreloadCharge = 20, PreparationCash = 95000 };
            var terms = new HardwareVentureCandidate(cash, people, new AIStudio().QuoteOffice(region, people.Length, GameMonth),
                board with { }, 12, 0, maker, new(new(new(system.Id, 1, target, OsDistributionChannel.Oem), route, market), 20, 25000));
            var order = new CompetitorVentureOrder(-1, 1, GameMonth - 1, 250000) { HardwareRegion = region };
            Check(AdmitQuotedHardwareVenture(order, order.Capital, terms), "post capital and contract real employees");
            var studio = RivalStudio(maker);
            Check(studio != null && Recruitment.Roster(maker).Count == people.Length && Industry.HardwareVenturePreparations.ContainsKey(maker),
                "real founder contracts and preparation record");
            return (maker, target);
        }

        var success = Found();
        var failure = Found();
        var failureState = Industry.HardwareVenturePreparations[failure.Maker];
        Industry.HardwareVenturePreparations[failure.Maker] = failureState with { Deadline = GameMonth };
        var firm = FindRivalFirm(success.Maker);
        Check(!RivalRetailVendor(firm) && !RivalFactorySettlement(firm), "precertification retail and factory closed");
        var operatorBefore = RivalStudio(success.Maker);
        decimal openingCash = operatorBefore.Wallet.Available;
        GameMonth++;
        var firstWages = operatorBefore.BillStaff(GameMonth, 1);
        Check(firstWages > 0 && operatorBefore.BillStaff(GameMonth, 1) == 0 && operatorBefore.Wallet.Available < openingCash,
            "actual salaries paid exactly once");
        AdvanceHardwareVenturePreparations();
        Check(Industry.HardwareVenturePreparations[failure.Maker].Failed && CourtFrozen(failure.Maker) &&
            !OsProjects.FollowUps.Any(w => w.Id == failureState.WorkId) && !RivalRetailVendor(FindRivalFirm(failure.Maker)),
            "expired preparation cancels R&D and enters court");
        AdvanceRivalProductResearch();
        var state = Industry.HardwareVenturePreparations[success.Maker];
        Check(OsProjects.FollowUps.Any(w => w.Id == state.WorkId && w.CompletedPersonYears > 0) &&
            !system.SupportsHardware(success.Model, 1), "actual crew months accrue without premature publication");
        using var packed = JsonDocument.Parse(CampusPersistence.WriteCampaign(Industry));
        Industry = CampusPersistence.ReadCampaign(packed.RootElement);
        Check(Industry.HardwareVenturePreparations[success.Maker].WorkId == state.WorkId &&
            Industry.HardwareVenturePreparations[failure.Maker].Failed &&
            OsProjects.FollowUps.Any(w => w.Id == state.WorkId && w.CompletedPersonYears > 0),
            "production campaign persistence retains in-progress and failed work");
        for (int i = 0; i < 18 && HardwareVenturePreparing(success.Maker); i++) {
            GameMonth++;
            operatorBefore.BillStaff(GameMonth, 1);
            AdvanceHardwareVenturePreparations();
            AdvanceRivalProductResearch();
        }
        system = OsProjects.FindProduct(system.Id);
        Check(!HardwareVenturePreparing(success.Maker) && system.FindVersion(1).DriverCertificates.Any(c =>
            c.HardwareId == success.Model && c.Fee == 150 && c.LabCost > 0) &&
            OsProjects.OemAgreements.Any(a => a.HardwareId == success.Model && a.MarketKey == "NA/Console/system"),
            "real driver certification followed by same-region OEM execution");
        firm = FindRivalFirm(success.Maker);
        var lot = new IndustryHardwareProduct { Id = firm.ModelQuarter + 1, Blueprint = StoredRivalBlueprint(firm, firm.ModelQuarter), Inventory = 2 };
        decimal cashBeforeInstall = operatorBefore.Wallet.Available;
        int installed = SettleHardwareShipmentPreload(lot, success.Model, RivalTechCompany(success.Maker), region, "probe-paid-lot", 2);
        Check(installed == 2 && cashBeforeInstall - operatorBefore.Wallet.Available == 20 && system.InstallsByHardware[success.Model] == 2,
            "two authorized units use production install settlement with exact OEM debit");
        Check(SettleHardwareShipmentPreload(lot, success.Model, RivalTechCompany(success.Maker), region, "probe-paid-lot", 2) == 0 &&
            cashBeforeInstall - operatorBefore.Wallet.Available == 20, "same batch key does not charge a second time");
        GD.Print("HARDWARE_VENTURE_PREPARATION_CAREER_PASS wages=real driver=certified failed=court installUnits=2 oemDebit=20");
    }
}
#endif
