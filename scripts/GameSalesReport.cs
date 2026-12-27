using System;
using System.Linq;
using Godot;

internal static class GameSalesReport
{
    private static string T(string zh, string en) => Loc.UiText(zh, en);
    private static string Units(GameProject p) => p.PriceModel == PriceModel.Free ? T("下载", "downloads") : T("售出", "copies sold");
    private static double Received(GameProject p) => p.Market?.Posted?.CashReceived ?? p.Revenue;
    internal static string Totals(GameProject p) => T(
        $"累计{Units(p)} {p.Sales:N0}　·　毛收入 ¥{p.Market?.Gross:N0}　·　实际到款 ¥{Received(p):N0}",
        Loc.InlineFormat($"{p.Sales:N0} {Units(p)} to date  ·  Gross ¥{p.Market?.Gross:N0}  ·  Received ¥{Received(p):N0}"));

    internal static string Name(string key) => key switch
    {
        "base" => T("基础受众", "Base audience"), "platform" => T("平台规模", "Storefront reach"),
        "production" => T("制作规模与投入", "Scope & investment"), "review" => T("媒体评价", "Review"),
        "audience" => T("平台玩家与玩法匹配", "Audience fit"), "marketing" => T("宣发与预期", "Campaign & expectations"),
        "saturation" => T("题材饱和", "Genre saturation"), "brand" => T("品牌", "Brand"), "studio_brand_expectation" => T("工作室品牌预期", "Studio brand expectations"),
        "trust" => T("信任与技术债", "Trust & technical debt"), "fans" => T("核心与新粉", "Fan audience"),
        "loyalty" => T("粉丝忠诚", "Fan loyalty"), "price" => T("价格转化", "Price conversion"),
        "trend" => T("风口与保险", "Trends & insurance"), "playtest" => T("试玩反馈", "Playtest"),
        "hosting" => T("在线服务", "Hosting"), "edition" => T("版本新增受众", "Addressable edition audience"),
        "petition" => T("匹配请愿", "Matched petition"), "market_maturity" => Loc.Tr("social.market_intent"),
        "studio_reputation" => Loc.Tr("social.studio_intent"),
        "industry_crisis" => Loc.Tr("industry.report.industry_crisis"),
        "black_swan" => T("行业突发事件", "Industry event"),
        "regional_demand" => T("区域需求", "Regional demand"),
        "regional_sales" => T("区域发行", "Regional distribution"),
        "industry_commerce" => Loc.Tr("industry.report.industry_commerce"),
        "retail" or "piracy" or "response" or "commerce_cap" => GameManager.ReportText(key), _ => key
    };

    internal static string Details(GameProject p)
    {
        if (p.Market is not {} a) return T("旧档未记录销售明细。", "This save has no detailed sales receipts.");
        string result = Totals(p) + GameManager.TargetSalesSummary(p);
        if (p.Blueprint?.ReviewText() is { Length: > 0 } reaction) result += "\n" + reaction;
        if (a.Legacy) result += "\n" + T("旧档历史销量及毛收入按原到款估算。", "Pre-migration units and gross are estimated from recorded receipts.");
        if (a.Receipts.LastOrDefault() is {} r)
        {
            result += "\n" + T($"第 {r.Month+1} 月 · {Units(p)} {r.Units:N0} · 毛收入 ¥{r.Gross:N0} · 退款与分成后 ¥{r.Net:N0}",
                Loc.InlineFormat($"Month {r.Month+1} · {r.Units:N0} {Units(p)} · Gross ¥{r.Gross:N0} · Net after refunds and store share ¥{r.Net:N0}"));
            result += "\n" + T($"上市曲线第 {r.Age+1} 月 {r.Share:P1} · 口碑 ×{r.Reputation:F2} · 档期 ×{r.Season:F2} · 同类竞品 {r.Rivals} 款 ×{r.Competition:F2} · 新老版本分流 ×{r.Editions:F2}",
                Loc.InlineFormat($"Lifecycle month {r.Age+1} {r.Share:P1} · Word of mouth ×{r.Reputation:F2} · Season ×{r.Season:F2} · {r.Rivals} genre rivals ×{r.Competition:F2} · Edition competition ×{r.Editions:F2}"));
            if (r.Age > 0 && r.Reputation < 1 && p.Blueprint is { Creative: true, CommunityLeadId: > 0 } design)
                result += "\n" + Loc.TrF("creative.social.report", design.CommunityLeadName, 2 * r.Reputation - 1, r.Reputation);
            if (r.PurchasePrice > 0)
                result += "\n" + Loc.TrF("social.sales_factors", r.MarketIntent, r.StudioIntent, r.SocialReach) +
                    (p.PriceModel == PriceModel.Free ? "" : Loc.TrF("social.sales_price", r.PurchasePrice));
            if (r.Audit?.IndustryFactors is { Length: > 0 } factors)
                result += "\n" + string.Join(" · ", factors.Select(f =>
                    f.Key == "culture_market" && r.Audit.CultureMarket is { } culture ?
                        Loc.TrF("industry.report.culture_market", string.Join(", ", culture.Sources.Select(s => s.Title))) + $" ×{f.Value:0.####}" :
                        $"{Name(f.Key)} ×{f.Value:0.####}"));
            if (r.Refunds > 0) result += T($" · 退款 {r.Refunds:N0} 份", Loc.InlineFormat($" · {r.Refunds:N0} refunds"));
            if (r.CompetingEdition != null) result += "\n" + T($"分流最多的版本：《{r.CompetingEdition}》，平台受众重叠 {r.PlatformOverlap:P0}",
                Loc.InlineFormat($"Largest competing edition: {r.CompetingEdition} ({r.PlatformOverlap:P0} platform overlap)"));
            if (r.Promotion != 1 || r.Generation != 1) result += T($" · 推广/事件 ×{r.Promotion:F2} · 主机世代 ×{r.Generation:F2}",
                Loc.InlineFormat($" · Promotion/events ×{r.Promotion:F2} · Console cycle ×{r.Generation:F2}"));
        }
        var storefront = a.Receipts.LastOrDefault();
        var regional = a.RegionalReceipts.LastOrDefault();
        int month = Math.Max(storefront?.Month ?? -1, regional?.Month ?? -1);
        if (regional != null && regional.Month == month)
        {
            var standard = storefront?.Month == month ? storefront : null;
            int units = (standard?.Units ?? 0) + regional.Units;
            double gross = (standard?.Gross ?? 0) + regional.Gross;
            float net = (standard?.Net ?? 0) + regional.Net;
            result += "\n" + T($"本月售出 {units:N0} 份 · 毛收入 ¥{gross:N0} · 结算 ¥{net:N0}（含区域发行 {regional.Units:N0} 份）",
                Loc.InlineFormat($"This month {units:N0} copies sold · Gross ¥{gross:N0} · Net ¥{net:N0} (including {regional.Units:N0} regional copies)"));
        }
        double studioShare = storefront?.Audit?.StoreShare ?? GameDevManager.StoreShare(p.Platform) * p.GarageStudioRevenueShare;
        result += "\n" + (p.PriceModel == PriceModel.Free ? T($"每次下载广告/内购毛收入 ¥{a.UnitValue:F2}", Loc.InlineFormat($"Ad/IAP gross per download ¥{a.UnitValue:F2}")) :
            Loc.TrF("social.launch_price", a.UnitValue, a.ReferencePrice)) +
            T($" · 到款比例 {studioShare:P0}", Loc.InlineFormat($" · Studio share {studioShare:P0}"));
        if (a.Edition is {} e) result += "\n" + T($"基于《{e.Source}》 · {e.SourcePlatform.Name()} → {p.Platform.Name()} · 新平台未覆盖受众 {e.Unserved:P0} · 请愿前版本受众上限 {e.Ceiling:N0}",
            Loc.InlineFormat($"Based on {e.Source} · {e.SourcePlatform.Name()} → {p.Platform.Name()} · Unserved audience {e.Unserved:P0} · Edition ceiling before petitions {e.Ceiling:N0}"));
        if (p.TrackedMarketingSpend is double spend)
            result += "\n" + Loc.TrF("development.campaign.report_spend", spend);
        if (a.Factors.FirstOrDefault(f => f.Key == "marketing") is { } marketing)
            result += "\n" + Loc.TrF("development.campaign.report_reach", marketing.Value);
        if (a.Factors.Count > 0) result += "\n" + T($"发行受众估计 {a.Demand:N0} 人", Loc.InlineFormat($"Release audience estimate {a.Demand:N0}")) + "\n" +
            string.Join(" · ", a.Factors.Where(f => f.Key != "marketing" && (f.Key is "audience" or "price" or "review" or "production" or "edition" or "base" || f.Value != (f.Key == "fans" ? 0 : 1)))
                .Select(f => f.Key is "base" or "fans" ? $"{Name(f.Key)} +{f.Value:N0}" : $"{Name(f.Key)} ×{f.Value:F2}"));
        result += AtlasBreakdown(a);
        return result;
    }

    private static string AtlasBreakdown(GameSalesAccount account)
    {
        if (account.AtlasMarkets == null && !account.Receipts.Any(r => r.AtlasTrades != null || r.RegionalTrades?.Count > 0)) return "";
        string scope = account.AtlasMarkets == null ? T("全部市场", "All markets") : string.Join(" · ", account.AtlasMarkets.Select(m => WorldAtlas.Label(m)));
        string result = "\n" + T("发行范围", "Release markets") + " · " + scope;
        string Row(string label, long units, double gross, double net) =>
            $"\n{label}  {units:N0}  ·  ¥{gross:N2}  ·  ¥{net:N2}";
        var markets = account.Receipts.SelectMany(r => r.AtlasTrades ?? []).GroupBy(t => t.Market)
            .OrderByDescending(group => group.Sum(t => (long)t.Units)).ToArray();
        if (markets.Length != 0)
        {
            result += "\n" + T("商店累计成交分摊 · 份数 / 毛收入 / 商店净额", "Store sales allocation · Units / Gross / Store net");
            foreach (var group in markets)
                result += Row(WorldAtlas.Label(group.Key), group.Sum(t => (long)t.Units), group.Sum(t => t.Gross), group.Sum(t => t.Net));
        }
        var legacy = account.Receipts.Where(r => r.AtlasTrades == null).SelectMany(r => r.RegionalTrades ?? [])
            .GroupBy(t => t.Region).ToArray();
        if (legacy.Length != 0)
        {
            result += "\n" + T("历史五区账本 · 份数 / 毛收入 / 商店净额", "Legacy regions · Units / Gross / Store net");
            foreach (var group in legacy)
                result += Row(GameManager.U01RegionName(group.Key), group.Sum(t => (long)t.Units), group.Sum(t => t.Gross), group.Sum(t => t.StoreNet));
        }
        return result;
    }

    internal static Label AddTo(Container parent, GameProject p, GameManager game)
    {
        var card = WorkspaceUi.Card(parent);
        card.AddChild(WorkspaceUi.Text(T("销售结算", "Sales statement"), 16));
        game.AddTitleCashbookButton(card, "game", p.Name);
        game.AddIndustryGameReport(card, p);
        var detail = WorkspaceUi.Text(Details(p), 13);
        detail.Name = "GameSalesStatement";
        card.AddChild(detail);
        game.RenderExtensionPanels("sales", card, p);
        return detail;
    }
}
