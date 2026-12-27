using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class U08Window
{
    private async Task U08Seasons(GameManager game, Func<string, Task> capture)
    {
        var work = game.U08SeedOperations();
        var server = game.GetNode<ServerManager>("ServerManager");
        server.SettleServerDebt(server.PreviewServerDebt());
        var ops = game.GetNode<LiveOpsSystem>("LiveOpsSystem");
        foreach (bool defaulted in new[]{false,true}) {
            foreach (var kind in Enum.GetValues<FixF18PassKind>()) {
                if (!ops.StartSeasonPass(work,ops.PreviewSeasonPass(work,kind))) throw new Exception("Season sale "+kind);
            }
            var metrics=ops.GameMetrics.Values.Single(m=>m.F18Passes.Content!=null);
            var content=metrics.F18Passes.Content;
            var progress=metrics.F18Passes.Progress;
            for (int elapsed=1;elapsed<=Math.Max(content.Season.DurationMonths,progress.Season.DurationMonths);elapsed++) {
                game.GameMonth++;game.ResMgr.Money=defaulted && elapsed>1?0:10000000;
                if(!defaulted || elapsed==1) server.MonthlyTick();
                ops.MonthlyUpdate();
            }
            foreach(var pass in new[]{content,progress}) {
                GD.Print($"U08 pass-close default={defaulted} buyers={pass.Buyers} delivered={pass.DeliveredMonths} recognized={pass.Recognized} refund={pass.Refunded} held={pass.Held}");
                if(pass.Season.IsActive || pass.Held!=0 || pass.Recognized+pass.Refunded!=(long)pass.Buyers*pass.Price || (defaulted?pass.Refunded:pass.Recognized)<=0) throw new Exception("Season close");
            }
            ops.ShowDesk();await U08Frames(6);
            var label=game.U08Active.FindChildren("*","Label",true,false).OfType<Label>().First(l=>l.Text==Loc.Tr("r2.u08.Progress"));
            for(Node n=label.GetParent();n!=null;n=n.GetParent()) if(n is ScrollContainer scroll){scroll.EnsureControlVisible(label);break;}
            await capture(defaulted?"季票退款":"季票交付");
        }
    }
}
