using System;
using System.Globalization;
using System.Linq;

public readonly record struct ScalePopulation(int Full,int Specialist,int Staffed)
{
    public int Active => Full+Specialist;
}

public partial class GameManager
{
    internal bool ScaleClosesAt(int month) => Industry.LastMonth==month && Population.Month==month && Industry.Competitors.Month==month;
    internal ScalePopulation ScalePopulation()
    {
        EnsureCompetitorPopulation();
        var studios = _competitor.Studios.ToDictionary(s=>s.Name,StringComparer.Ordinal);
        int full=0,specialist=0,staffed=0;
        foreach (var company in Population.Active)
        {
            if (company.Id<=0 || !studios.TryGetValue(company.Name,out var studio) || !studio.IsOperating || ControlsCorporateStudio(studio)) continue;
            if (company.Tier==CompetitorTier.Full) full++; else if (company.Tier==CompetitorTier.Specialist) specialist++;
            if (studio.EmployeeCount>0) staffed++;
        }
        return new(full,specialist,staffed);
    }
    internal int AdmitScaleCompetitors(int needed,ref int serial)
    {
        int admitted=0;
        while (admitted<needed)
        {
            int index=serial++;
            bool full=index%20==0;
            var studio = new AIStudio {
                Name="Scale Studio "+(index+1).ToString("D4",CultureInfo.InvariantCulture),
                FoundedMonth=GameMonth-24-index%73, EmployeeCount=6+index%15,
                Reputation=40+index%31, Fans=1000+index%100*100,
                Money=12_000_000+index%23*250_000, SharesOutstanding=100,
                Strategy=(AIStrategy)(index%4)
            };
            studio.Shareholders.Add(StudioShares.Founder,studio.SharesOutstanding);
            _competitor.Studios.Add(studio);
            if (full)
            {
                bool silicon=index%40==0;
                AddRival(studio,silicon?"silicon":"toys",silicon?"foundry":"hardware",RivalQuarter,IndustryYear);
            }
            else
            {
                string asset=(index%10) switch {0=>"pure_ip",1=>"compiler",_=>"studio"};
                AdmitPopulationCompany(CompetitorCompanyId(studio.Name),studio.Name,studio.FoundedMonth,CompetitorTier.Specialist,asset);
            }
            var company=PopulationCompany(studio.Name);
            if (company is not {OrganizationBound:true} || BoardFor(company.Id)==null)
                throw new InvalidOperationException($"Scale company {studio.Name} failed production admission");
            admitted++;
        }
        if (admitted>0) RefreshDiplomats();
        return admitted;
    }
}

public partial class GameManager
{
    internal static bool CheckSettledStep6Books;
    internal static int CheckedStep6Months;

    private SettledStep6Books InspectSettledStep6Books() => CheckSettledStep6Books ? new(this) : default;

    private string ReadSettledStep6Books() => System.Text.Json.JsonSerializer.Serialize(new {
        playerCash = _res.Money,
        playerCashbook = _res.Cashbook,
        playerTrust = _devMgr.PlayerTrust,
        kernelDevices = Kernel.Devices,
        technology = Industry.Technology,
        hardware = Industry.Hardware,
        activeFrontiers = Industry.Frontiers,
        industryCommerce = Industry.Commerce,
        runtimeFee = Industry.RuntimeFee,
        openSourceThreat = Industry.OpenSourceEngineThreat,
        kernelFinance = Kernel.Finance,
        wafers = MarketRivals.Wafers,
        boards = Industry.CompetitorBoards,
        legalCompanies = Population.Active,
        relations = Industry.Diplomacy,
        registeredCompanies = Industry.CompanyRegister,
        employeeContracts = _empMgr.Employees.Select(employee => new { employee.Id, employee.Salary, employee.ConsideringOffer }),
        competitorProduction = Industry.Competitors.Firms,
        equipment = Engineering.EquipmentAuctions,
        courtAuctions = Court.Auctions.Select(lot => new {
            lot.Id, lot.Result, lot.ClosedAt, lot.Seller, lot.Winner, lot.Paid, lot.Bids
        }),
        releases = _competitor.UpcomingReleases.Select(job => new {job.studio.Name, job.monthsUntil, Title = job.game.Name}),
        rivals = _competitor.OperatingStudios.Select(studio => new {
            studio.Name,studio.Money,studio.EmployeeCount,studio.Strategy,studio.IsListed,studio.SharePrice,
            studio.LastQuarterProfit,studio.LastQuarterRevenue,studio.License,
            studio.Shareholders,studio.Portfolio
        }),
        factories = MarketRivals.Firms.Select(firm => new {
            firm.Name,firm.Price,firm.Performance,firm.MarketShare,firm.LastOrders,firm.LastUnitCost,firm.ModelQuarter,
            firm.DivestedLines,firm.ShippedModels,
            closed = firm.Manufacturing is {} book ? new {
                book.ProductionMonth,book.MarketMonth,book.Built,book.Sales,book.QuarterCash,book.ClosedCash, book.PlanMonth,book.ObservedSales,book.Ewma,book.UnfilledEwma,book.Boom,book.Order,
                book.WaferStarts,book.RegionalSales,book.Dealers,book.Warehouse,book.Models,book.Contract,book.Clearance
            } : null
        })
    });

    private readonly struct SettledStep6Books : IDisposable
    {
        private readonly GameManager game;
        private readonly string atEntry;
        internal SettledStep6Books(GameManager game)
        {
            this.game = game;
            atEntry = game.ReadSettledStep6Books();
        }
        public void Dispose()
        {
            if (game == null) return;
            if (atEntry != game.ReadSettledStep6Books())
                throw new InvalidOperationException($"Step 6 rewrote settled production, market or finance in month {game.GameMonth}");
            CheckedStep6Months++;
        }
    }
}
