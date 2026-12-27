using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;

public partial class SealedAuctionQueueCareer : Node
{
    public override async void _Ready()
    {
        try {
            const ulong seed = 42;
            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = 1;
            Loc.Init();
            GlobalSettings.IndustryCareerStarted = GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = false;
            GlobalSettings.CustomSavePath = "";
            StudioSaveLibrary.ActivePath = null;
            GlobalSettings.TutorialCompleted = true;
            GlobalSettings.AutoSaveEnabled = GlobalSettings.ReportPopupsEnabled = GlobalSettings.WindowGuidesEnabled = false;
            GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            GD.Seed(seed);
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.EnableIndustryHeadless();
            game.SetIndustryReplaySeed(seed);
            game.SetCareerOpening(2010, "NA", "100000000");
            game.Founder.HasCreated = true;
            game.Founder.Name = "Sealed Auction Founder";
            game.Paused = true;
            await Frame();
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int i = 0; i < 180 && game.Engines.Count == 0; i++) await Frame();
            if (!game.HasStudioClock || !game.HasIndustryCampaign || game.GameMonth != 0 || game.Engines.Count == 0)
                throw new InvalidOperationException("The production career did not open at month zero");
            game.CloseAll();
            game.CheckSealedAuctionQueue();
            GetTree().CurrentScene = this;
            game.QueueFree();
            await Frame();
            await Frame();
            GD.Print("SEALED_AUCTION_QUEUE_PASS");
            GetTree().Quit();
        } catch (Exception error) {
            GD.PrintErr("SEALED_AUCTION_QUEUE_FAIL " + error);
            GetTree().Quit(1);
        }
    }

    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
}

public partial class GameManager
{
    private static void RequireSealedAuction(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }

    private string SealedAuctionBooks() => JsonSerializer.Serialize(new {
        lots = Engineering.EquipmentAuctions,
        player = new { _res.Money, _res.Cashbook, PlayerEquipmentRestrictedCash },
        rivals = _competitor.Studios.Select(s => new { s.Name, s.Money, s.CashRemainder, s.FinanceBook, cashBook = s.CashCompany?.CashBook })
    });

    private int[] PrepareSealedAuctionBidders()
    {
        EnsureCompetitorPopulation();
        // Use actual company registration and production quoting. Six consecutive IDs always
        // contain four IDs starting on slot 1, whose lowest ID signs last in the fixture.
        var admitted = new int[6];
        for (int i = 0; i < admitted.Length; i++) {
            var studio = new AIStudio {
                Name = $"Sealed Equipment Fixture {i}", FoundedMonth = -24,
                EmployeeCount = 20, Money = 2_000_000, SharesOutstanding = 100,
                Reputation = 45, Fans = 1000
            };
            studio.Shareholders.Add(StudioShares.Founder, studio.SharesOutstanding);
            _competitor.Studios.Add(studio);
            AddRival(studio, "silicon", "foundry", RivalQuarter, IndustryYear);
            admitted[i] = CompetitorCompanyId(studio.Name);
        }
        int first = Array.FindIndex(admitted, id => id > 0 && id % 3 == 1);
        RequireSealedAuction(first >= 0 && first <= 2 && admitted.SequenceEqual(Enumerable.Range(admitted[0], admitted.Length)),
            "The fixture needs six consecutive registered companies");
        int[] bidders = admitted[first..(first + 4)];
        foreach (var firm in MarketRivals.Firms) {
            firm.LastOrders = 0;
            if (firm.Manufacturing != null) firm.Manufacturing.Ewma = 0;
        }
        foreach (int id in bidders) {
            var company = PopulationById(id);
            var firm = FindRivalFirm(company.Name);
            var fab = company.Divisions.Single(d => d.Kind == EmpireKind.Fab);
            fab.Hub = "NA";
            var board = BoardFor(id);
            board.Mode = CompetitorGovernanceMode.FOUNDER_PRIVATE;
            board.Dna[0] = 1;
            // Healthy wallets, identical priority and ample retail demand drive the real quotes to the common ceiling.
            firm.Price = 10_000;
            firm.LastOrders = 10_000_000;
            RequireSealedAuction(IndependentRival(firm) && PopulationCanInstall(company.Name, 2) && RivalStudio(company.Name).Audited,
                $"Company {id} must be an audited and eligible equipment buyer");
        }
        MarketRivals.Firms.Reverse();
        return bidders;
    }

    internal void CheckSealedAuctionQueue()
    {
        RequireSealedAuction(EquipmentMarketAvailable, "The opening snapshot must enable the equipment market");
        const int firstSigningMonth = 8;
        GameMonth = firstSigningMonth;
        var bidders = PrepareSealedAuctionBidders();
        var studios = bidders.ToDictionary(id => id, id => RivalStudio(PopulationById(id).Name));
        var openingCash = studios.ToDictionary(pair => pair.Key, pair => pair.Value.Money);
        int EscrowCount(int id) => studios[id].CashCompany.CashBook.Vouchers.Count(v => v.Kind == StudioCashKind.Escrow);
        var openingPosts = bidders.ToDictionary(id => id, EscrowCount);
        BalanceModDB.Overrides["annual_equipment_units"] = 1;
        try {
            KernelPhase = IndustryKernelPhase.Market;
            TickEquipmentAuctions();
            var book = CurrentEquipmentAuction;
            RequireSealedAuction(book is { Sealed: true, Cleared: -1, Supply: 1, Bids.Count: 0 } && book.Close == firstSigningMonth + 3,
                "The market phase must open a real sealed yearbook with one unit and no immediate AI bids");

            for (int signingMonth = firstSigningMonth; signingMonth < book.Close; signingMonth++) {
                string beforeSigning = SealedAuctionBooks();
                KernelPhase = IndustryKernelPhase.Rivals;
                IndexRivalDecisionRoster();
                PlanIndustryRivalResourceOrders();
                var signed = Industry.RivalResourceOrders;
                int[] expected = bidders.Where(id => id % 3 == signingMonth % 3).ToArray();
                RequireSealedAuction(signed is { Equipment.Length: > 0 } && signed.EffectiveMonth == signingMonth + 1 &&
                    signed.AuctionYear == book.Year && signed.Equipment.Select(o => o.CompanyId).SequenceEqual(expected),
                    $"Month {signingMonth} must queue only its company slot in ascending ID order for the next month");
                RequireSealedAuction(beforeSigning == SealedAuctionBooks(), $"Month {signingMonth} signing changed settled books");

                KernelPhase = IndustryKernelPhase.Macro;
                ApplyIndustryRivalResourceOrders();
                RequireSealedAuction(ReferenceEquals(signed, Industry.RivalResourceOrders) && beforeSigning == SealedAuctionBooks(),
                    $"Month {signingMonth} consumed, submitted or charged an early order");

                // Exercise the queue shape also used by saves before the next macro pass.
                Industry.RivalResourceOrders = JsonSerializer.Deserialize<IndustryRivalResourceOrders>(JsonSerializer.Serialize(signed));
                GameMonth = signingMonth + 1;
                var previous = book.Bids.ToArray();
                ApplyIndustryRivalResourceOrders();
                RequireSealedAuction(Industry.RivalResourceOrders == null && book.Cleared == -1 && previous.All(book.Bids.Contains) &&
                    book.Bids.Count == previous.Length + expected.Length &&
                    book.Bids.Select(b => b.CompanyId).SequenceEqual(book.Bids.Select(b => b.CompanyId).Distinct().Order()),
                    $"Month {GameMonth} must apply each queued offer once and keep the sealed book in company ID order");
                foreach (var offer in signed.Equipment) {
                    var bid = book.Bids.Single(b => b.CompanyId == offer.CompanyId);
                    int id = offer.CompanyId;
                    var posts = studios[id].CashCompany.CashBook.Vouchers;
                    RequireSealedAuction(bid.Buyer == offer.Company && bid.Region == offer.Region && bid.Tier == offer.Tier && bid.Price == offer.Price &&
                        bid.Result == EquipmentBidResult.Pending && bid.Deposit > 0 && bid.Frozen == bid.Deposit && bid.Paid == 0 &&
                        (double)openingCash[id] - studios[id].Money == bid.Frozen && EscrowCount(id) == openingPosts[id] + 1 &&
                        posts[^1] is { Kind: StudioCashKind.Escrow } debit && debit.Month == GameMonth && debit.Amount == -bid.Frozen,
                        $"Company {id} must submit the signed offer and its only escrow debit in month {GameMonth}");
                }
                string afterSubmission = SealedAuctionBooks();
                ApplyIndustryRivalResourceOrders();
                RequireSealedAuction(afterSubmission == SealedAuctionBooks(), $"Month {GameMonth} replay charged escrow again");

                KernelPhase = IndustryKernelPhase.Market;
                TickEquipmentAuctions();
                if (GameMonth < book.Close)
                    RequireSealedAuction(afterSubmission == SealedAuctionBooks(), $"Market cleared early in month {GameMonth}");
                GD.Print($"SEALED_AUCTION_SLOT signed={signingMonth} submitted={GameMonth} ids={string.Join(',', expected)}");
            }

            RequireSealedAuction(book.Cleared == book.Close && book.Bids.Count == bidders.Length &&
                book.Bids.All(b => b.Price == book.Bids[0].Price && b.EffectiveBid > 0 && b.EffectiveBid == book.Bids[0].EffectiveBid) &&
                book.Bids.Count(b => b.Awarded) == 1,
                "The closing market phase must clear one unit against real equal-price and equal-score bids");
            var low = book.Bids[0];
            var high = book.Bids[^1];
            RequireSealedAuction(CompareEquipmentOffers(high, low) > 0 && CompareEquipmentOffers(low, high) < 0,
                "Equal scores must compare by company ID regardless of input order");
            RequireSealedAuction(book.Bids.Single(b => b.Awarded).CompanyId == bidders[0],
                "An equal scoring bid signed earlier must lose the tie to the lower company ID");
            foreach (var bid in book.Bids) {
                int id = bid.CompanyId;
                RequireSealedAuction(bid.Frozen == 0 && bid.RefundDue == 0 && bid.Deposit == bid.Paid + bid.Released &&
                    (double)openingCash[id] - studios[id].Money == bid.Paid &&
                    EscrowCount(id) == openingPosts[id] + (bid.Awarded ? 1 : 2) &&
                    (bid.Awarded ? bid.Result == EquipmentBidResult.InTransit && bid.Paid == bid.Deposit && bid.Due == book.Close + bid.Lead :
                        bid.Result == EquipmentBidResult.Outbid && bid.Paid == 0 && bid.Released == bid.Deposit && bid.ReleasedTo == bid.Buyer &&
                        studios[id].CashCompany.CashBook.Vouchers[^1] is { Kind: StudioCashKind.Escrow } refund &&
                        refund.Month == book.Close && refund.Amount == bid.Deposit),
                    $"Company {id} must capitalize or refund its original deposit exactly once at clearing");
            }
            string cleared = SealedAuctionBooks();
            TickEquipmentAuctions();
            KernelPhase = IndustryKernelPhase.Rivals;
            IndexRivalDecisionRoster();
            PlanIndustryRivalResourceOrders();
            RequireSealedAuction(cleared == SealedAuctionBooks() && Industry.RivalResourceOrders?.Equipment.Length is null or 0,
                "Replaying close or planning after the deadline must not change the cleared book or queue another bid");
            GD.Print($"SEALED_AUCTION_CLOSE month={book.Cleared} winner={bidders[0]} price={book.Bids[0].Price} refunds={bidders.Length - 1}");
        } finally {
            KernelPhase = null;
            BalanceModDB.Overrides.Remove("annual_equipment_units");
        }
    }
}
