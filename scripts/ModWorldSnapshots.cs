using Godot;
using Godot.Collections;

internal readonly record struct ModWorldRead(string Status, string Source = "", int Month = 0,
    Dictionary Data = null, int DataSchema = 1)
{
    internal static ModWorldRead Ok(string source, int month, Dictionary data, int dataSchema = 1) =>
        new("ok", source, month, data, dataSchema);
    internal static ModWorldRead Unavailable => new("unavailable");
    internal static ModWorldRead NotReady => new("not_ready");
    internal static ModWorldRead NotFound => new("not_found");
}

internal static class ModWorldSnapshots
{
    private static readonly string[] DomainIds = ["basic_insurance", "building_preset", "career_calendar", "climate",
        "economy", "insurance", "opening", "workstation", "world_tech"];

    internal static string[] Domains() => (string[])DomainIds.Clone();

    internal static Dictionary Read(GameManager game, string domain, string subjectId)
    {
        domain ??= "";
        subjectId ??= "";
        var result = ModWorldRead.NotReady;
        if (System.Array.IndexOf(DomainIds, domain) < 0)
            result = new("unknown_domain");
        else if (game != null && GodotObject.IsInstanceValid(game) && game.IsInsideTree() && !game.IsQueuedForDeletion())
            result = game.ReadModWorldSnapshot(domain, subjectId);
        var reply = new Dictionary
        {
            ["schema"] = ModAPI.WorldSnapshotApiVersion,
            ["domain"] = domain,
            ["subject_id"] = subjectId,
            ["status"] = result.Status
        };
        if (result.Status == "ok")
        {
            reply["source"] = result.Source;
            reply["month"] = result.Month;
            reply["data_schema"] = result.DataSchema;
            reply["data"] = result.Data.Duplicate(true);
        }
        return reply;
    }
}
