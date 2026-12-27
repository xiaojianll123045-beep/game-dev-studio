using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

/// <summary>品牌五维</summary>
public class BrandProfile
{
    public float Innovation;     // 创新
    public float Quality;        // 品质
    public float Value;          // 性价比
    public float Hardcore;       // 硬核
    public float Artistic;       // 艺术性
}

/// <summary>品牌定位系统——IP不再只是数值加成</summary>
public partial class BrandSystem : Node
{
    private GameManager _gm;
    private GameDevManager _devMgr;

    public BrandProfile Profile { get; private set; } = new();
    public Dictionary<string, BrandProfile> IPProfiles { get; private set; } = new();

    // 粉丝对品牌的认知（偏差太大时惩罚）
    public float BrandCoherence => CalculateCoherence();

    public override void _Ready()
    {
        _gm = GetNode<GameManager>("..");
        _devMgr = _gm.GetNode<GameDevManager>("GameDevManager");
    }

    /// <summary>游戏发售后更新品牌画像</summary>
    public void OnGameReleased(GameProject proj) => CreditRelease(proj, proj.FinalScore);

    private void CreditRelease(GameProject proj, float score)
    {
        float innovation = Mathf.Clamp(proj.EffectiveGameplayScore * 0.3f + proj.StoryScore * 0.2f + (proj.Blueprint?.Innovation ?? 0) - 20, 0, 100);
        float quality = Mathf.Clamp(score * 0.7f + proj.StabilityScore * 0.3f - 10, 0, 100);
        float value = Mathf.Clamp(60 - proj.SuggestedPrice * 2 + score * 0.3f, 0, 100);
        float hardcore = Mathf.Clamp(proj.EffectiveGameplayScore * 0.4f + proj.StabilityScore * 0.2f - 20, 0, 100);
        float artistic = Mathf.Clamp(proj.StoryScore * 0.3f + proj.AudioScore * 0.3f + proj.GraphicsScore * 0.2f - 20, 0, 100);

        // 平滑更新品牌画像
        float alpha = 0.3f;
        Profile.Innovation = Profile.Innovation * (1 - alpha) + innovation * alpha;
        Profile.Quality = Profile.Quality * (1 - alpha) + quality * alpha;
        Profile.Value = Profile.Value * (1 - alpha) + value * alpha;
        Profile.Hardcore = Profile.Hardcore * (1 - alpha) + hardcore * alpha;
        Profile.Artistic = Profile.Artistic * (1 - alpha) + artistic * alpha;

        // 更新IP画像
        string ipName = string.IsNullOrEmpty(proj.IPName) ? proj.Name : proj.IPName;
        if (!IPProfiles.ContainsKey(ipName))
            IPProfiles[ipName] = new BrandProfile();
        var ip = IPProfiles[ipName];
        ip.Innovation = ip.Innovation * (1 - alpha) + innovation * alpha;
        ip.Quality = ip.Quality * (1 - alpha) + quality * alpha;
        ip.Value = ip.Value * (1 - alpha) + value * alpha;
        ip.Hardcore = ip.Hardcore * (1 - alpha) + hardcore * alpha;
        ip.Artistic = ip.Artistic * (1 - alpha) + artistic * alpha;
    }

    /// <summary>计算品牌一致性</summary>
    private float CalculateCoherence()
    {
        float sum = Profile.Innovation + Profile.Quality + Profile.Value + Profile.Hardcore + Profile.Artistic;
        if (sum < 1) return 1f;

        // 方差越小越一致
        float avg = sum / 5f;
        float variance = (
            Mathf.Pow(Profile.Innovation - avg, 2) +
            Mathf.Pow(Profile.Quality - avg, 2) +
            Mathf.Pow(Profile.Value - avg, 2) +
            Mathf.Pow(Profile.Hardcore - avg, 2) +
            Mathf.Pow(Profile.Artistic - avg, 2)
        ) / 5f;

        return Mathf.Clamp(1f - variance / 2000f, 0.3f, 1f);
    }

    /// <summary>一致性惩罚（新游戏与品牌偏差过大时）</summary>
    public float GetCoherencePenalty(GameProject proj)
    {
        float newInnovation = Mathf.Clamp(proj.EffectiveGameplayScore * 0.3f + proj.StoryScore * 0.2f + (proj.Blueprint?.Innovation ?? 0) - 20, 0, 100);
        float deviation = Mathf.Abs(Profile.Innovation - newInnovation);
        deviation += Mathf.Abs(Profile.Quality - proj.FinalScore * 0.7f);

        if (deviation > 50) return -0.2f;
        if (deviation > 30) return -0.1f;
        return 0;
    }

    private static readonly JsonSerializerOptions SaveOptions = new() { IncludeFields = true };
    private sealed record BrandSave(BrandProfile Studio, Dictionary<string, BrandProfile> Series);

    internal string SaveState() => JsonSerializer.Serialize(new BrandSave(Profile, IPProfiles), SaveOptions);

    private static BrandSave ReadSave(JsonElement root)
    {
        if (!root.TryGetProperty("studioBrand", out var element)) return null;
        var state = element.Deserialize<BrandSave>(SaveOptions);
        static bool ValidAxis(float value) => float.IsFinite(value) && value >= 0 && value <= 100;
        static bool ValidProfile(BrandProfile profile) => profile != null && ValidAxis(profile.Innovation) &&
            ValidAxis(profile.Quality) && ValidAxis(profile.Value) && ValidAxis(profile.Hardcore) && ValidAxis(profile.Artistic);
        if (state?.Series == null || !ValidProfile(state.Studio) || state.Series.Values.Any(profile => !ValidProfile(profile)))
            throw new JsonException("Invalid studio brand profile");
        return state;
    }

    internal static void ValidateSave(JsonElement root) => ReadSave(root);

    internal void RestoreState(JsonElement root, IEnumerable<GameProject> completed)
    {
        var state = ReadSave(root);
        Reset();
        if (state == null)
        {
            foreach (var release in completed.Where(project => project.IsReleased && GameDevManager.IsMarketEdition(project)))
                CreditRelease(release, release.ReleaseReviewScore);
            return;
        }
        Profile = state.Studio;
        foreach (var entry in state.Series) IPProfiles.Add(entry.Key, entry.Value);
    }

    /// <summary>重置</summary>
    public void Reset()
    {
        Profile = new BrandProfile();
        IPProfiles.Clear();
    }
}

public partial class GameManager
{
    private static void AddBrandProfile(VBoxContainer body, BrandSystem brand, GameDevManager development)
    {
        var card = WorkspaceUi.Card(body);
        card.AddChild(WorkspaceUi.Text(Loc.Tr("sim.brand.title"), 16));
        var profile = brand.Profile;
        card.AddChild(WorkspaceUi.Text(Loc.TrF("sim.brand.axes", profile.Innovation, profile.Quality,
            profile.Value, profile.Hardcore, profile.Artistic), 13));
        var last = development.CompletedProjects.LastOrDefault(p => p.Market?.Factors.Any(f => f.Key == "studio_brand_expectation") == true);
        if (last == null) return;
        double impact = last.Market.Factors.Last(f => f.Key == "studio_brand_expectation").Value - 1;
        string key = impact < 0 ? "sim.brand.deviation" : "sim.brand.consistent";
        card.AddChild(WorkspaceUi.Text(Loc.TrF(key, last.Name, impact), 13));
    }
}
