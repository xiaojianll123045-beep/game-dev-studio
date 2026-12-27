using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    private static string TechText(string key)
    {
        if (key == "proposal.wide_core") key = "route.wide";
        const string followUp = ".wide_after_bank";
        if (key.EndsWith(followUp, StringComparison.Ordinal)) key = key[..^followUp.Length] + ".wide";
        return Loc.Tr("industry.tech." + key);
    }
    private static string TechFormat(string key, params object[] args) => Loc.TrF("industry.tech." + key, args);

    private void BuildIndustryTechnology(VBoxContainer body)
    {
        var section = WorkspaceUi.Stack(10);
        body.AddChild(section);
        DrawIndustryTechnology(section);
    }

    private void DrawIndustryTechnology(VBoxContainer body)
    {
        IndustryFrontierCopy.EnsureEngineeringText();
        var tech = IndustryTech;
        int quotedMonth = GameMonth;
        string MixLabel(int percent)
        {
            double ratio = percent / 100.0;
            return TechFormat("mix", ratio, 1 - (1 - ratio) * tech.CompilerLoss, tech.SpeedFor(ratio));
        }
        void Act(Action change)
        {
            if (!body.IsInsideTree()) return;
            if (GameMonth == quotedMonth && ReferenceEquals(tech, IndustryTech)) change();
            WorkspaceUi.Clear(body);
            DrawIndustryTechnology(body);
        }
        void Choice(Container parent, string label, Action change, bool disabled = false)
        {
            var button = WorkspaceUi.ActionButton(label, () => Act(change));
            button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            button.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            button.Disabled = disabled;
            parent.AddChild(button);
        }
        var desk = body.FindParent("IndustryChronicle") ?? body;
        var tabs = WorkspaceUi.Actions(); body.AddChild(tabs);
        var views = WorkspaceUi.Stack(); body.AddChild(views);
        bool micro = desk.HasMeta("tech_topology") && desk.GetMeta("tech_topology").AsBool();
        var group = new ButtonGroup();
        void Tab(string id, string title, bool topology)
        {
            var button = WorkspaceUi.ActionButton(title, () => {
                desk.SetMeta("tech_topology", topology);
                WorkspaceUi.Clear(views);
                DrawView(topology);
            });
            button.Name = id;
            button.ToggleMode = true;
            button.ButtonGroup = group;
            button.ButtonPressed = micro == topology;
            tabs.AddChild(button);
        }
        void DrawView(bool topology)
        {
            if (topology) BuildTechnologyTopology(views, desk);
            else BuildTechnologyPlot(views, desk);
        }
        Tab("TechnologyMacro", TechText("chart"), false);
        Tab("TechnologyMicro", TechText("topology"), true);
        if (EraShowsApp("research"))
        {
            var tree = WorkspaceUi.ActionButton(Loc.Tr("encyclopedia.tech"), ShowTeamResearchDesk);
            tree.Name = "TechnologyResearchTree";
            tabs.AddChild(tree);
        }
        DrawView(micro);
        var card = WorkspaceUi.Card(body, WorkspaceUi.Soft, DeskTeal);
        card.AddChild(WorkspaceUi.Text($"{Loc.Tr("industry.hardware.architecture")} {tech.Generation} · " +
            $"{Loc.Tr("world_dir.fact.performance")} {tech.EffectivePerformance:N1} / {tech.PerformanceCeiling:N0} · " +
            $"{Loc.Tr("industry.tab.rivals")} {tech.RivalPerformance:N1}", 15));
        if (tech.NextWallId.Length > 0)
        {
            card.AddChild(WorkspaceUi.Text(TechFormat("headroom", TechText("proposal." + tech.NextWallId), tech.WallProgress, TechRoadmap.ProposalThreshold)));
            card.AddChild(WorkspaceUi.Progress(tech.WallProgress));
        }
        card.AddChild(WorkspaceUi.Text(TechFormat("limits", tech.UsableMemoryKB, tech.ComputeBudgetMultiplier,
            tech.StorageBudgetMultiplier, tech.ComplexityBudgetMultiplier, tech.BomCostMultiplier, tech.HeatMultiplier, tech.AddressWindowKB)));
        card.AddChild(WorkspaceUi.Text(TechFormat("wall_effect", tech.GeometryThroughput, tech.StorageBandwidthMultiplier, tech.ClockGHz)));
        if (tech.ActiveWallId.Length > 0) card.AddChild(WorkspaceUi.Text(TechText("wall." + tech.ActiveWallId), 15, WorkspaceUi.Warn));

        if (TechRoadmap.Route(tech.ActiveRouteId) is { } active)
        {
            var project = WorkspaceUi.Card(body);
            if (tech.RoutePortfolioWork is double outstanding) {
                var row=PreviewResearchPortfolio().Close.Domains.First(d=>d.DomainId==PortfolioRouteDomain(active));
                project.AddChild(WorkspaceUi.Text(DescribeResearchForecast(row),16));
                project.AddChild(WorkspaceUi.Progress(tech.RoutePortfolioProgress(active, outstanding)));
            } else {
                project.AddChild(WorkspaceUi.Text(TechFormat("underway", TechText("route." + active.Id), tech.RemainingRouteMonths),16));
                project.AddChild(WorkspaceUi.Progress(1-tech.RemainingRouteMonths/(double)active.Months));
            }
            Choice(project, TechText("suspend_route"), () =>
            {
                if (!_closingMonth && !ModDecisionReadOnly && !_gameOver && quotedMonth == GameMonth)
                    tech.SuspendRoute(active.Id, quotedMonth);
            });
            if (tech.CompilerTrialActive && !tech.CompilerAvailable)
                foreach (int percent in new[] { 100, 50, 0 })
                    project.AddChild(WorkspaceUi.Text(MixLabel(percent)));
        }
        {
            var proposals = tech.Proposals().ToArray();
            if (proposals.Length > 0)
            {
                var review = WorkspaceUi.Card(body);
                WorkspaceUi.Heading(review, TechText("cto"));
                var picker = proposals.Length > 1 ? new OptionButton() : null;
                if (picker != null)
                {
                    foreach (var offer in proposals) picker.AddItem(TechText("proposal." + offer.Id));
                    review.AddChild(picker);
                }
                var options = WorkspaceUi.Stack(7); review.AddChild(options);
                void ShowRoutes(TechProposal proposal)
                {
                    WorkspaceUi.Clear(options);
                    options.AddChild(WorkspaceUi.Text(TechText("proposal." + proposal.Id), 16));
                    if (TechRoadmap.WallIds.Contains(proposal.Id))
                        options.AddChild(WorkspaceUi.Text(TechFormat("route_effect", tech.PerformanceCeiling, tech.PerformanceCeiling * TechRoadmap.Balance.CeilingGrowth)));
                    if (!proposal.Routes.Any(route => IndustryRouteKernelReady(route, playerSelected: true))) options.AddChild(WorkspaceUi.ActionButton(
                        Loc.UiText("前往操作系统实验室研发所需节点", "Research the required node in the operating system lab"), () => ShowIndustryDesk("os")));
                    foreach (var route in proposal.Routes)
                    {
                        var effects = route.Effects.Select(e => TechFormat("impact", TechText("metric." + e.Metric.ToString().ToLowerInvariant()), e.Percent));
                        options.AddChild(WorkspaceUi.Text(TechText("description." + route.Id)));
                        options.AddChild(WorkspaceUi.Text(string.Join(Loc.Tr("industry.tech.separator"), effects)));
                        int prototypeCost = tech.SuspendedRoutes?.ContainsKey(route.Id) == true ? 0 : tech.PrototypeCost(route);
                        Choice(options, TechFormat("authorize", TechText("route." + route.Id), prototypeCost, route.Months),
                            () => AuthorizeIndustryRoute(route, quotedMonth), tech.ActiveRouteId.Length > 0 ||
                                GovernanceCash < prototypeCost || !IndustryRouteKernelReady(route, playerSelected: true));
                    }
                }
                if (picker != null) picker.ItemSelected += index => ShowRoutes(proposals[(int)index]);
                ShowRoutes(proposals[0]);
            }
        }

        foreach (var wall in TechRoadmap.Reviews.Where(w => TechRoadmap.IsOsWall(w.Id) && tech.Proposals().Contains(w)))
            card.AddChild(WorkspaceUi.Text(TechText("wall." + wall.Id), 15, WorkspaceUi.Warn));
        if (tech.DriverMigration) card.AddChild(WorkspaceUi.Text(TechText("migration"), 15, WorkspaceUi.Warn));
        var ideas = WorkspaceUi.Card(body);
        WorkspaceUi.Heading(ideas, Loc.Tr("industry.tab.commerce"));
        var market = ReadCommerceMarket();
        foreach (var idea in IndustryCommerceConcept.All)
        {
            var trial = CommerceTrial(idea.Id);
            bool ready = trial?.Proven >= 0 || CommerceWindow(idea);
            ideas.AddChild(WorkspaceUi.Text(CommerceText(idea.Id) + " · " +
                (CommerceOperating(idea.Id) ? Loc.UiText("运营中", "Operating") : ready && CommerceReady(idea.Id, market)
                ? Loc.UiText("基建就绪", "Infrastructure ready") : Loc.UiText("等待基建或业务条件", "Awaiting infrastructure or operations"))));
        }
        ideas.AddChild(WorkspaceUi.ActionButton(Loc.Tr("industry.tab.commerce"), () => ShowIndustryDesk("commerce")));
        var lab = WorkspaceUi.Card(body);
        WorkspaceUi.Heading(lab,TechText("lab"));
        DrawFrontierResearchStaff(lab);
        lab.AddChild(WorkspaceUi.Text(TechFormat("production_learning_volume",tech.ManufacturedUnits)));
        BuildPlayerProductResearchDesk(body, Act);
        BuildPublicFundingDesk(body, Act);
        BuildResearchPortfolioDesk(body);
        var tools = WorkspaceUi.Card(body);
        WorkspaceUi.Heading(tools, TechText("toolchain"), TechFormat("toolchain_now", tech.CompilerLoss, tech.AssemblyRatio, tech.SdkEase));
        if (tech.CompilerAvailable)
        {
            AddAssemblySlider(tools, tech.AssemblyPercent, MixLabel, percent =>
            {
                if (!_closingMonth && !ModDecisionReadOnly && !_gameOver && GameMonth == quotedMonth && ReferenceEquals(IndustryTech, tech) && tech.CompilerAvailable)
                    tech.AssemblyPercent = percent;
            });
            tools.AddChild(WorkspaceUi.Text(TechFormat("spillovers", tech.PortingCostMultiplier, tech.BugRateMultiplier, tech.ToolchainFlagships)));
        }
        else tools.AddChild(WorkspaceUi.Text(TopologyText("requires", TechText("route.compiler")) + " · " + TopologyText("await_result")));
        BuildIndustryProjectMix(tools);

        if (tech.WallsCleared >= 2)
        {
            var licensing = WorkspaceUi.Card(body);
            WorkspaceUi.Heading(licensing, TechText("licensing"), TechFormat("royalties_total", tech.TotalRoyalties));
            if (tech.License is { } contract)
                licensing.AddChild(WorkspaceUi.Text(TechFormat("contract", contract.Generation,
                    Math.Max(0, contract.StartedMonth + IndustryTechnologyState.ContractMonths(contract.Frontier) - GameMonth))));
            if (tech.License != null || tech.GenerationLicenses?.Count > 0)
                AddContractAutoRenew(licensing, Industry.RenewGenerationLicense, enabled => Industry.RenewGenerationLicense = enabled);
            foreach (var signed in tech.GenerationLicenses ?? [])
                licensing.AddChild(WorkspaceUi.Text(signed.Buyer + " · " + TechFormat("contract", signed.Generation,
                    Math.Max(0, signed.StartedMonth + signed.TermMonths - GameMonth))));
            foreach (bool frontier in new[] { false, true })
                BuildGenerationLicenseOffers(licensing, frontier, quotedMonth, Act);
        }
    }
}
