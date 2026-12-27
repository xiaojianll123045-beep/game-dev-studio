using Godot;
using System;
using System.Linq;

public partial class GameManager
{
    private static string TechnologyMarketTitle(string id) => WorldTechCatalog.BuiltIn.Find(id) is {} definition ?
        TopologyTitle(definition) : TechTreeData.AllTech.TryGetValue(id, out var tech) ? tech.Name : id;

    private void BuildRivalTechnologyMarket(VBoxContainer parent)
    {
        if (_competitor == null) return;
        U06IpMarket(parent, () => ShowIndustryDesk("rivals"));
        BuildPlayerTechnologyListings(parent);
        BuildNegotiatedTechnologySales(parent);
        AddDirectedTechnologyCooperation(parent);
        var offers = _competitor.OperatingStudios.OrderBy(s => RivalTechCompany(s.Name), StringComparer.Ordinal)
            .SelectMany(s => RivalTechnologyQuotes(s).Select(q => (Seller: s, Quote: q))).ToArray();
        if (offers.Length == 0) {
            parent.AddChild(WorkspaceUi.Text(Loc.UiText("暂无对手提供可购买的技术许可。", "No rival has a technology license available to buy.")));
            return;
        }
        var picker = new OptionButton { Name = "RivalTechnologyOffers", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        foreach (var (seller, quote) in offers) {
            string title = TechnologyMarketTitle(quote.TechId);
            picker.AddItem($"{seller.Name} · {title} · ¥{quote.Price:N0}");
        }
        parent.AddChild(picker);
        var purchase = WorkspaceUi.ActionButton(Loc.UiText("购买永久使用许可", "Buy perpetual use license"), () => {
            var offer = offers[picker.Selected];
            if (!BuyRivalTechnology(offer.Quote)) ShowToast(Loc.UiText("技术许可", "Technology license"),
                Loc.UiText("报价已失效或可用资金不足。", "The offer has expired or available funds are insufficient."), WorkspaceUi.Warn);
            ShowIndustryDesk("rivals");
        });
        purchase.Name = "BuyRivalTechnology";
        void Select(int i) => purchase.Disabled = !CanPayTechnologyQuote(null, offers[i].Seller, offers[i].Quote.Price);
        picker.ItemSelected += index => Select((int)index);
        Select(0);
        parent.AddChild(purchase);
        var term = LicenseTermPicker(parent);
        var counter = LicensePriceEntry(parent, offers[0].Quote.Price);
        var propose = WorkspaceUi.ActionButton(NegotiationText("counteroffer"), () =>
        {
            var offer = offers[picker.Selected];
            if (NegotiateTechnologyLicense(offer.Seller, offer.Quote.TechId, offer.Quote.Month, SelectedTerm(term),
                (float)ReadLicensePrice(counter), false, false)) ShowIndustryDesk("rivals");
            else ShowToast(TechText("licensing"), NegotiationText("declined"), DeskGold);
        });
        picker.ItemSelected += index => counter.Text = offers[index].Quote.Price.ToString("0", System.Globalization.CultureInfo.CurrentCulture);
        parent.AddChild(propose);
    }

    private void BuildPlayerTechnologyListings(VBoxContainer parent)
    {
        var ids = PlayerLicensableTitles().ToArray();
        if (ids.Length == 0) return;
        var listings = new OptionButton { Name = "PlayerTechnologyTitles", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        foreach (string id in ids) listings.AddItem($"{TechnologyMarketTitle(id)} · ¥{RivalTechnologyPrice(id):N0}");
        parent.AddChild(listings);
        var status = WorkspaceUi.Text("");
        var toggle = WorkspaceUi.ActionButton("", () => {
            SetTechnologyListing(ids[listings.Selected], !Listed());
            ShowIndustryDesk("rivals");
        });
        toggle.Name = "OfferPlayerTechnology";
        bool Listed() => Industry.TechnologyListings?.Contains(ids[listings.Selected]) == true;
        void Refresh() {
            string id = ids[listings.Selected];
            toggle.Text = Listed() ? Loc.UiText("撤回本公司许可报价", "Withdraw license offer") :
                Loc.UiText("向同行出售永久使用许可", "Offer perpetual use license to rivals");
            int pending = Industry.TechnologyOrders?.Count(o => o.Quote.Seller == PlayerTechCompany && o.Quote.TechId == id) ?? 0;
            int sold = Industry.TechnologyLicenses.Count(c => c.Seller == PlayerTechCompany && c.TechId == id);
            status.Text = Loc.TrF("ui.license_pending", pending, sold);
        }
        listings.ItemSelected += _ => Refresh();
        parent.AddChild(toggle);
        parent.AddChild(status);
        Refresh();
    }

}
