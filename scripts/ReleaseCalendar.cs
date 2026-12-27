using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>档期窗口</summary>
public struct ReleaseSlot
{
    public int Month;
    public string SeasonKey;
    public float SalesMultiplier;
    public int CompetitorCount;
    public float MarketingCostMultiplier;
}

internal sealed record PublicGameReleaseSlot(int Month, string Studio, string Title, GameGenre Genre);
internal sealed record GameReleaseWindowQuote(ReleaseSlot Slot, PublicGameReleaseSlot[] Announced, double ForecastMultiplier);

/// <summary>档期战争系统——日历+撞档</summary>
public partial class ReleaseCalendar : Node
{
    private GameManager _gm;
    private CompetitorAI _compAI;
    private GameDevManager _devMgr;

    // 已知的AI档期
    public List<(int month, string studio, string game, float score)> CompetitorSlots { get; private set; } = new();

    public override void _Ready()
    {
        _gm = GetNode<GameManager>("..");
        _compAI = _gm.GetNode<CompetitorAI>("CompetitorAI");
        _devMgr = _gm.GetNode<GameDevManager>("GameDevManager");
    }

    /// <summary>获取某月的档期信息</summary>
    public ReleaseSlot GetSlot(int month)
    {
        int m = month % 12;
        string season;
        float mult;
        float costMult;

        if (m >= 10) // 11-12月 圣诞
        { season = "slot.christmas"; mult = 1.30f; costMult = 2.5f; }
        else if (m is 6 or 7) // 7-8月 暑期
        { season = "slot.summer"; mult = 1.15f; costMult = 1.8f; }
        else if (m >= 2) // 3-4月 春季
        { season = "slot.spring"; mult = 1.0f; costMult = 1.0f; }
        else // 1-2月 死亡区
        { season = "slot.dead"; mult = 0.85f; costMult = 0.5f; }

        return new ReleaseSlot { Month = month, SeasonKey = season, SalesMultiplier = mult,
            CompetitorCount = AnnouncedGames(month).Count(), MarketingCostMultiplier = costMult };
    }

    private IEnumerable<PublicGameReleaseSlot> AnnouncedGames(int month) => (_compAI?.UpcomingReleases ?? [])
        .Where(item => item.studio.IsOperating && item.game.F04Launch is { } launch &&
            launch.AnnouncedMonth <= _gm.GameMonth && launch.ReleaseMonth == month)
        .Select(item => new PublicGameReleaseSlot(month, item.studio.Name, item.game.Name, item.game.Genre));

    internal GameReleaseWindowQuote PreviewGameReleaseWindow(int month, GameGenre genre) =>
        new(GetSlot(month), AnnouncedGames(month).Where(title => title.Genre == genre).ToArray(), CalculateFinalMultiplier(month, genre));

    /// <summary>获取当月撞档的竞品数量（同类型）</summary>
    public int GetCompetitorsSameGenre(int month, GameGenre genre)
    {
        int rivals = _compAI.Studios.Where(studio => !studio.IsAcquired)
            .Sum(studio => studio.Releases.Count(release => release.ReleaseMonth == month && release.Genre == genre));
        int own = _devMgr.CompletedProjects.Count(game => game.OriginalReleaseMonth == month && game.Genre == genre);
        int subsidiaries = _gm.CorporateMarketRows(month).Count(row => row["month"].AsInt32() == month && row["genre"].AsInt32() == (int)genre);
        return rivals + own + subsidiaries + AnnouncedGames(month).Count(s => s.Genre == genre);
    }

    /// <summary>注册AI档期</summary>
    public void RegisterCompetitorSlot(int month, string studio, string game, float score)
    {
        CompetitorSlots.Add((month, studio, game, score));
        // 只保留未来12个月的
        CompetitorSlots.RemoveAll(s => s.month < _gm.GameMonth - 1);
    }

    // 实际销售按季节系数和消费市场分配结算，撞档数量只供参考。
    public float CalculateFinalMultiplier(int releaseMonth, GameGenre genre) => GetSlot(releaseMonth).SalesMultiplier;
}
