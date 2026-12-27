#if DEBUG
using Godot;
using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;

public partial class DmSoftwareProbe : JointCareer
{
    public override async void _Ready()
    {
        try
        {
            string workspace = Path.GetFullPath(ProjectSettings.GlobalizePath("res://.godot/dm-software-qa/"));
            string profile = Path.GetFullPath(ProjectSettings.GlobalizePath("user://"));
            if (!profile.StartsWith(Path.TrimEndingDirectorySeparator(workspace) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                OS.GetEnvironment("GDT_QA_NO_STEAM") != "1" || !SteamManager.QaIsolationActive || SteamManager.Initialized)
                throw new InvalidOperationException($"Isolated profile required: {profile}");
            await RunDmSoftwareProbe();
            GD.Print("DM_SOFTWARE_PASS");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr("DM_SOFTWARE_FAIL " + error);
            GetTree().Quit(1);
        }
    }
}

public partial class JointCareer
{
    internal async Task RunDmSoftwareProbe()
    {
        seed = 1211;
        profile = ProjectSettings.GlobalizePath("user://");
        GlobalSettings.EnsureLoaded();
        GlobalSettings.Language = Array.IndexOf(Loc.LangNames, "en");
        Loc.Init();
        Loc.SetLang(GlobalSettings.Language);
        int failures = 0;
        await RunCase("dm-b04-natural", "NATURAL", () => game.RunDmB04NaturalProbe());
        await RunCase("dm-b04-small", "SMALL", () => game.RunDmB04NaturalProbe(small: true));
        await RunCase("dm-b04", "B04", () => game.RunDmB04Probe());
        await RunCase("dm-f12", "F12", () => game.RunDmF12Probe());
        await RunCase("dm-f12-legacy-enterprise", "ENTERPRISE", () => game.RunBareOsStockCase(false, true, 100_000, 7_900_000));
        if (failures > 0) throw new InvalidOperationException($"{failures} software regression groups failed");

        async Task RunCase(string branch, string marker, Func<object> probe)
        {
            try
            {
                await Open(branch, careerYear: 2010);
                GD.Print($"DM_SOFTWARE_{marker} " + JsonSerializer.Serialize(probe()));
            }
            catch (Exception error)
            {
                failures++;
                GD.PrintErr($"DM_SOFTWARE_{marker}_FAIL " + error);
            }
        }
    }
}
#endif
