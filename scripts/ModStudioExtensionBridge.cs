using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using Dict = Godot.Collections.Dictionary;
using Rows = Godot.Collections.Array<Godot.Collections.Dictionary>;

public partial class ModBridge
{
    internal static bool ExtensionCallbackAlive(Callable callback) => callback.Target is { } target &&
        GodotObject.IsInstanceValid(target) && (target is not Node node || !node.IsQueuedForDeletion());
    private readonly Dictionary<(string Surface, string Id), Callable> _extensionPanels = new();
    private readonly Dictionary<string, Callable> _extensionRestore = new();
    public int dlc_api_version() => DlcManager.ApiVersion;
    public string dlc_host_version() => ModManager.GameVersion;
    public string[] dlc_interfaces() => (string[])DlcInterfaces.Clone();
    internal static readonly string[] DlcInterfaces = typeof(ModBridge).GetMethods(System.Reflection.BindingFlags.Public |
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly)
        .Where(m => m.Name.Length > 0 && char.IsLower(m.Name[0]) && m.Name.Contains('_'))
        .Select(m => m.Name).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToArray();
    public bool audio_set_studio_bgm(Godot.Collections.Array<AudioStream> tracks, Callable finished)
    {
        if (!studio_session_ready() || !_gm.SetExtensionStudioMusic(tracks, finished)) return false;
        return true;
    }
    public bool audio_set_menu_bgm(AudioStream track) =>
        (Engine.GetMainLoop() as SceneTree)?.CurrentScene is MenuManager menu && menu.SetExtensionMenuMusic(track);
    public double studio_last_operating_cost() => studio_session_ready() ? _gm.ExtensionOperatingCost() : 0;
    public bool studio_session_ready() => _gm != null && GodotObject.IsInstanceValid(_gm) && !_gm.IsQueuedForDeletion();
    public bool studio_register_desktop_app(string id, string name_zh, string name_en, Callable open) =>
        RegisterDesktopApp(id, name_zh, name_en, open, null);
    public bool studio_register_localized_app(string id, string zh, string en, Callable open, Callable title) =>
        ExtensionCallbackAlive(title) && RegisterDesktopApp(id, zh, en, open, () => ExtensionCallbackAlive(title) ? title.Call().AsString() : null);
    private bool RegisterDesktopApp(string id, string zh, string en, Callable open, Func<string> title)
    {
        if (DecisionReadOnly) return false;
        if (!studio_session_ready() || string.IsNullOrWhiteSpace(id) || id.Length > 96 ||
            !StudioFiles.ValidName(zh) || !StudioFiles.ValidName(en) || !ExtensionCallbackAlive(open)) return false;
        _gm.RegisterExtensionApp(id, zh, en, open, title);
        return true;
    }
    public bool studio_register_panel(string id, string surface, Callable render)
    {
        if (DecisionReadOnly) return false;
        if (!studio_session_ready() || string.IsNullOrWhiteSpace(id) || !ExtensionCallbackAlive(render) ||
            surface is not ("more" or "project" or "sales" or "calendar")) return false;
        _extensionPanels[(surface, id)] = render;
        return true;
    }
    public bool studio_on_restore(string id, Callable restore)
    {
        if (DecisionReadOnly) return false;
        if (!studio_session_ready() || string.IsNullOrWhiteSpace(id) || !ExtensionCallbackAlive(restore)) return false;
        _extensionRestore[id] = restore;
        return true;
    }
    internal void RestoreExtensionSlots()
    {
        foreach (var restore in _extensionRestore.Values.ToArray())
            if (ExtensionCallbackAlive(restore)) restore.Call();
    }
    internal void RenderExtensionPanels(string surface, Container root, GameProject project = null)
    {
        foreach (var entry in _extensionPanels.Where(e => e.Key.Surface == surface).ToArray())
            if (ExtensionCallbackAlive(entry.Value)) entry.Value.Call(root, MarketProject(project));
    }
    public VBoxContainer studio_open_panel(string title) => !DecisionReadOnly && studio_session_ready() ? _gm.OpenExtensionPanel(title) : null;
    public bool studio_page_tutorial(Control page, string id, string title, string instructions)
    {
        if (DecisionReadOnly) return false;
        if (!studio_session_ready() || !IsInstanceValid(page) || !_gm.IsAncestorOf(page) || string.IsNullOrWhiteSpace(id) ||
            string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(instructions)) return false;
        _gm.RegisterPageTutorial(page, "extension/" + id, title, instructions);
        return true;
    }
    public bool studio_close_panel(Control content) => DecisionReadOnly ? false : (studio_session_ready() && _gm.CloseExtensionPanel(content));
    public bool studio_queue_notice(string id, string title, string text, string action, Callable pending, Callable resolve, bool important)
    {
        if (DecisionReadOnly) return false;
        if (!studio_session_ready() || string.IsNullOrWhiteSpace(id) || !ExtensionCallbackAlive(pending) || !ExtensionCallbackAlive(resolve)) return false;
        _gm.QueueExtensionNotice(id, title, text, action, pending, resolve, important);
        return true;
    }
    public bool studio_claim_profile_event(string id)
    {
        if (DecisionReadOnly) return false;
        if (!studio_session_ready() || string.IsNullOrWhiteSpace(id) || id.Length > 96) return false;
        const string file = "user://extension_profile.cfg";
        var config = new ConfigFile();
        var read = config.Load(file);
        if (read != Error.Ok && read != Error.FileNotFound || config.HasSectionKey("claimed", id)) return false;
        config.SetValue("claimed", id, true);
        string temp = file + ".tmp";
        if (config.Save(temp) != Error.Ok) return false;
        return DirAccess.RenameAbsolute(ProjectSettings.GlobalizePath(temp), ProjectSettings.GlobalizePath(file)) == Error.Ok;
    }
    public bool studio_spend(float amount, string category, string detail, string reason) =>
        DecisionReadOnly ? false : (studio_session_ready() && float.IsFinite(amount) && amount > 0 &&
        _res?.SpendMoney(amount, category, detail, reason) == true);
    public Rows studio_games(bool released) => !studio_session_ready() || _dev == null ? new() :
        new Rows((released ? _dev.CompletedProjects : _dev.Projects).Where(p => p.IsReleased == released).Select(MarketProject));
    public Rows studio_rival_releases() => studio_session_ready() ? _gm.ExtensionRivalReleases() : new();
    public bool studio_set_launch_price(string id, double expected, double price)
    {
        if (DecisionReadOnly) return false;
        if (!studio_session_ready() || _dev == null || !ProductPricing.Valid(price)) return false;
        var project = _dev.Projects.FirstOrDefault(p => p.PlatformCatalogId == id);
        if (project == null || project.IsReleased || !GameDevManager.IsMarketEdition(project) ||
            project.PriceModel != PriceModel.BuyToPlay || project.SuggestedPrice != expected) return false;
        project.SuggestedPrice = (float)price;
        _gm.MarkHUDDirty();
        return true;
    }
    public Rows studio_rival_calendar() => studio_session_ready() ? _gm.ExtensionRivalCalendar() : new();
    public double studio_quote_sales_advance(string id) => studio_session_ready() ? _gm.QuoteExtensionSalesAdvance(id) : 0;
    public bool studio_advance_sales(string id, double expected) => DecisionReadOnly ? false : (studio_session_ready() && _gm.AdvanceExtensionSales(id, expected));
    public double studio_sales_pending(string id) => studio_session_ready() ? _gm.ExtensionPendingTotal(id) : 0;
    internal static Dict MarketProject(GameProject p) => p == null ? new() : new()
    {
        ["id"] = p.PlatformCatalogId, ["name"] = p.Name ?? "", ["genre"] = p.Genre.ToString(),
        ["theme"] = p.Theme.ToString(), ["platform"] = p.Platform.ToString(), ["price"] = p.SuggestedPrice,
        ["month"] = p.OriginalReleaseMonth, ["released"] = p.IsReleased, ["score"] = p.ReleaseReviewScore,
        ["cost"] = p.DevelopmentCost, ["marketing_budget"] = p.PlannedMarketingBudget, ["paid"] = p.PriceModel == PriceModel.BuyToPlay,
        ["price_min"] = ProductPricing.Min, ["price_max"] = ProductPricing.Max, ["sales"] = p.Sales, ["cash_received"] = p.Revenue,
        ["age"] = p.MonthsOnMarket, ["progress"] = p.DevProgress, ["phase"] = p.Phase.ToString(),
        ["market_title"] = GameDevManager.IsMarketEdition(p), ["preview"] = p.Playtest != null, ["cover_art"] = p.GraphicsScore, ["marketing_hype"] = p.MarketingHype
    };
}

public partial class GameManager
{
    internal bool SetExtensionStudioMusic(Godot.Collections.Array<AudioStream> tracks, Callable finished)
    {
        if (_soundMgr == null) return false;
        _soundMgr.SetExtensionPlaylist(tracks?.Where(t => t != null).ToArray(), finished);
        return true;
    }
    internal void RenderExtensionPanels(string surface, Container root, GameProject project = null) =>
        _modBridge?.RenderExtensionPanels(surface, root, project);

    internal VBoxContainer OpenExtensionPanel(string title)
    {
        var panel = CreateManagementPanel(title, true, new Vector2(820, 590), new Vector2(400, 270));
        var scroll = AddScroll(panel);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        return AddCorporateContent(scroll);
    }

    internal bool CloseExtensionPanel(Control content)
    {
        if (!GodotObject.IsInstanceValid(content) || !IsAncestorOf(content)) return false;
        for (Node node = content; node != null && node != this; node = node.GetParent())
        {
            if (node is not DragPanel panel) continue;
            CloseManagementPanel(panel);
            return true;
        }
        return false;
    }
    internal void QueueExtensionNotice(string id, string title, string text, string action, Callable pending, Callable resolve, bool important) =>
        AddStudioEvent("extension:" + id, () => ModBridge.ExtensionCallbackAlive(pending) && pending.Call().AsBool(), title, text, DeskSlate,
            new[] { new StudioEventOption(action, () => ModBridge.ExtensionCallbackAlive(resolve) && resolve.Call().AsBool()) }, important);

    internal Rows ExtensionRivalReleases()
    {
        var rows = new Rows();
        if (_competitor == null) return rows;
        foreach (var studio in _competitor.Studios.Where(s => s.IsOperating))
        foreach (var title in studio.Releases.Where(r => r.ReleaseMonth >= GameMonth - 5))
            rows.Add(new Dict { ["name"] = title.Name ?? "", ["genre"] = title.Genre.ToString(),
                ["theme"] = title.Theme.ToString(), ["month"] = title.ReleaseMonth, ["score"] = title.Score });
        return rows;
    }

    internal Rows ExtensionRivalCalendar()
    {
        var rows = new Rows();
        if (_competitor == null) return rows;
        static Dict Snapshot(AIStudio studio, AIStudio.AIGameRelease game, int month, bool upcoming) => new()
        {
            ["studio"] = studio.Name ?? "", ["strategy"] = studio.Strategy.ToString(), ["name"] = game.Name ?? "",
            ["genre"] = game.Genre.ToString(), ["theme"] = game.Theme.ToString(), ["month"] = month,
            ["score"] = game.Score, ["sales"] = upcoming ? 0 : game.Sales, ["upcoming"] = upcoming
        };
        foreach (var studio in _competitor.Studios)
        foreach (var game in studio.Releases.Where(r => r.ReleaseMonth >= GameMonth - 5))
            rows.Add(Snapshot(studio, game, game.ReleaseMonth, false));
        foreach (var (studio, game, _) in _competitor.UpcomingReleases)
            if (studio.IsOperating) rows.Add(Snapshot(studio, game, game.ReleaseMonth, true));
        return rows;
    }

    internal sealed record PendingGamePayout(string Project, string Title, int Due, float Amount);
    private List<PendingGamePayout> _pendingGamePayouts = new();
    internal double ExtensionOperatingCost() => _res?.Cashbook.Where(e => e.Amount < 0 &&
        _calendar.MonthOf(e.Day) == Math.Max(0, GameMonth - 1) && e.Category is "salary" or "rent").Sum(e => (double)-e.Amount) ?? 0;
    internal double ExtensionPendingTotal(string id) => _pendingGamePayouts.Where(p => string.IsNullOrEmpty(id) || p.Project == id).Sum(p => (double)p.Amount);
    internal void DeferGamePayout(GameProject project, int month, float amount) =>
        _pendingGamePayouts.Add(new(project.PlatformCatalogId, project.Name, month, amount));
    private IEnumerable<PendingGamePayout> AdvanceableSales(string id) => _pendingGamePayouts.Where(p =>
        p.Due == GameMonth + 1 && (string.IsNullOrEmpty(id) || p.Project == id));
    private static float AdvanceValue(float amount) => (float)Math.Floor(amount * .90d);
    internal double QuoteExtensionSalesAdvance(string id) => AdvanceableSales(id).Sum(p => (double)AdvanceValue(p.Amount));
    internal bool AdvanceExtensionSales(string id, double expected)
    {
        var payouts = AdvanceableSales(id).ToArray();
        double total = payouts.Sum(p => (double)AdvanceValue(p.Amount));
        if (!double.IsFinite(expected) || total <= 0 || total != expected) return false;
        foreach (var payout in payouts)
        {
            float proceeds = AdvanceValue(payout.Amount);
            if (proceeds <= 0) continue;
            var project = _devMgr.CompletedProjects.FirstOrDefault(p => p.PlatformCatalogId == payout.Project);
            OpenIndustrySalesCash(project);
            _pendingGamePayouts.Remove(payout);
            PostIndustryGameCash(project, payout.Title, proceeds, "winter_cash.advance", payout.Amount - proceeds);
        }
        return true;
    }
    private void PayDeferredGameSales()
    {
        foreach (var payout in _pendingGamePayouts.Where(p => p.Due <= GameMonth).ToArray())
        {
            var project = _devMgr.CompletedProjects.FirstOrDefault(p => p.PlatformCatalogId == payout.Project);
            PostIndustryGameCash(project, payout.Title, payout.Amount);
            _pendingGamePayouts.Remove(payout);
        }
    }
}
