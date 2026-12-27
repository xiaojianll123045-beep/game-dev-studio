using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using Arr = Godot.Collections.Array;
using Map = Godot.Collections.Dictionary;

internal static class ModVisualRegistry
{
    // Owner identity is the running entry, not a caller-supplied string. Keep losing
    // providers so unregistering one package reveals the other without a reload.
    internal sealed class Owner(Node entry, string folder, bool official = false)
    {
        internal Node Entry { get; } = entry;
        internal string Folder { get; } = folder;
        internal bool Official { get; } = official;
        internal bool Active { get; set; } = true;
    }
    internal sealed record Prop(string Id, Owner Owner, string[] Tags, Vector3 Bounds, Variant Factory, Variant Tick, bool Actor);
    internal sealed record Preference(string Id, Owner Owner, Map Schema);
    internal sealed record Presentation(string Id, Owner Owner, string[] Surfaces, Map Descriptor);
    private sealed record Skin(string Id, Owner Owner, string Target, Map Descriptor);
    private sealed record Providers
    {
        internal readonly Dictionary<string, (long Sequence, object Row)> Rows = new(StringComparer.Ordinal);
    }
    private static readonly Dictionary<Owner, Providers> ProvidersByOwner = new();
    private static readonly HashSet<string> Surfaces = new(["menu_corner", "company_profile", "company_card", "menu_thanks", "credits_thanks"], StringComparer.Ordinal);
    private static long _sequence;
    internal static Owner CallingOwner { get; private set; }
    // Godot Mono drops native custom Callables (GDScript lambdas and .bind()) when
    // converting to Godot.Callable. Preserve the original Variant across both calls.
    private static RefCounted _nativeInvoker;
    private static bool _nativeInvokerTried;
    private static RefCounted NativeInvoker
    {
        get
        {
            if (_nativeInvokerTried) return _nativeInvoker;
            _nativeInvokerTried = true;
            var script = new GDScript { SourceCode = """
                extends RefCounted
                func callback_valid(cb: Callable) -> bool:
                    return cb.is_valid()
                func callback_target(cb: Callable) -> Object:
                    return cb.get_object()
                func factory(cb: Callable, ctx: Dictionary) -> Variant:
                    return cb.call(ctx) if cb.is_valid() else null
                func tick(cb: Callable, node: Node3D, delta: float, ctx: Dictionary) -> void:
                    if cb.is_valid():
                        cb.call(node, delta, ctx)
                """ };
            if (script.Reload() != Error.Ok) { GD.PushError("[Visual] Native callable host failed to initialize."); return null; }
            _nativeInvoker = new RefCounted();
            _nativeInvoker.SetScript(script);
            return _nativeInvoker;
        }
    }
    private static bool CallbackValid(Variant callback) => callback.VariantType == Variant.Type.Callable &&
        NativeInvoker is { } invoker && invoker.Call("callback_valid", callback).AsBool();

    internal static Variant Invoke(Owner owner, Variant factory, Map context)
    {
        if (owner?.Active != true || NativeInvoker is not { } invoker) return default;
        var previous = CallingOwner;
        CallingOwner = owner;
        try { return invoker.Call("factory", factory, context); }
        finally { CallingOwner = previous; }
    }
    internal static void Invoke(Owner owner, Variant tick, Node3D node, float delta, Map context)
    {
        if (owner?.Active != true || NativeInvoker is not { } invoker) return;
        var previous = CallingOwner;
        CallingOwner = owner;
        try { invoker.Call("tick", tick, node, delta, context); }
        finally { CallingOwner = previous; }
    }
    internal static Variant Invoke(Owner owner, Callable callback, params Variant[] args)
    {
        var previous = CallingOwner;
        CallingOwner = owner;
        try { return callback.Call(args); }
        finally { CallingOwner = previous; }
    }
    private static readonly Dictionary<Node, Owner> OwnersByNode = new();
    internal static Owner Track(Node entry, string folder, bool official = false)
    {
        var owner = new Owner(entry, folder, official);
        OwnersByNode.Add(entry, owner);
        entry.TreeExited += () => Withdraw(entry);
        return owner;
    }
    internal static void Withdraw(Node entry)
    {
        if (entry != null && OwnersByNode.Remove(entry, out var owner)) Remove(owner);
    }
    internal static void WithdrawCommunityFolder(string folder)
    {
        foreach (var pair in OwnersByNode.Where(x => !x.Value.Official && x.Value.Folder == folder).ToArray())
            Remove(pair.Value);
    }
    internal static Owner OwnerFor(Variant callback)
    {
        if (CallingOwner != null) return CallingOwner;
        if (callback.VariantType != Variant.Type.Callable || NativeInvoker is not { } invoker) return null;
        var target = invoker.Call("callback_target", callback);
        for (Node node = target.VariantType == Variant.Type.Object ? target.AsGodotObject() as Node : null; GodotObject.IsInstanceValid(node); node = node.GetParent())
            if (OwnersByNode.TryGetValue(node, out var owner)) return owner;
        return null;
    }
    internal static int Revision { get; private set; }
    internal static event Action Changed;
    private static bool _notificationPending;

    internal static void Refresh()
    {
        unchecked { Revision++; }
        if (_notificationPending) return;
        _notificationPending = true;
        Callable.From(() =>
        {
            _notificationPending = false;
            Changed?.Invoke();
        }).CallDeferred();
    }

    internal static void Remove(Owner owner)
    {
        if (owner == null) return;
        owner.Active = false;
        if (ProvidersByOwner.Remove(owner)) Refresh();
    }
    internal static bool ValidId(string id) => !string.IsNullOrEmpty(id) && id.Length <= 128 && !string.IsNullOrWhiteSpace(id) && !id.Any(char.IsControl);
    internal static Variant Value(Map map, string key) => map != null && map.TryGetValue(key, out var value) ? value : default;
    internal static string Str(Map map, string key, string fallback = "")
    {
        var value = Value(map, key);
        return value.VariantType is Variant.Type.String or Variant.Type.StringName ? value.AsString() : fallback;
    }
    internal static string Text(Owner owner, string key) => DlcText.PackageText(owner?.Folder, key);
    private static int Order(Map map) => Value(map, "order") is { VariantType: Variant.Type.Int } value ? value.AsInt32() : 0;

    private static bool Set(Owner owner, string id, object row)
    {
        if (owner?.Active != true || !ValidId(id)) return false;
        if (!ProvidersByOwner.TryGetValue(owner, out var provider)) ProvidersByOwner.Add(owner, provider = new());
        if (provider.Rows.Count >= 256 && !provider.Rows.ContainsKey(id)) return false;
        provider.Rows[id] = (++_sequence, row);
        Refresh();
        return true;
    }

    private static T[] Rows<T>() => ProvidersByOwner
        .SelectMany(p => p.Value.Rows.Select(q => (q.Key, p.Key.Official, q.Value.Sequence, q.Value.Row)))
        .GroupBy(p => p.Key, StringComparer.Ordinal)
        .Select(group => group.OrderByDescending(p => p.Official).ThenByDescending(p => p.Sequence).First().Row)
        .OfType<T>().ToArray();

    private static string[] Tags(Arr values) => values == null || values.Count is 0 or > 16 ? [] : values
        .Where(v => v.VariantType is Variant.Type.String or Variant.Type.StringName)
        .Select(v => v.AsString()).Where(ValidId).Distinct(StringComparer.Ordinal).ToArray();

    internal static bool RegisterProp(Owner owner, string id, Arr tags, Vector3 bounds, Variant factory, Variant tick, bool actor)
    {
        var names = Tags(tags);
        if (names.Length == 0 || !bounds.IsFinite() || bounds.X <= 0 || bounds.Y <= 0 || bounds.Z <= 0 ||
            !CallbackValid(factory) || actor && !CallbackValid(tick)) return false;
        return Set(owner, id, new Prop(id, owner, names, bounds, factory, tick, actor));
    }
    internal static Prop[] Props() => Rows<Prop>().OrderByDescending(x => x.Owner.Official).ThenBy(x => x.Id, StringComparer.Ordinal).ToArray();

    internal static bool RegisterPreference(Owner owner, string id, Map input)
    {
        string kind = Str(input, "kind");
        Variant initial = Value(input, "default");
        var options = new Arr();
        if (kind == "bool")
        {
            if (initial.VariantType != Variant.Type.Bool) return false;
        }
        else if (kind == "enum" && Value(input, "options") is { VariantType: Variant.Type.Array } source)
        {
            var candidates = source.AsGodotArray();
            if (candidates.Count is 0 or > 64) return false;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in candidates)
            {
                if (item.VariantType != Variant.Type.Dictionary) return false;
                var option = item.AsGodotDictionary();
                string key = Str(option, "id");
                if (!ValidId(key) || !ids.Add(key)) return false;
                options.Add(new Map { ["id"] = key, ["label_key"] = Str(option, "label_key", key) });
            }
            if (initial.VariantType is not (Variant.Type.String or Variant.Type.StringName) || !ids.Contains(initial.AsString())) return false;
            initial = initial.AsString();
        }
        else return false;
        return Set(owner, id, new Preference(id, owner, new Map { ["kind"] = kind, ["default"] = initial,
            ["options"] = options, ["group_key"] = Str(input, "group_key"), ["label_key"] = Str(input, "label_key", id),
            ["note_key"] = Str(input, "note_key"), ["order"] = Order(input) }));
    }
    internal static Preference[] Preferences() => Rows<Preference>().OrderBy(x => Order(x.Schema)).ThenBy(x => x.Id, StringComparer.Ordinal).ToArray();
    private static bool Accepts(Preference row, Variant value) => Str(row.Schema, "kind") == "bool"
        ? value.VariantType == Variant.Type.Bool
        : (value.VariantType is Variant.Type.String or Variant.Type.StringName) && Value(row.Schema, "options").AsGodotArray()
            .Any(option => Str(option.AsGodotDictionary(), "id") == value.AsString());
    private static Variant PreferenceValue(Preference row)
    {
        if (GlobalSettings.VisualPreferences.TryGetValue(row.Id, out var raw))
        {
            Variant value = raw switch { bool flag => flag, string text => text, _ => default };
            if (Accepts(row, value)) return value;
        }
        return Value(row.Schema, "default");
    }
    internal static Variant GetPreference(string id) => Rows<Preference>().FirstOrDefault(x => x.Id == id) is { } row ? PreferenceValue(row) : default;
    internal static Map PreferenceSnapshot()
    {
        var values = new Map();
        foreach (var row in Rows<Preference>()) values[row.Id] = PreferenceValue(row);
        return values;
    }
    internal static bool SetPreference(string id, Variant value)
    {
        var row = Rows<Preference>().FirstOrDefault(x => x.Id == id);
        if (row == null || !Accepts(row, value) || !GlobalSettings.StoreVisualPreference(id,
                value.VariantType == Variant.Type.Bool ? (object)value.AsBool() : value.AsString())) return false;
        Refresh();
        return true;
    }

    internal static bool RegisterAvatar(Owner owner, string id, string target, string labelKey, Map input)
    {
        if (target != "founder" || input == null) return false;
        var descriptor = new Map { ["label_key"] = labelKey ?? id ?? "" };
        foreach (var key in new[] { "shirt_color", "shirt_accent", "pants_color", "jacket_color", "tie_color", "sunglasses_tint", "frame_color" })
            if (Value(input, key) is { VariantType: Variant.Type.Color } color) descriptor[key] = color;
        foreach (var key in new[] { "has_jacket", "sunglasses", "metallic_frame" })
            if (Value(input, key) is { VariantType: Variant.Type.Bool } flag) descriptor[key] = flag;
        string pattern = Str(input, "shirt_pattern");
        if (pattern is "solid" or "plaid") descriptor["shirt_pattern"] = pattern;
        return Set(owner, id, new Skin(id, owner, target, descriptor));
    }
    internal static Map AvatarSkin(string target)
    {
        var rows = Rows<Skin>().Where(skin => skin.Target == target).ToDictionary(skin => skin.Id, StringComparer.Ordinal);
        if (rows.Count == 0) return null;
        foreach (var preference in Preferences())
            if (PreferenceValue(preference) is { VariantType: Variant.Type.String } value && rows.TryGetValue(value.AsString(), out var skin))
                return skin.Descriptor;
        return null;
    }

    internal static bool RegisterPresentation(Owner owner, string id, Arr surfaces, Map input)
    {
        var names = Tags(surfaces);
        string kind = Str(input, "kind");
        if (names.Length == 0 || !names.All(Surfaces.Contains) || kind is not ("badge" or "plaque" or "thanks")) return false;
        var data = new Map { ["kind"] = kind, ["label_key"] = Str(input, "label_key", id), ["sublabel_key"] = Str(input, "sublabel_key"),
            ["pref_toggle_id"] = Str(input, "pref_toggle_id"), ["order"] = Order(input) };
        if (Value(input, "accent_color") is { VariantType: Variant.Type.Color } color) data["accent_color"] = color;
        return Set(owner, id, new Presentation(id, owner, names, data));
    }
    internal static Presentation[] Presentations(string surface)
    {
        var prefs = PreferenceSnapshot();
        return Rows<Presentation>().Where(row => row.Surfaces.Contains(surface))
            .Where(row => Str(row.Descriptor, "pref_toggle_id") is { Length: 0 } ||
                Value(prefs, Str(row.Descriptor, "pref_toggle_id")) is not { VariantType: Variant.Type.Bool } flag || flag.AsBool())
            .OrderBy(row => Order(row.Descriptor)).ThenBy(row => row.Id, StringComparer.Ordinal).ToArray();
    }
}
