#if DEBUG
using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    internal void CheckDesktopFormatContracts()
    {
        static void Near(double observed, double expected, string context, double tolerance = 1e-7)
        {
            if (Math.Abs(observed - expected) > tolerance || !double.IsFinite(observed))
                throw new InvalidOperationException($"Format standard {context}: {observed} / {expected}");
        }
        var disc = new IndustryHardwareBlueprint { Form = IndustryDevice.Home, Medium = IndustryMedium.Disc, Price = 250 };
        var cartridge = disc with { Medium = IndustryMedium.Cartridge };
        var baseDisc = HardwareQuote(disc, 1, false);
        var baseCart = HardwareQuote(cartridge, 1, false);
        var publishers = _competitor.OperatingStudios.Where(s => !ControlsCorporateStudio(s)).Select(s => (Studio: s, Games: s.Releases.ToArray())).ToArray();
        if (publishers.Length < 2) throw new InvalidOperationException("Need two independent publishers");
        var war = new IndustryFrontierStandard { Medium = "disc", Sponsor = publishers[1].Studio.Name, Opened = GameMonth, Deadline = GameMonth + 12 };
        var partner = publishers[0].Studio;
        var neutral = publishers[1].Studio;
        war.Partners.Add(partner.Name, 1);
        war.Deals.Add(partner.Name, "grant");
        try {
            foreach (var p in publishers) p.Studio.Releases.Clear();
            foreach (var studio in new[] { partner, neutral })
                studio.Releases.Add(new AIStudio.AIGameRelease { Name = "Format test", ReleaseMonth = GameMonth, Score = 50, Sales = 1 });
            double Catalog(double supporter, double other) => Math.Log(1 + .5 * supporter + .5 * other) / 2;
            Near(ThirdPartyCatalog(), Catalog(1, 1), "undecided market baseline");
            Crisis.Standards.Add(war);
            Near(ThirdPartyCatalog(), Catalog(CrisisRules.WaveringCatalog, CrisisRules.WaveringCatalog), "publisher wait");
            war.Result = "lost";
            Near(ThirdPartyCatalog(), Catalog(CrisisRules.LosingCatalog, 1), "losing publisher only");
            war.Result = "won";
            Near(ThirdPartyCatalog(), Catalog(1, 1), "catalog after victory");
            var winner = HardwareQuote(disc, 1, false);
            double scale = IndustryFormatBomFactor(disc);
            if (scale >= 1) throw new InvalidOperationException("Winner has no scale saving");
            Near(winner.Wafer.WaferCost, baseDisc.Wafer.WaferCost * scale, "wafer invoice");
            Near(winner.Extras, baseDisc.Extras * scale, "assembly parts");
            Near(winner.FabInvoice, baseDisc.FabInvoice * scale, "fab unit cost");
            Near(winner.FoundryInvoice, baseDisc.FoundryInvoice * scale, "vendor unit cost");
            Near(winner.Nre, baseDisc.Nre, "original mask contract");
            Near(HardwareQuote(cartridge, 1, false).FoundryInvoice, baseCart.FoundryInvoice, "unrelated format");
            var model = new IndustryHardwareProduct { Blueprint = disc, Name = "Format test", StockTarget = 1 };
            double opening = _res.Money;
            IndustryHardwareFactory.Build(Hardware, model, new IndustryHardwareSale {Month = GameMonth}, [1,1],
                eff => HardwareQuote(disc, eff, false), () => _res.Money, cost => HardwareSpend(cost, "production",model.Name));
            Near(opening - _res.Money, winner.FoundryInvoice, "actual prepaid wafer", .05);
            Near(model.InTransit.Single().Cost, winner.FoundryInvoice, "prepaid lot");
            GD.Print($"FORMAT INDUSTRY PASS wafer={baseDisc.Wafer.WaferCost:F2}->{winner.Wafer.WaferCost:F2} parts={baseDisc.Extras:F2}->{winner.Extras:F2} vendor={baseDisc.FoundryInvoice:F2}->{winner.FoundryInvoice:F2}");
        } finally {
            Crisis.Standards.Remove(war);
            foreach (var p in publishers) { p.Studio.Releases.Clear(); p.Studio.Releases.AddRange(p.Games); }
        }
    }
}
#endif
