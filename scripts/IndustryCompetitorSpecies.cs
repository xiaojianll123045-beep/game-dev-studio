using System.Text.Json.Serialization;

// Species names are the scenario and save keys. The explicit values are the old numeric save IDs.
[JsonConverter(typeof(JsonStringEnumConverter<CompetitorSpecies>))]
public enum CompetitorSpecies
{
    PERF_HARDWARE_JUNKIE = 0,
    BLUE_OCEAN_TOYMASTER = 1,
    ECOSYSTEM_HEGEMON = 2,
    IDM_SILICON_TITAN = 3,
    PURE_FOUNDRY_GIANT = 4,
    FAST_FOLLOWER_CLONER = 5,
    PURE_IP_NPE = 6,
}

internal static class CompetitorSpeciesIdentity
{
    // Used only to establish a missing board. An existing board owns the saved identity.
    internal static CompetitorSpecies FromLegacyProfile(string type, string asset) => (type, asset) switch {
        ("silicon", "foundry") => CompetitorSpecies.IDM_SILICON_TITAN,
        (_, "foundry") => CompetitorSpecies.PURE_FOUNDRY_GIANT,
        (_, "npe" or "pure_ip") or (null, "patent") => CompetitorSpecies.PURE_IP_NPE,
        ("silicon", _) => CompetitorSpecies.PERF_HARDWARE_JUNKIE,
        ("toys", _) => CompetitorSpecies.BLUE_OCEAN_TOYMASTER,
        ("follower", _) => CompetitorSpecies.FAST_FOLLOWER_CLONER,
        _ => CompetitorSpecies.ECOSYSTEM_HEGEMON
    };
}
