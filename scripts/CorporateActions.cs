using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;

/// <summary>
/// 商战攻击系统 — 玩家可主动对AI工作室采取攻击行动
/// </summary>
public class CorporateActions
{
    internal const int PriceWarReleases = 3, PriceWarCutPercent = 20;
    private CompetitorAI _compAI;
    private GameManager _gm;
    private EmployeeManager _staff;

    public List<CorporateActionLog> ActionLogs { get; set; } = new();
    public Dictionary<ActionType, int> Cooldowns { get; set; } = new();  // ActionType → last used month

    public void Init(GameManager gm, CompetitorAI compAI) => Init(gm, compAI, restoringSave: false);

    internal void Init(GameManager gm, CompetitorAI compAI, bool restoringSave)
    {
        _gm = gm;
        _compAI = compAI;
        _staff = gm.GetNode<EmployeeManager>("EmployeeManager");
        // Normalize legacy or malformed records without freeing a roster slot.
        var month = ActionLogs.Where(log => log.Month == gm.GameMonth).ToArray();
        var used = new HashSet<int>();
        foreach (var log in month)
        {
            if (log.LeadId is int id && id > 0 && used.Add(id)) continue;
            var replacement = _staff.Employees.Select(employee => employee.Id).FirstOrDefault(id => used.Add(id));
            log.LeadId = replacement == 0 ? -1 : replacement;
        }
        // New-game/load binding runs after all issuers have been restored.
        compAI.RestoreCompanyMarket(gm.GameMonth);
        gm.MigratePopulationExchange(restoringSave);
        gm.RefreshDiplomats();
    }

    /// <summary>获取某行动的冷却剩余月数</summary>
    public int GetCooldownRemaining(ActionType type)
    {
        if (!Cooldowns.TryGetValue(type, out int lastUsed)) return 0;
        int cd = GetCooldownMonths(type);
        int elapsed = _gm.GameMonth - lastUsed;
        return Math.Max(0, cd - elapsed);
    }

    public int GetCooldownMonths(ActionType type) => type switch
    {
        ActionType.Poach => 3,
        ActionType.NegativePress => 2,
        ActionType.Lawsuit => 6,
        ActionType.HostileTakeover => 12,
        ActionType.PriceWar => 4,
        ActionType.ExclusiveDeal => 8,
        ActionType.IPDispute => 5,
        _ => 1
    };

    public int GetCost(ActionType type) => type switch
    {
        ActionType.Poach => 50_000,
        ActionType.NegativePress => 30_000,
        ActionType.Lawsuit => 200_000,
        ActionType.HostileTakeover => 1_000_000,
        ActionType.PriceWar => 100_000,
        ActionType.ExclusiveDeal => 300_000,
        ActionType.IPDispute => 80_000,
        _ => 10_000
    };

    public float GetBaseSuccessRate(ActionType type, AIStudio target)
    {
        float baseRate = type switch
        {
            ActionType.Poach => 0.55f,
            ActionType.NegativePress => 0.65f,
            ActionType.Lawsuit => 0.35f,
            ActionType.HostileTakeover => 0.15f,
            ActionType.PriceWar => 0.50f,
            ActionType.ExclusiveDeal => 0.40f,
            ActionType.IPDispute => 0.45f,
            _ => 0.5f
        };
        // 目标声誉越高越难
        baseRate -= target.Reputation / 200f;
        // 创始人赌博性格加成
        if (_gm.Founder?.Trait == FounderTrait.RiskTaker)
            baseRate += 0.15f;
        return Math.Clamp(baseRate, 0.05f, 0.95f);
    }

    internal int FailureLiability(ActionType type) => type is ActionType.Lawsuit or ActionType.ExclusiveDeal ? GetCost(type) / 2 : 0;

    internal IEnumerable<AIStudio> Targets => _compAI?.OperatingStudios
        .Where(studio => _gm.Endings?.IsRetained(studio.Name) != true) ?? Enumerable.Empty<AIStudio>();

    internal IEnumerable<Employee> AvailableLeads()
    {
        if (_staff == null) return Enumerable.Empty<Employee>();
        var assigned = ActionLogs.Where(log => log.Month == _gm.GameMonth).Select(log => log.LeadId).ToHashSet();
        if (assigned.Contains(-1)) return Enumerable.Empty<Employee>();
        return _staff.Employees.Where(e => ProjectLeads.Present(e) && !assigned.Contains(e.Id));
    }

    internal string LeadName(Employee lead) => lead.IsFounder && !string.IsNullOrWhiteSpace(_gm.Founder?.Name)
        ? _gm.Founder.Name : lead.DisplayName;

    internal string BlockReason(ActionType type, AIStudio target) => BlockReason(type, target, AvailableLeads().FirstOrDefault());

    internal string BlockReason(ActionType type, AIStudio target, Employee lead) =>
        BlockReason(type, target, lead != null && AvailableLeads().Contains(lead));

    internal string BlockReason(ActionType type, AIStudio target, bool hasLead)
    {
        if (!Enum.IsDefined(type) || target == null || _compAI == null || !Targets.Contains(target) ||
            (type == ActionType.HostileTakeover && !_gm.HasIndustryTakeoverIssuer(target) && _gm.Endings?.HasPendingTakeover == true))
            return Loc.Tr("corp.unavailable");
        if (type == ActionType.HostileTakeover && target.MarketStatus == StudioMarketStatus.Suspended) return target.MarketStatusLabel;
        if (UsesAcquisitionOffer(type, target))
            return target.IsListed ? _gm.IndustryTakeoverBlockReason(target) :
                Loc.UiText("向竞品集团的股东询价以收购私企", "Request a shareholder offer in Rival Groups to buy a private company");
        int cooldown = GetCooldownRemaining(type);
        if (cooldown > 0) return Loc.TrF("ui.cd_months", cooldown);
        if (type == ActionType.PriceWar && target.PriceWarReleasesLeft > 0)
            return Loc.TrF("corp.pricewar_active", target.PriceWarReleasesLeft, PriceWarCutPercent);
        if (type == ActionType.IPDispute && target.Releases.Count == 0) return Loc.Tr("corp.no_release");
        if (type == ActionType.Poach && (!_staff.CanAddPoachingCandidate || !_gm.HasTransferableRivalStaff(target))) return Loc.Tr("corp.unavailable");
        if (!hasLead) return Loc.Tr("corp.no_lead");
        int required = GetCost(type) + FailureLiability(type);
        return _gm.ResMgr.Money < required ? Loc.TrF("ui.need_money", required) : null;
    }

    internal bool UsesAcquisitionOffer(ActionType type, AIStudio target) =>
        type == ActionType.HostileTakeover && _gm.HasIndustryTakeoverIssuer(target);

    public bool Execute(ActionType type, AIStudio target) => Execute(type, target, IndustryReplay.For("corporate-actions"));
    public bool Execute(ActionType type, AIStudio target, Employee lead) => Execute(type, target, lead, IndustryReplay.For("corporate-actions"));

    internal bool Execute(ActionType type, AIStudio target, Random rng) =>
        Execute(type, target, AvailableLeads().FirstOrDefault(), rng);

    internal bool Execute(ActionType type, AIStudio target, Employee lead, Random rng)
    {
        if (BlockReason(type, target, lead) != null) return false;
        if (UsesAcquisitionOffer(type, target)) return _gm.OpenIndustryHostileAcquisition(target);
        bool success = rng.NextDouble() < GetBaseSuccessRate(type, target);
        int payment = GetCost(type) + (success ? 0 : FailureLiability(type));
        if (!_gm.ResMgr.SpendMoney(payment, $"corp_action_{type}", target.Name)) return false;

        Cooldowns[type] = _gm.GameMonth;
        string log;
        Color color;

        switch (type)
        {
            case ActionType.Poach:
                if (success && _staff.AddPoachingCandidate(target))
                {
                    target.Reputation = Math.Max(0, target.Reputation - 10);
                    log = Loc.TrF("corp.poach_ok", target.Name);
                    color = new Color(0.3f, 0.8f, 0.3f);
                }
                else
                {
                    target.Reputation = Math.Max(0, target.Reputation - 3);
                    log = Loc.TrF("corp.poach_fail", target.Name);
                    color = new Color(0.9f, 0.5f, 0.2f);
                }
                break;

            case ActionType.NegativePress:
                _gm.PublishPressPost(target.Name, success);
                if (success)
                {
                    target.Reputation = Math.Max(0, target.Reputation - 8);
                    log = Loc.TrF("corp.press_ok", target.Name);
                    color = new Color(0.3f, 0.8f, 0.3f);
                }
                else
                {
                    // 被识破反噬
                    var devMgr = _gm.GetNode<GameDevManager>("GameDevManager");
                    if (devMgr != null) devMgr.PublisherReputation = Math.Max(0, devMgr.PublisherReputation - 0.1f);
                    log = Loc.TrF("interface.corp.press_fail", target.Name);
                    color = new Color(0.9f, 0.3f, 0.3f);
                }
                break;

            case ActionType.Lawsuit:
                if (success)
                {
                    target.EmployeeCount = Math.Max(1, target.EmployeeCount - 2);
                    target.Reputation = Math.Max(0, target.Reputation - 15);
                    log = Loc.TrF("corp.sue_ok", target.Name);
                    color = new Color(0.3f, 0.8f, 0.3f);
                }
                else
                {
                    log = Loc.TrF("interface.corp.sue_fail", target.Name);
                    color = new Color(0.9f, 0.3f, 0.3f);
                }
                break;

            case ActionType.HostileTakeover:
                if (success)
                {
                    // 收购后由玩家选择保留品牌或并入工作室。
                    var devMgr = _gm.GetNode<GameDevManager>("GameDevManager");
                    if (devMgr != null) devMgr.PublisherReputation = Math.Min(1f, devMgr.PublisherReputation + 0.1f);
                    _gm.Endings.SetTakeoverTarget(target);
                    _gm.Endings.ShowTakeoverDecision();
                    log = Loc.TrF("ending.takeover_approved", target.Name);
                    color = new Color(1f, 0.85f, 0.1f);
                }
                else
                {
                    log = Loc.TrF("interface.corp.takeover_fail", target.Name);
                    color = new Color(0.9f, 0.3f, 0.3f);
                }
                break;

            case ActionType.PriceWar:
                if (success)
                {
                    target.PriceWarReleasesLeft = PriceWarReleases;
                    target.Reputation = Math.Max(0, target.Reputation - 12);
                    log = Loc.TrF("corp.pricewar_ok", target.Name, PriceWarReleases, PriceWarCutPercent);
                    color = new Color(0.3f, 0.8f, 0.3f);
                }
                else
                {
                    // 失败：我方声誉受损
                    _gm.GetNode<GameDevManager>("GameDevManager").PublisherReputation = Math.Max(0, _gm.GetNode<GameDevManager>("GameDevManager").PublisherReputation - 0.08f);
                    log = Loc.TrF("interface.corp.pricewar_fail", target.Name);
                    color = new Color(0.9f, 0.3f, 0.3f);
                }
                break;

            case ActionType.ExclusiveDeal:
                if (success)
                {
                    target.EmployeeCount = Math.Max(1, target.EmployeeCount - 1);
                    target.Reputation = Math.Max(0, target.Reputation - 10);
                    var edm = _gm.GetNode<GameDevManager>("GameDevManager");
                    if (edm != null) edm.PublisherReputation = Math.Min(1f, edm.PublisherReputation + 0.05f);
                    log = Loc.TrF("corp.exclusive_ok", target.Name);
                    color = new Color(0.3f, 0.8f, 0.3f);
                }
                else
                {
                    log = Loc.TrF("interface.corp.exclusive_fail", target.Name);
                    color = new Color(0.9f, 0.3f, 0.3f);
                }
                break;

            case ActionType.IPDispute:
                if (success)
                {
                    // IP纠纷胜诉：目标被迫下架一款游戏
                    if (target.Releases.Count > 0)
                    {
                        var removed = target.Releases[^1];
                        if (removed.MarketSales != null) target.DelistedSales[removed.WorkSerial] = new(removed.Name, removed.ReleaseMonth, removed.ProductionCost, removed.MarketSales);
                        target.Releases.RemoveAt(target.Releases.Count - 1);
                        target.Reputation = Math.Max(0, target.Reputation - 15);
                    }
                    log = Loc.TrF("corp.ip_ok", target.Name);
                    color = new Color(0.3f, 0.8f, 0.3f);
                }
                else
                {
                    // 败诉：我方赔偿
                    _gm.GetNode<GameDevManager>("GameDevManager").PublisherReputation = Math.Max(0, _gm.GetNode<GameDevManager>("GameDevManager").PublisherReputation - 0.1f);
                    log = Loc.TrF("interface.corp.ip_fail", target.Name);
                    color = new Color(0.9f, 0.3f, 0.3f);
                }
                break;

            default:
                return false;
        }

        ActionLogs.Add(new CorporateActionLog
        {
            Month = _gm.GameMonth,
            Type = type,
            TargetName = target.Name,
            Success = success,
            LeadId = lead.Id,
            Description = Loc.TrF("corp.led_action", LeadName(lead), log)
        });

        Services.AchievementManager?.TrackAttack();
        _gm.ShowToast(success ? Loc.Tr("corp.success") : Loc.Tr("corp.failed"), log, color);
        return true;
    }

    public Dictionary<string, object> Serialize()
    {
        return new()
        {
            ["logs"] = ActionLogs.Select(l => (object)new Dictionary<string, object>
            {
                ["month"] = l.Month,
                ["type"] = l.Type.ToString(),
                ["leadId"] = l.LeadId,
                ["target"] = l.TargetName,
                ["success"] = l.Success,
                ["desc"] = l.Description
            }).ToList(),
            ["cooldowns"] = Cooldowns.ToDictionary(kv => kv.Key.ToString(), kv => (object)kv.Value)
        };
    }

    public static CorporateActions Deserialize(Dictionary<string, object> data) => Deserialize(JsonSerializer.SerializeToElement(data));

    internal static CorporateActions Deserialize(JsonElement data)
    {
        var actions = new CorporateActions();
        if (data.TryGetProperty("logs", out var logs))
        {
            foreach (var item in logs.EnumerateArray())
            {
                actions.ActionLogs.Add(new CorporateActionLog
                {
                    Month = item.TryGetProperty("month", out var month) ? month.GetInt32() : 0,
                    LeadId = item.TryGetProperty("leadId", out var lead) && lead.ValueKind == JsonValueKind.Number ? lead.GetInt32() : null,
                    Type = item.TryGetProperty("type", out var type) && Enum.TryParse<ActionType>(type.GetString(), out var action) ? action : ActionType.Poach,
                    TargetName = item.TryGetProperty("target", out var target) ? target.GetString() ?? "" : "",
                    Success = item.TryGetProperty("success", out var success) && success.GetBoolean(),
                    Description = item.TryGetProperty("desc", out var desc) ? desc.GetString() ?? "" : ""
                });
            }
        }
        if (data.TryGetProperty("cooldowns", out var cooldowns))
        {
            foreach (var prop in cooldowns.EnumerateObject())
                if (Enum.TryParse<ActionType>(prop.Name, out var type)) actions.Cooldowns[type] = prop.Value.GetInt32();
        }
        return actions;
    }
}

public enum ActionType
{
    Poach,          // 挖角
    NegativePress,  // 负面新闻
    Lawsuit,        // 专利诉讼
    HostileTakeover,// 恶意收购
    PriceWar,       // 价格战
    ExclusiveDeal,  // 独占协议
    IPDispute       // IP授权纠纷
}

public class CorporateActionLog
{
    public int Month { get; set; }
    public ActionType Type { get; set; }
    public int? LeadId { get; set; }
    public string TargetName { get; set; } = "";
    public bool Success { get; set; }
    public string Description { get; set; } = "";
}
