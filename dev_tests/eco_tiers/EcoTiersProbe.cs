#if DEBUG
using System;
using System.Linq;
using System.Text.Json;

// Include in the isolated acceptance assembly and call GameManager.CheckEcoTiers().
public partial class GameManager
{
    internal void CheckEcoJointStartupBudget()
    {
        EnsureCompetitorPopulation();
        static void Check(bool result, string label)
        {
            if (!result) throw new InvalidOperationException(label);
        }
        var sponsor = FundPopulationStartup(EmpireKind.Games, null, "QA joint sponsor", 2, null, 500000, officeRegion: HomeRegion);
        var partner = FundPopulationStartup(EmpireKind.Games, null, "QA joint partner", 2, null, 500000, officeRegion: HomeRegion);
        Check(sponsor != null && partner != null, "joint fixture incorporation");
        PopulationCompany(sponsor.Name).StartupGame = new("ADOS", 0, GameMonth + 19, 2);
        PopulationCompany(partner.Name).StartupGame = new("ADOS", 0, GameMonth + 19, 2);
        decimal sponsorReserve = EcoGameStartupReserve(sponsor), partnerReserve = EcoGameStartupReserve(partner);
        Check(sponsorReserve > 1 && partnerReserve > 1, "joint fixture positive first-game reserves");
        static void SetWallet(AIStudio studio, decimal amount) =>
            studio.PostBankCash(amount - studio.Wallet.Available, StudioCashKind.Expense);
        var quote = new DirectedJointResearch(TechParty(partner), "os.ADOS", GameMonth, GameMonth + 1, 1, 1,
            Sponsor: TechParty(sponsor));
        int agreements = Industry.DirectedResearch?.Count ?? 0;
        void Reject(string label)
        {
            var leadWallet = sponsor.Wallet;
            var invitedWallet = partner.Wallet;
            int count = Industry.DirectedResearch?.Count ?? 0;
            Check(!TrySignAiJointResearch(sponsor, partner, quote) && sponsor.Wallet == leadWallet &&
                partner.Wallet == invitedWallet && (Industry.DirectedResearch?.Count ?? 0) == count, label);
        }
        SetWallet(sponsor, sponsorReserve + 1.5m);
        SetWallet(partner, partnerReserve + .5m);
        Reject("invited founder shortfall leaves both wallets intact");
        SetWallet(sponsor, sponsorReserve + .5m);
        SetWallet(partner, partnerReserve + 1.5m);
        Reject("sponsoring founder shortfall leaves both wallets intact");
        SetWallet(sponsor, sponsorReserve + 1.5m);
        Check(TrySignAiJointResearch(sponsor, partner, quote) && sponsor.Wallet.Available == sponsorReserve + .5m &&
            partner.Wallet.Available == partnerReserve + .5m && Industry.DirectedResearch.Count == agreements + 1 &&
            Industry.DirectedResearch[^1] == quote, "surplus funds one agreement and two exact debits");
        Reject("second commitment reads wallets after earlier signing");
        Godot.GD.Print("TIERS JOINT STARTUP PASS blocked=3 signed=1 pairedDebits=2");
    }

    internal static void CheckEcoTiers()
    {
        static void Check(bool ok, string id) { if (!ok) throw new InvalidOperationException(id); }
        var c = new CompetitorLegalCompany { Id = 27, Name = "Service", Asset = "software", Tier = CompetitorTier.Specialist };
        Check(!ObserveServiceQuarter(c, 1, 1000, 3, 7500), "first quarter");
        Check(!ObserveServiceQuarter(c, 1, 1000, 3, 7500), "repeat quarter");
        c = JsonSerializer.Deserialize<CompetitorLegalCompany>(JsonSerializer.Serialize(c));
        Check(ObserveServiceQuarter(c, 2, 1200, 3, 8000), "service without releases");
        Check(!ObserveServiceQuarter(c, 3, -50, 3, 8000), "loss");
        Check(!ObserveServiceQuarter(c, 4, 50, 3, 8000), "streak reset");
        Check(!ObserveServiceQuarter(c, 6, 50, 3, 8000), "gap");
        Check(!ObserveServiceQuarter(c, 7, 50, 3, 0), "no settlement");
        Check(!ObserveServiceQuarter(c, 8, 50, 0, 8000), "no team");
        c.InRestructuring = true;
        Check(!ObserveServiceQuarter(c, 9, 50, 3, 8000) && c.ProfitableServiceQuarters == 0, "court");
        var p = new IndustryCompetitorPopulation { WorkCursor = 2 };
        p.WorkQueue.Add(new(1, 2, CompetitorPopulationWorkKind.Jobs));
        p.WorkQueue.Add(new(2, 2, CompetitorPopulationWorkKind.Jobs));
        p.WorkQueue.Add(new(2, 2, CompetitorPopulationWorkKind.Review));
        p.WorkQueue.Add(new(3, 2, CompetitorPopulationWorkKind.Review));
        RemovePopulationWork(p, 2);
        Check(p.WorkCursor == 1 && p.WorkQueue.Count == 2 && p.WorkQueue[1].CompanyId == 3, "closure cursor");
        string[] assets = ["studio","lab","os","hardware","foundry","datacenter","retail","npe","software","packaging","architecture_lab","compiler"];
        Check(assets.Select(EcoPopulationIndustry).SequenceEqual(Enum.GetValues<EmpireKind>()), "industry mapping");
    }

    internal void CheckEcoTierSave(bool resume, string slot)
    {
        if (!resume) {
            while (GameMonth < 6) if (!StepIndustryMonth()) throw new Exception("clock");
            CheckGameGroupPromotion(true);
            // Remove the transient dummy sale, which has no registered title or release identifier.
            RivalStudio("QA Game Paid").Releases.Clear();
            if (!SaveGame(slot) || !SaveFileIO.Inspect(slot,out _,out bool draft) || draft) throw new Exception("save");
        }
        var c = Population.Active.Single(x => x.Name == "QA Game Paid");
        var s = RivalStudio(c.Name);
        if (resume) { ReviewPopulationSpecialist(c,s); ApplyIndustryGroupInvestments(c.Id); }
        Godot.GD.Print($"TIERS FULL resume={resume} id={c.Id} balance={s.Wallet.Available} staff={s.EmployeeCount} divisions={c.Divisions.Count} paid={c.GroupDecision?.Paid}");
        if (s.Wallet.Available != 9985000 || s.EmployeeCount != 24 || c.Divisions.Count != 2 || c.GroupDecision?.Paid != 15000 || c.TierHistory?.Promotions != 1)
            throw new Exception("paid promotion checkpoint");
    }

    private void CheckGameGroupPromotion(bool demand)
    {
        var game = FundPopulationStartup(EmpireKind.Games, null, demand ? "QA Game Paid" : "QA Game Funding", 24, null, PopRules.SeedCash);
        var c = PopulationCompany(game.Name);
        c.SoldDivisions.Add(EmpireKind.Hardware);
        if (demand) Population.Active.First(x => x.Id > 0 && x.Id != c.Id && !x.InRestructuring).GroupAccounts =
            [new(5, EmpireKind.Compiler, 10, 10000000, 100000, 0, 0)];
        c.Founded = 0; c.Asset = "studio"; c.OrganizationBound = true;
        c.Divisions = [new() { Kind = EmpireKind.Games, Staff = 24 }];
        c.GroupAccounts = [new(5, EmpireKind.Games, 24, 100000, 20000, 0, 0)];
        if (CanSelfFundGameGroup(c,game)) throw new InvalidOperationException("no booked sales");
        var account = new GameSalesAccount();
        game.Releases.Add(new() { MarketSales = new() { Account = account } });
        account.RegionalReceipts.Add(new(5,100,100000,90000));
        game.PostBankCash(10000000m - game.Wallet.Available, StudioCashKind.Investment);
        if (CanSelfFundGameGroup(c,game)) throw new InvalidOperationException("regional sale without net settlement");
        account.RecordGroupNet(5,90000m);
        game.PostBankCash(-game.Wallet.Available, StudioCashKind.Expense);
        if (CanSelfFundGameGroup(c,game)) throw new InvalidOperationException("no reserves");
        game.PostBankCash(10000000m, StudioCashKind.Investment);
        var wallet = game.Wallet; var team = c.Divisions.Single();
        ReviewPopulationSpecialist(c, game);
        Godot.GD.Print($"TIERS GAME month={GameMonth} id={c.Id} tier={c.Tier} staff={game.EmployeeCount} before={wallet.Available} after={game.Wallet.Available} units={c.Divisions.Count} decision={c.GroupDecision}");
        if (c.Tier != CompetitorTier.Full || !c.Divisions.Contains(team) || game.EmployeeCount != 24 ||
            (!demand && (c.Divisions.Count != 1 || !game.Wallet.Equals(wallet))) ||
            (demand && (c.Divisions.Count != 2 || !c.Divisions.Any(d => d.Kind == EmpireKind.Compiler) ||
             c.GroupDecision?.Paid != 15000 || wallet.Available - game.Wallet.Available != 15000)))
            throw new InvalidOperationException("self-funded game promotion");
        var restored = JsonSerializer.Deserialize<CompetitorLegalCompany>(JsonSerializer.Serialize(c));
        int index = Population.Active.IndexOf(c);
        Population.Active[index] = restored;
        game.CashCompany = restored;
        var paid = game.Wallet;
        ReviewPopulationSpecialist(restored, game);
        ApplyIndustryGroupInvestments(restored.Id);
        if (!game.Wallet.Equals(paid) || restored.Divisions.Count != c.Divisions.Count || restored.GroupDecision != c.GroupDecision)
            throw new InvalidOperationException("duplicate investment after company reload");
        Godot.GD.Print($"TIERS RETRY id={restored.Id} cash={game.Wallet.Available} units={restored.Divisions.Count}");
    }

    // Destructive fixture: run on a fresh throwaway campaign, never on a player save.
    internal void CheckEcoTierLifecycle()
    {
        EnsureCompetitorPopulation();
        var c = Population.Active.Where(x => x.Id > 0 && x.Tier == CompetitorTier.Specialist &&
            RivalStudio(x.Name) is { IsOperating: true, EmployeeCount: > 0, Money: >= 0 } && !x.InRestructuring)
            .OrderByDescending(x => EcoIsSpecialistVendor(x.Name)).First();
        var s = RivalStudio(c.Name);
        int headcount = s.EmployeeCount;
        var book = c.CashBook; var receipts = book.Vouchers.Count;
        var funds = s.Wallet;
        var funding = c.Funding;
        c.Asset = "software"; c.SoftwareOnly = false; c.PuzzleAcquired = false;
        c.Divisions = [new() { Kind = EmpireKind.Software, Staff = s.EmployeeCount }];
        c.OrganizationBound = true;
        Industry.EcoVendorReceipts[c.Name] = [new(2, 8000, 1), new(5, 9000, 1)];
        var pending = Industry.F17RivalCommissions.ToArray();
        for (int q = 1; q <= 2; q++) {
            GameMonth = q * 3;
            s.LastQuarterProfit = 1000;
            ReviewPopulationSpecialist(c, s);
            if ((c.Tier == CompetitorTier.Full) != (q == 2)) throw new InvalidOperationException("service promotion timing");
        }
        if (s.EmployeeCount != headcount || PopulationById(c.Id) != c || !s.Wallet.Equals(funds) || c.Funding != funding ||
            !pending.SequenceEqual(Industry.F17RivalCommissions) || c.TierHistory?.Promotions != 1)
            throw new InvalidOperationException("tier identity or ledger");
        c.InRestructuring = true;
        c.Divisions.RemoveAll(d => d.Kind != EmpireKind.Software);
        if (!CompleteCompetitorRestructuring(s.Name) || c.Tier != CompetitorTier.Specialist || c.Asset != "software")
            throw new InvalidOperationException("service recovery");
        if (s.EmployeeCount != headcount || !s.Wallet.Equals(funds) || c.Funding != funding || PopulationById(c.Id) != c ||
            !pending.SequenceEqual(Industry.F17RivalCommissions)) throw new InvalidOperationException("recovery identity or ledger");
        if (book != c.CashBook || book.Vouchers.Count != receipts || s.CashCompany != c || !s.Audited)
            throw new InvalidOperationException("tier cash ledger replaced");
        s.PostBankCash(-5000m - s.Wallet.Available, StudioCashKind.Expense);
        s.BankruptcyCounter = AIStudio.ExitQuarters;
        _competitor.EcoCloseTestInsolvency(s);
        var closure = Population.Archive.Single(x => x.Id == c.Id);
        if (closure.UnpaidDebt < 5000 || closure.TierHistory is not { Promotions: 1, Restructurings: 1 } ||
            PopulationById(c.Id) != null || Population.WorkQueue.Any(x => x.CompanyId == c.Id) || ArchivePopulationCompany(s))
            throw new InvalidOperationException("closure history or duplicate liquidation");
        CheckGameGroupPromotion(false);
        CheckGameGroupPromotion(true);
    }
}

public partial class CompetitorAI
{
    internal void EcoCloseTestInsolvency(AIStudio studio) => CloseInsolventStudio(studio);
}
#endif
