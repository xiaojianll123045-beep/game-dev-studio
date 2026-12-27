using System;
using System.Globalization;
using System.Linq;

internal static partial class StudioCommands
{
    static partial void RegisterLegacyCheats(Registry registry)
    {
        var finite = new Param("value", value => float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) &&
            float.IsFinite(parsed) ? parsed : null);
        void Read(string name, Func<CommandContext, string> message) =>
            registry.Add($"legacy {name} get", "", c => LegacyAvailable(c) ?? CommandResult.Ok(message(c)), hidden: true);
        void Write(string route, string usage, Func<CommandContext, CommandResult> apply, Param[] parameters = null,
            Func<CommandContext, CommandResult> validate = null) =>
            registry.Add("legacy " + route, usage, c => LegacyAvailable(c) ?? apply(c), parameters, mutates: true,
                validate: c => LegacyAvailable(c) ?? validate?.Invoke(c) ?? CommandResult.Ok(), affectedTargets: _ => new[] { 0 }, hidden: true);

        Read("money", _ => Loc.TrF("modui.console.money_current", ModAPI.GetMoney()));
        Read("inspiration", _ => Loc.TrF("modui.console.inspiration", ModAPI.GetInspiration(), ModAPI.GetMaxInspiration()));
        Read("set_speed", c => Loc.TrF("modui.console.speed", c.Game.StudioTimeRate));
        Write("money set", "<amount>", c => {
            float value = c.Value<float>(0);
            ModAPI.SetMoney(value);
            return CommandResult.Ok(Loc.TrF("modui.console.money_set", value));
        }, [finite], c => {
            float previous = ModAPI.GetMoney(), value = c.Value<float>(0);
            return !float.IsFinite(value - previous) ? LegacyInvalid(c, "amount", "/legacy money set <amount>") :
                value == previous ? LegacyNoChange() : null;
        });
        Write("inspiration set", "<amount>", c => {
            ModAPI.SetInspiration(c.Value<float>(0));
            return CommandResult.Ok(Loc.TrF("modui.console.inspiration_set", ModAPI.GetInspiration()));
        }, [finite], c => Math.Min(c.Value<float>(0), ModAPI.GetMaxInspiration()) == ModAPI.GetInspiration() ? LegacyNoChange() : null);
        Write("set_speed set", "<rate>", c => {
            c.Game.SetStudioMultiplier(c.Value<float>(0));
            return CommandResult.Ok(Loc.TrF("modui.console.speed_set", c.Game.StudioTimeRate));
        }, [finite], c => {
            float rate = c.Value<float>(0);
            if (!GameManager.SupportsStudioRate(rate) || c.Game.HasIndustryCampaign && rate < 1)
                return LegacyInvalid(c, "rate", "/legacy set_speed set <rate>");
            return c.Game.StudioTimeRate == rate ? LegacyNoChange() : null;
        });
        Write("add_fans", "<change>", c => {
            int change = (int)c.Value<long>(0);
            ModAPI.AddCasualFans(change);
            return CommandResult.Ok(Loc.TrF("modui.console.fans_added", change));
        }, [Param.Integer("change", int.MinValue, int.MaxValue)], c => {
            int previous = ModAPI.GetCasualFans();
            long next = previous + c.Value<long>(0);
            if (Math.Max(0, next) + ModAPI.GetDiehardFans() > int.MaxValue)
                return LegacyInvalid(c, "change", "/legacy add_fans <change>");
            return Math.Max(0, next) == previous ? LegacyNoChange() : null;
        });
        Write("unlock_tech", "<technology|all>", LegacyUnlockTech, [Param.Text("technology")], ValidateLegacyTech);
        Write("god", "", c => {
            ModAPI.SetMoney(99999999);
            ModAPI.SetInspiration(999);
            ModAPI.SetPlayerTrust(100);
            foreach (var employee in ModAPI.GetAllEmployees()) employee.Fatigue = 0;
            return CommandResult.Ok(Loc.Tr("modui.console.god"));
        }, validate: _ => ModAPI.GetMoney() == 99999999f && ModAPI.GetInspiration() == Math.Min(999, ModAPI.GetMaxInspiration()) &&
            ModAPI.GetPlayerTrust() == 100 && ModAPI.GetAllEmployees().All(employee => employee.Fatigue == 0) ? LegacyNoChange() : null);
    }

    private static CommandResult LegacyAvailable(CommandContext context)
    {
        if (context.Game?.CommandControlledCompanyId != null)
            return Error("legacy_control_active", "Return to your original company before using legacy commands.");
        return context.Game?.HasStudioClock == true ? null : Error("policy_no_career", "Open a career first.");
    }

    private static CommandResult LegacyNoChange() => Error("no_change", "The command would not change anything.");
    private static CommandResult LegacyInvalid(CommandContext c, string name, string usage) =>
        FormatError("invalid_argument", "Invalid argument {0}. Usage: {1}", c.ArgOffset(0), name, usage);

    private static CommandResult ValidateLegacyTech(CommandContext context)
    {
        string id = context.Arg(0);
        var tech = context.Game.GetNodeOrNull<TechManager>("TechManager");
        if (id != "all" && !TechTreeData.AllTech.ContainsKey(id))
            return LegacyInvalid(context, "technology", "/legacy unlock_tech <technology|all>");
        var candidates = id == "all" ? TechTreeData.AllTech.Keys.AsEnumerable() : new[] { id };
        return tech != null && candidates.Any(candidate => !tech.IsResearched(candidate) && tech.ResearchPrerequisitesAvailable(candidate))
            ? null : LegacyNoChange();
    }

    private static CommandResult LegacyUnlockTech(CommandContext context)
    {
        string id = context.Arg(0);
        if (id != "all")
            return ModAPI.TryUnlockTech(id) ? CommandResult.Ok(Loc.TrF("modui.console.tech", id)) : LegacyNoChange();

        int unlocked = 0;
        var remaining = TechTreeData.AllTech.Keys.Where(candidate => !ModAPI.IsTechResearched(candidate)).ToList();
        int pass;
        do
        {
            pass = remaining.RemoveAll(ModAPI.TryUnlockTech);
            unlocked += pass;
        } while (pass > 0);

        if (unlocked == 0) return LegacyNoChange();
        return CommandResult.Ok(remaining.Count == 0 ? Loc.Tr("modui.console.all_tech") : Format("cheat.legacy.tech_unlocked", "Technologies unlocked: {0}", unlocked));
    }
}
