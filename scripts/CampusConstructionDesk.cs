using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    private static string BuildStorey(int storey) => storey < 0
        ? Loc.TrF("campus_build.basement", -storey)
        : Loc.TrF("campus_build.storey", storey + 1);

    private static string BuildReason(CampusPlanError error)
    {
        string key = "campus_build.error." + error.Message;
        string reason = Loc.Tr(Loc.HasKey(key) ? key : "campus_build.error.unknown");
        if (string.IsNullOrEmpty(error.Target)) return reason;

        string target = error.Target;
        if (error.Message == "egress")
        {
            var parts = target.Split("F / #", StringSplitOptions.None);
            if (parts.Length == 2 && int.TryParse(parts[0], out int floor) && int.TryParse(parts[1], out int room))
                target = Loc.TrF("campus_build.error.egress_target", BuildStorey(floor - 1), room);
        }
        else if (BuildRules.Items.ContainsKey(target))
            target = Loc.Tr("campus_build.item." + target);
        else if (BuildRules.Rooms.ContainsKey(target))
            target = Loc.Tr("campus_build.room." + target);

        return Loc.TrF("campus_build.error.with_target", reason, target);
    }
    private string ConstructionRentalSummary(CampusRental rental)
    {
        int month = rental.Active ? rental.Ends : rental.Starts;
        return Loc.TrF(rental.Active ? "campus_build.lease_ends" : "campus_build.lease_listed",
            Loc.TrF("industry.date", CalendarYearAt(month), month % 12 + 1), rental.Rent);
    }

    private void AddTitledFloorTools(Container parent,CampusFloor floor) {
        var site=Estate.Construction.Titles.First(s=>s.Id==floor.TitleId);var level=site.Facts.Floors.First(f=>f.Id==floor.PlanLevel);
        var row=WorkspaceUi.Actions();parent.AddChild(row);row.AddChild(WorkspaceUi.Text(Loc.TrF("campus_build.floor_summary",site.Id,BuildStorey(level.Storey),level.Area),15,StudioSurfaces.Ink));
        row.AddChild(WorkspaceUi.ActionButton(Loc.Tr("campus_build.spatial"),()=>OpenSpatialDesk(site,level.Id)));
        row.AddChild(WorkspaceUi.ActionButton(Loc.Tr("campus_build.land_and_floor"),()=>OpenConstructionDesk(site.Region,site.Division,floor.Tier,site,level.Id)));
        if (_campusPage == CampusShelf.Property && site.Rentals.Find(r => r.Level == 0 && r.Room == 0) is {} propertyRental) {
            row.AddChild(WorkspaceUi.Text(ConstructionRentalSummary(propertyRental), 14));
            var endLease = WorkspaceUi.ActionButton(Loc.Tr("campus_build.action.end_lease"),
                () => ChangeConstructionRental(site, 0, 0, propertyRental.Years));
            endLease.Disabled = !CanEndConstructionRental(site, propertyRental, GameMonth);
            row.AddChild(endLease);
        }
        var totals=CampusEstate.ConstructionSiteStats(site,CR,FacilityAccess,CampusStaff(site.Division,site.Region));
        parent.AddChild(WorkspaceUi.Text(Loc.TrF("campus_build.site_stats",CText("Office"),totals.Seats,CText("Lab"),totals.Lab,totals.Upkeep),14,StudioSurfaces.Ink));
        if(_campusPage==CampusShelf.Property&&CanBuildCampusHeritage(floor))row.AddChild(WorkspaceUi.ActionButton(CText("heritage"),()=>Feedback(BuildCampusHeritage(floor))));
    }
    internal static void ChangeConstructionDoorType(CampusBuildPlan draft, CampusOpening door, string kind)
    {
        draft.Openings[draft.Openings.IndexOf(door)] = door with { Kind = kind };
    }

    private void OpenConstructionDesk(string region,string owner,CampusTier tier,CampusTitle selected=null,int initialLevel=0) {
        EnsureCampusZoning(region);
        if(!ConstructionOwner(owner,region))owner="Studio";if(selected!=null)tier=(CampusTier)selected.Tier;
        var body=CampusWindowBody(Loc.TrF("campus_build.window",CampusRegionName(region)),"CampusLandRegister");
        var path=new List<CampusPoint>();CampusPoint? cursor=null;CampusTitle site=selected;CampusBuildPlan original=site?.Layout,plan=original?.Copy()??new();
        int levelId=initialLevel,roomId=0,to=0,edge=0,above=1,basements=0,units=8,grade=0,qty=1;double? insulation=null;double height=3,bridgeWidth=1;int shaftId=0,hostStoreys=3,leaseNumber=1;
        string kind="open_studio",material="brick",glass="single",window="casement",roof="flat",structure="slab",surface="concrete",ceiling="exposed",paint="ivory",opening="straight",shaftKind="straight",device="extinguisher",location="suburb",tool=selected?.StarterGarage==true?"point":"polygon";
        string note="";bool error=false,services=true;Vector2? center=null;float zoom=6;CampusConstructionMap map=null;string chosenBlueprint="";
        CampusBuildPlan undo = null, redo = null;
        int rangeEnd = 0;
        var copyTargets = new SortedSet<int>();
        CampusOpeningSelection openingSelection = null;
        double? liftPit = null, shaftPit = null;
        CampusPoint[] splitFirst = null;
        var saleLevels=new SortedSet<int>();
        int leaseYears=1,mortgageYears=5,mergeId=0;
        double mortgageAmount=0,repayAmount=0;
        bool sellLand=false;
        bool replayingDraft = false;
        void ConfirmDraft(string title, string details, Action action)
        {
            var dialog = new ConfirmationDialog { Title = title, DialogText = details, OkButtonText = Loc.Tr("ui.confirm"), CancelButtonText = Loc.Tr("ui.cancel") };
            body.GetParent().AddChild(dialog);
            dialog.Confirmed += () => { dialog.QueueFree(); Perform(action); };
            dialog.Canceled += dialog.QueueFree;
            dialog.PopupCentered();
        }
        void Reload(CampusTitle s){undo=redo=null;copyTargets.Clear();openingSelection=null;liftPit=shaftPit=null;tool=s?.StarterGarage==true?"point":"polygon";rangeEnd=0;splitFirst=null;saleLevels.Clear();mortgageAmount=repayAmount=0;site=s;if(s!=null)tier=(CampusTier)s.Tier;original=s?.Layout;plan=original?.Copy()??new();levelId=plan.Levels.FirstOrDefault()?.Id??0;roomId=to=edge=0;path.Clear();cursor=null;center=null;}
        void Perform(Action action){
            var before = plan.Copy();
            var baseline = original;
            var selectedSite = site;
            try {
                action();
                if (!replayingDraft && site == selectedSite && original == baseline && !SameDraft(before, plan)) {
                    undo = before;
                    redo = null;
                }
                error=false;
            }catch(CampusPlanError ex){note=BuildReason(ex);error=true;}catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or JsonException){note=Loc.Tr("campus_build.error.blueprint_read");error=true;}finally{replayingDraft=false;}Draw();}
        string Item(string id)=>BuildRules.Items.ContainsKey(id)?Loc.Tr("campus_build.item."+id):id;
        string Room(string id)=>Loc.Tr("campus_build.room."+id);
        void Draw(){
            if(map!=null&&GodotObject.IsInstanceValid(map)&&center.HasValue){center=new((float)map.Center.X,(float)map.Center.Z);zoom=map.ScaleM;}
            WorkspaceUi.Clear(body); HFlowContainer Row(){var r=new HFlowContainer();body.AddChild(r);return r;}
            void Btn(Container row,string text,Action act,bool enabled=true){var b=WorkspaceUi.ActionButton(text,()=>Perform(act));b.Disabled=!enabled;row.AddChild(b);}
            void Pick(Container row,string label,string[] keys,string[] captions,string value,Action<string> set){if(keys.Length==0)return;var b=new OptionButton{TooltipText=label,AccessibilityName=label,FitToLongestItem=false,CustomMinimumSize=new(125,0)};foreach(var c in captions)b.AddItem(c);b.Select(Math.Max(0,Array.IndexOf(keys,value)));b.ItemSelected+=i=>Perform(()=>set(keys[(int)i]));row.AddChild(b);}
            void Items(Container row,string label,string list,string value,Action<string> set){var keys=list.Split(' ');Pick(row,label,keys,keys.Select(Item).ToArray(),value,set);}
            void Number(Container row,string label,double v,double min,double max,double step,Action<double> set,bool allowGreater=true){var box=new SpinBox{Value=v,MinValue=min,MaxValue=max,Step=step,Prefix=label+" ",AllowGreater=allowGreater,CustomMinimumSize=new(106,0)};box.ValueChanged+=n=>set(n);row.AddChild(box);}
            var top=Row();var sites=Estate.Sites(region).ToArray();Pick(top,Loc.Tr("campus_build.field.lot"),["0",..sites.Select(s=>s.Id.ToString())],[Loc.Tr("campus_build.action.buy_land"),..sites.Select(s=>s.StarterGarage?Loc.Tr("campus_build.garage.renovate"):Loc.TrF("campus_build.lot_option",s.Id,Loc.Tr("campus_build.site."+s.Location)))],site?.Id.ToString()??"0",id=>Reload(sites.FirstOrDefault(s=>s.Id.ToString()==id)));
            if(site!=null && SameDraft(original,plan))Btn(top,Loc.Tr("campus_build.spatial"),()=>OpenSpatialDesk(site,levelId),site.Job==null);
            var modes=Enum.GetValues<CampusTier>();if(site?.StarterGarage!=true)Pick(top,CText("view"),modes.Select(x=>x.ToString()).ToArray(),modes.Select(x=>CText(x.ToString())).ToArray(),tier.ToString(),k=>{
                var selectedTier=Enum.Parse<CampusTier>(k);
                void ApplyTier() { tier=selectedTier; if(site!=null){site.Tier=(int)tier;foreach(var f in Estate.Floors.Where(f=>f.TitleId==site.Id))f.Tier=tier;CampusChanged();} }
                if (site != null && selectedTier == CampusTier.AUTO_ARCHITECT && selectedTier != tier)
                    ConfirmCampusManagement(site, ApplyTier);
                else ApplyTier();
            });
            var level=plan.Levels.Find(f=>f.Id==levelId)??plan.Levels.FirstOrDefault();levelId=level?.Id??0;var spaces=plan.Spaces.Where(s=>s.Level==levelId).ToArray();var room=spaces.FirstOrDefault(s=>s.Id==roomId)??spaces.FirstOrDefault();roomId=room?.Id??0;
            if(site!=null){var ids=plan.Levels.Select(f=>f.Id.ToString()).ToArray();Pick(top,CText("floor"),ids,plan.Levels.Select(f=>Loc.TrF("campus_build.floor_option",f.Building,BuildStorey(f.Storey))).ToArray(),levelId.ToString(),s=>{levelId=int.Parse(s);saleLevels.Clear();});}
            var anchor=site?.Boundary;var focus=center??(anchor==null?new Vector2(36,10):new((float)anchor.Average(p=>p.X),(float)anchor.Average(p=>p.Z)));
            map=new(){CustomMinimumSize=new(350,270),SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,ClipContents=true,MouseFilter=Control.MouseFilterEnum.Stop,Title=site,Plan=plan,Path=path,Cursor=cursor,Center=new(focus.X,focus.Y),ScaleM=zoom,Room=roomId,Level=levelId,ShowServices=services,Zones=ConstructionZones(region),Lots=[..LegacyConstructionLots(region),..(Estate.Construction?.Held(region).Where(s=>s!=site).Select(s=>s.Boundary)??Enumerable.Empty<CampusPoint[]>())]};center=focus;body.AddChild(map);
            var status=WorkspaceUi.Text(note,14,error?Colors.IndianRed:WorkspaceUi.Muted);body.AddChild(status);
            map.Pick = p => {
                if (tool == "opening_target" && openingSelection != null) {
                    var picked = openingSelection.Pick(plan, levelId, p, onWall: opening == "skybridge");
                    if (picked == openingSelection) return;
                    openingSelection = picked;
                    to = picked.To;
                    tool = "point";
                    Draw();
                    return;
                }
                openingSelection = null;
                cursor = p;
                map.Cursor = p;
                if (tool == "polygon") path.Add(p);
                status.Text = Loc.TrF("campus_build.map_status", p.X, p.Z, path.Count);
                if (site == null && ConstructionZones(region).FirstOrDefault(z => CampusBoundary.Inside(z.Boundary, p) || CampusBoundary.Rim(z.Boundary, p)) is { } zone)
                    status.Text += " · " + Loc.Tr("campus_build.site." + zone.Location);
                map.QueueRedraw();
            };
            var tools = Row();
            void ChooseMapTool(string next) { tool = next; openingSelection = null; }
            if(site?.StarterGarage!=true) Btn(tools, Loc.Tr("campus_build.action.draw_outline"), () => ChooseMapTool("polygon"));
            Btn(tools, Loc.Tr("campus_build.action.place_opening"), () => ChooseMapTool("point"));
            Btn(tools, Loc.Tr("campus_build.action.undo_point"), () => { if (path.Count > 0) path.RemoveAt(path.Count - 1); }, path.Count > 0 || tool == "polygon");
            Btn(tools, Loc.Tr("campus_build.action.clear_outline"), () => path.Clear());
            Btn(tools, Loc.Tr("campus_build.action.show_services"), () => services = !services);
            if (site != null) {
                Btn(tools, Loc.Tr("campus_build.action.undo"), () => { replayingDraft=true; redo=plan; plan=undo; undo=null; }, undo!=null);
                Btn(tools, Loc.Tr("campus_build.action.redo"), () => { replayingDraft=true; undo=plan; plan=redo; redo=null; }, redo!=null);
            }
            CampusPoint[] Polygon()=>CampusBoundary.Ring(path.ToArray());
            if(site==null){var row=Row();
                int lotNumber=0;
                foreach(var lot in region==HomeRegion?StarterVacantLots:Array.Empty<CampusPoint[]>()) {
                    int number=++lotNumber; double price;
                    try { price=ConstructionPurchaseQuote(region,"urban",lot); } catch(CampusPlanError) { continue; }
                    var caption=Loc.Tr("campus_build.action.buy_lot")+$" #{number} · "+Loc.TrF("campus_build.quote",price);
                    Btn(row,caption,()=>{
                        path.Clear();path.AddRange(lot);
                        center=new((float)lot.Average(p=>p.X),(float)lot.Average(p=>p.Z));
                        map.Center=new(center.Value.X,center.Value.Y);
                        if(InStarterGarage) ConfirmDraft(Loc.Tr("campus_build.action.buy_lot"),Loc.TrF("campus_build.quote",price),
                            ()=>{Reload(BuyConstructionSite(region,"urban","Studio",lot,CampusTier.ARCHITECT_FREEFORM));note=CText("saved");});
                    });
                }
                if(InStarterGarage) {
                    body.AddChild(WorkspaceUi.Text(Loc.Tr("campus_build.error.starter_lots"),14));
                    return;
                }
                Number(row,Loc.Tr("misc.year"),leaseYears,1,5,1,v=>leaseYears=(int)v,false);
                foreach (var zone in ConstructionZones(region))
                    Btn(row, Loc.Tr("campus_build.site." + zone.Location), () => {
                        center = new((float)zone.Boundary.Average(p => p.X), (float)zone.Boundary.Average(p => p.Z));
                        map.Center = new(center.Value.X, center.Value.Y);
                    });
                var onMarket=Estate.Construction?.Titles.Where(t=>t.Region==region && t.Sold && !t.Retired && t.Facts.HostLease==null)
                    .Where(t=>FindConstructionResale(region,t.Boundary)==t && !Estate.Sites(region).Any(s=>CampusBoundary.Overlap(s.Boundary,t.Boundary))).ToArray()??[];
                if(onMarket.Length>0) {
                    var resale=Row();
                    foreach(var former in onMarket)Btn(resale,Loc.Tr("campus_build.action.buy_lot")+" #"+former.Id,()=>{
                        path.Clear();path.AddRange(former.Boundary);
                        map.Center=new(former.Boundary.Average(p=>p.X),former.Boundary.Average(p=>p.Z));
                    });
                }
                string DrawnLocation() => CampusParcelLocation(region, Polygon(), location);
                Btn(row,Loc.Tr("campus_build.action.quote_land"),()=>note=Loc.Tr("campus_build.site."+DrawnLocation())+" · "+Loc.TrF("campus_build.quote",ConstructionPurchaseQuote(region,location,Polygon())));
                Btn(row,Loc.Tr("campus_build.action.buy_lot"),()=>{var outline=Polygon();string zone=DrawnLocation();
                    ConfirmDraft(Loc.Tr("campus_build.action.buy_lot"),Loc.TrF("campus_build.quote",ConstructionPurchaseQuote(region,zone,outline)),
                        ()=>{Reload(BuyConstructionSite(region,zone,owner,outline,tier));note=CText("saved");});});
                Number(row,Loc.Tr("campus_build.field.host_floors"),hostStoreys,1,128,1,v=>hostStoreys=(int)v);Number(row,Loc.Tr("campus_build.field.lease_floor"),leaseNumber,1,128,1,v=>leaseNumber=(int)v);
                Btn(row,Loc.Tr("campus_build.action.lease_floor"),()=>{Reload(LeaseConstructionFloor(region,DrawnLocation(),owner,Polygon(),leaseNumber,hostStoreys,height,tier,leaseYears));note=CText("saved");});return;}
            if(site.StarterGarage) {
                if(site.Work>0) {
                    body.AddChild(WorkspaceUi.Text(Loc.TrF("campus_build.work_status",Loc.Tr("campus_build.stage.fitout"),site.Work),16));
                    var controls=Row();
                    string action=site.Job?.Paused==true?"resume":"pause";
                    Btn(controls,Loc.Tr("campus_build.action."+action),()=>ConstructionRights(site,action));
                    Btn(controls,Loc.Tr("campus_build.action.cancel_work"),()=>ConfirmDraft(Loc.Tr("campus_build.action.cancel_work"),"",()=>{ConstructionRights(site,"cancel_work");Reload(site);}));
                    return;
                }
                var finish=Row();
                Items(finish,Loc.Tr("campus_build.field.window"),CampusConstructionProjection.Windows,level.Window,k=>plan.Levels[0]=level with{Window=k});
                Items(finish,Loc.Tr("campus_build.field.glazing"),CampusConstructionProjection.Glass,level.Glass,k=>plan.Levels[0]=level with{Glass=k});
                Number(finish,H("insulation"),level.InsulationMm,0,HeatRules.InsulationMaxMm,1,v=>plan.Levels[0]=plan.Levels[0] with{InsulationMm=v},false);
                var doorRow=Row(); var door=plan.Openings[0];
                Items(doorRow,Loc.Tr("campus_build.action.change_door_type"),CampusConstructionProjection.Doors,door.Kind,k=>ChangeConstructionDoorType(plan,door,k));
                Btn(doorRow,Loc.Tr("campus_build.action.place_opening"),()=>{
                    if(cursor is not {} at)throw new CampusPlanError("door");
                    if(at==door.At)return;
                    var moved=door with{Id=plan.NextOpening,At=at,Width=1};
                    if(!CampusBoundary.Doorway(site.Boundary,site.Boundary,at,moved.Width))throw new CampusPlanError("door");
                    plan.Openings[0]=moved;
                });
                var fixtures=Row();
                if(!GarageFixtures.Contains(device))device=GarageFixtures[0];
                Pick(fixtures,Loc.Tr("campus_build.field.terminal"),GarageFixtures,GarageFixtures.Select(Item).ToArray(),device,k=>device=k);
                Btn(fixtures,Loc.Tr("campus_build.action.install_equipment"),()=>{
                    var at=cursor ?? new CampusPoint(site.Boundary.Average(p=>p.X),site.Boundary.Average(p=>p.Z));
                    if(!CampusBoundary.Inside(site.Boundary,at))throw new CampusPlanError("equipment");
                    plan.Terminals.RemoveAll(t=>t.Kind==device);
                    AddTerminal(plan,room.Id,device,at:at);
                });
                Btn(fixtures,Loc.Tr("campus_build.action.remove_equipment"),()=>plan.Terminals.RemoveAll(t=>t.Kind==device),plan.Terminals.Any(t=>t.Kind==device));
                AddSubmit();
                return;
            }
            var rights=Row();
            Btn(rights,Loc.Tr("campus_build.action.sell"),()=>ConfirmDraft(Loc.Tr("campus_build.action.sell"),
                Loc.TrF("campus_build.quote",ConstructionMark(site)*(CampusDistress?CR.DistressDiscount:CR.LeasebackDiscount)),
                ()=>{ConstructionRights(site,"sell");Reload(null);note=CText("saved");}));
            Btn(rights,Loc.Tr("campus_build.action.accelerate"),()=>ConfirmDraft(Loc.Tr("campus_build.action.accelerate"),
                Loc.TrF("campus_build.quote",ConstructionAccelerationPrice(site)),()=>ConstructionRights(site,"accelerate")),CanAccelerateConstruction(site));
            if(site.Work>0){int[] months=site.StageLengths(BuildRules);string stage=site.Work>months[1]+months[2]?Loc.Tr("campus_build.stage.foundation"):site.Work>months[2]?Loc.Tr("campus_build.stage.structure"):Loc.Tr("campus_build.stage.fitout");body.AddChild(WorkspaceUi.Text(Loc.TrF("campus_build.work_status",stage,site.Work),16,WorkspaceUi.Muted));}
            if(site.Job is {} job) {
                string key=job.Paused?"resume":"pause";
                Btn(rights,Loc.Tr("campus_build.action."+key),()=>ConstructionRights(site,key));
                Btn(rights,Loc.Tr("campus_build.action.cancel_work"),()=>ConfirmDraft(Loc.Tr("campus_build.action.cancel_work"),
                    Loc.TrF("campus_build.quote",Math.Max(0,job.ContractCost-job.RemainingCost)),()=>{ConstructionRights(site,"cancel_work");Reload(site);}));
            }
            foreach(int year in site.FireAnnouncements.Where(y=>y>IndustryYear))
                body.AddChild(WorkspaceUi.Text(FireAnnouncement(site,year),14,WorkspaceUi.Muted));
            foreach(var n in site.Notices)body.AddChild(WorkspaceUi.Text(Loc.TrF("campus_build.fire_notice",n.Space,string.Join(", ",n.Rule.Split(',').Select(Item)),n.Due,n.Enforced?n.Fine:0),14,n.Enforced?Colors.IndianRed:Colors.Goldenrod));
            if(site.Sold)return;
            if(site.Let) {
                Btn(rights,Loc.Tr("campus_build.action.end_lease"),()=>ConstructionRights(site,"let"));
                return;
            }
            if (site.Facts.HostLease==null && site.Work==0) {
                var finance=Row();
                if(site.Lien>0) {
                    Number(finance,Loc.Tr("cashbook.amount"),repayAmount>0?repayAmount:site.Lien,0,site.Lien,.01,v=>repayAmount=v,false);
                    Btn(finance,Loc.Tr("campus_build.action.repay_amount"),()=>{RepayConstructionMortgage(site,Math.Min(site.Lien,repayAmount>0?repayAmount:site.Lien));repayAmount=0;});
                    finance.AddChild(WorkspaceUi.Text(Loc.TrF("campus_build.quote",site.Lien)+" · "+Loc.TrF("campus_build.monthly_rent",site.LienInstallment+site.Lien*site.LienRate/12),14));
                } else {
                    double cap=ConstructionMortgageLimit(site);
                    double offer=Math.Min(cap,ConstructionMark(site)*.3);
                    Number(finance,Loc.Tr("cashbook.amount"),mortgageAmount>0?mortgageAmount:offer,0,cap,.01,v=>mortgageAmount=v,false);
                    Number(finance,Loc.Tr("misc.year"),mortgageYears,1,5,1,v=>mortgageYears=(int)v);
                    Btn(finance,Loc.Tr("campus_build.action.mortgage"),()=>{
                        double amount=mortgageAmount>0?mortgageAmount:offer;
                        ConfirmDraft(Loc.Tr("campus_build.action.mortgage"),Loc.TrF("campus_build.quote",amount),
                            ()=>MortgageConstructionSite(site,amount,mortgageYears));
                    },cap>0);
                }
            }
            if (site.Work==0) {
                var rental=Row();
                Number(rental,Loc.Tr("misc.year"),leaseYears,1,5,1,v=>leaseYears=(int)v,false);
                void Rental(int l,int r,string label) {
                    var entry=site.Rentals.Find(x=>x.Level==l && x.Room==r);
                    string caption=entry==null?label:l==0?Loc.Tr("campus_build.action.end_lease"):Loc.Tr("campus_build.action.end_sublease")+" · "+label;
                    Btn(rental,caption,()=> {
                        double rent=ChangeConstructionRental(site,l,r,leaseYears);
                        note=entry==null?Loc.TrF("campus_build.monthly_rent",rent):CText("saved");
                    },entry==null || CanEndConstructionRental(site,entry,GameMonth));
                    if(entry!=null) rental.AddChild(WorkspaceUi.Text(ConstructionRentalSummary(entry),14));
                }
                bool propertyRented=site.Rentals.Any(r=>r.Level==0 && r.Room==0);
                if(site.Facts.Floors.Length==0 || propertyRented)Rental(0,0,Loc.Tr("campus_build.action.let"));
                if(!propertyRented && level!=null && site.Facts.Floors.Any(f=>f.Id==level.Id) && !site.SoldLevels.Contains(level.Id)) {
                    if(site.LetLevels.Contains(level.Id))Btn(rental,Loc.Tr("campus_build.action.end_sublease"),()=>ChangeConstructionFloorLet(site,level.Id,false));
                    else Rental(level.Id,0,Loc.Tr("campus_build.action.sublet"));
                    if(room!=null && room.Kind!="corridor" && site.Facts.Rooms.Any(r=>r.Id==room.Id))
                        Rental(level.Id,room.Id,Loc.Tr("campus_build.action.let_room"));
                }
                if(site.Facts.HostLease!=null)Btn(rental,Loc.Tr("campus_build.action.release_lease"),()=>{ReleaseConstructionLease(site);Reload(null);},site.HostLeaseEnds<=GameMonth);
            }
            if(site.Facts.HostLease==null && site.Work==0) {
                var land=Row();
                Btn(land,Loc.Tr("campus_build.action.resize_lot"),()=>{
                    var outline=Polygon();double price=ResizeConstructionSite(site,outline,true);
                    ConfirmDraft(Loc.Tr("campus_build.action.resize_lot"),Loc.TrF("campus_build.quote",price),()=>{ResizeConstructionSite(site,outline);Reload(site);});
                });
                Btn(land,Loc.Tr(splitFirst==null?"campus_build.action.split_first":"campus_build.action.split_second"),()=>{
                    if(splitFirst==null){splitFirst=Polygon();path.Clear();}
                    else {SplitConstructionSite(site,splitFirst,Polygon());Reload(site);}
                });
                var neighbor=Estate.Sites(region).Where(s=>s!=site && s.Division==site.Division && s.Location==site.Location).ToArray();
                if(neighbor.Length>0) {
                    if(neighbor.All(s=>s.Id!=mergeId))mergeId=neighbor[0].Id;
                    Pick(land,Loc.Tr("campus_build.action.merge_lots"),neighbor.Select(s=>s.Id.ToString()).ToArray(),neighbor.Select(s=>$"#{s.Id}").ToArray(),mergeId.ToString(),id=>mergeId=int.Parse(id));
                    Btn(land,Loc.Tr("campus_build.action.merge_lots"),()=>{
                        var other=neighbor.First(s=>s.Id==mergeId);
                        ConfirmDraft(Loc.Tr("campus_build.action.merge_lots"),$"#{site.Id} + #{other.Id}",()=>{MergeConstructionSites(site,other);Reload(site);});
                    });
                }
                if(level!=null && site.Facts.Floors.Any(f=>f.Id==level.Id)) {
                    var sale=Row();
                    foreach(var floor in site.Facts.Floors.Where(f=>f.Building==level.Building && !site.SoldLevels.Contains(f.Id)).OrderBy(f=>f.Storey)) {
                        int id=floor.Id;
                        Btn(sale,(saleLevels.Contains(id)?"☑ ":"☐ ")+BuildStorey(floor.Storey),()=>{if(!saleLevels.Add(id))saleLevels.Remove(id);});
                    }
                    Btn(sale,(sellLand?"☑ ":"☐ ")+Loc.Tr("campus_build.action.sell_land_share"),()=>sellLand=!sellLand);
                    void Sell(IReadOnlySet<int> ids,string label) {
                        double quote=SellConstructionFloors(site,ids,sellLand,true);
                        ConfirmDraft(label,Loc.TrF("campus_build.quote",quote),()=>{
                            note=Loc.TrF("campus_build.quote",SellConstructionFloors(site,ids,sellLand));saleLevels.Clear();
                        });
                    }
                    Btn(sale,Loc.Tr("campus_build.action.sell_levels"),()=>Sell(saleLevels.ToHashSet(),Loc.Tr("campus_build.action.sell_levels")),saleLevels.Count>0);
                    Btn(sale,Loc.Tr("campus_build.action.sell_building"),()=>Sell(site.Facts.Floors.Where(f=>f.Building==level.Building && !site.SoldLevels.Contains(f.Id)).Select(f=>f.Id).ToHashSet(),Loc.Tr("campus_build.action.sell_building")));
                }
            }
            var who=Row();var owners=new[]{"Studio"}.Concat(Empire.Divisions.Where(d=>d.Hubs.Contains(region)).Select(CampusOwner)).ToArray();Pick(who,Loc.Tr("campus_build.field.division"),owners,owners.Select(CampusOwnerName).ToArray(),site.Division,k=>{site.Division=k;SyncConstructionFloors(site);CampusChanged();});
            if (tier == CampusTier.AUTO_ARCHITECT) {
                var auto = Row();
                Btn(auto, CText("AUTO_ARCHITECT"), () => EditManagementChoices(site, Draw));
                Btn(auto, Loc.Tr("campus_build.action.plan_expansion"), () => {
                    if (level == null) ExtendManagedBuilding(site, plan);
                    else plan = ExtendManagedBuildingAt(site, plan, level.Building);
                });
            }
            {
                var shell=Row();Number(shell,Loc.Tr("campus_build.field.above"),above,1,128,1,v=>above=(int)v);Number(shell,Loc.Tr("campus_build.field.below"),basements,0,32,1,v=>basements=(int)v);Number(shell,Loc.Tr("campus_build.field.height"),height,.5,100,.1,v=>height=v);
                Btn(shell,Loc.Tr("campus_build.action.draw_building"),()=>{var ring=Polygon();int b=plan.Levels.Select(f=>f.Building).DefaultIfEmpty().Max()+1;for(int n=-basements;n<above;n++){var l=new CampusLevelPlan(plan.NextLevel,b,n,height,ring,structure,material,glass,window,roof){InsulationMm=insulation ?? 0};plan.Levels.Add(l);if(n==0)levelId=l.Id;}path.Clear();});
                var finish=Row();Number(finish,H("insulation"),insulation ?? level?.InsulationMm ?? 0,0,HeatRules.InsulationMaxMm,1,v=>insulation=v);Items(finish,Loc.Tr("campus_build.field.structure"),CampusConstructionProjection.Structures,structure,k=>structure=k);Items(finish,Loc.Tr("campus_build.field.wall"),CampusConstructionProjection.Walls,material,k=>material=k);Items(finish,Loc.Tr("campus_build.field.glazing"),CampusConstructionProjection.Glass,glass,k=>glass=k);Items(finish,Loc.Tr("campus_build.field.window"),CampusConstructionProjection.Windows,window,k=>window=k);Items(finish,Loc.Tr("campus_build.field.roof"),CampusConstructionProjection.Roofs,roof,k=>roof=k);
                if(level!=null){Btn(finish,Loc.Tr("campus_build.action.apply_floor"),()=>plan.Levels[plan.Levels.IndexOf(level)]=level with{Height=height,InsulationMm=insulation ?? level.InsulationMm,Wall=material,Glass=glass,Window=window,Roof=roof,Structure=structure});Btn(finish,Loc.Tr("campus_build.action.awning"),()=>{plan.Awnings.Add(new(plan.Awnings.Select(a=>a.Id).DefaultIfEmpty().Max()+1,level.Building,Polygon()));path.Clear();});Btn(finish,Loc.Tr("campus_build.action.reshape_floor"),()=>{plan.Levels[plan.Levels.IndexOf(level)]=level with{Outline=Polygon()};path.Clear();});Btn(finish,Loc.Tr("campus_build.action.cut_atrium"),()=>{plan.Levels[plan.Levels.IndexOf(level)]=level with{Voids=[..level.Voids,Polygon()]};path.Clear();});Btn(finish,Loc.Tr("campus_build.action.add_storey"),()=>{var l=level with{Id=plan.NextLevel,Storey=plan.Levels.Where(f=>f.Building==level.Building).Max(f=>f.Storey)+1};plan.Levels.Add(l);levelId=l.Id;});
                    var rooms=Row();var cats=BuildRules.Rooms.Keys.ToArray();Pick(rooms,Loc.Tr("campus_build.field.room_type"),cats,cats.Select(Room).ToArray(),kind,k=>kind=k);Number(rooms,Loc.Tr("campus_build.field.capacity"),units,0,512,1,v=>units=(int)v);
                    Btn(rooms,Loc.Tr("campus_build.action.add_room"),()=>{var shape=Polygon();var r=tier==CampusTier.ZONE_AUTO_FILL?FillConstructionRoom(plan,level,shape,kind,units):new CampusSpacePlan(plan.NextSpace,level.Id,kind,shape,units);if(tier!=CampusTier.ZONE_AUTO_FILL){
                        plan.Spaces.Add(r);
                        if (tier is (CampusTier.ARCHITECT_FREEFORM or CampusTier.AUTO_ARCHITECT) && CampusConstructionEditing.DefaultDoor(plan, level, r) is { } door) plan.Openings.Add(door);
                    }roomId=r.Id;path.Clear();});
                    Btn(rooms,Loc.Tr("campus_build.action.demolish_floor"),()=>{
                        var ids = spaces.Select(r => r.Id).ToHashSet();
                        string affected = string.Join("\n", plan.Openings.Where(o => ids.Contains(o.From) || ids.Contains(o.To))
                            .Select(o => $"#{o.Id} · {Item(o.Kind)} · {o.ShaftId}"));
                        ConfirmDraft(Loc.Tr("campus_build.action.demolish_floor"), BuildStorey(level.Storey)+"\n"+affected,
                            () => { foreach(var rm in spaces)RemoveRoom(rm);plan.Levels.Remove(level);levelId=0; });
                    });
                }
                if (level != null)
                {
                    var waits = EstimateBuildingLiftWaits(site, plan, level.Building, CampusLiftAttendance());
                    if (waits.Count > 0)
                    {
                        var traffic = CampusPackageERules.Current.Traffic;
                        double worst = waits.Values.Max(w => w.Seconds);
                        body.AddChild(WorkspaceUi.Text(CampusLiftWaitText(traffic, worst), 14,
                            worst > traffic.LongWaitSeconds ? Colors.IndianRed : StudioSurfaces.Ink));
                    }
                    var shaftTools = Row();
                    var targetLevels = plan.Levels.Where(l => l.Id != level.Id && l.Building == level.Building).OrderBy(l => l.Storey).ToArray();
                    if (!targetLevels.Any(l => l.Id == rangeEnd)) rangeEnd = targetLevels.LastOrDefault()?.Id ?? 0;
                    Pick(shaftTools, Loc.Tr("campus_build.field.destination"), targetLevels.Select(l => l.Id.ToString()).ToArray(),
                        targetLevels.Select(l => BuildStorey(l.Storey)).ToArray(), rangeEnd.ToString(), key => rangeEnd = int.Parse(key));
                    var shafts = (CampusConstructionProjection.Stairs + " " + string.Join(' ', BuildRules.Lifts
                        .Where(l => !l.OneWay && CanInstallCampusLift(l.Id)).Select(l => l.Id))).Trim().Split(' ');
                    if (!shafts.Contains(shaftKind)) { shaftKind = shafts[0]; shaftPit = null; }
                    Pick(shaftTools, Loc.Tr("campus_build.field.opening"), shafts, shafts.Select(Item).ToArray(), shaftKind,
                        k => { shaftKind = k; shaftPit = null; });
                    AddPitDepth(shaftTools, shaftKind, shaftPit, v => shaftPit = v);
                    Btn(shaftTools, Loc.Tr("campus_edit.connect_shaft"), () => {
                        var draft = CampusConstructionEditing.ConnectShaft(plan, BuildRules, level.Id, rangeEnd, shaftKind,
                            cursor ?? throw new CampusPlanError("alignment"));
                        double? depth = InstallationDepth(shaftKind, shaftPit);
                        if (depth.HasValue) {
                            for (int i = plan.Openings.Count; i < draft.Openings.Count; i++)
                                draft.Openings[i] = draft.Openings[i] with { PitDepthM = depth };
                            CampusLiftInstallation.ValidatePlan(draft, BuildRules, WorldTechnology.IsAvailable, original);
                        }
                        plan = draft;
                    }, rangeEnd > 0);
                    var copyRow = Row();
                    foreach (var dest in plan.Levels.Where(l => l.Id != level.Id && !plan.Spaces.Any(r => r.Level == l.Id))) {
                        var tick = new CheckButton { Text = Loc.TrF("campus_build.floor_option", dest.Building, BuildStorey(dest.Storey)), ButtonPressed = copyTargets.Contains(dest.Id) };
                        tick.Toggled += on => { if (on) copyTargets.Add(dest.Id); else copyTargets.Remove(dest.Id); };
                        copyRow.AddChild(tick);
                    }
                    Btn(copyRow, Loc.Tr("campus_edit.copy_layout"), () => { plan = CampusConstructionEditing.CopyLevel(plan, level.Id, copyTargets); copyTargets.Clear(); });
                }
                double? InstallationDepth(string kind, double? pit) =>
                    CampusPackageERules.Current.Lifts.TryGetValue(kind, out var installation) ? pit ?? installation.PitDepthM : null;
                void AddPitDepth(Container row, string kind, double? pit, Action<double> set)
                {
                    if (InstallationDepth(kind, pit) is { } depth)
                        Number(row, Loc.Tr("campus_edit.pit_depth"), depth, 0, 20, .01, set);
                }
                void RemoveRoom(CampusSpacePlan rm){plan.Spaces.Remove(rm);plan.Openings.RemoveAll(e=>e.From==rm.Id||e.To==rm.Id);plan.Terminals.RemoveAll(t=>t.Space==rm.Id);}
                if(room!=null){var r=Row();Pick(r,Loc.Tr("campus_build.field.room"),spaces.Select(s=>s.Id.ToString()).ToArray(),spaces.Select(s=>Loc.TrF("campus_build.room_option",s.Id,Room(s.Kind))).ToArray(),roomId.ToString(),s=>roomId=int.Parse(s));Btn(r,Loc.Tr("campus_build.action.reshape_room"),()=>{plan.Spaces[plan.Spaces.IndexOf(room)]=room with{Outline=Polygon()};path.Clear();});Btn(r,Loc.Tr("campus_build.action.room_cutout"),()=>{plan.Spaces[plan.Spaces.IndexOf(room)]=room with{Cutouts=[..room.Cutouts,Polygon()]};path.Clear();});Btn(r,Loc.Tr("campus_build.action.remove_room"),()=>RemoveRoom(room));Items(r,Loc.Tr("campus_build.field.floor_finish"),CampusConstructionProjection.Surfaces,surface,k=>surface=k);Items(r,Loc.Tr("campus_build.field.ceiling"),CampusConstructionProjection.Ceilings,ceiling,k=>ceiling=k);var colors=new[]{"ivory","sage","blue","grey"};Pick(r,Loc.Tr("campus_build.field.color"),colors,colors.Select(k=>Loc.Tr("campus_build.color."+k)).ToArray(),paint,k=>paint=k);Btn(r,Loc.Tr("campus_build.action.refit_room"),()=>plan.Spaces[plan.Spaces.IndexOf(room)]=room with{Surface=surface,Ceiling=ceiling,Color=paint,Units=units});
                    var conn = Row();
                    var openingKinds = (CampusConstructionProjection.Doors + " " + CampusConstructionProjection.Stairs +
                        " skybridge " + string.Join(' ', BuildRules.Lifts.Where(l => CanInstallCampusLift(l.Id)).Select(l => l.Id))).Trim().Split(' ');
                    if (!openingKinds.Contains(opening)) { opening = openingKinds[0]; liftPit = null; }
                    Pick(conn, Loc.Tr("campus_build.field.opening"), openingKinds, openingKinds.Select(Item).ToArray(), opening,
                        k => { opening = k; liftPit = null; });
                    if (opening == "skybridge") Number(conn, Loc.Tr("campus_build.field.bridge_width"), bridgeWidth, 1, 12, .1, v => bridgeWidth = v);
                    if (!CampusConstructionProjection.In(opening, CampusConstructionProjection.Doors) && opening != "skybridge")
                        Number(conn, Loc.Tr("campus_build.field.shaft_id"), shaftId, 0, 1000, 1, v => shaftId = (int)v);
                    AddPitDepth(conn, opening, liftPit, v => liftPit = v);
                    if (openingSelection != null && !plan.Spaces.Any(r => r.Id == openingSelection.From)) {
                        openingSelection = null;
                        tool = "point";
                    }
                    var peers = plan.Spaces.Where(x => x.Id != (openingSelection?.From ?? roomId)).ToArray();
                    if (!peers.Any(s => s.Id == to)) {
                        to = 0;
                        if (openingSelection != null) openingSelection = openingSelection with { To = 0, Destination = null };
                    }
                    Pick(conn, Loc.Tr("campus_build.field.destination"), ["0", ..peers.Select(s => s.Id.ToString())],
                        [Loc.Tr("campus_build.ground_exit"), ..peers.Select(s => Loc.TrF("campus_build.destination_option", s.Id, s.Level))],
                        to.ToString(), s => {
                            to = int.Parse(s);
                            if (openingSelection != null) openingSelection = openingSelection with { To = to, Destination = null };
                            if (tool == "opening_target") tool = "point";
                        });
                    Btn(conn, Loc.Tr("campus_edit.pick_destination"), () => {
                        if (cursor is not { } point) throw new CampusPlanError("opening");
                        openingSelection ??= new(room.Id, point, to);
                        tool = "opening_target";
                    }, cursor.HasValue);
                    Btn(conn, Loc.Tr("campus_build.action.install_opening"), () => {
                        CampusPoint at = cursor ?? throw new CampusPlanError("opening");
                        var selection = openingSelection ?? (opening == "skybridge" && path.Count > 0
                            ? new(room.Id, path[0], to, at) : new CampusOpeningSelection(room.Id, at, to, at));
                        bool grouped = !CampusConstructionProjection.In(opening, CampusConstructionProjection.Doors) && opening != "skybridge";
                        int group = grouped ? shaftId : 0;
                        var draft = plan.Copy();
                        var next = selection.Create(draft.NextOpening, opening, bridgeWidth, group, InstallationDepth(opening, liftPit));
                        if (next.PitDepthM.HasValue && (next.To == 0 || !draft.Spaces.Any(r => r.Id == next.From) || !draft.Spaces.Any(r => r.Id == next.To)))
                            throw new CampusPlanError("alignment", opening);
                        draft.Openings.Add(next);
                        if (next.PitDepthM.HasValue) CampusLiftInstallation.ValidatePlan(draft, BuildRules, WorldTechnology.IsAvailable, original);
                        plan = draft;
                        openingSelection = null;
                        tool = "point";
                    }, tool != "opening_target");
                    var openings = plan.Openings.Where(e => e.From == room.Id || e.To == room.Id).ToArray();
                    if (openings.Length > 0) {
                        var selectedOpening = openings.FirstOrDefault(e => e.Id == edge) ?? openings[0];
                        edge = selectedOpening.Id;
                        Pick(conn, Loc.Tr("campus_build.field.opening"), openings.Select(e => e.Id.ToString()).ToArray(),
                            openings.Select(e => Loc.TrF("campus_build.opening_option", e.Id, Item(e.Kind))).ToArray(),
                            edge.ToString(), s => edge = int.Parse(s));
                        if (CampusConstructionProjection.In(selectedOpening.Kind, CampusConstructionProjection.Doors)) {
                            var doorTypes = CampusConstructionProjection.Doors.Split(' ').Where(k => k != selectedOpening.Kind).ToArray();
                            string changeDoor = Loc.Tr("campus_build.action.change_door_type");
                            Pick(conn, changeDoor, ["", ..doorTypes], [changeDoor, ..doorTypes.Select(Item)], "", kind => {
                                if (kind.Length != 0)
                                    ChangeConstructionDoorType(plan, selectedOpening, kind);
                            });
                        }
                        Btn(conn, Loc.Tr("campus_build.action.remove_opening"), () => plan.Openings.RemoveAll(e => e.Id == edge));
                    }
                    var sys=Row();var types=BuildRules.Items.Keys.Where(k=>!CampusConstructionProjection.In(k,CampusConstructionProjection.Doors+" "+CampusConstructionProjection.Stairs+" "+CampusConstructionProjection.Walls+" "+CampusConstructionProjection.Glass+" "+CampusConstructionProjection.Windows+" "+CampusConstructionProjection.Roofs+" "+CampusConstructionProjection.Structures+" "+CampusConstructionProjection.Surfaces+" "+CampusConstructionProjection.Ceilings+" skybridge")&&!BuildRules.Lifts.Any(l=>l.Id==k)).ToArray();Pick(sys,Loc.Tr("campus_build.field.terminal"),types,types.Select(Item).ToArray(),device,k=>{device=k;grade=0;});
                    var terminalGrades=Enumerable.Range(0,BuildRules.Tiers.Length)
                        .Select(index=>(Index:index,Unlocked:CampusConstructionProjection.TerminalTierUnlocked(
                            CampusConstructionProjection.TerminalTier(BuildRules,device,index),WorldTechnology.IsAvailable)))
                        .Where(option=>option.Unlocked || plan.Terminals.Any(t=>t.Space==room.Id&&t.Kind==device&&t.Tier==option.Index))
                        .ToArray();
                    if(!terminalGrades.Any(option=>option.Index==grade)) grade=terminalGrades.FirstOrDefault().Index;
                    string tierLabel=Loc.Tr("campus_build.field.tier");
                    Pick(sys,tierLabel,terminalGrades.Select(option=>option.Index.ToString()).ToArray(),
                        terminalGrades.Select(option=>$"{tierLabel} {option.Index}").ToArray(),grade.ToString(),v=>grade=int.Parse(v));
                    Number(sys,"×",qty,1,100,1,v=>qty=(int)v,false);
                    Btn(sys,Loc.Tr("campus_build.action.install_equipment"),()=>AddTerminal(plan,room.Id,device,grade,qty,tool=="point"?cursor:null),
                        terminalGrades.Any(option=>option.Index==grade&&option.Unlocked));
                    Btn(sys,Loc.Tr("campus_build.action.remove_equipment"),()=>plan.Terminals.RemoveAll(t=>t.Space==room.Id&&t.Kind==device&&t.Tier==grade),
                        plan.Terminals.Any(t=>t.Space==room.Id&&t.Kind==device&&t.Tier==grade));
                    Btn(sys,Loc.Tr("campus_build.action.fit_fire"),()=>ConfirmDraft(Loc.Tr("campus_build.action.fit_fire"),Loc.Tr("campus_build.confirm_fire_doors"),
                        ()=>MakeSafe(plan,room.Id,BuildRules.Requirements(IndustryYear,site.Location),true)));}
                if(tier==CampusTier.BLUEPRINT_SNAP){var row=Row();var paths=BlueprintFiles().ToArray();var options=CampusScopes.Concat(paths).ToArray();if(!options.Contains(chosenBlueprint))chosenBlueprint=options[0];Pick(row,CText("BLUEPRINT_SNAP"),options,options.Select(k=>paths.Contains(k)?Path.GetFileNameWithoutExtension(k):CText(k)).ToArray(),chosenBlueprint,k=>chosenBlueprint=k);Btn(row,CText("loadbp"),()=>{var bp=paths.Contains(chosenBlueprint)?ReadLocal(chosenBlueprint):OfficialBlueprint(chosenBlueprint,CampusUse.Office);ImportLegacyConstruction(plan,bp,cursor??site.Boundary[0],level);});}
            }
            var fireTools=Row();
            void BatchFire(int? targetLevel) {
                var draft = plan.Copy();
                FitConstructionFire(draft, BuildRules, IndustryYear, site.Location, targetLevel, true);
                double quote = SubmitConstruction(site, original, draft, true);
                void Accept() { plan=draft;note=Loc.TrF("campus_build.quote",quote); }
                var doors = draft.Openings.Where(o=>o.Kind=="fire_door" && !plan.Openings.Contains(o)).Select(o=>$"#{o.Id}").ToArray();
                if(doors.Length==0)Accept();
                else ConfirmDraft(Loc.Tr("campus_build.action.fit_fire_site"),Loc.Tr("campus_build.confirm_fire_doors")+"\n"+string.Join(", ",doors),Accept);
            }
            Btn(fireTools,Loc.Tr("campus_build.action.fit_fire_level"),()=>BatchFire(levelId),levelId!=0);
            Btn(fireTools,Loc.Tr("campus_build.action.fit_fire_site"),()=>BatchFire(null));
            AddSubmit();
            void AddSubmit() {
            var apply=Row();
            Btn(apply,Loc.Tr("campus_build.action.check_quote"),()=>note=ConstructionQuoteLabel(site,original,plan));
            Btn(apply,Loc.Tr("campus_build.action.submit"),()=>{
                string quote=ConstructionQuoteLabel(site,original,plan);
                ConfirmDraft(Loc.Tr("campus_build.action.submit"),quote,()=>{
                    double cost=SubmitConstruction(site,original,plan);original=site.Layout;plan=original.Copy();undo=redo=null;
                    note=Loc.TrF("campus_build.saved_cost",CText("saved"),cost);
                });
            });
            Btn(apply,Loc.Tr("campus_build.action.reload"),()=>Reload(site));
            }
        }
        static CampusBlueprint ReadLocal(string path){if(new FileInfo(path).Length>2000000)throw new CampusPlanError("blueprint");return JsonSerializer.Deserialize<CampusBlueprint>(System.IO.File.ReadAllText(path));}
        Draw();int stamp=GameMonth;WatchCampusWindow(body,()=>stamp!=GameMonth,()=>{stamp=GameMonth;if(site?.Sold==true)Reload(null);Draw();});
    }
}
