using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;

public partial class CompetitorAI
{
    private string FoundingStudioName(int index, HashSet<string> used)
    {
        // Localized catalogs differ in size. Collisions and formatting only consume this studio's private sampler.
        using var names = IndustryReplay.GodotStream("rival-names");
        string name;
        int attempts = 0;
        do { name = RandomChineseName(names); } while (used.Contains(name) && ++attempts < 100);
        while (!used.Add(name)) name += (index + 1).ToString(CultureInfo.InvariantCulture);
        string founderKey = "rival/" + index.ToString(CultureInfo.InvariantCulture);
        if (_gm.ReplayStreams is {} streams)
            streams.StudioKeys.Add(name, founderKey);
        // The private name sampler and its legacy alias still drive the same economic references.
        _gm.RecordGeneratedCompanyBrand(IndustryReplay.StudioKey(name), founderKey, null);
        return name;
    }
}
