public partial class GameManager
{
    public TechAvailabilityState TechAvailability { get; private set; } = new();

    public bool DeployPlayerLanguage(string id, LanguageDeploymentTerms terms)
    {
        if (HasIndustryCampaign && LanguageResearch.Supplement.FindPublishedLanguage(id) != null)
        {
            var quote = PreviewPlayerLanguageDeployment(id);
            if (terms == null || !quote.Allowed || quote.SupplierRevenue != terms.LicenseFee) return false;
        }
        return TryDeployPlayerLanguage(id);
    }
}
