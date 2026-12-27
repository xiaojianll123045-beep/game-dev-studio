using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private static readonly Dictionary<string, (string Zh, string En)> ServiceLifeCopy = new() {
        ["title"] = ("存量服务合同", "Installed-base service contracts"),
        ["history.notice"] = ("已发布《{0}》的停服预告。", "End-of-service notice published for {0}."),
        ["history.migration"] = ("《{0}》已开放客户数据导出与迁移。", "Customer exports and migration are open for {0}."),
        ["history.due"] = ("《{0}》承诺的服务期已到，请在存量服务合同中决定是否终止。", "The promised support period for {0} has ended. Review the contract to decide whether to close it."),
        ["history.ended"] = ("《{0}》已终止服务。", "Service for {0} has ended."),
        ["capacity"] = ("研发编制 {0} 人 · 维护占用 {1:N2} 人 · 新项目可用 {2:N2} 人", "Research staff {0} · Maintenance {1:N2} FTE · Available for new projects {2:N2} FTE"),
        ["empty"] = ("软件有活跃用户，或联网游戏开始使用服务器后，可在这里管理服务合同。", "Service contracts appear when released software has active users or a hosted game has connections."),
        ["software"] = ("软件支持", "Software support"), ["game"] = ("游戏托管", "Game hosting"),
        ["stock"] = ("在服 {0:N0} · 已迁移 {1:N0} · 付费支持 {2:N0} 席，每席每月 ¥{3}", "In service {0:N0} · Migrated {1:N0} · Premium support {2:N0} seats at ¥{3}/seat/month"),
        ["hosting"] = ("在服连接 {0:N0} · 已转自托管 {1:N0} · 托管收入按服务器实际连接结算", "Hosted connections {0:N0} · Moved to self-hosting {1:N0} · Hosting revenue settles on delivered connections"),
        ["load"] = ("架构 {0} 代 · API {1} 支 · 合规区 {2} · 技术债 {3:N2}\n维护研发 {4:N2} 人 · 支持人员 {5:N2} 人 · 带宽需求 {6:N2}", "Architecture generations {0} · API branches {1} · Compliance regions {2} · Technical debt {3:N2}\nMaintenance engineers {4:N2} · Support staff {5:N2} · Bandwidth demand {6:N2}"),
        ["bill"] = ("合同上期支持费收入 ¥{0:N0} · 上期增量运维 ¥{1:N0} · 运维欠款 ¥{2:N0}", "Last support fees ¥{0:N0} · Last incremental operating cost ¥{1:N0} · Operating costs due ¥{2:N0}"),
        ["arrears"] = ("欠款结清后恢复收取企业支持费。", "Enterprise support billing resumes once the outstanding balance is paid."),
        ["premium"] = ("签约企业支持 · {0:N0} 席 × ¥{1}/月", "Sign enterprise support · {0:N0} seats × ¥{1}/month"),
        ["refactor"] = ("重构兼容层 ¥{0:N0}", "Refactor compatibility layer ¥{0:N0}"),
        ["announce"] = ("发布提前 {0} 个月的停服预告", "Give {0} months’ end-of-service notice"),
        ["window"] = ("预告于 {0} · 承诺服务至 {1} · 距截止 {2} 个月", "Notice given {0} · Service promised through {1} · {2} months remaining"),
        ["tools"] = ("开放数据导出与迁移工具 ¥{0:N0}", "Open data export and migration tools ¥{0:N0}"),
        ["progress"] = ("迁移工具已于 {0} 开放，每月末移交一批账户。", "Migration tools opened {0}. A batch of accounts moves at each month-end."),
        ["end"] = ("终止服务", "End service"), ["ended"] = ("服务已于 {0} 终止", "Service ended {0}"),
        ["confirm"] = ("确认永久终止 · 声誉 −{0:N2}，锁定度 −{1:P1}", "Confirm permanent closure · Reputation −{0:N2}, lock-in −{1:P1}"),
        ["cancel"] = ("保留服务", "Keep service"), ["failed"] = ("操作未生效，请核对资金和当前合同状态。", "Action unavailable. Check funds and the current contract state.")
    };
    // Chronicle entries are formatted by Loc.TrF outside this page, including just after loading a save.
    private static void EnsureServiceLifeCopy()
    {
        const string prefix = "industry.service_life.";
        foreach (var (lang, code) in new[] { (0, "zh"), (1, "en") }) {
            var missing = ServiceLifeCopy.Where(e => Loc.TrForLanguage(lang, prefix + e.Key) == prefix + e.Key)
                .ToDictionary(e => prefix + e.Key, e => lang == 0 ? e.Value.Zh : e.Value.En);
            if (missing.Count > 0) Loc.MergeBuiltInDictionary(code, missing);
        }
    }
    private static string ServiceLifeText(string suffix, params object[] args)
    {
        string key = "industry.service_life." + suffix;
        if (Loc.HasKey(key)) return Loc.TrF(key, args);
        var row = ServiceLifeCopy[suffix];
        return string.Format(Loc.UiText(row.Zh, row.En), args);
    }
    internal static string IndustryServiceLifeTitle => ServiceLifeText("title");
    private string ServiceLifeDate(int month) => Loc.TrF("industry.date", CalendarYearAt(month), month % 12 + 1);

    internal void BuildIndustryServiceLife(VBoxContainer body)
    {
        if (!HasIndustryCampaign) return;
        var panel = WorkspaceUi.Stack();
        body.AddChild(panel);
        string confirm = "", feedback = "";
        void Draw()
        {
            WorkspaceUi.Clear(panel);
            int staff = _empMgr.Employees.Count;
            panel.AddChild(WorkspaceUi.Text(ServiceLifeText("capacity", staff, ServiceBook.Locked(KernelRules), staff * IndustryServiceLifeResearchShare)));
            if (feedback.Length > 0) panel.AddChild(WorkspaceUi.Text(feedback));
            if (ServiceBook.Contracts.Count == 0) panel.AddChild(WorkspaceUi.Text(ServiceLifeText("empty")));
            foreach (var (key, c) in ServiceBook.Contracts) {
                bool hosting = key.StartsWith("game/", StringComparison.Ordinal);
                var card = WorkspaceUi.Card(panel);
                WorkspaceUi.Heading(card, c.Title, ServiceLifeText(hosting ? "game" : "software"));
                void Line(string suffix, params object[] args) => card.AddChild(WorkspaceUi.Text(ServiceLifeText(suffix, args)));
                void Button(string caption, Func<bool> act, bool enabled = true, bool caution = false)
                {
                    var b = WorkspaceUi.ActionButton(caption, () => {
                        feedback = act() ? "" : ServiceLifeText("failed");
                        Draw();
                    }, caution: caution);
                    b.Disabled = !enabled;
                    card.AddChild(b);
                }
                Line("bill", c.LastIncome, c.LastExpense, c.Arrears);
                if (c.Ended >= 0) { Line("ended", ServiceLifeDate(c.Ended)); continue; }
                if (c.Arrears > 0 && c.PaidSeats > 0) Line("arrears");
                if (hosting) Line("hosting", c.Remaining, c.Migrated);
                else Line("stock", c.Remaining, c.Migrated, c.PaidSeats, c.Fee);
                var load = c.Load(KernelRules);
                Line("load", c.Architectures, c.Apis, c.Regions, c.Debt, load.LockedResearch, load.SupportHeads, load.Bandwidth);
                if (c.Fee > 0 && c.Notice < 0 && c.PaidSeats == 0) {
                    long n = ServicePremiumSeats(key);
                    Button(ServiceLifeText("premium", n, c.Fee), () => c.SignPremium(ServicePremiumSeats(key)), n > 0);
                }
                if (c.CanRefactor(GameMonth)) Button(ServiceLifeText("refactor", c.RefactorPrice),
                    () => c.Refactor(GameMonth, n => _res.SpendMoney(n, "software_service", c.Title)), _res.Money >= c.RefactorPrice);
                if (c.Notice < 0) {
                    foreach (int n in new[] { KernelRules.NoticeMonths, 2 * KernelRules.NoticeMonths })
                        Button(ServiceLifeText("announce", n), () => AnnounceServiceLife(key, c, n));
                } else {
                    Line("window", ServiceLifeDate(c.Notice), ServiceLifeDate(c.Deadline), Math.Max(0, c.Deadline - GameMonth));
                    if (c.Tools >= 0) Line("progress", ServiceLifeDate(c.Tools));
                    else Button(ServiceLifeText("tools", c.MigrationPrice), () => OpenServiceLifeMigration(key, c), _res.Money >= c.MigrationPrice);
                }
                if (confirm == key) {
                    double penalty = c.Penalty(GameMonth, KernelRules, hosting);
                    Button(ServiceLifeText("confirm", penalty, penalty / 100), () => { confirm = ""; return EndServiceLife(key); }, caution: true);
                    Button(ServiceLifeText("cancel"), () => { confirm = ""; return true; });
                } else Button(ServiceLifeText("end"), () => { confirm = key; return true; }, caution: true);
            }
        }
        Draw();
    }
}
