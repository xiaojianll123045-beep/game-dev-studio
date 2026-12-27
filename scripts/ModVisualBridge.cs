using Godot;
using Arr = Godot.Collections.Array;
using Map = Godot.Collections.Dictionary;

// RefCounted (not Node) so this bridge cannot navigate to the gameplay scene tree.
public partial class ModVisualBridge : RefCounted
{
    private ModVisualRegistry.Owner _owner;
    internal void Bind(ModVisualRegistry.Owner owner) => _owner = owner;
    internal static void RefreshOwned(ModVisualRegistry.Owner owner)
    {
        if (owner?.Active == true) ModVisualRegistry.Refresh();
    }
    public Map dlc_entitlement_state(string sku) => DlcEntitlements.State(sku);
    public string visual_text(string key) => ModVisualRegistry.Text(_owner, key);
    public bool visual_register_preference(string id, Map schema) => ModVisualRegistry.RegisterPreference(_owner, id, schema);
    public Variant visual_preference(string id) => ModVisualRegistry.GetPreference(id);
    public bool visual_register_static(string id, Arr anchor_tags, Vector3 bounds, Variant factory) => ModVisualRegistry.RegisterProp(_owner, id, anchor_tags, bounds, factory, default, false);
    public bool visual_register_actor(string id, Arr anchor_tags, Vector3 bounds, Variant factory, Variant tick) => ModVisualRegistry.RegisterProp(_owner, id, anchor_tags, bounds, factory, tick, true);
    public Map visual_walk_region(string anchor_tag, float clearance) => CampusVisualHost.WalkRegion(anchor_tag, clearance);
    public bool visual_register_avatar_skin(string id, string target, string label_key, Map descriptor) => ModVisualRegistry.RegisterAvatar(_owner, id, target, label_key, descriptor);
    public bool visual_register_presentation(string id, Arr surfaces, Map descriptor) => ModVisualRegistry.RegisterPresentation(_owner, id, surfaces, descriptor);
    public void visual_refresh() => RefreshOwned(_owner);
}
