#if DEBUG
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;

public partial class EnterpriseLiveProbe
{
    private async Task RunComponentRetry()
    {
        const string checkpoint = "user://enterprise-component-m1.json";
        string path = StudioSaveLibrary.FullPath(checkpoint);
        Check(!File.Exists(path), "start without a component retry checkpoint");
        var game = await StartCareer(NaturalYear, 701);
        game.EnterpriseQaRunComponentRetry(checkpoint, path);
    }

    internal static string ComponentCheckpointHash(string path) => SlotHash(path);
}

public partial class GameManager
{
    private const int ComponentRetryMonth = 2;
    private const string ComponentDebitFailure = "Rival component kit payment failed after joint preflight";
    private static readonly string[] ComponentRetryFirms = ["annual/EU/firm/173", "annual/NA/firm/243"];

    private sealed record ComponentTarget(string Firm, int Model, FixF13ComponentContract Memory,
        FixF13ComponentContract Media, int VoucherIndex, StudioCashVoucher First);
    private sealed record ComponentEvidence(StudioWallet Cash, StudioWallet Expected, string Finance, string Vouchers, string Inventory);

    internal void EnterpriseQaRunComponentRetry(string checkpoint, string path)
    {
        EnterpriseLiveProbe.Check(F13SecondKitDebitQa == null, "component retry starts without a debit hook");
        EnterpriseLiveProbe.Check(StepIndustryMonth() && ComponentMonthCommitted(1) && EnterpriseQaSave(checkpoint),
            "commit and formally save native component M1");
        string savedHash = EnterpriseLiveProbe.ComponentCheckpointHash(path);
        string m1Hash = IndustryWorldHash();
        var m1 = ComponentRetryFirms.ToDictionary(key => key, CaptureComponentEvidence);

        EnterpriseLiveProbe.Check(StepIndustryMonth() && ComponentMonthCommitted(ComponentRetryMonth),
            "uninterrupted native component M2 commits");
        var target = ComponentRetryFirms.Where(key => m1[key] != null).Select(FindComponentTarget)
            .FirstOrDefault(candidate => candidate != null);
        if (target == null)
            throw new InvalidOperationException("COMPONENT RETRY NOT REACHED: neither audited EU/173 nor audited NA/243 yielded unambiguous M2 contracts and both consecutive payments");
        var control = CaptureComponentEvidence(target.Firm);
        string controlHash = IndustryWorldHash();
        GD.Print(FormattableString.Invariant($"ENTERPRISE_LIVE COMPONENT CONTROL firm={target.Firm} model={target.Model} first_index={target.VoucherIndex} memory={target.Memory.Fee:R} media={target.Media.Fee:R} hash={controlHash}"));

        EnterpriseLiveProbe.Check(EnterpriseQaLoad(checkpoint) && ComponentMonthCommitted(1) && IndustryWorldHash() == m1Hash,
            "formally reopen the same committed component M1");
        var opening = CaptureComponentEvidence(target.Firm);
        EnterpriseLiveProbe.Check(opening == m1[target.Firm], "M1 reopens with the original wallet, books, vouchers and inventory");
        var studio = ComponentFirmStudio(target.Firm);
        EnterpriseLiveProbe.Check(opening != null, "the chosen manufacturer already has audited books in M1");
        var company = studio.CashCompany;
        var cashBook = company.CashBook;
        var finance = company.AuditedOperatingBook;
        var factory = ComponentFirm(target.Firm).Manufacturing;
        var clock = _industryClock;
        float monthFraction = StudioMonthFraction;
        ComponentEvidence partial = null;
        bool rejected = false;
        F13SecondKitDebitQa = (target.Firm, DenySecondDebit);
        try
        {
            StepIndustryMonth();
        }
        catch (InvalidOperationException ex) when (partial != null && ex.Message == ComponentDebitFailure)
        {
            rejected = true;
        }
        finally
        {
            F13SecondKitDebitQa = null;
        }

        EnterpriseLiveProbe.Check(rejected && ComponentMonthCommitted(1) && ReferenceEquals(clock, _industryClock) &&
            StudioMonthFraction == monthFraction && IndustryWorldHash() == m1Hash,
            "formal month undo restored M1 clock, commit markers and world hash after the second debit was refused");
        EnterpriseLiveProbe.Check(ReferenceEquals(studio, ComponentFirmStudio(target.Firm)) && ReferenceEquals(company, studio.CashCompany) &&
            ReferenceEquals(cashBook, company.CashBook) && ReferenceEquals(finance, company.AuditedOperatingBook) &&
            ReferenceEquals(factory, ComponentFirm(target.Firm).Manufacturing) && CaptureComponentEvidence(target.Firm) == opening,
            "formal undo restored the same wallet, audit and cash books, contracts and inventory in place");
        GD.Print($"ENTERPRISE_LIVE COMPONENT ROLLED_BACK firm={target.Firm} month={GameMonth} hash={m1Hash}");

        EnterpriseLiveProbe.Check(StepIndustryMonth() && ComponentMonthCommitted(ComponentRetryMonth),
            "retry M2 on the restored career without reloading");
        string retryHash = IndustryWorldHash();
        EnterpriseLiveProbe.Check(CaptureComponentEvidence(target.Firm) == control && retryHash == controlHash,
            "retried M2 matches uninterrupted M2 wallet including tail, finance book, ordered vouchers, contracts, inventory and world hash");
        EnterpriseLiveProbe.Check(EnterpriseLiveProbe.ComponentCheckpointHash(path) == savedHash, "leave formal M1 checkpoint bytes unchanged");
        GD.Print($"ENTERPRISE_LIVE COMPONENT RETRY firm={target.Firm} model={target.Model} hash={retryHash} save={savedHash}");

        bool DenySecondDebit(int month, string firm, int model, double fee)
        {
            EnterpriseLiveProbe.Check(partial == null && F13SecondKitDebitQa == null && _closingMonth &&
                month == ComponentRetryMonth && month == GameMonth && firm == target.Firm && model == target.Model && fee == target.Media.Fee,
                "one-shot media debit reached the same model and amount inside the formal M2 close");
            var product = factory.Models.Single(item => item.Id == model);
            var contracts = product.F13Components.Contracts;
            EnterpriseLiveProbe.Check(contracts.Contains(target.Memory) && !contracts.Any(row => !row.Memory) &&
                cashBook.Vouchers.Count == target.VoucherIndex + 1 && cashBook.Vouchers[^1] == target.First,
                "first debit and its memory contract are present and second debit and media contract have not been applied");
            var priorWallet = new StudioWallet(cashBook.Opening, cashBook.OpeningRemainder);
            for (int i = 0; i < target.VoucherIndex; i++)
            {
                var voucher = cashBook.Vouchers[i];
                priorWallet = priorWallet.Post(voucher.Amount, voucher.Round, voucher.ExactAmount);
            }
            var paidWallet = priorWallet.Post(target.First.Amount, target.First.Round, target.First.ExactAmount);
            EnterpriseLiveProbe.Check(studio.Wallet == paidWallet && paidWallet.Balance < priorWallet.Balance,
                "the first real voucher explains the cash debit and exact remainder at the fault boundary");
            var period = finance.Months.Single(row => row.Month == StudioPostingMonth);
            double bookedDebit = (double)priorWallet.Balance - StudioCashBook.Apply(priorWallet.Balance, target.First.Amount, target.First.Round);
            EnterpriseLiveProbe.Check(bookedDebit > 0 && period.FactoryPaid >= bookedDebit && period.Cost >= bookedDebit,
                "current audited factory payments and costs include at least the first debit");
            partial = CaptureComponentEvidence(firm);
            EnterpriseLiveProbe.Check(partial.Cash != opening.Cash && partial.Finance != opening.Finance,
                "first-debit scene differs from M1 wallet and audit ledger");
            GD.Print(FormattableString.Invariant($"ENTERPRISE_LIVE COMPONENT INJECT month={month} firm={firm} model={model} voucher_index={target.VoucherIndex} source={target.First.Source} first={target.First.Amount:R} exact={target.First.ExactAmount} rejected={fee:R} cash={partial.Cash.Balance:R} tail={partial.Cash.Remainder:G29} factory_paid={period.FactoryPaid:R} cost={period.Cost:R} memory_stock={product.F13Components.Memory} media_stock={product.F13Components.Media}"));
            return false;
        }
    }

    private bool ComponentMonthCommitted(int month) => GameMonth == month && Kernel.Month == month &&
        !_closingMonth && !Kernel.InFlight.HasValue && !Kernel.Interrupted &&
        DynamicMarket.Enterprise.OpenMonth == null && DynamicMarket.Enterprise.LastCommittedMonth == month;

    private IndustryRivalFirm ComponentFirm(string key) =>
        MarketRivals.Firms.SingleOrDefault(firm => IndustryReplay.StudioKey(firm.Name) == key);

    private AIStudio ComponentFirmStudio(string key) => ComponentFirm(key) is { } firm ? RivalStudio(firm.Name) : null;

    private ComponentTarget FindComponentTarget(string key)
    {
        var firm = ComponentFirm(key);
        var vouchers = ComponentFirmStudio(key)?.CashCompany?.CashBook?.Vouchers;
        if (firm?.Manufacturing == null || vouchers == null) return null;
        foreach (var model in firm.Manufacturing.Models.OrderBy(row => row.Id))
        {
            var fresh = model.F13Components.Contracts.Where(row => row.NextDelivery == ComponentRetryMonth + 1 &&
                row.RemainingMonths == HardwareEngineeringBalance.Int("f13ComponentContractMonths")).ToArray();
            var memory = fresh.SingleOrDefault(row => row.Memory);
            var media = fresh.SingleOrDefault(row => !row.Memory);
            if (memory == null || media == null) continue;
            var first = new StudioCashVoucher(ComponentRetryMonth, StudioCashKind.Expense, "factory-invoice", -memory.Fee, StudioCashRounding.Nearest);
            var second = new StudioCashVoucher(ComponentRetryMonth, StudioCashKind.Expense, "factory-invoice", -media.Fee, StudioCashRounding.Nearest);
            var matches = Enumerable.Range(0, Math.Max(0, vouchers.Count - 1))
                .Where(i => vouchers[i] == first && vouchers[i + 1] == second).Take(2).ToArray();
            if (matches.Length == 1)
                return new(key, model.Id, memory, media, matches[0], first);
        }
        return null;
    }

    private ComponentEvidence CaptureComponentEvidence(string key)
    {
        var firm = ComponentFirm(key);
        var studio = ComponentFirmStudio(key);
        if (firm?.Manufacturing == null || studio?.CashCompany?.CashBook is not { } cashBook ||
            studio.CashCompany.AuditedOperatingBook is not { } finance) return null;
        EnterpriseLiveProbe.Check(ReferenceEquals(finance, studio.FinanceBook) &&
            studio.Wallet == cashBook.ExpectedWallet && studio.Wallet == cashBook.ReplayWallet(),
            $"{key} uses its actual audited operating book and wallet reconciles to all vouchers");
        return new(studio.Wallet, cashBook.ExpectedWallet, JsonSerializer.Serialize(finance), JsonSerializer.Serialize(cashBook),
            JsonSerializer.Serialize(firm.Manufacturing.Models.OrderBy(model => model.Id).Select(model => new
            {
                model.Id, model.F13Components, model.Inventory, model.InventoryValue, model.InTransit, model.BinBook
            })));
    }
}
#endif
