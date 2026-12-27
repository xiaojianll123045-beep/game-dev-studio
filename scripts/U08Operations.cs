using System;
using System.Linq;
using System.Collections.Generic;
using Godot;

public partial class LiveOpsSystem
{
    private void U08Live(Container parent,GameProject game,LiveOpsMetrics metrics,Action refresh)
    {
        if(GetOperationsQuote(game) is {} current) {
            parent.AddChild(WorkspaceUi.Text($"DAU {current.Dau:N0} · MAU {current.Mau:N0} · {current.Availability:P1} · {Loc.Tr("ui.cash")} ¥{current.Income:N0} · {Loc.Tr("server_ops.planned")} ¥{current.SupportCost:N0} · {Loc.Tr("r2.u08.fair")} {metrics.F18FairPlayCoverage}% (¥{current.FairPlayCost:N0})"));
            if(metrics.F18DdosProtected || metrics.F18DdosCooldownUntil>_gm.GameMonth)
                parent.AddChild(WorkspaceUi.Text($"DDoS {(metrics.F18DdosProtected?"✓":"—")} · {_gm.CalendarYearAt(metrics.F18DdosCooldownUntil)}.{metrics.F18DdosCooldownUntil%12+1:00}"));
        }
        if(FixF18Rules.Competitive(game)) {
            var card=WorkspaceUi.Card(parent); WorkspaceUi.Heading(card,Loc.Tr("r2.u08.fair"));
            var percent=new SpinBox { MinValue=0,MaxValue=100,Step=1,Value=metrics.F18FairPlayCoverage,Suffix="%" };card.AddChild(percent);
            var estimate=WorkspaceUi.Text("");card.AddChild(estimate);
            var q=PreviewFairPlay(game,(int)percent.Value);
            var apply=WorkspaceUi.ActionButton(Loc.Tr("set.apply"),()=>{ApplyFairPlay(game,q);refresh();}); card.AddChild(apply);
            void Draw() { q=PreviewFairPlay(game,(int)percent.Value);apply.Disabled=q.Reason!=null;
                estimate.Text=$"{Loc.Tr("server_ops.planned")} ¥{q.MonthlyCost:N0} · {Loc.Tr("r2.u08.churn")} {q.ExpectedChurn:P1} {q.Reason}"; }
            percent.ValueChanged+=_=>Draw();Draw();
        }
        foreach(var kind in Enum.GetValues<FixF18PassKind>()) {
            var q=PreviewSeasonPass(game,kind);var card=WorkspaceUi.Card(parent);
            WorkspaceUi.Heading(card,Loc.Tr("r2.u08."+kind));
            if (metrics.F18Passes.Get(kind) is {} pass) {
                card.AddChild(WorkspaceUi.Text($"{Loc.Tr("ui.price")} ¥{pass.Price:N0} × {pass.Buyers:N0} · {pass.DeliveredMonths}/{pass.Season.DurationMonths}"));
                card.AddChild(WorkspaceUi.Text($"{Loc.Tr("r2.u08.escrow")} ¥{pass.Held:N0} · {Loc.Tr("ui.cash")} ¥{pass.Recognized:N0} · {Loc.Tr("r2.u08.refund")} ¥{pass.Refunded:N0}"));
                if (pass.Season.IsActive) continue;
            }
            card.AddChild(WorkspaceUi.Text($"{Loc.Tr("ui.price")} ¥{q.Price:N0} × {q.EstimatedBuyers:N0} = ¥{q.EstimatedGross:N0} · {Loc.Tr("server_ops.planned")} ¥{q.ProductionBudget:N0} · {_gm.CalendarYearAt(q.DueMonth)}.{q.DueMonth%12+1:00}"));
            var button=WorkspaceUi.ActionButton(Loc.Tr("ui.confirm"),()=>{StartSeasonPass(game,q);refresh();});button.Disabled=q.Reason!=null;card.AddChild(button);
            if(q.Reason!=null)card.AddChild(WorkspaceUi.Text(q.Reason));
        }
    }
}
public partial class GameManager
{
    private void U08Reserve(Container host,Action refresh)
    {
        var card=WorkspaceUi.Card(host); WorkspaceUi.Heading(card,Loc.Tr("industry.commerce.cloud"));
        foreach(var (channel,used) in Distribution.F18CapacityUsed) U08Line(card,$"{CommerceText(channel)} · {used:N0}");
        var input=U08Number(card,Distribution.F18StreamReservePercent,0,100,1,"%");var line=WorkspaceUi.Text("");card.AddChild(line);
        var q=PreviewStreamingReserve((int)input.Value);
        var button=U08Button(card,Loc.Tr("set.apply"),()=>{ApplyStreamingReserve(q);refresh();});
        void Draw(){q=PreviewStreamingReserve((int)input.Value);button.Disabled=q.Reason!=null;
            line.Text=$"{Loc.Tr("economy_finance.units")} {q.Reserved:N0} / {q.ExpectedTotal:N0} · {Loc.Tr("server_ops.connections")} {q.ReservedStreams:N0} {q.Reason}";}
        input.ValueChanged+=_=>Draw(); Draw();
    }
    private void U08Privacy(Container host)
    {
        U08Section(host,U08Text("privacy"),body=> {
            var selector=new OptionButton();body.AddChild(selector);var services=Enum.GetValues<FixF18DataService>();
            foreach(var service in services)selector.AddItem(EmpireName(service switch { FixF18DataService.Game=>EmpireKind.Games,FixF18DataService.Store=>EmpireKind.Store,FixF18DataService.Cloud=>EmpireKind.Cloud,_=>EmpireKind.OS }));
            var detail=WorkspaceUi.Stack();body.AddChild(detail);
            void Select(){ WorkspaceUi.Clear(detail);var service=services[selector.Selected];var current=Empire.F18Privacy.Policies.GetValueOrDefault(service)??new(false,false);
                var minimal=new CheckBox{Text=U08Text("minimize"),ButtonPressed=current.Minimize};detail.AddChild(minimal);
                var regional=new CheckBox{Text=U08Text("regional"),ButtonPressed=current.RegionalHosting};detail.AddChild(regional);
                var label=WorkspaceUi.Text("");detail.AddChild(label); var q=PreviewPrivacy(service,current);
                var apply=U08Button(detail,Loc.Tr("set.apply"),()=>{ApplyPrivacy(q);Select();});
                void Draw(){q=PreviewPrivacy(service,new(minimal.ButtonPressed,regional.ButtonPressed));apply.Disabled=q.Reason!=null;
                    label.Text=q.Effect is {} e?$"{Loc.Tr("server_ops.connections")} {e.Accounts:N0} · {U08Text("risk")} {e.RiskWeight:N2} · {Loc.Tr("server_ops.planned")} ¥{e.Governance:N0}\n{U08Text("incident")} ¥{e.Notice:N0} + ¥{e.Remediation:N0} {q.Reason}":q.Reason;}
                minimal.Toggled+=_=>Draw();regional.Toggled+=_=>Draw();Draw();
                if(Empire.F18Privacy.Receipts.TryGetValue(service,out var r))U08Line(detail,$"{U08Date(r.Month)} · {U08Text("privacy")} ¥{r.Governance:N0} · {U08Text("incident")} ¥{r.Notice+r.Remediation:N0}");
            }
            selector.ItemSelected+=_=>Select();Select();
        });
    }
}
