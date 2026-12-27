using Godot;
using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;

public partial class AcquisitionCareer : Node
{
    public override async void _Ready()
    {
        try {
            GlobalSettings.EnsureLoaded();
            GlobalSettings.IndustryCareerStarted = true;
            GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = false;
            GlobalSettings.TutorialCompleted = true;
            GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = GlobalSettings.AutoSaveEnabled = false;
            GD.Seed(198001);
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.EnableIndustryHeadless();
            game.SetIndustryReplaySeed(198001);
            game.Founder.HasCreated = true;
            game.Paused = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int frame = 0; frame < 180 && game.Engines.Count == 0; frame++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            game.Revision08AcquisitionChecks(OS.GetCmdlineUserArgs().FirstOrDefault());
            GD.Print("REVISION08 PASS");
            GetTree().Quit();
        } catch (Exception error) {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
    }
}

public partial class GameManager
{
    private static void AcquisitionCheck(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    internal void Revision08AcquisitionChecks(string frozenSave)
    {
        Paused = true;
        CloseIndustryHeadlessMonth();
        if (!string.IsNullOrEmpty(frozenSave)) {
            const string openingSave = "user://revision08-opening.json";
            AcquisitionCheck(SaveGame(openingSave) && LoadGame(frozenSave), "load frozen pre-change save");
            var oldTarget = MarketRivals.Firms.FirstOrDefault(f => CanBuyRival(f, RivalPlayer));
            AcquisitionCheck(oldTarget != null, "frozen save has an eligible acquisition target");
            var oldQuote = RequestRivalAcquisitionOffer(oldTarget.Name);
            AcquisitionCheck(oldQuote.Success && CancelRivalAcquisitionOffer(oldQuote.Offer), "frozen save can use the new negotiation");
            AcquisitionCheck(LoadGame(openingSave), "restore opening fixture after frozen save");
            GD.Print("REVISION08 frozen legacy save loads and supports the new offer flow");
        }
        var firms = MarketRivals.Firms.Where(f => CanBuyRival(f, RivalPlayer) && !RivalAtValidation(f))
            .OrderBy(f => f.Name, StringComparer.Ordinal).ToArray();
        AcquisitionCheck(firms.Length >= 4, $"independent fixture targets: {firms.Length}/{MarketRivals.Firms.Count}");
        string a = firms[0].Name, b = firms[1].Name, c = firms[2].Name, d = firms[3].Name;
        void Unchanged(float cash, int rows, string failure) =>
            AcquisitionCheck(_res.Money == cash && _res.Cashbook.Count == rows, failure + " changed buyer cash or ledger");

        var lender = RivalStudio(d);
        lender.PostCash(10000000, StudioCashKind.PaidIn, "revision08-fixture");
        const double bid = 1000000;
        foreach (var firm in firms.Take(3))
            Intel.Record(CompetitorCompanyId(firm.Name), new("expo", "fixture", GameMonth, GameMonth, 100));
        var candidates = ReadAcquisitionClose(firms);
        AcquisitionCheck(candidates.Issuers.Any(s => s.Name == a) && candidates.Issuers.Any(s => s.Name == c),
            "candidate evidence makes both issuers eligible for the snapshot");
        AcquisitionCheck(ExecutableCompetitorBid(d, a, bid, true) && ExecutableCompetitorBid(d, c, bid, true),
            "both competitor bids eligible before target holds");

        // Exercise the actual save/load path using the pre-change single-target ending block.
        const string legacySave = "user://revision08-legacy.json";
        Endings.SetTakeoverTarget(RivalStudio(a));
        AcquisitionCheck(SaveGame(legacySave), "legacy-shaped save write");
        using (var saved = JsonDocument.Parse(Godot.FileAccess.GetFileAsBytes(legacySave))) {
            AcquisitionCheck(saved.RootElement.GetProperty("endings").GetProperty("PendingTakeover").GetString() == a,
                "old serialized pending target");
            AcquisitionCheck(!saved.RootElement.GetProperty("industryCampaign").GetProperty("Rivals")
                .GetProperty("Firms").EnumerateArray().Any(f => f.TryGetProperty("AcquisitionOffer", out _)), "no new required save fields");
        }
        AcquisitionCheck(LoadGame(legacySave) && Endings.PendingTakeover == a, "legacy target restored by production load");
        AcquisitionCheck(RequestRivalAcquisitionOffer(a).Reason == "locked", "old hold locks target A");
        var oldCandidates = ReadAcquisitionClose(MarketRivals.Firms.Where(IndependentRival).ToArray());
        AcquisitionCheck(!oldCandidates.Issuers.Any(s => s.Name == a) && oldCandidates.Issuers.Any(s => s.Name == c),
            "competitor snapshot still admits an unlocked issuer when a legacy target is pending");
        var legacyOther = RequestRivalAcquisitionOffer(b);
        AcquisitionCheck(legacyOther.Success && CancelRivalAcquisitionOffer(legacyOther.Offer), "old hold leaves target B eligible");
        float legacyCash = _res.Money;
        _res.Money = 1;
        int legacyLedger = _res.Cashbook.Count;
        Endings.ResolveTakeover(true);
        AcquisitionCheck(!Endings.HasPendingTakeover && !Endings.IsRetained(a), "old held takeover clears after failed settlement");
        Unchanged(1, legacyLedger, "legacy hostile takeover with insufficient funds");
        _res.Money = legacyCash;

        var initial = _res.Money;
        var ledger = _res.Cashbook.Count;
        var first = RequestRivalAcquisitionOffer(a);
        var second = RequestRivalAcquisitionOffer(b);
        AcquisitionCheck(first.Success && second.Success, "parallel offers for different targets");
        AcquisitionCheck(RequestRivalAcquisitionOffer(a).Reason == "locked" &&
            PurchaseRivalAcquisition(b, false).Reason == "locked", "duplicate request and one-step purchase cannot bypass lock");
        var lockedCandidates = ReadAcquisitionClose(MarketRivals.Firms.Where(IndependentRival).ToArray());
        AcquisitionCheck(!lockedCandidates.Issuers.Any(s => s.Name == a || s.Name == b) &&
            lockedCandidates.Issuers.Any(s => s.Name == c), "two quotes exclude only their respective target from planning");
        AcquisitionCheck(!ExecutableCompetitorBid(d, a, bid, true) && ExecutableCompetitorBid(d, c, bid, true),
            "competitor settlement only checks the bid's target lock");
        AcquisitionCheck(CounterRivalAcquisitionOffer(first.Offer, double.NaN).Reason == "invalid_counter" && !first.Offer.CounterUsed,
            "invalid amount preserves the counter");
        AcquisitionCheck(CounterRivalAcquisitionOffer(first.Offer, 1).Reason == "counter_too_low" && first.Offer.CounterUsed,
            "shareholder rejection gives a reason");
        AcquisitionCheck(CounterRivalAcquisitionOffer(first.Offer, first.Price - 1).Reason == "counter_used",
            "cannot submit a second valid counter");
        var counter = CounterRivalAcquisitionOffer(second.Offer, Math.Ceiling(second.Price) - 1);
        AcquisitionCheck(counter.Success && counter.Price < second.Price, "independent target accepts one counter");
        Unchanged(initial, ledger, "unsettled offers and counters");
        AcquisitionCheck(CancelRivalAcquisitionOffer(first.Offer), "cancel first target");
        var replacement = RequestRivalAcquisitionOffer(a);
        AcquisitionCheck(replacement.Success && !CancelRivalAcquisitionOffer(first.Offer) &&
            AcceptRivalAcquisitionOffer(first.Offer).Reason == "offer_expired", "stale handle cannot cancel or settle replacement");
        AcquisitionCheck(CancelRivalAcquisitionOffer(replacement.Offer), "cancel replacement");

        _res.Money = 1;
        ledger = _res.Cashbook.Count;
        AcquisitionCheck(AcceptRivalAcquisitionOffer(second.Offer).Reason == "funds" &&
            RequestRivalAcquisitionOffer(b).Reason == "locked", "insufficient funds keeps the agreed offer for retry");
        AcquisitionCheck(PurchaseRivalAcquisition(c, false).Reason == "funds", "unaffordable one-step deal has a reason");
        Unchanged(1, ledger, "unaffordable acceptance and one-step deal");

        _res.Money = 100000000;
        initial = _res.Money;
        ledger = _res.Cashbook.Count;
        var negotiated = AcceptRivalAcquisitionOffer(second.Offer);
        AcquisitionCheck(negotiated.Success && negotiated.Price == (float)counter.Price &&
            Math.Abs((initial - _res.Money) - negotiated.Price) <= 8 && _res.Cashbook.Count == ledger + 1 &&
            RivalShareController(RivalStudio(b)) == RivalPlayer && Endings.IsRetained(b), "settle negotiated price once and transfer control");
        initial = _res.Money;
        ledger = _res.Cashbook.Count;
        AcquisitionCheck(AcceptRivalAcquisitionOffer(second.Offer).Reason == "offer_expired", "cannot replay settled quote");
        Unchanged(initial, ledger, "duplicate acceptance");
        var oneStep = PurchaseRivalAcquisition(c, false);
        AcquisitionCheck(oneStep.Success && Math.Abs((initial - _res.Money) - oneStep.Price) <= 8 && _res.Cashbook.Count == ledger + 1 &&
            RivalShareController(RivalStudio(c)) == RivalPlayer, "existing one-step path settles at current asking price");
        GD.Print("REVISION08 parallel quotes, old save, once-only counter, no failed debit, direct and negotiated closing passed");

        Revision08RescueCheck(RivalStudio(d), RivalStudio(a));
        Revision08CoalitionCheck(d, a);
    }

    private void Revision08RescueCheck(AIStudio target, AIStudio lender)
    {
        target.IsListed = true;
        target.SharePrice = 10;
        target.SharesOutstanding = 100000;
        target.Shareholders.Clear();
        target.Shareholders[StudioShares.Founder] = 100000;
        RefreshDiplomats();
        foreach (var actor in Diplomacy.Actors.Where(a => a.Id > 0)) {
            var existing = DipPair(actor.Name, RivalPlayer);
            if (existing != null) DipBuyer(actor.Name, RivalPlayer, existing).Threat = 0;
        }
        var relation = DipPair(lender.Name, RivalPlayer, true);
        DipBuyer(lender.Name, RivalPlayer, relation).Threat = 1;
        lender.PostCash(10000000, StudioCashKind.PaidIn, "revision08-fixture");
        var opening = _res.Money;
        var ledger = _res.Cashbook.Count;
        var targetCash = target.Money;
        var offer = RequestRivalAcquisitionOffer(target.Name, true);
        AcquisitionCheck(offer.Success, $"hostile quote rejected before loan check: {offer.Reason}");
        var blocked = AcceptRivalAcquisitionOffer(offer.Offer);
        AcquisitionCheck(blocked.Reason == "rescue_loan" && !string.IsNullOrWhiteSpace(RivalAcquisitionFailureText(target.Name, blocked)),
            "rescued target gives an explicit loan reason");
        AcquisitionCheck(_res.Money == opening && _res.Cashbook.Count == ledger && target.Money > targetCash &&
            target.Shareholders.GetValueOrDefault(StudioShares.Player) == 0 && !Endings.IsRetained(target.Name) &&
            !RivalAcquisitionLocked(FindRivalFirm(target.Name)), "rescue loan funded with no buyer debit or transfer and target unlocked");
        var rescue = DipPair(lender.Name, target.Name);
        rescue.KnightLoan = 0;
        var action = ActionType.HostileTakeover;
        AcquisitionCheck(CorpActions.Execute(action, target, null, new Random(42)), "corporate desk opens hostile quote");
        var pending = ActiveRivalAcquisitionOffer(FindRivalFirm(target.Name));
        AcquisitionCheck(pending is { Hostile: true } && _acquisitionWindows.TryGetValue(pending, out var window) &&
            _res.Money == opening && _res.Cashbook.Count == ledger && rescue.KnightLoan == 0,
            "opening corporate quote does not trigger the rescue or debit cash");
        var accept = _acquisitionWindows[pending].FindChild("AcquisitionAccept", true, false) as Button;
        AcquisitionCheck(accept != null, "corporate quote offers acceptance");
        accept.EmitSignal(Button.SignalName.Pressed);
        var status = _acquisitionWindows[pending].FindChild("AcquisitionStatus", true, false) as Label;
        AcquisitionCheck(status?.Text == RivalAcquisitionFailureText(target.Name, blocked) && rescue.KnightLoan > 0 &&
            _res.Money == opening && _res.Cashbook.Count == ledger && !RivalAcquisitionLocked(FindRivalFirm(target.Name)),
            "corporate quote displays rescue reason without buyer debit or target lock");
        GD.Print("REVISION08 hostile rescue reason and no debit verified through both entry points");
    }

    private void Revision08CoalitionCheck(string target, string peer)
    {
        var actor = Diplomacy.Company(Diplomacy.CompanyId(target));
        var other = Diplomacy.Company(Diplomacy.CompanyId(peer));
        AcquisitionCheck(actor != null && other != null && ActiveDiplomacyMajors().Contains(other.Id), "coalition fixture members");
        actor.DominantQuarters = 2;
        actor.PoolClosed = -1;
        actor.PoolStart = 0;
        actor.JoinedPool = true;
        var playerPair = DipPair(RivalPlayer, target, true);
        var otherPair = DipPair(peer, target, true);
        foreach (var pair in new[] { playerPair, otherPair }) {
            pair.Trust = -1;
            pair.ComplaintUntil = 0;
        }
        DipBuyer(RivalPlayer, target, playerPair).Threat = 1;
        DipBuyer(peer, target, otherPair).Threat = 1;
        var row = Intel.Register(0);
        _devMgr.IsListed = false;
        row.MarketTurnover = 100000000;
        var time = new DiplomacyDecisionTime(GameMonth, RivalQuarter, false);
        CompetitorCoalitionOrder ReadIntent() => CaptureDiplomacyCoalitions(time).SingleOrDefault(o => o.Target == actor.Id);
        _res.Money = 1;
        var lowCashOrder = ReadIntent();
        _res.Money = 100000000;
        var highCashOrder = ReadIntent();
        AcquisitionCheck(lowCashOrder?.Victims.Contains(0) == true && highCashOrder?.Victims.Contains(0) == true &&
            JsonSerializer.Serialize(lowCashOrder) == JsonSerializer.Serialize(highCashOrder), "private cash cannot affect signed intention");
        // Force the estimated cash below both affordability gates without touching the wallet.
        row.MarketTurnover = 1;
        AcquisitionCheck(ReadIntent()?.Victims.Contains(0) != true && ReadIntent()?.Complaints.Contains(0) != true,
            "changing the observed cash alone changes the plan");
        GD.Print("REVISION08 cash estimate changes intent while actual wallet alone does not");
    }
}
