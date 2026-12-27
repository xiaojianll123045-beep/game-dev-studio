using System;
using System.Linq;
using System.Collections.Generic;
using Godot;

public partial class GameManager
{
    private void U05LanguageDesk(Container card, Action<Action> act)
    {
        var langs = U05Languages().Where(l => TechAvailability.GetLanguagePublisher(l.Id) == ProductResearchCompany || TechAvailability.IsLanguageDeployedBy(ProductResearchCompany, l.Id)).ToArray();
        if (langs.Length == 0)
            return;
        var panel = WorkspaceUi.Card(card);
        panel.AddChild(WorkspaceUi.Text(Loc.Tr("rival.research.language")));
        panel.AddChild(LanguageOverviewUi.Summary(this));
        var language = U05Picker(panel, langs.Select(l => l.Name), Loc.Tr("newgame.ui.language"));
        var body = new VBoxContainer();
        panel.AddChild(body);
        void Draw()
        {
            WorkspaceUi.Clear(body);
            if (language.Selected < 0 || language.Selected >= langs.Length) return;
            var id = langs[language.Selected].Id;
            var overview = LanguageOverviewUi.Read(this, new(id, langs[language.Selected].Name));
            overview.Draw(body);
            if (id == "ASM" || overview.Eco == null) return;
            var own = TechAvailability.GetLanguagePublisher(id) == ProductResearchCompany;
            var business = F11Commerce.Business(id);
            LanguageProductControls(body, id, own, act, overview.Eco);
            var latest = F11Latest(id);
            var vote = F11StandardVote(id, latest.Major);
            body.AddChild(WorkspaceUi.Text($"{langs[language.Selected].Name} {latest.Major}.{latest.Minor} · {U05Text("standard")} {vote.Yes}/{vote.Members}"));
            if (own)
            {
                int staff = SoftwareLeadRoster().Count(worker => !worker.IsFounder);
                int occupied = F11Commerce.Support.Count(contract => contract.UntilMonth > GameMonth && TechAvailability.GetLanguagePublisher(contract.Language) == ProductResearchCompany);
                string policy = U05Text(new[] { "paid", "open", "private" }[(int)F11LanguageLicense(id, ProductResearchCompany)]);
                body.AddChild(WorkspaceUi.Text($"{policy} · {U05Text("list")} {(business.Services ? "✓" : "—")} · {occupied}/{staff}"));
                var year = CalendarYearAt(GameMonth);
                var tools = new[] { LanguageToolComponent.StandardLibrary, LanguageToolComponent.Optimizer, LanguageToolComponent.Debugger };
                body.AddChild(WorkspaceUi.Text(string.Join(" · ", tools.Select(tool =>
                    $"{LanguageToolName(tool)} {LanguageResearch.Supplement.ToolLevel(id, tool, year)}/2"))));
            }
            foreach (var cert in F11Commerce.Certifications.Where(c => c.Language == id))
                body.AddChild(WorkspaceUi.Text($"{U05Text("certify")} · {cert.Company} · v{cert.Major}"));
            foreach (var binding in F11Commerce.Bindings.Where(b => b.Language == id && b.Company == ProductResearchCompany))
                body.AddChild(WorkspaceUi.Text($"{binding.EngineVersion} → {LanguageToolSystemName(binding.Target)} · v{binding.Major} · {U05Date(binding.CompletedMonth)}"));
            foreach (var s in F11Commerce.Support.Where(s => s.Language == id && (own || s.Company == ProductResearchCompany) && s.UntilMonth > GameMonth))
                body.AddChild(WorkspaceUi.Text($"{s.Company} · v{s.Major} → {U05Date(s.UntilMonth)}"));
            foreach (var p in F11Commerce.Promotions.Where(p => p.Language == id && p.Month + FixF11Balance.Current.PromotionMonths[(int)p.Kind] > GameMonth))
                body.AddChild(WorkspaceUi.Text($"{U05Text(new[] { "docs", "conference", "education" }[(int)p.Kind])} → {U05Date(p.Month + FixF11Balance.Current.PromotionMonths[(int)p.Kind])}"));
            var actions = new List<(string Label, Func<FixF11Quote> Preview, Func<bool> Apply)>();
            if (own)
            {
                body.AddChild(WorkspaceUi.Text(Loc.UiText("版本更新 · 兼容更新保留主版本，破坏性更新需迁移，长期支持延长上一主版本的维护期。", "Updates · Compatible releases keep the major version. Breaking releases require migration. LTS extends the previous major.")));
                foreach (var version in GetLanguageEcosystem(id).Versions.Reverse())
                    body.AddChild(WorkspaceUi.Text($"v{version.Major}.{version.Minor} · " + (version.SupportUntil is int until ? Loc.UiText("支持至 ", "Supported until ") + U05Date(until) : Loc.UiText("当前版本", "Current release"))));
                foreach (var k in Enum.GetValues<FixF11VersionChange>())
                {
                    var update = PreviewPlayerLanguageVersion(id, k);
                    string label = U05Text(new[] { "compatible", "breaking", "lts" }[(int)k]);
                    if (update.Allowed) label += k == FixF11VersionChange.LongTermSupport ? $" · v{update.Major}.x" : $" → v{update.Major}.{update.Minor}";
                    actions.Add((label, () => PreviewPlayerLanguageVersion(id, k), () => TryPublishPlayerLanguageVersion(id, k)));
                }
                foreach (var k in Enum.GetValues<FixF11License>())
                    actions.Add((U05Text(new[] { "paid", "open", "private" }[(int)k]), () => PreviewPlayerLanguageLicense(id, k), () => TrySetPlayerLanguageLicense(id, k)));
                actions.Add((U05Text("list"), () => PreviewPlayerLanguageServiceListing(id), () => TryListPlayerLanguageSupport(id)));
                foreach (var k in Enum.GetValues<FixF11Promotion>())
                    actions.Add((U05Text(new[] { "docs", "conference", "education" }[(int)k]), () => PreviewPlayerLanguagePromotion(id, k), () => TryPromotePlayerLanguage(id, k)));
                actions.Add((U05Text("standard"), () => PreviewPlayerLanguageStandard(id), () => TryStartPlayerLanguageStandard(id)));
            }

            actions.Add((U05Text("certify"), () => PreviewPlayerLanguageCertification(id), () => TryCertifyPlayerLanguage(id)));
            actions.Add((U05Text("buy"), () => PreviewPlayerLanguageSupport(id), () => TryBuyPlayerLanguageSupport(id)));
            actions.Add((U05Text("migrate"), () => PreviewPlayerLanguageMigration(id), () => TryMigratePlayerLanguage(id)));
            var software = _software.Library.Select(r => r.Plan).Append(_software.Current)
                .Where(p => p?.ProductLine is { } line && line.Targets.Any(t => SoftwareProductLine.DevelopmentLanguage(line, t) == id))
                .Select(p => (p.DesktopId, p.Name, Major: p.ProductLine.Targets.Where(t => SoftwareProductLine.DevelopmentLanguage(p.ProductLine, t) == id)
                    .Min(t => SoftwareProductLine.DevelopmentLanguageMajor(p.ProductLine, t))));
            var games = _devMgr.Projects.Concat(_devMgr.CompletedProjects)
                .Where(p => p.WizardPlan is { } plan && plan.SystemIds.Any(s => plan.LanguageForSystem(s) == id))
                .Select(p => (p.DesktopId, p.Name, Major: p.WizardPlan.LanguageMajorForSystem(p.WizardPlan.SystemIds.First(s => p.WizardPlan.LanguageForSystem(s) == id))));
            foreach (var p in software.Concat(games).DistinctBy(p => p.DesktopId))
                actions.Add(($"{U05Text("migrate")} · {p.Name} v{p.Major}", () => PreviewPlayerProductLanguageMigration(p.DesktopId, id), () => TryMigratePlayerProductLanguage(p.DesktopId, id)));
            language.Name = "U05Language";
            var select = U05Picker(body, actions.Select(a => a.Label).Append(U05Text("binding")), langs[language.Selected].Name);
            select.Name = "U05Operation";
            var form = new VBoxContainer();
            body.AddChild(form);
            void Operation()
            {
                WorkspaceUi.Clear(form);
                if (select.Selected < actions.Count)
                {
                    var action = actions[select.Selected];
                    U05Action(form, act, () => U05LanguageQuote(action.Preview()), action.Apply);
                    return;
                }

                var engines = TechHistoryCatalog.Current.EngineVersions
                    .Where(e => e.Id != "asm_direct" && TechAvailability.IsOpeningEngineVersionAvailable(e.Id))
                    .Select(e => (e.Id, Label: Loc.Tr(e.NameKey)))
                    .Concat(ExternalEngineOffers().Where(e => e.Technical != null).Select(e => (Id: e.Version, Label: e.Seller)))
                    .Concat(Engines.Where(e => e.TechnicalRelease != null).Select(e => (Id: e.TechHistoryVersionId, Label: $"{e.Name} {e.VersionTag}")))
                    .Concat(Engines.SelectMany(e => e.PriorVersions.Where(v => v.Technical != null).Select(v => (Id: v.VersionId, Label: $"{e.Name} {v.VersionTag}"))))
                    .Where(e => !string.IsNullOrEmpty(e.Id))
                    .DistinctBy(e => e.Id).ToArray();
                var systems = TechHistoryCatalog.Current.Systems.Where(s => TechAvailability.IsSystemDeployedBy(ProductResearchCompany, s.Id)).Select(s => (s.Id, Name: Loc.Tr(s.NameKey))).Concat(OsProjects.Products.Where(p => TechAvailability.IsSystemDeployedBy(ProductResearchCompany, p.Id)).Select(p => (p.Id, p.Name))).DistinctBy(p => p.Id).ToArray();
                var engine = U05Picker(form, engines.Select(e => e.Label), U05Text("binding"));
                var market = TechMarket.Capture(this);
                systems = systems.OrderByDescending(s => market.SystemUnits(s.Id)).ToArray();
                var target = U05Picker(form, systems.Select(s => $"{s.Name} · {market.SystemUnits(s.Id):N0}"), U05Text("binding"));
                string Engine() => engine.Selected < 0 ? null : engines[engine.Selected].Id;
                string Target() => target.Selected < 0 ? null : systems[target.Selected].Id;
                U05Action(form, act, () => U05LanguageQuote(PreviewPlayerLanguageBinding(id, Engine(), Target())), () => TryStartPlayerLanguageBinding(id, Engine(), Target()), engine, target);
            }

            select.ItemSelected += _ => Operation();
            Operation();
        }

        language.ItemSelected += _ => Draw();
        Draw();
    }

    private void LanguageProductControls(Container body, string id, bool own, Action<Action> act, LanguageEcosystemSnapshot s)
    {
        body.AddChild(WorkspaceUi.Text(string.Join(" · ", new[]
        {
            $"{SoftwareText("授权兼容性", "License compatibility", "توافق التراخيص")} {s.CompatibleLicensing:N1}"
        })));
        foreach (var version in s.Versions)
            body.AddChild(WorkspaceUi.Text($"v{version.Major}.{version.Minor}" + (version.SupportUntil is int until ? $" → {U05Date(until)}" : "")));
        if (!own) return;
        var options = s.Options ?? new LanguageBusinessOptions();
        var card = WorkspaceUi.Card(body);
        card.AddChild(WorkspaceUi.Text($"{SoftwareText("月维护费", "Monthly maintenance", "الصيانة الشهرية")} ¥{s.MonthlyMaintenance:N0} {(s.MaintenanceFunded ? "✓" : "×")}" +
            (s.ExclusiveUntilMonth is int end ? $" · {LanguageToolSystemName(options.ExclusiveSystemId)} → {U05Date(end)}" : "")));
        var choices = WorkspaceUi.Actions();
        card.AddChild(choices);
        var spec = ProductToggle(choices, SoftwareText("开放规范", "Open specification", "مواصفات مفتوحة"), options.OpenSpecification);
        var source = ProductToggle(choices, SoftwareText("开源编译器", "Open-source compiler", "مترجم مفتوح المصدر"), options.OpenSourceCompiler);
        var paid = ProductToggle(choices, SoftwareText("商业编译器", "Commercial compiler", "مترجم تجاري"), options.CommercialCompiler);
        var ide = ProductToggle(choices, Loc.Tr("fix.f11.ide"), options.IntegratedEnvironment);
        var support = ProductToggle(choices, SoftwareText("企业支持", "Enterprise support", "دعم المؤسسات"), options.EnterpriseSupport);
        var runtime = ProductToggle(choices, SoftwareText("运行时授权", "Runtime licensing", "ترخيص بيئة التشغيل"), options.RuntimeLicense);
        var market = TechMarket.Capture(this);
        var ids = TechAvailability.AvailableSystemIds.Append(options.ExclusiveSystemId).Where(x => !string.IsNullOrEmpty(x)).Distinct().OrderByDescending(x => market.SystemUnits(x)).ToArray();
        var exclusive = U05Picker(card, ids.Select(x => $"{LanguageToolSystemName(x)} · {market.SystemUnits(x):N0}").Prepend(SoftwareText("非独占", "Non-exclusive", "غير حصري")), SoftwareText("独占平台", "Exclusive platform", "منصة حصرية"));
        exclusive.Selected = Array.IndexOf(ids, options.ExclusiveSystemId) + 1;
        LanguageBusinessOptions Selected() => new(spec.ButtonPressed, source.ButtonPressed, paid.ButtonPressed, ide.ButtonPressed, support.ButtonPressed, runtime.ButtonPressed, ids.ElementAtOrDefault(exclusive.Selected - 1));
        U05Action(card, act, () =>
        {
            var q = PreviewPlayerLanguageBusiness(id, Selected());
            return (q.Allowed, q.DisabledReason ?? $"¥{q.Cost:N0} · ¥{q.MonthlyMaintenance:N0}/{Loc.Tr("ui.month_unit")} · {SoftwareText("平台收入", "Platform revenue", "إيراد المنصة")} ¥{q.PlatformRevenue:N0}" +
                (q.ExclusiveUntilMonth is int month ? $" → {U05Date(month)}" : ""));
        }, () => TrySetPlayerLanguageBusiness(id, Selected()), spec, source, paid, ide, support, runtime, exclusive);
    }

    private (bool, string) U05LanguageQuote(FixF11Quote quote) => (CanStartPlayerProductResearch && quote.Allowed, quote.DisabledReason ?? $"¥{quote.Cost:N0} · v{quote.Major}.{quote.Minor} · {U05Date(Math.Max(GameMonth, quote.ReadyMonth))}" + (quote.SupplierRevenue > 0 ? $" · {Loc.Tr("industry.report.paid")} ¥{quote.SupplierRevenue:N0}" : ""));
    private void U05Reduce(Container card, Action<Action> act, LanguageResearchProject project)
    {
        if (!project.IsActive || project.State == LanguageResearchState.AwaitingPublication || project.Plan.HistoricalLanguageId != null || project.Plan.Tier == LanguageResearchTier.Lightweight)
            return;
        var plan = project.Plan;
        var select = U05Picker(card, Enum.GetValues<LanguageResearchTier>().Where(t => t < plan.Tier).Select(t => t == LanguageResearchTier.Lightweight ? U05Text("light") : Loc.Tr("dev.polish_standard")), U05Text("scope"));
        select.Name = "U05Scope";
        var tier = () => (LanguageResearchTier)select.Selected;
        U05Action(card, act, () =>
        {
            var remaining = Math.Max(0, LanguageResearchNumbers.PersonMonths(B06LanguageQuality.B06Design(plan with { Tier = tier() }, project.RaisedYear).Work) - project.CompletedPersonMonths);
            var lost = new List<string>();
            if (plan.Tier == LanguageResearchTier.Complete)
            {
                lost.Add(LanguageToolName(LanguageToolComponent.Optimizer));
                lost.Add(LanguageToolName(LanguageToolComponent.Debugger));
            }

            if (tier() == LanguageResearchTier.Lightweight)
                lost.Add(LanguageToolName(LanguageToolComponent.StandardLibrary));
            return (CanStartPlayerProductResearch, $"{U05Text("scope")} · −{string.Join(", ", lost)} · {remaining:0.##} {U05Text("months")} · {U05Date(GameMonth + 1)}+");
        }, () => LanguageResearch.TryReduceTier(project.Id, ProductResearchCompany, tier()), select);
    }

    private void U05Driver(Container card, Action<Action> act)
    {
        var rows = (
            from p in OsProjects.Products
            from v in p.Versions
            from d in v.Drivers
            where d.CompanyId == ProductResearchCompany
            select (p, v, d)).ToArray();
        if (rows.Length == 0)
            return;
        var pick = U05Picker(card, rows.Select(r => $"{r.p.Name} {r.v.Number} · {r.d.HardwareId} · {r.d.Quality:0.0}"), Loc.Tr("fix.f12.certification_cash"));
        U05Action(card, act, () =>
        {
            var r = rows[pick.Selected];
            var q = PreviewPlayerDriverCertification(r.p.Id, r.v.Major, r.d.HardwareId);
            return (q.Available, r.v.DriverIsCertified(r.d) ? Loc.TrF("industry.os.certified", r.d.HardwareId) : q.DisabledReason + $" · {Loc.Tr("fix.f12.certification_cash")} ¥{q.Fee:N2} · {U05Text("lab")} ¥{q.ProviderCost:N2}");
        }, () =>
        {
            var r = rows[pick.Selected];
            return TryCertifyPlayerDriver(r.p.Id, r.v.Major, r.d.HardwareId);
        }, pick);
    }
}
