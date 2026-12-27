using Godot;
using System;

public partial class GameProject
{
    internal string CopyProtection { get; set; }
}

public partial class GameManager
{
    private double TargetPricePiracy(GameProject project, double baseline, IndustryMedium hardwareMedium, GameReleasePriceTerms pricing, int month)
    {
        if (pricing.Model == PriceModel.Free || pricing.SalePrice <= 0) return 0;
        string medium = hardwareMedium switch { IndustryMedium.Cartridge => "cartridge", IndustryMedium.Disc => "disc", _ => "pc" };
        string protection = project.CopyProtection ?? Distribution.Protection;
        double unprotected = IndustryCommerceModel.Piracy(medium, "none", 0);
        double protectedRate = IndustryCommerceModel.Piracy(medium, protection, CommerceServiceStrength(protection));
        return WeightedPricePiracy(project, baseline * protectedRate / unprotected, pricing.SalePrice, month);
    }

    private double WeightedPricePiracy(GameProject project, double baseline, double price, int month)
    {
        if (price <= 0) return 0;
        var account = project.Market;
        double reference = account?.BaseReferencePrice is > 0 ? account.BaseReferencePrice : account?.ReferencePrice ?? 0;
        if (reference <= 0) reference = GameDevManager.FairPrice(project, project.ReleaseReviewScore);
        double weighted = 0, audience = 0;
        foreach (var region in OpeningRegionalRules.Regions)
        {
            double platformShare = project.Platform switch
            {
                Platform.PC => region.Pc,
                Platform.Console => region.Console,
                Platform.Mobile => 1 - region.Pc - region.Console,
                _ => 1
            };
            double weight = EmpireState.Tam(region, CalendarYearAt(month)) * Math.Max(0, platformShare);
            weighted += weight * IndustryDistributionMarket.PriceAdjustedPiracy(baseline,
                price * RegionPrice(region.Id) / Math.Max(.01, reference), region.Power);
            audience += weight;
        }
        return audience > 0 ? weighted / audience : baseline;
    }

    private void AddTitleCopyProtection(Container parent, GameProject project)
    {
        if (!HasIndustryCampaign) return;
        parent.AddChild(WorkspaceUi.Text(CommerceText("protection"), 13));
        var choice = new OptionButton { Name = "TitleCopyProtection", TooltipText = CommerceText("protection.rules") };
        StyleBusinessPicker(choice);
        string[] options = [null, "none", "drm", "service"];
        choice.AddItem(CommerceText("protection") + " · " + CommerceText(Distribution.Protection));
        for (int i = 1; i < options.Length; i++)
        {
            choice.AddItem(CommerceText(options[i]));
            choice.SetItemDisabled(i, options[i] != "none" && CommerceCapacity <= 0 && options[i] != project.CopyProtection);
        }
        choice.Select(Math.Max(0, Array.IndexOf(options, project.CopyProtection)));
        choice.ItemSelected += index =>
        {
            if (CanManageReleasePricing(project)) project.CopyProtection = options[index];
        };
        parent.AddChild(choice);
    }
}
