using Godot.Collections;

public partial class ModBridge
{
    public int world_snapshot_api_version() => ModAPI.WorldSnapshotApiVersion;
    public string[] world_snapshot_domains() => ModAPI.GetWorldSnapshotDomains();
    public Dictionary world_snapshot(string domain) => world_snapshot(domain, "");
    public Dictionary world_snapshot(string domain, string subject_id) =>
        ModWorldSnapshots.Read(_gm, domain, subject_id);
}

public static partial class ModAPI
{
    public const int WorldSnapshotApiVersion = 1;
    public static string[] GetWorldSnapshotDomains() => ModWorldSnapshots.Domains();
    public static Dictionary GetWorldSnapshot(string domain, string subjectId = "") =>
        ModWorldSnapshots.Read(_gm, domain, subjectId);
}
