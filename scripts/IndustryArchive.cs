using System;
using System.Collections.Generic;
using System.Linq;

public partial class IndustryCampaignData
{
    public IndustryArchiveData Archive { get; set; } = new();
}

public sealed class IndustryArchiveData
{
    public Dictionary<string, IndustryArchiveGame> Games { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<int, IndustryArchiveDevice> Devices { get; set; } = new();
    public Dictionary<string, IndustryArchiveEvent> Events { get; set; } = new(StringComparer.Ordinal);
    public string FirstHitGame { get; set; }
}

public sealed record IndustryArchiveStep(string Key, double After, double Basis = 0, bool Total = false, string Argument = null);
public sealed record IndustryArchiveReceipt(int Month, int Units, int Refunds, double Gross, double Net, double? Paid,
    IndustryArchiveStep[] Steps);
public sealed record IndustryArchiveGame(string Name, int Month, GameGenre Genre, Platform Platform, int? Score,
    IndustryArchiveReceipt Receipt = null);
public sealed record IndustryArchiveDevice(string Name, IndustryHardwareBlueprint Design, int Month, int Units,
    int Players, int Copies, int NeutralOrders, int PriceEffect, int SdkEffect, int FatigueEffect, int Orders,
    double Gross, double Software, double Cost, double Bom, double? Retail, double? Watts, double? Yield,
    Dictionary<string, double> DieAreas, IndustryArchiveFunnel Funnel = null);
public sealed record IndustryArchiveFunnel(double Alpha, double Beta, double Tie, double WriteDown);
public sealed record IndustryArchiveEvent(IndustryMilestone Entry, Dictionary<string, double> Facts, int? DeviceId = null);

public partial class GameManager
{
    internal void RecordIndustryArchiveRelease(GameProject project)
    {
        if (!HasIndustryCampaign || project == null || !GameDevManager.IsMarketEdition(project)) return;
        Industry.Archive.Games.TryAdd(project.DesktopId, ArchiveGame(project));
        // Ordinary launches book before RecordIndustryRelease. Platform-delayed launches arrive through BookSalesMonth.
        if (project.OriginalReleaseMonth == GameMonth && project.Market?.Receipts is [var first] && first.Age == 0 && first.Month == GameMonth)
            RecordIndustryArchiveSettlement(project, first);
    }

    private static IndustryArchiveGame ArchiveGame(GameProject p) =>
        new(p.Name, p.OriginalReleaseMonth, p.Genre, p.Platform, p.PublishedReviewScore);

    internal void LinkIndustryArchiveFirstHit(GameProject project)
    {
        if (!HasIndustryCampaign || project == null) return;
        RecordIndustryArchiveRelease(project);
        Industry.Archive.FirstHitGame ??= project.DesktopId;
    }

    internal void RecordIndustryArchiveSettlement(GameProject p, GameSalesReceipt receipt)
    {
        if (!HasIndustryCampaign || p?.Market == null || receipt?.Age != 0 || !GameDevManager.IsMarketEdition(p)) return;
        var game = Industry.Archive.Games.GetValueOrDefault(p.DesktopId) ?? ArchiveGame(p);
        if (game.Receipt != null) return;
        var cash = p.Market.Posted;
        double? paid = cash == null ? null : cash.CashReceived - cash.OpeningPaid;
        double? pending = cash == null ? null : ExtensionPendingTotal(p.PlatformCatalogId) - cash.OpeningPending;
        bool holiday = Crisis.HolidayProject == p.DesktopId && Crisis.HolidayReport && Crisis.HolidayReleased == receipt.Month;
        double holidaySpend = holiday && Crisis.HolidaySpend > 0 ? -_res.AnnualCashHistory().SelectMany(y => y.Lines)
            .Where(l => l.Reason is "industry.report.holiday_work" or "industry.report.holiday_loss").Sum(l => l.Amount) : 0;
        Industry.Archive.Games[p.DesktopId] = game with { Receipt = ArchiveReceipt(p.Market, receipt, paid, pending,
            holiday ? Crisis.HolidayBonus : 0, holidaySpend) };
    }

    // Every endpoint belongs to the first booked receipt. Historic views never quote today's market or run mod hooks.
    internal static IndustryArchiveReceipt ArchiveReceipt(GameSalesAccount account, GameSalesReceipt r, double? paid = null, double? pending = null, double? holidayBonus = null, double holidaySpend = 0)
    {
        var steps = new List<IndustryArchiveStep>();
        double balance = 0;
        void To(string key, double value, double basis = 0, bool total = false, string arg = null)
        {
            if (total || steps.Count == 0 || value != balance) steps.Add(new(key, value, basis, total, arg));
            balance = value;
        }
        void Multiply(string key, double factor, string arg = null) => To(key, balance * factor, balance, arg: arg);
        if (r.Audit is { } a)
        {
            double window = r.Share * a.UnitPrice;
            double audience = 0;
            foreach (var f in account.Factors)
            {
                if (f.Key == "petition") {
                    audience = Math.Truncate(Math.Clamp(audience, 0, 1_500_000_000));
                    To("demand_limit", audience * window);
                }
                audience = f.Key switch { "base" => f.Value, "fans" => audience + f.Value, _ => audience * f.Value };
                To("factor", audience * window, f.Key is "base" or "fans" ? 0 : balance, arg: f.Key);
            }
            To(account.Factors.Count == 0 ? "historic_demand" : "demand_limit", account.Demand * window);
            Multiply("reputation", r.Reputation);
            Multiply("season", r.Season);
            Multiply("competition", r.Competition);
            Multiply("editions", r.Editions);
            Multiply("generation", r.Generation);
            Multiply("promotion", r.Promotion);
            Multiply("market_change", a.MarketChange);
            Multiply("social_reach", r.SocialReach);
            foreach (var factor in a.IndustryFactors ?? []) {
                string origin = factor.Key == "culture_market" && a.CultureMarket is { } culture
                    ? string.Join(", ", culture.Sources.Select(source => source.Title)) : null;
                Multiply(factor.Key, factor.Value, origin);
            }
            Multiply("mod_demand", a.MonthlyModifier);
            To("orders", r.Gross, balance);
            if (r.Trade is { } trade) {
                double afterRefunds = trade.Lines.Sum(l => l.Paid * l.Price);
                To("refunds", afterRefunds, r.Gross);
                To("store", afterRefunds - trade.Lines.Sum(l => l.ChannelFee), balance);
                To("settlement", a.QuotedNet, balance);
            } else {
                To("refunds", r.Units * a.UnitPrice, r.Gross);
                To("store", balance * (a.StorefrontShare ?? a.StoreShare), balance);
                To("publisher_promotion", r.Units * a.UnitPrice * a.StoreShare, balance);
                To("settlement", a.QuotedNet);
                To("media", Math.Max(0, a.QuotedNet - a.PhysicalCopyCost));
            }
        }
        else {
            To("older_gross", r.Gross);
            if (r.Refunds > 0) To("refunds", r.Gross * r.Units / ((double)r.Units + r.Refunds), r.Gross);
        }
        if (holidayBonus is double bonus && bonus != 0) To("holiday", balance + bonus, balance);
        To(r.Audit != null && holidayBonus.HasValue ? "publisher" : "older_terms", r.Net, balance);
        To("archive.net", r.Net, total: true);
        if (paid.HasValue) {
            if (pending.HasValue) To("pending", balance - pending.Value);
            To("precision", paid.Value);
            To("paid", paid.Value, total: true);
            if (holidaySpend > 0) {
                To("holiday_work", paid.Value - .70 * holidaySpend, holidaySpend);
                To("holiday_loss", paid.Value - holidaySpend, holidaySpend);
                To("funded_total", balance, total: true);
            }
        }
        return new(r.Month, r.Units, r.Refunds, r.Gross, r.Net, paid, steps.ToArray());
    }

    internal void RecordIndustryArchiveHardware(IndustryHardwareProduct p, IndustryHardwareQuote quote,
        IReadOnlyDictionary<string, double> dieAreas = null)
    {
        if (!HasIndustryCampaign || p?.FirstSale == null || Industry.Archive.Devices.ContainsKey(p.Id)) return;
        dieAreas ??= HardwareEngineeringPhysics.Layout(p.Blueprint).Modules.ToDictionary(m => m.Id, m => m.Area, StringComparer.Ordinal);
        Industry.Archive.Devices.Add(p.Id, ArchiveDevice(p, quote, dieAreas));
    }

    private static IndustryArchiveDevice ArchiveDevice(IndustryHardwareProduct p, IndustryHardwareQuote q = null,
        IReadOnlyDictionary<string, double> areas = null)
    {
        var s = p.FirstSale;
        return new(p.Name, p.Blueprint with { }, s.Month, s.Units, s.Players, s.PaidCopies, s.NeutralOrders,
            s.PriceEffect, s.SdkEffect, s.FatigueEffect, s.Orders, s.HardwareGross, s.SoftwareNet, s.ProductionCost,
            p.FirstShipmentBom, q?.Retail, q?.Watts, q?.Yield, areas == null ? null : new(areas, StringComparer.Ordinal),
            new(s.Alpha, s.Beta, s.Tie, s.WriteDown));
    }

    internal static bool IsArchiveMilestone(string id) => id.StartsWith("rival:ceo/", StringComparison.Ordinal) || id is "campus.garage" or "first-hit" or "y2k-rollover" or "y2k-gold" or "y2k-distress" or "frontier:legend" or "frontier:title" ||
        id.StartsWith("genre:", StringComparison.Ordinal) || id.StartsWith("hw.first.", StringComparison.Ordinal) ||
        id.StartsWith("technology:", StringComparison.Ordinal) || id.StartsWith("technology-order:", StringComparison.Ordinal) ||
        id.StartsWith("commerce.proof.", StringComparison.Ordinal) || id.StartsWith("rival:lead/", StringComparison.Ordinal) ||
        id.StartsWith("rival:review/", StringComparison.Ordinal) || id.StartsWith("rival:remedy/", StringComparison.Ordinal) ||
        id.StartsWith("frontier:recovery:", StringComparison.Ordinal) || id.StartsWith("frontier:shipped:", StringComparison.Ordinal);

    internal void RecordIndustryArchiveMilestone(IndustryMilestone entry)
    {
        if (!HasIndustryCampaign) return;
        // The shipment milestone follows posting and lineage recording. Its blueprint and receipt survive even if the quote is unavailable.
        if (entry.Id.StartsWith("hw.ship/", StringComparison.Ordinal) && int.TryParse(entry.Id.AsSpan(8), out int shippedId) &&
            !Industry.Archive.Devices.ContainsKey(shippedId) && Industry.Hardware.Products.Find(p => p.Id == shippedId) is { FirstSale: { } sale } product && sale.Month == entry.Month)
            RecordIndustryArchiveHardware(product, null);
        if (!IsArchiveMilestone(entry.Id) || Industry.Archive.Events.ContainsKey(entry.Id)) return;
        var facts = new Dictionary<string, double>(StringComparer.Ordinal);
        int? deviceId = null;
        if (entry.Id.StartsWith("hw.first.", StringComparison.Ordinal)) {
            int nameIndex = entry.Id == "hw.first.design" ? 0 : 1;
            if (entry.Names.Length > nameIndex) deviceId = Industry.Hardware.Products.Find(p => p.Name == entry.Names[nameIndex])?.Id;
        }
        if (entry.Id.StartsWith("commerce.proof.", StringComparison.Ordinal)) {
            var trial = Industry.Commerce.Trials.GetValueOrDefault(entry.Id[15..]);
            if (trial == null || trial.Pioneer != IndustryCommerceModel.Player || Industry.Milestones.Any(m => m.Id != entry.Id &&
                m.Id.StartsWith("commerce.proof.", StringComparison.Ordinal) && Industry.Commerce.Trials.GetValueOrDefault(m.Id[15..])?.Pioneer == IndustryCommerceModel.Player)) return;
            facts["penetration"] = trial.Penetration;
            facts["customers"] = trial.Customers;
            facts["income"] = trial.LastIncome;
            facts["cost"] = trial.LastCost;
        }
        if (entry.Id.StartsWith("technology-order:", StringComparison.Ordinal) && IndustryTech.RouteStartedMonth >= 0)
            entry = entry with { Month = IndustryTech.RouteStartedMonth };
        if (entry.Id.StartsWith("technology:", StringComparison.Ordinal) && IndustryTech.Decisions.Find(d => d.ProposalId == entry.Id[11..]) is { } decision)
            entry = entry with { Month = decision.CompletedMonth };
        if (entry.Id == "y2k-rollover") { facts["claims"] = Crisis.ClaimsDue; facts["trustLost"] = Crisis.TrustLost; }
        if (entry.Id.StartsWith("rival:", StringComparison.Ordinal)) { facts["share"] = IndustryRivalPlayerShare; facts["commission"] = MarketRivals.Commission; }
        if (entry.Id.StartsWith("frontier:recovery:", StringComparison.Ordinal)) { facts["pledged"] = Frontiers.PledgedReceipts; facts["recoveries"] = Frontiers.Restructurings; }
        if (entry.Id == "frontier:title") {
            facts["trust"] = _devMgr.PlayerTrust;
            var sectors = Frontiers.SectorReceipts;
            facts["publishing"] = Math.Max(sectors.GetValueOrDefault("publishing"), _devMgr.ReleasedGameSources().Sum(p => (double)p.Revenue));
            facts["licensing"] = Math.Max(sectors.GetValueOrDefault("licensing"), _res.EngineIncome);
            facts["hardware"] = sectors.GetValueOrDefault("hardware");
        }
        Industry.Archive.Events.Add(entry.Id, new(entry with { Names = (string[])entry.Names.Clone() }, facts, deviceId));
    }
}
