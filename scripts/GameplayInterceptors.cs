using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using Dict = Godot.Collections.Dictionary;

// A registry of gameplay decisions. No CLR method names or platform entry points are invoked by name.
public sealed class GameplayInterceptors
{
    public const string Review = "game.review", Compatibility = "game.compatibility", Sales = "game.sales_factor",
        SoftwareAudience = "software.audience", SoftwareRating = "software.rating", Fee = "exchange.fee",
        AiPrice = "research.draw_price", AiCost = "research.token_cost", AiChance = "research.chance",
        OfficePrice = "office.price", Hire = "staff.hire_cost";
    private static readonly string[] Rules = { Review, Compatibility, Sales, SoftwareAudience, SoftwareRating, Fee,
        AiPrice, AiCost, AiChance, OfficePrice, Hire,
        "game.store_share", "game.fair_price", "game.audience_fit", "game.lifecycle_share",
        "game.production_speed", "game.monthly_demand", "game.sales_payout_delay", "game.refund_rate",
        "game.marketing_applied", "game.sales_booked", "game.release_hold", "rival.game_duration", "rival.release_demand", "dev.speed", "dev.initial_gameplay", "dev.followup_cost", "dev.followup_months",
        "game.saturation", "game.novelty", "employee.trait_efficiency", "employee.trait_fatigue",
        "employee.trait_morale", "employee.morale_efficiency", "employee.efficiency", "employee.training_cooldown",
        "exchange.borrow_rate", "exchange.borrow_pool", "loan.limit", "loan.interest",
        "fans.guaranteed_sales", "fans.loyalty", "hosting.title_demand", "office.effect",
        "software.paid_fit", "software.ad_penalty", "software.purchase_penalty", "software.production_rate",
        "office.research_bonus", "office.recovery_bonus", "sprint.points",
    };
    private static readonly HashSet<string> Points = new(Rules.Concat(Enum.GetNames<ModAPI.MonthlyPhase>().Select(n => "month." + n)));
    internal static GameplayInterceptors Active { get; private set; }
    private sealed record Hook(long Token, bool Before, int Priority, Callable Callback);
    private readonly Dictionary<string, Hook[]> _hooks = new();
    private readonly HashSet<string> _running = new();
    private long _next;
    internal void Start() => Active = this;
    internal void Stop() { if (Active == this) Active = null; _hooks.Clear(); }
    public static string[] List() => Points.OrderBy(x => x, StringComparer.Ordinal).ToArray();

    public long Register(string point, string phase, Callable callback, int priority = 0)
    {
        if (Active != this || !Points.Contains(point) || phase is not ("before" or "after") || callback.Equals(default(Callable))) return 0;
        var item = new Hook(++_next, phase == "before", priority, callback);
        _hooks[point] = _hooks.GetValueOrDefault(point, Array.Empty<Hook>()).Append(item)
            .OrderBy(h => h.Priority).ThenBy(h => h.Token).ToArray();
        return item.Token;
    }
    public bool Remove(long token)
    {
        foreach (var (point, hooks) in _hooks)
        {
            if (!hooks.Any(h => h.Token == token)) continue;
            var keep = hooks.Where(h => h.Token != token).ToArray();
            if (keep.Length == 0) _hooks.Remove(point); else _hooks[point] = keep;
            return true;
        }
        return false;
    }
    internal void RemoveOwnedBy(Node owner)
    {
        foreach (var (point, hooks) in _hooks.ToArray())
        {
            var remaining = hooks.Where(h => h.Callback.Target != owner).ToArray();
            if (remaining.Length == 0) _hooks.Remove(point);
            else if (remaining.Length != hooks.Length) _hooks[point] = remaining;
        }
    }
    internal static bool Listening(string point) => Active != null && Active._hooks.ContainsKey(point) && !Active._running.Contains(point);
    private static Variant Invoke(Hook hook, string point, Dict args, Variant value)
    {
        if (hook.Callback.Target is Node node && node.IsQueuedForDeletion()) return default;
        try { return hook.Callback.Call(point, args.Duplicate(true), value); }
        catch (Exception error) { GD.PrintErr($"[Mod] {point} hook {hook.Token}: {error.Message}"); return default; }
    }
    // A finite prefix result replaces the original policy. Postfixes see the current result in order.
    internal static double Number(string point, Dict args, Func<double> original, double low, double high)
    {
        var session = Active;
        if (session == null || !session._hooks.TryGetValue(point, out var hooks) || !session._running.Add(point)) return original();
        try
        {
            double? result = null;
            foreach (var h in hooks.Where(h => h.Before))
                if (Numeric(Invoke(h, point, args, default), out var candidate)) { result = Math.Clamp(candidate, low, high); break; }
            double value = result ?? original();
            foreach (var h in hooks.Where(h => !h.Before))
                if (Numeric(Invoke(h, point, args, value), out var candidate)) value = Math.Clamp(candidate, low, high);
            return value;
        }
        finally { session._running.Remove(point); }
    }
    internal static bool Numeric(Variant value, out double number)
    {
        number = value.VariantType is Variant.Type.Int or Variant.Type.Float ? value.AsDouble() : double.NaN;
        return double.IsFinite(number);
    }
    internal static void Notify(string point, Dict args)
    {
        var session = Active;
        if (session == null || !session._hooks.TryGetValue(point, out var hooks) || !session._running.Add(point)) return;
        try { foreach (var hook in hooks.Where(h => !h.Before)) Invoke(hook, point, args, default); }
        finally { session._running.Remove(point); }
    }

    internal static void Month(string point, int month, Action original)
    {
        var session = Active;
        if (session == null || !session._hooks.TryGetValue(point, out var hooks) || !session._running.Add(point)) { original(); return; }
        try
        {
            var args = new Dict { ["month"] = month };
            bool skipped = hooks.Where(h => h.Before).Any(h => Invoke(h, point, args, default) is { VariantType: Variant.Type.Bool } v && !v.AsBool());
            if (!skipped) original();
            foreach (var h in hooks.Where(h => !h.Before)) Invoke(h, point, args, !skipped);
        }
        finally { session._running.Remove(point); }
    }
}
