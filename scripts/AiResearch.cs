using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

internal enum AiAttemptResult { Blocked, Failed, Succeeded }

public partial class TechManager
{
    internal static int AiDrawPrice => !GameplayInterceptors.Listening(GameplayInterceptors.AiPrice) ? 3000 : (int)GameplayInterceptors.Number(
        GameplayInterceptors.AiPrice, new(), () => 3000, 0, 1000000000);
    internal const int MaxAiLevel = 5, MaxMastery = 5, AiTokenReward = 12;
    private const int InventoryLimit = 1_000_000_000;
    private int _selectedAssistant;
    private int[] _aiLevels = { 1, 1, 1 };
    private int[] _aiTokens = { 0, 0, 0 };
    // The existing research flags remain authoritative for first unlocks and Steam achievements.
    private Dictionary<string, int> _mastery = new();
    private bool _aiBusy;
    internal bool AiEnabled { get; set; }
    internal int AiSelected { get => _selectedAssistant; set { if (ValidAssistant(value)) _selectedAssistant = value; } }
    internal int AiStones { get; private set; }
    internal int AiPacks { get; private set; }
    internal int AiDiscount { get; private set; }
    private static bool ValidAssistant(int index) => (uint)index < 3;
    internal int AiLevel(int index) => ValidAssistant(index) ? _aiLevels[index] : 0;
    internal int AiTokens(int index) => ValidAssistant(index) ? _aiTokens[index] : 0;
    internal int Mastery(string id) => id != null && IsResearched(id) ? _mastery.GetValueOrDefault(id, 1) : 0;
    internal float MasterySpeedBonus => Math.Min(40, _mastery.Where(x => IsResearched(x.Key) && TechTreeData.AllTech.ContainsKey(x.Key)).Sum(x => x.Value - 1)) * .005f;

    internal static int AiSpecialist(SkillType skill) => skill switch {
        SkillType.Program or SkillType.Network => 0,
        SkillType.Art or SkillType.Audio => 1,
        _ => 2
    };

    internal int ResearchCost(string id)
    {
        if (id == null || !TechTreeData.AllTech.TryGetValue(id, out var tech)) return 0;
        int rank = Mastery(id);
        if (rank >= MaxMastery) return 0;
        // A completed fraction of a legacy team project carries over to the first roll as a discount.
        float credit = rank == 0 ? Math.Clamp(ResearchProgress.GetValueOrDefault(id) / Math.Max(1, tech.RequiredManMonths), 0f, 1f) : 0f;
        int difficulty = Math.Clamp(tech.Level, 0, 8);
        int cost = 3 + difficulty + rank * 2;
        var rooms = _gm.GetNode<RoomManager>("RoomManager");
        float efficiency = _gm.EraResearchSpeedMul * (1f + _gm.Founder.GetResearchSpeedBonus())
            * (1f + rooms.GetResearchSpeedBonus() + rooms.FurniturePoints(OfficeEffect.Research) * 0.01f);
        int baseCost = Math.Max(1, (int)Math.Ceiling(cost * (1d - credit) / efficiency));
        // Round the discount up so even the small research card saves one token on costs above one.
        int discount = (baseCost * AiDiscount + 99) / 100;
        return !GameplayInterceptors.Listening(GameplayInterceptors.AiCost) ? Math.Max(1, baseCost - discount) : (int)GameplayInterceptors.Number(
            GameplayInterceptors.AiCost, new() { ["tech"] = id, ["rank"] = rank, ["assistant"] = AiSelected }, () => Math.Max(1, baseCost - discount), 1, InventoryLimit);
    }

    internal int ResearchChance(string id, bool stone)
    {
        if (id == null || !TechTreeData.AllTech.TryGetValue(id, out var tech) || Mastery(id) >= MaxMastery) return 0;
        if (stone) return 100;
        int specialty = AiSpecialist(tech.PrimarySkill) == AiSelected ? 8 : 0;
        int BaseChance() => Math.Clamp(82 - 4 * Math.Clamp(tech.Level, 0, 8) - 9 * Mastery(id) + 5 * (AiLevel(AiSelected) - 1) + specialty, 20, 95);
        return !GameplayInterceptors.Listening(GameplayInterceptors.AiChance) ? BaseChance() : (int)GameplayInterceptors.Number(
            GameplayInterceptors.AiChance, new() { ["tech"] = id, ["assistant"] = AiSelected }, () => BaseChance(), 0, 100);
    }

    private bool EligibleForResearch(string id, bool stone)
    {
        if (!AiEnabled || id == null || !TechTreeData.AllTech.TryGetValue(id, out var tech) || Mastery(id) >= MaxMastery) return false;
        if (!IsResearched(id) && !TechTreeData.PrerequisiteMet(tech.Prerequisite, ResearchedTech)) return false;
        return (!stone || AiStones > 0) && AiTokens(AiSelected) >= ResearchCost(id);
    }

    internal bool CanAiResearch(string id, bool stone) => !_aiBusy && EligibleForResearch(id, stone);
    internal AiAttemptResult AttemptAiResearch(string id, bool stone) => AttemptAiResearch(id, stone, Random.Shared);
    internal AiAttemptResult AttemptAiResearch(string id, bool stone, Random random)
    {
        if (!CanAiResearch(id, stone)) return AiAttemptResult.Blocked;
        _aiBusy = true;
        try {
            int assistant = AiSelected, oldRank = Mastery(id);
            bool success = stone || random.Next(100) < ResearchChance(id, false);
            if (success && oldRank == 0) {
                ModAPI.FireHooks(ModAPI.GameHook.BeforeResearchComplete);
                if (ModAPI.IsCancelled(ModAPI.GameHook.BeforeResearchComplete) || assistant != AiSelected || oldRank != Mastery(id) || !EligibleForResearch(id, stone))
                    return AiAttemptResult.Blocked;
            }
            _aiTokens[assistant] -= ResearchCost(id);
            if (stone) AiStones--;
            AiDiscount = 0;
            ResearchProgress.Remove(id);
            if (!success) return AiAttemptResult.Failed;
            if (oldRank == 0) UnlockResearch(id);
            else _mastery[id] = oldRank + 1;
            _gm.Endings?.NoteAiResearch(id);
            return AiAttemptResult.Succeeded;
        } finally { _aiBusy = false; }
    }

    internal bool TryPrepareAiDiscount(int percent)
    {
        if (_aiBusy || AiDiscount != 0 || percent is < 1 or > 100) return false;
        AiDiscount = percent;
        return true;
    }

    internal bool UpgradeAi(int index)
    {
        if (_aiBusy || !ValidAssistant(index) || AiPacks == 0 || AiLevel(index) >= MaxAiLevel) return false;
        AiPacks--;
        _aiLevels[index]++;
        return true;
    }

    internal bool DrawAiCapsule(out int kind) => DrawAiCapsule(out kind, Random.Shared);
    internal bool DrawAiCapsule(out int kind, Random random)
    {
        kind = -1;
        var res = _gm.GetNode<ResourceManager>("ResourceManager");
        if (_aiBusy || res.Money < AiDrawPrice) return false;
        _aiBusy = true;
        try {
            int roll = random.Next(100);
            int reward = roll < 96 ? roll / 32 : roll < 98 ? 3 : 4;
            if (reward < 3 && AiTokens(reward) > InventoryLimit - AiTokenReward || reward == 3 && AiStones == InventoryLimit || reward == 4 && AiPacks == InventoryLimit) return false;
            if (!res.SpendMoney(AiDrawPrice, "ai_capsule")) return false;
            if (reward < 3) _aiTokens[reward] += AiTokenReward;
            else if (reward == 3) AiStones++;
            else AiPacks++;
            kind = reward;
            return true;
        } finally { _aiBusy = false; }
    }

    internal sealed class ResearchSave
    {
        public bool Enabled { get; set; }
        public int Selected { get; set; }
        public int[] Levels { get; set; } = new[] { 1, 1, 1 };
        public int[] Tokens { get; set; } = new int[3];
        public int Stones { get; set; }
        public int Packs { get; set; }
        public int Discount { get; set; }
        public Dictionary<string, int> Mastery { get; set; } = new();
    }

    private static readonly JsonSerializerOptions SaveOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    internal string SaveAiResearch() => JsonSerializer.Serialize(new ResearchSave {
        Enabled = AiEnabled, Selected = AiSelected, Levels = _aiLevels, Tokens = _aiTokens, Stones = AiStones, Packs = AiPacks, Discount = AiDiscount, Mastery = _mastery
    }, SaveOptions);

    internal static ResearchSave ReadAiResearch(JsonElement root)
    {
        if (!root.TryGetProperty("aiResearch", out var row)) return new();
        var data = row.Deserialize<ResearchSave>(SaveOptions);
        if (data == null || !ValidAssistant(data.Selected) || data.Levels?.Length != 3 || data.Tokens?.Length != 3 || data.Mastery == null ||
            data.Levels.Any(n => n is < 1 or > MaxAiLevel) || data.Tokens.Any(n => n is < 0 or > InventoryLimit) ||
            data.Stones is < 0 or > InventoryLimit || data.Packs is < 0 or > InventoryLimit || data.Discount is < 0 or > 100 ||
            data.Mastery.Any(x => string.IsNullOrWhiteSpace(x.Key) || x.Value is < 2 or > MaxMastery)) throw new JsonException("Invalid AI research inventory");
        return data;
    }

    internal void RestoreAiResearch(ResearchSave data, IEnumerable<Team> teams)
    {
        AiEnabled = data.Enabled;
        AiSelected = data.Selected;
        _aiLevels = data.Levels;
        _aiTokens = data.Tokens;
        AiStones = data.Stones;
        AiPacks = data.Packs;
        AiDiscount = data.Discount;
        _mastery = data.Mastery;
        foreach (var team in teams.Where(t => t.Task == TeamTask.ResearchTech)) {
            team.Task = TeamTask.None;
            team.TargetTech = null;
        }
    }
}
