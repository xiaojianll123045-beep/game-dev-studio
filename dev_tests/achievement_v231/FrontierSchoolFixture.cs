using System;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    internal void AssertFrontierSchoolContract(bool finalSchool)
    {
        const string baseline = "user://qa-frontier-school-start.json";
        void Check(bool condition, string detail)
        {
            if (!condition) throw new InvalidOperationException("Frontier school: " + detail);
        }

        string[] ReadSchools()
        {
            string path = Godot.ProjectSettings.GlobalizePath("user://player_profile.json");
            using var profile = JsonDocument.Parse(System.IO.File.ReadAllText(path));
            return profile.RootElement.GetProperty("achievement_v231").GetProperty("completed_schools")
                .EnumerateArray().Select(row => row.GetString()).ToArray();
        }

        int last = FrontierSchoolIds.Length - 1;
        if (!finalSchool) Check(SaveGame(baseline), "save a career before the ceremony");
        else Check(ReadSchools().SequenceEqual(FrontierSchoolIds.Take(last)) &&
            !AchievementV231Progress.IsUnlocked(AchievementV231Progress.SixPathsId), "first five schools survive process restart");
        for (int i = finalSchool ? last : 0; i < (finalSchool ? last + 1 : last); i++)
        {
            string school = FrontierSchoolIds[i];
            Check(LoadGame(baseline), "open a separate career branch for " + school);
            Check(Frontiers.SchoolsCompleted.Count == 0, "each career starts with an empty completion list");
            if (school is "indie" or "value" or "integrated")
                _devMgr.CompletedProjects.Add(new()
                {
                    Name = "QA profitable original", IsReleased = true, Revenue = 100_000, DevelopmentCost = 10_000,
                    PublishedReviewScore = 90, Sales = 2000
                });
            if (school is "foundry" or "integrated")
            {
                IndustryTech.ProcessMaturity = 80;
                Frontiers.FoundryReceipts = 1_000_000;
            }
            if (school == "tools")
            {
                IndustryTech.CompilerMaturity = 75;
                IndustryTech.TotalRoyalties = 1_000_000;
            }
            if (school == "store")
            {
                Distribution.Platform = "open";
                Distribution.Accounts = 10_000;
                Distribution.Trials["store"] = new() { Pioneer = "qa", Started = GameMonth, Joined = GameMonth, LastOperated = GameMonth };
            }
            if (school is "value" or "integrated")
                Hardware.Products.Add(new()
                {
                    Id = 1, Name = "QA shipped device", LaunchMonth = GameMonth,
                    Blueprint = new() { Form = school == "value" ? IndustryDevice.Handheld : IndustryDevice.Home,
                        Price = 50, Asic = school == "integrated" },
                    PlayerUnits = 20_000, ShippedUnits = 20_000
                });
            if (school == "integrated") IndustryTech.ToolchainFlagships = 3;

            string wall = school == "value" ? "memory" : "silicon";
            if (school == "value")
            {
                var device = Hardware.Products[^1];
                _devMgr.CompletedProjects[^1].Blueprint = new()
                {
                    Target = new(device.Id, "qa", 0, device.Name, default, device.Blueprint,
                        GameMonth, GameMonth, 1, 4096, 4096, 2048, 30, 1, 0)
                };
            }
            Frontiers.Active = wall;
            Frontiers.Projects[wall] = new()
            {
                Route = wall == "memory" ? "pim" : "carbon", Stage = IndustryFrontierStage.Validation,
                Validation = FrontierConfig.CommercialYield, Lots = 1, Accepted = 1
            };
            Check(ShipIndustryFrontier(wall) && Frontiers.School == school,
                "real production and signed ceremony classify " + school + " (got " + Frontiers.School + ")");
            Check(Frontiers.SchoolsCompleted.SetEquals(new[] { school }) &&
                ReadSchools().SequenceEqual(FrontierSchoolIds.Take(i + 1)), "only the profile accumulates distinct schools");
            Check(AchievementV231Progress.IsUnlocked(AchievementV231Progress.SixPathsId) == (i == FrontierSchoolIds.Length - 1),
                "six paths unlocks on the sixth distinct ceremony only");
            Check(!CompleteIndustryChronicle() && SaveGame("user://qa-frontier-school-" + school + ".json"),
                "a signed career cannot certify a second ceremony");
        }
        Godot.GD.Print(finalSchool ? "FRONTIER_SCHOOL_CONTRACT_PASS" : "FRONTIER_SCHOOL_FIRST_FIVE_PASS");
    }
}
