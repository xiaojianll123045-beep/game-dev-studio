using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;

public partial class GameManager
{
    private static string PcText(string key,params object[] args) => args.Length==0 ? Loc.Tr("computer."+key) : Loc.TrF("computer."+key,args);
    private static HFlowContainer ComputerFieldRow(Container box, string title)
    {
        var row = WorkspaceUi.Actions();
        box.AddChild(row);
        var caption = WorkspaceUi.Text(title);
        caption.AutowrapMode = TextServer.AutowrapMode.Off;
        row.AddChild(caption);
        return row;
    }

    private static OptionButton ComputerPick(Container box,string title,string[] labels,int selected,Action<int> changed)
    {
        var row = ComputerFieldRow(box, title);
        var pick=HardwareEngineeringPicker(); row.AddChild(pick);
        foreach(string label in labels) pick.AddItem(label);
        if(labels.Length>0) pick.Select(Math.Clamp(selected,0,labels.Length-1)); else pick.Disabled=true;
        pick.ItemSelected+=index=>changed((int)index); return pick;
    }
    private static SpinBox ComputerNumber(Container box,string label,double value,Action<double> change)
    {
        var row = ComputerFieldRow(box, label);
        var field=new SpinBox{MinValue=0,MaxValue=int.MaxValue,Step=1,Value=value,CustomMinimumSize=new(135,0)};
        row.AddChild(field); field.ValueChanged+=change.Invoke; return field;
    }
    private string CampusComputerKey(int floor,string piece)
    {
        var path=piece.Split('/');
        if(path.Length<3 || path[0]!="Office") return null;
        if(path.Length==4 && path[1]=="garage" && int.TryParse(path[2],out var x) && int.TryParse(path[3],out var y)) return _roomMgr.DeskSocket(new(x,y));
        if (path.Length == 5 && path[1] == "site" && int.TryParse(path[2], out int title) &&
            int.TryParse(path[3], out int room) && int.TryParse(path[4], out int number))
            return WorkplaceSocket(new WorkplaceSeat(-title, room, number));
        return path.Length==3?$"floor/{floor}/{path[1]}/{path[2]}":null;
    }
    internal ComputerAsset ComputerAtWorkstation(string seat)
    {
        if (seat != null && _workDeviceUsers.TryGetValue(seat, out int employee) &&
            _workplace?.People.GetValueOrDefault(employee) is { Approved: true, Home: false })
            return CurrentComputer(AssignedWorkSocket(employee));
        return CurrentComputer(seat);
    }

    private CampusProp BindComputer(CampusProp piece, int floor)
    {
        string key = CampusComputerKey(floor, piece.Kind);
        if (key == null) return piece;
        var asset = ComputerAtWorkstation(key);
        return piece with { ComputerSeat = key, ComputerModel = asset?.Build.Model,
            FlatDisplay = asset?.Build.Parts.Any(id => id.StartsWith("lcd", StringComparison.Ordinal)) == true };
    }

    private CampusSurveyView BindSurveyComputers(CampusSurveyView view, int floor) => view == null ? null :
        view with { WorkDesks = view.WorkDesks.Select(desk => BindComputer(desk, floor)).ToArray() };

    // A surveyed socket's negative Floor identifies the entire title. Its room identifies the storey.
    private ComputerSeat[] ComputerFloorSeats(int floor)
    {
        var map = HasIndustryCampaign ? Estate.Floors.Find(f => f.Id == floor) : null;
        if (map == null || map.TitleId == 0) return OfficeSeats().Where(s => s.Floor == floor).ToArray();
        var site = Estate.Sites().FirstOrDefault(t => t.Id == map.TitleId);
        if (site == null) return [];
        var rooms = site.Layout.Spaces.Where(r => r.Level == map.PlanLevel).Select(r => r.Id).ToHashSet();
        return _workSeats.Keys.Where(k => k.Floor == -site.Id && rooms.Contains(k.Room) || k.Floor == floor && IsStudioSeat(k))
            .Select(k => new ComputerSeat(WorkplaceSocket(k), floor, "office", _workOccupants.TryGetValue(k, out int id) ? id : null)).ToArray();
    }

    private string[] TeamComputerTargets(Team team) => team?.Members
        .Select(e => _workplace?.People.GetValueOrDefault(e.Id)?.Occupied is {} k ? WorkplaceSocket(k) : ComputerSeatFor(e.Id))
        .Where(k => k != null && !WorkplaceVirtualSocket(k)).Distinct().ToArray() ?? [];

    private string[] ComputerTargets(string seat, int floor, int scope, string team)
    {
        var onFloor = ComputerFloorSeats(floor);
        var chosen = onFloor.FirstOrDefault(s => s.Id == seat);
        if (chosen == null) return [];
        if (scope == 1) return onFloor.Where(s => s.Kind == chosen.Kind).Select(s => s.Id).ToArray();
        if (scope == 2) return TeamComputerTargets(_teamMgr.Teams.FirstOrDefault(t => t.DesktopId == team));
        return [seat];
    }

    private enum ComputerAction { Replace = 0, Upgrade = 1, Repair = 2, Sell = 3, Floor = 4, Team = 5 }
    private static void MarkComputerSelection(Node node, string seat, int floor, long assetId)
    {
        node.SetMeta("selected_computer", seat);
        node.SetMeta("selected_floor", floor.ToString(CultureInfo.InvariantCulture));
        node.SetMeta("selected_asset_id", assetId.ToString(CultureInfo.InvariantCulture));
    }

    private bool CanOrderComputers(string[] targets, string role, double? upgradeBudget = null)
    {
        if (targets.Length == 0 || targets.Any(key => Computers.Seats.GetValueOrDefault(key) is { SwitchMonth: not null } or { Active.Owner: not null }
            || !WorkplaceAutoEquip(new ComputerSeat(key, 0, "office", null)))) return false;
        IEnumerable<OfficeComputerBuild> Configurations(ComputerModel model) {
            var standard = NewOfficeBuild(model.Id);
            yield return standard;
            // A manual quote may omit optional parts or reuse a matching shared host.
            yield return standard with { Parts = standard.Parts.Where(id => PC.Part(id).Group is "cpu" or "ram" or "board" or "power" or "case" or "input").ToArray() };
            if (model.Id == "terminal") foreach (var host in Computers.Hosts.Values.Where(h => !h.Disposed && !h.Broken)) yield return host.Build;
        }
        foreach (var model in PC.Models.Where(m => WorldTechnology.IsAvailable(m.Tech))) {
            var builds = upgradeBudget.HasValue ? UpgradeBuilds(model, role) : Configurations(model);
            if (builds.SelectMany(OfficeOffers).Any(o => PlanComputers(targets, o, upgradeBudget ?? double.MaxValue) != null)) return true;
        }
        return false;
    }

    private bool CanRepairComputer(string seat)
    {
        var parts = RepairTargets(seat);
        return parts.Length > 0 && _res.CanSpendExactMoney(parts.Sum(RepairPrice));
    }

    internal bool OpenComputerContext(Control owner, string seat, int floor, Vector2 pointer, Action leaveBuilder = null)
    {
        if (_computers == null || seat == null || !ComputerFloorSeats(floor).Any(s => s.Id == seat)) return false;
        IndexComputerSeats(OfficeSeats().ToArray());
        var menu = new PopupMenu { Name = "OfficeComputerContextMenu" };
        // SubViewportContainer manages the size and input of its direct Viewport children.
        (owner is CampusView ? owner.GetParent() : owner).AddChild(menu);
        long assetId = ComputerAtWorkstation(seat)?.Id ?? 0;
        MarkComputerSelection(owner, seat, floor, assetId);
        MarkComputerSelection(menu, seat, floor, assetId);
        string role = SeatRole(seat);
        void Add(ComputerAction action, string key, bool enabled) {
            int index = menu.ItemCount;
            menu.AddItem(PcText(key), (int)action);
            menu.SetItemMetadata(index, "computer." + key);
            menu.SetItemDisabled(index, !enabled);
        }
        bool CanManage(string[] keys) => keys.Length > 0 && (PlanComputers(keys, null, 0) != null || CanOrderComputers(keys, role));
        string team = _teamMgr.Teams.OrderByDescending(t => t.Members.Any(e => ComputerSeatFor(e.Id) == seat))
            .FirstOrDefault(t => CanManage(TeamComputerTargets(t)))?.DesktopId;
        Add(ComputerAction.Replace, "replace", CanOrderComputers([seat], role));
        Add(ComputerAction.Upgrade, "upgrade", CanOrderComputers([seat], role, Computers.Policy.Ceiling));
        Add(ComputerAction.Repair, "repair", CanRepairComputer(seat));
        Add(ComputerAction.Sell, "sell", PlanComputers([seat], null, 0) != null);
        Add(ComputerAction.Floor, "floor", CanManage(ComputerTargets(seat, floor, 1, null)));
        Add(ComputerAction.Team, "team", team != null);
        menu.IdPressed += id => {
            int index = menu.GetItemIndex((int)id);
            if (index < 0 || menu.IsItemDisabled(index) || !Alive(owner) || !owner.IsVisibleInTree()
                || owner is CampusView && (!_campusInspect || _campusGallery || _campusFloor != floor)
                || !ComputerFloorSeats(floor).Any(s => s.Id == seat) || (ComputerAtWorkstation(seat)?.Id ?? 0) != assetId) return;
            leaveBuilder?.Invoke();
            OpenComputerDesk(seat, floor, (ComputerAction)id, team);
        };
        menu.PopupHide += menu.QueueFree;
        UiContextMenu.Open(menu, owner, pointer);
        return true;
    }
    private static string ComputerModelLabel(ComputerModel model) =>
        $"{model.Name} · {Loc.Tr("encyclopedia.level")} {model.Rank} · {PcText("relative", PC.ModelIndex(model.Id))}";

    private string ComputerDescription(ComputerAsset a)
    {
        if(a==null) return PcText("empty");
        var model=PC.Model(a.Build.Model);
        var host=Computers.Hosts.GetValueOrDefault(a.Host);
        double risk = ComputerFailureRisk(a, ComputerRoomTemperatures());
        return PcText("asset",a.Id,model == null ? PcText("legacy") : ComputerModelLabel(model),PcText(a.Source),a.Supplier,Running(a)?PcText("working"):PcText("broken")) + "\n" +
            string.Join("  ·  ",PC.Roles.Select((r,i)=>PcText(r)+" ×"+a.Work[i].ToString("0.00")))+"\n"+
            PcText("relative", a.RelativePerformance ?? PC.LegacyRelativePerformance(a.Performance)) + "\n" +
            PcText("spec",a.Performance,a.Watts,PC.NoiseBase+PC.NoiseScale*a.Watts,1-risk,risk,a.WarrantyUntil,GrossComputerResidual(a),PcText(model?.Upgradeable==true?"yes":"no"))+
            (a.Host==0?"":"\n"+PcText("host",a.Host,Computers.Seats.Values.Count(s=>s.Active?.Host==a.Host),PC.HostCapacity,host?.Watts??0))+
            (a.Source!="lease"?"":"\n"+PcText("term",a.Rent,a.LeaseUntil))+"\n"+string.Join(" · ",a.Build.Parts.Select(id=>PC.Part(id)?.Name));
    }
    private void OpenComputerDesk(string seat, int floor, ComputerAction action, string teamId)
    {
        if(!ComputerFloorSeats(floor).Any(s => s.Id == seat)) return;
        _campusToolsCollapsed=true;SetCampusToolsVisibility();
        var body=CampusWindowBody(PcText("title"),"OfficeComputers");
        body.Name = "OfficeComputerDeskPanel";
        string role=SeatRole(seat);
        string modelId=ComputerAtWorkstation(seat)?.Build.Model;
        var models=PC.Models.Where(m=>WorldTechnology.IsAvailable(m.Tech)).ToArray();
        if(!models.Any(m=>m.Id==modelId)) modelId=models.FirstOrDefault()?.Id;
        var cfg = modelId == null ? null : NewOfficeBuild(modelId);
        string offerKey=null,notice=""; double budget=Computers.Policy.Ceiling; int scope=action switch { ComputerAction.Floor => 1, ComputerAction.Team => 2, _ => 0 }; bool configure=false,policy=false; int preset = 1;
        var actions=WorkspaceUi.Stack(); actions.Name="OfficeComputerPreview"; body.AddChild(actions);
        var panel=WorkspaceUi.Stack(); body.AddChild(panel);
        string[] Targets() => ComputerTargets(seat, floor, scope, teamId);
        string[] RepairScope() => scope == 1 ? ComputerFloorSeats(floor).Select(s => s.Id).ToArray() : Targets();
        (long Id, double Price)[] RepairQuote() => BatchRepairTargets(RepairScope()).Select(a => (a.Id, RepairPrice(a))).ToArray();
        ComputerOrder Upgrade() {
            var targets = Targets();
            return targets.Length == 0 ? null : BestComputerOrder(targets, role, budget);
        }
        ComputerOrder Sale() => PlanComputers(Targets(), null, budget);
        void BeginPreview() {
            WorkspaceUi.Clear(actions);
            string scopeName = scope switch { 1 => PcText("floor"), 2 => _teamMgr.Teams.FirstOrDefault(t => t.DesktopId == teamId)?.Name, _ => null };
            actions.AddChild(WorkspaceUi.Text($"{PcText("seat")} {seat}" + (scopeName == null ? "" : " · " + scopeName)));
            if (body.GetParent() is ScrollContainer scroll) scroll.ScrollVertical = 0;
        }
        void Confirm(string caption, Action apply) {
            var confirm = WorkspaceUi.ActionButton(caption, apply, true);
            confirm.Name = "OfficeComputerConfirm";
            actions.AddChild(confirm);
        }
        void PreviewRepair() {
            BeginPreview();
            var quote = RepairQuote();
            int month = GameMonth;
            double total = quote.Sum(p => p.Price);
            if (quote.Length == 0 || !_res.CanSpendExactMoney(total)) {
                actions.AddChild(WorkspaceUi.Text(PcText("unavailable")));
                return;
            }
            panel.Hide();
            var summary = WorkspaceUi.Text(scope == 0 ? PcText("repair_total", total) : PcText("asset_count", quote.Length) + " · " + PcText("repair_total", total));
            summary.Name = "OfficeComputerRepairTotal";
            actions.AddChild(summary);
            Confirm(PcText("fix", total), () => {
                bool matches = month == GameMonth && quote.SequenceEqual(RepairQuote());
                bool repaired = matches && (scope == 0 ? RepairComputer(seat) : RepairComputerAssets(BatchRepairTargets(RepairScope())));
                notice = repaired ? PcText("fixed") : PcText("changed");
                Draw();
            });
            var cancel = WorkspaceUi.ActionButton(Loc.Tr("ui.cancel"), Draw);
            cancel.Name = "OfficeComputerRepairCancel";
            actions.AddChild(cancel);
        }
        void Preview(Func<ComputerOrder> compute) {
            BeginPreview(); var plan=compute();
            if(plan==null) { actions.AddChild(WorkspaceUi.Text(PcText("unavailable"))); return; }
            var signature=ComputerSignature(plan,GameMonth); var q=plan.Offer;
            if (q == null) {
                double gross = plan.Returns.Sum(GrossComputerResidual);
                actions.AddChild(WorkspaceUi.Text(PcText("sale_breakdown",plan.Seats.Length,gross,gross-plan.Recovery,plan.Recovery,GameMonth+1)));
            } else {
                actions.AddChild(WorkspaceUi.Text(PcText("preview",plan.Seats.Length,plan.Cash,plan.Recovery,plan.Cash-plan.Recovery,GameMonth+1,plan.BudgetUsed)));
            }
            if(q!=null) actions.AddChild(WorkspaceUi.Text(PcText("quoted",ComputerModelLabel(PC.Model(q.Build.Model)),PcText(q.Source),q.Quote.Retail,q.Quote.Performance,q.Quote.Watts)+"\n"+
                string.Join(" · ",q.Build.Parts.Select(id=>PC.Part(id).Name))+"\n"+string.Join("  ·  ",PC.Work(q.Build,q.Quote.Performance).Select((v,i)=>PcText(PC.Roles[i])+" ×"+v.ToString("0.00")))));
            Confirm(PcText("confirm"), ()=>{
                var fresh=compute(); notice=fresh!=null && signature==ComputerSignature(fresh,GameMonth) && CommitComputers(fresh)?PcText("posted"):PcText("changed"); Draw();
            });
        }
        void Draw() {
            panel.Show();
            WorkspaceUi.Clear(panel); WorkspaceUi.Clear(actions);
            if(notice.Length>0) panel.AddChild(WorkspaceUi.Text(notice));
            panel.AddChild(WorkspaceUi.Text(ComputerDescription(ComputerAtWorkstation(seat))));
            if(Computers.Seats.GetValueOrDefault(seat)?.SwitchMonth is int due) panel.AddChild(WorkspaceUi.Text(PcText("pending",due)+"\n"+ComputerDescription(Computers.Seats[seat].Next)));
            MarkComputerSelection(body, seat, floor, ComputerAtWorkstation(seat)?.Id ?? 0);
            body.SetMeta("selected_scope", scope);
            var onFloor=ComputerFloorSeats(floor);
            ComputerPick(panel,PcText("seat"),onFloor.Select(s=>s.Id).ToArray(),Array.FindIndex(onFloor,s=>s.Id==seat),i=>{seat=onFloor[i].Id;role=SeatRole(seat);Draw();});
            ComputerPick(panel,PcText("scope"),new[]{PcText("single"),PcText("floor"),PcText("team")},scope,i=>{scope=i;Draw();});
            if(scope==2) { var teams=_teamMgr.Teams.ToArray();
                if(!teams.Any(t=>t.DesktopId==teamId)) teamId=teams.FirstOrDefault()?.DesktopId;
                ComputerPick(panel,PcText("team"),teams.Select(t=>t.Name).ToArray(),Array.FindIndex(teams,t=>t.DesktopId==teamId),i=>{teamId=teams[i].DesktopId;Draw();}); }
            ComputerPick(panel, PcText("role"), PC.Roles.Select(r => PcText(r)).ToArray(), Array.IndexOf(PC.Roles, role), i => {
                role = PC.Roles[i];
                if (preset == 2 && modelId != null) { cfg = OfficeAssemblyPreset(modelId, role, preset); offerKey = null; }
                Draw();
            });
            ComputerNumber(panel,PcText("budget"),budget,v=>{budget=v;WorkspaceUi.Clear(actions);});
            ComputerPick(panel,PcText("model"),models.Select(ComputerModelLabel).ToArray(),Array.FindIndex(models,m=>m.Id==modelId),i=>{
                modelId = models[i].Id;
                if (preset == 3) preset = 1;
                cfg = OfficeAssemblyPreset(modelId, role, preset); offerKey = null; Draw();});
            if(cfg!=null) {
                var selectedModel=PC.Model(cfg.Model);
                panel.AddChild(WorkspaceUi.Text(PcText("benchmark",selectedModel.Year,selectedModel.Benchmark)));
                panel.AddChild(WorkspaceUi.ActionButton(PcText("configure"),()=>{configure=!configure;Draw();}));
                if(configure) {
                    ComputerPick(panel, PcText("preset"), new[]{PcText("economy"), Loc.Tr("dev.polish_standard"), PcText("high_performance"), PcText("custom")},
                        preset, i => { if (i != 3) cfg = OfficeAssemblyPreset(modelId, role, i); preset = i; offerKey = null; Draw(); });
                    var quote = Assembly(cfg).Quote;
                    panel.AddChild(WorkspaceUi.Text(PcText("quoted", ComputerModelLabel(selectedModel), PcText("assembly"), quote.Retail,
                        quote.Performance, quote.Watts)));
                    foreach(var group in PC.Parts.Where(p=>OfficePartAvailable(p, modelId)).GroupBy(p=>p.Group)) {
                        var options=group.ToList(); bool required=group.Key is "cpu" or "ram" or "board" or "power" or "case" or "input";
                        if(!required) options.Insert(0,null);
                        ComputerPick(panel,PcText("part."+group.Key),options.Select(p=>p?.Name??PcText("none")).ToArray(),options.FindIndex(p=>p!=null && cfg.Parts.Contains(p.Id)),i=>{
                            var parts=cfg.Parts.Where(id=>PC.Part(id).Group!=group.Key); if(options[i]!=null) parts=parts.Append(options[i].Id);
                            cfg=cfg with {Parts=parts.Order(StringComparer.Ordinal).ToArray()};preset=3;offerKey=null;Draw();});
                    }
                    panel.AddChild(WorkspaceUi.ActionButton(PcText("copydraft"),()=>{
                        WorkspaceUi.Clear(actions); actions.AddChild(WorkspaceUi.ActionButton(PcText("keepdraft"),()=>{
                            Hardware.Draft=AssemblyBoard(cfg);notice=PcText("draftsaved");Draw();},true));
                    }));
                }
                var offers=OfficeOffers(cfg).ToArray(); int index=Array.FindIndex(offers,o=>o.Key==offerKey);
                if(index<0 && offers.Length>0) offerKey=offers[index=0].Key;
                ComputerPick(panel,PcText("source"),offers.Select(o=>PcText(o.Key.StartsWith("draft/")?"draft":o.Source)+" "+o.Supplier+" · ¥"+(o.Source=="own"?o.Basis:o.Price).ToString("N2")).ToArray(),index,i=>{offerKey=offers[i].Key;Draw();});
                if (index >= 0 && offers[index].Source == "lease") panel.AddChild(WorkspaceUi.Text(
                    PcText("term",offers[index].Price,GameMonth + 1 + PC.LeaseTerm) + " · " + U06Months(PC.LeaseTerm) + " · " + U06Text("lease")));
                panel.AddChild(WorkspaceUi.ActionButton(PcText("replace"),()=>Preview(()=>OfficeOffers(cfg).FirstOrDefault(o=>o.Key==offerKey) is {} offer ? PlanComputers(Targets(),offer,budget) : null)));
            }
            panel.AddChild(WorkspaceUi.ActionButton(PcText("upgrade"),()=>Preview(Upgrade)));
            var repair = RepairQuote();
            double repairTotal = repair.Sum(p => p.Price);
            var fix = WorkspaceUi.ActionButton(PcText("fix", repairTotal), PreviewRepair);
            fix.Disabled = repair.Length == 0 || !_res.CanSpendExactMoney(repairTotal);
            panel.AddChild(fix);
            var autoRepair = new CheckButton { Text = PcText("auto_repair"), ButtonPressed = Computers.AutoRepair };
            panel.AddChild(autoRepair);
            autoRepair.Toggled += enabled => Computers.AutoRepair = enabled;
            panel.AddChild(WorkspaceUi.ActionButton(PcText("sell"),()=>Preview(Sale),caution:true));
            panel.AddChild(WorkspaceUi.ActionButton(PcText("policy"),()=>{policy=!policy;Draw();}));
            if(policy) DrawOfficeComputerPolicy(panel,models,role,Draw);
        }
        Draw();
        if (action == ComputerAction.Upgrade) Preview(Upgrade);
        if (action == ComputerAction.Repair) PreviewRepair();
        if (action == ComputerAction.Sell) Preview(Sale);
    }
    private string ComputerSignature(ComputerOrder p,int month) => System.Text.Json.JsonSerializer.Serialize(new {
        month,p.Seats,p.Hosts,old=p.Returns.Select(a=>a.Id),p.Cash,p.Recovery,p.BudgetUsed,key=p.Offer?.Key,build=p.Offer?.Build,basis=p.Offer?.Basis,
        perf=p.Offer?.Quote.Performance,watts=p.Offer?.Quote.Watts });
    private void DrawOfficeComputerPolicy(VBoxContainer box,ComputerModel[] models,string role,Action refresh)
    {
        var p=Computers.Policy;
        var toggle=new CheckButton{Text=PcText("auto"),ButtonPressed=p.Enabled}; box.AddChild(toggle);
        toggle.Toggled += on => {
            Automation.OwnsComputerPolicy = false;
            Computers.Policy = Computers.Policy with { Enabled = on };
        };
        ComputerNumber(box,PcText("interval"),p.Interval,v=>Computers.Policy=Computers.Policy with {Interval=Math.Max(1,(int)v)});
        ComputerNumber(box,PcText("ceiling"),p.Ceiling,v=>Computers.Policy=Computers.Policy with {Ceiling=v});
        ComputerNumber(box, PcText("minimum_performance"), p.MinimumPerformance,
            value => Computers.Policy = Computers.Policy with { MinimumPerformance = value });
        var preferStock = new CheckButton { Text = PcText("stock_first"), ButtonPressed = p.OwnStockFirst };
        box.AddChild(preferStock);
        preferStock.Toggled += enabled => Computers.Policy = Computers.Policy with { OwnStockFirst = enabled };
        var sources = ComputerPolicy.SourceOptions;
        ComputerPick(box, PcText("source"), sources.Select(source => PcText(source ?? "any")).ToArray(),
            Array.IndexOf(sources, p.PreferredSource), index => Computers.Policy = Computers.Policy with { PreferredSource = sources[index] });
        string current=p.RoleModels.GetValueOrDefault(role);
        ComputerPick(box,PcText(role),new[]{PcText("any")}.Concat(models.Select(ComputerModelLabel)).ToArray(),1+Array.FindIndex(models,m=>m.Id==current),i=>{
            if(i==0) Computers.Policy.RoleModels.Remove(role); else Computers.Policy.RoleModels[role]=models[i-1].Id; refresh();});
    }
}
