using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using GDict = Godot.Collections.Dictionary;
using GArray = Godot.Collections.Array;

internal sealed record CampusVisualAnchor(Transform3D Pose, Vector3 Capacity, bool Actor = false, Vector3 Support = default, float StandHeight = 0)
{
    internal bool Fits(Vector3 size) => size.IsFinite() && size.X > 0 && size.Y > 0 && size.Z > 0 &&
        size.X <= Capacity.X && size.Y <= Capacity.Y && size.Z <= Capacity.Z;

    internal void AddSupport(Node3D anchor)
    {
        if (Support == Vector3.Zero) return;
        if (StandHeight > 0)
        {
            var post = new BoxMesh { Size = new(.13f, StandHeight, .14f), Material = new StandardMaterial3D {
                AlbedoColor = new Color("534e44"), Roughness = .88f } };
            anchor.AddChild(new MeshInstance3D { Mesh = post, Position = new(0,-Support.Y-StandHeight*.5f,0) });
        }
        anchor.AddChild(new MeshInstance3D
        {
            Position = Vector3.Down * (Support.Y * .5f),
            Mesh = new BoxMesh { Size = Support, Material = new StandardMaterial3D {
                AlbedoColor = new Color(Support.Y > .14f ? "907657" : "8c897e"), Roughness = .85f } }
        });
    }
}

internal sealed record CampusWalkLayout(string Tag, Rect2 Bounds, Vector2[] Outline, Rect2[] Obstacles, float FloorY)
{
    internal bool SameGeometry(CampusWalkLayout other) => other != null && Tag == other.Tag &&
        Bounds == other.Bounds && FloorY == other.FloorY && Outline.SequenceEqual(other.Outline) && Obstacles.SequenceEqual(other.Obstacles);

    internal GDict Region(float clearance, int revision)
    {
        const float step = .5f;
        var cells = new GArray();
        var obstacles = new GArray();
        var bounds = Bounds.Grow(-clearance);
        if (bounds.Size.X <= 0 || bounds.Size.Y <= 0) bounds = new(Bounds.GetCenter(),Vector2.Zero);
        if (bounds.Size.X > 0 && bounds.Size.Y > 0)
        {
            var blocked = Obstacles.Select(r => r.Grow(clearance)).Where(r => r.Intersects(bounds)).ToArray();
            foreach (var rect in blocked) obstacles.Add(rect);
            // Grid shares a fixed origin across scene refreshes. Capsule clearance is already
            // incorporated in bounds and obstacles, not left for the DLC to apply again.
            for (int x = Mathf.CeilToInt(bounds.Position.X / step); x * step < bounds.End.X; ++x)
            for (int z = Mathf.CeilToInt(bounds.Position.Y / step); z * step < bounds.End.Y; ++z)
            {
                var p = new Vector2(x * step, z * step);
                if (Outline.Length > 0 && !Geometry2D.IsPointInPolygon(p, Outline)) continue;
                if (!blocked.Any(r => r.HasPoint(p))) cells.Add(p);
            }
        }
        cells.MakeReadOnly();
        obstacles.MakeReadOnly();
        var result = new GDict { ["valid"] = cells.Count > 0, ["bounds"] = bounds, ["obstacles"] = obstacles,
            ["cells"] = cells, ["cell_size"] = step, ["floor_y"] = FloorY, ["revision"] = revision };
        result.MakeReadOnly();
        return result;
    }
}

internal sealed record CampusVisualLayout(string SceneKind, Dictionary<string,CampusVisualAnchor> Anchors, CampusWalkLayout Walk)
{
    internal bool SameGeometry(CampusVisualLayout other) => Walk?.SameGeometry(other.Walk) ?? other.Walk == null;
}

internal partial class CampusView
{
    private void FinishModVisuals(CampusRenderSnapshot scene)
    {
        BuildOrdinaryParkingBay();
        _visualHost.Present(scene,ModVisualLayout(scene));
    }

    private CampusVisualLayout ModVisualLayout(CampusRenderSnapshot s)
    {
        if (s.Gallery) return null;
        bool garage = s.StarterGarage;
        string prefix = garage ? "garage" : "campus";
        var rules = GameManager.OfficeSpaceRules;
        float w = garage ? rules.StarterWidth : 24, d = garage ? rules.StarterDepth : 14;
        var survey = garage ? s.GarageSurvey : s.Survey;
        if (survey is { Work: > 0 }) return null;
        var anchors = new Dictionary<string,CampusVisualAnchor>(StringComparer.Ordinal);
        void Slot(string name, float x, float y, float z, Vector3 size, Vector3 support = default, float yaw = 0, float stand = 0) =>
            anchors.Add(prefix + "_" + name, new(At(x,y,z,yaw),size,Support:support,StandHeight:stand));
        // Empty mounts add no geometry to the base game. Display shelves run along the open
        // front edge instead of taking over a movable workstation or an existing CRT.
        float edge = d + .35f;
        float floorY = survey != null ? 0 : garage ? .077f : .196f;
        float shelf = garage ? .86f : 1.03f;
        float x1 = w * (garage ? .23f : .39f), x2 = w * (garage ? .43f : .47f), x3 = w * (garage ? .63f : .55f);
        float stand = shelf - .16f + (garage || survey != null ? .20f : .34f);
        Slot("keepsake_a",x1,shelf,edge,new(.66f,.82f,.60f),new(.76f,.16f,.66f),stand:stand);
        Slot("keepsake_b",x2,shelf,edge,new(.90f,.85f,.62f),new(.97f,.16f,.69f),stand:stand);
        Slot("keepsake_c",x3,shelf,edge,new(.65f,1f,.58f),new(.70f,.16f,.64f),stand:stand);
        Slot("plaque",w*(garage ? .86f : .70f),shelf,edge,new(.81f,.93f,.40f),new(.87f,.16f,.47f),stand:stand);
        bool parking = !garage && survey == null && M09HasFrontageParking(s);
        if (parking)
        {
            var bay = M09ParkingSpot(0);
            Slot("driveway",bay.X,-.333f,bay.Z,new(2.16f,2.15f,4.8f),yaw:90);
        }
        else
        {
            float x = garage ? w+1.22f : 25.35f;
            float z = garage ? d*.53f : 10.8f;
            Slot("driveway",x,garage ? -.02f : -.36f,z,new(2.16f,2.15f,4.8f),new(2.32f,.12f,5.05f));
        }
        if (!garage)
            Slot("plaza_landmark",21.8f,-.34f,16.35f,new(4.05f,4.8f,2.8f),new(4.1f,.14f,2.88f));

        string walkTag = prefix + "_pet_floor";
        anchors.Add(walkTag,new(Transform3D.Identity,new(.65f,.72f,1f),Actor:true));
        var boundary = new Rect2(0,0,w,d);
        Vector2[] outline = [];
        var blocked = new List<Rect2>();
        void Area(float x,float z,float width,float depth) => blocked.Add(new(x,z,width,depth));
        void Wall(Vector2 a, Vector2 b, float half)
        {
            // Subdivide oblique spans: one AABB for a whole diagonal wall would fill an entire room.
            int count = Math.Max(1,Mathf.CeilToInt(a.DistanceTo(b) / .35f));
            if (Math.Abs(a.X-b.X)<.001f || Math.Abs(a.Y-b.Y)<.001f) count = 1;
            for (int i=0;i<count;i++)
            {
                var p = a.Lerp(b,(float)i/count); var q = a.Lerp(b,(float)(i+1)/count);
                blocked.Add(BoxOf([p,q]).Grow(half));
            }
        }
        static Vector2 V(CampusPoint p) => new((float)p.X,(float)p.Z);
        if (survey != null)
        {
            var level = survey.Level;
            var source = BoxOf(level.Outline.Select(V));
            float scale = garage ? 1 : Math.Min(22/source.Size.X,13/source.Size.Y);
            Vector2 P(CampusPoint p) => garage ? V(p)-source.Position : new Vector2(12,7)+(V(p)-source.GetCenter())*scale;
            outline = level.Outline.Select(P).ToArray();
            boundary = BoxOf(outline);
            // Block runs on the deck outline (including concave notches), plus stairs/shaft wells and voids.
            foreach (var edge3 in CampusBoundary.Edges(level.Outline)) Wall(P(edge3.A),P(edge3.B),.13f*scale);
            foreach (var ring in level.Voids.Concat(survey.Spaces.SelectMany(room => room.Cutouts)).Where(ring=>ring.Length>0)) blocked.Add(BoxOf(ring.Select(P)));
            foreach (var run in level.Partitions ?? []) Wall(P(run.A),P(run.B),.12f*scale);
            bool Door(CampusOpening op) => CampusConstructionProjection.In(op.Kind, CampusConstructionProjection.Doors);
            foreach (var op in survey.Doors.Concat(survey.PassingLifts).Where(op => !Door(op) && op.Kind != "skybridge").DistinctBy(op=>op.At))
            {
                var p = P(op.At);
                var shaft = GameManager.BuildRules.Lifts.FirstOrDefault(l => l.Id == op.Kind)?.ShaftM;
                float sw = (float)(shaft?[0] ?? 1)*scale, sd = (float)(shaft?[1] ?? 1)*scale;
                Area(p.X-sw/2,p.Y-sd/2,sw,sd);
            }
            if (!garage) foreach (var room in survey.Spaces)
            foreach (var edge3 in CampusBoundary.Edges(room.Outline))
            {
                var a = P(edge3.A); var b = P(edge3.B); float len = a.DistanceTo(b);
                if (len < .001f) continue;
                var dir = (b-a)/len; float left = 0;
                foreach (var opening in survey.Doors.Where(op => Door(op) && (op.From == room.Id || op.To == room.Id) &&
                    CampusBoundary.On(edge3.A,edge3.B,op.At)).OrderBy(op => P(op.At).DistanceSquaredTo(a)))
                {
                    float at = (P(opening.At)-a).Dot(dir), half = (float)opening.Width*.5f*scale;
                    if (at-half > left) Wall(a+dir*left,a+dir*(at-half),.09f*scale);
                    left = Math.Max(left,at+half);
                }
                if (len > left) Wall(a+dir*left,b,.09f*scale);
            }
            foreach (var term in survey.Terminals.Where(t => t.Kind == "extinguisher" && t.At.HasValue))
            {
                var p = P(term.At.Value); Area(p.X-.18f,p.Y-.18f,.36f,.36f);
            }
            floorY = .032f * scale;
        }
        else if (garage)
        {
            Area(0,0,w,.25f); Area(0,0,.13f,d); Area(w-.10f,0,.10f,d); Area(0,d-.10f,w,.10f);
            Area(0,.72f,.35f,1.25f); Area(0,2.27f,.42f,1.66f); Area(0,4.04f,.50f,.82f);
            Area(.35f,0,2.23f,.67f); Area(2.64f,0,3.1f,.63f);
        }
        else
        {
            // Fixed fitout of the modern shell (and a safe perimeter band for the early shell).
            Area(0,0,w,.68f); Area(0,0,.65f,d);
            var rooms = s.Rooms.Concat(s.Corridors.Select(c => c.Shape)).ToArray();
            foreach (var room in rooms.Where(r=>r.Units>=0))
                foreach (var span in CampusRoomEdges.For(room,rooms,s.LegacyRetrofit?.CorridorStart ?? 6,
                    s.LegacyRetrofit?.CorridorEnd ?? 8,s.LegacyRetrofit?.Doors).Where(e=>!e.Opening)) Wall(span.A,span.B,.085f);
        }
        IEnumerable<CampusProp> furniture = garage ? s.Furniture : survey?.WorkDesks ?? s.Furniture;
        var pieces = furniture.Concat(survey == null ? s.Props : survey.Interior?.Props ?? []);
        if (survey?.Interior is {} interior) pieces = pieces.Concat(interior.MovedFurniture);
        foreach (var piece in pieces) blocked.Add(BoxOf(CampusLayoutAccess.SurveyBounds(piece)));
        foreach (var wall in survey == null ? s.Walls.AsEnumerable() : survey.Interior?.Walls.AsEnumerable() ?? [])
            Wall(new(wall.X,wall.Z),new(wall.EndX,wall.EndZ),.09f);
        if (s.Studios is {} studios)
        {
            var pose = StudioFloorPose(s);
            foreach (var rect in studios.ReservedFootprints)
            {
                var a = pose * new Vector3(rect.Position.X,0,rect.Position.Y);
                var b = pose * new Vector3(rect.End.X,0,rect.End.Y);
                blocked.Add(BoxOf([new(a.X,a.Z),new(b.X,b.Z)]));
            }
        }
        return new(prefix,anchors,new(walkTag,boundary,outline,blocked.Distinct().ToArray(),floorY));
    }

    private static Rect2 BoxOf(IEnumerable<Vector2> points)
    {
        var p = points.ToArray();
        var min = new Vector2(p.Min(v=>v.X),p.Min(v=>v.Y));
        var max = new Vector2(p.Max(v=>v.X),p.Max(v=>v.Y));
        return new(min,max-min);
    }
}
