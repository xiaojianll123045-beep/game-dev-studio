#if DEBUG
using System;
using System.Linq;
using System.Text.Json.Nodes;
using Godot;

public partial class GameManager
{
    private async void RunGarageBuildProbe()
    {
        try {
            static void Need(bool value,string message) { if(!value) throw new InvalidOperationException(message); }
            static void Reject(Action action,string code) {
                try { action(); } catch(CampusPlanError e) when(e.Message==code) { return; }
                throw new InvalidOperationException("Expected rejection: "+code);
            }
            for(int i=0;i<200 && Engines.Count==0;i++) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
            Need(Engines.Count>0,"career initialized");
            SetProcess(false);
            _res.SetCashDuringPlay(1_000_000,"cash_adjustment");
            OfficePlacement[] Furniture()=>_roomMgr.FurnitureIn(new(Vector2I.Zero,_roomMgr.GridSize)).OrderBy(p=>p.Seat).ThenBy(p=>p.X).ThenBy(p=>p.Y).ToArray();
            var desks=Furniture();
            Need(InStarterGarage && desks.Length==2 && _roomMgr.GridSize==new Vector2I(3,2) && _roomMgr.StarterGarageCapacity==6,"starter layout");
            var initial=_roomMgr.CampusGaragePlacements().Select(p=>BindComputer(p,1)).ToArray();
            var layout=new CampusLayoutAccess.GarageLayout(CR,ActiveGarageSurvey());
            Need(initial.Length==2 && initial.All(p=>Math.Abs(p.X-1.0666667f)<.0001f && p.Angle==90 &&
                layout.Fits(p,initial.Where(o=>o.Kind!=p.Kind))) && layout.Routes(initial).Count==2,"starter desks and chair approach");
            var rear=initial.OrderBy(p=>p.Z).Last();
            Need(!layout.Fits(rear with {X=.55f},[]) && !layout.Fits(rear with {Angle=270},[]),"service bench and cabinet clearance");
            var six=initial.ToList();
            for(int col=1;col<3;col++) for(int row=0;row<2;row++) {
                var candidate=_roomMgr.GarageCandidate(new OfficePlacement(OfficeFurniture.WorkstationId,col,row,0));
                Need(layout.Fits(candidate,six),"six garage desks fit");
                six.Add(candidate with {ComputerSeat=candidate.Kind});
            }
            Need(layout.Routes(six.ToArray()).Count==6,"six garage chair approaches");
            var garage=StarterGarageTitle;
            Need(garage!=null && CampusBoundary.Area(garage.Boundary)==30 && CampusStudioSeats==0,"garage title does not double-count desks");
            _uiLayer ??= new Control();
            if (!_uiLayer.IsInsideTree()) AddChild(_uiLayer);
            var entries=new VBoxContainer();
            _uiLayer.AddChild(entries);
            AddConstructionPropertyEntries(entries, HomeRegion);
            var renovate=entries.FindChild("CampusGarageConstruction",true,false) as Button;
            Need(renovate!=null && !renovate.Disabled,"garage construction entry is available");
            renovate.EmitSignal(Button.SignalName.Pressed);
            Need(!Alive(spatialOverlay),"headless does not construct a visual overlay");

            var original=garage.Layout;
            var plan=original.Copy();
            var beforeInsulation=ClimateShell(ClimateSpaces().Single(s=>s.Id==1)).Insulation;
            plan.Levels[0]=plan.Levels[0] with {InsulationMm=50,Glass="double",Window="full_height"};
            double x=garage.Boundary.Min(p=>p.X), z=garage.Boundary.Min(p=>p.Z);
            plan.Openings[0]=plan.Openings[0] with {Id=plan.NextOpening,At=new(x+2,z+5),Kind="glass_door",Width=1};
            AddTerminal(plan,1,"fluorescent",at:new(x+3,z+2.5));
            AddTerminal(plan,1,"extinguisher",at:new(x+3,z+.5));
            var invalid=plan.Copy();invalid.Openings[0]=invalid.Openings[0] with {At=new(x+2,z+2)};
            Reject(()=>SubmitConstruction(garage,original,invalid,true),"door");
            var cash=_res.Money;
            var quote=SubmitConstruction(garage,original,plan,true);
            Need(quote>0 && _res.Money==cash && ReferenceEquals(garage.Layout,original),"garage preview is read-only");
            Need(SubmitConstruction(garage,original,plan)==quote && garage.Work==1 && garage.Job is {HomeWorkers.Count:0,PaidRestWorkers.Count:0},"garage commissioned as normal job");
            Need(GarageInService(garage)==original && Furniture().SequenceEqual(desks) && InStarterGarage,"garage remains in service during work");
            GameMonth++; AdvanceConstruction();
            Need(garage.Work==0 && garage.Job==null && garage.Layout.Levels[0].InsulationMm==50 && GarageSurvey(garage,true)!=null && Furniture().SequenceEqual(desks),"garage stage settled");
            var renovated=new CampusLayoutAccess.GarageLayout(CR,ActiveGarageSurvey());
            Need(!renovated.Fits(rear with {X=3,Z=1},[]) && renovated.Fits(rear with {X=3,Z=2.5f},[]),
                "floor equipment blocks desks but a ceiling fixture does not");
            Need(ClimateShell(ClimateSpaces().Single(s=>s.Id==1)).Insulation<beforeInsulation && CampusLightingLoad(garage,true).Watts==36,"thermal and fixture properties commissioned");
            GD.Print($"GARAGE_1_PASS area=30 grid=3x2 desks={string.Join(',',desks.Select(d=>d.Seat))} cost={quote:F2} glass/door/fixtures/insulation commissioned; workplace unchanged");

            var lot=StarterVacantLots[0];
            OpenConstructionDesk(HomeRegion,"Studio",CampusTier.ARCHITECT_FREEFORM);
            var price=ConstructionPurchaseQuote(HomeRegion,"urban",lot);
            cash=_res.Money;
            var site=BuyConstructionSite(HomeRegion,"urban","Studio",lot,CampusTier.ARCHITECT_FREEFORM);
            Need(site.Layout.Levels.Count==0 && Math.Abs(cash-_res.Money-price)<.2,"vacant title debit");
            Reject(()=>BuyConstructionSite(HomeRegion,"urban","Studio",lot,CampusTier.ARCHITECT_FREEFORM),"overlap");
            Reject(()=>BuyConstructionSite(HomeRegion,"urban","Studio",CampusBoundary.Box(220,-28,20,16),CampusTier.ARCHITECT_FREEFORM),"starter_lots");
            var shell=site.Layout.Copy();
            var footprint=CampusBoundary.Box(34,-26,14,12);
            shell.Levels.Add(new(1,1,0,4,footprint));
            shell.Levels.Add(new(2,1,1,4,footprint));
            FillConstructionRoom(shell,shell.Levels[0],footprint,"open_studio",4);
            FillConstructionRoom(shell,shell.Levels[1],footprint,"open_studio",4);
            shell.Openings.Add(new(shell.NextOpening,1,2,"straight",new(41,-20)));
            bool lift=CanInstallCampusLift("P1");
            if(lift) shell.Openings.Add(new(shell.NextOpening,1,2,"P1",new(44,-20)) { PitDepthM=1.4 });
            AddTerminal(shell,1,"fluorescent");
            FitConstructionFire(shell,BuildRules,IndustryYear,site.Location,null,true);
            var construction=SubmitConstruction(site,site.Layout,shell,true);
            SubmitConstruction(site,site.Layout,shell);
            int duration=site.Work;
            Need(duration>0 && InStarterGarage,"lot job starts without office expansion");
            while(site.Work>0 && GameMonth<20) { GameMonth++; AdvanceConstruction(); }
            Need(site.Work==0 && site.Facts.Rooms.Any(site.Usable) && Estate.Floors.Count(f=>f.TitleId==site.Id)==2,$"real construction settles: work={site.Work} month={GameMonth} notices={string.Join(',',site.Notices.Select(n=>n.Rule))} floors={Estate.Floors.Count(f=>f.TitleId==site.Id)}");
            GD.Print($"GARAGE_2_PASS land={price:F2} construction={construction:F2} duration={duration} storeys=2 lift={lift}");

            var finish=GarageInService(garage);
            cash=_res.Money;
            Need(_roomMgr.TryPurchaseStudioExpansion() && _roomMgr.CurrentTier==HouseTier.SmallOffice && !InStarterGarage,"first office purchase");
            Need(Math.Abs(cash-_res.Money-80000)<.2 && ReferenceEquals(StarterGarageTitle,garage) && GarageInService(garage)==finish && Furniture().SequenceEqual(desks),"first office preserves renovations and furniture with full price");
            const string roundtrip="res://.garage-test/renovated.json";
            SaveFileIO.WriteAtomic(roundtrip,BuildSaveJson());
            Need(LoadGame(roundtrip) && StarterGarageTitle?.Layout.Openings[0].Kind=="glass_door" && Furniture().SequenceEqual(desks),"save reload preserves garage and furniture");
            GD.Print("GARAGE_3_PASS first purchase=80000; property, furniture and seat IDs survive save round-trip");

            var legacy=JsonNode.Parse(BuildSaveJson()).AsObject();
            var office=legacy["room"].AsObject(); office.Remove("StarterGarage");office.Remove("StudioExpansionPurchased");
            var campus=legacy["industryCampaign"]["campus_spatial_summary_sim"].AsObject();
            var titles=campus["Construction"]["Titles"].AsArray();
            titles.Remove(titles.Single(t=>t["StarterGarage"]?.GetValue<bool>()==true));
            Need(titles.All(t=>t["StarterGarage"]==null),"legacy fixture without new title field");
            const string legacyPath="res://.garage-test/legacy-no-garage-marker.json";
            SaveFileIO.WriteAtomic(legacyPath,legacy.ToJsonString());
            Need(LoadGame(legacyPath) && _roomMgr.CurrentTier==HouseTier.SmallOffice && !InStarterGarage && StarterGarageTitle==null &&
                Furniture().SequenceEqual(desks) && Estate.Floors.Count(f=>f.TitleId==site.Id)==2,"old save office, desks, existing title maintained");
            GD.Print("GARAGE_4_PASS legacy-format test save: existing office/furniture/seat IDs and campus property retained");
            GetTree().Quit();
        } catch(Exception e) { GD.PrintErr("GARAGE_FAIL "+e);GetTree().Quit(1); }
    }
}
#endif
