using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class AchievementManager
{
    private const string RetiredNameClashId = "easter_name_clash";
    private bool TrackingEnabled => _gm?.OpeningAchievementsAllowed == true && ModAPI.IsFeatureEnabled(ModAPI.Features.AchievementSystem);

    // Source compatibility for retired core-game callbacks. V2.3.1 production
    // systems certify an exact event through TryUnlockV231 after its settlement.
    public void TrackRejectedTask() { }
    public void TrackFiredCEO() { }
    public void OnMoneyChanged(float currentMoney) { }
    public void OnEmployeeChanged(int employeeCount) { }
    public void OnYearChanged(int year) { }
    internal void TrackCrunch(int months) { }
    internal void TrackEngine(int generation) { }
    internal void TrackFans(int total) { }
    internal void TrackAttack() { }
    internal void TrackDelay(int delayCount) { }
    internal void TrackResearch(TechManager tech) { }
    internal void TrackLicense(GameEngine engine, int granted = 0) { }
    internal void TrackDebtIncurred() { }
    internal void TrackDevelopment() { }
    internal void CheckProjects(GameDevManager dev) { }
    internal void TrackFounderNames() { }
    public void CheckNow() { }
    public void MonthlyCheck() { }

    internal bool ConsumeRuntimeFeeEvent(EngineRuntimeFeeEvent receipt) =>
        !receipt.CommercialVerified || AchievementV231Progress.SettleReceipt(this, "ach_runtime_betrayal",
            new CampusAwardEvidence(_gm.GameMonth, [], []) { RuntimeFeeMonth = receipt.Month });

    internal string SerializeProgress()
    {
        // These rows are compatibility metadata for external achievements and the
        // old chronicle card only. V2.3.1 reads exclusively from the account store.
        return JsonSerializer.Serialize(new
        {
            unlocked = Unlocked.Where(id => !AchievementV231Progress.IsKnown(id)).OrderBy(id => id, StringComparer.Ordinal),
            milestoneCards = MilestoneCards.OrderBy(id => id, StringComparer.Ordinal)
        });
    }

    internal void RestoreProgress(JsonElement root)
    {
        JsonElement data = default;
        if (root.ValueKind == JsonValueKind.Object) root.TryGetProperty("achievements", out data);
        JsonElement Get(string key) => data.ValueKind == JsonValueKind.Object && data.TryGetProperty(key, out var value) ? value : default;
        static void ReadIds(JsonElement rows, HashSet<string> target, bool core)
        {
            if (core) target.RemoveWhere(id => !AchievementV231Progress.IsKnown(id));
            else target.Clear();
            if (rows.ValueKind != JsonValueKind.Array) return;
            foreach (var row in rows.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.String) continue;
                string id = row.GetString();
                // Never interpret an old local ID as a new V2.3.1 unlock. In
                // particular, no save/position-based remapping is permitted.
                if (!string.IsNullOrWhiteSpace(id) && id != RetiredNameClashId && !AchievementV231Progress.IsKnown(id)) target.Add(id);
            }
        }
        NewUnlocks.Clear();
        ReadIds(data.ValueKind == JsonValueKind.Array ? data : Get("unlocked"), Unlocked, true);
        ReadIds(Get("milestoneCards"), MilestoneCards, false);
        Unlocked.UnionWith(AchievementV231Progress.Unlocked);
        // Account-level awards synchronize from the account store, not this save.
    }
}
