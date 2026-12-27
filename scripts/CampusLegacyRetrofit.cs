using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

public sealed record CampusLegacyFixture(string Kind, CampusPoint At);
public sealed record CampusLegacyRetrofit(string Wall = "brick", string Glass = "single", string Window = "casement",
    string Roof = "flat", double InsulationMm = 0, int CorridorStart = 6, int CorridorEnd = 8,
    CampusPoint[] Doors = null, CampusLegacyFixture[] Fixtures = null);

public partial class IndustryCampaignData
{
    [JsonPropertyName("campus_legacy_retrofits")]
    public Dictionary<int, CampusLegacyRetrofit> CampusLegacyRetrofits { get; set; } = new();
}

public partial class GameManager
{
    private CampusLegacyRetrofit LegacyRetrofit(CampusFloor floor) => floor is { TitleId: 0 }
        ? Industry.CampusLegacyRetrofits?.GetValueOrDefault(floor.Id) : null;

    private void AddLegacyRetrofitTools(Container body, CampusFloor floor)
    {
        var state = LegacyRetrofit(floor) ?? new(CorridorStart: CR.RoomDepth, CorridorEnd: CR.FloorDepth - CR.RoomDepth);
        var row = CampusActions(body);
        void Pick(string label, string values, string current, Func<string, CampusLegacyRetrofit> changed)
        {
            var options = values.Split(' ');
            var menu = new OptionButton { TooltipText = Loc.Tr("campus_build.field." + label), FitToLongestItem = false,
                CustomMinimumSize = new(120, 0) };
            Theme.StyleOptionButton(menu);
            foreach (string key in options) menu.AddItem(Loc.Tr("campus_build.item." + key));
            menu.Select(Array.IndexOf(options, current));
            menu.ItemSelected += index => CommitLegacyRetrofit(floor, changed(options[(int)index]));
            row.AddChild(menu);
        }
        Pick("wall", CampusConstructionProjection.Walls, state.Wall, v => state with { Wall = v });
        Pick("glazing", CampusConstructionProjection.Glass, state.Glass, v => state with { Glass = v });
        Pick("window", CampusConstructionProjection.Windows, state.Window, v => state with { Window = v });
        Pick("roof", CampusConstructionProjection.Roofs, state.Roof, v => state with { Roof = v });
        var insulation = new SpinBox { MinValue = 0, MaxValue = HeatRules.InsulationMaxMm, Value = state.InsulationMm,
            Suffix = "mm", TooltipText = H("insulation"), CustomMinimumSize = new(94, 0) };
        row.AddChild(insulation);
        var corridor = new SpinBox { MinValue = 2, MaxValue = CR.FloorDepth - 4, Value = state.CorridorEnd - state.CorridorStart,
            Step = 2, Suffix = "m", TooltipText = Loc.Tr("campus_edit.corridor_width"), CustomMinimumSize = new(94, 0) };
        row.AddChild(corridor);
        CampusAction(row, Loc.Tr("ui.confirm"), () => {
            int start = (CR.FloorDepth - (int)corridor.Value) / 2;
            CommitLegacyRetrofit(floor, state with { CorridorStart = start, CorridorEnd = start + (int)corridor.Value, InsulationMm = insulation.Value });
        });
        var objects = CampusActions(body);
        void Tool(string key, string label) => CampusAction(objects, Loc.Tr(label), () => { _campusTool = key; CampusChanged(); });
        Tool("legacy_door", "campus_build.action.place_opening");
        Tool("legacy_extinguisher", "campus_build.item.extinguisher");
        Tool("legacy_access", "campus_build.item.access");
    }

    private bool EditLegacyRetrofitAt(CampusFloor floor, Vector2 cursor)
    {
        if (_campusTool is not ("legacy_door" or "legacy_extinguisher" or "legacy_access")) return false;
        var state = LegacyRetrofit(floor) ?? new(CorridorStart: CR.RoomDepth, CorridorEnd: CR.FloorDepth - CR.RoomDepth);
        var point = new CampusPoint(cursor.X, cursor.Y);
        if (_campusTool == "legacy_door")
        {
            var rooms = floor.Spaces();
            var corridor = LegacyMainCorridor(state);
            var faces = rooms.Append(corridor).Select(CampusFootprint.Boundary).ToArray();
            var doors = (state.Doors ?? rooms.SelectMany(room => CampusRoomEdges.For(room, rooms, state.CorridorStart, state.CorridorEnd))
                .Where(edge => edge.Opening).Select(edge => (edge.A + edge.B) / 2).Select(p => new CampusPoint(p.X, p.Y)).Distinct().ToArray()).ToList();
            var existing = doors.FindIndex(p => new Vector2((float)p.X, (float)p.Z).DistanceTo(cursor) < .6f);
            if (existing >= 0) doors.RemoveAt(existing);
            else if (faces.Where(face => CampusBoundary.Rim(face, point)).Count() >= 2) doors.Add(point);
            else { Feedback(false); return true; }
            CommitLegacyRetrofit(floor, state with { Doors = doors.ToArray() });
        }
        else
        {
            string kind = _campusTool == "legacy_access" ? "access" : "extinguisher";
            if (!floor.Spaces().Append(LegacyMainCorridor(state)).Any(room => CampusBoundary.Inside(CampusFootprint.Boundary(room), point)))
            { Feedback(false); return true; }
            var fixtures = (state.Fixtures ?? []).ToList();
            int existing = fixtures.FindIndex(f => f.Kind == kind && new Vector2((float)f.At.X, (float)f.At.Z).DistanceTo(cursor) < .6f);
            if (existing >= 0) fixtures.RemoveAt(existing);
            else
            {
                fixtures.Add(new(kind, point));
            }
            CommitLegacyRetrofit(floor, state with { Fixtures = fixtures.ToArray() });
        }
        return true;
    }

    private static CampusRoom LegacyMainCorridor(CampusLegacyRetrofit retrofit) => new(CampusUse.Office, 0, retrofit.CorridorStart,
        CR.FloorWidth, retrofit.CorridorEnd - retrofit.CorridorStart, -1);

    private void CommitLegacyRetrofit(CampusFloor floor, CampusLegacyRetrofit state)
    {
        var rooms = floor.Rooms.Select(r => r.Room).ToArray();
        var corridor = LegacyMainCorridor(state);
        if (rooms.Any(room => CampusFootprint.Overlap(room, corridor))) { Feedback(false); return; }
        if (state.Doors != null)
        {
            var spaces = floor.Spaces();
            var reached = CampusFootprint.ReachableByDoors(spaces, corridor, state.Doors);
            if (rooms.Where((r, i) => r.Use is (CampusUse.Office or CampusUse.Lab) && !reached.Contains(i)).Any())
            { Feedback(false); return; }
        }
        var previous = LegacyRetrofit(floor) ?? new(CorridorStart: CR.RoomDepth, CorridorEnd: CR.FloorDepth - CR.RoomDepth);
        var fixtures = state.Fixtures ?? [];
        double rate = CR.FitoutPerArea;
        double area = CR.FloorWidth * CR.FloorDepth;
        double price = fixtures.Except(previous.Fixtures ?? []).Sum(f => BuildRules.Items[f.Kind].Price * rate);
        price += new[] { (state.Wall, previous.Wall), (state.Glass, previous.Glass), (state.Window, previous.Window),
            (state.Roof, previous.Roof) }.Where(pair => pair.Item1 != pair.Item2).Sum(pair => BuildRules.Items[pair.Item1].Price * rate * area);
        price += Math.Max(0, state.InsulationMm - previous.InsulationMm) * HeatRules.InsulationCostPerM2Mm * area;
        if (price > 0 && !PayCampus(price)) { Feedback(false); return; }
        Industry.CampusLegacyRetrofits ??= new();
        Industry.CampusLegacyRetrofits[floor.Id] = state;
        if (fixtures.Length > 0 || previous.Fixtures?.Length > 0)
            UpdateInsuranceSite($"floor/{floor.Id}", Loc.TrF("insurance.site.floor", floor.Id),
                fixtures.Any(f => f.Kind == "extinguisher"), fixtures.Any(f => f.Kind == "access"), false);
        Feedback(true);
    }
}

internal partial class CampusView
{
    private static string LegacyWallColor(string wall) => wall switch {
        "timber" => "ad835f", "brick" => "906451", "block" => "aaa490", "stone" => "817b72",
        "curtain" => "83a3aa", "precast" => "b7b1aa", _ => "aca493"
    };

    private void DrawLegacyFixtures(CampusLegacyRetrofit retrofit)
    {
        foreach (var fixture in retrofit?.Fixtures ?? [])
        {
            bool fire = fixture.Kind == "extinguisher";
            var saved=_frame;
            _frame*=At((float)fixture.At.X,fire?.27f:1.02f,(float)fixture.At.Z);
            if(fire) SurveyEquipment("extinguisher");
            else {
                Bevel(0,.12f,0,.22f,.24f,.16f,"394957");Box(0,.15f,.084f,.15f,.085f,.022f,"819c91");
                Box(0,.075f,.084f,.10f,.025f,.022f,Brass);
            }
            _frame=saved;
        }
    }
}
