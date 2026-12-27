#if DEBUG
using System;
using System.Linq;
using System.Text.Json;
using Godot;

public partial class L3RivalProbe : Node
{
    public override void _Ready()
    {
        try
        {
            Check(DisplayServer.GetName() == "headless" && SteamManager.QaIsolationActive && !SteamManager.Initialized,
                "start the scene with the isolated Godot Debug profile");
            foreach (string scenario in new[] { "paid", "cancelled", "buyer-short", "pool-rejected", "no-pool", "named" })
            {
                var game = new GameManager();
                var rivals = new CompetitorAI();
                try { game.ProbeL3RivalArt(rivals, scenario); }
                finally { rivals.Free(); game.Free(); }
            }
            GD.Print("L3_RIVAL_PROBE PASS");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr($"L3_RIVAL_PROBE FAIL {error}");
            GetTree().Quit(1);
        }
    }

    internal static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}

public partial class GameManager
{
    internal void ProbeL3RivalArt(CompetitorAI rivals, string scenario)
    {
        const string regionId = "USA";
        const int openingMonth = 1;
        const float openingScore = 70;
        const double openingCost = 40_000;
        _calendar = new(0, 0, 2000, StudioScenarioKind.Industry);
        GameMonth = openingMonth;
        _competitor = rivals;
        long fee = F17ServiceFee(CommissionService.Art);
        int duration = F17CommissionDuration(CommissionService.Art);
        var region = new L3Region { Id = regionId, Wage = 1_000m, Capital = 100_000m, FreeWorkers = 50 };
        Industry.Background.Month = openingMonth;
        if (scenario != "no-pool") Industry.Background.Regions.Add(region);

        var buyer = new AIStudio { Name = "L3 probe buyer", EmployeeCount = 10, Money = 5_000_000f };
        buyer.Shareholders.Add("probe-founder", buyer.SharesOutstanding);
        Industry.CompanyRegister.Register(IndustryReplay.StudioKey(buyer.Name));
        var company = new CompetitorLegalCompany { Id = 1, Name = buyer.Name, RegisteredOffice = new(regionId, "probe") };
        Industry.Population.Active.Add(company);
        IndexPopulationCompany(company);
        var cashBook = new StudioCashBook
        {
            Opening = buyer.Money, Month = openingMonth, Origin = "l3-probe", ExpectedWallet = buyer.Wallet
        };
        company.CashBook = cashBook;
        buyer.CashCompany = company;
        buyer.CashManager = this;
        rivals.Studios.Add(buyer);
        var title = new AIStudio.AIGameRelease { WorkSerial = 1, Score = openingScore, ProductionCost = openingCost };
        rivals.UpcomingReleases.Add((buyer, title, duration + 1));
        string workId = CompetitorAI.GetRivalWorkId(buyer, title);

        if (scenario == "named")
        {
            var vendor = new AIStudio { Name = "L3 probe named vendor", EmployeeCount = 1 };
            vendor.Shareholders.Add("probe-founder", vendor.SharesOutstanding);
            vendor.Releases.Add(new() { Name = "Released title" });
            vendor.RegisterStaffContract("probe", 1_000, IndustryDepartment.Production, 1);
            Industry.CompanyRegister.Register(IndustryReplay.StudioKey(vendor.Name));
            rivals.Studios.Add(vendor);
        }

        var openingCash = buyer.Wallet;
        string SnapshotPool() => JsonSerializer.Serialize(Industry.Background);
        string openingPool = SnapshotPool();
        void Check(bool condition, string message) => L3RivalProbe.Check(condition, $"{scenario}: {message}");
        var publicOffer = new OutsourceTask { F17Client = buyer.Name, F17Work = title.WorkSerial, F17OfferMonth = GameMonth };
        OutsourceTaskPool.Add(publicOffer);
        F17MatchRivalCommissions();
        Check(Industry.F17RivalCommissions.Count == 0 && OutsourceTaskPool.Contains(publicOffer) &&
            buyer.Wallet == openingCash && SnapshotPool() == openingPool, "current player-facing offer keeps its priority");
        publicOffer.F17OfferMonth--;
        F17MatchRivalCommissions();

        if (scenario == "no-pool")
        {
            Check(Industry.F17RivalCommissions.Count == 0 && !Industry.F17ProcuredWork.Contains(workId) &&
                buyer.Wallet == openingCash && cashBook.Vouchers.Count == 0 && SnapshotPool() == openingPool,
                "legacy world without supply creates no order or financial posting");
            return;
        }

        var contract = Industry.F17RivalCommissions.Single();
        Check(Industry.F17ProcuredWork.Contains(workId) && !OutsourceTaskPool.Contains(publicOffer),
            "the queued title has a single procurement and no stale offer");
        if (scenario == "named")
        {
            Check(contract.BackgroundTerms == null && contract.Order.F17Vendor == "L3 probe named vendor" &&
                contract.Order.F17Escrow == fee && buyer.Wallet.ChangeFrom(openingCash) == -fee && SnapshotPool() == openingPool,
                "a suitable named vendor keeps priority and the original escrow");
            using var slot = JsonDocument.Parse(CampusPersistence.WriteCampaign(Industry));
            var legacyRow = slot.RootElement.GetProperty(nameof(IndustryCampaignData.F17RivalCommissions))[0];
            var restored = CampusPersistence.ReadCampaign(slot.RootElement).F17RivalCommissions.Single();
            Check(!legacyRow.TryGetProperty(nameof(FixF17RivalCommission.BackgroundTerms), out _) &&
                restored.BackgroundTerms == null && restored.Order.F17Escrow == fee,
                "named orders preserve their legacy shape and escrow on reload");
            return;
        }

        Check(contract.BackgroundTerms == new L3RivalCommissionTerms(regionId, workId) &&
            contract.Order.Scheduled == openingMonth + duration && contract.Order.F17Escrow == 0,
            "matching records an unpaid regional intent for the original work and due month");
        F17MatchRivalCommissions();
        Check(Industry.F17RivalCommissions.Count == 1 && buyer.Wallet == openingCash &&
            cashBook.Vouchers.Count == 0 && SnapshotPool() == openingPool, "matching and preflight are financially inert");

        using (var slot = JsonDocument.Parse(CampusPersistence.WriteCampaign(Industry)))
            Industry = CampusPersistence.ReadCampaign(slot.RootElement);
        contract = Industry.F17RivalCommissions.Single();
        Check(contract.BackgroundTerms == new L3RivalCommissionTerms(regionId, workId) && Industry.F17ProcuredWork.Contains(workId),
            "the campaign round trip restores the pending intent and its deduplication mark");
        buyer.CashCompany = Industry.Population.Active.Single();
        cashBook = buyer.CashCompany.CashBook;
        cashBook.ExpectedWallet = cashBook.ReplayWallet(restoring: true);
        region = Industry.Background.Regions.Single();
        GameMonth = contract.Order.Scheduled - 1;
        F17SettleRivalCommissions([]);
        Check(Industry.F17RivalCommissions.Count == 1 && buyer.Wallet == openingCash &&
            cashBook.Vouchers.Count == 0 && SnapshotPool() == openingPool && rivals.UpcomingReleases[0].game.Score == openingScore,
            "no early payment or review gain");

        if (scenario == "cancelled") rivals.UpcomingReleases.Clear();
        if (scenario == "buyer-short")
        {
            decimal cash = buyer.Wallet.Available;
            buyer.PostCash(-(double)cash, StudioCashKind.Expense, "probe/unrelated-spend", exact: -cash);
        }
        if (scenario == "pool-rejected") region.FreeWorkers = 0;
        var walletBeforeDue = buyer.Wallet;
        int postingsBeforeDue = cashBook.Vouchers.Count;
        string poolBeforeDue = SnapshotPool();

        GameMonth = contract.Order.Scheduled;
        F17SettleRivalCommissions([]);
        Check(Industry.F17RivalCommissions.Count == 0, "the due order leaves the active list");
        if (scenario == "paid")
        {
            var posted = cashBook.Vouchers.Single();
            var delivered = rivals.UpcomingReleases.Single().game;
            Check(posted.Kind == StudioCashKind.Contract && posted.ExactAmount == -fee && posted.Month == GameMonth &&
                buyer.Wallet.ChangeFrom(openingCash) == -fee && cashBook.ReplayWallet() == buyer.Wallet,
                "the original audited buyer pays an exact, replayable fee at delivery");
            Check(region.Buckets.Single(bucket => bucket.Sector == "art").Revenue == fee &&
                region.Savings + region.Wallet + region.Capital + region.Buckets.Sum(bucket => bucket.Cash) == 100_000m + fee,
                "the same fee reaches anonymous regional suppliers and conserves combined cash");
            Check(contract.Order.Delivered && delivered.Score == openingScore + FixF17Balance.Value.NamedWorkReviewGain &&
                delivered.ProductionCost == openingCost + fee, "the correct title gets the usual delivery benefit and cost");
        }
        else
        {
            Check(contract.Order.F17Failed && buyer.Wallet == walletBeforeDue && cashBook.Vouchers.Count == postingsBeforeDue &&
                SnapshotPool() == poolBeforeDue && rivals.UpcomingReleases.All(row => row.game.Score == openingScore),
                "cancellation or refusal leaves both ledgers and the title untouched");
        }

        var finalWallet = buyer.Wallet;
        string finalPool = SnapshotPool();
        F17SettleRivalCommissions([]);
        F17MatchRivalCommissions();
        Check(Industry.F17RivalCommissions.Count == 0 && buyer.Wallet == finalWallet && SnapshotPool() == finalPool,
            "repeated settlement and matching cannot charge the same work twice");
    }
}
#endif
