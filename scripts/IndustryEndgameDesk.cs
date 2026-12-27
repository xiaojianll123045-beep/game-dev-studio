using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    private static void FrontierLine(Container target, string text, int size = 14) => target.AddChild(WorkspaceUi.Text(text, size));
    private void FrontierAction(Container target, string label, Func<bool> run, bool enabled = true)
    {
        int month = GameMonth;
        var button = WorkspaceUi.ActionButton(label, () => {
            bool unsigned = Frontiers.CeremonyMonth < 0;
            if (GameMonth == month && !run()) FrontierNotice("changed");
            ShowIndustryDesk("endgame");
            if (unsigned && Frontiers.CeremonyMonth >= 0) ShowFrontierChronicle();
        });
        button.Disabled = !enabled;
        button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        target.AddChild(button);
    }

    private void DrawFrontierResearchStaff(Container body)
    {
        string names = Loc.UiText("具名员工", "Named staff");
        string divisions = Loc.UiText("事业部实验室（扣除软件维护）", "Division labs after software maintenance");
        var label = WorkspaceUi.Text(Loc.UiText("可投入研发的人力（全职当量）", "Available research staff (full-time equivalents)") +
            $"  {FrontierAvailableResearchers:0.##} / {FrontierConfig.MinResearchers}\n{names} {FrontierNamedResearchers:0.##}  ·  {divisions} {EmpireFrontierEngineers}");
        label.Name = "FrontierResearchStaff";
        body.AddChild(label);
    }

    private void BuildIndustryEndgame(VBoxContainer body)
    {
        var f = Frontiers;
        if (f.FirstWall.Length > 0)
        {
            var victory = WorkspaceUi.Card(body, WorkspaceUi.Soft);
            FrontierLine(victory, FrontierText("title." + f.FirstWall), 18);
            if (f.CeremonyMonth < 0) FrontierLine(victory, FrontierText("ceremony.offer"));
            var sign = WorkspaceUi.ActionButton(FrontierText(f.CeremonyMonth < 0 ? "ceremony.sign" : "ceremony.read"), () => {
                if (f.CeremonyMonth < 0 && !CompleteIndustryChronicle()) return;
                ShowFrontierChronicle();
            }, true);
            victory.AddChild(sign);
            victory.AddChild(WorkspaceUi.ActionButton(FrontierText("continue"), ContinueFrontierWorld));
            if (f.CeremonyMonth >= 0) BuildFrontierRules(body);
        }
        if (f.RecoveryMonth >= 0)
        {
            var recovery = WorkspaceUi.Card(body);
            FrontierLine(recovery, FrontierText("recovery", CalendarYearAt(f.RecoveryMonth), Math.Max(0, FrontierConfig.RecoveryMonths - (GameMonth - f.RecoveryMonth)), f.PledgedReceipts));
        }
        if (f.RecoveryIp.Length > 0 && _devMgr.ReleasedGameSources().FirstOrDefault(g => g.DesktopId == f.RecoveryIp) is {} ip)
            FrontierLine(body, Loc.UiText("重整保留的核心 IP", "Core IP retained in restructuring") + " · " + ip.Name);
        if (IndustryEndlessRuleEnabled("rivals"))
            foreach (var r in f.Races.Where(r => ActiveFrontierRival(r) != null)) BuildFrontierWarning(body, r);
        BuildFrontierTurnarounds(body);
        var overview = WorkspaceUi.Card(body);
        DrawFrontierResearchStaff(overview);
        FrontierLine(overview, FrontierText(FrontierTeamReady ? "operational" : "understaffed"));
        foreach (var school in FrontierSchools())
        {
            FrontierLine(overview, FrontierSchoolName(school.Id) + $" · {school.Score:P0}");
            FrontierLine(overview, FrontierSchoolBasis(school.Id), 13);
        }
        foreach (var wall in FrontierBalance.Walls) BuildFrontierWall(body, wall);
        if (f.CeremonyMonth >= 0) BuildFrontierArchive(body);
    }

    private void BuildFrontierWall(VBoxContainer body, string wall)
    {
        var box = WorkspaceUi.Card(body);
        var p = FrontierProject(wall);
        var cfg = FrontierConfig;
        FrontierLine(box, FrontierText("wall." + wall), 17);
        FrontierLine(box, FrontierText("symptom." + wall));
        FrontierLine(box, FrontierTradeoff(wall));
        if (p?.Stage == IndustryFrontierStage.Shipped)
        {
            FrontierLine(box, FrontierText("commercial", FrontierText("route." + p.Route), CalendarYearAt(p.ShippedMonth), p.Spent, p.Receipts));
            return;
        }
        if (p == null || Frontiers.Active != wall)
        {
            double readiness = IndustryWallReadiness(wall);
            FrontierLine(box, FrontierText("readiness", readiness, cfg.FrontierThreshold, FrontierText("depends." + wall)));
            box.AddChild(WorkspaceUi.Progress(readiness / cfg.FrontierThreshold));
            if (p != null) FrontierLine(box, FrontierText("parked", FrontierText("route." + p.Route), p.Proof, p.Validation));
            foreach (var (route, spec) in cfg.Routes.Where(kv => kv.Value.Wall == wall && (p == null || kv.Key == p.Route)))
            {
                FrontierLine(box, FrontierText("approach." + route));
                float cost = p == null ? FrontierSetup(route, false) : 0;
                FrontierAction(box, FrontierText("open", FrontierText("route." + route), cost), () => StartIndustryFrontier(route),
                    Frontiers.Active.Length == 0 && FrontierTeamReady && readiness >= cfg.FrontierThreshold && FrontierCanFund(cost));
            }
            return;
        }
        FrontierLine(box, Loc.UiText("路线难度", "Route difficulty") + $" ×{p.RouteDifficulty:F2}");
        FrontierLine(box, FrontierText("project", FrontierText("route." + p.Route), FrontierText("stage." + p.Stage.ToString().ToLowerInvariant()), p.Spent));
        if (p.Stage == IndustryFrontierStage.Proven)
        {
            bool hardware = cfg.Routes[p.Route].Hardware;
            float setup = FrontierSetup(p.Route, true);
            FrontierLine(box, FrontierText(hardware ? "convert" : "assign", setup));
            if (hardware)
                for (int tier = 1; tier <= 3; tier++)
                {
                    int amount = tier;
                    FrontierAction(box, FrontierText("allocate", amount * 25), () => FundIndustryValidation(wall, amount),
                        Industry.Hardware.Lines.Count > 0 && FrontierTeamReady && FrontierCanFund(setup));
                }
            else {
                foreach (var game in _devMgr.Projects.Where(g => FrontierCandidate(g)))
                    FrontierAction(box, FrontierText("designate", game.Name), () => FundIndustryValidation(wall, 1, game.DesktopId), FrontierTeamReady && FrontierCanFund(setup));
                if (wall == "compiler") foreach (string id in new[] { "@licensees", "@store", "@software" }) {
                    if (!FrontierDeploymentLive(id)) continue;
                    string label = id == "@software" ? Loc.UiText("为已发布的 OS 和付费软件客户验证 SDK", "Validate the released OS SDK with paying software customers") : id == "@store" ? Loc.UiText("在营业商店验证 SDK", "Validate SDK on the live storefront") : Loc.UiText("与现有引擎客户验证 SDK", "Validate SDK with engine licensees");
                    FrontierAction(box, label, () => FundIndustryValidation(wall, 1, id), FrontierTeamReady && FrontierCanFund(setup));
                }
            }
        }
        else
        {
            double target = p.Stage == IndustryFrontierStage.Validation && cfg.Routes[p.Route].Hardware ? cfg.CommercialYield : cfg.ProofTarget;
            double progress = p.Stage == IndustryFrontierStage.Pilot ? p.Proof : p.Validation;
            box.AddChild(WorkspaceUi.Progress(progress / target));
            FrontierLine(box, FrontierText(p.Stage == IndustryFrontierStage.Pilot ? "proof" : "trial." + wall, progress, target, p.Lots, p.Accepted, p.FlagshipTitle));
            bool ready = p.Stage == IndustryFrontierStage.Validation && FrontierCommercial(p);
            if (ready) FrontierAction(box, FrontierText("ship"), () => ShipIndustryFrontier(wall));
            else
            {
                FrontierLine(box, FrontierText("fund", FrontierBurn(p), Math.Max(0, _res.Money - StudioDue)));
                if (p.Stage == IndustryFrontierStage.Validation && !cfg.Routes[p.Route].Hardware && FrontierFlagship(p) == null && !FrontierDeploymentLive(p.Flagship))
                {
                    FrontierLine(box, FrontierText("flagship_lost"));
                    foreach (var replacement in _devMgr.Projects.Where(g => FrontierCandidate(g)))
                        FrontierAction(box, FrontierText("designate", replacement.Name), () => {
                            if (replacement.IsReleased || !_devMgr.Projects.Contains(replacement) || FrontierFlagship(p) != null || FrontierDeploymentLive(p.Flagship)) return false;
                            p.Flagship = replacement.DesktopId; p.FlagshipTitle = replacement.Name; p.Validation *= .5; return true;
                        });
                }
                var row = WorkspaceUi.Actions(); box.AddChild(row);
                for (int tier = 1; tier <= 3; tier++)
                {
                    int amount = tier;
                    FrontierAction(row, FrontierText("funding." + amount), () => { p.Funding = amount; return true; }, amount != p.Funding);
                }
            }
        }
        FrontierAction(box, FrontierText("suspend"), () => { SuspendIndustryFrontier(); return true; });
    }

    private void BuildFrontierWarning(VBoxContainer body, IndustryFrontierRace r)
    {
        var box = WorkspaceUi.Card(body, rail: WorkspaceUi.Warn);
        FrontierLine(box, r.StrikeMonth < 0 ? FrontierText("warning", r.Studio, FrontierText("wall." + r.Wall), Math.Max(0, r.Deadline - GameMonth))
            : FrontierText("event.strike." + r.Wall, r.Studio), 16);
        if (r.Response.Length > 0) { FrontierLine(box, FrontierText("event.defense." + r.Response, r.Studio)); return; }
        FrontierLine(box, FrontierText("threat"));
        foreach (string action in new[] { "exclusive", "poach", "license" })
            FrontierAction(box, FrontierText("response." + action, FrontierDefenseCost(action)), () => RespondIndustryFrontier(r.Wall, action),
                FrontierCanFund(FrontierDefenseCost(action)) && (action != "poach" || CanHireIndustryFrontierScientist(r.Studio)));
        foreach (var (route, spec) in FrontierConfig.Routes.Where(kv => kv.Value.Wall != r.Wall && !IndustryWallBroken(kv.Value.Wall)))
        {
            var existing = FrontierProject(spec.Wall);
            if (existing != null && route != existing.Route) continue;
            FrontierAction(box, FrontierText("response.pivot", FrontierText("route." + route), existing == null ? FrontierSetup(route, false) : 0),
                () => RespondIndustryFrontier(r.Wall, "pivot", route), FrontierTeamReady && IndustryWallReadiness(spec.Wall) >= FrontierConfig.FrontierThreshold);
        }
    }

    internal bool SetIndustryEndlessRule(string rule, bool enabled)
    {
        if (Frontiers.CeremonyMonth < 0 || !FrontierBalance.Rules.Contains(rule)) return false;
        Frontiers.DisabledRules.Remove(rule);
        if (!enabled) Frontiers.DisabledRules.Add(rule);
        return true;
    }
    private void BuildFrontierRules(VBoxContainer body)
    {
        var box = WorkspaceUi.Card(body);
        FrontierLine(box, FrontierText("rules"), 17);
        var row = WorkspaceUi.Actions(); box.AddChild(row);
        foreach (bool enabled in new[] { true, false })
            FrontierAction(row, FrontierText(enabled ? "empire" : "creator"), () => {
                foreach (string rule in FrontierBalance.Rules) SetIndustryEndlessRule(rule, enabled);
                return true;
            });
        foreach (string rule in FrontierBalance.Rules)
        {
            var toggle = new CheckButton { Text = FrontierText("rule." + rule), ButtonPressed = IndustryEndlessRuleEnabled(rule), AutowrapMode = TextServer.AutowrapMode.WordSmart };
            toggle.Toggled += value => { SetIndustryEndlessRule(rule, value); ShowIndustryDesk("endgame"); };
            box.AddChild(toggle);
        }
    }

    private void ContinueFrontierWorld()
    {
        foreach (var window in _openPanels.ToArray())
            if (window.Name == "IndustryCompletionChronicle" || window.Name == "IndustryChronicle") CloseManagementPanel(window);
        Paused = false;
    }

    private void ShowFrontierChronicle()
    {
        var f = Frontiers;
        var entries = GetIndustryCompletionChronicle();
        var p = FrontierProject(f.FirstWall);
        if (p == null || f.CeremonyMonth < 0) return;
        foreach (var open in _openPanels.ToArray())
            if (open.Name == "IndustryCompletionChronicle") CloseManagementPanel(open);
        var panel = MakeWorkspaceWindow(FrontierText("chronicle"), new(850, 600), new(380, 300));
        panel.Name = "IndustryCompletionChronicle";
        var scroll = AddScroll(panel);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        var contents = WorkspaceUi.Stack(); scroll.AddChild(contents);
        FrontierLine(contents, Loc.Tr(IndustryCompletionTitleKey()), 21);
        FrontierLine(contents, FrontierText("credit", f.Signatory ?? StudioShares.PlayerLabel(Founder), CalendarYearAt(p.ShippedMonth), FrontierText("route." + p.Route)));
        FrontierLine(contents, FrontierText("business." + f.Business));
        if (f.School.Length > 0) FrontierLine(contents, FrontierSchoolName(f.School));
        FrontierLine(contents, FrontierText(f.Trusted ? "trusted" : "contested"));
        if (FrontierShippedAheadOfBenchmark(f.FirstWall, p)) FrontierLine(contents, Loc.Tr(FrontierLegendKey));
        contents.AddChild(WorkspaceUi.ActionButton(FrontierText("continue"), ContinueFrontierWorld, true));
        contents.AddChild(WorkspaceUi.ActionButton(FrontierText("rules"), () => { CloseManagementPanel(panel); ShowIndustryDesk("endgame"); }));
        const int page = 12;
        var history = WorkspaceUi.Stack(); contents.AddChild(history);
        void Draw(int start)
        {
            WorkspaceUi.Clear(history);
            foreach (var e in entries.Skip(start).Take(page))
                FrontierLine(history, FrontierText("entry", CalendarYearAt(e.Month), e.Month % 12 + 1, IndustryMilestoneText(e)));
            var nav = WorkspaceUi.Actions(); history.AddChild(nav);
            if (start > 0) nav.AddChild(WorkspaceUi.ActionButton(Loc.Tr("industry.history.previous"), () => Draw(start - page)));
            if (start + page < entries.Count) nav.AddChild(WorkspaceUi.ActionButton(Loc.Tr("industry.history.next"), () => Draw(start + page)));
        }
        Draw(0);
    }

    private void BuildFrontierArchive(VBoxContainer body)
    {
        var box = WorkspaceUi.Card(body);
        FrontierLine(box, Loc.UiText("经典作品与企业荣誉", "Classic releases and company honors"), 18);
        foreach (var (wall, project) in Frontiers.Projects.Where(kv => kv.Value.Stage == IndustryFrontierStage.Shipped).OrderBy(kv => kv.Value.ShippedMonth))
            FrontierLine(box, FrontierText("commercial", FrontierText("route." + project.Route), CalendarYearAt(project.ShippedMonth), project.Spent, project.Receipts));
        foreach (var game in _devMgr.ReleasedGameSources().Where(GameDevManager.UsesFullProduction).Where(g => !Frontiers.Remasters.ContainsKey(g.DesktopId)))
        {
            if (!GameDevManager.CanCreatePostRelease(PostReleaseType.Remaster, game)) continue;
            FrontierAction(box, FrontierText("remaster", game.Name, GameDevManager.GetPostReleaseCost(PostReleaseType.Remaster, game)),
                () => _devMgr.CreateAllPlatformRemaster(game) != null);
        }
    }

    internal bool CanCommissionAllPlatformRemaster(GameProject source) => source != null &&
        Frontiers.CeremonyMonth >= 0 && !Frontiers.Remasters.ContainsKey(source.DesktopId);

    internal void RecordAllPlatformRemaster(GameProject source)
    {
        Frontiers.Remasters[source.DesktopId] = GameMonth;
        FrontierRecord("remaster:" + source.DesktopId, "event.remaster", source.Name);
    }
}
