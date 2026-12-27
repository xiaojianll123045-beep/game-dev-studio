using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public static partial class BlackSwanManager
{
    private sealed record SwanBalance(float PlatformSpeed, float PlatformFatigue, float KeepStaffSatisfaction,
        float LayoffReputationLoss, float RetroFastMonths, float RetroPolishedMonths, float RetroPolishedScore,
        float RetroBaselineSales, float RetroFastSales, float RetroPolishedSales, float AiBaselineSpeed,
        float AiAdoptionSpeed, float AiTrialSpeed, float AiAdoptionDebt, float AiUnmanagedDebt,
        int PiracyDrmCost, float PiracyCommunityFanGrowth, float IndieMarketSales, float IndieDeliverySpeed,
        float IndieMaximumScale);

    private static readonly Lazy<SwanBalance> SwanRules = new(() => JsonSerializer.Deserialize<SwanBalance>(
        FileAccess.GetFileAsString("res://scripts/story_events/black_swan.json")));

    private static bool Retro(GameProject project) => project?.EquippedComponents?.Contains("pixel_art") == true;
    internal static float IndieScale => SwanRules.Value.IndieMaximumScale;
    internal static bool IsIndieProject(GameProject project) => project != null && project.Scale <= IndieScale;

    private const string PlatformMarketMask = "platform_boom_market";
    private static void RecordPlatformBoomMarkets(GameManager game, BlackSwanEvent evt)
    {
        int mask = (game.HasBlackSwanPlatformMarket(Platform.Console) ? 1 : 0) |
            (game.HasBlackSwanPlatformMarket(Platform.Mobile) ? 2 : 0);
        evt.ActiveModifiers[PlatformMarketMask] = mask;
    }

    private static bool NewPlatform(BlackSwanEvent evt, GameProject project)
    {
        int platform = project?.Platform switch { Platform.Console => 1, Platform.Mobile => 2, _ => 0 };
        // Older active events did not store the qualified markets.
        int markets = evt.ActiveModifiers.TryGetValue(PlatformMarketMask, out float mask) ? (int)mask : 3;
        return (markets & platform) != 0;
    }
    private static int Chosen(BlackSwanEvent evt) => evt.PlayerResponded ? evt.PlayerChoice : 2;

    internal static float ProductionSpeed(GameProject project)
    {
        var b = SwanRules.Value;
        float speed = 1;
        foreach (var evt in ActiveEvents)
            speed *= (evt.Id, Chosen(evt)) switch
            {
                ("platform_boom", 0) when NewPlatform(evt, project) => b.PlatformSpeed,
                ("genre_revival", 0) when Retro(project) => 1 / b.RetroFastMonths,
                ("genre_revival", 1) when Retro(project) => 1 / b.RetroPolishedMonths,
                ("tech_leap", 0) => b.AiAdoptionSpeed,
                ("tech_leap", 1) => b.AiTrialSpeed,
                ("tech_leap", _) => b.AiBaselineSpeed,
                ("indie_spring", 0) => b.IndieDeliverySpeed,
                _ => 1,
            };
        return speed;
    }

    internal static float ResearchSpeed() => ProductionSpeed(null) / ActiveEvents.Where(evt => evt.Id == "indie_spring" && Chosen(evt) == 0)
        .Aggregate(1f, (factor, _) => factor * SwanRules.Value.IndieDeliverySpeed);

    internal static float ProductionDebtGrowth() => ActiveEvents.Where(evt => evt.Id == "tech_leap")
        .Aggregate(1f, (factor, evt) => factor * (Chosen(evt) switch
        {
            0 => SwanRules.Value.AiAdoptionDebt,
            1 => 1,
            _ => SwanRules.Value.AiUnmanagedDebt
        }));

    internal static float ReviewBonus(GameProject project) => Retro(project) && ActiveEvents.Any(evt => evt.Id == "genre_revival" && Chosen(evt) == 1)
        ? SwanRules.Value.RetroPolishedScore : 0;

    internal static float FanGrowth() => ActiveEvents.Any(evt => evt.Id == "piracy_wave" && Chosen(evt) == 1)
        ? SwanRules.Value.PiracyCommunityFanGrowth : 1;

    private static float TemplateSales(BlackSwanEvent evt, GameProject project) => (evt.Id, Chosen(evt)) switch
    {
        ("genre_revival", 0) when Retro(project) => SwanRules.Value.RetroFastSales,
        ("genre_revival", 1) when Retro(project) => SwanRules.Value.RetroPolishedSales,
        ("genre_revival", _) when Retro(project) => SwanRules.Value.RetroBaselineSales,
        ("indie_spring", not 1) when IsIndieProject(project) => SwanRules.Value.IndieMarketSales,
        _ => 1,
    };

    private static bool TryTemplateResponse(GameManager game, BlackSwanEvent evt, int choice, Team selectedTeam)
    {
        var b = SwanRules.Value;
        switch (evt.Id, choice)
        {
            case ("platform_boom", 0):
                var teams = Services.TeamManager.Teams.Where(t => t.Task == TeamTask.DevelopGame && NewPlatform(evt, t.CurrentProject)).ToArray();
                if (teams.Length == 0) return false;
                foreach (var person in teams.SelectMany(t => t.Members).Distinct())
                    person.Fatigue = Mathf.Min(100, person.Fatigue + b.PlatformFatigue);
                return true;
            case ("economic_crisis", 1):
                foreach (var person in Services.EmployeeManager.Employees.Where(e => !e.IsFounder))
                    person.Satisfaction = Mathf.Min(100, person.Satisfaction + b.KeepStaffSatisfaction);
                return true;
            case ("piracy_wave", 0):
                return game.ResMgr.SpendMoney(b.PiracyDrmCost, "crisis");
            case ("indie_spring", 0):
                if (selectedTeam == null || Services.TeamManager.Teams.Count < 2 || !Services.TeamManager.Teams.Contains(selectedTeam)) return false;
                Services.TeamManager.DisbandTeam(selectedTeam);
                return true;
            default:
                return true;
        }
    }

    private static string PlatformResponsePreview() => $"{Loc.Tr("ui.progress")} +{SwanRules.Value.PlatformSpeed - 1:P0} · " +
        Loc.TrF("development.employee.fatigue", SwanRules.Value.PlatformFatigue);
}
