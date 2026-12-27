using System;
using System.Collections.Generic;
using System.Threading.Tasks;

public partial class GameManager
{
#if DEBUG
    private static readonly bool MonthPrefetchEnabled = !MonthTiming.UseBaseline && Environment.GetEnvironmentVariable("GDT_MONTH_PREFETCH") != "0";
#else
    private static readonly bool MonthPrefetchEnabled = Environment.GetEnvironmentVariable("GDT_MONTH_PREFETCH") != "0";
#endif

    private sealed record RivalBoardInputs(IndustryHardwareBlueprint Board, object Balance, IndustryHardwareLimits Limits,
        double Starts, double FoundryStarts, bool Cross, bool Risk, double Utilization, double Wear, double? Density,
        double FormatCost, double Restoration, (double Cpu, double Ram) Overhead)
    {
        internal IndustryHardwareDesign.BoardPhysics Calculate() => HardwareEngineeringBalance.WithQuoteBalance(Balance, () =>
            IndustryHardwareDesign.MeasureBoard(Board, Starts, Limits, Cross, false, FoundryStarts, Risk, Utilization, 0, 1,
                FormatCost, Wear, Density, Restoration, Overhead, 1));

        internal IndustryHardwareQuote Finish(IndustryHardwareBlueprint board, IndustryHardwareLimits limits,
            IndustryHardwareDesign.BoardPhysics physics, double memoryPrice) =>
            IndustryHardwareDesign.FinishQuote(board, limits, physics, 0, false, 0, memoryPrice, 1, FormatCost, Restoration);
    }

    private RivalBoardInputs CaptureRivalBoardInputs(IndustryRivalFirm firm, IndustryHardwareBlueprint board,
        IndustryHardwareLimits limits, IndustryHardwareProduct product, IndustryHardwareLine line, double grade, int month)
    {
        var book = firm.Manufacturing;
        int node = board.Process;
        // The workers receive the effective OS overhead and a detached board. Office builds
        // stay on the simulation thread because their part arrays and asset catalog are mutable.
        var overhead = HardwarePreloadOverhead(board) ?? IndustryOsKernelOverhead(board,
            HardwareEngineeringStack.Supported(board, board.Plugins), HardwareEngineeringStack.MemoryMb(board));
        var engineering = Industry.Hardware.Engineering;
        double? density = RivalTransferredDensity(firm, node, Industry.Technology.RivalDefects, engineering.RivalDensity);
        // Architecture is used by FinishQuote to price the guard, after the physical simulation.
        var physicsLimits = limits with { Architecture = 0 };
        return new(board with { Preload = null, Price = 0 }, HardwareEngineeringBalance.CaptureQuoteBalance(), physicsLimits,
            book?.WaferStarts.GetValueOrDefault(node) ?? 0, engineering.FoundryStarts.GetValueOrDefault(node),
            product?.CrossArchitecture == true, board.RiskProduction && (product == null || product.RiskUntil > month),
            book?.FabUtilization ?? 1, CourtD0(line), density, RivalFormatBomFactor(firm, board),
            grade, overhead);
    }

    private Dictionary<RivalPrefetchModel, RivalBoardInputs> CaptureRivalBoardForecast(int month,
        Dictionary<RivalPrefetchModel, int> companies)
    {
        var boards = new Dictionary<RivalPrefetchModel, RivalBoardInputs>();
        if (Industry.Rivals == null) return boards;
        foreach (var firm in Industry.Rivals.Firms) {
            if (firm.Manufacturing is not { Models.Count: > 0 } book) continue;
            // Unlike the live lookup, this read must never admit new company identities.
            int company = firm.Name == RivalPlayer ? 0 : Industry.CompanyRegister.Find(IndustryReplay.StudioKey(firm.Name));
            foreach (var product in book.Models) {
                var model = new RivalPrefetchModel(firm.Name, product.Id - 1);
                companies.TryAdd(model, company);
                if (Industry.Hardware?.Engineering == null || Industry.Technology == null || Industry.Crisis == null ||
                    product.LaunchMonth > month || product.Blueprint.OfficeBuild != null) continue;
                var line = firm.DivestedLines.Find(candidate => candidate.RetoolUntil <= month && candidate.Fits(product.Blueprint));
                var board = NormalizeChipBoard(product.Blueprint);
                boards.TryAdd(model, CaptureRivalBoardInputs(firm, board, RivalBoardLimits(firm, board), product, line,
                    product.TechRestorationGrade ?? 1, month));
            }
        }
        return boards;
    }

    private sealed record RivalBoardForecast(RivalBoardInputs Inputs, IndustryHardwareDesign.BoardPhysics Physics);

    private sealed class MonthPrefetch(int month, RivalCatalogInputs inputs, Dictionary<RivalPrefetchModel, int> companies,
        Dictionary<RivalPrefetchModel, RivalBoardInputs> boards)
    {
        internal int Month { get; } = month;
        internal Task<RivalCatalogForecast> Catalog { get; } = inputs == null ? Task.FromResult<RivalCatalogForecast>(null) :
            Task.Run(() => TryCalculate(() => RivalCatalogForecast.Calculate(inputs, companies)));
        internal Task<Dictionary<RivalPrefetchModel, RivalBoardForecast>> Boards { get; } = boards.Count == 0
            ? Task.FromResult<Dictionary<RivalPrefetchModel, RivalBoardForecast>>(null)
            : Task.Run(() => CalculateBoards(boards));

        private static Dictionary<RivalPrefetchModel, RivalBoardForecast> CalculateBoards(Dictionary<RivalPrefetchModel, RivalBoardInputs> boards)
        {
            var result = new Dictionary<RivalPrefetchModel, RivalBoardForecast>(boards.Count);
            foreach (var (model, board) in boards) {
                var forecast = TryCalculate(() => new RivalBoardForecast(board, board.Calculate()));
                if (forecast != null) result.Add(model, forecast);
            }
            return result;
        }
    }

    private IndustryCampaignData _monthPrefetchCareer;
    private MonthPrefetch _monthPrefetch;

    private static T TryCalculate<T>(Func<T> captureOrCalculate) where T : class
    {
        try { return captureOrCalculate(); }
        catch (Exception) {
            // Speculation can reach an input before it becomes valid. The live path still
            // performs the authoritative operation and reports its own errors.
            return null;
        }
    }

    private void PrepareNextMonthPrefetch()
    {
        if (!MonthPrefetchEnabled || !HasIndustryCampaign || !_careerInitialized || _closingMonth || _gameOver ||
            _careerQuitting || AcquisitionCareerStopped || TerminalDefault ||
            _devMgr == null || _competitor == null || GameMonth == int.MaxValue || Kernel.InFlight.HasValue || Kernel.Interrupted) return;
        int target = GameMonth + 1;
        if (ReferenceEquals(_monthPrefetchCareer, Industry) && _monthPrefetch?.Month == target) return;
        // Rapid jumps and reloads never build up a queue of speculative work.
        if (_monthPrefetch is { } old && (!old.Catalog.IsCompleted || !old.Boards.IsCompleted)) return;
        _ = OpeningModels(Industry);
        var companies = new Dictionary<RivalPrefetchModel, int>();
        var boards = TryCalculate(() => CaptureRivalBoardForecast(target, companies)) ?? new();
        var catalog = companies.Count > 0 ? TryCalculate(() => CaptureRivalCatalogInputs(target)) : null;
        _monthPrefetch = new MonthPrefetch(target, catalog, companies, boards);
        _monthPrefetchCareer = Industry;
    }

    private MonthPrefetch CurrentMonthPrefetch() =>
        _closingMonth && ReferenceEquals(_monthPrefetchCareer, Industry) && _monthPrefetch?.Month == GameMonth ? _monthPrefetch : null;

    private void ReleaseMonthPrefetch()
    {
        if (_monthPrefetch?.Month != GameMonth || !_monthPrefetch.Catalog.IsCompleted || !_monthPrefetch.Boards.IsCompleted) return;
        _monthPrefetch = null;
        _monthPrefetchCareer = null;
    }

#if DEBUG
    internal Action<int, string, int, string, string> MonthPrefetchObserved { get; set; }
    internal bool VerifyMonthPrefetchResults { get; set; }

    internal Task PrepareNextMonthPrefetchForDiagnostics()
    {
        PrepareNextMonthPrefetch();
        return ReferenceEquals(_monthPrefetchCareer, Industry) && _monthPrefetch is { } pending && pending.Month == GameMonth + 1
            ? Task.WhenAll(pending.Catalog, pending.Boards) : Task.CompletedTask;
    }
#endif

    [System.Diagnostics.Conditional("DEBUG")]
    private void ObserveMonthPrefetch(RivalPrefetchModel model, string stage, string result)
    {
#if DEBUG
        if (_closingMonth) MonthPrefetchObserved?.Invoke(GameMonth, model.Maker, model.Quarter, stage, result);
#endif
    }
}
