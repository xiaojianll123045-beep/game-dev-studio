using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

internal enum CampusWorkStage { Complete, Foundation, Structure, Fitout }

internal sealed record CampusWorkDisplay(int[] Floors, CampusWorkStage Stage, bool Paused)
{
    internal static CampusWorkStage StageAt(int remaining, int[] months) => remaining <= 0 ? CampusWorkStage.Complete :
        remaining > months[1] + months[2] ? CampusWorkStage.Foundation :
        remaining > months[2] ? CampusWorkStage.Structure : CampusWorkStage.Fitout;
}

public partial class GameManager
{
    private CampusWorkDisplay[] CampusConstructionDisplay(string region)
    {
        var mirrors = Estate.Floors.Where(f => f.Region == region && f.TitleId > 0).ToLookup(f => f.TitleId);
        return Estate.Sites(region).Where(s => s.Work > 0).SelectMany(site => {
            var stage = CampusWorkDisplay.StageAt(site.Work, site.StageLengths(BuildRules));
            var scope = site.Job;
            var roomLevels = site.Facts.Rooms.Concat(scope?.PreviousFacts.Rooms ?? [])
                .Where(r => scope?.Rooms.Contains(r.Id) == true).Select(r => r.Level).ToHashSet();
            return site.Facts.Floors.Where(f => site.UnderStructuralWork(f.Building) || roomLevels.Contains(f.Id))
                .Join(mirrors[site.Id], f => f.Id, m => m.PlanLevel, (f, m) => (f.Building, m.Id))
                .GroupBy(f => f.Building).Select(f => new CampusWorkDisplay(f.Select(x => x.Id).ToArray(), stage, scope?.Paused == true));
        }).ToArray();
    }
}

internal partial class CampusView
{
    private readonly record struct CrewStation(Vector3 Center, CampusWorkStage Stage, int Workers);
    private readonly List<CrewStation> _crewStations = new();
    private MultiMesh _crewBodies, _crewHeads, _crewHats, _crewGear;

    private void MarkConstruction(Vector3 center, float width, float depth, CampusWorkDisplay work, int storeys = 1)
    {
        var saved = _frame;
        _frame = At(center.X, center.Y, center.Z);
        const string safety = "d9a249", upright = "555d58";
        foreach (int side in new[] { -1, 1 })
        {
            Fence(width, side * depth / 2, 0);
            Fence(depth, side * width / 2, 90);
        }
        _frame = At(center.X, center.Y, center.Z);
        if (work.Stage == CampusWorkStage.Structure)
        {
            float scaffold = Math.Clamp(storeys, 1, 20) * 1.87f;
            M06Crane(width,depth,scaffold);
            M06SiteScaffold(width,depth,scaffold);
        }
        else if (work.Stage == CampusWorkStage.Foundation)
        {
            for(int j=0;j<3;j++){
                float x=(j-1)*Math.Min(width*.18f,1.7f);
                Piece(Form.Crown,x,.23f,-depth*.34f,1.65f,.71f,.87f,j==1?"957352":"a58460");
            }
        }
        else
        {
            M06FitoutStock(width,depth);
        }
        int workers = work.Stage switch { CampusWorkStage.Foundation => 2, CampusWorkStage.Structure => 4, _ => 3 };
        workers=Math.Min(workers,Math.Max(0,(int)Math.Floor((width-1.26f)/1.08f)+1));
        if (!work.Paused && workers>0) _crewStations.Add(new(center + new Vector3(0, 0, depth / 2 - .31f), work.Stage, workers));
        _frame = saved;

        void Fence(float length, float offset, float angle)
        {
            _frame = At(center.X, center.Y, center.Z) * At(angle == 0 ? 0 : offset, 0, angle == 0 ? offset : 0, angle);
            int panels = Math.Clamp((int)Math.Ceiling(length / 2.2f), 1, 16);
            float panel = length / panels;
            for (int i = 0; i < panels; i++)
            {
                float x = (i + .5f) * panel - length / 2;
                if(work.Stage==CampusWorkStage.Fitout)
                    Box(x,.46f,0,panel*.92f,.67f,.085f,work.Paused?"988e78":i%3==0?"a88b60":"7b8e89");
                else Box(x,.33f,0,panel*.92f,.12f,.08f,work.Paused?"988e78":safety);
                Box(x, .62f, 0, panel * .84f, .09f, .13f, "e6d9b4");
                if(_lod>0 && work.Stage==CampusWorkStage.Fitout) Piece(Form.Block,x,.38f,0,panel*.085f,.28f,.12f,safety,0,0,-24);
                Box(x - panel * .47f, .45f, 0, .14f, .90f, .15f, upright);
            }
        }
    }

    private void BuildConstructionCrew()
    {
        int count = _crewStations.Sum(s => s.Workers);
        _crewBodies = MotionBatch("ConstructionCrew", Form.Bevel, count);
        _crewHeads = MotionBatch("ConstructionFaces", Form.Bevel, count);
        _crewHats = MotionBatch("ConstructionHardHats", Form.Crown, count);
        _crewGear = MotionBatch("ConstructionTools", Form.Block, count);
        M06BuildWorkerDetails(count);
        for (int i = 0; i < count; i++)
        {
            _palette.Paint(_crewBodies, i, new Color(i % 2 == 0 ? "de791f" : "c4a536"));
            _palette.Paint(_crewHeads, i, new Color(Skin[i % Skin.Length]));
            _palette.Paint(_crewHats, i, new Color("efcc43"));
            _palette.Paint(_crewGear, i, new Color("655647"));
        }
    }

    private void AnimateConstructionCrew()
    {
        int i = 0;
        foreach (var station in _crewStations)
        {
            for (int worker = 0; worker < station.Workers; worker++, i++)
            {
                float motion = MathF.Sin(_phase * (station.Stage == CampusWorkStage.Structure ? 2.7f : 1.6f) + i * 1.7f);
                Vector3 feet = station.Center + new Vector3((worker - (station.Workers - 1) / 2f) * 1.08f + motion * .24f, 0, 0);
                Pose(_crewBodies, i, feet + Vector3.Up * (.71f + .028f * motion), new(.42f, .53f, .32f));
                Pose(_crewHeads, i, feet + Vector3.Up * (1.08f + .04f * motion), new(.29f, .29f, .27f));
                Pose(_crewHats, i, feet + Vector3.Up * (1.24f + .04f * motion), new(.39f, .14f, .35f));
                Pose(_crewGear, i, feet + new Vector3(.26f, .50f + .12f * motion, -.19f),
                    station.Stage == CampusWorkStage.Fitout ? new(.24f, .26f, .29f) : new(.065f, .57f, .065f));
                M06WorkerPose(i,feet,motion,station.Stage);
            }
        }
    }
}
