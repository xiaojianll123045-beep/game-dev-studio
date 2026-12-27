using System.Text;
using System.Text.Json;
using Difficulty = GlobalSettings.Difficulty;

public partial class GameManager
{
    private Difficulty _openingDifficulty = Difficulty.Normal;

    private static void AppendCareerDifficulty(StringBuilder save)
    {
        save.Append($",\"AiLevel\":{(int)GlobalSettings.GameDifficulty}");
        if (GlobalSettings.AiDecisionDifficulty != GlobalSettings.GameDifficulty)
            save.Append($",\"AiDecisionLevel\":{(int)GlobalSettings.AiDecisionDifficulty}");
    }

    private static void RestoreCareerDifficulty(JsonElement meta) => GlobalSettings.CareerDifficultyState.Restore(meta);

    // difficulty/设计.md §7: after the clock advances, before any monthly AI decision.
    internal void ApplyCareerDifficultyAtMonthStart()
    {
        var previous = GlobalSettings.AiDecisionDifficulty;
        GlobalSettings.CareerDifficultyState.Apply();
        var current = GlobalSettings.AiDecisionDifficulty;
        if (previous == current) return;

        const string title = "opening.difficulty.report_title";
        const string body = "opening.difficulty.month_changed";
        EnqueueStudioEvent(new(null, null, DeskTeal, [], $"ai-difficulty:{GameMonth}", null) {
            Notice = new(title, body, SubjectKey: AiDifficultyRules.DisplayKey(current),
                SpeakerKey: AiDifficultyRules.DisplayKey(previous)),
            ReportType = "ai-difficulty", FactMonth = GameMonth
        });
    }
}
