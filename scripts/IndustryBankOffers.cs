using System;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    private sealed record BankPolicy(string Id, string Name, double RateSpread, double CreditFactor, double MinimumCollateralRatio);
    private sealed record BankRegistry(BankPolicy[] Banks);
    private static readonly Lazy<BankPolicy[]> IndustryBanks = new(() =>
    {
        var banks = JsonSerializer.Deserialize<BankRegistry>(Godot.FileAccess.GetFileAsString(
            "res://scripts/world_economy/bank_offers.json"))?.Banks;
        if (banks == null || banks.Length is < 1 or > 3 || banks.Any(b => b == null || string.IsNullOrWhiteSpace(b.Id) || string.IsNullOrWhiteSpace(b.Name) ||
            !double.IsFinite(b.RateSpread) || !double.IsFinite(b.CreditFactor) || b.CreditFactor <= 0 ||
            !double.IsFinite(b.MinimumCollateralRatio) || b.MinimumCollateralRatio < 0) ||
            banks.Select(b => b.Id).Distinct(StringComparer.Ordinal).Count() != banks.Length)
            throw new JsonException("Invalid bank offer configuration");
        return banks;
    });

    private void DrawCustomBankLoan(Godot.Container card, Func<float> legacyLimit, Action refresh)
    {
        var banks = HasIndustryCampaign ? IndustryBanks.Value : Array.Empty<BankPolicy>();
        var bankChoice = new Godot.OptionButton { Name = "BankChoice" };
        for (int i = 0; i < banks.Length; i++) bankChoice.AddItem(banks[i].Name);
        if (banks.Length > 1) card.AddChild(bankChoice);
        BankPolicy selected = banks.FirstOrDefault();
        (double Available, double AnnualRate)? Underwrite(float value) => selected == null ? null : UnderwriteBank(selected, value);
        double limit = Math.Min((double)decimal.MaxValue, HasIndustryCampaign
            ? UnderwriteIndustryLoan(0, LoanSystem.MaximumTermMonths, selected == null ? null : Underwrite).Value.Available : legacyLimit());
        if (banks.Length == 0 && limit < 1) { bankChoice.Free(); return; }
        var amount = new Godot.SpinBox { Name = "BankAmount", MinValue = 1, MaxValue = Math.Max(1, Math.Floor(limit)), Step = 1, Prefix = "¥", Value = 1 };
        var term = new Godot.SpinBox { Name = "BankTerm", MinValue = 12, MaxValue = LoanSystem.MaximumTermMonths, Step = 12, Value = 12,
            Prefix = Loc.Tr("loan.months_left") + " " };
        var floating = new Godot.CheckButton { Text = Loc.Tr("world_economy.bank.floating") };
        card.AddChild(floating);
        floating.Visible = HasIndustryCampaign;
        float rate = 0;
        var details = WorkspaceUi.Text("");
        details.Name = "BankQuote";
        var sign = WorkspaceUi.ActionButton(Loc.TrF("workui.corp.borrow", 1), () => {
            var current = Effective(0)?.Available ?? legacyLimit();
            FundStudioLoan((float)amount.Value, (float)current, rate, (int)term.Value, selected == null ? null : Underwrite, floating.ButtonPressed);
            refresh();
        });
        sign.Name = "BankSign";
        (double Available, double AnnualRate)? Effective(float value) => UnderwriteIndustryLoan(value, (int)term.Value,
            selected == null ? null : Underwrite, floating.ButtonPressed, level: selected != null);
        void Update()
        {
            float value = (float)amount.Value;
            var quote = Effective(value);
            rate = quote.HasValue ? (float)(quote.Value.AnnualRate / 12) : Loan.CalcInterestRate(value, legacyLimit());
            var available = quote?.Available ?? legacyLimit();
            string bank = selected == null ? "" : $"{selected.Name} · " + Loc.TrF("world_economy.bank.collateral", selected.MinimumCollateralRatio) + "\n";
            double payment = selected == null ? value / term.Value + value * rate : LoanSystem.LevelInstallment(value, rate, (int)term.Value);
            details.Text = bank + $"{Loc.TrF("workui.corp.limit", available)} · {Loc.Tr("loan.rate")} {rate:P2} · " +
                $"{Loc.Tr("loan.monthly_pay")} ¥{payment:N2}";
            sign.Text = Loc.TrF("workui.corp.borrow", value);
            sign.Disabled = value > available;
        }
        bankChoice.ItemSelected += index => {
            selected = banks[index];
            amount.MaxValue = Math.Max(1, Math.Floor(Underwrite(0)?.Available ?? 0));
            Update();
        };
        if (banks.Length <= 1) bankChoice.Free();
        amount.ValueChanged += _ => Update();
        term.ValueChanged += _ => Update();
        floating.Toggled += _ => Update();
        card.AddChild(amount);
        card.AddChild(term);
        card.AddChild(details);
        card.AddChild(sign);
        Update();
    }

    private (double Available, double AnnualRate)? UnderwriteBank(BankPolicy bank, float amount)
    {
        if (UnderwriteIndustryLoan(amount) is not {} regional) return null;
        double collateral = CompanyCollateralList().Sum(c => c.Value) - IndustryCompanyDebt +
            (double)(GetCompanyFinance().BondPrincipal + GetCompanyFinance().BondInterestDue);
        return ApplyBankPolicy(bank, regional.Available, regional.AnnualRate, collateral);
    }

    private static (double Available, double AnnualRate) ApplyBankPolicy(BankPolicy bank, double credit, double rate, double collateral)
    {
        double available = credit * bank.CreditFactor;
        if (bank.MinimumCollateralRatio > 0)
            available = Math.Min(available, Math.Max(0, collateral) / bank.MinimumCollateralRatio);
        return (available, Math.Max(0, rate + bank.RateSpread));
    }
}
