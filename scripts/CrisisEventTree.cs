using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

/// <summary>危机事件链节点</summary>
public class CrisisNode
{
    public string Id;
    public string TitleKey;
    public string DescKey;
    public string TriggerCondition;     // 触发条件（lua式表达式，如 "bug>20 && scale>0.5"）
    public float TriggerProbability;     // 触发概率 0~1
    public int DelayMonths;              // 触发后延迟月数
    public List<CrisisOption> Options;
    public string ParentEventId;        // 父事件（链式反应）
    public string ChainId;              // 链ID
    public int ChainStep;               // 链步数

    // Each operand is a project metric or an invariant numeric literal. Invalid clauses fail closed.
    public bool Evaluate(GameProject proj, GameManager economy = null)
    {
        if (proj == null || string.IsNullOrWhiteSpace(TriggerCondition)) return false;
        foreach (var clause in TriggerCondition.Split("&&", StringSplitOptions.TrimEntries))
        {
            int split = clause.AsSpan().IndexOfAny('<', '>', '=');
            if (split <= 0) return false;
            int length = split + 1 < clause.Length && clause[split + 1] == '=' ? 2 : 1;
            float left = Operand(proj,economy, clause[..split].Trim());
            float right = Operand(proj,economy, clause[(split + length)..].Trim());
            if (!float.IsFinite(left) || !float.IsFinite(right)) return false;
            bool matches = clause.Substring(split, length) switch
            {
                ">" => left > right,
                ">=" => left >= right,
                "<" => left < right,
                "<=" => left <= right,
                "==" => Mathf.Abs(left - right) < 0.01f,
                _ => false
            };
            if (!matches) return false;
        }
        return true;
    }

    private static float Operand(GameProject proj, GameManager economy, string text) => text switch
    {
        "economic_recession" => economy?.HasEconomicRecession==true ? 1 : 0,
        "economic_confidence" => economy==null ? float.NaN : (float)economy.HomeEconomicConfidence,
        "bug" => proj.BugCount,
        "scale" => proj.Scale,
        "debt" => proj.TechDebt,
        // Canonicalize percentage points so a float such as 0.30f stays on the 30% boundary.
        "progress" => MathF.Round(proj.DevProgress * 100f, 4),
        "gameplay" => proj.EffectiveGameplayScore,
        "graphics" => proj.GraphicsScore,
        "audio" => proj.AudioScore,
        "story" => proj.StoryScore,
        "stability" => proj.StabilityScore,
        "network" => proj.NetworkScore,
        "months" => proj.MonthsSpent,
        "delayCount" => proj.DelayCount,
        _ => float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : float.NaN
    };

}

public class CrisisOption
{
    public string LabelKey;
    public string ResultDescKey;
    public Dictionary<string, float> Effects;  // 属性名→变化值
    public string NextEventId;                 // 触发的下一个事件
    public int ReputationChange;
    public float TrustChange;
}

/// <summary>Mod 自定义危机事件工厂</summary>
public static class ModCrisisRegistry
{
    public static List<Func<CrisisNode>> CustomFactories { get; } = new();
    public static void RegisterFactory(Func<CrisisNode> factory) => CustomFactories.Add(factory);
}

/// <summary>危机事件树——因果链事件发生器</summary>
public partial class CrisisEventTree : Node
{
    private GameManager _gm;
    private GameDevManager _devMgr;
    private ResourceManager _res;
    private Random _rng => IndustryReplay.For("crisis-events");

    // 已触发的链ID + 步数
    private Dictionary<string, int> _chainProgress = new();

    public override void _Ready()
    {
        _gm = GetNode<GameManager>("..");
        _devMgr = _gm.GetNode<GameDevManager>("GameDevManager");
        _res = _gm.GetNode<ResourceManager>("ResourceManager");
    }

    /// <summary>获取所有危机事件定义（包含 Mod 自定义事件）</summary>
    public List<CrisisNode> GetCrisisPool()
    {
        var pool = new List<CrisisNode>
        {
            // ══ 链1: 服务器噩梦 ══
            new CrisisNode
            {
                Id = "server_crash_1", ChainId = "server_crash", ChainStep = 1,
                TitleKey = "crisis.server_crash_title", DescKey = "crisis.server_crash_desc",
                TriggerCondition = "network > 0 && months > 3",
                TriggerProbability = 0.3f, DelayMonths = 0,
                ParentEventId = null,
                Options = new List<CrisisOption>
                {
                    new CrisisOption { LabelKey = "crisis.server_emergency", ResultDescKey = "crisis.server_emergency_result",
                        Effects = new Dictionary<string, float> { {"money", -50000}, {"stability", 5} }, NextEventId = "server_chaos_1", ReputationChange = 0, TrustChange = -3 },
                    new CrisisOption { LabelKey = "crisis.server_apology", ResultDescKey = "crisis.server_apology_result",
                        Effects = new Dictionary<string, float> { {"sales", -15} }, NextEventId = null, ReputationChange = -5, TrustChange = -5 },
                }
            },
            new CrisisNode
            {
                Id = "server_chaos_1", ChainId = "server_crash", ChainStep = 2,
                TitleKey = "crisis.server_chaos_title", DescKey = "crisis.server_chaos_desc",
                TriggerCondition = "1 > 0", TriggerProbability = 0.8f, DelayMonths = 2,
                ParentEventId = "server_crash_1",
                Options = new List<CrisisOption>
                {
                    new CrisisOption { LabelKey = "crisis.server_refactor", ResultDescKey = "crisis.server_refactor_result",
                        Effects = new Dictionary<string, float> { {"money", -100000}, {"stability", 10}, {"progress", -5} }, NextEventId = null, ReputationChange = 3, TrustChange = 5 },
                    new CrisisOption { LabelKey = "crisis.server_bandaid", ResultDescKey = "crisis.server_bandaid_result",
                        Effects = new Dictionary<string, float> { {"debt", 15}, {"stability", -3} }, NextEventId = "server_debt_collapse", ReputationChange = -2, TrustChange = -3 },
                }
            },
            new CrisisNode
            {
                Id = "server_debt_collapse", ChainId = "server_crash", ChainStep = 3,
                TitleKey = "crisis.server_debt_title", DescKey = "crisis.server_debt_desc",
                TriggerCondition = "1 > 0", TriggerProbability = 1f, DelayMonths = 3,
                ParentEventId = "server_chaos_1",
                Options = new List<CrisisOption>
                {
                    new CrisisOption { LabelKey = "crisis.server_overhaul", ResultDescKey = "crisis.server_overhaul_result",
                        Effects = new Dictionary<string, float> { {"money", -200000}, {"stability", 20}, {"debt", -30}, {"progress", -10} }, NextEventId = null, ReputationChange = 5, TrustChange = 8 },
                    new CrisisOption { LabelKey = "crisis.server_ignore", ResultDescKey = "crisis.server_ignore_result",
                        Effects = new Dictionary<string, float> { {"network", -30}, {"stability", -20}, {"sales", -30} }, NextEventId = null, ReputationChange = -15, TrustChange = -20 },
                }
            },

            // ══ 链2: Feature Creep ══
            new CrisisNode
            {
                Id = "feature_creep_1", ChainId = "feature_creep", ChainStep = 1,
                TitleKey = "crisis.feature_creep_title", DescKey = "crisis.feature_creep_desc",
                TriggerCondition = "progress > 30 && progress < 70",
                TriggerProbability = 0.25f, DelayMonths = 0,
                Options = new List<CrisisOption>
                {
                    new CrisisOption { LabelKey = "crisis.creep_accept", ResultDescKey = "crisis.creep_accept_result",
                        Effects = new Dictionary<string, float> { {"gameplay", 8}, {"progress", -10}, {"debt", 10} }, NextEventId = "feature_creep_2", ReputationChange = 0, TrustChange = -2 },
                    new CrisisOption { LabelKey = "crisis.creep_reject", ResultDescKey = "crisis.creep_reject_result",
                        Effects = new Dictionary<string, float> { {"gameplay", -3}, {"delayCount", 0} }, NextEventId = null, ReputationChange = 2, TrustChange = 3 },
                }
            },
            new CrisisNode
            {
                Id = "feature_creep_2", ChainId = "feature_creep", ChainStep = 2,
                TitleKey = "crisis.creep_again_title", DescKey = "crisis.creep_again_desc",
                TriggerCondition = "1 > 0", TriggerProbability = 0.6f, DelayMonths = 3,
                ParentEventId = "feature_creep_1",
                Options = new List<CrisisOption>
                {
                    new CrisisOption { LabelKey = "crisis.creep_accept2", ResultDescKey = "crisis.creep_accept2_result",
                        Effects = new Dictionary<string, float> { {"gameplay", 12}, {"story", 8}, {"progress", -15}, {"debt", 15} }, NextEventId = "feature_creep_3", ReputationChange = 3, TrustChange = -5 },
                    new CrisisOption { LabelKey = "crisis.creep_cut", ResultDescKey = "crisis.creep_cut_result",
                        Effects = new Dictionary<string, float> { {"gameplay", -5}, {"progress", 5} }, NextEventId = null, ReputationChange = -2, TrustChange = 2 },
                }
            },
            new CrisisNode
            {
                Id = "feature_creep_3", ChainId = "feature_creep", ChainStep = 3,
                TitleKey = "crisis.creep_hell_title", DescKey = "crisis.creep_hell_desc",
                TriggerCondition = "1 > 0", TriggerProbability = 0.9f, DelayMonths = 4,
                ParentEventId = "feature_creep_2",
                Options = new List<CrisisOption>
                {
                    new CrisisOption { LabelKey = "crisis.creep_ship", ResultDescKey = "crisis.creep_ship_result",
                        Effects = new Dictionary<string, float> { {"progress", 20}, {"bug", 20} }, NextEventId = null, ReputationChange = -8, TrustChange = -10 },
                    new CrisisOption { LabelKey = "crisis.creep_reset", ResultDescKey = "crisis.creep_reset_result",
                        Effects = new Dictionary<string, float> { {"progress", -20}, {"debt", -30}, {"gameplay", -8} }, NextEventId = null, ReputationChange = 5, TrustChange = 3 },
                }
            },

            // ══ 链3: 发行商干预 ══
            new CrisisNode
            {
                Id = "publisher_intervention", ChainId = "publisher", ChainStep = 1,
                TitleKey = "crisis.publisher_title", DescKey = "crisis.publisher_desc",
                TriggerCondition = "progress > 60",
                TriggerProbability = 0.2f, DelayMonths = 0,
                Options = new List<CrisisOption>
                {
                    new CrisisOption { LabelKey = "crisis.publisher_accept", ResultDescKey = "crisis.publisher_accept_result",
                        Effects = new Dictionary<string, float> { {"money", 100000}, {"stability", -10} }, NextEventId = "publisher_backlash", ReputationChange = -3, TrustChange = -8 },
                    new CrisisOption { LabelKey = "crisis.publisher_reject", ResultDescKey = "crisis.publisher_reject_result",
                        Effects = new Dictionary<string, float> { {"money", -50000}, {"story", 5} }, NextEventId = null, ReputationChange = 5, TrustChange = 5 },
                }
            },
            new CrisisNode
            {
                Id = "publisher_backlash", ChainId = "publisher", ChainStep = 2,
                TitleKey = "crisis.publisher_backlash_title", DescKey = "crisis.publisher_backlash_desc",
                TriggerCondition = "1 > 0", TriggerProbability = 0.7f, DelayMonths = 2,
                ParentEventId = "publisher_intervention",
                Options = new List<CrisisOption>
                {
                    new CrisisOption { LabelKey = "crisis.publisher_revert", ResultDescKey = "crisis.publisher_revert_result",
                        Effects = new Dictionary<string, float> { {"money", -100000}, {"stability", 5}, {"trust", 5} }, NextEventId = null, ReputationChange = 5, TrustChange = 8 },
                    new CrisisOption { LabelKey = "crisis.publisher_double_down", ResultDescKey = "crisis.publisher_double_down_result",
                        Effects = new Dictionary<string, float> { {"money", 150000}, {"stability", -20}, {"bug", 15} }, NextEventId = null, ReputationChange = -10, TrustChange = -15 },
                }
            },

            // ══ 链4: 技术债务爆炸 ══
            new CrisisNode
            {
                Id = "debt_warning", ChainId = "debt", ChainStep = 1,
                TitleKey = "crisis.debt_warn_title", DescKey = "crisis.debt_warn_desc",
                TriggerCondition = "debt > 50",
                TriggerProbability = 0.4f, DelayMonths = 0,
                Options = new List<CrisisOption>
                {
                    new CrisisOption { LabelKey = "crisis.debt_refactor", ResultDescKey = "crisis.debt_refactor_result",
                        Effects = new Dictionary<string, float> { {"debt", -20}, {"progress", -5} }, NextEventId = null, ReputationChange = 3, TrustChange = 3 },
                    new CrisisOption { LabelKey = "crisis.debt_ignore", ResultDescKey = "crisis.debt_ignore_result",
                        Effects = new Dictionary<string, float> { {"bug", 10} }, NextEventId = "debt_collapse", ReputationChange = -2, TrustChange = -5 },
                }
            },
            new CrisisNode
            {
                Id = "debt_collapse", ChainId = "debt", ChainStep = 2,
                TitleKey = "crisis.debt_collapse_title", DescKey = "crisis.debt_collapse_desc",
                TriggerCondition = "1 > 0", TriggerProbability = 0.9f, DelayMonths = 3,
                ParentEventId = "debt_warning",
                Options = new List<CrisisOption>
                {
                    new CrisisOption { LabelKey = "crisis.debt_rewrite", ResultDescKey = "crisis.debt_rewrite_result",
                        Effects = new Dictionary<string, float> { {"debt", -40}, {"progress", -15}, {"bug", -15} }, NextEventId = null, ReputationChange = 5, TrustChange = 5 },
                    new CrisisOption { LabelKey = "crisis.debt_crunch", ResultDescKey = "crisis.debt_crunch_result",
                        Effects = new Dictionary<string, float> { {"bug", 20}, {"debt", 10}, {"progress", 5} }, NextEventId = "debt_meltdown", ReputationChange = -5, TrustChange = -8 },
                }
            },
            new CrisisNode
            {
                Id = "debt_meltdown", ChainId = "debt", ChainStep = 3,
                TitleKey = "crisis.debt_meltdown_title", DescKey = "crisis.debt_meltdown_desc",
                TriggerCondition = "1 > 0", TriggerProbability = 1f, DelayMonths = 2,
                ParentEventId = "debt_collapse",
                Options = new List<CrisisOption>
                {
                    new CrisisOption { LabelKey = "crisis.debt_abandon", ResultDescKey = "crisis.debt_abandon_result",
                        Effects = new Dictionary<string, float> { {"progress", -30}, {"debt", -60} }, NextEventId = null, ReputationChange = -10, TrustChange = -5 },
                    new CrisisOption { LabelKey = "crisis.debt_ship", ResultDescKey = "crisis.debt_ship_result",
                        Effects = new Dictionary<string, float> { {"bug", 30}, {"stability", -30} }, NextEventId = null, ReputationChange = -15, TrustChange = -20 },
                }
            },
        };

        // Mod 自定义危机事件（工厂注册）
        foreach (var factory in ModCrisisRegistry.CustomFactories)
        {
            try
            {
                var node = factory();
                if (node != null) pool.Add(node);
            }
            catch (Exception e) { GD.PrintErr($"[Mod] 自定义危机事件工厂错误: {e.Message}"); }
        }

        // Mod 数据文件定义的危机事件（crisis.json）
        pool.AddRange(CrisisModDB.ConvertToNodes());

        return pool;
    }

    /// <summary>每月检查可触发的事件</summary>
    public void CheckEvents(GameProject proj, Team team)
    {
        if (proj == null) return;
        CheckProjectEvents(proj, team, GetCrisisPool());
        ProcessDueEvents();
    }

    internal void CheckReleasedServerEvents()
    {
        const string outage = "server_crash_1";
        if (!_gm.ClosedNetworkAvailable || Services.ServerManager?.IsOverloaded != true) return;
        var serverEvents = GetCrisisPool().FindAll(crisis => crisis.Id == outage);
        foreach (var project in _devMgr.CompletedProjects)
        {
            CheckProjectEvents(project, null, serverEvents);
            if (_triggeredEvents.Contains(CrisisKey(outage, project))) break;
        }
    }

    private void CheckProjectEvents(GameProject proj, Team team, List<CrisisNode> pool)
    {

        // 过滤出可触发的事件
        var candidates = pool.Where(c =>
        {
            if (_triggeredEvents.Contains(CrisisKey(c.Id, proj)) || _pendingEvents.Any(item => item.crisis.Id == c.Id && item.proj == proj) || !CanAffectProject(c, proj)) return false;
            // 没有父事件 or 父事件已触发且在正确步数
            if (!string.IsNullOrEmpty(c.ParentEventId))
            {
                var parentId = pool.Find(p => p.Id == c.ParentEventId);
                if (parentId == null || !_triggeredEvents.Contains(CrisisKey(parentId.Id, proj))) return false;
                // Explicit branches are scheduled only by the selected parent option, for that same project.
                if (parentId.Options.Any(option => option.NextEventId == c.Id)) return false;
                if (_chainProgress.GetValueOrDefault(CrisisKey(c.ChainId, proj)) >= c.ChainStep) return false;
            }

            // 含有 sales 效果的事件需要项目已发售
            if (c.Options.Any(o => o.Effects.ContainsKey("sales")) && !proj.IsReleased) return false;

            float chance = c.Id == "feature_creep_1" ? CreativeProjectLeads.CreepChance(proj, team, c.TriggerProbability) : c.TriggerProbability;
            return c.Evaluate(proj,_gm) && _rng.NextDouble() < chance;
        }).ToList();

        foreach (var crisis in candidates)
        {
            if (crisis.DelayMonths > 0)
            {
                // 延迟触发
                _pendingEvents.Add((crisis, proj, _gm.GameMonth + crisis.DelayMonths));
            }
            else
            {
                TriggerEvent(crisis, proj, team);
            }
        }
    }

    internal void ProcessDueEvents()
    {
        for (int i = _pendingEvents.Count - 1; i >= 0; i--)
        {
            var (crisis, project, dueMonth) = _pendingEvents[i];
            if (dueMonth > _gm.GameMonth || crisis.Id == "publisher_backlash" &&
                (!project.IsReleased && _devMgr.Projects.Contains(project) || project.IsReleased && project.OriginalReleaseMonth == _gm.GameMonth)) continue;
            _pendingEvents.RemoveAt(i);
            if (crisis.Evaluate(project, _gm)) TriggerEvent(crisis, project, null);
        }

        // Expire choices in simulation, not just in the inbox or save projection.
        // A later return to an eligible phase must not revive an expired choice.
        foreach (string key in _pendingChoices.Where(entry =>
            !IsChoiceApplicable(entry.Value.crisis, entry.Value.project)).Select(entry => entry.Key).ToArray())
        {
            _pendingChoices.Remove(key);
            _gm.RemoveStudioEvent($"crisis:{key}");
        }
    }

    private bool IsChoiceApplicable(CrisisNode crisis, GameProject project) =>
        (_devMgr.Projects.Contains(project) || _devMgr.CompletedProjects.Contains(project)) && CanAffectProject(crisis, project);

    private HashSet<string> _triggeredEvents = new();
    private readonly List<(CrisisNode crisis, GameProject proj, int triggerMonth)> _pendingEvents = new();
    private readonly Dictionary<string, (CrisisNode crisis, GameProject project)> _pendingChoices = new();

    private sealed record SavedCrisis(string Id, int ProjectIndex, bool Completed, int? DueMonth, string ProjectId = null);
    private sealed record SaveState(string[] Triggered, Dictionary<string, int> ChainProgress, SavedCrisis[] Pending);

    internal string SerializeState()
    {
        var pending = new List<SavedCrisis>();
        void Add(CrisisNode crisis, GameProject project, int? dueMonth)
        {
            if (!CanAffectProject(crisis, project, scheduling: dueMonth.HasValue)) return;
            int completedIndex = _devMgr.CompletedProjects.IndexOf(project);
            int index = completedIndex >= 0 ? completedIndex : _devMgr.Projects.IndexOf(project);
            if (index >= 0) pending.Add(new(crisis.Id, index, completedIndex >= 0, dueMonth, project.DesktopId));
        }
        foreach (var (crisis, project, dueMonth) in _pendingEvents) Add(crisis, project, dueMonth);
        foreach (var (crisis, project) in _pendingChoices.Values) Add(crisis, project, null);
        return JsonSerializer.Serialize(new SaveState(_triggeredEvents.ToArray(), _chainProgress, pending.ToArray()));
    }

    private static SaveState ReadSave(JsonElement root)
    {
        var state = root.TryGetProperty("crisisEvents", out var data) ? data.Deserialize<SaveState>() : null;
        if (state?.Pending?.Any(item => item == null) == true) throw new JsonException("Invalid pending crisis");
        return state;
    }

    internal static void ValidateSave(JsonElement root) => ReadSave(root);

    internal void RestoreState(JsonElement save)
    {
        var state = ReadSave(save);
        _pendingChoices.Clear();
        _pendingEvents.Clear();
        _triggeredEvents = new(state?.Triggered ?? Array.Empty<string>());
        _chainProgress = state?.ChainProgress ?? new();
        if (state?.Pending == null || state.Pending.Length == 0) return;

        var definitions = GetCrisisPool();
        foreach (var saved in state.Pending)
        {
            var projects = saved.Completed ? _devMgr.CompletedProjects : _devMgr.Projects;
            var crisis = definitions.Find(node => node.Id == saved.Id);
            var project = saved.ProjectId == null
                ? saved.ProjectIndex >= 0 && saved.ProjectIndex < projects.Count ? projects[saved.ProjectIndex] : null
                : _devMgr.CompletedProjects.Concat(_devMgr.Projects).FirstOrDefault(candidate => candidate.DesktopId == saved.ProjectId);
            if (crisis == null || project == null || !CanAffectProject(crisis, project, scheduling: saved.DueMonth.HasValue)) continue;
            if (saved.DueMonth is int month) _pendingEvents.Add((crisis, project, month));
            else
            {
                _triggeredEvents.Add(CrisisKey(crisis.Id, project));
                ShowCrisisDialog(crisis, project, null);
            }
        }
    }

    private static string CrisisKey(string id, GameProject project) => $"{project.DesktopId}/{id}";

    private bool CanAffectProject(CrisisNode crisis, GameProject project, bool scheduling = false)
    {
        bool development = !project.IsReleased && _devMgr.Projects.Contains(project) && project.MonthsSpent >= 2 &&
            project.Phase is DevPhase.Developing or DevPhase.Polishing;
        bool hosted = project.IsReleased && _gm.ClosedNetworkAvailable && _gm.GameMonth > project.OriginalReleaseMonth &&
            GameManager.StoryEventPaidAudience(project) && Services.ServerManager?.CanHost(project) == true;
        return crisis.Id switch
        {
            "feature_creep_1" => development && project.Phase == DevPhase.Developing,
            "feature_creep_2" or "feature_creep_3" => development && project.TechDebt > 0,
            "debt_warning" => development,
            "debt_collapse" => development && (scheduling || project.TechDebt > 50),
            "debt_meltdown" => development && (scheduling || project.TechDebt >= 70),
            "server_crash_1" => hosted && Services.ServerManager?.WouldOverload(project) == true &&
                _gm.GetNodeOrNull<StoryEvents>("StoryEvents")?.HasCampaignEvent(StoryEvents.ReleaseEventKey(project, "server_crash")) != true,
            "server_chaos_1" => hosted && (scheduling || Services.ServerManager?.WouldOverload(project) == true),
            "server_debt_collapse" => hosted && (scheduling || project.TechDebt >= 15),
            "publisher_intervention" => development && project.MonthsSpent >= 3 && _gm.StoryPublisherTermsAvailable(project),
            "publisher_backlash" => scheduling && !project.IsReleased ? _devMgr.Projects.Contains(project) : hosted &&
                _gm.StoryEventSocialReady && project.Market != null &&
                GameReleasePricing.PlanAt(project, project.Market, _gm.GameMonth) is { Model: PriceModel.Free, MonetizationIntensity: > 0 },
            _ => true
        };
    }

    private void TriggerEvent(CrisisNode crisis, GameProject proj, Team team)
    {
        if (!CanAffectProject(crisis, proj) || !_triggeredEvents.Add(CrisisKey(crisis.Id, proj))) return;
        ModAPI.FireHooks(ModAPI.GameHook.BeforeCrisisTrigger);
        if (!string.IsNullOrEmpty(crisis.ChainId))
        {
            _chainProgress[CrisisKey(crisis.ChainId, proj)] = crisis.ChainStep;
        }

        // 弹出决策界面
        ShowCrisisDialog(crisis, proj, team);
    }

    private void ShowCrisisDialog(CrisisNode crisis, GameProject proj, Team team)
    {
        string chain = string.IsNullOrEmpty(crisis.ChainId) ? "" : $" [{Loc.Tr("crisis.chain")} {crisis.ChainStep}/3]";
        if (!_pendingChoices.TryAdd(CrisisKey(crisis.Id, proj), (crisis, proj))) return;
        bool IsPending() => _pendingChoices.ContainsKey(CrisisKey(crisis.Id, proj)) && IsChoiceApplicable(crisis, proj);
        var options = crisis.Options.Select((option, index) =>
        {
            float cost = ChoiceCost(option, proj, _gm.CrisisFallbackBudget());
            var impact = new EventResourceText.Balance(cost > 0 ? -cost : option.Effects.GetValueOrDefault("money"), 0, 0, ChoiceTrustChange(option));
            string preview = impact.ChangesSince(default);
            return new GameManager.StudioEventOption(
                $"{Loc.Tr(option.LabelKey)} · {Loc.Tr(option.ResultDescKey)}",
                () => IsPending() && ApplyCrisisChoice(crisis, index, proj, cost),
                cost > 0 ? () => _res.Money >= cost : null,
                preview.Length > 0 ? preview : null);
        }).Append(new GameManager.StudioEventOption(Loc.Tr("devpol.bugfix_b"),
            () => IsPending() && _pendingChoices.Remove(CrisisKey(crisis.Id, proj)))).ToArray();
        _gm.AddStudioEvent($"crisis:{CrisisKey(crisis.Id, proj)}", IsPending, Loc.Tr(crisis.TitleKey),
            Loc.Tr(crisis.DescKey) + chain, Theme.Danger, options, crisis.ChainStep >= 3);
    }

    internal static float ChoiceCost(CrisisOption option, GameProject project, double companyBudget = 0)
    {
        float baseCost = Math.Max(0f, -option.Effects.GetValueOrDefault("money"));
        if (baseCost == 0) return 0;
        var rules = StoryEventBalance.Config;
        double share = rules.CrisisCostShares.GetValueOrDefault(option.LabelKey, baseCost / rules.CrisisReferenceBudget);
        double budget = project is { DevelopmentCost: > 0 } ? project.DevelopmentCost : Math.Max(0, companyBudget);
        return (float)Math.Max(1, Math.Round(budget * share));
    }

    private float ChoiceTrustChange(CrisisOption option) =>
        _gm.AdjustStudioTrustDelta(_devMgr, option.TrustChange + option.Effects.GetValueOrDefault("trust"));

    private bool ApplyCrisisChoice(CrisisNode crisis, int optionIdx, GameProject proj, float cost)
    {
        if (!CanAffectProject(crisis, proj)) return false;
        var opt = crisis.Options[optionIdx];
        if (opt == null) return false;
        if (cost > 0 && !_res.SpendMoney(cost, "crisis", proj?.Name)) return false;
        if (crisis.Id == "publisher_intervention" && opt.NextEventId == "publisher_backlash" &&
            !_gm.SettleStoryPublisherAdvance(proj)) return false;
        if (crisis.Id == "publisher_backlash")
        {
            var change = GameReleasePriceChange.SetMonetization(opt.LabelKey == "crisis.publisher_revert" ? 0 : 1);
            var preview = GameReleasePricing.Preview(proj, change, _gm.GameMonth);
            if (preview != null) GameReleasePricing.Apply(proj, preview, _gm.GameMonth);
        }
        _pendingChoices.Remove(CrisisKey(crisis.Id, proj));
        var devMgr = _gm.GetNodeOrNull<GameDevManager>("GameDevManager");

        float trustChange = ChoiceTrustChange(opt);
        float progressChange = 0;
        foreach (var kv in opt.Effects)
        {
            switch (kv.Key)
            {
                case "money" when kv.Value > 0 && crisis.Id != "publisher_backlash": _res.EarnMoney(kv.Value, "crisis", proj?.Name); break;
                case "sales":
                    if (proj != null)
                    {
                        proj.Sales = (int)(proj.Sales * (1 + kv.Value / 100f));
                        Services.AchievementManager?.OnReleaseSalesChanged(proj);
                    }
                    break;
                case "bug" when proj != null:
                    int change = (int)kv.Value;
                    if (change < 0) proj.FixBugs((int)Math.Min(-(long)change, int.MaxValue));
                    else proj.BugCount = (int)Math.Clamp((long)proj.BugCount + change, 0, int.MaxValue);
                    break;
                case "debt": proj?.ApplyCappedDebtChange(kv.Value); break;
                case "gameplay": proj?.AdjustGameplay(kv.Value); break;
                case "graphics": if (proj != null) proj.GraphicsScore = Mathf.Clamp(proj.GraphicsScore + kv.Value, 0, 100); break;
                case "audio": if (proj != null) proj.AudioScore = Mathf.Clamp(proj.AudioScore + kv.Value, 0, 100); break;
                case "story": if (proj != null) proj.StoryScore = Mathf.Clamp(proj.StoryScore + kv.Value, 0, 100); break;
                case "stability": if (proj != null) proj.StabilityScore = Mathf.Clamp(proj.StabilityScore + kv.Value, 0, 100); break;
                case "network": if (proj != null) proj.NetworkScore = Mathf.Clamp(proj.NetworkScore + kv.Value, 0, 100); break;
                case "progress": progressChange = kv.Value / 100f; break;
            }
        }

        if (trustChange != 0 && devMgr != null)
            devMgr.PlayerTrust = Mathf.Clamp(devMgr.PlayerTrust + trustChange, 0, 100);

        if (opt.ReputationChange != 0 && devMgr != null)
            devMgr.PublisherReputation = Mathf.Clamp(devMgr.PublisherReputation + opt.ReputationChange / 100f, 0, 1);

        proj?.DevLog.Add(Loc.TrF("crisis.choice_log", Loc.Tr(crisis.TitleKey), Loc.Tr(opt.LabelKey)));
        if (proj.IsReleased && progressChange != 0)
            proj.Sales = (int)Math.Clamp(proj.Sales * (1d + progressChange), 0, int.MaxValue);
        else if (progressChange > 0)
            _devMgr.CreditProductionProgress(proj, progressChange);
        else if (progressChange < 0)
            proj.DevProgress = Mathf.Max(0, proj.DevProgress + progressChange);
        ModAPI.FireHooks(ModAPI.GameHook.AfterCrisisChoice);

        // 触发下一事件
        if (!string.IsNullOrEmpty(opt.NextEventId))
        {
            var pool = GetCrisisPool();
            var next = pool.Find(c => c.Id == opt.NextEventId);
            if (next != null && CanAffectProject(next, proj, scheduling: true) && !_triggeredEvents.Contains(CrisisKey(next.Id, proj)) &&
                !_pendingEvents.Any(pending => pending.crisis.Id == next.Id && pending.proj == proj))
            {
                _pendingEvents.Add((next, proj, _gm.GameMonth + next.DelayMonths));
            }
        }
        return true;
    }

    public List<string> GetTriggeredEvents() => _triggeredEvents.ToList();
    public void SetTriggeredEvents(List<string> events) { _triggeredEvents = new HashSet<string>(events); }
}
