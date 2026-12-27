using Godot;
using System.Collections.Generic;

public partial class RoomManager
{
    private const float NameplateGap = 2f; // Viewport pixels between outlined glyphs.
    private const float MinimumNameScale = .62f;
    private bool _nameplatesDirty = true;
    private (Camera3D Camera, Transform3D View, Projection Lens, Vector2 Size) _lastNameplateView;
    private readonly List<ProjectedName> _projectedNames = new();
    private readonly List<float> _nameFits = new();
    private readonly List<Rect2> _placedNames = new();
    private static readonly IComparer<Rect2> ByTop = Comparer<Rect2>.Create((a, b) => a.Position.Y.CompareTo(b.Position.Y));

    private readonly record struct ProjectedName(Label3D Plate, Vector3 Anchor, Vector2 Center, Vector2 HalfSize,
        float PixelsPerWorldUnit, float BaseScale, int Slot)
    {
        public float Left => Center.X - HalfSize.X;
        public float Right => Center.X + HalfSize.X;
    }

    internal void LayoutNameplates(Camera3D camera)
    {
        if (camera == null || _characters.Count == 0) return;
        var view = camera.GetCameraTransform();
        var viewport = camera.GetViewport().GetVisibleRect();
        if (!viewport.HasArea()) return;
        var state = (camera, view, camera.GetCameraProjection(), viewport.Size);
        if (!_nameplatesDirty && _lastNameplateView == state) return;
        _lastNameplateView = state;
        _nameplatesDirty = false;
        _projectedNames.Clear();
        _nameFits.Clear();
        _placedNames.Clear();
        foreach (var person in _characters)
        {
            var plate = person.Nameplate;
            if (plate == null || string.IsNullOrEmpty(plate.Text)) continue;
            var anchor = person.ToGlobal(EmployeeCharacter.NameplateAnchor);
            float depth = (view.Origin - anchor).Dot(view.Basis.Z);
            if (depth <= camera.Near) { plate.Hide(); continue; }

            var center = camera.UnprojectPosition(anchor);
            float pixelsPerUnit = camera.UnprojectPosition(anchor + view.Basis.X).DistanceTo(center);
            if (pixelsPerUnit <= 0) continue;
            float pixelsPerFontPixel = Mathf.Clamp(viewport.Size.Y / 1000f, .5f, 1.2f) * Mathf.Clamp(10f / depth, .68f, 1f);
            float worldToScreen = pixelsPerFontPixel / plate.PixelSize;
            // Measure the text itself. A billboard's 3D culling box is as tall as its longest side.
            var half = person.NameplateHalfPixels * pixelsPerFontPixel;
            if (!viewport.Intersects(new Rect2(center - half, half * 2))) { plate.Hide(); continue; }
            plate.Show();
            float baseScale = worldToScreen / (pixelsPerUnit * person.GlobalBasis.X.Length());
            _projectedNames.Add(new(plate, anchor, center, half, pixelsPerUnit, baseScale, _nameFits.Count));
            _nameFits.Add(1f);
        }

        // Two centered rectangles clear each other if either axis separates them. Give both names the same fit limit.
        _projectedNames.Sort((a, b) => a.Left.CompareTo(b.Left));
        for (int i = 0; i < _projectedNames.Count; i++)
        {
            var a = _projectedNames[i];
            for (int j = i + 1; j < _projectedNames.Count; j++)
            {
                var b = _projectedNames[j];
                if (b.Left >= a.Right + NameplateGap) break;
                var gap = (a.Center - b.Center).Abs() - Vector2.One * NameplateGap;
                var ratio = gap / (a.HalfSize + b.HalfSize);
                float fit = Mathf.Clamp(Mathf.Max(ratio.X, ratio.Y), MinimumNameScale, 1f);
                _nameFits[a.Slot] = Mathf.Min(_nameFits[a.Slot], fit);
                _nameFits[b.Slot] = Mathf.Min(_nameFits[b.Slot], fit);
            }
        }

        // Keep roster order for coincident anchors so rotating through an alignment doesn't swap the names.
        _projectedNames.Sort((a, b) => a.Slot.CompareTo(b.Slot));
        foreach (var name in _projectedNames)
        {
            float fit = _nameFits[name.Slot];
            var half = name.HalfSize * fit;
            float y = NearestNameRow(name.Center, half, viewport);
            var rect = new Rect2(new Vector2(name.Center.X, y) - half, half * 2);
            int index = _placedNames.BinarySearch(rect, ByTop);
            _placedNames.Insert(index < 0 ? ~index : index, rect);
            name.Plate.Scale = Vector3.One * (name.BaseScale * fit);
            name.Plate.GlobalPosition = name.Anchor + view.Basis.Y * ((name.Center.Y - y) / name.PixelsPerWorldUnit);
        }
    }

    private float NearestNameRow(Vector2 center, Vector2 half, Rect2 viewport)
    {
        float low = viewport.Position.Y + half.Y, high = viewport.End.Y - half.Y;
        float best = float.NegativeInfinity;
        // Occupied rows are sorted by top edge. Scan the gaps between their forbidden intervals.
        foreach (var placed in _placedNames)
        {
            if (center.X + half.X + NameplateGap <= placed.Position.X || center.X - half.X - NameplateGap >= placed.End.X) continue;
            ConsiderGap(Mathf.Min(high, placed.Position.Y - NameplateGap - half.Y));
            low = Mathf.Max(low, placed.End.Y + NameplateGap + half.Y);
        }
        ConsiderGap(high);
        return float.IsFinite(best) ? best : low;

        void ConsiderGap(float end)
        {
            if (end < low) return;
            float y = Mathf.Clamp(center.Y, low, end);
            if (Mathf.Abs(y - center.Y) < Mathf.Abs(best - center.Y)) best = y;
        }
    }
}
