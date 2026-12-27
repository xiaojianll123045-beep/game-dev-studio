#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    public static void EcoGroupRegression()
    {
        static void Check(bool ok, string label) { if (!ok) throw new InvalidOperationException("eco_group/" + label); }
        var data = new IndustryCampaignData();
        var c = new CompetitorLegalCompany { Id = 1 };
        data.Population.Active.Add(c);
        ValidateIndustryGroups(data,0);
        var staff = new SortedDictionary<EmpireKind,int> { [EmpireKind.Games] = 4, [EmpireKind.Hardware] = 4, [EmpireKind.Cloud] = 2 };
        var sales = new Dictionary<EmpireKind,double> { [EmpireKind.Hardware] = 600 };
        for (int m = 1; m <= 6; m++) {
            c.GroupAccounts = SplitGroupMonth(m,EmpireKind.Games,staff,sales,1000,700,200,100,null,c.GroupAccounts);
            var rows = c.GroupAccounts;
            Check(rows.Sum(r => r.Staff) == 10 && rows.Sum(r => r.Profit) == 300 && rows.Sum(r => r.Investment) == 100,"reconcile");
            Check(rows.Single(r => r.Department == EmpireKind.Cloud).LossMonths == m,"loss-streak");
            Check(rows.Single(r => r.Department == EmpireKind.Cloud).ConfirmedLossMonths == 0,"unresolved-receipts");
            Check(rows.Single(r => r.Department == EmpireKind.Hardware).Profit == 200,"factory");
            ValidateIndustryGroups(data,m);
        }
        sales[EmpireKind.Cloud] = 500;
        c.GroupDecision = new(7,IndustryGroupAction.Train,EmpireKind.Cloud,80);
        var current = SplitGroupMonth(7,EmpireKind.Games,staff,sales,1000,700,200,0,c.GroupDecision,c.GroupAccounts);
        Check(current.Sum(r => r.Revenue) == 1000 && current.Sum(r => r.Investment) == 80,"no-double-credit");
        Check(current.Single(r => r.Department == EmpireKind.Cloud).LossMonths == 0,"recovery");
        c.GroupAccounts = JsonSerializer.Deserialize<IndustryGroupAccount[]>(JsonSerializer.Serialize(current));
        ValidateIndustryGroups(data,7);
        c.GroupAccounts = [current[0],current[0]];
        try { ValidateIndustryGroups(data,7); throw new InvalidOperationException("eco_group/duplicate"); }
        catch (JsonException) { }
        c.GroupDecision = null;
        c.Divisions.Add(new() { Kind = EmpireKind.Games });
        Check(GroupVoucherDepartment(new(8,StudioCashKind.Sale,"software/77/1",500,StudioCashRounding.Nearest)) == EmpireKind.Software,"software-sale");
        Check(GroupVoucherDepartment(new(8,StudioCashKind.Royalty,"language/buyer",500,StudioCashRounding.Nearest)) == EmpireKind.Compiler,"compiler");
        Check(GroupVoucherDepartment(new(79,StudioCashKind.Royalty,"commerce/enterprise",69.31,StudioCashRounding.Nearest)) == EmpireKind.Software,"enterprise-royalty");
        Check(GroupVoucherDepartment(new(79,StudioCashKind.Royalty,"unknown",69.31,StudioCashRounding.Nearest)) == null,"unknown-royalty");
        var studio = new AIStudio { EmployeeCount = 11, Money = 50000 };
        var firm = new IndustryRivalFirm();
        Check(!ExecuteGroupChange(c,studio,firm,8,EmpireKind.Cloud,true,true,"NA") && studio.Money == 50000,"booked-open");
        Check(ExecuteGroupChange(c,studio,firm,8,EmpireKind.Cloud,false,true,"NA") && studio.Wallet.Available == 35000 &&
            c.Divisions.Sum(d => d.Staff) == 11 && c.Divisions[1].Staff == 5,"cross-industry-paid");
        c.GroupAccounts = null;
        staff = new() { [EmpireKind.Games] = 6, [EmpireKind.Cloud] = 5 };
        for (int m = 8; m <= 13; m++)
            c.GroupAccounts = SplitGroupMonth(m,EmpireKind.Games,staff,new(),0,20000,0,0,c.GroupDecision,c.GroupAccounts);
        Check(!ExecuteGroupChange(c,studio,firm,14,EmpireKind.Cloud,true,false) && c.Divisions.Count == 2,"booked-close");
        Check(ExecuteGroupChange(c,studio,firm,14,EmpireKind.Cloud,false,false) && c.Divisions.Single().Staff == 11 &&
            studio.Wallet.Available == 35000,"close-staff");
        var games = new AIStudio { Money = 100000, EmployeeCount = 24 };
        Check(!GroupGameSales(games,14),"no-title-no-sale");
        var account = new GameSalesAccount();
        games.Releases.Add(new() { MarketSales = new() { Account = account } });
        account.RegionalReceipts.Add(new(13,2,40,30));
        Check(!GroupGameSales(games,14),"expired-sale");
        account.RegionalReceipts.Add(new(14,1,20,15));
        Check(!GroupGameSales(games,14),"uncollected-or-legacy-receipt");
        games.Releases[0].MarketSales.F17TitleDeductions = new() { [15] = 10 };
        account.RecordGroupNet(15,5m);
        Check(!GroupGameSales(games,14) && GroupGameSales(games,15),"deferred-net-no-double-deduction");
        for (int pass = 0; pass < 2; pass++)
            account = JsonSerializer.Deserialize<GameSalesAccount>(JsonSerializer.Serialize(account));
        games.Releases[0].MarketSales.Account = account;
        Check(account.GroupNetByMonth[15] == 5m && GroupGameSales(games,15),"reload-net-once");
        account.RecordGroupNet(15,-5m);
        Check(!GroupGameSales(games,15),"no-net-after-shares");
        var designer = new IndustryRivalFirm();
        var permission = new PopulationProjectPermissions((1u << (int)EmpireKind.Hardware) | (1u << (int)EmpireKind.Engine),false,false,false,true);
        Check(permission.Allows("generation","") && permission.Allows("discount","") && !permission.Allows("research","") &&
            !permission.Allows("sdk",""),"peripheral-business-only");
        Check((permission with { Research = true }).Allows("research",""),"capital-unlocks-research");
        foreach (var tier in new[] { CompetitorTier.Specialist, CompetitorTier.Full }) {
            var independent = new CompetitorLegalCompany { Id = 3, Tier = tier, Divisions = [new() { Kind = EmpireKind.Games }] };
            var owner = new AIStudio { Money = 40000, EmployeeCount = 10 };
            Check(ExecuteGroupChange(independent,owner,null,15,EmpireKind.Compiler,false,true,"NA") &&
                owner.Wallet.Available == 25000 && independent.Divisions.All(d => d.Staff == 5),"equal-service-access/" + tier);
            Check(!ExecuteGroupChange(independent,owner,null,21,EmpireKind.Compiler,false,true,"NA") &&
                owner.Wallet.Available == 25000,"no-duplicate/" + tier);
        }
        var publisher = new CompetitorLegalCompany { Id = 2, Asset = "studio", Divisions = [new() { Kind = EmpireKind.Games }] };
        Check(!ExecuteGroupChange(publisher,games,designer,15,EmpireKind.Hardware,false,true,"NA"),"unfunded-design");
        var design = new GroupDesign(new IndustryHardwareBlueprint { Price = 149 },5,12,25000);
        var original = publisher.Divisions.Single();
        Check(GroupReserve(5000,6000,10000,3000,7000) == 40000,"wage-debt-reserve");
        Check(ExecuteGroupChange(publisher,games,designer,15,EmpireKind.Hardware,false,true,"NA",design) &&
            games.Wallet.Available == 60000 && publisher.GroupDecision.Paid == 40000 && designer.ModelBlueprints[5] == design.Board &&
            designer.ShippedModels.Count == 0 && designer.DivestedLines.Count == 0,"paid-board-no-free-stock");
        Check(ReferenceEquals(original,publisher.Divisions[0]) && original.Staff == 12 && games.EmployeeCount == 24,"retain-team");
        Check(!ExecuteGroupChange(publisher,games,designer,15,EmpireKind.Compiler,false,true,"NA"),"same-month-reentry");
        publisher.GroupDecision = JsonSerializer.Deserialize<IndustryGroupDecision>(JsonSerializer.Serialize(publisher.GroupDecision));
        Check(!ExecuteGroupChange(publisher,games,designer,16,EmpireKind.Compiler,false,true,"NA") && games.Wallet.Available == 60000,"decision-reload");
        Check(!ExecuteGroupChange(publisher,games,designer,21,EmpireKind.Hardware,false,true,"NA",design),"duplicate-hardware");
        Check(ExecuteGroupChange(publisher,games,designer,21,EmpireKind.OS,false,true,"NA") &&
            ExecuteGroupChange(publisher,games,designer,27,EmpireKind.Compiler,false,true,"NA") &&
            publisher.Divisions.All(d => d.Knowledge == 0 && d.Staff == 6) && games.Wallet.Available == 30000,"staffed-no-free-tech");
    }
}
#endif
