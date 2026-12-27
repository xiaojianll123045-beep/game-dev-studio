#if DEBUG
using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

public partial class UnitUiProbe
{
    private const string DirectoryFlag = "--directory";

    private async Task CheckDirectory()
    {
        GD.Print("UNIT_UI_SCOPE directory real Start app, company list rows and report permissions after month 1");
        try
        {
            await Check("directory real first monthly settlement", FirstClose);
            if (game.GameMonth == 1 && failures.Count == 0)
            {
                await Check("directory player identity and private report", DirectoryPlayer);
                await Check("directory rival identity and restricted report", DirectoryRival);
            }
            else GD.PrintErr("UNIT_UI_DIRECTORY_BLOCKED company reports require a committed first month");
        }
        finally { await CloseWindows(); }
        GD.Print($"UNIT_UI_DIRECTORY_RESULT checks={checks}/3 failures={failures.Count} [{string.Join(" | ", failures)}]");
        GetTree().Quit(failures.Count == 0 && checks == 3 ? 0 : 1);
    }

    private async Task DirectoryPlayer()
    {
        var sheet = await OpenDirectoryCompany(null);
        var report = await ExpandReport(sheet);
        var snapshot = game.GetDmUnitCompanySnapshot();
        Need(snapshot is { Month: 1 } && HasText(report, snapshot.Currency) &&
            HasText(report, Loc.Tr(FirmPrefix + "profit")) && HasText(report, Loc.Tr(FirmPrefix + "flow")),
            "the selected player entry exposes the committed finance report");
        await Capture("directory-player-report");
    }

    private async Task DirectoryRival()
    {
        var rival = game.UnitUiQaRival();
        Need(rival != null && game.GetDmUnitCompanySnapshot(IndustryReplay.StudioKey(rival.Name)) == null,
            "a real rival exists without a readable private snapshot");
        var sheet = await OpenDirectoryCompany(rival);
        await AssertRestrictedReport(sheet, "directory-rival-restricted");
    }

    private async Task<DragPanel> OpenDirectoryCompany(AIStudio rival)
    {
        string title = game.UnitUiQaDirectoryAppTitle();
        await LaunchDesktopApp(title, title, async () =>
        {
            await CoverageClick(() => FindCoverageControl<Button>(game, "DesktopStart"), "DesktopStart", resetScroll: false);
        }, start => CheckDirectoryDesktopMode(start, title, expectShortDesktop: rival == null));
        var filter = FindCoverageControl<CheckButton>(game, "CompanyHoldingsFilter");
        var directory = Ancestor<DragPanel>(filter);
        Need(Labels(directory).Any(label => label.Text == Loc.Tr("ui.company_list")) && !filter.ButtonPressed,
            "Start opens the unfiltered Companies directory");
        string key = rival?.Name ?? Loc.Tr("ui.your_company_unlisted");
        string identity = game.UnitUiQaDirectoryIdentity(rival);
        PanelContainer LocateRow() => directory.FindChildren("*", "PanelContainer", true, false).OfType<PanelContainer>()
            .Single(row => CoverageControlAlive(row) && row.HasMeta("company_key") && row.GetMeta("company_key").AsString() == key);
        var row = LocateRow();
        await Reveal(row);
        row = LocateRow();
        Need(HasText(row, identity), $"directory row {key} displays the expected brand {identity}");
        await Capture(rival == null ? "directory-player-row" : "directory-rival-row");
        await OpenDirectoryRow(LocateRow, key);

        companyWindow = game.FindChildren("CompanyDetail*", "", true, false).OfType<DragPanel>().Single(CoverageControlAlive);
        Need(FitsViewport(companyWindow), "the detail opened by the directory fits the viewport");
        var brand = Find<Control>(companyWindow, "CompanyBrandCard");
        Need(Labels(brand).Any(label => label.Text == identity), $"clicked row {key} opens the matching company {identity}");
        var metrics = Find<Control>(companyWindow, "CompanyDetailMetrics");
        string reputation = Loc.Tr(rival == null ? "comp.publisher_rep" : "ui.reputation");
        Need(Labels(metrics).Any(label => label.Text == reputation), "detail shows the expected player or rival identity layout");
        GD.Print($"UNIT_UI_DIRECTORY_DETAIL row={key} brand={identity} player={rival == null}");
        return companyWindow;
    }

    private async Task CheckDirectoryDesktopMode(DragPanel start, string title, bool expectShortDesktop)
    {
        CheckButton LocateToggle() => start.FindChildren("*", "CheckButton", true, false).OfType<CheckButton>()
            .Single(toggle => CoverageControlAlive(toggle) && toggle.Text == Loc.Tr("industry.era.full"));
        var toggle = LocateToggle();
        if (expectShortDesktop)
        {
            Need(!toggle.ButtonPressed && !DesktopAppResults(start, title).Any(),
                $"short desktop hides the {title} application from Start search");
            GD.Print($"UNIT_UI_DIRECTORY_START desktop=short app={title} matches=0");
            await Click(toggle);
            await Settle();
        }
        toggle = LocateToggle();
        Need(toggle.ButtonPressed && DesktopAppResults(start, title).Length == 1,
            $"full desktop reveals one {title} application in Start search");
        GD.Print($"UNIT_UI_DIRECTORY_START desktop=full app={title} matches=1");
    }

    private async Task OpenDirectoryRow(Func<PanelContainer> locate, string key)
    {
        var row = locate();
        var visible = VisibleArea(row);
        Need(visible.Size.X >= 12 && visible.Size.Y >= Box(row).Size.Y - 2, $"directory row {key} fits its scroll viewport");
        var point = visible.GetCenter();
        var viewport = GetViewport();
        using var motion = new InputEventMouseMotion { Position = point, GlobalPosition = point };
        viewport.PushInput(motion, true);
        await Frames(1);
        Need(locate() == row && viewport.GuiGetHoveredControl() == row, $"directory row {key} is the actual viewport hit target");
        int delivered = 0;
        void Observe(InputEvent input)
        {
            if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true }) delivered++;
        }
        row.GuiInput += Observe;
        ulong started = Time.GetTicksMsec();
        try
        {
            // The directory recognizes a double click as two left-button presses within 500 ms.
            for (int click = 0; click < 2; click++)
            {
                PushMouseButton(point, true);
                try { await Frames(1); }
                finally { PushMouseButton(point, false); }
                await Frames(1);
                if (click == 0)
                    Need(delivered == 1 && locate() == row && viewport.GuiGetHoveredControl() == row,
                        $"first click selects {key} and the row remains the hit target");
            }
        }
        finally
        {
            if (GodotObject.IsInstanceValid(row)) row.GuiInput -= Observe;
        }
        GD.Print($"UNIT_UI_DIRECTORY_ROW row={key} point={point} presses={delivered} elapsedMs={Time.GetTicksMsec() - started}");
        Need(delivered == 2, $"directory row {key} received both pointer presses");
        await Presented();
    }
}

public partial class GameManager
{
    internal string UnitUiQaDirectoryAppTitle() => _deskApps["company"].DisplayName;
    internal string UnitUiQaDirectoryIdentity(AIStudio studio) => BrandLines(DirectoryBrand(studio)).Primary;
}
#endif
