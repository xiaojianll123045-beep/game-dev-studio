using System.Text.Json;
using System.Text.Json.Serialization;

internal sealed class TechAvailabilitySave
{
    internal const string Key = "techAvailability";

    public sealed record Publication(string Id, string CompanyId,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? ReleaseMonth = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Opening = false);
    public sealed record LanguageDeployment(string CompanyId, string Id, [property: JsonRequired] int ReadyMonth);
    public sealed record SystemDeployment(string CompanyId, string Id);

    public FixF11Career LanguageCommerce { get; set; }

    [JsonRequired] public Publication[] Languages { get; set; }
    [JsonRequired] public Publication[] Systems { get; set; }
    [JsonRequired] public LanguageDeployment[] LanguageDeployments { get; set; }
    [JsonRequired] public SystemDeployment[] SystemDeployments { get; set; }

    public string[] OpeningEngineVersions { get; set; }

    public PlatformSdkReceipt[] SdkReceipts { get; set; }
    public PlatformSdkOffer[] SdkOffers { get; set; }

    internal static TechAvailabilityState Read(JsonElement root, int year, int month, int startYear) =>
        TechAvailabilityState.FromSave(root.TryGetProperty(Key, out var tech)
            ? tech.Deserialize<TechAvailabilitySave>() ?? throw Invalid()
            : null, year, month, startYear);

    internal static JsonException Invalid() => new("Invalid techAvailability save state");
}
