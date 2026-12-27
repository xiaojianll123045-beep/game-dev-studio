using Godot;
using System;
using System.Linq;

public partial class GameManager
{
    private ScrollContainer _industryBoard;
    private Label _boardPeriod, _boardStudio, _boardCash, _boardProject, _boardProjectStatus, _boardNext;
    private ProgressBar _boardProgress;
    private GridContainer _engineeringMetrics;
    private Button[] _metricLinks;
    private Button _boardRename, _boardProduction, _boardContracts, _boardArchive, _boardLedger;
    private ulong _boardRefreshAt;
    private Button _desktopStart;
    private string _shownDesktopBrand;
    private string SuggestedStudioOsBrand
    {
        get
        {
            string name = Founder?.CompanyName?.Trim();
            if (string.IsNullOrEmpty(name)) name = DeskText("studio_default");
            if (name.Length > 29) name = name[..(char.IsHighSurrogate(name[28]) ? 28 : 29)].TrimEnd();
            return name + " OS";
        }
    }
    private string ActiveStudioOsBrand => HasIndustryCampaign && Industry.OperatingSystem is { UseDesktopBrand: true } os ? os.DesktopBrand : "";

    private void UpdateDesktopBrand()
    {
        if (!Alive(_desktopStart)) return;
        string name = ActiveStudioOsBrand;
        if (_shownDesktopBrand == name) return;
        _shownDesktopBrand = name;
        _desktopStart.Icon = name.Length > 0 ? StudioOsIdentity.Mark(name) : null;
        _desktopStart.TooltipText=Loc.TrF("campus_build.browse_actions",T("工作室工具","Studio tools"));
        _desktopStart.AccessibilityName = name.Length > 0 ? name + " · " + T("开始", "Start") : T("开始", "Start");
    }
    private CanvasLayer _industryFilterLayer;

    private void BuildIndustryDesktopBoard(ScrollContainer icons)
    {
        var board = new ScrollContainer { Name = "IndustryOperatingDesk", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            FollowFocus = true, MouseFilter = Control.MouseFilterEnum.Pass };
        _industryBoard = board;
        _wallpaper.AddChild(board);
        var stack = WorkspaceUi.Stack(UiTheme.Metric("gap_card"));
        board.AddChild(stack);
        int inset = UiTheme.Metric("pad_card_x");
        var header = StudioSurfaces.Section(stack, WorkspaceUi.Ink, inset);
        var mast = new HBoxContainer();
        mast.AddThemeConstantOverride("separation", UiTheme.Metric("gap"));
        header.AddChild(mast);
        mast.AddChild(new StudioBuildingMark());
        var identity = WorkspaceUi.Stack(UiTheme.Metric("gap_tight"));
        mast.AddChild(identity);
        _boardStudio = WorkspaceUi.Title("", WorkspaceUi.Paper, "title");
        _boardStudio.Name = "BoardStudioName";
        _boardStudio.MaxLinesVisible = 2;
        _boardStudio.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _boardStudio.MouseFilter = Control.MouseFilterEnum.Pass;
        identity.AddChild(_boardStudio);
        _boardPeriod = WorkspaceUi.Text("", UiTheme.Size("body"), StudioSurfaces.Mint);
        _boardPeriod.Name = "BoardPeriod";
        identity.AddChild(_boardPeriod);
        StudioVisualPresentation.Mount(identity, "company_profile");
        _boardRename = WorkspaceUi.ActionButton(Loc.Tr("menu.rename"), OpenStudioRenameDialog);
        _boardRename.Name = "RenameStudioButton";
        _boardRename.TooltipText = _boardRename.AccessibilityName = Loc.Tr("studio.rename.title");
        _boardRename.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        _boardRename.FocusMode = Control.FocusModeEnum.All;
        _boardRename.Disabled = !CanRenameStudio;
        mast.AddChild(_boardRename);
        StudioVisualPresentation.Mount(stack, "company_card");

        var project = StudioSurfaces.Section(stack, WorkspaceUi.Paper, inset, UiTheme.Color("rule"));
        _boardProject = WorkspaceUi.Title("");
        _boardProject.Name = "BoardProject";
        project.AddChild(_boardProject);
        var actions = WorkspaceUi.Actions();
        project.AddChild(actions);
        _boardProduction = WorkspaceUi.ActionButton("", () => OpenBriefAction(fromBusinessCenter: true), true);
        _boardProduction.Name = "IndustryProductionAction";
        _boardContracts = WorkspaceUi.ActionButton(Loc.Tr("hud.contracts"), () => { if (CanUseDeskWindows) ShowContractsPanel(); });
        _boardContracts.Name = "IndustryContractAction";
        actions.AddChild(_boardProduction);
        actions.AddChild(_boardContracts);
        _boardLedger = WorkspaceUi.ActionButton(DeskText("finance"), () => { if (CanUseDeskWindows) ShowFinancePanel(); });
        _boardLedger.Name = "DesktopCashbook";
        actions.AddChild(_boardLedger);
        _boardProjectStatus = WorkspaceUi.Text("", UiTheme.Size("body"), WorkspaceUi.Muted);
        project.AddChild(_boardProjectStatus);
        _boardProgress = WorkspaceUi.Progress(0);
        _boardProgress.Name = "BoardProgress";
        project.AddChild(_boardProgress);

        var balance = StudioSurfaces.Section(stack, WorkspaceUi.Soft, inset);
        var cashRow = new HBoxContainer();
        cashRow.AddThemeConstantOverride("separation", UiTheme.Metric("gap"));
        balance.AddChild(cashRow);
        var cashLabel = WorkspaceUi.Text(DeskText("cash"), UiTheme.Size("body"), WorkspaceUi.Muted);
        cashLabel.AutowrapMode = TextServer.AutowrapMode.Off;
        cashLabel.VerticalAlignment = VerticalAlignment.Center;
        cashRow.AddChild(cashLabel);
        _boardCash = WorkspaceUi.Title("", size: "section");
        _boardCash.Name = "BoardCash";
        _boardCash.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        cashRow.AddChild(_boardCash);
        _boardNext = WorkspaceUi.Text("", UiTheme.Size("body"), WorkspaceUi.Muted);
        balance.AddChild(_boardNext);
        _engineeringMetrics = new GridContainer { Name = "EngineeringReadout", Columns = 2, Visible = false };
        _engineeringMetrics.AddThemeConstantOverride("h_separation", 8);
        _engineeringMetrics.AddThemeConstantOverride("v_separation", 8);
        stack.AddChild(_engineeringMetrics);
        string[] sections = { "technology", "hardware", "crisis", "commerce", "governance" };
        _metricLinks = new Button[sections.Length];
        for (int i = 0; i < sections.Length; i++)
        {
            string section = sections[i];
            var link = WorkspaceUi.ActionButton("", () => { if (CanUseDeskWindows) ShowIndustryDesk(section); });
            link.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            link.Alignment = Loc.IsRTL ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            link.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            link.Name = "OpenIndustry_" + section;
            _metricLinks[i] = link;
            _engineeringMetrics.AddChild(link);
        }
        _boardArchive = WorkspaceUi.ActionButton(IndustryArchiveTitle, () => { if (CanUseDeskWindows) ShowIndustryDesk("archive"); });
        _boardArchive.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        stack.AddChild(_boardArchive);

        _boardRefreshAt = 0;
    }

    private void UpdateIndustryDesktopBoard()
    {
        if (!Alive(_industryBoard)) return;
        if (HasIndustryCampaign) RefreshCampusPresentation();
        _industryBoard.Visible = _dockPane==3;
        if (HasIndustryCampaign) UpdateIndustryDisplayFilter();
        if (!_industryBoard.Visible || Time.GetTicksMsec() < _boardRefreshAt) return;
        _boardRefreshAt = Time.GetTicksMsec() + 250;
        UpdateDesktopBrand();
        _boardStudio.Text = _boardStudio.TooltipText = Founder?.CompanyName ?? DeskText("studio_default");
        _boardRename.Disabled = !CanRenameStudio;
        _boardPeriod.Text = HasIndustryCampaign ? $"{IndustryYear:D4}   /   Q{GameMonth % 12 / 3 + 1}     ·     {Loc.Tr(IndustryGroupActive ? "industry.desktop.group" : "industry.desktop.independent")}" : StudioDate;
        _boardCash.Text = $"¥{_res.DisplayCash}";
        int review = IndustryPacingState.NextReview(GameMonth, OfficeCycle);
        _boardNext.Text = Loc.TrF("industry.desktop.review", CalendarYearAt(review), review % 12 + 1);
        _boardProject.Text = _briefTitle.Text;
        _boardProjectStatus.Text = _briefNote.Text;
        // The first-game note repeats the actions above. Keep project, release and work-order details inline.
        _boardProjectStatus.Visible = _focusProject != null || _briefBusinessAction != null || _devMgr.CompletedProjects.Count > 0;
        _boardProduction.TooltipText = _boardProjectStatus.Visible ? "" : _briefNote.Text;
        _boardProgress.Visible = _focusProject != null;
        if (_focusProject != null) _boardProgress.Value = Math.Clamp(_focusProject.DevProgress, 0, 1) * _boardProgress.MaxValue;
        _boardProduction.Text = _briefButton.Text;
        _boardContracts.Visible = ModAPI.IsFeatureEnabled(ModAPI.Features.OutsourceSystem);
        _boardArchive.Visible = HasIndustryCampaign && Industry.Milestones.Count > 1;
        _engineeringMetrics.Visible = HasIndustryCampaign && (Garage.Delivered || Garage.Released || IndustryHardwareOpen || IndustryTech.ActiveWallId.Length > 0);
        if (_engineeringMetrics.Visible)
        {
            _metricLinks[0].Text = TechText("metric.compute") + $"  {IndustryTech.EffectivePerformance:N1}";
            _metricLinks[1].Visible = IndustryHardwareOpen;
            var model = Hardware.Products.LastOrDefault(p => !p.Retired && (p.InventoryUnitBom > 0 || p.FirstShipmentBom > 0));
            double unitCost = model == null ? 0 : model.InventoryUnitBom > 0 ? model.InventoryUnitBom : model.FirstShipmentBom;
            _metricLinks[1].Text = TechText("metric.bom") + (model == null ? "  —" : $"  ¥{unitCost:N2}");
            _metricLinks[1].TooltipText = model?.Name ?? Loc.Tr("industry.tab.hardware");
            _metricLinks[2].Text = Loc.TrF("desk.debt", _res.TechDebt);
            _metricLinks[3].Text = Loc.Tr("industry.desktop.lock_in") + $"  {IndustryCommerceModel.LockIn(Distribution):P0}";
            _metricLinks[4].Visible = IndustryGovernanceOpen;
            _metricLinks[4].Text = Loc.Tr("industry.desktop.standing") + $"  {_devMgr.PlayerTrust:N0} / {Gov.EmployerStanding:N0}";
        }
    }

    private void OpenStudioRenameDialog()
    {
        if (!CanUseDeskWindows || !CanRenameStudio) return;
        var opener = _boardRename;
        var dialog = new ConfirmationDialog {
            Name = "RenameStudioDialog", Title = Loc.Tr("studio.rename.title"),
            OkButtonText = Loc.Tr("dlg.confirm"), CancelButtonText = Loc.Tr("dlg.cancel"),
            Transient = true, Exclusive = true, Borderless = true, Unresizable = true,
            Transparent = true, TransparentBg = true, WrapControls = false, DialogHideOnOk = false
        };
        opener.AddChild(dialog);
        IsAnyModalOpen = true;
        dialog.TreeExiting += () => IsAnyModalOpen = false;
        var form = WorkspaceUi.Stack();
        form.Name = "RenameStudioForm";
        dialog.AddChild(form);
        var heading = WorkspaceUi.Title(dialog.Title);
        heading.AutowrapMode = TextServer.AutowrapMode.Off;
        form.AddChild(heading);
        string caption = Loc.Tr("multiplayer.name");
        var fieldLabel = WorkspaceUi.Text(caption, UiTheme.Size("body"), WorkspaceUi.Muted);
        fieldLabel.AutowrapMode = TextServer.AutowrapMode.Off;
        form.AddChild(fieldLabel);
        // Keep the complete saved name editable, including names from before the current length limit.
        var input = new LineEdit { Name = "RenameStudioInput", Text = Founder.CompanyName, AccessibilityName = caption,
            SelectAllOnFocus = true, KeepEditingOnTextSubmit = true };
        StyleBusinessInput(input);
        form.AddChild(input);
        var error = WorkspaceUi.Text("", UiTheme.Size("body"), WorkspaceUi.Warn);
        error.Name = "RenameStudioError";
        error.AccessibilityLive = AccessibilityServer.AccessibilityLiveMode.Polite;
        form.AddChild(error);
        var confirm = dialog.GetOkButton();
        confirm.Name = "RenameStudioConfirm";
        WorkspaceUi.ButtonStyle(confirm, primary: true);
        var cancel = dialog.GetCancelButton();
        cancel.Name = "RenameStudioCancel";
        WorkspaceUi.ButtonStyle(cancel);
        void Close()
        {
            dialog.Hide();
            dialog.QueueFree();
            if (opener.IsVisibleInTree() && !opener.Disabled) opener.GrabFocus();
        }
        dialog.Canceled += Close;
        dialog.Confirmed += () => {
            if (dialog.IsQueuedForDeletion()) return;
            if (TryRenameStudio(input.Text)) { Close(); return; }
            error.Text = NormalizeStudioIdentityName(input.Text).Length == 0
                ? Loc.TrF("studio.identity.invalid_name", StudioIdentityNameLimit)
                : GlobalSettings.MultiplayerCareerSaves && OfficeNameTaken(input.Text, PlayerTechCompany)
                    ? StudioOfficeDesk.DuplicateCompanyName : Loc.Tr("save.write_failed");
            input.AccessibilityDescription = error.Text;
            input.GrabFocus();
        };
        input.TextChanged += _ => error.Text = input.AccessibilityDescription = "";
        dialog.RegisterTextEnter(input);
        dialog.PopupCenteredClamped(new Vector2I(440, 225), .92f);
        input.GrabFocus();
        input.SelectAll();
    }

    private void InstallIndustryDisplayFilter()
    {
        if (Alive(_industryFilterLayer)) return;
        _industryFilterLayer = new CanvasLayer { Name = "IndustryMonitor", Layer = 200, Visible = false };
        AddChild(_industryFilterLayer);
        var material = new ShaderMaterial { Shader = GD.Load<Shader>("res://assets/interface/industry_monitor.gdshader") };
        var screen = new ColorRect { MouseFilter = Control.MouseFilterEnum.Ignore, Material = material };
        _industryFilterLayer.AddChild(screen);
        screen.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
    }

    private void UpdateIndustryDisplayFilter()
    {
        _industryFilterLayer.Visible = GlobalSettings.CrtScanlines;
    }

    internal string OfficeCapacityNotice => Loc.Tr(HasIndustryCampaign ? "industry.desktop.capacity_hint" : "office.seats_full");

    private bool AddStarterGarageOffer(Container body, Action refresh)
    {
        if (!_roomMgr.InStarterGarage) return false;
        var space = WorkspaceUi.Text(Loc.TrF("campus.house.starter", _roomMgr.StarterGarageArea, _roomMgr.StarterGarageCapacity));
        space.Name = "StudioExpansionQuote";
        body.AddChild(space);
        AddCampusPresetOffer(body, refresh, starter: true);
        return true;
    }

    private void AddCampusPresetOffer(Container body, Action refresh, bool starter = false)
    {
        if (!HouseData.CanUpgrade(_roomMgr.CurrentTier)) return;
        var preset = HouseData.NextTier(_roomMgr.CurrentTier);
        var quote = CompanyCampusPreset(preset);
        var grid = StudioRoom.BuildGridSize(preset);
        WorkspaceUi.Heading(body, Loc.TrF("campus.house.offer", preset.Name()),
            Loc.TrF("campus.house.details", grid.X, grid.Y, quote.Seats, _roomMgr.CampusPresetRent(preset)));
        var move = WorkspaceUi.ActionButton(Loc.TrF("campus.house.move", quote.FitoutCost), () => {
            if (_roomMgr.MoveToBiggerHouse(preset)) refresh();
            else ShowToast(Loc.TrF("campus.house.offer", preset.Name()), Loc.Tr("garage.offer.failed"), DeskGold);
        }, primary: true);
        if (starter) move.Name = "BuyFirstOffice";
        move.Disabled = !_roomMgr.CanAffordCampusPreset(preset);
        body.AddChild(move);
        if (move.Disabled) body.AddChild(WorkspaceUi.Text(Loc.Tr("garage.offer.funds")));
    }

    private void ShowIndustryStaffCapacity()
    {
        var window = MakeWorkspaceWindow(Loc.Tr("industry.desktop.capacity"), new(530, 430), new(320, 250));
        window.Name = "StudioExpansionWindow";
        var scroll = AddScroll(window);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        scroll.FollowFocus = true;
        var body = WorkspaceUi.Stack();
        scroll.AddChild(body);
        void Draw()
        {
            WorkspaceUi.Clear(body);
            WorkspaceUi.Heading(body, _roomMgr.CurrentTier.Name(), Loc.TrF("industry.desktop.seats", _empMgr.Employees.Count, _roomMgr.TotalCapacity));
            var item = OfficeFurniture.Find(OfficeFurniture.WorkstationId);
            var seat = WorkspaceUi.ActionButton(Loc.TrF("industry.desktop.add_seat", item.Price), () => { _roomMgr.OrderIndustryWorkstation(); Draw(); }, true);
            seat.Disabled = _res.Money < item.Price || !_roomMgr.AvailableWorkstationCell().HasValue;
            body.AddChild(seat);
            var layout = WorkspaceUi.ActionButton(Loc.UiText("整理家具", "Arrange furniture"), () => { window.QueueFree(); OpenOfficePlan(); });
            layout.Name = "OpenOfficePlan";
            body.AddChild(layout);
            if (_roomMgr.InStarterGarage) AddConstructionPropertyEntries(body, HomeRegion);
            if (AddStarterGarageOffer(body, Draw)) return;
            AddCampusPresetOffer(body, Draw);
        }
        window.VisibilityChanged += () => { if (window.IsVisibleInTree()) Draw(); };
        Draw();
    }
}

public partial class RoomManager
{
    internal Vector2I? AvailableWorkstationCell()
    {
        var size = GridSize;
        for (int y = 0; y < size.Y; y++)
            for (int x = 0; x < size.X; x++)
                if (CanPlaceWorkstationAt(new(x, y))) return new Vector2I(x, y);
        return null;
    }

    internal bool OrderIndustryWorkstation() => AvailableWorkstationCell() is Vector2I cell &&
        PlaceFurniture(OfficeFurniture.WorkstationId, cell, 0);
}
