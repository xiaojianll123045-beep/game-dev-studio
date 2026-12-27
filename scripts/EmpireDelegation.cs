using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    // Signed work can produce a receipt after the player resumes direct control.
    private bool EmpireOrderCompleted(EmpireCommission order) => order.Step switch {
        EmpireOrderStep.Hosting => order.Reference == 1,
        EmpireOrderStep.Court => GameMonth >= order.Due && !Empire.Cases.Any(c => c.Target == order.Subject && c.Due == order.Due),
        EmpireOrderStep.FabEquipment => Engineering.InstalledTier >= order.Reference,
        EmpireOrderStep.WaferContract => Engineering.ContractProduct == order.Reference && Engineering.ContractStart == order.Due &&
            GameMonth >= order.Due && GameMonth < Engineering.ContractEnd && Engineering.ContractUsed > 0,
        EmpireOrderStep.KernelResearch => HardwareEngineeringBalance.Nodes.Value.Any(n => n.Id == order.Subject && OsProduct.Release?.Plugins.HasFlag(n.Flag) == true),
        _ => false
    };

    private bool FulfillEmpireCommission(EmpireFrame f, EmpireDivision division, EmpireCommission order) => division.Kind switch {
        EmpireKind.OS => FulfillEmpireKernel(division, order),
        EmpireKind.Fab => FulfillEmpireFab(f, division, order),
        EmpireKind.Cloud => FulfillEmpireHosting(f, division, order),
        EmpireKind.Legal => FulfillEmpireLaw(f, division, order),
        _ => false
    };

    private bool FulfillEmpireKernel(EmpireDivision division, EmpireCommission order)
    {
        var os = OsProduct;
        var e = Engineering;
        var targets = EngineeringDevices().Where(t => !t.Archived && (t.Id != "draft" || OsHardwareReady(t.Board)));
        var target = targets.FirstOrDefault(t => t.Id == os.Target) ?? targets.FirstOrDefault();
        if (target == null) return false;
        var board = target.Board;
        var nodes = HardwareEngineeringBalance.Nodes.Value;
        var acquired = PlayerKernelPlugins(WorldTechnology);
        var node = nodes.FirstOrDefault(n => n.Id == order.Subject);
        if (node == null) {
            var eligible = nodes.Where(n => HardwareEngineeringStack.HasCap(board, n.Cap) && KernelPrerequisitesAvailable(n));
            node = eligible.FirstOrDefault(n => acquired.HasFlag(n.Flag) && os.Release?.Plugins.HasFlag(n.Flag) != true);
            if (node == null && e.ResearchDue >= 0) {
                division.Commission = order with { Step = EmpireOrderStep.KernelResearch, Subject = e.ResearchId, Due = e.ResearchDue };
                return false;
            }
            if (node == null) {
                // Mature builds can deliver a paid driver contract for an actual shipped OEM model.
                var device = targets.FirstOrDefault(t => !t.Own && os.CanCertify(t.Id, t.Board));
                return device != null && os.Certify(GameMonth, device.Id, device.Players, device.Board, OsBalance.Value, PayDelegatedOs);
            }
            division.Commission = order with { Step = EmpireOrderStep.KernelResearch, Subject = node.Id };
        }
        if (!acquired.HasFlag(node.Flag)) return false;
        if (os.Release?.Plugins.HasFlag(node.Flag) == true) return true;
        // Publish from the player's current configuration. A failed payment leaves the editable draft intact.
        var previous = os.Plugins;
        var supported = HardwareEngineeringStack.Supported(board, acquired);
        if (!supported.HasFlag(node.Flag) || (previous & ~supported) != 0) return false;
        os.Plugins = previous | supported;
        bool published = false;
        try {
            var mode = os.Release?.Distribution ?? IndustryOsDistribution.Embedded;
            ObserveOperatingSystemContracts();
            published = os.Publish(GameMonth, mode, board, acquired, IndustryTech.CompilerMaturity,
                PublishedCompilerAvailable, OsBalance.Value, PayDelegatedOs);
            if (published) PublishOpenCoreTechnology(os.Release);
            return published;
        } finally { if (!published) os.Plugins = previous; }
    }

    private bool PayDelegatedOs(double amount) => GovernanceCash >= amount && OsPay(amount);

    private bool FulfillEmpireFab(EmpireFrame f, EmpireDivision division, EmpireCommission order)
    {
        if (!EquipmentMarketAvailable) return false;
        if (order.Step == EmpireOrderStep.WaferContract && Engineering.ContractEnd > GameMonth) return false;
        int tier = order.Step == EmpireOrderStep.FabEquipment ? order.Reference : Engineering.InstalledTier + 1;
        if (tier <= 3) {
            if (CanCommissionEquipment(tier))
                return GovernanceCash >= HardwareEngineeringBalance.At("capex", tier) && EngineeringExpand();
            var bid = OutstandingEquipment(RivalPlayer) ?? CurrentEquipmentAuction?.Bids.FirstOrDefault(b => b.Buyer == RivalPlayer && b.Result == EquipmentBidResult.Pending);
            if (bid is { DivisionOrder: true }) {
                var asset = bid.Tier == 3 ? EmpireAssetClass.Packaging : EmpireAssetClass.Equipment;
                return bid.Result == EquipmentBidResult.Delivered && Empire.BuyPlant(f, division, asset, bid.Region);
            }
            double offer = EquipmentReserve * (division.Strategy switch { EmpireStrategy.Frontier => 3, EmpireStrategy.Quality => 2, _ => 1.5 });
            if (bid == null && GovernanceCash >= offer && EngineeringBid(offer))
                bid = CurrentEquipmentAuction.Bids.First(b => b.Buyer == RivalPlayer);
            if (bid != null && bid.Tier == tier && !bid.DivisionOrder)
                division.Commission = order with { Step = EmpireOrderStep.FabEquipment, Reference = tier, Due = bid.Due >= 0 ? bid.Due : EquipmentClose };
            return false;
        }
        var product = Hardware.Products.Where(p => !p.Retired && !p.Runout && p.Overflow && p.ShippedUnits > 0 && p.LastSale?.Orders > 0)
            .OrderByDescending(p => p.LastSale.Orders).ThenBy(p => p.Id).FirstOrDefault();
        if (product == null) return false;
        if (!EngineeringSignContract(product, GovernanceCash)) return false;
        division.Commission = order with { Step = EmpireOrderStep.WaferContract, Reference = product.Id, Due = Engineering.ContractStart };
        return false;
    }

    private bool FulfillEmpireLaw(EmpireFrame f, EmpireDivision division, EmpireCommission order)
    {
        if (order.Step == EmpireOrderStep.Court) return false;
        if (!Empire.LegalTutor || Empire.Aggression == 0 || division.Staff < 5 || f.Month < Empire.LegalCooling) return false;
        var opponent = f.Opponents.Where(o => (f.ProfitableSuit?.Invoke(o) ?? true) &&
            (Empire.Aggression == 2 || o.Patents < Empire.Patents * .60))
            .Where(o => !Empire.Cases.Any(c => c.Target == o.Id) && Empire.Licenses.GetValueOrDefault(o.Id) <= f.Month)
            .OrderBy(o => o.Patents).ThenBy(o => o.Id, StringComparer.Ordinal).FirstOrDefault();
        if (opponent == null || !Empire.FileSuit(f, opponent, false)) return false;
        var suit = Empire.Cases.Single(c => c.Target == opponent.Id);
        division.Commission = order with { Step = EmpireOrderStep.Court, Subject = suit.Target, Due = suit.Due };
        Empire.LegalCooling = f.Month + 12;
        return false;
    }

    private bool FulfillEmpireHosting(EmpireFrame f, EmpireDivision division, EmpireCommission order)
    {
        if (order.Step == EmpireOrderStep.Hosting) {
            if (Empire.HostingOrders.Any(o => o.Route == order.Route)) return false;
            division.Commission = order = order with { Step = EmpireOrderStep.Approved, Subject = "", Due = -1 };
        }
        if (!f.Broadband || _serverMgr == null || !ModAPI.IsFeatureEnabled(ModAPI.Features.ServerSystem)) return false;
        var tenant = MarketRivals.Firms.Where(IndependentRival).Where(r => !DipReplaced(r.Name, RivalPlayer) && RivalStudio(r.Name).Money > 0 && Empire.HostingOrders.All(o => o.Tenant != r.Name))
            .OrderByDescending(r => RivalStudio(r.Name).Money).ThenBy(r => r.Name, StringComparer.Ordinal).FirstOrDefault();
        if (tenant == null) return false;
        if (_serverMgr.HasNoServer && !f.ShippedServer) {
            if (GovernanceCash >= _serverMgr.CurrentTier.NextInfo().PurchaseCost) _serverMgr.UpgradeServer();
            return false;
        }
        if (Empire.CloudStage == 0) {
            if (Empire.ExpandCloud(f, division.Hub, 1)) division.Commission = order with { Step = EmpireOrderStep.HostingBuild };
            return false;
        }
        // Reserve the uncontracted part of wholesale demand. Ordinary clients and other tenants retain their seats.
        int free = (int)Math.Floor(Math.Min(int.MaxValue, Empire.CloudClients * .25)) - Empire.HostingOrders.Sum(o => o.Seats);
        if (order.Step != EmpireOrderStep.HostingBuild) {
            int goal = division.Strategy switch { EmpireStrategy.Frontier => 3, EmpireStrategy.Quality => 2, _ => 1 };
            if (Empire.CloudStage < 3 && (Empire.CloudStage < goal || free <= 0 && Empire.CloudClients > 0)) {
                int next = Empire.CloudStage + 1;
                var sites = f.Rules.Regions.OrderByDescending(r => r.Id == division.Hub)
                    .ThenBy(r => Empire.Assets.Count(a => a.Class == EmpireAssetClass.Datacenter && a.Region == r.Id));
                var site = sites.FirstOrDefault(r => Empire.CanExpandCloud(f, r.Id, next));
                if (site != null && Empire.ExpandCloud(f, site.Id, next)) {
                    division.Commission = order with { Step = EmpireOrderStep.HostingBuild, Subject = site.Id };
                    return false; // Invoice demand and wholesale capacity at the new tier on the next close.
                }
            }
            if (free <= 0 && Empire.CloudClients > 0 && Empire.ExpandCloud(f, division.Hub, Empire.CloudStage))
                division.Commission = order with { Step = EmpireOrderStep.HostingBuild, Subject = division.Hub };
        }
        if (free <= 0) return false;
        int seats = Math.Min(free, 64);
        double rate = (Empire.CloudStage == 1 ? 34 : Empire.CloudStage == 2 ? 8 : 12) * (1 - Empire.CloudDiscount);
        Empire.HostingOrders.Add(new() { Route = order.Route, Tenant = tenant.Name, Seats = seats, Rate = rate, Start = f.Month + 1, Until = f.Month + 13 });
        division.Commission = order with { Step = EmpireOrderStep.Hosting, Subject = tenant.Name, Due = f.Month + 1 };
        return false;
    }

    private double CollectEmpireHosting(double wholesale)
    {
        double remaining = wholesale, receipts = 0;
        Empire.HostingOrders.RemoveAll(order => DipReplaced(order.Tenant, RivalPlayer));
        var booked = new HashSet<string>(StringComparer.Ordinal);
        foreach (var order in Empire.HostingOrders.OrderBy(o => o.Route)) {
            booked.Add(order.Tenant);
            if (GameMonth < order.Start || RivalStudio(order.Tenant) is not { IsOperating: true } tenant) continue;
            double bookedValue = order.Seats * order.Rate;
            double delivered = Math.Min(remaining, bookedValue);
            remaining -= delivered;
            order.LastPaid = CollectTenantCash(tenant, bookedValue, delivered);
            order.Received += order.LastPaid;
            receipts += order.LastPaid;
            var division = Empire.Find(EmpireKind.Cloud);
            if (order.LastPaid > 0 && division?.Commission is {} work && work.Route == order.Route)
                division.Commission = work with { Reference = 1 };
        }
        var spot = MarketRivals.Firms.Where(IndependentRival).Where(r => !booked.Contains(r.Name) && !DipReplaced(r.Name, RivalPlayer)).OrderBy(r => r.Name, StringComparer.Ordinal).ToArray();
        foreach (var r in spot) receipts += CollectTenantCash(RivalStudio(r.Name), remaining / spot.Length, remaining / spot.Length);
        return receipts;
    }

    private double CollectTenantCash(AIStudio studio, double booked, double delivered)
    {
        double rate = DipRate(studio.Name);
        float opening = studio.Money;
        studio.PostCash(-((float)Math.Min(delivered * rate, Math.Max(0, opening) * .005)), StudioCashKind.Contract, "cloud-tenant");
        double paid = (double)opening - studio.Money;
        DipSupply(studio.Name, RivalPlayer, booked * rate, paid,
            Empire.LastCloudSales > 0 ? 1 - Empire.LastCloudCost / Empire.LastCloudSales : 0, rate < 1,
            undelivered: (booked - delivered) * rate);
        return paid;
    }
}
