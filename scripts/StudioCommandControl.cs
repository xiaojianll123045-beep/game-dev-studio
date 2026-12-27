internal static partial class StudioCommands
{
    static partial void RegisterControl(Registry registry)
    {
        registry.Add("control", "<company>", ControlCompany, [TargetParameter("company")], mutates: true,
            validate: context => ValidateControlCompany(context, out _),
            affectedTargets: context => ResolveSingleTarget(context, 0, out int id).Success &&
                context.Game.CanCommandControl(id) ? new[] { id } : System.Array.Empty<int>());
        registry.Add("return", "", ReturnCompany, mutates: true,
            validate: context => context.Game.CommandControlledCompanyId.HasValue ? CommandResult.Ok() : InactiveControl(),
            affectedTargets: context => context.Game.CommandControlledCompanyId is int id ? new[] { id } : System.Array.Empty<int>());
    }

    private static int SampleControlTarget(GameManager game)
    {
        if (game == null) return 0;
        foreach (var company in game.CheatCompanyRows())
            if (company.Id > 0 && game.CanCommandControl(company.Id)) return company.Id;
        return 0;
    }

    private static CommandResult ValidateControlCompany(CommandContext context, out int id)
    {
        var result = ResolveSingleTarget(context, 0, out id);
        if (!result.Success) return result;
        return context.Game.CanCommandControl(id) ? result : UnavailableControl(context);
    }

    private static CommandResult ControlCompany(CommandContext context)
    {
        var target = ResolveSingleTarget(context, 0, out int id);
        if (!target.Success) return target;
        if (!context.Game.TryCommandControl(id, out var name)) return UnavailableControl(context);
        return CommandResult.Ok(Loc.TrF("cheat.control.engaged", name, id));
    }

    private static CommandResult ReturnCompany(CommandContext context) => context.Game.TryReturnCommandControl()
        ? CommandResult.Ok(Loc.Tr("cheat.control.returned"))
        : InactiveControl();

    private static CommandResult InactiveControl() => CommandResult.Fail("control_inactive", Loc.Tr("cheat.control.inactive"));

    private static CommandResult UnavailableControl(CommandContext context) =>
        CommandResult.Fail("control_unavailable", Loc.Tr("cheat.control.unavailable"), context.ArgOffset(0));
}
