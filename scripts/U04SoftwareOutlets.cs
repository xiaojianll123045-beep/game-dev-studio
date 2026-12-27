using System;
using System.Linq;
using System.Collections.Generic;
using Godot;

public partial class GameManager
{
    private Action U04Outlets(VBoxContainer page, SoftwareRelease release)
    {
        Action refresh = () => { };
        string region = HomeRegion;
        var regions = RegionalMarket.Regions.ToArray();
        var line = release.ProductLine;
        SoftwareLocalizedPick(page, Loc.Tr("economy_finance.region"), regions.Select(DistributionRegionName).ToArray(), Array.IndexOf(regions, region), i => { region = regions[i]; refresh(); });
        var ledger = BusinessLabel(page, "", "");
        var compliance = BusinessButton(page, Loc.Tr("ui.confirm"), () => { TryStartSoftwareCompliance(release, region); refresh(); });
        int amount = FixF08SoftwareTerms.Balance.ShelfMinimumBid;
        string bidText = Loc.Tr("multiplayer.shared.bid");
        var price = SoftwareNumber(page, bidText, bidText, amount, FixF08SoftwareTerms.Balance.ShelfMaximumBid, amount, i => { amount = i; refresh(); });
        var bidQuote = BusinessLabel(page, "", "");
        var bid = BusinessButton(page, bidText, () => { TryBidSoftwareShelf(release, region, amount); refresh(); });
        var cancel = BusinessButton(page, Loc.Tr("ui.cancel"), () => { TryCancelSoftwareShelfBid(release, region); refresh(); });
        var hosted = BusinessButton(page, U04Text("direct"), () => { TrySetSoftwareHostedOutlet(release, line.DisableHostedOutlet); refresh(); });
        return refresh = () => {
            var account = line.Regions.GetValueOrDefault(region);
            ledger.Text = account == null ? "" : string.Join("\n", account.Systems.SelectMany(s => s.Account.LastChannelPostings.Select(row =>
                $"{U04SystemName(s.System)} · {row.ExternalVendor ?? row.Recipient} · ¥{row.Gross:N0} − ¥{row.ChannelFee:N0} − ¥{row.PublisherFee:N0} → {U04Month(row.DueMonth)} · {row.Units:N0} · ¥{row.DeliveryCost:N0}")));
            if (line.DistributionContract is { } deal) ledger.Text += $"\n{deal.Terms.PartnerName} · {deal.QualifiedUsers:N0}/{deal.Terms.RequiredUsers:N0} {(deal.Closed ? "✓" : "")}";
            compliance.Visible = release.Plan.Genre == (int)SoftwareCategory.BusinessManagement;
            if (compliance.Visible)
            {
                var quote = PreviewSoftwareCompliance(release, region);
                compliance.Disabled = !quote.Allowed || quote.Cost <= 0;
                compliance.Text = $"{Loc.Tr("ui.confirm")} · ¥{quote.Cost:N0} · {U04Month(quote.ReadyMonth)} → {U04Month(quote.PaidThroughMonth)}";
                compliance.TooltipText = quote.Block;
                if (!quote.Allowed) ledger.Text += "\n" + quote.Block;
            }
            bool retail = release.Plan.Mode == SoftwareMode.Buyout;
            price.GetParent<Control>().Visible = bid.Visible = cancel.Visible = bidQuote.Visible = retail;
            if (retail)
            {
                var quote = PreviewSoftwareShelfBid(release, region, amount);
                var current = _software.RegionalMarket.ShelfBids.FirstOrDefault(b => b.Title == release.Plan.DesktopId && b.Owner == SoftwarePlayerOwner && b.Region == region && b.Quarter == quote.Quarter);
                bid.Disabled = quote.Block.Length > 0;
                cancel.Disabled = current == null;
                bidQuote.Text = $"{quote.DealerName} · {U04Month(quote.Quarter)} · ¥{current?.Amount ?? 0:N0} / ¥{quote.LeadingBid:N0} · ×{quote.ReachMultiplier:N2} · +{quote.Term} {Loc.Tr("ui.month_unit")}";
                if (bid.Disabled) bidQuote.Text += "\n" + quote.Block;
                foreach (var award in _software.RegionalMarket.ShelfAwards.Where(a => a.Bid.Title == release.Plan.DesktopId && a.Bid.Owner == SoftwarePlayerOwner && a.Bid.Region == region))
                    bidQuote.Text += $"\n✓ {award.DealerName} · ¥{award.Bid.Amount:N0} · {U04Month(award.Bid.Quarter)} → {U04Month(award.Bid.Quarter + 2)}";
            }
            var outlet = PreviewSoftwareHostedOutlet(release);
            hosted.Text = $"{U04Text("direct")} · {Loc.Tr(line.DisableHostedOutlet ? "mod.disabled" : "mod.enabled")} · {outlet.Capacity:N0} × ¥{outlet.CostPerCopy} · {outlet.MaximumShare:P0}";
            hosted.Disabled = line.DisableHostedOutlet && outlet.Block.Length > 0;
            hosted.TooltipText = outlet.Block;
        };
    }
}
