using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<SoftwareProject, System.Collections.Generic.Dictionary<string, int>> U04LaunchCrews = new();

    private static HardwareEngineeringWorkload U04ProductWorkload(SoftwareProject project)
    {
        string workload = (SoftwareCategory)project.Genre switch {
            SoftwareCategory.Office => "office", SoftwareCategory.DeveloperTools => "container", SoftwareCategory.Media => "art",
            SoftwareCategory.SystemTools => "security", SoftwareCategory.BusinessManagement => "erp", SoftwareCategory.Communications => "social",
            _ => null
        };
        var rules = OsBalance.Value;
        return workload == null ? null : rules.Software(workload, 1 + project.Scope * rules.StudioScopeLoad +
            System.Numerics.BitOperations.PopCount((uint)project.Features) * rules.StudioFeatureLoad + project.Ai * rules.StudioAiLoad);
    }

    private static string U04Text(string key) => Loc.Tr("r2.u04." + key);
    private string U04Month(int month) => Loc.TrF("industry.date", CalendarYearAt(month), month % 12 + 1);
    private static VBoxContainer U04Section(VBoxContainer parent, string title, string id)
    {
        var content = new VBoxContainer { Name = "U04" + id, Visible = false };
        var button = BusinessButton(parent, title, () => content.Visible = !content.Visible);
        button.Name = "U04Open" + id;
        button.ToggleMode = true;
        parent.AddChild(content);
        return content;
    }
    private string U04SystemName(SoftwareSystemSupport system)
    {
        string name = TechHistoryCatalog.Current.FindSystem(system.SystemId) is { } historical ? Loc.Tr(historical.NameKey) :
            OsProjects.FindProduct(system.SystemId)?.Name ?? system.SystemId;
        return system.MajorVersion > 0 ? $"{name} v{system.MajorVersion}" : name;
    }
    private string U04PermissionReason(SoftwareSystemSupport system, int level) =>
        Loc.TrF("software.line.system_permission", U04SystemName(system), U04Text("api" + level));

    private void U04Deployment(VBoxContainer page, WizardTechnology.Option[] languages)
    {
        var systems = TechAvailability.AvailableSystemIds.SelectMany(id => EcosystemDevelopmentRoutes(id, GameMonth))
            .Where(route => !TechAvailability.IsSystemDeployedBy(ProductResearchCompany, route.SystemId) ||
                !HasPlatformSdk(ProductResearchCompany, SystemSdkTarget(route.SystemId, route.MajorVersion)))
            .Select(route => (route, U04SystemName(route))).OrderBy(row => row.Item2).ToArray();
        AddDeployment("SDK", systems, U04SystemQuote, U04DeploySystem);
        AddDeployment(Loc.Tr("development.employee.training"), languages.Where(row => !row.Enabled).Select(row => (row.Id, row.Label)).ToArray(),
            PreviewSoftwareLanguageDeployment, TryDeploySoftwareLanguage);

        void AddDeployment<T>(string title, (T Id, string Label)[] rows, Func<T, ProductToolchainDeploymentQuote> preview, Func<T, bool> execute)
        {
            if (rows.Length == 0) return;
            int selected = Array.FindIndex(rows, row => preview(row.Id).CanDeploy);
            selected = Math.Max(0, selected);
            var pick = SoftwareLocalizedPick(page, title, rows.Select(row => row.Label).ToArray(), selected, index => selected = index);
            var info = BusinessLabel(page, "", "");
            Button apply = null;
            apply = BusinessButton(page, Loc.Tr("ui.confirm"), () => { if (execute(rows[selected].Id)) ShowSoftwarePlan(); else Update(); });
            void Update()
            {
                var quote = preview(rows[selected].Id);
                info.Text = $"{rows[selected].Label} · {U04Month(quote.ReadyMonth)}\n" + Loc.TrF("newgame.ui.payment", $"¥{quote.Cost:N0}", $"¥{_res.Money:N0}") + (quote.CanDeploy ? "" : "\n" + quote.DisabledReason);
                apply.Disabled = !quote.CanDeploy;
                apply.TooltipText = info.Text;
            }
            pick.ItemSelected += _ => Update();
            Update();
        }
    }

    // The adaptation matrix also checks SDK receipts for assemblers on historical targets.
    private ProductToolchainDeploymentQuote U04SystemQuote(SoftwareSystemSupport route)
    {
        var quote = PreviewPlayerVersionedSoftwareDeployment(route);
        var target = SystemSdkTarget(route.SystemId, route.MajorVersion);
        if (!quote.CanDeploy || !HasSoftwarePlatformSdk(ProductResearchCompany, route) || HasPlatformSdk(ProductResearchCompany, target)) return quote;
        var sdk = PreviewPlatformSdk(ProductResearchCompany, target);
        decimal due = quote.Cost + sdk.Due;
        return quote with { Cost = due, DisabledReasonKey = sdk.BlockKey ?? (due > _res.AvailableForBank(decimal.MaxValue) ? "ui.insufficient_funds" : null) };
    }

    private bool U04DeploySystem(SoftwareSystemSupport route)
    {
        if (!U04SystemQuote(route).CanDeploy) return false;
        var target = SystemSdkTarget(route.SystemId, route.MajorVersion);
        if (HasSoftwarePlatformSdk(ProductResearchCompany, route) && !HasPlatformSdk(ProductResearchCompany, target) &&
            !TryBuyPlatformSdk(PreviewPlatformSdk(ProductResearchCompany, target))) return false;
        return TryDeployPlayerVersionedSoftware(route);
    }

    private Action U04PlanSpecs(VBoxContainer page, SoftwareProject plan, Action rebuild)
    {
        var line = plan.ProductLine;
        var suite = new VBoxContainer();
        page.AddChild(suite);
        var components = new[] { SoftwareTool.Debugger, SoftwareTool.BuildTool, SoftwareTool.VersionControl };
        var enabled = new[] { line.F11Debugger, line.F11BuildTool, line.F11VersionControl };
        var checks = components.Select((part, i) => {
            var check = new CheckBox { Text = Loc.Tr("software.line.tool." + part), ButtonPressed = enabled[i] };
            Theme.StyleToggle(check, DeskInk);
            suite.AddChild(check);
            return check;
        }).ToArray();
        var suiteQuote = BusinessLabel(suite, "", "");
        var apply = BusinessButton(suite, Loc.Tr("set.apply"), () => {
            if (TryConfigurePlayerDevelopmentSuite(plan, checks[0].ButtonPressed, checks[1].ButtonPressed, checks[2].ButtonPressed)) rebuild();
        });
        var permissions = SoftwareLocalizedPick(page, U04Text("permission"), Enumerable.Range(0, 4).Select(i => U04Text("api" + i)).ToArray(),
            line.RequiredSystemPermission, level => {
                if (TrySetSoftwareToolPermission(plan, level, line.Targets)) rebuild();
            });
        SoftwareNumber(page, "CPU ≥", "CPU ≥", 0, int.MaxValue, (int)line.MinimumPerformance, value => {
            if (TrySetSoftwareHardware(plan, value, line.MinimumMemoryMb)) rebuild();
        });
        SoftwareNumber(page, "RAM ≥ (MB)", "RAM ≥ (MB)", 0, int.MaxValue, (int)line.MinimumMemoryMb, value => {
            if (TrySetSoftwareHardware(plan, line.MinimumPerformance, value)) rebuild();
        });
        var devices = BusinessLabel(page, "", "");
        void Update()
        {
            suite.Visible = line.Tool == SoftwareTool.IntegratedEnvironment;
            permissions.GetParent<Control>().Visible = plan.Genre == (int)SoftwareCategory.SystemTools;
            permissions.Select(line.RequiredSystemPermission);
            if (permissions.GetParent<Control>().Visible)
                for (int level = 0; level < permissions.ItemCount; level++)
                {
                    string reason = PreviewSoftwareToolPermission(plan, level, line.Targets);
                    permissions.SetItemDisabled(level, reason != null);
                    permissions.GetPopup().SetItemTooltip(level, reason ?? U04Text("api" + level));
                }
            if (suite.Visible)
            {
                var quotes = line.Targets.Select(t => PreviewPlayerDevelopmentSuite(line.LanguageId, t.SystemId,
                    checks[0].ButtonPressed, checks[1].ButtonPressed, checks[2].ButtonPressed)).ToArray();
                decimal total = quotes.Sum(q => q.Cost);
                string reason = quotes.FirstOrDefault(q => !q.Allowed)?.DisabledReason ?? (quotes.Length == 0 ? Loc.Tr("software.line.route_required") :
                    !F11CanPay(ProductResearchCompany, total) ? Loc.Tr(F11Funds) : null);
                suiteQuote.Text = reason ?? $"¥{total:N0}";
                apply.Disabled = reason != null;
            }
            devices.Text = U04Text("devices") + "\n" + string.Join("  ·  ", RegionalMarket.Regions.Select(region => {
                var market = PreviewSoftwareHardware(plan, region, line.MinimumPerformance, line.MinimumMemoryMb);
                return $"{DistributionRegionName(region)} {market.Devices:N0} (+{market.NewDevices:N0})";
            }));
        }
        foreach (var check in checks) check.Toggled += _ => Update();
        return Update;
    }
}
