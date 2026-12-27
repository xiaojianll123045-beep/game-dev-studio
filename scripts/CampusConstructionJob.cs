using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

internal sealed class CampusConstructionJob
{
    public CampusBuildPlan PreviousLayout { get; init; }
    public CampusBuildFacts PreviousFacts { get; init; }
    public SortedDictionary<string,CampusAsset> PreviousAssets { get; init; }
    public SortedSet<int> Buildings { get; init; } = [];
    public SortedSet<int> Rooms { get; init; } = [];
    public int[] Stages { get; init; }
    public bool Paused { get; set; }
    public int Accelerated { get; set; }
    public double ContractCost {get;init;}
    public double RemainingCost { get; set; }
    public SortedDictionary<string,string> StoredComputers {get;init;}=new(StringComparer.Ordinal);
    public List<int> HomeWorkers {get; init;} = [];
    public List<int> PaidRestWorkers {get; init;} = [];
    public double Salvage { get; init; }
    public double? ManagedFireShare { get; init; }
    internal int Duration => Stages.Sum();
    internal bool CanAccelerate(int remaining) => !Paused && remaining>1 && Accelerated<Duration/2;

    internal static (SortedSet<int> Buildings, SortedSet<int> Rooms) Scope(CampusBuildPlan installed, CampusBuildPlan draft)
    {
        static bool Equal(object a, object b) => JsonSerializer.Serialize(a) == JsonSerializer.Serialize(b);
        static CampusLevelPlan Frame(CampusLevelPlan f) => f with { Wall="", Glass="", Window="", Roof="", InsulationMm=0 };
        static CampusSpacePlan Structure(CampusSpacePlan r) => r with { Surface="", Ceiling="", Color="" };
        var buildings = new SortedSet<int>();
        var rooms = new SortedSet<int>();
        foreach (var level in installed.Levels.Concat(draft.Levels)) {
            var other = (installed.Levels.Contains(level)?draft:installed).Levels.Find(l=>l.Id==level.Id);
            if (other==null || !Equal(Frame(level),Frame(other))) buildings.Add(level.Building);
        }
        foreach (var room in installed.Spaces.Concat(draft.Spaces)) {
            var other = (installed.Spaces.Contains(room)?draft:installed).Spaces.Find(r=>r.Id==room.Id);
            if (other==null || !Equal(Structure(room),Structure(other))) rooms.Add(room.Id);
        }
        foreach (var terminal in installed.Terminals.Except(draft.Terminals).Concat(draft.Terminals.Except(installed.Terminals))) rooms.Add(terminal.Space);
        // Replacing a door leaf at the same opening is cosmetic. Moving an opening changes both rooms.
        static CampusOpening OpeningGeometry(CampusOpening o) => CampusConstructionProjection.In(o.Kind,CampusConstructionProjection.Doors)?o with {Kind=""}:o;
        var oldEdges = installed.Openings.Select(OpeningGeometry).ToArray();
        var newEdges = draft.Openings.Select(OpeningGeometry).ToArray();
        foreach (var opening in oldEdges.Except(newEdges).Concat(newEdges.Except(oldEdges))) {
            // A door fitted for a new room should not close the operating room next to it.
            bool existedFrom=installed.Spaces.Any(r=>r.Id==opening.From), existsFrom=draft.Spaces.Any(r=>r.Id==opening.From);
            bool existedTo=opening.To==0 || installed.Spaces.Any(r=>r.Id==opening.To), existsTo=opening.To==0 || draft.Spaces.Any(r=>r.Id==opening.To);
            if(existedFrom!=existsFrom || existedTo!=existsTo)continue;
            rooms.Add(opening.From);
            if(opening.To!=0)rooms.Add(opening.To);
        }
        return (buildings,rooms);
    }

    internal static int[] Schedule(CampusBuildFacts before, CampusBuildFacts after, IReadOnlySet<int> buildings,
        IReadOnlySet<int> rooms, int[] legacy, CampusConstructionPolicy policy, int? orderedDuration)
    {
        static int Months(double value) => checked((int)Math.Ceiling(value));
        var floors = before.Floors.Concat(after.Floors).Where(f=>buildings.Contains(f.Building))
            .GroupBy(f=>f.Id).Select(g=>g.MaxBy(f=>f.Area)).ToArray();
        var levels = floors.Select(f=>f.Id).ToHashSet();
        var fitout = before.Rooms.Concat(after.Rooms).Where(r=>rooms.Contains(r.Id)||levels.Contains(r.Level))
            .GroupBy(r=>r.Id).Sum(g=>g.Max(r=>r.Area));
        if (orderedDuration==0 || buildings.Count==0 && rooms.Count==0) return [0,0,0];
        bool hasScaledSchedule = policy.BasementMonthsPerLevel.HasValue || policy.StructureAreaPerMonth.HasValue || policy.FitoutAreaPerMonth.HasValue || policy.StructureFactorPerExtraFloor.HasValue;
        if (!hasScaledSchedule && orderedDuration is int fixedDuration) {
            int finishing = Math.Min(fixedDuration,legacy[2]);
            int framing = Math.Min(fixedDuration-finishing,legacy[1]);
            return [fixedDuration-finishing-framing,framing,finishing];
        }
        int basement = floors.Count(f=>f.Storey<0);
        int storeys = floors.GroupBy(f=>f.Building).Select(g=>g.Count()).DefaultIfEmpty(1).Max();
        double shell = floors.Sum(f=>f.Area);
        double scale = 1+Math.Max(0,storeys-1)*(policy.StructureFactorPerExtraFloor??0);
        return [floors.Length==0?0:Months(legacy[0]+basement*(policy.BasementMonthsPerLevel??0)),
            floors.Length==0?0:Months((legacy[1]+(policy.StructureAreaPerMonth is >0 and var rate?shell/rate:0))*scale),
            Months(legacy[2]+(policy.FitoutAreaPerMonth is >0 and var fitRate?fitout/fitRate:0))];
    }
}

