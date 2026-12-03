using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using Map = Godot.Collections.Dictionary;
using Rows = Godot.Collections.Array<Godot.Collections.Dictionary>;

public partial class GameProject
{
    internal string PlatformCatalogId { get; set; } = Guid.NewGuid().ToString("N");
}

public partial class GameManager
{
    internal const string FoundrySlot = "console_foundry";
    private Callable _openFoundry;
    private Callable _closeFoundryMonth;

    internal bool MountFoundry(Callable open, Callable closeMonth)
    {
        var dlc = GetNodeOrNull<Node>("DLC_" + FoundrySlot);
        if (dlc == null || open.Target != dlc || closeMonth.Target != dlc || FoundryAvailable) return false;
        _openFoundry = open;
        _closeFoundryMonth = closeMonth;
        return true;
    }

    private static bool ValidFoundry(Callable callback) => callback.Target is { } target && GodotObject.IsInstanceValid(target);
    internal bool FoundryAvailable => ValidFoundry(_openFoundry) && ValidFoundry(_closeFoundryMonth);

    private void OpenFoundryFromMore()
    {
        if (FoundryAvailable)
        {
            _openFoundry.Call();
            return;
        }

        string title = BusinessText("造机时代", "Console Foundry");
        var panel = CreateManagementPanel(title, true, new Vector2(560, 300), new Vector2(380, 220));
        var scroll = AddScroll(panel);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        var content = AddCorporateContent(scroll);
        var dlc = DlcManager.Loaded.FirstOrDefault(entry => entry.Id == FoundrySlot);
        string key = dlc == null ? "modui.foundry.missing" : dlc.LoadedScript == null
            ? "modui.dlc.load_failed" : "modui.foundry.mount_failed";
        var message = LUI.TrLabel(key, 15, DeskInk);
        message.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        content.AddChild(message);
    }

    internal string FoundryDependency() => FoundryAvailable && HasStudioClock ? "" : "foundry_inactive";

    internal VBoxContainer OpenFoundryDesk(string title)
    {
        if (FoundryDependency() != "") return null;
        var panel = CreateManagementPanel(title, true, new Vector2(1020, 720), new Vector2(435, 320));
        var scroll = AddScroll(panel);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        scroll.FollowFocus = true;
        return AddCorporateContent(scroll);
    }

    private void SettleFoundryMonth()
    {
        if (ValidFoundry(_closeFoundryMonth) && FoundryDependency() == "") _closeFoundryMonth.Call(GameMonth);
    }

    internal Rows FoundryCatalog()
    {
        var result = new Rows();
        if (FoundryDependency() != "") return result;
        foreach (var p in _devMgr.CompletedProjects.Concat(_devMgr.Projects).DistinctBy(p => p.PlatformCatalogId))
        {
            if (p.PostRelease != PostReleaseType.None && !GameDevManager.IsMarketEdition(p)) continue;
            result.Add(new Map { ["id"] = "hq/" + p.PlatformCatalogId, ["title"] = p.Name ?? "", ["source"] = "",
                ["ready"] = p.IsReleased, ["score"] = p.IsReleased ? p.ReleaseReviewScore : 0,
                ["released_month"] = p.OriginalReleaseMonth,
                ["price"] = p.PriceModel == PriceModel.Free ? .30 + 2.70 * Math.Clamp(p.AdIntensity, 0f, 1f) : Math.Max(1, p.SuggestedPrice) });
        }
        AppendGroupCatalog(result);
        return result;
    }

    private void AppendGroupCatalog(Rows result)
    {
        var group = DlcManager.IsDlcEnabled(CorporateDlcId) ? CorporateDlc?.Get("model").AsGodotObject() : null;
        var plans = group?.Get("PROJECTS").AsGodotDictionary();
        if (group?.Get("state") is { VariantType: Variant.Type.Dictionary } groupState &&
            groupState.AsGodotDictionary().TryGetValue("studios", out var studios) && studios.VariantType == Variant.Type.Array)
        {
            foreach (var entry in studios.AsGodotArray())
            {
                if (entry.VariantType != Variant.Type.Dictionary) continue;
                var studio = entry.AsGodotDictionary();
                if (studio.TryGetValue("releases", out var releases) && releases.VariantType == Variant.Type.Array)
                    foreach (var release in releases.AsGodotArray()) AddGroupTitle(studio, release, true);
                if (studio.TryGetValue("closed", out var closed) && !closed.AsBool() && studio.TryGetValue("project", out var project))
                    AddGroupTitle(studio, project, false);
            }
        }
        void AddGroupTitle(Map studio, Variant item, bool ready)
        {
            if (item.VariantType != Variant.Type.Dictionary) return;
            var game = item.AsGodotDictionary();
            if (!game.TryGetValue("serial", out var serial)) return;
            string key = Loc.CurrentLang == 0 ? "title_zh" : "title_en";
            string suffix = game.TryGetValue("market_id", out var marketId) ? marketId.AsString() : $"{studio["id"].AsString()}/{serial.AsInt32()}";
            int month = game.TryGetValue("month", out var released) ? released.AsInt32() : 0;
            long cost = game.GetValueOrDefault("cost", 0).AsInt64();
            if (cost == 0 && plans != null && plans.TryGetValue(game.GetValueOrDefault("plan", ""), out var plan))
                cost = plan.AsGodotDictionary().GetValueOrDefault("cost", 0).AsInt64();
            result.Add(new Map { ["id"] = "group/" + suffix,
                ["title"] = game.TryGetValue(key, out var name) ? name.AsString() : BusinessText($"集团项目 {suffix}", $"Group project {suffix}"),
                ["source"] = studio["name"].AsString(), ["ready"] = ready,
                ["score"] = game.TryGetValue("score", out var score) ? score.AsInt32() : 0,
                ["price"] = game.TryGetValue("price", out var price) ? Math.Max(1, price.AsInt32()) : 36,
                ["released_month"] = month, ["month"] = month, ["genre"] = game.GetValueOrDefault("genre", -1),
                ["sales"] = game.GetValueOrDefault("sales", 0), ["revenue"] = game.GetValueOrDefault("revenue", 0),
                ["cost"] = cost, ["active"] = !ready || game.GetValueOrDefault("selling", true).AsBool() });
        }
    }

    internal Rows FoundryPartners() => FoundryDependency() != "" ? new Rows() :
        new Rows(_competitor.OperatingStudios.OrderBy(studio => studio.Name, StringComparer.CurrentCulture)
            .Select(studio => new Map { ["id"] = studio.Name, ["reputation"] = studio.Reputation, ["fans"] = studio.Fans }));

    internal bool CommitFoundry(string expected, string next, long income, long expense)
    {
        if (FoundryDependency() != "" || ScriptSlot.GetValueOrDefault(FoundrySlot, "") != expected ||
            next.Length is < 2 or > 500_000 || income is < 0 or > 100_000_000 || expense is < 0 or > 100_000_000 ||
            (expense > 0 && expense > CorporateCashAvailable + income)) return false;
        try
        {
            using var json = JsonDocument.Parse(next);
            if (json.RootElement.ValueKind != JsonValueKind.Object) return false;
        }
        catch (JsonException) { return false; }

        // The save captures both the expansion slot and the corresponding cash flows.
        ScriptSlot[FoundrySlot] = next;
        var brand = BusinessText("造机时代", "Console Foundry");
        if (income > 0) _res.EarnMoney(income, "platform_receipts", brand);
        if (expense > 0) _res.SpendMoney(expense, "platform_operations", brand);
        return true;
    }
}

public partial class ModBridge
{
    public bool foundry_mount(Callable open, Callable closeMonth) => _gm?.MountFoundry(open, closeMonth) == true;
    public string foundry_dependency() => _gm?.FoundryDependency() ?? "foundry_inactive";
    public VBoxContainer foundry_open(string title) => _gm?.OpenFoundryDesk(title);
    public void foundry_style_toggle(CheckBox checkBox, Color ink) => Theme.StyleToggle(checkBox, ink);
    public long foundry_cash() => _gm?.CorporateCashAvailable ?? 0;
    public Rows foundry_catalog() => _gm?.FoundryCatalog() ?? new();
    public Rows foundry_partners() => _gm?.FoundryPartners() ?? new();
    public bool foundry_commit(string expected, string next, long income, long expense) =>
        _gm?.CommitFoundry(expected, next, income, expense) == true;
}
