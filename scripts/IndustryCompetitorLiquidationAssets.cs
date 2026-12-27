using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;

public sealed partial record EmpireTransferredHolding
{
    public int CourtReceiptId { get; init; }
}

public partial class GameManager
{
    private Dictionary<string,int> _courtOriginIds;
    private int CourtOriginId(string name)
    {
        var ids = _courtOriginIds;
        if (ids == null || string.IsNullOrEmpty(name)) return CompetitorCompanyId(name);
        if (ids.TryGetValue(name, out int known)) return known;
        int id = CompetitorCompanyId(name);
        if (id >= 0) ids.Add(name, id);
        return id;
    }
    private static HashSet<int> CourtSources(List<CompetitorCourtLot> auctions, int owner)
    {
        HashSet<int> acquired = null;
        foreach (var sale in auctions) {
            if (sale.Result != CompetitorLotResult.Sold || sale.Winner != owner ||
                sale.Kind is not (CompetitorLotKind.Platform or CompetitorLotKind.IP)) continue;
            int slash = sale.Key?.IndexOf('/') ?? -1;
            if (slash > 0 && int.TryParse(sale.Key.AsSpan(0, slash), NumberStyles.Integer, CultureInfo.CurrentCulture, out var source))
                (acquired ??= new HashSet<int>()).Add(source);
        }
        return acquired;
    }
#if DEBUG
    internal static void CheckCourtSources()
    {
        foreach (var kind in new[]{CompetitorLotKind.Platform, CompetitorLotKind.IP}) {
            var sales = new List<CompetitorCourtLot>();
            string key = kind == CompetitorLotKind.Platform ? PlatformRight(12, 1) : FamilyRight(12, default, default);
            foreach (int buyer in new[]{34, 56, 0, 12}) {
                sales.Add(new() { Kind=kind, Key=key, Winner=buyer, Result=CompetitorLotResult.Sold });
                sales.Add(new() { Kind=kind, Key=key, Winner=99, Result=CompetitorLotResult.Withdrawn });
                foreach (int owner in new[]{12,34,56,0,99}) {
                    var sources = CourtSources(sales, owner);
                    bool eligible = owner == 12 || sources?.Contains(12) == true;
                    if ((eligible && sales.FindLast(s => s.Result == CompetitorLotResult.Sold && s.Key == key && s.Kind == kind).Winner == owner) != (buyer == owner) ||
                        owner == 99 && eligible) throw new InvalidOperationException("Court resale");
                }
            }
        }
        GD.Print("COURT RESALE PASS cases=40");
    }
#endif
    private static string CourtNumber(int n) => n.ToString(CultureInfo.InvariantCulture);
    private static string PlatformRight(int maker, int quarter) => $"{maker}/{quarter}";
    private static string FamilyRight(int origin, GameGenre genre, GameTheme theme) => $"{origin}/{(int)genre}/{(int)theme}";
    private CompetitorCourtLot CourtJudgment(CompetitorLotKind kind,string key) => Court.Auctions.FindLast(a => a.Kind == kind && a.Key == key && a.Result == CompetitorLotResult.Sold);
    private int RightHolder(CompetitorLotKind kind,string key,int origin) => CourtJudgment(kind,key)?.Winner ?? origin;
    public int CourtPlatformOwner(string maker,int modelQuarter)
    {
        int id = CompetitorCompanyId(maker);
        if (id <= 0 || !MarketRivals.Firms.Any(f => f.Name == maker && f.ShippedModels.ContainsKey(modelQuarter))) return -1;
        return RightHolder(CompetitorLotKind.Platform,PlatformRight(id,modelQuarter),id);
    }
    internal void PayCourtPlatformRoyalty(IndustryStudioPlatform model,float fee)
    {
        int id = CourtPlatformOwner(model.Maker,model.Quarter);
        if (id == 0) _res.EarnMoney(fee,"industry_hardware",model.Name,"industry.target.ai.fee");
        else if (RivalStudio(id < 0 ? model.Maker : CourtName(id)) is {} owner) ReceiveStudioRevenue(owner,fee, StudioCashKind.Royalty, model.Quarter.ToString());
    }
    internal bool CourtAllowsPlayerIP(string title)
    {
        if (!HasIndustryCampaign || string.IsNullOrWhiteSpace(title)) return true;
        var judgment = Court.Auctions.FindLast(a => a.Kind == CompetitorLotKind.IP && a.Title == title);
        return judgment == null || RightHolder(CompetitorLotKind.IP,judgment.Key,judgment.Seller) == 0;
    }
    internal string CourtSequel(AIStudio studio, GameGenre genre, GameTheme theme, int month)
    {
        if (!HasIndustryCampaign) return null;
        int id = CompetitorCompanyId(studio.Name);
        var right = Court.Auctions.FindLast(a => a.Kind == CompetitorLotKind.IP && a.Result == CompetitorLotResult.Sold && a.Winner == id &&
            a.Key.EndsWith($"/{(int)genre}/{(int)theme}",StringComparison.Ordinal) && RightHolder(a.Kind,a.Key,id) == id);
        return right == null ? null : GameTitles.LimitName($"{right.Title} {month}");
    }
    private (double Book,int End) CourtLineValue(IndustryHardwareLine line)
    {
        string key = CourtNumber(line.CapitalId);
        var prior = CourtJudgment(CompetitorLotKind.Line,key);
        if (prior != null) return (Math.Max(0,prior.Paid) * Math.Clamp((prior.EndOfLife-GameMonth)/(double)Math.Max(1,prior.EndOfLife-prior.ClosedAt),0,1),prior.EndOfLife);
        var listed = Court.Auctions.Find(a => a.Kind == CompetitorLotKind.Line && a.Key == key);
        if (listed != null) return (listed.Book * Math.Clamp((listed.EndOfLife-GameMonth)/(double)Math.Max(1,listed.EndOfLife-listed.OpenedAt),0,1),listed.EndOfLife);
        var receipts = Engineering.EquipmentAuctions.SelectMany(a => a.Bids).Where(b => b.Result == EquipmentBidResult.Installed && b.InstalledLineId == line.CapitalId).ToList();
        if (receipts.Count > 0) {
            double book = 0; int end = 0;
            foreach (var receipt in receipts) {
                int life = EmpireState.Life(receipt.Tier == 3 ? EmpireAssetClass.Packaging : EmpireAssetClass.Equipment);
                end = Math.Max(end,receipt.Installed+life);
                book += (receipt.Paid+receipt.InstallationPaid)*Math.Clamp((receipt.Installed+life-GameMonth)/(double)life,0,1);
            }
            return (book,Math.Min(end,GameMonth+CourtRules.Value.UsedLifeMonths));
        }
        var voucher = Kernel.Finance.BasisVouchers.FindLast(v => v.Owner == line.CapitalId && v.Disposed);
        int total = (int)KernelRules.AssetLifeYears[(int)IndustryKernelAssetKind.Equipment]*12;
        int remaining = voucher == null ? CourtRules.Value.UsedLifeMonths : Math.Clamp(voucher.Start+total-GameMonth,0,CourtRules.Value.UsedLifeMonths);
        double original = voucher?.OriginalCost ?? IndustryHardwareFactory.LinePrice(0,line.Process);
        return (original*remaining/total,GameMonth+remaining);
    }
    private void ListCourtAssets(CompetitorLegalCompany company, IndustryRivalFirm f, AIStudio s, CompetitorWorkout c, bool final)
    {
        var r = CourtRules.Value;
        c.Until = GameMonth+r.AuctionMonths;
        void List(CompetitorLotKind kind,string key,string title,double book,double liability=0,int life=0,EmpireKind? department=null) {
            if (Court.Auctions.Any(a => a.Seller == company.Id && a.Kind == kind && a.Key == key && a.Result == CompetitorLotResult.Open)) return;
            Court.Auctions.Add(new() { Id = ++Court.LastLot, Seller = company.Id, Kind = kind, Key = key, Title = title, Department = department,
                Book = book, Liability = liability, EndOfLife = life, D0Penalty = life > 0 ? r.D0Penalty : 0, OpenedAt = GameMonth, ClosedAt = c.Until });
        }
        foreach (var d in company.Divisions.Where(d => d.Kind != EmpireKind.Games)) {
            if (f.Asset == "patent" && d.Kind == EmpireKind.Hardware && !final && company.Divisions.Any(other => other.Kind != EmpireKind.Games && other != d)) continue;
            var kind = f.Asset == "patent" && d.Kind == EmpireKind.Hardware ? CompetitorLotKind.Patent : CompetitorLotKind.Division;
            List(kind,CourtNumber((int)d.Kind),EmpireName(d.Kind),r.DivisionDelivery*d.Success+r.DivisionKnowledge*(d.Knowledge+d.PatentHistory),r.TechDebtCost*d.Debt+d.Compliance);
        }
        for (int i=0; i<f.EmpireHoldings.Count; i++) {
            var h = f.EmpireHoldings[i];
            if (h.CourtReceiptId == 0) f.EmpireHoldings[i] = h = h with { CourtReceiptId = ++Court.LastLot };
            double debt = h.Liability*Math.Clamp((24-(GameMonth-h.Month))/24d,0,1);
            List(CompetitorLotKind.Holding,CourtNumber(h.CourtReceiptId),EmpireName(h.Kind),r.DivisionKnowledge*h.Knowledge + 12*h.MonthlyReceipts,debt,department:h.Kind);
        }
        foreach (var line in f.DivestedLines) {
            if (line.CapitalId == 0) line.CapitalId = checked(++Kernel.Finance.LastLineId);
            var value = CourtLineValue(line);
            if (value.Book <= 0 || value.End <= c.Until) continue;
            List(CompetitorLotKind.Line,CourtNumber(line.CapitalId),BusinessText("二手产线","Used line")+" #"+line.CapitalId,value.Book,0,value.End);
        }
        if (!final) return;
        // A right starts with its origin. Only a sale to this estate can add another
        // origin. Keep the original order and let RightHolder resolve later resales.
        var acquired = CourtSources(Court.Auctions, company.Id);
        bool Eligible(int origin) => origin == company.Id || acquired?.Contains(origin) == true;
        bool direct = acquired == null && s != null && f.Name == company.Name && s.Name == company.Name && CourtOriginId(company.Name) == company.Id;
        void ListPlatforms(IndustryRivalFirm origin, int id) {
            foreach (var (quarter,model) in origin.ShippedModels) {
                string key = PlatformRight(id,quarter);
                if (model.Players > 0 && RightHolder(CompetitorLotKind.Platform,key,id) == company.Id)
                    List(CompetitorLotKind.Platform,key,origin.Name+" / Q"+quarter,r.PlatformPerUser*model.Players);
            }
        }
        void ListOwnedFamilies(int origin,IEnumerable<(GameGenre Genre,GameTheme Theme,int Released,string Title,int Sales)> catalogue) {
            foreach (var family in catalogue.GroupBy(g => (g.Genre,g.Theme)).Where(g => g.Count() >= 2)) {
                string key = FamilyRight(origin,family.Key.Genre,family.Key.Theme);
                if (RightHolder(CompetitorLotKind.IP,key,origin) == company.Id)
                    List(CompetitorLotKind.IP,key,family.MinBy(g => g.Released).Title,r.IpPerCopy*family.Sum(g => (double)Math.Max(0,g.Sales)));
            }
        }
        void ListStudioFamilies(int id, AIStudio publisher) =>
            ListOwnedFamilies(id, publisher.Releases.Where(g => !IsOriginalContractWork(publisher, g))
                .Select(g => (g.Genre,g.Theme,g.ReleaseMonth,g.Name,g.Sales)));
        if (direct) {
#if DEBUG
            if (SteamManager.QaIsolationActive && System.Environment.GetEnvironmentVariable("GDT_VERIFY_ORIGINS") == "1") {
                if (!ReferenceEquals(MarketRivals.Firms.Single(x => Eligible(CourtOriginId(x.Name))), f) ||
                    !ReferenceEquals(_competitor.Studios.Single(x => Eligible(CourtOriginId(x.Name))), s))
                    throw new InvalidOperationException("Court origin mismatch");
            }
#endif
            ListPlatforms(f, company.Id);
            ListStudioFamilies(company.Id, s);
        } else {
            foreach (var origin in MarketRivals.Firms) {
                int id = CourtOriginId(origin.Name);
                if (Eligible(id)) ListPlatforms(origin, id);
            }
            foreach (var origin in _competitor.Studios) {
                int id = CourtOriginId(origin.Name);
                if (Eligible(id)) ListStudioFamilies(id, origin);
            }
        }
        var archive = Population.Archive;
        int first = 0, end = archive.Count;
        if (_courtArchiveSorted && acquired == null) {
            first = end = CourtArchiveUpperBound(company.Id);
            while (first > 0 && archive[first - 1].Id == company.Id) first--;
        }
        for (int i = first; i < end; i++) {
            var origin = archive[i];
            if (!Eligible(origin.Id)) continue;
            {
                string publisher = origin.Name;
                ListOwnedFamilies(origin.Id,origin.Works.Where(g => !IsArchivedOriginalWork(publisher, g.Id)).Select(g => (g.Genre,g.Theme,g.Month,g.Title,g.Sales)));
            }
        }
    }
    private bool OwnsCourtLot(CompetitorCourtLot lot,IndustryRivalFirm seller,CompetitorLegalCompany company)
    {
        if (lot.Seller == 0) return OwnsPlayerCourtLot(lot);
        if (seller == null || company == null || !CourtFrozen(company.Id) || seller.Parent.Length > 0 || RivalStudio(seller.Name) is not {} studio || ControlsCorporateStudio(studio)) return false;
        switch (lot.Kind) {
            case CompetitorLotKind.Line:
                bool Matches(IndustryHardwareLine line) => CourtNumber(line.CapitalId) == lot.Key;
                return lot.EndOfLife > GameMonth && seller.DivestedLines.Count(Matches) == 1 && !Hardware.Lines.Any(Matches) &&
                    !MarketRivals.Firms.Any(f => f != seller && f.DivestedLines.Any(Matches));
            case CompetitorLotKind.Holding: return seller.EmpireHoldings.Exists(h => CourtNumber(h.CourtReceiptId) == lot.Key);
            case CompetitorLotKind.Division: case CompetitorLotKind.Patent: return company.Divisions.Exists(d => CourtNumber((int)d.Kind) == lot.Key);
        }
        var key = lot.Key.Split('/');
        if (!int.TryParse(key[0],out int origin) || RightHolder(lot.Kind,lot.Key,origin) != lot.Seller) return false;
        if (lot.Kind == CompetitorLotKind.IP) {
            if (key.Length != 3) return false;
            var studioSource = _competitor.Studios.Find(s => CompetitorCompanyId(s.Name) == origin);
            if (studioSource != null) return studioSource.Releases.Count(g => !IsOriginalContractWork(studioSource, g) && FamilyRight(origin,g.Genre,g.Theme) == lot.Key) >= 2;
            return Population.Archive.Find(c => c.Id == origin) is {} archive && archive.Works.Count(g =>
                !IsArchivedOriginalWork(archive.Name, g.Id) && FamilyRight(origin,g.Genre,g.Theme) == lot.Key) >= 2;
        }
        return key.Length == 2 && int.TryParse(key[1],out int quarter) &&
            MarketRivals.Firms.Find(f => CompetitorCompanyId(f.Name) == origin)?.ShippedModels.ContainsKey(quarter) == true;
    }
    private EmpireKind? CourtDepartment(CompetitorCourtLot lot) => lot.Kind switch {
        CompetitorLotKind.Line => EmpireKind.Fab, CompetitorLotKind.Platform => EmpireKind.Hardware,
        CompetitorLotKind.Holding => lot.Department ?? CourtFirm(lot.Seller)?.EmpireHoldings.Find(h => CourtNumber(h.CourtReceiptId) == lot.Key)?.Kind,
        CompetitorLotKind.Division or CompetitorLotKind.Patent when int.TryParse(lot.Key,out int k) => (EmpireKind)k,
        _ => null
    };
    private bool CourtBidder(int id,CompetitorCourtLot lot)
    {
        if (id == 0) return lot.Seller != 0 && GetCompanyFinance().Phase != CompanyFinancePhase.Liquidation;
        return id != lot.Seller && !CourtFrozen(id) && CourtFirm(id) is { Parent.Length: 0 } f && RivalStudio(f.Name) is {} s &&
            !ControlsCorporateStudio(s) && (CourtDepartment(lot) is not {} kind || PopulationCanAcquire(f.Name,kind));
    }
    private float CourtWallet(int id) => id == 0 ? _res.Money : RivalStudio(CourtName(id))?.Money ?? 0;
    public bool BidCompetitorCourtLot(int lotId,int bidderId,float amount)
    {
        var lot = Court.Auctions.Find(a => a.Id == lotId);
        if (lot is not { Result: CompetitorLotResult.Open } || GameMonth >= lot.ClosedAt || !float.IsFinite(amount) || amount < lot.Reserve ||
            !CourtBidder(bidderId,lot) || amount > CourtWallet(bidderId) || !OwnsCourtLot(lot,CourtFirm(lot.Seller),Population.Active.Find(c => c.Id == lot.Seller)) ||
            lot.Bids.TryGetValue(bidderId,out float previous) && amount <= previous) return false;
        lot.Bids[bidderId] = amount;
        return true;
    }
    private readonly record struct CourtBidInput(int Id, double Budget, int Appetite, float Prior);

    private void PlanCourtBidOrders()
    {
        var lists = new Dictionary<(CompetitorLotKind, EmpireKind?), List<CourtBidInput>>();
        var bidders = new List<CourtBidInput>();
        foreach (var lot in Court.Auctions) {
            if (lot.Result != CompetitorLotResult.Open || GameMonth >= lot.ClosedAt || lot.PendingBids != null) continue;
            var department = CourtDepartment(lot);
            if (!lists.TryGetValue((lot.Kind, department), out var qualified)) {
                lists.Add((lot.Kind, department), qualified = new());
            foreach (var buyer in Population.Active) {
                if (buyer.Id <= 0 || CourtFrozen(buyer.Id) ||
                    FindRivalFirm(buyer.Name) is not { Parent.Length: 0 } || RivalStudio(buyer.Name) is not {} studio ||
                    ControlsCorporateStudio(studio) || department is {} required && !CompetitorCanAcquireDepartment(buyer.Id,required)) continue;
                double budget = CompetitorConfig.Value.Wallet(studio.Money,studio.EmployeeCount);
                if (budget <= 0) continue;
                int appetite = lot.Kind switch {
                    CompetitorLotKind.Line when buyer.Asset == "foundry" => 2,
                    CompetitorLotKind.IP when studio.Releases.Count > 0 => 2,
                    CompetitorLotKind.Patent when buyer.Asset == "patent" => 2,
                    _ => 1
                };
                qualified.Add(new(buyer.Id,budget,appetite,0));
            }
            }
            bidders.Clear();
            foreach (var bidder in qualified)
                if (bidder.Id != lot.Seller)
                    bidders.Add(bidder with { Prior = lot.Bids.GetValueOrDefault(bidder.Id,float.NegativeInfinity) });
            var offers = CalculateCourtBids(lot.Reserve,lot.Book*CourtRules.Value.BidIncrement,bidders);
            if (offers != null) {
                lot.PendingBids = new(GameMonth,offers);
                _courtLotBatch?.Reset();
            }
        }
    }

    private static Dictionary<int,float> CalculateCourtBids(double reserve,double premium,List<CourtBidInput> bidders)
    {
        Dictionary<int,float> offers = null;
        foreach (var bidder in bidders) {
            float offer = (float)Math.Min(Math.Floor(bidder.Budget),Math.Ceiling(reserve + premium*bidder.Appetite));
            if (float.IsFinite(offer) && offer >= reserve && offer > bidder.Prior) (offers ??= new()).Add(bidder.Id,offer);
        }
        return offers;
    }

    private void ApplyCourtBidOrders()
    {
        foreach (var lot in Court.Auctions) {
            if (lot.PendingBids is not {} pending || pending.SignedMonth >= GameMonth) continue;
            lot.PendingBids = null;
            if (pending.SignedMonth != GameMonth - 1 || lot.Result != CompetitorLotResult.Open) continue;
            foreach (var (id,offer) in pending.Offers)
                if (offer > lot.Bids.GetValueOrDefault(id,float.NegativeInfinity) && CourtBidder(id,lot)) lot.Bids[id] = offer;
        }
    }
    private void SettleCourtLot(CompetitorCourtLot lot)
    {
        if (lot.Result != CompetitorLotResult.Open || GameMonth < lot.ClosedAt) return;
        lot.PendingBids = null;
        var seller = CourtFirm(lot.Seller); var company = Population.Active.Find(c => c.Id == lot.Seller);
        if (!OwnsCourtLot(lot,seller,company)) { lot.Result = CompetitorLotResult.Withdrawn; return; }
        foreach (var (id,bid) in lot.Bids.OrderByDescending(b => b.Value).ThenBy(b => b.Key)) {
            if (!CourtBidder(id,lot)) continue;
            int from = bid >= 0 ? id : lot.Seller, to = bid >= 0 ? lot.Seller : id;
            if (bid != 0 && CourtWallet(from) < Math.Abs(bid)) continue;
            float amount = FrontierPatentPayment(CourtWallet(from),CourtWallet(to),Math.Abs(bid));
            float price = bid < 0 ? -amount : amount;
            if ((bid != 0 && amount == 0) || price < lot.Reserve) continue;
            if (lot.Seller == 0) {
                ConveyPlayerCourtLot(lot, id, price);
                lot.Winner = id; lot.Paid = price; lot.Result = CompetitorLotResult.Sold;
                return;
            }
            var s = RivalStudio(seller.Name);
            if (id == 0 && price > 0) {
                bool paid = lot.Kind == CompetitorLotKind.Line ? PayCourtEquipment(lot,price) : _res.SpendMoney(price,"corporate_investment",seller.Name,null);
                if (!paid) continue;
                s.PostCash(price, StudioCashKind.Disposal, lot.Id.ToString());
            } else if (price != 0) {
                if (!PostDiplomacyTransfer(CourtName(from), CourtName(to), amount, "corporate_investment", "corporate_recovery")) continue;
            }
            ConveyCourtLot(lot,seller,company,id,price);
            lot.Winner = id; lot.Paid = price; lot.Result = CompetitorLotResult.Sold;
            ConveyTechEstate(lot, seller.Name);
            return;
        }
        lot.Result = CompetitorLotResult.NoBid;
    }
    private void ConveyCourtLot(CompetitorCourtLot lot, IndustryRivalFirm seller, CompetitorLegalCompany company,int id,float price)
    {
        var target = id == 0 ? null : CourtFirm(id);
        if (lot.Kind == CompetitorLotKind.Line) {
            var line = seller.DivestedLines.Single(l => CourtNumber(l.CapitalId) == lot.Key);
            seller.DivestedLines.Remove(line);
            (target?.DivestedLines ?? Hardware.Lines).Add(line);
            line.PreAuctionRivalCharge = 0;
            if (id == 0) IndustryMonthlyDepreciation = (float)IndustryHardwareMonthlyDepreciation;
            return;
        }
        if (lot.Kind == CompetitorLotKind.IP) {
            if (id == 0 && !_devMgr.AcquiredIPs.Contains(lot.Title)) _devMgr.AcquiredIPs.Add(lot.Title);
            return;
        }
        if (lot.Kind == CompetitorLotKind.Platform) return;
        var divisions = target == null ? Empire.Divisions : Population.Active.Single(c => c.Id == id).Divisions;
        var sellerStudio = RivalStudio(seller.Name);
        var buyerStudio = target == null ? null : RivalStudio(target.Name);
        EmpireDivision moved;
        if (lot.Kind == CompetitorLotKind.Holding) {
            var h = seller.EmpireHoldings.Single(h => CourtNumber(h.CourtReceiptId) == lot.Key);
            seller.EmpireHoldings.Remove(h);
            if (!company.Divisions.Exists(d => d.Kind == h.Kind) && !seller.EmpireHoldings.Exists(other => other.Kind == h.Kind) && !company.SoldDivisions.Contains(h.Kind))
                company.SoldDivisions.Add(h.Kind);
            int staff = SettleAcquiredAssetTalent(sellerStudio,buyerStudio,h.Kind,Math.Min(h.RetainedStaff,sellerStudio.EmployeeCount));
            if (target != null) {
                PopulationCompany(target.Name).SoldDivisions.Remove(h.Kind);
                target.EmpireHoldings.Add(h with { RetainedStaff = staff });
                return;
            }
            moved = new EmpireDivision { Kind = h.Kind, Knowledge = h.Knowledge, PackageStudy = h.PackageStudy, Staff = staff, Target = staff, Hub = h.FabRegion ?? "NA" };
            Empire.Arrears += lot.Liability;
        } else {
            moved = company.Divisions.Single(d => CourtNumber((int)d.Kind) == lot.Key);
            company.Divisions.Remove(moved);
            if (!company.SoldDivisions.Contains(moved.Kind)) company.SoldDivisions.Add(moved.Kind);
            if (target != null) PopulationCompany(target.Name).SoldDivisions.Remove(moved.Kind);
            moved.Staff = SettleAcquiredAssetTalent(sellerStudio,buyerStudio,moved.Kind,Math.Min(moved.Staff,sellerStudio.EmployeeCount));
            if (PopulationDepartment(seller.Asset) == moved.Kind) company.Asset = seller.Asset = "studio";
        }
        var current = divisions.Find(d => d.Kind == moved.Kind);
        if (current == null) divisions.Add(moved);
        else {
            current.Knowledge = Math.Max(current.Knowledge,moved.Knowledge); current.PatentHistory = Math.Max(current.PatentHistory,moved.PatentHistory);
            if (moved.PackageStudy is {} study && (current.PackageStudy == null || current.PackageStudy.Chiplets < study.Chiplets)) current.PackageStudy = study;
            current.Success += moved.Success; current.Compliance += moved.Compliance; current.Debt += moved.Debt;
            current.Staff += moved.Staff; current.Target += moved.Staff;
        }
        if (lot.Kind == CompetitorLotKind.Patent && target == null) IntegratePurchasedPatent();
        if (target != null) RecordCompetitorPuzzleAcquisition(target.Name,lot.Kind == CompetitorLotKind.Patent ? "patent" : moved.Kind == EmpireKind.Fab ? "foundry" : "studio");
    }
    internal double CourtD0(IndustryHardwareLine line) => line == null ? 0 : CourtJudgment(CompetitorLotKind.Line,CourtNumber(line.CapitalId))?.D0Penalty ?? 0;
}
