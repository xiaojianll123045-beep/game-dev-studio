using System;
using System.Linq;
using Godot;
using Map = Godot.Collections.Dictionary;
using Rows = Godot.Collections.Array<Godot.Collections.Dictionary>;

public partial class GameManager
{
    // A projection of the DLC save. The subsidiary's books remain the sole owner of its receipts.
    internal Rows CorporateMarketRows(int since)
    {
        if (CorporateDlc?.Get("model").AsGodotObject() is not { } model || !model.HasMethod("market_catalog")) return new();
        return model.Call("market_catalog", since).As<Rows>();
    }

    internal long CorporatePayroll => (long)Math.Ceiling(_empMgr.Employees.Sum(e => (double)IndustryPayrollCost(e)));

    internal Rows CorporateChart()
    {
        var rows = CorporateMarketRows(-1);
        foreach (var p in _devMgr.CompletedProjects.Where(p => p.IsReleased && GameDevManager.IsMarketEdition(p)))
            Append(p.Name, Founder?.CompanyName ?? Loc.Tr("desk.studio_default"), p.Sales, (int)p.FinalScore, p.OriginalReleaseMonth);
        foreach (var studio in _competitor.Studios)
            foreach (var game in studio.Releases)
                Append(game.Name, studio.Name, game.Sales, (int)game.Score, game.ReleaseMonth);
        void Append(string title, string brand, int sales, int score, int month) => rows.Add(new Map {
            ["title"] = title ?? "", ["brand"] = brand, ["sales"] = sales, ["score"] = score, ["month"] = month, ["subsidiary"] = false
        });
        return new Rows(rows.OrderByDescending(row => row["sales"].AsInt64()).ThenByDescending(row => row["score"].AsInt32())
            .ThenBy(row => row["month"].AsInt32()).ThenBy(row => row["brand"].AsString(), StringComparer.Ordinal)
            .ThenBy(row => row["title"].AsString(), StringComparer.Ordinal));
    }

    internal Rows HeadquartersCalendar()
    {
        var rows = new Rows();
        foreach (var project in _devMgr.Projects.Where(p => !p.IsReleased && GameDevManager.IsMarketEdition(p)))
        {
            if (_devMgr.ForecastCompletionMonth(project) is not int month) continue;
            rows.Add(new Map { ["studio_id"] = "hq", ["studio"] = Founder?.CompanyName ?? Loc.Tr("desk.studio_default"),
                ["title"] = project.Name, ["genre"] = (int)project.Genre, ["month"] = month });
        }
        return rows;
    }

    internal void CorporateReleaseNews(string title, string brand, int score) => _competitor.PushNews("🎮",
        Loc.TrF("news.release_title", brand, title), BusinessText($"媒体评分 {score} · 可在游戏销量榜查看", Loc.InlineFormat($"Review score {score} · See the game sales chart")), DeskTeal);
}

public partial class ModBridge
{
    public long corporate_hq_payroll() => _gm.CorporatePayroll;
    public Rows corporate_hq_calendar() => _gm.HeadquartersCalendar();
    public Rows corporate_sales_chart() => _gm.CorporateChart();
    public void corporate_release_news(string title, string brand, int score) { if (!DecisionReadOnly) _gm.CorporateReleaseNews(title, brand, score); }

    private bool CorporateThemeAvailable(GameTheme theme) =>
        _gm is { } game && GameInitialUnlocks.IsThemeUnlocked(theme, game.WorldTechnology);

    public Rows corporate_genres() => new((_gm?.EraGenres() ?? Array.Empty<GameGenre>())
        .Select(genre => new Map { ["id"] = (int)genre, ["name"] = genre.Name() }));

    public bool corporate_project_available(long genre, long theme) =>
        !DecisionReadOnly && _gm?.IsCorporateSession == true && DlcManager.IsDlcEnabled(GameManager.CorporateDlcId) &&
        genre is >= 0 and <= int.MaxValue && theme is >= 0 and <= int.MaxValue &&
        Enum.IsDefined((GameGenre)genre) && _gm.EraGenre((GameGenre)genre) &&
        Enum.IsDefined((GameTheme)theme) && CorporateThemeAvailable((GameTheme)theme);

    public Map corporate_game_title(int seed)
    {
        var themes = Enum.GetValues<GameTheme>().Where(CorporateThemeAvailable).ToArray();
        if (themes.Length == 0) return new();
        var theme = themes[new Random(seed).Next(themes.Length)];
        var titles = new Map { ["theme"] = (int)theme };
        string english = GameTitles.Generate(theme, new Random(seed), Array.IndexOf(Loc.LangNames, "en"));
        for (int i = 0; i < Loc.LangNames.Length; i++)
        {
            string code = Loc.LangNames[i];
            string title = GameTitles.Generate(theme, new Random(seed), i);
            if (code is "en" or "zh" || title != english) titles[code] = title;
        }
        return titles;
    }

    public double corporate_demand_factor(int genre, int theme, double price, int score, double scale) =>
        corporate_demand_at_month(genre, theme, price, score, scale, _gm.GameMonth);

    public double corporate_demand_at_month(int genre, int theme, double price, int score, double scale, int month)
    {
        var p = new GameProject { Genre = (GameGenre)genre, Theme = (GameTheme)theme, Platform = Platform.PC, SuggestedPrice = (float)price, Scale = (float)scale };
        double conversion = GameDevManager.PriceConversion(p, GameDevManager.FairPrice(p, score));
        // Historical hype is not archived. Only apply live trends to releases in the current month.
        if (month != _gm.GameMonth) return conversion;
        var trends = Services.MarketTrendManager;
        return conversion * trends.GetHypeForGenre(p.Genre).SalesBonus
            * trends.GetHypeForTheme(p.Theme).SalesBonus * (1 + trends.GetTrendSalesBonus(p.Genre, p.Theme));
    }

    public Map corporate_sales_receipt(Map release, int month)
    {
        int launch = release["month"].AsInt32(), age = month - launch;
        var p = new GameProject { Name = DlcText.SavedTitle(release) ?? "",
            Genre = (GameGenre)release["genre"].AsInt32(), Platform = Platform.PC, FinalScore = release["score"].AsInt32(), OriginalReleaseMonth = launch };
        if (age < 0 || age >= p.SalesLifetimeMonths) return new();
        p.SetBookedUnits(release["sales"].AsInt32());
        var account = new GameSalesAccount { Demand = release["demand"].AsDouble(), UnitValue = release["price"].AsDouble() };
        var receipt = Services.GameDevManager.QuoteSalesMonth(p, account, age, month, release["market_id"].AsString());
        return new Map { ["month"] = month, ["units"] = receipt.Units, ["net"] = (long)receipt.Net,
            ["rivals"] = receipt.Rivals, ["competition"] = receipt.Competition, ["season"] = receipt.Season };
    }
}
