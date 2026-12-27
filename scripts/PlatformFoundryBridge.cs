using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using Map = Godot.Collections.Dictionary;
using Rows = Godot.Collections.Array<Godot.Collections.Dictionary>;

public partial class GameProject
{
    private string platformCatalogId;
    internal string PlatformCatalogId { get => platformCatalogId ??= IndustryReplay.Id("catalog").ToString("N"); set => platformCatalogId = value; }
}

public partial class GameManager
{
    internal const string FoundrySlot = "console_foundry";
    private Callable _openFoundry;
    private Callable _closeFoundryMonth;

    internal bool MountFoundry(Callable open, Callable closeMonth)
    {
        var dlc = GetNodeOrNull<Node>("DLC_" + FoundrySlot);
        if (!DlcManager.IsDlcEnabled(FoundrySlot) || dlc == null ||
            open.Target != dlc || closeMonth.Target != dlc || FoundryAvailable) return false;
        _openFoundry = open;
        _closeFoundryMonth = closeMonth;
        return true;
    }

    internal bool FoundryAvailable => DlcManager.IsDlcEnabled(FoundrySlot) &&
        ModBridge.ExtensionCallbackAlive(_openFoundry) && ModBridge.ExtensionCallbackAlive(_closeFoundryMonth);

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

    internal string FoundryDependency() => FoundryAvailable && HasStudioClock
        ? "" : "foundry_inactive";

    internal string FoundryDesignProblem(string kind)
    {
        if (FoundryDependency() is { Length: > 0 } dependency) return dependency;
        var technology = kind switch
        {
            "home" or "enthusiast" => "device.Home",
            "handheld" => "device.Handheld",
            _ => null
        };
        if (technology == null) return "invalid";
        if (!WorldTechnology.IsAvailable(technology))
            return kind == "handheld" ? "design_tech_handheld" : "design_tech_home";
        // Foundry does not select a CPU architecture. Its portable design uses the native entry-level core.
        if (HasIndustryCampaign && kind == "handheld" && HardwareSource(new IndustryHardwareBlueprint { Form = IndustryDevice.Handheld }) == null)
            return "design_portable_source";
        return "";
    }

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
        if (FoundryDependency() == "") _closeFoundryMonth.Call(GameMonth);
    }

    internal Rows FoundryCatalog()
    {
        var result = new Rows();
        if (FoundryDependency() != "") return result;
        foreach (var p in _devMgr.CompletedProjects.Concat(_devMgr.Projects).DistinctBy(p => p.PlatformCatalogId))
        {
            if (p.PlatformTarget != null || p.PostRelease != PostReleaseType.None && !GameDevManager.IsMarketEdition(p)) continue;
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
        var group = HasCorporateDlc ? CorporateDlc.Get("model").AsGodotObject() : null;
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
            string suffix = game.TryGetValue("market_id", out var marketId) ? marketId.AsString() : $"{studio["id"].AsString()}/{serial.AsInt32()}";
            int month = game.TryGetValue("month", out var released) ? released.AsInt32() : 0;
            long cost = game.GetValueOrDefault("cost", 0).AsInt64();
            if (cost == 0 && plans != null && plans.TryGetValue(game.GetValueOrDefault("plan", ""), out var plan))
                cost = plan.AsGodotDictionary().GetValueOrDefault("cost", 0).AsInt64();
            result.Add(new Map { ["id"] = "group/" + suffix,
                ["title"] = DlcText.SavedTitle(game) ?? BusinessText($"集团项目 {suffix}", Loc.InlineFormat($"Group project {suffix}")),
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
            if (!FoundryDesignsAllowed(expected, json.RootElement)) return false;
        }
        catch (JsonException) { return false; }

        // The save captures both the expansion slot and the corresponding cash flows.
        ScriptSlot[FoundrySlot] = next;
        var brand = BusinessText("造机时代", "Console Foundry");
        if (income > 0) _res.EarnMoney(income, "platform_receipts", brand);
        if (expense > 0) _res.SpendMoney(expense, "platform_operations", brand);
        return true;
    }

    private bool FoundryDesignsAllowed(string expected, JsonElement next)
    {
        if (next.ValueKind != JsonValueKind.Object || !next.TryGetProperty("models", out var models) ||
            models.ValueKind != JsonValueKind.Array) return false;
        using var previous = string.IsNullOrEmpty(expected) ? null : JsonDocument.Parse(expected);
        JsonElement existing = default;
        if (previous != null && (previous.RootElement.ValueKind != JsonValueKind.Object ||
            !previous.RootElement.TryGetProperty("models", out existing) || existing.ValueKind != JsonValueKind.Array)) return false;
        int existingCount = previous == null ? 0 : existing.GetArrayLength();
        if (models.GetArrayLength() < existingCount) return false;
        // Existing designs keep their qualification. Only a new design must pass the current gate.
        for (int i = 0; i < models.GetArrayLength(); i++)
        {
            var model = models[i];
            if (model.ValueKind != JsonValueKind.Object || !model.TryGetProperty("kind", out var kind) ||
                kind.ValueKind != JsonValueKind.String) return false;
            if (i < existingCount)
            {
                if (existing[i].ValueKind != JsonValueKind.Object || !existing[i].TryGetProperty("kind", out var oldKind) ||
                    oldKind.ValueKind != JsonValueKind.String || !kind.ValueEquals(oldKind.GetString())) return false;
            }
            else if (FoundryDesignProblem(kind.GetString()).Length != 0) return false;
        }
        return true;
    }
}

public partial class ModBridge
{
    public bool foundry_mount(Callable open, Callable closeMonth) => DecisionReadOnly ? false : (_gm?.MountFoundry(open, closeMonth) == true);
    public string foundry_dependency() => _gm?.FoundryDependency() ?? "foundry_inactive";
    public string foundry_design_problem(string kind) => _gm?.FoundryDesignProblem(kind) ?? "foundry_inactive";
    public VBoxContainer foundry_open(string title) => DecisionReadOnly ? null : (_gm?.OpenFoundryDesk(title));
    public void foundry_style_toggle(CheckBox checkBox, Color ink) => Theme.StyleToggle(checkBox, ink);
    public long foundry_cash() => _gm?.CorporateCashAvailable ?? 0;
    public Rows foundry_catalog() => _gm?.FoundryCatalog() ?? new();
    public Rows foundry_partners() => _gm?.FoundryPartners() ?? new();
    public bool foundry_commit(string expected, string next, long income, long expense) =>
        DecisionReadOnly ? false : (_gm?.CommitFoundry(expected, next, income, expense) == true);
}
