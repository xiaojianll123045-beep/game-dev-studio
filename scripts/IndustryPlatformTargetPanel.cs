using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

internal sealed record IndustryTargetReceipt(long Installed, int Reachable, int? FirstShipment, long Gifts = 0, double? LicensedRate = null);

public partial class GameManager
{
    private static string TargetText(string key, params object[] args) => Loc.TrF("industry.target." + key, args);
    private string TargetDate(int month) => $"{CalendarYearAt(month):0000}-{Mathf.PosMod(month, 12) + 1:00}";

    internal string TargetSpecs(IndustryPlatformTarget t)
    {
        if (t == null) return "";
        int? shipment = ActualTargetLaunch(t);
        string result = TargetText("spec", t.Name, TargetDate(t.PlannedLaunch),
            shipment is int first ? TargetDate(first) : TargetText("pending"), t.Sdk, InstalledPlayers(t));
        return shipment is int launch ? $"{result} · {TargetText("launch")} {TargetDate(launch)}–{TargetDate(launch + 2)}" : result;
    }

    internal static string TargetSalesSummary(GameProject game)
    {
        if (game.PlatformTarget is not { } t || Services.GameManager is not { } gm) return "";
        string status = "\n" + gm.TargetSpecs(t);
        if (game.Market?.Receipts.LastOrDefault() is { Target: { } r } receipt) {
            status += "\n" + TargetText("receipt", r.Installed, r.Reachable);
            if (r.LicensedRate is double rate) status += $" · {HardwareText("bundle")} {r.Gifts:N0} · {TargetText("licensed")} {rate:P1}";
            if (receipt.Generation > 1) status += $" · {TargetText("launch")} ×{receipt.Generation:0.##}";
        }
        return status;
    }

    private void AddModelLibrary(Container card, IndustryHardwareProduct product)
    {
        var library = _devMgr.ReleasedGameSources().Where(g => RunsOn(g.PlatformTarget, product)).Select(g => g.Name)
            .Concat(SignedStudioLibrary().Where(r => StudioRunsOn(r.Game.Distribution.Model,product)).Select(r => $"{r.Game.Name} ({r.Owner.Name} · {StudioPlatformSummary(r.Game.Distribution)})")).ToArray();
        if (library.Length > 0) card.AddChild(WorkspaceUi.Text(TargetText("library", string.Join(" · ", library)), 14));
    }

    internal IEnumerable<IndustryHardwareProduct> ListedDesignModels => HasIndustryCampaign
        ? Hardware.Products.Where(p => IndustryHardwareDesign.HasPlayerInstallBase(p.Blueprint.Form)) : [];

    private string TargetTechnologyOrigin(string id, ref Dictionary<string, string> companies)
    {
        if (!WorldTechnology.IsAvailable(id) || WorldTechnology.FirstEvidence(id) is not { } proof ||
            WorldTechCatalog.BuiltIn.Find(id) is not { } definition) return "";
        companies ??= TopologyCompanyNames(out _);
        return TopologyTitle(definition) + " · " + TopologyEvidence(definition, proof, companies);
    }

    internal string PlatformDetail(Platform platform, bool available, ref Dictionary<string, string> companies)
    {
        string Title(string id) => TopologyTitle(WorldTechCatalog.BuiltIn.Find(id));
        const string touch = "device.Touch", first = "cross_v1", second = "cross_v2";
        var world = WorldTechnology;
        if (platform == Platform.PC) {
            if (MarketHasGeneralPurposeDevice(IndustryDevice.Desktop)) return TargetTechnologyOrigin("device.Desktop", ref companies);
            return Loc.UiText("开局即可使用车库开发终端。", "The garage development terminal is available from the start.");
        }
        if (platform == Platform.Console) {
            if (!available) return TopologyText("requires", Title(first) + Loc.UiText(" 或 ", " or ") + Title(second));
            // Either receipt suffices. Present the earliest documented enabling technology.
            string tech = new[] { first, second }.Where(world.IsAvailable)
                .OrderBy(id => world.FirstEvidence(id)?.Month ?? int.MinValue).First();
            return TargetTechnologyOrigin(tech, ref companies);
        }
        if (!available) {
            var needs = new List<string>();
            if (!world.IsAvailable(second)) needs.Add(Title(second));
            if (!world.IsAvailable(touch)) needs.Add(Title(touch));
            if (HasIndustryCampaign && !ShippedConsumerModels().Any(sale => sale.Board.Form == IndustryDevice.Touch && GeneralPurposeBoard(sale.Board)))
                needs.Add(Loc.UiText("通用触屏设备向玩家出货", "a general-purpose touch device shipped to players"));
            return Loc.UiText("需要：", "Requires: ") + string.Join(" · ", needs);
        }
        return TargetTechnologyOrigin(second, ref companies) + "\n" + TargetTechnologyOrigin(touch, ref companies);
    }

    internal string ModelDetail(IndustryDevice form, string maker, int? shipment, ref Dictionary<string, string> companies)
    {
        string detail = TargetTechnologyOrigin("device." + form, ref companies);
        string origin = shipment is int month ? Loc.UiText("首次出货", "First shipment") + " · " + maker + " · " + TargetDate(month) : maker;
        return detail.Length == 0 ? origin : origin + "\n" + detail;
    }

    internal string RivalModelDetail(IndustryPlatformTarget target, ref Dictionary<string, string> companies)
    {
        var firm = MarketRivals.Firms.First(f => f.Name == target.Maker);
        return ModelDetail(RivalModelBlueprint(firm, target.ModelQuarter).Form, target.Maker, ActualTargetLaunch(target), ref companies);
    }
}

internal sealed class IndustryPlatformTargetPicker
{
    internal OptionButton Picker { get; } = new() { Name = "BlueprintPlatform", FitToLongestItem = false };
    private readonly GameManager game;
    private readonly Func<Platform, bool> available;
    private readonly int genericCount;
    private int[] ids = [];

    internal IndustryPlatformTargetPicker(GameManager game, Func<Platform, bool> available, Platform selected)
    {
        this.game = game;
        this.available = available;
        Style(Picker);
        foreach (var platform in Enum.GetValues<Platform>()) Picker.AddItem(platform.Name(), (int)platform);
        genericCount = Picker.ItemCount;
        Picker.Select(Picker.GetItemIndex((int)selected));
    }

    internal static void Style(OptionButton picker)
    {
        GameManager.StyleBusinessPicker(picker);
        picker.GetPopup().AddThemeColorOverride("font_disabled_color", WorkspaceUi.Muted);
    }

    internal static void Row(OptionButton picker, int index, string name, bool enabled, string detail)
    {
        string caption = enabled ? name : name + " · " + detail;
        if (picker.GetItemText(index) != caption) picker.SetItemText(index, caption);
        if (picker.IsItemDisabled(index) == enabled) picker.SetItemDisabled(index, !enabled);
        if (picker.GetItemTooltip(index) != detail) picker.SetItemTooltip(index, detail);
    }

    internal static void Describe(OptionButton picker) => picker.TooltipText = picker.AccessibilityDescription =
        string.Join("\n", Enumerable.Range(0, picker.ItemCount).Select(i => picker.IsItemDisabled(i)
            ? picker.GetItemText(i) : picker.GetItemText(i) + " · " + picker.GetItemTooltip(i)));

    internal bool Refresh(DesignBlueprint draft, Platform platform, bool engineering)
    {
        Dictionary<string, string> companies = null;
        for (int i = 0; i < genericCount; i++) {
            var p = (Platform)Picker.GetItemId(i);
            bool enabled = available(p);
            Row(Picker, i, p.Name(), enabled, game.PlatformDetail(p, enabled, ref companies));
        }
        var models = game.ListedDesignModels.ToArray();
        if (!models.Select(p => p.Id).SequenceEqual(ids)) {
            while (Picker.ItemCount > genericCount) Picker.RemoveItem(Picker.ItemCount - 1);
            ids = models.Select(p => p.Id).ToArray();
            foreach (var model in models) Picker.AddItem(model.Name);
        }
        var eligible = game.DesignTargets.Select(p => p.Id).ToHashSet();
        for (int i = 0; i < models.Length; i++) {
            var model = models[i];
            var p = GameManager.DevicePlatform(model.Blueprint.Form);
            bool listed = eligible.Contains(model.Id);
            bool enabled = listed && (engineering ? available(p) : game.EraPlatform(p));
            string detail = !listed ? Loc.UiText("需要已有玩家装机量", "Requires an existing player install base") :
                !enabled ? game.PlatformDetail(p, false, ref companies) :
                game.ModelDetail(model.Blueprint.Form, StudioShares.PlayerLabel(game.Founder), model.ShippedUnits > 0 ? model.FirstSale?.Month : null, ref companies);
            Row(Picker, genericCount + i, p.Name() + " · " + model.Name, enabled, detail);
        }
        int index = draft.Target == null ? Picker.GetItemIndex((int)platform) : Array.IndexOf(ids, draft.Target.ProductId);
        if (index >= 0 && draft.Target != null) index += genericCount;
        if (Picker.Selected != index) Picker.Select(index);
        Describe(Picker);
        if (index < 0 || Picker.IsItemDisabled(index)) return false;
        if (draft.Target != null) draft.Target = game.SignOwnTarget(models[index - genericCount]);
        return true;
    }

    internal bool TrySelect(int index, DesignBlueprint draft, ref Platform platform, bool engineering)
    {
        if (index < 0 || index >= Picker.ItemCount || Picker.IsItemDisabled(index)) return false;
        IndustryPlatformTarget model = null;
        if (index >= genericCount && (model = game.ResolveOwnTarget(ids[index - genericCount])) == null) return false;
        var next = model?.Platform ?? (Platform)Picker.GetItemId(index);
        bool enabled = model != null && !engineering ? game.EraPlatform(next) : available(next);
        if (!enabled) return false;
        draft.Target = model;
        platform = next;
        return true;
    }

    internal string SelectedDetail(IndustryPlatformTarget model)
    {
        if (Picker.Selected < 0) return "";
        string detail = Picker.GetItemTooltip(Picker.Selected);
        return model == null || Picker.IsItemDisabled(Picker.Selected) ? detail : game.TargetSpecs(model) + "\n" + detail;
    }
    internal static Func<GameDevManager.PostReleaseStrategy, FollowupTerms, GameProject> PortChoices(Container card, GameDevManager dev, GameProject source)
    {
        var game = Services.GameManager;
        var picker = new OptionButton { Name = "PortTargetModel", FitToLongestItem = false };
        Style(picker);
        card.AddChild(picker);
        var requirement = WorkspaceUi.Text("", 13, WorkspaceUi.Muted);
        card.AddChild(requirement);
        var choices = new List<(Platform Platform, IndustryPlatformTarget Model)>();
        bool chooseReplacement = false;
        void Refresh() {
            (Platform Platform, IndustryPlatformTarget Model)? prior = picker.Selected >= 0 ? choices[picker.Selected] : null;
            var offered = dev.PortPlatforms(source).Select(platform => (Platform: platform, Model: (IndustryPlatformTarget)null)).ToList();
            offered.AddRange(game.RivalTargets().Select(t => (t.Platform, t)));
            while (picker.ItemCount > offered.Count) picker.RemoveItem(picker.ItemCount - 1);
            Dictionary<string, string> companies = null;
            int selected = -1, first = -1;
            for (int i = 0; i < offered.Count; i++) {
                var (p, model) = offered[i];
                if (i == picker.ItemCount) picker.AddItem("");
                var quote = model == null ? null : dev.PreviewF05RivalPort(source, model);
                bool enabled = quote?.DisabledReason == null;
                Row(picker, i, model?.Name ?? p.Name(), enabled, model == null
                    ? game.PlatformDetail(p, true, ref companies) : game.RivalModelDetail(model, ref companies) + $" · ¥{quote.Cost:N0} · ×{quote.LaborMultiplier:0.##} " + quote.DisabledReason);
                if (first < 0 && enabled) first = i;
                if (prior is { } old && old.Platform == p && (model == null ? old.Model == null : model.SameModel(old.Model))) selected = i;
            }
            choices = offered;
            if (prior.HasValue) chooseReplacement = selected < 0;
            int current = selected >= 0 || chooseReplacement ? selected : first;
            if (picker.Selected != current) picker.Select(current);
            picker.Visible = offered.Count != 0;
            Describe(picker);
            bool canStart = GameDevManager.CanCreatePostRelease(PostReleaseType.Port, source);
            if (picker.Selected < 0) picker.Text = Loc.Tr("dev.platform");
            requirement.Text = canStart && picker.Selected >= 0 ? picker.GetItemTooltip(picker.Selected)
                : GameDevManager.GetPostReleaseUnlockReq(PostReleaseType.Port, source);
            requirement.AddThemeColorOverride("font_color", canStart ? WorkspaceUi.Muted : WorkspaceUi.Warn);
            if (card.GetNodeOrNull<Button>("StartPort") is { } start) start.Disabled = !canStart || picker.Selected < 0 || picker.IsItemDisabled(picker.Selected);
        }
        Refresh();
        picker.ItemSelected += _ => { chooseReplacement = false; Refresh(); };
        picker.GetPopup().AboutToPopup += Refresh;
        var timer = new Timer { WaitTime = 1, Autostart = true };
        card.AddChild(timer);
        timer.Timeout += () => {
            if (!card.IsVisibleInTree()) return;
            Refresh();
        };
        return (strategy, terms) => {
            if (picker.Selected < 0 || picker.IsItemDisabled(picker.Selected)) return null;
            var (p, model) = choices[picker.Selected];
            if (model != null) return dev.CreateConfiguredFollowup(source, PostReleaseType.Port, strategy, terms, model);
            return dev.CreateConfiguredFollowup(source, PostReleaseType.Port, strategy, terms, portPlatform: p);
        };
    }
}
