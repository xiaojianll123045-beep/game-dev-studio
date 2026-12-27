using System;
using System.Linq;
using System.Collections.Generic;
using Godot;

public sealed record DistributionStandingBid(string Region, string Category, string Item, int Initial, int Limit, bool Enabled = true, FixF13DealerPlan HardwarePlan = FixF13DealerPlan.Standard);
public sealed record RegionalPublisherDeal(string Name, double Fee)
{
    public int EndsBefore { get; init; }
    public int? B01SignedMonth { get; init; }
    public double Reach { get; init; } = 1;
    public int SettlementMonths { get; init; }
    public bool LegacyWithoutPenalty { get; init; }
}
public sealed record DistributionExclusiveRenewal(int Months, int Advance, bool Enabled);

internal static class IndustryDistributionTerms
{
    internal static readonly int[] ExclusiveMonths = [3, 6, 12, 24];
    internal static bool ValidExclusiveMonths(int months) => ExclusiveMonths.Contains(months);
    internal static double ExclusivePriceFactor(int months)
    {
        var settings = ProjectReleaseRules.Settings;
        return settings.ExclusiveFixedCostWeight + (1 - settings.ExclusiveFixedCostWeight) * months / settings.ExclusiveReferenceMonths;
    }
}

public partial class GameManager
{
    private void DrawRegionalPublisherDeal(Container card, EmpireRegion region, Action<bool> apply)
    {
        var candidates = MarketRivals.Firms.Where(IndependentRival).OrderBy(firm => firm.Name, StringComparer.Ordinal).ToArray();
        if (candidates.Length == 0) return;
        card.AddChild(WorkspaceUi.Text(DistributionText("publisher"), 13));
        var choice = new OptionButton { Name = "RegionalPublisher" };
        StyleBusinessPicker(choice);
        choice.AddItem(Loc.Tr("devmenu.auto"));
        foreach (var firm in candidates) choice.AddItem(firm.Name);
        var active = SelectedRegionalPublisher(region);
        choice.Select(1 + Array.FindIndex(candidates, firm => firm.Name == active?.Name));
        var fee = new SpinBox { Name = "RegionalPublisherFee", MinValue = 0,
            MaxValue = ProjectReleaseRules.Settings.DistributorMaximumFee * 100, Step = .1, Suffix = "%" };
        StyleBusinessNumber(fee);
        var note = WorkspaceUi.Text("", 13);
        FixF17RegionalQuote CurrentQuote() => PreviewRegionalPublisher(region.Id,
            choice.Selected > 0 ? candidates[choice.Selected - 1].Name : null, fee.Value / 100);
        FixF17RegionalQuote shown = null;
        var confirm = WorkspaceUi.ActionButton(Loc.Tr("ui.confirm"), () => apply(SignRegionalPublisher(shown)));
        void ShowQuote()
        {
            shown = CurrentQuote();
            confirm.Disabled = shown.DisabledReason != null;
            var summary = shown.Publisher == null ? null : CommerceText("fee", (Math.Ceiling(shown.MinimumFee * 1000) / 10).ToString("0.#"));
            var exit = shown.ExitFee == 0 ? null : Loc.TrF("fix.f17.exit_fee", shown.ExitFee);
            note.Text = string.Join(" · ", new[] { summary, exit, shown.DisabledReason }.Where(text => !string.IsNullOrEmpty(text)));
            note.Visible = note.Text.Length > 0;
        }
        void Quote()
        {
            fee.Visible = choice.Selected > 0;
            if (fee.Visible)
            {
                var firm = candidates[choice.Selected - 1];
                double minimum = RegionalPublisherMinimum(region, firm);
                double ask = firm.Name == active?.Name ? active.Fee : minimum + ProjectReleaseRules.Settings.DistributorCounterofferSpread;
                fee.Value = Math.Ceiling(ask * 1000) / 10;
            }
            ShowQuote();
        }
        choice.ItemSelected += _ => Quote();
        fee.ValueChanged += _ => ShowQuote();
        card.AddChild(choice);
        card.AddChild(note);
        card.AddChild(fee);
        card.AddChild(confirm);
        Quote();
    }

    private double DistributionProtectionQuote(string region, double ratio) => Channels.PreviewProtection(region,
        (device, _) => Hardware.Products.Find(p => p.Id == device) is { } current
            ? HardwareQuote(current.Blueprint, HardwareEfficiency(current.Blueprint), current.CrossArchitecture).Retail * ratio : 0);

    private bool SetStandingBid(string region, string category, string item, int initial, int maximum, bool enabled, FixF13DealerPlan? plan = null)
    {
        if (initial < 1 || maximum < initial || maximum > 1_000_000) return false;
        var previous = Channels.StandingBids.Find(bid => bid.Region == region && bid.Category == category);
        Channels.StandingBids.RemoveAll(bid => bid.Region == region && bid.Category == category);
        Channels.StandingBids.Add(new(region, category, item, initial, maximum, enabled, plan ?? previous?.HardwarePlan ?? FixF13DealerPlan.Standard));
        return true;
    }

    private void RenewRegionalBids()
    {
        int deadline = IndustryDistributionState.Deadline(GameMonth);
        if (GameMonth != deadline - 1) return;
        var listings = ChannelItems().Where(item => item.Device?.Retired != true).ToDictionary(item => item.Id);
        foreach (var rule in Channels.StandingBids.Where(bid => bid.Enabled).OrderBy(b => b.Region, StringComparer.Ordinal).ThenBy(b => b.Category, StringComparer.Ordinal))
        {
            if (!listings.TryGetValue(rule.Item, out var item) || item.Category != rule.Category) continue;
            var region = OpeningRegionalRules.Regions.First(r => r.Id == rule.Region);
            var rival = DistributionOpponent(region, rule.Category);
            Channels.Place(new(rule.Region, rule.Category, rule.Item, deadline, rule.Initial, rival.Offer, rival.Name, HardwarePlan: rule.HardwarePlan),
                cost => _res.Money >= cost);
        }
    }

    private void FollowRegionalOffers()
    {
        foreach (var rule in Channels.StandingBids.Where(bid => bid.Enabled))
        {
            var bid = Channels.Bids.FirstOrDefault(b => b.Region == rule.Region && b.Category == rule.Category && b.Item == rule.Item);
            if (bid == null || bid.RivalBid < bid.Budget || bid.RivalBid >= rule.Limit) continue;
            Channels.Raise(GameMonth, bid.Region, bid.Category, bid.RivalBid + 1, _res.Money);
        }
    }

    private RegionalPublisherDeal SelectedRegionalPublisher(EmpireRegion region) =>
        Channels.RegionalPublishers.GetValueOrDefault(region.Id) is { } active &&
        (active.EndsBefore == 0 || GameMonth < active.EndsBefore) && F17IndependentCompany(active.Name) ? active : null;

    private AIStudio ActiveRegionalPublisher(EmpireRegion region) =>
        (SelectedRegionalPublisher(region)?.Name ?? DistributionOpponent(region, "PC").Name) is { } name ? RivalStudio(name) : null;

    private double RegionalPublisherMinimum(EmpireRegion region, IndustryRivalFirm firm) =>
        Math.Clamp(.15 + .08 * region.Pc + .12 * firm.MarketShare, .15, .30);

    private static string DistributionRenewalKey(AIStudio studio, AIStudio.AIGameRelease game) => game.WorkSerial > 0
        ? $"{studio.Name.Length}/{studio.Name}/{game.WorkSerial}" : StudioTitleKey(studio.Name, game);

    private void RenewExclusiveDistributionDeals()
    {
        if (IndustryRivalAccessOrder) return;
        foreach (var (studio, game) in SignedStudioLibrary().ToArray())
        {
            if (game.Distribution is not { Exclusive: true, Model.ProductId: > 0 } deal || deal.Until < GameMonth || deal.Until > GameMonth + 1 ||
                !Channels.ExclusiveRenewals.TryGetValue(DistributionRenewalKey(studio, game), out var renewal) || !renewal.Enabled) continue;
            RenewDistributionTitle(studio, StudioTitleKey(studio.Name, game), renewal.Months);
        }
    }
}
