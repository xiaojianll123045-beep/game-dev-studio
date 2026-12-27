using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Godot;

public partial class GameManager
{
    private sealed record AutomationBuildOrder(CampusBuildPlan Plan, string Action, int Count, double Quote, int[] Rooms);
    private enum AutomationBuildBlock { None, NoSpace, Rules, Budget }

    internal IReadOnlyList<AutomationSiteInfo> AutomationSites()
    {
        var surveyed = HasIndustryCampaign ? Estate.Sites().Where(s => !s.StarterGarage && !s.Let && !s.Sold).ToDictionary(s => -s.Id) : new();
        return WorkplaceSiteIds().Where(id => id > 0 || surveyed.ContainsKey(id)).Union(surveyed.Keys).OrderBy(id => id).Select(id =>
        {
            var title = surveyed.GetValueOrDefault(id);
            var name = Loc.TrF(title != null ? "automation.site.lot" : "automation.site.office", title?.Region ?? WorkRegion(id), Math.Abs(id));
            return new AutomationSiteInfo(id, name, _workSeats.Values.Count(s => s.Campus == id), WorkplaceVacancies(id));
        }).ToArray();
    }

    private AutomationBuildSettings ReadAutomationBuildSettings(int id) => Automation.Sites.GetValueOrDefault(id) ?? Automation.DefaultSite;

    private int AutomationDeskTarget(AutomationSiteInfo site, AutomationBuildSettings rule, IReadOnlyList<AutomationSiteInfo> sites)
    {
        if (!rule.FollowStaff) return Math.Max(0, rule.TargetDesks);
        int onSite = CampusStaffAt(site.Id);
        if (!Automation.RecruitEnabled) return onSite;
        int anchor = sites.FirstOrDefault(s => s.Id == _workSites.Keys.FirstOrDefault(id => id > 0 && WorkRegion(id) == HomeRegion))?.Id
            ?? sites.OrderByDescending(s => s.Desks).First().Id;
        if (site.Id != anchor) return onSite;
        long total = (long)Math.Max(0, Automation.Recruitment.TargetEmployees) + _empMgr.Employees.Count(e => e.IsFounder);
        long extra = Math.Max(0, total - _empMgr.Employees.Count);
        return (int)Math.Min(int.MaxValue, onSite + extra);
    }

    private double AutomationBuildCash()
    {
        // 数值稿 §7.4: three months of payroll, rent and upkeep, plus unpaid building commitments.
        if (!HasIndustryCampaign) return Math.Max(0, _res.Money - 3d * (_empMgr.Employees.Sum(B11RegularEmployeeCost) + _roomMgr.TotalMonthlyRent));
        double legacyRent = Estate.Floors.Where(f => f.TitleId == 0).Sum(f => f.MonthlyRent(CR, GameMonth));
        double leases = Estate.Sites().Where(s => s.Layout.HostLease != null).Sum(s => s.HostLeaseRent);
        double upkeep = WorkplaceSiteIds().Sum(id => WorkplaceSiteStats(id).Upkeep);
        double computerRent = _computers == null ? 0 : Computers.Seats.Values.Sum(s => s.Active?.Rent ?? 0);
        double payroll = _empMgr.Employees.Sum(B11RegularEmployeeCost) + Empire.Divisions.Sum(d =>
        {
            double wage = EmpireState.RegionalPayroll(1, WorkplaceWageIndex(d), d.Principal, _devMgr.IsListed ? Empire.Sbc : 0, Empire.Scar);
            return B11Staffing.B11RegionalEmployerPayroll(d.Staff, wage, insured => F19SocialInsurance(insured, d.Hub, GameMonth));
        });
        double committed = Estate.Sites().Sum(s => s.Job?.RemainingCost ?? 0);
        return Math.Max(0, Math.Min(_res.Money, GovernanceCash) - committed - 3 * (payroll + _roomMgr.TotalMonthlyRent + legacyRent + leases + upkeep + computerRent));
    }

    private static string AutomationSiteKey(int id) => id.ToString(CultureInfo.InvariantCulture);
    private void ClearAutomationBuildInbox()
    {
        foreach (int id in Automation.SiteHistory.Keys)
        {
            string key = AutomationSiteKey(id);
            foreach (var kind in new[] { InboxEventKind.AutomationWorkstationsBlocked, InboxEventKind.AutomationLandNeeded, InboxEventKind.AutomationBuildRejected })
                ResolveInboxItem(kind, key);
        }
        foreach (var state in Automation.SiteHistory.Values) state.BudgetBlocks = state.Rejections = state.Vacancies = 0;
    }

    private static bool AutomationMayExpand(AutomationBuildSettings rule, int shortage, int vacancies, int employees) =>
        rule.Expansion switch
        {
            AutomationExpansion.Vacancies => vacancies >= 2,
            AutomationExpansion.Shortage => shortage >= Math.Max(5, employees * .05d),
            _ => false
        };

    private static string AutomationRoomFingerprint(CampusBuildPlan plan, CampusSpacePlan room) => JsonSerializer.Serialize(new
    {
        Room = room,
        Level = plan.Levels.Find(l => l.Id == room.Level),
        Equipment = plan.Terminals.Where(t => t.Space == room.Id).OrderBy(t => t.Kind, StringComparer.Ordinal).ThenBy(t => t.Tier),
        Access = plan.Openings.Where(o => o.From == room.Id || o.To == room.Id).OrderBy(o => o.Id)
    });

    private static CampusSpacePlan AutomationFinish(CampusSpacePlan room, AutomationQuality quality) => quality switch
    {
        AutomationQuality.High => room with { Surface = "carpet", Ceiling = "acoustic" },
        AutomationQuality.Standard => room with { Surface = "tile" },
        _ => room
    };

    private static IEnumerable<CampusPoint[]> AutomationRoomBoxes(CampusPoint[] boundary, double minimum, IEnumerable<CampusPoint[]> occupied)
    {
        var filled = occupied.ToArray();
        double left = boundary.Min(p => p.X), right = boundary.Max(p => p.X);
        double top = boundary.Min(p => p.Z), bottom = boundary.Max(p => p.Z);
        double size = Math.Max(2, Math.Ceiling(Math.Sqrt(minimum)));
        if (right - left < size || bottom - top < size) yield break;
        // Try room edges and parcel edges, plus a bounded grid for non-rectangular outlines.
        IEnumerable<double> Coordinates(double a, double b, Func<CampusPoint, double> axis) =>
            boundary.Concat(filled.SelectMany(p => p)).SelectMany(p => new[] { axis(p), axis(p) - size })
                .Concat(Enumerable.Range(0, 17).Select(i => a + (b - a - size) * i / 16))
                .Where(x => x >= a && x + size <= b).Distinct().Order();
        var zs = Coordinates(top, bottom, p => p.Z).ToArray();
        foreach (double x in Coordinates(left, right, p => p.X))
        foreach (double z in zs)
        {
            var box = CampusBoundary.Box(x, z, size, size);
            if (CampusBoundary.Covers(boundary, box) && !filled.Any(p => CampusBoundary.Overlap(p, box))) yield return box;
        }
    }

    private static bool AutomationCanEdit(CampusTitle title) => title != null && !title.Sold && !title.Let && !title.StarterGarage &&
        title.FloodClosure == null && title.Division != CampusEstate.Vacant && !title.Rentals.Any(r => r.Active && r.Level == 0);

    private IEnumerable<AutomationBuildOrder> AutomationBuildPlans(CampusTitle title, AutomationBuildSettings rule, int shortage,
        int target, bool mayExpand, Action<AutomationBuildBlock> blocked, Func<double> budget, bool preview,
        bool? productionOrders = null)
    {
        var previous = title.Layout;
        AutomationBuildOrder Quote(CampusBuildPlan draft, string action, int count, params int[] ids)
        {
            double quote;
            try
            {
                if (StudioConstructionBlocked(title, draft)) { blocked(AutomationBuildBlock.NoSpace); return null; }
                quote = SubmitConstructionCore(title, previous, draft, true, null, null, out double salvage, out _);
                if (salvage > 0) { blocked(AutomationBuildBlock.Rules); return null; }
            }
            catch (CampusPlanError) { blocked(AutomationBuildBlock.Rules); return null; }
            if (!preview && quote > budget()) { blocked(AutomationBuildBlock.Budget); return null; }
            return new(draft, action, count, quote, ids);
        }

        CampusSpacePlan AddRoom(CampusBuildPlan plan, CampusLevelPlan level, CampusPoint[] box, string kind, int wanted)
        {
            int units = Math.Min(wanted, BuildRules.Rooms[kind].Limit);
            if (kind == "open_studio") units = Math.Min(units, (int)(CampusBoundary.Area(box) / CR.SeatArea));
            if (units < 1) return null;
            var room = FillConstructionRoom(plan, level, box, kind, units);
            room = plan.Spaces[^1] = AutomationFinish(room, rule.Quality);
            if (kind == "server")
                foreach (string power in new[] { "ups", "generator" }) AddTerminal(plan, room.Id, power);
            if (BuildRules.Rooms[kind].Staffed)
                MakeSafe(plan, room.Id, BuildRules.Requirements(IndustryYear, title.Location), replaceDoor: true);
            return room;
        }

        AutomationBuildOrder Fill(string kind, int wanted, string action)
        {
            foreach (var level in previous.Levels.Where(l => !title.PrivateLevels().Contains(l.Id)).OrderBy(l => l.Storey).ThenBy(l => l.Id))
            {
                var near = previous.Spaces.Where(r => r.Level == level.Id).Select(r => r.Outline).ToArray();
                double size = BuildRules.Rooms[kind].Minimum;
                if (kind == "open_studio") size = Math.Max(size, CR.SeatArea * Math.Min(wanted, BuildRules.Rooms[kind].Limit));
                var boxes = AutomationRoomBoxes(level.Outline, size, near.Concat(level.Voids));
                if (kind == "open_studio" && wanted > 1)
                    boxes = boxes.Concat(AutomationRoomBoxes(level.Outline, Math.Max(BuildRules.Rooms[kind].Minimum, CR.SeatArea), near.Concat(level.Voids)));
                foreach (var box in boxes.Take(96))
                {
                    var draft = previous.Copy();
                    var room = AddRoom(draft, level, box, kind, wanted);
                    if (room == null) continue;
                    if (!draft.Openings.Any(o => o.From == room.Id && (o.To == 0 || !title.PrivateRoom(title.Facts.Rooms.First(r => r.Id == o.To))))) continue;
                    var order = Quote(draft, action, action == "desks" ? room.Units : 1, room.Id);
                    if (order != null) return order;
                }
            }
            return null;
        }

        if (productionOrders != false)
        {
            if (shortage > 0 && Fill("open_studio", shortage, "desks") is { } desks) yield return desks;

            var ratios = rule.Facilities ?? AutomationFacilityRatios.For(AutomationTemplate.Standard);
            foreach (var (kind, ratio) in new[] { ("small_meeting", ratios.Meeting), ("lounge", ratios.Break), ("server", ratios.Server), ("scope_lab", ratios.Lab) })
            {
                if (!double.IsFinite(ratio) || ratio <= 0 || !BuildRules.Rooms.TryGetValue(kind, out var type)) continue;
                var tech = CampusFacilityAccess.RequiredTechnology(kind);
                if (tech != null && !WorldTechnology.IsAvailable(tech)) continue;
                int rooms = title.Facts.Rooms.Count(r => !title.PrivateRoom(r) && r.Kind == kind);
                if (rooms >= Math.Ceiling(target * ratio)) continue;
                if (Fill(kind, type.Limit, "facility") is { } facility) yield return facility;
            }
        }
        if (productionOrders == true) yield break;

        // A room is eligible only while its exact plan, access, equipment and shell equal the commissioned snapshot.
        foreach (var owned in Automation.Rooms.Where(r => r.Site == title.Id && (int)r.Quality < (int)rule.Quality).OrderBy(r => r.Room))
        {
            var room = previous.Spaces.Find(r => r.Id == owned.Room);
            var existing = title.Facts.Rooms.FirstOrDefault(r => r.Id == owned.Room);
            if (room == null || existing == null || title.PrivateRoom(existing) || AutomationRoomFingerprint(previous, room) != owned.Fingerprint) continue;
            var draft = previous.Copy();
            var upgraded = AutomationFinish(room, rule.Quality);
            if (upgraded == room) continue;
            draft.Spaces[draft.Spaces.IndexOf(room)] = upgraded;
            if (Quote(draft, "upgrade", 1, room.Id) is { } upgrade) yield return upgrade;
        }

        if (shortage <= 0 || !mayExpand || previous.HostLease != null) yield break;
        foreach (int building in previous.Levels.Select(l => l.Building).Distinct().Order())
        {
            if (previous.Levels.Any(l => l.Building == building && title.PrivateLevels().Contains(l.Id))) continue;
            CampusBuildPlan draft;
            try { draft = ExtendManagedBuildingAt(title, previous, building); }
            catch (CampusPlanError) { blocked(AutomationBuildBlock.Rules); continue; }
            var newRooms = draft.Spaces.Where(r => r.Id >= previous.NextSpace).ToArray();
            foreach (var room in newRooms)
            {
                if (room.Kind == "open_studio")
                    draft.Spaces[draft.Spaces.IndexOf(room)] = AutomationFinish(room with { Units = Math.Min(room.Units, shortage) }, rule.Quality);
                if (BuildRules.Rooms[room.Kind].Staffed)
                    MakeSafe(draft, room.Id, BuildRules.Requirements(IndustryYear, title.Location));
            }
            if (Quote(draft, "expand", Math.Min(shortage, newRooms.Where(r => r.Kind == "open_studio").Sum(r => r.Units)), newRooms.Select(r => r.Id).ToArray()) is { } expansion)
                yield return expansion;
        }

        int nextBuilding = checked(previous.Levels.Select(l => l.Building).DefaultIfEmpty().Max() + 1);
        int newSeats = Math.Min(shortage, BuildRules.Rooms["open_studio"].Limit);
        // Existing title only. The ordinary validator handles zoning, height, boundaries and egress.
        foreach (var box in AutomationRoomBoxes(title.Boundary, Math.Max(BuildRules.Rooms["open_studio"].Minimum, newSeats * CR.SeatArea),
            previous.Levels.Where(f => f.Storey == 0).Select(f => f.Outline)).Take(96))
        {
            var draft = previous.Copy();
            var level = new CampusLevelPlan(draft.NextLevel, nextBuilding, 0, 3, box);
            draft.Levels.Add(level);
            var room = AddRoom(draft, level, box, "open_studio", newSeats);
            if (room != null && Quote(draft, "expand", room.Units, room.Id) is { } building) yield return building;
        }
        blocked(AutomationBuildBlock.NoSpace);
    }

    internal AutomationPreview AutomationBuildPreview()
    {
        var sites = AutomationSites();
        int count = 0;
        double cost = 0;
        foreach (var site in sites)
        {
            var rule = ReadAutomationBuildSettings(site.Id);
            int target = AutomationDeskTarget(site, rule, sites), missing = Math.Max(0, target - site.Desks);
            var title = HasIndustryCampaign && site.Id < 0 ? Estate.Sites().FirstOrDefault(s => s.Id == -site.Id) : null;
            if (AutomationCanEdit(title) && title.Work == 0)
            {
                int vacancies = Automation.SiteHistory.GetValueOrDefault(site.Id)?.Vacancies ?? 0;
                if (site.Desks == 0 || site.FreeDesks < site.Desks * .10) vacancies++;
                var order = AutomationBuildPlans(title, rule, missing, target, AutomationMayExpand(rule, missing, vacancies, _empMgr.Employees.Count), _ => { }, () => 0, true).FirstOrDefault();
                if (order != null) { count++; cost += order.Quote; }
            }
            else if (site.Id == 1 && missing > 0 && OfficeFurniture.Find(OfficeFurniture.WorkstationId) is { } item)
            {
                int n = Math.Min(missing, _roomMgr.AutomationDeskCells().Count());
                count += n; cost += n * (double)item.Price;
            }
        }
        return new(count, cost);
    }

    internal bool OwnsAutomationComputerPolicy => Automation.BuildEnabled && Automation.OwnsComputerPolicy;

    private void AutomationEquipNewDesks(AutomationSiteInfo site, AutomationBuildSettings rule, AutomationSiteHistory history)
    {
        if (_computers == null || !Computers.Policy.Enabled) return;
        var policy = Computers.Policy;
        // Relative performance is a same-era index. Follow a stricter user override.
        double minimum = OwnsAutomationComputerPolicy ? Math.Max(policy.MinimumPerformance, rule.Quality switch
            { AutomationQuality.High => 1.2, AutomationQuality.Standard => 1.0, _ => 0 }) : policy.MinimumPerformance;
        foreach (var (key, loc) in _workSeats.Where(p => p.Value.Campus == site.Id).OrderBy(p => p.Key.Room).ThenBy(p => p.Key.Number))
        {
            string socketId = WorkplaceSocket(key);
            if (socketId == null) continue;
            var socket = Computers.Seats.GetValueOrDefault(socketId);
            // No replacement: the existing order path would sell or retire the replaced device.
            if (socket?.Active != null || socket?.Next != null || socket?.SwitchMonth != null) continue;
            double remain = Math.Min(AutomationBuildCash(), AutomationState.Limit(rule.Budget) - history.Committed);
            if (remain <= 0) break;
            string role = SeatRole(socketId);
            var order = BestComputerOrder([socketId], role, Math.Min(policy.Ceiling, remain), policy.RoleModels.GetValueOrDefault(role), policy,
                offer => offer.Source != "lease" && PC.RelativePerformance(offer.Build, offer.Quote.Performance) >= minimum, cashCeiling: remain);
            if (order == null || !CommitComputers(order, out double charged)) continue;
            history.Committed += charged;
            if (Computers.Seats[socketId].Next is { } asset) Automation.Computers.Add(asset.Id);
            AutomationAction("computer", site.Name, 1, charged);
        }
    }

    internal void RunAutomationConstruction()
    {
        var automation = Automation;
        if (automation.BuildMonth >= GameMonth) return;
        automation.BuildMonth = GameMonth;
        if (!automation.BuildEnabled) return;
        var summary = automation.BeginMonth(GameMonth);
        var sites = AutomationSites();
        foreach (var stale in automation.SiteHistory.Keys.Except(sites.Select(s => s.Id)).ToArray())
        {
            foreach (var kind in new[] { InboxEventKind.AutomationWorkstationsBlocked, InboxEventKind.AutomationLandNeeded, InboxEventKind.AutomationBuildRejected })
                ResolveInboxItem(kind, AutomationSiteKey(stale));
            automation.SiteHistory.Remove(stale);
        }
        var equipment = new List<Action>();
        var finishing = new List<Action>();
        foreach (var site in sites)
        {
            var rule = ReadAutomationBuildSettings(site.Id);
            if (!automation.SiteHistory.TryGetValue(site.Id, out var history)) automation.SiteHistory.Add(site.Id, history = new());
            int target = AutomationDeskTarget(site, rule, sites), missing = Math.Max(0, target - site.Desks);
            history.Vacancies = site.Desks == 0 || site.FreeDesks < site.Desks * .10 ? Math.Min(2, history.Vacancies + 1) : 0;
            bool expand = AutomationMayExpand(rule, missing, history.Vacancies, _empMgr.Employees.Count);
            bool budget = false, rules = false, noSpace = false;
            double Available() => Math.Max(0, Math.Min(AutomationBuildCash(), AutomationState.Limit(rule.Budget) - history.Committed));
            void Block(AutomationBuildBlock cause)
            {
                budget |= cause == AutomationBuildBlock.Budget;
                rules |= cause == AutomationBuildBlock.Rules;
                noSpace |= cause == AutomationBuildBlock.NoSpace;
            }

            var title = HasIndustryCampaign && site.Id < 0 ? Estate.Sites().FirstOrDefault(s => s.Id == -site.Id) : null;
            if (AutomationCanEdit(title) && title.Work != 0)
            {
                // Existing jobs keep their terms and are allowed to finish independently of the switch.
                history.Rejections = 0;
            }
            else if (AutomationCanEdit(title))
            {
                automation.Rooms.RemoveAll(r => r.Site == title.Id &&
                    (title.Layout.Spaces.Find(s => s.Id == r.Room) is not { } current || AutomationRoomFingerprint(title.Layout, current) != r.Fingerprint));
                Commit(AutomationBuildPlans(title, rule, missing, target, expand, Block, Available,
                    false, productionOrders: true).FirstOrDefault());
            }
            else if (site.Id == 1 && missing > 0 && OfficeFurniture.Find(OfficeFurniture.WorkstationId) is { } item)
            {
                foreach (var cell in _roomMgr.AutomationDeskCells().ToArray())
                {
                    if (missing <= 0) break;
                    if (item.Price > Available()) { budget = true; break; }
                    if (!_roomMgr.PlaceFurniture(OfficeFurniture.WorkstationId, cell, 0)) continue;
                    automation.GarageDesks.Add(_roomMgr.SolidFurnitureAt(cell).Seat);
                    history.Committed += item.Price;
                    summary.Construction++; missing--;
                    AutomationAction("desks", site.Name, 1, item.Price);
                }
                noSpace = missing > 0 && !budget;
            }
            else if (missing > 0) noSpace = true;

            void Commit(AutomationBuildOrder order)
            {
                if (order != null)
                {
                    try
                    {
                        if (StudioConstructionBlocked(title, order.Plan)) { noSpace = true; return; }
                        double amount = SubmitConstruction(title, title.Layout, order.Plan);
                        history.Committed += amount;
                        summary.Construction++;
                        foreach (int id in order.Rooms)
                        {
                            automation.Rooms.RemoveAll(r => r.Site == title.Id && r.Room == id);
                            var room = title.Layout.Spaces.First(r => r.Id == id);
                            automation.Rooms.Add(new(title.Id, id, AutomationRoomFingerprint(title.Layout, room), rule.Quality));
                        }
                        AutomationAction(order.Action, site.Name, order.Count, amount);
                        if (order.Action is "desks" or "expand") { missing = Math.Max(0, missing - order.Count); rules = budget = false; }
                        RefreshWorkplaceRoster();
                    }
                    catch (CampusPlanError e) { Block(e.Message == "cash" ? AutomationBuildBlock.Budget : AutomationBuildBlock.Rules); }
                }
            }

            equipment.Add(() => AutomationEquipNewDesks(site, rule, history));
            finishing.Add(() =>
            {
                if (AutomationCanEdit(title) && title.Work == 0)
                    Commit(AutomationBuildPlans(title, rule, missing, target, expand, Block, Available,
                        false, productionOrders: false).FirstOrDefault());
                history.Rejections = rules ? Math.Min(2, history.Rejections + 1) : 0;
                string key = AutomationSiteKey(site.Id);
                bool blockedByBudget = missing > 0 && budget;
                history.BudgetBlocks = blockedByBudget ? Math.Min(2, history.BudgetBlocks + 1) : 0;
                if (blockedByBudget) AutomationAction("budget_blocked", site.Name, missing);
                UpdateAutomationInbox(InboxEventKind.AutomationWorkstationsBlocked, history.BudgetBlocks >= 2, key, site.Name);
                UpdateAutomationInbox(InboxEventKind.AutomationBuildRejected, history.Rejections >= 2, key, site.Name);
                UpdateAutomationInbox(InboxEventKind.AutomationLandNeeded,
                    missing > 0 && expand && noSpace && !budget && !rules && !sites.Any(other => other.Id != site.Id && other.FreeDesks >= missing), key, site.Name);
            });
        }
        foreach (var equip in equipment) equip();
        foreach (var finishSite in finishing) finishSite();
    }
}

public partial class RoomManager
{
    internal IEnumerable<Vector2I> AutomationDeskCells()
    {
        var size = OfficeFurniture.Size(OfficeFurniture.WorkstationId);
        for (int y = 0; y < GridSize.Y; y += size.Y)
        for (int x = 0; x < GridSize.X; x += size.X)
        {
            var cell = new Vector2I(x, y);
            if (!CanPlaceWorkstationAt(cell)) continue;
            var desk = new OfficePlacement(OfficeFurniture.WorkstationId, x, y, 0) { Width = size.X, Height = size.Y };
            if (Fits(desk, []) && !_floorCoverings.Values.Any(p => p.Footprint.Intersects(desk.Footprint))) yield return cell;
        }
    }
}
