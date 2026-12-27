using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

public sealed record BusinessEquipmentReceipt(int Month, int Buyer, int Seller, string Company, string Project,
    int ProjectStart, string Region, string Model, string System, int Major, decimal Gross, decimal Tax, double StockBasis, int LifeMonths, double Performance, double MemoryMb)
{
    internal decimal SellerCash => Gross - Tax;
}

public partial class IndustryCampaignData
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<BusinessEquipmentReceipt> SoftwareTestEquipment { get; set; }
}

public partial class GameManager
{
    private void SettleRivalSoftwareTestEquipment()
    {
#if DEBUG
        bool trace = Environment.GetEnvironmentVariable("GDT_QA_EQUIPMENT_TRACE") == "1";
        int projects = 0, eligible = 0, sameZoneSellers = 0, stock = 0, systemMatches = 0, reachable = 0, deals = 0;
        void Trace(string text) { if (trace) Console.WriteLine("EQUIPMENT_TRACE month=" + GameMonth + " " + text); }
        if (!RivalProductResearchEnabled()) { Trace("early=research-disabled"); return; }
        if (ModDecisionReadOnly) { Trace("early=read-only"); return; }
        if (Kernel.InFlight != GameMonth) { Trace("early=kernel-in-flight"); return; }
        if (GameMonth <= (EBook.Published?.Next.Closed ?? Industry.LastMonth)) { Trace("early=month-closed"); return; }
#else
        if (!RivalProductResearchEnabled() || ModDecisionReadOnly || Kernel.InFlight != GameMonth ||
            GameMonth <= (EBook.Published?.Next.Closed ?? Industry.LastMonth)) return;
#endif
        var studios = RivalResearchStudios();
        var suppliers = MarketRivals.Firms.Where(firm => firm.Manufacturing?.Models.Count > 0)
            .OrderBy(firm => firm.Name, StringComparer.Ordinal).ToArray();
        foreach (var project in _rivalProductResearch.Active.Where(project => project.Kind == RivalProductKind.Software &&
            project.StartedMonth < GameMonth && project.CompletedPersonMonths < project.RequiredPersonMonths)
            .OrderBy(project => project.CompanyId, StringComparer.Ordinal).ThenBy(project => project.Id, StringComparer.Ordinal))
        {
#if DEBUG
            projects++;
#endif
            if (!studios.TryGetValue(project.CompanyId, out var buyer))
            {
#if DEBUG
                Trace("reject=no-studio");
#endif
                continue;
            }
            // Repair only a bound T1 operating wallet. Never promote a specialist or replace vouchers.
            if (buyer is { IsOperating: true, CashCompany: { Id: > 0, Tier: CompetitorTier.Full, CashBook: null } company } &&
                !GlobalSettings.MultiplayerCareerSaves && GameMonth > 0 && company.Name == buyer.Name &&
                !ControlsCorporateStudio(buyer) && !CourtFrozen(buyer.Name) && float.IsFinite(buyer.Money))
            {
                BindTierOne(company, buyer, restoring: company.AuditedOperatingBook != null);
#if DEBUG
                if (trace) Trace($"buyer={company.Id} ledger=initialized opening={company.CashBook.Opening} remainder={company.CashBook.OpeningRemainder}");
#endif
            }
#if DEBUG
            if (trace && buyer != null) Trace($"buyer={project.CompanyId} bound={buyer.CashCompany != null} tier={buyer.CashCompany?.Tier} cashBook={buyer.CashCompany?.CashBook != null} audited={buyer.Audited} operatingBook={buyer.FinanceBook != null}");
#endif
            if (!CanTradeSoftwareTestEquipment(buyer))
            {
#if DEBUG
                if (trace) Trace("reject=untradeable reason=" + (buyer == null ? "missing" :
                    !buyer.IsOperating ? "inactive" : !buyer.Audited ? "unaudited" :
                    ControlsCorporateStudio(buyer) ? "controlled" : CourtFrozen(buyer.Name) ? "frozen" :
                    buyer.FinanceBook == null ? "no-book" : "closed-period"));
#endif
                continue;
            }
            if (project.Software?.ProductLine is not { } plan)
            {
#if DEBUG
                Trace("reject=no-product-line");
#endif
                continue;
            }
            if (plan.Targets.Count == 0)
            {
#if DEBUG
                Trace("reject=target-count");
#endif
                continue;
            }
            string region = StudioOfficeRegion(buyer);
            if (!RegionalMarket.Regions.Contains(region))
            {
#if DEBUG
                Trace("reject=region");
#endif
                continue;
            }
            var target = plan.Targets[0];
            if (target == null)
            {
#if DEBUG
                Trace("reject=no-target");
#endif
                continue;
            }
            string language = SoftwareProductLine.DevelopmentLanguage(plan, target);
            if (!TechAvailability.IsLanguageDeployedBy(project.CompanyId, language))
            {
#if DEBUG
                Trace("reject=language");
#endif
                continue;
            }
            if (!B06SoftwareCanUse(project.CompanyId, target.SystemId, language, target.MajorVersion))
            {
#if DEBUG
                Trace("reject=authorization");
#endif
                continue;
            }
            if (RivalResearchRoster(buyer, TalentMarketDomain.Software).Length == 0)
            {
#if DEBUG
                Trace("reject=personnel");
#endif
                continue;
            }
            if (Industry.SoftwareTestEquipment?.Any(row => CoversSoftwareTestEquipment(row, buyer.CashCompany.Id, region,
                target, plan.MinimumPerformance, plan.MinimumMemoryMb, GameMonth)) == true)
            {
#if DEBUG
                Trace("reject=owned");
#endif
                continue;
            }
            decimal budget = RivalResearchAvailableCash(buyer);
#if DEBUG
            eligible++;
#endif
            if (budget <= 0)
            {
#if DEBUG
                Trace("reject=budget");
#endif
                continue;
            }
            bool delivered = false;
            foreach (var firm in suppliers)
            {
                var seller = RivalStudio(firm.Name);
                if (seller == buyer || !CanTradeSoftwareTestEquipment(seller) ||
                    seller.CashCompany.Id == buyer.CashCompany.Id || StudioOfficeRegion(seller) != region) continue;
#if DEBUG
                sameZoneSellers++;
#endif
                var models = firm.Manufacturing.Models;
                string owner = RivalTechCompany(firm.Name);
                foreach (var model in models.OrderBy(model => model.Id))
                {
                    if (model.Retired || model.LaunchMonth > GameMonth || model.RespinDue > 0 ||
                        model.F13Service.Incident != null || !HasLocalTestEquipmentStock(model, region)) continue;
#if DEBUG
                    stock++;
#endif
                    var board = model.Blueprint;
                    if (!IndustryHardwareDesign.IsGeneralPurpose(board.Form))
                    {
#if DEBUG
                        if (trace) Trace($"skip=non-general-purpose form={board.Form} seller={firm.Name} region={region}");
#endif
                        continue;
                    }
                    string hardware = RivalRegionalModel(firm, model);
                    var market = new PressureMarketKey(region, MarketForm(board.Form).ToString(), "system");
                    if (ScopedDiplomacyInjunction(firm.Name, SampleReceiptId(PatentParty(firm.Name), model.Id - 1, "hardware")) ||
                        F24ShipmentPreload(owner, hardware, market, board.Preload) != null ||
                        HardwareFallbackSystem(model, owner) is not { } system || system.System != target.SystemId ||
                        system.Major != target.MajorVersion || !QuoteHardwareSafety(owner, model, region, models).Approved) continue;
#if DEBUG
                    systemMatches++;
#endif
                    var quote = RivalBoardQuote(firm, board, model);
                    double memory = HardwareEngineeringStack.MemoryMb(board);
                    if (quote.ThermalBlocked || quote.VolumeBlocked || !double.IsFinite(quote.Performance) || !double.IsFinite(memory) ||
                        quote.Performance < plan.MinimumPerformance || memory < plan.MinimumMemoryMb) continue;
                    var device = new B04SoftwareDevice(region, target, MarketForm(board.Form), 1, 0, quote.Performance,
                        memory) { B06HardwareId = hardware };
                    if (!EcosystemDevelopmentCanReach(target, device, GameMonth)) continue;
#if DEBUG
                    reachable++;
#endif
                    double price = ShelfPrice(firm, model) * RegionPrice(region);
                    if (!double.IsFinite(price) || price <= 0 || price > (double)budget || price >= (double)decimal.MaxValue / 4) continue;
                    decimal gross = decimal.Round((decimal)price, 2);
                    decimal tax = F21TaxPolicy(region, GameMonth).IncludedRetailTax(gross);
                    if (gross <= 0 || gross > budget || gross > buyer.Wallet.Available || tax < 0 || tax >= gross) continue;
                    var receipt = new BusinessEquipmentReceipt(GameMonth, buyer.CashCompany.Id, seller.CashCompany.Id,
                        project.CompanyId, project.Id, project.StartedMonth, region, hardware, target.SystemId, target.MajorVersion,
                        gross, tax, model.InventoryValue / model.Inventory, SoftwareTestEquipmentLife, quote.Performance, memory);
                    SettleSoftwareTestEquipmentSale(buyer, seller, model, receipt);
#if DEBUG
                    deals++;
#endif
                    delivered = true;
                    break;
                }
                if (delivered) break;
            }
        }
#if DEBUG
        if (trace) Trace($"projects={projects} eligible={eligible} sellers={sameZoneSellers} stock={stock} systems={systemMatches} reachable={reachable} deals={deals}");
#endif
    }

    private bool CanTradeSoftwareTestEquipment(AIStudio studio) => studio is { IsOperating: true, Audited: true } &&
        !ControlsCorporateStudio(studio) && !CourtFrozen(studio.Name) && studio.FinanceBook != null &&
        studio.FinanceBook.Months.All(period => period.Month != GameMonth || !period.ClosingInventory.HasValue);

    internal static bool CoversSoftwareTestEquipment(BusinessEquipmentReceipt row, int buyer, string region,
        SoftwareSystemSupport target, double performance, double memory, int month) =>
        row.Buyer == buyer && row.Region == region && row.System == target.SystemId && row.Major == target.MajorVersion &&
        month >= row.Month && month - row.Month < row.LifeMonths && row.Performance >= performance && row.MemoryMb >= memory;

    internal static bool HasLocalTestEquipmentStock(IndustryHardwareProduct model, string region) =>
        model.Inventory > 0 && FixF21HardwareOrigin.ValidStock(model) && model.StockOrigins is { Count: > 0 } &&
        FixF21HardwareOrigin.Take(model, 1, null).Single() is { } head && (head.ClearedRegion ?? head.Origin) == region;

    private void SettleSoftwareTestEquipmentSale(AIStudio buyer, AIStudio seller, IndustryHardwareProduct model,
        BusinessEquipmentReceipt receipt)
    {
        buyer.CheckCash(buyer.CashCompany.CashBook.ExpectedWallet);
        seller.CheckCash(seller.CashCompany.CashBook.ExpectedWallet);
        string document = FormattableString.Invariant($"test-equipment/{receipt.Buyer}/{receipt.ProjectStart}/{receipt.Project.Length}:{receipt.Project}/{receipt.Region}/{receipt.Month}");
        buyer.PostCash(-(double)receipt.Gross, StudioCashKind.Investment, document, exact: -receipt.Gross);
        ReceiveStudioRevenue(seller, (float)receipt.SellerCash, StudioCashKind.Hardware, document,
            gross: (double)receipt.Gross, exact: receipt.SellerCash);
        F21RecordRetail(seller, (double)receipt.Gross, receipt.Tax, false, StudioPostingMonth);
        IndustryHardwareMarkets.RemoveStock(model, 1);
        model.ShippedUnits++;
        PostEconomy(receipt.Month, IndustryReplay.StudioKey(seller.Name), "business-equipment", document, EconomyArea(receipt.Region),
            new WorldEconomy.Sale(EconomyProduct(model.Blueprint), 1, 1, receipt.Gross) { UnclassifiedFinalUse = true });
        (Industry.SoftwareTestEquipment ??= new()).Add(receipt);
    }

    private static int SoftwareTestEquipmentLife => Math.Max(1, new IndustryKernelAsset(IndustryKernelAssetKind.Equipment, 0, 0).LifeMonths(KernelRules));

    private double RivalSoftwareTestEquipmentDepreciation(AIStudio studio, int month) => Industry.SoftwareTestEquipment?
        .Where(row => row.Buyer == studio.CashCompany.Id)
        .Sum(row => SoftwareTestEquipmentDepreciation(row, month)) ?? 0;

    internal static double SoftwareTestEquipmentDepreciation(BusinessEquipmentReceipt row, int month) =>
        month >= row.Month && month - row.Month < row.LifeMonths ? (double)row.Gross / row.LifeMonths : 0;
}
