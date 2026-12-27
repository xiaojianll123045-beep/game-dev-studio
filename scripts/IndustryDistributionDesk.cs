using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    private void DrawRegionalPriceEditor(Container card, string region, Action<bool> onSubmitted, string priceLabel = null)
    {
        card.AddChild(WorkspaceUi.Text(priceLabel ?? DistributionText("regional_price"), 13));
        var prices = WorkspaceUi.Actions();
        card.AddChild(prices);
        var percent = new SpinBox { Name = "RegionalPricePercent", MinValue = 40, MaxValue = 200, Step = .01,
            Value = RegionPrice(region) * 100, Suffix = "%" };
        StyleBusinessNumber(percent);
        prices.AddChild(percent);
        double quotedRatio = 0, protectionQuote = 0;
        var preview = WorkspaceUi.Text("", 13);
        preview.Name = "RegionalPriceProtectionQuote";
        var applyPrice = WorkspaceUi.ActionButton(Loc.Tr("ui.confirm"), () =>
            onSubmitted(SetDistributionPrice(region, quotedRatio, protectionQuote)));
        applyPrice.Name = "ApplyRegionalPrice";
        prices.AddChild(applyPrice);
        card.AddChild(preview);
        void UpdatePriceQuote()
        {
            quotedRatio = percent.Value / 100;
            protectionQuote = DistributionProtectionQuote(region, quotedRatio);
            var quote = PreviewHardwareRegionalPrice(region,quotedRatio);
            preview.Text = DistributionText("protection_quote", protectionQuote) + $" · {U06Text("floor")} {quote.Floor:P2} · {quote.Reason}";
            applyPrice.Disabled = !quote.Allowed || Math.Abs(quotedRatio - RegionPrice(region)) < .00001;
        }
        percent.ValueChanged += _ => UpdatePriceQuote();
        UpdatePriceQuote();
    }

    private static string DistributionTitle => BusinessText("外部市场与发行渠道","External markets and distribution");
    internal void AddIndustryDistributionEntry(Container parent)
    {
        if (!HasIndustryCampaign) return;
        var button = WorkspaceUi.ActionButton(DistributionTitle,ShowIndustryDistribution);
        button.Name = "OpenIndustryDistribution";
        parent.AddChild(button);
    }
    private static string ChannelCategoryName(string category) => Enum.TryParse<IndustryDevice>(category,out var form) ? HwChoice(form) : category;
    private static string DistributionRightsText(DistributionRights r) => r switch {
        DistributionRights.Exclusive => BusinessText("独占","Exclusive"), DistributionRights.Timed => DistributionText("timed"),
        _ => BusinessText("多平台","Multiplatform") };
    private static string DistributionText(string key, params object[] args) => Loc.TrF("development.distribution." + key, args);

    private static T DistributionPick<T>(Container parent, string label, T[] options, T selected, Func<T,string> title, Action<T> change)
    {
        parent.AddChild(WorkspaceUi.Text(label,13));
        var picker = new OptionButton { FitToLongestItem = false, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        foreach (var option in options) picker.AddItem(title(option));
        int index = Math.Max(0,Array.IndexOf(options,selected));
        picker.Select(index);
        picker.ItemSelected += i => change(options[(int)i]);
        parent.AddChild(picker);
        return options[index];
    }
    internal void ShowIndustryDistribution() => U02ShowDistribution(0);
    private void U02ShowDistribution(int initialPage, PlatformSdkTarget initialTarget = null)
    {
        if (!HasIndustryCampaign) return;
        var window = MakeWorkspaceWindow(DistributionTitle,new(850,650),new(420,320));
        IndustryWorkspaceTheme.Apply(window);
        var scroll = AddScroll(window);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        scroll.FollowFocus = true;
        var body = WorkspaceUi.Stack(); scroll.AddChild(body);
        string region = HomeRegion, item = "", signing = "", flagship = "", feedback = "";
        int device = 0, page = initialPage, month = -1, language = -1;
        double budget = 500;
        int exclusiveMonths = 12;
        bool autoExclusive = true;
        DistributionRights term = DistributionRights.Timed;
        var u02 = new U02DeskState { U02Target = initialTarget };
        void Act(bool result) { feedback = result ? BusinessText("已登记","Recorded") : BusinessText("条件已变化，请核对现金、权利与供货状态。","Check current cash, rights and supply."); Draw(); }
        void Button(Container box,string text,Action action,bool enabled=true) {
            var button = WorkspaceUi.ActionButton(text,action); button.Disabled = !enabled;
            button.AutowrapMode = TextServer.AutowrapMode.WordSmart; box.AddChild(button);
        }
        void Line(Container c,string text) => c.AddChild(WorkspaceUi.Text(text));
        void Draw() {
            month = GameMonth; language = Loc.CurrentLang;
            WorkspaceUi.Clear(body);
            var tabs = WorkspaceUi.Actions(); body.AddChild(tabs);
            var copy = StoredistText.Current;
            var labels = new[]{copy.Bids,copy.Lineup,copy.Ledger,U02Text("channels"),U02Text("platform")};
            for (int i = 0; i < labels.Length; i++) { int tab=i; Button(tabs,labels[i],()=>{page=tab;feedback="";Draw();},page!=i); tabs.GetChild(-1).Name = "U02Tab" + i; }
            var schools = FrontierSchools().Where(s=>s.Id is "store" or "value");
            Line(body,string.Join("    ·    ",schools.Select(s=>$"{(s.Id == "value" ? copy.ValueSchool : FrontierSchoolName(s.Id))} {s.Score:P0}")));
            if (feedback.Length > 0) Line(body,feedback);
            if (page == 4) U02Platform(body, u02, Draw, Act);
            else if (page == 3) U02Channels(body, Act);
            else if (page == 2) DrawDistributionLedger(body);
            else if (page == 1) {
                U02Commission(body, u02, Draw, Act);
                DrawStudioContracts();
                DrawFirstPartyPorts();
                DrawHandheldPromotion();
            } else DrawRegionalBids(copy);
        }
        void DrawStudioContracts() {
                var c = WorkspaceUi.Card(body);
                WorkspaceUi.Heading(c,BusinessText("第三方发售合约","Third-party release contracts"));
                term = DistributionPick(c,BusinessText("发行权","Distribution rights"),Enum.GetValues<DistributionRights>(),term,DistributionRightsText,r=>{term=r;Draw();});
                if (term == DistributionRights.Timed)
                {
                    exclusiveMonths = DistributionPick(c, DistributionText("timed"), IndustryDistributionTerms.ExclusiveMonths,
                        exclusiveMonths, months => $"{months} {Loc.Tr("devmenu.months_unit")}", months => { exclusiveMonths = months; Draw(); });
                    var renewal = new CheckBox { Name = "AutoRenewExclusive", Text = DistributionText("auto_exclusive"), ButtonPressed = autoExclusive };
                    Theme.StyleToggle(renewal);
                    renewal.Toggled += enabled => autoExclusive = enabled;
                    c.AddChild(renewal);
                }
                var offers = DistributionSignings(term, exclusiveMonths).ToArray();
                if (offers.Length == 0) Line(c,BusinessText("需要有玩家装机的自有平台和未绑定独占的第三方在研作品。","Requires an installed platform and a pending third-party release with available rights."));
                else {
                    string Key(DistributionSigning o) => o.Key + "/" + o.Platform.ProductId;
                    var offer = DistributionPick(c,BusinessText("作品、机型与签约金","Title, model and advance"),offers,offers.FirstOrDefault(o=>Key(o)==signing),
                        o=>$"{o.Title} · {o.Studio} → {o.Platform.Name}   ¥{o.Cost:N0}",o=>{signing=Key(o);Draw();});
                    signing=Key(offer);
                    Line(c,$"SDK {offer.Platform.Sdk:P0} · {BusinessText("装机","Installed")} {offer.Platform.Installed:N0} · {BusinessText("平台抽成","Fee")} {offer.Platform.Fee:P0}");
                    Button(c,BusinessText("签约并支付","Sign and pay"),()=>Act(SignDistributionTitle(offer.Key, offer.Platform.ProductId, term, exclusiveMonths, autoExclusive, offer.Cost)),_res.Money>=offer.Cost);
                }
                foreach(var pending in _competitor.UpcomingReleases.Where(t=>F05HasPaidSigning(t.studio,t.game) && t.game.Distribution?.Model?.ProductId > 0))
                    Line(c,pending.game.Name+" · "+StudioPlatformSummary(pending.game.Distribution));
                foreach (var (studio,game) in SignedStudioLibrary().Where(r=>r.Game.Distribution.Model.ProductId>0).OrderByDescending(r=>r.Game.ReleaseMonth)) {
                    var deal=game.Distribution;
                    var rights=IndustryDistributionMarket.Rights(deal.Exclusive,deal.Until,GameMonth);
                    Line(c,$"{game.Name} · {studio.Name} · {deal.Model.Name} · {DistributionRightsText(rights)} ×{KernelRules.CatalogWeights[(int)rights]:0.##} · {BusinessText("机型销量","Model copies")} {deal.ModelCopies:N0}");
                    if (rights != DistributionRights.Timed) continue;
                    string contract = DistributionRenewalKey(studio, game);
                    Line(c, TargetDate(deal.Until));
                    if (Channels.ExclusiveRenewals.TryGetValue(contract, out var signed))
                    {
                        var automatic = new CheckBox { Text = DistributionText("auto_exclusive") + $" · {signed.Months} {Loc.Tr("devmenu.months_unit")} · ¥{DistributionRenewalCost(game, signed.Months):N0}",
                            ButtonPressed = signed.Enabled, Disabled = IndustryRivalAccessOrder };
                        Theme.StyleToggle(automatic);
                        automatic.Toggled += enabled => Channels.ExclusiveRenewals[contract] = signed with { Enabled = enabled };
                        c.AddChild(automatic);
                    }
                    if (deal.Until - GameMonth < 3)
                    {
                        int renewalMonths = signed?.Months ?? exclusiveMonths;
                        int cost = DistributionRenewalCost(game, renewalMonths);
                        Button(c, DistributionText("renew") + $" · {renewalMonths} {Loc.Tr("devmenu.months_unit")} · ¥{cost:N0}",
                            () => Act(RenewDistributionTitle(studio, StudioTitleKey(studio.Name, game), renewalMonths, cost)),
                            !IndustryRivalAccessOrder && _res.Money >= cost);
                    }
                }
        }
        void DrawFirstPartyPorts() {
            var library = _devMgr.ReleasedGameSources().ToArray();
            var ported = DistributedSourcePorts(library);
            var originals = library.Where(g => g.PlatformTarget?.Own == true && OwnCatalogueTitle(g)).ToArray();
            if (originals.Length == 0) return;
            var c = WorkspaceUi.Card(body);
            WorkspaceUi.Heading(c,BusinessText("第一方阵容与移植", "First-party lineup and ports"));
                foreach (var title in originals) {
                    var rights = FirstPartyRights(title,ported.Contains(title));
                    Line(c,$"{title.Name} · {DistributionRightsText(rights)} ×{KernelRules.CatalogWeights[(int)rights]:0.##}");
                    if (!CanBookPcPort(title)) continue;
                    long cost = GameDevManager.GetPostReleaseCost(PostReleaseType.Port,title);
                    var row = WorkspaceUi.Actions(); c.AddChild(row);
                    Button(row,BusinessText("立即委托 PC 移植","Commission a PC port")+$" ¥{cost:N0}",()=>Act(BookDistributionPort(title,false)),_res.Money>=cost);
                    Button(row, DistributionText("timed") + $" · {exclusiveMonths} {Loc.Tr("devmenu.months_unit")} · ¥{cost:N0}",
                        () => Act(BookDistributionPort(title, true, exclusiveMonths)), _res.Money >= cost && !IndustryRivalAccessOrder);
                }
        }
        void DrawHandheldPromotion() {
                var blue=WorkspaceUi.Card(body); WorkspaceUi.Heading(blue,BusinessText("掌机与第一方护航作","Handheld and first-party flagship"));
                var devices=Hardware.Products.Where(p=>!p.Retired && p.Blueprint.Form==IndustryDevice.Handheld).ToArray();
                if(devices.Length==0) Line(blue,BusinessText("在硬件实验室立项掌机后可签护航作。","Commission a handheld in the hardware lab to select its flagship."));
                else {
                    var p=DistributionPick(blue,BusinessText("掌机","Handheld"),devices,devices.FirstOrDefault(p=>p.Id==device),p=>p.Name,p=>{device=p.Id;Draw();}); device=p.Id;
                    var works=_devMgr.ReleasedGameSources().Where(g=>OwnCatalogueTitle(g)&&ChannelCompatible(g,p)&&!FranchiseHoldsWork(g.PlatformCatalogId)).ToArray();
                    var q=HardwareQuote(p.Blueprint,HardwareEfficiency(p.Blueprint),p.CrossArchitecture);
                    var signed=ChannelFlagship(p,works);
                    Line(blue,$"BOM ¥{q.UnitBom:N0} · {q.Watts:N1} W · {BusinessText("良率","Yield")} {q.Yield:P0} · {BusinessText("当前护航","Current flagship")} {signed?.Name ?? "—"}");
                    if(works.Length>0){var g=DistributionPick(blue,BusinessText("兼容作品","Compatible release"),works,works.FirstOrDefault(x=>x.DesktopId==flagship),x=>x.Name,x=>{flagship=x.DesktopId;Draw();});flagship=g.DesktopId;
                        Button(blue,BusinessText("签护航推广","Book flagship promotion")+$" ¥600 · {BusinessText("性价比效用","Value utility")} +{BlueOceanAppeal(p,q,g):F2}",()=>Act(SetDistributionFlagship(p.Id,g.DesktopId)),g!=signed && _res.Money>=600);}
                    else Line(blue,BusinessText("等待自有兼容作品上市。","Awaiting a compatible first-party release."));
                }
                Button(blue,Loc.Tr("industry.tab.hardware"),()=>ShowIndustryDesk("hardware"),IndustryHardwareOpen);
        }
        void DrawRegionalBids(StoredistText copy) {
            var card=WorkspaceUi.Card(body); var areas=OpeningRegionalRules.Regions;
            var area=DistributionPick(card,copy.Outlet,areas,areas.FirstOrDefault(r=>r.Id==region),r=>
                DistributionRegionName(r.Id),r=>{region=r.Id;Draw();});
            region=area.Id;
            if (Empire.Markets.TryGetValue(region,out var hardware) && hardware.Books.LastOrDefault() is {} month) {
                Line(card,$"{TargetDate(month.Month)} · {BusinessText("硬件实售","Hardware sell-through")} {month.Sales.Sum():N0} · {BusinessText("其中换机","Of which replacements")} {month.Replacements.Sum():N1}");
                for (int form = 0; form < month.CrossRetirements.Length; form++) {
                    if (month.CrossRetirements[form] <= 0) continue;
                    var deviceForm = form == 0 ? IndustryDevice.Home : form == 1 ? IndustryDevice.Desktop : IndustryDevice.Handheld;
                    Line(card,$"{HwChoice(deviceForm)} · {BusinessText("跨形态替代","Cross-form retirements")} {month.CrossRetirements[form]:N1} · {BusinessText("期末保有量","Closing installed base")} {hardware.Installed[form]:N1}");
                }
                foreach (var model in hardware.Models.Where(m => m.Value.Owned >= .5).OrderByDescending(m => m.Value.Owned)) {
                    var p = Hardware.Products.FirstOrDefault(p => RivalHardwareId(p) == model.Key || EngineeringCutId(RivalHardwareId(p)) == model.Key);
                    string name = p == null ? null : p.Name + (model.Key == RivalHardwareId(p) ? "" : " / CUT");
                    if (name == null) {
                        int split = model.Key.LastIndexOf('/');
                        if (split < 0 || !int.TryParse(model.Key[(split+1)..],out int quarter)) continue;
                        var firm = MarketRivals.Firms.FirstOrDefault(f => "rival/" + IndustryReplay.StudioKey(f.Name) == model.Key[..split]);
                        if (firm == null) continue;
                        name = firm.Name + " · " + TargetDate(quarter*3);
                    }
                    var form = model.Value.Form == 0 ? IndustryDevice.Home : model.Value.Form == 1 ? IndustryDevice.Desktop : IndustryDevice.Handheld;
                    Line(card,$"{name} · {HwChoice(form)} · {BusinessText("装机份额","Installed share")} {model.Value.Owned / Math.Max(1,hardware.Installed[model.Value.Form]):P1} ({model.Value.Owned:N0})");
                }
            }
            Line(card,$"{BusinessText("区价","Regional price")} {RegionPrice(region):P0} · {BusinessText("外部数字渠道税","External digital fee")} {ExternalDistributionTax(area):P1} · {copy.Imports} {area.Gray:P0}");
            DrawRegionalPriceEditor(card, region, Act, copy.PriceLabel);
            DrawRegionalPublisherDeal(card, area, Act);
            Button(card,Empire.RegionLock?BusinessText("开放跨区销售","Allow cross-region sales"):copy.LockRegion,()=>Act(SetDistributionLock(!Empire.RegionLock)),Empire.RegionLock||!IndustryRivalAccessOrder);
            var listings=ChannelItems().Where(i=>i.Device?.Retired!=true).ToArray();
            if(listings.Length>0){var listing=DistributionPick(card,BusinessText("竞标品类与产品","Bid category and product"),listings,listings.FirstOrDefault(i=>i.Id==item),i=>$"{ChannelCategoryName(i.Category)} · {i.Name}",i=>{item=i.Id;Draw();});item=listing.Id;
                var opponent=DistributionOpponent(area,listing.Category);
                var pending=Channels.Bids.FirstOrDefault(b=>b.Region==region && b.Category==listing.Category);
                Line(card,$"{TargetDate(IndustryDistributionState.Deadline(GameMonth))} · {pending?.Rival ?? opponent.Name ?? BusinessText("当地经销商","Local dealer")} ¥{pending?.RivalBid ?? opponent.Offer:N0} · {BusinessText("预计每月订单","Monthly demand")} {RegionalOrders(area,listing):N0}");
                var standing = Channels.StandingBids.Find(b => b.Region == region && b.Category == listing.Category && b.Item == listing.Id);
                var amount = new SpinBox { Name = "RegionalInitialBid", MinValue = 1, MaxValue = 1_000_000, Step = 1,
                    Value = standing?.Initial ?? budget };
                amount.ValueChanged += value => budget = value;
                StyleBusinessNumber(amount);
                card.AddChild(amount);
                var automatic = new CheckBox { Name = "RegionalAutoBid", Text = DistributionText("auto_bid"), ButtonPressed = standing?.Enabled ?? true };
                Theme.StyleToggle(automatic);
                card.AddChild(automatic);
                Line(card, DistributionText("max_bid"));
                var maximum = new SpinBox { Name = "RegionalMaxBid", MinValue = 1, MaxValue = 1_000_000, Step = 1,
                    Value = standing?.Limit ?? Math.Min(1_000_000, Math.Max(budget, (double)(pending?.RivalBid ?? opponent.Offer) + 1)) };
                StyleBusinessNumber(maximum);
                card.AddChild(maximum);
                if (listing.Device != null) U02Bid(card, area, listing, pending, standing, amount, maximum, automatic, Act);
                else Button(card,pending==null?BusinessText("投季度渠道标","Bid for the quarter"):BusinessText("已投标","Bid submitted")+$" ¥{pending.Budget:N0}",
                    () => Act(BidDistribution(region, listing.Id, (int)amount.Value, automatic.ButtonPressed, (int)maximum.Value)), pending == null);
                if (listing.Device == null && (standing != null || pending != null))
                    Button(card, Loc.Tr("ui.confirm"), () => Act(SetStandingBid(region, listing.Category, listing.Id,
                        (int)amount.Value, (int)maximum.Value, automatic.ButtonPressed)));
                if (pending is { FinalOffer:true, Raised:false } && GameMonth == pending.Close-1 && pending.Item == listing.Id)
                    Button(card,BusinessText("提交第二轮加价","Raise final bid"),()=>Act(Channels.Raise(GameMonth,region,listing.Category,(int)amount.Value,_res.Money)));
            } else Line(card,copy.Requirements);
            var store=WorkspaceUi.Card(body); WorkspaceUi.Heading(store,copy.Store);
            Line(store,$"{copy.Accounts} {Distribution.Accounts:N0} · {copy.Fee} {Distribution.Fee}% · {copy.Commission} ¥{Distribution.LastFeeIncome:N0}");
            var regional = Channels.StoreSettlement(Channels.LastClose);
            if (regional.Commission>0 || regional.Bandwidth>0) Line(store,$"{BusinessText("区域渠道佣金／带宽支出","Regional commission / bandwidth cost")} ¥{regional.Commission:N0} / ¥{regional.Bandwidth:N0}");
            if (CommerceOperating("store") && Distribution.Platform == "open") Button(store,Channels.ExternalDigital ?
                BusinessText("改用自营商店分发","Distribute through own store") : BusinessText("改委托外部渠道","Use an external distributor"),()=>{Channels.ExternalDigital=!Channels.ExternalDigital;Draw();});
            Button(store,copy.StoreStrategy,()=>ShowIndustryDesk("commerce"));
        }
        Draw();
        var timer=new Timer {WaitTime=.7,Autostart=true};timer.Timeout+=()=>{if ((month!=GameMonth || language!=Loc.CurrentLang) && window.IsVisibleInTree() && !WorkspaceUi.HasPendingButtonPress(body))Draw();}; window.AddChild(timer);
    }
    private static string DistributionRegionName(string id)
    {
        if (EconomicRegionCatalog.IsActive(id) || id == "EM") return EconomicRegionCatalog.Label(id);
        var area = EmpireRules.Value.Regions.FirstOrDefault(r => r.Id == id);
        return area == null ? BusinessText("区域未记录","Region unrecorded") : BusinessText(area.Zh,area.En);
    }
    private void DrawDistributionLedger(Container parent)
    {
        var c=WorkspaceUi.Card(parent); var s=Channels;
        WorkspaceUi.Heading(c,BusinessText("渠道在库与到期回款","Dealer inventory and collections"));
        void Line(string text)=>c.AddChild(WorkspaceUi.Text(text));
        Line($"{BusinessText("应收","Receivables")} ¥{s.Invoices.Sum(i=>i.Amount):N0} · {BusinessText("累计收现","Collected")} ¥{s.Collections:N0} · {BusinessText("已付价保／待付","Price protection paid / due")} ¥{s.ProtectionPaid:N0} / ¥{s.ProtectionDue:N0}");
        Line(U02Text("ledger", s.Invoices.Where(i => i.Overdue).Sum(i => i.Amount), s.F13BadDebts.Sum(i => i.Amount), s.F13Wholesale.Sum(i => i.Revenue)));
        void Markdown(string maker, IndustryDistributionState book) {
            foreach (string region in IndustryDistributionState.Regions) {
                if (!book.MarkdownAccounts.TryGetValue(region,out var account)) continue;
                Line($"{maker} · {DistributionRegionName(region)} · {BusinessText("陈列补偿 · 渠道已收／待收","Markdown allowance · dealer received / due")} ¥{account.Received:N2} / ¥{account.Due:N2}");
            }
            foreach (var payment in book.MarkdownPayments.AsEnumerable().Reverse())
                Line($"{TargetDate(payment.Month)} · {maker} · {DistributionRegionName(payment.Region)} · {BusinessText("陈列补偿收款","Markdown allowance received")} ¥{payment.Amount:N2}");
        }
        Markdown(BusinessText("玩家","Player"), s);
        foreach (var firm in MarketRivals.Firms) {
            if (firm.Manufacturing?.Dealers is not {} dealers) continue;
            if (dealers.ProtectionPaid > 0 || dealers.ProtectionDue > 0)
                Line($"{firm.Name} · {BusinessText("已付价保／待付","Price protection paid / due")} ¥{dealers.ProtectionPaid:N2} / ¥{dealers.ProtectionDue:N2}");
            Markdown(firm.Name, dealers);
        }
        foreach (var model in Hardware.Products.Where(p=>p.FirstSale!=null && IndustryHardwareDesign.IsPlatform(p.Blueprint.Form) && !IndustryCommercialEdition(p.Blueprint)))
            Line($"{model.Name} · {BusinessText("软件跨区价差折损","Software royalty lost to regional pricing")} {DistributionSoftwareArbitrage(model):P2} · {BusinessText("软件盗版率","Software piracy")} {HardwareQuote(model.Blueprint,HardwareEfficiency(model.Blueprint),model.CrossArchitecture).Beta:P2}");
        foreach(var lot in s.Shelves.GroupBy(l=>(l.Device,l.Region)))Line($"{Hardware.Products.Find(p=>p.Id==lot.Key.Device)?.Name} · {DistributionRegionName(lot.Key.Region)} ×{lot.Sum(l=>l.Units):N0}");
        foreach(var due in s.Invoices.GroupBy(i=>(i.Due,i.Region)).OrderBy(g=>g.Key.Due))
            Line($"{TargetDate(due.Key.Due)} · {DistributionRegionName(due.Key.Region)} · {BusinessText("应收","Receivables")} ¥{due.Sum(i=>i.Amount):N0}");
        foreach(var payment in s.Payments.AsEnumerable().Reverse())
            Line($"{TargetDate(payment.Month)} · {DistributionRegionName(payment.Region)} · {BusinessText("已回款","Dealer payment")} ¥{payment.Amount:N0}");
        foreach(var b in s.Bids)Line($"{TargetDate(b.Close)} · {DistributionRegionName(b.Region)} · {ChannelCategoryName(b.Category)}   ¥{b.Budget:N0} · {BusinessText("待开标","Pending")}");
        foreach(var a in s.Awards.AsEnumerable().Reverse())Line($"{TargetDate(a.Bid.Close)} · {DistributionRegionName(a.Bid.Region)} · {ChannelCategoryName(a.Bid.Category)}   ¥{a.Bid.Budget:N0} / ¥{a.Bid.RivalBid:N0} · "+(a.Won?BusinessText("中标","Won"):a.Unfunded?BusinessText("资金不足","Unfunded"):BusinessText("落标","Lost")));
        foreach(var r in s.Receipts.AsEnumerable().Reverse())Line($"{TargetDate(r.Month)} · {DistributionRegionName(r.Region)} · {r.Name ?? r.Item}   ×{r.Units:N0} · {BusinessText("跨区","Imports")} {r.Gray:N0} {(r.Origin==null?"":DistributionRegionName(r.Origin))} · {BusinessText("价差损失","Lost premium")} ¥{r.LostPremium:N0} · {BusinessText("成交额／渠道税／当期净收","Gross / fee / net cash")} ¥{r.Gross:N0} / ¥{r.Tax:N0} / ¥{r.Cash:N0}");
    }
}
