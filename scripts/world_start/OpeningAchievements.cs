public partial class GameManager
{
    // Historical saves and careers without a cash override keep their previous eligibility.
    public bool OpeningAchievementsAllowed { get; private set; } = true;
}
