using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    // Consumers retain site/level/space IDs. Geometry and character paths are presentation data.
    internal IEnumerable<(CampusTitle Site,CampusFloorFact Floor,CampusSpaceFact Room)> OperatingConstruction(string region,string division=null) {
        foreach(var site in Estate.Sites(region).Where(s=>!s.StarterGarage && s.Available && (division==null||division==s.Division)))
            foreach(var room in site.Facts.Rooms.Where(site.Usable)) yield return (site,site.Facts.Floors.First(f=>f.Id==room.Level),room);
    }
    internal float ConstructionOnlineFactor {
        get {
            if(!HasIndustryCampaign)return 1;
            var local=Estate.Sites(HomeRegion).Where(s=>s.Division=="Studio" && s.Available).ToArray();
            double seats=local.Sum(s=>s.Facts.Rooms.Where(r=>r.Use=="Office" && s.Usable(r)).Sum(r=>r.Capacity));
            if(seats==0)return 1;
            double quality=local.Sum(s=>CampusEstate.NetworkRating(s)*s.Facts.Rooms.Where(r=>r.Use=="Office" && s.Usable(r)).Sum(r=>r.Capacity));
            return (float)(1+(.2*quality-.1*seats)/Math.Max(seats,CampusStats("Studio",HomeRegion).Seats));
        }
    }
    partial void PurchaseManagedThermalEquipment(CampusTitle site);
    partial void ReportConstructionLoss(CampusLoss loss);
    private void AccrueConstruction(double amount,string category) {if(amount>0 && !PayDivisionCash(amount,category))Empire.Arrears+=amount;}
    private void AdvanceConstruction() {
        if (Industry.Economy?.Published is {} publication)
            Estate.Construction?.MarketBasis.RemoveAll(row => row.Close < publication.Next.Closed);
        foreach(var s in Estate.Sites().OrderBy(x=>x.Id)) {
            if(s.LastClose>=GameMonth)continue;s.LastClose=GameMonth;
            if(s.StarterGarage) { AdvanceConstructionWork(s); SyncConstructionFloors(s); continue; }
            if(!s.LandRecorded && s.Land>0)SyncConstructionFloors(s);
            SettleConstructionLandTax(s);
            SettleFloorLeases(s);
            if(s.Sold)continue;
            if (!_closingMonth) SettleConstructionMortgage(s);
            SettleConstructionRentals(s);
            AdvanceConstructionWork(s);
            if(s.Work==0)s.FloodClosure=null;
            Estate.GeometryChanged();
            if(!s.Available){SyncConstructionFloors(s);continue;}InspectConstruction(s);SyncConstructionFloors(s);
            if(s.Work==0 && s.Tier==(int)CampusTier.AUTO_ARCHITECT) {
                if (s.Management.Climate) PurchaseManagedThermalEquipment(s);
                var draft = s.Layout.Copy();
                if (s.Management.Fire)
                {
                    foreach (var notice in s.Notices)
                    {
                        var room = s.Facts.Rooms.FirstOrDefault(r => r.Id == notice.Space);
                        if (room != null && !s.PrivateRoom(room)) MakeSafe(draft, notice.Space, notice.Rule.Split(','));
                    }
                }
                bool sameOwnerBuilding = Estate.Sites(s.Region).Any(other => other != s && other.Division == s.Division && other.Work > 0);
                if (s.Management.Expand && s.Layout.HostLease == null && !s.Rentals.Any(r => r.Level != 0 && r.Room == 0 && r.Active) && !sameOwnerBuilding && s.Notices.Count == 0 &&
                    CampusStaff(s.Division, s.Region) > CampusStats(s.Division, s.Region).Seats * CR.AutoOccupancy)
                {
                    try
                    {
                        if (Industry.CampusManagedBuildings?.GetValueOrDefault(s.Id) is > 0 and var building &&
                            draft.Levels.Any(level => level.Building == building))
                            draft = ExtendManagedBuildingAt(s, draft, building);
                        else ExtendManagedBuilding(s, draft);
                    }
                    catch (CampusPlanError) { /* The selected building cannot expand this month. */ }
                }
                if (!SameDraft(s.Layout, draft)) {
                    try { SubmitConstructionCore(s, s.Layout, draft, false, null, null, out _, out _, managed: true); }
                    catch (CampusPlanError) { /* Locks, occupancy and cash are re-evaluated next close. */ }
                }
            }
            QueueManagedFireDoors(s);
            if(!s.Available)continue;
            if(s.Work==0 && AdvanceCampusFlood(s) is {} flood){s.FloodClosure=flood;continue;}
            RollConstructionIncidents(s);
        }
        if(Estate.Construction!=null){Estate.GeometryChanged();CampusChanged();}
    }
#if DEBUG
    // Godot headless: --scene res://scenes/main.tscn -- --probe-f09
    public GameManager()
    {
        bool garageProbe=Godot.OS.GetCmdlineUserArgs().Contains("--probe-garage-build");
        bool spatialProbe=Godot.OS.GetCmdlineUserArgs().Contains("--probe-spatial-build");
        if (!spatialProbe && (Godot.DisplayServer.GetName() != "headless" || (!garageProbe && !Godot.OS.GetCmdlineUserArgs().Contains("--probe-f09")))) return;
        GlobalSettings.EnsureLoaded();
        GlobalSettings.NewGame = GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
        GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.ReportPopupsEnabled = GlobalSettings.WindowGuidesEnabled = false;
        if (!Godot.OS.GetCmdlineUserArgs().Contains("--check-desktop")) EnableIndustryHeadless();
        SetCareerOpening(1980, "NA", "1000000");
        SetIndustryReplaySeed(198001);
        Founder.HasCreated = Paused = true;
        if(spatialProbe) Ready += RunSpatialProbe;
        else if(garageProbe) Ready += RunGarageBuildProbe;
        else Ready += RunManagedFireDoorProbe;
    }

    private async void RunManagedFireDoorProbe()
    {
        try {
            static void Need(bool condition, string reason) { if (!condition) throw new InvalidOperationException(reason); }
            async System.Threading.Tasks.Task Frame() => await ToSignal(GetTree(), Godot.SceneTree.SignalName.ProcessFrame);
            for (int i = 0; i < 200 && Engines.Count == 0; i++) await Frame();
            Need(Engines.Count != 0, "Career initialization failed");
            SetProcess(false);
            _res.SetCashDuringPlay(100_000_000, "cash_adjustment");
            GameMonth = (2000 - CampaignStartYear) * 12;
            var boundary = CampusBoundary.Box(20, 120, 50, 25);
            var site = BuyConstructionSite("NA", "urban", "Studio", boundary, CampusTier.AUTO_ARCHITECT);
            site.Management = new(Expand: false, Climate: false, Fire: true, Computers: false);
            var original = site.Layout;
            var plan = original.Copy();
            var level = new CampusLevelPlan(plan.NextLevel, 1, 0, 3, boundary);
            plan.Levels.Add(level);
            FillConstructionRoom(plan, level, CampusBoundary.Box(20, 120, 25, 25), "open_studio", 1);
            FillConstructionRoom(plan, level, CampusBoundary.Box(45, 120, 25, 25), "open_studio", 1);
            SubmitConstructionCore(site, original, plan, false, null, 0);
            var existing = site.Layout.Openings.ToArray();
            Need(existing.Length >= 3 && site.Layout.Terminals.All(t => t.Kind != "sprinkler"), "Invalid door/equipment fixture");
            string key = ManagedFireDoorKey(site);
            int Tasks() => _studioEvents.Count(item => item.Key == key);
            void CloseConstructionMonth() { GameMonth++; AdvanceConstruction(); }
            CloseConstructionMonth();
            Need(site.Layout.Openings.SequenceEqual(existing) && site.Layout.Terminals.Count(t => t.Kind == "sprinkler") == 2,
                "Managed close modified a door or failed to install equipment");
            var task = _studioEvents.Single(item => item.Key == key);
            for (int i = 0; i < 8 && site.Work > 0; i++) CloseConstructionMonth();
            CloseConstructionMonth();
            Need(site.Layout.Openings.SequenceEqual(existing) && site.Work == 0 && Tasks() == 1 &&
                ReferenceEquals(task, _studioEvents.Single(item => item.Key == key)), "Repeated closes changed doors or duplicated the task");
            var option = task.Options.Single();
            Godot.ConfirmationDialog OpenQuote() {
                Need(option.Available?.Invoke() == true && option.Apply() == false, "Quote consumed the task or became unavailable");
                return GetNode<Godot.ConfirmationDialog>("ManagedFireDoorQuote");
            }
            var cash = _res.Money;
            OpenQuote().EmitSignal(Godot.ConfirmationDialog.SignalName.Canceled);
            await Frame();
            Need(site.Layout.Openings.SequenceEqual(existing) && _res.Money == cash && Tasks() == 1, "Cancel changed doors, cash or the task");
            var selected = ManagedFireDoors(site).Select(door => door.Id).ToHashSet();
            Need(selected.Count == 2, "Expected two rooms to be quoted together");
            OpenQuote().EmitSignal(Godot.AcceptDialog.SignalName.Confirmed);
            Need(site.Layout.Openings.SequenceEqual(existing.Select(door => selected.Contains(door.Id) ? door with { Kind = "fire_door" } : door)) &&
                Tasks() == 0 && _res.Money < cash, "Confirm did not install exactly the quoted doors, charge, and clear the task");
            Godot.GD.Print("F09 PASS: monthly equipment fit preserves all doors; one task across closes; cancel leaves doors and cash intact; confirm installs two fire doors");
            GetTree().Quit();
        }
        catch (Exception error) {
            Godot.GD.PrintErr("F09 FAIL: " + error);
            GetTree().Quit(1);
        }
    }
#endif

    private static void ValidateConstruction(IndustryCampaignData state,int month) {
        var register=state.Campus.Construction;if(register==null){if(state.Campus.Floors.Any(f=>f.TitleId!=0))throw new JsonException("Missing campus title");return;}
        void Need(bool ok){if(!ok)throw new JsonException("Invalid campus construction register");}
        Need(register.Titles!=null&&register.NextId>0 && state.Campus.Floors.Where(f=>f.TitleId!=0).All(f=>register.Titles.Any(t=>t?.Id==f.TitleId && !t.Sold)));var ids=new HashSet<int>();
        Need(register.MarketBasis != null && register.MarketBasis.All(row => row != null && row.Close >= 0 &&
            (long)row.Close <= (long)month + 1 && row.Kind is ("land" or "lease") && EconomicRegionCatalog.LegacyId(row.Region) != null));
        Need(register.MarketBasis.Select(row => (row.Close, row.Region, row.Kind)).Distinct().Count() == register.MarketBasis.Count);
        Need(register.Titles.Count(s=>s?.StarterGarage==true)<=1);
        foreach(var site in register.Titles) {
            Need(site!=null&&site.Id>0&&site.Id<register.NextId&&ids.Add(site.Id)&&EconomicRegionCatalog.LegacyId(site.Region)!=null&&BuildRules.Sites.ContainsKey(site.Location));
            Need(CampusOwnerToken(site.Division));
            Need(site.LastClose>=0&&site.LastClose<=month&&site.Start>=0&&site.Start<=month&&site.Work>=0&&site.Work<=(site.Job?.Duration??BuildRules.StageMonths.Sum())&&Enum.IsDefined((CampusTier)site.Tier)&&site.Management!=null);
            Need(site.Management.ComputerMonthlyBudget is not double budget || double.IsFinite(budget) && budget >= 0);
            Need(double.IsFinite(site.Land)&&(site.StarterGarage || site.Facts.HostLease!=null ? site.Land==0 : site.Land>0)&&double.IsFinite(site.Lien)&&site.Lien>=0&&double.IsFinite(site.LienRate)&&site.LienRate>=0&&!(site.Sold && (site.Let||site.Lien>0)));
            try {
                site.Boundary=CampusBoundary.Ring(site.Boundary);
                if(site.StarterGarage) {
                    Need(site.Division=="Studio" && !site.Sold && !site.Let && site.Lien==0 && site.Rentals.Count==0 &&
                        site.LetLevels.Count==0 && site.SoldLevels.Count==0 && site.FloodClosure==null && CampusBoundary.Area(site.Boundary)==CR.StarterWidth*CR.StarterDepth);
                    CheckStarterGaragePlan(site,site.Layout);
                }
                Need(site.Sold || !register.Titles.TakeWhile(s=>s!=site).Any(s=>!s.Sold&&s.Region==site.Region&&CampusBoundary.Overlap(site.Boundary,s.Boundary)));
                // Historical unlocks were checked on purchase. A later loss of a tall peer cannot invalidate a saved lift.
                var facts=CampusConstructionProjection.Compile(site.Layout,site.Boundary,BuildRules,CR,_=>true,out _,site.Layout);
                Need(SameFacts(facts,site.Facts));
                Need(double.IsFinite(site.AssessedLandTax) && site.AssessedLandTax>=0 && double.IsFinite(site.HostLeaseRent) && site.HostLeaseRent>=0 && site.HostLeaseEnds>=0);
                Need(site.SoldLevels.All(id=>facts.Floors.Any(f=>f.Id==id)) && double.IsFinite(site.SoldLandShare) && site.SoldLandShare is >=0 and <=1 &&
                    site.LienStarts>=0 && site.LienStarts<=month && site.LienMatures>=0 && double.IsFinite(site.LienInstallment) && site.LienInstallment>=0);
                Need(site.Rentals.Select(r=>(r.Level,r.Room)).Distinct().Count()==site.Rentals.Count && site.Rentals.All(r=>r.Years is >=1 and <=5 &&
                    r.Starts>=0 && (r.Ends==0 || r.Ends>r.Starts && r.Starts<=month) && double.IsFinite(r.Rent) && r.Rent>0 && double.IsFinite(r.Area) && r.Area>0 &&
                    (r.Level==0 ? r.Room==0 && (facts.Floors.Length==0 || r.Active) : facts.Floors.Any(f=>f.Id==r.Level) &&
                        (r.Room==0 || facts.Rooms.Any(room=>room.Id==r.Room && room.Level==r.Level)))));
                Need(site.LetLevels.All(level=>facts.Floors.Any(f=>f.Id==level)) && !(site.Let && site.LetLevels.Count>0) &&
                    (!site.Sold || !site.Let && site.LetLevels.Count==0 && site.Rentals.Count==0));
                MigrateLegacyConstructionLets(state,site,month);
                bool migrateFireClosure = !site.ImmediateFireClosure && site.Notices.Count > 0;
                bool normalizeLegacy = site.FireCheckedMonth < 0 && site.Notices.Count > 0;
                if (migrateFireClosure) site.ImmediateFireClosure = true;
                if (migrateFireClosure || normalizeLegacy) site.RefreshAccess();
                if (site.Job is {} job) {
                    Need(job.Stages is {Length:3} && job.Stages.All(n=>n>=0) && site.Work>0 && job.Accelerated>=0 && job.Accelerated<=job.Duration/2 &&
                        (job.ManagedFireShare == null || job.ManagedFireShare is >= 0 and <= 1) && double.IsFinite(job.ContractCost) && job.ContractCost>=0 && double.IsFinite(job.RemainingCost) && job.RemainingCost>=0 && double.IsFinite(job.Salvage) && job.Salvage>=0 && job.PreviousAssets!=null &&
                        job.StoredComputers!=null && job.HomeWorkers!=null && job.Rooms!=null && job.Buildings!=null && job.PreviousFacts!=null && job.PreviousLayout!=null);
                    if(site.StarterGarage) CheckStarterGaragePlan(site,job.PreviousLayout);
                    var rollback=CampusConstructionProjection.Compile(job.PreviousLayout,site.Boundary,BuildRules,CR,_=>true,out _,job.PreviousLayout);
                    Need(SameFacts(rollback,job.PreviousFacts));
                    var (buildings,rooms)=CampusConstructionJob.Scope(job.PreviousLayout,site.Layout);
                    Need(job.Buildings.SetEquals(buildings) && job.Rooms.SetEquals(rooms));
                }
                var reached=CampusEgress.Reachable(facts,site.PrivateLevels(),site.SealedRooms());
                Need(site.BlockedRooms.SetEquals(facts.Rooms.Where(r=>r.Staffed&&!reached.Contains(r.Id)).Select(r=>r.Id)));
                var mirrors=state.Campus.Floors.Where(f=>f.TitleId==site.Id).ToArray();
                Need(mirrors.Length==(site.Sold||site.StarterGarage?0:facts.Floors.Length) && mirrors.Select(f=>f.PlanLevel).Distinct().Count()==mirrors.Length);
                foreach(var floor in mirrors){var l=facts.Floors.FirstOrDefault(l=>l.Id==floor.PlanLevel);Need(l!=null&&floor.Region==site.Region&&floor.Division==site.Division&&floor.Rooms.Count==0&&floor.Subtenant==(facts.HostLease!=null) && floor.Transferred==site.SoldLevels.Contains(l.Id));
                    bool qualified=facts.Rooms.Any(r=>r.Level==l.Id&&r.Use is ("Office" or "Lab")&&r.Capacity>0&&site.Usable(r));
                    if (migrateFireClosure && !qualified) floor.QualifiedSince = null;
                    if ((migrateFireClosure || normalizeLegacy) && qualified && !floor.QualifiedSince.HasValue)
                        floor.QualifiedSince = month;
                    Need(floor.QualifiedSince.HasValue==qualified && !(floor.QualifiedSince>month));}

                foreach(var (k,a) in site.Assets) {int i=k.LastIndexOf('@');Need(i>0&&int.TryParse(k[(i+1)..],out int date)&&date==a.Month&&date>=0&&date<=month&&(a.Commissioned==null?site.Work>0:a.Commissioned>=date&&a.Commissioned<=month)&&a.Quantity>0&&double.IsFinite(a.Quantity)&&a.Cost>=0&&double.IsFinite(a.Cost)&&facts.Parts.Any(p=>p.Key==k[..i]&&p.Spec==a.Spec&&Life(CR,p.Life)==a.Life));}
                foreach(var p in facts.Parts.Where(p=>p.BasePrice>0))Need(Math.Abs(site.Assets.Where(a=>a.Key.StartsWith(Batch(p.Key),StringComparison.Ordinal)).Sum(a=>a.Value.Quantity)-p.Quantity)<.00001);
                Need(site.Notices.Select(n=>n.Space).Distinct().Count()==site.Notices.Count && site.Notices.All(n=>facts.Rooms.Any(r=>r.Id==n.Space)&&n.Issued>=0&&n.Issued<=month&&n.Due>=n.Issued&&double.IsFinite(n.Fine)&&n.Fine>=0));
                Need(site.Accelerations.All(a=>a.Month>=0&&a.Month<=month&&a.RemainingBefore>0&&a.Paid>=0&&double.IsFinite(a.Paid)));
                Need(site.Losses.All(l=>l.Site==site.Id&&l.Month>=0&&l.Month<=month&&l.Amount>=0&&double.IsFinite(l.Amount)));
            } catch(Exception e) when(e is CampusPlanError or NullReferenceException or ArgumentException or KeyNotFoundException or OverflowException) {throw new JsonException("Invalid campus site "+site.Id,e);}
        }
    }
}
