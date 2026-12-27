using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

internal sealed partial class ExchangeModel
{
    private sealed record Snapshot(int Version, ExchangeState State);
    private static readonly JsonSerializerOptions Json = MakeJson();
    private static JsonSerializerOptions MakeJson()
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(type =>
        {
            if (type.Kind == JsonTypeInfoKind.Object && type.Type.Assembly == typeof(ExchangeModel).Assembly)
                foreach (var property in type.Properties) property.IsRequired = type.Type != typeof(ExchangeState) || property.Name != "offers";
        });
        return new() { IncludeFields = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, TypeInfoResolver = resolver };
    }
    internal string Save() => JsonSerializer.Serialize(new Snapshot(3, S), Json);
    private ExchangeModel(IExchangeWallet wallet, ExchangeState state) {
        Wallet = wallet;
        S = state;
        IndexListingDates();
    }
    internal static ExchangeModel Load(string json, IExchangeWallet wallet, int day, StudioCalendar calendar = default)
    {
        if (string.IsNullOrEmpty(json)) return new ExchangeModel(wallet, day, IndustryReplay.For("exchange").Next()) { Calendar = calendar };
        var state = Parse(json);
        if (state.Day != day) throw new JsonException("Exchange day differs from business day");
        return new ExchangeModel(wallet, state) { Calendar = calendar };
    }
    internal static void Validate(string json) { if (!string.IsNullOrEmpty(json)) Parse(json); }
    private static ExchangeState Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("version", out var version) || !version.TryGetInt32(out var v)) throw new JsonException("Missing exchange version");
        if (v == 1) json = UpgradeCloseHistory(json);
        if (v is 1 or 2)
        {
            // Keep the old prices, weights and consumed depth for the remainder of this day.
            var root = JsonNode.Parse(json).AsObject();
            if (root["state"] is not JsonObject state || state["bars"] is not JsonArray bars || bars.Count != Stocks.Length)
                throw new JsonException("Invalid legacy book");
            state["legacyBook"] = true;
            foreach (var item in bars)
            {
                if (item is not JsonObject bar) throw new JsonException("Invalid legacy quote");
                bar["executions"] = new JsonObject();
            }
            root["version"] = 3;
            json = root.ToJsonString();
        }
        var snapshot = JsonSerializer.Deserialize<Snapshot>(json, Json);
        if (snapshot?.Version != 3 || snapshot.State == null) throw new JsonException("Unknown exchange snapshot");
        if (snapshot.State.Offers != null && snapshot.State.Offer is {} legacy) {
            snapshot.State.Offers.Add(legacy);
            snapshot.State.Offer = null;
        }
        var model = new ExchangeModel(null, snapshot.State);
        model.CheckState();
        return model.S;
    }
    // Close-only preview builds retained full OHLCV for the latest bar only. Preserve
    // that print and the old day's consumed depth. A fresh hourly book opens next day.
    private static string UpgradeCloseHistory(string json)
    {
        var root = JsonNode.Parse(json) as JsonObject;
        if (root?["state"] is not JsonObject state || state["bars"] is not JsonArray bars || bars.Count != Stocks.Length) throw new JsonException("Invalid v1 market");
        foreach (var item in bars)
        {
            if (item is not JsonObject bar || bar["history"] is not JsonArray old || old.Count > 30 || old.Any(v => v is not JsonValue j || !j.TryGetValue<int>(out int close) || close is < 1 or > MaxPrice)) throw new JsonException("Invalid v1 history");
            var tape = new JsonArray();
            if (bar["date"]?.GetValue<int>() > 0)
            {
                if (old.Count == 0 || old[^1].GetValue<int>() != bar["close"]?.GetValue<int>()) throw new JsonException("Invalid v1 close");
                var row = new JsonArray();
                foreach (var key in new[] { "date", "open", "high", "low", "close", "volume" }) row.Add(bar[key]?.DeepClone());
                tape.Add(row);
            }
            bar["history"] = tape;
        }
        state["legacyDailyDepth"] = true; root["version"] = 2;
        return root.ToJsonString();
    }
    private static void Require(bool ok, string section)
    {
        if (!ok) throw new JsonException("Invalid exchange " + section);
    }
    private static bool Cash(long value) => value is >= 0 and <= 1_000_000_000_000;
    private static bool Lots(int qty, int maximum) => qty >= 0 && qty <= maximum && qty % Lot == 0;
    private void CheckState()
    {
        Require(Day is >= 1 and <= 365250 && S.NextId is > 0 and < long.MaxValue && S.StudioBps is >= -100 and <= 100, "calendar or order sequence");
        Require(S.Bars?.Length == Stocks.Length && S.Orders?.Count <= Limits.BaselineOpenOrders*Limits.MaximumMultiplier && S.Log?.Count <= 512 && S.Stakes?.Count <= Targets.Length && S.Shorts?.Count <= 32 && S.Long?.Count <= 48 && S.Spot != null, "collections");
        Require(Cash(S.MarginCash) && S.Principal is >= 0 and <= 500000 && Cash(S.InterestUnits) && Cash(S.ShortDebt) && Cash(S.Dividends) && Math.Abs((decimal)S.Realized) <= 1_000_000_000_000 && S.CallDay >= 0 && S.CallDay <= Day, "account balances");
        Require(!S.LegacyDailyDepth || S.LegacyBook, "legacy depth mode");
        for (int i = 0; i < S.Bars.Length; i++)
        {
            var b = S.Bars[i];
            Require(b != null && b.Close is >= 1 and <= MaxPrice && b.Date >= 0 && b.Date <= Day && b.History != null && b.History.Count <= MaxHistory, "quote");
            Require(!Open || !Tradable(i) || b.Date == Day, "stale live quote");
            if (b.Date > 0) Require(b.Lower >= 1 && b.Upper <= MaxPrice && b.Lower <= b.Low && b.Low <= Math.Min(b.Open, b.Close) && b.High >= Math.Max(b.Open, b.Close) && b.High <= b.Upper && b.Previous is >= 1 and <= MaxPrice && b.History.LastOrDefault() == b.Print() && b.Volume is >= 6500 and <= 2_500_000, "bar");
            int previousDay = 0;
            foreach (var c in b.History)
            {
                Require(c.Day > previousDay && c.Day <= b.Date && Weekday(c.Day) && c.Low >= 1 && c.High <= MaxPrice && c.Low <= Math.Min(c.Open, c.Close) && Math.Max(c.Open, c.Close) <= c.High && c.Volume is >= 6500 and <= 2_500_000, "OHLCV tape");
                previousDay = c.Day;
            }
            Require(b.Executions != null && b.Executions.Count <= b.History.Count * 7, "execution tape");
            if (b.Executions.Count > 0)
            {
                var dates = b.History.Select(c => c.Day).ToHashSet();
                foreach (var (slot, f) in b.Executions)
                {
                    Require(slot >= 0 && slot % 8 < 7 && dates.Contains(slot / 8) && f != null && f.Shares > 0 && Lots(f.Shares, 4 * (2_500_000 / 6500) * Lot)
                        && f.Low >= 1 && f.High <= MaxPrice && f.Low <= f.High
                        && (f.Auction == 0 || slot % 8 == 0 && f.Auction >= f.Low && f.Auction <= f.High)
                        && (f.Last == 0 ? f.Auction > 0 : f.Last >= f.Low && f.Last <= f.High), "execution print");
                }
            }
            if (!S.LegacyBook && Open && Tradable(i))
            {
                int printed = b.Executions.GetValueOrDefault(Day * 8 + LastHour - FirstHour)?.Shares ?? 0;
                Require(printed == (long)b.AsksUsed + b.BidsUsed, "closing fills vs consumed depth");
            }
            int Capacity(bool asks) => Book(i, asks, fullDepth: true).Sum(l => l.Shares);
            Require(Lots(b.AsksUsed, Capacity(true)) && Lots(b.BidsUsed, Capacity(false)) && b.Dividend >= 0 && b.Dividend <= b.Previous / 10, "depth");
        }
        foreach (var holdings in new[] { S.Spot, S.Long }) foreach (var (id, h) in holdings)
            {
                Require(ValidId(id) && Stocks[id].FirstDay <= Day && Day < ExitDay(id) && h != null && h.Shares > 0 && Lots(h.Shares, holdings == S.Long ? 50_000 : Limits.BaselinePositionShares*Limits.MaximumMultiplier) && Lots(h.Today, h.Shares) && Cash(h.Cost), "position");
            }
        long prior = 0;
        foreach (var o in S.Orders)
        {
            Require(o != null && ValidId(o.Issuer) && Stocks[o.Issuer].FirstDay <= Day && Day < ExitDay(o.Issuer) && o.Id > prior && o.Id < S.NextId && Lots(o.Qty,Limits.BaselineOrderShares*Limits.MaximumMultiplier) && o.Qty >= Lot && o.Remaining > 0 && Lots(o.Remaining, o.Qty) && o.Limit is >= 1 and <= MaxPrice, "order");
            int filled = o.Qty - o.Remaining;
            Require(o.FilledGross >= Gross(filled, o.Buy ? 1 : o.Limit) && o.FilledGross <= Gross(filled, o.Buy ? o.Limit : MaxPrice) && o.Escrow == (o.Buy ? Reserve(o.Remaining, o.Limit, o.FilledGross) : 0), "order reserve");
            prior = o.Id;
        }
        foreach (var group in S.Orders.GroupBy(o => o.Issuer))
        {
            var h = S.Spot.GetValueOrDefault(group.Key);
            Require(group.Where(o => !o.Buy).Sum(o => o.Remaining) <= (h?.Shares ?? 0) - (h?.Today ?? 0) && group.Where(o => o.Buy).Sum(o => (long)o.Remaining) + (h?.Shares ?? 0) <= (long)Limits.BaselinePositionShares*Limits.MaximumMultiplier, "share reserve");
        }
        // Current lendable supply can shrink after a loan was opened. The liability survives.
        foreach (var (id, loan) in S.Shorts) Require(ValidId(id) && Stocks[id].FirstDay <= Day && Day < ExitDay(id) && loan != null && loan.Shares > 0 && Lots(loan.Shares, MaxBorrowPool) && Cash(loan.Collateral), "stock loan");
        foreach (var (id, h) in S.Stakes) Require((uint)id < Targets.Length && h != null && h.Percent is >= 0 and <= 100 && h.Eligible >= 0 && h.Eligible <= h.Percent && h.Policy is >= 0 and <= 2 && h.NextPolicy is >= 0 and <= 2 && (h.Percent >= 51 || h.Policy + h.NextPolicy == 0) && Cash(h.Reserve) && Cash(h.Paid) && h.Growth is >= 0 and <= 3500 && h.Reports?.Count <= 6 && h.Reports.All(r => r != null && r.Day > 0 && r.Day < Day), "private holding");
        Require(S.Offers != null && S.Offers.Count <= Targets.Length && S.Offers.All(o=>o != null) &&
            S.Offers.Select(o=>o.Target).Distinct().Count()==S.Offers.Count,"private offers");
        foreach (var o1 in S.Offers)
        {
            Require((uint)o1.Target < Targets.Length && o1.From == Stake(o1.Target).Percent && o1.To is >= 0 and <= 100 && o1.To != o1.From && o1.Value > 0 && Cash(o1.Value) && o1.Quoted > 0 && o1.Quoted <= Day && o1.Review - o1.Quoted is 3 or 5 && o1.Expires == o1.Review + 7 && o1.Expires >= Day, "private offer");
            long amount = o1.To < o1.From ? o1.Value * (o1.From - o1.To) * 88 / 10000 : -Up(o1.Value * (o1.To - o1.From), 100) - (o1.From < 51 && o1.To >= 51 ? Up(o1.Value * 51 * 16, 10000) : 0);
            Require(amount == o1.Delta, "private locked price");
        }
        Require(S.Log.All(t => t.Zh is { Length: <= 512 } && t.En is { Length: <= 512 }), "journal");
    }
}
