using Godot;
using System;
using System.Collections.Generic;

internal partial class CampusView
{
    // One body and four independently hideable walls per theme, not sixteen complete variants.
    private sealed class StudioPreviewParts
    {
        internal readonly StudioArtGhost Body = new();
        internal readonly StudioArtGhost[] Walls = [new(), new(), new(), new()];
        internal int Open = -1, Shared = -1;
        internal bool? Valid;
    }

    private readonly Dictionary<BonusRoom, StudioPreviewParts> _studioPreviews = new();
    private StudioPreviewParts _visibleStudioPreview;
    private MultiMeshInstance3D _studioSeams;

    private void CaptureStudioParts(StudioArtGhost target, Action draw)
    {
        var start = new Dictionary<Form, int>();
        foreach (var (form, parts) in _instances) start.Add(form, parts.Count);
        var saved = _frame;
        try
        {
            _frame = Transform3D.Identity;
            draw();
            foreach (var (form, parts) in _instances)
            {
                int first = start[form], count = parts.Count - first;
                if (count == 0) continue;
                var batch = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                    Mesh = _forms[form], InstanceCount = count };
                for (int i = 0; i < count; i++) batch.SetInstanceTransform(i, parts[first + i].Pose);
                target.Add(batch);
            }
        }
        finally
        {
            _frame = saved;
            foreach (var (form, parts) in _instances) parts.RemoveRange(start[form], parts.Count - start[form]);
        }
    }

    // Call once on tool selection after SetupForms. Keep beside _model, which Present clears.
    public void PrepareStudioRoomPreview(BonusRoom kind)
    {
        if (_studioPreviews.ContainsKey(kind)) return;
        var parts = new StudioPreviewParts();
        var root = parts.Body.Root;
        root.Visible = false;
        _world.AddChild(root);
        CaptureStudioParts(parts.Body, () =>
        {
            Box(0, 0, 0, 6, .032f, 5, Cream);
            DrawStudioModuleInterior(kind, Transform3D.Identity, 15, false);
        });
        Vector3[] corners = [new(3, 0, -2.5f), new(-3, 0, -2.5f), new(-3, 0, 2.5f), new(3, 0, 2.5f)];
        for (int i = 0; i < 4; i++)
        {
            var wall = parts.Walls[i];
            root.AddChild(wall.Root);
            int first = (4 - i) & 3;
            CaptureStudioParts(wall, () =>
            {
                DrawStudioWallSegment(kind, corners[first], corners[(first + 1) & 3], false, kind, i == 2, 3, 1.2f);
                if (i != 0) return;
                _frame = At(-1.70f, 0, -2.345f);
                StudioFeature(kind, "797575");
            });
        }
        _studioPreviews.Add(kind, parts);
        if (_studioSeams != null) return;
        var material = new StandardMaterial3D { VertexColorUseAsAlbedo = true,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, NoDepthTest = true,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha, RenderPriority = 7 };
        _studioSeams = new MultiMeshInstance3D { Visible = false, MaterialOverride = material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Multimesh = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true, Mesh = _forms[Form.Block], InstanceCount = 44, VisibleInstanceCount = 0 } };
        _world.AddChild(_studioSeams);
    }

    // Local bits: north 1, east 2, south 4, west 8. Cyan = open; gold = shared wall.
    public void UpdateStudioRoomPreview(BonusRoom kind, Transform3D moduleTransform, bool valid,
        int openEdgeMask = 0, int sharedEdgeMask = 0, int hostEdgeMask = 0)
    {
        if (!_studioPreviews.TryGetValue(kind, out var parts))
        {
            PrepareStudioRoomPreview(kind);
            parts = _studioPreviews[kind];
        }
        bool changed = _visibleStudioPreview != parts;
        if (changed) HideStudioRoomPreview();
        _visibleStudioPreview = parts;
        var root = parts.Body.Root;
        root.Transform = moduleTransform * At(0, .027f, 0);
        root.Visible = true;
        _studioSeams.Transform = root.Transform;
        int open = openEdgeMask & 15, shared = sharedEdgeMask & ~open & 15;
        int mask = open | ((hostEdgeMask & 15) << 4);
        if (!changed && parts.Valid == valid && parts.Open == mask && parts.Shared == shared) return;
        parts.Body.SetValid(valid);
        var edges = _studioSeams.Multimesh;
        int count = 0;
        for (int i = 0; i < 4; i++)
        {
            int bit = 1 << i;
            parts.Walls[i].Root.Visible = ((open | hostEdgeMask) & bit) == 0;
            parts.Walls[i].SetValid(valid);
            if (((open | shared) & bit) == 0) continue;
            bool horizontal = (i & 1) == 0;
            var size = horizontal ? new Vector3(6, .07f, .13f) : new Vector3(.13f, .07f, 5);
            var centre = new Vector3(i == 1 ? 3 : i == 3 ? -3 : 0, .08f, i == 0 ? -2.5f : i == 2 ? 2.5f : 0);
            edges.SetInstanceTransform(count, new Transform3D(Basis.Identity.ScaledLocal(size), centre));
            edges.SetInstanceColor(count++, new Color(!valid ? "ff5362" : (open & bit) != 0 ? "35f9ff" : "ffbe45"));
        }
        edges.VisibleInstanceCount = count;
        _studioSeams.Visible = count > 0;
        parts.Valid = valid;
        parts.Open = mask;
        parts.Shared = shared;
    }

    // A module can touch several neighbours on one side. Highlight actual half-grid runs,
    // not an entire side when the overlap is partial or contains both kinds of seam.
    internal void ShowStudioContacts(StudioPlacementPreview preview, Transform3D floorPose)
    {
        var edges = _studioSeams.Multimesh;
        _studioSeams.Transform = floorPose;
        int count = 0;
        foreach (var segment in preview.Floor.WallSegments)
        {
            if (segment.Kind is not (StudioWallKind.OpenSeam or StudioWallKind.SharedPartition) ||
                segment.ModuleId != preview.Module.ModuleId && segment.OtherModuleId != preview.Module.ModuleId) continue;
            var mid = (segment.From + segment.To) * .5f;
            var span = (segment.From - segment.To).Abs();
            var size = new Vector3(Math.Max(.13f,span.X),.07f,Math.Max(.13f,span.Y));
            edges.SetInstanceTransform(count,new Transform3D(Basis.Identity.ScaledLocal(size),new(mid.X,.11f,mid.Y)));
            edges.SetInstanceColor(count++,new Color(segment.Kind == StudioWallKind.OpenSeam ? "35f9ff" : "ffbe45"));
        }
        edges.VisibleInstanceCount = count;
        _studioSeams.Visible = count > 0;
    }

    public void HideStudioRoomPreview()
    {
        if (_visibleStudioPreview != null) _visibleStudioPreview.Body.Root.Visible = false;
        if (_studioSeams != null) _studioSeams.Visible = false;
        _visibleStudioPreview = null;
    }
}
