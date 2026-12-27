using Godot;
using System;
using System.Linq;

public partial class GameManager
{
    private DragPanel U08SettlementPanel;
    private FixF26Settlement U08DisplayedSettlement;
    private string U08Date(int month) => $"{CalendarYearAt(month)}.{month % 12 + 1:00}";
    private static string U08Text(string suffix) => Loc.Tr("r2.u08." + suffix);
    private static void U08Line(Container parent, string text) => parent.AddChild(WorkspaceUi.Text(text));
    private static Button U08Button(Container parent, string title, Action action, string reason = null)
    {
        var button = WorkspaceUi.ActionButton(title, action);
        button.Disabled = reason != null;
        button.TooltipText = reason ?? "";
        parent.AddChild(button);
        return button;
    }
    private void U08Offer(Container parent, Action refresh)
    {
        if (PreviewPlayerAcquisition() is not {} q) return;
        var offer = q.Offer;
        WorkspaceUi.Heading(parent, offer.Buyer, $"{Loc.Tr("ui.price")} ¥{offer.Price:N2} × {offer.Shares:N0} · {U08Date(offer.Deadline)}");
        U08Line(parent, $"{Loc.Tr("ui.price")} ¥{q.EquityPrice:N2} + {Loc.Tr("economy_finance.debt")} ¥{q.Debt:N2} = ¥{q.BuyerTotal:N2}");
        U08Line(parent, $"{Loc.Tr("founder.name")} ¥{q.FounderGross:N2} − {Loc.Tr("world_economy.tax.paid")} ¥{q.FounderTax:N2} = ¥{q.FounderNet:N2}");
        U08Line(parent, $"{Loc.Tr("ui.cash")} {q.CashShare:P0} · {U08Text("premium")} {q.Premium:P1} · {U08Text("restriction")} {q.NonCompeteMonths} · {string.Join(", ",offer.RestrictedBusiness.Select(EmpireName))}");
        U08Line(parent,$"{(offer.Hostile?BusinessText("敌意要约","Hostile offer received"):BusinessText("友好要约","Friendly offer"))} · {U08Text("retention")} {q.RetentionMonths}");
        var row = WorkspaceUi.Actions(); parent.AddChild(row);
        void Finish(string error) { refresh(); if (error != null) ShowToast(Loc.Tr("fix.f26.acquired"), error, DeskGold); }
        U08Button(row, Loc.Tr("popup.accept_out"), () => Finish(AcceptPlayerAcquisition(offer.Id, offer.Revision)), q.Unavailable);
        U08Button(row, Loc.Tr("popup.reject"), () => Finish(RejectPlayerAcquisition(offer.Id, offer.Revision) == FixF26Reply.Unavailable ? Loc.Tr("fix.f26.consent") : null));
        if (!offer.Hostile && !offer.Countered) {
            var price = new SpinBox { MinValue=(double)offer.Price + .01, AllowGreater=true, Step=.01, Value=(double)offer.Price + .01 };
            row.AddChild(price);
            U08Button(row, Loc.Tr("world_economy.division.counter"), () => Finish(CounterPlayerAcquisition(offer.Id, offer.Revision, (decimal)price.Value) == FixF26Reply.Unavailable ? Loc.Tr("fix.f26.unavailable") : null), q.Unavailable);
        }
        if (q.Unavailable != null) U08Line(parent, q.Unavailable);
    }
    private void U08ShowSettlement()
    {
        var sale = PendingPlayerAcquisition;
        if (GodotObject.IsInstanceValid(U08SettlementPanel) && !U08SettlementPanel.IsQueuedForDeletion() && U08SettlementPanel.IsVisibleInTree() && ReferenceEquals(sale,U08DisplayedSettlement)) return;
        U08DisplayedSettlement = sale;
        var panel = U08SettlementPanel = MakeWorkspaceWindow(Loc.Tr("fix.f26.acquired"),new(790,575),new(380,280));
        panel.Name = "U08Settlement";
        var scroll = AddScroll(panel); scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        var body = WorkspaceUi.Stack(); scroll.AddChild(body);
        if (sale == null) {
            U08Line(body, Loc.Tr("fix.f26.save"));
            U08Button(body,Loc.Tr("ui.confirm"),()=> { if (RetryDuePlayerAcquisition()) CloseManagementPanel(panel); });
            return;
        }
        var receipt = WorkspaceUi.Card(body);
        WorkspaceUi.Heading(receipt,$"{sale.Seller} → {sale.Buyer}",U08Date(sale.Month));
        U08Line(receipt,$"{Loc.Tr("ui.price")} ¥{sale.Price:N2} · {Loc.Tr("economy_finance.debt")} ¥{sale.Debt:N2}");
        U08Line(receipt,$"{Loc.Tr("founder.name")} ¥{sale.FounderGross:N2} − {Loc.Tr("world_economy.tax.paid")} ¥{sale.FounderTax:N2} = ¥{sale.FounderNet:N2}");
        U08Line(receipt,$"{U08Text("restriction")} · {U08Date(sale.RestrictedUntil)} · {string.Join(", ",sale.RestrictedBusiness.Select(EmpireName))}");
        var form = WorkspaceUi.Card(body); WorkspaceUi.Heading(form,Loc.Tr("opening.title"));
        var name = new LineEdit { PlaceholderText=Loc.Tr("founder.company"),MaxLength=60,Name="U08Company" }; form.AddChild(name);
        var row = WorkspaceUi.Actions(); form.AddChild(row);
        var regions = EconomicRegionCatalog.ActiveIds.ToArray();
        var region = new OptionButton { FitToLongestItem = false, CustomMinimumSize = new(170, 0) }; row.AddChild(region);
        foreach (var id in regions) region.AddItem(DistributionRegionName(id));
        region.Select(Math.Max(0,Array.IndexOf(regions,HomeRegion)));
        var kinds = Enum.GetValues<EmpireKind>(); var business = new OptionButton(); row.AddChild(business);
        foreach (var k in kinds) business.AddItem(EmpireName(k));
        int legal = Array.FindIndex(kinds,k => !(GameMonth < sale.RestrictedUntil && sale.RestrictedBusiness.Contains(k)) && !AcquisitionNonCompete(k));
        if (legal >= 0) business.Select(legal);
        var amount = new SpinBox { MinValue=0,MaxValue=(double)sale.FounderNet,Step=.01,Value=(double)sale.FounderNet,Prefix="¥",CustomMinimumSize=new(185,0) }; row.AddChild(amount);
        var preview = WorkspaceUi.Text(""); form.AddChild(preview);
        var actions = WorkspaceUi.Actions(); form.AddChild(actions);
        string Region() => regions[region.Selected];
        void Finish(string error) { if (error == null) CloseManagementPanel(panel); else preview.Text=error; }
        var start = U08Button(actions,Loc.Tr("multiplayer.shared.register"),()=>Finish(RestartAfterPlayerAcquisition(sale.OfferId,name.Text,Region(),kinds[business.Selected],(decimal)amount.Value)));
        start.Name="U08Restart";
        U08Button(actions, Loc.Tr("ui.back_menu"), BackToMainMenu).Name = "U08ReturnToMenu";
        void Update() {
            var q = PreviewAcquisitionRestart(name.Text,Region(),kinds[business.Selected],(decimal)amount.Value);
            start.Disabled=q?.Unavailable != null || q == null;
            preview.Text=q == null ? Loc.Tr("fix.f26.unavailable") : $"{Loc.Tr("founder.company")} ¥{q.Investment:N2} · {U08Text("personal")} ¥{q.PersonalCash:N2}\n{q.Unavailable}";
        }
        name.TextChanged+=_=>Update(); region.ItemSelected+=_=>Update(); business.ItemSelected+=_=>Update(); amount.ValueChanged+=_=>Update(); Update();
    }
}
