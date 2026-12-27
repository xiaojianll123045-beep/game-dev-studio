using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Dict = Godot.Collections.Dictionary;

public partial class ModBridge
{
    private readonly GameplayInterceptors _gameplayHooks = new();
    private Callable _gameplayFactory;
    public string[] gameplay_points() => GameplayInterceptors.List();
    public long gameplay_hook(string point, string phase, Callable callback, int priority) => DecisionReadOnly ? 0 : _gameplayHooks.Register(point, phase, callback, priority);
    public bool gameplay_unhook(long token) => !DecisionReadOnly && _gameplayHooks.Remove(token);

    // Total conversions may supply a fresh root after the normal licensed new-game startup.
    public bool gameplay_scene(Callable factory)
    {
        if (DecisionReadOnly || _gm == null || factory.Equals(default(Callable)) || !_gameplayFactory.Equals(default(Callable))) return false;
        _gameplayFactory = factory;
        return true;
    }
    internal void LaunchConversion()
    {
        if (_gameplayFactory.Equals(default(Callable)) || !GlobalSettings.NewGame || GlobalSettings.LoadGame || GetTree().CurrentScene != _gm) return;
        var factory = _gameplayFactory;
        _gameplayFactory = default;
        var result = factory.Call();
        if (result.VariantType != Variant.Type.Object || result.AsGodotObject() is not Node scene || !IsInstanceValid(scene) || scene.GetParent() != null || scene.IsQueuedForDeletion())
        { GD.PrintErr("[Mod] Gameplay scene factory must return a new, unparented Node."); return; }
        if (GetTree().ChangeSceneToNode(scene) != Error.Ok) scene.QueueFree();
    }
    public override void _ExitTree()
    {
        if (GameplayInterceptors.Active == _gameplayHooks)
        {
            ModAssemblyLoader.UnloadAll();
            ModManager.EndGameplaySession();
        }
        RestoreCells();
        _gameplayHooks.Stop();
        _gameplayFactory = default;
        if (Engine.HasSingleton("ModBridge") && Engine.GetSingleton("ModBridge") == this) Engine.UnregisterSingleton("ModBridge");
    }

    // Resolve fresh objects on every access, including after loading another save slot. No CLR object escapes to scripts.
    private static readonly Dictionary<string, Type> Models = new() {
        ["employee"] = typeof(Employee), ["project"] = typeof(GameProject), ["released"] = typeof(GameProject), ["team"] = typeof(Team),
        ["stock"] = typeof(ExchangeIssuer), ["furniture"] = typeof(OfficeItem), ["software"] = typeof(SoftwareProject), ["software_release"] = typeof(SoftwareRelease)
    };
    private static readonly Dictionary<Type, Dictionary<string, PropertyInfo>> Members = Models.Values.Distinct().ToDictionary(t => t,
        t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanRead && p.GetIndexParameters().Length == 0 && Scalar(p.PropertyType))
            .ToDictionary(p => p.Name, StringComparer.Ordinal));
    private static bool Scalar(Type t) => t.IsEnum || t == typeof(string) || t == typeof(bool) || t == typeof(int) || t == typeof(long) || t == typeof(float) || t == typeof(double);
    private static readonly Dictionary<(Type, string), (double Min, double Max)> Writable = new()
    {
        [(typeof(Team), "ProdSlider")] = (0,1), [(typeof(SoftwareProject), "Price")] = (ProductPricing.Min, ProductPricing.Max), [(typeof(SoftwareProject), "MonthlyPrice")] = (ProductPricing.Min, ProductPricing.Max),
        [(typeof(SoftwareProject), "Defects")] = (0,100), [(typeof(Employee), "Salary")] = (0, 1e9), [(typeof(Employee), "Satisfaction")] = (0,100), [(typeof(Employee), "Fatigue")] = (0,100),
        [(typeof(GameProject), "SuggestedPrice")] = (ProductPricing.Min, ProductPricing.Max), [(typeof(GameProject), "AdIntensity")] = (0,1), [(typeof(GameProject), "BugCount")] = (0,1000000),
        [(typeof(GameProject), "GraphicsScore")] = (0,100), [(typeof(GameProject), "GameplayScore")] = (0,100), [(typeof(GameProject), "AudioScore")] = (0,100),
        [(typeof(GameProject), "StoryScore")] = (0,100), [(typeof(GameProject), "NetworkScore")] = (0,100), [(typeof(GameProject), "StabilityScore")] = (0,100)
    };
    public string[] reflect_models() => Models.Keys.ToArray();
    public Dict reflect_schema(string model)
    {
        var result = new Dict();
        if (!Models.TryGetValue(model, out var type)) return result;
        foreach (var (name, property) in Members[type]) {
            var field = new Dict { ["type"] = property.PropertyType.Name, ["writable"] = false };
            if (model != "released" && Writable.TryGetValue((type,name),out var limits)) {
                field["writable"] = true; field["min"] = limits.Min; field["max"] = limits.Max;
            }
            result[name] = field;
        }
        return result;
    }
    private System.Collections.IList Rows(string model) => model switch {
        "employee" => _emp?.Employees, "project" => _dev?.Projects, "released" => _dev?.CompletedProjects,
        "team" => _gm?.GetNodeOrNull<TeamManager>("TeamManager")?.Teams, "stock" => ExchangeCatalog.Stocks,
        "furniture" => (System.Collections.IList)OfficeFurniture.Items, "software_release" => _gm?.ModSoftware.Library,
        "software" => _gm?.ModSoftware.Current is {} app ? new[] { app } : Array.Empty<SoftwareProject>(), _ => null };
    public int reflect_count(string model) => Rows(model)?.Count ?? 0;
    private object Row(string model, int index) => Rows(model) is {} rows && (uint)index < (uint)rows.Count ? rows[index] : null;
    public Variant reflect_get(string model, int index, string member)
    {
        var row = Row(model, index);
        if (row == null || !Members[Models[model]].TryGetValue(member, out var property)) return default;
        return property.GetValue(row) switch { bool v => v, int v => v, long v => v, float v => v, double v => v, string v => v, Enum v => v.ToString(), _ => default(Variant) };
    }
    public bool reflect_set(string model, int index, string member, Variant value)
    {
        if (DecisionReadOnly) return false;
        var row = Row(model, index);
        if (row == null || model == "released" || row is GameProject { IsReleased: true } || !Writable.TryGetValue((Models[model],member), out var limits) ||
            !GameplayInterceptors.Numeric(value, out var n) || n < limits.Min || n > limits.Max) return false;
        var property = Members[Models[model]][member];
        if (row is GameProject game && member == nameof(game.SuggestedPrice) &&
            (game.PriceModel == PriceModel.Free || !ProductPricing.Valid(n))) return false;
        if (property.PropertyType == typeof(int) && Math.Truncate(n) != n) return false;
        property.SetValue(row, Convert.ChangeType(n, property.PropertyType, System.Globalization.CultureInfo.InvariantCulture));
        return true;
    }
}
