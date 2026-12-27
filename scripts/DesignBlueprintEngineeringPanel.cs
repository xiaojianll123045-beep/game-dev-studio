using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;

internal static class EngineeringText
{
    private static readonly Lazy<Dictionary<string, string[]>> Source = new(() => JsonSerializer.Deserialize<Dictionary<string, string[]>>(
        Godot.FileAccess.GetFileAsString("res://scripts/industry_design/text.json")) ?? throw new JsonException("Missing design text"));
    internal static string Get(string id, params object[] args)
    {
        string key = "design.engineering." + id;
        string text = Loc.Tr(key);
        if (text == key)
        {
            var source = Source.Value[key];
            text = Loc.UiText(source[0], source[1]);
        }
        return string.Format(text, args);
    }
}

internal sealed partial class DesignBlueprintPanel
{
    private void AddEngineeringPanel(Container parent, ScrollContainer scroll, Platform platform, Func<Platform, bool> available,
        Action<Platform> selectPlatform, Action changed, IReadOnlyCollection<string> components, Action reviewComponents, Func<GameEngine> engine, Func<bool> online)
    {
        var gm = Services.GameManager;
        var card = WorkspaceUi.Card(parent, rail: WorkspaceUi.Accent);
        card.Name = "DesignBlueprintPanel";
        WorkspaceUi.Heading(card, EngineeringText.Get("title"), EngineeringText.Get("resources"));
        var models = new IndustryPlatformTargetPicker(gm, available, platform);
        var picker = models.Picker;
        card.AddChild(picker);
        var targetInfo = WorkspaceUi.Text("", 13, WorkspaceUi.Muted);
        card.AddChild(targetInfo);
        var meters = Columns(card, 160);
        var cpu = AddMeter(meters, Text("compute"), "BlueprintCompute");
        var storage = AddMeter(meters, Text("storage"), "BlueprintStorage");
        var ram = AddMeter(meters, "RAM (KB)", "BlueprintRam");
        var coverage = AddMeter(meters, EngineeringText.Get("cap"), "BlueprintCoverage");
        var warning = WorkspaceUi.Text("", 13, WorkspaceUi.Warn);
        card.AddChild(warning);
        if (reviewComponents != null) card.AddChild(WorkspaceUi.ActionButton(Text("component_action"), reviewComponents));
        var impact = WorkspaceUi.Text("", 13, WorkspaceUi.Muted);
        var axes = Columns(card, 195);
        void Slider(Container host, string key, int initial, Func<EngineeringAxes, int, EngineeringAxes> set)
        {
            var box = WorkspaceUi.Stack(1);
            host.AddChild(box);
            string title = EngineeringText.Get(key);
            var label = WorkspaceUi.Text($"{title}  {initial}", 13);
            box.AddChild(label);
            var slider = new HSlider { Name = "Engineering_" + key, MinValue = 0, MaxValue = 100, Step = 1, Value = initial,
                TooltipText = title, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            box.AddChild(slider);
            slider.ValueChanged += value => {
                Blueprint.Engineering = set(Blueprint.Engineering, (int)value);
                label.Text = $"{title}  {value:0}";
                _refreshBudget();
            };
        }
        var a = Blueprint.Engineering;
        Slider(axes, "simulation", a.Simulation, (v, n) => v with { Simulation = n });
        Slider(axes, "assets", a.Assets, (v, n) => v with { Assets = n });
        Slider(axes, "systems", a.Systems, (v, n) => v with { Systems = n });
        card.AddChild(impact);
        var position = new CheckButton { Text = EngineeringText.Get("position") };
        Theme.ApplyButtonTextColor(position, Theme.TextPrimary);
        card.AddChild(position);
        var market = Columns(card, 195);
        market.Visible = false;
        position.Toggled += shown => market.Visible = shown;
        Slider(market, "difficulty", a.Difficulty, (v,n) => v with { Difficulty = n });
        Slider(market, "session", a.Session, (v,n) => v with { Session = n });
        Slider(market, "social", a.Social, (v,n) => v with { Social = n });
        Slider(market, "narrative", a.Narrative, (v,n) => v with { Narrative = n });
        var compact = new CheckBox { Text = EngineeringText.Get("compact"), ButtonPressed = Blueprint.Compression == 1,
            AutowrapMode = TextServer.AutowrapMode.WordSmart };
        Theme.StyleToggle(compact);
        card.AddChild(compact);
        compact.Toggled += on => { Blueprint.Compression = on ? 1 : 0; _refreshBudget(); };
        var scrolling = new CheckBox { Name = "Blueprint_scrolling", Text = Loc.Tr("garage.module.name"), ButtonPressed = Blueprint.Has(DesignBlueprint.GarageScrolling), TooltipText = Loc.Tr("garage.module.detail") };
        Theme.StyleToggle(scrolling);
        card.AddChild(scrolling);
        scrolling.Toggled += enabled => { SetChoice(Blueprint, DesignBlueprint.GarageScrolling, enabled); _refreshBudget(); };
        if (gm.AddGaragePublisherOption(card) is { } publisher)
        {
            publisher.SetPressedNoSignal(Blueprint.UseGaragePublisher);
            publisher.Toggled += enabled => Blueprint.UseGaragePublisher = enabled;
        }
        var features = WorkspaceUi.Text("", 13, WorkspaceUi.Accent);
        features.Name = "EngineeringMarketFeatures";
        card.AddChild(features);
        bool missing = false;
        void Refresh()
        {
            var wanted = Blueprint.Target;
            missing = !models.Refresh(Blueprint, platform, engineering: true);
            scrolling.Visible = gm.GarageScrollingUnlocked;
            int playFeatures = gm.EngineeringPlayFeatures(Blueprint, engine?.Invoke(), online?.Invoke() == true);
            features.Visible = playFeatures != 0;
            if (features.Visible)
                features.Text = EngineeringText.Get("features", string.Join(" · ", IndustryInfluence.Modules
                    .Where(id => (id & playFeatures) != 0).Select(GameManager.InfluenceModule)));
            var q = Blueprint.Quote(platform, components);
            _quote = q with { Fits = q.Fits && !missing };
            targetInfo.Text = models.SelectedDetail(Blueprint.Target);
            targetInfo.Visible = targetInfo.Text.Length > 0;
            cpu(q.ComputeUsed, q.ComputeLimit);
            storage(q.StorageUsed, q.StorageLimit);
            int ramCap = (int)Math.Clamp(Math.Floor(q.RamLimitKB), 1, int.MaxValue);
            ram(q.RamKB, ramCap);
            coverage(q.Complexity, q.ComplexityLimit);
            var issues = new List<string>();
            void Over(string name, int used, int limit) { if (used > limit) issues.Add(Text("over", name, used - limit)); }
            Over(Text("compute"), q.ComputeUsed, q.ComputeLimit);
            Over(Text("storage"), q.StorageUsed, q.StorageLimit);
            Over("RAM (KB)", q.RamKB, ramCap);
            Over(EngineeringText.Get("cap"), q.Complexity, q.ComplexityLimit);
            if (missing) issues.Add(Loc.TrF("career.unavailable", wanted?.Name ?? platform.Name()));
            StatusText = warning.Text = string.Join(" · ", issues);
            warning.Visible = issues.Count > 0;
            impact.Text = EngineeringText.Get("impact", q.ExtraMonths, q.Bugs, Blueprint.EngineeringDebt);
        }
        picker.ItemSelected += index => {
            if (!models.TrySelect((int)index, Blueprint, ref platform, engineering: true)) { _refreshBudget(); return; }
            selectPlatform(platform);
            _refreshBudget();
        };
        _refreshBudget = () => { Refresh(); changed(); };
        _reveal = () => { picker.GrabFocus(); scroll.EnsureControlVisible(picker); };
        var timer = new Timer { WaitTime = 1, Autostart = true };
        card.AddChild(timer);
        picker.GetPopup().AboutToPopup += _refreshBudget;
        timer.Timeout += () => { if (!card.IsVisibleInTree()) return; var previous = _quote; Refresh(); if (_quote != previous) changed(); };
        Refresh();
    }
}

public partial class GameDevPopup
{
    private void RenderPrototype(GameProject project, PrototypeReceipt s)
    {
        var parent = s.Phase == PrototypePhase.Review ? DecisionBar(project, "PrototypeActions", _content) : _content;
        var card = parent == _content ? WorkspaceUi.Card(_content, rail: s.Phase == PrototypePhase.Review ? WorkspaceUi.Warn : WorkspaceUi.Accent)
            : WorkspaceUi.Stack(4);
        if (parent != _content) parent.AddChild(card);
        card.Name = "PrototypeReview";
        WorkspaceUi.Heading(card, EngineeringText.Get("prototype"));
        string status = s.Phase switch {
            PrototypePhase.Research => EngineeringText.Get("research", s.PrototypeFee),
            PrototypePhase.Redesign => EngineeringText.Get("wait", Math.Max(0, s.ResumeMonth - _gm.GameMonth), s.SunkBudget),
            PrototypePhase.Production => EngineeringText.Get("production", s.Confidence, s.ProductionPaid, s.SunkBudget),
            _ => EngineeringText.Get("review", s.Confidence, s.Gate, s.Crew) };
        card.AddChild(WorkspaceUi.Text(status, 14));
        if (s.Phase != PrototypePhase.Review) return;
        if (_gm.PendingGarageDate(project))
        {
            _gm.AddIndustryDateReview(card, project, RenderStep3_Status);
            var inbox = WorkspaceUi.ActionButton(Loc.Tr("inbox.messages"), _gm.OpenPlanningInbox, primary: true);
            inbox.Name = "PrototypeDateInbox";
            card.AddChild(inbox);
            return;
        }
        var r = DesignBlueprint.Rules;
        long balance = Math.Max(0, s.Remainder - s.ProductionPaid);
        void Choice(PrototypeChoice choice, long cost, string caption)
        {
            var b = WorkspaceUi.ActionButton(caption, () => {
                if (!_devMgr.ResolvePrototype(project, choice)) _gm.ShowToast(project.Name, Loc.Tr("ui.insufficient_funds"), Theme.Danger);
                RenderStep3_Status();
            });
            b.Name = "Prototype" + choice;
            b.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            card.AddChild(b);
            void Refresh() { b.Disabled = cost > 0 && _res.Money < cost; b.TooltipText = b.Disabled ? Loc.Tr("ui.insufficient_funds") : ""; }
            Refresh();
            var timer = new Timer { WaitTime = 0.5, Autostart = true };
            b.AddChild(timer);
            timer.Timeout += Refresh;
        }
        if (s.Confidence < s.Gate)
            Choice(PrototypeChoice.Redesign, s.PrototypeFee, EngineeringText.Get("redesign", s.PrototypeFee, r.Delay(project.DesktopId, s.Iterations + 1), r.IterationBonus));
        Choice(PrototypeChoice.Commit, balance, EngineeringText.Get("commit", balance, s.Rebooted ? 0 : r.Risk(s.Confidence, s.Gate)));
        long cut = (long)Math.Ceiling(balance * r.CutScale);
        Choice(PrototypeChoice.Reduce, cut, EngineeringText.Get("reduce", cut, r.CutScale, r.CutConfidence));
    }
}
