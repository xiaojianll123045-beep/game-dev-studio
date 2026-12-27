using System;
using System.Globalization;
using System.Linq;
using Godot;

public partial class GameManager
{
    private static string NegotiationText(string key, params object[] args) => Loc.TrF("industry.tech.negotiation." + key, args);

    private static OptionButton LicenseTermPicker(Container parent)
    {
        var picker = OpenSourcePicker(parent, NegotiationText("term"));
        foreach (var months in TechnologyTrade.Value.NegotiatedTermMonths)
        {
            picker.AddItem(NegotiationText("months", months));
            picker.SetItemMetadata(picker.ItemCount - 1, months);
        }
        picker.Select(0);
        return picker;
    }

    private static int SelectedTerm(OptionButton picker) => picker.GetItemMetadata(picker.Selected).AsInt32();

    private static LineEdit LicensePriceEntry(Container parent, double price)
    {
        var edit = new LineEdit { PlaceholderText = NegotiationText("price"), AccessibilityName = NegotiationText("price"),
            Text = price.ToString("0", CultureInfo.CurrentCulture), SelectAllOnFocus = true };
        parent.AddChild(edit);
        return edit;
    }

    private static double ReadLicensePrice(LineEdit price) => double.TryParse(price.Text, NumberStyles.Number,
        CultureInfo.CurrentCulture, out var value) && double.IsFinite(value) && value > 0 && value == Math.Truncate(value) ? value : 0;

    private void BuildNegotiatedTechnologySales(Container parent)
    {
        var titles = PlayerLicensableTitles().ToArray();
        if (titles.Length == 0) return;
        var card = WorkspaceUi.Card(parent);
        WorkspaceUi.Heading(card, NegotiationText("negotiate"));
        var picker = OpenSourcePicker(card, TechText("licensing"));
        foreach (var id in titles) picker.AddItem(TechnologyMarketTitle(id));
        picker.Select(0);
        var rivals = _competitor.OperatingStudios.Where(CanOfferRivalTechnology).OrderBy(s => s.Name, StringComparer.Ordinal).ToArray();
        int month = GameMonth;
        BuildLicenseSellerForm(card, rivals.Select(s => s.Name).ToArray(),
            (term, exclusive) => MinimumTechnologyPrice(titles[picker.Selected], PlayerTechCompany, exclusive),
            (index, term, exclusive) => TechnologyBid(rivals[index], titles[picker.Selected], term, exclusive),
            (index, term, exclusive, price) => NegotiateTechnologyLicense(rivals[index], titles[picker.Selected], month,
                term, (float)price, exclusive, true), () => ShowIndustryDesk("rivals"), picker, () => TechnologyPriceIsEstimated(titles[picker.Selected], PlayerTechCompany));
    }

    private void BuildGenerationLicenseOffers(Container parent, bool frontier, int month, Action<Action> refresh)
    {
        var tech = IndustryTech;
        if (!tech.HasNegotiableGeneration(frontier)) return;
        var card = WorkspaceUi.Card(parent);
        WorkspaceUi.Heading(card, NegotiationText("generation", tech.Generation - (frontier ? 0 : 1)));
        var buyers = MarketRivals.Firms.Where(f => IndependentRival(f) && RivalStudio(f.Name) is {} studio && CanOfferRivalTechnology(studio))
            .OrderBy(f => f.Name, StringComparer.Ordinal).ToArray();
        BuildLicenseSellerForm(card, buyers.Select(f => f.Name).ToArray(),
            (term, exclusive) => GenerationPriceFloor(frontier, term, exclusive),
            (index, term, exclusive) => GenerationLicenseBid(buyers[index], frontier, exclusive).Bid,
            (index, term, exclusive, price) => SignGenerationLicense(buyers[index], frontier, exclusive, term, price, month),
            () => refresh(() => { }), null, () => GenerationDevelopmentCost(frontier).Estimated, true);
    }

    private void BuildLicenseSellerForm(Container parent, string[] buyers, Func<int, bool, double> minimum,
        Func<int, int, bool, double> getBid, Func<int, int, bool, double, bool> sign, Action refresh,
        OptionButton titlePicker, Func<bool> estimated, bool monthly = false)
    {
        var term = LicenseTermPicker(parent);
        var exclusive = new CheckBox { Text = NegotiationText("exclusive") }; parent.AddChild(exclusive);
        var price = LicensePriceEntry(parent, minimum(SelectedTerm(term), false));
        var details = WorkspaceUi.Text(""); parent.AddChild(details);
        var picker = OpenSourcePicker(parent, NegotiationText("buyer"));
        int Months() => SelectedTerm(term);
        double Bid() => picker.Selected >= 0 ? getBid(picker.Selected, Months(), exclusive.ButtonPressed) : 0;
        void Close(double amount)
        {
            if (!parent.IsInsideTree() || picker.Selected < 0) return;
            if (sign(picker.Selected, Months(), exclusive.ButtonPressed, amount)) refresh();
            else ShowToast(TechText("licensing"), NegotiationText("declined"), DeskGold);
        }
        var submit = WorkspaceUi.ActionButton(NegotiationText("submit"), () => Close(ReadLicensePrice(price)));
        var accept = WorkspaceUi.ActionButton(NegotiationText("accept_bid"), () => Close(Bid()));
        parent.AddChild(submit); parent.AddChild(accept);
        void UpdateActions()
        {
            double floor = minimum(Months(), exclusive.ButtonPressed), ask = ReadLicensePrice(price), bid = Bid();
            submit.Disabled = ask < floor || ask > bid;
            accept.Disabled = bid < floor;
            int interested = Enumerable.Range(0, buyers.Length).Count(i => ask >= floor && getBid(i, Months(), exclusive.ButtonPressed) >= ask);
            details.Text = NegotiationText(monthly ? "monthly_floor" : "floor", floor) + " · " + NegotiationText("interested", interested);
            if (estimated()) details.Text += "\n" + NegotiationText("estimated_cost");
        }
        void UpdateTerms()
        {
            int selected = picker.Selected;
            picker.Clear();
            for (int i = 0; i < buyers.Length; i++) picker.AddItem(NegotiationText("bid", buyers[i], getBid(i, Months(), exclusive.ButtonPressed)));
            if (buyers.Length > 0) picker.Select(Math.Max(0, selected));
            UpdateActions();
        }
        term.ItemSelected += _ => UpdateTerms();
        exclusive.Toggled += _ => UpdateTerms();
        if (titlePicker != null) titlePicker.ItemSelected += _ => UpdateTerms();
        price.TextChanged += _ => UpdateActions();
        picker.ItemSelected += _ => UpdateActions();
        UpdateTerms();
    }
}
