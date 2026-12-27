#if DM_OPENING_PROBE
using System;
using System.Linq;
using System.Text.Json;

internal static class OpeningProbe
{
    private const ulong Seed = 3719;
    private static readonly DmCohortOpeningSource Pc = new("NA", "PC", "OS", "", 1, -6, false, 8);
    private static readonly DmCohortOpeningSource ConsoleDevice = new("NA", "Console", "BALLY", "", 0, -4, true, 6);
    private static readonly DmCohortOpeningSource NamibiaPc = new("SAF", "PC", "OS", "", 1, -6, false, 2);

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private static DmCohortGroup Group(string key, string economy, long count) => new()
    {
        Id = key, EconomyId = economy, ClassId = "1", Layers = [new() { Id = key, Count = count, WalletMinor = 20 }]
    };

    private static void SeedAssets(DmCohortState state, bool reverse = false)
    {
        DmCohortGroup[] groups = [Group("a", "USA", 4), Group("b", "CAN", 5), Group("c", "NAM", 3)];
        DmCohortOpeningSource[] sources = [Pc, ConsoleDevice, NamibiaPc];
        DmCohortService.SeedOpeningAssets(state, reverse ? groups.Reverse() : groups,
            group => group.EconomyId == "NAM" ? "SAF" : "NA", reverse ? sources.Reverse() : sources, Seed);
    }

    private static long Owned(DmCohortState state, DmCohortOpeningSource source) => state.Groups.SelectMany(g => g.Layers)
        .Where(layer => layer.Devices.ContainsKey(source.Id)).Sum(layer => layer.Count);

    private static void Main()
    {
        CheckCountryUnits();
        CountryFundingProbe.Verify();
        var direct = new DmCohortState();
        SeedAssets(direct);
        DmCohortService.Validate(direct, 0);
        var initial = JsonSerializer.Serialize(direct);
        var loaded = JsonSerializer.Deserialize<DmCohortState>(initial);
        DmCohortService.Validate(loaded, 0);
        SeedAssets(loaded);
        var reordered = new DmCohortState();
        SeedAssets(reordered, true);
        Require(initial == JsonSerializer.Serialize(loaded) && initial == JsonSerializer.Serialize(reordered),
            "M0 restore, repeated initialization and input order");
        Require(direct.OpeningHouseholdsVersion == 1 && direct.Groups.Sum(g => g.Count) == 12 &&
            Owned(direct, Pc) + Owned(direct, ConsoleDevice) == 9 && Owned(direct, NamibiaPc) == 2, "Population and separate regions");
        Require(direct.Groups.SelectMany(g => g.Layers).All(layer => layer.Devices.Count <= 1 && layer.Entitlements.Count == 0),
            "One historical device slot per buyer and no retroactive license");
        Require(direct.Groups.SelectMany(g => g.Layers).Any(layer => layer.Devices.Values.Any(d => d.BallyBasicReady && d.OpeningPurchaseMonth == -4)),
            "Compatibility and vintage survive allocation");

        DmCohortOpeningSource[] current = [Pc with { Units = 4 }, ConsoleDevice with { Units = 3 }, NamibiaPc with { Units = 1 }];
        DmCohortService.AgeOpeningAssets(direct, 1, current, Seed);
        DmCohortService.AgeOpeningAssets(loaded, 1, current.Reverse(), Seed);
        DmCohortService.Validate(loaded, 1);
        Require(JsonSerializer.Serialize(direct) == JsonSerializer.Serialize(loaded), "M1 direct and M0-restored paths agree");
        Require(direct.Groups.Sum(g => g.Count) == 12 && direct.Groups.SelectMany(g => g.Layers).Sum(l => l.Count * l.WalletMinor) == 240,
            "Retirement preserves population and balances");
        Require(Owned(direct, Pc) == direct.OpeningAllocations[Pc.Id].AssignedUnits / 2 && Owned(direct, NamibiaPc) == 1,
            "Retirement apportions per source, including a source with the same system in another region");
        long anonymousPc = DmCohortService.AnonymouslyInstalledUnits(direct.Groups.Where(g => g.EconomyId != "NAM"),
            [new("PC", "OS", "", 1, 4, OpeningSourceId: Pc.Id)], "PC", "OS", "", 1);
        Require(anonymousPc + Owned(direct, Pc) == 4, "System without hardware ID is subtracted from matching regional coverage");
        var sameMonth = JsonSerializer.Serialize(direct);
        DmCohortService.AgeOpeningAssets(direct, 1, [], Seed);
        Require(JsonSerializer.Serialize(direct) == sameMonth, "Month replay leaves allocations intact");

        var legacy = JsonSerializer.Deserialize<DmCohortState>("{}");
        legacy.Groups.Add(Group("legacy", "USA", 7));
        DmCohortService.AgeOpeningAssets(legacy, 1, current, Seed);
        DmCohortService.Validate(legacy, 1);
        Require(legacy.OpeningHouseholdsVersion == 0 && legacy.OpeningDevicesAsOfMonth == -1 &&
            Owned(legacy, Pc) == 0 && DmCohortService.AnonymouslyInstalledUnits(legacy.Groups,
                [new("PC", "OS", "", 1, 4)], "PC", "OS", "", 1) == 4, "Legacy stock remains anonymous");
        CapabilityAndInstallation();
        System.Console.WriteLine("dm_opening PASS");
    }

    private static void CheckCountryUnits()
    {
        foreach (var (people, size, full, remainder) in new (long, long, long, long)[]
        { (0, 100, 0, 0), (99, 100, 0, 99), (9999, 100, 99, 99), (10000, 1000, 10, 0),
            (10001, 1000, 10, 1), (99999, 1000, 99, 999), (100000, 10000, 10, 0), (1000001, 100000, 10, 1) })
        {
            var partition = DmCountryUnits.Partition(people, DmCountryUnits.NominalSize(people));
            Require(partition == new DmCountryUnitPartition(size, full, remainder) &&
                partition.FullUnits * partition.UnitSize + partition.Remainder == people, "Country partition boundary " + people);
        }
        var first = DmCountryUnits.AdvanceTier(null, 0, 9999);
        var crossing = DmCountryUnits.AdvanceTier(first, 1, 10001);
        var passing = DmCountryUnits.AdvanceTier(crossing, 2, 10001);
        Require(crossing.EffectiveSize == 100 && crossing.CandidateSize == 1000 && passing.EffectiveSize == 1000 &&
            DmCountryUnits.AdvanceTier(passing, 2, 10001) == passing, "Tier change and same-month replay");
        Console.WriteLine("PASS country tier boundaries and remainders");
    }

    private static void CapabilityAndInstallation()
    {
        var basic = ConsoleDevice with { HardwareId = "same-model", Units = 4 };
        var bare = basic with { BallyBasicReady = false, Units = 6 };
        var state = new DmCohortState();
        DmCohortService.SeedOpeningAssets(state, [Group("mixed", "USA", 12)], _ => "NA", [basic, bare], Seed);
        var group = state.Groups.Single();
        var installed = group.Layers.Single(l => l.Devices.ContainsKey(basic.Id));
        var asset = installed.Devices[basic.Id];
        installed.Devices[basic.Id] = asset with { SystemId = "installed-OS", SystemMajor = 2 };
        var loaded = JsonSerializer.Deserialize<DmCohortState>(JsonSerializer.Serialize(state));
        DmCohortDeviceCoverage[] coverage = [
            new("Console", "BALLY", "same-model", 0, 4, true, basic.Id),
            new("Console", "BALLY", "same-model", 0, 6, false, bare.Id)];
        long Anonymous(DmCohortState world, DmCohortDeviceCoverage[] rows, bool? ready) =>
            DmCohortService.AnonymouslyInstalledUnits(world.Groups, rows, "Console", "BALLY", "same-model", 0, ready);
        Require(Anonymous(loaded, coverage, true) == 0 && Anonymous(loaded, coverage, false) == 0 &&
            Anonymous(loaded, coverage, null) + Owned(loaded, basic) + Owned(loaded, bare) == 10,
            "Changing installed system does not duplicate opening units after restore");
        var untouchedLegacy = new DmCohortState { Groups = [Group("old", "USA", 12)] };
        Require(Anonymous(untouchedLegacy, coverage, true) == 4 && Anonymous(untouchedLegacy, coverage, false) == 6,
            "Anonymous bare devices cannot supply BASIC compatibility");
        DmCohortOpeningSource[] aged = [basic with { Units = 2 }, bare with { Units = 3 }];
        DmCohortService.AgeOpeningAssets(state, 1, aged, Seed);
        DmCohortService.AgeOpeningAssets(loaded, 1, aged, Seed);
        DmCohortService.Validate(loaded, 1);
        coverage = [coverage[0] with { Units = 2 }, coverage[1] with { Units = 3 }];
        Require(JsonSerializer.Serialize(state) == JsonSerializer.Serialize(loaded) &&
            Owned(loaded, basic) == 2 && Owned(loaded, bare) == 3 && Anonymous(loaded, coverage, null) == 0,
            "Installed devices age by origin and preserve total stock through the next month");
    }
}
#endif
