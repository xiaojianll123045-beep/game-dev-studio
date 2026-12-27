using System.Linq;

public partial class GameManager
{
    private bool B10HasOperatingGameTeam(AIStudio studio)
    {
        if (!studio.IsOperating || GetCompanyFinance(CompetitorCompanyId(studio.Name)).Phase == CompanyFinancePhase.Liquidation ||
            !PopulationPublishesGames(studio.Name) || studio.EmployeeCount <= 0 || studio.ContractWages() <= 0) return false;
        double capacity = RivalGameLabor(studio, 1).Capacity;
        if (capacity <= 0) return false;
        // A staffed project already signed for delivery is competition even when every seat is booked.
        if (_competitor.UpcomingReleases.Any(row => row.studio == studio && row.game.WorkSerial > 0)) return true;
        int lastClose = GameMonth - 1;
        int minimum = FixF23DecisionRules.For(GlobalSettings.AiDecisionDifficulty).MinProductionMonths;
        var concept = new IndustryStudioTitlePlan("", minimum, GameGenre.ACT, GameTheme.Modern, 0, 0,
            null, null, 0, null, -1, null, 0, 0);
        var desktop = B02RivalDesktopBuild(studio, -1);
        int duration = CompetitorAI.B10MinimumTitleDuration(concept, null, CalendarYearAt(lastClose), capacity);
        if (OrdinaryTitleLaunchGate(studio, null, desktop, lastClose, duration, out _) == null) return true;
        return StudioPlatforms(studio, lastClose).Any(platform => {
            int portDuration = CompetitorAI.B10MinimumTitleDuration(concept, platform, CalendarYearAt(lastClose), capacity);
            return OrdinaryTitleLaunchGate(studio, platform, null, lastClose, portDuration, out _) == null;
        });
    }

    private bool B10RegionHasGameAudience(string region, Platform form, int month) =>
        GameDeviceCohorts(region, form, month).Any(cohort => cohort.Units > 0 && cohort.System != null &&
            (cohort.System != BallySystemId || cohort.BallyBasicReady));

    private void B10AdmitIndependentGameStartup()
    {
        int lastClose = GameMonth - 1;
        if (lastClose <= 0 || lastClose % 3 != 0 || Industry.F22LastEquityClose != lastClose ||
            _competitor.OperatingStudios.Any(B10HasOperatingGameTeam)) return;

        // External founders can use the era's public hardware catalog and an existing distribution market.
        // Startup capital comes from the same finite angel window used by existing companies.
        string market = OpeningRegionalRules.Regions.Where(region => PopRules.OpeningDeveloperCount(region.Id, CampaignStartYear) >= PopRules.Founders)
                .FirstOrDefault(region => EconomyDemand(region.Id) > 0 &&
                    (B10RegionHasGameAudience(region.Id, Platform.PC, lastClose) ||
                     B10RegionHasGameAudience(region.Id, Platform.Console, lastClose) ||
                     B10RegionHasGameAudience(region.Id, Platform.Mobile, lastClose)))?.Id;
        if (market == null ||
            F22PoolRemaining(CompanyEquityRound.Angel, lastClose) < PopRules.SeedCash) return;
        if (FundPopulationStartup(EmpireKind.Games, null, null, null, null, PopRules.SeedCash, officeRegion: market) is {} startup)
            RecordF22Startup(CompanyEquityRound.Angel, PopRules.SeedCash, CompetitorCompanyId(startup.Name));
    }
}

public partial class CompetitorAI
{
    internal static int B10MinimumTitleDuration(IndustryStudioTitlePlan title, IndustryStudioPlatform platform,
        int year, double capacity) => OrdinaryTitleDuration(title, platform, capacity,
            OrdinaryTitleWork(title, platform, year), FixF23DecisionRules.Current.QualityWorkShare);
}
