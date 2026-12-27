#if DEBUG
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;

public partial class EnterpriseLiveProbe : Node
{
    private const string Scene = "res://dev_tests/enterprise_live/enterprise_live.tscn";
    private const string Checkpoint = "user://enterprise-m1.json";
    private const string RetriedCheckpoint = "user://enterprise-retry-m2.json";
    private const string Economy = "USA";
    private const int NaturalYear = 1980;
    private const int SharedYear = 2000;
    private const ulong Seed = 198001;

    public override async void _Ready()
    {
        try
        {
            Check(SceneFilePath == Scene && SteamManager.QaIsolationActive && !SteamManager.Initialized &&
                DisplayServer.GetName() == "headless", "start the isolated Debug scene");
            Check(Guid.TryParse(OS.GetEnvironment("GDT_ENTERPRISE_LIVE_QA_MVID"), out var expected) &&
                expected == typeof(GameManager).Module.ModuleVersionId, "loaded assembly matches the launcher lock");
            string[] args = OS.GetCmdlineUserArgs();
            Check(args is ["natural"] or ["shared"] or ["closed"] or ["retry"] or ["retry1980"] or ["component-retry"],
                "specify natural, shared, closed, retry, retry1980 or component-retry");
            string scenario = args[0];
            if (scenario == "component-retry")
            {
                await RunComponentRetry();
                GD.Print($"ENTERPRISE_LIVE PASS {scenario}");
                GetTree().Quit(0);
                return;
            }
            string slot = StudioSaveLibrary.FullPath(Checkpoint);
            Check(!File.Exists(slot), "M1 checkpoint must start absent in the isolated profile");
            bool retry = scenario is "retry" or "retry1980";
            bool closed = scenario == "closed" || retry;
            var game = await StartCareer(scenario is "natural" or "retry1980" ? NaturalYear : SharedYear);
            int[] pair = scenario == "natural" ? [] : game.EnterpriseQaPreparePair();
            game.EnterpriseQaCloseMonth(1, pair, closed);
            if (scenario == "shared") game.EnterpriseQaVerifyShelfCache(pair);
            Check(game.EnterpriseQaSave(Checkpoint), "save the real M1 close");
            VerifyDurableBooks(game);
            if (closed) game.EnterpriseQaVerifyClosedSave(Checkpoint);
            string sha = SlotHash(slot);
            using var evidenceFiles = new EvidenceFiles(OS.GetUserDataDir());
            var first = game.EnterpriseQaCapture(evidenceFiles);
            var differences = new List<string>();
            var direct = Advance(observe: false);
            if (retry)
            {
                var directJournals = game.EnterpriseQaCaptureRetryJournals(pair);
                var directCash = game.EnterpriseQaReadRetryCash(pair[0]);
                Check(game.EnterpriseQaLoad(Checkpoint), "load the original M1 checkpoint for fault injection");
                Compare("retry loaded M1", first, game.EnterpriseQaCapture(evidenceFiles), differences);
                var openingJournals = game.EnterpriseQaCaptureRetryJournals(pair);
                long failedCash = game.EnterpriseQaFailAfterClosedAccounts(pair[0]);
                Check(failedCash != directCash, $"failed close must exercise a different cash cursor value, normal={directCash}, failed={failedCash}");
                Compare("retry rolled-back M1", first, game.EnterpriseQaCapture(evidenceFiles), differences);
                Check(game.EnterpriseQaCaptureRetryJournals(pair) == openingJournals, "rollback restores every captured cash voucher");
                var retried = Advance(observe: false);
                Compare("M2 normal / in-place retry", direct, retried, differences);
                Check(game.EnterpriseQaCaptureRetryJournals(pair) == directJournals, "normal and retried M2 have identical cash vouchers");
                string retrySlot = StudioSaveLibrary.FullPath(RetriedCheckpoint);
                Check(!File.Exists(retrySlot) && game.EnterpriseQaSave(RetriedCheckpoint), "save committed retry to a separate M2 slot");
                string retrySha = SlotHash(retrySlot);
                Check(game.EnterpriseQaLoad(RetriedCheckpoint) && game.GameMonth == 2 && game.Kernel.Month == 2,
                    "formally reload the committed retry M2");
                var loadedRetry = game.EnterpriseQaCapture(evidenceFiles);
                Compare("M2 in-place retry / committed reload", retried, loadedRetry, differences);
                Check(game.EnterpriseQaCaptureRetryJournals(pair) == directJournals,
                    "reloaded retry keeps the same cash vouchers as uninterrupted M2");
                Check(SlotHash(slot) == sha && SlotHash(retrySlot) == retrySha, "both committed slots retain their original bytes");
                GD.Print($"ENTERPRISE_LIVE RETRY RELOADED M2={loadedRetry.WorldHash} SAVE={retrySha}");
                GD.Print($"ENTERPRISE_LIVE RETRY failed_cash={failedCash} normal_cash={directCash} normal={direct.WorldHash} retry={retried.WorldHash}");
            }
            var silent = Replay(observe: false);
            var observed = Replay(observe: true);
            Compare("M2 direct / reloaded", direct, silent, differences);
            Compare("M2 reloaded / observed", silent, observed, differences);
            GD.Print($"ENTERPRISE_LIVE REPLAY {scenario} M1={first.WorldHash} M2_DIRECT={direct.WorldHash} M2_RELOADED={silent.WorldHash} M2_OBSERVED={observed.WorldHash} SAVE={sha}");
            Check(differences.Count == 0, string.Join(System.Environment.NewLine, differences));
            evidenceFiles.Dispose();
            GD.Print($"ENTERPRISE_LIVE PASS {scenario}");
            GetTree().Quit(0);

            Evidence Replay(bool observe)
            {
                Check(game.EnterpriseQaLoad(Checkpoint) && game.GameMonth == 1 && game.Kernel.Month == 1, "reload the same committed M1");
                Compare(observe ? "M1 load for observations" : "M1 load", first, game.EnterpriseQaCapture(evidenceFiles), differences);
                if (observe) Observe(game, pair, preview: true, differences, evidenceFiles);
                return Advance(observe);
            }

            Evidence Advance(bool observe)
            {
                game.EnterpriseQaCloseMonth(2, pair, closed);
                if (observe) Observe(game, pair, preview: false, differences, evidenceFiles);
                Check(SlotHash(slot) == sha, "load, observations and time commands preserve checkpoint bytes");
                return game.EnterpriseQaCapture(evidenceFiles);
            }
        }
        catch (Exception error)
        {
            GD.PrintErr($"ENTERPRISE_LIVE FAIL {error}");
            GetTree().Quit(1);
        }
    }

    private async Task<GameManager> StartCareer(int year, ulong seed = Seed)
    {
        GlobalSettings.EnsureLoaded();
        GlobalSettings.Language = 1;
        Loc.Init();
        GlobalSettings.NewGame = GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
        GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.MultiplayerCareerSaves = false;
        GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
        GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
        GD.Seed(seed);
        var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
        game.EnableIndustryHeadless();
        game.SetIndustryReplaySeed(seed);
        string region = EconomicRegionCatalog.ForEconomy(Economy);
        game.SetCareerOpening(year, region, WorldOpening.For(year).Area(region).StandardCash, Economy);
        game.Founder.HasCreated = true;
        game.Founder.CompanyName = "QA Enterprise Live";
        game.Paused = true;
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().Root.AddChild(game);
        GetTree().CurrentScene = game;
        for (int frame = 0; frame < 300 && (game.AnnualHistory == null || game.Engines.Count == 0); frame++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Check(game.HasIndustryCampaign && game.HasStudioClock && game.AnnualHistory != null && game.Engines.Count > 0 &&
            game.ReplayStreams?.Seed == seed && game.GameMonth == 0 && game.Kernel.Month == 0, "production M0 career");
        game.SetStudioClockPaused(true);
        game.SetProcess(false);
        game.CloseAll();
        return game;
    }

    private static void VerifyDurableBooks(GameManager game)
    {
        using var saved = SaveFileIO.Read(Checkpoint);
        var market = saved.RootElement.GetProperty("industryCampaign").GetProperty("Kernel").GetProperty("DynamicMarket");
        Check(market.GetProperty("Version").GetInt32() == DmCoreState.CurrentVersion, "M1 writes the enterprise market format");
        var enterprise = market.GetProperty("Enterprise");
        Check(enterprise.GetProperty("EffectiveMonth").GetInt32() == 1 &&
            enterprise.GetProperty("LastCommittedMonth").GetInt32() == 1 && !enterprise.TryGetProperty("Migration", out _),
            "M1 saves a new career enterprise block");
        var live = game.DynamicMarket.Enterprise;
        Check(enterprise.GetProperty("Units").GetProperty("Month").GetInt32() == 1 &&
            enterprise.GetProperty("Prefix").GetProperty("Receipts").EnumerateObject().Count() == live.Prefix.Receipts.Count &&
            enterprise.GetProperty("Risk").GetProperty("Receipts").EnumerateObject().Count() == live.Risk.Receipts.Count &&
            enterprise.GetProperty("Capacity").GetProperty("Investments").GetArrayLength() == live.Capacity.Investments.Count,
            "M1 persists units, prefix receipts, due receipts and capacity evidence");
    }

    private static void Observe(GameManager game, int[] pair, bool preview, List<string> differences, EvidenceFiles evidenceFiles)
    {
        var before = game.EnterpriseQaCapture(evidenceFiles);
        var units = game.ReadDmFirmUnits();
        Check(units?.Month == game.GameMonth, "read committed firm units");
        var rivalIds = pair.Length > 0 ? pair : units.Units.SelectMany(unit => unit.Members)
            .Concat(units.Independent.Where(row => row.CompanyId > 0).Select(row => row.CompanyId)).Take(2).ToArray();
        for (int i = 0; i < 3; i++)
        {
            Check(game.ReadDmFirmUnits()?.Month == game.GameMonth, "read committed firm units");
            _ = game.GetDmUnitCountrySnapshot(Economy);
            _ = game.GetDmUnitRegionSnapshot(EconomicRegionCatalog.ForEconomy(Economy));
            _ = game.GetDmUnitCompanySnapshot();
            _ = game.ReadCompanyOperations(0);
            foreach (int id in rivalIds.Reverse())
                Check(game.ReadCompanyOperations(id)?.Id == id, $"read the operating or archived company {id}");
            if (preview) Check(SaveFileIO.Inspect(Checkpoint, out _, out bool draft) && !draft, "inspect the committed save");
        }
        Compare($"M{game.GameMonth} before / after observations", before, game.EnterpriseQaCapture(evidenceFiles), differences);
    }

    internal sealed record Evidence(string WorldHash, string WorldPath, string Due, string EnterpriseBooks,
        string Companies, string OtherPath);

    internal sealed class EvidenceFiles : IDisposable
    {
        private readonly DirectoryInfo directory;
        private readonly List<string> files = new();
        private bool disposed;

        internal EvidenceFiles(string userDirectory) =>
            directory = Directory.CreateDirectory(Path.Combine(userDirectory, $"enterprise-evidence-{Guid.NewGuid():N}"));

        internal FileStream Create(out string path)
        {
            path = Path.Combine(directory.FullName, $"{files.Count}.json");
            var stream = new FileStream(path, FileMode.CreateNew, System.IO.FileAccess.Write, FileShare.None);
            files.Add(path);
            return stream;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            foreach (string path in files) File.Delete(path);
            directory.Delete();
        }
    }

    private static void Compare(string stage, Evidence left, Evidence right, List<string> differences)
    {
        CompareDomain("hard dues", left.Due, right.Due);
        CompareDomain("enterprise books", left.EnterpriseBooks, right.EnterpriseBooks);
        CompareDomain("individual company wallets and fees", left.Companies, right.Companies);
        CompareFileDomain("other world domains", left.OtherPath, right.OtherPath);
        if (left.WorldHash != right.WorldHash)
            CompareFileDomain($"world hash {left.WorldHash} -> {right.WorldHash}", left.WorldPath, right.WorldPath, worldHashChanged: true);

        void CompareDomain(string domain, string expected, string actual)
        {
            if (expected == actual) return;
            using var a = JsonDocument.Parse(expected);
            using var b = JsonDocument.Parse(actual);
            Report(domain, a.RootElement, b.RootElement);
        }

        void CompareFileDomain(string domain, string expected, string actual, bool worldHashChanged = false)
        {
            using var a = File.OpenRead(expected);
            using var b = File.OpenRead(actual);
            if (EqualBytes(a, b)) return;
            a.Position = b.Position = 0;
            using var expectedJson = JsonDocument.Parse(a);
            using var actualJson = JsonDocument.Parse(b);
            Report(domain, expectedJson.RootElement, actualJson.RootElement, worldHashChanged);
        }

        void Report(string domain, JsonElement expected, JsonElement actual, bool worldHashChanged = false)
        {
            string first = FirstDifference(expected, actual, "");
            if (first == null && worldHashChanged) first = "JSON differs in representation";
            if (first == null) return;
            string message = $"{stage} {domain} {first}";
            differences.Add(message);
            GD.PrintErr($"ENTERPRISE_LIVE DIFF {message}");
        }
    }

    private static bool EqualBytes(FileStream expected, FileStream actual)
    {
        if (expected.Length != actual.Length) return false;
        Span<byte> left = stackalloc byte[8192];
        Span<byte> right = stackalloc byte[8192];
        long remaining = expected.Length;
        while (remaining > 0)
        {
            int count = (int)Math.Min(remaining, left.Length);
            expected.ReadExactly(left[..count]);
            actual.ReadExactly(right[..count]);
            if (!left[..count].SequenceEqual(right[..count])) return false;
            remaining -= count;
        }
        return true;
    }

    private static string FirstDifference(JsonElement left, JsonElement right, string path)
    {
        if (left.ValueKind != right.ValueKind) return At(path, left.GetRawText(), right.GetRawText());
        if (left.ValueKind == JsonValueKind.Object)
        {
            var names = left.EnumerateObject().Select(row => row.Name).Union(right.EnumerateObject().Select(row => row.Name))
                .Order(StringComparer.Ordinal);
            foreach (string key in names)
            {
                string child = path + "/" + key.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal);
                bool hasLeft = left.TryGetProperty(key, out var a);
                bool hasRight = right.TryGetProperty(key, out var b);
                if (!hasLeft || !hasRight) return At(child, hasLeft ? a.GetRawText() : "<missing>", hasRight ? b.GetRawText() : "<missing>");
                if (FirstDifference(a, b, child) is { } diff) return diff;
            }
            return null;
        }
        if (left.ValueKind == JsonValueKind.Array)
        {
            int length = Math.Min(left.GetArrayLength(), right.GetArrayLength());
            for (int index = 0; index < length; index++)
                if (FirstDifference(left[index], right[index], $"{path}/{index}") is { } diff) return diff;
            return left.GetArrayLength() == right.GetArrayLength() ? null :
                At($"{path}/length", left.GetArrayLength().ToString(), right.GetArrayLength().ToString());
        }
        return left.GetRawText() == right.GetRawText() ? null : At(path, left.GetRawText(), right.GetRawText());

        static string At(string path, string previous, string current) =>
            $"{path} expected={Abbreviate(previous)} actual={Abbreviate(current)}";
        static string Abbreviate(string value) => value.Length <= 500 ? value : value[..500] + "…";
    }

    private static string SlotHash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    internal static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}

public partial class GameManager
{
    private const string EnterpriseQaAdminSource = "company_administration";
    private const string EnterpriseQaAdminTemplate = "company-administration";
    private const int EnterpriseQaRivalStaff = 44;

    internal sealed record EnterpriseQaCompanyBook(decimal Due, int VoucherCount);

    internal bool EnterpriseQaSave(string path) => SaveGame(path);
    internal bool EnterpriseQaLoad(string path) => LoadGame(path);

    internal int[] EnterpriseQaPreparePair()
    {
        EnterpriseLiveProbe.Check(GameMonth == 0 && Kernel.Month == 0, "set up only an isolated M0");
        var priorities = DmFirmFocusedRivals(1);
        var evidence = AnnualHistory.Snapshot.Firms.Where(firm => firm.Active && firm.RegisteredEconomyId != null &&
            !string.IsNullOrWhiteSpace(firm.RegistrationSource)).ToDictionary(firm => firm.Id, StringComparer.Ordinal);
        var candidates = Population.Active.Where(company => company.Id > 0 && company.Tier == CompetitorTier.Specialist &&
            company.Founded < 0 && company.ParentId < 0 && !company.InRestructuring &&
            company.Divisions.Count <= 1 && !priorities.Contains(company.Id))
            .Select(company => (Company: company, Studio: RivalStudio(company.Name),
                Evidence: evidence.GetValueOrDefault(Industry.CompanyRegister.Companies[company.Id - 1])))
            .Where(row => row.Evidence != null && row.Company.RegisteredOffice?.Region == row.Evidence.RegionId &&
                EconomicRegionCatalog.ForEconomy(row.Evidence.RegisteredEconomyId) == row.Evidence.RegionId &&
                row.Studio is { IsOperating: true, IsListed: false, IsAcquired: false, Audited: true } &&
                !ControlsCorporateStudio(row.Studio) &&
                GetCompanyFinance(row.Company.Id).Phase == CompanyFinancePhase.Healthy)
            .OrderBy(row => row.Company.Id)
            .GroupBy(row => DmFirmKey(row.Company, row.Evidence.RegisteredEconomyId, EnterpriseQaRivalStaff))
            .ToArray();
        var group = candidates.FirstOrDefault(rows => rows.Skip(1).Any());
        GD.Print($"ENTERPRISE_LIVE CANDIDATES year={CampaignStartYear} " + string.Join(" ", candidates.Select(rows =>
            $"{rows.Key.Economy}/{rows.Key.Industry}/{rows.Key.SizeBand}/{rows.Key.TechnologyBand}=" +
            string.Join(",", rows.Select(row => row.Company.Id)))));
        EnterpriseLiveProbe.Check(group != null, "M0 opening roster offers two same-key, evidenced operating specialists");
        int[] pair = group.Take(2).Select((row, i) =>
        {
            var studio = row.Studio;
            int id = row.Company.Id;
            studio.EmployeeCount = EnterpriseQaRivalStaff;
            LogLiquidity("before-funding");
            decimal payrollCost = (decimal)studio.MonthlyStaffCost;
            decimal senior = (studio.Payroll?.WageBalance ?? 0m) + (studio.Payroll?.RentBalance ?? 0m) +
                (studio.Payroll?.F19SocialInsuranceDue ?? 0m);
            decimal capital = senior + (studio.Payroll?.AdministrationDue ?? 0m) + RivalResearchDebtDue(studio) +
                decimal.Ceiling(payrollCost * 4m) + 2_000_000m + i * 1_000_000m;
            studio.PostCash((double)capital, StudioCashKind.Investment, "qa-enterprise-fixture", exact: capital);
            LogLiquidity("after-funding");
            if (senior > 0)
            {
                decimal before = studio.Wallet.Available;
                studio.PayStaffArrears();
                LogLiquidity("after-senior-payment");
                EnterpriseLiveProbe.Check(studio.SeniorPayrollDue == 0 && before - studio.Wallet.Available == senior,
                    $"QA company {id} pays its full opening senior arrears from its own wallet");
            }
            EnterpriseLiveProbe.Check(studio.SeniorPayrollDue == 0, $"QA company {id} has no senior arrears before freezing");
            EnterpriseLiveProbe.Check(RivalResearchAvailableCash(studio) > payrollCost,
                $"QA company {id} has sufficient free cash after payroll reserves and due debt");
            GD.Print($"ENTERPRISE_LIVE FIXTURE COMPANY id={row.Company.Id} annual={row.Evidence.Id} " +
                $"economy={row.Evidence.RegisteredEconomyId} region={row.Evidence.RegionId} source={row.Evidence.RegistrationSource}");
            return id;

            void LogLiquidity(string stage)
            {
                var payroll = studio.Payroll;
                GD.Print(FormattableString.Invariant($"ENTERPRISE_LIVE LIQUIDITY {stage} id={id} senior={studio.SeniorPayrollDue} wages={payroll?.WageBalance ?? 0m} rent={payroll?.RentBalance ?? 0m} insurance={payroll?.F19SocialInsuranceDue ?? 0m} admin={payroll?.AdministrationDue ?? 0m} wallet={studio.Wallet.Available} free={RivalResearchAvailableCash(studio)} staff_cost={studio.MonthlyStaffCost} reserve={(decimal)studio.MonthlyStaffCost * 3m} debt_due={RivalResearchDebtDue(studio)} annual_restricted={row.Evidence.RestrictedCash}"));
            }
        }).ToArray();
        var games = Empire.Find(EmpireKind.Games);
        games.Staff = games.Target = Math.Max(games.Staff, EnterpriseQaRivalStaff);
        GD.Print($"ENTERPRISE_LIVE FIXTURE key={group.Key} companies={string.Join(",", pair)} player_staff={CompanyRosterCount}");
        return pair;
    }

    internal Dictionary<int, EnterpriseQaCompanyBook> EnterpriseQaOpenCompanyBooks()
    {
        var books = new Dictionary<int, EnterpriseQaCompanyBook>
        {
            [0] = new(OperatingCompany.AdministrativeDue, _res.Cashbook.Count)
        };
        foreach (var company in Population.Active)
            if (company.Id > 0 && RivalStudio(company.Name) is { IsOperating: true, Audited: true } studio)
                books.Add(company.Id, new(studio.Payroll?.AdministrationDue ?? 0m, company.CashBook.Vouchers.Count));
        return books;
    }

    internal void EnterpriseQaCloseMonth(int target, int[] pair, bool checkClosed = false)
    {
        var opening = EnterpriseQaOpenCompanyBooks();
        var cashAtPayroll = new Dictionary<int, decimal>();
        DmFirmUnitsState frozen = null;
        int adminPhases = 0;
        StudioMonthPhaseCompleted += ObservePhase;
        try
        {
            EnterpriseLiveProbe.Check(StepIndustryMonth() && GameMonth == target && Kernel.Month == target &&
                Industry.LastMonth == target && !Kernel.InFlight.HasValue, $"production time command closes M{target}");
        }
        finally { StudioMonthPhaseCompleted -= ObservePhase; }
        var enterprise = DynamicMarket.Enterprise;
        EnterpriseLiveProbe.Check(enterprise?.OpenMonth == null && enterprise?.LastCommittedMonth == target &&
            adminPhases == 1 && ReferenceEquals(frozen, enterprise.Units) && ReadDmFirmUnits()?.Month == target,
            $"M{target} commits the single group freeze visible by the administrative close");
        if (target == 1 && pair.Length > 0)
        {
            var group = frozen.Units.SingleOrDefault(unit => pair.All(id => unit.Members.Contains(id)));
            EnterpriseLiveProbe.Check(group != null && group.Remainder && group.NominalSize >= group.Members.Length,
                "both fixture companies occupy the same frozen remainder group");
            var receipts = enterprise.Prefix;
            var a = receipts.FindReceipt(EnterpriseQaAdminStream(pair[0]), 0, 1);
            var b = receipts.FindReceipt(EnterpriseQaAdminStream(pair[1]), 0, 1);
            EnterpriseLiveProbe.Check(a != null && b != null && a.Stream != b.Stream && a.Curve == b.Curve &&
                a.Amount == b.Amount && a.Amount.Profit < 0, "distinct companies share a positive administrative tariff with distinct receipts");
        }
        EnterpriseQaVerifyCompanyBooks(opening, cashAtPayroll, pair);
        if (checkClosed) EnterpriseQaVerifyClosedAccounts(frozen, pair);
        if (target == 1)
        {
            GD.Print($"ENTERPRISE_LIVE FREEZE M1 grouped={frozen.Units.Length} independent={frozen.Independent.Length}");
            GD.Print($"ENTERPRISE_LIVE DUE M1 {EnterpriseQaDueEvidence()}");
        }

        void ObservePhase(MonthClosePhase phase)
        {
            if (checkClosed && target == 1 && phase == MonthClosePhase.AdministrativeCosts)
                EnterpriseQaPostClosedFixture(pair);
            if (phase == MonthClosePhase.DebtService)
            {
                foreach (int id in pair)
                    cashAtPayroll.Add(id, RivalStudio(PopulationById(id).Name).Wallet.Available);
            }
            if (phase != MonthClosePhase.AdministrativeCosts) return;
            adminPhases++;
            var books = DynamicMarket.Enterprise;
            EnterpriseLiveProbe.Check(books?.OpenMonth == target && books.Units.Month == target,
                $"M{target} must establish and freeze enterprise books by the player administrative phase");
            frozen = books.Units;
            if (target != 1) return;
            EnterpriseLiveProbe.Check(frozen.Independent.Count(row => row.CompanyId == 0 && row.Level == DmFirmUnitLevel.Player) == 1,
                "the player has one independent position at the M1 freeze");
            EnterpriseQaVerifyFrozenRoster(frozen, pair);
            var receipt = books.Prefix.FindReceipt(EnterpriseQaAdminStream(0), 0, 1);
            int duration = OperatingCompany.RestructuringStartedMonth < 0 ? 0 : 2 - OperatingCompany.RestructuringStartedMonth;
            decimal fee = CompanyOperatingRules.AdministrativeCosts(CompanyRosterCount,
                CurrentRegionalWageIndex(HomeRegion), _devMgr.IsListed, duration);
            EnterpriseLiveProbe.Check(receipt?.Amount == new DmFirmPrefixVector(0, -(long)(fee * 100m), 0) &&
                OperatingCompany.AdministrativeDue == opening[0].Due + fee && OperatingCompany.LastAdministrativeMonth == 1,
                "the actual M1 administrative phase accrues one independent player fee");
            if (pair.Length > 0) EnterpriseLiveProbe.Check(fee > 0, "positive player administrative fee fixture");
        }
    }

    private void EnterpriseQaVerifyFrozenRoster(DmFirmUnitsState frozen, int[] pair)
    {
        var roster = frozen.Independent.Select(row => (Id: row.CompanyId, row.Key))
            .Concat(frozen.Units.SelectMany(unit => unit.Members.Select(id => (Id: id, unit.Key))))
            .ToDictionary(row => row.Id, row => row.Key);
        var active = Population.Active.Where(company => company.Id == 0 || RivalStudio(company.Name)?.IsOperating == true)
            .Select(company => company.Id).Order().ToArray();
        EnterpriseLiveProbe.Check(roster.Keys.Order().SequenceEqual(active),
            "M1 freeze partitions each real operating company exactly once");
        var countries = roster.Values.Where(key => key != null).GroupBy(key => key.Economy, StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new DmFirmCountryCount(group.Key, group.LongCount(), DmCountryUnits.NominalSize(group.LongCount())))
            .ToArray();
        EnterpriseLiveProbe.Check(frozen.Countries.SequenceEqual(countries),
            "M1 country counts and unit sizes derive from the actual enterprise roster");
        var sizes = countries.ToDictionary(row => row.Economy, row => row.NominalSize, StringComparer.Ordinal);
        EnterpriseLiveProbe.Check(frozen.Units.All(unit => unit.NominalSize == sizes[unit.Key.Economy] &&
            unit.Members.LongLength <= unit.NominalSize && unit.Remainder == (unit.Members.LongLength < unit.NominalSize)),
            "M1 honors the country-specific size and the actual remainder without padding");
        var snapshot = AnnualHistory.Snapshot;
        EnterpriseLiveProbe.Check((snapshot.RegistrationVersion == null) == (snapshot.RegistrationFingerprint == null),
            "annual registration carries version and fingerprint together");
        var evidenced = new HashSet<int>();
        foreach (var firm in snapshot.Firms.Where(row => row.Active))
        {
            int id = Industry.CompanyRegister.Find(firm.Id);
            EnterpriseLiveProbe.Check(id > 0, $"annual company {firm.Id} retains its permanent ID");
            bool hasEvidence = firm.RegisteredEconomyId != null;
            EnterpriseLiveProbe.Check(hasEvidence == !string.IsNullOrWhiteSpace(firm.RegistrationSource),
                $"annual company {id} carries country and source together");
            if (!hasEvidence)
            {
                if (!pair.Contains(id)) EnterpriseLiveProbe.Check(!frozen.RegisteredCountries.ContainsKey(id) &&
                    roster.GetValueOrDefault(id) == null, $"region-only annual company {id} has no invented country");
                continue;
            }
            evidenced.Add(id);
            var registration = frozen.RegisteredCountries.GetValueOrDefault(id);
            EnterpriseLiveProbe.Check(snapshot.RegistrationVersion != null && registration?.Economy == firm.RegisteredEconomyId &&
                registration.Region == firm.RegionId && registration.RegisteredMonth <= GameMonth,
                $"M1 carries annual country {firm.RegisteredEconomyId} for permanent company {id}");
            if (roster.ContainsKey(id)) EnterpriseLiveProbe.Check(roster[id]?.Economy == firm.RegisteredEconomyId,
                $"M1 groups company {id} only in its evidenced economy");
        }
        if (snapshot.RegistrationVersion != null)
            EnterpriseLiveProbe.Check(evidenced.Count > 0, "annual registration metadata has active company evidence to verify");
        GD.Print($"ENTERPRISE_LIVE ANNUAL M1 version={snapshot.RegistrationVersion ?? "absent"} " +
            $"fingerprint={snapshot.RegistrationFingerprint ?? "absent"} evidenced={evidenced.Count} qa_only={pair.Count(id => !evidenced.Contains(id))} " +
            $"countries={countries.Length} companies={roster.Count}");
    }

    private static string EnterpriseQaAdminStream(int company) =>
        DmFirmPrefixState.StreamId(company, "SIM", EnterpriseQaAdminTemplate);

    private void EnterpriseQaVerifyCompanyBooks(Dictionary<int, EnterpriseQaCompanyBook> opening,
        Dictionary<int, decimal> cashAtPayroll, int[] pair)
    {
        int month = GameMonth;
        var enterprise = DynamicMarket.Enterprise;
        var playerReceipts = AdministrativeReceipts(0);
        EnterpriseLiveProbe.Check(playerReceipts.Length == 1 && OperatingCompany.LastAdministrativeMonth == month,
            $"M{month} player administrative receipt and accrual watermark");
        var postings = _res.Cashbook.Where(row => row.Category == EnterpriseQaAdminSource &&
            (row.AccountingMonth ?? PostingMonth(row.Day)) == month - 1).ToArray();
        decimal playerPaid = CheckAdministration(0, playerReceipts, OperatingCompany.AdministrativeDue,
            postings.Select(row => row.ExactPosting).ToArray());
        if (pair.Length > 0) EnterpriseLiveProbe.Check(playerPaid > 0 && OperatingCompany.AdministrativeDue == 0,
            $"M{month} positive player fee is fully paid in one exact posting");
        if (postings.Length == 1)
        {
            int index = _res.Cashbook.ToList().IndexOf(postings[0]);
            string previous = index > 0 ? _res.Cashbook[index - 1].ExactBalance : null;
            EnterpriseLiveProbe.Check(previous != null && postings[0].ExactBalance != null &&
                decimal.Parse(previous, CultureInfo.InvariantCulture) - playerPaid ==
                decimal.Parse(postings[0].ExactBalance, CultureInfo.InvariantCulture), $"M{month} cash debit matches player voucher");
        }

        var rivalPayrollOwners = new List<int>();
        foreach (var company in Population.Active.OrderBy(row => row.Id))
        {
            if (company.Id == 0 || RivalStudio(company.Name) is not { IsOperating: true, Audited: true } studio) continue;
            int id = company.Id;
            var book = company.CashBook;
            EnterpriseLiveProbe.Check(ReferenceEquals(studio.CashCompany, company) && book.ReplayWallet() == studio.Wallet,
                $"M{month} firm {id} cash reconciles from its own vouchers");
            if (!opening.TryGetValue(id, out var prior) || studio.Payroll?.BilledMonth != month) continue;
            var monthVouchers = book.Vouchers.Skip(prior.VoucherCount).Where(row => row.Month == month).ToArray();
            var fees = monthVouchers.Where(row => row.Source == EnterpriseQaAdminSource).ToArray();
            decimal paid = CheckAdministration(id, AdministrativeReceipts(id), studio.Payroll.AdministrationDue,
                fees.Select(row => row.ExactAmount).ToArray());
            if (pair.Contains(id))
                EnterpriseLiveProbe.Check(studio.Payroll.AdministrationDue == 0 && paid > 0 &&
                    fees[0].Kind == StudioCashKind.Expense, $"M{month} shared firm {id} debits its own positive fee once");
            var payrollReceipt = enterprise.Risk.Receipts.Values.SingleOrDefault(row => row.Due.At.Month == month &&
                row.Due.Account.CompanyId == id && row.Due.Source == "rival-payroll");
            var firstWagePayment = monthVouchers.FirstOrDefault(row => row.Kind == StudioCashKind.Payroll &&
                row.Source == "salary" && row.ExactAmount is < 0m);
            if (firstWagePayment != null)
            {
                EnterpriseLiveProbe.Check(payrollReceipt != null,
                    $"M{month} rival payroll voucher has a real hard due for firm {id}");
                if (pair.Contains(id))
                    EnterpriseLiveProbe.Check(payrollReceipt.Due.Amount - payrollReceipt.Unpaid >= -firstWagePayment.ExactAmount.Value * 100m,
                        $"M{month} hard due includes the actual wage debit for shared firm {id}");
                rivalPayrollOwners.Add(id);
            }
        }
        var current = enterprise.Risk.Receipts.Values.Where(row => row.Due.At.Month == month).ToArray();
        EnterpriseLiveProbe.Check(current.Any(row => row.Due.Account.CompanyId == 0 &&
            row.Due.Source is "salary" or "rent" or "social-insurance"), $"M{month} player operating hard due reaches the real receipt book");
        EnterpriseLiveProbe.Check(rivalPayrollOwners.Count > 0 && pair.All(rivalPayrollOwners.Contains),
            $"M{month} operating rivals have hard dues under their permanent company IDs");
        var pairReceipts = pair.Select(id => current.Single(item => item.Due.Account.CompanyId == id &&
            item.Due.Source == "rival-payroll")).ToArray();
        if (pairReceipts.Length > 0)
            EnterpriseLiveProbe.Check(pairReceipts.Select(row => row.Cash.Cash).Distinct().Count() == pair.Length,
                $"M{month} shared tariff companies retain distinguishable private cash at due time");
        foreach (var row in pairReceipts)
        {
            int id = row.Due.Account.CompanyId;
            EnterpriseLiveProbe.Check(cashAtPayroll.TryGetValue(id, out decimal openingCash) && row.Cash.Cash == openingCash * 100m,
                $"M{month} payroll due {row.Due.Id} carries the opening cash of its own firm {id}");
            GD.Print(FormattableString.Invariant($"ENTERPRISE_LIVE OWNER M{month} id={row.Due.Account.CompanyId} event={row.Due.Id} amount={row.Due.Amount} unpaid={row.Unpaid} cash={row.Cash.Cash}"));
        }
        EnterpriseLiveProbe.Check(current.All(row => row.Due.Account.Currency == "SIM" && row.Due.At == row.SettledAt &&
            (row.Due.Account.CompanyId == 0 || row.Due.Account.CompanyId <= Industry.CompanyRegister.Companies.Count)) &&
            enterprise.Risk.Pending.Values.All(row => row.At.Month > month), $"M{month} every observed hard due preserves ownership and closes at its scheduled point");
        GD.Print($"ENTERPRISE_LIVE BOOKS M{month} administrative={enterprise.Prefix.Receipts.Count} hard_due={current.Length} rival_payroll_owners={rivalPayrollOwners.Count}");

        DmFirmPrefixReceipt[] AdministrativeReceipts(int id) => enterprise.Prefix.Receipts.Values.Where(row =>
            row.Stream == EnterpriseQaAdminStream(id) && row.From == month - 1 && row.Through == month &&
            row.Curve.Version.StartsWith("administration/", StringComparison.Ordinal)).ToArray();

        decimal CheckAdministration(int id, DmFirmPrefixReceipt[] rows, decimal closingDue, decimal?[] payments)
        {
            EnterpriseLiveProbe.Check(rows.Length == 1 && rows[0].Amount is { Revenue: 0, Profit: <= 0, Cash: 0 } &&
                rows[0].Multiplier == new DmFirmPrefixVector(1, 1, 1), $"M{month} company {id} accrues one unscaled private fee");
            EnterpriseLiveProbe.Check(payments.Length <= 1 && payments.All(amount => amount is < 0m),
                $"M{month} company {id} administrative amount has at most one exact debit");
            decimal paid = -payments.Sum(amount => amount.GetValueOrDefault());
            decimal accrued = -(decimal)rows[0].Amount.Profit / 100m;
            EnterpriseLiveProbe.Check(opening[id].Due + accrued == closingDue + paid,
                $"M{month} company {id} accrued={accrued} paid={paid} opening={opening[id].Due} remaining={closingDue}");
            return paid;
        }
    }

    private string EnterpriseQaDueJson()
    {
        var risk = DynamicMarket.Enterprise.Risk;
        return JsonSerializer.Serialize(new
        {
            Pending = new SortedDictionary<string, DmFirmHardDue>(risk.Pending, StringComparer.Ordinal),
            Settled = new SortedDictionary<string, DmFirmHardReceipt>(risk.Receipts, StringComparer.Ordinal)
        });
    }

    private string EnterpriseQaDueEvidence() => Convert.ToHexString(SHA256.HashData(
        System.Text.Encoding.UTF8.GetBytes(EnterpriseQaDueJson())));

    internal EnterpriseLiveProbe.Evidence EnterpriseQaCapture(EnterpriseLiveProbe.EvidenceFiles evidenceFiles)
    {
        byte[] canonical = IndustryReplayWorld.Canonical(SerializeSaveJson(includeCampusLayout: false));
        string worldPath;
        using (var worldFile = evidenceFiles.Create(out worldPath))
            worldFile.Write(canonical);
        using var document = JsonDocument.Parse(canonical);
        var root = System.Text.Json.Nodes.JsonObject.Create(document.RootElement);
        root["industryCampaign"]["Kernel"]["DynamicMarket"].AsObject().Remove("Enterprise");
        string otherPath;
        using (var otherFile = evidenceFiles.Create(out otherPath))
        using (var writer = new Utf8JsonWriter(otherFile))
            root.WriteTo(writer);
        var enterprise = DynamicMarket.Enterprise;
        string books = JsonSerializer.Serialize(new { enterprise.Units, enterprise.Prefix, enterprise.Risk.Forecasts,
            enterprise.Risk.CommittedPlayer, enterprise.Capacity });
        var companies = Population.Active.Where(row => row.Id > 0 && row.CashBook != null).OrderBy(row => row.Id)
            .ToDictionary(row => row.Id, row =>
            {
                var studio = RivalStudio(row.Name);
                return new
                {
                    Cash = studio?.Wallet.Available,
                    Remainder = studio?.CashRemainder,
                    Due = studio?.Payroll?.AdministrationDue,
                    Payments = row.CashBook.Vouchers.Where(voucher => voucher.Source == EnterpriseQaAdminSource).ToArray()
                };
            });
        string wallets = JsonSerializer.Serialize(new
        {
            PlayerCash = _res.ExactCash,
            PlayerDue = OperatingCompany.AdministrativeDue,
            PlayerPayments = _res.Cashbook.Where(row => row.Category == EnterpriseQaAdminSource).ToArray(),
            Rivals = companies
        });
        return new(Convert.ToHexString(SHA256.HashData(canonical)), worldPath,
            EnterpriseQaDueJson(), books, wallets, otherPath);
    }
}
#endif
