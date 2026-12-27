using Godot;
using System;
using System.Linq;

internal sealed record LanguageOverviewUi(NewGameOption Option, LanguageEcosystemSnapshot Eco, decimal? Runtime,
    int? Year, string Kind, string Publisher, LanguageResearchQuality Quality)
{
    private static string L(string zh, string en) => Loc.UiText(zh, en);
    private static string Orientation(string kind) => kind?.ToLowerInvariant() switch
    {
        "system" or "systems" => L("系统级", "Systems"), "business" => L("商业", "Business"),
        "teaching" => L("教学", "Teaching"), "scripting" => L("脚本", "Scripting"),
        "objectoriented" or "object_oriented" => L("面向对象", "Object-oriented"),
        "functional" => L("函数式", "Functional"), "memorysafe" or "memory_safe" => L("内存安全", "Memory safe"),
        _ => "—"
    };

    internal static string SafeName(string label) => string.IsNullOrWhiteSpace(label) ||
        label.Contains("CUSTOM_LANG_", StringComparison.OrdinalIgnoreCase) ? "—" : label;

    internal static string Name(GameManager game, string id, string fallback = null) =>
        TechHistoryCatalog.Current.FindLanguage(id) is { } history ? Loc.Tr(history.NameKey) :
        SafeName(game?.GetLanguageDesign(id)?.Plan?.Name ?? fallback);

    internal static string PublisherName(GameManager game, string id) => id == "ASM" ? "—" :
        game.GetLanguagePublisherName(id) ?? (game.TechAvailability.GetLanguagePublisher(id) == null
            ? LanguageOverviewText.Current.Public : "—");

    internal static LanguageOverviewUi Read(GameManager game, NewGameOption option)
    {
        string id = option.Id;
        option = option with { Label = Name(game, id, option.Label) };
        if (id == "ASM")
        {
            int count = game?.OpeningAssemblyArchitectureCount ?? 0;
            string prefix = count > 0 ? LanguageOverviewText.Current.Start + " · " : "";
            if (count == 0 && game != null)
            {
                var technology = new WizardTechnology(game);
                count = technology.GameTargetIds().SelectMany(target => technology.InstructionSetsFor(target))
                    .Where(isa => !string.IsNullOrWhiteSpace(isa)).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            }
            return new(option, null, null, null, prefix + "ISA × " + (game == null ? "—" : count.ToString("N0")), null, null);
        }
        var project = game?.GetLanguageDesign(id);
        var plan = project?.Plan;
        var catalog = TechHistoryCatalog.Current.FindLanguage(id);
        string kind = Orientation(plan?.Primary.ToString() ?? catalog?.Orientation);
        if (plan?.Secondary is { } secondary) kind += " / " + Orientation(secondary.ToString());
        if (plan != null) kind += " · " + (plan.Tier switch {
            LanguageResearchTier.Lightweight => Loc.Tr("r2.u05.light"),
            LanguageResearchTier.Complete => L("完整", "Complete"), _ => Loc.Tr("automation.standard") });
        return new(option, game?.TechAvailability.IsLanguageAvailable(id) == true ? game.GetLanguageEcosystem(id) : null,
            game?.LanguageRuntimeBenchmark(id), project is { CompletedYear: > 0 } ? project.CompletedYear : catalog?.HistoricalYear ?? catalog?.FirstYear,
            kind, game == null ? "—" : PublisherName(game, id), plan?.Quality);
    }

    internal static Label Summary(GameManager game)
    {
        var label = WorkspaceUi.Text("", 13, WorkspaceUi.Muted);
        label.Visible = false;
        if (game?.OpeningLanguageStats is not { } stats) return label;
        var text = LanguageOverviewText.Current;
        int active = stats.TotalCreated - stats.RetiredCount - stats.ExperimentalCount;
        string distribution = string.Join(" · ", stats.ByOrientationCreated.OrderByDescending(x => x.Value).ThenBy(x => x.Key)
            .Select(x => $"{Orientation(x.Key.ToString())} {x.Value:N0}"));
        label.Text = $"{text.Start}   {text.Created} {stats.TotalCreated:N0} · {text.Retired} {stats.RetiredCount:N0} · " +
            $"{text.Experimental} {stats.ExperimentalCount:N0} · {text.Active} {active:N0}" +
            (distribution.Length == 0 ? "" : "\n" + distribution);
        label.TooltipText = label.Text;
        label.MouseFilter = Control.MouseFilterEnum.Pass;
        label.Visible = true;
        return label;
    }

    internal string Brief => Option.Id == "ASM" ? Kind :
        $"{Kind} · {Year?.ToString() ?? "—"} · {LanguageOverviewText.Current.Runtime} {Runtime?.ToString("N1") ?? "—"}";

    internal void Draw(Container body)
    {
        var text = LanguageOverviewText.Current;
        void Line(string value, bool title = false) => body.AddChild(WorkspaceUi.Text(value, 14, title ? WorkspaceUi.Accent : WorkspaceUi.Ink));
        Line(Brief, true);
        if (Option.Id == "ASM") { Line(text.Assembly); return; }
        Line($"{text.Publisher} · {Publisher}");
        string tools = Loc.Tr("workui.dev.tools");
        if (Eco is { } s)
        {
            string license = Loc.Tr(s.License switch { FixF11License.Open => "r2.u05.open",
                FixF11License.Proprietary => "r2.u05.private", _ => "r2.u05.paid" });
            Line($"v{s.Major}.{s.Minor} · {license} · {L("采用企业", "Adopters")} {s.AdoptingCompanies:N0}");
        }
        if (Quality is { } q)
        {
            Line($"{text.Design} / 100", true);
            Line($"{Loc.Tr("world_dir.fact.performance")} {q.Performance:N1} · {Loc.Tr("world_dir.fact.ease_of_use")} {q.EaseOfUse:N1}\n" +
                $"{Loc.Tr("server.reliability")} {q.Reliability:N1} · {tools} {q.Tooling:N1}");
        }
        if (Eco is { } e)
        {
            Line($"{text.Ecosystem} / 100", true);
            Line($"{text.Compiler} {e.Compiler} · {text.StandardLibrary} {e.StandardLibrary}\n" +
                $"{text.Libraries} {e.ThirdPartyLibraries} · {tools} {e.DeveloperTools}\n" +
                $"{text.Docs} {e.Documentation} · {text.Community} {e.Community}");
        }
    }
}
