#if DEBUG
using System.Linq;
using System.Threading.Tasks;
using Godot;

public partial class GameManager
{
    internal string JointQuarterTitle() => OfficeReportTitle(OfficePacing.Reports.Single(r => r.EndMonth == 12 && r.Cycle == IndustryOfficeCycle.Garage));
    internal int JointQueued(string title) => _studioToasts.Count(t => t.Title == title);
    internal bool JointAdvanceToast()
    {
        if (_studioToasts.First is not { } first) return false;
        DismissStudioToast(first);
        return true;
    }
    internal void JointOpenHistory() => ShowIndustryDesk("history");
}

public partial class JointCareer
{
    private async Task QuarterlyNotice()
    {
        await Open("notice");
        for (int i = 1; i < 12; ++i) await Step(i);
        for (int i = 0; i < 100 && game.JointAdvanceToast(); ++i) await Frame();
        var hash = await Step(12);
        var title = game.JointQuarterTitle();
        int queued = game.JointQueued(title);
        Check(queued == 1, $"expected one quarterly toast, got {queued}");
        for (int i = 0; i < 100; ++i)
        {
            await Frame();
            var label = game.UiLayer.FindChild("NoticeHeading", true, false) as Label;
            if (label?.Text == title && label.IsVisibleInTree()) break;
            if (label != null && label.Text != title) game.JointAdvanceToast();
        }
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var shown = game.UiLayer.FindChild("NoticeHeading", true, false) as Label;
        Check(shown?.Text == title && shown.IsVisibleInTree(), "quarter notice never visible");
        Log("notice-visible", new { title, queued, path = shown.GetPath().ToString(), hash });
        game.JointAdvanceToast(); await Frame();
        var path = Checkpoint("notice12");
        for (int i = 0; i < 2; ++i)
        {
            if (i == 1) await Open("notice", path, 12);
            Check(game.JointQueued(title) == 0 && game.JointQuarterTitle() == title, "quarter toast replayed");
            game.JointOpenHistory(); await Frame(); await Frame();
            var legacy = VisibleControls().FirstOrDefault(x => x.Name == "Chronicle_legacy");
            Check(legacy != null, "legacy history tab missing");
            await Click("Chronicle_legacy"); await Frame(); await Frame();
            Check(Target("OfficeReview").FindChildren("*", "Label", true, false).OfType<Label>().Any(x => x.IsVisibleInTree() && x.Text == title), "history missing report");
            game.CloseAll(); game.ControlRefreshPresentation(); await Frame(); await Frame();
            Check(game.JointQueued(title) == 0, "history published duplicate toast");
            Log("notice-reopen", new { reload = i == 1, title, queued = game.JointQueued(title), world = State(hash) });
        }
    }
}
#endif
