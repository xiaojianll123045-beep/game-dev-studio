using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;

public partial class GameManager
{
    private readonly Dictionary<RivalAcquisitionOffer, DragPanel> _acquisitionWindows = new();

    private event Action<string> AcquisitionWindowChanged;

    private void DrawAcquisitionEntry(Container box, IndustryRivalFirm firm, bool distressed)
    {
        var entries = WorkspaceUi.Stack();
        box.AddChild(entries);
        void Entry(string name, string text, bool hostile)
        {
            var button = WorkspaceUi.ActionButton(text, () => OpenAcquisitionWindow(firm, hostile));
            button.Name = name;
            button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            entries.AddChild(button);
        }
        void Draw()
        {
            if (!IsInstanceValid(entries) || !entries.IsInsideTree() || entries.IsQueuedForDeletion()) return;
            WorkspaceUi.Clear(entries);
            if (!HasIndustryCampaign || !ReferenceEquals(FindRivalFirm(firm.Name), firm) || RivalStudio(firm.Name) is not {} studio) return;
            if (ActiveRivalAcquisitionOffer(firm) is {} offer && _acquisitionWindows.ContainsKey(offer))
            {
                Entry("AcquisitionReview", Loc.UiText("查看报价", "View offer"), offer.Hostile);
                return;
            }
            string reason = RivalRestriction(firm, RivalPlayer);
            if (reason.Length > 0)
            {
                entries.AddChild(WorkspaceUi.Text(RivalAcquisitionFailureText(firm.Name, new(reason))));
                if (reason == "poison" && studio.IsListed) RivalLine(entries, "valuation", RivalDealPrice(firm));
                return;
            }
            if (!studio.IsListed)
            {
                var estimate = RivalAcquisitionEstimate(firm, studio, false, RivalPlayer);
                Entry("AcquisitionFriendly", string.Format(Loc.UiText("向股东询价 · 估算 ¥{0:N0}", "Request shareholder offer · Est. ¥{0:N0}"), estimate), false);
                return;
            }
            double price = RivalDealPrice(firm);
            Entry("AcquisitionFriendly", distressed ? CT("distress.bid", price) : RivalText("friendly", firm.Name, price), false);
            if (!distressed) Entry("AcquisitionHostile", RivalText("hostile", firm.Name, RivalDealPrice(firm, studio, true)), true);
        }
        void Changed(string target) { if (target == firm.Name) Callable.From(Draw).CallDeferred(); }
        AcquisitionWindowChanged += Changed;
        entries.TreeExiting += () => AcquisitionWindowChanged -= Changed;
        // Industry desk pages can be assembled before they enter the scene tree.
        if (entries.IsInsideTree()) Draw(); else entries.Ready += Draw;
    }

    internal bool OpenIndustryHostileAcquisition(AIStudio target) =>
        HasIndustryTakeoverIssuer(target) && OpenAcquisitionWindow(FindRivalFirm(target.Name), true);

    private bool OpenAcquisitionWindow(IndustryRivalFirm firm, bool hostile)
    {
        if (firm == null || !IsInstanceValid(_uiLayer) || !_uiLayer.IsInsideTree()) return false;
        string target = firm.Name;
        if (!HasIndustryCampaign || !ReferenceEquals(FindRivalFirm(target), firm))
        {
            ShowToast(target, RivalAcquisitionFailureText(target, new("offer_expired")), WorkspaceUi.Warn);
            return false;
        }
        if (ActiveRivalAcquisitionOffer(firm) is { } pending && _acquisitionWindows.TryGetValue(pending, out var existing)
            && IsInstanceValid(existing) && !existing.IsQueuedForDeletion())
        {
            RaiseManagementPanel(existing);
            return true;
        }
        var quote = RequestRivalAcquisitionOffer(target, hostile);
        if (!quote.Success)
        {
            ShowToast(target, RivalAcquisitionFailureText(target, quote), WorkspaceUi.Warn);
            return false;
        }
        var offer = quote.Offer;
        string Title() => $"{RivalText("expense.acquisition")} · {target}";
        var window = MakeWorkspaceWindow(Title(), new(500, 365), new(310, 230), "acquisition/" + target);
        window.Name = "AcquisitionWindow";
        window.SetMeta("offer_target", target);
        _acquisitionWindows.Add(offer, window);
        AcquisitionWindowChanged?.Invoke(target);
        window.TreeExiting += () => {
            _acquisitionWindows.Remove(offer);
            CancelRivalAcquisitionOffer(offer);
            AcquisitionWindowChanged?.Invoke(target);
        };
        var scroll = AddScroll(window);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        scroll.FollowFocus = true;
        var body = WorkspaceUi.Stack();
        scroll.AddChild(body);
        var terms = WorkspaceUi.Title("");
        terms.Name = "AcquisitionTerms";
        body.AddChild(terms);
        var status = WorkspaceUi.Text("");
        status.Name = "AcquisitionStatus";
        body.AddChild(status);
        var amount = new LineEdit { Name = "AcquisitionAmount", PlaceholderText = "¥", TextDirection = Control.TextDirection.Ltr };
        StyleBusinessInput(amount);
        body.AddChild(amount);
        bool terminal = false;
        double price = quote.Price;
        RivalAcquisitionResult last = default;
        int language = Loc.CurrentLang;
        Button counter = null, accept = null, close = null;
        counter = WorkspaceUi.ActionButton("", Counter);
        accept = WorkspaceUi.ActionButton("", Accept, true);
        close = WorkspaceUi.ActionButton("", () => CloseManagementPanel(window));
        counter.Name = "AcquisitionCounter";
        accept.Name = "AcquisitionAccept";
        close.Name = "AcquisitionDismiss";
        foreach (var button in new[] { counter, accept, close })
        {
            button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            body.AddChild(button);
        }
        void Draw()
        {
            language = Loc.CurrentLang;
            window.SetWorkspaceTitle(Title());
            terms.Text = RivalText(hostile ? "hostile" : "friendly", target, price);
            if (offer.Integration is {} integration)
                terms.Text += "\n" + Loc.TrF("industry_model.history.integration",
                    $"{Loc.Tr("ui.summary_total")} ¥{price + integration.Cost:N0}", integration.Risk.ToString("P1"), $"¥{integration.Cost:N0}");
            status.Text = RivalAcquisitionFailureText(target, last) ?? "";
            status.Visible = status.Text.Length > 0;
            counter.Text = Loc.UiText("还价（限一次）", "Counteroffer (once)");
            amount.AccessibilityName = counter.Text + " · ¥";
            counter.Disabled = offer.CounterUsed || terminal;
            amount.Editable = !offer.CounterUsed && !terminal;
            accept.Disabled = terminal;
            accept.Text = Loc.UiText("接受报价", "Accept offer");
            close.Text = Loc.Tr(terminal ? "ui.close" : "ui.cancel");
        }
        void Apply(RivalAcquisitionResult result)
        {
            last = result;
            if (result.Success) price = result.Price;
            else if (!ReferenceEquals(firm.AcquisitionOffer, offer) || !HasIndustryCampaign || !ReferenceEquals(FindRivalFirm(target), firm))
            {
                terminal = true;
                AcquisitionWindowChanged?.Invoke(target);
            }
            Draw();
        }
        void Counter()
        {
            if (terminal || offer.CounterUsed) return;
            // Parsing failures reach the same validator as a syntactically valid out-of-range amount.
            var parsed = long.TryParse(amount.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long value);
            Apply(CounterRivalAcquisitionOffer(offer, parsed ? value : double.NaN));
        }
        void Accept()
        {
            if (terminal) return;
            var result = AcceptRivalAcquisitionOffer(offer);
            if (!result.Success) { Apply(result); return; }
            terminal = true;
            CloseManagementPanel(window);
            ShowToast(target, RivalText("history.deal", target), WorkspaceUi.Accent);
        }
        amount.TextSubmitted += _ => Counter();
        var clock = new Timer { WaitTime = .35, Autostart = true };
        clock.Timeout += () => {
            if (!terminal && (!HasIndustryCampaign || offer.Month != GameMonth || !ReferenceEquals(FindRivalFirm(target)?.AcquisitionOffer, offer)))
            {
                terminal = true;
                CancelRivalAcquisitionOffer(offer);
                AcquisitionWindowChanged?.Invoke(target);
                last = new("offer_expired");
                Draw();
            }
            else if (language != Loc.CurrentLang) Draw();
        };
        window.AddChild(clock);
        Draw();
        return true;
    }
}
