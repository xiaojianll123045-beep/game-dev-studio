using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private IndustryHardwareBlueprint AssemblyBoard(OfficeComputerBuild cfg)
    {
        var m=PC.Model(cfg.Model);
        var board = new IndustryHardwareBlueprint { OfficeBuild=cfg, Form=m.Portable ? IndustryDevice.Handheld : IndustryDevice.Desktop,
            Workstation=m.Id is "graphics" or "rack", Price=m.HistoricalPrice ?? (PC.BasePrice+PC.RankPrice*(m.Rank-1)),
            Medium=cfg.Parts.Contains("ssd") ? IndustryMedium.SolidState : IndustryMedium.Disk };
        if (!cfg.HardwareParts) return board;
        bool upgradedCpu = cfg.Parts.Contains("cpu_plus");
        board.Architecture = upgradedCpu ? QualifiedHardwareGeneration : board.Architecture;
        if (upgradedCpu && board.Architecture == 1) board.Vf = 2;
        if (cfg.Parts.Contains("ram_plus")) board.Memory = Math.Min(2, HardwareEngineeringStack.MemoryTiers(board.Architecture));
        if (cfg.Parts.Contains("gpu")) board.Accelerator = IndustryAccelerator.Graphics;
        if (!cfg.Parts.Any(id => id is "ssd" or "hdd" or "pcdisk") && !HardwareMediumAvailable(IndustryMedium.Disk))
            board.Medium = IndustryMedium.Cartridge;
        return board;
    }
    private ComputerOffer Assembly(OfficeComputerBuild cfg)
    {
        var board=AssemblyBoard(cfg);
        var quote=HardwareQuoteForBid(board,HardwareEfficiency(board),HardwareCross(PreviousHardware(board),board),board.Bid,officeDraft:true);
        return new("assembly/"+cfg.Model+"/"+string.Join("+",cfg.Parts),cfg,"assembly","",quote,quote.Retail,quote.Retail);
    }
    private IEnumerable<ComputerOffer> OfficeOffers(OfficeComputerBuild cfg)
    {
        if (!ValidOfficeAssembly(cfg)) yield break;
        var assembly=Assembly(cfg); yield return assembly;
        if (PC.Model(cfg.Model).TimeshareRent is int rent)
            yield return assembly with { Key="timeshare/"+assembly.Key, Source="lease", Price=rent, Basis=0 };
        if (cfg.Model!="terminal") {
            foreach (var (source,factor) in new[]{("used",PC.UsedPrice),("refurb",PC.RefurbPrice),("lease",PC.LeaseRate)}) {
                double amount=assembly.Price*factor;
                yield return assembly with { Key=source+"/"+assembly.Key, Source=source, Price=amount, Basis=source=="lease"?0:amount };
            }
        }
        var draft=Hardware.Draft;
        if (draft.OfficeBuild is {} custom && custom.Model==cfg.Model && PC.Valid(custom,WorldTechnology.IsAvailable) && draft.Form==AssemblyBoard(custom).Form) {
            var prev=PreviousHardware(draft); var q=HardwareQuote(draft,HardwareEfficiency(draft),HardwareCross(prev,draft));
            if (HardwareDesignError(draft,q,prev).Length==0) yield return new("draft/"+custom.Model,custom,"assembly","",q,q.Retail,q.Retail);
        }
        string ModelOf(IndustryHardwareBlueprint b) => b.OfficeBuild?.Model ?? (b.Form==IndustryDevice.Desktop ? b.Workstation?"graphics":"business" : null);
        string PeerModelOf(IndustryHardwareBlueprint b) => b.OfficeBuild is { } build && PC.Model(build.Model) != null
            ? build.Model : b.Form == IndustryDevice.Desktop ? (b.Workstation ? "graphics" : "business") : null;
        foreach (var p in Hardware.Products.Where(p=>p.Inventory>0 && p.LaunchMonth<=GameMonth && ModelOf(p.Blueprint)==cfg.Model)) {
            var b=p.Blueprint; var build=b.OfficeBuild ?? new(cfg.Model,PC.Standard(cfg.Model,WorldTechnology.IsAvailable));
            var q=HardwareQuote(b,HardwareEfficiency(b),p.CrossArchitecture);
            yield return new("own/"+p.Id,build,"own",p.Name,q,0,p.InventoryValue/p.Inventory,p.Inventory,p);
        }
        foreach (var firm in MarketRivals.Firms.OrderBy(f=>f.Name,StringComparer.Ordinal)) {
            foreach (var (quarter,sale) in firm.ShippedModels.OrderBy(pair=>pair.Key)) {
                if (sale.TotalShipped<=0 || sale.FirstShipment<0 || sale.FirstShipment>GameMonth || !firm.ModelBlueprints.TryGetValue(quarter,out var b) || PeerModelOf(b)!=cfg.Model) continue;
                var build=b.OfficeBuild ?? new(cfg.Model,PC.Standard(cfg.Model,WorldTechnology.IsAvailable));
                var q=HardwareQuote(b,HardwareEfficiency(b),false);
                double price=quarter==firm.ModelQuarter && firm.Price>0 ? firm.Price : q.Retail;
                yield return new($"peer/{firm.Name}/{quarter}",build,"peer",firm.Name,q with {Retail=price},price,price);
            }
        }
    }
    private IEnumerable<OfficeComputerBuild> UpgradeBuilds(ComputerModel model,string role)
    {
        var initial = NewOfficeBuild(model.Id);
        var groups=PC.Parts.Where(p=>(OfficeComputerCatalog.IsModeledComponent(p.Id) || p.Role == role && HardwarePeripherals.WorkflowGain(p.Id) > 0) && OfficePartAvailable(p, model.Id))
            .GroupBy(p=>p.Group).Select(g=>g.ToArray()).ToArray();
        IEnumerable<OfficeComputerBuild> WithGroup(OfficeComputerBuild cfg,int i) {
            if (i==groups.Length) { yield return cfg; yield break; }
            foreach (var result in WithGroup(cfg,i+1)) yield return result;
            foreach (var p in groups[i].Where(p=>!cfg.Parts.Contains(p.Id))) {
                var selected=cfg.Parts.Where(id=>PC.Part(id).Group!=p.Group).Append(p.Id).Order(StringComparer.Ordinal).ToArray();
                foreach (var result in WithGroup(cfg with {Parts=selected},i+1)) yield return result;
            }
        }
        return WithGroup(initial,0).Where(ValidOfficeAssembly);
    }
    private ComputerAsset MakeAsset(ComputerOffer o,long host,int? owner,double basis)
    {
        var q=o.Quote; bool leased=o.Source=="lease";
        double risk=PC.Failure*(o.Source switch {"used"=>PC.UsedRisk,"refurb"=>PC.RefurbRisk,_=>1});
        int warranty=o.Source switch {"used"=>PC.UsedWarranty,"refurb"=>PC.RefurbWarranty,_=>PC.Warranty};
        return new(Computers.NextId++,o.Build,o.Source,o.Supplier,GameMonth,basis,q.Retail,q.Performance,
            q.Watts*(host==0?1:1-PC.HostPowerShare),PC.Work(o.Build,q.Performance),risk,GameMonth+1+warranty,
            leased?GameMonth+1+PC.LeaseTerm:0,leased?o.Price:0,host,owner) { RelativePerformance = PC.RelativePerformance(o.Build, q.Performance), ServiceMonths = 0 };
    }
    private double GrossComputerResidual(ComputerAsset a) => a==null || a.Basis<=0 || a.Owner.HasValue || a.Source=="lease" ? 0 :
        Math.Floor(a.Basis*PC.Residual*Math.Pow(PC.MonthlyRetention,Math.Max(0,GameMonth-a.Month))*(a.Broken?PC.UsedPrice:1));

    private static double ComputerDisposalFee(double residual) =>
        Math.Round(residual * Math.Clamp(ConstructionPolicy.DemolitionFeeRate ?? 0, 0, 1), MidpointRounding.AwayFromZero);

    private double Residual(ComputerAsset a)
    {
        double gross = GrossComputerResidual(a);
        return gross - ComputerDisposalFee(gross);
    }
    private IEnumerable<ComputerAsset> FutureDevices() => Computers.Seats.Values.Select(s=>s.SwitchMonth.HasValue?s.Next:s.Active).Where(a=>a!=null);
    private static bool SameHost(ComputerAsset host,ComputerOffer o) => host.Build.Model==o.Build.Model && host.Build.Parts.SequenceEqual(o.Build.Parts);
    private sealed record ComputerOrder(string[] Seats, ComputerOffer Offer, long[] Hosts, ComputerAsset[] Returns, double Cash, double Recovery, double BudgetUsed);
    private ComputerOrder PlanComputers(string[] target,ComputerOffer offer,double limit,bool checkFunds=true)
    {
        if (!double.IsFinite(limit) || limit<0) return null;
        var seats=target.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if(offer!=null && seats.Any(key=>WorkplaceVirtualSocket(key) || !WorkplaceAutoEquip(new ComputerSeat(key,0,"office",null))))return null;
        if (seats.Length==0 || offer!=null && seats.Length>offer.Stock) return null;
        var sockets=seats.Select(id=>Computers.Seats.GetValueOrDefault(id)).ToArray();
        if (sockets.Any(s=>s?.SwitchMonth!=null || s?.Active?.Owner!=null) || offer==null && sockets.Any(s=>s?.Active==null)) return null;
        var returns=sockets.Where(s=>s?.Active!=null).Select(s=>s.Active).ToList();
        var counts=FutureDevices().Where(a=>a.Host!=0).GroupBy(a=>a.Host).ToDictionary(g=>g.Key,g=>g.Count());
        foreach (var a in returns.Where(a=>a.Host!=0)) counts[a.Host]--;
        var hosts=new long[seats.Length]; double hostCharge=0;
        if (offer?.Build.Model=="terminal" && offer.Source is "assembly") {
            var remaining=new SortedDictionary<long,int>(Computers.Hosts.Values.Where(h=>!h.Disposed && !h.Broken && SameHost(h,offer)).ToDictionary(h=>h.Id,h=>PC.HostCapacity-counts.GetValueOrDefault(h.Id)));
            long placeholder=0;
            for (int i=0;i<hosts.Length;i++) {
                long host=remaining.FirstOrDefault(p=>p.Value>0).Key;
                if (host==0) { host=--placeholder; remaining[host]=PC.HostCapacity; hostCharge+=offer.Price*PC.HostPriceShare; }
                hosts[i]=host; remaining[host]--; counts[host]=counts.GetValueOrDefault(host)+1;
            }
        }
        returns.AddRange(Computers.Hosts.Values.Where(h=>counts.GetValueOrDefault(h.Id)==0 && !h.Disposed));
        double fraction=hosts.Length>0 && hosts[0]!=0 ? 1-PC.HostPriceShare : 1;
        double cash=(offer?.Price??0)*seats.Length*fraction+hostCharge;
        double budget=offer?.Source switch {"own"=>offer.Basis*seats.Length,"lease"=>cash*PC.LeaseTerm,_=>cash};
        double recover=returns.Sum(Residual);
        if (budget>limit || !double.IsFinite(cash+recover) || checkFunds && !CanPostComputerOrder(recover, cash, out _)) return null;
        return new(seats,offer,hosts,returns.ToArray(),cash,recover,budget);
    }

    private bool CanPostComputerOrder(double recovery, double cost, out bool promoteWallet)
    {
        promoteWallet = false;
        float credit = (float)recovery, debit = (float)cost;
        if (!float.IsFinite(credit) || !float.IsFinite(debit) || credit < 0 || debit < 0 ||
            credit != recovery || cost > 0 && debit == 0) return false;

        // Preserve the legacy wallet when it can post both amounts in full.
        OpeningAmount wallet;
        if (_res.ExactCash == null) {
            float opening = _res.Money, credited = opening + credit;
            if (!float.IsFinite(opening)) return false;
            promoteWallet = (double)credited - opening != credit || (double)credited - (credited - debit) != debit;
            if (!promoteWallet) return debit == 0 || credited >= debit;
            wallet = OpeningAmount.FromFloat(opening);
        } else {
            if (debit == 0 || _res.CanSpendExactMoney(debit)) return true;
            if (credit == 0 || !OpeningAmount.TryRead(_res.ExactCash, out wallet, true)) return false;
        }
        return debit == 0 || wallet.Plus(OpeningAmount.FromFloat(credit)).CompareTo(OpeningAmount.FromFloat(debit)) >= 0;
    }

    private bool CommitComputers(ComputerOrder order) => CommitComputers(order, out _);

    private bool CommitComputers(ComputerOrder order, out double paid)
    {
        paid = 0;
        if (order == null || order.Returns.Any(asset => asset.Disposed) ||
            order.Seats.Any(id => Computers.Seats.GetValueOrDefault(id)?.SwitchMonth != null) ||
            order.Offer?.Product is {} product && product.Inventory < order.Seats.Length ||
            !CanPostComputerOrder(order.Recovery, order.Cash, out bool promoteWallet)) return false;

        if (promoteWallet) _res.RestoreOpeningWallet(OpeningAmount.FromFloat(_res.Money));
        float credit = (float)order.Recovery, debit = (float)order.Cash;
        foreach (var a in order.Returns) {
            if (a.CapitalId!=0) Kernel.Finance.RetireEquipment(KernelRules,a.CapitalId,KernelLastStatement?.Month??Kernel.Month);
            a.Disposed=true;
        }
        if (credit > 0) {
            _res.EarnMoney(credit, "office_resale");
            if (HasIndustryCampaign) Kernel.Finance.Pending.DisposalProceeds += credit;
        }
        var o=order.Offer;
        int revision = _res.CashbookRevision;
        if (debit > 0 && !_res.SpendMoney(debit, o?.Source == "lease" ? "rent" : "office_computer"))
            throw new InvalidOperationException("Office computer posting changed after quotation");
        if (_res.CashbookRevision != revision) paid = -(double)_res.Cashbook[^1].Amount;
        void Capitalize(ComputerAsset a,double cost) {
            if (cost<=0 || !HasIndustryCampaign) return;
            a.CapitalId=++Kernel.Finance.LastLineId;
            Kernel.Finance.Assets.Add(new(IndustryKernelAssetKind.Equipment,KernelNextBookMonth,cost,a.CapitalId,IndustryBasisSource.Posted));
            if(a.Source=="own") Kernel.Finance.Pending.ComputerInventoryTransfer+=cost;
            else Kernel.Finance.Pending.Capex+=cost;
        }
        if (o?.Product is {} p) IndustryHardwareMarkets.RemoveStock(p, order.Seats.Length);
        var newHosts=new Dictionary<long,long>();
        for(int i=0;i<order.Seats.Length;i++) {
            long host=order.Hosts[i];
            if(host<0 && !newHosts.TryGetValue(host,out long real)) {
                var h=MakeAsset(o,0,null,o.Price*PC.HostPriceShare) with {Watts=o.Quote.Watts*PC.HostPowerShare};
                Computers.Hosts.Add(h.Id,h); newHosts[host]=h.Id; Capitalize(h,h.Basis*debit/order.Cash);
            }
            if(host<0) host=newHosts[host];
            var asset=o==null?null:MakeAsset(o,host,null,o.Basis*(host==0?1:1-PC.HostPriceShare));
            if(asset?.Basis>0) Capitalize(asset,o.Source=="own"?asset.Basis:asset.Basis*debit/order.Cash);
            if (!Computers.Seats.TryGetValue(order.Seats[i],out var socket)) Computers.Seats[order.Seats[i]]=socket=new();
            socket.Next=asset; socket.SwitchMonth=GameMonth+1;
        }
        return true;
    }
    private ComputerOrder BestComputerOrder(string[] targets, string role, double budget, string required = null,
        ComputerPolicy policy = null, Func<ComputerOffer, bool> eligible = null, double cashCeiling = double.MaxValue)
    {
        ComputerOrder best = null;
        int bestPriority = -1;
        double bestWork = double.NegativeInfinity;
        double bestPerformance = double.NegativeInfinity;
        int roleIndex = Array.IndexOf(PC.Roles, role);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var model in PC.Models.Where(m => (required == null || required == m.Id) && WorldTechnology.IsAvailable(m.Tech)))
        foreach (var build in UpgradeBuilds(model, role))
        foreach (var offer in OfficeOffers(build))
        {
            if (!seen.Add(offer.Key) || eligible?.Invoke(offer) == false) continue;
            int priority = policy?.SourcePriority(offer.Source) ?? 0;
            double work = PC.Work(offer.Build, offer.Quote.Performance)[roleIndex];
            double performance = PC.RelativePerformance(offer.Build, offer.Quote.Performance);
            int comparison = (priority, work, performance).CompareTo((bestPriority, bestWork, bestPerformance));
            if (comparison < 0) continue;
            var order = PlanComputers(targets, offer, budget);
            if (order != null && (float)order.Cash > cashCeiling) continue;
            if (order == null || comparison == 0 && order.BudgetUsed > best.BudgetUsed) continue;
            if (comparison == 0 && order.BudgetUsed == best.BudgetUsed && string.CompareOrdinal(offer.Key, best.Offer.Key) >= 0) continue;
            best = order;
            bestPriority = priority;
            bestWork = work;
            bestPerformance = performance;
        }
        return best;
    }
}
