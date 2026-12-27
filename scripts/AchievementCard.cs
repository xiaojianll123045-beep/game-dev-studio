using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>成就截图卡片生成器 — 可分享的社交货币</summary>
public static class AchievementCard
{
    /// <summary>已触发的成就 ID，防止重复</summary>
    public static HashSet<string> Triggered => Services.AchievementManager.MilestoneCards;

    /// <summary>检查并触发成就卡片</summary>
    public static void Check(GameManager gm)
    {
        if (!gm.OpeningAchievementsAllowed || gm.CommandAchievementsBlocked || !ModAPI.IsFeatureEnabled(ModAPI.Features.AchievementSystem)) return;
        var devMgr = gm.GetNode<GameDevManager>("GameDevManager");
        var res = gm.GetNode<ResourceManager>("ResourceManager");
        int year = gm.GameYear;
        var released = devMgr.CompletedProjects.Where(p => p.IsReleased && p.PostRelease is PostReleaseType.None or PostReleaseType.Sequel).ToList();

        // 第一个百万销量
        if (!Triggered.Contains("first_million") && released.Any(p => p.Sales >= 1_000_000))
        {
            Triggered.Add("first_million");
            var best = released.Where(p => p.Sales >= 1_000_000).OrderByDescending(p => p.Sales).First();
            Show(gm, Loc.Tr("interface.card.million_title"), Loc.TrF("interface.card.million_body", best.Name),
                Loc.TrF("interface.card.sales", best.ReleaseReviewScore, best.Sales),
                best.Genre.Name(), year);
        }

        // 五连高分
        if (!Triggered.Contains("five_high") && released.Count >= 5)
        {
            var last5 = released.TakeLast(5).ToList();
            if (last5.All(p => p.ReleaseReviewScore >= 85))
            {
                Triggered.Add("five_high");
                Show(gm, Loc.Tr("interface.card.streak_title"), Loc.Tr("interface.card.streak_body"),
                    Loc.TrF("interface.card.streak_stats", last5.Max(p => p.ReleaseReviewScore), last5.Average(p => p.ReleaseReviewScore)),
                    "", year);
            }
        }

        // 十年老店
        if (!Triggered.Contains("decade") && gm.GameMonth >= 120)
        {
            Triggered.Add("decade");
            Show(gm, Loc.Tr("interface.card.decade_title"), Loc.Tr("interface.card.decade_body"),
                Loc.TrF("interface.card.decade_stats", released.Count, gm.GetNode<FanManager>("FanManager")?.TotalFans ?? 0),
                "", year);
        }

        // 击败所有竞品
        if (!Triggered.Contains("dominate") && gm.GameMonth > 12)
        {
            var competitor = gm.GetNode<CompetitorAI>("CompetitorAI");
            if (competitor != null && competitor.Studios.Count == 0)
            {
                Triggered.Add("dominate");
                Show(gm, Loc.Tr("interface.card.dominate_title"), Loc.Tr("interface.card.dominate_body"),
                    Loc.Tr("interface.card.dominate_stats"),
                    "", year);
            }
        }

        // 首款满分游戏
        if (!Triggered.Contains("perfect") && released.Any(p => p.ReleaseReviewScore >= 95))
        {
            Triggered.Add("perfect");
            var perfect = released.Where(p => p.ReleaseReviewScore >= 95).OrderByDescending(p => p.ReleaseReviewScore).First();
            Show(gm, Loc.Tr("interface.card.perfect_title"), Loc.TrF("interface.card.perfect_body", perfect.Name),
                Loc.TrF("interface.card.sales", perfect.ReleaseReviewScore, perfect.Sales),
                perfect.Genre.Name(), year);
        }

        // 资产过亿
        if (!Triggered.Contains("billionaire") && res.Money >= 100_000_000)
        {
            Triggered.Add("billionaire");
            Show(gm, Loc.Tr("interface.card.cash_title"), Loc.Tr("interface.card.cash_body"),
                Loc.TrF("interface.card.cash_stats", res.Money, res.TotalRevenue),
                "", year);
        }
    }

    private static readonly string[] QuoteKeys = {
        "interface.card.quote.0",
        "interface.card.quote.1",
        "interface.card.quote.2",
        "interface.card.quote.3",
        "interface.card.quote.4",
        "interface.card.quote.5",
        "interface.card.quote.6",
        "interface.card.quote.7",
    };

    private static void Show(GameManager gm, string title, string message, string data, string genre, int year)
    {
        // 卡片内容准备
        var rng = new Random(year + message.Length);
        string quote = Loc.Tr(QuoteKeys[rng.Next(QuoteKeys.Length)]);
        string cardText = $"{title}\n\n{message}\n\n{data}\n\n“{quote}”\n\nGame Developer Tycoon";

        // 弹窗展示（未来可以扩展为保存截图）
        gm.ShowToast(Loc.Tr("ach.unlock_title"), cardText, new Color(0.9f, 0.7f, 0.2f));

        // 实际截图保存到 user://screenshots/
        if (!gm.IndustryHeadless) gm.PublishAfterMonth(() => SaveCardImage(title, message, data, quote, year, gm.Founder?.CompanyName ?? ""));
    }

    private static void SaveCardImage(string title, string message, string data, string quote, int year, string companyName)
    {
        try
        {
            var dir = DirAccess.Open("user://");
            if (dir == null) DirAccess.MakeDirRecursiveAbsolute("user://");
            if (!DirAccess.DirExistsAbsolute("user://screenshots"))
                DirAccess.MakeDirRecursiveAbsolute("user://screenshots");

            int w = 600, h = 400;
            var img = Image.CreateEmpty(w, h, false, Image.Format.Rgba8);
            var colors = new Dictionary<Color, int>();

            // 绘制简单卡片
            for (int x = 0; x < w; x++)
                for (int y = 0; y < h; y++)
                {
                    // 渐变背景
                    float nx = x / (float)w, ny = y / (float)h;
                    byte r = (byte)(20 + nx * 30);
                    byte g = (byte)(25 + ny * 20);
                    byte b = (byte)(40 + (1 - ny) * 30);
                    img.SetPixel(x, y, new Color(r / 255f, g / 255f, b / 255f));
                }

            // 绘制顶部装饰条
            for (int x = 0; x < w; x++)
                for (int y = 0; y < 4; y++)
                    img.SetPixel(x, y, new Color(0.9f, 0.6f, 0.1f));

            // 文件名
            string safeName = title.Replace(" ", "_").Replace("/", "_").Replace(":", "");
            string path = $"user://screenshots/{safeName}_{DateTime.Now:yyyyMMdd_HHmmss}.png";
            img.SavePng(path);
            GD.Print($"[成就] 截图已保存: {path}");
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[成就] 截图保存失败: {ex.Message}");
        }
    }
}
