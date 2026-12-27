using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using Godot;

// Consecutive player installations have consecutive serials within one product. Each voucher
// in a shipment is individually addressable without saving thousands of identical JSON rows.
public sealed record IndustryBundleShipment(int Month, long FirstPlayer, int Count);
public sealed class IndustryLaunchBundle
{
    public string Benefit { get; set; }
    public string Name { get; set; }
    public int Months { get; set; }
    public int Stock { get; set; }
    public List<IndustryBundleShipment> Shipments { get; set; } = new();
    [JsonIgnore] public int Redeemed => Shipments.Sum(row => row.Count);
    [JsonIgnore] public int Remaining => Stock - Redeemed;
}

public partial class GameManager
{
    private const string BundleMembership = "subscription";
    private IEnumerable<GameProject> BundleTitles(IndustryHardwareProduct product) => _devMgr.Projects.Concat(_devMgr.CompletedProjects)
        .Where(g => RunsOn(g.PlatformTarget, product) && (g.PostRelease == PostReleaseType.None || g.PostRelease is PostReleaseType.Port or PostReleaseType.Remaster))
        .DistinctBy(g => g.PlatformCatalogId);

    internal bool BindLaunchBundle(IndustryHardwareProduct product, string benefit, int months, int copies)
    {
        if (!Hardware.Products.Contains(product) || !product.Blueprint.LaunchBundle || product.Bundle != null || product.Retired ||
            !IndustryHardwareDesign.IsPlatform(product.Blueprint.Form) || IndustryCommercialEdition(product.Blueprint) ||
            months is < 1 or > 3 || copies < 1 || product.FirstSale is { } first && GameMonth >= first.Month + months) return false;
        var name = benefit == BundleMembership ? (CommerceOperating(BundleMembership) ? BundleMembership : null) :
            BundleTitles(product).FirstOrDefault(g => g.PlatformCatalogId == benefit)?.Name;
        if (name == null) return false;
        product.Bundle = new() { Benefit = benefit, Name = name, Months = months, Stock = copies };
        return true;
    }

    private int BundleClaims(IndustryHardwareProduct p, IndustryHardwareSale s, bool membership)
    {
        var b = p.Bundle;
        if (b == null || (b.Benefit == BundleMembership) != membership || s.Month != GameMonth || s.Units <= 0 ||
            s.Month - (p.FirstSale?.Month ?? s.Month) >= b.Months || b.Shipments.Any(row => row.Month == s.Month) ||
            (!membership && !BundleTitles(p).Any(g => g.PlatformCatalogId == b.Benefit && g.IsReleased && g.OriginalReleaseMonth <= s.Month &&
                (g.PlatformTarget.ProductId == p.Id || ActualTargetLaunch(g.PlatformTarget) <= s.Month)))) return 0;
        return Math.Min(b.Remaining, (int)Math.Floor(s.Units * (1 - .55 * s.Alpha)));
    }

    private void FulfillBundle(IndustryHardwareProduct p, int claims)
    {
        if (claims <= 0) return;
        var s = p.LastSale;
        // Only the shipments with a verified player benefit deter arbitrage.
        long firstPlayer = p.PlayerUnits - s.Players + 1;
        int full = (int)Math.Floor(s.Units * (1 - .55 * s.Alpha));
        int previous = s.Players;
        s.Alpha *= 1 - .45 * claims / full;
        s.Players = Math.Max(claims,(int)Math.Floor(s.Units * (1 - s.Alpha)));
        p.PlayerUnits += s.Players - previous;
        // A membership settles after the hardware cashbook. The legacy attach rate then spans the larger player cohort.
        if (p.Bundle.Benefit == BundleMembership) {
            s.Tie *= previous / (double)s.Players;
            if (Kernel.Devices.TryGetValue(p.Id, out var installed) && installed.Month == s.Month)
                installed.Ship(KernelRules, s.Players - previous, 0);
        }
        p.Bundle.Shipments.Add(new(GameMonth, firstPlayer, claims));
    }

    private int BundleMemberships(int capacity, bool fulfill)
    {
        int total = 0;
        foreach (var p in Hardware.Products) {
            if (total >= capacity) break;
            int claims = Math.Min(capacity - total, BundleClaims(p, p.LastSale, true));
            if (fulfill) FulfillBundle(p, claims);
            total += claims;
        }
        return total;
    }

    private double PriorGiftMembers(int month) => Hardware.Products.Where(p => p.Bundle?.Benefit == BundleMembership)
        .Sum(p => (double)(p.Bundle.Shipments.FirstOrDefault(s => s.Month == month)?.Count ?? 0));

    private static bool ValidLaunchBundle(IndustryHardwareProduct p, int month)
    {
        if (p.Bundle is not { } b) return true;
        if (!p.Blueprint.LaunchBundle || b.Months is < 1 or > 3 || b.Stock < 1 || string.IsNullOrWhiteSpace(b.Name) ||
            b.Benefit != BundleMembership && !Guid.TryParseExact(b.Benefit, "N", out _) || b.Shipments == null || b.Shipments.Count > b.Months) return false;
        long last = 0, total = 0;
        int previous = -1;
        foreach (var row in b.Shipments) {
            if (row == null || p.FirstSale == null || row.Month <= previous || row.Month > month || row.Month < p.FirstSale.Month ||
                row.Month - p.FirstSale.Month >= b.Months || row.Count < 1 || row.FirstPlayer <= last ||
                row.FirstPlayer - 1 > p.PlayerUnits - row.Count) return false;
            last = row.FirstPlayer - 1 + row.Count; total += row.Count; previous = row.Month;
        }
        return total <= b.Stock;
    }

    private void DrawLaunchBundle(Container card, IndustryHardwareProduct p)
    {
        if (!p.Blueprint.LaunchBundle || IndustryCommercialEdition(p.Blueprint) || !IndustryHardwareDesign.IsPlatform(p.Blueprint.Form)) return;
        string Membership() => CommerceText("subscription");
        if (p.Bundle is { } plan) {
            string months = p.FirstSale is { } first ? $"{TargetDate(first.Month)}–{TargetDate(first.Month + plan.Months - 1)}" : TargetText("pending");
            string benefit = plan.Benefit == BundleMembership ? Membership() : plan.Name;
            card.AddChild(WorkspaceUi.Text(TargetText("bundle.stock", benefit, months, plan.Months, plan.Redeemed, plan.Stock, plan.Remaining)));
            if (plan.Redeemed == 0) return;
            var voucher = new SpinBox { MinValue = 1, MaxValue = plan.Redeemed, Step = 1, Value = plan.Redeemed };
            var detail = WorkspaceUi.Text("");
            void Inspect(int number) {
                int offset = number - 1;
                foreach (var row in plan.Shipments) {
                    if (offset < row.Count) { detail.Text = TargetText("bundle.voucher", p.Id, number, TargetDate(row.Month), p.Name, row.FirstPlayer + offset, benefit); return; }
                    offset -= row.Count;
                }
            }
            voucher.ValueChanged += v => Inspect((int)v);
            card.AddChild(voucher); card.AddChild(detail); Inspect(plan.Redeemed);
            return;
        }
        if (p.Retired || p.FirstSale is { } launch && GameMonth >= launch.Month + 3) return;
        var choices = BundleTitles(p).Select(g => (Id: g.PlatformCatalogId, g.Name)).ToList();
        if (CommerceOperating(BundleMembership)) choices.Add((BundleMembership, Membership()));
        card.AddChild(WorkspaceUi.Text(TargetText("bundle.setup")));
        if (choices.Count == 0) return;
        var pick = new OptionButton();
        foreach (var choice in choices) pick.AddItem(choice.Name);
        var duration = new SpinBox { MinValue = 1, MaxValue = 3, Step = 1, Value = 3 };
        var stock = new SpinBox { MinValue = 1, MaxValue = int.MaxValue, Step = 1, Value = 100 };
        var row = WorkspaceUi.Actions(); card.AddChild(row); row.AddChild(pick); row.AddChild(duration); row.AddChild(stock);
        row.AddChild(WorkspaceUi.ActionButton(HardwareText("bundle"), () => {
            if (BindLaunchBundle(p, choices[pick.Selected].Id, (int)duration.Value, (int)stock.Value)) ShowIndustryDesk("hardware");
        }));
    }
}
