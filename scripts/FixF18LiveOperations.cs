using System;
using System.Collections.Generic;
using Godot;

internal static partial class FixF18Rules
{
    internal static bool Competitive(GameProject game) => game.OnlineServices && GameManager.F18CompetitiveGenre(game.Genre);

    internal static double CheatLoss(int coverage) => Rules.UnmanagedCheatLoss +
        (Rules.ManagedCheatLoss - Rules.UnmanagedCheatLoss) * coverage / 100;

    internal static long FairPlayBudget(double mau, int coverage) => mau <= 0 ? 0 :
        (long)Math.Ceiling(mau / Rules.CompetitivePlayersPerReviewer) * Rules.ReviewerCost * coverage / 100;

    internal static long SupportBudget(double mau, int regions) => mau <= 0 ? 0 :
        (long)Math.Ceiling(mau * (1 + Rules.RegionalSupportOverhead * Math.Max(0, regions - 1)) / Rules.PlayersPerSupportPost) * Rules.SupportPostCost;

    internal static long AdvertisingIncome(double dau, double arpu, double intensity) =>
        (long)Math.Max(0, dau * arpu * Math.Clamp(intensity, 0, 1));

    internal static long BaseOperatingCost(float scale) => (long)(ServerData.Balance.OperatingBaseCost + scale * ServerData.Balance.OperatingProjectScaleCost);

    internal static double RetentionLoss(double availability, bool competitive, int coverage) =>
        Rules.ServiceOutageLoss * (1 - availability) + (competitive ? CheatLoss(coverage) * availability : 0);

    internal static (float Dau, float Mau) ProjectActivity(float dau, float mau, int newPlayers) =>
        (dau * .97f + newPlayers * .3f, mau * .98f + newPlayers * .6f);

    internal static double LimitActivity(double fraction, int served, double mau) => mau <= 0 ? fraction :
        Math.Min(fraction, served * Rules.MonthlyPlayersPerSeat / mau);

    internal static double DdosProbability(double baseProbability, bool protectedTitle) =>
        baseProbability * (protectedTitle ? Rules.ProtectedDdosRisk : 1);
}

public partial class LiveOpsSystem
{
    internal sealed record FairPlayPreview(int Coverage, long MonthlyCost, double ExpectedChurn, string Reason);

    internal FairPlayPreview PreviewFairPlay(GameProject game, int coverage)
    {
        if (game == null || !FixF18Rules.Competitive(game) || coverage is < 0 or > 100 ||
            OperatingKey(game) is not string key)
            return new(coverage, 0, 0, Loc.Tr("fix.f18.unavailable"));
        var current = GameMetrics.GetValueOrDefault(key) ?? InitialMetrics(game);
        var quote = Forecast(game, current);
        return new(coverage, FixF18Rules.FairPlayBudget(quote.Mau, coverage), FixF18Rules.CheatLoss(coverage), null);
    }

    internal bool ApplyFairPlay(GameProject game, FairPlayPreview preview)
    {
        if (preview == null || preview.Reason != null || preview != PreviewFairPlay(game, preview.Coverage) ||
            OperatingKey(game) is not string key) return false;
        MetricsFor(key, game).F18FairPlayCoverage = preview.Coverage;
        return true;
    }

    internal int F18LastActivePlayers(GameProject game)
    {
        foreach (var (key, title) in Catalogue())
            if (title == game && GameMetrics.GetValueOrDefault(key) is { LastReceipt.Funded: true } metrics &&
                metrics.LastReceipt.Month == _gm.GameMonth) return metrics.ActivePlayers;
        return 0;
    }

    internal long F18PaidSupport(GameProject game, int month)
    {
        if (game == null || !ModAPI.IsFeatureEnabled(ModAPI.Features.LiveOpsSystem)) return 0;
        foreach (var (key, title) in Catalogue())
            if (title == game && GameMetrics.GetValueOrDefault(key)?.LastReceipt is { Funded: true } r && r.Month == month)
                return r.SupportCost;
        return 0;
    }
}
