using System;
using System.Text;
using System.Text.Json;

public partial class GameManager
{
    private const string CareerCheatsSaveKey = "careerCheatsUsed";
    private bool _commandMutationRunning;
    private bool _commandCareerLoading;
    private bool _careerRestoreIncomplete;

    internal bool CareerCheatsUsed { get; private set; }
    internal bool CommandAchievementsBlocked => CareerCheatsUsed || _commandMutationRunning ||
        _commandCareerLoading || _careerRestoreIncomplete;
    internal int CommandLoadGeneration { get; private set; }

#if DEBUG
    internal Action CommandQaBeforeLoadCommit { get; set; }
#endif

    internal string CommandMutationBlockCode()
    {
        if (IsIronmanCareer) return "policy_ironman";
        if (GlobalSettings.MultiplayerCareerSaves || StudioMultiplayer.Instance?.State != null)
            return "policy_multiplayer";
        if (_commandCareerLoading || _careerRestoreIncomplete || _commandMutationRunning || _closingMonth || _presentingIndustryMonthClose || KernelPhase.HasValue ||
            _savingGame || _careerQuitting || _careerDeleteInProgress || ModDecisionReadOnly)
            return "policy_busy";
        if (!_careerInitialized || !HasStudioClock) return "policy_no_career";
        return null;
    }

    // Suppress awards even if a setter invokes an achievement hook synchronously. The
    // permanent flag changes only when the handler reports an actual committed change.
    internal T RunCommandMutation<T>(Func<T> run, Func<T, bool> committed)
    {
        _commandMutationRunning = true;
        try
        {
            T result = run();
            if (committed(result)) CareerCheatsUsed = true;
            return result;
        }
        finally { _commandMutationRunning = false; }
    }

    private void AppendCareerCheats(StringBuilder save)
    {
        if (CareerCheatsUsed) save.Append('"').Append(CareerCheatsSaveKey).Append("\":true,");
    }

    private static bool ReadCareerCheats(JsonElement root) =>
        root.TryGetProperty(CareerCheatsSaveKey, out var value) && value.GetBoolean();
}
