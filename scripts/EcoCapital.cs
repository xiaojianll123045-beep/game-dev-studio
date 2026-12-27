using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed record EcoCapitalDraw(int Month, int CompanyId, CompanyEquityRound Round, decimal Amount, bool Startup);

// Annual spending survives quarterly re-pricing. Import old cumulative balances once, never as cash receipts.
public sealed class EcoCapitalWindow
{
    public int Year { get; init; }
    public int Close { get; set; }
    public decimal[] Opening { get; init; }
    public decimal[] Limits { get; set; }
    public List<EcoCapitalDraw> Draws { get; init; } = new();

    internal static decimal Scale(double market, double reference, double closedBudget)
    {
        if (!double.IsFinite(market) || !double.IsFinite(reference) || market <= 0 || reference <= 0) return 0;
        // Consumer cash is a demand signal only. Bound the premium even for large modded economies.
        double premium = double.IsFinite(closedBudget) && closedBudget > 0
            ? Math.Min(0.5, Math.Log10(1 + closedBudget / 1_000_000) / 10) : 0;
        return (decimal)Math.Min(10000, market / reference * (1 + premium));
    }

    internal static EcoCapitalWindow Open(EcoCapitalWindow current, int bookYear, int year, int close, decimal[] spent, decimal[] limits)
    {
        if (bookYear != year) {
            Array.Clear(spent);
            current = null;
        }
        current ??= new() { Year = year, Opening = spent.ToArray() };
        current.Close = close;
        current.Limits = limits;
        return current;
    }

    internal decimal Remaining(CompanyEquityRound round, decimal[] spent) =>
        Math.Max(0m, Limits[(int)round] - spent[(int)round]);

    internal void Post(EcoCapitalDraw draw, decimal[] spent)
    {
        if (draw.Amount <= 0 || draw.Amount > Remaining(draw.Round, spent) || draw.CompanyId < 0 ||
            Draws.Any(x => x.CompanyId == draw.CompanyId && x.Startup == draw.Startup && (draw.Startup || x.Month == draw.Month)))
            throw new InvalidOperationException("Duplicate or unfunded capital draw");
        Draws.Add(draw);
        spent[(int)draw.Round] += draw.Amount;
    }

    internal void Reconcile(decimal[] spent, int month, int companyCount)
    {
        if (Opening is not { Length: 3 } || Limits is not { Length: 3 } || Draws == null ||
            Close <= 0 || Close > month || Close % 3 != 0 || Opening.Any(x => x < 0) || Limits.Any(x => x < 0))
            throw new JsonException("Invalid equity window");
        var remaining = spent.ToArray();
        var seen = new HashSet<(int, int)>();
        int previous = Close - (Close - 1) % 12;
        foreach (var row in Draws) {
            if (row == null || row.Month < previous || row.Month > month || row.CompanyId < 0 || row.CompanyId > companyCount ||
                !Enum.IsDefined(row.Round) || row.Amount <= 0 || row.Amount > remaining[(int)row.Round] ||
                (row.Startup ? row.CompanyId == 0 : row.Month > Close || row.Month % 3 != 0) ||
                !seen.Add((row.CompanyId, row.Startup ? -1 : row.Month)))
                throw new JsonException("Invalid capital draw");
            remaining[(int)row.Round] -= row.Amount;
            previous = row.Month;
        }
        if (!remaining.SequenceEqual(Opening)) throw new JsonException("Equity spending mismatch");
    }
}

public partial class IndustryCampaignData
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EcoCapitalWindow CapitalWindow { get; set; }
}

public partial class GameManager
{
    private void OpenCapitalWindow()
    {
        int close = Industry.F22LastEquityClose;
        int year = CalendarYearAt(close - 1);
        decimal scale = FundingMarketScale(close - 1);
        var limits = F22Policy.Value.EquityAnnualPoolBase.Select(x => decimal.Round(x * scale, 2)).ToArray();
        Industry.CapitalWindow = EcoCapitalWindow.Open(Industry.CapitalWindow, Industry.F22EquityPoolYear, year,
            close, Industry.F22EquityPoolSpent, limits);
        Industry.F22EquityPoolYear = year;
    }

    private void RecordF22Startup(CompanyEquityRound round, decimal amount, int companyId) =>
        RecordCapitalDraw(round, amount, companyId, true);

    private void RecordCapitalDraw(CompanyEquityRound round, decimal amount, int companyId, bool startup)
    {
        if (Industry.CapitalWindow == null) OpenCapitalWindow();
        Industry.CapitalWindow.Post(new(GameMonth, companyId, round, amount, startup), Industry.F22EquityPoolSpent);
    }

    private static void ValidateCapitalWindow(IndustryCampaignData data, int month)
    {
        if (data.CapitalWindow is not {} window) return;
        if (window.Year != data.F22EquityPoolYear || window.Close != data.F22LastEquityClose || window.Year < 0)
            throw new JsonException("Equity year or close mismatch");
        window.Reconcile(data.F22EquityPoolSpent, month, data.CompanyRegister.Companies.Count);
        foreach (var row in window.Draws) {
            if (row.Startup) {
                var company = data.Population?.Active?.Find(x => x?.Id == row.CompanyId);
                if (company != null && (company.Funding is not {} funding || funding.Month != row.Month ||
                    funding.Cash != (double)row.Amount || funding.InvestorId <= 0 ||
                    funding.InvestorId > data.CompanyRegister.Companies.Count ||
                    !data.CompanyRegister.Companies[funding.InvestorId - 1].StartsWith("external-venture/", StringComparison.Ordinal)))
                    throw new JsonException("Venture capital receipt mismatch");
            } else if (data.F22EquityResults.TryGetValue(row.CompanyId, out var result) && result.Month == row.Month &&
                (result.Round != row.Round || result.Proceeds != row.Amount || result.ReasonKey != null))
                throw new JsonException("Equity proceeds mismatch");
        }
    }
}
