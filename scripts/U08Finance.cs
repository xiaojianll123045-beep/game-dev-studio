using Godot;
using System;
using System.Linq;

public partial class GameManager
{
    private static void U08Section(Container parent, string title, Action<VBoxContainer> draw)
    {
        var body=WorkspaceUi.Stack();
        var button=WorkspaceUi.ActionButton(title,()=> {
            if (body.Visible) { body.Hide(); return; }
            WorkspaceUi.Clear(body); draw(body); body.Show();
        });
        parent.AddChild(button); parent.AddChild(body); body.Hide();
    }
    private static SpinBox U08Number(Container box,double value,double min,double max,double step,string suffix="")
    {
        var input=new SpinBox { MinValue=min,MaxValue=max,Step=step,Value=value,Suffix=suffix,CustomMinimumSize=new(122,0) };
        box.AddChild(input); return input;
    }
    private void U08Finance(Container host)
    {
        U08Statement(host);
        U08Section(host,Loc.Tr("industry.company_finance.equity_inflow"),body=> {
            var options=WorkspaceUi.Actions(); body.AddChild(options);
            var rounds=new OptionButton(); options.AddChild(rounds);
            var kinds=Enum.GetValues<CompanyEquityRound>(); foreach(var k in kinds) rounds.AddItem(U08Text(k.ToString()));
            var share=U08Number(options,15,10,25,1,"%"); var detail=WorkspaceUi.Stack(); body.AddChild(detail);
            void Draw() {
                WorkspaceUi.Clear(detail); var kind=kinds[rounds.Selected]; double fraction=share.Value/100;
                var q=PreviewPlayerCompanyEquity(kind,fraction);
                U08Line(detail,$"{Loc.Tr("industry.company_finance.equity_inflow")} ¥{q.Quote?.Proceeds:N0} · {BusinessText("估值","Valuation")} ¥{q.Quote?.Valuation:N0}\n{BusinessText("新股数","Shares to issue")} {q.Shares:N0} · {Loc.Tr("founder.name")} {q.FounderFraction:P1} · {U08Date(q.ClosingMonth)} · {Loc.Tr("ui.cash")} ¥{q.RemainingPool:N0}");
                U08Line(detail,$"{GT("board")} {q.BoardSeats} · R&D {q.ResearchShare:P0} · {Loc.Tr("economy_finance.debt")} / {BusinessText("估值","Valuation")} {q.DebtToValue:P0} · {GT("listing")} {q.ListingMonths}");
                if(PlayerCompanyEquityApplication is {} app) {
                    U08Line(detail,$"{U08Text(app.Round.ToString())} {app.Fraction:P0} · {U08Date(app.SubmittedMonth)} → {U08Date(app.ClosingMonth)}");
                    U08Button(detail,Loc.Tr("ui.cancel"),()=>{WithdrawPlayerCompanyEquity();Draw();});
                } else {
                    U08Button(detail,Loc.Tr("ui.confirm"),()=>{if(q==PreviewPlayerCompanyEquity(kind,fraction))TrySubmitPlayerCompanyEquity(kind,fraction);Draw();},q.Reason);
                    if(q.Reason!=null) U08Line(detail,q.Reason);
                }
                if(PlayerCompanyEquityResult is {} r) U08Line(detail,$"{U08Date(r.Month)} · {U08Text(r.Round.ToString())} · ¥{r.Proceeds:N0} {(!string.IsNullOrEmpty(r.ReasonKey)?Loc.Tr(r.ReasonKey):"")}");
                foreach(var t in F22InvestorTerms()) U08Line(detail,$"{U08Text(t.Round.ToString())} · {t.Shares:N0} · {U08Date(t.ReviewMonth)} → {U08Date(t.Deadline)}");
            }
            rounds.ItemSelected+=_=>Draw(); share.ValueChanged+=_=>Draw(); Draw();
        });
        U08Section(host,StoreFinanceText.Restructuring,body=> {
            void Draw() {
                WorkspaceUi.Clear(body); var q=PreviewPlayerCompanyWorkout();
                U08Line(body,$"{Loc.Tr("ui.cash")} ¥{q.Cash:N0} · {U08Date(q.Deadline)} · {BusinessText("停贷","Lending suspended")}");
                if(GetCompanyFinance().Phase!=CompanyFinancePhase.Restructuring) {
                    U08Button(body,Loc.Tr("ui.confirm"),()=>{if(q==PreviewPlayerCompanyWorkout())TryStartPlayerCompanyWorkout();Draw();},q.Reason);
                    if(q.Reason!=null)U08Line(body,q.Reason);return;
                }
                var extension=U08Number(body,1.5,1.5,2,.05,"×"); var plans=WorkspaceUi.Stack();body.AddChild(plans);
                void Quotes() {
                    WorkspaceUi.Clear(plans); double factor=extension.Value;
                    foreach(var plan in Enum.GetValues<CompanyWorkoutPlan>()) {
                        var p=PreviewPlayerCompanyWorkout(plan,factor);
                        var caption=plan==CompanyWorkoutPlan.Divestiture?Loc.Tr("world_economy.antitrust.divest"):U08Text(plan.ToString());
                        U08Line(plans,$"{caption} · {Loc.Tr("economy_finance.debt")} ¥{p.Claim:N0} · " + (plan switch {
                            CompanyWorkoutPlan.Extension=>$"{p.TermMonths} × ¥{p.MonthlyPayment:N0} · {U08Text("interest")} ¥{p.TotalInterest:N0}",
                            CompanyWorkoutPlan.DebtForEquity=>$"{BusinessText("新股数","Shares to issue")} {p.NewShares:N0} · {Loc.Tr("founder.name")} {p.FounderFraction:P1}",
                            _=>$"¥{p.DivestibleAssets:N0}"}));
                        U08Button(plans,caption,()=>{if(p==PreviewPlayerCompanyWorkout(plan,factor))TryChoosePlayerCompanyWorkout(plan,factor);Draw();},p.Reason);
                        if(p.Reason!=null)U08Line(plans,p.Reason);
                    }
                }
                extension.ValueChanged+=_=>Quotes(); Quotes();
            }
            Draw();
        });
        if(Industry.F22PlayerLiquidation!=null) U08Button(host,CompetitionText("court"),()=>{_competitorSection=4;ShowIndustryDesk("rivals");});
    }
    private void U08Legacy(Container host)
    {
        if(Industry.F22PlayerLiquidation==null)return;
        var card=WorkspaceUi.Card(host);
        void Draw() {
            WorkspaceUi.Clear(card);var q=PreviewPlayerLiquidation();
            U08Line(card,$"{CompetitionText("court")} · {U08Date(q.EndsMonth)} · ¥{q.EstateProceeds:N0}\n{Loc.Tr("economy_finance.debt")} · ¥{q.SeniorDue:N0} + ¥{q.BankDue:N0} + ¥{q.BondDue:N0}");
            foreach(var lot in q.Lots.Where(F22LegacyEligible)) {
                U08Button(card,(q.LegacyLot==lot.Id?"✓ ":"")+U08Text("archive")+" · "+CourtLotTitle(lot),()=>{SelectPlayerCourtLegacy(lot.Id);Draw();},PreviewPlayerCourtLegacy(lot.Id));
            }
            if(q.LegacyLot!=null) U08Button(card,Loc.Tr("ui.cancel"),()=>{SelectPlayerCourtLegacy(null);Draw();},PreviewPlayerCourtLegacy(null));
        }
        Draw();
    }
}
