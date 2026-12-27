using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public readonly record struct WorkplaceSeat(int Floor, int Room, int Number);
public sealed record WorkplaceComputer(string Asset, bool Portable, bool Personal, double Program, double Art, double Audio, double Planning, double Research, bool Working = true)
{
    internal bool Valid => !string.IsNullOrWhiteSpace(Asset) && new[]{Program,Art,Audio,Planning,Research}.All(n=>double.IsFinite(n) && n>0);
}
public sealed class WorkplaceAssignment
{
    public int Campus { get; set; } = 1;
    public string Team { get; set; }
    public WorkplaceSeat? Preferred { get; set; }
    public WorkplaceSeat? Occupied { get; set; }
    public bool Home { get; set; }
    public bool LegacyUnseated { get; set; }
    public WorkplaceService Service { get; set; }
    public int EffectiveMonth { get; set; }
    public string Network { get; set; }
    public WorkplaceComputer Company { get; set; }
    public WorkplaceComputer Personal { get; set; }
    public bool Approved { get; set; }
    public bool Requested { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string RequestedModel { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public WorkplaceComputer Device => Approved ? Personal : Company;
}
public sealed class WorkplaceService
{
    public int Month { get; set; }
    public int Through { get; set; }
    public int Days { get; set; }
    public double[] Totals { get; set; } = new double[5];
}
public sealed class WorkplaceState
{
    public bool AllowHome { get; set; } = true;
    public bool AutoAssign { get; set; } = true;
    public SortedDictionary<int,WorkplaceSeat?> PreviousSeats { get; set; } = new();
    public SortedDictionary<int,int> PreviousCampuses { get; set; } = new();
    public int AreaCrowdingFromMonth { get; set; }
    public int NextRoom { get; set; } = 1;
    public SortedDictionary<int, WorkplaceAssignment> People { get; set; } = new();
    public SortedDictionary<string,int> Teams { get; set; } = new(StringComparer.Ordinal);
    public SortedDictionary<string,SortedDictionary<int,int>> Divisions { get; set; } = new(StringComparer.Ordinal);
    internal void Validate(int month)
    {
        if (PreviousSeats==null || PreviousCampuses==null || !PreviousSeats.Keys.SequenceEqual(PreviousCampuses.Keys)) throw new JsonException("Invalid former workplace");
        if (People == null || Teams == null || Divisions == null || AreaCrowdingFromMonth < 0 || AreaCrowdingFromMonth > (long)month + 1 || NextRoom < 1 ||
            Teams.Any(t=>t.Value==0) || Divisions.Values.Any(s=>s==null || s.Any(p=>p.Key==0 || p.Value<0))) throw new JsonException("Invalid workplace state");
        var seats=new HashSet<WorkplaceSeat>(); var assets=new HashSet<string>(StringComparer.Ordinal);
        foreach(var a in People.Values) {
            if(a?.Service is {} work && (work.Month<0 || work.Month>month || work.Through<0 || work.Days<0 || work.Totals?.Length!=5 || work.Totals.Any(n=>!double.IsFinite(n) || n<0))) throw new JsonException("Invalid workplace service days");
            if(a==null || a.Campus==0 || a.EffectiveMonth<0 || a.EffectiveMonth>month || a.Home && (!AllowHome || a.Occupied!=null) ||
               a.Occupied is {} seat && (!seats.Add(seat) || seat.Number<1 || seat.Floor==0 || seat.Room<0) ||
               a.Company is {} c && (!c.Valid || c.Personal || !assets.Add(c.Asset)) || a.Personal is {} p && (!p.Valid || !p.Personal || !assets.Add(p.Asset)) ||
               a.Approved && (a.Company!=null || a.Personal==null || a.Requested) ||
               a.Requested && a.Personal==null && a.RequestedModel==null ||
               a.RequestedModel!=null && (!a.Requested || a.Personal!=null || string.IsNullOrWhiteSpace(a.RequestedModel)))
                throw new JsonException("Invalid workplace assignment");
        }
    }
}
