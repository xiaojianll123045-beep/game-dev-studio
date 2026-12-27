using System;
using System.Collections.Generic;
using System.Linq;

public sealed partial class DmFirmRiskState
{
    private readonly record struct QueueKey(DmFirmRiskPoint At, DmFirmRiskAccount Account, string Event, int Version)
        : IComparable<QueueKey>
    {
        public int CompareTo(QueueKey other)
        {
            int by = At.CompareTo(other.At);
            if (by != 0) return by;
            by = Account.CompanyId.CompareTo(other.Account.CompanyId);
            if (by != 0) return by;
            by = string.CompareOrdinal(Account.Currency, other.Account.Currency);
            if (by != 0) return by;
            by = string.CompareOrdinal(Event, other.Event);
            return by != 0 ? by : Version.CompareTo(other.Version);
        }
    }

    private sealed class Queues
    {
        internal readonly PriorityQueue<DmFirmRiskForecast, QueueKey> Forecast = new();
        internal readonly PriorityQueue<DmFirmHardDue, QueueKey> HardDue = new();
        internal readonly Dictionary<string, HashSet<string>> Dependents = new(StringComparer.Ordinal);
    }

    private Queues _queues;

    internal void RebuildQueues()
    {
        var queues = new Queues();
        foreach (var forecast in Forecasts.Values) Index(queues, forecast);
        foreach (var due in Pending.Values) queues.HardDue.Enqueue(due, DueKey(due));
        _queues = queues;
    }

    private Queues Indexes()
    {
        if (_queues == null || _queues.Forecast.Count > Forecasts.Count * 2L + 64 ||
            _queues.HardDue.Count > Pending.Count * 2L + 64) RebuildQueues();
        return _queues;
    }

    private static QueueKey DueKey(DmFirmHardDue due) => new(due.At, due.Account, due.Id, due.Version);
    private static QueueKey RiskKey(DmFirmRiskForecast forecast) =>
        new(forecast.RecheckAt, forecast.Account, "", forecast.Version);

    private static void Index(Queues q, DmFirmRiskForecast forecast)
    {
        if (!q.Dependents.TryGetValue(forecast.Dependency, out var accounts))
            q.Dependents.Add(forecast.Dependency, accounts = new(StringComparer.Ordinal));
        accounts.Add(AccountKey(forecast.Account));
        q.Forecast.Enqueue(forecast, RiskKey(forecast));
    }

    internal DmFirmRiskForecast SetForecast(DmFirmRiskForecast evidence)
    {
        var queues = Indexes();
        string key = AccountKey(evidence.Account);
        var prior = Forecasts.GetValueOrDefault(key);
        if (prior != null && evidence.CheckedAt.CompareTo(prior.CheckedAt) < 0)
            throw new InvalidOperationException("Enterprise liquidity evidence moved backward");
        var next = evidence with { Version = prior?.Version ?? 1 };
        if (next == prior) return prior;
        if (prior != null) next = next with { Version = checked(prior.Version + 1) };
        if (!Valid(next, int.MaxValue)) throw new ArgumentException("Invalid enterprise liquidity forecast", nameof(evidence));
        if (prior != null && prior.Dependency != next.Dependency && queues.Dependents.TryGetValue(prior.Dependency, out var old))
        {
            old.Remove(key);
            if (old.Count == 0) queues.Dependents.Remove(prior.Dependency);
        }
        Forecasts[key] = next;
        Index(queues, next);
        return next;
    }

    internal void InvalidateDependency(string dependency, string curveVersion, DmFirmRiskPoint at)
    {
        if (!Indexes().Dependents.TryGetValue(dependency, out var accounts)) return;
        foreach (string key in accounts.OrderBy(key => key, StringComparer.Ordinal).ToArray())
        {
            var prior = Forecasts[key];
            if (at.CompareTo(prior.CheckedAt) < 0) throw new InvalidOperationException("Late enterprise liquidity shock");
            SetForecast(prior with { CurveVersion = curveVersion, RecheckAt = at, RunwayMonth = null, Risk = DmUnitRisk.Missing });
        }
    }

    internal DmFirmHardDue QueueDue(string id, DmFirmRiskAccount account, DmFirmRiskPoint at, decimal amount, string source)
    {
        var queues = Indexes();
        var prior = Pending.GetValueOrDefault(id);
        var next = new DmFirmHardDue(id, account, at, prior?.Version ?? 1, amount, source);
        if (!Valid(next)) throw new ArgumentException("Invalid enterprise hard due", nameof(id));
        if (Receipts.TryGetValue(id, out var receipt))
        {
            if (receipt.Due != (next with { Version = receipt.Due.Version }))
                throw new InvalidOperationException("Conflicting enterprise hard due replay");
            return receipt.Due;
        }
        if (next == prior) return prior;
        if (prior != null)
        {
            if (prior.Account != account || prior.Source != source)
                throw new InvalidOperationException("Conflicting enterprise hard due owner");
            next = next with { Version = checked(prior.Version + 1) };
        }
        Pending[id] = next;
        queues.HardDue.Enqueue(next, DueKey(next));
        return next;
    }

    internal bool ClearDue(DmFirmHardDue due) => due != null &&
        ReferenceEquals(Pending.GetValueOrDefault(due.Id), due) && Pending.Remove(due.Id);

    private DmFirmHardDue FirstDue(Queues queues)
    {
        while (queues.HardDue.TryPeek(out var item, out _))
        {
            if (ReferenceEquals(Pending.GetValueOrDefault(item.Id), item)) return item;
            queues.HardDue.Dequeue();
        }
        return null;
    }

    private DmFirmRiskForecast FirstForecast(Queues queues)
    {
        while (queues.Forecast.TryPeek(out var item, out _))
        {
            if (ReferenceEquals(Forecasts.GetValueOrDefault(AccountKey(item.Account)), item)) return item;
            queues.Forecast.Dequeue();
        }
        return null;
    }

    // Settle the legacy obligation once, using the source balance before and after its own cash posting.
    internal DmFirmHardReceipt ResolveDue(DmFirmHardDue due, DmFirmRiskPoint at, DmFirmCashEvidence cash, Func<decimal> settle,
        string earlierOwnedSource = null, bool independentCompanyOrder = false, string laterPhaseSource = null)
    {
        if (Receipts.TryGetValue(due.Id, out var old))
        {
            if (old.Due != due) throw new InvalidOperationException("Conflicting enterprise hard due receipt");
            return old;
        }
        var queues = Indexes();
        var first = FirstDue(queues);
        // Separate company wallets settle in the established finance traversal order.
        bool independent = independentCompanyOrder && first != null && first.At == at && first.Source == due.Source &&
            first.Account.CompanyId != due.Account.CompanyId && ReferenceEquals(Pending.GetValueOrDefault(due.Id), due);
        bool legacyPriority = earlierOwnedSource != null && first?.Source == earlierOwnedSource && first.At == at &&
            first.Account == due.Account && ReferenceEquals(Pending.GetValueOrDefault(due.Id), due);
        bool phasePriority = laterPhaseSource != null && first?.Source == laterPhaseSource && first.At == at &&
            ReferenceEquals(Pending.GetValueOrDefault(due.Id), due);
        if ((!ReferenceEquals(first, due) && !legacyPriority && !independent && !phasePriority) || due.At != at || !Valid(cash))
            throw new InvalidOperationException("Enterprise hard due is missing, out of order, or lacks cash evidence");
        decimal unpaid = settle();
        if (unpaid < 0 || unpaid > due.Amount) throw new InvalidOperationException("Invalid enterprise hard due result");
        var receipt = new DmFirmHardReceipt(due, cash, unpaid, at);
        Pending.Remove(due.Id);
        Receipts.Add(due.Id, receipt);
        return receipt;
    }

    internal void CheckForecastsThrough(DmFirmRiskPoint at, Func<DmFirmRiskForecast, DmFirmRiskForecast> check)
    {
        var queues = Indexes();
        while (FirstForecast(queues) is { } next && next.RecheckAt.CompareTo(at) <= 0)
        {
            var reviewed = check(next);
            if (reviewed == null || reviewed.Account != next.Account || reviewed.RecheckAt.CompareTo(at) <= 0)
                throw new InvalidOperationException("Enterprise liquidity check did not cover its wake-up point");
            SetForecast(reviewed);
            queues = Indexes();
        }
    }

    internal void EnsureDueCoverage(DmFirmRiskPoint at)
    {
        if (FirstDue(Indexes()) is { } due && due.At.CompareTo(at) <= 0)
            throw new InvalidOperationException($"Unresolved enterprise hard due {due.Id} at {at}");
    }
}
