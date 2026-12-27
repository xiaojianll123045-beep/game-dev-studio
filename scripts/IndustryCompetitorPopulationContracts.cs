using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

// Only pre-existing rights can create these rows. New production and stock issues belong to active legal companies.
internal sealed record RegionalTitleOrder(int Due, CompetitorAI.ScheduledRivalGame Order);
internal sealed record RegionalPort(int Due, string Studio, string Work, int Slot, float Royalty);
internal sealed record RegionalStudioSale(string Studio, long Serial, StudioTitleSales Terms);
internal sealed record RegionalEngineBill(string Studio, EngineLicense License);
internal sealed record RegionalSecurity(float Quote, bool Tradable, int Outstanding, Dictionary<string, int> Holders);
public sealed partial class IndustryCompetitorPopulation
{
    public HashSet<string> SignedLegacyWorkIds { get; set; } = new(StringComparer.Ordinal);
    [JsonInclude] internal List<RegionalTitleOrder> SignedTitles { get; set; } = [];
    [JsonInclude] internal Dictionary<string, RegionalStudioSale> StudioSales { get; set; } = new(StringComparer.Ordinal);
    [JsonInclude] internal List<RegionalPort> SignedPorts { get; set; } = [];
    [JsonInclude] internal List<RegionalEngineBill> Subscriptions { get; set; } = [];
    [JsonInclude] internal Dictionary<string, RegionalSecurity> Securities { get; set; } = new(StringComparer.Ordinal);
    [JsonInclude] internal Dictionary<string, double> SecurityEarnings { get; set; } = new(StringComparer.Ordinal);
}
public partial class CompetitorAI
{
    internal void MoveRegionalOrders(AIStudio studio, IndustryCompetitorPopulation p, int month)
    {
        foreach (var item in UpcomingReleases.Where(q => q.studio == studio))
            p.SignedTitles.Add(new(Math.Max(month + item.monthsUntil, item.game.CommandReleaseNotBefore), CaptureScheduledGame(item)));
        RemoveF05ScheduledTitles(owner => owner == studio);
    }
    internal CompetitorLegacyWork DeliverRegionalTitle(CompetitorLegacyReceipt receipt, ScheduledRivalGame order, int month, out float proceeds)
    {
        // The transient signing party carries the original title ID into the standard release and royalty settlement.
        var studio = HistoricalSalesOwner(receipt.Name, receipt.Register.GetProperty("founded").GetInt32(),
            receipt.Register.GetProperty("empCount").GetInt32(), receipt.Works);
        var game = new AIStudio.AIGameRelease
        {
            Name = order.Title,
            Score = order.Score,
            Sales = order.Sales,
            Genre = order.Genre,
            Theme = order.Theme,
            WorkSerial = order.WorkSerial,
            EngineSlot = order.EngineSlot,
            ExternalEngine = order.ExternalEngine, SignedEngineGeneration = order.SignedEngineGeneration, MiddlewareId = order.MiddlewareId,
            RoyaltyRate = order.RoyaltyRate,
            ProductionCost = order.ProductionCost,
            F04Launch = order.F04Launch, B02DesktopBuild = order.B02DesktopBuild, SoftwareImplementations = RestoreSoftwareImplementations(order),
            Distribution = order.Distribution,
            ModuleMask = order.ModuleMask,
            InfluenceCredit = order.Credit
        };
        var shipped = ShipScheduledGame((studio, game, 0), month, legacySigned: true);
        proceeds = 0;
        if (shipped is not { } delivered) return null;
        _gm.SaveRegionalStudioSale(studio, delivered);
        proceeds = studio.Money;
        return GameManager.LegacyWork(studio, delivered);
    }
    internal static AIStudio HistoricalSalesOwner(string name, int founded, int staff, CompetitorLegacyWork[] works) => new() {
        Name = name, FoundedMonth = founded, EmployeeCount = staff, Money = 0, HistoricalSalesBeneficiary = true,
        Releases = works.Select(w => new AIStudio.AIGameRelease { Name = w.Title, Genre = w.Genre,
            Theme = w.Theme, Score = w.Score, Sales = w.Sales, ReleaseMonth = w.Month }).ToList()
    };

    internal CompetitorLegacyWork AdvanceHistoricalStudioSale(AIStudio owner, CompetitorLegacyWork work, int index,
        long serial, StudioTitleSales terms, int month, out bool finished)
    {
        var game = owner.Releases[index];
        game.WorkSerial = serial;
        game.MarketSales = terms;
        game.EngineSlot = terms.EngineSlot;
        game.ExternalEngine = terms.ExternalEngine;
        game.RoyaltyRate = terms.RoyaltyRate;
        game.Distribution = work.Distribution;
        var seller = new StudioGameSeller(_gm, this, owner, game, releaseIndex: index);
        seller.Advance(month);
        finished = _gm.StudioTitleSalesFinished(owner, seller.Game);
        return work with { Sales = seller.Game.Sales, Distribution = seller.Game.Distribution };
    }

    internal void RestoreRegionalHoldings() => RestoreRegionalHoldings(null);
    private void RestoreRegionalHoldings(Dictionary<string, AIStudio> owners)
    {
        if (_gm?.HasIndustryCampaign != true) return;
        foreach (var (issuer, security) in _gm.IndustryPopulationSecurities)
            foreach (var (holder, count) in security.Holders)
                if (count > 0 && (owners == null ? Studios.Find(s => s.Name == holder) : PortfolioOwner(owners, holder)) is { } owner)
                    owner.Portfolio[issuer] = count;
    }
}
public partial class GameManager
{
    internal HashSet<string> LegacyProductionContracts => Population.SignedLegacyWorkIds;
    internal IReadOnlyDictionary<string, RegionalSecurity> IndustryPopulationSecurities => Population.Securities;
    internal static CompetitorLegacyWork LegacyWork(AIStudio studio, AIStudio.AIGameRelease r) => new(
        CompetitorAI.GetRivalWorkId(studio, r), r.Name, r.ReleaseMonth, r.Sales, r.Score, r.Genre, r.Theme, r.Distribution, r.CultureMarketReceipt)
        { OpenWorld = r.MarketSales?.OpenWorld == true };

    internal void SaveRegionalStudioSale(AIStudio owner, AIStudio.AIGameRelease game)
    {
        if (game.MarketSales == null) return;
        Population.StudioSales[CompetitorAI.GetRivalWorkId(owner, game)] = new(owner.Name, game.WorkSerial, game.MarketSales);
    }

    private void RegisterRegionalRights(AIStudio s, bool namedShareholders)
    {
        if (namedShareholders || s.PlayerShares > 0)
            Population.Securities[s.Name] = new(s.SharePrice, s.CanTradeShares, s.SharesOutstanding, new(s.Shareholders, StringComparer.Ordinal));
        if (s.License is { Model: EngineBizModel.Subscription } license) Population.Subscriptions.Add(new(s.Name, license));
        foreach (var r in s.Releases)
            if (r.MarketSales != null) SaveRegionalStudioSale(s, r);
            else if (r.Distribution is { Deferred: > 0, PortMonth: < 0 } d && !OriginalRequiresPortLicense(s, r))
                Population.SignedPorts.Add(new(d.Until + 1, s.Name, CompetitorAI.GetRivalWorkId(s, r), r.EngineSlot, r.RoyaltyRate));
        _competitor.MoveRegionalOrders(s, Population, GameMonth);
    }
    private void AddRegionalEarnings(string issuer, double delta)
    {
        if (Population.Securities.ContainsKey(issuer)) Population.SecurityEarnings[issuer] = Population.SecurityEarnings.GetValueOrDefault(issuer) + delta;
    }
    private void CloseRegionalContracts()
    {
        var p = Population;
        for (int i = p.Subscriptions.Count - 1; i >= 0; i--)
        {
            var row = p.Subscriptions[i]; var license = row.License;
            if (license.EngineSlot >= Engines.Count) { p.Subscriptions.RemoveAt(i); continue; }
            if (license.PaidThrough >= GameMonth || !ModAPI.IsFeatureEnabled(ModAPI.Features.EngineSystem)) continue;
            var ledger = p.Sectors[p.LegacyHistory[row.Studio].Region];
            var engine = Engines[license.EngineSlot];
            if (engine.IsDeprecated && !(GameMonth < engine.SupportEndsMonth) ||
                !EnginePressureAllows(EnginePressureProduct(license.EngineSlot) with { OpenSource = false }, RivalTechCompany(row.Studio)))
            { p.Subscriptions.RemoveAt(i); continue; }
            int seats = p.LegacyHistory[row.Studio].Register.GetProperty("empCount").GetInt32();
            float fee = (float)(license.Fee * (license.PerSeat ? Math.Max(1, seats) : 1) * DipRate(row.Studio));
            if (ledger.Cash < fee) { p.Subscriptions.RemoveAt(i); continue; }
            if (fee > 0)
            {
                ledger.Cash -= fee; AddRegionalEarnings(row.Studio, -fee); _res.EarnEngineRevenue(Engines[license.EngineSlot], fee);
                DipSupply(row.Studio, RivalPlayer, fee, fee, license.Royalty, fee < license.Fee);
            }
            p.Subscriptions[i] = row with { License = license with { PaidThrough = GameMonth } };
        }
        for (int i = p.SignedTitles.Count - 1; i >= 0; i--)
        {
            var row = p.SignedTitles[i]; if (row.Due > GameMonth) continue;
            var order = row.Order; var receipt = p.LegacyHistory[order.Studio];
            var title = _competitor.DeliverRegionalTitle(receipt, order, GameMonth, out float proceeds);
            if (title == null) continue;
            p.LegacyHistory[receipt.Name] = receipt with { Works = [.. receipt.Works, title] };
            p.Sectors[receipt.Region].Cash += proceeds; AddRegionalEarnings(receipt.Name, proceeds);
            p.SignedTitles.RemoveAt(i);
        }
        foreach (var (workId, sale) in p.StudioSales.OrderBy(entry => entry.Key, StringComparer.Ordinal).ToArray())
        {
            var receipt = p.LegacyHistory[sale.Studio];
            int index = Array.FindIndex(receipt.Works, w => w.Id == workId);
            if (index < 0) continue;
            var owner = CompetitorAI.HistoricalSalesOwner(receipt.Name, receipt.Register.GetProperty("founded").GetInt32(),
                receipt.Register.GetProperty("empCount").GetInt32(), receipt.Works);
            receipt.Works[index] = _competitor.AdvanceHistoricalStudioSale(owner, receipt.Works[index], index,
                sale.Serial, sale.Terms, GameMonth, out bool finished);
            double cash = owner.Money + (double)owner.CashRemainder;
            p.Sectors[receipt.Region].Cash += cash;
            AddRegionalEarnings(sale.Studio, cash);
            if (finished) p.StudioSales.Remove(workId);
        }
        for (int i = p.SignedPorts.Count - 1; i >= 0; i--)
        {
            var port = p.SignedPorts[i]; if (port.Due > GameMonth) continue;
            var receipt = p.LegacyHistory[port.Studio]; int index = Array.FindIndex(receipt.Works, w => w.Id == port.Work);
            var work = receipt.Works[index]; var d = work.Distribution;
            if (IsArchivedOriginalWork(port.Studio, port.Work)) { p.SignedPorts.RemoveAt(i); continue; }
            float income = d.Deferred * 20f;
            float fee = port.Slot >= 0 && port.Slot < Engines.Count && port.Royalty > 0 && ModAPI.IsFeatureEnabled(ModAPI.Features.EngineSystem) ? (float)(income * port.Royalty * DipRate(port.Studio)) : 0;
            if (port.Royalty > 0 && ModAPI.IsFeatureEnabled(ModAPI.Features.EngineSystem) &&
                PayAcquiredEngineRoyalty(port.Work, income, port.Royalty, port.Studio))
                fee = (float)(income * port.Royalty * DipRate(port.Studio));
            else if (fee > 0) _res.EarnEngineRevenue(Engines[port.Slot], fee);
            p.Sectors[receipt.Region].Cash += income - fee; AddRegionalEarnings(port.Studio, income - fee);
            receipt.Works[index] = work with { Sales = work.Sales + d.Deferred, Distribution = d with { GenericCopies = d.Deferred, PortMonth = GameMonth, Deferred = 0 } };
            p.SignedPorts.RemoveAt(i);
        }
        if (GameMonth % 3 == 0) SettleRegionalDividends();
    }
    private void SettleRegionalDividends()
    {
        var p = Population;
        var earnings = p.SecurityEarnings.ToArray(); p.SecurityEarnings.Clear();
        foreach (var (issuer, profit) in earnings)
        {
            if (profit <= 0) continue;
            var sec = p.Securities[issuer]; var receipt = p.LegacyHistory[issuer]; var ledger = p.Sectors[receipt.Region];
            if (sec.Outstanding <= 0 || !sec.Tradable) continue;
            double available = Math.Min(ledger.Cash, profit * receipt.Register.GetProperty("divRate").GetDouble());
            double perShare = Math.Floor(Math.Min(sec.Quote - 3d, available / sec.Outstanding) * 100) / 100;
            if (perShare <= 0) continue;
            ledger.Cash -= perShare * sec.Outstanding;
            p.Securities[issuer] = sec with { Quote = (float)(sec.Quote - perShare) };
            foreach (var (holder, count) in sec.Holders)
            {
                float amount = (float)(perShare * count);
                if (holder == StudioShares.Player) _res.EarnMoney(amount, "corporate_dividend", issuer, "cashbook.tx.share_dividend");
                else if (RivalStudio(holder) is { } owner) owner.PostCash(amount, StudioCashKind.Dividend, issuer);
                else CreditRegionalShareholder(holder, amount, dividend: true);
            }
        }
    }
    public float? CompetitorRegionalShareQuote(string issuer) => issuer != null && Population.Securities.TryGetValue(issuer, out var s) && s.Tradable ? s.Quote : null;
    public int CompetitorRegionalPlayerShares(string issuer) => issuer != null && Population.Securities.TryGetValue(issuer, out var s) ? s.Holders.GetValueOrDefault(StudioShares.Player) : 0;
    public bool SellCompetitorRegionalShares(string issuer, int quantity, float quotedPrice) => SellRegionalPosition(issuer, StudioShares.Player, quantity, quotedPrice);
    internal bool SellRegionalPosition(string issuer, string holder, int quantity, float quotedPrice)
    {
        if (!HasIndustryCampaign || string.IsNullOrEmpty(issuer) || !Population.Securities.TryGetValue(issuer, out var s) || !s.Tradable || s.Quote != quotedPrice ||
            quantity <= 0 || quantity > s.Holders.GetValueOrDefault(holder) || holder == StudioShares.Public) return false;
        float net = StudioShares.SaleProceeds(quantity, s.Quote);
        if (!float.IsFinite(net) || net <= 0) return false;
        var owner = holder == StudioShares.Player ? null : RivalStudio(holder);
        if (holder != StudioShares.Player && owner == null) return false;
        float before = owner?.Money ?? _res.Money;
        float after = before + net;
        if (!float.IsFinite(after) || Math.Abs(((double)after - before) - net) > net * .001) return false;
        if (holder == StudioShares.Player) _res.EarnMoney(net, "stock", issuer, "cashbook.tx.share_sale");
        else owner.PostCash(net, StudioCashKind.EquityTrade, issuer);
        int left = s.Holders[holder] - quantity; if (left == 0) s.Holders.Remove(holder); else s.Holders[holder] = left;
        s.Holders[StudioShares.Public] = checked(s.Holders.GetValueOrDefault(StudioShares.Public) + quantity);
        if (owner != null) { if (left == 0) owner.Portfolio.Remove(issuer); else owner.Portfolio[issuer] = left; }
        return true;
    }
}
