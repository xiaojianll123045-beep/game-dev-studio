using System;
using System.Linq;

public sealed record CatalogueContent(string ProjectId, PostReleaseType Kind);

public partial class GameProject
{
    public CatalogueContent[] IncludedContent { get; set; }

    internal string AnnualEditionContents() => AnnualEditionContents(BaseProject, IncludedContent);

    internal static string AnnualEditionContents(GameProject source, CatalogueContent[] items) =>
        Loc.TrF("industry.catalogue.contents", GameTitles.DisplayName(source), string.Join(", ",
            items.GroupBy(item => item.Kind).Select(group => $"{GameManager.ProjectKind(group.Key)} ×{group.Count()}")));
}

public partial class GameDevManager
{
    internal CatalogueContent[] DeliveredContent(GameProject source) => Projects
        .Where(p => p.BaseProject == source && p.IsReleased && IsLightweightFollowup(p))
        .Select(p => new CatalogueContent(p.DesktopId, p.PostRelease)).ToArray();

    internal string AnnualEditionRestriction(GameProject source)
    {
        if (!UsesFullProduction(source)) return "development.post.original_only";
        if (Projects.Concat(CompletedProjects).Any(p => p.PostRelease == PostReleaseType.GameOfTheYear && p.BaseProject == source))
            return "industry.catalogue.exists";
        return DeliveredContent(source).Length == 0 ? "industry.catalogue.need_content" : null;
    }

    internal static float AnnualEditionPrice(GameProject source) => Math.Clamp(MathF.Round(source.SuggestedPrice > 0
        ? source.SuggestedPrice : ProductPricing.GameRecommendation(source.Scale)), ProductPricing.Min, ProductPricing.Max);

    internal GameProject CreateAnnualEdition(GameProject source, float price) => ProductPricing.Valid(price)
        ? CreateFollowup(source, PostReleaseType.GameOfTheYear, PostReleaseStrategy.Balanced, false, price) : null;
}
