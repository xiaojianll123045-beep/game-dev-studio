using System;
using System.Linq;
using System.Collections.Generic;
using Godot;

public partial class GameManager
{
    private int _empireRevision;
    private static string EmpireName(EmpireKind d)=>Loc.CurrentLang == 1 ? EmpireEnglishName(d) : BusinessText(EmpireChineseName(d), d.ToString());
    private static string EmpireEnglishName(EmpireKind d) => d switch { EmpireKind.AdvancedPackaging => "Advanced packaging R&D", EmpireKind.ArchitectureLab => "Architecture lab", _ => d.ToString() };
    private static string EmpireChineseName(EmpireKind d)=>d switch{EmpireKind.Games=>"游戏工作室",EmpireKind.Engine=>"引擎实验室",EmpireKind.Compiler=>"编译器",EmpireKind.OS=>"操作系统",EmpireKind.Hardware=>"硬件",EmpireKind.Fab=>"晶圆制造",EmpireKind.Cloud=>"云托管",EmpireKind.Store=>"数字商店",EmpireKind.Legal=>"法务",EmpireKind.AdvancedPackaging=>"先进封装研发",EmpireKind.ArchitectureLab=>"架构实验室",_=>"通用软件"};
    private static string EmpireEvent(string id)=>id switch{
        "design_ready"=>BusinessText("方案已批准实施","Design ready for implementation"),"order_fulfilled"=>BusinessText("托管订单已履约","Delegated order fulfilled"),
        "npe_claim"=>BusinessText("收到专利许可索赔","Patent royalty demand"),"npe_license"=>BusinessText("达成许可和解","Royalty settlement"),
        "found"=>BusinessText("事业部成立","Division founded"),"sold"=>BusinessText("打包出售","Division sold"),"dissolved"=>BusinessText("部门撤销","Division dissolved"),
        "project"=>BusinessText("项目立项","Project commissioned"),"delivered"=>BusinessText("完成交付","Delivered"),"rework"=>BusinessText("中期评审打回","Design returned for rework"),
        "alumni"=>BusinessText("前员工创业潮","Alumni spinouts"),"launch"=>BusinessText("软件上市","Software launched"),"transition"=>BusinessText("商业模式转轨","Business model changed"),
        "eol_notice"=>BusinessText("迁移工具与停服预告","Migration tools and EoL notice"),"eol"=>BusinessText("停止支持","Support ended"),"capacity"=>BusinessText("机房投运","Capacity online"),
        "y2k"=>BusinessText("千年虫审计预警","Y2K audit warning"),"outage"=>BusinessText("服务中断与赔付","Outage and SLA liability"),"filed"=>BusinessText("诉讼已受理","Suit filed"),
        "cross_license"=>BusinessText("签署交叉授权","Cross-license signed"),"won"=>BusinessText("胜诉","Suit won"),"lost"=>BusinessText("败诉赔付","Adverse verdict"),"frand"=>BusinessText("监管限费并撤销禁令权","Royalty capped and injunction barred"),
        "legal_policy"=>BusinessText("法务策略待定","Choose enforcement policy"),"defect"=>BusinessText("发现芯片缺陷","Chip defect detected"),"breach"=>BusinessText("数据泄露","Data breach"),"recall"=>BusinessText("硬件召回","Hardware recall"),"microcode"=>BusinessText("微码降频修复","Microcode mitigation"),
        "takeover"=>BusinessText("收到敌意收购要约","Hostile offer received"),"bid_lapsed"=>BusinessText("收购要约未成交","Takeover offer lapsed"),"bid_loss"=>BusinessText("收购防御失败","Hostile defense failed"),"defense"=>BusinessText("股权防御","Equity defense"),"white_knight"=>BusinessText("白衣骑士融资","White-knight financing"),"private"=>BusinessText("完成私有化","Taken private"),"patent_review"=>BusinessText("专利复审","Patent review"),"merge"=>Loc.Tr("world_economy.division.merge"),"antitrust_order"=>Loc.Tr("world_economy.antitrust.order"),"antitrust_open"=>Loc.Tr("world_economy.antitrust.open"),"antitrust_divest"=>Loc.Tr("world_economy.antitrust.divest"),"counter_accepted"=>Loc.Tr("world_economy.division.counter_accepted"),"counter_declined"=>Loc.Tr("world_economy.division.counter_declined"),_=>id};
    private string EmpireNoticeText(EmpireNotice n){string subject=Enum.TryParse<EmpireKind>(n.Subject,out var k)?EmpireName(k):n.Subject;
        if(EmpireRules.Value.Products.FirstOrDefault(p=>p.Id==subject) is {} a)subject=BusinessText(a.Zh,a.En);
        return $"{CalendarYearAt(n.Month)}.{n.Month%12+1:00}   {EmpireEvent(n.Code)}   {subject}  {(n.Value==0?"":n.Value.ToString("N0"))}";}
    internal void ShowEmpireDivision(EmpireKind kind){if(Empire.Has(kind))ShowEmpireDesk("org",kind);}
    internal void ShowEmpireDesk(string page="org",EmpireKind initial=EmpireKind.Games)
    {
        if(!HasIndustryCampaign)return;
        var window=MakeWorkspaceWindow(BusinessText("集团经营指挥台","Group operations"),new(890,640),new(460,320));
        var scroll=AddScroll(window);scroll.HorizontalScrollMode=ScrollContainer.ScrollMode.Disabled;scroll.FollowFocus=true;
        var body=WorkspaceUi.Stack();scroll.AddChild(body);
        var desk=new EmpireView(this,body,page,initial);desk.Draw();
        var ticker=new Timer{WaitTime=.45,Autostart=true};window.AddChild(ticker);
        ticker.Timeout+=()=>{if(desk.Stale && window.IsVisibleInTree() && !WorkspaceUi.HasPendingButtonPress(body) && GetViewport().GuiGetFocusOwner() is not LineEdit)desk.Draw();};
    }
    private sealed class EmpireView
    {
        private readonly GameManager g;private readonly VBoxContainer body;private readonly IndustryCampaignData campaign;
        private string page,region,confirm="",feedback="";private EmpireKind selected=EmpireKind.Games; private EmpireDivision selectedUnit; private string software="office"; private EmpireSeverity filter=EmpireSeverity.Chronicle;
        private readonly Dictionary<(int Division, string Buyer), double> counterDrafts = new();
        private int month,revision,lang;private EmpireFrame f;private EmpireState S=>g.Empire;
        internal EmpireView(GameManager game,VBoxContainer container,string tab,EmpireKind initial){selected=initial;g=game;body=container;page=tab;campaign=g.Industry;}
        internal bool Stale=>month!=g.GameMonth || revision!=g._empireRevision || lang!=Loc.CurrentLang;
        private static string T(string zh,string en)=>BusinessText(zh,en);
        private static string ModelName(EmpireModel model) => model switch
        {
            EmpireModel.License => T("买断授权", "Perpetual license"),
            EmpireModel.Oem => Loc.Tr("industry.os.model.Oem"),
            EmpireModel.Freemium => T("基础免费与增值服务", "Free tier and paid upgrades"),
            EmpireModel.OpenCore => T("开源核心与商业支持", "Open core and paid support"),
            EmpireModel.Index => T("搜索与流量分成", "Search and referral revenue"),
            EmpireModel.SaaS => T("软件订阅服务", "Software subscription"),
            EmpireModel.WebApps => T("网页应用平台", "Web application platform"),
            EmpireModel.Creators => T("创作者分成", "Creator revenue sharing"),
            EmpireModel.MaaS => T("模型推理服务", "Model inference service"),
            _ => throw new ArgumentOutOfRangeException(nameof(model))
        };
        private static string TermsName(EmpireTerms terms) => terms switch
        {
            EmpireTerms.Minimum => T("法定最低补偿", "Statutory minimum"),
            EmpireTerms.Standard => T("N+1 补偿", "Standard severance"),
            EmpireTerms.Buyout => T("买断补偿", "Buyout package"),
            _ => throw new ArgumentOutOfRangeException(nameof(terms))
        };
        private static void Line(Container box,string text)=>box.AddChild(WorkspaceUi.Text(text));
        private static HFlowContainer Row(Container box){var row=WorkspaceUi.Actions();box.AddChild(row);return row;}
        private VBoxContainer Card(string title,string detail=null){var c=WorkspaceUi.Card(body);WorkspaceUi.Heading(c,title,detail);return c;}
        private void Button(Container box,string label,Func<bool> act,bool enabled=true,bool risky=false,string target=null){
            string actionKey = target == null ? label : label + "\n" + target;
            bool armed=risky && confirm==actionKey;
            GovernanceButton(box,armed?T("确认 · ","Confirm · ")+label:label,()=>{
                if(g._gameOver || !ReferenceEquals(campaign,g.Industry))return;
                if(Stale){confirm="";Draw();return;}
                if(risky&&!armed){confirm=actionKey;Draw();return;}
                confirm="";bool ok=act();feedback=ok?label:T("条件未满足，请检查当月现金、人员或前置条件。","Check available cash, staff and prerequisites for this month.");if(ok)g._empireRevision++;Draw();},enabled);
        }
        private Button Choice(Container box,string label,Action action,bool active=false){var b=WorkspaceUi.ActionButton(label,()=>{confirm=feedback="";action();Draw();},active);box.AddChild(b);return b;}
        private void Number(Container box,string label,double value,double max,double step,Func<double,bool> set){var row=Row(box);Line(row,label);
            var input=new SpinBox{MinValue=0,MaxValue=max,Step=step,Value=value,CustomMinimumSize=new(110,32)};row.AddChild(input);
            Button(row,T("应用","Apply"),()=>set(input.Value));}
        internal void Draw(){if(!ReferenceEquals(campaign,g.Industry))return;
            if(Stale)confirm="";month=g.GameMonth;revision=g._empireRevision;lang=Loc.CurrentLang;f=g.EmpireContext();WorkspaceUi.Clear(body);
            var nav=Row(body);foreach(var t in new[]{("org","事业部","Divisions"),("software","软件","Software"),("cloud","机房","Hosting"),("legal","法务","Legal"),("world","世界与资本","World & capital"),("history","档案","Archive")})
                Choice(nav,T(t.Item2,t.Item3),()=>page=t.Item1,page==t.Item1);
            Line(body,$"{f.Year}.{f.Month%12+1:00}     {Loc.TrF("debt.available",g.GovernanceCash)}     {T("集团人数","Group employees")} {S.Count(f):N0}");
            if(feedback.Length>0)Line(body,feedback);
            switch(page){case "org":Org();break;case "software":Software();break;case "cloud":Cloud();break;case "legal":Legal();break;case "world":World();break;default:History();break;}
        }
        private void Region(Container c)
        {
            var ids = f.Rules.Regions.Select(r => r.Id).ToArray();
            int index = Math.Max(0, Array.IndexOf(ids, region ?? g.HomeRegion));
            region = ids[index];
            MarketPicker(c, "EmpireRegion", ids.Select(CampusRegionName).ToArray(), index,
                i => { confirm = feedback = ""; region = ids[i]; Draw(); });
        }
        private void Org(){var portfolio=Card(T("事业部拨款","Division appropriations"),T("每次月结按权重另付研发费用。年初已拨的治理预算在治理页调拨。","Each month the group pays R&D by division weight. Manage prepaid annual funds on the governance page."));Number(portfolio,T("集团每月研发预算 ¥","Group monthly R&D ¥"),S.Budget,1000000000,1000,v=>{S.Budget=(int)v;return true;});
            Line(portfolio,S.Tier(f) switch{3=>T("资本开支统领 · 成熟项目由 VP 接管","Capital allocation · VPs run mature projects"),2=>T("工程评审 · 批准、修订或打回事业部提案","Engineering review · approve, revise or return proposals"),_=>T("直管阶段 · 自行选择研发路线","Direct control · choose the research route")});
            string DivisionName(EmpireDivision unit) => EmpireName(unit.Kind) + $" #{unit.Id}";
            var tabs=Row(portfolio);
            foreach(var unit in S.Divisions.OrderBy(d=>d.Kind).ThenBy(d=>d.Id))
                Choice(tabs,DivisionName(unit),()=>selectedUnit=unit,selectedUnit==unit).SetMeta("division_id", unit.Id);
            var found=Row(portfolio);
            foreach(var k in EmpireState.PlayerDepartments)
                Button(found,"+ "+EmpireName(k)+" ¥15,000",()=>{if(!S.Found(f,k))return false;selectedUnit=S.Divisions.Last();return true;},g.GovernanceCash>=15000);
            var d=(S.Divisions.Contains(selectedUnit) ? selectedUnit : null) ?? S.Find(selected) ?? S.Divisions.FirstOrDefault();
            if(d==null)return;
            selectedUnit=d; selected=d.Kind;
            var people = S.DivisionPeople(f, d);
            var cash = S.DivisionBudget(f, d);
            var c = Card(DivisionName(d), string.Format(T("在岗 {0:N0} · 可研发 {1:N0} · 探索保留 {2:N0} · 内耗 {3:P0}","Staff {0:N0} · Available engineers {1:N0} · Protected exploration {2:N0} · Friction {3:P0}"), d.Staff, people.Delivery, people.Protected, S.Friction(f, d)));
            Line(c, string.Format(T("持续维护占用 {0:N0} 人", "KTLO locks {0:N0} staff"), Math.Min(d.Staff, S.MaintenanceStaff(d))));
            Line(c, string.Format(T("交付人月 {0:N2} · 受保护探索人月 {1:N2} · 月拨款交付 ¥{2:N0} / 探索 ¥{3:N0}", "Delivery staff-months {0:N2} · Protected exploration {1:N2} · Monthly delivery ¥{2:N0} / exploration ¥{3:N0}"), people.Delivery, people.Protected, cash.Delivery, cash.Protected));
            Number(c,T("目标编制","Headcount target"),d.Target,200000,1,v=>{d.Target=(int)v;return true;});Number(c,T("预算权重","Budget weight"),d.Weight,10,1,v=>S.Reallocate(f,d,(int)v));
            Number(c,T("首席工程师占比 %","Principal engineers %"),d.Principal*100,40,1,v=>{d.Principal=v/100;return true;});
            var axis=Row(c);Line(axis,T("交付纪律","Execution rigor"));for(int i=0;i<3;i++){int n=i;Button(axis,new[]{T("低","Low"),T("中","Medium"),T("高","High")}[i],()=>S.Policy(f,d,n,d.Quota),S.EffectiveRigor(f,d)!=i && i >= S.MinimumRigor(f));}
            Number(c,T("探索配额","Exploration quota")+" %",100*S.EffectiveQuota(f,d),100*S.QuotaCap(f),.1,
                value=>S.Policy(f,d,S.EffectiveRigor(f,d),value/100));
            Line(c,string.Format(T("有效配额 {0:P0} · 受保护研究免季度商业考核，资金照常支出。", "Effective quota {0:P0} · Protected research is exempt from quarterly commercial KPI; its funding is still spent."), S.EffectiveQuota(f,d)));
            var control=Row(c);Button(control,d.Zoom?T("交还指挥","Return control"):T("CEO 挂帅","CEO takeover"),()=>S.TakeControl(d));Button(control,S.IsDelegated(f,d)?T("停止托管","End delegation"):T("授权托管","Delegate"),()=>S.SetDelegation(f,d));
            if(d.NamedLeadId!=0)Line(c,g.EmpireAdviserName(d.NamedLeadId));
            Button(control,d.NamedDirection?T("释放首席顾问","Release chief adviser"):T("指派首席顾问","Assign chief adviser"),()=>S.GrantDirection(f,d,!d.NamedDirection),d.NamedDirection||S.Divisions.Count(x=>x.NamedDirection)<f.NamedLeads);
            foreach(var strategy in Enum.GetValues<EmpireStrategy>())Button(control,strategy switch{EmpireStrategy.Quality=>T("优先质量","Quality"),EmpireStrategy.Frontier=>T("押注前沿","Frontier"),_=>T("优先交付","Delivery")},()=>{d.Strategy=strategy;return true;},d.Strategy!=strategy);
            Button(control,T("组织重整 ¥25,000","Reorganize ¥25,000"),()=>S.Reorganize(f,d),S.Count(f)>=10000&&f.Month>=d.ReorgMonth+24,true);
            Button(control,T("升级实验室 ¥40,000","Upgrade lab ¥40,000"),()=>S.InvestLab(f,d),d.Labs<1);
            Line(c,string.Format(T("已交付 {0} · 返工 {1} · 路线知识系数 {2:F2} · 实验室 {3:P0}","Delivered {0} · Reworks {1} · Knowledge multiplier {2:F2} · Lab {3:P0}"),d.Success, d.Failed, 1+d.Knowledge, d.Labs));
            if (d.Kind == EmpireKind.Hardware) {
                HwToggle(c, "slim", d.DelegatedSlim, value => d.DelegatedSlim = value);
                var risk = new CheckButton { Text = T("风险试产", "Risk production"), ButtonPressed = d.DelegatedRiskProduction };
                Theme.StyleToggle(risk, WorkspaceUi.Ink);
                risk.Toggled += value => d.DelegatedRiskProduction = value;
                c.AddChild(risk);
                var name = new LineEdit { Text = d.DelegatedNamePattern, PlaceholderText = "HW {year}-{sequence}", MaxLength = 60 };
                name.TextChanged += text => d.DelegatedNamePattern = text;
                c.AddChild(name);
            }
            if (d.Kind is EmpireKind.Games or EmpireKind.Software) {
                var direction = S.ProductDirection(d);
                var name = new LineEdit { Text = direction.NamePattern, MaxLength = 60,
                    PlaceholderText = Loc.Tr("world_economy.division.product_name") };
                name.TextChanged += text => direction.NamePattern = text;
                c.AddChild(name);
                void Select(string label, string value, IEnumerable<(string Id, string Label)> choices, Action<string> apply) {
                    var row = Row(c);
                    Line(row, label);
                    var option = new OptionButton();
                    var options = choices.Prepend((Id: "", Label: Loc.Tr("world_economy.division.automatic"))).ToArray();
                    foreach (var item in options) option.AddItem(item.Label);
                    option.Select(Math.Max(0, Array.FindIndex(options, item => item.Id == value)));
                    option.ItemSelected += index => apply(options[(int)index].Id);
                    row.AddChild(option);
                }
                if (d.Kind == EmpireKind.Games) {
                    Select(Loc.Tr("world_economy.division.product_theme"), direction.Theme?.ToString(),
                        Enum.GetValues<GameTheme>().Where(theme => GameInitialUnlocks.IsThemeUnlocked(theme, g.WorldTechnology)).Select(theme => (theme.ToString(), theme.Name())),
                        value => direction.Theme = Enum.TryParse<GameTheme>(value, out var theme) ? theme : null);
                    Select(Loc.Tr("world_economy.division.product_platform"), direction.Platform?.ToString(),
                        Enum.GetValues<Platform>().Where(g.EraPlatform).Select(platform => (platform.ToString(), platform.Name())),
                        value => direction.Platform = Enum.TryParse<Platform>(value, out var platform) ? platform : null);
                } else {
                    Select(Loc.Tr("world_economy.division.product_family"), direction.SoftwareId,
                        f.Rules.Products.Select(product => (product.Id, T(product.Zh, product.En))), value => direction.SoftwareId = value);
                    Select(Loc.Tr("world_economy.division.product_channel"), direction.SoftwareModel?.ToString(),
                        Enum.GetValues<EmpireModel>().Where(model => S.ModelReady(f, model)).Select(model => (model.ToString(), ModelName(model))),
                        value => direction.SoftwareModel = Enum.TryParse<EmpireModel>(value, out var model) ? model : null);
                }
                Select(Loc.Tr("world_economy.division.product_price"), direction.Price.ToString(),
                    new[] { (DelegatedPrice.Budget.ToString(), Loc.Tr("world_economy.division.product_budget")),
                        (DelegatedPrice.Premium.ToString(), Loc.Tr("world_economy.division.product_premium")) },
                    value => direction.Price = Enum.TryParse<DelegatedPrice>(value, out var price) ? price : DelegatedPrice.Standard);
            }
            if(d.Kind==EmpireKind.Cloud) Line(control,T("有条件时，质量优先扩至 VPS，前沿优先扩至跨区公有云。首笔租金到账后记履约。","When prerequisites are met, Quality expands to VPS and Frontier expands to multi-region public cloud. The first paid invoice completes the order."));
            if(d.UsesCommission)Line(c,string.Format(T("实际履约 {0} 单","Fulfilled orders {0}"),d.FulfilledOrders));
            foreach (var order in S.ActiveCommissions(d)) {
                string stage=order.Step switch {
                    EmpireOrderStep.KernelResearch => T("内核研发与发布","Kernel research and release"),
                    EmpireOrderStep.FabEquipment => T("采购与安装晶圆设备","Fab procurement and installation"),
                    EmpireOrderStep.WaferContract => T("等待长约供片","Awaiting contracted wafer supply"),
                    EmpireOrderStep.HostingBuild => T("等待机房吸纳客户","Awaiting hosting demand"),
                    EmpireOrderStep.Hosting => T("等待租户首次付款","Awaiting first tenant payment"),
                    EmpireOrderStep.Court => T("法院审理中","Case before the court"),
                    _ => T("等待可执行的订单和资金","Awaiting an eligible order and funds") };
                Line(c,string.Format(T("托管订单 #{0} · {1}","Delegated order #{0} · {1}"),order.Route,stage));
                if(order.Step is EmpireOrderStep.Hosting or EmpireOrderStep.Court)Line(c,order.Subject);
                if(order.Due>=0)Line(c,string.Format(T("预计月份 {0}","Expected month {0}"),order.Due));
            }
            foreach (var project in S.ActiveRoutes(d)) {Line(c,string.Format(T("在研 #{0} · 路线难度 {1:F2}","Project #{0} · Route difficulty {1:F2}"),project.Id, project.Difficulty));c.AddChild(WorkspaceUi.Progress(Math.Max(project.Progress,project.SecondProgress)/project.Target));}
            if (!S.ActiveRoutes(d).Any() && !S.ActiveCommissions(d).Any()) {var choices=Row(c);foreach(var p in S.Proposals(f,d))Button(choices,string.Format(T("{0} · {1}个月 · BOM ×{2:F2} · 性能 ×{3:F2}","{0} · {1} mo · BOM ×{2:F2} · perf ×{3:F2}"),T(p.Zh,p.En),p.Months,p.Bom,p.Performance),()=>S.Approve(f,d,p),S.CanStartRoute(f,d,p.Frontier));
                Button(choices,T("打回 · BOM 再降 15%","Revise · cut BOM by 15%"),()=>{d.Revision=Math.Min(3,d.Revision+1);return true;},d.Revision<3);
                Button(choices,T("并行赛马","Fund parallel routes"),()=>S.StartRoute(f,d,true,true),S.CanStartRoute(f,d,true,true));}
            Region(c);var hubs=Row(c);Button(hubs,T("设立区域中心 ¥30,000","Open regional hub ¥30,000"),()=>S.OpenHub(f,d,region),!d.Hubs.Contains(region));Button(hubs,T("迁入区域中心","Set operating hub"),()=>{d.Hub=region;return true;},d.Hubs.Contains(region)&&region!=d.Hub);
            var merge = Row(c);
            foreach (var other in S.Divisions.Where(other => S.CanMergeDivisions(d, other)))
                Button(merge, Loc.Tr("world_economy.division.merge") + " · " + DivisionName(other), () => S.MergeDivisions(f,d,other), true, true);
            var exits=Row(c);int cut=Math.Min(d.Staff,Math.Max(1,(int)Math.Ceiling(d.Staff*.10)));foreach(var t in Enum.GetValues<EmpireTerms>())Button(exits,string.Format(T("裁撤 {0} 人 · {1} ¥{2:N0}","Lay off {0} · {1} ¥{2:N0}"),cut,TermsName(t),S.QuoteLayoff(f,d,cut,t)),()=>S.Layoff(f,d,cut,t),cut>0,true);
            var divest = Card(T("出售","Sell") + " · " + DivisionName(d));
            var offers = f.DivestitureOffers?.Invoke(d) ?? Array.Empty<EmpireSaleOffer>();
            foreach (var offer in offers) {
                var row = Row(divest);
                row.SetMeta("sale_buyer", offer.Buyer);
                Button(row,T("出售","Sell")+$" · {offer.Buyer} · ¥{offer.Amount:N0}",()=>S.DisposeDivision(f,d,true,EmpireTerms.Standard,offer),true,true);
                if (!d.CounterofferUsed) {
                    var counter = new SpinBox { MinValue = offer.Amount + 1, MaxValue = Math.Max(offer.Amount+1, g.GovernanceCash),
                        Value = Math.Max(offer.Amount + 1, counterDrafts.GetValueOrDefault((d.Id, offer.Buyer))), Step = 1, AllowGreater = true, Prefix = "¥" };
                    counter.ValueChanged += amount => counterDrafts[(d.Id, offer.Buyer)] = amount;
                    row.AddChild(counter);
                    Button(row,Loc.Tr("world_economy.division.counter"),()=>g.CounterEmpireOffer(f,d,offer.Buyer,counter.Value),true,true,offer.Buyer);
                }
            }
            if (d.CounterofferUsed) {
                var counter = d.AcceptedCounteroffer;
                Line(divest,counter == null ? Loc.Tr("world_economy.division.counter_declined") :
                    Loc.Tr("world_economy.division.counter_accepted") + $" · {counter.Buyer} · ¥{counter.Amount:N0}");
            }
            foreach (var terms in Enum.GetValues<EmpireTerms>())
                Button(divest,T("部门撤销","Division dissolved")+$" · {TermsName(terms)} ¥{S.QuoteLayoff(f,d,d.Staff,terms):N0}",
                    ()=>S.DisposeDivision(f,d,false,terms),true,true);

        }
        private void Software(){var c=Card(T("软件产品线","Software products"));Region(c);var menu=Row(c);foreach(var a in f.Rules.Products)Choice(menu,T(a.Zh,a.En),()=>software=a.Id,software==a.Id);
            var proto=f.Rules.Products.FirstOrDefault(x=>x.Id==software)??f.Rules.Products[0];var p=S.Products.Find(x=>x.Id==proto.Id);
            Line(c,string.Format(T("基准客单价 ¥{0:N0} · 立项 ¥{1:N0}","Unit price ¥{0:N0} · Launch ¥{1:N0}"),proto.Price, proto.Price*120));
            c.AddChild(WorkspaceUi.ActionButton(Loc.Tr("research_portfolio.software_research_redirect"), () => g.ShowIndustryDesk("technology")));
            if (p == null && !proto.IsAvailable(f.IsTechnologyAvailable))
                Line(c, Loc.Tr("industry.hardware.locked.tech"));
            if(p==null){Line(c,T("需要通用软件部和至少 3 名可用工程师。工业软件依赖工作站与编译器，互联网产品依赖宽带。","Requires Software and three available engineers. Industrial tools require workstations and a compiler. Internet products require broadband."));Button(c,T("发布产品","Launch product"),()=>S.Launch(f,proto.Id,region),S.PrototypeReady(f,proto) && S.Available(f,S.Find(EmpireKind.Software))>=3 && g.GovernanceCash>=proto.Price*120);return;}
            if (!string.IsNullOrEmpty(p.ProductName)) Line(c, p.ProductName);
            Line(c,string.Format(T("装机 {0:N0} · 运维锁定 {1} 人 · 月收入 ¥{2:N0} · 支持成本 ¥{3:N0}","Install base {0:N0} · Maintenance {1} engineers · Sales ¥{2:N0} · Support ¥{3:N0}"),p.Users, p.Locked, p.LastSales, p.LastCosts));
            Line(c,string.Format(T("本月流失 {0:N0} · 新签 {1:N0}","Churned {0:N0} · Newly signed {1:N0}"),p.Churned, p.FreshContracts));
            Line(c,string.Format(T("模式 {0} · 尚余 {1} 个月营收折减 · 服务{2}","{0} · {1} months of revenue pressure · {2}"),ModelName(p.Model),Math.Max(0,p.CliffUntil-f.Month),p.Frozen?T("暂停","Suspended"):T("运行","Operating")));
            var models=Row(c);foreach(var m in Enum.GetValues<EmpireModel>())Button(models,string.Format(T("{0} ¥{1:N0}","{0} ¥{1:N0}"),ModelName(m),S.TransitionQuote(f,p,m)),()=>S.Transition(f,p,m),p.Model!=m&&S.ModelReady(f,m)&&f.Month>=p.CliffUntil,true);
            Number(c,T("定价指数 %","Price index %"),p.PriceFactor*100,250,5,v=>{p.PriceFactor=Math.Max(.25,v/100);return true;});
            var support=Row(c);Button(support,T("增加旧架构兼容","Add legacy architecture"),()=>{p.Architectures++;return true;},p.Architectures<6);Button(support,T("增加 API 分支","Add supported API"),()=>{p.Apis++;return true;},p.Apis<8);
            Button(support,T("增加合规市场","Support another regulatory branch"),()=>{p.Compliance++;return true;},p.Compliance<f.Rules.Regions.Length);
            double auditQuote = EmpireState.SoftwareDateAuditQuote(f, p, S.Find(EmpireKind.Software)?.Staff ?? 0);
            Button(support, Loc.TrF("loc.dynamic.1", auditQuote), () => {
                if (!EmpireState.CanAuditSoftwareDate(f, p) || !f.Pay(auditQuote, "software")) return false;
                S.PendingOpex += auditQuote;
                p.Audited = true;
                return true;
            }, EmpireState.CanAuditSoftwareDate(f, p));
            Button(support,T("提供迁移工具与预告 ¥12,000","Ship migration tools and notice ¥12,000"),()=>S.EndSupport(f,p,true),p.Notice<0);Button(support,T("停止支持","End support"),()=>S.EndSupport(f,p,false),true,true);
            if(p.Id=="eda")Button(support,T("限制对手 EDA 授权","Restrict rival EDA licenses"),()=>S.EdaEmbargo(f),S.EmbargoStart<0,true);
        }
        private void Cloud(){var c=Card(T("托管与机房","Hosting capacity"),T("IDC 需要服务器与宽带。VPS 需要进程隔离、硬件虚拟化和在营虚拟化软件。公有云还需要容器与跨区机房。","IDC needs servers and broadband. VPS needs process isolation, hardware virtualization and a live hypervisor. Public cloud also needs containers and multiple regions."));Region(c);
            var stage=Row(c);foreach(int n in new[]{1,2,3})Button(stage,new[]{"IDC ¥80,000","VPS ¥180,000","IaaS ¥420,000"}[n-1],()=>S.ExpandCloud(f,region,n),S.CanExpandCloud(f,region,n) && g.GovernanceCash >= (n==1?80000:n==2?180000:420000));
            Line(c,string.Format(T("客户 {0:N0} · 实际负载 {1:P0} · 用电 {2:F1} MW · SLA ¥{3:N0}","Clients {0:N0} · Load {1:P0} · Power {2:F1} MW · SLA ¥{3:N0}"),S.CloudClients, S.CloudLoad, S.CloudMW, S.LastSla));c.AddChild(WorkspaceUi.Progress(S.CloudLoad));
            Line(c,string.Format(T("上月服务收入 ¥{0:N0} · 机房运营成本 ¥{1:N0}","Service revenue ¥{0:N0} · Operating cost ¥{1:N0}"),S.LastCloudSales, S.LastCloudCost));
            foreach(var order in S.HostingOrders)Line(c,string.Format(T("{0} · {1} 席 · 本月实收 ¥{2:N0} · 到期月 {3}","{0} · {1} seats · Received ¥{2:N0} · Expires in month {3}"),order.Tenant,order.Seats,order.LastPaid,order.Until));
            Number(c,T("超售 %","Overselling %"),100*S.Oversell,250,5,v=>{if(S.CloudStage<2)return false;S.Oversell=Math.Clamp(v/100,1,2.5);return true;});Number(c,T("租户折扣 %","Tenant discount %"),100*S.CloudDiscount,40,5,v=>{S.CloudDiscount=v/100;return true;});
            Button(c,T("中断服务并承担 SLA 赔付","Interrupt service and incur SLA damages"),()=>{S.DisruptionUntil=f.Month+1;return true;},S.CloudClients>0,true);
        }
        private void Legal(){var c=Card(T("专利与授权","Patents & licensing"));g.U08Legal(c,Draw); g.U08Privacy(c); var law=S.Find(EmpireKind.Legal);
            if (S.AntitrustDeadline >= 0) {
                Line(c,Loc.Tr("world_economy.antitrust.order") + " · " + (S.AntitrustDeadline - f.Month) + " " + T("剩余月数","Months pending"));
                Button(c,Loc.Tr("world_economy.antitrust.open"),()=>S.ApplyAntitrustRemedy(f,"license"),true,true);
                Button(c,Loc.Tr("world_economy.antitrust.divest"),()=>S.ApplyAntitrustRemedy(f,"divest"),true,true);
            }
            if (g.IndustryTech.License != null || g.IndustryTech.GenerationLicenses?.Count > 0)
                AddContractAutoRenew(c, campaign.RenewGenerationLicense, enabled => campaign.RenewGenerationLicense = enabled);
            Line(c,string.Format(T("组合厚度 {0:F2} · 已冻结担保金 ¥{1:N0} · 本月版税 ¥{2:N0}","Portfolio thickness {0:F2} · Bond escrow ¥{1:N0} · Royalties ¥{2:N0}"),S.Patents, S.Cases.Sum(x=>x.Bond), S.Royalty));
            if(law!=null) {if(!S.LegalTutor)Button(c,T("确认首次社区纠纷，采用精准维权","Resolve first community dispute and target commercial piracy"),()=>S.SetLegalRules(1,2,0));
                var attack=Row(c);Line(attack,T("专利策略","Patent litigation"));for(int i=0;i<3;i++){int n=i;Button(attack,new[]{T("关闭","Off"),T("仅薄弱方","Weak targets"),T("全体","All targets")}[i],()=>S.SetLegalRules(n,S.Community,S.Sep),S.Aggression!=i);}
                var comm=Row(c);Line(comm,T("社区政策","Community policy"));for(int i=0;i<4;i++){int n=i;Button(comm,new[]{T("二创自由","Allow fan works"),T("服务化","Offer services"),T("精准打击","Commercial piracy"),T("零容忍","Zero tolerance")}[i],()=>S.SetLegalRules(S.Aggression,n,S.Sep),S.Community!=i);}
                var sep=Row(c);Line(sep,"SEP / FRAND");for(int i=0;i<3;i++){int n=i;Button(sep,new[]{T("不主张","Waive fees"),T("2.5% 上限","2.5% cap"),T("超额要价","Demand excess")}[i],()=>S.SetLegalRules(S.Aggression,S.Community,n),S.Sep!=i && (i<2||!S.InjunctionBar));}}
            if(S.NpeDemandUntil>=f.Month)Button(c,T("接受一年专利许可","Accept twelve-month patent license") + " " + Loc.TrF("ui.monthly", S.NpeRoyalty),()=>S.SettleNpe(f),true,true);
            foreach(var peer in f.Opponents){Line(c,$"{peer.Id}   {T("估算专利厚度","Estimated patents")} {peer.Patents:F2} · {T("估算实业敞口","Estimated exposure")} {peer.Exposure:P0}");
                var suit = S.QuotePatentSuit(f,peer,false);
                var injunction = S.QuotePatentSuit(f,peer,true);
                string Quote(EmpirePatentSuitQuote q) => $" ¥{q.TotalDue:N0} · {q.MinMonths}–{q.MaxMonths} {T("剩余月数","Months pending")} · {q.WinProbability:P0}";
                var row = Row(c);
                Button(row,(suit.OutsideCounsel ? Loc.Tr("world_economy.legal.outside") : T("起诉","File suit"))+Quote(suit),()=>S.FileSuit(f,peer,false),suit.Eligible && f.LiquidCash >= suit.TotalDue,true,peer.Id);
                Button(row,T("申请禁令","Seek injunction")+Quote(injunction),()=>S.FileSuit(f,peer,true),
                    injunction.Eligible && f.LiquidCash >= injunction.TotalDue,true,peer.Id);
                if (peer.Npe) {
                    var review = S.QuotePatentReview(f,peer);
                    Button(row,T("专利复审","Patent review")+$" ¥{review.Fee:N0}",()=>S.ChallengeNpe(f,peer),
                        review.Eligible && f.LiquidCash >= review.Fee,true,peer.Id);
                }
            }
            foreach(var suit in S.Cases)Line(c,$"{suit.Target}   {T("剩余月数","Months pending")} {suit.Due-f.Month}   {T("担保金","Bond")} ¥{suit.Bond:N0}");
            // Wrapped controls in a flow otherwise advertise only a one-glyph minimum width.
            foreach (var row in c.GetChildren().OfType<HFlowContainer>())
                foreach (var control in row.GetChildren().OfType<Control>())
                {
                    string caption = control is Button button ? button.Text : ((Label)control).Text;
                    int fontSize = control.GetThemeFontSize("font_size");
                    float width = control.GetThemeFont("font").GetStringSize(caption, fontSize: fontSize).X;
                    if (control is Button)
                        width += control.GetThemeStylebox("normal").GetMinimumSize().X;
                    control.CustomMinimumSize = new(Mathf.Ceil(Mathf.Min(width + 2, fontSize * 18)), control.CustomMinimumSize.Y);
                }
        }
        private void World(){var c=Card(T("区域市场与供应","Regional markets & supply"));Region(c);var r=f.Rules.Regions.First(x=>x.Id==region);
            Line(c,string.Format(T("购买力 {0:F2} · 盗版率 {1:P0} · 工资指数 {2:F2} · 内存价格 ×{3:F2} · 关税管制风险 {4:P0}","Purchasing power {0:F2} · Piracy {1:P0} · Wages {2:F2} · Memory ×{3:F2} · Trade risk {4:P0}"),r.Power, r.Piracy, r.Labor, f.MemoryIndex(r.Id), f.TradeRisk(r.Id)));
            Line(c,$"TAM {EmpireState.Tam(r,f.Year):N0}    PUE {r.Pue:F2}    {S.FreeSitePower(r):N0} MW");
            if(S.Markets.TryGetValue(r.Id,out var m))for(int i=0;i<3;i++){Line(c,$"{new[]{T("主机","Console"),"PC",T("移动","Mobile")}[i]}  {T("装机","Installed")} {m.Installed[i]:N0}    {T("本月订单","Orders")} {m.Orders[i]:N0}");c.AddChild(WorkspaceUi.Progress(m.Installed[i]/EmpireState.Tam(r,f.Year)));}
            g.DrawRegionalPriceEditor(c, region, ok =>
            {
                if (ok) g._empireRevision++;
                feedback = Loc.Tr("development.distribution." + (ok ? "price_applied" : "price_stale"));
                Draw();
            });
            Button(c,S.RegionLock?T("开放跨区","Open imports"):T("启用锁区","Region-lock exports"),()=>g.SetDistributionLock(!S.RegionLock),S.RegionLock || !g.IndustryRivalAccessOrder);
            if(S.Find(EmpireKind.Fab) is {} fab){var row=Row(c);Line(row,T("设备投标 / 到货安装 · 投标价", "Bid / install on delivery · offer") + $" ¥{g.EquipmentReserve * 1.5:N0}");foreach(var cls in new[]{EmpireAssetClass.Shell,EmpireAssetClass.Equipment,EmpireAssetClass.Packaging})Button(row,cls switch{EmpireAssetClass.Shell=>T("厂房 ¥800,000","Shell ¥800,000"),EmpireAssetClass.Equipment=>T("机台 ¥500,000","Tool ¥500,000"),_=>T("封装 ¥180,000","Packaging ¥180,000")},()=>S.BuyPlant(f,fab,cls,region));}
            if (S.Defect >= 0) g.U06Service(c,g.HardwareDefectModel,() => Draw());
            var v=S.Value(f);var finance=Card(T("分部估值与授信","Segment valuation & credit"));Line(finance,string.Format(T("近十二月 EBITDA ¥{0:N0} · 利润 ¥{1:N0} · 账面净资产 ¥{2:N0} · 分部估值 ¥{3:N0}","Trailing EBITDA ¥{0:N0} · Profit ¥{1:N0} · Net assets ¥{2:N0} · SOTP ¥{3:N0}"),v.Ebitda, v.Profit, v.Nav, v.Value));
            string creditStatus=v.Stop?T("停贷","Lending suspended"):T("可贷","Eligible");
            Line(finance,string.Format(T("授信 ¥{0:N0} · 利率 {1:P1} · {2} · 欠付 ¥{3:N0}","Credit ¥{0:N0} · Interest {1:P1} · {2} · Arrears ¥{3:N0}"),v.Credit, v.Rate, creditStatus, S.Arrears));
            if(S.Books.LastOrDefault() is {} b)Line(finance,$"CapEx ¥{b.Capex:N0}    OpEx ¥{b.Opex:N0}    {T("折旧","Depreciation")} ¥{b.Depreciation:N0}");
            if (S.Books.LastOrDefault() is {} tax) {
                Line(finance,$"{Loc.Tr("world_economy.tax.income")} ¥{tax.IncomeTax:N2} · {Loc.Tr("world_economy.tax.customs")} ¥{tax.CustomsDuty:N2}");
                Line(finance,$"{Loc.Tr("world_economy.tax.paid")} ¥{tax.IncomeTaxPaid:N2} · {Loc.Tr("world_economy.tax.payable")} ¥{S.CorporateTaxPayable:N2}");
            }
            var cap=Row(finance);GovernanceButton(cap,T("上市与股东事务","Listing & shareholders"),g.ShowIssuerDesk);Button(cap,T("私有化要约","Take private")+$" ¥{g.EmpirePrivatizationPrice:N0}",g.EmpireGoPrivate,f.Listed && !g.CapitalControlled,true);
            if(f.Listed){Number(finance,T("薪资期权占比 %","Equity compensation %"),S.Sbc*100,60,5,v=>{if(S.OutstandingSbc==0&&S.Sbc==0)S.Strike=f.SharePrice;S.Sbc=v/100;return true;});Button(finance,T("支付现金留任奖","Pay retention bonuses"),()=>S.Retain(f),S.Strike>f.SharePrice&&f.Month>=S.RetentionUntil);}
            g.U08Offer(finance, Draw);
            if(S.BidUntil>=f.Month && !string.IsNullOrEmpty(S.Bidder))
                Line(finance,$"{T("要约收购方","Tender bidder")}   {S.Bidder}   ·   {T("要约对应公司估值","Offer equity valuation")} ¥{S.BidPrice:N0}   ·   {T("截止","Through")} {g.CalendarYearAt(S.BidUntil)}.{S.BidUntil%12+1:00}");
            if(S.BidUntil>=f.Month){Button(cap,T("稀释防御","Dilution defense"),()=>g.EmpireDefend(f,false),true,true);Button(cap,T("白衣骑士借款","White-knight loan"),()=>g.EmpireDefend(f,true),true,true);}
            if (g.CapitalControlled) {
                Line(finance, g.CapitalControlText());
                Button(cap,T("继续亲自经营","Continue managing operations"),()=>g.SetCapitalDelegation(false),g._issuer.DelegatedControl);
                Button(cap,T("交由事业部托管","Delegate division operations"),()=>g.SetCapitalDelegation(true),!g._issuer.DelegatedControl);
            }
            if(S.RescueDebt>0)Button(cap,T("偿还救助贷款","Repay rescue loan")+$" ¥{S.RescueDebt:N0}",()=>S.Repay(f));
            var report=Card(T("跨界巨头动向","Potential market entrants"));Line(report,string.Format(T("年化市场 ¥{0:N0} · 供应链成熟度 {1:P0} · 毛利率 {2:P0}","Annual market ¥{0:N0} · Supply maturity {1:P0} · Margin {2:P0}"),S.HardwareMarket, S.SupplyMaturity, S.MarketMargin));foreach(var e in f.Rules.Entrants){string status=g.MarketRivals.Entries.Contains(e.Legacy)?T("已入场","Operating"):S.EntryDue.ContainsKey(e.Key)?g.EntryDate(e.Key):e.Key==1?$"{g.Industry.Competitors.HighMarginMonths}/36 {T("个达标月","qualifying months")}":T("观察市场条件","Monitoring market conditions");Line(report,$"{e.Name}   {status}");}
        }
        private void History(){var c=Card(T("集团编年史","Group chronicle"));var levels=Row(c);foreach(var l in Enum.GetValues<EmpireSeverity>())Choice(levels,new[]{T("全部记录","All records"),T("简报与急电","Briefs and alerts"),T("仅急电","Urgent only")}[(int)l],()=>filter=l,filter==l);
            foreach(var n in S.History.AsEnumerable().Reverse().Where(n=>n.Level>=filter).Take(60))Line(c,g.EmpireNoticeText(n));
            if(!S.History.Any(n=>n.Level>=filter))Line(c,T("本级别暂无记录。","No records at this level."));
            GovernanceButton(c,T("打开产业档案室","Open industry archive"),()=>g.ShowIndustryDesk("archive"));
        }
    }
}
