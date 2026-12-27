using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    private Action U04Channels(VBoxContainer page, SoftwareProject plan, Action refresh, bool choosePlatform)
    {
        if (plan.ProductLine == null) return () => { };
        int platform = plan.Platform;
        if (choosePlatform) SoftwareLocalizedPick(page, Loc.Tr("r2.u04.store"), Enumerable.Range(0, SoftwarePlatforms.Length).Select(SoftwarePlatformName).ToArray(),
            platform, index => { platform = index; refresh(); });
        var choices = Enum.GetValues<SoftwareChannelChoice>();
        string[] labels = { Loc.Tr("world_economy.division.automatic"), U04Text("boxed"), U04Text("store"), U04Text("direct") };
        var channel = plan.ProductLine.ChannelChoice;
        SoftwareLocalizedPick(page, U04Text("channel"), labels, (int)channel, index => { channel = choices[index]; refresh(); });
        var info = BusinessLabel(page, "", "");
        var apply = BusinessButton(page, Loc.Tr("set.apply"), () => { TrySetSoftwareChannels(plan, choosePlatform ? platform : plan.Platform, channel); refresh(); });
        return () => {
            if (!choosePlatform) platform = plan.Platform;
            string block = SoftwareChannelBlock(plan, channel, platform);
            var routes = plan.ProductLine.Targets.SelectMany(target => PreviewSoftwareChannels(plan, target, HomeRegion, SoftwareYear, SoftwarePlayerOwner, channel, platform)
                .Select(row => $"{U04SystemName(target)} · {row.ExternalVendor ?? row.Recipient} · {U04Text("share")} {row.Share:P0} · {Loc.Tr("fix.f08.cost")} ¥{row.LaunchCost:N0}\n{U04Text("rates")} {row.Rate:P1} / {row.RenewalRate:P1} · +{row.Term} {Loc.Tr("ui.month_unit")}"));
            info.Text = block.Length > 0 ? block : string.Join("\n", routes);
            apply.TooltipText = info.Text;
            apply.Disabled = block.Length > 0 || (platform == plan.Platform && channel == plan.ProductLine.ChannelChoice);
        };
    }

    private Action U04Hosting(VBoxContainer page, SoftwareProject plan, Action refresh)
    {
        if (plan.ProductLine == null) return () => { };
        var mode = plan.F09Hosting;
        SoftwareLocalizedPick(page, Loc.Tr("desk.nav_server"), new[] { Loc.Tr("world_economy.division.automatic"), U04Text("local"), U04Text("hosted") },
            (int)mode, i => { mode = (SoftwareHostingModel)i; refresh(); });
        var info = BusinessLabel(page, "", "");
        var apply = BusinessButton(page, Loc.Tr("set.apply"), () => { TrySetF09Hosting(plan, mode); refresh(); });
        return () => {
            var quote = PreviewF09Hosting(plan, mode, 1000);
            info.Text = quote.CanApply ? $"{quote.ReferenceUsers:N0} · {U04Text("hosting")} ¥{quote.Service.HostingCost:N0} · {U04Text("support")} ¥{quote.Service.SupportCost:N0} · SLA {quote.Service.ActualAvailability:P2}" : quote.DisabledReason;
            apply.Disabled = !quote.CanApply || plan.F09Hosting == mode;
            apply.TooltipText = info.Text;
        };
    }

    private Func<string> U04Partners(VBoxContainer page, SoftwareProject plan, Action refresh, out Action reload)
    {
        string selected = plan.SoftwareLaunchPartner;
        SoftwareDealTerms[] offers = [];
        var picker = SoftwareLocalizedPick(page, Loc.Tr("ui.company_name"), [], -1, i => { selected = offers[i].Partner; refresh(); });
        reload = () => {
            offers = PreviewSoftwareDeals(plan).ToArray();
            picker.GetParent<Control>().Visible = offers.Length > 0;
            picker.Clear();
            foreach (var offer in offers) picker.AddItem(offer.PartnerName);
            int index = Array.FindIndex(offers, o => o.Partner == selected);
            if (index < 0 && offers.Length > 0) index = 0;
            selected = index < 0 ? null : offers[index].Partner;
            if (index >= 0) picker.Select(index);
        };
        return () => selected;
    }
}
