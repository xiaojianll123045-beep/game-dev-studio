using System;
using System.Text.Json;
using Difficulty = GlobalSettings.Difficulty;

internal enum AiAllianceMode { None, AcceptOnly, InitiateOnce, CoordinateMultiple, AgainstLeader }
internal enum AiAntitrustMode { None, AcceptRemedy, SubmitEvidence, Report, JointReport }

internal sealed record AiDifficultyProfile(
    int? PressureReactionDelayMonths,
    int? ShareDropThresholdPercentagePoints,
    int ConsecutiveShareDropMonths,
    bool CanAnticipateShareDrop,
    bool ReactsToPressureNotice,
    int? LicenseRefusalSwitchDelayMonths,
    int ConcurrentBetDirections,
    double DecisionMistakeRate,
    double PressureUseFraction,
    int PressurePointCap,
    AiAllianceMode Alliance,
    AiAntitrustMode Antitrust,
    int ProjectWindowLeadMonths,
    int MinimumProjectWindowAgeMonths)
{
    // Null delay means no counteraction. L5 has zero delay at the pressure notice, before it takes effect.
    internal bool CanCounter => PressureReactionDelayMonths.HasValue;
    internal bool CanAlly => Alliance != AiAllianceMode.None;
    internal bool CanReport => Antitrust is AiAntitrustMode.Report or AiAntitrustMode.JointReport;
}

internal static class AiDifficultyRules
{
    // numeric/数值稿.md §8 (behaviors), §2.1 (annual pressure points per target).
    private static readonly AiDifficultyProfile[] Profiles = [
        new(null, null, 0, false, false, null, 1, .40, 0, 10, AiAllianceMode.None,               AiAntitrustMode.None,            0, 24),
        new(3,       8, 3, false, false,    6, 1, .20, .5, 25, AiAllianceMode.AcceptOnly,         AiAntitrustMode.AcceptRemedy,    0, 0),
        new(1,       3, 0, false, false,    3, 1, .08, 1, 50, AiAllianceMode.InitiateOnce,       AiAntitrustMode.SubmitEvidence,  0, 0),
        new(0,       1, 0, true,  false,    1, 2, .02, 1, 75, AiAllianceMode.CoordinateMultiple, AiAntitrustMode.Report,          6, 0),
        new(0,    null, 0, true,  true,     0, 3,   0, 1,100, AiAllianceMode.AgainstLeader,      AiAntitrustMode.JointReport,    12, 0)
    ];

    internal static Difficulty Normalize(Difficulty level) => Enum.IsDefined(level) ? level : Difficulty.Normal;
    internal static AiDifficultyProfile For(Difficulty level) => Profiles[(int)Normalize(level) - 1];

    internal static string DisplayKey(Difficulty level) => Normalize(level) switch
    {
        Difficulty.Challenging => "opening.difficulty.Hard",
        Difficulty.Hard => "opening.difficulty.Nightmare",
        var tier => "opening.difficulty." + tier
    };
}

// Selected stores the requested level. Active is the last level applied to a monthly AI decision.
// They can differ in a mid-month save and are both restored before the next month's decisions.
internal sealed class CareerAiDifficulty
{
    internal Difficulty Selected { get; set; } = Difficulty.Normal;
    internal Difficulty Active { get; private set; } = Difficulty.Normal;

    internal void Initialize(Difficulty level) => Selected = Active = AiDifficultyRules.Normalize(level);
    internal void Apply() => Active = Selected;

    internal void Restore(JsonElement meta)
    {
        if (meta.ValueKind == JsonValueKind.Object && meta.TryGetProperty("ironman", out var ironman) &&
            ReadInt(ironman, "on") == 1)
        {
            Initialize(Difficulty.Hard);
            return;
        }

        Initialize((Difficulty)(ReadInt(meta, "AiLevel") ?? (int)Difficulty.Normal));
        var previous = (Difficulty)(ReadInt(meta, "AiDecisionLevel") ?? (int)Selected);
        Active = Enum.IsDefined(previous) ? previous : Selected;
    }

    private static int? ReadInt(JsonElement json, string key) =>
        json.ValueKind == JsonValueKind.Object && json.TryGetProperty(key, out var value) &&
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) ? number : null;
}
