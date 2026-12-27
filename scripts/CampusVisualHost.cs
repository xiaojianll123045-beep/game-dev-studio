using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using GDict = Godot.Collections.Dictionary;

// The mod subtree is independent of the scenery/employee batches, so a preference refresh
// can update context or replace a static ornament without resetting a moving actor.
internal sealed class CampusVisualHost
{
    private sealed record Mounted(ModVisualRegistry.Prop Prop, Node3D Anchor, Node3D Node, GDict Context);
    private static CampusVisualHost _active;
    private static int _geometryRevision;
    private readonly CampusView _view;
    private readonly Node3D _world;
    private Node3D _root;
    private CampusVisualLayout _layout;
    private (bool Garage, int Floor, bool Survey) _site;
    private int _regionRevision, _appliedRevision = -1;
    private bool _disposed, _refreshing, _refreshQueued;
    private static readonly GDict InvalidRegion = MakeInvalidRegion();
    private KeyValuePair<string,Mounted>[] _tickable;
    private readonly Dictionary<string, Mounted> _mounted = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Tag,float Clearance), GDict> _regions = new();

    internal CampusVisualHost(CampusView view, Node3D world)
    {
        _view = view;
        _world = world;
        ModVisualRegistry.Changed += RegistryChanged;
    }

    internal void Present(CampusRenderSnapshot snapshot, CampusVisualLayout layout)
    {
        if (_disposed) return;
        if (layout == null) { Clear(); return; }
        var site = (snapshot.StarterGarage, snapshot.Floor, (snapshot.StarterGarage ? snapshot.GarageSurvey : snapshot.Survey) != null);
        bool moved = _layout == null || _site != site;
        if (!moved && !layout.SameGeometry(_layout)) InvalidateRegion();
        if (moved) { Clear(); _site = site; InvalidateRegion(); }
        _layout = layout;
        _active = this;
        if (_root == null)
        {
            _root = new Node3D { Name = "ModVisualAnchors" };
            _world.AddChild(_root);
        }
        Refresh(moved || _appliedRevision != ModVisualRegistry.Revision);
    }

    internal void Clear()
    {
        if (_layout != null) InvalidateRegion();
        _layout = null;
        if (ReferenceEquals(_active,this)) _active = null;
        foreach (var tag in _mounted.Keys.ToArray()) Remove(tag);
        if (_root != null)
        {
            _root.Visible = false;
            _root.QueueFree();
            _root = null;
        }
    }

    internal void Dispose()
    {
        _disposed = true;
        ModVisualRegistry.Changed -= RegistryChanged;
        Clear();
    }

    private void InvalidateRegion()
    {
        unchecked { _regionRevision = ++_geometryRevision; }
        _regions.Clear();
    }

    private static GDict MakeInvalidRegion()
    {
        var empty = new Godot.Collections.Array();
        empty.MakeReadOnly();
        var result = new GDict { ["valid"] = false, ["revision"] = -1, ["floor_y"] = 0f,
            ["cell_size"] = .5f, ["bounds"] = new Rect2(), ["cells"] = empty, ["obstacles"] = empty };
        result.MakeReadOnly();
        return result;
    }

    internal static GDict WalkRegion(string tag, float clearance)
    {
        var host = _active;
        if (host?._layout?.Walk is not {} walk || !host._view.IsInsideTree() || host._view.ShowingPlan ||
            !string.Equals(tag, walk.Tag, StringComparison.Ordinal) || !float.IsFinite(clearance) || clearance < 0 || clearance > 32)
            return InvalidRegion;
        var key = (tag,clearance);
        if (host._regions.TryGetValue(key,out var region)) return region;
        region = walk.Region(clearance, host._regionRevision);
        // A script can vary clearance arbitrarily; don't retain an unbounded number of grid copies.
        if (host._regions.Count < 16) host._regions[key] = region;
        return region;
    }

    private static bool Ready(Node node) => GodotObject.IsInstanceValid(node) && !node.IsQueuedForDeletion();
    private static bool Valid(ModVisualRegistry.Prop prop) => prop.Owner.Active;

    private void RegistryChanged()
    {
        if (_disposed) return;
        // Revoke stale content immediately (even if the viewport is hidden and no frame runs).
        if (_mounted.Count != 0)
        {
            var current = ModVisualRegistry.Props();
            foreach (var (tag, slot) in _mounted.ToArray())
                if (!current.Any(prop => ReferenceEquals(slot.Prop,prop) && Valid(prop))) Remove(tag);
        }
        _view.UpdateModParking();
        if (_refreshQueued) return;
        _refreshQueued = true;
        Callable.From(() =>
        {
            _refreshQueued = false;
            if (_disposed || !_view.IsInsideTree()) return;
            if (_view.ShowingPlan) { Clear(); return; }
            if (_view.RefreshFounderVisual()) return;
            Refresh(_appliedRevision != ModVisualRegistry.Revision);
        }).CallDeferred();
    }

    private void Remove(string tag)
    {
        if (!_mounted.Remove(tag, out var slot)) return;
        _tickable = null;
        if (!GodotObject.IsInstanceValid(slot.Anchor)) return;
        slot.Anchor.Visible = false;
        slot.Anchor.ProcessMode = Node.ProcessModeEnum.Disabled;
        slot.Anchor.QueueFree();
        // Free owned nodes at a safe point after any currently executing script callback unwinds.
    }

    internal bool Occupied(string tag) => _mounted.TryGetValue(tag,out var slot) && Ready(slot.Node);

    private void Refresh(bool refreshFactories)
    {
        if (_root == null || _layout == null || _disposed || _refreshing) return;
        var layout = _layout;
        var root = _root;
        int revision = ModVisualRegistry.Revision;
        _refreshing = true;
        _tickable = null;
        try
        {
            var props = ModVisualRegistry.Props();
            var preferences = ModVisualRegistry.PreferenceSnapshot();
            foreach (var tag in _mounted.Keys.Where(tag => !layout.Anchors.ContainsKey(tag)).ToArray()) Remove(tag);
            // At most one accepted node per slot and one slot per registration.
            var used = new HashSet<(ModVisualRegistry.Owner Owner,string Id)>();
            foreach (var (tag, spec) in layout.Anchors)
            {
                bool Fits(ModVisualRegistry.Prop prop) => prop.Actor == spec.Actor &&
                    prop.Tags.Contains(tag,StringComparer.Ordinal) && Valid(prop) && spec.Fits(prop.Bounds);
                GDict Context() => new() { ["anchor_tag"] = tag, ["scene_kind"] = layout.SceneKind,
                    ["pref"] = preferences.Duplicate(true) };
                if (_mounted.TryGetValue(tag,out var prior))
                {
                    if (Ready(prior.Node) && Fits(prior.Prop) && props.Any(prop => ReferenceEquals(prior.Prop,prop)) &&
                        (prior.Prop.Actor || !refreshFactories) && used.Add((prior.Prop.Owner,prior.Prop.Id)))
                    {
                        prior.Anchor.Transform = spec.Pose;
                        if (refreshFactories) _mounted[tag] = prior with { Context = Context() };
                        continue;
                    }
                    Remove(tag);
                }
                foreach (var prop in props)
                {
                    if (used.Contains((prop.Owner,prop.Id)) || !Fits(prop)) continue;
                    var context = Context();
                    Node3D node;
                    try
                    {
                        var result = ModVisualRegistry.Invoke(prop.Owner,prop.Factory,context);
                        node = result.VariantType == Variant.Type.Object ? result.AsGodotObject() as Node3D : null;
                    }
                    catch (Exception ex) { GD.PushWarning($"Visual factory {prop.Id}: {ex.Message}"); continue; }
                    if (!Ready(node) || node.GetParent() != null) continue;
                    if (node.TopLevel) { node.QueueFree(); continue; }
                    if (_root != root || revision != ModVisualRegistry.Revision || _view.ShowingPlan || !Valid(prop))
                    {
                        node.QueueFree();
                        return;
                    }
                    var anchor = new Node3D { Name = tag, Transform = spec.Pose };
                    spec.AddSupport(anchor);
                    anchor.AddChild(node);
                    _mounted[tag] = new(prop, anchor, node, context);
                    root.AddChild(anchor);
                    if (_root != root || revision != ModVisualRegistry.Revision || _view.ShowingPlan) return;
                    used.Add((prop.Owner,prop.Id));
                    break;
                }
            }
            _appliedRevision = revision;
        }
        finally
        {
            _refreshing = false;
            if (!_disposed) _view.UpdateModParking();
        }
    }

    internal void Tick(float delta)
    {
        if (_disposed) return;
        if (_view.ShowingPlan) { if (_layout != null) Clear(); return; }
        if (_layout == null || _mounted.Count == 0) return;
        _active = this;
        var tickable = _tickable ??= _mounted.ToArray();
        foreach (var (tag, slot) in tickable)
        {
            if (!_view.ModVisualsVisible || _view.ShowingPlan) break;
            if (!_mounted.TryGetValue(tag,out var live) || live != slot) continue;
            if (!Ready(slot.Node) || !Valid(slot.Prop)) { Remove(tag); _view.UpdateModParking(); continue; }
            // A script may hide its own actor while waiting for a valid route. Visibility here
            // refers to the campus viewport, not the script's child visibility flag.
            if (_appliedRevision != ModVisualRegistry.Revision || !slot.Prop.Actor) continue;
            try { ModVisualRegistry.Invoke(slot.Prop.Owner,slot.Prop.Tick,slot.Node,delta,slot.Context); }
            catch (Exception ex) { GD.PushWarning($"Visual tick {slot.Prop.Id}: {ex.Message}"); Remove(tag); _view.UpdateModParking(); }
        }
    }
}
