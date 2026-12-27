#if DEBUG
using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

// Real-mouse walkthrough of the legacy Industry OS laboratory (paginated UI) in an isolated 2010 opening.
// Only the opening is configured through GlobalSettings / SetCareerOpening; all flow actions are
// dispatched as mouse, wheel or keyboard input and verified through visible UI plus read-only state.
public partial class IndustryOsVisibilityProbe : Node
{
    private const string ScenePath = "res://dev_tests/industry_os_visibility/probe.tscn";
    private const ulong Seed = 198019;
    private const int OpeningYear = 2010;
    private const string Economy = "USA";
    private GameManager game;
    private string layout;
    private string checkpoint = "boot";
    private int selectedOption = -1;
    private Window Root => GetTree().Root;
    private static readonly BindingFlags NonPublic = BindingFlags.Instance | BindingFlags.NonPublic;
    private IndustryCampaignData Campaign => (IndustryCampaignData)typeof(GameManager).GetProperty("Industry", NonPublic).GetValue(game);
    private HardwareEngineeringState Eng => Campaign.Hardware.Engineering;
    private bool Compact => layout == "narrow";
    private float ViewportTarget => Compact ? 150 : 250;

    public override async void _Ready()
    {
        try
        {
            CheckIsolation();
            layout = OS.GetCmdlineUserArgs().Single(x => x is "narrow" or "wide");
            await Boot();
            await Entry();
            await DesignAndPagination();
            await Research();
            await ReleaseAndMaintain();
            Log($"PASS {layout}");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr($"INDUSTRY_OS_VISIBILITY FAIL {layout} checkpoint={checkpoint} {error}");
            if (Alive(game))
            {
                try { await Capture("failure"); } catch (Exception captureError) { GD.PrintErr(captureError.Message); }
            }
            GetTree().Quit(1);
        }
    }

    private void CheckIsolation()
    {
        Need(SceneFilePath == ScenePath && DisplayServer.GetName() != "headless" && SteamManager.QaIsolationActive && !SteamManager.Initialized,
            "isolated graphical Debug runner required");
        var profile = Path.GetFullPath(OS.GetEnvironment("APPDATA"));
        var cache = Path.GetFullPath(ProjectSettings.GlobalizePath("res://.godot"));
        var user = Path.GetFullPath(OS.GetUserDataDir());
        Need(string.Equals(Path.GetDirectoryName(profile), cache, StringComparison.OrdinalIgnoreCase) &&
            Path.GetFileName(profile).StartsWith("industry-os-visibility-qa-", StringComparison.Ordinal) &&
            user.StartsWith(profile + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
            StudioSaveLibrary.List().Count == 0, "fresh isolated profile required");
        Log($"PROFILE {user} mvid={typeof(GameManager).Module.ModuleVersionId}");
    }

    private async Task Boot()
    {
        GlobalSettings.EnsureLoaded();
        GlobalSettings.Language = 0;
        GlobalSettings.UIScale = 1;
        GlobalSettings.DisplayMode = 0;
        GlobalSettings.NewGame = GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
        GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.MultiplayerCareerSaves = false;
        GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
        GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
        GlobalSettings.CustomSavePath = "";
        Loc.Init();
        Loc.SetLang(0);
        var requested = layout == "narrow" ? new Vector2I(750, 500) : new Vector2I(1440, 900);
        GD.Seed(Seed);
        game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
        game.SetIndustryReplaySeed(Seed);
        string region = EconomicRegionCatalog.ForEconomy(Economy);
        game.SetCareerOpening(OpeningYear, region, WorldOpening.For(OpeningYear).Area(region).StandardCash, Economy);
        game.Founder.HasCreated = true;
        game.Founder.CompanyName = "OS 可见性回归工作室";
        game.Paused = true;
        await Frames(1);
        Root.AddChild(game);
        GetTree().CurrentScene = game;
        ulong bootStarted = Time.GetTicksMsec();
        await Until(() => Visible<Control>(game, "CompanySummary").Any(), "studio HUD built", 240_000);
        Log($"BOOT hudBuiltMs={Time.GetTicksMsec() - bootStarted}");
        game.SetStudioClockPaused(true);
        game.CloseAll();
        await Frames();
        if (Visible<Button>(game, "DeclineTutorial").FirstOrDefault() is { } decline) await Click(decline);
        Root.Mode = Window.ModeEnum.Windowed;
        Root.MinSize = new(640, 480);
        Root.Size = requested;
        if (layout == "narrow") Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        await Frames(18);
        game.Paused = true;
        await Frames(2);
        Need(game.Paused && game.GameMonth == 0, $"studio clock must be paused at the opening checkpoint, paused={game.Paused} month={game.GameMonth}");
        Need(Root.Size == requested && Loc.CurrentLangCode == "zh" && !SteamManager.Initialized,
            $"unexpected launch setup, got {Root.Size}, wanted {requested}");
        Log($"VIEW {layout} physical={Root.Size} logical={Root.GetVisibleRect()} scale={Root.ContentScaleMode} cash={game.ResMgr.Money} month={game.GameMonth} generation={typeof(GameManager).GetProperty("QualifiedHardwareGeneration", NonPublic).GetValue(game)}");
        await Capture("00-boot");
    }

    // ── 1. Real entry: desktop → business centre → development centre → OS laboratory ──
    private async Task Entry()
    {
        checkpoint = "desktop";
        var business = Visible<Button>(game, "IndustryProductionAction").SingleOrDefault();
        if (business == null)
        {
            var rail = Find<Control>(game, "CompanyRail");
            var drawer = Visible<Button>(rail).Single(b => b.Text == "经营中心");
            await Capture("01-desktop");
            await Click(drawer);
        }
        checkpoint = "business";
        await Until(() => Visible<Button>(game, "IndustryProductionAction").Any(), "business creates production action");
        business = Find<Button>(game, "IndustryProductionAction");
        Need(business.Text == "开发游戏", $"unexpected business action {business.Text}");
        await Reveal(business, Visible<ScrollContainer>(game, "IndustryOperatingDesk").Single());
        await Capture("02-business");
        await Click(business);
        checkpoint = "development-center";
        await Until(() => Visible<Button>(game, "DevelopmentNewProject").Any(), "development center new project");
        await Capture("03-development-center");
        var osButton = Visible<Button>(game).Last(b => b.Text == "操作系统");
        await Click(osButton);
        checkpoint = "os-lab";
        await Until(() => Top<Control>("OsProjectStageCard") != null, "OS lab stage card");
        await Frames(20);
        await Capture("04-design-pageA");
    }

    // ── 2. Page A: stage summary, details toggle, technical scheme, page round trip ──
    private async Task DesignAndPagination()
    {
        checkpoint = "design";
        await AssertLayout(firstScreen: true);
        await AssertStage("Design");
        await AssertTabs("Design");
        await AssertPageA();
        var detail = Top<ScrollContainer>("OsDetailScroll");
        float firstHeight = Box(detail).Size.Y;
        Log($"VIEWPORT_FIRST page=Design detailHeight={firstHeight} target={ViewportTarget}");
        Need(firstHeight >= ViewportTarget, $"first-entry OsDetailScroll height {firstHeight} is below the target {ViewportTarget}");
        var current = Top<Label>("OsStageCurrent");
        Need(current.Text.Contains("当前阶段：设计") && (Compact ? current.Text.Contains("OEM/开源条件") : current.Text.Contains("当前进度：")), $"unexpected design stage text: {current.Text}");
        var primary = Top<Button>("OsStagePrimaryAction");
        Need(primary.Text == "配置内核与插件", $"unexpected design primary action {primary.Text}");
        Need(primary.TooltipText.Contains("完成条件：") && primary.TooltipText.Contains("阻塞原因：") && primary.TooltipText.Contains("图形桌面工具包") && primary.TooltipText.Contains("下一步：") && primary.TooltipText.Contains("架构 2+"),
            $"primary tooltip carries completion, blocker, next step and hardware notice: {primary.TooltipText.Replace((char)10, ' ')}");
        Need(Top<Control>("OsStageCompletion") == null && Top<Control>("OsStageBlocker") == null && Top<Control>("OsStageNext") == null && Top<Control>("OsStageHardwareNotice") == null,
            "default stage summary is collapsed: no full completion/blocker/next/notice nodes");
        if (Compact) Need(Top<Control>("OsStageProgressBar") == null || !On(Top<Control>("OsStageProgressBar")), "compact default hides the progress bar");
        Log($"STAGE checkpoint=design current={current.Text} primary={primary.Text} tooltip={primary.TooltipText.Replace((char)10, ' ')}");
        await LogMetrics("collapsed-default");
        await Capture("05-design-pageA-collapsed");

        // The fixed primary action must not charge anything; it returns page A to the top.
        float cashBefore = game.ResMgr.Money;
        string stateBefore = StateSnapshot();
        await Click(primary);
        await Frames(8);
        detail = Top<ScrollContainer>("OsDetailScroll");
        Need(detail.ScrollVertical == 0, $"design primary returns the detail scroll to the top, got {detail.ScrollVertical}");
        Need(game.ResMgr.Money == cashBefore && Campaign.OperatingSystem.Release == null && StateSnapshot() == stateBefore, "design primary must not charge, publish or change state");
        var designTab = Top<Button>("OsPage_Design");
        var releaseTab = Top<Button>("OsPage_Release");
        Log($"PRIMARY design click scroll={detail.ScrollVertical} cashUnchanged={game.ResMgr.Money == cashBefore} designTabNull={designTab == null} designMeta={(designTab == null ? "null" : designTab.GetMeta("os_page_active").ToString())} releaseMeta={(releaseTab == null ? "null" : releaseTab.GetMeta("os_page_active").ToString())} designText={designTab?.Text} releaseText={releaseTab?.Text}");
        Need(TabActive("Design"), "design primary keeps page A active");

        await DetailsToggleCycle();

        // Real reference hardware selection through the opened OptionButton popup (keyboard opens/confirm the real popup).
        var picker = Top<OptionButton>("OsReferenceHardware");
        Need(picker.ItemCount > 1, "reference hardware options available");
        string beforeSummary = SummaryText();
        int option = picker.ItemCount - 1;
        selectedOption = option;
        string afterPickerText = picker.GetItemText(option);
        await SelectOption(picker, option);
        await Frames(8);
        picker = Top<OptionButton>("OsReferenceHardware");
        Need(picker.Selected == option, "selected reference hardware remains selected after redraw");
        string afterSummary = SummaryText();
        Log($"HARDWARE option={option}/{picker.ItemCount} text={picker.Text} summaryBefore={beforeSummary} summaryAfter={afterSummary}");
        Need(afterSummary.Contains("内核占用 CPU") && afterSummary.Contains("典型负载") && afterSummary.Contains("兼容机型"), "plan summary renders resources, typical load and compatibility");
        Need(picker.Text == afterPickerText, $"selected hardware is shown by the picker: {picker.Text}");
        Log($"SUMMARY_CHANGED changed={beforeSummary != afterSummary}");
        await Capture("06-scheme");

        var balanced = Visible<Button>(game).FirstOrDefault(b => b.Text.Contains("标准均衡内核"));
        var gui = Visible<Button>(game).FirstOrDefault(b => b.Text.Contains("开发图形桌面工具包"));
        Need(balanced != null && balanced.Disabled, "balanced kernel is disabled before preemption is enabled");
        Need(gui != null && gui.Disabled, "graphical toolkit is disabled without the hardware abstraction layer");
        Log($"DISABLED kernel={balanced.Text} tooltip={balanced.TooltipText.Replace((char)10, ' ')} gui={gui.Text} tooltip={gui.TooltipText.Replace((char)10, ' ')}");
        // Inspect the summary card inside the inner detail scroll using real wheel input only.
        await Reveal(() => Visible<Label>(game).FirstOrDefault(l => l.Text.StartsWith("方案摘要", StringComparison.Ordinal)), Top<ScrollContainer>("OsDetailScroll"), "OsPlanSummary-heading");
        await Frames(4);
        await Capture("07-summary");

        // ── Page round trip: A (scrolled) → B (scrolled) → A (scroll restored) → B (scroll restored) → A ──
        checkpoint = "pagination-design";
        var state0 = StateSnapshot();
        detail = Top<ScrollContainer>("OsDetailScroll");
        int scrollA = detail.ScrollVertical;
        Need(scrollA > 0, $"page A is scrolled before the round trip, got {scrollA}");
        Log($"PAGINATION_START state={state0} scrollA={scrollA}");
        await Click(Top<Button>("OsPage_Release"));
        await Frames(20);
        await AssertTabs("Release");
        await AssertPageB(expectResults: false);
        await Until(() => Top<OptionButton>("OsReferenceHardware") == null && Top<Control>("OsPlanSummary") == null, "page B replaces page A content");
        Need(Top<ScrollContainer>("OsDetailScroll").ScrollVertical == 0, $"page B starts at its own scroll position 0, got {Top<ScrollContainer>("OsDetailScroll").ScrollVertical}");
        Need(StateSnapshot() == state0, $"switching to page B preserves business state: before={state0} after={StateSnapshot()}");
        await Capture("08-pageB-before-release");
        var certifyTargets = Visible<Button>(game).Where(b => b.Text.StartsWith("认证 ", StringComparison.Ordinal)).ToArray();
        Need(certifyTargets.Length > 10, $"page B lists the OEM certification buttons: {certifyTargets.Length}");
        string certifyTargetName = certifyTargets[9].Name.ToString();
        await Reveal(() => Visible<Button>(game).FirstOrDefault(b => b.Name.ToString() == certifyTargetName), Top<ScrollContainer>("OsDetailScroll"), "certify-button-10");
        int scrollB = Top<ScrollContainer>("OsDetailScroll").ScrollVertical;
        Log($"PAGINATION_PAGEB scrollB={scrollB} state={StateSnapshot()}");
        Need(scrollB > 0, $"page B is scrolled before returning, got {scrollB}");
        await Click(Top<Button>("OsPage_Design"));
        await Frames(20);
        await AssertTabs("Design");
        await AssertPageA();
        await Until(() => Top<ScrollContainer>("OsDetailScroll").ScrollVertical == scrollA, $"page A scroll restored to {scrollA}, got {Top<ScrollContainer>("OsDetailScroll").ScrollVertical}");
        Need(StateSnapshot() == state0, $"switching back to page A preserves business state: before={state0} after={StateSnapshot()}");
        Need(Top<OptionButton>("OsReferenceHardware").Selected == option, "selected reference hardware survives the page round trip");
        Need(SummaryText() == afterSummary, $"plan summary unchanged after the page round trip: {SummaryText()}");
        Log($"PAGINATION_BACK_A scroll={Top<ScrollContainer>("OsDetailScroll").ScrollVertical} state={StateSnapshot()}");
        await Capture("09-pageA-restored");
        await Click(Top<Button>("OsPage_Release"));
        await Frames(20);
        await AssertTabs("Release");
        Need(Top<ScrollContainer>("OsDetailScroll").ScrollVertical == scrollB, $"page B scroll restored to {scrollB}, got {Top<ScrollContainer>("OsDetailScroll").ScrollVertical}");
        await Click(Top<Button>("OsPage_Design"));
        await Frames(20);
        await AssertTabs("Design");
        Need(Top<ScrollContainer>("OsDetailScroll").ScrollVertical == scrollA, $"page A scroll restored again to {scrollA}, got {Top<ScrollContainer>("OsDetailScroll").ScrollVertical}");
        Need(StateSnapshot() == state0, "business state unchanged after repeated page switches");

        // Expanded stage details survive page switches, then collapse again.
        checkpoint = "stage-details-pages";
        await Click(Top<Button>("OsStageDetailsToggle"));
        await Frames(20);
        Need(Top<Label>("OsStageCompletion") != null && Top<Label>("OsStageBlocker") != null, "expanded details visible on page A");
        await Click(Top<Button>("OsPage_Release"));
        await Frames(20);
        await AssertTabs("Release");
        Need(Top<Label>("OsStageCompletion") != null && Top<Label>("OsStageBlocker") != null && Top<Label>("OsStageNext") != null, "expanded stage details persist on page B");
        await Capture("10-pageB-expanded");
        await Click(Top<Button>("OsPage_Design"));
        await Frames(20);
        await AssertTabs("Design");
        Need(Top<Label>("OsStageCompletion") != null && Top<Label>("OsStageBlocker") != null, "expanded stage details persist back on page A");
        await Click(Top<Button>("OsStageDetailsToggle"));
        await Frames(20);
        Need(Top<Label>("OsStageCompletion") == null && Top<Label>("OsStageBlocker") == null, "details collapse again on page A");
        await LogMetrics("collapsed-after-page-cycle");
        Need(StateSnapshot() == state0, "details toggling and page switching leave business state unchanged");
    }

    private async Task DetailsToggleCycle()
    {
        checkpoint = "stage-details";
        var before = await LogMetrics("collapsed-before-toggle");
        var toggle = Top<Button>("OsStageDetailsToggle");
        Need(toggle != null && toggle.Text == "详情 ▾", $"details toggle collapsed caption: {toggle?.Text}");
        await Click(toggle);
        await Frames(20);
        var completion = Top<Label>("OsStageCompletion");
        var blocker = Top<Label>("OsStageBlocker");
        var next = Top<Label>("OsStageNext");
        var notice = Top<Label>("OsStageHardwareNotice");
        Need(completion != null && completion.Text.StartsWith("完成条件："), $"expanded completion text: {completion?.Text}");
        Need(blocker != null && blocker.Text.Contains("阻塞原因：") && blocker.Text.Contains("图形桌面工具包"), $"expanded blocker text: {blocker?.Text}");
        Need(next != null && next.Text.Contains("下一步："), $"expanded next step: {next?.Text}");
        Need(notice != null && notice.Text.Contains("架构 2+"), $"expanded hardware notice: {notice?.Text}");
        toggle = Top<Button>("OsStageDetailsToggle");
        Need(toggle.Text == "收起 ▴", $"expanded toggle caption: {toggle.Text}");
        var expanded = await LogMetrics("expanded");
        var windowRect = expanded.Window;
        Log($"EXPANDED_CLIP panelInsideWindow={windowRect.Grow(1).Encloses(expanded.Panel)} detailInsideWindow={windowRect.Grow(1).Encloses(expanded.Detail)} panelBottom={expanded.Panel.End.Y} windowBottom={windowRect.End.Y} detailBottom={expanded.Detail.End.Y} actionsHeight={expanded.Actions.Size.Y}");
        // If the expanded card no longer fits, the player has to scroll the outer IndustryChronicle page to reach its controls.
        bool expandedClipped = !windowRect.Grow(1).Encloses(expanded.Panel) || !Crop(Top<Button>("OsStageDetailsToggle"), out _);
        Log($"EXPANDED_NEEDS_OUTER_SCROLL clipped={expandedClipped}");
        if (expandedClipped)
        {
            await Reveal(() => Top<Button>("OsStageDetailsToggle"), OuterScroll(), "OsStageDetailsToggle-after-expand");
            await LogMetrics("expanded-after-outer-scroll");
        }
        await Target(Top<Button>("OsStageDetailsToggle"));
        await Target(Top<Button>("OsStagePrimaryAction"));
        await Capture("05b-stage-expanded");
        await Click(Top<Button>("OsStageDetailsToggle"));
        await Frames(20);
        await ScrollToTop(OuterScroll());
        await Frames(10);
        Need(Top<Label>("OsStageCompletion") == null && Top<Label>("OsStageBlocker") == null && Top<Label>("OsStageNext") == null && Top<Label>("OsStageHardwareNotice") == null, "collapse removes the full detail nodes again");
        Need(Top<Button>("OsStageDetailsToggle").Text == "详情 ▾", $"collapsed toggle caption after second click: {Top<Button>("OsStageDetailsToggle").Text}");
        var after = await LogMetrics("collapsed-after-toggle");
        Log($"TOGGLE_RESTORE detailBefore={before.Detail.Size.Y} detailExpanded={expanded.Detail.Size.Y} detailAfter={after.Detail.Size.Y} panelBefore={before.Panel.Size.Y} panelExpanded={expanded.Panel.Size.Y} panelAfter={after.Panel.Size.Y} actionsBefore={before.Actions.Size.Y} actionsExpanded={expanded.Actions.Size.Y} actionsAfter={after.Actions.Size.Y}");
        Need(Math.Abs(after.Detail.Size.Y - before.Detail.Size.Y) <= 1.5f, $"collapsing restores the detail viewport height: before={before.Detail.Size.Y} after={after.Detail.Size.Y}");
        Need(after.Detail.Size.Y >= ViewportTarget, $"after collapsing, detail height {after.Detail.Size.Y} is back at the target {ViewportTarget}");
        Need(Math.Abs(after.Panel.Size.Y - before.Panel.Size.Y) <= 1.5f, $"collapsing restores the stage card height: before={before.Panel.Size.Y} after={after.Panel.Size.Y}");
        Need(after.Window.Grow(1).Encloses(after.Detail) && after.Window.Grow(1).Encloses(after.Panel), "collapsed stage card and detail stay inside the window");
        await Capture("05c-stage-collapsed-again");
    }

    // ── 3. Research: real research-portfolio plan, month advance, due → researched feedback (page A) ──
    private async Task Research()
    {
        checkpoint = "research-start";
        await AssertTabs("Design");
        var detail = Top<ScrollContainer>("OsDetailScroll");
        var portfolioButton = Visible<Button>(game).Last(b => b.Text == "科研预算与主导团队");
        await Reveal(portfolioButton, detail);
        await Click(portfolioButton);
        await Until(() => Visible<Control>(game, "ResearchPortfolio").Any(), "research portfolio opens");
        await Frames(12);
        var section = Top<Control>("ResearchPortfolio");
        var outer = Ancestors(section).OfType<ScrollContainer>().Last();
        Log($"RESEARCH outer={outer.Name} rect={Box(outer)} section={Box(section)}");
        var budget = (LineEdit)await Reveal(() => Top<LineEdit>("ResearchBudgetValue"), outer, "ResearchBudgetValue");
        await Edit(budget, "200000");
        budget = Top<LineEdit>("ResearchBudgetValue");
        Log($"RESEARCH budget={budget.Text}");
        var leadsButton = (Button)await Reveal(() => Top<Button>("ResearchLeads_operating_systems"), outer, "ResearchLeads_operating_systems");
        await Click(leadsButton);
        await Frames(6);
        var leads = Visible<CheckBox>(game).Where(c => c.Name.ToString().StartsWith("ResearchLead_operating_systems_")).ToArray();
        Need(leads.Length > 0, "operating-systems research leads are offered");
        string leadName = (leads.FirstOrDefault(c => !c.Disabled) ?? leads[0]).Name.ToString();
        var lead = (CheckBox)await Reveal(() => Visible<CheckBox>(game).FirstOrDefault(c => c.Name.ToString() == leadName), outer, leadName);
        await Click(lead);
        await Frames(6);
        lead = Visible<CheckBox>(game).First(c => c.Name.ToString() == leadName);
        Need(lead.ButtonPressed, $"lead checkbox toggled by mouse: {lead.Text}");
        Log($"RESEARCH lead={lead.Text} pressed={lead.ButtonPressed}");
        var apply = (Button)await Reveal(() => Top<Button>("ApplyResearchPlan"), outer, "ApplyResearchPlan");
        await Capture("11-portfolio-plan");
        await Click(apply);
        await Frames(12);
        section = Top<Control>("ResearchPortfolio");
        var saved = Visible<Label>(section).FirstOrDefault(l => l.Text.Contains("科研计划已保存"));
        Need(saved != null, "real save reports the research plan saved");
        var forecast = Top<Label>("ResearchForecast_operating_systems");
        Log($"RESEARCH saved=true forecast={forecast.Text.Replace((char)10, ' ')}");
        await Capture("12-portfolio-saved");
        Need(Campaign.OperatingSystem.Release == null && Eng.ResearchDue < 0, "saving a plan does not publish or start research before month close");
        string stateBeforeReturn = StateSnapshot();
        // Back to the OS tab through the real navigation button: a fresh IndustryChronicle window opens on page A.
        var nav = Visible<Button>(game, "IndustrySection_os").Last();
        await Click(nav);
        await Until(() => Top<Control>("OsProjectStageCard") != null, "OS tab restored");
        await Frames(20);
        await AssertTabs("Design");
        await AssertPageA();
        Need(Top<OptionButton>("OsReferenceHardware").Selected == selectedOption, "reference hardware selection survives leaving to the research portfolio and returning");
        Need(StateSnapshot() == stateBeforeReturn, $"returning to the OS tab preserves business state: before={stateBeforeReturn} after={StateSnapshot()}");
        Log($"RETURN_FROM_PORTFOLIO page=Design tabs=ok state={StateSnapshot()}");
        int month = game.GameMonth;
        await Click(Find<Button>(game, "NextMonth"));
        await Until(() => game.GameMonth > month, "month advance settles through the real clock action", 150_000);
        await Frames(40);
        Log($"RESEARCH month={game.GameMonth} researchId={Eng.ResearchId} due={Eng.ResearchDue} researched={Eng.Researched} cash={game.ResMgr.Money}");
        Need(game.GameMonth == 1, $"one real NextMonth click advances exactly one month, got {game.GameMonth}");
        Need(Eng.ResearchId == "Timer" && Eng.ResearchDue > game.GameMonth, $"month close starts the Timer kernel research, got id={Eng.ResearchId} due={Eng.ResearchDue}");
        await Until(() => Top<Label>("OsStageCurrent")?.Text.Contains("当前阶段：研发") == true, "stage card refreshes to research", 15_000);
        await AssertLayout();
        await AssertStage("Research");
        await AssertTabs("Design");
        var current = Top<Label>("OsStageCurrent");
        Need(current.Text.Contains("当前阶段：研发") && (Compact ? current.Text.Contains("内核 0/10") && current.Text.Contains("研究 Timer") && current.Text.Contains("第 3 月") : current.Text.Contains("正在研究：") && current.Text.Contains("内核能力 0/10") && current.Text.Contains("第 3 月完成")), $"research progress names the node and due month: {current.Text}");
        var primary = Top<Button>("OsStagePrimaryAction");
        Need(primary.Text == "科研预算与主导团队", $"research primary opens the research portfolio: {primary.Text}");
        Need(primary.TooltipText.Contains("内核研究进行中"), $"research tooltip explains the wait: {primary.TooltipText.Replace((char)10, ' ')}");
        Need(Top<Control>("OsStageBlocker") == null, "research stage remains collapsed by default");
        await Capture("13-research");
        await AssertStageCardText("research");

        for (int i = 0; i < 4 && Eng.ResearchDue >= 0; i++)
        {
            month = game.GameMonth;
            await Click(Find<Button>(game, "NextMonth"));
            await Until(() => game.GameMonth > month, "next month advances", 150_000);
            await Frames(40);
            Log($"RESEARCH step month={game.GameMonth} researchId={Eng.ResearchId} due={Eng.ResearchDue} researched={Eng.Researched} cash={game.ResMgr.Money}");
        }
        Need(Eng.ResearchDue < 0 && Eng.Researched.HasFlag(HardwareEngineeringPlugin.Timer), "Timer research completes after the quoted months");
        await Frames(20);
        await Capture("14-research-complete");
        detail = Top<ScrollContainer>("OsDetailScroll");
        var node = Visible<Button>(game).FirstOrDefault(b => b.Text.StartsWith("协作式调度 · 程序轮流执行", StringComparison.Ordinal));
        Need(node != null, "researched Timer node renders as a button on page A");
        Log($"PLUGIN before text={node.Text} enabled={!node.Disabled}");
        Need(!node.Text.Contains("✓") && !node.Text.Contains("☑"), $"newly researched Timer is initially off: {node.Text}");
        await Reveal(node, detail);
        await Click(node);
        await Frames(8);
        node = Visible<Button>(game).First(b => b.Text.StartsWith("协作式调度 · 程序轮流执行", StringComparison.Ordinal));
        Need(node.Text.Contains("✓") || node.Text.Contains("☑"), $"mouse click enables the Timer plugin: {node.Text}");
        Log($"PLUGIN enabled text={node.Text} summary={SummaryText()}");
        await Capture("15-node-enabled");
    }

    // ── 4. Page B: release (embedded), settlement and maintenance result cards ──
    private async Task ReleaseAndMaintain()
    {
        checkpoint = "release";
        await AssertLayout();
        await AssertStage("Design");
        await AssertTabs("Design");
        await AssertPageA();
        var primary = Top<Button>("OsStagePrimaryAction");
        Need(primary.Text == "配置内核与插件", $"after research the guide returns to design until OEM is ready: {primary.Text}");
        Need(primary.TooltipText.Contains("图形桌面工具包"), $"after research the tooltip still names the missing toolkit: {primary.TooltipText.Replace((char)10, ' ')}");
        Need(Visible<Button>(game).All(b => b.Text != "设备内置" && b.Text != "OEM 预装授权" && b.Text != "免费开源内核"), "distribution modes are not on page A");
        Log($"STAGE checkpoint=after-research current={Top<Label>("OsStageCurrent").Text} primary={primary.Text} tooltip={primary.TooltipText.Replace((char)10, ' ')}");

        // Switch to page B through the real tab button.
        await Click(Top<Button>("OsPage_Release"));
        await Frames(20);
        await AssertTabs("Release");
        await AssertPageB(expectResults: false);
        await Until(() => Top<OptionButton>("OsReferenceHardware") == null && Top<Control>("OsPlanSummary") == null, "page B hides page A content");
        var detail = Top<ScrollContainer>("OsDetailScroll");
        var embedded = Visible<Button>(game).First(b => b.Text == "设备内置");
        Need(!embedded.Disabled, "embedded distribution is available for the monitor profile");
        var oem = Visible<Button>(game).First(b => b.Text == "OEM 预装授权");
        var open = Visible<Button>(game).First(b => b.Text == "免费开源内核");
        Need(oem.Disabled && open.Disabled, "OEM and open-source modes remain disabled without GUI/HAL/compiler conditions");
        Log($"MODES embedded={!embedded.Disabled} oem={!oem.Disabled} open={!open.Disabled}");
        await Reveal(embedded, detail);
        await Capture("16-release-options");
        float cash = game.ResMgr.Money;
        string stateBeforeRelease = StateSnapshot();
        await Click(embedded);
        await Until(() => Campaign.OperatingSystem.Release != null, "embedded release is created by the mouse click");
        await Frames(25);
        var release = Campaign.OperatingSystem.Release;
        var statement = Campaign.OperatingSystem.Statement;
        Need(release.Distribution == IndustryOsDistribution.Embedded && release.Revision == 1 && Math.Abs(cash - game.ResMgr.Money - 4800) < 1,
            $"embedded release r1 charges the quoted fee once: {cash} -> {game.ResMgr.Money}, rev={release.Revision}");
        Log($"RELEASE_STATE month={game.GameMonth} releaseMonth={release.Month} statementMonth={statement?.Month} cash={game.ResMgr.Money}");
        await Until(() => Top<Label>("OsStageCurrent")?.Text.Contains("当前阶段：发行") == true, "stage card stays on release until a post-release settlement", 15_000);
        await AssertLayout();
        await AssertStage("Release");
        await AssertTabs("Release");
        var current = Top<Label>("OsStageCurrent");
        Need(current.Text.Contains("当前阶段：发行") && current.Text.Contains("r1") && current.Text.Contains("等待首次发行后月结") && (Compact || current.Text.Contains("已发行 r1") && current.Text.Contains("设备内置")), $"release progress reports revision and waits for the first post-release settlement: {current.Text}");
        Need(statement != null && statement.Month == release.Month && game.GameMonth == release.Month, "the pre-release statement of the same month exists and must not be shown as a release result");
        primary = Top<Button>("OsStagePrimaryAction");
        Need(primary.Text == "查看发行与认证", $"release primary scrolls to distribution and certification: {primary.Text}");
        Need(primary.TooltipText.Contains("首次发行后月结后进入维护阶段"), $"release tooltip explains the next settlement: {primary.TooltipText.Replace((char)10, ' ')}");
        var results = Top<Control>("OsReleaseResults");
        Need(results != null, "release results card appears on page B");
        string resultText = ResultsText(results);
        Need(resultText.Contains("本月结果与维护") && resultText.Contains("已发行，等待首次发行后月结") && resultText.Contains("驱动认证") && !resultText.Contains("新增预装") && !resultText.Contains("存量设备"),
            $"results card waits for the first post-release settlement and hides the pre-release statement: {resultText}");
        Log($"RELEASE rev={release.Revision} dist={release.Distribution} fee={cash - game.ResMgr.Money} results={resultText}");
        var certifyStep = Top<Label>("OsStage_Certification");
        Need(!certifyStep.Text.StartsWith("✓") && certifyStep.Text.StartsWith("○"), $"certification is not ticked when nothing was certified: {certifyStep.Text}");
        var certifyNotice = game.FindChildren("OsCertificationUnavailableNotice", "", true, false).OfType<Label>().FirstOrDefault(Alive);
        var resultsCertNotice = game.FindChildren("OsResultsCertificationNotice", "", true, false).OfType<Label>().FirstOrDefault(Alive);
        Need(certifyNotice != null && certifyNotice.Text == "认证暂不可用：没有满足架构/插件条件的设备。", $"launch area explains why certification is unavailable: {certifyNotice?.Text}");
        Need(resultsCertNotice != null && resultsCertNotice.Text == certifyNotice.Text, $"results card repeats why certification is unavailable: {resultsCertNotice?.Text}");
        Log($"CERT_NOTICE launch={certifyNotice.Text} results={resultsCertNotice.Text} step={certifyStep.Text}");
        var certify = Visible<Button>(game).Where(b => b.Text.StartsWith("认证 ", StringComparison.Ordinal)).ToArray();
        Log($"CERTIFY_BUTTONS count={certify.Count()} enabled={certify.Count(b => !b.Disabled)} sample={(certify.FirstOrDefault()?.Text ?? "none")} tooltip={(certify.FirstOrDefault()?.TooltipText ?? "").Replace((char)10, ' ')}");
        Need(certify.All(b => b.Disabled), "no OEM certification target is available for the embedded release");
        // Primary on page B: showLaunch() → SwitchPage(1, true) scrolls the active page back to the top.
        await Click(primary);
        await Frames(15);
        detail = Top<ScrollContainer>("OsDetailScroll");
        Need(TabActive("Release") && detail.ScrollVertical == 0, $"release primary keeps page B active and returns it to the top: active={TabActive("Release")} scroll={detail.ScrollVertical}");
        await Capture("17-release-waiting");
        await Reveal(() => Visible<Label>(game).FirstOrDefault(l => l.Text == "本月结果与维护"), Top<ScrollContainer>("OsDetailScroll"), "OsReleaseResults-heading");
        await Capture("18-release-results");

        checkpoint = "maintenance";
        int month = game.GameMonth;
        await Click(Find<Button>(game, "NextMonth"));
        await Until(() => game.GameMonth > month, "settlement month advances", 150_000);
        await Frames(40);
        await Until(() => Top<Label>("OsStageCurrent")?.Text.Contains("当前阶段：维护") == true, "stage card refreshes to maintenance", 20_000);
        await AssertLayout();
        await AssertStage("Maintenance");
        // A month close refreshes the whole IndustryChronicle page: BuildIndustryOperatingSystem starts again with its
        // local page = 0, so record which page is active after the refresh and let the maintenance primary open page B.
        bool onBAfterMonth = TabActive("Release");
        Log($"MAINTENANCE_AFTER_MONTH page={(onBAfterMonth ? "Release" : "Design")} scroll={Top<ScrollContainer>("OsDetailScroll").ScrollVertical} state={StateSnapshot()}");
        if (onBAfterMonth) await AssertTabs("Release");
        else { await AssertTabs("Design"); await AssertPageA(); }
        current = Top<Label>("OsStageCurrent");
        Need(current.Text.Contains("当前阶段：维护") && current.Text.Contains("已结算至第 " + game.GameMonth + " 月") && current.Text.Contains("r1") && (Compact || current.Text.Contains("运行维护中")), $"maintenance progress reports settlement: {current.Text}");
        Need(Campaign.OperatingSystem.Statement?.Month == game.GameMonth, $"statement exists for the settled month {game.GameMonth}");
        primary = Top<Button>("OsStagePrimaryAction");
        Need(primary.Text == "查看维护与结算", $"maintenance primary reviews settlement: {primary.Text}");
        Need(primary.TooltipText.Contains("无；按现有月结规则持续维护"), $"maintenance tooltip is clear: {primary.TooltipText.Replace((char)10, ' ')}");
        // Primary on Maintenance maps to showLaunch → SwitchPage(1, true): page B at its top.
        await Click(primary);
        await Frames(20);
        await AssertTabs("Release");
        await AssertPageB(expectResults: true);
        detail = Top<ScrollContainer>("OsDetailScroll");
        Need(detail.ScrollVertical == 0, $"maintenance primary opens page B at its top, got {detail.ScrollVertical}");
        results = Top<Control>("OsReleaseResults");
        Need(results != null, "release results card persists in maintenance on page B");
        resultText = ResultsText(results);
        Need(resultText.Contains("本月结果与维护") && resultText.Contains("新增预装") && resultText.Contains("存量设备") && resultText.Contains("驱动认证") && !resultText.Contains("已发行，等待首次发行后月结"), $"results card after settlement shows the post-release statement: {resultText}");
        certifyStep = Top<Label>("OsStage_Certification");
        Need(!certifyStep.Text.StartsWith("✓") && certifyStep.Text.StartsWith("○"), $"certification stays unticked without a qualified target: {certifyStep.Text}");
        Log($"MAINTENANCE month={game.GameMonth} statementMonth={Campaign.OperatingSystem.Statement?.Month} results={resultText}");
        await Capture("19-maintenance-top");
        await Reveal(() => Visible<Label>(game).FirstOrDefault(l => l.Text == "本月结果与维护"), Top<ScrollContainer>("OsDetailScroll"), "OsReleaseResults-heading");
        await Capture("20-maintenance-results");

        // Page round trip in maintenance: state, stage card and results stay; each page restores its own scroll.
        checkpoint = "pagination-maintenance";
        string stateM = StateSnapshot();
        string currentM = Top<Label>("OsStageCurrent").Text;
        int scrollB2 = Top<ScrollContainer>("OsDetailScroll").ScrollVertical;
        Need(scrollB2 > 0, $"page B is scrolled before the maintenance round trip, got {scrollB2}");
        await Click(Top<Button>("OsPage_Design"));
        await Frames(20);
        await AssertTabs("Design");
        await AssertPageA();
        Need(Top<Label>("OsStageCurrent").Text == currentM, $"stage card text unchanged on page A: {Top<Label>("OsStageCurrent").Text}");
        Need(StateSnapshot() == stateM, $"switching to page A in maintenance preserves state: before={stateM} after={StateSnapshot()}");
        await Capture("21-maintenance-pageA");
        await Click(Top<Button>("OsPage_Release"));
        await Frames(20);
        await AssertTabs("Release");
        await Until(() => Top<ScrollContainer>("OsDetailScroll").ScrollVertical == scrollB2, $"page B scroll restored in maintenance to {scrollB2}, got {Top<ScrollContainer>("OsDetailScroll").ScrollVertical}");
        results = Top<Control>("OsReleaseResults");
        Need(results != null && ResultsText(results) == resultText, "results card identical after the maintenance page round trip");
        Need(StateSnapshot() == stateM, "business state unchanged after the maintenance page round trip");
        await Capture("22-maintenance-pageB");
        await AssertStageCardText("maintenance");
        Log($"CERTIFICATION_UNREACHED current={Top<Label>("OsStageCurrent").Text} certifyStep={Top<Label>("OsStage_Certification")?.Text} enabledCertifyButtons={Visible<Button>(game).Count(b => b.Text.StartsWith("认证 ", StringComparison.Ordinal) && !b.Disabled)}");
    }

    // ── Shared helpers ──
    private string StateSnapshot()
    {
        var s = Campaign.OperatingSystem;
        var e = Eng;
        return $"target={s.Target}|kernel={s.Kernel}|plugins={s.Plugins}|guiKit={s.GuiKit}|guiEnabled={s.GuiEnabled}|abi={e.Abi}|abiDepth={e.AbiDepth}|money={game.ResMgr.Money}|month={game.GameMonth}|release={s.Release?.Revision}/{s.Release?.Distribution}/{s.Release?.Month}|statement={s.Statement?.Month}|research={e.ResearchId}/{e.ResearchDue}";
    }

    private static string ResultsText(Control results) => string.Join(" | ", results.FindChildren("*", "Label", true, false).OfType<Label>().Select(l => l.Text.Replace((char)10, ' ')));

    private string SummaryText()
    {
        var card = Top<Control>("OsPlanSummary");
        Need(card != null, "OsPlanSummary exists");
        return string.Join(" | ", card.FindChildren("*", "Label", true, false).OfType<Label>().Where(On).Select(l => l.Text.Replace((char)10, ' ')));
    }

    private bool TabActive(string page) => Top<Button>("OsPage_" + page)?.GetMeta("os_page_active").AsBool() == true;

    private async Task AssertTabs(string expected)
    {
        var tabs = Top<Control>("OsPageTabs");
        Need(tabs != null, "OsPageTabs exists");
        var design = Top<Button>("OsPage_Design");
        var release = Top<Button>("OsPage_Release");
        Need(design != null && release != null, "both page tabs exist");
        Need(design.Text == "设计与研发" && release.Text == "发行与维护", $"tab captions: {design.Text} / {release.Text}");
        Need(Ancestors(tabs).OfType<Control>().Contains(Top<Control>("OsStageHeader")), "page tabs live inside OsStageHeader");
        bool da = design.GetMeta("os_page_active").AsBool(), ra = release.GetMeta("os_page_active").AsBool();
        Need(da == (expected == "Design") && ra == (expected == "Release") && da != ra, $"active tab meta: design={da} release={ra} expected={expected}");
        var dStyle = design.GetThemeStylebox("normal") as StyleBoxFlat;
        var rStyle = release.GetThemeStylebox("normal") as StyleBoxFlat;
        Need(dStyle != null && rStyle != null && dStyle.BgColor != rStyle.BgColor, "active and inactive tabs use different background styles");
        Log($"TABS active={expected} designActive={da} releaseActive={ra} designBg={dStyle.BgColor.ToHtml()} releaseBg={rStyle.BgColor.ToHtml()} rects=({Box(design)})({Box(release)})");
        await Task.CompletedTask;
    }

    private async Task AssertPageA()
    {
        Need(Top<OptionButton>("OsReferenceHardware") != null, "page A shows the lab reference hardware picker");
        Need(Top<Control>("OsPlanSummary") != null, "page A shows OsPlanSummary");
        Need(Visible<Button>(game).All(b => b.Text != "设备内置" && b.Text != "OEM 预装授权" && b.Text != "免费开源内核"), "page A does not show distribution modes");
        Need(Top<Control>("OsReleaseResults") == null, "page A does not show release results");
        Need(game.FindChildren("OsCertificationUnavailableNotice", "", true, false).OfType<Label>().All(l => !On(l)), "page A does not show certification controls");
        await Task.CompletedTask;
    }

    private async Task AssertPageB(bool expectResults)
    {
        Need(Top<OptionButton>("OsReferenceHardware") == null, "page B hides the lab picker");
        Need(Top<Control>("OsPlanSummary") == null, "page B hides OsPlanSummary");
        Need(Visible<Button>(game).Any(b => b.Text == "设备内置"), "page B shows distribution modes");
        Need(Visible<Label>(game).Any(l => l.Text.Contains("发行与驱动认证")), "page B shows the launch card heading");
        var certNotice = game.FindChildren("OsCertificationUnavailableNotice", "", true, false).OfType<Label>().FirstOrDefault(Alive);
        Need(certNotice != null, "page B shows the certification unavailable notice");
        Need((Top<Control>("OsReleaseResults") != null) == expectResults, $"page B results card presence expected {expectResults}");
        await Task.CompletedTask;
    }

    private async Task<(Rect2 Window, Rect2 Panel, Rect2 Card, Rect2 Actions, Rect2 Detail, int Scroll)> LogMetrics(string tag)
    {
        var detail = Top<ScrollContainer>("OsDetailScroll");
        Need(detail != null, "OsDetailScroll exists");
        var window = Ancestors(detail).OfType<DragPanel>().FirstOrDefault(w => w.Name == "IndustryChronicle") ?? Ancestors(detail).OfType<DragPanel>().First();
        var panel = Top<Control>("OsProjectStagePanel");
        var card = Top<Control>("OsProjectStageCard");
        var actions = Top<Control>("OsStageActions");
        var primary = Top<Button>("OsStagePrimaryAction");
        var toggle = Top<Button>("OsStageDetailsToggle");
        var windowRect = Box(window);
        var panelRect = Box(panel);
        var detailRect = Box(detail);
        Log($"METRICS {tag} window={windowRect} panel={panelRect} card={Box(card)} actions={Box(actions)} primary={Box(primary)} toggle={Box(toggle)} detail={detailRect} scroll={detail.ScrollVertical}");
        Log($"CLIP {tag} panelInsideWindow={windowRect.Grow(1).Encloses(panelRect)} detailInsideWindow={windowRect.Grow(1).Encloses(detailRect)} panelBottom={panelRect.End.Y} windowBottom={windowRect.End.Y} detailBottom={detailRect.End.Y} viewportBottom={Root.GetVisibleRect().End.Y}");
        await Task.CompletedTask;
        return (windowRect, panelRect, Box(card), Box(actions), detailRect, detail.ScrollVertical);
    }

    private async Task AssertStage(string phase)
    {
        var card = Top<Control>("OsProjectStageCard");
        Need(card != null, "stage card exists");
        var title = Top<Label>("OsStageTitle");
        Need(title.Text == "OS项目阶段", $"stage title: {title.Text}");
        var steps = Top<HBoxContainer>("OsStageSteps");
        var labels = steps.GetChildren().OfType<Label>().ToArray();
        Need(labels.Length == 5 && labels.Select(l => l.Name.ToString()).SequenceEqual(new[] { "OsStage_Design", "OsStage_Research", "OsStage_Certification", "OsStage_Release", "OsStage_Maintenance" }), "five stage labels present in order");
        float y = Box(labels[0]).Position.Y;
        Need(labels.All(l => Math.Abs(Box(l).Position.Y - y) < 1.5f), "stage steps stay on one horizontal row");
        Need(labels.Zip(labels.Skip(1)).All(pair => Box(pair.First).End.X <= Box(pair.Second).Position.X + .5f), "stage steps do not overlap");
        Need(Box(steps).Size.Y <= 40, $"steps row is a single line, height={Box(steps).Size.Y}");
        Need(Top<Label>("OsStage_" + phase).Text.StartsWith("● "), $"current step marker on {phase}: {Top<Label>("OsStage_" + phase).Text}");
        var primary = Top<Button>("OsStagePrimaryAction");
        Need(primary.Text.Length > 0 && Box(primary).Size.Y < 60 && Box(primary).Size.X > 120, $"primary action is a readable horizontal button: {primary.Text} {Box(primary)}");
        var toggle = Top<Button>("OsStageDetailsToggle");
        Need(toggle != null && (toggle.Text == "详情 ▾" || toggle.Text == "收起 ▴"), $"details toggle caption: {toggle?.Text}");
        await Target(primary);
        await Target(toggle);
        Log($"STEPS rect={Box(steps)} labels={string.Join(" | ", labels.Select(l => l.Text))} primaryRect={Box(primary)} primary={primary.Text} toggle={Box(toggle)}");
    }

    private async Task AssertLayout(bool firstScreen = false)
    {
        var detail = Top<ScrollContainer>("OsDetailScroll");
        Need(detail != null, "OsDetailScroll exists");
        var window = Ancestors(detail).OfType<DragPanel>().FirstOrDefault(w => w.Name == "IndustryChronicle") ?? Ancestors(detail).OfType<DragPanel>().First();
        Rect2 windowRect = Box(window);
        Rect2 detailRect = Box(detail);
        var rawPicker = Top<OptionButton>("OsReferenceHardware");
        Log($"LAYOUT_RAW window={windowRect} panel={Box(Top<Control>("OsProjectStagePanel"))} detail={detailRect} picker={(rawPicker == null ? "none" : Box(rawPicker).ToString())} steps={Box(Top<Control>("OsStageSteps"))} primary={Box(Top<Button>("OsStagePrimaryAction"))} toggle={Box(Top<Button>("OsStageDetailsToggle"))}");
        Need(windowRect.Grow(1).Encloses(detailRect), $"detail scroll is inside the IndustryChronicle window: detail={detailRect} window={windowRect}");
        Need(detailRect.Size.Y >= (firstScreen ? ViewportTarget : 30), $"detail scroll keeps a usable viewport, got {detailRect.Size.Y} (firstScreen={firstScreen})");
        Need(windowRect.Grow(1).Encloses(Box(Top<Control>("OsProjectStagePanel"))), $"stage panel is fully inside the window: {Box(Top<Control>("OsProjectStagePanel"))} window={windowRect}");
        var primary = Top<Button>("OsStagePrimaryAction");
        Need(primary != null && Crop(primary, out _), $"stage primary action is visible without scrolling: {(primary == null ? "missing" : Box(primary).ToString())}");
        var toggle = Top<Button>("OsStageDetailsToggle");
        Need(toggle != null && Crop(toggle, out _), $"details toggle is visible without scrolling: {(toggle == null ? "missing" : Box(toggle).ToString())}");
        var picker = Top<OptionButton>("OsReferenceHardware");
        if (firstScreen)
        {
            Need(picker != null && Crop(picker, out _), $"reference hardware control is visible without scrolling: {(picker == null ? "missing" : Box(picker).ToString())}");
            await Target(picker);
        }
        Log($"LAYOUT window={windowRect} panel={Box(Top<Control>("OsProjectStagePanel"))} detail={detailRect} scroll={detail.ScrollVertical} picker={(picker == null ? "missing" : Box(picker).ToString())} firstScreen={firstScreen}");
    }

    private async Task AssertStageCardText(string tag)
    {
        var primary = Top<Button>("OsStagePrimaryAction");
        string tip = primary.TooltipText;
        Log($"GUIDANCE checkpoint={tag} tooltip={tip.Replace((char)10, ' ')}");
        Need(tip.Contains("完成条件：") && tip.Contains("阻塞原因：") && tip.Contains("下一步："), "primary tooltip carries the complete completion/blocker/next explanation");
        await Task.CompletedTask;
    }

    // ── Input helpers: every interaction is real mouse / wheel / keyboard input ──
    private async Task Edit(LineEdit field, string value)
    {
        await Click(field);
        Need(field.HasFocus(), $"mouse focuses {field.Name}");
        foreach (bool down in new[] { true, false })
        {
            using var key = new InputEventKey { WindowId = Root.GetWindowId(), Keycode = Key.A, PhysicalKeycode = Key.A, Pressed = down, CtrlPressed = true };
            Input.ParseInputEvent(key);
        }
        Input.FlushBufferedEvents();
        foreach (bool down in new[] { true, false })
        {
            using var key = new InputEventKey { WindowId = Root.GetWindowId(), Keycode = Key.Backspace, PhysicalKeycode = Key.Backspace, Pressed = down };
            Input.ParseInputEvent(key);
        }
        Input.FlushBufferedEvents();
        foreach (char c in value)
        {
            foreach (bool down in new[] { true, false })
            {
                using var key = new InputEventKey { WindowId = Root.GetWindowId(), Keycode = Key.None, Pressed = down, Unicode = c };
                Input.ParseInputEvent(key);
            }
        }
        Input.FlushBufferedEvents();
        await Frames(2);
        await Until(() => field.Text == value, $"GUI text entry sets {field.Name} to {value}, got {field.Text}");
        Log($"EDIT node={field.Name} text={field.Text}");
    }

    // The OptionButton redraws the whole laboratory on ItemSelected, so the old instance is freed.
    // Focus it, open the real popup with the keyboard, walk the menu with arrow keys and confirm with Enter.
    private async Task SelectOption(OptionButton picker, int index)
    {
        string wantedText = picker.GetItemText(index);
        picker.GrabFocus();
        await Frames(3);
        // Enter (ui_accept) opens the popup. Space is deliberately not sent: the studio uses Space to toggle its clock.
        foreach (bool down in new[] { true, false })
        {
            using var key = new InputEventKey { WindowId = Root.GetWindowId(), Keycode = Key.Enter, PhysicalKeycode = Key.Enter, Pressed = down };
            Input.ParseInputEvent(key);
        }
        Input.FlushBufferedEvents();
        await Frames(4);
        Need(IsInstanceValid(picker) && picker.GetPopup().Visible, "Enter opens the reference hardware popup");
        var popup = picker.GetPopup();
        int guard = 0;
        while (popup.GetFocusedItem() != index && guard++ <= popup.ItemCount + 2)
        {
            Key direction = popup.GetFocusedItem() < index ? Key.Down : Key.Up;
            foreach (bool down in new[] { true, false })
            {
                using var key = new InputEventKey { WindowId = popup.GetWindowId(), Keycode = direction, PhysicalKeycode = direction, Pressed = down };
                Input.ParseInputEvent(key);
            }
            Input.FlushBufferedEvents();
            await Frames(1);
        }
        Need(popup.GetFocusedItem() == index, $"menu focus {popup.GetFocusedItem()} != {index}");
        foreach (bool down in new[] { true, false })
        {
            using var key = new InputEventKey { WindowId = popup.GetWindowId(), Keycode = Key.Enter, PhysicalKeycode = Key.Enter, Pressed = down };
            Input.ParseInputEvent(key);
        }
        Input.FlushBufferedEvents();
        await Frames(3);
        await Until(() => Top<OptionButton>("OsReferenceHardware") is { } now && now.Selected == index && now.Text == wantedText,
            $"picker selects option {index} {wantedText}, got {Top<OptionButton>("OsReferenceHardware")?.Selected} {Top<OptionButton>("OsReferenceHardware")?.Text}");
        Log($"SELECT node=OsReferenceHardware index={index} text={wantedText}");
    }

    private async Task Reveal(Control target, ScrollContainer scroll) => await Reveal(() => target, scroll, target.Name);

    // Resolves the control again if a periodic redraw replaced it while scrolling.
    private async Task<Control> Reveal(Func<Control> resolve, ScrollContainer scroll, string what)
    {
        Control target = resolve();
        for (int i = 0; i < 300; i++)
        {
            if (!Alive(target)) target = resolve();
            if (target == null) { await Frames(2); continue; }
            if (Crop(target, out _)) break;
            var area = Box(scroll);
            var wanted = Box(target);
            await Wheel(scroll, wanted.End.Y > area.End.Y ? MouseButton.WheelDown : MouseButton.WheelUp);
        }
        target = Alive(target) ? target : resolve();
        Need(target != null, $"wheel scrolling did not reveal {what}: missing");
        Need(Crop(target, out var reason), $"wheel scrolling did not reveal {what}: {reason}");
        Log($"WHEEL revealed node={what} scroll={scroll.Name} offset={scroll.ScrollHorizontal}/{scroll.ScrollVertical}");
        return target;
    }

    private ScrollContainer OuterScroll() => Ancestors(Top<ScrollContainer>("OsDetailScroll")).OfType<ScrollContainer>().First();

    private async Task ScrollToTop(ScrollContainer scroll)
    {
        for (int i = 0; i < 60 && scroll.ScrollVertical > 0; i++) await Wheel(scroll, MouseButton.WheelUp);
        await Frames(4);
        Log($"SCROLL_TOP node={scroll.Name} offset={scroll.ScrollVertical}");
    }

    private async Task Wheel(ScrollContainer scroll, MouseButton direction)
    {
        var point = Box(scroll).GetCenter();
        using var move = new InputEventMouseMotion { Position = point, GlobalPosition = point };
        Root.PushInput(move, true);
        await Frames(1);
        foreach (bool down in new[] { true, false })
        {
            using var wheel = new InputEventMouseButton { Position = point, GlobalPosition = point, Factor = 1, ButtonIndex = direction, Pressed = down };
            Root.PushInput(wheel, true);
        }
        await Frames(2);
    }

    private async Task Click(Control target)
    {
        Vector2 point = await Target(target);
        foreach (bool down in new[] { true, false })
        {
            using var click = new InputEventMouseButton { Position = point, GlobalPosition = point, Factor = 1,
                ButtonIndex = MouseButton.Left, ButtonMask = down ? MouseButtonMask.Left : 0, Pressed = down };
            Root.PushInput(click, true);
        }
        Log($"CLICK checkpoint={checkpoint} node={target.Name} xy={point}");
        await Frames();
    }

    private async Task<Vector2> Target(Control target)
    {
        Full(target);
        Need(target.GetViewport() == Root, $"unexpected viewport for {target.Name}");
        Need(target is not BaseButton { Disabled: true }, $"unexpected disabled target {target.Name}");
        var point = Box(target).GetCenter();
        using var move = new InputEventMouseMotion { Position = point, GlobalPosition = point };
        Root.PushInput(move, true);
        await Frames(1);
        var hovered = Root.GuiGetHoveredControl();
        Need(hovered == target || hovered != null && target.IsAncestorOf(hovered), $"{target.Name} at {point} is obstructed by {hovered?.Name}");
        Full(target);
        Log($"HIT checkpoint={checkpoint} node={target.Name} caption={(target as Button)?.Text} rect={Box(target)} xy={point} hit={hovered.Name}");
        return point;
    }

    private static void Full(Control control)
    {
        Need(Crop(control, out var reason), $"first-screen control {control?.Name}: {reason}");
        string scrolls = string.Join(",", Ancestors(control).OfType<ScrollContainer>().Select(s => $"{s.Name}={s.ScrollHorizontal}/{s.ScrollVertical}"));
        Log($"RECT node={control.Name} bounds={Box(control)} scrollParents=[{scrolls}]");
    }

    private static bool Crop(Control control, out string reason)
    {
        reason = "not visible";
        if (!On(control)) return false;
        Rect2 rect = Box(control);
        var view = control.GetViewport().GetVisibleRect();
        reason = $"rect={rect} viewport={view}";
        if (!rect.HasArea() || !view.Grow(.5f).Encloses(rect)) return false;
        foreach (var parent in Ancestors(control).OfType<Control>().Where(p => p.ClipContents || p is ScrollContainer))
        {
            var clip = Box(parent);
            if (parent is ScrollContainer scroll)
            {
                if (scroll.GetVScrollBar().IsVisibleInTree()) clip.Size -= new Vector2(scroll.GetVScrollBar().Size.X, 0);
                if (scroll.GetHScrollBar().IsVisibleInTree()) clip.Size -= new Vector2(0, scroll.GetHScrollBar().Size.Y);
            }
            if (clip.Grow(.5f).Encloses(rect)) continue;
            reason = $"rect={rect} clipped by {parent.Name} clip={clip}";
            return false;
        }
        return true;
    }

    private static Rect2 Box(Control control)
    {
        var transform = control.GetGlobalTransformWithCanvas();
        return new Rect2(transform.Origin, transform * control.Size - transform.Origin).Abs();
    }

    private async Task Capture(string label)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        string path = Path.Combine(OS.GetEnvironment("APPDATA"), label + ".png");
        var rendered = Root.GetTexture().GetImage();
        Need(rendered.SavePng(path) == Error.Ok, $"capture {path}");
        Log($"IMAGE {rendered.GetSize()} {path}");
    }

    private async Task Frames(int count = 5)
    {
        for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task Until(Func<bool> test, string detail, ulong timeout = 8000)
    {
        ulong end = Time.GetTicksMsec() + timeout;
        while (Time.GetTicksMsec() < end)
        {
            if (test()) return;
            await Frames(1);
        }
        throw new TimeoutException(detail);
    }

    private static IEnumerable<Node> Ancestors(Node node)
    {
        for (var parent = node.GetParent(); parent != null; parent = parent.GetParent()) yield return parent;
    }

    private static IEnumerable<T> Visible<T>(Node root, string name = "*") where T : Control =>
        root == null ? Enumerable.Empty<T>() : root.FindChildren(name, "", true, false).OfType<T>().Where(On);
    private static T Find<T>(Node root, string name) where T : Control => Visible<T>(root, name).Single();
    // Topmost live control with this name (a later workspace window may sit above an older one).
    private T Top<T>(string name) where T : Control => game.FindChildren(name, "", true, false).OfType<T>().Where(On).LastOrDefault();
    private static bool Alive(Node node) => IsInstanceValid(node) && !node.IsQueuedForDeletion();
    private static bool On(Control control) => Alive(control) && control.IsVisibleInTree();
    private static void Need(bool passed, string detail) { if (!passed) throw new InvalidOperationException(detail); }
    private static void Log(string text) => GD.Print("INDUSTRY_OS_VISIBILITY " + text);
}
#endif
