using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record FixF10PreinstallTerms(string BuyerId, SoftwareSystemSupport System, string HardwareId,
    string Region, int Months, int FeePerDevice, bool Trial, bool Exclusive);

internal sealed class FixF10PreinstallContract
{
    public FixF10PreinstallTerms Terms { get; set; }
    public int StartMonth { get; set; }
    public int EndMonth { get; set; }
    public int LastMonth { get; set; } = -1;
    public long LastCovered { get; set; }
    public long LastObservedShipments { get; set; }
    public long Covered { get; set; }
    public long PaidLicenses { get; set; }
    public long TrialConversions { get; set; }
    public long LicenseReceipts { get; set; }
    public long ConversionReceipts { get; set; }
    public long PendingTrials { get; set; }
    public double ConversionCarry { get; set; }
    public Dictionary<MarketDeviceForm, long> LastCoveredByForm { get; set; } = new();
    public Dictionary<MarketDeviceForm, long> TrialByForm { get; set; } = new();
}

internal sealed record FixF10PreinstallQuote(string BlockReason, long ReferenceShipments, long MaxInvoice,
    int StartMonth, int EndMonth);

public partial class GameManager
{
    private Dictionary<string, string> FixF10HardwareOwners() => MarketRivals.Firms.SelectMany(f => f.ShippedModels.Keys
        .Select(q => (Id: RivalMarketModelId(f.Name, q), Owner: RivalTechCompany(f.Name))))
        .Concat(Hardware.Products.Select(p => (Id: RivalHardwareId(p), Owner: PlayerTechCompany)))
        .SelectMany(entry => new[] { entry, (Id: EngineeringCutId(entry.Id), entry.Owner) })
        .Where(entry => !string.IsNullOrEmpty(entry.Id)).DistinctBy(entry => entry.Id)
        .ToDictionary(entry => entry.Id, entry => entry.Owner, StringComparer.Ordinal);

    private bool FixF10PreinstallMatches(FixF10PreinstallTerms terms, IndustryHardwareSystemSale sale) =>
        sale.SystemId == terms.System.SystemId && sale.MajorVersion == terms.System.MajorVersion && sale.Region == terms.Region &&
        (terms.HardwareId == null || FixF10HardwareRoot(sale.HardwareId) == FixF10HardwareRoot(terms.HardwareId));

    internal FixF10PreinstallQuote PreviewSoftwarePreinstall(SoftwareRelease release, FixF10PreinstallTerms terms) =>
        QuoteSoftwarePreinstall(release, terms, PlayerTechCompany);

    private FixF10PreinstallQuote QuoteSoftwarePreinstall(SoftwareRelease release, FixF10PreinstallTerms terms, string actor)
    {
        FixF10PreinstallQuote Block(string key) => new(Loc.Tr(key), 0, 0, 0, 0);
        if (terms?.System == null || release?.ProductLine is not { Retired: false } line || release.F09ServiceEnded ||
            release.Plan.Mode != SoftwareMode.Buyout || !line.Supports(terms.System.SystemId, terms.System.MajorVersion) || terms.Months < 1 ||
            terms.Months > FixF10SoftwareBalance.Current.PreinstallMaxMonths || terms.FeePerDevice < 0 ||
            terms.FeePerDevice > ProductPricing.Max || !RegionalMarket.Regions.Contains(terms.Region))
            return Block("software.line.invalid_plan");
        string supplier = _software.Library.Contains(release) ? PlayerTechCompany : RivalSoftwareOwner(release) is { } vendor ? RivalTechCompany(vendor.Name) : null;
        var os = OsProjects.FindProduct(terms.System.SystemId);
        string buyer = terms.HardwareId == null ? FixF10OsOwner(os) : FixF10HardwareOwners().GetValueOrDefault(terms.HardwareId);
        if (supplier == null || buyer == null || buyer != terms.BuyerId || (actor != supplier && actor != buyer) ||
            (buyer != PlayerTechCompany && !(HardwareCompanyStudio(buyer)?.IsOperating ?? false)) ||
            (supplier != PlayerTechCompany && !(HardwareCompanyStudio(supplier)?.IsOperating ?? false)))
            return Block("fix.f10.counterparty");
        int start = GameMonth + 1, end = start + terms.Months;
        var existing = SoftwareMarketCatalog().Where(p => p.Release.Plan.Genre == release.Plan.Genre)
            .SelectMany(p => p.Release.ProductLine.PreinstallContracts.Select(c => (p.Release, Contract: c)));
        if (existing.Any(item => item.Contract.EndMonth > start && item.Contract.StartMonth < end &&
            item.Contract.Terms.Region == terms.Region && item.Contract.Terms.System == terms.System &&
            (item.Contract.Terms.HardwareId == null || terms.HardwareId == null ||
                FixF10HardwareRoot(item.Contract.Terms.HardwareId) == FixF10HardwareRoot(terms.HardwareId)) &&
            (item.Release == release || item.Contract.Terms.Exclusive || terms.Exclusive)))
            return Block("fix.f10.preinstall_conflict");
        if (buyer != supplier && ((actor != buyer && terms.FeePerDevice > release.Plan.Price * FixF10SoftwareBalance.Current.PreinstallAiFeeFraction) ||
            (actor != supplier && !terms.Trial && terms.FeePerDevice < release.Plan.Price * FixF10SoftwareBalance.Current.PreinstallAiMinimumFraction)))
            return Block("fix.f10.counterparty");
        long units = HardwareDevelopment.HardwareSystemSales.Where(sale => sale.Month == GameMonth && FixF10PreinstallMatches(terms, sale) &&
            FixF10MeetsHardware(release.Plan.ProductLine, sale)).Sum(sale => sale.Units);
        return new(null, units, checked(units * terms.FeePerDevice), start, end);
    }

    internal bool TrySignSoftwarePreinstall(SoftwareRelease release, FixF10PreinstallTerms terms) =>
        TrySignSoftwarePreinstallFor(release, terms, PlayerTechCompany);

    private bool TrySignSoftwarePreinstallFor(SoftwareRelease release, FixF10PreinstallTerms terms, string actor)
    {
        var quote = QuoteSoftwarePreinstall(release, terms, actor);
        if (quote.BlockReason != null) return false;
        release.ProductLine.PreinstallContracts.Add(new() { Terms = terms, StartMonth = quote.StartMonth, EndMonth = quote.EndMonth });
        return true;
    }

    private void ConsiderRivalSoftwarePreinstall((string OwnerId, SoftwareRelease Release)[] catalog, int month)
    {
        var owners = FixF10HardwareOwners();
        var balance = FixF10SoftwareBalance.Current;
        foreach (var (owner, release) in catalog)
        {
            if (owner == "0" || release.Plan.Mode != SoftwareMode.Buyout || release.ProductLine.Retired ||
                release.ProductLine.PreinstallContracts.Any(c => c.EndMonth > month + 1) || RivalSoftwareOwner(release) is not { } vendor) continue;
            foreach (var batch in HardwareDevelopment.HardwareSystemSales.Where(s => s.Month == month && s.SystemId != null &&
                s.Units >= balance.PreinstallAiMinimumShipments && release.ProductLine.Supports(s.SystemId, s.MajorVersion) &&
                FixF10MeetsHardware(release.Plan.ProductLine, s)).OrderByDescending(s => s.Units))
            {
                string buyer = owners.GetValueOrDefault(batch.HardwareId);
                if (buyer == null || buyer == PlayerTechCompany) continue;
                var terms = new FixF10PreinstallTerms(buyer, new(batch.SystemId, batch.MajorVersion), batch.HardwareId, batch.Region,
                    balance.PreinstallAiTerm, (int)Math.Round(release.Plan.Price * balance.PreinstallAiMinimumFraction), false, false);
                if (TrySignSoftwarePreinstallFor(release, terms, RivalTechCompany(vendor.Name))) break;
            }
        }
    }

    private void FinishSoftwarePreinstallMonth()
    {
        var catalog = SoftwareMarketCatalog().Where(p => p.Release.Plan.LaunchDay <= _calendar.Start(GameMonth)).ToArray();
        SettleSoftwarePreinstalls(catalog, GameMonth, afterSoftwareClose: true);
        ConsiderRivalSoftwarePreinstall(catalog, GameMonth);
    }

    private void SettleSoftwarePreinstalls((string OwnerId, SoftwareRelease Release)[] catalog, int month, bool afterSoftwareClose = false)
    {
        foreach (var (owner, release) in catalog)
        {
            if (release.ProductLine.Retired || release.F09ServiceEnded) continue;
            bool player = owner == "0";
            var vendor = player ? null : RivalSoftwareOwner(release);
            if ((!player && !(vendor?.IsOperating ?? false)) || !B07EnsureSoftwareEngine(release.Plan, month, 1, vendor)) continue;
            long receipts = 0, acquired = 0;
            foreach (var contract in release.ProductLine.PreinstallContracts)
            {
                if (contract.LastMonth > month || month < contract.StartMonth || month > contract.EndMonth) continue;
                bool newMonth = contract.LastMonth != month;
                if (newMonth)
                {
                    contract.LastCovered = 0;
                    contract.LastObservedShipments = 0;
                    contract.LastCoveredByForm.Clear();
                }
                var terms = contract.Terms;
                var buyer = terms.BuyerId == PlayerTechCompany ? null : HardwareCompanyStudio(terms.BuyerId);
                bool internalDeal = player ? buyer == null && terms.BuyerId == PlayerTechCompany : vendor == buyer;
                var deliveries = month == contract.EndMonth || buyer == null && terms.BuyerId != PlayerTechCompany ? [] :
                    HardwareDevelopment.HardwareSystemSales.Where(sale => sale.Month == month && FixF10PreinstallMatches(terms, sale) &&
                        FixF10MeetsHardware(release.Plan.ProductLine, sale)).ToArray();
                long shipments = deliveries.Sum(sale => sale.Units);
                long previouslyObserved = contract.LastObservedShipments;
                long units = Math.Max(0, shipments - previouslyObserved);
                contract.LastObservedShipments = shipments;
                if (!internalDeal && terms.FeePerDevice > 0)
                {
                    decimal available = buyer == null ? _res.AvailableForBank(decimal.MaxValue) : buyer.Wallet.Available;
                    units = (long)Math.Min(units, Math.Floor(Math.Max(0, available) / terms.FeePerDevice));
                }
                long invoice = internalDeal ? 0 : checked(units * terms.FeePerDevice);
                if (invoice > 0)
                {
                    if (buyer == null && !_res.PostExactCorporateCash(-invoice, "software_production", "fix.f10.preinstall_receipt"))
                    { units = 0; invoice = 0; }
                    else if (buyer != null) buyer.PostCash(-invoice, StudioCashKind.Royalty, release.Plan.DesktopId, exact: -invoice);
                }
                if (!release.ProductLine.Regions.TryGetValue(terms.Region, out var account))
                    release.ProductLine.Regions.Add(terms.Region, account = new());
                var covered = new Dictionary<MarketDeviceForm, long>();
                long deliverable = units;
                foreach (var delivery in deliveries)
                {
                    long skipped = Math.Min(previouslyObserved, delivery.Units);
                    previouslyObserved -= skipped;
                    long assigned = Math.Min(deliverable, delivery.Units - skipped);
                    if (assigned == 0) continue;
                    var form = MarketForm(delivery.Form);
                    covered[form] = covered.GetValueOrDefault(form) + assigned;
                    contract.LastCoveredByForm[form] = contract.LastCoveredByForm.GetValueOrDefault(form) + assigned;
                    deliverable -= assigned;
                    if (deliverable == 0) break;
                }
                var acquiredByForm = terms.Trial ? new Dictionary<MarketDeviceForm, long>() : covered;
                long conversions = 0;
                if (terms.Trial && newMonth)
                {
                    var balance = FixF10SoftwareBalance.Current;
                    double exact = contract.PendingTrials * FixF10SoftwareUpgrades.MonthlyRate(release.Plan.Price, release.Plan.Price,
                        RegionalMarket.PurchasingPower(terms.Region), release.Rating, 0, balance) + contract.ConversionCarry;
                    conversions = Math.Min(contract.PendingTrials, (long)Math.Floor(exact));
                    contract.ConversionCarry = exact - Math.Floor(exact);
                    long remainingTrials = contract.PendingTrials;
                    long remainingConversions = conversions;
                    foreach (var (form, count) in contract.TrialByForm.OrderBy(row => row.Key))
                    {
                        if (remainingTrials <= 0) break;
                        long converted = (long)Math.Floor(remainingConversions * (decimal)count / remainingTrials);
                        acquiredByForm[form] = converted;
                        remainingConversions -= converted;
                        remainingTrials -= count;
                    }
                    if (remainingConversions > 0)
                    {
                        var form = MarketSystemForm(terms.System.SystemId, MarketDeviceForm.Computer);
                        acquiredByForm[form] = acquiredByForm.GetValueOrDefault(form) + remainingConversions;
                    }
                    contract.PendingTrials = units;
                    contract.TrialByForm.Clear();
                    contract.TrialConversions += conversions;
                }
                else if (terms.Trial) contract.PendingTrials += units;
                else contract.PaidLicenses += units;
                if (terms.Trial)
                    foreach (var (form, count) in covered)
                        contract.TrialByForm[form] = contract.TrialByForm.GetValueOrDefault(form) + count;
                long conversionRevenue = checked(conversions * release.Plan.Price);
                contract.ConversionReceipts += conversionRevenue;
                contract.Covered += units;
                contract.LastCovered += units;
                contract.LicenseReceipts += invoice;
                contract.LastMonth = month;
                receipts += invoice + conversionRevenue;
                long licenses = terms.Trial ? conversions : units;
                if (licenses > 0)
                {
                    account.InitializeSystems(release);
                    foreach (var (form, count) in acquiredByForm)
                    {
                        if (count <= 0) continue;
                        var subaccount = account.SystemLedger(terms.System, form);
                        subaccount.Active += count;
                        if (release.Plan.Mode == SoftwareMode.Subscription) subaccount.Subscribers += count;
                        FixF10SoftwareAudience.AddUsers(subaccount, FixF10SoftwareAudience.SystemKey(terms.System), count, month);
                    }
                    account.SumBalances();
                }
                release.Active += licenses;
                release.Users += licenses;
                release.Audience = Math.Max(release.Audience, release.Users);
                release.ProductLine.ActiveRetailUsers += licenses;
                acquired += licenses;
                if (licenses > 0 && release.Plan.Mode == SoftwareMode.Buyout)
                {
                    int major = release.ProductLine.MajorVersion;
                    var paid = FixF10SoftwareUpgrades.Licenses(account, major);
                    paid[major] = paid.GetValueOrDefault(major) + licenses;
                }
            }
            var target = afterSoftwareClose && release.LastCloseMonth == month ? release.LastClose : release.Period;
            if (receipts > 0)
            {
                string phase = afterSoftwareClose ? "preinstall-post" : "preinstall-pre";
                RecordSoftwareLineCash(release, month, receipts, player, "fix.f10.preinstall_receipt",
                    FormattableString.Invariant($"{phase}/{month}"), target);
            }
            target.NewUsers += acquired;
        }
    }
}
