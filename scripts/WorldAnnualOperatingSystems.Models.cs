using System;

public sealed record AnnualIsa(string IsaId, string Name, string PublisherId, bool PublicStandard,
    DateOnly AvailableOn, int WordBits);
public sealed record AnnualOsFamily(string SystemId, string PublisherId, string Name, string License, string Positioning);
public sealed record AnnualOsVersion(string SystemId, int Major, DateOnly ReleasedOn, DateOnly SupportEndsOn, AnnualOsPort[] Ports);
public sealed record AnnualOsPort(string IsaId, DateOnly CompletedOn, string[] CapabilityTechIds,
    string[] LanguageIds, string[] EngineVersionIds);
public sealed record AnnualOemAgreement(string OemId, string SystemId, int Major, string IsaId,
    DateOnly EffectiveFrom, DateOnly EffectiveUntil, decimal Royalty);
// Institutional is a channel discriminator. Bare hardware has a null SystemId and Major = 0.
public sealed record AnnualInstallation(string HardwareId, string RegionId, bool Institutional, string SystemId, int Major, long Units);
public sealed record AnnualPlatformTarget(string SystemId, int Major, string IsaId);
public sealed record AnnualOperatingSystems(AnnualIsa[] Isas, AnnualOsFamily[] Families, AnnualOsVersion[] Versions,
    AnnualOemAgreement[] Agreements, AnnualInstallation[] Installations);
