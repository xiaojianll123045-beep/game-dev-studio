using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class GameManager
{
    private static string PublicFundingText(string zh, string en, string ar) => Loc.IsRTL ? ar : Loc.UiText(zh, en);

    private void BuildPublicFundingDesk(Container parent, Action<Action> act)
    {
        if (!HasIndustryCampaign) return;
        var card = WorkspaceUi.Card(parent);
        WorkspaceUi.Heading(card, PublicFundingText("产业补贴与政府基金", "Industry subsidy and government fund", "الدعم الصناعي والصندوق الحكومي"),
            PublicFundingText("可随时登记，统一在一月评审。未批准的申请按年续审。", "Register at any time for the January review. Pending applications are reviewed annually.",
                "يمكن تسجيل الطلب في أي وقت لمراجعته في يناير. تُراجع الطلبات المعلقة سنويًا."));
        var book = OperatingCompany.Funding;
        if (book.PoolOpeningMonth >= 0)
            card.AddChild(WorkspaceUi.Text(string.Format(PublicFundingText("年度共用池剩余 ¥{0:N2} / ¥{1:N2}",
                "Shared annual pool remaining: ¥{0:N2} of ¥{1:N2}", "المتبقي من المخصص السنوي المشترك: ¥{0:N2} من ¥{1:N2}"),
                book.PoolBudget - book.PoolCommitted, book.PoolBudget)));
        if (book.Awards.TryGetValue(0, out var award))
        {
            string status = award.Status switch
            {
                CompanyFundingStatus.RepaymentDue => PublicFundingText("待退还补贴", "Repayment due", "سداد الدعم مستحق"),
                CompanyFundingStatus.Corrective => PublicFundingText("整改期", "Corrective period", "فترة التصحيح"),
                CompanyFundingStatus.ExitDue => PublicFundingText("待退出", "Exit pending", "الخروج معلق"),
                _ => PublicFundingText("执行中", "Active", "قيد التنفيذ")
            };
            card.AddChild(WorkspaceUi.Text(string.Format(PublicFundingText("{0} · 已到账 ¥{1:N2} / ¥{2:N2}",
                "{0} · Paid ¥{1:N2} of ¥{2:N2}", "{0} · المدفوع ¥{1:N2} من ¥{2:N2}"), status, award.Paid, award.Amount)));
            if (award.EmploymentBaseline is decimal baseline && award.NetJobsTarget is decimal target)
                U08Line(card,$"{Loc.Tr("fix.f22.fund_net_jobs")} {RegionalFundingJobs(null,award.Application.RegionId ?? HomeRegion)-baseline:N0} / {target:N0} · {baseline:N0}");
            if (award.Application.Kind == CompanyFundingKind.IndustrySubsidy && award.Status == CompanyFundingStatus.Active)
            {
                var stop = WorkspaceUi.ActionButton(PublicFundingText("终止补贴（须退还全部已拨款）", "End subsidy and repay all funds received",
                    "إنهاء الدعم وردّ جميع المبالغ المستلمة"), () => act(() => EndPlayerSubsidy()));
                stop.Disabled = award.TerminationRequested;
                card.AddChild(stop);
            }
            return;
        }
        if (book.Applications.TryGetValue(0, out var pending))
        {
            card.AddChild(WorkspaceUi.Text(pending.Kind == CompanyFundingKind.IndustrySubsidy
                ? PublicFundingText("产业补贴已登记，等待一月评审", "Subsidy registered for January review", "سُجّل طلب الدعم للمراجعة في يناير")
                : PublicFundingText("政府基金已登记，等待一月评审", "Fund application registered for January review", "سُجّل طلب الصندوق للمراجعة في يناير")));
            card.AddChild(WorkspaceUi.ActionButton(PublicFundingText("撤回申请", "Withdraw application", "سحب الطلب"),
                () => act(() => WithdrawCompanyFundingApplication(0))));
            return;
        }
        if (book.BarsUntil.GetValueOrDefault(0) > GameMonth)
        {
            card.AddChild(WorkspaceUi.Text(string.Format(PublicFundingText("还有 {0} 个月可以再次申请", "Reapplications open in {0} months",
                "يُفتح باب إعادة التقديم بعد {0} أشهر"), book.BarsUntil[0] - GameMonth)));
            return;
        }
        RestoreUnquotedLanguageFundingProjects();
        var projects = book.ProjectTerms.Values.Where(terms => terms.OwnerId == 0)
            .Select(terms => new CompanyFundingApplication(0, CompanyFundingKind.IndustrySubsidy, terms.Id, 0, 0))
            .Where(application => ReadCompanySubsidyProject(application) is { Abandoned: false, Published: false })
            .OrderBy(application => application.ProjectId, StringComparer.Ordinal).ToArray();
        if (!_devMgr.IsListed && CurrentCompanyScale >= CompanyScale.Studio && projects.Length != 0)
        {
            var picker = new OptionButton { AccessibilityName = PublicFundingText("资助项目", "Project to fund", "المشروع المطلوب تمويله") };
            foreach (var project in projects)
                picker.AddItem(LanguageResearch.Projects.FirstOrDefault(p => p.Id == project.ProjectId)?.Plan?.Name ??
                    OsProjects.Projects.FirstOrDefault(p => p.Id == project.ProjectId)?.Name ??
                    HardwareDevelopment.Chips.FirstOrDefault(p => p.Id == project.ProjectId)?.Spec.Name ?? project.ProjectId);
            picker.Select(0);
            card.AddChild(picker);
            card.AddChild(WorkspaceUi.ActionButton(PublicFundingText("登记产业补贴申请", "Register subsidy application", "تسجيل طلب الدعم الصناعي"),
                () => act(() => SetCompanyFundingApplication(projects[picker.Selected]))));
        }
        if (CurrentCompanyScale >= CompanyScale.Company)
        {
            U08PublicFund(card,act);
        }
        if (CurrentCompanyScale < CompanyScale.Studio || (projects.Length == 0 || _devMgr.IsListed) && CurrentCompanyScale < CompanyScale.Company)
            card.AddChild(WorkspaceUi.Text(PublicFundingText("补贴要求未上市的工作室及以上有在研项目。政府基金要求公司档及以上。",
                "Subsidies require an unlisted studio or larger company with an active project. Government funds require company tier or above.",
                "يشترط الدعم مشروعًا قيد التطوير لدى استوديو أو شركة أكبر غير مدرجة. ويشترط الصندوق الحكومي فئة الشركة أو أعلى.")));
    }
}
