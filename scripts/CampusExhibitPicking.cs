using Godot;

internal partial class CampusView
{
    private bool PickNearestCampusLandmark(Vector2 pixel)
    {
        if (_camera == null || Size.X <= 0 || Size.Y <= 0) return false;
        var viewportPixel = pixel * _world.GetVisibleRect().Size / Size;
        var origin = _camera.ProjectRayOrigin(viewportPixel);
        var direction = _camera.ProjectRayNormal(viewportPixel);
        string selected = null;
        float nearest = _camera.Far;
        foreach (var (box, id) in _links) {
            if (!CampusRayEntry(box, origin, direction, nearest, out float entry)) continue;
            selected = id;
            nearest = entry;
        }
        if (selected == null) return false;
        Landmark?.Invoke(selected);
        return true;
    }

    // Intersect the three axis intervals and compare the near faces, including edge-on rays.
    internal static bool CampusRayEntry(Aabb box, Vector3 origin, Vector3 direction, float limit, out float near)
    {
        near = 0;
        for (int axis = 0; axis < 3; axis++) {
            if (Mathf.IsZeroApprox(direction[axis])) {
                if (origin[axis] < box.Position[axis] || origin[axis] > box.End[axis]) return false;
                continue;
            }
            float a = (box.Position[axis] - origin[axis]) / direction[axis];
            float b = (box.End[axis] - origin[axis]) / direction[axis];
            near = Mathf.Max(near, Mathf.Min(a, b));
            limit = Mathf.Min(limit, Mathf.Max(a, b));
            if (near > limit) return false;
        }
        return true;
    }
}
