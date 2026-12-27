#if DEBUG
using Godot;
using System;
using System.Linq;
using System.IO;
using System.Text.Json;
public partial class GameManager
{
    internal void AuditCheckpoint(string slot)
    {
        string before = IndustryWorldHash();
        if (!SaveGame(slot) || !SaveFileIO.Inspect(slot, out _, out bool draft) || draft || IndustryWorldHash() != before)
            throw new Exception("Save/load inspection changed world");
        File.Copy(ProjectSettings.GlobalizePath(slot), Path.Combine(OS.GetEnvironment("APPDATA"), "checkpoint.json"));
        GD.Print("AUDIT SAVED " + before);
    }
    private (AIStudio studio, string region, StudioWallet cash, int releases)[] auditFirms;
    internal void AuditLease()
    {
        var q = EcoOfficeOptions(8).Single(x => x.Area == "IND");
        var money = _res.Money;
        if (!TryOpenEcoOffice(q, out var error) || money - _res.Money != (float)q.Setup) throw new Exception("Office " + error);
        GD.Print($"AUDIT LEASE {q.Seats} {q.Setup} {q.Monthly}");
    }
    internal void AuditTreatment(string mode)
    {
        auditFirms = _competitor.OperatingStudios.Where(s => PopulationCompany(s.Name) is { InRestructuring: false })
            .Select(s => (s, StudioOfficeRegion(s), s.Wallet, s.Releases.Count)).ToArray();
        if (mode is "gap" or "no-gap" && Industry.LastVentureDemand is {} prior)
            Industry.LastVentureDemand = prior with { GameGap = mode == "gap" ? 1 : 0 };
        if (mode == "limited")
            foreach (var title in _competitor.OperatingStudios.SelectMany(s => s.Releases))
                if (title.MarketSales is { FreeToPlay: false, Account: {} a }) a.DistributionCapacity = 0;
    }
    internal void AuditEconomyMonth(int m)
    {
        EcoAssertVendorBook();
        if (Industry.OfficeNetwork?.Offices.TryGetValue("IND", out var lease) == true && lease.Opened < m)
        {
            var bills = Industry.Economy.Published.Applied.Where(v => v.Id.Document == "branch/IND").ToArray();
            GD.Print($"AUDIT RENT {m} {lease.Monthly} bills={bills.Length}");
            if (bills.Length != 1) throw new Exception("Expected one Indian lease");
        }
        var evidence = GameConsumers?.Settlement?.Read(m);
        foreach (var region in RegionalMarket.Regions)
        {
            var firms = auditFirms.Where(s => s.region == region).ToArray();
            GD.Print("AUDIT FIRMS " + JsonSerializer.Serialize(new { m, region, eligible = firms.Length,
                changed = firms.Count(s => s.studio.Wallet != s.cash), projects = firms.Count(s => s.studio.Releases.Count != s.releases),
                delta = firms.Sum(s => s.studio.Wallet.ChangeFrom(s.cash)) }));
            var row = ClosedConsumerDemand(region, m) ?? throw new Exception("Missing regional statement " + region);
            var paid = evidence?.Pools.Where(p => p.Pool.BusinessMonth == m && p.Pool.Region == region)
                .Sum(p => p.OpeningCents - p.AvailableCents - p.HeldCents) ?? 0;
            if (paid != row.SpentCents || row.HouseholdBudgetCents != row.Parts.Sum(p => p.BudgetCents) ||
                row.Parts.Any(p => p.GrossCents - p.ImmediateRefundCents > p.BudgetCents)) throw new Exception("Budget " + region);
            GD.Print("AUDIT REGION " + JsonSerializer.Serialize(new { m, region, paid, row.BudgetCents, row.Opportunities, row.SupplyPull, row.HouseholdBudgetCents, row.Parts }));
        }
        GD.Print("AUDIT ENTRY " + JsonSerializer.Serialize(new { m, orders = Population.VentureOrders,
            births = Population.Active.Where(c => c.Founded == m).Select(c => new { c.Id, c.Funding, kinds = c.Divisions.Select(d => d.Kind) }) }));
        foreach (var (name, months) in Industry.EcoVendorReceipts)
        {
            long due = months.Where(x => x.Month >= m - 3 && x.Month < m).Sum(x => x.Revenue);
            if (EcoVendorQuarterRevenue(name, m - 1) != due) throw new Exception("Vendor quarter mismatch");
        }
    }
}
#endif
