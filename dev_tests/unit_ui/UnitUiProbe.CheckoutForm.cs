#if DEBUG
using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

public partial class UnitUiProbe
{
    private const string CheckoutFormFlag = "--checkout-form";

    private async Task CheckCheckoutForm()
    {
        Need(game.GameMonth == 0, "checkout form validation starts in an unclosed career");
        GD.Print("UNIT_UI_SCOPE checkout-form month=0 prospectively request three household questions; no report or consent fixtures");
        foreach (var (metric, label) in new[]
        {
            (DmUnitSurveyClassification.Purchased, "paid"),
            (DmUnitSurveyClassification.PaymentBlocked, "blocked"),
            (DmUnitSurveyClassification.Stockout, "stockout")
        })
        {
            await CheckCoverageCase($"checkout form {label}", () => SubmitCheckoutQuestion(metric, label));
        }
        Need(game.GameMonth == 0, "form checks do not settle a month");
        GD.Print("UNIT_UI_OUT_OF_SCOPE actual household observations, supplier acceptance, consent and delivered report estimates");
        GD.Print($"UNIT_UI_CHECKOUT_RESULT checks={checks}/3 failures={failures.Count} [{string.Join(" | ", failures)}]");
        GetTree().Quit(failures.Count == 0 && checks == 3 ? 0 : 1);
    }

    private async Task SubmitCheckoutQuestion(string metric, string label)
    {
        string buyer = game.DmSurveySessionCompany;
        Need(!string.IsNullOrWhiteSpace(buyer), "the opening career has a real survey buyer session");
        var before = game.GetDmSurveyContracts(buyer).Select(contract => contract.Id).ToHashSet(StringComparer.Ordinal);
        var desk = await OpenCoverageDesk();
        await ShowCheckoutHardware(desk);

        var card = CheckoutFormCard(desk);
        var hiddenQuestion = card.FindChildren("Dm_question", "OptionButton", true, false).OfType<OptionButton>().Single();
        Need(!hiddenQuestion.IsVisibleInTree(), "the dedicated form begins collapsed");
        await CheckoutButton(desk, "Dm_request");
        var question = FindCoverageControl<OptionButton>(CheckoutFormCard(desk), "Dm_question");
        var options = new[] { "paid", "blocked", "stockout" }.Select(key => Loc.Tr(MarketPrefix + key));
        Need(Enumerable.Range(0, question.ItemCount).Select(question.GetItemText).SequenceEqual(options),
            "the dedicated form offers precisely the three household questions");
        Need(HasText(CheckoutFormCard(desk), ResearchText("convenience")) &&
            HasText(CheckoutFormCard(desk), ResearchText("respondentsOnly")),
            "the form labels convenience sampling and states that results describe respondents only");

        // Select a different country first so the USA result is verified through real input too.
        Node LocateCard() => CheckoutFormCard(desk);
        await SelectResearchOption(LocateCard, "Dm_country", "CAN");
        await SelectResearchOption(LocateCard, "Dm_country", "USA");
        await SelectResearchOption(LocateCard, "Dm_question", Loc.Tr(MarketPrefix + (label == "paid" ? "blocked" : "paid")));
        await SelectResearchOption(LocateCard, "Dm_question", Loc.Tr(MarketPrefix + label));
        await CheckoutButton(desk, "Dm_preview");
        card = CheckoutFormCard(desk);
        string preview = LabelText(card);
        Need(new[] { Loc.Tr(MarketPrefix + label), "USA", nameof(Platform.PC), ResearchText("convenience") }.All(value =>
            preview.Contains(value, StringComparison.Ordinal)), "preview displays the selected question, USA, PC and convenience sampling");
        await Capture($"checkout-{label}-preview");

        await CheckoutButton(desk, "Dm_submit");
        var request = game.GetDmSurveyContracts(buyer).Single(contract => !before.Contains(contract.Id));
        var terms = request.Periods.Single().Terms;
        Need(request.Status == DmSurveyContractStatus.Requested && !request.BuyerConfirmed && !request.SupplierConfirmed,
            "real submit creates an unsigned request without granting report access");
        Need(terms.Scope.Metric == metric && terms.Scope.Economies.SequenceEqual(new[] { "USA" }) &&
            terms.Scope.Platform == nameof(Platform.PC) && terms.Scope.Category == DmUnitSurveyClassification.Category &&
            terms.Scope.Audience == "household" && terms.Method == DmSurveyMethod.Convenience &&
            DmUnitSurveyClassification.Supports(terms), "saved request has the legal single-country PC hardware household convenience scope");
        Need(terms.StartMonth > game.GameMonth && terms.ObserveThrough <= terms.DeliveryMonth && terms.TargetEffectiveSamples > 0,
            "opening request is prospective with an ordered observation and delivery window and positive sample target");
        Need(HasText(desk, request.Id), "submit routes to the real contract list and shows the new request");
        Need(!game.GetDmSurveyReports(buyer, null, game.GameMonth).Any(report => report.Scope.Metric == metric),
            "submitting a request does not yield an authorized household report");

        // Reopen without attaching a report, grant or signed contract; the local report view must remain unknown.
        desk = await OpenCoverageDesk();
        await ShowCheckoutHardware(desk);
        await ResearchButton(desk, "Dm_filters");
        await SelectResearchOption(desk, "Dm_region", EconomicRegionCatalog.Label("NA"));
        await SelectResearchOption(desk, "Dm_country", "USA");
        Need(Labels(desk).Any(labelNode => labelNode.Text == $"USA · {ResearchText("unknown")}"),
            "USA without authorized follow-up evidence visibly reports unknown");
        Need(!desk.FindChildren("Dm_evidence", "Button", true, false).OfType<Button>().Any(CoverageControlAlive),
            "unsigned request cannot expose a report card in the fresh opening");
        await Capture($"checkout-{label}-unknown");
        GD.Print($"UNIT_UI_CHECKOUT_REQUEST metric={metric} contract={request.Id} status={request.Status} scope=USA/PC/hardware/household method={terms.Method} report=missing");
    }

    private Task ShowCheckoutHardware(Node desk) => CoverageClick(
        () => CheckoutButtonByCaption(desk, "Dm_hardware", ResearchText("hardware")), "Dm_hardware", resetScroll: true);

    private Task CheckoutButton(Node desk, string name) => CoverageClick(
        () => FindCoverageControl<Button>(CheckoutFormCard(desk), name), name, resetScroll: name == "Dm_request");

    private static Button CheckoutButtonByCaption(Node root, string name, string caption) =>
        root.FindChildren(name, "Button", true, false).OfType<Button>()
            .First(button => CoverageControlAlive(button) && button.Text == caption);

    private static PanelContainer CheckoutFormCard(Node desk) =>
        desk.FindChildren("Dm_request", "Button", true, false).OfType<Button>()
            .Where(CoverageControlAlive).Select(button => EnumerableAncestors(button).OfType<PanelContainer>().FirstOrDefault())
            .OfType<PanelContainer>().Distinct().Single(panel => Labels(panel).Any(label =>
                label.Text.Contains(Loc.Tr(MarketPrefix + "sales"), StringComparison.Ordinal) &&
                label.Text.Contains(Loc.Tr(MarketPrefix + "households"), StringComparison.Ordinal) &&
                label.Text.Contains(nameof(Platform.PC), StringComparison.Ordinal)));

    private static System.Collections.Generic.IEnumerable<Node> EnumerableAncestors(Node node)
    {
        for (var parent = node.GetParent(); parent != null; parent = parent.GetParent()) yield return parent;
    }
}
#endif
