#if DEBUG
using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

public partial class GameManager
{
    internal BusinessEquipmentReceipt[] JointNaturalReceipts() => Industry.SoftwareTestEquipment?.ToArray() ?? [];

    internal object JointNaturalModels()
    {
        var groups = MarketRivals.Firms.Where(f => f.Manufacturing?.Models.Count > 0)
            .SelectMany(f => f.Manufacturing.Models).GroupBy(m => m.Blueprint.Form).OrderBy(g => g.Key)
            .Select(g => new { form = g.Key.ToString(), count = g.Count(), general = IndustryHardwareDesign.IsGeneralPurpose(g.Key),
                inventory = g.Sum(m => (long)m.Inventory), inTransit = g.Sum(m => m.InTransit.Sum(lot => (long)lot.Units)) }).ToArray();
        return new { models = groups.Sum(g => g.count), generalModels = groups.Where(g => g.general).Sum(g => g.count),
            inventory = groups.Sum(g => g.inventory), inTransit = groups.Sum(g => g.inTransit), groups };
    }

    internal Func<BusinessEquipmentReceipt[], object> JointPrepareEquipmentMonth(out object readiness)
    {
        var studios = RivalResearchStudios();
        var buyers = ActiveRivalProductResearch().Where(p => p.Kind == RivalProductKind.Software &&
            p.CompletedPersonMonths < p.RequiredPersonMonths && studios.ContainsKey(p.CompanyId))
            .Select(p => studios[p.CompanyId]).Distinct().ToArray();
        var firms = MarketRivals.Firms.Where(f => f.Manufacturing?.Models.Count > 0).ToArray();
        int month = GameMonth + 1;
        var audited = buyers.Where(s => s.Audited && s.FinanceBook != null).ToArray();
        var stock = (from firm in firms
                     let seller = RivalStudio(firm.Name)
                     where seller is { Audited: true, IsOperating: true, FinanceBook: not null }
                     let region = StudioOfficeRegion(seller)
                     from model in firm.Manufacturing.Models
                     where IndustryHardwareDesign.IsGeneralPurpose(model.Blueprint.Form)
                     select new { seller, region, model, key = RivalRegionalModel(firm, model), model.Inventory, model.ShippedUnits,
                         incoming = model.InTransit.Where(l => l.DueMonth <= month).Sum(l => l.Units) }).ToArray();
        var local = stock.Where(x => !x.model.Retired && x.model.LaunchMonth <= month && x.model.RespinDue <= 0 &&
            x.model.F13Service.Incident == null && HasLocalTestEquipmentStock(x.model, x.region)).ToArray();
        var pairs = local.Where(x => audited.Any(b => b.CashCompany.Id != x.seller.CashCompany.Id &&
            StudioOfficeRegion(b) == x.region && RivalResearchAvailableCash(b) > 0)).ToArray();
        readiness = new { month, buyers = buyers.Length, auditedBuyers = audited.Length, auditedModels = stock.Length,
            localStock = local.Length, sameRegion = pairs.Select(x => new { x.key, x.region, x.Inventory, form = x.model.Blueprint.Form.ToString() }).ToArray(),
            blocker = buyers.Length == 0 ? "no-project" : audited.Length == 0 ? "unaudited-buyer" : stock.Length == 0 ? "no-audited-desktop-touch" :
                local.Length == 0 ? "no-local-stock" : pairs.Length == 0 ? "no-funded-local-buyer" : "check-production-trace" };

        return rows => rows.Select(r =>
        {
            var x = stock.Single(s => s.key == r.Model && s.seller.CashCompany.Id == r.Seller);
            var buyer = audited.Single(b => b.CashCompany.Id == r.Buyer);
            var seller = x.seller;
            string source = IndustryReplay.StudioKey(FormattableString.Invariant($"test-equipment/{r.Buyer}/{r.ProjectStart}/{r.Project.Length}:{r.Project}/{r.Region}/{r.Month}"));
            var debit = buyer.CashCompany.CashBook.Vouchers.Single(v => v.Source == source);
            var credit = seller.CashCompany.CashBook.Vouchers.Single(v => v.Source == source);
            buyer.CheckCash(buyer.CashCompany.CashBook.ExpectedWallet);
            seller.CheckCash(seller.CashCompany.CashBook.ExpectedWallet);
            if (r.Month != month || r.Buyer == r.Seller || r.Gross <= 0 || debit.Kind != StudioCashKind.Investment ||
                credit.Kind != StudioCashKind.Hardware || debit.ExactAmount != -r.Gross || credit.ExactAmount != r.Gross - r.Tax)
                throw new InvalidOperationException("equipment voucher mismatch " + source);
            var taxes = seller.FinanceBook.Months.Single(m => m.Month == month).TaxDetails;
            if (r.Tax != F21TaxPolicy(r.Region, month).IncludedRetailTax(r.Gross) ||
                taxes.RetailGross < rows.Where(a => a.Seller == r.Seller).Sum(a => a.Gross) ||
                taxes.RetailTax < rows.Where(a => a.Seller == r.Seller).Sum(a => a.Tax))
                throw new InvalidOperationException("equipment retail tax mismatch " + source);
            long shipped = x.model.ShippedUnits - x.ShippedUnits;
            if (shipped < rows.Count(a => a.Model == r.Model && a.Seller == r.Seller) ||
                x.Inventory + (long)x.incoming - shipped != x.model.Inventory || !FixF21HardwareOrigin.ValidStock(x.model))
                throw new InvalidOperationException("equipment stock mismatch " + source);
            int end = month + r.LifeMonths;
            if (r.LifeMonths != SoftwareTestEquipmentLife || SoftwareTestEquipmentDepreciation(r, month - 1) != 0 ||
                SoftwareTestEquipmentDepreciation(r, end - 1) != (double)r.Gross / r.LifeMonths || SoftwareTestEquipmentDepreciation(r, end) != 0)
                throw new InvalidOperationException("equipment useful life mismatch " + source);
            return new { source, debit = debit.ExactAmount, credit = credit.ExactAmount, r.Tax, x.incoming, shipped,
                opening = x.Inventory, closing = x.model.Inventory, r.LifeMonths };
        }).ToArray();
    }

    internal object[] JointNaturalSoftwareProjects()
    {
        var studios = RivalResearchStudios();
        return ActiveRivalProductResearch().Where(p => p.Kind == RivalProductKind.Software)
            .Select(p =>
            {
                studios.TryGetValue(p.CompanyId, out var buyer);
                return new { p.CompanyId, p.Id, p.StartedMonth, p.CompletedPersonMonths, p.RequiredPersonMonths,
                    availableCash = buyer?.Wallet.Available,
                    researchBudget = buyer == null ? (decimal?)null : RivalResearchAvailableCash(buyer) };
            }).ToArray();
    }

    internal BusinessEquipmentReceipt JointEquipmentSale()
    {
        var pair = _competitor.Studios.Where(s => s.IsOperating && s.Audited && s.FinanceBook != null &&
            s.Wallet.Available >= 120m).OrderBy(s => s.CashCompany.Id).Take(2).ToArray();
        if (pair.Length != 2 || pair[0].CashCompany.Id == pair[1].CashCompany.Id)
            throw new InvalidOperationException("equipment needs two funded audited studios");
        var buyer = pair[0];
        var seller = pair[1];
        var before = (buyer.Wallet, seller.Wallet);
        var debit = buyer.CashCompany.CashBook.Vouchers;
        var credit = seller.CashCompany.CashBook.Vouchers;
        int b = debit.Count, c = credit.Count;
        var period = seller.FinanceBook.Period(StudioPostingMonth);
        var tax = period.TaxDetails;
        var stock = new IndustryHardwareProduct { Inventory = 2, InventoryValue = 140, InventoryUnitBom = 70,
            StockOrigins = [new("EA", 1, "EU"), new("EA", 1)] };
        var row = new BusinessEquipmentReceipt(GameMonth, buyer.CashCompany.Id, seller.CashCompany.Id,
            RivalTechCompany(buyer.Name), "joint-equipment", 0, "EU", "fixture", "os", 1, 120m, 20m, 70, 24, 2, 128);
        SettleSoftwareTestEquipmentSale(buyer, seller, stock, row);
        if (buyer.Wallet.ChangeFrom(before.Item1) != -120m || seller.Wallet.ChangeFrom(before.Item2) != 100m ||
            debit.Count != b + 1 || credit.Count != c + 1 || debit[b].Source != credit[c].Source ||
            debit[b].Kind != StudioCashKind.Investment || debit[b].ExactAmount != -120m ||
            credit[c].Kind != StudioCashKind.Hardware || credit[c].ExactAmount != 100m)
            throw new InvalidOperationException("equipment wallet or paired voucher mismatch");
        if (period.TaxDetails.RetailGross - tax.RetailGross != 120m || period.TaxDetails.RetailTax - tax.RetailTax != 20m)
            throw new InvalidOperationException("equipment retail tax mismatch");
        if (stock.Inventory != 1 || stock.ShippedUnits != 1 || stock.InventoryValue != 70 ||
            stock.StockOrigins.Sum(lot => lot.Units) != 1 || !HasLocalTestEquipmentStock(stock, "EA"))
            throw new InvalidOperationException("equipment FIFO or stock basis mismatch");
        return row;
    }

    internal BusinessEquipmentReceipt JointEquipmentRow() =>
        Industry.SoftwareTestEquipment?.SingleOrDefault(row => row.Project == "joint-equipment");
}

public partial class JointCareer
{
    private async Task ProbeNaturalEquipment()
    {
        await Open("equipment-natural", careerYear: 1990);
        Check(game.OpeningSnapshot?.Year == 1990 && game.HomeRegion == "NA", "unexpected natural equipment opening");
        var previous = game.JointNaturalReceipts();
        int initial = previous.Length;
        Log("equipment-natural-models", game.JointNaturalModels());
        string hash = null;
        for (int month = 1; month <= 12; month++)
        {
            var verify = game.JointPrepareEquipmentMonth(out var readiness);
            Log("equipment-natural-readiness", readiness);
            hash = await Step(month);
            Log("equipment-natural-models", game.JointNaturalModels());
            var projects = game.JointNaturalSoftwareProjects();
            var receipts = game.JointNaturalReceipts();
            var added = receipts.Skip(previous.Length).ToArray();
            Log("equipment-natural-month", new { softwareProjects = projects.Length, projects,
                playerCash = game.ResMgr.ExactCash.ToString(), totalReceipts = receipts.Length, receipts = added,
                gross = added.Sum(r => r.Gross), sellerCash = added.Sum(r => r.SellerCash), tax = added.Sum(r => r.Tax) });
            Check(receipts.Take(previous.Length).SequenceEqual(previous), $"equipment history changed at M{month}");
            // Match the posting document key, independent of the seller or model.
            var duplicate = receipts.GroupBy(r => (r.Buyer, r.ProjectStart, r.Project, r.Region, r.Month))
                .FirstOrDefault(group => group.Count() > 1);
            Check(duplicate == null, $"duplicate equipment receipt at M{month}: {duplicate?.Key}");
            if (added.Length > 0) Log("equipment-natural-verified", verify(added));
            previous = receipts;
        }
        string slot = Checkpoint("equipment-natural");
        await Open("equipment-natural-reload", slot, 12);
        State(hash);
        Check(game.JointNaturalReceipts().SequenceEqual(previous), "equipment receipts changed on reload");
        Log("equipment-natural-summary", new { months = 12, sales = previous.Length - initial, hash });
        if (previous.Length == initial) Log("equipment-natural-blocked", new { reason = "no-sale", verifiedSales = 0 });
    }

    private async Task ProbeEquipment()
    {
        CheckSoftwareTestEquipment();
        await Open("equipment", careerYear: 1990);
        BusinessEquipmentReceipt expected = null;
        game.KernelAfterFinanceProbe = () => expected = game.JointEquipmentSale();
        try { await Step(1); } finally { game.KernelAfterFinanceProbe = null; }
        Check(expected != null && game.JointEquipmentRow() == expected, "equipment receipt missing after sale");
        string slot = Checkpoint("equipment");
        await Open("equipment-reload", slot, 1);
        var saved = game.JointEquipmentRow();
        Check(saved == expected && GameManager.SoftwareTestEquipmentDepreciation(saved, game.GameMonth) == 5,
            "equipment receipt or depreciation changed on reload");
        Log("equipment", saved);
    }

    internal static void CheckSoftwareTestEquipment()
    {
        var model = new IndustryHardwareProduct { Inventory = 3, InventoryValue = 210, InventoryUnitBom = 70,
            StockOrigins = [new("EA", 1, "EU"), new("EA", 1), new("EU", 1)] };
        Check(GameManager.HasLocalTestEquipmentStock(model, "EU"), "cleared FIFO head unavailable");
        Check(!GameManager.HasLocalTestEquipmentStock(model, "EA"), "purchase skipped a FIFO head");
        IndustryHardwareMarkets.RemoveStock(model, 1);
        Check(model.Inventory == 2 && Math.Abs(model.InventoryValue - 140) < 1e-9 && model.StockOrigins.Sum(lot => lot.Units) == 2,
            "one test-device delivery must remove exactly one unit and its carrying basis");
        Check(!GameManager.HasLocalTestEquipmentStock(model, "EU") && GameManager.HasLocalTestEquipmentStock(model, "EA"),
            "second purchase reused a sold unit or skipped the new FIFO head");
        model.StockOrigins = null;
        Check(!GameManager.HasLocalTestEquipmentStock(model, "EU"), "unknown stock location created a local sale");

        var receipt = new BusinessEquipmentReceipt(25, 1, 2, "buyer", "software", 20, "EU", "model", "os", 1, 120m, 20m, 70, 24, 2, 128);
        var book = new IndustryCampaignData { SoftwareTestEquipment = [receipt] };
        var saved = JsonSerializer.Deserialize<BusinessEquipmentReceipt>(JsonSerializer.Serialize(book.SoftwareTestEquipment.Single()));
        Check(saved == receipt && saved.SellerCash == 100m && saved.SellerCash + saved.Tax == saved.Gross,
            "equipment receipt failed to conserve buyer debit, seller credit and tax after reload");
        var target = new SoftwareSystemSupport("os", 1);
        Check(GameManager.CoversSoftwareTestEquipment(saved, 1, "EU", target, 2, 128, 25) &&
            !GameManager.CoversSoftwareTestEquipment(saved, 1, "EU", target, 2, 128, 49) &&
            !GameManager.CoversSoftwareTestEquipment(saved, 1, "EA", target, 2, 128, 25) &&
            !GameManager.CoversSoftwareTestEquipment(saved, 1, "EU", target, 2, 256, 25),
            "owned equipment must fill the same buyer, region and compatible runtime gap only while active");
        Check(GameManager.SoftwareTestEquipmentDepreciation(saved, 24) == 0 &&
            GameManager.SoftwareTestEquipmentDepreciation(saved, 25) == 5 &&
            GameManager.SoftwareTestEquipmentDepreciation(saved, 48) == 5 &&
            GameManager.SoftwareTestEquipmentDepreciation(saved, 49) == 0,
            "equipment depreciation charged outside its saved service life");
    }
}
#endif
