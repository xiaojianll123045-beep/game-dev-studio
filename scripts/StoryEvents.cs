using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

/// <summary>
/// 发售日事件 + 内部冲突 + 灵感碎片 + 竞争对手交互 — 统一的"故事发生器"
/// </summary>
public partial class StoryEvents : Node
{
    private GameManager _gm;
    private ResourceManager _res;
    private EmployeeManager _empMgr;
    private TeamManager _teamMgr;
    private CompetitorAI _compAI;

    // 已触发的事件ID（避免重复）
    private HashSet<string> _triggeredEvents = new();
    /// <summary>存档用：获取已触发事件列表</summary>
    public List<string> GetTriggeredEvents() => _triggeredEvents.ToList();
    /// <summary>存档用：恢复已触发事件列表</summary>
    public void SetTriggeredEvents(List<string> events) { _triggeredEvents = new HashSet<string>(events); }
    // 灵感碎片库存
    public List<InspirationFragment> Fragments { get; private set; } = new();
    // 行业动态记录
    public List<string> IndustryFeed { get; private set; } = new();

    public override void _Ready()
    {
        // This child is ready before the current scene registers its global services.
        _gm = GetParent<GameManager>();
        _res = _gm.GetNode<ResourceManager>("ResourceManager");
        _empMgr = _gm.GetNode<EmployeeManager>("EmployeeManager");
        _teamMgr = _gm.GetNode<TeamManager>("TeamManager");
        _compAI = _gm.GetNode<CompetitorAI>("CompetitorAI");
    }

    // ══════════════════ P0: 发售日事件池 ══════════════════

    public string PickReleaseEvent(GameProject proj, GameDevManager devMgr)
    {
        var pool = new List<(string id, string title, string desc, Action onA, Action onB, Action onC,
            string optA, string optB, string optC)>();

        // 1. 服务器崩溃
        if (proj.Sales > 50000 && !_triggeredEvents.Contains("server_crash"))
            pool.Add(("server_crash", "🔥 " + Loc.Tr("crisis.server_crash_title"), Loc.TrF("sim.release.server_crash.desc", proj.Name),
                () => { _res.SpendMoney(50000, "emergency"); proj.Sales = (int)(proj.Sales * 1.05f); proj.DevLog.Add(Loc.Tr("sim.release.server_crash.logA")); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.server_crash.logB")); proj.Sales = (int)(proj.Sales * 0.95f); },
                () => { proj.Sales = (int)(proj.Sales * 0.85f); proj.DevLog.Add(Loc.Tr("sim.release.server_crash.logC")); },
                Loc.Tr("sim.release.server_crash.optA"), Loc.Tr("sim.release.server_crash.optB"), Loc.Tr("sim.release.server_crash.optC")));

        // 2. 媒体评分争议
        if (proj.FinalScore >= 70 && proj.FinalScore <= 85 && !_triggeredEvents.Contains("review_war"))
            pool.Add(("review_war", Loc.Tr("sim.release.review_war.title"), Loc.TrF("sim.release.review_war.desc", proj.Name),
                () => { if (_res.SpendMoney(30000, "pr")) { proj.FinalScore = Mathf.Min(100, proj.FinalScore + 3); proj.DevLog.Add(Loc.Tr("sim.release.review_war.logA")); } },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.review_war.logB")); proj.FinalScore = Mathf.Min(100, proj.FinalScore + 1); },
                null, Loc.Tr("sim.release.review_war.optA"), Loc.Tr("sim.release.review_war.logB"), Loc.Tr("evt.crack_mock.optC")));

        // 3. 首日补丁危机
        if (proj.BugCount > 30 && !_triggeredEvents.Contains("day1_patch"))
            pool.Add(("day1_patch", Loc.Tr("sim.release.day1_patch.title"), Loc.TrF("sim.release.day1_patch.desc", proj.Name, proj.BugCount),
                () => { proj.BugCount = Math.Max(0, proj.BugCount - 20); proj.DevLog.Add(Loc.Tr("sim.release.day1_patch.logA")); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.day1_patch.logB")); proj.Sales = (int)(proj.Sales * 0.92f); },
                () => { proj.Sales = (int)(proj.Sales * 0.80f); proj.DevLog.Add(Loc.Tr("sim.release.day1_patch.logC")); },
                Loc.Tr("sim.release.day1_patch.optA"), Loc.Tr("sim.release.day1_patch.optB"), Loc.Tr("sim.release.day1_patch.optC")));

        // 4. 盗版泄露
        if (!_triggeredEvents.Contains("piracy"))
            pool.Add(("piracy", Loc.Tr("sim.release.piracy.title"), Loc.TrF("sim.release.piracy.desc", proj.Name),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.piracy.logA")); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.piracy.logB")); proj.Sales = (int)(proj.Sales * 0.92f); },
                () => { proj.Sales = (int)(proj.Sales * 0.90f); proj.DevLog.Add(Loc.Tr("sim.release.piracy.logC")); },
                Loc.Tr("sim.release.piracy.optA"), Loc.Tr("sim.release.piracy.optB"), Loc.Tr("sim.release.piracy.optC")));

        // 5. 年度游戏提名
        if (proj.FinalScore >= 85 && !_triggeredEvents.Contains("goty_nom"))
            pool.Add(("goty_nom", Loc.Tr("sim.release.goty_nom.title"), Loc.TrF("sim.release.goty_nom.desc", proj.Name),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.goty_nom.logA")); proj.Sales = (int)(proj.Sales * 1.1f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.goty_nom.logB")); proj.Sales = (int)(proj.Sales * 1.04f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.goty_nom.logC")); },
                Loc.Tr("sim.release.goty_nom.optA"), Loc.Tr("sim.release.goty_nom.optB"), Loc.Tr("sim.release.goty_nom.optC")));

        // 6. 玩家退款潮
        if (proj.FinalScore < 65 && !_triggeredEvents.Contains("refund_wave"))
            pool.Add(("refund_wave", Loc.Tr("sim.release.refund_wave.title"), Loc.Tr("sim.release.refund_wave.desc"),
                () => { proj.Revenue = (int)(proj.Revenue * 0.7f); proj.DevLog.Add(Loc.Tr("sim.release.refund_wave.logA")); },
                () => { proj.Revenue = (int)(proj.Revenue * 0.85f); proj.DevLog.Add(Loc.Tr("sim.release.refund_wave.logB")); },
                () => { proj.Revenue = (int)(proj.Revenue * 0.55f); proj.Sales = (int)(proj.Sales * 0.85f); proj.DevLog.Add(Loc.Tr("sim.release.refund_wave.logC")); },
                Loc.Tr("sim.release.refund_wave.optA"), Loc.Tr("sim.release.refund_wave.logB"), Loc.Tr("sim.release.refund_wave.optC")));

        // 7. 主播合作
        if (proj.FinalScore >= 75 && !_triggeredEvents.Contains("streamer"))
            pool.Add(("streamer", Loc.Tr("sim.release.streamer.title"), Loc.TrF("sim.release.streamer.desc", proj.Name),
                () => { proj.Sales = (int)(proj.Sales * 1.1f); proj.DevLog.Add(Loc.Tr("sim.release.streamer.logA")); },
                () => { if (_res?.SpendMoney(20000, "marketing") == true) proj.RecordMarketingSpend(20000); proj.Sales = (int)(proj.Sales * 1.15f); proj.DevLog.Add(Loc.Tr("sim.release.streamer.logB")); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.streamer.logC")); },
                Loc.Tr("sim.release.streamer.optA"), Loc.Tr("sim.release.streamer.optB"), Loc.Tr("popup.fan_ignore")));

        // 8. 跨平台移植需求
        if (proj.Sales > 20000 && !_triggeredEvents.Contains("port_req") && devMgr.NextPortPlatform(proj) is { } portTarget)
            pool.Add(("port_req", Loc.Tr("dev.port_event"), Loc.TrF("dev.port_request", proj.Name, portTarget.Name()),
                () => {
                    if (devMgr.NextPortPlatform(proj) != portTarget || devMgr.CreatePostReleaseContent(proj, PostReleaseType.Port) == null)
                        _gm.ShowToast(Loc.Tr("dev.port_event"), Loc.Tr("dev.port_failed"), Theme.Danger);
                }, () => { }, null, Loc.TrF("dev.port_order", GameDevManager.GetPostReleaseCost(PostReleaseType.Port, proj)),
                Loc.Tr("dev.port_decline"), null));

        // 9. 社区模组
        if (!_triggeredEvents.Contains("modding"))
            pool.Add(("modding", Loc.Tr("sim.release.modding.title"), Loc.TrF("sim.release.modding.desc", proj.Name),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.modding.logA")); proj.Sales = (int)(proj.Sales * 1.08f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.modding.logB")); proj.Sales = (int)(proj.Sales * 0.95f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.modding.logC")); if (_res != null) _res.EarnMoney(30000, "mod_workshop"); },
                Loc.Tr("sim.release.modding.optA"), Loc.Tr("sim.release.modding.optB"), Loc.Tr("sim.release.modding.optC")));

        // 10. DLC路线图
        if (proj.FinalScore >= 80 && !_triggeredEvents.Contains("dlc_plan"))
            pool.Add(("dlc_plan", Loc.Tr("sim.release.dlc_plan.title"), Loc.TrF("sim.release.dlc_plan.desc", proj.Name),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.dlc_plan.logA")); proj.Sales = (int)(proj.Sales * 1.05f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.dlc_plan.logB")); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.dlc_plan.logC")); },
                Loc.Tr("sim.release.dlc_plan.optA"), Loc.Tr("sim.release.dlc_plan.logB"), Loc.Tr("sim.release.dlc_plan.logC")));

        // 11. 引擎反噬
        if (_compAI != null && proj.SynergyBonus > 0)
        {
            var buyer = _compAI.Studios.FirstOrDefault(s => s.HasPlayerEngine);
            if (buyer != null && !_triggeredEvents.Contains("engine_backlash"))
                pool.Add(("engine_backlash", Loc.Tr("sim.release.engine_backlash.title"), Loc.TrF("sim.release.engine_backlash.desc", buyer.Name),
                    () => { proj.DevLog.Add(Loc.Tr("sim.release.engine_backlash.logA")); proj.Sales = (int)(proj.Sales * 0.90f); },
                    null, null, Loc.Tr("sim.release.engine_backlash.optA"), null, null));
        }

        // 12. 加班抗议
        if (!_triggeredEvents.Contains("crunch_protest"))
            pool.Add(("crunch_protest", Loc.Tr("sim.release.crunch_protest.title"), Loc.Tr("sim.release.crunch_protest.desc"),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.crunch_protest.logA")); proj.MarketingHype = Mathf.Max(0, proj.MarketingHype - 5); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.crunch_protest.logB")); proj.BugCount = Math.Max(0, proj.BugCount + 5); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.crunch_protest.logC")); if (_res != null) _res.SpendMoney(20000, "salary"); proj.Sales = (int)(proj.Sales * 1.03f); },
                Loc.Tr("sim.release.crunch_protest.optA"), Loc.Tr("sim.release.crunch_protest.optB"), Loc.Tr("sim.release.crunch_protest.optC")));

        // 13–50+ 高批量新事件
        ReleaseEvents_GeneratePool(pool, proj, devMgr);

        // Mod 自定义发售事件
        var rng = new Random();
        foreach (var dict in EventModDB.CustomEvents)
        {
            if (dict.TryGetValue("id", out var idEl) && dict.TryGetValue("title", out var titleEl)
                && dict.TryGetValue("description", out var descEl) && !_triggeredEvents.Contains($"mod_release_{idEl}"))
            {
                string evtId = idEl.GetString();
                string evtTitle = titleEl.GetString();
                string evtDesc = descEl.GetString();
                pool.Add((evtId, evtTitle, evtDesc,
                    () => { ModAPI.ProcessEventCallbacks(evtId); },
                    () => { ModAPI.ProcessEventCallbacks(evtId); },
                    () => { ModAPI.ProcessEventCallbacks(evtId); },
                    Loc.Tr("dlg.confirm"), Loc.Tr("popup.fan_ignore"), null));
            }
        }

        pool.RemoveAll(evt => !HostingAllows(evt.id, proj));
        if (pool.Count == 0) return null;

        var evt = pool[new Random().Next(pool.Count)];
        if (evt.id == "streamer_meme")
        {
            proj.LaunchBugEventTriggered = true;
            proj.StreamerMemeDecisionPending = true;
            QueueStreamerMemeDecision(proj);
            return Loc.Tr("evt.streamer_meme.title");
        }
        _triggeredEvents.Add(evt.id);

        if (_gm != null && GodotObject.IsInstanceValid(_gm))
        {
            Action AfterChoice(Action apply) => () => {
                if (!HostingAllows(evt.id, proj)) return;
                apply?.Invoke();
                Services.AchievementManager?.OnReleaseSalesChanged(proj);
            };
            if (evt.optC != null)
                _gm.ShowTriChoicePopup(evt.title, evt.desc, evt.optA, evt.optB, evt.optC, AfterChoice(evt.onA), AfterChoice(evt.onB), AfterChoice(evt.onC), new Color(0.9f, 0.5f, 0.2f));
            else
                _gm.ShowChoicePopup(evt.title, evt.desc, evt.optA, evt.optB, AfterChoice(evt.onA), AfterChoice(evt.onB), new Color(0.9f, 0.5f, 0.2f));
        }

        return evt.title;
    }

    private static bool HostingAllows(string eventId, GameProject project) => eventId switch
    {
        "server_crash" => Services.ServerManager?.WouldOverload(project) == true,
        "ddos" or "crossplay" or "green_game" => Services.ServerManager?.CanHost(project) == true,
        _ => true,
    };

    // ══════════════════ P0 扩展：大批量发售日事件生成器 ══════════════════

    internal void RestoreReleaseDecisions(GameDevManager devMgr)
    {
        foreach (var project in devMgr.CompletedProjects.Where(project => project.StreamerMemeDecisionPending))
            QueueStreamerMemeDecision(project);
    }

    private void QueueStreamerMemeDecision(GameProject project)
    {
        if (!GodotObject.IsInstanceValid(_gm)) return;
        var dev = _gm.GetNode<GameDevManager>("GameDevManager");
        bool IsPending() => project.StreamerMemeDecisionPending && project.IsReleased &&
            dev.CompletedProjects.Contains(project);

        GameManager.StudioEventOption Choice(string suffix, string log, float salesMultiplier, Action extra = null) =>
            new(Loc.Tr("evt.streamer_meme.opt" + suffix), () =>
            {
                if (!IsPending()) return false;
                project.StreamerMemeDecisionPending = false;
                project.Sales = (int)(project.Sales * salesMultiplier);
                project.DevLog.Add(log);
                extra?.Invoke();
                Services.AchievementManager?.OnReleaseSalesChanged(project);
                return true;
            });

        _gm.QueueStudioEvent($"story:streamer_meme:{dev.CompletedProjects.IndexOf(project)}", IsPending,
            Loc.Tr("evt.streamer_meme.title"), Loc.TrF("evt.streamer_meme.desc", project.Name), Theme.Warning,
            Choice("A", Loc.Tr("sim.release.streamer_meme.logA"), 1.08f,
                () => _gm.GetNodeOrNull<FanManager>("FanManager")?.ChangeFans(casual: 500)),
            Choice("B", Loc.Tr("sim.release.streamer_meme.logB"), 1.02f,
                () => project.BugCount = Mathf.Max(0, project.BugCount - 3)),
            Choice("C", Loc.Tr("sim.release.streamer_meme.logC"), 0.85f));
    }

    private void ReleaseEvents_GeneratePool(List<(string id, string title, string desc, Action onA, Action onB, Action onC, string optA, string optB, string optC)> pool, GameProject proj, GameDevManager devMgr)
    {
        var rng = new Random();
        var fanMgr = _gm?.GetNodeOrNull<FanManager>("FanManager");

        // 13–25 国际化发售事件
        if (!_triggeredEvents.Contains("colorblind"))
            pool.Add(("colorblind", Loc.Tr("evt.colorblind.title"), Loc.TrF("evt.colorblind.desc", proj.Name),
                () => { proj.DevLog.Add(Loc.Tr("evt.colorblind.logA")); proj.Sales = (int)(proj.Sales * 1.04f); if (fanMgr != null) fanMgr.ChangeFans(casual: 200); },
                () => { proj.DevLog.Add(Loc.Tr("evt.colorblind.logB")); proj.Sales = (int)(proj.Sales * 1.01f); },
                () => { proj.DevLog.Add(Loc.Tr("evt.colorblind.logC")); proj.Sales = (int)(proj.Sales * 0.96f); },
                Loc.Tr("evt.colorblind.optA"), Loc.Tr("evt.colorblind.optB"), Loc.Tr("evt.colorblind.optC")));
        if (proj.FinalScore >= 75 && !_triggeredEvents.Contains("speedrun"))
            pool.Add(("speedrun", Loc.Tr("evt.speedrun.title"), Loc.TrF("evt.speedrun.desc", proj.Name),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.speedrun.logA")); proj.BugCount = Mathf.Max(0, proj.BugCount - 5); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.speedrun.logB")); proj.Sales = (int)(proj.Sales * 1.02f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.speedrun.logC")); proj.Sales = (int)(proj.Sales * 0.93f); },
                Loc.Tr("evt.speedrun.optA"), Loc.Tr("evt.speedrun.optB"), Loc.Tr("evt.speedrun.optC")));
        if (proj.FinalScore >= 60 && !_triggeredEvents.Contains("cultural"))
            pool.Add(("cultural", Loc.Tr("evt.cultural.title"), Loc.TrF("evt.cultural.desc", proj.Name),
                () => { if (_res != null) _res.SpendMoney(40000, "pr"); proj.DevLog.Add(Loc.Tr("sim.release.cultural.logA")); proj.Sales = (int)(proj.Sales * 1.06f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.cultural.logB")); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.cultural.logC")); proj.Sales = (int)(proj.Sales * 0.88f); },
                Loc.Tr("evt.cultural.optA"), Loc.Tr("evt.cultural.optB"), Loc.Tr("evt.cultural.optC")));
        if (proj.FinalScore >= 70 && !_triggeredEvents.Contains("level_editor"))
            pool.Add(("level_editor", Loc.Tr("evt.level_editor.title"), Loc.TrF("evt.level_editor.desc", proj.Name),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.level_editor.logA")); proj.Sales = (int)(proj.Sales * 1.05f); if (fanMgr != null) fanMgr.ChangeFans(diehard: 100); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.level_editor.logB")); proj.Sales = (int)(proj.Sales * 1.02f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.level_editor.logC")); proj.Sales = (int)(proj.Sales * 0.90f); },
                Loc.Tr("evt.level_editor.optA"), Loc.Tr("evt.level_editor.optB"), Loc.Tr("evt.level_editor.optC")));
        if (proj.FinalScore >= 65 && !_triggeredEvents.Contains("ost_req"))
            pool.Add(("ost_req", Loc.Tr("evt.ost_req.title"), Loc.TrF("evt.ost_req.desc", proj.Name),
                () => { if (_res != null) _res.SpendMoney(15000, "production"); proj.DevLog.Add(Loc.Tr("sim.release.ost_req.logA")); if (_res != null) _res.EarnMoney(50000, "ost"); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.ost_req.logB")); if (fanMgr != null) fanMgr.ChangeFans(diehard: 150); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.ost_req.logC")); proj.Sales = (int)(proj.Sales * 0.97f); },
                Loc.Tr("evt.ost_req.optA"), Loc.Tr("evt.ost_req.optB"), Loc.Tr("evt.ost_req.optC")));
        if (proj.FinalScore >= 80 && !_triggeredEvents.Contains("review_bomb"))
            pool.Add(("review_bomb", Loc.Tr("evt.review_bomb.title"), Loc.TrF("evt.review_bomb.desc", proj.Name),
                () => { if (_res != null) _res.SpendMoney(80000, "pr"); proj.DevLog.Add(Loc.Tr("sim.release.review_bomb.logA")); proj.Sales = (int)(proj.Sales * 1.03f); if (fanMgr != null) fanMgr.ChangeFans(casual: 300); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.review_bomb.logB")); if (fanMgr != null) fanMgr.ChangeFans(diehard: 50); proj.Sales = (int)(proj.Sales * 0.95f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.review_bomb.logC")); proj.Sales = (int)(proj.Sales * 0.90f); },
                Loc.Tr("evt.review_bomb.optA"), Loc.Tr("evt.review_bomb.optB"), Loc.Tr("evt.review_bomb.optC")));
        if (proj.Sales > 30000 && !_triggeredEvents.Contains("humble_bundle"))
            pool.Add(("humble_bundle", Loc.Tr("evt.humble_bundle.title"), Loc.TrF("evt.humble_bundle.desc", proj.Name),
                () => { if (_res != null) _res.EarnMoney(30000, "bundle"); proj.DevLog.Add(Loc.Tr("sim.release.humble_bundle.logA")); if (fanMgr != null) fanMgr.ChangeFans(casual: 500); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.humble_bundle.logB")); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.humble_bundle.logC")); if (_res != null) _res.EarnMoney(50000, "bundle"); if (fanMgr != null) fanMgr.ChangeFans(casual: 800); },
                Loc.Tr("evt.humble_bundle.optA"), Loc.Tr("evt.humble_bundle.optB"), Loc.Tr("evt.humble_bundle.optC")));
        if (proj.FinalScore >= 80 && !_triggeredEvents.Contains("year_end_list"))
            pool.Add(("year_end_list", Loc.Tr("evt.year_end_list.title"), Loc.TrF("evt.year_end_list.desc", proj.Name),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.year_end_list.logA")); if (_res?.SpendMoney(30000, "marketing") == true) proj.RecordMarketingSpend(30000); proj.Sales = (int)(proj.Sales * 1.12f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.year_end_list.logB")); proj.Sales = (int)(proj.Sales * 1.05f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.year_end_list.logC")); },
                Loc.Tr("evt.year_end_list.optA"), Loc.Tr("evt.year_end_list.optB"), Loc.Tr("evt.year_end_list.optC")));
        if (!_triggeredEvents.Contains("engine_license"))
            pool.Add(("engine_license", Loc.Tr("evt.engine_license.title"), Loc.Tr("evt.engine_license.desc"),
                () => { if (_res != null) _res.EarnMoney(200000, "engine_license"); proj.DevLog.Add(Loc.Tr("sim.release.engine_license.logA")); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.engine_license.logB")); if (fanMgr != null) fanMgr.ChangeFans(diehard: 200); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.engine_license.logC")); },
                Loc.Tr("evt.engine_license.optA"), Loc.Tr("evt.engine_license.optB"), Loc.Tr("evt.engine_license.optC")));
        if (proj.Sales > 100000 && !_triggeredEvents.Contains("acquisition"))
            pool.Add(("acquisition", Loc.Tr("evt.acquisition.title"), Loc.TrF("evt.acquisition.desc", proj.Name),
                () => { if (_res != null) _res.EarnMoney(5000000, "acquisition"); proj.DevLog.Add(Loc.Tr("sim.release.acquisition.logA")); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.acquisition.logB")); if (fanMgr != null) fanMgr.ChangeFans(diehard: 300); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.acquisition.logC")); if (_res != null) _res.EarnMoney(2000000, "acquisition"); proj.DevLog.Add(Loc.Tr("sim.release.acquisition.logD")); },
                Loc.Tr("evt.acquisition.optA"), Loc.Tr("evt.acquisition.optB"), Loc.Tr("evt.acquisition.optC")));
        if (proj.FinalScore >= 70 && !_triggeredEvents.Contains("education_use"))
            pool.Add(("education_use", Loc.Tr("evt.education_use.title"), Loc.TrF("evt.education_use.desc", proj.Name),
                () => { if (_res != null) _res.EarnMoney(20000, "education"); proj.DevLog.Add(Loc.Tr("sim.release.education_use.logA")); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.education_use.logB")); if (fanMgr != null) fanMgr.ChangeFans(casual: 300); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.education_use.logC")); },
                Loc.Tr("evt.education_use.optA"), Loc.Tr("evt.education_use.optB"), Loc.Tr("evt.education_use.optC")));
        if (proj.FinalScore >= 70 && !proj.LaunchBugEventTriggered)
            pool.Add(("streamer_meme", null, null, null, null, null, null, null, null));
        if (proj.Sales > 50000 && !_triggeredEvents.Contains("collector_edition"))
            pool.Add(("collector_edition", Loc.Tr("evt.collector_edition.title"), Loc.TrF("evt.collector_edition.desc", proj.Name),
                () => { if (_res != null) _res.SpendMoney(100000, "production"); if (_res != null) _res.EarnMoney(300000, "collector"); proj.DevLog.Add(Loc.Tr("sim.release.collector_edition.logA")); if (fanMgr != null) fanMgr.ChangeFans(diehard: 200); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.collector_edition.logB")); if (_res != null) _res.EarnMoney(80000, "deluxe"); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.collector_edition.logC")); },
                Loc.Tr("evt.collector_edition.optA"), Loc.Tr("evt.collector_edition.optB"), Loc.Tr("evt.collector_edition.optC")));

        // 26. 跨平台联机请求
        if (proj.Platform != Platform.All && !_triggeredEvents.Contains("crossplay"))
            pool.Add(("crossplay", Loc.Tr("evt.crossplay.title"), Loc.TrF("evt.crossplay.desc", proj.Name),
                () => { if (_res != null) _res.SpendMoney(120000, "dev"); proj.DevLog.Add(Loc.Tr("sim.release.crossplay.logA")); proj.Sales = (int)(proj.Sales * 1.15f); if (fanMgr != null) fanMgr.ChangeFans(casual: 500); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.crossplay.logB")); proj.Sales = (int)(proj.Sales * 1.03f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.crossplay.logC")); },
                Loc.Tr("evt.crossplay.optA"), Loc.Tr("evt.crossplay.optB"), Loc.Tr("evt.crossplay.optC")));

        // 27. 美术外包挖角
        if (!_triggeredEvents.Contains("art_poach"))
            pool.Add(("art_poach", Loc.Tr("evt.art_poach.title"), Loc.Tr("evt.art_poach.desc"),
                () => { if (_res != null) _res.SpendMoney(30000, "retain"); proj.DevLog.Add(Loc.Tr("sim.release.art_poach.logA")); proj.GraphicsScore += 3; },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.art_poach.logB")); proj.GraphicsScore -= 5; },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.art_poach.logC")); if (_res != null) _res.SpendMoney(50000, "training"); proj.DevLog.Add(Loc.Tr("sim.release.art_poach.logD")); },
                Loc.Tr("evt.art_poach.optA"), Loc.Tr("evt.art_poach.optB"), Loc.Tr("evt.art_poach.optC")));

        // 29. 游戏被知名网站评测
        if (proj.FinalScore >= 75 && !_triggeredEvents.Contains("major_review"))
            pool.Add(("major_review", Loc.Tr("evt.major_review.title"), Loc.TrF("evt.major_review.desc", proj.Name, proj.FinalScore.ToString("F0")),
                () => { if (_res != null) _res.SpendMoney(20000, "pr"); proj.DevLog.Add(Loc.Tr("sim.release.major_review.logA")); proj.Sales = (int)(proj.Sales * 1.10f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.major_review.logB")); proj.Sales = (int)(proj.Sales * 1.04f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.major_review.logC")); proj.Sales = (int)(proj.Sales * 0.92f); if (fanMgr != null) fanMgr.ChangeFans(casual: 200); },
                Loc.Tr("evt.major_review.optA"), Loc.Tr("evt.major_review.optB"), Loc.Tr("evt.major_review.optC")));

        // 30. 游戏电影改编权
        if (proj.FinalScore >= 85 && proj.Sales > 200000 && !_triggeredEvents.Contains("movie_deal"))
            pool.Add(("movie_deal", Loc.Tr("evt.movie_deal.title"), Loc.TrF("evt.movie_deal.desc", proj.Name),
                () => { if (_res != null) _res.EarnMoney(500000, "movie_rights"); proj.DevLog.Add(Loc.Tr("sim.release.movie_deal.logA")); if (fanMgr != null) fanMgr.ChangeFans(casual: 1000); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.movie_deal.logB")); if (fanMgr != null) fanMgr.ChangeFans(diehard: 200); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.movie_deal.logC")); if (_res != null) _res.EarnMoney(300000, "movie_rights"); proj.DevLog.Add(Loc.Tr("sim.release.movie_deal.logD")); },
                Loc.Tr("evt.movie_deal.optA"), Loc.Tr("evt.movie_deal.optB"), Loc.Tr("evt.movie_deal.optC")));

        // 31. 绿色游戏奖项
        if (!_triggeredEvents.Contains("green_game"))
            pool.Add(("green_game", Loc.Tr("evt.green_game.title"), Loc.TrF("evt.green_game.desc", proj.Name),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.green_game.logA")); if (fanMgr != null) fanMgr.ChangeFans(casual: 400); proj.Sales = (int)(proj.Sales * 1.03f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.green_game.logB")); if (fanMgr != null) fanMgr.ChangeFans(diehard: 50); },
                null, Loc.Tr("evt.green_game.optA"), Loc.Tr("evt.green_game.optB"), null));

        // 32. 游戏被博物馆收藏
        if (proj.FinalScore >= 85 && !_triggeredEvents.Contains("museum"))
            pool.Add(("museum", Loc.Tr("evt.museum.title"), Loc.TrF("evt.museum.desc", proj.Name),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.museum.logA")); if (fanMgr != null) fanMgr.ChangeFans(casual: 1000); proj.Sales = (int)(proj.Sales * 1.05f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.museum.logB")); },
                null, Loc.Tr("evt.museum.optA"), Loc.Tr("evt.museum.optB"), null));

        // 33. 开发者日志爆火
        if (!_triggeredEvents.Contains("devlog_viral"))
            pool.Add(("devlog_viral", Loc.Tr("evt.devlog_viral.title"), Loc.Tr("evt.devlog_viral.desc"),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.devlog_viral.logA")); if (fanMgr != null) fanMgr.ChangeFans(casual: 500); proj.MarketingHype = Mathf.Min(100, proj.MarketingHype + 10); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.devlog_viral.logB")); proj.Sales = (int)(proj.Sales * 1.02f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.devlog_viral.logC")); if (fanMgr != null) fanMgr.ChangeFans(diehard: 100); },
                Loc.Tr("evt.devlog_viral.optA"), Loc.Tr("evt.devlog_viral.optB"), Loc.Tr("evt.devlog_viral.optC")));

        // 34. 本地化需求爆发
        if (proj.Sales > 50000 && !_triggeredEvents.Contains("localization"))
            pool.Add(("localization", Loc.Tr("evt.localization.title"), Loc.Tr("evt.localization.desc"),
                () => { if (_res != null) _res.SpendMoney(60000, "localization"); proj.DevLog.Add(Loc.Tr("sim.release.localization.logA")); proj.Sales = (int)(proj.Sales * 1.20f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.localization.logB")); if (_res != null) _res.SpendMoney(25000, "localization"); proj.Sales = (int)(proj.Sales * 1.08f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.localization.logC")); },
                Loc.Tr("evt.localization.optA"), Loc.Tr("evt.localization.optB"), Loc.Tr("evt.localization.optC")));

        // 35. 游戏攻略书出版
        if (proj.FinalScore >= 70 && proj.Sales > 30000 && !_triggeredEvents.Contains("strategy_guide"))
            pool.Add(("strategy_guide", Loc.Tr("evt.strategy_guide.title"), Loc.TrF("evt.strategy_guide.desc", proj.Name),
                () => { if (_res != null) _res.EarnMoney(40000, "strategy_guide"); proj.DevLog.Add(Loc.Tr("sim.release.strategy_guide.logA")); if (fanMgr != null) fanMgr.ChangeFans(diehard: 100); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.strategy_guide.logB")); if (fanMgr != null) fanMgr.ChangeFans(diehard: 50); },
                null, Loc.Tr("evt.strategy_guide.optA"), Loc.Tr("evt.strategy_guide.optB"), null));

        // 36. 竞争对手抄袭
        if (proj.Sales > 80000 && !_triggeredEvents.Contains("clone_game"))
            pool.Add(("clone_game", Loc.Tr("evt.clone_game.title"), Loc.TrF("evt.clone_game.desc", proj.Name),
                () => { if (_res != null) _res.SpendMoney(50000, "legal"); proj.DevLog.Add(Loc.Tr("sim.release.clone_game.logA")); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.clone_game.logB")); if (fanMgr != null) fanMgr.ChangeFans(casual: 400); proj.Sales = (int)(proj.Sales * 1.03f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.clone_game.logC")); },
                Loc.Tr("evt.clone_game.optA"), Loc.Tr("evt.clone_game.optB"), Loc.Tr("evt.clone_game.optC")));

        // 37. 游戏更新被Steam推荐
        if (proj.FinalScore >= 70 && !_triggeredEvents.Contains("steam_feature"))
            pool.Add(("steam_feature", Loc.Tr("evt.steam_feature.title"), Loc.TrF("evt.steam_feature.desc", proj.Name),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.steam_feature.logA")); proj.Sales = (int)(proj.Sales * 1.18f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.steam_feature.logB")); proj.Sales = (int)(proj.Sales * 1.08f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.steam_feature.logC")); proj.Sales = (int)(proj.Sales * 1.03f); },
                Loc.Tr("evt.steam_feature.optA"), Loc.Tr("evt.steam_feature.optB"), Loc.Tr("evt.steam_feature.optC")));

        // 38. 游戏联动提议
        if (proj.FinalScore >= 75 && !_triggeredEvents.Contains("crossover"))
            pool.Add(("crossover", Loc.Tr("evt.crossover.title"), Loc.TrF("evt.crossover.desc", proj.Name),
                () => { if (_res != null) _res.SpendMoney(30000, "dev"); proj.DevLog.Add(Loc.Tr("sim.release.crossover.logA")); proj.Sales = (int)(proj.Sales * 1.10f); if (fanMgr != null) fanMgr.ChangeFans(casual: 500); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.crossover.logB")); },
                null, Loc.Tr("evt.crossover.optA"), Loc.Tr("evt.crossover.optB"), null));

        // 39. 游戏遭遇破解组嘲讽
        if (proj.Sales > 20000 && !_triggeredEvents.Contains("crack_mock"))
            pool.Add(("crack_mock", Loc.Tr("evt.crack_mock.title"), Loc.TrF("evt.crack_mock.desc", proj.Name),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.crack_mock.logA")); if (fanMgr != null) fanMgr.ChangeFans(diehard: 100); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.crack_mock.logB")); if (fanMgr != null) fanMgr.ChangeFans(casual: 500); proj.Sales = (int)(proj.Sales * 1.05f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.crack_mock.logC")); },
                Loc.Tr("evt.crack_mock.optA"), Loc.Tr("evt.crack_mock.optB"), Loc.Tr("evt.crack_mock.optC")));

        // 40. 玩家二创大赛
        if (proj.FinalScore >= 70 && !_triggeredEvents.Contains("fan_contest"))
            pool.Add(("fan_contest", Loc.Tr("evt.fan_contest.title"), Loc.TrF("evt.fan_contest.desc", proj.Name),
                () => { if (_res != null) _res.SpendMoney(10000, "community"); proj.DevLog.Add(Loc.Tr("sim.release.fan_contest.logA")); if (fanMgr != null) fanMgr.ChangeFans(casual: 600); fanMgr.ChangeFans(diehard: 100); proj.Sales = (int)(proj.Sales * 1.04f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.fan_contest.logB")); if (fanMgr != null) fanMgr.ChangeFans(casual: 200); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.fan_contest.logC")); if (fanMgr != null) fanMgr.CasualFans -= 200; },
                Loc.Tr("evt.fan_contest.optA"), Loc.Tr("evt.fan_contest.optB"), Loc.Tr("evt.fan_contest.optC")));

        // 41. 游戏被政客点名
        if (proj.FinalScore >= 70 && !_triggeredEvents.Contains("politician"))
            pool.Add(("politician", Loc.Tr("evt.politician.title"), Loc.TrF("evt.politician.desc", proj.Name),
                () => { if (_res != null) _res.SpendMoney(100000, "legal"); proj.DevLog.Add(Loc.Tr("sim.release.politician.logA")); if (fanMgr != null) fanMgr.ChangeFans(diehard: 500); proj.Sales = (int)(proj.Sales * 1.15f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.politician.logB")); proj.Sales = (int)(proj.Sales * 0.95f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.politician.logC")); proj.Sales = (int)(proj.Sales * 0.70f); },
                Loc.Tr("evt.politician.optA"), Loc.Tr("evt.politician.optB"), Loc.Tr("evt.politician.optC")));

        // 42. 游戏加入XGP/PS Plus
        if (proj.Sales > 50000 && !_triggeredEvents.Contains("subscription"))
            pool.Add(("subscription", Loc.Tr("evt.subscription.title"), Loc.TrF("evt.subscription.desc", proj.Name),
                () => { if (_res != null) _res.EarnMoney(200000, "subscription"); proj.DevLog.Add(Loc.Tr("sim.release.subscription.logA")); if (fanMgr != null) fanMgr.ChangeFans(casual: 2000); proj.Sales = (int)(proj.Sales * 0.6f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.subscription.logB")); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.subscription.logC")); if (_res != null) _res.EarnMoney(100000, "subscription"); },
                Loc.Tr("evt.subscription.optA"), Loc.Tr("evt.subscription.optB"), Loc.Tr("evt.subscription.optC")));

        // 43. 入选Steam大奖
        if (proj.FinalScore >= 80 && !_triggeredEvents.Contains("steam_award"))
            pool.Add(("steam_award", Loc.Tr("evt.steam_award.title"), Loc.TrF("evt.steam_award.desc", proj.Name),
                () => { if (_res?.SpendMoney(20000, "marketing") == true) proj.RecordMarketingSpend(20000); proj.DevLog.Add(Loc.Tr("sim.release.steam_award.logA")); proj.Sales = (int)(proj.Sales * 1.08f); if (fanMgr != null) fanMgr.ChangeFans(casual: 500); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.steam_award.logB")); proj.Sales = (int)(proj.Sales * 1.03f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.steam_award.logC")); },
                Loc.Tr("evt.steam_award.optA"), Loc.Tr("evt.steam_award.optB"), Loc.Tr("evt.steam_award.optC")));

        // 44. 游戏销量突破里程碑
        if (proj.Sales >= 1000000 && !_triggeredEvents.Contains("milestone_1m"))
            pool.Add(("milestone_1m", Loc.Tr("evt.milestone_1m.title"), Loc.TrF("evt.milestone_1m.desc", proj.Name),
                () => { if (_res != null) _res.SpendMoney(50000, "community"); proj.DevLog.Add(Loc.Tr("sim.release.milestone_1m.logA")); foreach (var e in _empMgr.Employees) e.Satisfaction = Mathf.Min(100, e.Satisfaction + 10); if (fanMgr != null) fanMgr.ChangeFans(casual: 1000); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.milestone_1m.logB")); if (fanMgr != null) fanMgr.ChangeFans(diehard: 150); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.milestone_1m.logC")); },
                Loc.Tr("evt.milestone_1m.optA"), Loc.Tr("evt.milestone_1m.optB"), Loc.Tr("evt.milestone_1m.optC")));

        // 45. 前员工指责游戏
        if (!_triggeredEvents.Contains("ex_employee"))
            pool.Add(("ex_employee", Loc.Tr("evt.ex_employee.title"), Loc.TrF("evt.ex_employee.desc", proj.Name),
                () => { if (_res != null) _res.SpendMoney(30000, "pr"); proj.DevLog.Add(Loc.Tr("sim.release.ex_employee.logA")); if (fanMgr != null) fanMgr.ChangeFans(casual: 200); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.ex_employee.logB")); proj.Sales = (int)(proj.Sales * 0.95f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.ex_employee.logC")); proj.Sales = (int)(proj.Sales * 0.92f); },
                Loc.Tr("evt.ex_employee.optA"), Loc.Tr("evt.ex_employee.optB"), Loc.Tr("evt.ex_employee.optC")));

        // 46. 游戏试玩版反馈爆炸
        if (!_triggeredEvents.Contains("demo_feedback"))
            pool.Add(("demo_feedback", Loc.Tr("evt.demo_feedback.title"), Loc.TrF("evt.demo_feedback.desc", proj.Name),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.demo_feedback.logA")); proj.GameplayScore += 2; proj.GraphicsScore += 1; proj.EstimatedMonths += 1; },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.demo_feedback.logB")); proj.GameplayScore += 1; },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.demo_feedback.logC")); proj.Sales = (int)(proj.Sales * 0.90f); },
                Loc.Tr("evt.demo_feedback.optA"), Loc.Tr("evt.demo_feedback.optB"), Loc.Tr("evt.demo_feedback.optC")));

        // 47. 玩家约战开发组
        if (!_triggeredEvents.Contains("dev_challenge"))
            pool.Add(("dev_challenge", Loc.Tr("evt.dev_challenge.title"), Loc.Tr("evt.dev_challenge.desc"),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.dev_challenge.logA")); if (fanMgr != null) fanMgr.ChangeFans(casual: 400); proj.Sales = (int)(proj.Sales * 1.03f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.dev_challenge.logB")); if (fanMgr != null) fanMgr.ChangeFans(diehard: 80); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.dev_challenge.logC")); },
                Loc.Tr("evt.dev_challenge.optA"), Loc.Tr("evt.dev_challenge.optB"), Loc.Tr("evt.dev_challenge.optC")));

        // 48. 游戏BUG反被利用为速通
        if (proj.BugCount > 20 && !_triggeredEvents.Contains("bug_speedrun"))
            pool.Add(("bug_speedrun", Loc.Tr("evt.bug_speedrun.title"), Loc.Tr("evt.bug_speedrun.desc"),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.bug_speedrun.logA")); proj.BugCount = Mathf.Max(0, proj.BugCount - 10); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.bug_speedrun.logB")); proj.Sales = (int)(proj.Sales * 1.04f); if (fanMgr != null) fanMgr.ChangeFans(diehard: 80); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.bug_speedrun.logC")); proj.Sales = (int)(proj.Sales * 0.90f); },
                Loc.Tr("evt.bug_speedrun.optA"), Loc.Tr("evt.bug_speedrun.optB"), Loc.Tr("evt.bug_speedrun.optC")));

        // 49. 游戏被用于公益活动
        if (!_triggeredEvents.Contains("charity_stream"))
            pool.Add(("charity_stream", Loc.Tr("evt.charity_stream.title"), Loc.TrF("evt.charity_stream.desc", proj.Name),
                () => { proj.DevLog.Add(Loc.Tr("sim.release.charity_stream.logA")); if (_res != null) _res.SpendMoney(10000, "charity"); if (fanMgr != null) fanMgr.ChangeFans(casual: 800); proj.Sales = (int)(proj.Sales * 1.03f); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.charity_stream.logB")); if (fanMgr != null) fanMgr.ChangeFans(casual: 300); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.charity_stream.logC")); },
                Loc.Tr("evt.charity_stream.optA"), Loc.Tr("evt.charity_stream.optB"), Loc.Tr("evt.charity_stream.optC")));

        // 50. 国内游戏版号问题
        if (!_triggeredEvents.Contains("license_issue"))
            pool.Add(("license_issue", Loc.Tr("evt.license_issue.title"), Loc.Tr("evt.license_issue.desc"),
                () => { if (_res != null) _res.SpendMoney(30000, "legal"); proj.DevLog.Add(Loc.Tr("sim.release.license_issue.logA")); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.license_issue.logB")); if (fanMgr != null) fanMgr.ChangeFans(casual: 300); },
                () => { proj.DevLog.Add(Loc.Tr("sim.release.license_issue.logC")); proj.EstimatedMonths += 2; },
                Loc.Tr("evt.license_issue.optA"), Loc.Tr("evt.license_issue.optB"), Loc.Tr("evt.license_issue.optC")));
    }

    // ══════════════════ P1: 内部冲突事件 ══════════════════

    public string PickInternalEvent()
    {
        if (_empMgr == null || !GodotObject.IsInstanceValid(_gm)) return null;
        var emps = _empMgr.Employees;
        if (emps.Count < 2) return null;
        var rng = new Random();

        // 办公室恋情
        if (emps.Count >= 2 && !_triggeredEvents.Contains($"romance_{_gm.GameMonth}"))
        {
            var a = emps[rng.Next(emps.Count)];
            var b = emps[rng.Next(emps.Count)];
            if (a.Id != b.Id)
            {
                _triggeredEvents.Add($"romance_{_gm.GameMonth}");
                _gm.ShowChoicePopup(Loc.Tr("sim.internal.romance_title"),
                    Loc.TrF("sim.internal.romance_desc", a.Name, b.Name),
                    Loc.Tr("sim.internal.romance_bless"), Loc.Tr("sim.internal.romance_ban"),
                    () => { a.Satisfaction += 10; b.Satisfaction += 10; },
                    () => { a.Satisfaction -= 15; b.Satisfaction -= 15; },
                    new Color(0.9f, 0.5f, 0.7f));
                return Loc.TrF("sim.internal.romance_record", a.Name, b.Name);
            }
        }

        // 代码风格之争（恩怨系统）
        var techClean = emps.FirstOrDefault(e => e.Trait == EmployeeTrait.TechClean);
        var chill = emps.FirstOrDefault(e => e.Trait == EmployeeTrait.Chill);
        if (techClean != null && chill != null && !_triggeredEvents.Contains($"code_war_{_gm.GameMonth}"))
        {
            _triggeredEvents.Add($"code_war_{_gm.GameMonth}");
            _gm.ShowTriChoicePopup(Loc.Tr("story.code_war_title"), Loc.TrF("story.code_war_desc", techClean.Name, chill.Name),
                Loc.TrF("story.side_back", techClean.Name), Loc.TrF("story.side_back", chill.Name), Loc.Tr("story.side_neutral"),
                () => {
                    techClean.Satisfaction += 10; chill.Satisfaction -= 15;
                    chill.HoldingGrudge = true; chill.GrudgeTargetId = techClean.Id;
                    techClean.IsGrudgeTarget = true;
                    chill.RecordMemory(Loc.TrF("story.mem_grudge", techClean.Name));
                },
                () => {
                    chill.Satisfaction += 10; techClean.Satisfaction -= 15;
                    techClean.HoldingGrudge = true; techClean.GrudgeTargetId = chill.Id;
                    chill.IsGrudgeTarget = true;
                    techClean.RecordMemory(Loc.TrF("story.mem_grudge", chill.Name));
                },
                () => {
                    techClean.Satisfaction += 3; chill.Satisfaction += 3;
                    _gm.ShowPopup(Loc.Tr("story.mediate_ok"), Loc.Tr("story.mediate_ok_msg"), new Color(0.5f, 0.5f, 0.9f));
                },
                new Color(0.7f, 0.5f, 0.3f));
            return Loc.Tr("story.code_war_title");
        }

        // ── 事件链 B：怀恨员工消极怠工 ──
        foreach (var e in emps)
        {
            if (!e.HoldingGrudge || e.Satisfaction > 25) continue;
            var target = emps.FirstOrDefault(x => x.Id == e.GrudgeTargetId);
            if (target == null || !target.CanLeaveVoluntarily) continue;
            if (_triggeredEvents.Contains($"grudge_slack_{e.Id}")) continue;
            _triggeredEvents.Add($"grudge_slack_{e.Id}");
            e.HoldingGrudge = false; // 怨恨已释放
            target.IsGrudgeTarget = false;
            string title = Loc.Tr("story.grudge_slack_title");
            string desc = Loc.TrF("story.grudge_slack_desc", e.Name, target.Name);
            _gm.ShowChoicePopup(title, desc,
                Loc.Tr("story.grudge_keep"), Loc.Tr("story.grudge_fire"),
                () => {
                    target.Satisfaction -= 10;
                    e.Satisfaction -= 5;
                    e.RecordMemory(Loc.Tr("story.mem_slack"));
                },
                () => {
                    _empMgr.FireEmployee(target);
                    e.Satisfaction += 15;
                    e.RecordMemory(Loc.Tr("story.mem_fire_grudge"));
                    _gm.ShowPopup(Loc.Tr("story.fire_done"), Loc.TrF("story.fire_done_msg", target.Name), new Color(0.9f, 0.3f, 0.3f));
                },
                new Color(0.85f, 0.2f, 0.2f));
            return Loc.TrF("sim.internal.grudge", e.Name, target.Name);
        }

        // ── 事件链 C：竞品公司挖走了你的痛处 ──
        for (int i = emps.Count - 1; i >= 0; i--)
        {
            var e = emps[i];
            if (!e.CanLeaveVoluntarily || !e.HoldingGrudge) continue;
            if (_triggeredEvents.Contains($"grudge_poach_{e.Id}")) continue;
            // 50% 概率触发（怨恨积累后）
            if (rng.Next(100) < 50) continue;
            _triggeredEvents.Add($"grudge_poach_{e.Id}");
            var target = emps.FirstOrDefault(x => x.Id == e.GrudgeTargetId);
            string poacher = _compAI.Studios.OrderBy(_ => rng.Next()).FirstOrDefault()?.Name ?? Loc.Tr("sim.internal.rival");
            string title = Loc.Tr("story.grudge_poach_title");
            string desc = Loc.TrF("story.grudge_poach_desc", e.Name, poacher);
            _gm.ShowChoicePopup(title, desc,
                Loc.Tr("story.grudge_keep"), Loc.Tr("story.grudge_letgo"),
                () => {
                    e.Satisfaction += 20;
                    e.HoldingGrudge = false;
                    if (target != null) target.IsGrudgeTarget = false;
                    e.RecordMemory(Loc.TrF("story.mem_stay", poacher));
                },
                () => {
                    // 转到竞品公司，带来加成
                    if (target != null) target.IsGrudgeTarget = false;
                    var studio = _compAI.Studios.FirstOrDefault(s => s.Name == poacher);
                    if (studio != null) {
                        studio.EmployeeCount += 1;
                        studio.Reputation = Math.Min(100, studio.Reputation + 5);
                    }
                    _empMgr.FireEmployee(e);
                    _gm.ShowPopup(Loc.Tr("story.poach_done"), Loc.TrF("story.poach_done_msg", e.Name, poacher), new Color(0.8f, 0.5f, 0.1f));
                },
                new Color(0.9f, 0.6f, 0.1f));
            return Loc.TrF("sim.internal.poached", e.Name, poacher);
        }

        // ── 事件链 D：战场兄弟 — 恩怨者共同完成高分项目 → 和解 ──
        var devMgr = _gm.GetNodeOrNull<GameDevManager>("GameDevManager");
        foreach (var e in emps)
        {
            if (!e.HoldingGrudge) continue;
            var target = emps.FirstOrDefault(x => x.Id == e.GrudgeTargetId);
            if (target == null || _triggeredEvents.Contains($"reconcile_{e.Id}_{target.Id}")) continue;
            // 两人必须在同一团队，且该团队当前无项目(说明刚完成一个)
            var team = _teamMgr.Teams.FirstOrDefault(t =>
                t.Members.Contains(e) && t.Members.Contains(target));
            if (team == null || team.CurrentProject != null) continue;
            // 最近完成的高分项目
            var highProj = devMgr?.CompletedProjects?.LastOrDefault(p => p.FinalScore >= 85);
            if (highProj == null) continue;
            _triggeredEvents.Add($"reconcile_{e.Id}_{target.Id}");
            e.HoldingGrudge = false; target.IsGrudgeTarget = false;
            _gm.ShowPopup(
                Loc.Tr("story.reconcile_title"),
                Loc.TrF("story.reconcile_desc", e.Name, target.Name, highProj.Name),
                new Color(0.9f, 0.7f, 0.2f));
            e.Satisfaction += 15; target.Satisfaction += 15;
            e.RecordMemory(Loc.TrF("story.mem_reconcile", target.Name));
            target.RecordMemory(Loc.TrF("story.mem_reconcile", e.Name));
            e.Friends.Add(target.Id);
            return Loc.TrF("sim.internal.reconciliation", e.Name, target.Name);
        }

        // ── Mod 自定义事件 ──
        if (EventModDB.CustomEvents.Count > 0 && rng.Next(100) < 30)
        {
            var customEvt = EventModDB.CustomEvents[rng.Next(EventModDB.CustomEvents.Count)];
            if (customEvt.TryGetValue("id", out var evtId))
            {
                string title = (customEvt.TryGetValue("title", out var t) ? t.GetString() : null) ?? Loc.Tr("sim.story.mod_event");
                string desc = customEvt.TryGetValue("description", out var d) ? d.GetString() ?? "" : "";
                if (!string.IsNullOrEmpty(desc))
                {
                    _gm.ShowPopup(title, desc, new Color(0.5f, 0.3f, 0.8f));
                    _triggeredEvents.Add($"mod_evt_{evtId}_{_gm.GameMonth}");
                    ModAPI.ProcessEventCallbacks(evtId.GetString());
                    return $"[Mod] {title}";
                }
            }
        }

        // ── 更多内部事件（国际化） ──
        if (emps.Count >= 3 && !_triggeredEvents.Contains($"promotion_{_gm.GameMonth}"))
        {
            var cand = emps.Where(e => e.GetHighestLevel() >= 3 && !e.IsCaptain).OrderByDescending(e => e.Satisfaction).FirstOrDefault();
            if (cand != null)
            {
                _triggeredEvents.Add($"promotion_{_gm.GameMonth}");
                _gm.ShowChoicePopup(Loc.Tr("evt.promotion_title"), Loc.TrF("evt.promotion_desc", cand.Name),
                    Loc.Tr("evt.promotion_yes"), Loc.Tr("evt.promotion_no"),
                    () => { cand.IsCaptain = true; cand.Satisfaction += 20; },
                    () => { cand.Satisfaction -= 10; },
                    new Color(0.3f, 0.7f, 0.5f));
                return Loc.TrF("sim.internal.promotion", cand.Name);
            }
        }
        if (emps.Count >= 3 && !_triggeredEvents.Contains($"salary_negotiate_{_gm.GameMonth}"))
        {
            var topPerformer = emps.OrderByDescending(e => e.GetHighestLevel()).FirstOrDefault(e => e.CanLeaveVoluntarily && e.Salary > 0);
            if (topPerformer != null)
            {
                _triggeredEvents.Add($"salary_negotiate_{_gm.GameMonth}");
                _gm.ShowChoicePopup(Loc.Tr("evt.salary_title"), Loc.TrF("evt.salary_desc", topPerformer.Name),
                    Loc.Tr("evt.salary_raise"), Loc.Tr("evt.salary_refuse"),
                    () => { if (_res != null) _res.SpendMoney(5000, "salary"); topPerformer.Satisfaction += 15; },
                    () => { topPerformer.Satisfaction -= 15; if (rng.Next(100) < 20) { _empMgr.FireEmployee(topPerformer); _gm.ShowPopup(Loc.Tr("evt.salary_left"), Loc.TrF("evt.salary_left_msg", topPerformer.Name), new Color(0.9f, 0.3f, 0.2f)); } },
                    new Color(0.8f, 0.6f, 0.1f));
                return Loc.TrF("sim.internal.pay_request", topPerformer.Name);
            }
        }
        if (!_triggeredEvents.Contains($"whistleblower_{_gm.GameMonth}"))
        {
            var lowSat = emps.Where(e => e.Satisfaction < 25).ToList();
            if (lowSat.Count >= 2)
            {
                _triggeredEvents.Add($"whistleblower_{_gm.GameMonth}");
                _gm.ShowChoicePopup(Loc.Tr("evt.whistleblower_title"), Loc.TrF("evt.whistleblower_desc", lowSat[0].Name, lowSat[1].Name),
                    Loc.Tr("evt.whistleblower_improve"), Loc.Tr("evt.whistleblower_ignore"),
                    () => { foreach (var e in lowSat) e.Satisfaction += 20; if (_res != null) _res.SpendMoney(20000, "welfare"); },
                    () => { foreach (var e in lowSat) e.Satisfaction -= 10; },
                    new Color(0.9f, 0.3f, 0.2f));
                return Loc.Tr("evt.whistleblower_title");
            }
        }
        if (!_triggeredEvents.Contains($"team_building_{_gm.GameMonth}") && _res != null && _res.Money > 100000)
        {
            _triggeredEvents.Add($"team_building_{_gm.GameMonth}");
            _gm.ShowChoicePopup(Loc.Tr("evt.teambuild_title"), Loc.Tr("evt.teambuild_desc"),
                Loc.Tr("evt.teambuild_yes"), Loc.Tr("evt.teambuild_no"),
                () => { if (_res != null) _res.SpendMoney(15000, "welfare"); foreach (var e in emps) e.Satisfaction = Mathf.Min(100, e.Satisfaction + 15); },
                () => { foreach (var e in emps.Where(e => e.Trait == EmployeeTrait.Ambitious)) e.Satisfaction -= 5; },
                new Color(0.3f, 0.8f, 0.4f));
            return Loc.Tr("evt.teambuild_title");
        }
        if (!_triggeredEvents.Contains($"training_opp_{_gm.GameMonth}") && _res != null && _res.Money > 50000)
        {
            var junior = emps.FirstOrDefault(e => e.GetHighestLevel() <= 2);
            if (junior != null)
            {
                _triggeredEvents.Add($"training_opp_{_gm.GameMonth}");
                _gm.ShowChoicePopup(Loc.Tr("evt.training_title"), Loc.TrF("evt.training_desc", junior.Name),
                    Loc.Tr("evt.training_yes"), Loc.Tr("evt.training_no"),
                    () => { if (_res != null) _res.SpendMoney(20000, "training"); foreach (var sk in junior.Skills.Keys.ToList()) junior.AddExp(sk, 20, true); junior.Satisfaction += 10; },
                    () => { junior.Satisfaction -= 5; },
                    new Color(0.3f, 0.5f, 0.9f));
                return Loc.TrF("sim.internal.training", junior.Name);
            }
        }
        if (!_triggeredEvents.Contains($"hackathon_{_gm.GameMonth}"))
        {
            _triggeredEvents.Add($"hackathon_{_gm.GameMonth}");
            _gm.ShowChoicePopup(Loc.Tr("evt.hackathon_title"), Loc.Tr("evt.hackathon_desc"),
                Loc.Tr("evt.hackathon_yes"), Loc.Tr("evt.hackathon_no"),
                () => { if (_res != null) _res.SpendMoney(8000, "hackathon"); if (rng.Next(100) < 40) { _gm.ShowPopup(Loc.Tr("evt.hackathon_result"), Loc.Tr("evt.hackathon_result_ok"), new Color(0.3f, 0.8f, 0.5f)); if (_res != null) _res.GainInspiration(20); } else { _gm.ShowPopup(Loc.Tr("evt.hackathon_result"), Loc.Tr("evt.hackathon_result_fail"), new Color(0.7f, 0.3f, 0.3f)); } },
                () => {},
                new Color(0.6f, 0.3f, 0.9f));
            return Loc.Tr("evt.hackathon_title");
        }
        if (!_triggeredEvents.Contains($"resign_scare_{_gm.GameMonth}"))
        {
            var unhappy = emps.Where(e => e.CanLeaveVoluntarily && e.Satisfaction < 30).OrderBy(e => e.Satisfaction).FirstOrDefault();
            if (unhappy != null && emps.Count >= 3)
            {
                _triggeredEvents.Add($"resign_scare_{_gm.GameMonth}");
                _gm.ShowChoicePopup(Loc.Tr("evt.resign_title"), Loc.TrF("evt.resign_desc", unhappy.Name),
                    Loc.Tr("evt.resign_retain"), Loc.Tr("evt.resign_letgo"),
                    () => { if (_res != null) _res.SpendMoney(15000, "salary"); unhappy.Satisfaction += 25; },
                    () => { _empMgr.FireEmployee(unhappy); _gm.ShowPopup(Loc.Tr("evt.resign_gone"), Loc.TrF("evt.resign_gone_msg", unhappy.Name), new Color(0.8f, 0.5f, 0.2f)); },
                    new Color(0.8f, 0.2f, 0.2f));
                return Loc.TrF("sim.internal.resignation", unhappy.Name);
            }
        }
        if (!_triggeredEvents.Contains($"new_recruit_{_gm.GameMonth}") && _res != null && _res.Money > 30000)
        {
            _triggeredEvents.Add($"new_recruit_{_gm.GameMonth}");
            var recruit = _empMgr.GenerateRecruit();
            _gm.ShowChoicePopup(Loc.Tr("evt.recruit_title"), Loc.TrF("evt.recruit_desc", recruit.Name, recruit.GetHighestLevel()),
                Loc.Tr("evt.recruit_hire"), Loc.Tr("evt.recruit_pass"),
                () => { if (_res != null) _res.SpendMoney(recruit.GetHighestLevel() * 5000, "salary"); _empMgr.Employees.Add(recruit); Services.AchievementManager?.OnEmployeeChanged(_empMgr.Employees.Count); _gm.ShowPopup(Loc.Tr("evt.recruit_hired"), Loc.TrF("evt.recruit_hired_msg", recruit.Name), new Color(0.3f, 0.7f, 0.4f)); },
                () => {},
                new Color(0.4f, 0.7f, 0.4f));
            return Loc.TrF("sim.internal.referral", recruit.Name);
        }

        // ── 新内部事件 ──
        if (!_triggeredEvents.Contains($"burnout_{_gm.GameMonth}"))
        {
            var burnoutEmp = emps.OrderByDescending(e => e.Fatigue).FirstOrDefault();
            if (burnoutEmp != null && burnoutEmp.Fatigue > 70)
            {
                _triggeredEvents.Add($"burnout_{_gm.GameMonth}");
                _gm.ShowChoicePopup(Loc.Tr("evt.burnout.title"), Loc.TrF("evt.burnout.desc", burnoutEmp.Name),
                    Loc.Tr("evt.burnout.optA"), Loc.Tr("evt.burnout.optB"),
                    () => { burnoutEmp.Fatigue = Mathf.Max(0, burnoutEmp.Fatigue - 40); burnoutEmp.Satisfaction += 15; },
                    () => { if (_res != null) _res.SpendMoney(20000, "salary"); burnoutEmp.Satisfaction += 10; burnoutEmp.Fatigue = Mathf.Max(0, burnoutEmp.Fatigue - 10); },
                    new Color(0.9f, 0.5f, 0.2f));
                return Loc.TrF("sim.internal.burnout", burnoutEmp.Name);
            }
        }
        if (!_triggeredEvents.Contains($"team_conflict_{_gm.GameMonth}") && _teamMgr.Teams.Count > 0)
        {
            var conflictTeam = _teamMgr.Teams[rng.Next(_teamMgr.Teams.Count)];
            if (conflictTeam.Members.Count >= 2)
            {
                var m1 = conflictTeam.Members[rng.Next(conflictTeam.Members.Count)];
                var m2 = conflictTeam.Members[rng.Next(conflictTeam.Members.Count)];
                if (m1.Id != m2.Id)
                {
                    _triggeredEvents.Add($"team_conflict_{_gm.GameMonth}");
                    _gm.ShowChoicePopup(Loc.Tr("evt.team_conflict.title"), Loc.TrF("evt.team_conflict.desc", m1.Name, m2.Name),
                        Loc.Tr("evt.team_conflict.optA"), Loc.Tr("evt.team_conflict.optB"),
                        () => { m1.Satisfaction += 10; m2.Satisfaction += 10; var p = conflictTeam.CurrentProject; if (p != null) p.TechDebt = Mathf.Max(0, p.TechDebt - 3); },
                        () => { m1.Satisfaction -= 10; m2.Satisfaction -= 10; if (conflictTeam.CurrentProject != null) conflictTeam.CurrentProject.TechDebt += 5; },
                        new Color(0.8f, 0.3f, 0.3f));
                    return Loc.TrF("sim.internal.conflict", m1.Name, m2.Name);
                }
            }
        }

        // ── 更多内部事件 ──
        if (!_triggeredEvents.Contains($"pay_raise_petition_{_gm.GameMonth}"))
        {
            var lowSat = emps.Where(e => e.CanLeaveVoluntarily && e.Satisfaction < 30).ToList();
            if (lowSat.Count >= 2)
            {
                _triggeredEvents.Add($"pay_raise_petition_{_gm.GameMonth}");
                var rep = lowSat[0];
                _gm.ShowChoicePopup(Loc.Tr("evt.pay_raise.title"), Loc.TrF("evt.pay_raise.desc", rep.Name, lowSat.Count),
                    Loc.Tr("evt.pay_raise.optA"), Loc.Tr("evt.pay_raise.optB"),
                    () => { if (_res != null) _res.SpendMoney(100000, "salary"); foreach (var e in lowSat) e.Satisfaction += 15; },
                    () => { foreach (var e in lowSat) e.Satisfaction += 3; },
                    new Color(0.9f, 0.6f, 0.1f));
                return Loc.TrF("sim.internal.petition", rep.Name, lowSat.Count);
            }
        }
        if (!_triggeredEvents.Contains($"founder_speech_{_gm.GameMonth}"))
        {
            _triggeredEvents.Add($"founder_speech_{_gm.GameMonth}");
            _gm.ShowChoicePopup(Loc.Tr("evt.founder_speech.title"), Loc.Tr("evt.founder_speech.desc"),
                Loc.Tr("evt.founder_speech.optA"), Loc.Tr("evt.founder_speech.optB"),
                () => { if (_res != null) _res.GainInspiration(10); var fm = Services.FanManager; if (fm != null) fm.ChangeFans(casual: 300); },
                () => {},
                new Color(0.4f, 0.3f, 0.8f));
            return Loc.Tr("evt.founder_speech.title");
        }

        return null;
    }

    // ══════════════════ P3: 灵感碎片 ══════════════════

    public struct InspirationFragment
    {
        public string Name;
        public string Source;
        public string EffectDesc;
        public float Bonus;
    }

    public void GainInspirationFragment(int amount)
    {
        var r = new Random();
        string[] sources = {
            "sim.inspiration.dream_story", "sim.inspiration.shower_story", "sim.inspiration.player_story", "sim.inspiration.expo_story",
            "sim.inspiration.contractor_story", "sim.inspiration.coffee_story", "sim.inspiration.book_story", "sim.inspiration.indie_story"
        };
        string[] features = {
            "sim.inspiration.bullet_time", "sim.inspiration.weather", "sim.inspiration.nonlinear", "sim.inspiration.watercolor",
            "sim.inspiration.destruction", "sim.inspiration.stealth", "sim.inspiration.skill_tree", "sim.inspiration.environment",
            "sim.inspiration.dialogue", "sim.inspiration.random_maps"
        };
        int bonus = 3 + r.Next(3);
        var frag = new InspirationFragment
        {
            Name = Loc.Tr(features[r.Next(features.Length)]),
            Source = Loc.Tr(sources[r.Next(sources.Length)]),
            EffectDesc = Loc.TrF("sim.inspiration.effect", bonus),
            Bonus = bonus
        };
        Fragments.Add(frag);
        _res?.GainInspiration((int)frag.Bonus);
        // 不弹窗，静默增加 — 避免与灵感赌局重复
    }

    /// <summary>
    /// 消耗一个灵感碎片并应用到项目
    /// </summary>
    public string ConsumeFragment(GameProject proj, int index)
    {
        if (index < 0 || index >= Fragments.Count) return null;
        var frag = Fragments[index];
        proj.GameplayScore += frag.Bonus;
        proj.DevLog.Add(Loc.TrF("sim.inspiration.applied", frag.Name, frag.Source, frag.Bonus));
        Fragments.RemoveAt(index);
        return frag.Name;
    }

    // ══════════════════ 意见①: 灵感赌局 ══════════════════

    /// <summary>开发中随机触发高风险创意提案</summary>
    public void PickInspirationGamble(GameProject proj, Team team)
    {
        if (_gm == null || proj == null || proj.Phase != DevPhase.Developing) return;
        if (_triggeredEvents.Contains($"gamble_{_gm.GameMonth}")) return;
        if (new Random().Next(100) > 20) return;

        var proposals = new (string name, string desc, string warnA, string okB, Action onB, Color color)[]
        {
            (Loc.Tr("sim.gamble.rewrite_title"), Loc.Tr("sim.gamble.rewrite_desc"), Loc.Tr("sim.gamble.decline"), Loc.Tr("sim.gamble.rewrite_yes"),
                () => { proj.EstimatedMonths += 2; proj.GameplayScore += 15; _res.GainInspiration(30); proj.DevLog.Add(Loc.Tr("sim.gamble.rewrite_log")); },
                new Color(0.9f, 0.4f, 0.3f)),
            (Loc.Tr("sim.gamble.art_title"), Loc.Tr("sim.gamble.art_desc"), Loc.Tr("sim.gamble.decline"), Loc.Tr("sim.gamble.art_yes"),
                () => { proj.EstimatedMonths += 2; proj.GraphicsScore += 12; _res.GainInspiration(25); proj.DevLog.Add(Loc.Tr("sim.gamble.art_log")); },
                new Color(0.3f, 0.5f, 0.9f)),
            (Loc.Tr("sim.gamble.ai_title"), Loc.Tr("sim.gamble.ai_desc"), Loc.Tr("sim.gamble.decline"), Loc.Tr("sim.gamble.ai_yes"),
                () => { proj.DevProgress += 0.15f; proj.BugCount += 20; proj.DevLog.Add(Loc.Tr("sim.gamble.ai_log")); },
                new Color(0.2f, 0.7f, 0.7f)),
            (Loc.Tr("sim.gamble.mechanic_title"), Loc.Tr("sim.gamble.mechanic_desc"), Loc.Tr("sim.gamble.decline"), Loc.Tr("sim.gamble.mechanic_yes"),
                () => { proj.EstimatedMonths += 3; proj.GameplayScore += 20; _res.GainInspiration(35); proj.DevLog.Add(Loc.Tr("sim.gamble.mechanic_log")); },
                new Color(0.8f, 0.3f, 0.8f)),
        };

        var p = proposals[new Random().Next(proposals.Length)];
        _triggeredEvents.Add($"gamble_{_gm.GameMonth}");
        _gm.ShowChoicePopup(p.name, p.desc, p.warnA, p.okB, null, p.onB, p.color);
    }

    // ══════════════════ 意见②: 行业动态墙 ══════════════════

    /// <summary>每月可能产生行业动态</summary>
    public void GenerateIndustryNews()
    {
        if (!GodotObject.IsInstanceValid(_gm) || _compAI == null || _compAI.Studios.Count == 0) return;

        var r = new Random();
        if (r.Next(100) > 22) return;

        var rival = _compAI.Studios[r.Next(_compAI.Studios.Count)];
        var devTeams = _teamMgr.Teams.Where(t => t.CurrentProject != null).ToList();
        bool playerIsDev = devTeams.Count > 0;

        var newsPool = new List<string>();
        if (rival.HasPlayerEngine)
        {
            newsPool.Add(Loc.TrF("sim.news.engine_thanks", rival.Name));
            newsPool.Add(Loc.TrF("sim.news.engine_score", rival.Name));
        }
        if (playerIsDev)
        {
            var proj = devTeams[0].CurrentProject;
            newsPool.Add(Loc.TrF("sim.news.genre_jab", rival.Name, proj.Genre.Name()));
            newsPool.Add(Loc.TrF("sim.news.theme_jab", rival.Name, proj.Theme.Name()));
        }
        newsPool.Add(Loc.TrF("sim.news.sales", rival.Name));
        newsPool.Add(Loc.TrF("sim.news.awards", rival.Name));
        newsPool.Add(Loc.TrF("sim.news.hiring", rival.Name));

        string news = newsPool[r.Next(newsPool.Count)];
        IndustryFeed.Add(Loc.TrF("trend.history_fmt", _gm.GameMonth / 12 + 1, _gm.GameMonth % 12 + 1, news));
        if (IndustryFeed.Count > 20) IndustryFeed.RemoveAt(0);

        if (r.Next(100) < 30) // 30%概率弹窗提醒
            _gm.ShowPopup(Loc.Tr("story.industry_news"), news, new Color(0.3f, 0.5f, 0.8f));
    }

    // ══════════════════ 意见④: 粉丝社区互动 ══════════════════

    /// <summary>粉丝社区定期事件</summary>
    public void PickFanCommunityEvent()
    {
        if (!GodotObject.IsInstanceValid(_gm)) return;
        if (new Random().Next(100) > 40) return;
        var fanMgr = Services.FanManager;
        var res = Services.ResourceManager;

        var posts = new (string title, string desc, string optA, string optB, Action onA, Action onB, Color color)[]
        {
            (Loc.Tr("sim.fan.voice_title"), Loc.Tr("sim.fan.voice_desc"), Loc.Tr("sim.fan.voice_yes"), Loc.Tr("popup.fan_ignore"),
                () => { if (res.SpendMoney(30000, "voice")) fanMgr.ChangeFans(diehard: Mathf.Max(5, (int)(fanMgr.DiehardFans * 0.1f))); },
                () => { },
                new Color(0.3f, 0.5f, 0.9f)),
            (Loc.Tr("sim.fan.ama_title"), Loc.Tr("sim.fan.ama_desc"), Loc.Tr("sim.fan.ama_yes"), Loc.Tr("sim.fan.busy"),
                () => { if (res.SpendMoney(10000, "ama")) fanMgr.ChangeFans(diehard: Mathf.Max(3, (int)(fanMgr.DiehardFans * 0.05f))); },
                () => { },
                new Color(0.4f, 0.6f, 0.8f)),
            (Loc.Tr("sim.fan.backlash_title"), Loc.Tr("sim.fan.backlash_desc"), Loc.Tr("sim.fan.backlash_reply"), Loc.Tr("sim.fan.backlash_delete"),
                () => { _gm.Engines.ForEach(e => e.Reputation += 3); },
                () => { _gm.Engines.ForEach(e => e.Reputation = Mathf.Max(0, e.Reputation - 5)); },
                new Color(0.9f, 0.3f, 0.2f)),
            (Loc.Tr("sim.fan.art_title"), Loc.Tr("sim.fan.art_desc"), Loc.Tr("sim.fan.art_share"), Loc.Tr("sim.release.day1_patch.optC"),
                () => { fanMgr.ChangeFans(casual: Mathf.Max(3, (int)(fanMgr.CasualFans * 0.05f))); },
                () => { },
                new Color(0.9f, 0.6f, 0.2f)),
            (Loc.Tr("sim.fan.petition_title"), Loc.Tr("sim.fan.petition_desc"), Loc.Tr("sim.fan.petition_consider"), Loc.Tr("sim.fan.petition_refuse"),
                () => { fanMgr.ChangeFans(diehard: Mathf.Max(5, (int)(fanMgr.DiehardFans * 0.08f))); },
                () => { },
                new Color(0.5f, 0.5f, 0.9f)),
            (Loc.Tr("sim.fan.speedrun_title"), Loc.Tr("sim.fan.speedrun_desc"), Loc.Tr("sim.fan.speedrun_sponsor"), Loc.Tr("sim.fan.cheer"),
                () => { if (res.SpendMoney(20000, "community")) fanMgr.ChangeFans(casual: Mathf.Max(5, (int)(fanMgr.CasualFans * 0.1f))); },
                () => { fanMgr.ChangeFans(casual: Mathf.Max(2, (int)(fanMgr.CasualFans * 0.02f))); },
                new Color(0.9f, 0.5f, 0.2f)),
            (Loc.Tr("sim.fan.language_title"), Loc.Tr("sim.fan.language_desc"), Loc.Tr("sim.fan.language_yes"), Loc.Tr("toast.not_enough_emp"),
                () => { if (res.SpendMoney(50000, "l10n")) fanMgr.ChangeFans(casual: Mathf.Max(5, (int)(fanMgr.CasualFans * 0.08f))); },
                () => { fanMgr.DiehardFans = Mathf.Max(0, fanMgr.DiehardFans - 50); },
                new Color(0.2f, 0.7f, 0.3f)),
            (Loc.Tr("sim.fan.bug_title"), Loc.Tr("sim.fan.bug_desc"), Loc.Tr("sim.fan.bug_fix"), Loc.Tr("sim.fan.bug_later"),
                () => { _gm.Engines.ForEach(e => e.Reputation += 5); },
                () => { _gm.Engines.ForEach(e => e.Reputation = Mathf.Max(0, e.Reputation - 8)); },
                new Color(0.9f, 0.2f, 0.2f)),
        };

        var p = posts[new Random().Next(posts.Length)];
        if (_gm != null) _gm.ShowChoicePopup(p.title, p.desc, p.optA, p.optB, p.onA, p.onB, p.color);
    }

    // ══════════════════ 人格驱动事件 ══════════════════

    /// <summary>根据员工性格触发随机个人事件</summary>
    public void PickPersonalityEvent(Employee emp)
    {
        var rng = new Random();

        switch (emp.Trait)
        {
            case EmployeeTrait.Workaholic:
                if (rng.Next(100) < 40)
                {
                    emp.Fatigue = Mathf.Min(100, emp.Fatigue - 8);
                    emp.Satisfaction += 5;
                    _gm.ShowPopup(Loc.Tr("story.workaholic"), Loc.TrF("story.workaholic_msg", emp.Name), new Color(1f, 0.6f, 0.2f));
                }
                break;

            case EmployeeTrait.Genius:
                if (rng.Next(100) < 25)
                {
                    _res.GainInspiration(5);
                    emp.Satisfaction += 3;
                    _gm.ShowPopup(Loc.Tr("story.genius_idea"), Loc.TrF("story.genius_idea_msg", emp.Name), new Color(0.2f, 0.7f, 0.9f));
                }
                if (emp.CanLeaveVoluntarily && rng.Next(100) < 8 && emp.MonthsEmployed > 12)
                {
                    // 天才跳槽
                    _gm.ShowPopup(Loc.Tr("story.genius_leave"), Loc.TrF("story.genius_leave_msg", emp.Name, emp.Salary * 0.5f), new Color(0.9f, 0.3f, 0.3f));
                }
                break;

            case EmployeeTrait.Mentor:
                if (rng.Next(100) < 30 && _empMgr.Employees.Any(e => e.GetHighestLevel() < emp.GetHighestLevel()))
                {
                    var mentee = _empMgr.Employees.Where(e => e.GetHighestLevel() < emp.GetHighestLevel()).OrderBy(_ => rng.Next()).First();
                    // 给被指导者加经验
                    var topSkill = emp.Skills.OrderByDescending(kv => kv.Value.Level).First();
                    mentee.AddExp(topSkill.Key, 30, true);
                    emp.Satisfaction += 2;
                    _gm.ShowPopup(Loc.Tr("story.mentor"), Loc.TrF("story.mentor_msg", emp.Name, mentee.Name, SkillName(topSkill.Key)), new Color(0.3f, 0.7f, 0.4f));
                }
                break;

            case EmployeeTrait.Sensitive:
                if (emp.Satisfaction < 50 && rng.Next(100) < 35)
                {
                    emp.Satisfaction -= 15;
                    _gm.ShowPopup(Loc.Tr("story.crash"), Loc.TrF("story.crash_msg", emp.Name), new Color(0.8f, 0.3f, 0.5f));
                }
                break;

            case EmployeeTrait.Social:
                if (rng.Next(100) < 35 && _empMgr.Employees.Count >= 2)
                {
                    emp.Satisfaction += 8;
                    _gm.ShowPopup(Loc.Tr("story.social"), Loc.TrF("story.social_msg", emp.Name), new Color(0.5f, 0.5f, 0.9f));
                    foreach (var e in _empMgr.Employees)
                        e.Satisfaction = Mathf.Min(100, e.Satisfaction + 3);
                }
                break;

            case EmployeeTrait.Perfectionist:
                if (rng.Next(100) < 30)
                {
                    emp.Fatigue += 10;
                    emp.Satisfaction -= 3;
                    _gm.ShowPopup(Loc.Tr("story.perfectionist"), Loc.TrF("story.perfectionist_msg", emp.Name), new Color(0.7f, 0.4f, 0.7f));
                }
                break;

            case EmployeeTrait.Lucky:
                if (rng.Next(100) < 20)
                {
                    _res.GainInspiration(8);
                    _res.EarnMoney(20000, "story");
                    // 附加：增加随机小钱/灵感
                    _gm.ShowPopup(Loc.Tr("story.lucky"), Loc.TrF("story.lucky_msg", emp.Name), new Color(0.2f, 0.9f, 0.2f));
                }
                break;

            case EmployeeTrait.Ambitious:
                if (emp.Satisfaction > 60 && emp.CompanyYears >= 2 && rng.Next(100) < 12)
                {
                    _gm.ShowPopup(Loc.Tr("story.ambitious"), Loc.TrF("story.ambitious_msg", emp.Name), new Color(0.8f, 0.6f, 0.1f));
                }
                break;

            case EmployeeTrait.LoneWolf:
                if (rng.Next(100) < 25)
                {
                    emp.Fatigue -= 5;
                    emp.Satisfaction += 5;
                    _gm.ShowPopup(Loc.Tr("story.lonewolf"), Loc.TrF("story.lonewolf_msg", emp.Name), new Color(0.4f, 0.5f, 0.6f));
                }
                break;

            case EmployeeTrait.TechClean:
                var debtMgr = Services.TechDebtManager;
                if (debtMgr != null && debtMgr.ComputeTotalDebt() > 40 && rng.Next(100) < 30)
                {
                    _gm.ShowPopup(Loc.Tr("story.techclean"), Loc.TrF("story.techclean_msg", emp.Name), new Color(0.3f, 0.8f, 0.3f));
                    foreach (var eng in _gm.Engines)
                        eng.TechDebt = Mathf.Max(0, eng.TechDebt - 3);
                }
                break;

            case EmployeeTrait.Nostalgic:
                if (emp.CompanyYears >= 3 && rng.Next(100) < 20)
                {
                    emp.Satisfaction += 10;
                    _gm.ShowPopup(Loc.Tr("story.nostalgic"), Loc.TrF("story.nostalgic_msg", emp.Name), new Color(0.7f, 0.6f, 0.4f));
                }
                break;

            case EmployeeTrait.Chill:
                if (rng.Next(100) < 25)
                {
                    emp.Fatigue = Mathf.Max(0, emp.Fatigue - 10);
                    _gm.ShowPopup(Loc.Tr("story.zen"), Loc.TrF("story.zen_msg", emp.Name), new Color(0.5f, 0.7f, 0.5f));
                }
                break;
        }
    }

    private static string SkillName(SkillType s) => s.Name();

    // ══════════════════ 趣味事件池 ══════════════════
    // 每月5%概率触发，提供"哇塞/我靠/哈哈哈"时刻

    public void PickJuicyEvent()
    {
        if (_teamMgr == null || !GodotObject.IsInstanceValid(_gm)) return;
        var rng = new Random();
        if (rng.Next(100) > 8) return; // 每月8%概率

        var pool = new List<(string id, string title, string desc, string optA, string optB, Action onA, Action onB, Color color)>();

        var devTeams = _teamMgr.Teams.Where(t => t.CurrentProject != null).ToList();
        var hasDev = devTeams.Count > 0;

        // ── 开发期间事件 ──
        if (hasDev)
        {
            var proj = devTeams[0].CurrentProject;

            // 1. 员工疯狂创意
            var creativeEmp = _empMgr.Employees.FirstOrDefault(e =>
                e.Trait == EmployeeTrait.Genius && !_triggeredEvents.Contains($"crazy_{_gm.GameMonth}"));
            if (creativeEmp != null && proj.Phase == DevPhase.Developing)
            {
                var proposals = new (string title, string desc, string optA, string optB, Action onA, Action onB)[]
                {
                    (Loc.Tr("sim.personal.rhythm_title"), Loc.TrF("sim.personal.rhythm_desc", creativeEmp.Name),
                        Loc.Tr("sim.personal.rhythm_yes"), Loc.Tr("sim.personal.rhythm_no"),
                        () => { proj.EstimatedMonths += 2; proj.GameplayScore += 15; },
                        () => creativeEmp.Satisfaction -= 20),
                    (Loc.Tr("sim.personal.cats_title"), Loc.TrF("sim.personal.cats_desc", creativeEmp.Name),
                        Loc.Tr("sim.personal.cats_yes"), Loc.Tr("sim.personal.cats_no"),
                        () => { proj.EstimatedMonths += 1; },
                        () => {}),
                    (Loc.Tr("sim.personal.cheese_title"), Loc.TrF("sim.personal.cheese_desc", creativeEmp.Name),
                        Loc.Tr("sim.personal.cheese_yes"), Loc.Tr("sim.personal.cheese_no"),
                        () => { proj.EstimatedMonths += 1; proj.GameplayScore += new Random().Next(-5, 13); },
                        () => creativeEmp.Satisfaction -= 10),
                };
                var p = proposals[rng.Next(proposals.Length)];
                _triggeredEvents.Add($"crazy_{_gm.GameMonth}");
                _gm.ShowChoicePopup(p.title, p.desc, p.optA, p.optB, p.onA, p.onB, new Color(0.8f, 0.4f, 0.9f));
                return;
            }

            // 2. 彩蛋事件
            var nostalgicEmp = _empMgr.Employees.FirstOrDefault(e =>
                e.Trait == EmployeeTrait.Nostalgic && !_triggeredEvents.Contains($"easter_{_gm.GameMonth}"));
            if (nostalgicEmp != null && proj.Phase == DevPhase.Developing)
            {
                _triggeredEvents.Add($"easter_{_gm.GameMonth}");
                _gm.ShowChoicePopup(Loc.Tr("sim.personal.egg_title"),
                    Loc.TrF("sim.personal.egg_desc", nostalgicEmp.Name),
                    Loc.Tr("sim.personal.egg_keep"), Loc.Tr("sim.personal.egg_remove"),
                    () => proj.DevLog.Add(Loc.Tr("sim.personal.egg_log")),
                    () => nostalgicEmp.Satisfaction -= 10,
                    new Color(0.9f, 0.7f, 0.2f));
                return;
            }
        }

        // ── 行业/对手事件 ──
        if (_compAI != null && _compAI.Studios.Count > 0)
        {
            var rival = _compAI.Studios[rng.Next(_compAI.Studios.Count)];

            // 3. 公开嘲讽
            if (!_triggeredEvents.Contains($"taunt_{_gm.GameMonth}"))
            {
                _triggeredEvents.Add($"taunt_{_gm.GameMonth}");
                _gm.ShowChoicePopup(Loc.TrF("sim.story.rival_title", rival.Name),
                    Loc.TrF("sim.story.rival_desc", rival.Name),
                    Loc.Tr("sim.story.rival_reply"), Loc.Tr("evt.crack_mock.optC"),
                    () => {
                        var fm = Services.FanManager;
                        fm.ChangeFans(casual: Mathf.Max(8, (int)(fm.CasualFans * 0.08f)));
                        _gm.Engines.ForEach(e => e.Reputation += 5);
                        _gm.ShowPopup(Loc.Tr("story.roast_war"), Loc.TrF("story.roast_war_msg", rival.Name), new Color(1f, 0.5f, 0.2f));
                    },
                    () => {},
                    new Color(1f, 0.3f, 0.2f));
                return;
            }
        }

        // ── 玩家/社区事件 ──
        var fanMgr = Services.FanManager;

        if (fanMgr.DiehardFans > 10 && !_triggeredEvents.Contains($"fanletter_{_gm.GameMonth}"))
        {
            _triggeredEvents.Add($"fanletter_{_gm.GameMonth}");
            _gm.ShowChoicePopup(Loc.Tr("sim.story.letter_title"),
                Loc.Tr("sim.story.letter_desc"),
                Loc.Tr("sim.story.letter_public"), Loc.Tr("sim.story.letter_private"),
                () => fanMgr.CasualFans += Mathf.Max(10, (int)(fanMgr.CasualFans * 0.2f)),
                () => fanMgr.DiehardFans += Mathf.Max(5, (int)(fanMgr.DiehardFans * 0.1f)),
                new Color(0.9f, 0.6f, 0.7f));
            return;
        }

        if (!_triggeredEvents.Contains($"catkey_{_gm.GameMonth}") && _gm.GameMonth > 6)
        {
            _triggeredEvents.Add($"catkey_{_gm.GameMonth}");
            var catFanMgr = _gm.GetNodeOrNull<FanManager>("FanManager");
            var catEmpMgr = _gm.GetNodeOrNull<EmployeeManager>("EmployeeManager");
            _gm.ShowChoicePopup(Loc.Tr("sim.story.cat_title"),
                Loc.Tr("sim.story.cat_desc"),
                Loc.Tr("sim.story.cat_adopt"), Loc.Tr("sim.story.cat_remove"),
                () => {
                    if (catFanMgr != null) { catFanMgr.ChangeFans(casual: 500); catFanMgr.ChangeFans(diehard: 50); }
                    if (catEmpMgr != null) foreach (var e in catEmpMgr.Employees) e.Satisfaction = Mathf.Min(100, e.Satisfaction + 5);
                },
                () => {},
                new Color(1f, 0.6f, 0.2f));
            return;
        }

        var highScoreProj = Services.GameDevManager.CompletedProjects
            .FirstOrDefault(p => p.FinalScore >= 85);
        if (highScoreProj != null && !_triggeredEvents.Contains($"textbook_{_gm.GameMonth}"))
        {
            _triggeredEvents.Add($"textbook_{_gm.GameMonth}");
            var res = Services.ResourceManager;
            _gm.ShowChoicePopup(Loc.Tr("sim.story.textbook_title"),
                Loc.TrF("sim.story.textbook_desc", highScoreProj.Name),
                Loc.Tr("sim.story.free_license"), Loc.Tr("sim.story.paid_license"),
                () => _gm.Engines.ForEach(e => e.Reputation += 30),
                () => res.EarnMoney(100000, "textbook"),
                new Color(0.3f, 0.7f, 0.9f));
            return;
        }

        if (_gm.GameMonth > 12 && !_triggeredEvents.Contains($"pcbreak_{_gm.GameMonth}"))
        {
            _triggeredEvents.Add($"pcbreak_{_gm.GameMonth}");
            var res2 = Services.ResourceManager;
            _gm.ShowChoicePopup(Loc.Tr("sim.story.pc_title"),
                Loc.Tr("sim.story.pc_desc"),
                Loc.Tr("sim.story.pc_replace"), Loc.Tr("sim.story.pc_repair"),
                () => res2.SpendMoney(30000, "pc"),
                () => { if (rng.Next(2) == 0) { res2.SpendMoney(5000, "pcfix"); _gm.ShowPopup(Loc.Tr("story.pcfix_ok"), Loc.Tr("story.pcfix_ok_msg"), new Color(0.3f, 0.8f, 0.3f)); } else { res2.SpendMoney(5000, "pcfix"); _gm.ShowPopup(Loc.Tr("story.pcfix_fail"), Loc.Tr("story.pcfix_fail_msg"), new Color(0.9f, 0.3f, 0.3f)); } },
                new Color(0.6f, 0.3f, 0.3f));
            return;
        }

        if (!_triggeredEvents.Contains($"holiday_{_gm.GameMonth}") && _gm.GameMonth % 12 == 0)
        {
            _triggeredEvents.Add($"holiday_{_gm.GameMonth}");
            _gm.ShowChoicePopup(Loc.Tr("sim.story.holiday_title"),
                Loc.Tr("sim.story.holiday_desc"),
                Loc.Tr("sim.story.holiday_break"), Loc.Tr("sim.story.holiday_work"),
                () => _empMgr.Employees.ForEach(e => e.Satisfaction = Mathf.Min(100, e.Satisfaction + 20)),
                () => _empMgr.Employees.ForEach(e => e.Fatigue = Mathf.Min(100, e.Fatigue + 20)),
                new Color(0.2f, 0.8f, 0.2f));
            return;
        }

        // ── 更多趣味事件 ──
        if (!_triggeredEvents.Contains($"prank_{_gm.GameMonth}"))
        {
            _triggeredEvents.Add($"prank_{_gm.GameMonth}");
            var emp = _empMgr.Employees[_rng.Next(_empMgr.Employees.Count)];
            _gm.ShowChoicePopup(Loc.Tr("sim.story.prank_title"), Loc.TrF("sim.story.prank_desc", emp.Name),
                Loc.Tr("sim.story.prank_yes"), Loc.Tr("sim.story.prank_no"),
                () => { if (fanMgr != null) fanMgr.ChangeFans(casual: 300); var p = _teamMgr.Teams.FirstOrDefault(t => t.CurrentProject != null)?.CurrentProject; if (p != null) p.DevLog.Add(Loc.Tr("sim.story.prank_log")); },
                () => {},
                new Color(0.5f, 0.8f, 0.3f));
            return;
        }
        if (!_triggeredEvents.Contains($"esports_{_gm.GameMonth}") && hasDev)
        {
            _triggeredEvents.Add($"esports_{_gm.GameMonth}");
            var projName = _teamMgr.Teams.FirstOrDefault(t => t.CurrentProject != null)?.CurrentProject?.Name ?? Loc.Tr("sim.story.your_game");
            _gm.ShowChoicePopup(Loc.Tr("sim.story.esports_title"), Loc.TrF("sim.story.esports_desc", projName),
                Loc.Tr("sim.story.esports_sponsor"), Loc.Tr("evt.press_interview.optB"),
                () => { if (fanMgr != null) fanMgr.ChangeFans(casual: 600); if (_res != null) _res.SpendMoney(20000, "esports"); },
                () => {},
                new Color(0.3f, 0.6f, 0.9f));
            return;
        }
        if (!_triggeredEvents.Contains($"cafe_collab_{_gm.GameMonth}"))
        {
            _triggeredEvents.Add($"cafe_collab_{_gm.GameMonth}");
            _gm.ShowChoicePopup(Loc.Tr("sim.story.cafe_title"), Loc.Tr("sim.story.cafe_desc"),
                Loc.Tr("sim.story.cafe_license"), Loc.Tr("sim.story.free_license"),
                () => { if (_res != null) _res.EarnMoney(20000, "collab"); if (fanMgr != null) fanMgr.ChangeFans(casual: 400); },
                () => { if (fanMgr != null) fanMgr.ChangeFans(casual: 800); },
                new Color(0.6f, 0.4f, 0.2f));
            return;
        }
        if (!_triggeredEvents.Contains($"game_jam_{_gm.GameMonth}"))
        {
            _triggeredEvents.Add($"game_jam_{_gm.GameMonth}");
            _gm.ShowChoicePopup(Loc.Tr("sim.story.jam_title"), Loc.Tr("sim.story.jam_desc"),
                Loc.Tr("sim.story.jam_yes"), Loc.Tr("sim.story.jam_busy"),
                () => { if (fanMgr != null) fanMgr.ChangeFans(casual: 200); if (_res != null) _res.GainInspiration(15); _gm.ShowPopup(Loc.Tr("sim.story.jam_result"), Loc.Tr("sim.story.jam_result_desc"), new Color(0.3f, 0.8f, 0.5f)); },
                () => {},
                new Color(0.7f, 0.3f, 0.8f));
            return;
        }
        if (!_triggeredEvents.Contains($"podcast_{_gm.GameMonth}"))
        {
            _triggeredEvents.Add($"podcast_{_gm.GameMonth}");
            _gm.ShowChoicePopup(Loc.Tr("sim.story.podcast_title"), Loc.Tr("sim.story.podcast_desc"),
                Loc.Tr("sim.story.podcast_yes"), Loc.Tr("evt.press_interview.optB"),
                () => { if (fanMgr != null) fanMgr.ChangeFans(casual: 500); var p = _teamMgr.Teams.FirstOrDefault(t => t.CurrentProject != null)?.CurrentProject; if (p != null) p.MarketingHype = Mathf.Min(100, p.MarketingHype + 10); },
                () => {},
                new Color(0.4f, 0.5f, 0.8f));
            return;
        }
        if (!_triggeredEvents.Contains($"bug_bounty_{_gm.GameMonth}"))
        {
            _triggeredEvents.Add($"bug_bounty_{_gm.GameMonth}");
            _gm.ShowChoicePopup(Loc.Tr("sim.story.bounty_title"), Loc.Tr("sim.story.bounty_desc"),
                Loc.Tr("sim.story.bounty_fund"), Loc.Tr("sim.story.bounty_community"),
                () => { if (_res != null) _res.SpendMoney(5000, "qa"); var p = _teamMgr.Teams.FirstOrDefault(t => t.CurrentProject != null)?.CurrentProject; if (p != null) p.BugCount = Mathf.Max(0, p.BugCount - 15); if (fanMgr != null) fanMgr.ChangeFans(diehard: 80); },
                () => { var p = _teamMgr.Teams.FirstOrDefault(t => t.CurrentProject != null)?.CurrentProject; if (p != null) p.BugCount = Mathf.Max(0, p.BugCount - 5); },
                new Color(0.9f, 0.6f, 0.1f));
            return;
        }
        if (!_triggeredEvents.Contains($"memorial_{_gm.GameMonth}"))
        {
            _triggeredEvents.Add($"memorial_{_gm.GameMonth}");
            var lastGameName = Services.GameDevManager.CompletedProjects.LastOrDefault()?.Name ?? Loc.Tr("sim.story.delisted");
            _gm.ShowChoicePopup(Loc.Tr("sim.story.memorial_title"), Loc.TrF("sim.story.memorial_desc", lastGameName),
                Loc.Tr("sim.story.memorial_host"), Loc.Tr("sim.story.memorial_silent"),
                () => { if (fanMgr != null) fanMgr.ChangeFans(diehard: 200); if (_res != null) _res.SpendMoney(10000, "community"); },
                () => {},
                new Color(0.5f, 0.5f, 0.6f));
            return;
        }
        if (!_triggeredEvents.Contains($"mod_contest_{_gm.GameMonth}"))
        {
            _triggeredEvents.Add($"mod_contest_{_gm.GameMonth}");
            _gm.ShowChoicePopup(Loc.Tr("sim.story.mod_contest_title"), Loc.Tr("sim.story.mod_contest_desc"),
                Loc.Tr("sim.story.mod_contest_fund"), Loc.Tr("sim.story.mod_contest_help"),
                () => { if (_res != null) _res.SpendMoney(20000, "community"); if (fanMgr != null) { fanMgr.ChangeFans(casual: 600); fanMgr.ChangeFans(diehard: 200); } },
                () => { if (fanMgr != null) fanMgr.ChangeFans(diehard: 100); },
                new Color(0.6f, 0.5f, 0.3f));
            return;
        }
        if (!_triggeredEvents.Contains($"retro_retrospective_{_gm.GameMonth}"))
        {
            _triggeredEvents.Add($"retro_retrospective_{_gm.GameMonth}");
            _gm.ShowChoicePopup(Loc.Tr("sim.story.retro_title"), Loc.Tr("sim.story.retro_desc"),
                Loc.Tr("sim.story.retro_yes"), Loc.Tr("sim.story.retro_skip"),
                () => { foreach (var e in _empMgr.Employees) e.Satisfaction += 5; var p = _teamMgr.Teams.FirstOrDefault(t => t.CurrentProject != null)?.CurrentProject; if (p != null) p.TechDebt = Mathf.Max(0, p.TechDebt - 5); },
                () => {},
                new Color(0.4f, 0.6f, 0.8f));
            return;
        }
        if (!_triggeredEvents.Contains($"game_music_remix_{_gm.GameMonth}"))
        {
            _triggeredEvents.Add($"game_music_remix_{_gm.GameMonth}");
            _gm.ShowChoicePopup(Loc.Tr("sim.story.remix_title"), Loc.Tr("sim.story.remix_desc"),
                Loc.Tr("sim.story.remix_promote"), Loc.Tr("sim.story.remix_license"),
                () => { if (fanMgr != null) fanMgr.ChangeFans(casual: 400); var p = _teamMgr.Teams.FirstOrDefault(t => t.CurrentProject != null)?.CurrentProject; if (p != null) p.AudioScore += 1; },
                () => { if (fanMgr != null) fanMgr.ChangeFans(casual: 100); },
                new Color(0.5f, 0.3f, 0.9f));
            return;
        }
        // ── 新事件 ──
        if (!_triggeredEvents.Contains($"steam_deck_{_gm.GameMonth}") && hasDev)
        {
            _triggeredEvents.Add($"steam_deck_{_gm.GameMonth}");
            var pName = devTeams[0].CurrentProject?.Name ?? "";
            _gm.ShowChoicePopup(Loc.Tr("evt.steam_deck.title"), Loc.TrF("evt.steam_deck.desc", pName),
                Loc.Tr("evt.steam_deck.optA"), Loc.Tr("evt.steam_deck.optB"),
                () => { if (_res != null) _res.SpendMoney(30000, "platform"); var p = devTeams[0].CurrentProject; if (p != null) p.MarketingHype = Mathf.Min(100, p.MarketingHype + 15); if (fanMgr != null) fanMgr.ChangeFans(casual: 400); },
                () => {},
                new Color(0.3f, 0.6f, 0.9f));
            return;
        }
        if (!_triggeredEvents.Contains($"player_art_{_gm.GameMonth}"))
        {
            _triggeredEvents.Add($"player_art_{_gm.GameMonth}");
            _gm.ShowChoicePopup(Loc.Tr("evt.fan_art.title"), Loc.Tr("evt.fan_art.desc"),
                Loc.Tr("evt.fan_art.optA"), Loc.Tr("evt.fan_art.optB"),
                () => { if (fanMgr != null) fanMgr.ChangeFans(casual: 500); if (fanMgr != null) fanMgr.ChangeFans(diehard: 100); },
                () => { if (fanMgr != null) fanMgr.ChangeFans(diehard: 50); },
                new Color(0.9f, 0.4f, 0.6f));
            return;
        }
        if (!_triggeredEvents.Contains($"game_award_nom_{_gm.GameMonth}"))
        {
            _triggeredEvents.Add($"game_award_nom_{_gm.GameMonth}");
            var bestGame = Services.GameDevManager.CompletedProjects.OrderByDescending(p => p.FinalScore).FirstOrDefault();
            if (bestGame != null && bestGame.FinalScore >= 80)
            {
                _gm.ShowChoicePopup(Loc.Tr("evt.award_nom.title"), Loc.TrF("evt.award_nom.desc", bestGame.Name),
                    Loc.Tr("evt.award_nom.optA"), Loc.Tr("evt.award_nom.optB"),
                    () => { if (fanMgr != null) fanMgr.ChangeFans(casual: 1000); _gm.Engines.ForEach(e => e.Reputation += 20); if (_res != null) _res.GainInspiration(10); },
                    () => { if (fanMgr != null) fanMgr.ChangeFans(diehard: 200); },
                    new Color(0.9f, 0.7f, 0.1f));
                return;
            }
        }
        // ── 新趣味事件 ──
        if (!_triggeredEvents.Contains($"dev_vlog_{_gm.GameMonth}") && hasDev)
        {
            _triggeredEvents.Add($"dev_vlog_{_gm.GameMonth}");
            var projN = devTeams[0].CurrentProject?.Name ?? "";
            _gm.ShowChoicePopup(Loc.Tr("evt.dev_vlog.title"), Loc.TrF("evt.dev_vlog.desc", projN),
                Loc.Tr("evt.dev_vlog.optA"), Loc.Tr("evt.dev_vlog.optB"),
                () => { if (fanMgr != null) fanMgr.ChangeFans(casual: 600); var p = devTeams[0].CurrentProject; if (p != null) p.MarketingHype = Mathf.Min(100, p.MarketingHype + 10); },
                () => {},
                new Color(0.8f, 0.3f, 0.5f));
            return;
        }
        if (!_triggeredEvents.Contains($"press_interview_{_gm.GameMonth}"))
        {
            _triggeredEvents.Add($"press_interview_{_gm.GameMonth}");
            _gm.ShowChoicePopup(Loc.Tr("evt.press_interview.title"), Loc.Tr("evt.press_interview.desc"),
                Loc.Tr("evt.press_interview.optA"), Loc.Tr("evt.press_interview.optB"),
                () => { _gm.Engines.ForEach(e => e.Reputation += 10); if (fanMgr != null) fanMgr.ChangeFans(casual: 300); },
                () => {},
                new Color(0.3f, 0.4f, 0.8f));
            return;
        }
        if (!_triggeredEvents.Contains($"collab_project_{_gm.GameMonth}") && hasDev)
        {
            _triggeredEvents.Add($"collab_project_{_gm.GameMonth}");
            _gm.ShowChoicePopup(Loc.Tr("evt.collab_project.title"), Loc.Tr("evt.collab_project.desc"),
                Loc.Tr("evt.collab_project.optA"), Loc.Tr("evt.collab_project.optB"),
                () => { var p = devTeams[0].CurrentProject; if (p != null) p.EstimatedMonths += 3; if (fanMgr != null) { fanMgr.ChangeFans(casual: 800); fanMgr.ChangeFans(diehard: 150); } },
                () => {},
                new Color(0.6f, 0.3f, 0.9f));
            return;
        }
    }

    // ══════════════════ 季度审查 ══════════════════
    // 每3个月弹出趋势报告

    public void ShowQuarterlyReview()
    {
        if (_teamMgr == null || !GodotObject.IsInstanceValid(_gm)) return;
        var teams = _teamMgr.Teams.Where(t => t.CurrentProject != null).ToList();
        if (teams.Count == 0) return;

        var debtMgr = _gm.GetNodeOrNull<TechDebtManager>("TechDebtManager");
        float debt = debtMgr?.ComputeTotalDebt() ?? 0;
        var debtTrend = debt > 50 ? "🔴" : debt > 25 ? "🟡" : "🟢";

        var empMgr = Services.EmployeeManager;
        float avgSat = empMgr.Employees.Where(e => e.Id != 1).Select(e => e.Satisfaction).DefaultIfEmpty(70).Average();
        var satTrend = avgSat < 40 ? "🔴" : avgSat < 60 ? "🟡" : "🟢";

        var projLines = new System.Text.StringBuilder();
        foreach (var team in teams.Take(2))
        {
            var proj = team.CurrentProject;
            string phase = proj.Phase switch
            {
                DevPhase.Developing => $"{proj.DevProgress*100:F0}%",
                DevPhase.Polishing => Loc.TrF("sim.quarter.polish", proj.BugCount),
                _ => proj.Phase.Name()
            };
            projLines.AppendLine(Loc.TrF("development.post.project_name", proj.Name, phase));
        }

        string report = Loc.TrF("sim.quarter.debt", debtTrend, debt) +
                        Loc.TrF("sim.quarter.satisfaction", satTrend, avgSat) +
                        Loc.TrF("sim.quarter.cash", Services.ResourceManager.Money) +
                        $"{projLines}";

        // 竞争对手发行
        var compAI = Services.CompetitorAI;
        var recent = compAI.UpcomingReleases.Where(r => r.monthsUntil <= 1).Take(2).ToList();
        if (recent.Count > 0)
        {
            report += "\n";
            foreach (var r in recent)
                report += Loc.TrF("sim.quarter.rival", r.studio.Name, r.game.Name, r.game.Score);
        }

        _gm.QueueStudioEvent(Loc.TrF("inbox.quarter", _gm.GameMonth / 3 % 4 + 1, _gm.GameYear), report, Theme.Accent);
    }

    // ══════════════════ 叙事增强：开发里程碑事件 ══════════════════

    /// <summary>项目开发达到里程碑时触发叙事</summary>
    public void CheckDevMilestones(GameProject proj, Team team)
    {
        if (proj == null || proj.IsReleased || !GodotObject.IsInstanceValid(_gm)) return;
        var rng = new Random();

        // 首次达到50%进度
        if (proj.DevProgress >= 0.5f && proj.DevProgress < 0.55f && !_triggeredEvents.Contains($"milestone_half_{proj.Name}"))
        {
            _triggeredEvents.Add($"milestone_half_{proj.Name}");
            var messages = new[]
            {
                Loc.TrF("sim.milestone.half_frame", proj.Name),
                Loc.TrF("sim.milestone.half_hall", team.Members.FirstOrDefault()?.Name ?? Loc.Tr("panel.col_team")),
                Loc.Tr("sim.milestone.half_build"),
            };
            _gm.ShowToast(Loc.Tr("sim.milestone.half_title"), messages[rng.Next(messages.Length)], new Color(0.3f, 0.7f, 0.5f), 5f);
        }

        // 发售前最后一个月（打磨阶段第2月起）
        if (proj.Phase == DevPhase.Polishing && proj.PolishMonths == 1 && !_triggeredEvents.Contains($"final_stretch_{proj.Name}"))
        {
            _triggeredEvents.Add($"final_stretch_{proj.Name}");
            var messages = new[]
            {
                Loc.TrF("sim.milestone.sprint_polish", proj.Name),
                Loc.Tr("sim.milestone.sprint_coffee"),
                Loc.TrF("sim.milestone.sprint_countdown", proj.Name),
            };
            _gm.ShowToast(Loc.Tr("sim.milestone.sprint_title"), messages[rng.Next(messages.Length)], new Color(0.9f, 0.6f, 0.2f), 5f);
        }
    }

    /// <summary>生成氛围开发日志条目</summary>
    public string GenerateFlavorLog(GameProject proj)
    {
        var rng = new Random();
        var logs = new[]
        {
            Loc.TrF("sim.devlog.idea", proj.Genre.Name()),
            Loc.TrF("sim.devlog.sketches", 3 + rng.Next(8)),
            Loc.Tr("sim.devlog.coffee"),
            Loc.Tr("sim.devlog.soundtrack"),
            Loc.TrF("sim.devlog.design_doc", 10 + rng.Next(30)),
            Loc.Tr("sim.devlog.space_bug"),
            Loc.Tr("sim.devlog.playtest"),
            Loc.TrF("sim.devlog.trailer", proj.Name),
            Loc.TrF("sim.devlog.research", proj.Theme.Name()),
            Loc.TrF("sim.devlog.forums", proj.Name),
        };
        return logs[rng.Next(logs.Length)];
    }

    // ══════════════════ 跳票事件 ══════════════════
    public void TriggerDelayEvent(GameProject proj, int months, int reasonIndex)
    {
        string[] reasons = { Loc.Tr("delay.quality"), Loc.Tr("delay.tech"), Loc.Tr("delay.content"), Loc.Tr("delay.staff") };
        string reason = reasonIndex >= 0 && reasonIndex < reasons.Length ? reasons[reasonIndex] : reasons[0];

        var pool = new List<(string title, string desc)>
        {
            (Loc.TrF("sim.delay.announce_title", proj.Name), Loc.TrF("sim.delay.announce_body", reason, months)),
            (Loc.TrF("sim.delay.slip_title", proj.Name), Loc.TrF("sim.delay.slip_body", reason, proj.Name, months)),
            (Loc.TrF("sim.delay.update_title", proj.Name), Loc.TrF("sim.delay.update_body", months, reason)),
        };
        var pick = pool[_rng.Next(pool.Count)];
        _gm.ShowToast("📅", $"{pick.title}\n{pick.desc}", new Color(0.9f, 0.6f, 0.1f));
        IndustryFeed.Add(Loc.TrF("sim.delay.feed", _gm.GameMonth, pick.title));
    }

    // ══════════════════ 差评轰炸事件 ══════════════════
    public void TriggerReviewBomb()
    {
        var devMgr = _gm.GetNodeOrNull<GameDevManager>("GameDevManager");
        if (devMgr == null) return;

        string title = Loc.Tr("evt.review_bomb_title");
        string desc = Loc.TrF("evt.review_bomb_desc", devMgr.CompletedProjects.Count > 0
            ? devMgr.CompletedProjects[^1].Name : "");
        _gm.ShowPopup($"🔥 {title}", desc, new Color(0.9f, 0.2f, 0.2f));
        IndustryFeed.Add($"[{_gm.GameMonth}] {title}");
    }

    private Random _rng = new();
}
