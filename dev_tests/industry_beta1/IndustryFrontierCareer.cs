#if DEBUG
using Godot;
using System;
using System.Linq;
using System.Text.Json;

// Commands mirror the production desks. Only the month-close driver and observations are test-only.
public partial class GameManager
{
    private string _frontierRunSchool;
    private int _frontierRunLastGame = -100;
    private void FrontierCareerLog(string action, object details) => GD.Print("CAREER " + JsonSerializer.Serialize(new {school=_frontierRunSchool, month=GameMonth, action, details}));
    private void FrontierCareerRecruit(int target)
    {
        if (_empMgr.Employees.Count >= target || GovernanceCash < 30000) return;
        if (_roomMgr.FreeWorkstations == 0 && !_roomMgr.OrderIndustryWorkstation()) return;
        if (_empMgr.DrawCandidates(10, out var choices) != EmployeeManager.DrawStatus.Ready) return;
        var pick = choices.Where(e => e.MonthsBeforeRetirement(GameMonth) > 96).OrderByDescending(e=>e.GetHighestLevel() >= 5).ThenBy(e=>e.Salary).ThenByDescending(e=>e.MonthsBeforeRetirement(GameMonth)).ThenByDescending(e=>e.GetSkillLevel(SkillType.Program)).FirstOrDefault();
        if (pick != null && _empMgr.SignCandidate(pick) == EmployeeManager.DrawStatus.Ready) FrontierCareerLog("hire", new {pick.Id, pick.Salary});
        _empMgr.PassAllCandidates();
    }
    private void FrontierCareerContracts()
    {
        foreach (var team in _teamMgr.Teams.Where(t=>t.Task==TeamTask.None && t.CurrentProject==null).ToArray()) {
            var task=OutsourceTaskPool.Where(t=>!t.Accepted && _teamMgr.CanTakeContract(team,t.RequiredSkill,t.RequiredLevel)).OrderByDescending(t=>t.GarageScrolling).ThenByDescending(t=>t.Reward / Math.Max(1,t.Duration)).FirstOrDefault();
            if(task==null) continue;
            ShowContractTeamPicker(task,()=>{});
            var panel=GetTree().GetNodesInGroup("TutorialContractWindow").OfType<Control>().LastOrDefault(c=>c.IsVisibleInTree() && !c.IsQueuedForDeletion());
            if(panel==null) continue;
            var box=panel.FindChildren("*","CheckBox",true,false).OfType<CheckBox>().FirstOrDefault(c=>c.TooltipText==team.Name);
            var sign=panel.FindChildren("*","Button",true,false).OfType<Button>().FirstOrDefault(b=>b.Text==Loc.Tr("dev.take_contract"));
            if(box!=null && sign!=null){box.ButtonPressed=true;if(!sign.Disabled)sign.EmitSignal(BaseButton.SignalName.Pressed);}
            CloseAll();
        }
    }
    private void FrontierCareerGames(bool wantsGame, bool flagship)
    {
        var open=_devMgr.Projects.FirstOrDefault(g=>!g.IsReleased && !g.IsCancelledAfterProto && GameDevManager.UsesFullProduction(g));
        if (open==null && wantsGame && GovernanceCash>150000 && (flagship || GameMonth>=_frontierRunLastGame+8) && _teamMgr.Teams.FirstOrDefault(_devMgr.CanTakeProject) is {} team) {
            string name="Atelier "+GameMonth;
            var engine = Engines.FirstOrDefault(e => !e.IsDeveloping && !e.IsStarterEngine);
            // Sign the first integrated handheld edition as soon as the installed base can buy it.
            bool wantsHandheld = _frontierRunSchool == "value" && _devMgr.ReleasedGameSources().Count() % 3 == 0 ||
                _frontierRunSchool == "integrated" && !FrontierCareerHandheldSold;
            var machine = wantsHandheld
                ? DesignTargets.FirstOrDefault(p => p.Blueprint.Form == IndustryDevice.Handheld && p.PlayerUnits > 0) : null;
            var design = machine == null ? null : new DesignBlueprint { Engineering = DesignBlueprint.Rules.Starter with { Simulation = 15, Assets = 10, Systems = 10 }, Target = SignOwnTarget(machine) };
            open = _devMgr.CreateProject(true, name, GameGenre.ACT, GameTheme.Modern, design?.Target.Platform ?? Platform.PC,
                6, MarketingStrategy.LowKey, 0, flagship ? .70f : .35f, ipName:name, selectedEngine:engine, blueprint:design);
            if (open == null && machine != null)
                open = _devMgr.CreateProject(true, name, GameGenre.ACT, GameTheme.Modern, Platform.PC, 6, MarketingStrategy.LowKey, 0, .35f, ipName:name, selectedEngine:engine);
            if(open!=null && _devMgr.StartDevelopment(open,team)){_frontierRunLastGame=GameMonth;FrontierCareerLog("game-start",new {open.Name,open.Scale,machine=open.PlatformTarget?.Name});}
        }
        if(open!=null) {
            if (PendingGarageDate(open)) ChooseIndustryDate(4);
            if(open.StagePlan is {PlannerId:0} plan && _empMgr.Employees.Where(e=>_devMgr.AvailableForPlanning(open,e)).MaxBy(e=>GameDevManager.PlannerSkill(open,e)) is {} planner) _devMgr.AssignStagePlanner(open,plan,planner);
            if(open.Blueprint?.Prototype?.Phase==PrototypePhase.Review) _devMgr.ResolvePrototype(open,PrototypeChoice.Commit);
            if(GameDevManager.NeedsPlaytestReview(open)) _devMgr.TryApplyPlaytest(open,PlaytestChoice.Keep);
            if(_devMgr.CanReleaseNow(open)){_devMgr.ReleaseGameDirect(open);if(open.IsReleased)FrontierCareerLog("released",new {open.Name,open.ReleaseReviewScore});}
        }
        foreach(var g in _devMgr.ReleasedGameSources().Where(GameDevManager.UsesFullProduction).ToArray()) foreach(var right in new[]{"port","adaptation","merch"}) if(SignCatalogueLicense(g,right)) FrontierCareerLog("catalog-license",new {g.Name,right});
    }
    private bool FrontierCareerHandheldSold => _devMgr.ReleasedGameSources().Any(g =>
        GameDevManager.UsesFullProduction(g) && g.Sales > 0 && g.PlatformTarget?.Own == true &&
        g.PlatformTarget.Specification.Form == IndustryDevice.Handheld);

    private void FrontierCareerDevice(IndustryDevice form,int price,bool custom)
    {
        if(Hardware.Products.Any(p=>p.Blueprint.Form==form && p.Blueprint.Asic==custom) || GovernanceCash<180000) return;
        // The established home console already bids for economy capacity.
        var bid = custom ? IndustryBid.Priority : IndustryBid.Economy;
        Hardware.Draft=new(){Form=form, Price=price, Asic=custom, Bid=bid}; Hardware.DraftName=_frontierRunSchool+" "+form+(custom?" ASIC":"");
        if(CommissionHardware()) FrontierCareerLog("commission",new {form= form.ToString(),price,custom,bid=bid.ToString()});
    }
    private bool _frontierSawAsicOrder;
    private void FrontierCareerObserveAsic()
    {
        var chip = Hardware.Products.FirstOrDefault(p => p.Blueprint.Asic);
        if (chip == null) return;
        if (chip.PaidMaskRepairs > 0 && chip.OriginalMaskNre > 0 && chip.LaunchMonth - chip.RespinMonths == GameMonth)
            FrontierCareerLog("asic-respin", new { chip.Name, chip.PaidMaskRepairs, chip.LaunchMonth });
        if (!_frontierSawAsicOrder && chip.LastSale?.External > 0 && chip.InTransit.Count > 0) {
            _frontierSawAsicOrder = true;
            FrontierCareerLog("asic-prepaid", new { chip.Name, bid = chip.Blueprint.Bid.ToString(), chip.LastSale.External, chip.InTransit, chip.ShippedUnits });
        }
        if (chip.FirstSale?.Month == GameMonth)
            FrontierCareerLog("asic-shipped", new { chip.Name, chip.FirstSale.Units, chip.FirstSale.HardwareGross, chip.PaidMaskRepairs });
    }
    private T FrontierCareerControl<T>(Func<T,bool> match) where T : Control
    {
        return UiLayer.FindChildren("*", "", true, false).OfType<T>().FirstOrDefault(control => {
            if (!control.IsVisibleInTree() || !match(control)) return false;
            for (Node n = control; n != null; n = n.GetParent()) if (n.IsQueuedForDeletion()) return false;
            return true;
        });
    }
    private void FrontierCareerEngine()
    {
        if (Engines.Any(e => !e.IsStarterEngine) || GovernanceCash < 1200000) return;
        if (!_teamMgr.Teams.Any(t => CanAssignEngineTeam(t) && t.GetTotalSkillLevel(SkillType.Program) >= 6)) {
            var free = _empMgr.Employees.Where(e => _teamMgr.TeamOf(e) == null).OrderByDescending(e => e.GetSkillLevel(SkillType.Program)).Take(2).ToList();
            if (free.Sum(e => e.GetSkillLevel(SkillType.Program)) < 6) return;
            _teamMgr.CreateTeam("Engine", free, free[0]);
        }
        var desk = new DevMenu(this);
        desk.ShowEnginePage();
        Button ButtonFor(string key) => FrontierCareerControl<Button>(b => b.Text == Loc.Tr(key) && !b.Disabled);
        ButtonFor("devmenu.new_engine_btn")?.EmitSignal(BaseButton.SignalName.Pressed);
        var input = FrontierCareerControl<LineEdit>(l => l.PlaceholderText == Loc.Tr("devmenu.engine_name_hint"));
        if (input != null) {
            input.Text = "Atelier Engine";
            input.EmitSignal(LineEdit.SignalName.TextChanged, input.Text);
            ButtonFor("devmenu.start_engine")?.EmitSignal(BaseButton.SignalName.Pressed);
        }
        if (Engines.Any(e => !e.IsStarterEngine)) FrontierCareerLog("engine", "Atelier Engine");
        desk.Close(); CloseAll();
    }
    private void FrontierCareerFoundry()
    {
        int node = Math.Min(8, HardwareLimits.Process);
        Hardware.Draft.Process = node;
        double reserve = 280000 + 3 * _empMgr.Employees.Sum(e => e.Salary);
        var old = Hardware.Lines.OrderBy(l => l.Process).FirstOrDefault(l => l.Process < node);
        if (old != null && GovernanceCash > reserve + IndustryHardwareFactory.LinePrice(0,node) * .36 && UpgradeHardwareLine(old))
            FrontierCareerLog("upgrade-line", node);
        if (Hardware.Lines.Count < 20 && GovernanceCash > reserve + HardwareLinePrice(node) && BuyHardwareLine()) FrontierCareerLog("buy-line", node);
    }
    private void FrontierCareerSoftware()
    {
        var frame = EmpireContext();
        if (!Empire.Has(EmpireKind.Software)) Empire.Found(frame,EmpireKind.Software);
        if (!Empire.Has(EmpireKind.OS)) Empire.Found(frame,EmpireKind.OS);
        if (Empire.Find(EmpireKind.Software) is not {} division) return;
        division.Target = 18;
        foreach (var id in new[] { "erp", "db", "eda", "office", "cad" })
            if (GovernanceCash > 220000 && Empire.Launch(frame,id,"NA")) FrontierCareerLog("launch-software", id);
        foreach (var product in Empire.Products) {
            if (product.Model == EmpireModel.License && GovernanceCash > 120000 && Empire.Transition(frame,product,EmpireModel.Oem)) FrontierCareerLog("oem", product.Id);
        }
    }
    private void FrontierCareerHosting()
    {
        if (_serverMgr.HasNoServer || _serverMgr.TakeTenants) return;
        _serverMgr.ShowPanel();
        FrontierCareerControl<Button>(b => b.Name == "Tenants" && !b.Disabled)?.EmitSignal(BaseButton.SignalName.Pressed);
        CloseAll();
    }
    internal string IndustryFrontierCareerResult() => JsonSerializer.Serialize(new {month=GameMonth,closed=Kernel.Month,clock=HasStudioClock,cash=_res.Money,due=StudioDue,school=Frontiers.School,wall=Frontiers.FirstWall,signed=Frontiers.CeremonyMonth,count=Frontiers.ChronicleCount,highlights=Frontiers.SignedHighlights?.Count,employees=FrontierCrew});
    private bool _frontierWorkforceTrial;
    internal void IndustryFrontierWorkforceStep()
    {
        _frontierWorkforceTrial = true;
        IndustryFrontierCareerStep("tools");
        if (GovernanceCash < 4000000 || Empire.Find(EmpireKind.Software) is not {} division) return;
        var f = EmpireContext();
        Empire.Budget = 180000;
        if (division.Labs < .30) Empire.InvestLab(f, division);
    }
    internal string IndustryFrontierWorkforceStatus()
    {
        var division = Empire.Find(EmpireKind.Software);
        return JsonSerializer.Serialize(new { month=GameMonth, named=FrontierNamedResearchers, namedCount=FrontierCrew,
            raw=division?.Staff ?? 0, locked=Empire.Products.Sum(p=>p.Locked), statistical=EmpireFrontierEngineers,
            total=FrontierAvailableResearchers, knowledge=EmpireResearchCapacity, qualified=EmpireFrontierReady,
            gate=FrontierTeamReady, readiness=IndustryWallReadiness("compiler"), cash=GovernanceCash, proof=FrontierProject("compiler")?.Proof ?? 0 });
    }
    internal bool IndustryFrontierWorkforceOrder(string order)
    {
        var f=EmpireContext();
        var division=Empire.Find(EmpireKind.Software);
        if(division==null) return false;
        switch(order) {
            case "hire": division.Target=division.Staff+2; return true;
            case "support": return Empire.Launch(f,"security","NA");
            default: return false;
        }
    }
    internal void IndustryFrontierCareerStep(string school)
    {
        _frontierRunSchool=school;
        if (school == "integrated") FrontierCareerObserveAsic();
        string wall=school switch {"foundry"=>"silicon","integrated" or "value"=>"memory","tools" or "store"=>"compiler",_=>"graphics"};
        string route=wall switch {"silicon"=>"photonics","memory"=>"pim","compiler"=>"verified",_=>"neural"};
        var p=FrontierProject(wall);
        bool hardware=wall is "memory" or "silicon";
        bool creator=school is "indie" or "value" or "integrated" or "store";
        var finished=Frontiers.CeremonyMonth>=0;
        var tech=IndustryTech;
        if(IndustryYear>=1984 && !finished) {
            double cash=GovernanceCash;
            tech.ResearchFocus = school == "foundry" ? "process" : school is "tools" or "store" ? "compiler" : "architecture";
            tech.MonthlyFunding=IndustryWallReadiness(wall)>=100 || cash<900000 ? 0 : cash>4500000 ? 48000 : 12000;
            var choice=tech.Proposals().OrderByDescending(w=>w.Id=="integration" && school=="integrated").ThenByDescending(w=>TechRoadmap.WallIds.Contains(w.Id)).SelectMany(w=>w.Routes.OrderByDescending(r=>r.Id=="asic" && school=="integrated" || r.Id=="compiler" && creator).ThenBy(r=>r.Cost)).FirstOrDefault(r => IndustryRouteKernelReady(r));
            if(choice!=null && cash>choice.Cost+220000) AuthorizeIndustryRoute(choice,GameMonth);
            if (school == "tools" && tech.License == null && tech.GenerationLicenses is not { Count: > 0 } &&
                tech.Generation > tech.LastLicensedGeneration && tech.HasNegotiableGeneration(frontier: true)) {
                const bool frontier = true, exclusive = false;
                int term = TechnologyTrade.Value.NegotiatedTermMonths
                    .OrderBy(months => Math.Abs(months - IndustryTechnologyState.ContractMonths(frontier))).First();
                double floor = GenerationPriceFloor(frontier, term, exclusive);
                var offer = MarketRivals.Firms.OrderByDescending(f => f.MarketShare).ThenBy(f => f.Name, StringComparer.Ordinal)
                    .Select(f => (Buyer: f, Fee: GenerationLicenseBid(f, frontier, exclusive).Bid))
                    .FirstOrDefault(quote => quote.Fee >= floor);
                if (offer.Buyer != null) SignGenerationLicense(offer.Buyer, frontier, exclusive, term, offer.Fee, GameMonth);
            }
            if(tech.CompilerAvailable && creator) tech.AssemblyPercent=0;
        } else if(finished) tech.MonthlyFunding=0;
        if(IndustryYear>=1986 && !finished){
            if(school=="integrated") FrontierCareerDevice(IndustryDevice.Home,149,false);
            if((school is "value" or "integrated") && IndustryYear>=1990) FrontierCareerDevice(IndustryDevice.Handheld,119,false);
            if(school=="integrated" && tech.HasRoute("asic"))FrontierCareerDevice(IndustryDevice.Coprocessor,129,true);
            if(school=="foundry" && IndustryYear>=1989) FrontierCareerFoundry();
            if(wall=="memory" && IndustryYear>=1989 && Hardware.Lines.Count+(p?.ConvertedLine==null?0:1)<2 && GovernanceCash>220000)BuyHardwareLine();
            if(hardware)foreach(var line in Hardware.Lines)line.RentIdle=true;
            if(school=="tools" && GameMonth%6==0){
                if(OsProduct.Release==null && EngineeringDevices().FirstOrDefault(t=>!t.Archived && (t.Id!="draft" || OsHardwareReady(t.Board))) is {} referenceDevice){ObserveOperatingSystemContracts();OsProduct.Publish(GameMonth,IndustryOsDistribution.Embedded,referenceDevice.Board,Engineering.Researched,tech.CompilerMaturity,tech.CompilerAvailable,OsBalance.Value,OsPay);}
                FrontierCareerSoftware();}
            if((school=="store" || IndustryWallReadiness(wall)>=70) && GovernanceCash>700000 && _serverMgr.CurrentTier<ServerTier.Standard)_serverMgr.UpgradeServer();
            if(school=="store" && IndustryYear>=1998 && GameMonth%3==0 && CommerceTrial("store")?.Joined is not >=0) JoinIndustryCommerce(IndustryCommerceConcept.All.Single(x=>x.Id=="store"));
        }
        if (GameMonth%3==0) FrontierCareerHosting();
        if (school=="integrated" && !finished) FrontierCareerEngine();
        bool atLab=!finished && (p!=null || IndustryWallReadiness(wall)>=95 && GovernanceCash>1500000);
        int target=atLab ? 6 : school=="integrated" && GovernanceCash>1400000 ? 3 : 1;
        if(_empMgr.Employees.Any(e=>e.MonthsBeforeRetirement(GameMonth)<=48))target=Math.Max(2,target);
        // After the pilot, the independent studio returns to its development roster.
        if (finished && school == "indie" && _empMgr.Employees.Count > 2) {
            var surplus = _empMgr.Employees.Where(e => e.CanLeaveVoluntarily && _teamMgr.TeamOf(e) == null)
                .OrderByDescending(e => e.Salary).ThenBy(e => e.Id).Take(_empMgr.Employees.Count - 2).ToArray();
            foreach (var employee in surplus) {
                _empMgr.DismissEmployee(employee);
                FrontierCareerLog("close-research-post", new { employee.Id, employee.Salary });
            }
        }
        if(GameMonth%2==0 && !_frontierWorkforceTrial) FrontierCareerRecruit(target);
        if(_teamMgr.Teams.Count==0 && _empMgr.Employees.FirstOrDefault() is {} first)_teamMgr.CreateTeam("Studio",new(){first},first);
        bool ownFlagship=school=="integrated" && !finished && IndustryTech.ToolchainFlagships < 1 && Engines.Any(e=>!e.IsStarterEngine && !e.IsDeveloping);
        bool wantsGame=creator && (GameMonth>16 || GovernanceCash>650000);
        FrontierCareerGames(wantsGame,ownFlagship);
        if(!_frontierWorkforceTrial && !finished && IndustryYear>=1988 && IndustryWallReadiness(wall)>=100 && p==null && StartIndustryFrontier(route))FrontierCareerLog("pilot",route);
        p=FrontierProject(wall);
        if(p?.Stage==IndustryFrontierStage.Proven){var candidate=_devMgr.Projects.FirstOrDefault(FrontierCandidate);string id=school=="store" ? "@store" : school=="tools" && FrontierDeploymentLive("@software") ? "@software" : candidate?.DesktopId ?? "";if(FundIndustryValidation(wall,hardware?3:1,id))FrontierCareerLog("validation",id);}
        if(p?.Stage==IndustryFrontierStage.Validation && FrontierCommercial(p) && (school!="value" || FrontierValueCatalogue) && (school!="integrated" || FrontierCareerHandheldSold && tech.ToolchainFlagships>0 && Hardware.Products.Any(h=>h.Blueprint.Asic && h.ShippedUnits>0))) {
            ShowIndustryDesk("endgame");
            var ship = FrontierCareerControl<Button>(b => !b.Disabled && b.Text == FrontierText("ship"));
            ship?.EmitSignal(BaseButton.SignalName.Pressed);
            if (Frontiers.CeremonyMonth >= 0) FrontierCareerLog("shipped",new {wall,school=Frontiers.School,Frontiers.CeremonyMonth,Frontiers.ChronicleCount,p.Accepted,p.Lots,p.Flagship,p.Spent,
                ceremonyVisible=FrontierCareerControl<Control>(c => c.Name == "IndustryCompletionChronicle") != null});
            CloseAll();
        }
        if (!_frontierWorkforceTrial || !EmpireFrontierReady) FrontierCareerContracts();
        if(GameMonth%12==0 || GameMonth>=535 && GameMonth<=541) FrontierCareerLog("year",new {cash=GovernanceCash,clock=HasStudioClock,staff=FrontierCrew,research=FrontierAvailableResearchers,tech=tech.WallsCleared,engine=tech.ToolchainFlagships,breakthrough=IndustryBreakthroughFactor,market=FrontierDeploymentLive("@store"),software=FrontierSoftwareCustomers,rent=Hardware.LastRent,ready=IndustryWallReadiness(wall),phase=_devMgr.Projects.FirstOrDefault(g=>!g.IsReleased)?.Phase.ToString(),games=_devMgr.ReleasedGameSources().Count(),lines=Hardware.Lines.Count,units=Hardware.ShippedUnits,schoolScores=FrontierSchools().ToDictionary(s=>s.Id,s=>s.Score),proof=p?.Proof,validation=p?.Validation,debt=StudioDue});
    }
}
#endif