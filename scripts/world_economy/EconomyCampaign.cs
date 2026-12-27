using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using WorldEconomy;

public partial class IndustryCampaignData
{
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal EconomyCampaignBook Economy { get; set; }
}

internal sealed class EconomyCampaignBook
{
    public int Version { get; set; } = 1;
    public int FirstObserved { get; set; }
    public int Sequence { get; set; }
    public List<Voucher> Pending { get; set; } = [];
    public World Founding { get; set; }
    public MonthClose Published { get; set; }
    public List<PublishedFinancePeriod> PreviousReports { get; set; } = [];
    public Dictionary<int,Area> CompanyAreas { get; set; } = [];
    public List<int> UnobservedThrough { get; set; } = [];
    public List<Voucher> UnobservedReceipts { get; set; } = [];
    public List<IndustryIncident> LegacyIncidents { get; set; } = [];
    public List<EconomyNews> News { get; set; } = [];
    public Dictionary<Area, int[]> ObservationStreaks { get; set; } = new();
    public int LastSwanRecessionStart { get; set; } = -1;
    public ImmutableArray<RegisteredShock> ScenarioEvents { get; set; } = [];
}
internal sealed record EconomyNews(int Month, Area? Area, string Id, string Stage, decimal? Peak)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Area? Origin { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public DateOnly? Effective { get; init; }
}
internal sealed record RegionalCensus(long Employed, long Firms, decimal Floor, decimal Occupied);
internal sealed record RegisteredShock(ExternalEvent Fact, Dictionary<Area,decimal> Exposure, string Source, string DurationSource = null,
    DateOnly? WarningDate = null, string WarningSource = null);

public partial class GameManager
{
    private static readonly JsonSerializerOptions EconomyJson = new() {
        RespectRequiredConstructorParameters = true, Converters = { new JsonStringEnumConverter() }
    };
    private static Rules economyRules;
    private static ImmutableArray<RegisteredShock> economyHistory;
    private static ImmutableArray<RegisteredShock> economyScenarioEvents = [];
    private static ImmutableArray<RegisteredShock> EconomyHistoryRegistry {
        get {
            if (economyHistory.IsDefault) {
                using var data = JsonDocument.Parse(Godot.FileAccess.GetFileAsString("res://scripts/world_economy/history.json"));
                economyHistory = data.RootElement.EnumerateArray().Select(row => ReadEconomyEvent(row.GetRawText())).ToImmutableArray();
            }
            return economyHistory;
        }
    }
    private static Rules EconomyRules => economyRules ??= Rules.Read(Godot.FileAccess.GetFileAsString("res://scripts/world_economy/provisional_rules.json"));
    internal static void SetEconomyScenario(Rules rules, ImmutableArray<RegisteredShock> events)
        => (economyRules, economyScenarioEvents) = (rules, events);
    internal static RegisteredShock ReadEconomyEvent(string json)
    {
        var item=JsonSerializer.Deserialize<RegisteredShock>(json,EconomyJson);
        ValidateEconomyEvent(item);
        return item;
    }

    private static void ValidateEconomyEvent(RegisteredShock item)
    {
        if (item?.Fact is not {} f || string.IsNullOrWhiteSpace(f.Id) || !Enum.IsDefined(f.Channel) || !Enum.IsDefined(f.Origin) ||
            f.Impulse is <0 or >1 || f.DurationMonths < 1 || string.IsNullOrWhiteSpace(item.Source) || item.Exposure==null ||
            !KnownEconomyAreaSet(item.Exposure.Keys) || item.Exposure.Values.Any(e => e is <0 or >1))
            throw new JsonException("Invalid historical economic input");
        if (item.WarningDate is DateOnly warning && (string.IsNullOrWhiteSpace(item.WarningSource) ||
            (f.Effective.Year - warning.Year) * 12 + f.Effective.Month - warning.Month is < 1 or > 3))
            throw new JsonException("Invalid economic event warning");
    }
    private static readonly Area[] ActiveEconomyAreas = EconomicRegionCatalog.ActiveIds.Select(Enum.Parse<Area>).ToArray();
    private static readonly Area[] LegacyEconomyAreas = EconomicRegionCatalog.LegacyIds.Select(Enum.Parse<Area>).ToArray();
    internal static bool KnownEconomyAreaSet(IEnumerable<Area> areas) =>
        areas.ToHashSet().SetEquals(ActiveEconomyAreas) || areas.ToHashSet().SetEquals(LegacyEconomyAreas);
    private static Area EconomyArea(string region) => EconomicRegionCatalog.LegacyId(region) != null
        ? Enum.Parse<Area>(region) : throw new ArgumentException("Unknown economic region: " + region);
    private Area EconomyHome => EconomyArea(HomeRegion);
    private Area FirmArea(CompetitorLegalCompany c) => c.Id == 0 ? EconomyHome :
        EconomyArea(c.Divisions.OrderByDescending(d=>d.Staff).ThenBy(d=>d.Kind).FirstOrDefault()?.Hub ??
            (c.RegisteredOffice ?? ResolveCompanyOffice(c)).Region);
    private EconomyCampaignBook EBook => Industry.Economy ??= new() {FirstObserved=Industry.LastMonth+1};
    private static Product EconomyProduct(IndustryHardwareBlueprint b) => b.Form is IndustryDevice.Coprocessor ? Product.Chips : Product.Devices;
    private VoucherId PostEconomy(int month, string actor, string business, string document, Area area, Entry entry)
    {
        if (!HasIndustryCampaign) return null;
        var book=EBook;
        if (month <= (book.Published?.Next.Closed ?? Industry.LastMonth)) throw new InvalidOperationException("Economic voucher against closed period");
        var id = new VoucherId(month, actor, business, document, checked(++book.Sequence));
        book.Pending.Add(new(id, area, entry));
        return id;
    }
    // Use the paid market line at fulfillment. The stock reconciliation below uses only measured closing goods.
    private void PostEconomicSale(string actor, string document, Area area, Product product, long orders, long units,
        double gross, string channel = "direct", string importSource = null, bool intermediate = false) =>
        PostEconomy(GameMonth, actor, "sale", document, area, new Sale(product, orders, units, (decimal)gross) {
            Intermediate = intermediate,
            PriceItem = intermediate ? null : RegionalEconometrics.Key(product.ToString(), actor, document, channel, importSource)
        });
    private void PostFabActivity(string owner, string line, string region, long capacity, long made, long leasedOut)
    {
        if (capacity > 0) PostEconomy(GameMonth, owner, "fab-activity", line, EconomyArea(region), new FabActivity(capacity, made, leasedOut));
    }

    private void PostPlayerFabActivity(IndustryHardwareLine line)
    {
        if (line.Tooling != IndustryTooling.Assembly || GameMonth < line.RetoolUntil) return;
        string region = LatestFactoryReceipt([line])?.Region ?? EngineeringFabRegion;
        PostFabActivity("player", line.CapitalId.ToString(System.Globalization.CultureInfo.InvariantCulture), region,
            line.Capacity, line.LastBuilt, line.LastRented);
    }

    private void PostFoundryIntake(string buyer, Area area, int model, IndustryHardwareFactory.FoundryIntake receipt)
    {
        if (receipt.Units == 0) return;
        string document = model.ToString(System.Globalization.CultureInfo.InvariantCulture);
        // The purchased inputs enter and leave the chip market together as they are incorporated
        // into the buyer's finished inventory. Observe the actual supplier invoice and elapsed lead.
        PostEconomy(GameMonth, buyer, "foundry-arrival", document, area,
            new Goods(Product.Chips, 0, 0, Arrived: receipt.Units, ArrivalUnitMonths: receipt.UnitMonths));
        PostEconomy(GameMonth, buyer, "foundry-purchase", document, area,
            new Sale(Product.Chips, receipt.Units, receipt.Units, receipt.Invoice));
    }
    private void PostDesignWinSettlement(string region, IndustryHardwareProduct model, int ordered, int shipped, int fromFoundry, double gross)
    {
        if (ordered == 0) return;
        var area = EconomyArea(region);
        var product = EconomyProduct(model.Blueprint);
        string document = model.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        int made = shipped - fromFoundry;
        // Prepaid finished units stay in the contract's consignment book until delivered.
        if (shipped > 0) PostEconomy(GameMonth, "player", "design-win-supply", document, area,
            new Goods(product, made, made, BoundaryIn: fromFoundry));
        PostEconomy(GameMonth, "player", "design-win-sale", document, area,
            new Sale(product, ordered, shipped, (decimal)gross) { Intermediate = true });
    }
    private double PostDirectRetail(RegionalShelf shelf,string item,Product product,int orders,int sold,double unitPrice, Action<string,int> onRetail = null, int? form = null) {
        if (shelf==null || !shelf.Quotas.TryGetValue(item,out var quotas) || quotas.Count==0) {
            double homeGross = sold * unitPrice * RegionPrice(HomeRegion);
            PostEconomicSale("player",item,EconomyHome,product,orders,sold,homeGross);
            onRetail?.Invoke(HomeRegion, sold);
            return homeGross - (double)F21BookRetail(null, HomeRegion, homeGross);
        }
        var qualified=AllocateCompetitorStock(quotas.Select(q=>q.Units).ToArray(),orders,GameMonth);
        var delivered=AllocateCompetitorStock(qualified,sold,GameMonth);
        var retail = new Dictionary<string,int>(StringComparer.Ordinal);
        double gross = 0;
        for(int i=0;i<quotas.Count;i++) if(qualified[i]>0) {
            string region = quotas[i].Region;
            double localGross = unitPrice * quotas[i].PriceRatio * delivered[i];
            gross += localGross - (double)F21BookRetail(null, region, localGross);
            quotas[i].Area?.RecordStockout(form, qualified[i] - delivered[i]);
            PostEconomicSale("player",item,EconomyArea(region),product,qualified[i],delivered[i],localGross);
            retail[region] = retail.GetValueOrDefault(region) + delivered[i];
        }
        // Court orders above the quoted retail pool are fulfilled at the issuer's location.
        int extraOrders=orders-qualified.Sum(), extraSold=sold-delivered.Sum();
        if(extraOrders>0) {
            double courtGross = extraSold * unitPrice * RegionPrice(HomeRegion);
            gross += courtGross - (double)F21BookRetail(null, HomeRegion, courtGross);
            PostEconomicSale("player",item+"/court",EconomyHome,product,extraOrders,extraSold,courtGross, intermediate: true);
            retail[HomeRegion] = retail.GetValueOrDefault(HomeRegion) + extraSold;
        }
        foreach (var (region, units) in retail) onRetail?.Invoke(region, units);
        return gross;
    }
    internal int ConsumerVoucherAccountingMonth => KernelNextBookMonth;
#if DEBUG
    internal sealed record ConsumerPostingObservation(VoucherId Voucher, string Actor, string Region,
        string PriceItem, int SellerLegalId, int[] ControlChain, int SliceCount, int RefundUnits, int BusinessMonth);
    internal Action<ConsumerPoolKey, ConsumerOpeningFunding> ConsumerOpeningObserved;
    internal Action<ConsumerPostingObservation> ConsumerPostingObserved;
    internal Action<string, int, int, int, string, string> ConsumerCheckoutProbe;
    internal Voucher[] ConsumerCheckoutPublishedProbe(int month) =>
        Industry.Economy?.Published is { } published && published.Next.Closed == month ? published.Applied.ToArray() : [];
#endif

    internal void BookEconomicGameReceipt(GameProject p, GameSalesReceipt receipt, AIStudio seller, string officeId = null) {
        if (HasIndustryCampaign && officeId == null && receipt.RegionalTrades != null) {
            int month = seller == null ? KernelNextBookMonth : StudioPostingMonth;
            foreach (var row in receipt.RegionalTrades) {
                F21RecordRetail(seller, row.SettledGross, row.RetailTax, false, month, row.PlatformRemittance);
            }
        }
        string actor = officeId ?? (seller == null ? "player" : IndustryReplay.StudioKey(seller.Name));
        bool paidTitle = (receipt.Pricing?.Model ?? p.PriceModel) != PriceModel.Free;
        int postingMonth = HasIndustryCampaign ? KernelNextBookMonth : GameMonth;
        Voucher Record(Area area, long orders, long units, decimal gross, string item, decimal? ticketPrice = null)
        {
            var sale = new Sale(Product.Games, orders, units, gross) {
                UnclassifiedFinalUse = !paidTitle,
                PriceItem = paidTitle ? item : null,
                TicketPrice = paidTitle ? ticketPrice : null
            };
            if (HasIndustryCampaign) return new(PostEconomy(postingMonth, actor, "title-direct", p.DesktopId, area, sale), area, sale);
            else if (postingMonth > 0 && (EBook.Published?.Next.Closed ?? 0) < postingMonth)
                EBook.Pending.Add(new(new(postingMonth, actor, "title-direct", p.DesktopId, checked(++EBook.Sequence)), area, sale));
            return null;
        }
        if (receipt.Trade is { } trade) {
            foreach (var line in trade.Lines.Where(l => l.Paid > 0 || l.Stockout > 0 || l.Refunds > 0 || l.ConsumerPaymentShortfall > 0)) {
                // Retail line already distinguishes refunds, physical media, retail path and gray imports.
                string key = RegionalEconometrics.Key(Product.Games.ToString(), actor, p.DesktopId,
                    line.Sku.Form.ToString(), line.Sku.ModelId, line.Sku.Medium.ToString(), line.Route.ToString(),
                    line.B01System, line.B01SystemMajor.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    line.B01Device, line.ChannelOwner, line.ImportSource, line.Preorders > 0 ? "preorder" : null);
                if (line.ConsumerAuthorizations is { Length: > 0 }) GameConsumers.Settlement.RequireUnpostedLine(line);
                var posted = Record(EconomyArea(line.Region), (long)line.Paid + line.Stockout + line.Refunds + line.ConsumerPaymentShortfall, line.Paid,
                    (decimal)GameTradeMath.Money(line.Price * line.Paid), key, (decimal)line.Price);
                if (line.ConsumerAuthorizations is { Length: > 0 })
                {
#if DEBUG
                    ConsumerCheckoutProbe?.Invoke("posted", receipt.Month, posted.Id.Close, seller == null ? postingMonth : StudioPostingMonth, posted.Id.Actor, posted.Id.Document);
#endif
                    GameConsumers.Settlement.CapturePostedLine(line, posted);
#if DEBUG
                    if (ConsumerPostingObserved is { } observe && ReadConsumerSellerControl(seller) is { } live)
                        observe(new(posted.Id, live.VoucherActor, line.Region, key, live.SellerLegalId,
                            live.ControlChain.ToArray(), line.ConsumerAuthorizations.Length, line.Refunds, receipt.Month));
                    ConsumerCheckoutProbe?.Invoke("captured", receipt.Month, posted.Id.Close, seller == null ? postingMonth : StudioPostingMonth, posted.Id.Actor, posted.Id.Document);
#endif
                }
            }
            return;
        }
        long kept = receipt.Units, issued = kept + receipt.Refunds;
        decimal gross = issued > 0 ? (decimal)receipt.Gross * kept / issued : 0;
        long orders = Math.Max(kept, (long)Math.Clamp(Math.Round(receipt.Audit?.Orders ?? issued), 0, int.MaxValue));
        Record(EconomyHome, orders, kept, gross, RegionalEconometrics.Key(Product.Games.ToString(), actor,
            p.DesktopId, p.Platform.ToString(), "unsegmented"), receipt.Pricing is { } terms ? (decimal)terms.UnitValue : null);
    }
    private void PostPlayerPrincipal(string document, Credit receipt) =>
        PostEconomy(KernelNextBookMonth,"player","principal",document,EconomyHome,receipt);
    private void PostPlayerBill(decimal due, string document)
    {
        if (HasIndustryCampaign && due > 0) PostPlayerPrincipal(document, Credit.Book(due: due));
    }
    private void ConvertPlayerBankClaim()
    {
        if (Loan.Principal > 0) PostPlayerPrincipal("pledged-claim", Credit.Book(converted: Loan.ExactPrincipal,
            accelerated: Loan.ExactPrincipal - Loan.BilledPrincipal));
        Loan.PayOff();
        ScheduleDmPlayerBankDue();
    }
    // Additional canonical producers (research, energy, employment, bilateral trade) use the same transaction boundary.
    internal void PostWorldEconomyReceipt(Voucher row)
    {
        if (!HasIndustryCampaign || row.Id.Close != KernelNextBookMonth || KernelPhase==IndustryKernelPhase.Rivals)
            throw new InvalidOperationException("Economic receipt outside execution phase");
        EBook.Pending.Add(row);
    }
    private Area BankArea(string studio) => PopulationCompany(studio) is {} c ? FirmArea(c) : EconomyHome;
    private void PostRivalBank(string name, CompetitorWorkout account, Credit receipt)
    {
        account.BankRegion ??= BankArea(name);
        PostEconomy(KernelPhase is IndustryKernelPhase.Organization ? GameMonth : KernelNextBookMonth,
            IndustryReplay.StudioKey(name),"principal","working-capital",account.BankRegion.Value,receipt);
    }
    private Dictionary<(Area,Product),long> EconomicStock()
    {
        var stocks=new Dictionary<(Area,Product),long>();
        void Add(Area a,Product product,long units) => stocks[(a,product)]=checked(stocks.GetValueOrDefault((a,product))+units);
        void Count(Area home,IEnumerable<IndustryHardwareProduct> models,IndustryDistributionState dealers) {
            var lookup=models.ToDictionary(p=>p.Id);
            foreach(var p in lookup.Values) Add(home,EconomyProduct(p.Blueprint),(long)p.Inventory+p.BinBook.Stock);
            foreach(var shelf in dealers.Shelves) if(lookup.TryGetValue(shelf.Device,out var p)) Add(EconomyArea(shelf.Region),EconomyProduct(p.Blueprint),shelf.Units);
        }
        Count(EconomyHome,Hardware.Products,Channels);
        foreach(var firm in MarketRivals.Firms.Where(f=>f.Manufacturing!=null)) {
            var legal=PopulationCompany(firm.Name);
            Count(legal==null ? EconomyHome : FirmArea(legal),firm.Manufacturing.Models,firm.Manufacturing.Dealers);
        }
        return stocks;
    }
    private Dictionary<Area,RegionalCensus> EconomicCensus()
    {
        var census=ActiveEconomyAreas.ToDictionary(a=>a,a=>new RegionalCensus(0,0,0,0));
        var home=EconomyHome;
        census[home]=census[home] with {Firms=1};
        if (HasIndustryCampaign) {
            foreach (var (region,count) in EcoOfficeEmployment()) AddStaff(EconomyArea(region),count);
        } else {
            AddStaff(home,_empMgr?.Employees.Count??0);
            foreach (var division in Empire.Divisions) AddStaff(EconomyArea(division.Hub), division.Staff);
        }

        var activeStudios = new Dictionary<string, AIStudio>(StringComparer.Ordinal);
        if (_competitor != null) {
            foreach (var studio in _competitor.OperatingStudios) activeStudios.TryAdd(studio.Name, studio);
        }
        var firmsWithHoldings = new Dictionary<string, IndustryRivalFirm>(StringComparer.Ordinal);
        foreach (var firm in MarketRivals.Firms) {
            if (firm.EmpireHoldings.Count > 0) firmsWithHoldings.TryAdd(firm.Name, firm);
        }
        foreach (var company in Population.Active) {
            if (company.Id == 0) continue;
            var area = FirmArea(company);
            census[area] = census[area] with { Firms = census[area].Firms + 1 };
            if (!activeStudios.TryGetValue(company.Name, out var studio)) continue;
            AddStudioOfficeCensus(census, studio);
            var office = EconomyArea((company.RegisteredOffice ?? ResolveCompanyOffice(company)).Region);
            int available = studio.EmployeeCount;
            // An acquired holding already occupies seats in the studio's payroll roster.
            if (firmsWithHoldings.TryGetValue(company.Name, out var firm)) {
                foreach (var holding in firm.EmpireHoldings) {
                    int staff = Math.Min(available, holding.RetainedStaff);
                    AddStaff(holding.FabRegion is { } region ? EconomyArea(region) : office, staff);
                    available -= staff;
                }
            }
            foreach (var division in company.Divisions) {
                int staff = Math.Min(available, division.Staff);
                AddStaff(EconomyArea(division.Hub), staff);
                available -= staff;
            }
            AddStaff(office, available);
        }

        void AddStaff(Area area, int staff)
        {
            if (staff > 0) census[area] = census[area] with { Employed = census[area].Employed + staff };
        }
        foreach(var f in Estate.Floors) {
            var a=EconomyArea(f.Region);
            if (f.TitleId != 0) {
                var site = Estate.Sites(f.Region).First(s => s.Id == f.TitleId);
                var level = site.Facts.Floors.First(l => l.Id == f.PlanLevel);
                var activeRentals = site.Rentals.Where(r => r.Active && r.Starts <= GameMonth && GameMonth < r.Ends &&
                    (r.Level == 0 || r.Level == level.Id)).ToArray();
                // A signed lease still counts while other parts of the property are being fitted out.
                bool wholeFloorLeased = site.Facts.HostLease?.Level == level.Id || site.Let || site.LetLevels.Contains(level.Id) ||
                    activeRentals.Any(r => r.Room == 0);
                if (site.Work == 0 || wholeFloorLeased || activeRentals.Length > 0) {
                    decimal floorArea = (decimal)level.Area;
                    var selfUsedRooms = site.Facts.Rooms.Where(r => r.Level == level.Id && site.Usable(r));
                    decimal occupied = wholeFloorLeased ? floorArea : activeRentals.Length > 0
                        ? Math.Min(floorArea, activeRentals.Sum(r => (decimal)r.Area) + selfUsedRooms.Sum(r => (decimal)r.Area))
                        : selfUsedRooms.Any() ? floorArea : 0;
                    census[a] = census[a] with { Floor = census[a].Floor + floorArea, Occupied = census[a].Occupied + occupied };
                }
                continue;
            }
            decimal area=(decimal)CR.FloorWidth*CR.FloorDepth;
            census[a]=census[a] with {Floor=census[a].Floor+area,Occupied=census[a].Occupied+(f.Division==CampusEstate.Vacant ? 0 : area)};
        }
        return census;
    }
    private void CloseWorldEconomy()
    {
        var book=EBook; var prior=book.Published?.Next ?? (GameMonth == 1 ? book.Founding : null);
        if (prior?.Closed==GameMonth) return;
        if (prior!=null && prior.Closed!=GameMonth-1) {book.UnobservedThrough.Add(GameMonth-1); book.FirstObserved=GameMonth;}
        if (book.Pending.Any(v=>v.Id.Close<GameMonth)) {
            book.UnobservedReceipts.AddRange(book.Pending.Where(v=>v.Id.Close<GameMonth)); book.Pending.RemoveAll(v=>v.Id.Close<GameMonth);
        }
        RouteLegacyEconomyPending();
        var rows=book.Pending.Where(v=>v.Id.Close==GameMonth).ToList();
        var companyAreas=Population.Active.Where(c=>c.Id!=0).ToDictionary(c=>c.Id,FirmArea);
        var stock=EconomicStock(); var census=EconomicCensus(); var regions=ImmutableArray.CreateBuilder<Region>();
        var jobseekers = F21RegionalJobseekers();
        var statement=KernelLastStatement;
        if (statement?.Month==GameMonth) rows.Add(ExistingBooks.Finance(new(GameMonth,"player","finance","company-close"),EconomyHome,statement,_res.ExactCash));
        var rowsByArea = rows.ToLookup(row => row.Area);
        var presentCompanies = companyAreas.ToLookup(row => row.Value, row => row.Key);
        var previousCompanies = book.CompanyAreas.ToLookup(row => row.Value, row => row.Key);
        var futureCredit = book.Pending.Where(v => v.Id.Close > GameMonth && v.Entry is Credit).ToLookup(v => v.Area, v => (Credit)v.Entry);
        var bankAccounts = Population.Active.Select(c => (Company: c, Account: Court.Companies.GetValueOrDefault(c.Id)))
            .Where(x => x.Account is { BankPrincipal: > 0 })
            .ToLookup(x => x.Account.BankRegion ?? (x.Company.Id == 0 ? EconomyHome : companyAreas[x.Company.Id]), x => x.Account);
        bool contiguous=prior?.Closed==GameMonth-1;
        var priorRegions = prior?.Regions.ToDictionary(r => r.Area);
        var formerMarket = priorRegions?.GetValueOrDefault(Area.EM);
        var openingStock = formerMarket?.Sectors.ToDictionary(s => s.Product, s =>
            EmpireRegionalEconomyData.SplitMarketUnits(s.Stock, CalendarYearAt(GameMonth - 1)));
        var emergingIndices = EconomicRegionCatalog.EmergingIds.Select((id, i) => (Area: EconomyArea(id), Index: i)).ToDictionary(x => x.Area, x => x.Index);
        foreach(var area in ActiveEconomyAreas) {
            var last = priorRegions?.GetValueOrDefault(area);
            var old = contiguous ? last : null;
            bool rebase = formerMarket != null && emergingIndices.TryGetValue(area, out _);
            var current=census[area]; var local=rowsByArea[area];
            var paid=local.Select(v=>v.Entry).OfType<Sale>().ToLookup(s=>s.Product);
            var flows=local.Select(v=>v.Entry).OfType<Goods>().ToLookup(g=>g.Product);
            var loans=local.Select(v=>v.Entry).OfType<Credit>().ToArray();
            var sectors=ImmutableArray.CreateBuilder<Sector>();
            void Derived(string id,Entry e) => rows.Add(new(new(GameMonth,"region","reconcile",area+"/"+id),area,e));
            foreach(var product in Enum.GetValues<Product>()) {
                long sold=paid[product].Sum(s=>s.Units), closing=stock.GetValueOrDefault((area,product));
                bool stocked=product!=Product.Games;
                var previous = old?.Sectors.First(s => s.Product == product);
                if (rebase) {
                    var former = formerMarket.Sectors.First(s => s.Product == product);
                    previous = former with { Stock = openingStock[product][emergingIndices[area]] };
                }
                // Never let the first observed mix define the constant-price unit after a migrated save.
                decimal basis = previous?.BasePrice ?? (product == Product.Chips ? EconomyRules.ChipBase :
                    product == Product.Games ? EconomyRules.GameBase : EconomyRules.DeviceBase);
                var sector=previous ?? new Sector(product,basis,basis,stocked,product!=Product.Chips,stocked ? closing : 0);
                sectors.Add(sector);
                long made=flows[product].Sum(g=>g.Made),arrived=flows[product].Sum(g=>g.Arrived),removed=flows[product].Sum(g=>g.Scrapped);
                long balance=checked(closing+sold-sector.Stock-made-arrived+removed-flows[product].Sum(g=>g.BoundaryIn)+flows[product].Sum(g=>g.BoundaryOut));
                if (stocked && balance!=0) Derived(product+"/stock-bridge",new Goods(product,0,0,BoundaryIn:Math.Max(0,balance),BoundaryOut:Math.Max(0,-balance)));
                if (!stocked && sold>made) Derived(product+"/fulfilled-licenses",new Goods(product,sold-made,sold-made));
            }
            long firms=old?.Firms??current.Firms, employed=old?.Employed??current.Employed;
            decimal floor=old?.FloorArea??current.Floor, occupied=old?.Occupied??current.Occupied;
            long hires=current.Employed-employed;
            decimal nominal=paid.SelectMany(g=>g).Where(s=>s.Product!=Product.Chips && s.CountsAsFinalConsumption).Sum(s=>s.Gross);
            decimal real=sectors.Where(s=>s.FinalConsumption).Sum(s=>paid[s.Product].Where(x=>x.CountsAsFinalConsumption).Sum(x=>x.Units)*s.BasePrice);
            long entrants=contiguous && !rebase ? presentCompanies[area].Count(id => !book.CompanyAreas.TryGetValue(id, out var oldArea) || oldArea != area) : 0;
            long departures=contiguous && !rebase ? previousCompanies[area].Count(id => !companyAreas.TryGetValue(id, out var newArea) || newArea != area) : 0;
            // A headquarters transfer changes regional membership but is no liquidation. Deduct outward transfers from the exit indicator.
            long transfers=contiguous && !rebase ? previousCompanies[area].Count(id => companyAreas.TryGetValue(id, out var successor) && successor != area) : 0;
            long trueExits=departures-transfers;
            Derived("observed-final-expenditure",new Activity(checked((int)Math.Max(0,hires)),checked((int)Math.Max(0,-hires)),checked((int)entrants),checked((int)departures),
                Math.Max(0,current.Floor-floor),Math.Max(0,floor-current.Floor),Math.Max(0,current.Occupied-occupied),Math.Max(0,occupied-current.Occupied),nominal,real,checked((int)trueExits)));
            decimal bankPrincipal=area==EconomyHome ? Loan.ExactPrincipal + Crisis.Deals.Sum(d => (decimal)d.Principal) : 0;
            decimal billed=area==EconomyHome ? Loan.BilledPrincipal + (decimal)Crisis.RepaymentDue : 0;
            foreach (var account in bankAccounts[area]) {
                bankPrincipal += (decimal)account.BankPrincipal;
                billed += account.BilledCapital;
            }
            // A post-statement restructuring may already have changed contracts for the next open ledger.
            foreach (var later in futureCredit[area]) {
                bankPrincipal -= later.Drawn - later.Repaid - later.WrittenOff - later.Converted;
                billed -= later.Due + later.Accelerated - (later.Repaid - later.Prepaid + later.WrittenOff + later.Converted);
            }
            Derived("billed-principal",new BilledPrincipal(billed));
            decimal debt=old?.Debt??Math.Max(0,bankPrincipal-loans.Sum(l=>l.Drawn-l.Repaid-l.WrittenOff-l.Converted));
            var opening=old??new Region(area,[],checked(employed + jobseekers[area]),employed,firms,debt,floor,occupied,1,1,null,null,null,null,
                Enum.GetValues<Imbalance>().Select(k=>new Pressure(k)).ToImmutableArray());
            // A gap breaks comparative output and stock reconciliation, but does not erase the last
            // matched price observation or the fixed opening sample.
            regions.Add(opening with {
                Sectors = sectors.ToImmutable(), Jobseekers = jobseekers[area],
                MacroSeed = last?.MacroSeed ?? book.Founding?.Regions.FirstOrDefault(r => r.Area == area)?.MacroSeed ?? OpeningMacroSeed(area.ToString()),
                RetailBasket = last?.RetailBasket, OpeningUnemployment = last?.OpeningUnemployment,
                WageMultiplier = last?.WageMultiplier ?? 1,
                ExpectedInflation = last?.RetailBasket == null ? null : last.ExpectedInflation,
                MonetaryPolicyRate = last?.MonetaryPolicyRate
            });
        }
        var world=new World(_calendar.StartYear,GameMonth-1,Industry.Replay?.Seed??(ulong)(uint)MarketRivals.Seed,regions.ToImmutable()) {
            AppliedExternalIds=prior?.AppliedExternalIds??[], Incidents=prior?.Incidents.Select(i => i.Area == Area.EM ? i with { Area = Area.SAS } : i).ToImmutableArray()??[] };
        var streaks = CopyEconomyObservations(book, prior);
        var history = book.ScenarioEvents;
        var close=EconomyClose.Close(EconomyRules,world,GameMonth,EconomyCoverage(world.Regions, rows, history),
            rows,history.Select(row => row.Fact).ToArray(),streaks) with {
            SoftwareExpenditure = CloseSoftwareExpenditure(GameMonth)
        };
        PublishedFinancePeriod.RetainPrevious(book, close);
        foreach (var fact in close.Facts)
            book.News.Add(new(GameMonth, null, fact.Id, "scenario", null) { Origin = fact.Origin, Effective = fact.Effective });
        foreach(var r in close.Regions) foreach(var c in r.Crises.Where(c=>c.Transition is "enter" or "leave"))
            book.News.Add(new(GameMonth,r.Next.Area,c.Next.Kind.ToString(),c.Transition,c.EpisodePeak));
        book.ObservationStreaks = streaks;
        book.CompanyAreas=companyAreas; book.Published=close; book.Pending.RemoveAll(v=>v.Id.Close==GameMonth);
        foreach (var incident in close.Next.Incidents.Where(i => i.Start == GameMonth)) {
            book.News.Add(new(GameMonth,incident.Area,incident.Kind.ToString(),"enter",incident.Impact));
            PublishEconomicIncident(incident);
        }
        int serviceYear = CalendarYearAt(GameMonth - 1), serviceMonth = (GameMonth - 1) % 12 + 1;
        foreach (var row in history.Where(row => row.WarningDate is DateOnly warning && warning.Year == serviceYear && warning.Month == serviceMonth)) {
            book.News.Add(new(GameMonth, EconomyHome, row.Fact.Id, "scenario-warning", null) { Origin = row.Fact.Origin, Effective = row.WarningDate });
            PublishEconomicWarning(row);
        }
        PublishEconomicNews(close, history);
    }
    internal void CloseWorldEconomyForStudio()
    {
        if (HasIndustryCampaign || GameMonth < 1) return;
        var book = EBook;
        if (book.Published?.Next.Closed == GameMonth) return;
        RouteLegacyEconomyPending();
        var studios = _competitor?.Studios.Where(studio => studio.IsOperating).ToArray() ?? Array.Empty<AIStudio>();
        int firms = studios.Length + 1;
        int staff = (_empMgr?.Employees.Count ?? 0) + studios.Sum(studio => studio.EmployeeCount);
        var prior = book.Published?.Next;
        if (prior?.Closed != GameMonth - 1) prior = null;
        var jobseekers = F21RegionalJobseekers();
        var regions = ActiveEconomyAreas.Select(area => {
            var old = prior?.Regions.FirstOrDefault(region => region.Area == area);
            if (old != null) return old with { Jobseekers = jobseekers[area], MacroSeed = old.MacroSeed ?? OpeningMacroSeed(area.ToString()) };
            var sectors = Enum.GetValues<Product>().Select(product => {
                decimal price = product == Product.Chips ? EconomyRules.ChipBase : product == Product.Devices ? EconomyRules.DeviceBase : EconomyRules.GameBase;
                return new Sector(product, price, price, product != Product.Games, product != Product.Chips, 0);
            }).ToImmutableArray();
            int employed = area == EconomyHome ? staff : 0;
            return new Region(area, sectors, employed + (long)jobseekers[area], employed, area == EconomyHome ? firms : 0, 0, 0, 0, 1, 1,
                null, null, null, null, Enum.GetValues<Imbalance>().Select(kind => new Pressure(kind)).ToImmutableArray()) {
                    Jobseekers = jobseekers[area], MacroSeed = OpeningMacroSeed(area.ToString())
                };
        }).ToImmutableArray();
        var home = regions.First(region => region.Area == EconomyHome);
        int employment = staff - (int)home.Employed;
        int companies = firms - (int)home.Firms;
        var transaction = new Activity(Hires: Math.Max(0, employment), Layoffs: Math.Max(0, -employment),
            Opened: Math.Max(0, companies), Exited: Math.Max(0, -companies));
        var rows = book.Pending.Where(v => v.Id.Close == GameMonth).ToList();
        var salesByArea = rows.ToLookup(v => v.Area, v => (Sale)v.Entry);
        foreach (var region in regions) {
            var local = salesByArea[region.Area];
            long units = local.Sum(s => s.Units);
            var household = local.Where(s => s.CountsAsFinalConsumption).ToArray();
            var stocks = region.Area == EconomyHome ? transaction : new Activity();
            rows.Add(new(new(GameMonth, "studio", "region", region.Area + "/employment"), region.Area, stocks with {
                NominalValueAdded = household.Sum(s => s.Gross),
                ConstantPriceValueAdded = household.Sum(s => s.Units) * EconomyRules.GameBase
            }));
            if (units > 0) rows.Add(new(new(GameMonth, "studio", "region", region.Area + "/fulfillment"), region.Area,
                new Goods(Product.Games, units, units)));
        }
        var world = (prior ?? new World(_calendar.StartYear, GameMonth - 1, Industry.Replay?.Seed ?? 0, regions)) with { Regions = regions };
        var streaks = CopyEconomyObservations(book, prior);
        var history = book.ScenarioEvents;
        var close = EconomyClose.Close(EconomyRules, world, GameMonth, EconomyCoverage(regions, rows, history),
            rows, history.Select(row => row.Fact).ToArray(), streaks);
        PublishedFinancePeriod.RetainPrevious(book, close);
        book.Published = close;
        book.ObservationStreaks = streaks;
        book.Pending.RemoveAll(v => v.Id.Close <= GameMonth);
    }

    private void RouteLegacyEconomyPending()
    {
        var book = EBook;
        if (!book.Pending.Any(v => v.Area == Area.EM || v.Entry is ImportClearance { Origin: Area.EM }) &&
            !Court.Companies.Values.Any(c => c.BankRegion == Area.EM)) return;
        var companies = Population.Active.ToDictionary(c => c.Id);
        Area FormerArea(int id)
        {
            if (id == 0 && EconomyHome != Area.EM) return EconomyHome;
            return companies.TryGetValue(id, out var company) && FirmArea(company) is var area && area != Area.EM ? area : Area.SAS;
        }
        foreach (var (id, account) in Court.Companies)
            if (account.BankRegion == Area.EM) account.BankRegion = FormerArea(id);
        for (int i = 0; i < book.Pending.Count; i++) {
            var row = book.Pending[i];
            var destination = row.Area;
            if (destination == Area.EM) {
                int id = row.Id.Actor == "player" ? 0 : Industry.CompanyRegister.Find(row.Id.Actor);
                destination = row.Entry is Sale { Intermediate: false } or ImportClearance ? Area.SAS : FormerArea(id);
            }
            var entry = row.Entry is ImportClearance { Origin: Area.EM } import ? import with { Origin = Area.SAS } : row.Entry;
            if (destination != row.Area || entry != row.Entry) book.Pending[i] = row with { Area = destination, Entry = entry };
        }
    }

    private Dictionary<Area, int[]> CopyEconomyObservations(EconomyCampaignBook book, World prior) =>
        prior?.Closed == GameMonth - 1 && book.ObservationStreaks != null
            ? book.ObservationStreaks.Where(row => row.Key != Area.EM && row.Value?.Length == Enum.GetValues<Imbalance>().Length + 1)
                .ToDictionary(row => row.Key, row => row.Value.Select(value => Math.Clamp(value, 0, 3)).ToArray()) : new();

    private IEnumerable<Envelope> EconomyCoverage(IEnumerable<Region> regions, IEnumerable<Voucher> rows,
        ImmutableArray<RegisteredShock> scenarioEvents)
    {
        if (scenarioEvents.IsDefaultOrEmpty)
            return regions.Select(region => new Envelope(region.Area, true, ImmutableDictionary<string, decimal>.Empty));

        var flows = rows.ToLookup(row => row.Area, row => row.Entry);
        return regions.Select(region => {
            var entries = flows[region.Area];
            bool credit = region.Debt > 0 || entries.OfType<Credit>().Any(c => c.Drawn > 0 || c.Due > 0);
            bool energy = entries.OfType<FactorBill>().Any(f => f.Quantity > 0 && f.Factor is Factor.ElectricityKwh or Factor.FuelMwh);
            bool onsite = region.Occupied > 0 || entries.OfType<Activity>().Any(a => a.LetArea > 0) ||
                region.Area == EconomyHome && GetNodeOrNull<EconomySystemEx>("EconomySystemEx")?.Venues.Count > 0;
            bool trade = entries.OfType<ImportClearance>().Any(t => t.Requested > 0) ||
                EBook.Published?.Regions.FirstOrDefault(r => r.Next.Area == region.Area)?.Trade.Any(t => t.Cleared > 0) == true;
            var exposure = scenarioEvents.ToImmutableDictionary(shock => shock.Fact.Id, shock =>
                (shock.Fact.Channel switch {
                    Transmission.Credit => credit, Transmission.EnergySupply => energy,
                    Transmission.OnsiteDemand => onsite, Transmission.TradeAccess => trade, _ => true
                }) ? shock.Exposure.GetValueOrDefault(region.Area, shock.Exposure.GetValueOrDefault(Area.EM)) : 0m);
            return new Envelope(region.Area, true, exposure);
        });
    }

    internal int BlackSwanRecessionStart => EconomicRegion(EconomyHome.ToString())?.Crises
        .FirstOrDefault(c => c.Next.Kind == Imbalance.Recession)?.Next.Began ?? -1;

    internal bool BlackSwanRecessionEligible
    {
        get
        {
            int began = BlackSwanRecessionStart;
            return began > 0 && began > EBook.LastSwanRecessionStart && EBook.PreviousReports.Any(r => r.Month >= began - 3 && r.Month < began &&
                r.Regions.Any(region => region.Area == EconomyHome && (region.GamesSold > 0 || region.RealOutput > 0)));
        }
    }

    internal void MarkBlackSwanRecession() => EBook.LastSwanRecessionStart = BlackSwanRecessionStart;

    private RegionalClose EconomicRegion(string id) => Industry?.Economy?.Published?.Regions.FirstOrDefault(r=>r.Next.Area==EconomyArea(id));
    private RegionalClose EconomyServiceRegion(string region, int service) =>
        Industry?.Economy?.Published?.Next.Closed == service ? EconomicRegion(region) : null;
    private double OnsiteDemandMultiplier(string region, int service) =>
        (double)(EconomyServiceRegion(region, service)?.Next.OnsiteDemandMultiplier ?? 1);
    internal float VenueDemandMultiplier => HasIndustryCampaign ? (float)OnsiteDemandMultiplier(EconomyHome.ToString(), GameMonth - 1) : 1;
    internal double EconomyDemand(string id) => EconomicRegion(id) is { Next: var region }
        ? (double)(region.Confidence * Math.Clamp(region.RealIncomeMultiplier, .65m, 1.45m)) : 1;

    internal RegionalMacroView RegionalMacro(string region)
    {
        if (EconomicRegionCatalog.LegacyId(region) == null) return null;
        var book = Industry?.Economy;
        var close = EconomicRegion(region);
        var state = close?.Next ?? book?.Founding?.Regions.FirstOrDefault(r => r.Area == EconomyArea(region));
        var seed = state?.MacroSeed ?? OpeningMacroSeed(region);
        return new(region, book?.Published?.Next.Closed ?? 0, seed.Population, seed.MarketUnits, state?.Employed,
            state?.Jobseekers, close?.Unemployment ?? state?.OpeningUnemployment, state?.RetailBasket?.Index,
            state?.RetailBasket == null ? null : close?.Inflation, close?.MatchedRetailItems ?? 0, state?.WageMultiplier ?? 1,
            seed.IncomeIndex * (state?.RealIncomeMultiplier ?? 1));
    }

    internal double RegionalPurchasingPower(string region) => (double)(RegionalMacro(region)?.RealPurchasingPower ?? 1);

    internal double RegionalNominalPurchasingPower(string region)
    {
        if (!EconomicRegionCatalog.IsActive(region)) return 1;
        var close = EconomicRegion(region)?.Next;
        var seed = close?.MacroSeed ?? OpeningMacroSeed(region);
        return (double)(seed.IncomeIndex * (close?.NominalIncomeMultiplier ?? 1));
    }
    private double RegionalHouseholdBudgetPower(string region)
    {
        if (!EconomicRegionCatalog.IsEmerging(region)) return RegionalNominalPurchasingPower(region);
        var local = EconomicRegion(region)?.Next ?? EconomicRegion("EM")?.Next;
        return (double)(LegacyEmergingIncome * (local?.NominalIncomeMultiplier ?? 1));
    }

    internal bool EconomicEpisode(string id,Imbalance kind) => EconomicRegion(id)?.Crises.Any(c=>c.Next.Kind==kind && c.Next.Began.HasValue)==true;
    internal double EconomyQuote(string id,Product p) => EconomicRegion(id)?.Markets.FirstOrDefault(m=>m.Next.Product==p) is {} row ? (double)(row.Next.Quote/row.Next.BasePrice) : 1;
    private decimal ModelIncidentImpact(string region, EconomyIncidentKind kind) =>
        Industry?.Economy?.Published?.Next.Incidents.FirstOrDefault(i => i.Area == EconomyArea(region) && i.Kind == kind && GameMonth <= i.Until)?.Impact ?? 0;
    private double EconomicTradeRisk(string id) => (double)ModelIncidentImpact(id,EconomyIncidentKind.Tariff) +
        (double)(EconomicRegion(id)?.ExternalStressByChannel[(int)Transmission.TradeAccess]??0);
    internal bool HasEconomicRecession => EconomicEpisode(EconomyHome.ToString(),Imbalance.Recession);
    internal double HomeEconomicConfidence => (double)(EconomicRegion(HomeRegion)?.Next.Confidence ?? 1);
    private int EconomicExchangeBps(int sector) => EconomicRegion(HomeRegion) is {} report
        ? ExchangeModel.EconomicBps(report, EconomyRules, sector) : 0;
    internal EconomyPhase HomeEconomyPhase() => HasEconomicRecession ? EconomyPhase.Recession : EconomicRegion(EconomyHome.ToString())?.Growth>0 ? EconomyPhase.Boom : EconomyPhase.Recovery;
    internal void ApplyWorldEconomyToStudio(EconomySystemEx studio) {
        studio.MarketHeatMultiplier=(float)HomeEconomicConfidence;
        studio.CostIndex=(float)EconomyQuote(EconomyHome.ToString(),Product.Devices);
    }
    private static void ValidateWorldEconomySave(IndustryCampaignData state,int month) {
        var b=state.Economy;
        MigrateLegacyEconomyIncidents(state, month);
        b = state.Economy;
        if (b == null) return;
        b.ObservationStreaks ??= new();
        if (b.ScenarioEvents.IsDefault) b.ScenarioEvents = [];
        foreach (var row in b.ScenarioEvents) ValidateEconomyEvent(row);
        if (b.ScenarioEvents.Select(row => row.Fact.Id).Distinct(StringComparer.Ordinal).Count() != b.ScenarioEvents.Length)
            throw new JsonException("Duplicate saved economic event ID");
        if(b.Version!=1 || b.FirstObserved<1 || b.Sequence<0 || b.CompanyAreas==null || b.Pending==null || b.News==null || b.UnobservedThrough==null || b.UnobservedReceipts==null ||
           b.Pending.Any(v=>v?.Id==null || v.Entry==null || v.Id.Close<=state.LastMonth || v.Id.Close>month+1 || !Enum.IsDefined(v.Area))) throw new JsonException("Invalid pending economic journal");
        static bool InvalidMacro(Region r, int close) => r.OpeningUnemployment is < 0 or > 1 ||
            r.RetailBasket?.Month > close || r.Jobseekers is < 0 || r.WageMultiplier <= 0 ||
            r.NominalIncomeMultiplier <= 0 || r.RealIncomeMultiplier <= 0;
        if (b.Founding is { } initial && (initial.Closed != 0 || initial.Regions.IsDefault ||
            initial.Regions.Any(r => r == null) || !KnownEconomyAreaSet(initial.Regions.Select(r => r.Area)) || initial.Regions.Select(r => r.Area).Distinct().Count() != initial.Regions.Length ||
            initial.Regions.Any(r => InvalidMacro(r, 0) || r.Sectors.IsDefault || !r.Sectors.Select(s => s.Product).SequenceEqual(Enum.GetValues<Product>()))))
            throw new JsonException("Invalid world economy opening");
        PublishedFinancePeriod.Trim(b, b.Published?.Next?.Closed ?? 0);
        if(b.Published is not {} close) return;
        if(close.Next==null || close.Next.Closed!=state.LastMonth || close.Next.Regions.IsDefault ||
           close.Regions.IsDefault || close.Regions.Length!=close.Next.Regions.Length || close.Next.AppliedExternalIds.IsDefault || close.Applied.IsDefault ||
           close.Next.Regions.Any(r=>r==null || r.Sectors.IsDefault || r.Pressures.IsDefault || r.Firms<0 || r.Debt<0 || InvalidMacro(r, close.Next.Closed)) ||
           !KnownEconomyAreaSet(close.Next.Regions.Select(r => r.Area)) || close.Next.Regions.Select(r => r.Area).Distinct().Count()!=close.Next.Regions.Length ||
           close.Regions.Any(r => r?.Next == null) || !close.Regions.Select(r => r.Next.Area).SequenceEqual(close.Next.Regions.Select(r => r.Area))) throw new JsonException("Invalid sealed economic month");
        // Old news rows have only the ID. Preserve date and origin if this save still has the source close.
        if (!close.Facts.IsDefaultOrEmpty) {
            for (int i = b.News.Count - 1; i >= 0 && b.News[i].Month == close.Next.Closed; i--) {
                var item = b.News[i];
                if (item.Stage == "historical" && (item.Origin == null || item.Effective == null) &&
                    close.Facts.FirstOrDefault(f => f.Id == item.Id) is {} fact)
                    b.News[i] = item with { Origin = fact.Origin, Effective = fact.Effective };
            }
        }
    }
    public string PublishedEconomicIndicators(string region)
    {
        if (!HasIndustryCampaign || !Enum.TryParse<Area>(region,false,out var a) || !Enum.IsDefined(a) || EconomicRegion(a.ToString()) is not {} r) return "{}";
        var published = PublishedFinanceRegion.From(r);
        var macro = RegionalMacro(region);
        return JsonSerializer.Serialize(new {close=Industry.Economy.Published.Next.Closed,region,coverage="observed-company-and-channel-sector",macro,r.NominalOutput,published.RealOutput,published.Growth,macro.Inflation,r.NextAnnualLoanRate,r.Unemployment,
            confidence=r.Next.Confidence,r.CreditEase,published.Debt,r.DefaultRate,published.Vacancy,r.Next.RentIndex,fab=r.Fab,markets=r.Markets.Select(m=>new {m.Next.Product,m.Next.Stock,m.Sold,m.Orders,m.PaidPrice,m.Utilization,m.ObservedLeadMonths,m.Unfilled}),r.Factors,r.Trade,published.PublishedLeadingIndex,r.Next.EnergyPriceMultiplier,r.Next.OnsiteDemandMultiplier,
            credit=new { r.Drawn, r.Repaid, r.WrittenOff, r.Due, r.CreditBook },
            contractFoundryStarts=Industry.Economy.Published.Applied.Where(v => v.Area == a && v.Entry is ContractFoundryStart)
                .Select(v => {
                    var batch = (ContractFoundryStart)v.Entry;
                    return new { supplier = v.Id.Actor, model = v.Id.Document, process = batch.Process, units = batch.Units, waferStarts = batch.WaferStarts };
                }),
            news=Industry.Economy.News.Where(n=>n.Month==Industry.Economy.Published.Next.Closed && (n.Area==null||n.Area==a)).Select(n=>new {n.Month,n.Area,n.Id,n.Stage,n.Peak}),
            terminalExpenditure=SoftwareExpenditureIndicator(Industry.Economy.Published, r)},EconomyJson);
    }
}
