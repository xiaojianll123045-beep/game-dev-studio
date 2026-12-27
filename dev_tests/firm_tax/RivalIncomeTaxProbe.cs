using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
using Godot;

public partial class RivalIncomeTaxProbe : Node
{
    private GameManager game;
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private IndustryCampaignData Data => (IndustryCampaignData)typeof(GameManager).GetProperty("Industry", Flags).GetValue(game);
    private object Call(string name, params object[] args) => typeof(GameManager).GetMethods(Flags)
        .Single(method => method.Name == name && method.GetParameters().Length == args.Length).Invoke(game, args);
    private static void Check(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
    }

    public override async void _Ready()
    {
        try
        {
            using var assembly = File.OpenRead(ProjectSettings.GlobalizePath("res://.godot/mono/temp/bin/Debug/GameTycoon.dll"));
            using var reader = new PEReader(assembly, PEStreamOptions.LeaveOpen);
            var metadata = reader.GetMetadataReader();
            var mvid = typeof(GameManager).Module.ModuleVersionId;
            Check(metadata.GetGuid(metadata.GetModuleDefinition().Mvid) == mvid, "Loaded assembly identity differs from disk");
            assembly.Position = 0;
            GD.Print($"RIVAL TAX integratedAssembly={Convert.ToHexString(SHA256.HashData(assembly))} mvid={mvid}");
            const ulong seed = 198001;
            GD.Seed(seed);
            GlobalSettings.EnsureLoaded();
            GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = false;
            GlobalSettings.TutorialCompleted = true;
            GlobalSettings.AutoSaveEnabled = false;
            GlobalSettings.WindowGuidesEnabled = false;
            GlobalSettings.ReportPopupsEnabled = false;
            game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.Paused = true;
            game.Founder.HasCreated = true;
            var opening = WorldOpening.For(2000);
            game.SetCareerOpening(opening.Year, "NA", opening.Area("NA").StandardCash);
            game.SetIndustryReplaySeed(seed);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int i = 0; i < 120 && (game.Engines.Count == 0 || game.UiLayer.FindChild("ToggleTime", true, false) == null); i++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Check(game.OpeningSnapshot?.Year == 2000 && game.Engines.Count > 0, "Formal career did not initialize");
            game.Paused = true;
            game.CloseAll();
            var args = OS.GetCmdlineUserArgs();
            if (args.Length == 0) Run();
            else if (args.Length == 3 && args[0] == "archive-save") CheckArchiveSave(args[1], args[2]);
            else throw new ArgumentException("Use no arguments, or archive-save <closed enterprise save> <isolated directory>");
            GD.Print("RIVAL TAX PASS");
            GetTree().Quit(0);
        }
        catch (Exception exception)
        {
            GD.PrintErr($"RIVAL TAX FAIL month={game?.GameMonth} {exception}");
            GetTree().Quit(1);
        }
    }

    private void Run()
    {
        Call("RegisterOpeningMarketRivals");
        var studios = game.GetNode<CompetitorAI>("CompetitorAI").OperatingStudios.ToDictionary(studio => studio.Name);
        var company = Data.Population.Active.OrderBy(row => row.Id).FirstOrDefault(row => row.Id > 0 &&
            row.CashBook != null && studios.GetValueOrDefault(row.Name) is { SeniorPayrollDue: 0 });
        Check(company != null, $"No audited taxpayer without prior senior arrears among {studios.Count} operating studios");
        var studio = studios[company.Name];
        var kernel = Data.Kernel;
        Check(game.GameMonth == 0 && kernel.Month == 0, "Expected opening-month campaign");
        var market = kernel.DynamicMarket;
        market.Version = DmCoreState.CurrentVersion;
        market.Enterprise = new DmEnterpriseState { EffectiveMonth = 1 };
        var risk = market.Enterprise.Risk;
        studio.Payroll ??= new();
        string Key(int month) => FormattableString.Invariant($"rival-income-tax/{company.Id}/{month}");
        CorporateIncomeTaxAccount Tax() => studio.FinanceBook.IncomeTaxAccount;
        decimal IncomeTaxCash(int month) => company.CashBook.Vouchers
            .Where(row => row.Month == month && row.Kind == StudioCashKind.CorporateTax && row.Source == "corporate_tax")
            .Sum(row => row.ExactAmount ?? throw new InvalidOperationException("Tax voucher has no exact amount"));

        void Open(int month)
        {
            game.GameMonth = month;
            Check(market.Enterprise.Begin(month, kernel.Month), "Enterprise month did not open");
            Call("SetDmFirmRiskPhase", MonthClosePhase.Taxes);
        }

        void Commit()
        {
            int month = game.GameMonth;
            risk.EnsureDueCoverage(new(month, (int)MonthClosePhase.Taxes + 1));
            market.Enterprise.Units.Month = month;
            market.Enterprise.Commit(month);
            kernel.Month = month;
            Call("ValidateDmRivalIncomeTaxSave", Data, month);
        }

        void Reload()
        {
            var savedBook = JsonSerializer.Serialize(studio.FinanceBook);
            var savedEnterprise = JsonSerializer.Serialize(market.Enterprise);
            studio.FinanceBook = company.AuditedOperatingBook = JsonSerializer.Deserialize<StudioFinanceBook>(savedBook);
            market.Enterprise = JsonSerializer.Deserialize<DmEnterpriseState>(savedEnterprise);
            risk = market.Enterprise.Risk;
            market.Enterprise.Validate(game.GameMonth);
            Call("ValidateDmRivalIncomeTaxSave", Data, game.GameMonth);
        }

        void RejectCandidate(string message)
        {
            try { Call("ValidateDmRivalIncomeTaxSave", Data, game.GameMonth); }
            catch (TargetInvocationException error) when (error.InnerException is JsonException) { return; }
            throw new InvalidOperationException(message);
        }

        void Profit(decimal amount)
        {
            if (amount > 0)
                game.ReceiveStudioRevenue(studio, (float)amount, StudioCashKind.Contract, "test/rival-tax-revenue", exact: amount);
            else
                studio.PostCash((double)amount, StudioCashKind.Expense, "test/rival-tax-cost", exact: amount);
        }

        void SetCash(decimal balance)
        {
            decimal delta = new StudioWallet((float)balance, 0).ChangeFrom(studio.Wallet);
            studio.PostCash((double)delta, delta > 0 ? StudioCashKind.PaidIn : StudioCashKind.Investment,
                "test/rival-tax-cash", exact: delta);
        }

        void CloseTax() => Call("CloseStudioCorporateTax", studio);

        Open(1);
        Profit(100_000m);
        SetCash(0);
        CloseTax();
        var firstReceipt = risk.Receipts[Key(1)];
        var carried = risk.Pending[Key(2)];
        Check(Tax().Balance > 0 && carried.Amount == Tax().Balance * 100m && firstReceipt.Unpaid == carried.Amount &&
            IncomeTaxCash(1) == 0, "Prior close did not register confirmed unpaid tax");
        Commit();
        Reload();
        Check(risk.Pending[Key(2)] == carried && risk.Receipts[Key(1)] == firstReceipt, "Reload changed opening tax evidence");
        var auditBook = company.AuditedOperatingBook;
        var closedTax = auditBook.IncomeTaxAccount;
        company.AuditedOperatingBook = null;
        RejectCandidate("Tax instruction accepted without an audited operating book");
        company.AuditedOperatingBook = auditBook;
        auditBook.IncomeTaxAccount = null;
        RejectCandidate("Tax instruction accepted without a closed tax account");
        auditBook.IncomeTaxAccount = closedTax;
        closedTax.ClosedMonth = 0;
        RejectCandidate("Tax instruction accepted against the wrong closed month");
        closedTax.ClosedMonth = game.GameMonth;
        risk.Pending[carried.Id] = carried with { Amount = carried.Amount + 1m };
        RejectCandidate("Tax instruction accepted with an amount one minor unit too high");
        risk.Pending[carried.Id] = carried;
        Call("ValidateDmRivalIncomeTaxSave", Data, game.GameMonth);

        Open(2);
        Profit(-25_000m);
        SetCash(500m);
        var before = studio.Wallet;
        CloseTax();
        var partial = risk.Receipts[Key(2)];
        Check(partial.Due.Id == carried.Id && partial.Due.Version == carried.Version + 1 && partial.Due.Amount < carried.Amount &&
            partial.Cash.Available == 50_000m && partial.Unpaid > 0 && partial.Unpaid == Tax().Balance * 100m &&
            partial.Due.Amount - partial.Unpaid == 50_000m && IncomeTaxCash(2) == -500m &&
            studio.Wallet.ChangeFrom(before) == -500m && risk.Pending[Key(3)].Amount == partial.Unpaid,
            "In-year offset and partial payment did not reconcile");
        CloseTax();
        Check(IncomeTaxCash(2) == -500m && risk.Receipts[Key(2)] == partial, "Repeated close posted tax twice");
        Commit();
        Reload();
        Check(risk.Receipts[Key(2)] == partial, "Partial payment receipt changed on reload");
        GD.Print($"RIVAL TAX partial company={company.Id} beforeMinor={carried.Amount} confirmedMinor={partial.Due.Amount} unpaidMinor={partial.Unpaid}");

        Open(3);
        Profit(-200_000m);
        SetCash(1000m);
        before = studio.Wallet;
        CloseTax();
        Check(Tax().Balance <= 0 && !risk.Pending.ContainsKey(Key(3)) && !risk.Pending.ContainsKey(Key(4)) &&
            !risk.Receipts.ContainsKey(Key(3)) && IncomeTaxCash(3) == 0 && studio.Wallet == before &&
            risk.Receipts[Key(1)] == firstReceipt && risk.Receipts[Key(2)] == partial, "Full offset did not cancel the instruction");
        Commit();

        Open(4);
        Profit(500_000m);
        SetCash(0);
        // A loose legacy studio book still closes its tax, with no scheduled evidence until bound.
        company.AuditedOperatingBook = null;
        CloseTax();
        var oldBalance = Tax().Balance;
        Check(oldBalance > 0 && !risk.Receipts.ContainsKey(Key(4)) && !risk.Pending.ContainsKey(Key(5)),
            "An unbound legacy tax book did not close normally or produced a future instruction");
        Commit();
        // Round-trip the saved studio ledger and rebind it as RestoreTierOneBooks does.
        Reload();
        Check(Tax().Balance == oldBalance && !risk.Pending.ContainsKey(Key(5)), "Old save changed unpaid tax or invented an instruction");

        Open(5);
        Profit(-5_000m);
        SetCash(1000m);
        studio.Payroll.WageBalance += 100m;
        before = studio.Wallet;
        CloseTax();
        var blocked = risk.Receipts[Key(5)];
        Check(blocked.Due.Version == 2 && blocked.Due.Amount < oldBalance * 100m && blocked.Unpaid == blocked.Due.Amount &&
            Tax().Balance * 100m == blocked.Unpaid && studio.Wallet == before && IncomeTaxCash(5) == 0 &&
            risk.Pending[Key(6)].Amount == blocked.Unpaid, "Old tax did not register lazily or overrode senior wages");
        Commit();

        // Simulate the archive entry used by takeover from a fully committed month.
        Check(game.ArchivePopulationCompany(studio), "Official company archive failed");
        Check(!game.ArchivePopulationCompany(studio), "Repeated archive was not idempotent");
        Check(!risk.Pending.ContainsKey(Key(6)) && !risk.Pending.ContainsKey(Key(7)) && !risk.Receipts.ContainsKey(Key(6)) &&
            Tax().Balance * 100m == blocked.Unpaid && risk.Receipts[Key(5)] == blocked && IncomeTaxCash(6) == 0,
            "Archived borrower left a live instruction or changed confirmed tax history");
        Reload();
        Check(!risk.Pending.ContainsKey(Key(6)) && risk.Receipts[Key(5)] == blocked, "Archive reloaded a stale tax instruction");
        GD.Print($"RIVAL TAX offsets, legacy recovery, priority and archive passed company={company.Id}");
    }

    private void CheckArchiveSave(string source, string work)
    {
        Check((bool)Call("LoadGame", source, false), "Could not load the closed enterprise fixture");
        game.Paused = true;
        int month = game.GameMonth;
        var enterprise = Data.Kernel.DynamicMarket.Enterprise;
        Check(month > 0 && enterprise?.LastCommittedMonth == month && !enterprise.OpenMonth.HasValue,
            "Archive fixture must be a closed enterprise save");
        var studios = game.GetNode<CompetitorAI>("CompetitorAI").OperatingStudios.ToDictionary(studio => studio.Name);
        var company = Data.Population.Active.OrderBy(row => row.Id).FirstOrDefault(row => row.Id > 0 &&
            Data.Liquidation.Companies.GetValueOrDefault(row.Id) is not { TermLoan: not null } &&
            row.AuditedOperatingBook?.IncomeTaxAccount?.ClosedMonth == month && studios.ContainsKey(row.Name));
        Check(company != null, $"No audited operating taxpayer without a bank contract among {studios.Count} studios");
        int id = company.Id;
        var studio = studios[company.Name];
        var account = company.AuditedOperatingBook.IncomeTaxAccount;
        // Supply a settled legacy balance if the input campaign happened to pay its tax in full.
        if (account.Balance <= 0) account.Balance = 250m;
        var pending = (DmFirmHardDue)Call("QueueDmRivalIncomeTaxDue", enterprise.Risk, id, month + 1, account.Balance);
        Call("ValidateDmRivalIncomeTaxSave", Data, month);
        string preArchive = Path.Combine(work, "tax-before-archive.json");
        Check((bool)Call("SaveGame", preArchive) && (bool)Call("LoadGame", preArchive, false), "Pre-archive fixture failed save/load");
        game.Paused = true;
        enterprise = Data.Kernel.DynamicMarket.Enterprise;
        studio = game.GetNode<CompetitorAI>("CompetitorAI").OperatingStudios.Single(row => row.Name == company.Name);
        account = studio.FinanceBook.IncomeTaxAccount;
        var beforeBalance = account.Balance;
        var receipts = enterprise.Risk.Receipts.ToArray();
        Check(enterprise.Risk.Pending[pending.Id] == pending && game.ArchivePopulationCompany(studio) &&
            !game.ArchivePopulationCompany(studio) && account.Balance == beforeBalance &&
            !enterprise.Risk.Pending.ContainsKey(pending.Id), "Out-of-month archive failed to retire only the tax instruction");
        enterprise.Risk.Pending.Add(pending.Id, pending);
        bool rejected = false;
        try { Call("ValidateDmRivalIncomeTaxSave", Data, month); }
        catch (TargetInvocationException error) when (error.InnerException is JsonException) { rejected = true; }
        finally { enterprise.Risk.Pending.Remove(pending.Id); }
        Check(rejected, "Candidate validation accepted a stale instruction for an archived owner");
        string archived = Path.Combine(work, "tax-after-archive.json");
        Check((bool)Call("SaveGame", archived) && (bool)Call("LoadGame", archived, false), "Archived campaign failed immediate save/load");
        var loaded = Data.Kernel.DynamicMarket.Enterprise.Risk;
        Check(game.GameMonth == month && Data.Population.Archive.Count(row => row.Id == id) == 1 &&
            !loaded.Pending.ContainsKey(pending.Id) && loaded.Receipts.Count == receipts.Length &&
            receipts.All(row => loaded.Receipts.GetValueOrDefault(row.Key) == row.Value),
            "Archive save reintroduced tax or changed old receipts");
        GD.Print($"RIVAL TAX archive save round-trip company={id} month={month} pending={pending.Id}");
    }
}
