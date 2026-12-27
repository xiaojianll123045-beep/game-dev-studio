using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

/// <summary>A project wizard owns the draft. Its controls can be rebuilt when the planning page changes.</summary>
internal sealed partial class DesignBlueprintPanel
{
    private sealed record Choice(int Bit, string Key, string TitleKey = null, string DetailKey = null)
    {
        internal string Title => Loc.Tr(TitleKey ?? "blueprint." + Key);
        internal string Detail => Loc.Tr(DetailKey ?? "blueprint." + Key + ".detail");
    }
    private static readonly Choice[] Choices = {
        new(DesignBlueprint.LargeMaps, "maps"),
        new(DesignBlueprint.LocalCoop, "coop"),
        new(DesignBlueprint.Permadeath, "permadeath"),
        new(DesignBlueprint.EnvironmentalNarrative, "narrative"),
        new(DesignBlueprint.PhysicsShortcuts, "physics"),
        new(0, "compression")
    };

    internal DesignBlueprint Blueprint { get; } = new();
    private DesignBudget _quote;
    internal bool CanSubmit => _quote?.Fits == true;
    internal string StatusText { get; private set; } = "";
    private bool _editing;
    private Action _reveal, _refreshBudget;
    internal void RefreshBudget() => _refreshBudget?.Invoke();
    internal void Reveal() => _reveal?.Invoke();

    private static string Text(string key, params object[] args) => Loc.TrF("blueprint." + key, args);

    private static string Signed(int value) => value.ToString("+0;-0;0");

    private static GridContainer Columns(Container parent, int minColumnWidth)
    {
        var grid = new GridContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", 12);
        grid.AddThemeConstantOverride("v_separation", 8);
        void Resize() => grid.Columns = grid.Size.X >= 2 * minColumnWidth + 12 ? 2 : 1;
        grid.Resized += Resize;
        parent.AddChild(grid);
        Resize();
        return grid;
    }

    private static Action<int, int> AddMeter(Container parent, string resource, string name)
    {
        var box = WorkspaceUi.Stack(4);
        parent.AddChild(box);
        var label = WorkspaceUi.Text("", 14);
        var bar = WorkspaceUi.Progress(0);
        bar.Name = name;
        box.AddChild(label);
        box.AddChild(bar);
        var normal = bar.GetThemeStylebox("fill");
        var warning = Theme.Panel(WorkspaceUi.Warn, null, 3);
        return (used, limit) =>
        {
            label.Text = Text("meter", resource, used, limit);
            label.AddThemeColorOverride("font_color", used > limit ? WorkspaceUi.Warn : WorkspaceUi.Ink);
            bar.Value = 100.0 * used / limit;
            bar.AddThemeStyleboxOverride("fill", used > limit ? warning : normal);
        };
    }

    private static string Effects(DesignBudget q)
    {
        var effects = new List<string>();
        if (q.ExtraMonths != 0) effects.Add(Text("months", Signed(q.ExtraMonths)));
        if (q.Bugs != 0) effects.Add(Text("bugs", Signed(q.Bugs)));
        void Score(string key, int change)
        {
            if (change != 0) effects.Add($"{Loc.Tr(key)} {Signed(change)}");
        }
        Score("review.gameplay", q.Gameplay);
        Score("review.story", q.Story);
        Score("review.graphics", q.Graphics);
        Score("review.stability", q.Stability);
        return effects.Count == 0 ? Text("no_effect") : string.Join("  ·  ", effects);
    }

    private static bool Enabled(DesignBlueprint draft, int bit) => bit == 0 ? draft.Compression == 1 : draft.Has(bit);

    private static void SetChoice(DesignBlueprint draft, int bit, bool enabled)
    {
        if (bit == 0) draft.Compression = enabled ? 1 : 0;
        else if (enabled) draft.ModuleMask |= bit;
        else draft.ModuleMask &= ~bit;
    }

    internal void AddTo(Container parent, ScrollContainer scroll, Platform platform, Func<Platform, bool> available, Action<Platform> selectPlatform,
        Action changed, IReadOnlyCollection<string> components = null, Action reviewComponents = null,
        Func<GameEngine> engine = null, Func<bool> online = null)
    {
        var garage = Services.GameManager;
        bool creative = garage?.HasIndustryCampaign == true;
        if (creative && !Blueprint.Creative)
        {
            Blueprint.Engineering ??= DesignBlueprint.Rules.Starter;
            AddEngineeringPanel(parent, scroll, platform, available, selectPlatform, changed, components, reviewComponents, engine, online);
            return;
        }
        var choices = creative ? Choices.Append(new Choice(DesignBlueprint.PrecisionTrials, "precision", "creative.precision", "creative.precision.detail")).ToArray() : Choices;
        if (garage?.GarageScrollingUnlocked == true)
        {
            choices = choices.Append(new Choice(DesignBlueprint.GarageScrolling, "scrolling", "garage.module.name", "garage.module.detail")).ToArray();
        }
        var card = WorkspaceUi.Card(parent, rail: WorkspaceUi.Accent);
        card.Name = "DesignBlueprintPanel";
        card.AddChild(WorkspaceUi.Text(Text("title"), 17));
        var platformRow = WorkspaceUi.Actions();
        var platformLabel = WorkspaceUi.Text(Loc.Tr("dev.platform"), 14);
        platformLabel.AutowrapMode = TextServer.AutowrapMode.Off;
        platformRow.AddChild(platformLabel);
        var models = new IndustryPlatformTargetPicker(garage, available, platform);
        var picker = models.Picker;
        bool targetUnavailable = false;
        void RefreshMachines() => targetUnavailable = !models.Refresh(Blueprint, platform, engineering: false);
        RefreshMachines();
        platformRow.AddChild(picker);
        card.AddChild(platformRow);
        var targetInfo = WorkspaceUi.Text("", 13, WorkspaceUi.Muted);
        card.AddChild(targetInfo);

        string compute = Text("compute");
        string storage = Text("storage");
        var meters = Columns(card, 160);
        var showCompute = AddMeter(meters, compute, "BlueprintCompute");
        var showStorage = AddMeter(meters, storage, "BlueprintStorage");
        var warning = WorkspaceUi.Text("", 13, WorkspaceUi.Warn);
        card.AddChild(warning);
        var fixes = Columns(card, 220);
        var switches = new CheckBox[choices.Length];
        var fixButtons = new Button[2];
        var fixTargets = new int[fixButtons.Length];
        for (int i = 0; i < fixButtons.Length; i++)
        {
            int slot = i;
            var fix = WorkspaceUi.ActionButton("", () =>
            {
                var check = switches[fixTargets[slot]];
                check.ButtonPressed = !check.ButtonPressed;
            }, caution: true);
            fix.Name = "BlueprintFix" + i;
            fix.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            fix.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            fixes.AddChild(fix);
            fixButtons[i] = fix;
        }
        var toggle = new Button { Name = "BlueprintEdit", AutowrapMode = TextServer.AutowrapMode.WordSmart };
        WorkspaceUi.ButtonStyle(toggle);
        card.AddChild(toggle);

        DesignBlueprint recommended = null;
        var suggest = new Button { Text = Loc.Tr("creative.recommend") };
        WorkspaceUi.ButtonStyle(suggest);
        suggest.Name = "BlueprintRecommend";
        suggest.Visible = creative;
        card.AddChild(suggest);
        if (creative) card.AddChild(WorkspaceUi.Text(Loc.Tr("creative.range"), 13, WorkspaceUi.Muted));
        var editor = WorkspaceUi.Stack(8);
        card.AddChild(editor);
        var tiles = Columns(editor, 260);
        var costs = new Label[choices.Length];
        var effects = WorkspaceUi.Text("", 13);
        var review = WorkspaceUi.ActionButton(Text("component_action"), () => reviewComponents?.Invoke());
        review.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        card.AddChild(review);
        if (garage?.AddGaragePublisherOption(card) is { } publishing)
        {
            publishing.SetPressedNoSignal(Blueprint.UseGaragePublisher);
            publishing.Toggled += enabled => Blueprint.UseGaragePublisher = enabled;
        }

        DesignBudget Quote(DesignBlueprint draft)
        {
            var quote = draft.Quote(platform, components);
            return targetUnavailable ? quote with { Fits = false } : quote;
        }

        void Refresh()
        {
            targetInfo.Text = models.SelectedDetail(Blueprint.Target);
            targetInfo.Visible = targetInfo.Text.Length > 0;
            var q = _quote = Quote(Blueprint);
            showCompute(q.ComputeUsed, q.ComputeLimit);
            showStorage(q.StorageUsed, q.StorageLimit);
            var shortages = new List<string>();
            if (targetUnavailable) shortages.Add(Loc.TrF("career.unavailable", Blueprint.Target?.Name ?? platform.Name()));
            void Excess(string name, int used, int limit)
            {
                if (used > limit) shortages.Add(Text("over", name, used - limit));
            }
            Excess(compute, q.ComputeUsed, q.ComputeLimit);
            Excess(storage, q.StorageUsed, q.StorageLimit);
            if (creative && !Blueprint.ValidFeatureCount) shortages.Add(Loc.Tr("creative.range"));
            StatusText = string.Join("  ·  ", shortages);
            warning.Text = StatusText;
            warning.Visible = !q.Fits;
            review.Visible = !q.Fits && components?.Count > 0 && reviewComponents != null;
            int count = creative ? Blueprint.FeatureCount : choices.Count(choice => Enabled(Blueprint, choice.Bit));
            if (creative)
            {
                recommended = Blueprint.RecommendPair(Quote, garage.GarageScrollingUnlocked);
                suggest.Disabled = recommended == null;
                for (int i = 0; i < choices.Length; i++)
                    switches[i].Disabled = count >= 4 && choices[i].Bit != 0 && !Blueprint.Has(choices[i].Bit);
            }
            toggle.Text = _editing ? Text("hide", count)
                : Text("edit", count);
            editor.Visible = _editing;
            effects.Text = Effects(q);
            fixes.Visible = !q.Fits;
            if (!_editing && q.Fits) return;
            static int ExcessUnits(DesignBudget budget) => Math.Max(0, budget.ComputeUsed - budget.ComputeLimit)
                + Math.Max(0, budget.StorageUsed - budget.StorageLimit);
            var improvements = new List<(int Index, int Remaining)>();
            for (int i = 0; i < choices.Length; i++)
            {
                int bit = choices[i].Bit;
                bool active = Enabled(Blueprint, bit);
                var alternate = Blueprint.ForTarget(Blueprint.Target);
                SetChoice(alternate, bit, !active);
                var other = Quote(alternate);
                if (!q.Fits && (!creative || alternate.ValidFeatureCount) && ExcessUnits(other) < ExcessUnits(q)) improvements.Add((i, ExcessUnits(other)));
                var (on, off) = active ? (q, other) : (other, q);
                costs[i].Text = Text("delta",
                    Signed(on.ComputeUsed - off.ComputeUsed), Signed(on.StorageUsed - off.StorageUsed));
            }
            var ranked = improvements.OrderBy(f => f.Remaining).ThenBy(f => Enabled(Blueprint, choices[f.Index].Bit))
                .Take(fixButtons.Length).ToArray();
            fixes.Visible = ranked.Length > 0;
            for (int i = 0; i < fixButtons.Length; i++)
            {
                var fix = fixButtons[i];
                fix.Visible = i < ranked.Length;
                if (!fix.Visible) continue;
                int index = fixTargets[i] = ranked[i].Index;
                var choice = choices[index];
                string action = Loc.Tr(Enabled(Blueprint, choice.Bit) ? "dlc.disable" : "dlc.enable");
                fix.Text = $"{action} · {choice.Title}";
                fix.TooltipText = choice.Detail;
            }
        }

        for (int i = 0; i < choices.Length; i++)
        {
            var choice = choices[i];
            var tile = WorkspaceUi.Card(choice.Bit == DesignBlueprint.GarageScrolling ? card : tiles, WorkspaceUi.Soft);
            var check = new CheckBox { Name = "Blueprint_" + choice.Key, Text = choice.Title,
                ButtonPressed = Enabled(Blueprint, choice.Bit), AutowrapMode = TextServer.AutowrapMode.WordSmart };
            switches[i] = check;
            Theme.StyleToggle(check);
            tile.AddChild(check);
            tile.AddChild(WorkspaceUi.Text(choice.Detail, 12, WorkspaceUi.Muted));
            costs[i] = WorkspaceUi.Text("", 13, WorkspaceUi.Accent);
            tile.AddChild(costs[i]);
            check.Toggled += enabled =>
            {
                if (check.Disabled && enabled) { check.SetPressedNoSignal(false); return; }
                SetChoice(Blueprint, choice.Bit, enabled);
                Refresh();
                changed();
            };
        }
        var impact = WorkspaceUi.Stack(2);
        card.AddChild(impact);
        impact.AddChild(WorkspaceUi.Text(Text("impact"), 14));
        impact.AddChild(effects);
        suggest.Pressed += () =>
        {
            if (recommended == null) return;
            Blueprint.ModuleMask = recommended.ModuleMask;
            Blueprint.Compression = recommended.Compression;
            for (int i = 0; i < choices.Length; i++) switches[i].SetPressedNoSignal(Enabled(Blueprint, choices[i].Bit));
            Refresh();
            changed();
        };
        toggle.Pressed += () => { _editing = !_editing; Refresh(); };
        picker.ItemSelected += index =>
        {
            if (!models.TrySelect((int)index, Blueprint, ref platform, engineering: false)) { RefreshBudget(); return; }
            targetUnavailable = false;
            selectPlatform(platform);
            Refresh();
            changed();
        };
        _reveal = () => { _editing = true; Refresh(); picker.GrabFocus(); scroll.EnsureControlVisible(picker); };
        _refreshBudget = () =>
        {
            bool wasUnavailable = targetUnavailable;
            RefreshMachines();
            targetInfo.Text = models.SelectedDetail(Blueprint.Target);
            targetInfo.Visible = targetInfo.Text.Length > 0;
            if (wasUnavailable == targetUnavailable && Quote(Blueprint) == _quote) return;
            Refresh();
            changed();
        };
        var timer = new Timer { WaitTime = 1, Autostart = true };
        card.AddChild(timer);
        timer.Timeout += () => { if (card.IsVisibleInTree()) RefreshBudget(); };
        picker.GetPopup().AboutToPopup += RefreshBudget;
        Refresh();
    }

    internal static Button ReviewButton(Action click)
    {
        var button = WorkspaceUi.ActionButton(Text("resolve"), click, caution: true);
        button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        return button;
    }
}
