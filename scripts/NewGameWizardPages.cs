using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

internal sealed partial class NewGameWizard
{
    private readonly TechChoiceList systemList = new();
    private void Concept()
    {
        if (host is NewGameWorkflow workflow)
            workflow.Leadership.AddMode(form, () => { designOpen = resourceOpen = false; ChangePage(); });
        form.AddChild(WorkspaceUi.Text(T("name")));
        var input = new LineEdit { Name = "ProjectName", Text = draft.Name, MaxLength = GameTitles.MaxProjectNameLength,
            AccessibilityName = T("name") };
        fields["name"] = input;
        form.AddChild(input);
        input.TextChanged += value => { draft.Name = value; customName = true; QueueInput(estimateNeeded: false); };
        Choices(T("genre"), "genre", host.Genres, draft.Genre, g => g.Name(), g => draft.Genre = g);
        Choices(T("theme"), "theme", host.Themes, draft.Theme, t => t.Name(), t =>
        {
            if (t != draft.Theme && !customName) input.Text = draft.Name = host.SuggestName(t);
            draft.Theme = t;
        });
        var details = Fold(T("design"), designOpen, open => designOpen = open, out var toggle);
        fields["design"] = toggle;
        draft.Design.AddControls(details, QueueSlider);
        Picker(Delegating ? form : details, Loc.Tr("devmenu.design_philosophy"), "philosophy",
            Enum.GetValues<DesignPhilosophy>().Select(p => new NewGameOption(p.ToString(),
                Loc.Tr($"design.philosophy.{p.ToString().ToLowerInvariant()}.name"))).ToList(), draft.Philosophy.ToString(),
            id => { draft.Philosophy = Enum.Parse<DesignPhilosophy>(id); Changed(); });
        details.AddChild(WorkspaceUi.Text(T("ip")));
        var ip = new LineEdit { Text = draft.IPName, PlaceholderText = Loc.Tr("dev.ip_placeholder"), AccessibilityName = T("ip") };
        details.AddChild(ip);
        fields["ip"] = ip;
        ip.TextChanged += value => { draft.IPName = value.Trim(); QueueInput(); };
    }

    private void Choices<TValue>(string label, string field, IReadOnlyList<TValue> options, TValue current,
        Func<TValue, string> name, Action<TValue> set)
    {
        form.AddChild(WorkspaceUi.Text(label));
        var flow = WorkspaceUi.Actions();
        form.AddChild(flow);
        var group = new ButtonGroup();
        foreach (var option in options)
        {
            var button = new Button { Text = name(option), ToggleMode = true, ButtonGroup = group,
                ButtonPressed = EqualityComparer<TValue>.Default.Equals(current, option) };
            WorkspaceUi.ButtonStyle(button);
            flow.AddChild(button);
            if (!fields.ContainsKey(field) || button.ButtonPressed) fields[field] = button;
            button.Pressed += () => { set(option); Changed(); };
        }
    }

    private VBoxContainer Fold(string title, bool open, Action<bool> remember, out Button toggle)
    {
        var contents = WorkspaceUi.Stack();
        toggle = new Button { Text = title, ToggleMode = true, ButtonPressed = open };
        WorkspaceUi.ButtonStyle(toggle);
        form.AddChild(toggle);
        form.AddChild(contents);
        contents.Visible = open;
        toggle.Toggled += value => { contents.Visible = value; remember(value); };
        return contents;
    }

    private OptionButton Picker(Container parent, string label, string field, IReadOnlyList<NewGameOption> options,
        string selected, Action<string> set, bool noEngine = false)
    {
        string help = field switch { "engine" => "tut.tooltip.engine", "team" => "manual.teams.purpose",
            "philosophy" => "tut.tooltip.design", _ => null };
        var caption = help == null ? WorkspaceUi.Text(label) : WorkspaceUi.HintText(label, Loc.Tr(help));
        if (field == "engine")
        {
            caption.AutowrapMode = TextServer.AutowrapMode.Off;
            caption.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
            caption.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        }
        parent.AddChild(caption);
        var picker = new OptionButton { FitToLongestItem = false, ClipText = true, AccessibilityName = label };
        GameManager.StyleBusinessPicker(picker);
        int active = -1;
        var ids = new List<string>();
        foreach (var option in options)
        {
            if (noEngine && option.Id == null) continue;
            int index = ids.Count;
            ids.Add(option.Id);
            picker.AddItem(string.IsNullOrEmpty(option.Reason) ? Iso(option.Label) : T("locked", Iso(option.Label), option.Reason));
            picker.SetItemDisabled(index, !string.IsNullOrEmpty(option.Reason));
            picker.SetItemTooltip(index, option.Reason ?? option.Label);
            if (option.Id == selected) active = index;
        }
        if (noEngine)
        {
            if (ids.Count > 0) { picker.AddSeparator(); ids.Add(null); }
            if (selected == null) active = ids.Count;
            ids.Add(null);
            picker.AddItem(T("noEngine"));
        }
        picker.Select(active);
        var current = options.FirstOrDefault(o => o.Id == selected);
        if (current?.Reason is { Length: > 0 } reason)
        {
            picker.Text = T("replace", Iso(current.Label));
            picker.TooltipText = reason;
        }
        parent.AddChild(picker);
        if (current?.Reason is { Length: > 0 } why) parent.AddChild(WorkspaceUi.Text(why, UiTheme.Size("body"), WorkspaceUi.Warn));
        fields[field] = picker;
        picker.ItemSelected += index => { if (!picker.IsItemDisabled((int)index)) set(ids[(int)index]); };
        return picker;
    }

    private string LanguageLabel() => LanguageName(draft.LanguageId);
    private string EngineLabel() => draft.EngineId == null ? T("noEngine") : engines.FirstOrDefault(o => o.Id == draft.EngineId)?.Label ?? draft.EngineId;

    private WizardSystemDirectoryEntry DirectoryEntry(NewGameSystem system)
    {
        var status = statuses[system.Target.SystemId];
        return new(system.Target.SystemId, system.Label, system.ActiveUnits, system.Target.Selected,
            system.AssignedLanguageId, system.LockedReason, status.Status, status.CanSelect, status.ReasonKeys);
    }

    private string Reason(WizardSystemDirectoryEntry system)
    {
        string language = Iso(LanguageName(system.AssignedLanguageId ?? draft.LanguageId)), engine = Iso(EngineLabel()), os = Iso(system.Label);
        var reasons = system.ReasonKeys.Select(key => key switch {
            ProjectAdaptationRules.LanguageUnsupportedKey => Loc.TrF(key, language, os),
            ProjectAdaptationRules.EngineUnsupportedKey => Loc.TrF(key, engine, os),
            ProjectAdaptationRules.EngineLanguageUnsupportedKey => Loc.TrF(key, engine, language),
            _ => Loc.Tr(key)
        });
        if (string.IsNullOrEmpty(system.LockedReason)) return string.Join("\n", reasons);
        if (system.CanSelect) return system.LockedReason;
        return string.Join("\n", reasons.Prepend(system.LockedReason).DistinctBy(reason => reason.Replace("⁨", "").Replace("⁩", "")));
    }

    private NewGameIssue LanguageIssue()
    {
        var language = languages.FirstOrDefault(o => o.Id == draft.LanguageId);
        if (language == null || !string.IsNullOrEmpty(language.Reason)) return new("language", language?.Reason ?? T("needLanguage"));
        return null;
    }

    private NewGameIssue TechIssue()
    {
        if (LanguageIssue() is { } issue) return issue;
        var engine = engines.FirstOrDefault(o => o.Id == draft.EngineId);
        if (draft.EngineId != null && (engine == null || !string.IsNullOrEmpty(engine.Reason))) return new("engine", engine?.Reason ?? T("needEngine"));
        if (draft.SystemIds.Count == 0) return new("systems", T("needSystem"));
        var indexed = systems.ToDictionary(s => s.Target.SystemId);
        foreach (string id in draft.SystemIds)
        {
            if (!indexed.TryGetValue(id, out var row)) return new("systems", T("missingSystem", Iso(id)));
            if (!string.IsNullOrEmpty(row.LockedReason) || !statuses[id].CanSelect) return new("systems", Reason(DirectoryEntry(row)));
        }
        return null;
    }

    private readonly Dictionary<(string Kind, string Id), string> displayNames = new();
    internal static string PublicText(string value) => string.IsNullOrWhiteSpace(value) ||
        value.Contains("annual/", StringComparison.OrdinalIgnoreCase) || value.Contains("annual-isa/", StringComparison.OrdinalIgnoreCase)
        ? "—" : value;

    private string DisplayName(string kind, string id, string supplied = null)
    {
        if (string.IsNullOrEmpty(id)) return PublicText(supplied);
        if (displayNames.TryGetValue((kind, id), out var name)) return name;
        name = PublicText(supplied);
        if (name == "—" || name == id) name = PublicText(kind switch
        {
            "ISA" => host.ResolveIsaName(id),
            "OS" => host.ResolveSystemName(id),
            _ => host.ResolvePublisherName(id)
        });
        return displayNames[(kind, id)] = name == id && (id.Contains('/') || id.Contains('_') || host is not NewGameWorkflow) ? "—" : name;
    }

    private static string Share(double fraction) => fraction.ToString(fraction < .01 ? "P2" : "P1", U01Numbers.Culture);

    private bool optionsOpen, targetsOpen;
    private void OpenTargets()
    {
        if (!targetsOpen) { targetsOpen = true; Render(); }
        systemList.RevealBlocked?.Invoke();
        fields["systems"].GrabFocus();
    }

    private void Market()
    {
        var first = WorkspaceUi.ActionButton(Words.LanguageFirst + "  →", Advance);
        first.Name = "LanguageFirst"; first.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        form.AddChild(first);
        TargetDirectory();
    }

    private void Technology()
    {
        var workflow = host as NewGameWorkflow;
        var header = new BoxContainer(); form.AddChild(header);
        var edit = WorkspaceUi.ActionButton((targetsOpen ? "▾ " : "▸ ") + Words.Edit + $" · {draft.SystemIds.Count}", () =>
        { targetsOpen = !targetsOpen; Render("editTargets"); });
        edit.Name = "EditSystemIsa"; edit.ClipText = true; edit.TooltipText = edit.Text;
        edit.SizeFlagsHorizontal = SizeFlags.ExpandFill; fields["editTargets"] = edit; header.AddChild(edit);
        var route = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        header.AddChild(route);
        var engine = Picker(route, T("engine"), "engine", engines, draft.EngineId, id =>
        { draft.EngineId = id; RefreshTechnology("engine"); }, true);
        engine.Name = "WizardEngine";
        engine.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        engine.SizeFlagsVertical = SizeFlags.ShrinkCenter;
        void FitHeader() => header.Vertical = header.Size.X < 480 + route.GetChild<Control>(0).GetCombinedMinimumSize().X;
        header.Resized += FitHeader; FitHeader();
        string hintText = draft.EngineId == null ? T("noEngineHint") : Loc.Tr("tut.tooltip.engine");
        engine.TooltipText = EngineLabel() + "\n" + engine.TooltipText + hintText;
        var brief = WorkspaceUi.Text(hintText, 13, WorkspaceUi.Muted);
        brief.AutowrapMode = TextServer.AutowrapMode.Off; brief.ClipText = true;
        brief.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        brief.MouseFilter = MouseFilterEnum.Pass; brief.TooltipText = hintText; form.AddChild(brief);
        if (targetsOpen) TargetDirectory();
        ShowLanguagePage();
        workflow?.U01Engine(form, draft);
        var options = Fold($"ISA   ·   {Loc.Tr("r2.u01.middleware")}  {draft.MiddlewareIds.Count}   ·   {L("技术授权", "Technology mandate")}",
            optionsOpen, on => optionsOpen = on, out var more);
        more.ClipText = true; more.TooltipText = more.Text; fields["middleware"] = more;
        if (isaAvailable)
        {
            var isaOptimized = new CheckBox { Name = "WizardIsaOptimized", ButtonPressed = draft.RequireIsaExtensions,
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                Text = Loc.UiText("主机型使用 ISA 扩展优化", "Optimize the primary model with ISA extensions") };
            global::Theme.StyleToggle(isaOptimized);
            options.AddChild(isaOptimized);
            options.AddChild(WorkspaceUi.Text(Loc.UiText("默认使用兼容构建。启用优化后，缺少所需指令扩展的旧设备无法运行此构建。",
                "Compatible by default. Older devices without the required extensions cannot run the optimized build."), 13, WorkspaceUi.Muted));
            fields["isaExtensions"] = isaOptimized;
            isaOptimized.Toggled += on => { draft.RequireIsaExtensions = on; Changed(); };
        }
        workflow?.U01Middleware(options, draft, () => RefreshTechnology(null));
        AddDirectorEntry(options);
    }

    private void TargetDirectory()
    {
        var workflow = host as NewGameWorkflow;
        var reach = workflow?.U01Reach(draft);
        var targets = new Dictionary<string, NewGameTargetArchitectures>(StringComparer.Ordinal);
        var text = WizardIsaText.Current;
        var game = (host as NewGameWorkflow)?.Game;
        var market = (host as NewGameWorkflow)?.PreviewAudienceMarket();
        // Keep the directory separate from the selected-only quote and adaptation state.
        var directory = (host as NewGameWorkflow)?.PreviewSystemDirectory(draft) ?? systems.Select(DirectoryEntry).ToArray();
        var byId = directory.ToDictionary(s => s.Id, StringComparer.Ordinal);
        string Join(IEnumerable<string> names) => string.Join("\n", names.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct());
        TechChoiceRow[] Resolve(TechChoiceRow[] rows)
        {
            if (workflow == null) return rows;
            var pending = rows.Where(r => !r.Selected && byId[r.Id].Status == AdaptationStatus.UnknownSystem);
            foreach (var row in workflow.PreviewSystemDetails(draft, pending.Select(r => r.Id)))
            {
                var id = row.Target.SystemId;
                byId[id] = byId[id] with { AssignedLanguageId = row.AssignedLanguageId, LockedReason = row.LockedReason,
                    Status = row.Adaptation.Status, ReasonKeys = row.Adaptation.ReasonKeys };
            }
            return rows.Select(r => Choice(byId[r.Id])).ToArray();
        }
        TechChoiceRow Choice(WizardSystemDirectoryEntry system)
        {
            bool locked = !system.CanSelect || !string.IsNullOrEmpty(system.LockedReason);
            return new(system.Id, system.Label, system.Units, !locked, system.Selected,
                Family: FamilyName(system.Label), NoRewrite: system.Status == AdaptationStatus.LowMigration);
        }
        TechChoiceRow Describe(TechChoiceRow item)
        {
            var system = byId[item.Id];
            bool selected = item.Selected, locked = !item.Compatible;
            string label = locked ? Iso(system.Label) + " · " + Words.Uncovered :
                system.Status == AdaptationStatus.Rewrite ? T("rewriteOS", Iso(system.Label)) : Iso(system.Label);
            if (!locked && !string.IsNullOrEmpty(system.AssignedLanguageId)) label += " → " + Iso(LanguageName(system.AssignedLanguageId));
            string assigned = system.AssignedLanguageId;
            string badge = locked ? Words.Uncovered : string.IsNullOrEmpty(assigned) ? "—" :
                (assigned == draft.LanguageId ? L("首选：", "Primary: ") : L("预备：", "Reserves: ")) + LanguageName(assigned);
            return item with { Label = label, Detail = locked ? Reason(system) : "", Badge = badge };
        }
        TechChoiceRow Metadata(TechChoiceRow item)
        {
            string id = item.Id;
            var devices = market?.SystemDevices(id).Where(d => d.ActiveUnits > 0).ToArray();
            if (devices == null || devices.Length == 0) return item;
            return item with { Region = Join(devices.Select(d => GameManager.U01RegionName(d.RegionId))),
                Vendor = Join(devices.Select(d => DisplayName("vendor", d.ManufacturerId)).Where(v => v != "—")), Category = Join(devices.Select(d => FormName(d.Form))) };
        }
        bool Licensed(TechChoiceRow item)
        {
            var target = game?.WizardSdkTargets(new[] { item.Id }).FirstOrDefault();
            return target != null && game.HasPlatformSdk(GameManager.PlayerTechCompany, target);
        }
        double total = market?.Devices.Sum(d => d.ActiveUnits) ?? 0;
        var technology = game == null ? null : new WizardTechnology(game);
        void Toggle(string id, bool on)
        {
            if (on) { draft.SystemIds.Add(id); workflow?.EnsureDefaultTargetIsas(draft, id); }
            else { draft.SystemIds.Remove(id); draft.RewriteIds.Remove(id); }
            RefreshTechnology(null);
        }
        void Draw(VBoxContainer row, TechChoiceRow item)
        {
            string id = item.Id;
            var system = byId[id];
            void Line(string value, Color? tint = null) => row.AddChild(WorkspaceUi.Text(value, 13, tint ?? WorkspaceUi.Ink));
            if (!targets.TryGetValue(id, out var target)) targets[id] = target = host.ReadTargetArchitectures(draft, id);
            var title = DisplayName("OS", id, target?.SystemName ?? system.Label);
            row.AddChild(WorkspaceUi.Text(title, 18, WorkspaceUi.Ink));
            if (!item.Compatible) Line(PublicText(item.Detail), WorkspaceUi.Warn);
            else if (target != null) Line(PublicText(target.LanguageName) + " · " + PublicText(target.RouteName), WorkspaceUi.Accent);
            else Line(PublicText(item.Label), WorkspaceUi.Accent);
            if (target?.IsBareMetal == true) Line(text.Bare, WorkspaceUi.Accent);
            var select = new CheckBox { Text = L("已选", "Selected"), ButtonPressed = item.Selected,
                AutowrapMode = TextServer.AutowrapMode.WordSmart };
            global::Theme.StyleToggle(select); row.AddChild(select);
            select.Toggled += on => Toggle(id, on);
            string devicesLabel = Loc.Tr("world_dir.unit.active_devices");
            Line($"{devicesLabel}  {item.Units:N0}", WorkspaceUi.Accent);
            if (total > 0) Line($"{Loc.Tr("dm.ui.global")} · {Loc.Tr("ui.market_share")}  {Share(item.Units / total)}" +
                $"  ({item.Units:N0} / {total:N0})");
            if (target?.Architectures.Count > 0)
            {
                // Architecture rows use audience weights for the target major, not the global installed base.
                double audience = target.Architectures.Sum(arch => arch.ActiveUnits);
                string scope = title + (target.Major > 0 ? $" v{target.Major}" : "");
                Line($"CPU / ISA · {scope} · {Words.WeightedAudience}  {audience:N0}", WorkspaceUi.Accent);
                var warning = WorkspaceUi.Text("", 13, WorkspaceUi.Warn); warning.Hide();
                foreach (var arch in target.Architectures)
                {
                    string name = DisplayName("ISA", arch.IsaId, arch.IsaName);
                    string fraction = audience > 0 ? Share(arch.OsShare) : "—";
                    string label = $"{Iso(name)} · {scope} · {Loc.Tr("r2.u04.share")} {fraction}\n" +
                        $"{Words.WeightedAudience}  {arch.ActiveUnits:N0} / {audience:N0}";
                    string reason = arch.CanSelect ? "" : PublicText(arch.DisabledReason ?? text.NoNativeBuild);
                    var check = new CheckBox { Text = label, AccessibilityName = label, TooltipText = reason,
                        ButtonPressed = item.Selected && arch.Selected, Disabled = !item.Selected || !arch.CanSelect && !arch.Selected,
                        AutowrapMode = TextServer.AutowrapMode.WordSmart };
                    check.SetMeta("isa_id", arch.IsaId); global::Theme.StyleToggle(check); row.AddChild(check);
                    if (reason.Length > 0) Line(reason, WorkspaceUi.Warn);
                    check.Toggled += on =>
                    {
                        var error = host.SetTargetIsaSelected(draft, id, arch.IsaId, on);
                        if (error != null)
                        {
                            check.SetPressedNoSignal(!on); warning.Text = PublicText(error.Message); warning.Show(); return;
                        }
                        RefreshTechnology(null);
                    };
                }
                row.AddChild(warning);
                if (item.Selected && statuses.TryGetValue(id, out var adaptation))
                    foreach (string line in WorkNotes([adaptation], detailCard: true)) Line(line);
            }
            if (game != null)
            {
                var devices = market?.SystemDevices(id).Where(d => d.ActiveUnits > 0).ToArray() ?? [];
                string categories = Join(devices.Select(d => d.Form).Distinct().Select(FormName));
                var annual = game.FindAnnualPlatform(id);
                string owner = target?.PublisherId ?? annual?.CompanyId ?? game.TechAvailability.GetSystemPublisher(id);
                string publisher = DisplayName("vendor", owner, target?.PublisherName);
                if (publisher != "—") Line((target?.IsBareMetal == true ? "" : "OS · ") + LanguageOverviewText.Current.Publisher + " · " + publisher);
                // Resolve only the displayed OEMs. Search and batch filters keep the complete metadata.
                var makers = devices.Select(d => d.ManufacturerId).Where(v => !string.IsNullOrWhiteSpace(v)).Distinct().ToArray();
                var shown = makers.Take(3).Select(v => DisplayName("vendor", v)).Where(v => v != "—").ToArray();
                if (shown.Length > 0) Line("OEM · " + string.Join(" / ", shown) +
                    (makers.Length > shown.Length ? $"  +{makers.Length - shown.Length:N0}" : ""));
                var major = target?.Major ?? game.GameSystemMajors([id]).GetValueOrDefault(id);
                int? year = annual?.ReleasedOn.Year ?? (game.TechAvailability.GetSystemReleaseMonth(id) is int release ? game.CalendarYearAt(release)
                    : TechHistoryCatalog.Current.FindSystem(id)?.FirstYear);
                string kind = categories.Length > 0 ? categories.Replace("\n", " / ") :
                    annual?.Platform.Name() ?? (TechHistoryCatalog.Current.FindSystem(id) != null ? technology.PlatformFor(id).Name() : "—");
                Line(kind + (target?.IsBareMetal != true && major > 0 ? $" · v{major}" : "") + (year.HasValue ? $" · {year}" : ""));
                if (Licensed(item)) Line(Loc.Tr("tech.sdk") + " · " + L("已授权", "Licensed"), WorkspaceUi.Accent);
                workflow.U01Sdk(row, id, () => RefreshTechnology(null));
            }
            if (item.Compatible && item.Selected && (statuses.TryGetValue(id, out var status) && status.CanRewriteIndependently || draft.RewriteIds.Contains(id)))
            {
                var rewrite = new CheckBox { Text = Loc.Tr(ProjectAdaptationRules.IndependentRewriteOptionKey),
                    ButtonPressed = draft.RewriteIds.Contains(id), AutowrapMode = TextServer.AutowrapMode.WordSmart };
                global::Theme.StyleToggle(rewrite);
                row.AddChild(rewrite);
                rewrite.Toggled += on => { if (on) draft.RewriteIds.Add(id); else draft.RewriteIds.Remove(id); Changed(); };
            }
            AddSystemLanguages(row, id);
            reach?.Invoke(row, id, target);
        }
        fields["systems"] = fields["systemSearch"] = systemList.AddSystems(form, directory.Select(Choice), Toggle, ids =>
        {
            draft.SystemIds = ids.ToList(); draft.RewriteIds.IntersectWith(ids);
            using var scope = workflow?.BeginPreview();
            // Snapshot defaults in one pass, even when selecting the entire directory.
            if (workflow != null)
                foreach (var (id, isas) in workflow.GetTargetIsas(draft))
                    if (isas.Length > 0 && !draft.TargetIsasBySystem.ContainsKey(id))
                        draft.TargetIsasBySystem[id] = isas.ToHashSet(StringComparer.Ordinal);
            RefreshTechnology(null);
        }, Describe, Metadata, Licensed, () => workflow?.BeginPreview(), Draw, () => scroll.Size.Y - 94, Resolve, total);
    }

    private string LanguageName(string id) => LanguageOverviewUi.SafeName(languages.FirstOrDefault(o => o.Id == id)?.Label);

    private static string FormName(MarketDeviceForm form) => form switch
    {
        MarketDeviceForm.Computer => Loc.UiText("电脑", "Computer"),
        MarketDeviceForm.Console => Loc.UiText("主机", "Console"),
        MarketDeviceForm.Handheld => Loc.UiText("掌机", "Handheld"),
        MarketDeviceForm.Mobile => Loc.UiText("移动设备", "Mobile"),
        MarketDeviceForm.Arcade => Loc.UiText("街机", "Arcade"),
        MarketDeviceForm.Peripheral => Loc.UiText("外设", "Peripheral"),
        MarketDeviceForm.BaseStation => Loc.UiText("基站", "Base station"),
        _ => form.ToString()
    };

    private readonly Dictionary<string, string> familyNames = new(StringComparer.Ordinal);
    private string FamilyName(string label)
    {
        if (!familyNames.TryGetValue(label, out var family))
            familyNames[label] = family = System.Text.RegularExpressions.Regex.Replace(label, @"\s+[vV]?\d+(?:\.\d+)*$", "");
        return family;
    }

    private void RefreshTechnology(string focus)
    {
        submitError = null;
        using var scope = (host as NewGameWorkflow)?.BeginPreview();
        ReadEstimate(includeIsa: true);
        bool removed = estimate != null && draft.RewriteIds.RemoveWhere(id =>
            !statuses.TryGetValue(id, out var s) || !s.CanRewriteIndependently) > 0;
        Render(focus, reuseEstimate: !removed);
    }

    private void TeamPicker()
    {
        string label = T("team");
        form.AddChild(WorkspaceUi.HintText(label, Loc.Tr("manual.teams.purpose")));
        var picker = new OptionButton { FitToLongestItem = false, ClipText = true, AccessibilityName = label };
        GameManager.StyleBusinessPicker(picker);
        form.AddChild(picker);
        fields["team"] = picker;
        var popup = picker.GetPopup();
        IReadOnlyList<NewGameOption> rows = Array.Empty<NewGameOption>();

        void Refresh(bool initial = false, bool force = false)
        {
            if (page != 4 || finished || (busy && !initial) || !fields.TryGetValue("team", out var active) || active != picker ||
                !GodotObject.IsInstanceValid(picker) || picker.IsQueuedForDeletion()) return;
            var live = host.Teams(draft);
            if (!initial && !force && rows.SequenceEqual(live)) return;
            if (popup.Visible && !rows.Select(row => row.Id).SequenceEqual(live.Select(row => row.Id)))
            {
                // Never move a row under the pointer. Reconcile additions and removals after close.
                var byId = live.ToDictionary(row => row.Id);
                live = rows.Select(row => byId.TryGetValue(row.Id, out var found) ? found :
                    row with { Reason = T("replace", label) }).ToArray();
                if (!force && rows.SequenceEqual(live)) return;
            }
            rows = live;
            if (picker.ItemCount != rows.Count)
            {
                picker.Clear();
                foreach (var row in rows) picker.AddItem(row.Label);
            }
            int selected = -1;
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                bool locked = !string.IsNullOrEmpty(row.Reason);
                picker.SetItemText(i, locked ? T("locked", Iso(row.Label), row.Reason) : Iso(row.Label));
                picker.SetItemDisabled(i, locked);
                picker.SetItemTooltip(i, row.Reason ?? row.Label);
                if (row.Id == draft.TeamId) selected = i;
            }
            picker.Select(selected);
            var current = selected < 0 ? null : rows[selected];
            picker.Text = current != null && string.IsNullOrEmpty(current.Reason) ? Iso(current.Label) :
                T("replace", Iso(current?.Label ?? label));
            picker.TooltipText = current?.Reason ?? picker.Text;
            if (planBrief != null && host is NewGameWorkflow owner) planBrief.Text = owner.Leadership.Brief(owner.SuggestedTeam(draft));
            if (!initial) Changed();
        }

        Refresh(initial: true);
        picker.ItemSelected += index =>
        {
            if (index < 0 || index >= rows.Count) return;
            string id = rows[(int)index].Id;
            if (host.Teams(draft).Any(row => row.Id == id && string.IsNullOrEmpty(row.Reason)))
            {
                if (draft.TeamId != id) notice = null;
                draft.TeamId = id;
            }
            Refresh(force: true);
        };
        popup.AboutToPopup += () => Refresh();
        popup.PopupHide += () => Callable.From(() => Refresh()).CallDeferred();
        var timer = new Godot.Timer { WaitTime = .25, Autostart = true };
        picker.AddChild(timer);
        timer.Timeout += () => { if (picker.IsVisibleInTree()) Refresh(); };
    }

    private void Production()
    {
        AddDirectorEntry(form);
        if (host is NewGameWorkflow workflow)
        {
            if (Delegating)
            {
                var card = WorkspaceUi.Card(form, WorkspaceUi.Soft);
                WorkspaceUi.Heading(card, Loc.UiText("团队执行方案", "Team proposal"), draft.Name + " · " + Loc.Tr($"design.philosophy.{draft.Philosophy.ToString().ToLowerInvariant()}.name"));
                card.AddChild(planBrief = WorkspaceUi.Text("", 13));
                card.AddChild(WorkspaceUi.ActionButton(Loc.Tr("career.leads"), () => workflow.EditLeads(draft, planBrief)));
                card.AddChild(WorkspaceUi.Text(string.Join(" · ", systems.Where(s => draft.SystemIds.Contains(s.Target.SystemId)).Select(s => s.Label)), 13, WorkspaceUi.Muted));
                card.AddChild(WorkspaceUi.ActionButton(Loc.UiText("调整技术方案", "Review technology"), () => { page = 3; ChangePage(); }));
                workflow.Leadership.AddMode(card, () => { page = 1; ChangePage(); });
            }
            workflow.AddProducerChoice(form);
            form.AddChild(producerCash = WorkspaceUi.Text(""));
        }
        TeamPicker();
        var months = new SpinBox { MinValue = 1, MaxValue = Math.Max(60, draft.BaseMonths), Value = draft.BaseMonths, Step = 1,
            AccessibilityName = Loc.Tr("development.scale.base_months"), UpdateOnTextChanged = true };
        GameManager.StyleBusinessNumber(months);
        form.AddChild(WorkspaceUi.Text(months.AccessibilityName));
        form.AddChild(months);
        fields["months"] = months.GetLineEdit();
        months.ValueChanged += value => { draft.BaseMonths = (int)value; QueueSlider(); };
        var scaleText = WorkspaceUi.HintText(Loc.TrF("devpop.scale_only", Math.Round(draft.Scale * 100)), Loc.Tr("tut.tooltip.scale"));
        form.AddChild(scaleText);
        var scale = new HSlider { MinValue = 0, MaxValue = 100, Step = 1, Value = Math.Round(draft.Scale * 100),
            AccessibilityName = Loc.Tr("development.scale.label") };
        form.AddChild(scale);
        fields["scale"] = scale;
        scale.ValueChanged += value => { draft.Scale = (float)value / 100; scaleText.Text = Loc.TrF("devpop.scale_only", value); QueueSlider(); };
        form.AddChild(WorkspaceUi.HintText(Loc.Tr("devpop.mkt_budget"), Loc.Tr("manual.first_game.purpose")));
        var budget = new LineEdit { Text = budgetText, AccessibilityName = Loc.Tr("devpop.mkt_budget") };
        form.AddChild(budget);
        fields["budget"] = budget;
        budget.TextChanged += value =>
        {
            budgetText = value;
            budgetValid = long.TryParse(value, NumberStyles.Integer | NumberStyles.AllowThousands, U01Numbers.Culture, out var amount) && amount >= 0;
            if (budgetValid) draft.MarketingBudget = amount;
            QueueInput();
        };
        var costs = Fold(T("feeDetails"), costsOpen, value => costsOpen = value, out _);
        costs.AddChild(feeValues = WorkspaceUi.Text(""));
        var resources = Fold(T("allocation"), resourceOpen, value => resourceOpen = value, out var toggle);
        fields["resources"] = toggle;
        draft.Resources.AddControls(resources, QueueSlider);
    }
}
