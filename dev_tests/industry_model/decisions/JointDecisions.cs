#if DEBUG
using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class JointCareer
{
    private async Task Probedecisions()
    {
        const CompanyEquityRound round = CompanyEquityRound.Angel;
        const double fraction = .15;
        const string receipt = "industry.company_finance.equity_inflow";
        async Task Desktop()
        {
            for (int i = 0; i < 16; i++) await Frame();
            if (VisibleControls().Any(c => c.Name == "DeclineTutorial")) await Click("DeclineTutorial");
            await Click("app:industry");
            await Click("Chronicle_capital");
        }
        double Ownership() => game.ReadPlayerCorporateCapital().FounderFraction;
        int PrivateShares() => game.GetCompanyFinance().PrivateShares;
        ResourceManager.CashEntry[] Receipts() => game.ResMgr.Cashbook.Where(e => e.ReasonKey == receipt).ToArray();
        async Task<string> Refresh()
        {
            await Click("ChronicleRefresh");
            string text = Target("ChronicleRows").FindChildren("*", "Label", true, false).OfType<Label>()
                .Single(l => l.Text.Contains(Ownership().ToString("P1"))).Text;
            Check(text.Contains($"¥{game.ReadPlayerCorporateCapital().Valuation.Equity:N0}"), "stale valuation after refresh");
            return text;
        }
        async Task<Button> OpenOffer()
        {
            await Click("ChronicleFinance");
            var section = VisibleControls().OfType<Button>().Single(b => b.Text == Loc.Tr(receipt));
            await Click(section.Name.ToString());
            var body = section.GetParent().GetChild<Control>(section.GetIndex() + 1);
            return body.FindChildren("*", "Button", true, false).OfType<Button>()
                .Single(b => b.IsVisibleInTree() && b.Text == Loc.Tr("ui.confirm"));
        }
        await Open("gui");
        // The common UI sandbox starts with ¥100M; size this firm below the ¥2M angel pool.
        game.ResMgr.SetCashDuringPlay(1000000, "cash_adjustment");
        await Desktop();
        string initialText = await Refresh();
        var quote = game.PreviewPlayerCompanyEquity(round, fraction);
        var cash = game.ResMgr.Money;
        double ownership = Ownership();
        int shares = PrivateShares();
        Log("decision-quote", new { cash, ownership, shares, initialText, quote });
        Check(quote.Available && quote.ClosingMonth == 3 && Receipts().Length == 0, "angel fixture ineligible: " + quote.Reason);
        var confirm = await OpenOffer();
        Check(!confirm.Disabled, "valid angel issue disabled");
        await Click(confirm.Name.ToString());
        var request = game.PlayerCompanyEquityApplication;
        Check(request == new F22EquityApplication(round, fraction, 0, 3) && game.ResMgr.Money == cash &&
            Ownership() == ownership && PrivateShares() == shares && Receipts().Length == 0, "submission posted money or shares prematurely");
        Log("decision-pending", new { request, cash, ownership, shares });
        game.CloseAll();
        await Frame(); await Frame();
        for (int m = 1; m <= 3; m++)
        {
            await Step(m);
            if (m < 3) Check(game.PlayerCompanyEquityApplication == request && Receipts().Length == 0, "early close");
        }
        var result = game.PlayerCompanyEquityResult;
        var entries = Receipts();
        var closedCash = game.ResMgr.Money;
        var closedExact = game.ResMgr.ExactCash;
        double closedOwnership = Ownership();
        int closedShares = PrivateShares();
        Log("decision-close", new { result, entries, closedCash, closedExact, closedOwnership, closedShares });
        Check(game.PlayerCompanyEquityApplication == null && result is { Round: round, Month: 3, Proceeds: > 0, ReasonKey: null }, "quarterly issue failed");
        Check(entries.Length == 1 && entries[0].Category == "stock" && entries[0].ExactPosting == result.Proceeds &&
            entries[0].Amount == (float)result.Proceeds, "missing or duplicate equity posting");
        Check(closedOwnership < ownership && closedOwnership == quote.FounderFraction && closedShares - shares == quote.Shares &&
            (game.GetCompanyFinance().RaisedRounds & 1) != 0, "issued shares or founder dilution mismatch");
        string settled = State();
        string save = Checkpoint("decisions-closed");
        await Open("gui", save, 3);
        State(settled);
        Check(game.PlayerCompanyEquityResult == result && game.PlayerCompanyEquityApplication == null &&
            Ownership() == closedOwnership && PrivateShares() == closedShares && game.ResMgr.Money == closedCash &&
            game.ResMgr.ExactCash == closedExact && Receipts().Single().ExactPosting == result.Proceeds, "closed issue lost on reload");
        await Desktop();
        string refreshed = await Refresh();
        Check(initialText != refreshed, "capital summary still shows opening quote");
        var restricted = await OpenOffer();
        string reason = game.PreviewPlayerCompanyEquity(round, fraction).Reason;
        Check(restricted.Disabled && !string.IsNullOrWhiteSpace(reason) && restricted.TooltipText == reason &&
            restricted.GetParent().GetChildren().OfType<Label>().Any(l => l.IsVisibleInTree() && l.Text == reason), "missing duplicate-round rejection");
        string before = State();
        int ledgerCount = game.ResMgr.Cashbook.Count;
        bool duplicate = game.TrySubmitPlayerCompanyEquity(round, fraction);
        Check(!duplicate && game.PlayerCompanyEquityApplication == null && game.PlayerCompanyEquityResult == result &&
            game.ResMgr.Money == closedCash && game.ResMgr.ExactCash == closedExact && Ownership() == closedOwnership &&
            PrivateShares() == closedShares && game.ResMgr.Cashbook.Count == ledgerCount && Receipts().Length == 1, "rejected duplicate mutated accounts");
        string after = State(before);
        Log("decision-rejected", new { refreshed, reason, restricted.Disabled, duplicate, before, after,
            cash = game.ResMgr.Money, ownership = Ownership(), shares = PrivateShares(), ledgerCount, result });

        game.CloseAll();
        await Frame(); await Frame();
        await Click("app:industry");
        await Click("Chronicle_macro");
        await Click("ChronicleDistribution");
        await Click("U02Tab3");
        FixF02ChannelQuote[] Offers() => WorldOpening.RegionIds.Select(region => game.FixF02PreviewGameChannel(region, true))
            .Where(q => !q.Enabled && !q.Open && q.DueNow > 0 && q.BlockReason == null).OrderBy(q => q.DueNow).ToArray();
        var offer = Offers().First();
        var openingCash = game.ResMgr.Money;
        var openingExact = game.ResMgr.ExactCash;
        int ChannelPostings() => game.ResMgr.Cashbook.Count(e => e.Category == "publishing" && e.Detail == offer.Region);
        int countBefore = ChannelPostings();
        Check(offer.Entry > 0 && offer.DueNow == offer.Entry + offer.Monthly, "first month channel price mismatch");
        await Click("U02Channel" + offer.Region);
        var opened = game.FixF02PreviewGameChannel(offer.Region, true);
        var payment = game.ResMgr.Cashbook.Last();
        var recorded = Loc.UiText("已登记", "Recorded");
        Check(VisibleControls().OfType<Label>().Any(l => l.Text == recorded) && opened.Enabled && opened.Open &&
            opened.DueNow == 0 && opened.Entry == 0 && payment.Category == "publishing" && payment.Detail == offer.Region &&
            payment.Amount == -offer.DueNow && Math.Abs(openingCash - game.ResMgr.Money - offer.DueNow) < 1,
            "channel did not open or posting disagrees with quote");
        var afterExact = game.ResMgr.ExactCash;
        int countAfter = ChannelPostings();
        Check(countAfter == countBefore + 1 && payment.ExactBalance == afterExact &&
            (!payment.ExactPosting.HasValue || payment.ExactPosting.Value == -offer.DueNow) &&
            OpeningAmount.TryRead(openingExact, out var prior) && OpeningAmount.TryRead(afterExact, out var paid) &&
            paid.Plus(OpeningAmount.FromWhole(offer.DueNow)).CompareTo(prior) == 0, "channel exact wallet or receipt count mismatch");
        Log("channel-paid", new { offer, opened, openingCash, afterCash = game.ResMgr.Money, openingExact, afterExact,
            countBefore, countAfter, payment.ExactPosting, payment, recorded });
        // An intervening expense invalidates another displayed quote. The rejection baseline starts after the expense.
        var stale = Offers().First();
        string button = "U02Channel" + stale.Region;
        Check(Target(button) is Button { Disabled: false }, "second quote not actionable");
        game.ResMgr.SetCashDuringPlay(stale.DueNow - 1, "cash_adjustment");
        var insufficient = game.FixF02PreviewGameChannel(stale.Region, true);
        Check(!string.IsNullOrEmpty(insufficient.BlockReason), "cash restriction absent");
        var lowCash = game.ResMgr.Money;
        var lowExact = game.ResMgr.ExactCash;
        int postings = game.ResMgr.Cashbook.Count;
        string priorHash = State();
        await Click(button);
        string refusal = Loc.UiText("条件已变化，请核对现金、权利与供货状态。", "Check current cash, rights and supply.");
        var labels = VisibleControls().OfType<Label>().Select(l => l.Text).ToArray();
        Check(labels.Contains(refusal) && labels.Contains(insufficient.BlockReason) && Target(button) is Button { Disabled: true },
            "stale channel quote did not report refusal");
        Check(game.FixF02PreviewGameChannel(stale.Region, true) == insufficient && game.ResMgr.Money == lowCash &&
            game.ResMgr.ExactCash == lowExact && game.ResMgr.Cashbook.Count == postings && Ownership() == closedOwnership &&
            game.FixF02PreviewGameChannel(offer.Region, true) == opened, "channel refusal mutated state");
        string finalHash = State(priorHash);
        Log("channel-refused", new { stale, insufficient, refusal, lowCash, afterCash = game.ResMgr.Money, postings, priorHash, finalHash });
    }
}
#endif
