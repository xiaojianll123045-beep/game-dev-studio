using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

// One service entitlement per installed customer. Retail sales and OEM/Empire subscriptions
// remain in their original books. Keys include the catalogue kind and persistent release ID.
internal sealed record IndustryServiceLifeOffer(string Key, string Title, long Seats, int Fee,
    double CodeHeads, double Debt, int Architectures, int Apis, int Regions, double Bandwidth);

public sealed class IndustryServiceLifeContract
{
    public string Title { get; set; }
    public int Signed { get; set; }
    public long Seats { get; set; }
    public long Migrated { get; set; }
    public long PaidSeats { get; set; }
    public double EnterpriseShareAtNotice { get; set; }
    public int Fee { get; set; }
    public double CodeHeads { get; set; }
    public double Debt { get; set; }
    public int Architectures { get; set; }
    public int Apis { get; set; }
    public int Regions { get; set; }
    public double Bandwidth { get; set; }
    public int Notice { get; set; } = -1;
    public int Deadline { get; set; } = -1;
    public int Tools { get; set; } = -1;
    public int Ended { get; set; } = -1;
    public int LastMonth { get; set; }
    public int LastRefactor { get; set; } = -1;
    public long LastIncome { get; set; }
    public long LastExpense { get; set; }
    public long Arrears { get; set; }
    public int F18MissedHostingMonths { get; set; }
    internal bool F18ObserveOutage(bool delivered)
    {
        F18MissedHostingMonths = delivered ? 0 : Math.Clamp(F18MissedHostingMonths, 0, FixF18Rules.Rules.OutageGraceMonths) + 1;
        return F18MissedHostingMonths >= FixF18Rules.Rules.OutageGraceMonths;
    }

    public long ObservedServiceCosts { get; set; }
    public double ExpenseCarry { get; set; }

    internal long Remaining => Seats - Migrated;
    internal IndustryKernelLoad Load(IndustryKernelRules r) => Ended >= 0 ? default :
        r.Maintenance(CodeHeads, Debt, Architectures, Apis, Regions, Remaining, Bandwidth);

    internal bool Announce(int month, int window, IndustryKernelRules r)
    {
        if (Ended >= 0 || Notice >= 0 || month < LastMonth || (window != r.NoticeMonths && window != 2 * r.NoticeMonths)) return false;
        EnterpriseShareAtNotice = PaidSeats / (double)Math.Max(1, Remaining);
        Notice = month;
        Deadline = checked(month + window);
        return true;
    }

    internal bool SignPremium(long seats)
    {
        if (Fee <= 0 || PaidSeats > 0 || Notice >= 0 || Ended >= 0 || seats < 1) return false;
        PaidSeats = Math.Min(seats, Remaining);
        return PaidSeats > 0;
    }

    internal long RefactorPrice => 1800 + 350 * (Architectures + Apis + Regions);
    internal bool CanRefactor(int month) => Ended < 0 && LastRefactor < month && (Apis > 1 || Debt > 0);
    internal bool Refactor(int month, Func<long, bool> pay)
    {
        if (!CanRefactor(month) || month < LastMonth || !pay(RefactorPrice)) return false;
        Apis = Math.Max(1, Apis - 1);
        Debt = Math.Max(0, Debt - .15);
        LastRefactor = month;
        return true;
    }

    internal long MigrationPrice => 1000L + Remaining * 2L;
    internal bool OpenMigration(int month, Func<long, bool> pay)
    {
        if (Ended >= 0 || Tools >= 0 || Notice < 0 || month < Math.Max(Notice, LastMonth) || !pay(MigrationPrice)) return false;
        Tools = month;
        return true;
    }

    // Export customer data to the client (including when the studio has no replacement product).
    // The next billing period drops these seats. At most one batch per actual close.
    internal void Close(int month, long activeSeats, double includedExpense, IndustryKernelRules r, Action<long> receive, Func<long, long> pay, bool delivered = true)
    {
        if (month <= LastMonth) return;
        long income = 0, expense = 0;
        if (Ended < 0) {
            activeSeats = Math.Clamp(activeSeats, 0L, 1_000_000_000_000L);
            Seats = Notice < 0 ? activeSeats : Migrated + Math.Min(Remaining, activeSeats);
            PaidSeats = Math.Min(PaidSeats, Remaining);
            income = delivered && Arrears == 0 ? PaidSeats * Fee : 0;
            double accrued = Math.Max(0, Load(r).SupportExpense - includedExpense) + ExpenseCarry;
            expense = (long)Math.Floor(accrued);
            ExpenseCarry = accrued - expense;
            if (Tools >= 0 && month > Tools) {
                int periods = Math.Max(r.NoticeMonths, Deadline - Tools);
                long batch = Math.Min(Remaining, (Seats + (long)periods - 1) / periods);
                Migrated += batch;
                PaidSeats -= Math.Min(PaidSeats, batch);
            }
        }
        LastMonth = month;
        LastIncome = income;
        LastExpense = expense;
        if (income > 0) receive(income);
        Arrears = checked(Arrears + expense);
        if (Arrears > 0) Arrears -= Math.Clamp(pay(Arrears), 0, Arrears);
    }

    internal double Penalty(int month, IndustryKernelRules r, bool hosting)
    {
        bool promisedWindowKept = Tools >= 0 && month >= Deadline;
        double share = Notice >= 0 ? EnterpriseShareAtNotice : PaidSeats / (double)Math.Max(1, Remaining);
        return r.ClosurePenalty(month, Tools, promisedWindowKept, hosting ? 0 : share);
    }

    internal bool End(int month, IndustryKernelRules rules, bool hosting, Action<double> onEnd)
    {
        if (Ended >= 0 || month < LastMonth) return false;
        double penalty = Penalty(month, rules, hosting);
        Ended = month;
        onEnd(penalty);
        return true;
    }
}

public sealed class IndustryServiceLifeBook
{
    public SortedDictionary<string, IndustryServiceLifeContract> Contracts { get; set; } = new(StringComparer.Ordinal);

    internal bool Observe(IndustryServiceLifeOffer o, int month)
    {
        if (o == null || o.Seats < 1 || month < 0 || Contracts.ContainsKey(o.Key)) return false;
        return Contracts.TryAdd(o.Key, new() { Title = o.Title, Signed = month, LastMonth = month, Seats = o.Seats,
            Fee = o.Fee, CodeHeads = o.CodeHeads, Debt = o.Debt, Architectures = o.Architectures,
            Apis = o.Apis, Regions = o.Regions, Bandwidth = o.Bandwidth });
    }

    internal double Locked(IndustryKernelRules r) => Contracts.Values.Sum(c => c.Load(r).LockedResearch);
    internal static double ResearchShare(double staff, double locked) => staff <= 0 ? 0 : Math.Clamp(1 - locked / staff, 0, 1);

    internal void Validate(int month, IndustryKernelRules r)
    {
        if (Contracts == null) throw new JsonException("Missing service contracts");
        foreach (var (key, c) in Contracts) {
            int split = key.IndexOf('/');
            if (split < 1 || key[..split] is not ("software" or "game") || string.IsNullOrWhiteSpace(key[(split + 1)..]) ||
                c == null || string.IsNullOrWhiteSpace(c.Title) || c.Signed < 0 || c.LastMonth < c.Signed || c.LastMonth > month ||
                c.Seats is < 0 or > 1_000_000_000_000L || c.Migrated < 0 || c.Migrated > c.Seats ||
                c.PaidSeats < 0 || c.PaidSeats > c.Remaining || !(c.EnterpriseShareAtNotice is >= 0 and <= 1) ||
                c.Fee is < 0 or > 1000 || (c.Fee > 0 && key.StartsWith("game/", StringComparison.Ordinal)) ||
                (c.Fee == 0 && c.PaidSeats != 0) ||
                !(c.CodeHeads is > 0 and <= 100) || !(c.Debt is >= 0 and <= 10) || !(c.Bandwidth is >= 0 and <= 10000) ||
                c.Bandwidth == 0 && key.StartsWith("game/", StringComparison.Ordinal) ||
                c.Architectures is < 1 or > 32 || c.Apis is < 1 or > 64 || c.Regions is < 1 or > 32 ||
                c.LastRefactor < -1 || c.LastRefactor > month || c.LastRefactor >= 0 && c.LastRefactor < c.Signed ||
                c.Notice < -1 || c.Tools < -1 || c.Ended < -1 || c.Notice > month || c.Tools > month || c.Ended > month ||
                (c.Notice < 0 ? c.Deadline != -1 || c.Tools >= 0 : c.Notice < c.Signed ||
                    (c.Deadline - (long)c.Notice != r.NoticeMonths && c.Deadline - (long)c.Notice != 2L * r.NoticeMonths)) ||
                c.Tools >= 0 && c.Tools < c.Notice || c.Migrated > 0 && c.Tools < 0 ||
                c.Ended >= 0 && c.Ended < Math.Max(c.Signed, Math.Max(c.Tools, c.Notice)) ||
                c.ObservedServiceCosts < 0 || c.LastIncome < 0 || c.LastIncome > 1_000_000_000_000L * c.Fee || c.LastExpense < 0 || c.Arrears < 0 || c.Arrears > 1000000000000000L ||
                !(c.ExpenseCarry is >= 0 and < 1)) throw new JsonException("Invalid service contract " + key);
        }
    }
}
