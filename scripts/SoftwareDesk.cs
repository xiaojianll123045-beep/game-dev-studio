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
    private static readonly (string zh,string en)[] SoftwareModes = {("免费","Free"),("广告","Ads"),("内购","In-app purchases"),("买断","Buyout"),("广告＋内购","Ads + purchases"),("订阅","Subscription")};
    private static readonly (string zh,string en)[] SoftwareUpdates = {("无","None"),("稳定性修复","Stability fixes"),("兼容性优化","Compatibility update"),("内容更新","Content update")};
    private static readonly (string zh,string en)[] SoftwareFocus = {("赶功能","Build features"),("打磨品质","Polish quality"),("稳定性优先","Prioritize stability")};
    private string SoftwarePlatformName(int id) => id == 0 && !DigitalStoreAvailable ? Platform.PC.Name() : SoftwareName(SoftwarePlatforms[id]);
    private static string SoftwareName((string zh,string en) text) => BusinessText(text.zh,text.en);
    private static void SoftwareHeading(VBoxContainer page, string zh, string en)
    {
        var label = BusinessLabel(page,zh,en);
        label.AddThemeFontSizeOverride("font_size",19);
        label.AddThemeColorOverride("font_color",DeskTeal);
    }
    private static HBoxContainer SoftwareRow(VBoxContainer page,string zh,string en,string suffix="")
    {
        var row = new HBoxContainer { Name = "SoftwareField" };
        row.AddThemeConstantOverride("separation", 12);
        page.AddChild(row);
        var caption = new Label { Text=BusinessText(zh,en)+suffix, SizeFlagsHorizontal=Control.SizeFlags.ExpandFill,
            AutowrapMode=TextServer.AutowrapMode.WordSmart, VerticalAlignment = VerticalAlignment.Center };
        Theme.ApplyLabel(caption, 14, DeskInk);
        row.AddChild(caption);
        return row;
    }
    private static OptionButton SoftwarePick(VBoxContainer page,string zh,string en,(string zh,string en)[] options,int selected,Action<int> change) =>
        SoftwarePick(page, zh, en, options.Select(SoftwareName).ToArray(), selected, change);

    private static OptionButton SoftwarePick(VBoxContainer page, string zh, string en, string[] options, int selected, Action<int> change)
    {
        var pick = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, FitToLongestItem = false,
            ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        StyleBusinessPicker(pick);
        SoftwareRow(page,zh,en).AddChild(pick);
        foreach (var text in options) pick.AddItem(text);
        if (selected >= 0 && selected < pick.ItemCount)
        {
            pick.Select(selected);
            pick.TooltipText = pick.GetItemText(selected);
        }
        pick.ItemSelected += index =>
        {
            pick.TooltipText = pick.GetItemText((int)index);
            change((int)index);
        };
        return pick;
    }
    private static SpinBox SoftwareNumber(VBoxContainer page,string zh,string en,int min,int max,int value,Action<int> change,string suffix="")
    {
        var box = new SpinBox {MinValue=min,MaxValue=max,Step=1,Value=value,SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
        StyleBusinessNumber(box);
        SoftwareRow(page,zh,en,suffix).AddChild(box);
        box.ValueChanged += n => change((int)n);
        return box;
    }
    private void OpenSoftwareDevelopment()
    {
        if (_software.Current is {} current) ShowSoftwareProduction(current);
        else if (VoiceProjectOccupied) ShowSoftwareDesk();
        else ShowSoftwarePlan();
    }

    private void ShowSoftwareDesk()
    {
        if (!EnterStudioPack("software")) return;
        var page = BusinessPage("软件工作台","Software studio");
        RegisterSoftwarePageGuide(page, "software_home");
        if (ReadF09LastDeliveredCustomOrder() is { } last)
        {
            var receipt = BusinessLabel(page, "", "");
            receipt.Text = $"{Loc.Tr("hud.contracts")} ✓ {U04SystemName(last.Tender.System)} · {last.AcceptedStages} · ¥{last.Tender.Fee:N0}";
        }
        var p = _software.Current;
        string portfolio = BusinessText("已发行软件","Published software");
        var status = BusinessLabel(page,"","");
        var open = BusinessButton(page,p == null ? "规划新软件" : "打开当前项目",p == null ? "Plan new software" : "Open current project",OpenSoftwareDevelopment);
        BusinessButton(page,"并行团队与待发行软件","Parallel teams & release shelf",ShowSideSoftwareDesk);
        BusinessButton(page,"声库制作","Voice bank studio",ShowVoiceDesk);
        var library = BusinessButton(page,"作品库与销售","Catalog & sales",ShowSoftwareLibrary);
        if (HasIndustryCampaign) BusinessButton(page, DirectoryLabel("world_dir.products") + " · " + DirectoryKind("software"),
            () => OpenWorldDirectory(true, WorldProductCategory.Software));
        if (HasIndustryCampaign) BusinessButton(page, IndustryServiceLifeTitle, ShowSoftwareServiceLife);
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
    private void ShowSoftwareServiceLife()
    {
        if (!HasIndustryCampaign || !EnterStudioPack("software")) return;
        var page = BusinessPage(IndustryServiceLifeTitle, IndustryServiceLifeTitle);
        var rows = WorkspaceUi.Stack();
        page.AddChild(rows);
        int month = -1;
        void Refresh()
        {
            if (month == GameMonth) return;
            month = GameMonth;
            WorkspaceUi.Clear(rows);
            ObserveServiceLifeReleases();
            BuildIndustryServiceLife(rows);
        }
        Refresh();
        BusinessDaily(Refresh);
        BusinessButton(page, "返回工作台", "Back to studio", ShowSoftwareDesk);
    }

    private void ShowSoftwarePlan()
    {
        if (!EnterStudioPack("software")) return;
        var page = BusinessPage("规划新软件","Plan new software");
        RegisterSoftwarePageGuide(page, "software_plan");
        var available = SoftwareLeadRoster().OrderByDescending(e => e.IsFounder).ToArray();
        var p = _software.Draft ??= new SoftwareProject {
            Name = BusinessText($"软件 {_software.Library.Count+1}", Loc.InlineFormat($"Application {_software.Library.Count+1}")),
            Leads = Enumerable.Repeat(available.FirstOrDefault()?.Id ?? 1, 3).ToArray()
        };
        p.Year = SoftwareYear;
        if (HasIndustryCampaign) p.ProductLine ??= new();
        Action refresh = () => {};
        var title = new LineEdit {Text=p.Name,MaxLength=SoftwareProject.MaxTitleLength,SizeFlagsHorizontal=Control.SizeFlags.ExpandFill};
        StyleBusinessInput(title);
        SoftwareRow(page,"产品名称","Product name").AddChild(title);
        title.TextChanged += text => { p.Name=text; refresh(); };
        var category = SoftwarePick(page, "软件种类", "Category", p.ProductLine == null ? SoftwareGenres.Select(SoftwareName).ToArray() :
            Enum.GetValues<SoftwareCategory>().Select(kind => Loc.Tr(SoftwareProductLine.CategoryKey(kind))).ToArray(), p.Genre, i => { p.Genre = i; refresh(); });
        var routes = new VBoxContainer();
        page.AddChild(routes);
        Func<SoftwareAdaptationTarget[]> selectedRoutes = null;
        var chooseRoute = p.ProductLine == null ? null : U04PlanRoutes(routes, category, p, () => refresh(), out selectedRoutes, true);
        var hosting = U04Hosting(p.ProductLine == null ? page : U04Section(page, Loc.Tr("desk.nav_server"), "Hosting"), p, () => refresh());
        var channels = U04Channels(p.ProductLine == null ? page : U04Section(page, U04Text("channel"), "Channels"), p, () => refresh(), false);
        var platform = SoftwarePick(page,"兼容平台","Target platform",
            Enumerable.Range(0, SoftwarePlatforms.Length).Select(SoftwarePlatformName).ToArray(), p.Platform,
            i => { p.Platform = i; refresh(); });
        SoftwarePick(page,"目标市场","Market",new[]{("国内","Domestic"),("海外","Overseas")},p.Overseas ? 1 : 0,i => {p.Overseas=i==1; refresh();});
        SoftwarePick(page,"规模","Scope",new[]{("精简","Small"),("标准","Standard"),("大型","Large")},p.Scope,i => {p.Scope=i; refresh();});
        SoftwareHeading(page,"附加功能","Optional features");
        for (int i=0;i<3;i++)
        {
            int flag=1<<i;
            var check = new CheckBox {Text=SoftwareName(SoftwareFeatures[i]), ButtonPressed=(p.Features & flag)!=0};
            Theme.StyleToggle(check, DeskInk);
            page.AddChild(check);
            check.Toggled += on => {p.Features = on ? p.Features|flag : p.Features & ~flag; refresh();};
        }
        var ai = SoftwareNumber(page,"AI 工具占比 %","AI assistance %",0,100,p.Ai,i => {p.Ai=i; refresh();});
        var aiHint = BusinessLabel(page,"提高 AI 工具占比会缩短工期，也会降低评分和市场需求。","More AI assistance speeds up development and lowers the rating and market demand.");
        SoftwareHeading(page,"能力投入","Skill allocation");
        var fit = BusinessLabel(page,"","");
        for (int i=0;i<4;i++)
        {
            int index=i;
            SoftwareNumber(page,SoftwareAxes[i].zh,SoftwareAxes[i].en,0,100,p.Allocation[i],n => {p.Allocation[index]=n; refresh();}," %");
        }
        SoftwareHeading(page,"阶段安排","Stage assignments");
        var leadPickers = new OptionButton[p.Leads.Length];
        (int Id, string Name, bool Available)[] leadOptions = Array.Empty<(int, string, bool)>();
        for (int i = 0; i < leadPickers.Length; i++)
        {
            int stage = i;
            leadPickers[stage] = SoftwarePick(page, SoftwareStages[i].zh + " · 主开发", SoftwareStages[i].en + " · Lead",
                Array.Empty<string>(), -1, n => { p.Leads[stage] = leadOptions[n].Id; refresh(); });
            SoftwarePick(page,"阶段精力","Stage effort",new[]{("轻量","Light"),("标准","Standard"),("重点","Intensive")},p.Effort[stage]-1,n => {p.Effort[stage]=n+1; refresh();});
        }
        void RefreshStageLeads()
        {
            var ready = SoftwareLeadRoster().OrderByDescending(e => e.IsFounder).Select(e => e.Id).ToArray();
            var options = ready.Concat(p.Leads).Distinct().Select((id, index) =>
            {
                string name = id == 1 ? BusinessText("创始人", "Founder") :
                    _empMgr.Employees.FirstOrDefault(e => e.Id == id)?.DisplayName ?? $"#{id}";
                bool availableNow = index < ready.Length;
                return (Id: id, Name: availableNow ? name : Loc.TrF("career.unavailable", name), Available: availableNow);
            }).ToArray();
            if (options.SequenceEqual(leadOptions)) return;
            leadOptions = options;
            for (int stage = 0; stage < leadPickers.Length; stage++)
            {
                var picker = leadPickers[stage];
                picker.Clear();
                foreach (var option in leadOptions)
                {
                    picker.AddItem(option.Name);
                    picker.SetItemDisabled(picker.ItemCount - 1, !option.Available);
                }
                int selected = Array.FindIndex(leadOptions, option => option.Id == p.Leads[stage]);
                picker.Select(selected);
                picker.TooltipText = leadOptions[selected].Name;
            }
        }
        var estimate = BusinessLabel(page,"","");
        var start = BusinessButton(page,"确认立项","Start development",() => {
            refresh();
            if (p == _software.Draft && (chooseRoute == null ? SoftwareStart(p) : chooseRoute())) ShowSoftwareProduction(p);
        });
        BusinessButton(page,"返回工作台","Back to studio",ShowSoftwareDesk);
        refresh = () => {
            hosting();
            channels();
            RefreshStageLeads();
            p.Year = SoftwareYear;
            var menu = platform.GetPopup();
            for (int id = 0; id < SoftwarePlatforms.Length; id++)
            {
                string title = SoftwarePlatformName(id);
                if (platform.GetItemText(id) != title) platform.SetItemText(id, title);
                bool available = SoftwarePlatformAvailable(p, id);
                platform.SetItemDisabled(id, !available);
                menu.SetItemTooltip(id, available ? "" : Loc.Tr("industry.era.infrastructure"));
            }
            if (!SoftwarePlatformAvailable(p, p.Platform)) p.Platform = 0;
            platform.Select(p.Platform);
            platform.TooltipText = platform.GetItemText(platform.Selected);
            bool aiAvailable = SoftwareAiAvailable;
            if (!aiAvailable) { p.Ai = 0; ai.SetValueNoSignal(0); }
            ai.Editable = aiAvailable;
            ai.TooltipText = aiAvailable ? "" : Loc.Tr("tech.ml_ai");
            aiHint.Visible = aiAvailable;
            if (p.ProductLine != null)
                for (int id = 0; id < category.ItemCount; id++)
                    category.SetItemDisabled(id, !SoftwareCategoryReady((SoftwareCategory)id));
            string block=SoftwareStartBlock(p);
            if (block.Length == 0 && selectedRoutes != null) block = PreviewSoftwareLaunchRoutes(p, selectedRoutes()).BlockReason ?? "";
            start.Disabled=block.Length>0;
            int days=SoftwareDaysLeft(p), total=p.Allocation.Sum();
            string weights=string.Join(" / ",Enumerable.Range(0,4).Select(i=>p.ProductLine == null ? SoftwareMarket.Weights[p.Genre,i] : SoftwareProductLine.Weight((SoftwareCategory)p.Genre, i)));
            fit.Text=BusinessText($"类型评分权重（程序 / 美术 / 独创性 / 音频） {weights}。当前已分配 {total}%。",Loc.InlineFormat($"Category weights (programming / art / originality / audio)  {weights}. Allocated {total}%."));
            long audience=SoftwareMarket.Audience(p, SoftwareYear, MarketPeriodAt(GameMonth));
            estimate.Text=p.ProductLine != null ? SoftwareEtaText(days) + (block.Length == 0 ? "" : "\n" + block) : SoftwareEtaText(days)+BusinessText($" · 潜在受众 {audience:N0} 人",Loc.InlineFormat($" · Addressable audience {audience:N0}"))+(block.Length==0 ? "" : "\n"+block);
        };
        refresh(); BusinessDaily(refresh);
    }
    private static string SoftwareEtaText(int days) => days<0 ? BusinessText("等待可用工时","Waiting for available staff") : BusinessText($"预计剩余 {days} 天",Loc.InlineFormat($"{days} days remaining"));
    private string SoftwareProgressText(SoftwareProject p)
    {
        if (p.LaunchDay > 0) return BusinessText($"{p.Name} · 原定第 {p.LaunchDay} 天上线，也可立即发行。",
            Loc.InlineFormat($"{p.Name} · Scheduled for day {p.LaunchDay}. You can publish now."));
        string phase = p.Progress == 100 ? BusinessText("开发完成","Development complete") : SoftwareName(SoftwareStages[p.Stage]);
        double displayedProgress = p.Progress >= 100 ? 100 : Math.Min(p.Progress, 99.9);
        return $"{p.Name}  ·  {phase}  ·  {displayedProgress:F1}%\n"+BusinessText($"基础品质 {p.Quality:F1} · 缺陷 {p.Bugs} 个",Loc.InlineFormat($"Base quality {p.Quality:F1} · {p.Bugs} defects")) + " · " + SoftwareEtaText(SoftwareDaysLeft(p));
    }
    private void ShowSoftwareProduction(SoftwareProject p)
    {
        if (!EnterStudioPack("software")) return;
        var page=BusinessPage("软件开发","Software development");
        RegisterSoftwarePageGuide(page, "software_work");
        U04PortProgress(page, p);
        if (p.F09CustomOrder != null)
        {
            var contract = BusinessLabel(page, "", "");
            void UpdateOrder() => contract.Text = U04Milestones(ReadF09CustomOrder(p));
            UpdateOrder(); BusinessDaily(UpdateOrder);
        }
        var status=BusinessLabel(page,"","");
        if (p.LaunchDay>0)
        {
            void Review() => status.Text = _software.Current==p ? SoftwareProgressText(p) : BusinessText($"《{p.Name}》已上线。",Loc.InlineFormat($"{p.Name} is live."));
            var publish = BusinessButton(page, "发行设置", "Release settings", () => ShowSoftwareLaunch(p));
            void RefreshScheduledRelease()
            {
                Review();
                publish.Disabled = !SoftwareCanConfigureRelease(p);
            }
            RefreshScheduledRelease();
            BusinessDaily(RefreshScheduledRelease);
            BusinessButton(page,"查看作品库","View catalog",ShowSoftwareLibrary);
        }
        else
        {
            var progress=new ProgressBar {MinValue=0,MaxValue=100,ShowPercentage=false,CustomMinimumSize=new Vector2(0,12)};
            page.AddChild(progress);
            var metrics=BusinessLabel(page,"","");
            Action update=()=>{};
            page.AddChild(WorkspaceUi.ActionButton(Loc.Tr("career.leads"), () => OpenSoftwareLeads(p)));
            SoftwarePick(page,"开发策略","Development focus",SoftwareFocus,p.Focus,i=>{p.Focus=i; update();});
            BusinessLabel(page,"赶功能最快。打磨品质和稳定性优先可在测试和完工后继续修复缺陷。","Feature development is fastest. Quality and stability work can fix defects during testing and after completion.");
            var shelf=BusinessButton(page,"移至待发行货架","Move to release shelf",()=>{if (p==_software.Current && p.Progress==100 && p.LaunchDay==0) StageBusinessSoftware(p);});
            if (p.Ai > 0)
                BusinessButton(page, "无 AI 返工（重置开发进度）", "Rebuild without AI (resets progress)", () => { SoftwareRework(p); ShowSoftwareProduction(p); });
            BusinessButton(page, "发行设置", "Release settings", () => ShowSoftwareLaunch(p));
            update=()=>{
                shelf.Visible=p.Progress==100;
                status.Text=SoftwareProgressText(p); progress.Value=p.Progress;
                metrics.Text=string.Join("  ·  ",Enumerable.Range(0,4).Select(i=>$"{SoftwareName(SoftwareAxes[i])} {p.Metrics[i]:F0}"));
            };
            update(); BusinessDaily(update);
        }
        DrawIndustryOsSoftwareProfiler(page, p);
        BusinessButton(page,"返回工作台","Back to studio",ShowSoftwareDesk);
    }
}
