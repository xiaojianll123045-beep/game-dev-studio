using Godot;
using System;
using System.IO;
using System.Threading.Tasks;

public partial class U08BeforeState : Node
{
    private async Task Frames(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    public override async void _Ready()
    {
        try {
            var args = OS.GetCmdlineUserArgs();
            if (!Path.GetFullPath(OS.GetUserDataDir()).StartsWith(Path.GetFullPath(".r2-test") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Unexpected user directory");
            GetTree().CreateTimer(150).Timeout += () => GetTree().Quit(2);
            GlobalSettings.EnsureLoaded(); GlobalSettings.Language = Array.IndexOf(Loc.LangNames, args[0]); Loc.Init();
            GlobalSettings.IndustryCareerStarted = GlobalSettings.NewGame = GlobalSettings.TutorialCompleted = true;
            GlobalSettings.WindowGuidesEnabled = GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.ReportPopupsEnabled = false;
            GlobalSettings.MusicEnabled = GlobalSettings.SoundEnabled = false; GlobalSettings.DisplayMode = 0; GlobalSettings.UIScale = 1;
            var game = GD.Load<PackedScene>("res://.r2-test/baseline-runtime/main.tscn").Instantiate<GameManager>();
            game.SetCareerOpening(2030, "NA", WorldOpening.For(2030).Area("NA").StandardCash);
            game.SetIndustryReplaySeed(262026); game.Founder.CompanyName = "Atlas Studio"; game.Founder.Name = "Robin"; game.Founder.HasCreated = true; game.Paused = true;
            await Frames(2); GetTree().Root.AddChild(game); GetTree().CurrentScene = game;
            await Frames(24); game.SetStudioClockPaused(true); GetWindow().Size = new(1280,720);
            async Task Capture(string name) {
                await Frames(8); await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                var image = GetViewport().GetTexture().GetImage();
                if (image.GetSize() != new Vector2I(1280,720) || image.SavePng(Path.Combine(args[1],name+"-同状态改前-"+args[0]+".png")) != Error.Ok) throw new IOException(name);
                GD.Print($"U08 baseline {name} month={game.GameMonth} cash={game.ResMgr.Money}");
            }
            var project = game.U08SeedOperations();
            var server = game.GetNode<ServerManager>("ServerManager"); var ops = game.GetNode<LiveOpsSystem>("LiveOpsSystem");
            server.ShowPanel(); await Capture("欠费账单"); server.SettleServerDebt(server.PreviewServerDebt());
            ops.ShowDesk(); await Capture("反作弊投入");
            foreach (int value in new[]{25,0,100}) ops.ApplyFairPlay(project, ops.PreviewFairPlay(project,value));
            foreach (var kind in Enum.GetValues<FixF18PassKind>()) {
                ops.ShowDesk(); await Capture("季票-"+kind); ops.StartSeasonPass(project,ops.PreviewSeasonPass(project,kind));
            }
            game.U08BaselineCommerce(); await Capture("串流预留"); game.U08BaselineReserve();
            game.ShowEmpireDesk("legal"); await Capture("商事起诉");
            GetTree().Quit();
        } catch(Exception error) { GD.PrintErr(error); GetTree().Quit(1); }
    }
}

public partial class GameManager
{
    internal void U08BaselineCommerce() => ShowIndustryDesk("commerce");
    internal void U08BaselineReserve() => ApplyStreamingReserve(PreviewStreamingReserve(60));
}
