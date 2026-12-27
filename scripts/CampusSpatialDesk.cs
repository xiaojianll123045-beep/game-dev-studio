using Godot;
using System;
using System.Linq;
using System.Collections.Generic;

public partial class GameManager
{
    private static void StyleSpatialButton(Button b){
        foreach(var (state,bg,ink,line) in new[]{("normal","fffbef","294b3f","c9bda5"),("hover","e2ecdc","1f4638","7e9b86"),("pressed","255443","fff9eb","234938"),("hover_pressed","32664f","ffffff","32664f"),("disabled","e8e2d6","77756c","d7cfc0"),("focus","ffffff00","294b3f","ba7839")}){
            var box=new StyleBoxFlat{BgColor=new Color(bg),BorderColor=new Color(line),ContentMarginLeft=11,ContentMarginRight=11,ContentMarginTop=6,ContentMarginBottom=6};box.SetCornerRadiusAll(6);box.SetBorderWidthAll(state=="focus"?2:1);b.AddThemeStyleboxOverride(state,box);if(state!="focus")b.AddThemeColorOverride(state=="normal"?"font_color":"font_"+state+"_color",new Color(ink));
        }
    }
    private Control spatialOverlay;
    private CampusTitle locatedSite;
    private void ToggleBuildOverlay(){if(Alive(spatialOverlay)){spatialExit?.Invoke();return;}var site=locatedSite??(InStarterGarage?EnsureStarterGarageTitle():Estate.Sites(_campusRegion).FirstOrDefault(s=>s.Id==SelectedFloor?.TitleId));if(site==null){OpenCampusTools();return;}OpenSpatialDesk(site);}
    private void LocateBuildSite(CampusTitle site){if(_campusView is not CampusBuildViewport map)return;locatedSite=site;map.LocateSurvey();map.ShowPlan(site,site.Layout,site.Layout.Levels.FirstOrDefault(),site.StarterGarage?_roomMgr.CampusGaragePlacements().ToArray():[]);}
    private Action spatialExit, spatialRotate;
    private void OpenSpatialDesk(CampusTitle site,int initialLevel=0){
        if(Alive(spatialOverlay)){spatialExit();return;}if(_campusView is not CampusBuildViewport view || site==null)return;
        if(!site.StarterGarage && locatedSite!=site)LocateBuildSite(site);locatedSite=site;SetCompanyPane(0);_campusToolsCollapsed=true;SetCampusToolsVisibility();
        var original=site.Layout;var draft=original.Copy();int storey=draft.Levels.FirstOrDefault(l=>l.Id==initialLevel)?.Storey??0;
        int building=draft.Levels.FirstOrDefault(l=>l.Id==initialLevel)?.Building??draft.Levels.FirstOrDefault()?.Building??1;
        CampusLevelPlan Floor()=>draft.Levels.Find(l=>l.Storey==storey&&l.Building==building);
        var paper=spatialOverlay=new Control{Name="CampusBuildOverlay",MouseFilter=Control.MouseFilterEnum.Ignore};_desktopBar.AddChild(paper);
        paper.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);paper.OffsetBottom=-2;paper.OffsetTop=GetViewport().GetVisibleRect().Size.X<790?-250:-216;paper.OffsetLeft=166;
        _normalShelf.Visible=false;SwitchCompanyRail(true);_railStatus.Position=new(12,-210);UpdateRailStatus();int deviceAngle=0;Vector2? hoverPoint=null;
        string Tr(string k)=>Loc.Tr("campus_build."+k);
        Label Text(string value,int size,string ink){var l=WorkspaceUi.Text(value,size,new Color(ink));l.AutowrapMode=TextServer.AutowrapMode.Off;l.TextOverrunBehavior=TextServer.OverrunBehavior.TrimEllipsis;return l;}
        var col=new VBoxContainer();paper.AddChild(col);col.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);col.AddThemeConstantOverride("separation",0);
        var backing=new ColorRect{Color=new Color("f5eedf"),MouseFilter=Control.MouseFilterEnum.Ignore};paper.AddChild(backing);paper.MoveChild(backing,0);backing.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var heading=Text(T("建造模式","Build mode")+" (Tab)",18,"ffffff");paper.AddChild(heading);heading.TextOverrunBehavior=TextServer.OverrunBehavior.NoTrimming;
        void PositionTitle(){heading.Position=new(paper.Size.X-heading.GetMinimumSize().X-6,-paper.GlobalPosition.Y+6);}
        paper.Resized+=PositionTitle;Callable.From(PositionTitle).CallDeferred();
        bool compact=GetViewport().GetVisibleRect().Size.X<790;var messages=new VBoxContainer();paper.AddChild(messages);messages.GrowVertical=Control.GrowDirection.Begin;messages.OffsetTop=-6;messages.OffsetBottom=-6;
        var history=new VBoxContainer();var queue=new Queue<string>();
        var fold=Btn(messages,"Hints",Tr("hints")+"  ▾",()=>{history.Visible=!history.Visible;});messages.AddChild(history);fold.SizeFlagsHorizontal=Control.SizeFlags.ShrinkBegin;
        var ledger=new HBoxContainer();col.AddChild(ledger);var detail=Text("",15,"254f40");detail.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;ledger.AddChild(detail);var amount=Text("",18,"77532f");amount.TextOverrunBehavior=TextServer.OverrunBehavior.NoTrimming;ledger.AddChild(amount);
        var dock=new HBoxContainer();col.AddChild(dock);var foot=new VBoxContainer();dock.AddChild(foot);var shelf=new VBoxContainer{SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};dock.AddChild(shelf);
        if(compact){messages.Reparent(foot,false);history.Visible=false;paper.OffsetLeft=142;paper.OffsetTop=-306;_railStatus.Hide();}
        var bar=new HFlowContainer();shelf.AddChild(bar);var scroll=new ScrollContainer{FollowFocus=true,CustomMinimumSize=new(0,84),HorizontalScrollMode=ScrollContainer.ScrollMode.Disabled,SizeFlagsVertical=Control.SizeFlags.ExpandFill};shelf.AddChild(scroll);
        var grid=new GridContainer();scroll.AddChild(grid);void ResizeCards(){grid.Columns=Math.Max(1,(int)((scroll.Size.X-18)/100));}scroll.Resized+=ResizeCards;
        var opts=new HBoxContainer();shelf.AddChild(opts);var status=Text("",14,"284a39");status.SizeFlagsHorizontal=Control.SizeFlags.ExpandFill;opts.AddChild(status);if(compact){status.Reparent(col,false);status.AutowrapMode=TextServer.AutowrapMode.WordSmart;status.TextOverrunBehavior=TextServer.OverrunBehavior.NoTrimming;status.AddThemeFontSizeOverride("font_size",12);}
        void Note(string value){if(queue.LastOrDefault()==value)return;queue.Enqueue(value);if(queue.Count>3)queue.Dequeue();foreach(var n in history.GetChildren()){history.RemoveChild(n);n.QueueFree();}foreach(var msg in queue){var l=Text("  "+msg+"  ",13,"ffffff");l.AddThemeStyleboxOverride("normal",new StyleBoxFlat{BgColor=new Color("355b4cf0")});l.CustomMinimumSize=new(150,20);l.TooltipText=msg;history.AddChild(l);}}
        
        string mode=site.StarterGarage?"select":"room",model="",active="";int index=-1;bool pressed=false;CampusPoint? start=null; Vector2 down=default;
        var hoverTimer = new Timer { WaitTime = .05, OneShot = true, IgnoreTimeScale = true };
        paper.AddChild(hoverTimer);
        (Vector2 Pixel, bool Free)? pendingHover = null;
        (CampusPoint Point, Vector2 Pixel, bool Free, int Month, int Language, double Cash, Transform3D Camera, float Zoom, Vector2 Size)? lastHover = null;
        (string Type, int Index, bool Selected, int Language)? selectionHover = null;
        void ResetHover()
        {
            hoverTimer.Stop();
            pendingHover = null;
            lastHover = null;
            selectionHover = null;
        }
        string[] Models(string m)=>m switch{"studios"=>StudioChoices.Select(t=>t.ToString()).ToArray(),"wall"=>CampusConstructionProjection.Walls.Split(' '),"door"=>CampusConstructionProjection.Doors.Split(' '),"window"=>CampusConstructionProjection.Windows.Split(' '),"device"=>GarageFixtures,"room"=>BuildRules.Rooms.Keys.OrderBy(k=>k!="open_studio").ToArray(),_=>[]};
        string Label(string m)=>m switch{"studios"=>Loc.Tr("indoor_studio.category"),"wall"=>Tr("partition"),"door"=>Tr("field.opening"),"window"=>Tr("field.window"),"device"=>Tr("field.terminal"),"room"=>Tr("field.room"),_=>Loc.Tr("campus.inspect")};
        Button Btn(Container row,string id,string text,Action fn){var b=WorkspaceUi.ActionButton(text,fn);b.Name=id;b.TooltipText=id switch{"Exit"=>Tr("discard_draft")+" (Esc)","Camera"=>Tr("camera")+" → "+Loc.Tr("design.persp_top_down")+" (V)","Advanced"=>Loc.TrF("campus_build.open_hint",text),"Hints"=>Loc.TrF("campus_build.browse_actions",Tr("hints")),"door"=>Tr("action.install_opening"),"device"=>Tr("action.install_equipment"),"room"=>Tr("action.add_room"),"Order"=>Tr("action.check_quote")+" → "+Tr("action.submit"),_=>Loc.TrF("campus_build.use_in_plan",text)};StyleSpatialButton(b);row.AddChild(b);HudHint(b);return b;}
        var furniture=site.StarterGarage && InStarterGarage?_roomMgr.CampusGaragePlacements().ToArray():Array.Empty<CampusProp>();
        view.BindSite(site,Floor());void Draw(){ResetHover();view.ShowPlan(site,draft,Floor(),furniture);}
        void Say(string msg,bool error=false){status.Text=msg;status.TooltipText=msg;status.AddThemeColorOverride("font_color",new Color(error?"973726":"284a39"));}
        Control prompt=null;
        void Confirm(string title,string text,Action yes){if(Alive(prompt))return;var panel=new PanelContainer{Name="OrderConfirmation"};prompt=panel;paper.AddChild(panel);panel.AddThemeStyleboxOverride("panel",Theme.Panel(WorkspaceUi.Paper));var stack=WorkspaceUi.Stack(4);panel.AddChild(stack);stack.AddChild(WorkspaceUi.Title(title));var body=WorkspaceUi.Text(text,14,WorkspaceUi.Ink);body.CustomMinimumSize=new(Math.Min(310,paper.Size.X-20),0);stack.AddChild(body);var row=new HBoxContainer();stack.AddChild(row);void End(){panel.Hide();panel.QueueFree();prompt=null;}Btn(row,"Confirm",Loc.Tr("ui.confirm"),()=>{End();try{yes();}catch(CampusPlanError e){Say(BuildReason(e),true);}});Btn(row,"Cancel",Loc.Tr("ui.cancel"),End);panel.Position=new(0,-panel.GetCombinedMinimumSize().Y-4);}
        void Close(){_leaveSpatialDraft=null;view.Pointer=null;view.ClearMark();spatialOverlay=null;spatialExit=null;paper.Hide();paper.QueueFree();_normalShelf.Visible=true;_railStatus.Show();SwitchCompanyRail(false);_railStatus.Position=new(166,-110);UpdateRailStatus();spatialRotate=null;if(site.StarterGarage)PresentCampusScene();else view.ShowPlan(site,site.Layout,Floor(),furniture);}
        void Exit(Action after){void Leave(){Close();after?.Invoke();}if(SameDraft(original,draft))Leave();else Confirm(Tr("spatial"),Tr("discard_draft"),Leave);}
        _leaveSpatialDraft=Exit;
        spatialExit=()=>Exit(null);
        string U07ConstructionHelp() => "R · " + Tr("rotate_device") + "   |   " + Tr("overlay_help");
        void SwitchView(){ResetHover();pressed=false;start=null;view.ToggleCamera();Say(U07ConstructionHelp());}

        var floors=new OptionButton{Name="SpatialFloor",TooltipText=Loc.TrF("campus_build.browse_actions",CText("floor"))};StyleSpatialButton(floors);opts.AddChild(floors);
        var submit=Btn(foot,"Order","▶  "+Tr("action.submit"),()=>{try{Confirm(Tr("action.submit"),ConstructionQuoteLabel(site,original,draft),()=>{SubmitConstruction(site,original,draft);Close();CampusChanged();});}catch(CampusPlanError e){Say(BuildReason(e),true);}});
        Btn(foot,"Advanced",Tr("land_and_floor"),()=>Exit(()=>OpenConstructionDesk(site.Region,site.Division,(CampusTier)site.Tier,site,Floor()?.Id??0)));
        Btn(foot,"Camera",Tr("camera")+"  V",SwitchView);
        Btn(foot,"Exit",Loc.Tr("ui.close")+"  Esc",()=>Exit(null));
        RegisterLesson(paper, "campus_build", "tut.window.campus_build");
        if (paper.HasMeta("PageTutorialHelp") && paper.GetMeta("PageTutorialHelp").AsGodotObject() is Button buildHelp)
        {
            void PlaceHelp() => buildHelp.Position = heading.Position - new Vector2(buildHelp.Size.X + 6, 0);
            heading.ItemRectChanged += PlaceHelp;
            PlaceHelp();
        }
        double committedCost=0;void Price(double value)=>amount.Text="Σ   "+Loc.TrF("campus_build.quote",value);
        string ItemName(string kind,string k)=>kind=="studios"?Loc.Tr("room."+k):string.IsNullOrEmpty(k)?Label(kind):Tr((kind=="room"?"room.":"item.")+k);
        void Totals(){Price(committedCost);if(mode=="studios"){detail.Text=Label(mode);Say(Loc.Tr("indoor_studio.place_hint"));return;}detail.Text=Label(mode)+(model==""?"":"   /   "+ItemName(mode=="select"?active:mode,model));submit.Disabled=SameDraft(original,draft);Say(U07ConstructionHelp());}
        void Catalog(string kind,string current=null){
            foreach(var n in grid.GetChildren()){grid.RemoveChild(n);n.QueueFree();}scroll.ScrollVertical=0;
            var keys=Models(kind);if(keys.Length==0)keys=[""];model=current??keys[0];
            for(int i=0;i<keys.Length;i++){
                string k=keys[i],name=ItemName(kind,k);var card=Btn(grid,"Card"+i,"",()=>Pick(kind,k));card.ToggleMode=true;card.ButtonPressed=k==model;card.CustomMinimumSize=new(96,64);card.AccessibilityName=name;card.TooltipText=Loc.TrF("campus_build.pick_hint",name);
                var icon=new CampusCatalogIcon{Kind=kind=="studios"?"room":kind,Model=k,Variant=i,MouseFilter=Control.MouseFilterEnum.Ignore};card.AddChild(icon);icon.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);icon.OffsetBottom=40;
                var caption=Text(name,13,"294b3f");card.AddChild(caption);caption.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);caption.OffsetTop=-24;caption.OffsetLeft=3;caption.OffsetRight=-3;caption.HorizontalAlignment=HorizontalAlignment.Center;caption.MouseFilter=Control.MouseFilterEnum.Ignore;
                void Ink()=>caption.AddThemeColorOverride("font_color",new Color(card.ButtonPressed?"fff9eb":"294b3f"));Ink();card.Toggled+=_=>Ink();
                string description=kind switch{"studios"=>Loc.Tr("indoor_studio.place_hint"),"room"=>Tr("action.add_room"),"door"=>Tr("action.install_opening"),"device"=>Tr("action.install_equipment"),"wall"=>Tr("partition")+"  ·  15° / Shift", "window"=>Tr("action.place_opening"),_=>U07ConstructionHelp()};
                card.TooltipText=Loc.TrF("campus_build.use_in_plan",name)+" "+description;void Hint(){status.Text=name+"  ·  "+description;status.TooltipText=status.Text;status.AddThemeColorOverride("font_color",Colors.White);status.AddThemeStyleboxOverride("normal",new StyleBoxFlat{BgColor=new Color("38684e"),ContentMarginLeft=7});}
                void EndHint(){status.RemoveThemeStyleboxOverride("normal");Say(U07ConstructionHelp());}card.MouseEntered+=Hint;card.MouseExited+=EndHint;card.FocusEntered+=Hint;card.FocusExited+=EndHint;
            }
        }
        var buttons=new Dictionary<string,Button>();
        void Mode(string m){ResetHover();pressed=false;start=null;active="";index=-1;mode=m;foreach(var kv in buttons)kv.Value.ButtonPressed=kv.Key==m;view.ClearMark();Catalog(m);Totals();}
        foreach(var m in (site.StarterGarage?new[]{"select","wall","door","window","device"}:new[]{"select","room","wall","door","window","device"})){var b=Btn(bar,m,Label(m),()=>Mode(m));b.ToggleMode=true;buttons[m]=b;}
        var studiosButton=Btn(bar,"studios",Label("studios"),()=>Mode("studios"));
        studiosButton.ToggleMode=true;buttons["studios"]=studiosButton;
        foreach(var s in draft.Levels.Where(l=>l.Building==building).Select(l=>l.Storey).Concat(site.StarterGarage?[0]:new[]{0,1}).Distinct().Order())floors.AddItem(BuildStorey(s),s+1000);
        floors.Select(floors.GetItemIndex(storey+1000));floors.ItemSelected+=i=>{storey=floors.GetItemId((int)i)-1000;Mode(mode);Draw();};
        IEnumerable<(string type,int idx,CampusPoint at,string kind,float height)> Parts(){var f=Floor();if(f==null)yield break;for(int i=0;i<draft.Openings.Count;i++){var o=draft.Openings[i];if(draft.Spaces.Any(r=>r.Level==f.Id&&r.Id==o.From)&&CampusConstructionProjection.In(o.Kind,CampusConstructionProjection.Doors))yield return("door",i,o.At,o.Kind,.7f);}for(int i=0;i<(f.FittedWindows?.Length??0);i++){var w=f.FittedWindows[i];yield return("window",i,w.At,w.Kind,.7f);}for(int i=0;i<draft.Terminals.Count;i++){var t=draft.Terminals[i];if(draft.Spaces.Find(r=>r.Id==t.Space&&r.Level==f.Id) is {} room)yield return("device",i,t.At??new(room.Outline.Average(p=>p.X),room.Outline.Average(p=>p.Z)),t.Kind,t.Kind=="extinguisher"?.6f:1.9f);}}
        void Change(CampusBuildPlan p,string type,int i,CampusPoint at,string k,bool delete=false){var f=Floor();if(f==null)throw new CampusPlanError("floor");var rooms=p.Spaces.Where(r=>r.Level==f.Id).ToArray();
            if(type=="window"){var panes=(f.FittedWindows??[]).ToList();if(delete)panes.RemoveAt(i);else if(i>=0)panes[i]=panes[i] with{At=at,Kind=k};else panes.Add(new(panes.Select(w=>w.Id).DefaultIfEmpty().Max()+1,at,k));p.Levels[p.Levels.IndexOf(f)]=f with{FittedWindows=panes.Count==0?null:panes.ToArray()};}
            if(type=="door"){if(delete){p.Openings.RemoveAt(i);return;}var neighbors=rooms.Where(r=>CampusBoundary.Rim(r.Outline,at)).ToArray();if(neighbors.Length==0)throw new CampusPlanError("door");var o=i>=0?p.Openings[i]:null;var item=new CampusOpening(o?.Id??p.NextOpening,neighbors[0].Id,neighbors.Skip(1).FirstOrDefault()?.Id??0,k,at){Width=o?.Width??1};if(i>=0)p.Openings[i]=item;else p.Openings.Add(item);}
            if(type=="device"){if(delete){p.Terminals.RemoveAt(i);return;}var r=rooms.FirstOrDefault(r=>CampusBoundary.Inside(r.Outline,at))??throw new CampusPlanError("equipment");if(i>=0)p.Terminals[i]=p.Terminals[i] with{At=at,Kind=k,Space=r.Id};else p.Terminals.Add(new(r.Id,k,0,1){At=at,Angle=deviceAngle});}}
        void Apply(CampusBuildPlan p){committedCost=SubmitConstruction(site,original,p,true);draft=p;Draw();Totals();}
        void Pick(string kind,string k){
            if(kind=="studios") {
                int target=PlanStudioFloor(site,Floor());
                if(target==0){Say(Loc.Tr("indoor_studio.indoor_only"),true);return;}
                Exit(()=>{_campusFloor=target;BeginIndoorStudioPlacement(Enum.Parse<BonusRoom>(k));});
                return;
            }
            if(mode=="select" && index>=0){try{var part=Parts().First(v=>v.type==active&&v.idx==index);var p=draft.Copy();Change(p,active,index,part.at,k);Apply(p);}catch(CampusPlanError e){Say(BuildReason(e),true);Catalog(kind,model);return;}}
            ResetHover();model=k;foreach(var n in grid.GetChildren().OfType<Button>())n.ButtonPressed=n.Name=="Card"+Math.Max(0,Array.IndexOf(Models(kind),k));Totals();
        }
        var del=Btn(opts,"Remove",Loc.Tr("campus.remove"),()=>{if(index<0)return;try{var p=draft.Copy();Change(p,active,index,default,model,true);Apply(p);Mode("select");}catch(CampusPlanError e){Say(BuildReason(e),true);}});del.TooltipText=Tr("action.remove_opening");
        spatialRotate=()=>{if(Alive(prompt)||pressed)return;if(mode=="select" && active=="device" && index>=0){var p=draft.Copy();var t=p.Terminals[index];p.Terminals[index]=t with{Angle=(t.Angle+90)%360};Apply(p);var v=Parts().First(i=>i.type==active&&i.idx==index);view.Mark(v.at,v.height,new(.85f,.20f,.28f),Mathf.DegToRad(p.Terminals[index].Angle),true,true);detail.Text=ItemName("device",v.kind)+$"  · {p.Terminals[index].Angle}°";}else if(mode=="device"){ResetHover();deviceAngle=(deviceAngle+90)%360;if(hoverPoint is {} h)view.Pointer?.Invoke(h,0);}};
        void HandlePointer(Vector2 pixel, int phase, bool free)
        {
            if (Alive(prompt)) return;
            var at = view.Ground(pixel);
            if (phase == 0)
            {
                // Room and device previews use the same snapped ground point across many mouse events.
                bool snapped = mode is "room" or "device";
                var camera = view.DraftCamera;
                var key = (at, snapped ? Vector2.Zero : pixel, free, GameMonth, Loc.CurrentLang,
                    GovernanceCash, camera.GlobalTransform, camera.Size, view.Size);
                if (lastHover == key) return;
                lastHover = key;
            }
            var f = Floor();
            if (phase == 1 && view.PickStudio(pixel)) { pressed=false; start=null; return; }
            if (mode == "studios" || phase == 2 && !pressed) return;
            if (phase == 0 && !pressed && mode is "wall" or "room" or "device" &&
                StudioDraftBlocked(site,f,mode,at,new(.38f,.2f,.38f),0,draft))
            {
                view.Mark(at,.12f,new(.38f,.2f,.38f),0,false);
                Say(Loc.Tr("indoor_studio.build_forbidden"),true);
                return;
            }
            if (phase == 1) { pressed = true; down = pixel; start = at; }
            if (mode == "select" && (!pressed || phase == 1))
            {
                (string type, int idx, CampusPoint at, string kind, float height) hit = default, selectedPart = default;
                float bestDistance = 32 * 32;
                foreach (var candidate in Parts())
                {
                    if (candidate.type == active && candidate.idx == index) selectedPart = candidate;
                    float distance = view.PixelAt(candidate.at, candidate.height).DistanceSquaredTo(pixel);
                    if (distance < bestDistance) { hit = candidate; bestDistance = distance; }
                }
                if (phase == 1)
                {
                    active = hit.type;
                    index = active == null ? -1 : hit.idx;
                    Catalog(active ?? "", hit.kind);
                    selectedPart = hit;
                }
                var part = index >= 0 ? selectedPart : hit;
                var current = (part.type, part.idx, index >= 0, Loc.CurrentLang);
                if (phase == 0 && selectionHover == current) return;
                selectionHover = current;
                if(part.type!=null){view.Mark(part.at,part.height,part.type=="device"?new(.85f,.2f,.28f):new(.6f,.6f,.6f),part.type=="device"?Mathf.DegToRad(draft.Terminals[part.idx].Angle):0,true,index>=0);detail.Text=Label(part.type)+"   /   "+Tr("item."+part.kind)+$"     {part.at.X:0.##}, {part.at.Z:0.##} m";Price(committedCost);Say(U07ConstructionHelp());}else {view.ClearMark();Totals();}return;
            }
            if(mode=="select" && (index<0 || down.DistanceTo(pixel)<4)){if(phase==2)pressed=false;return;}
            string type=mode=="select"?active:mode;int idx=mode=="select"?index:-1;
            var p=draft.Copy();float yaw=0,h=.12f;var size=new Vector3(.38f,.2f,.38f);var center=at;string metric="";bool valid=true;
            try{
                if(type=="wall"){
                    if(f==null){if(storey!=0)throw new CampusPlanError("floor");f=new(p.NextLevel,building,storey,3,site.Boundary);p.Levels.Add(f);}
                    var runs=f.Partitions??[]; var edges=CampusBoundary.Edges(f.Outline).Concat(p.Spaces.Where(r=>r.Level==f.Id).SelectMany(r=>CampusBoundary.Edges(r.Outline))).Concat(runs.Select(r=>(r.A,r.B))).ToArray();
                    CampusPoint Snap(CampusPoint candidate){var nodes=edges.SelectMany(e=>new[]{e.Item1,e.Item2});var nearest=nodes.OrderBy(pt=>CampusBoundary.Distance(pt,candidate)).First();if(CampusBoundary.Distance(nearest,candidate)<.35)return nearest;var edgePoint=edges.Select(e=>CampusBoundary.Nearest(e.Item1,e.Item2,candidate)).OrderBy(pt=>CampusBoundary.Distance(pt,candidate)).First();return CampusBoundary.Distance(candidate,edgePoint)<.3?edgePoint:candidate;}
                    at=view.Ground(pixel,!free); if(phase==1)start=Snap(at);
                    if(start==null||phase==1){view.Mark(Snap(at),.12f,new(.22f,.24f,.22f),0,true);Say("15°   /   Shift  ∠");return;}
                    var origin=start.Value;double angle=Math.Atan2(at.Z-origin.Z,at.X-origin.X),length=CampusBoundary.Distance(origin,at);
                    if(!free)angle=Math.Round(angle/(Math.PI/12))*Math.PI/12;
                    at=Snap(new(origin.X+length*Math.Cos(angle),origin.Z+length*Math.Sin(angle)));length=CampusBoundary.Distance(origin,at);yaw=-(float)Math.Atan2(at.Z-origin.Z,at.X-origin.X);
                    center=new((at.X+origin.X)/2,(at.Z+origin.Z)/2);h=.725f;size=new((float)Math.Max(.03,length),1.45f,.18f);metric=$"{length:0.00} m   ·   {Math.Abs(Mathf.RadToDeg(yaw)):0.#}°";
                    p.Levels[p.Levels.IndexOf(f)]=f with{Partitions=[..runs,new(runs.Select(w=>w.Id).DefaultIfEmpty().Max()+1,origin,at,model)]};
                }else if(type=="room"){if(start==null){view.Mark(at,.07f,size,0,true);return;}double w=Math.Abs(at.X-start.Value.X),d=Math.Abs(at.Z-start.Value.Z);center=new((at.X+start.Value.X)/2,(at.Z+start.Value.Z)/2);h=.5f;size=new((float)Math.Max(.05,w),1f,(float)Math.Max(.05,d));metric=$"{w:0.#} × {d:0.#} m   ·   {w*d:0.#} m²   ·   {Tr("field.height")} {f?.Height??3:0.#}";if(w<.5||d<.5)throw new CampusPlanError("room");var shape=CampusBoundary.Box(Math.Min(at.X,start.Value.X),Math.Min(at.Z,start.Value.Z),w,d);
                    var lower=draft.Levels.Find(l=>l.Building==building&&l.Storey==storey-1);if(f==null){if(storey!=0&&lower==null)throw new CampusPlanError("floor");f=new(p.NextLevel,building,storey,lower?.Height??3,lower?.Outline??shape);p.Levels.Add(f);}var room=FillConstructionRoom(p,f,shape,model,model=="corridor"?0:1);
                    if(storey>0 && !draft.Spaces.Any(r=>r.Level==f.Id)){var landing=FindLanding(shape,shaft=>p.Spaces.Any(r=>r.Level==lower.Id&&CampusBoundary.Covers(r.Outline,shaft)));if(landing is {} loc){var below=p.Spaces.First(r=>r.Level==lower.Id&&CampusBoundary.Inside(r.Outline,loc));p.Openings.Add(new(p.NextOpening,below.Id,room.Id,"straight",loc));}}
                }else{
                    if(type is "door" or "window"){if(f==null)throw new CampusPlanError("floor");var edges=CampusBoundary.Edges(f.Outline).Concat(type=="door"?p.Spaces.Where(r=>r.Level==f.Id).SelectMany(r=>CampusBoundary.Edges(r.Outline)):[]);
                        float nearest=float.MaxValue;foreach(var (a,b) in edges){var va=view.PixelAt(a,.55f);var vb=view.PixelAt(b,.55f);var delta=vb-va;float t=Math.Clamp((pixel-va).Dot(delta)/Math.Max(.001f,delta.LengthSquared()),0,1);var dist=pixel.DistanceTo(va+delta*t);if(dist>=nearest)continue;nearest=dist;double dx=b.X-a.X,dz=b.Z-a.Z,len=Math.Sqrt(dx*dx+dz*dz);double snap=Math.Clamp(Math.Round(t*len*4)/4/len,0,1);at=new(a.X+dx*snap,a.Z+dz*snap);yaw=-(float)Math.Atan2(dz,dx);}h=.65f;size=new(type=="door"?1:1.2f,type=="door"?1.28f:.66f,.24f);if(nearest>Math.Clamp(view.Size.Y/22,16,45))throw new CampusPlanError("boundary");center=at;
                        if(type=="door" && site.StarterGarage)idx=0;
                    }else {h=model=="extinguisher"?.6f:1.9f;size=new(.85f,.2f,.28f);yaw=Mathf.DegToRad(idx<0?deviceAngle:draft.Terminals[idx].Angle);}
                    Change(p,type,idx,at,model);
                }
                if (StudioDraftBlocked(site,f,type,center,size,yaw,p))
                {
                    valid=false;
                    Say(Loc.Tr("indoor_studio.build_forbidden"),true);
                }
                else {
                double cost=SubmitConstruction(site,original,p,true);Price(cost);detail.Text=Label(type)+"   /   "+ItemName(type,model);Say(metric.Length>0?metric:U07ConstructionHelp());if(phase==2&&pressed)committedCost=cost;
                }
            }catch(CampusPlanError e){valid=false;Price(committedCost);Say("⚠   "+metric+"   "+BuildReason(e),true);}
            if(type=="room"&&start.HasValue)view.RoomMark(start.Value,at,(float)(f?.Height??3),p.Openings.Skip(draft.Openings.Count).Where(o=>o.To==0).Select(o=>o.At).ToArray(),valid);else view.Mark(center,h,size,yaw,valid);if(phase==2){if(pressed&&valid){draft=p;Note(ItemName(type,model)+"  ✓");Draw();view.ClearMark();submit.Disabled=SameDraft(original,draft);}if(!valid)Note(status.Text);pressed=false;start=null;}
        }
        hoverTimer.Timeout += () => {
            if (pendingHover is not { } hover) return;
            pendingHover = null;
            if (Alive(paper) && Alive(view) && spatialOverlay == paper)
                HandlePointer(hover.Pixel, 0, hover.Free);
        };
        view.Pointer = (pixel, phase) => {
            hoverPoint = pixel;
            bool free = Input.IsKeyPressed(Key.Shift);
            if (phase == 0)
            {
                if (Alive(prompt)) return;
                pendingHover = (pixel, free);
                if (hoverTimer.IsStopped()) hoverTimer.Start();
                return;
            }
            ResetHover();
            HandlePointer(pixel, phase, free);
        };
        Note(BuildStorey(storey));Mode(mode);view.GrabFocus();
    }
}
