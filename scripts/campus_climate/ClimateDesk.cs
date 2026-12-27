using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private static string H(string key) => Loc.Tr("climate." + key);
    private static string HF(string key, params object[] args) => Loc.TrF("climate." + key, args);
    private static string ClimateRoomName(ClimateSpace s) => s.Id < 0 ? HF("built_room",-s.Seat.Floor,s.Storey,s.Seat.Ordinal) : s.Id == 1 ? H("garage") : HF("room", s.Seat.Floor, s.Seat.Ordinal + 1, CampusFacilityCatalog.RoomName(s.Facility, s.Use));
    private static bool DistrictSite(string site) => site is "urban" or "town";
    private string ClimateRejection(ClimateSpace room, ThermalEquipment eq, bool managed = false, bool checkFunds = true)
    {
        if (room == null || !room.Operating || _closingMonth && !managed || ModDecisionReadOnly) return "unavailable";
        if (!WorldTechnology.IsAvailable(eq.Tech)) return "locked";
        if (eq.Energy == "district" && !DistrictSite(ClimateShell(room).Site)) return "site";
        if (eq.Id == "precision" && room.Use != CampusUse.Lab && room.Facility != "server") return "lab_only";
        if (checkFunds && GovernanceCash < eq.Install + eq.Purchase) return "funds";
        return null;
    }
    private ClimateAsset ActiveClimateAsset(ClimateSpace room, string scope, string group) => HeatBook.Assets.Find(a => a.Retired == null &&
        a.Building == room.Building && a.Room == (scope == "building" ? 0 : room.Id) && ThermalData.Equipment[a.Item].Group == group);
    private bool ChangeClimateEquipment(int roomId, string scope, string group, string id, int expectedAsset, bool managed = false)
    {
        if (!HasIndustryCampaign || _closingMonth && !managed || ModDecisionReadOnly) return false;
        var room = ClimateSpaces().Find(s => s.Id == roomId);
        if (room == null || !room.Operating) return false;
        var old = ActiveClimateAsset(room, scope, group);
        if ((old?.Id ?? 0) != expectedAsset || old?.Item == id) return false;
        if (id != null)
        {
            if (!ThermalData.Equipment.TryGetValue(id, out var eq) || eq.Scope != scope || eq.Group != group || ClimateRejection(room, eq, managed) != null) return false;
            float before = _res.Money;
            if (!PayCampus(eq.Purchase + eq.Install)) return false;
            if (room.Id > 1) ClimateSpaces(true);
            RecordClimateInstallation(room, eq, (double)before - _res.Money);
        }
        if (old != null) old.Retired = GameMonth + 1;
        CampusChanged();
        return true;
    }
    private void RecordClimateInstallation(ClimateSpace room, ThermalEquipment equipment, double paid) =>
        HeatBook.Assets.Add(new(HeatBook.NextAsset++, room.Building, equipment.Scope == "building" ? 0 : room.Id,
            equipment.Id, GameMonth, paid, equipment.Life));

    private void OpenClimateDesk(int initialFloor = 1)
    {
        if (!HasIndustryCampaign) return;
        var body = CampusWindowBody(H("title"), "CampusClimate");
        var roomPicker = new OptionButton { FitToLongestItem = false };
        StyleBusinessPicker(roomPicker); body.AddChild(roomPicker);
        var sheet = WorkspaceUi.Stack(8); body.AddChild(sheet);
        int selected = 0;
        List<ClimateSpace> rooms = new();
        string feedback = null;
        (int day, int month, int assets, int lang, int tech, int rooms) Stamp() =>
            (_settledBusinessDays,GameMonth,HeatBook.NextAsset,Loc.CurrentLang,WorldTechnology.ToSave().Evidence.Count, Estate.Floors.Sum(f => f.Rooms.Count));
        var stamp = Stamp();
        OptionButton editing = null;
        void Draw()
        {
            stamp = Stamp();
            rooms = ClimateSpaces().Where(s => s.Operating).ToList();
            if (!rooms.Any(s => s.Id == selected)) selected = (rooms.Find(s => s.Seat.Floor == initialFloor) ?? rooms.FirstOrDefault())?.Id ?? 0;
            roomPicker.Clear();
            foreach (var s in rooms) roomPicker.AddItem(CampusRegionName(s.Floor.Region) + " · " + ClimateRoomName(s));
            roomPicker.Select(rooms.FindIndex(s => s.Id == selected));
            WorkspaceUi.Clear(sheet);
            var room = rooms.Find(s => s.Id == selected);
            if (room == null) { sheet.AddChild(WorkspaceUi.Text(H("no_rooms"),14,DeskMuted)); return; }
            var region = room.Floor.Region;
            var now = Weather(region,GameMonth);
            int date = Math.Clamp(BusinessDay - _calendar.Start(GameMonth), 1, _calendar.MonthLength(GameMonth));
            var next = Weather(region,GameMonth + 1);
            var reading = HeatBook.Rooms.GetValueOrDefault(room.Id);
            sheet.AddChild(WorkspaceUi.Text(HF("weather", CampusRegionName(region), now.At(date), H("weather." + (date >= now.From && date <= now.Through ? now.Event : "normal"))),18,DeskInk));
            sheet.AddChild(new ClimateCurve(ThermalData.Regions[region].Monthly,GameMonth % 12));
            foreach (var w in new[]{now,next})
            {
                if (w.Event == "normal" || w.Period == GameMonth && w.Through < date) continue;
                sheet.AddChild(WorkspaceUi.Text(HF("forecast",H("weather." + w.Event),FormatStudioDate(w.Period,w.From-1),FormatStudioDate(w.Period,w.Through-1),w.Normal + w.Delta),14,DeskInk));
            }
            var shell = ClimateShell(room);
            sheet.AddChild(WorkspaceUi.Text(HF("envelope", H("site." + shell.Site), room.Area, shell.Wall,shell.Window,shell.Roof,shell.Insulation),13,DeskMuted));
            sheet.AddChild(WorkspaceUi.Text(reading == null ? H("unsampled") : HF("reading",reading.Air,reading.Felt,reading.People,reading.Stress*HeatRules.OutputLoss,reading.SickStarts),15,DeskInk));
            if (reading?.NightAir is double nightAir) sheet.AddChild(WorkspaceUi.Text(HF("night_air", nightAir), 13, DeskMuted));
            if (HeatBook.Last.Rooms.TryGetValue(room.Id,out var prior) && prior.Days>0)
                sheet.AddChild(WorkspaceUi.Text(HF("room_month",prior.AirSum/prior.Days,prior.HeatKwh,prior.ColdKwh,prior.StaffStressDays,prior.SickStarts),14,DeskMuted));
            if (feedback != null) sheet.AddChild(WorkspaceUi.Text(H(feedback),14,DeskInk));
            var building = rooms.Where(s => s.Building == room.Building).ToArray();
            AddClimateBatchDesk(sheet, room, rooms, Draw);
            var refreshQuotes = new List<Action>();
            void RefreshQuotes() => refreshQuotes.ForEach(refresh => refresh());
            var updateEnergy = AddClimateTargets(sheet, room, building, RefreshQuotes);
            AddClimateSchedules(sheet, room, () => { updateEnergy(); RefreshQuotes(); });
            foreach (var (scope,group) in new[]{("building","heat"),("building","cool"),("room","heat"),("room","cool"),("room","emitter"),("room","vent"),("room","damper")})
            {
                var old = ActiveClimateAsset(room,scope,group);
                var original = room.Id>1 ? room.Floor.Rooms[room.Seat.Ordinal] : null;
                var opts = ThermalData.Equipment.Values.Where(eq => eq.Scope == scope && eq.Group == group).ToArray();
                var card = StudioSurfaces.Section(sheet, StudioSurfaces.Ivory, 8);
                card.AddChild(WorkspaceUi.Text(H(scope + "." + group) + " · " + (old == null ? H("none") : H("item." + old.Item)),15,DeskInk));
                var row = WorkspaceUi.Actions(); card.AddChild(row);
                if (old != null)
                {
                    var stopped = new CheckButton { Text = H("stop_device"), ButtonPressed = old.Stopped };
                    card.AddChild(stopped);
                    stopped.Toggled += isStopped => {
                        if (ModDecisionReadOnly || _closingMonth || ActiveClimateAsset(room, scope, group)?.Id != old.Id) return;
                        old.Stopped = isStopped;
                        CampusChanged();
                        updateEnergy();
                        RefreshQuotes();
                    };
                }
                var pick = new OptionButton { FitToLongestItem = false }; StyleBusinessPicker(pick); row.AddChild(pick);
                pick.AddItem(H("none"));
                foreach (var eq in opts) pick.AddItem(H("item." + eq.Id));
                pick.Select(old == null ? 0 : 1 + Array.FindIndex(opts, e => e.Id == old.Item));
                var quote = WorkspaceUi.Text("",13,DeskMuted); card.AddChild(quote);
                var details = WorkspaceUi.Text("",13,DeskMuted); details.Hide(); card.AddChild(details);
                var expand = WorkspaceUi.ActionButton(Loc.Tr("development.post.expand"), () => {
                    details.Visible = !details.Visible;
                }); row.AddChild(expand);
                var apply = WorkspaceUi.ActionButton(H("apply"), () => {
                    string choice = pick.Selected == 0 ? null : opts[pick.Selected-1].Id;
                    bool same = original == null || room.Floor.Rooms.Contains(original) && ClimateSpaces().Any(s=>s.Id==room.Id && s.Floor==room.Floor && ReferenceEquals(s.Floor.Rooms[s.Seat.Ordinal],original));
                    feedback = same && ChangeClimateEquipment(room.Id, scope, group, choice, old?.Id ?? 0) ? "saved" : "changed";
                    Draw();
                }); row.AddChild(apply);
                void Quote()
                {
                    var eq = pick.Selected <= 0 ? null : opts[pick.Selected-1];
                    string blocked = eq == null ? null : ClimateRejection(room,eq);
                    apply.Disabled = old?.Item == eq?.Id || blocked != null;
                    var estimate = EstimateClimateChoice(room, building, scope, group, eq);
                    quote.Text = HF("estimate", estimate.Monthly, H(estimate.Comfortable ? "comfortable" : "uncomfortable"));
                    expand.Visible = eq != null;
                    details.Text = eq == null ? "" : HF("quote",eq.Purchase,eq.Install,eq.Maintenance,eq.Kw,H("energy." + eq.Energy),eq.Efficiency,eq.UnitRate);
                    if (eq == null) details.Hide();
                    if (blocked != null) quote.Text += " · " + H(blocked);
                }
                pick.GetPopup().AboutToPopup += () => editing = pick;
                if (scope == "room")
                    card.AddChild(WorkspaceUi.ActionButton(H("apply_similar"), () => {
                        if (pick.Selected <= 0) return;
                        var selectedEquipment = opts[pick.Selected - 1];
                        var plan = PlanClimateBatch(rooms.Where(s => SameClimateFloor(room, s) && s.Use == room.Use && s.Facility == room.Facility),
                            _ => new[] { selectedEquipment });
                        ShowClimateBatchConfirmation(plan, rooms, Draw);
                    }));
                pick.ItemSelected += _ => Quote(); refreshQuotes.Add(Quote); Quote();
            }
            AddClimateFinancials(sheet, region, ClimateCampus(room));
        }
        roomPicker.ItemSelected += index => { selected = rooms[(int)index].Id; feedback = null; Draw(); };
        Draw(); WatchCampusWindow(body, () => !roomPicker.GetPopup().Visible && (!Alive(editing) || !editing.GetPopup().Visible) && Stamp() != stamp, Draw);
    }
    private void AddClimateFinancials(VBoxContainer parent, string region = null, int? campus = null)
    {
        if (!HasIndustryCampaign) return;
        var bill = HeatBook.Last;
        if (bill.Service < 0) return;
        parent.AddChild(WorkspaceUi.Text(HF("bill", FormatStudioDate(bill.Service,0)),16,DeskInk));
        if (region == null) parent.AddChild(WorkspaceUi.Text(ClimateMonthLossSummary(bill), 14, DeskInk));
        foreach (var (id, invoice) in bill.Campuses.OrderBy(kv => kv.Key))
            if (!campus.HasValue || campus.Value == id)
                ShowInvoice(HF("invoice_campus", CampusRegionName(invoice.Region), Math.Abs(id)), invoice.Usage);
        foreach (var (area, legacy) in bill.Regions.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            if (region == null || region == area) ShowInvoice(CampusRegionName(area), legacy);

        void ShowInvoice(string location, ClimateUsage b) => parent.AddChild(WorkspaceUi.Text(
            HF("invoice", location, b.Heating, b.Cooling, b.Electricity, b.Kwh, b.FuelCost, b.Maintenance, Math.Max(0, b.Unpaid)), 14, DeskInk));
    }
}
internal partial class ClimateCurve : Control
{
    private readonly double[] _curve;
    private readonly int _month;
    public ClimateCurve() : this(new double[12],0) {}
    public ClimateCurve(double[] curve,int month) { _curve=curve; _month=month; CustomMinimumSize=new(220,64); MouseFilter=MouseFilterEnum.Ignore; }
    public override void _Draw()
    {
        var font = ThemeDB.FallbackFont;
        double lo = _curve.Min(), range = Math.Max(1,_curve.Max()-lo);
        Vector2 Point(int i) => new(14 + (Size.X-28)*i/11,40 - 28*(float)((_curve[i]-lo)/range));
        for (int i=0;i<_curve.Length;i++)
        {
            var pt=Point(i);
            if (i>0) DrawLine(Point(i-1),pt,new Color("518078"),2,true);
            DrawCircle(pt,i==_month?4:2,new Color(i==_month?"aa542f":"456456"));
            DrawString(font,new Vector2(pt.X-6,60),(i+1).ToString(),HorizontalAlignment.Left,-1,11,new Color("51685e"));
        }
    }
}
