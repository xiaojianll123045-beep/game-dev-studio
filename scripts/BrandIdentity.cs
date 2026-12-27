using System;

internal sealed record CompanyBrand(string OriginalName, string TranslatedName, uint LogoSeed, uint? BinaryNameId,
    BrandLogoParameters Logo);

internal static class CompanyBrandIdentity
{
    internal static int Generate(string stableKey, string region, ulong worldSeed, Func<int, bool> combinationUsed) =>
        BrandNameCodec.Generate(stableKey, OriginalLocale(region), unchecked((int)(worldSeed ^ (worldSeed >> 32))), combinationUsed);

    private static string OriginalLocale(string region) => region switch
    {
        "EA" => "zh",
        "CAM" or "CAR" => "es_419",
        "SAM" => "pt_BR",
        "CAS" => "ru",
        "WAS" or "NAF" => "ar",
        _ => "en"
    };

    internal static CompanyBrand Create(string key, string oldName, int code)
    {
        oldName ??= "";
        key = string.IsNullOrEmpty(key) ? oldName : key;
        if (BrandNameCodec.CombinationIndex(code) < 0) code = 0;
        string original = BrandNameCodec.Original(code);
        if (string.IsNullOrEmpty(original)) original = oldName;
        string translated = BrandNameCodec.Translated(code, Loc.CurrentLangCode);
        if (string.IsNullOrEmpty(translated)) translated = original;
        return new(original, translated, LogoSeed(key, code), code == 0 ? null : (uint)code, BrandNameCodec.Logo(code, key));
    }

    private static uint LogoSeed(string key, int code)
    {
        if (code > 0) return (uint)code;
        uint hash = 2166136261u;
        foreach (char character in key) hash = unchecked((hash ^ character) * 16777619u);
        return hash | 0x80000000u;
    }
}

public partial class GameManager
{
    // Localization is read on demand. The register key and the legacy studio alias are immutable.
    internal CompanyBrand GetCompanyBrand(string companyKey, string originalName)
    {
        int code = HasIndustryCampaign && !string.IsNullOrEmpty(companyKey) && companyKey != PlayerTechCompany
            ? Industry.CompanyRegister.FindBrand(companyKey) : 0;
        return CompanyBrandIdentity.Create(companyKey, originalName, code);
    }

    internal CompanyBrand GetCompanyBrand(AIStudio studio) =>
        GetCompanyBrand(IndustryReplay.StudioKey(studio?.Name), studio?.Name);

    internal void RecordGeneratedCompanyBrand(string registeredKey, string identityKey, string region)
    {
        if (!HasIndustryCampaign) return;
        var register = Industry.CompanyRegister;
        if (register.FindBrand(registeredKey) != 0) return;
        ulong seed = AnnualHistory?.WorldSeed ?? Industry.Replay?.Seed ?? 0UL;
        register.RecordBrand(registeredKey, CompanyBrandIdentity.Generate(identityKey, region, seed, register.HasBrandCombination));
    }
}
