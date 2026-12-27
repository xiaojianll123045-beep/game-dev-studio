using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;

public partial class GameManager
{
    // Macro reads the preceding closed month. Player retail already closes monthly.
    private IndustryCompetitorEntrySignals ReadEntrantMarket(int close, IndustryRivalFirm[] firms)
    {
        double sales = 0, cost = 0, opticalMaturity = 0;
        bool optical = false, desktop = false, lowPower = false;
        var scenario = EmpireRules.Value;
        var policy = CompetitorConfig.Value;
        bool containerHardware = false;
        foreach (var p in Hardware.Products.Where(p => p.ShippedUnits > 0 && (p.FirstSale?.Month ?? p.LaunchMonth) <= close)) {
            var board = p.Blueprint;
            if (!IndustryCommercialEdition(board) && p.LastSale is {} receipt && receipt.Month == close && receipt.Units > 0) {
                sales += receipt.HardwareGross;
                cost += IndustryHardwareMarkets.SettledBasis(p, receipt);
            }
            if (p.Retired) continue;
            containerHardware |= board.Plugins.HasFlag(HardwareEngineeringPlugin.Virtual | HardwareEngineeringPlugin.Paging);
            if (board.Medium == IndustryMedium.Disc && !IndustryCommercialEdition(board)) {
                optical = true;
                var quote = HardwareQuote(board, HardwareEfficiency(board), p.CrossArchitecture);
                var wafer = Hardware.Lines.Any(l => HardwareLineAvailable(l, board)) ? quote.Wafer : quote.Foundry;
                opticalMaturity = Math.Max(opticalMaturity, wafer.Yield);
            }
            if (board.Form is IndustryDevice.Handheld or IndustryDevice.Touch or IndustryDevice.Home) {
                var quote = HardwareQuote(board, HardwareEfficiency(board), p.CrossArchitecture);
                lowPower |= !quote.ThermalBlocked && quote.Watts <= CompetitorConfig.Value.MaxWatts;
                if (board.Form == IndustryDevice.Home && board.FirmwareLock &&
                    OsProduct.EmbeddedRevisions.ContainsKey(p.Id) && board.Kernel == HardwareEngineeringKernel.Full &&
                    board.Plugins.HasFlag(HardwareEngineeringPlugin.Paging) && KernelRules.CrossSubstitution[3] > 0)
                    desktop |= Empire.Markets.Values.Any(m => m.Models.GetValueOrDefault(RivalHardwareId(p))?.Owned > 0 && m.Orders[1] > 0);
            }
        }
        // Read the actual month when available. Pre-parity saves only contain their last quarterly total.
        foreach (var f in MarketRivals.Firms) {
            if (f.EntrantRetailMonth < 0 || close - f.EntrantRetailMonth is < 0 or >= 3) continue;
            var recent = f.Manufacturing?.RecentRetail;
            if (recent is { Count: > 0 }) {
                var settled = recent.Find(r => r.Month == close);
                if (settled != null) { sales += settled.Products.Sum(p => p.Gross); cost += settled.Products.Sum(p => p.Basis); }
            } else {
                sales += f.EntrantRetailGross / 3;
                cost += f.EntrantRetailCost / 3;
            }
        }
        foreach (var f in firms) {
            foreach (var (quarter, model) in f.ShippedModels) {
                if (model is not { Players: > 0, FirstShipment: >= 0 } || model.FirstShipment > close) continue;
                // A legacy shipment can identify its medium even when its mask specifications are missing.
                var board = f.ModelBlueprints.GetValueOrDefault(quarter) ?? f.Manufacturing?.Models.Find(p => p.Id == quarter + 1)?.Blueprint;
                bool currentOptical = quarter == f.ModelQuarter && (model.Medium ?? board?.Medium) == IndustryMedium.Disc;
                optical |= currentOptical;
                if (board == null) continue;
                if (currentOptical) opticalMaturity = Math.Max(opticalMaturity, RivalModelWafer(f, board).Yield);
                if (!lowPower) lowPower = ShippedLowPowerRival(f, board);
                containerHardware |= board.Plugins.HasFlag(HardwareEngineeringPlugin.Virtual | HardwareEngineeringPlugin.Paging);
                if (board is { Form: IndustryDevice.Home, FirmwareLock: true } && GeneralPurposeBoard(board) &&
                    board.Plugins.HasFlag(HardwareEngineeringPlugin.Paging) && KernelRules.CrossSubstitution[3] > 0) {
                    string id = "rival/" + IndustryReplay.StudioKey(f.Name) + "/" + quarter;
                    desktop |= Empire.Markets.Values.Any(m => m.Models.GetValueOrDefault(id)?.Owned > 0 && m.Orders[1] > 0);
                }
            }
        }
        double annual = firms.Where(f => close - f.EntrantRetailMonth is >= 0 and < 3).Sum(f => f.EntrantRetailGross) * 4;
        double regional = Empire.Markets.Values.Sum(m => 12 * m.Orders.Sum() + .22 * m.Installed.Sum());
        double averageQuote = firms.Select(f => f.Price).Where(price => price is > 0 and < double.PositiveInfinity)
            .DefaultIfEmpty().Average();
        Empire.HardwareMarket = Math.Max(annual, regional * averageQuote);
        Empire.SupplyMaturity = opticalMaturity;
        Empire.MarketMargin = sales > 0 ? (sales - cost) / sales : 0;

        // Regional coverage and off-screen capacity use the last closed installed base and available grid power.
        bool broadband = WorldTechnology.IsAvailable("network.fixed_broadband");
        int connectedRegions = 0, poweredRegions = 0;
        double connectedHouseholds = 0;
        foreach (var region in scenario.Regions) {
            double installed = Empire.Markets.GetValueOrDefault(region.Id)?.Installed.Sum() ?? 0;
            if (!broadband || installed < KernelRules.ReferenceUsers) continue;
            connectedRegions++;
            if (region.Grid < 18 * region.Pue) continue;
            poweredRegions++;
            connectedHouseholds += installed;
        }
        bool wireless = WorldTechnology.IsAvailable("device.BaseStation") && connectedRegions == scenario.Regions.Length;
        var container = scenario.Products.FirstOrDefault(p => p.Id == "container");
        bool containers = container != null && container.IsAvailable(WorldTechnology.IsAvailable) && (containerHardware ||
            Empire.Products.Any(p => p.Id == container.Id && p.Launch <= close && !p.Frozen && p.Users >= KernelRules.ReferenceUsers));
        bool cluster = poweredRegions >= 2 && containerHardware && WorldTechnology.IsAvailable("virt") ||
            scenario.Regions.Count(r => Empire.CloudRivalMW.GetValueOrDefault(r.Id) > 0 ||
                Empire.CloudMW > 0 && Empire.Assets.Any(a => a is { Class: EmpireAssetClass.Datacenter, Kind: EmpireKind.Cloud } && a.Region == r.Id && a.Month <= close)) >= 2;
        double providerCustomers = Empire.Products.Where(p => !p.Frozen && p.Model == EmpireModel.MaaS && p.LastSales > 0)
            .Sum(p => Math.Min(p.Users, Empire.CloudClients + 80));
        if (CommerceTrial("cloud") is { LastIncome: > 0 } streaming && streaming.LastOperated == close)
            providerCustomers += streaming.Customers;
        double addressableCloudDemand = cluster ? connectedHouseholds * policy.CloudDemandShare : 0;
        double customers = Math.Max(providerCustomers, addressableCloudDemand);
        double distribution = Channels.Receipts.Where(r => r.Month > close - 3 && r.Month <= close && !r.Hosted).Sum(r => r.Tax);
        if (CommerceTrial("store") is { Failed: < 0 } store) {
            if (store.LastOperated == close) distribution += 3 * Math.Max(0, store.LastIncome - store.LastCost);
            if (store.Pioneer != IndustryCommerceModel.Player && store.Proven >= 0 && store.Proven <= close &&
                close - store.Proven < 12 && RivalStudio(store.Pioneer) is { IsOperating: true })
                distribution += Math.Max(0, store.ClosedQuarter);
        }
        double graphicsFees = Crisis.Standards.Where(w => w.Medium == "bus").SelectMany(w => w.PatentInvoices)
            .Where(i => i.CollectedMonth >= 0 && i.CollectedMonth > close - 3 && i.CollectedMonth <= close).Sum(i => i.Paid);
        return new(optical, desktop, distribution, lowPower, wireless, containers, cluster,
            customers, graphicsFees, sales, cost);
    }

    private bool ShippedLowPowerRival(IndustryRivalFirm firm, IndustryHardwareBlueprint board)
    {
        if (board.Form is not (IndustryDevice.Handheld or IndustryDevice.Touch or IndustryDevice.Home)) return false;
        var quote = CompetitorMaskQuote(firm, board);
        return !quote.ThermalBlocked && quote.Watts <= CompetitorConfig.Value.MaxWatts;
    }

    internal static void ObserveEntrantMargin(IndustryCompetitorState state, int close, double marginFloor)
    {
        if (close <= state.ObservedClose) return;
        int prior = close == state.ObservedClose + 1 ? state.HighMarginMonths : 0;
        var market = state.Entry;
        state.HighMarginMonths = market.Turnover > 0 && market.CostOfSales <= market.Turnover * (1 - marginFloor)
            ? Math.Min(36, prior + 1) : 0;
        state.ObservedClose = close;
    }

    internal static bool QualifiesForEntry(EmpireEntrant e, IndustryCompetitorState state, double market, double maturity,
        IndustryCompetitorRules rules) => IndustryCompetitorPolicy.EntryGate(e.Key, state.Entry, rules) &&
        (e.Key != 1 || market >= e.Market && maturity >= e.Maturity && state.HighMarginMonths >= 36);

    private void ObserveMarketEntrants(int close, bool gap)
    {
        if (_competitor == null || GameMonth <= 0) return;
        var roster = MarketRivals;
        var state = Industry.Competitors;
        var entries = EmpireRules.Value.Entrants;
        bool observed = !gap && close == GameMonth - 1 && close > state.ObservedClose;
        if (observed) {
            state.Entry = ReadEntrantMarket(close, roster.Firms.Where(IndependentRival).ToArray());
            ObserveEntrantMargin(state, close, entries.Single(e => e.Key == 1).Margin);
            Empire.EntryStreak[1] = state.HighMarginMonths / 3;
        } else if (gap) state.HighMarginMonths = 0;
        foreach (var e in entries) {
            if (roster.Entries.Contains(e.Legacy)) continue;
            if (!state.ArrivalMonths.TryGetValue(e.Key, out int month)) {
                if (Empire.EntryDue.TryGetValue(e.Key, out int promised)) month = promised * 3;
                else if (roster.Entries.Contains(-e.Legacy) || observed && QualifiesForEntry(e, state, Empire.HardwareMarket, Empire.SupplyMaturity, CompetitorConfig.Value))
                    month = GameMonth + e.Warning * 3;
                else continue;
                state.ArrivalMonths[e.Key] = month;
                Empire.EntryDue[e.Key] = month / 3;
            }
            string name = ReserveEntryName(e.Legacy, e.Name);
            if (roster.Entries.Add(-e.Legacy)) {
                RivalReport(RivalQuarter, name, "expo", "entry", month / 3);
                RivalMilestone("warning" + e.Key, "history.warning", name, CalendarYearAt(month).ToString(), (1 + month % 12 / 3).ToString());
            }
            // Earlier saves created the finite parent reserve at warning time.
            if (!state.EntryFunding.TryGetValue(e.Key, out var funds))
                state.EntryFunding[e.Key] = funds = new(e.CapitalSource, -1, e.ParentReserve, 0, e.ParentReserve);
            if (GameMonth < month || funds.Month != -1 || funds.Transferred != 0 || !AvailableEntrantCapital(funds)) continue;
            IndustryHardwareBlueprint mobile = null;
            if (e.Key == 3) {
                if (!observed || !IndustryCompetitorPolicy.EntryGate(e.Key, state.Entry, CompetitorConfig.Value)) continue;
                mobile = QualifyMobileEntrant(e);
                if (mobile == null) continue;
            }
            var studio = new AIStudio { Name = name, FoundedMonth = GameMonth, Money = 0,
                Reputation = 0, EmployeeCount = 0, SharePrice = 0, SharesOutstanding = 0 };
            EnsureCompetitorPopulation();
            _competitor.Studios.Add(studio);
            var company = AdmitPopulationCompany(CompetitorCompanyId(name), name, GameMonth, CompetitorTier.Full, e.Asset);
            AddRival(studio, e.Type, e.Asset, RivalQuarter, IndustryYear);
            var firm = roster.Firms[^1];
            PayEntrantCapital(e.Key, funds, company, studio);
            InitializeEntrant(e, firm, company, studio, mobile);
            BeginEntrantRecruitment(firm);
            roster.Entries.Add(e.Legacy);
            PublishPopulationChange(company, CompetitorPopulationChange.Founded);
            RivalMilestone("entry" + e.Key, "history.entry" + e.Legacy, name);
        }
    }

    // Entrant enterprise accounts affect bids for new and expiring contracts.
    // Accounts already under contract retain the normal twelve-month renewal cycle.
    private double EnterpriseEntrantCompetition() => Math.Log(1 + MarketRivals.Firms.Where(f => f.EnterpriseAccounts > 0 && IndependentRival(f))
        .Sum(f => (double)f.EnterpriseAccounts) / KernelRules.ReferenceUsers);

    private IndustryHardwareBlueprint QualifyMobileEntrant(EmpireEntrant entrant)
    {
        var prototype = new IndustryRivalFirm { EntrantKey = entrant.Key, Type = entrant.Type };
        var board = RivalModelBlueprint(prototype, RivalQuarter);
        if (board.Form != IndustryDevice.Touch) return null;
        for (int architecture = board.Architecture; architecture >= 1; architecture--) {
            var candidate = RivalSoftwareStack(board with { Architecture = architecture,
                Memory = Math.Min(board.Memory, architecture), BusTier = Math.Min(board.BusTier, architecture),
                Accelerator = architecture == board.Architecture ? board.Accelerator : IndustryAccelerator.None,
                SpareGroups = Math.Min(board.SpareGroups, architecture - 1) });
            var quote = CompetitorMaskQuote(prototype, candidate);
            if (GeneralPurposeBoard(candidate) && MaskFits(candidate) && !quote.ThermalBlocked &&
                !quote.VolumeBlocked && quote.Watts <= CompetitorConfig.Value.MaxWatts)
                return candidate;
        }
        return null;
    }

    private void InitializeEntrant(EmpireEntrant entry, IndustryRivalFirm firm, CompetitorLegalCompany company,
        AIStudio studio, IndustryHardwareBlueprint mobile)
    {
        firm.EntrantKey = entry.Key;
        InitializeEntrantCommerce(firm);

        // A reference design makes an entrant eligible to plan products. Assets and teams are acquired separately.
        var board = mobile ?? RivalModelBlueprint(firm, firm.ModelQuarter);
        if (entry.Key is 1 or 2) firm.Price = 199;
        if (mobile != null) firm.Performance = CompetitorMaskQuote(firm, board).Performance;
        if (entry.Key is 2 or 4 && !company.Divisions.Any(d => d.Kind == EmpireKind.Hardware))
            company.Divisions.Add(new() { Kind = EmpireKind.Hardware });
        SyncPopulationJobs(company, studio, firm);
        firm.ModelBlueprints[firm.ModelQuarter] = board;
    }

    internal static void ValidateIndustryCompetitors(IndustryCampaignData data, int month)
    {
        var s = data.Competitors;
        static bool Finite(params double[] values) => values.All(double.IsFinite);
        static bool Fraction(double x) => x >= 0 && x <= 1;
        static bool Action(string move) => move is "fab" or "flagship" or "sdk" or "slim" or "generation" or "research" or
            "copy" or "discount" or "launcher" or "acquire" or "lease" or "sellrights";
        if (s == null || s.Month < -1 || s.Month > month || s.Entry == null || !double.IsFinite(s.Entry.StoreProfit) ||
            s.EntryQuarter < -1 || s.EntryQuarter > month / 3 || s.ObservedEntrants == null ||
            s.ObservedClose < -1 || s.ObservedClose > month || s.HighMarginMonths is < 0 or > 36 ||
            !Finite(s.Entry.CloudCustomers, s.Entry.GraphicsFees, s.Entry.Turnover, s.Entry.CostOfSales) ||
            s.ArrivalMonths == null || s.ArrivalMonths.Any(p => p.Key is < 1 or > 4 || p.Value < 0) ||
            s.EntryFunding == null || s.EntryFunding.Any(p => p.Key is < 1 or > 4 || p.Value is not {} f ||
                string.IsNullOrWhiteSpace(f.Source) || !Finite(f.Opening, f.Remaining, f.Transferred) || f.Opening <= 0 ||
                f.Remaining + f.Transferred != f.Opening || !(f.Month == -1 && f.Remaining == f.Opening ||
                    s.ArrivalMonths.TryGetValue(p.Key, out int arrival) && f.Month >= arrival && f.Month <= month && f.Transferred == f.Opening)) ||
            s.ObservedEntrants.Any(k => k is < 1 or > 4) || s.ObservedEntrants.Distinct().Count() != s.ObservedEntrants.Count ||
            s.PendingDecisions == null || s.PendingDecisions.Count > 0 && s.DecisionMonth != data.LastMonth ||
            s.Firms == null || s.Leases == null || !NamedDesks(s.Firms) || !NamedDesks(s.PendingDecisions))
            throw new JsonException("Invalid competitor close");
        static bool NamedDesks(List<IndustryCompetitorDesk> desks) => desks.All(d => d != null && !string.IsNullOrWhiteSpace(d.Name)) &&
            desks.Select(d => d.Name).Distinct(StringComparer.Ordinal).Count() == desks.Count;
        var rivals = data.Rivals;
        if (rivals.PrivateDividendQuarter < -1 || rivals.PrivateDividendQuarter > rivals.Quarter)
            throw new JsonException("Invalid private dividend quarter");
        if (rivals.Firms.Any(f => f.EntrantKey is < 0 or > 4 || f.EnterpriseAccounts < 0 || f.EntrantRetailMonth < -1 || f.EntrantRetailMonth > month ||
            f.OperatingClose is {} close && (close.Quarter < 0 || close.Quarter > month / 3 || !Finite(close.WorkingCapital,close.Change)) ||
            !Finite(f.EntrantRetailGross, f.EntrantRetailCost) || f.EntrantRetailGross < 0 || f.EntrantRetailCost < 0 || f.ProcessDensity == null || f.ProcessDensity.Any(x => x.Key is < 1 or > 8 || !double.IsFinite(x.Value) || x.Value <= 0) ||
            f.ModelBlueprints == null || f.ModelBlueprints.Any(pair => pair.Key < 0 || pair.Key > month / 3 ||
            pair.Value == null || pair.Value.Architecture is < 1 or > 8 || pair.Value.Process is < 1 or > 8 || pair.Value.Memory is < 1 or > 8)) ||
            rivals.ProcessStaff == null || rivals.ObservedOwnStarts == null || rivals.ProcessStaff.Any(p => p.Key <= 0 ||
            p.Value == null || p.Value.Buyer == null || p.Value.Node is < 1 or > 8 || p.Value.Headcount < 1) ||
            rivals.ObservedOwnStarts.Any(p => p.Key is < 1 or > 8 || !double.IsFinite(p.Value) || p.Value < 0) ||
            rivals.Firms.SelectMany(f => f.Diffusion).Any(c => c.DueMonth >= 0 && (string.IsNullOrWhiteSpace(c.Source) ||
                c.FirstShipment < 0 || c.FirstShipment > month || c.DueMonth - c.FirstShipment is < 24 or > 36 || c.Due != c.DueMonth / 3)))
            throw new JsonException("Invalid rival engineering receipt");
        ValidateEntrantCapital(data, month);
        for (int index = 0; index < s.Firms.Count + s.PendingDecisions.Count; index++)
        {
            bool pending = index >= s.Firms.Count;
            int ordinal = pending ? index - s.Firms.Count : index;
            var d = pending ? s.PendingDecisions[ordinal] : s.Firms[ordinal];
            if (d.RecoveryAfter < 0 || d.Returns == null || d.Returns.Any(kv => !Action(kv.Key) || !double.IsFinite(kv.Value) || Math.Abs(kv.Value) > 1) ||
                d.AwaitingSales == null || d.AwaitingSales.Any(a => a == null || !Action(a.Move) || a.ClosingQuarter < 0 ||
                    a.ClosingQuarter > month / 3 || !Fraction(a.Share) || !double.IsFinite(a.Contribution))) throw new JsonException("Invalid competitor feedback");
            if (d.Project is {} p && (!Action(p.Move) || p.Target == null || p.SignedMonth < 0 || p.SignedMonth > p.Start || p.Start < 0 || p.Start > s.Month || p.Due < p.Start ||
                !p.Legacy && p.Due <= p.Start || !Finite(p.Budget,p.Spent,p.Bid) || p.Spent < 0 || p.Spent > p.Budget || p.Bid < 0 ||
                !p.Legacy && p.Move == "acquire" && (p.Bid <= 0 || p.Target.Length == 0))) throw new JsonException("Invalid competitor commitment");
            if (d.Close is not {} f) continue;
            (string field, double? value) failure = f switch
            {
                { Staff: < 0 } => (nameof(f.Staff), f.Staff),
                { Price: < 0 } or { Price: 0, Unlisted: false } => (nameof(f.Price), f.Price),
                { Unlisted: true } when f.Price != 0 => (nameof(f.Price), f.Price),
                { Unlisted: true, HasModel: true } => (nameof(f.HasModel), 1),
                { Cost: < 0 } => (nameof(f.Cost), f.Cost),
                { Orders: < 0 } => (nameof(f.Orders), f.Orders),
                { Age: < 0 } => (nameof(f.Age), f.Age),
                { SwitchCost: < 0 } => (nameof(f.SwitchCost), f.SwitchCost),
                { OperatingWallet: double available } when !double.IsFinite(available) || available < 0 => (nameof(f.OperatingWallet), available),
                { Innovation: null } => (nameof(f.Innovation), null),
                { Deal: null } => (nameof(f.Deal), null),
                { Ask: < 0 } => (nameof(f.Ask), f.Ask),
                { Fit: < 0 } => (nameof(f.Fit), f.Fit),
                { BidLimit: double limit } when !double.IsFinite(limit) || limit < 0 => (nameof(f.BidLimit), limit),
                _ when !Fraction(f.Share) => (nameof(f.Share), f.Share),
                _ when !Fraction(f.Sdk) => (nameof(f.Sdk), f.Sdk),
                _ when !double.IsFinite(f.Cash) => (nameof(f.Cash), f.Cash),
                _ when !double.IsFinite(f.Price) => (nameof(f.Price), f.Price),
                _ when !double.IsFinite(f.Cost) => (nameof(f.Cost), f.Cost),
                _ when !double.IsFinite(f.Lead) => (nameof(f.Lead), f.Lead),
                _ when !double.IsFinite(f.Gain) => (nameof(f.Gain), f.Gain),
                _ when !double.IsFinite(f.Ask) => (nameof(f.Ask), f.Ask),
                _ when !double.IsFinite(f.Fit) => (nameof(f.Fit), f.Fit),
                _ when !double.IsFinite(f.SwitchCost) => (nameof(f.SwitchCost), f.SwitchCost),
                _ => (null, null)
            };
            if (failure.field != null)
            {
                string collection = pending ? nameof(s.PendingDecisions) : nameof(s.Firms);
                int companyId = data.CompanyRegister?.Find(IndustryReplay.StudioKey(d.Name)) ?? -1;
                string actual = failure.value?.ToString("G17", System.Globalization.CultureInfo.InvariantCulture) ?? "null";
                throw new JsonException(FormattableString.Invariant(
                    $"Invalid observed competitor market: collection={collection} month={month} index={ordinal} companyId={companyId} field={failure.field} value={actual}"));
            }
        }
        if (s.Leases.Any(l => l == null || l.Seller == l.Buyer || l.MonthlyUnits < 1 || l.Start < 0 || l.Until < l.Start || !Finite(l.Prepaid) || l.Prepaid < 0 ||
                !s.Firms.Any(f => f.Name == l.Seller) || !s.Firms.Any(f => f.Name == l.Buyer))) throw new JsonException("Invalid competitor capacity contract");
    }
}
