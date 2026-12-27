using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

internal sealed record CampusAvatarSkin(Color? Shirt, bool Plaid, Color? Accent, Color? Pants, Color? Jacket,
    bool? HasJacket, Color? Tie, bool? Sunglasses, Color? Lens, Color? Frame, bool MetallicFrame)
{
    private static readonly CampusAvatarSkin Empty = new(null, false, null, null, null, null, null, null, null, null, false);

    internal static CampusAvatarSkin ReadFounder()
    {
        var skin = ModVisualRegistry.AvatarSkin("founder");
        if (skin == null) return null;
        Variant Field(string key) => skin.TryGetValue(key, out var value) ? value : default;
        Color? ReadColor(string key) { var value = Field(key); return value.VariantType == Variant.Type.Color ? value.AsColor() : null; }
        bool? ReadFlag(string key) { var value = Field(key); return value.VariantType == Variant.Type.Bool ? value.AsBool() : null; }
        var pattern = Field("shirt_pattern");
        var outfit = new CampusAvatarSkin(ReadColor("shirt_color"), pattern.VariantType == Variant.Type.String && pattern.AsString() == "plaid",
            ReadColor("shirt_accent"), ReadColor("pants_color"), ReadColor("jacket_color"), ReadFlag("has_jacket"),
            ReadColor("tie_color"), ReadFlag("sunglasses"), ReadColor("sunglasses_tint"), ReadColor("frame_color"), ReadFlag("metallic_frame") == true);
        return outfit == Empty ? null : outfit;
    }
}

public partial class GameManager
{
    private CampusActor MakeCampusActor(Employee e, string desk) =>
        new CampusActor(e.Id,e.AgeYears(GameMonth),e.DisplayName,desk,e.CompanyYears) { Skin = e.Id == 1 ? CampusAvatarSkin.ReadFounder() : null };

    private readonly record struct CampusPopulation(CampusActor[] Named,int Staff,double SeniorShare,int Leaving);
    partial void SurveyWorkPopulation(CampusFloor floor,ref CampusPopulation? population);
    private CampusPopulation CampusFloorPopulation(CampusFloor floor, StudioFloorSnapshot studios = null) {
        if (_workplace == null) return new([],0,0,0);
        studios ??= GetStudioFloorSnapshot(floor?.Id ?? 1);
        var bound = studios.Clusters.Where(c => c.OrderedTeams.Length > 0).SelectMany(c => c.ModuleIds).ToHashSet();
        var seats = studios.Seats.Where(s => s.Present && s.EmployeeId.HasValue && s.Number is >= 1 and <= 5 && bound.Contains(s.ModuleId))
            .DistinctBy(s => s.EmployeeId).ToDictionary(s => s.EmployeeId.Value);
        var dedicated = _empMgr.Employees.Where(e => seats.ContainsKey(e.Id)).OrderBy(e => e.Id)
            .Select(e => MakeCampusActor(e,seats[e.Id].Socket)).ToArray();
        var normal = OrdinaryFloorPopulation(floor);
        return normal with { Named = dedicated.Concat(normal.Named).DistinctBy(a => a.Id).ToArray(), Staff = normal.Staff + dedicated.Length };
    }
    private CampusPopulation OrdinaryFloorPopulation(CampusFloor floor) {
        if(floor==null) return new([],0,0,0);
        CampusPopulation? built=null; SurveyWorkPopulation(floor,ref built); if(built.HasValue)return built.Value;
        var present=_empMgr.Employees.Where(e=>WorkplaceAttendance(e) is {} seat && seat.Floor==floor.Id && !IsStudioSeat(seat)).OrderByDescending(e=>e.IsFounder || e.IsChiefArchitect || Empire.Divisions.Any(d=>d.NamedDirection && d.NamedLeadId==e.Id)).ThenByDescending(e=>e.CanMentor).ThenBy(e=>e.Id).ToArray();
        var named=new List<CampusActor>();
        foreach(var e in present.Take(30)) {
            var key = _workplace.People[e.Id].Occupied.Value;
            string art = _workSeats[key].DeskKind;
            named.Add(MakeCampusActor(e,art));
        }
        foreach(var d in _empMgr.Departures.Where(d=>d.Month==GameMonth && d.Reason==DepartureReason.Retired && _lastWorkFloors.GetValueOrDefault(d.Id)==floor.Id)) named.Add(new(d.Id,d.AgeAtDeparture > 0 ? d.AgeAtDeparture : Employee.RetirementAge,d.DisplayName,Retiring:true));
        int staff=_workRoomStaff.Where(p=>p.Key.Floor==floor.Id).Sum(p=>p.Value);
        var division=CampusDivision(floor.Division);
        int leaving=CampusShock(floor.Division)?_empMgr.Departures.Count(d=>d.Month>GameMonth-3 && d.Month<=GameMonth && d.Reason==DepartureReason.Dismissed && _lastWorkFloors.GetValueOrDefault(d.Id)==floor.Id):0;
        if(division!=null && division.Staff>0 && CampusShock(floor.Division)) leaving+=(int)((long)staff*Empire.Layoffs.Where(l=>(l.DivisionId == division.Id || l.DivisionId == 0 && Empire.Find(l.Kind) == division) && l.Month>GameMonth-3 && l.Month<=GameMonth).Sum(l=>l.Count)/division.Staff);
        return new(named.ToArray(),present.Length+staff,division?.Principal??(present.Length==0?0:(double)present.Count(e=>e.CanMentor)/present.Length),leaving);
    }
}
