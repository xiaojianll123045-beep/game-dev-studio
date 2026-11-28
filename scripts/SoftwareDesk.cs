using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    private static readonly (string zh,string en)[] SoftwareGenres = {("效率工具","Productivity"),("财务记账","Bookkeeping"),("教育学习","Education"),("图像创作","Image creation")};
    private static readonly (string zh,string en)[] SoftwarePlatforms = {("电脑商店","PC store"),("手机应用商店","Mobile store"),("网页平台","Web"),("主机商店","Console store"),("跨端平台","Cross-platform")};
    private static readonly (string zh,string en)[] SoftwareStages = {("需求设计","Requirements design"),("功能开发","Feature development"),("测试交付","Testing & delivery")};
    private static readonly (string zh,string en)[] SoftwareAxes = {("程序","Programming"),("美术","Art"),("独创性","Originality"),("音频","Audio")};
    private static readonly (string zh,string en)[] SoftwareFeatures = {("导入导出","Import / export"),("数据备份","Data backup"),("报表统计","Reports & statistics")};
    private static readonly (string zh,string en)[] SoftwareModes = {("免费","Free"),("广告","Ads"),("内购","In-app purchases"),("买断","Buyout"),("广告＋内购","Ads + purchases")};
    private static readonly (string zh,string en)[] SoftwareUpdates = {("无","None"),("稳定性修复","Stability fixes"),("兼容性优化","Compatibility update"),("内容更新","Content update")};
    private static readonly (string zh,string en)[] SoftwareFocus = {("赶功能","Build features"),("打磨品质","Polish quality"),("稳定性优先","Prioritize stability")};
    private static string SoftwareName((string zh,string en) text) => BusinessText(text.zh,text.en);
    private static void SoftwareHeading(VBoxContainer page, string zh, string en)
    {
        var label = BusinessLabel(page,zh,en);
        label.AddThemeFontSizeOverride("font_size",19);
        label.AddThemeColorOverride("font_color",DeskTeal);
    }
    private static HBoxContainer SoftwareRow(VBoxContainer page,string zh,string en)
    {
        var row = new HBoxContainer { Name = "SoftwareField" };
        row.AddThemeConstantOverride("separation", 12);
        page.AddChild(row);
        var caption = new Label { Text=BusinessText(zh,en), SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,
            AutowrapMode=TextServer.AutowrapMode.WordSmart, VerticalAlignment = VerticalAlignment.Center };
        Theme.ApplyLabel(caption, 14, DeskInk);
        row.AddChild(caption);
        return row;
    }
    private static OptionButton SoftwarePick(VBoxContainer page,string zh,string en,(string zh,string en)[] options,int selected,Action<int> change)
    {
        var pick = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, FitToLongestItem = false,
            ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        StyleBusinessPicker(pick);
        SoftwareRow(page,zh,en).AddChild(pick);
        foreach (var text in options) pick.AddItem(SoftwareName(text));
        pick.Select(selected);
        pick.TooltipText = pick.GetItemText(selected);
        pick.ItemSelected += index =>
        {
            pick.TooltipText = pick.GetItemText((int)index);
            change((int)index);
        };
        return pick;
    }
    private static SpinBox SoftwareNumber(VBoxContainer page,string zh,string en,int min,int max,int value,Action<int> change)
    {
        var box = new SpinBox {MinValue=min,MaxValue=max,Step=1,Value=value,SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
        StyleBusinessNumber(box);
        SoftwareRow(page,zh,en).AddChild(box);
        box.ValueChanged += n => change((int)n);
        return box;
    }
    private void ShowSoftwareDesk()
    {
        if (!EnterStudioPack("software")) return;
        var page = BusinessPage("软件工作台","Software studio");
        var p = _software.Current;
        string portfolio = BusinessText("已发行软件","Published software");
        var status = BusinessLabel(page,"","");
        var open = BusinessButton(page,p == null ? "规划新软件" : "打开当前项目",p == null ? "Plan new software" : "Open current project",() => {
            if (_software.Current is {} current) ShowSoftwareProduction(current); else ShowSoftwarePlan();
        });
        BusinessButton(page,"并行团队与待发行软件","Parallel teams & release shelf",ShowSideSoftwareDesk);
        BusinessButton(page,"声库制作","Voice bank studio",ShowVoiceDesk);
        var library = BusinessButton(page,"作品库与销售","Catalog & sales",ShowSoftwareLibrary);
        void Refresh()
        {
            var current = _software.Current;
            status.Text = current == null ? (VoiceProjectOccupied ? BusinessText("声库正在使用主开发档期。","A voice bank occupies the production slot.") : BusinessText("主开发档期空闲。","The production slot is available.")) : SoftwareProgressText(current);
            open.Disabled = current == null && VoiceProjectOccupied;
            open.Text = current == null ? BusinessText("规划新软件","Plan new software") : BusinessText("打开当前项目","Open current project");
            library.Text = $"{portfolio} ({_software.Library.Count})  ·  " + BusinessText("销售与维护","Sales & maintenance");
        }
        Refresh(); BusinessDaily(Refresh);
    }
    private void ShowSoftwarePlan()
    {
        if (!EnterStudioPack("software")) return;
        var page = BusinessPage("规划新软件","Plan new software");
        var p = _software.Draft ??= new SoftwareProject {Name=BusinessText($"软件 {_software.Library.Count+1}",$"Application {_software.Library.Count+1}")};
        p.Year = SoftwareYear;
        Action refresh = () => {};
        var title = new LineEdit {Text=p.Name,MaxLength=64,SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
        StyleBusinessInput(title);
        SoftwareRow(page,"产品名称","Product name").AddChild(title);
        title.TextChanged += text => { p.Name=text; refresh(); };
        SoftwarePick(page,"软件种类","Category",SoftwareGenres,p.Genre,i => {p.Genre=i; refresh();});
        SoftwarePick(page,"兼容平台","Target platform",SoftwarePlatforms.Take(p.Year>=2026 ? 5 : 4).ToArray(),p.Platform,i => {p.Platform=i; refresh();});
        SoftwarePick(page,"目标市场","Market",new[]{("国内","Domestic"),("海外","Overseas")},p.Overseas ? 1 : 0,i => {p.Overseas=i==1; refresh();});
        SoftwarePick(page,"规模","Scope",new[]{("精简","Small"),("标准","Standard"),("大型","Large")},p.Scope,i => {p.Scope=i; refresh();});
        SoftwareHeading(page,"附加功能","Optional features");
        for (int i=0;i<3;i++)
        {
            int flag=1<<i;
            var check = new CheckBox {Text=SoftwareName(SoftwareFeatures[i]), ButtonPressed=(p.Features & flag)!=0};
            check.AddThemeColorOverride("font_color",DeskInk);
            page.AddChild(check);
            check.Toggled += on => {p.Features = on ? p.Features|flag : p.Features & ~flag; refresh();};
        }
        if (p.Year >= 2026)
        {
            SoftwareNumber(page,"AI 工具占比 %","AI assistance %",0,100,p.Ai,i => {p.Ai=i; refresh();});
            BusinessLabel(page,"AI 可缩短工期，也会降低销量。使用 AI 的项目无法登记软著，超过 50% 需返工才能发行。","AI shortens development and reduces demand. AI projects cannot register copyright. Above 50%, a manual rebuild is required to ship.");
        }
        SoftwareHeading(page,"能力投入","Skill allocation");
        var fit = BusinessLabel(page,"","");
        for (int i=0;i<4;i++)
        {
            int index=i;
            SoftwareNumber(page,SoftwareAxes[i].zh+" %",SoftwareAxes[i].en+" %",0,100,p.Allocation[i],n => {p.Allocation[index]=n; refresh();});
        }
        SoftwareHeading(page,"阶段安排","Stage assignments");
        var workers = SoftwareAvailableStaff().ToList();
        // Store lead IDs, not row indices. A returning draft may name someone now unavailable.
        var leadIds = workers.Select(e => e.Id).Prepend(1).Concat(p.Leads).Distinct().ToArray();
        var leads = leadIds.Select((id, index) => {
            if (id == 1) return ("创始人", "Founder");
            if (index <= workers.Count) return (workers[index-1].Name, workers[index-1].Name);
            string name = _empMgr.Employees.FirstOrDefault(e => e.Id == id)?.Name ?? $"#{id}";
            return ($"{name}（不可用）", $"{name} (unavailable)");
        }).ToArray();
        for (int i=0;i<3;i++)
        {
            int stage=i;
            var lead = SoftwarePick(page,SoftwareStages[i].zh+" · 主开发",SoftwareStages[i].en+" · Lead",leads,
                Array.IndexOf(leadIds,p.Leads[stage]),n => {p.Leads[stage]=leadIds[n]; refresh();});
            for (int n=workers.Count+1; n<leadIds.Length; n++) lead.SetItemDisabled(n,true);
            SoftwarePick(page,"阶段精力","Stage effort",new[]{("轻量","Light"),("标准","Standard"),("重点","Intensive")},p.Effort[stage]-1,n => {p.Effort[stage]=n+1; refresh();});
        }
        var estimate = BusinessLabel(page,"","");
        var start = BusinessButton(page,"确认立项","Start development",() => {if (p == _software.Draft && SoftwareStart(p)) ShowSoftwareProduction(p); else refresh();});
        BusinessButton(page,"返回工作台","Back to studio",ShowSoftwareDesk);
        refresh = () => {
            string block=SoftwareStartBlock(p);
            start.Disabled=block.Length>0;
            int days=SoftwareDaysLeft(p), total=p.Allocation.Sum();
            string weights=string.Join(" / ",Enumerable.Range(0,4).Select(i=>SoftwareMarket.Weights[p.Genre,i]));
            fit.Text=BusinessText($"类型评分权重（程序 / 美术 / 独创性 / 音频） {weights}。当前已分配 {total}%。",$"Category weights (programming / art / originality / audio)  {weights}. Allocated {total}%.");
            long audience=SoftwareMarket.Audience(p,SoftwareYear);
            estimate.Text=SoftwareEtaText(days)+BusinessText($" · 潜在受众 {audience:N0} 人",$" · Addressable audience {audience:N0}")+(block.Length==0 ? "" : "\n"+block);
        };
        refresh(); BusinessDaily(refresh);
    }
    private static string SoftwareEtaText(int days) => days<0 ? BusinessText("等待可用工时","Waiting for available staff") : BusinessText($"预计剩余 {days} 天",$"{days} days remaining");
    private string SoftwareProgressText(SoftwareProject p)
    {
        if (p.LaunchDay > 0) return $"{p.Name}  ·  "+BusinessText($"已提交，第 {p.LaunchDay} 天上线。",$"Submitted for launch on day {p.LaunchDay}.");
        string phase = p.Progress == 100 ? BusinessText("开发完成","Development complete") : SoftwareName(SoftwareStages[p.Stage]);
        return $"{p.Name}  ·  {phase}  ·  {p.Progress:F1}%\n"+BusinessText($"基础品质 {p.Quality:F1} · 缺陷 {p.Bugs} 个",$"Base quality {p.Quality:F1} · {p.Bugs} defects") + " · " + SoftwareEtaText(SoftwareDaysLeft(p));
    }
    private void ShowSoftwareProduction(SoftwareProject p)
    {
        if (!EnterStudioPack("software")) return;
        var page=BusinessPage("软件开发","Software development");
        var status=BusinessLabel(page,"","");
        if (p.LaunchDay>0)
        {
            void Review() => status.Text = _software.Current==p ? SoftwareProgressText(p) : BusinessText($"《{p.Name}》已上线。",$"{p.Name} is live.");
            Review(); BusinessDaily(Review);
            BusinessButton(page,"查看作品库","View catalog",ShowSoftwareLibrary);
        }
        else
        {
            var progress=new ProgressBar {MinValue=0,MaxValue=100,ShowPercentage=false,CustomMinimumSize=new Vector2(0,12)};
            page.AddChild(progress);
            var metrics=BusinessLabel(page,"","");
            Action update=()=>{};
            SoftwarePick(page,"开发策略","Development focus",SoftwareFocus,p.Focus,i=>{p.Focus=i; update();});
            BusinessLabel(page,"赶功能最快。打磨品质和稳定性优先可在测试和完工后继续修复缺陷。","Feature development is fastest. Quality and stability work can fix defects during testing and after completion.");
            var shelf=BusinessButton(page,"移至待发行货架","Move to release shelf",()=>{if (p==_software.Current && p.Progress==100 && p.LaunchDay==0) StageBusinessSoftware(p);});
            var copyright=BusinessButton(page,"申请软著","Register copyright",()=>{SoftwareApplyPermit(p,true); update();});
            var license=BusinessButton(page,"申请版号","Apply for publishing license",()=>{SoftwareApplyPermit(p,false); update();});
            if (p.Ai>0) BusinessButton(page,"无 AI 返工（重置开发与资质）","Rebuild without AI (resets progress and permits)",()=>{SoftwareRework(p); ShowSoftwareProduction(p);});
            BusinessButton(page,"发行配置与预检","Release setup & preflight",()=>ShowSoftwareLaunch(p));
            string Permit(int due) => due<0 ? BusinessText("已批准","Approved") : due>0 ? BusinessText($"第 {due} 天核准",$"Due day {due}") : BusinessText("可申请","Available");
            update=()=>{
                shelf.Visible=p.Progress==100;
                status.Text=SoftwareProgressText(p); progress.Value=p.Progress;
                metrics.Text=string.Join("  ·  ",Enumerable.Range(0,4).Select(i=>$"{SoftwareName(SoftwareAxes[i])} {p.Metrics[i]:F0}"));
                copyright.Text=BusinessText("软著登记 · 免费","Copyright registration · Free")+"  ·  "+(p.Ai>0 ? BusinessText("AI 项目不适用","Unavailable for AI projects") : Permit(p.CopyrightDue));
                license.Text=BusinessText("版号申请","Publishing license")+$"  ·  ¥{SoftwareLicenseFee:N0}  ·  "+Permit(p.LicenseDue);
                copyright.Disabled=p.CopyrightDue!=0 || p.Ai>0; license.Disabled=p.LicenseDue!=0 || _res.Money<SoftwareLicenseFee;
            };
            update(); BusinessDaily(update);
        }
        BusinessButton(page,"返回工作台","Back to studio",ShowSoftwareDesk);
    }
}
