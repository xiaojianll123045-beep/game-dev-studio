using System;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Godot;

public partial class IndustryCampaignData
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IndustryReplayState Replay { get; set; }
}

public partial class GameManager
{
    // Set on the packed scene instance before AddChild. Child _Ready methods draw the founding roster.
    internal void SetIndustryReplaySeed(ulong seed)
    {
        if (IsInsideTree()) throw new InvalidOperationException("Set the campaign seed before entering the tree");
        Industry.Replay = new() { Seed = seed };
    }
    internal IndustryReplayState ReplayStreams => HasIndustryCampaign && !GlobalSettings.MultiplayerCareerSaves ? Industry.Replay : null;
    public override void _Notification(int what)
    {
        if (what == NotificationEnterTree) {
            Industry.Replay ??= new() { Seed = GlobalSettings.NewGame && !GlobalSettings.LoadGame && !GlobalSettings.MultiplayerCareerSaves
                ? WorldAnnualCacheStore.GetOrCreateDefaultWorldSeed()
                : BinaryPrimitives.ReadUInt64LittleEndian(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8)) };
            IndustryReplay.Attach(this);
            if (GlobalSettings.NewGame && !GlobalSettings.LoadGame && ReplayStreams != null) BlackSwanManager.ResetReplay();
        } else if (what == NotificationExitTree) IndustryReplay.Detach(this);
    }
    internal string IndustryWorldHash() => IndustryReplayWorld.Hash(WriteReplayJsonUtf8);
}

internal static class IndustryReplay
{
    // Model callbacks run on the scene thread. Unrelated threads and retired scenes have no stream.
    [ThreadStatic] private static GameManager game;
    [ThreadStatic] private static IndustryReplayState scratch;
    internal static void Attach(GameManager manager) => game = manager;
    internal static void Detach(GameManager manager) { if (game == manager) game = null; }
    private static IndustryReplayState Current => scratch ?? game?.ReplayStreams;
    internal static string StudioKey(string name) => game?.AnnualHandoffStudioKey(name) ??
        (game?.ReplayStreams?.StudioKeys.TryGetValue(name ?? "", out var key) == true ? key : name);
    internal static Random For(string lane) => (Random)Current?.Get(lane) ?? Random.Shared;
    internal static Godot.RandomNumberGenerator GodotStream(string lane) => Current is {} state ?
        new() { Seed = state.Get(lane).Word() } : new();
    internal static int PublicTalentRoll(int bound) =>
        Current is {} state ? state.Get("public-talent-rolls").Next(bound) : System.Security.Cryptography.RandomNumberGenerator.GetInt32(bound);
    // Outside a single-player campaign the public draw uses its original shared Godot sampler for the name and skills.
    internal static Godot.RandomNumberGenerator RecruitNameStream(bool publicDraw) =>
        publicDraw && Current == null ? null : GodotStream(publicDraw ? "public-talent-names" : "recruit-names");
    internal static Guid Id(string kind)
    {
        if (Current is not {} state) return Guid.NewGuid();
        Span<byte> bytes = stackalloc byte[16];
        state.Get("id/" + kind).NextBytes(bytes);
        bytes[7] = (byte)((bytes[7] & 15) | 64);
        bytes[8] = (byte)((bytes[8] & 63) | 128);
        return new Guid(bytes);
    }
    internal static IndustryReplayState Migrate(JsonElement root)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(root.GetRawText()));
        return new() { Seed = BinaryPrimitives.ReadUInt64LittleEndian(bytes) };
    }
    // Constructors and legacy defaults during validation/rehydration must never consume live draws.
    internal readonly struct Detached : IDisposable
    {
        private readonly IndustryReplayState prior;
        internal Detached(ulong seed) { prior = scratch; scratch = new() { Seed = seed }; }
        public void Dispose() => scratch = prior;
    }
}
