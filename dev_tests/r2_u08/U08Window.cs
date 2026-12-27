using Godot;
using System;
using System.Linq;
using System.IO;
using System.Threading.Tasks;

public partial class U08Window : Node
{
    private async Task U08Frames(int count) { while(count-->0) await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame); }
    public override async void _Ready()
    {
        try {
            string[] args=OS.GetCmdlineUserArgs(); string lang=args[0],folder=args[1];
            if(!Path.GetFullPath(OS.GetUserDataDir()).StartsWith(Path.GetFullPath(".r2-test")+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new Exception("Unexpected user directory");
            GetTree().CreateTimer(150).Timeout+=()=>GetTree().Quit(2);
            GlobalSettings.EnsureLoaded();GlobalSettings.Language=Array.IndexOf(Loc.LangNames,lang);Loc.Init();
            GlobalSettings.IndustryCareerStarted=GlobalSettings.NewGame=GlobalSettings.TutorialCompleted=true;
            GlobalSettings.WindowGuidesEnabled=GlobalSettings.LoadGame=GlobalSettings.AutoSaveEnabled=GlobalSettings.ReportPopupsEnabled=false;
            GlobalSettings.MusicEnabled=GlobalSettings.SoundEnabled=false; GlobalSettings.DisplayMode=0; GlobalSettings.Resolution=4; GlobalSettings.UIScale=1;
            var game=GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            bool ironman=args.Contains("ironman"),resume=args.Contains("resume");if(ironman && !resume)game.U08IronmanOpening();
            bool desks=args.Contains("desks");bool seasons=args.Contains("seasons");int year=desks||seasons?2030:2000;
            game.SetCareerOpening(year,"NA",WorldOpening.For(year).Area("NA").StandardCash);game.SetIndustryReplaySeed(262026);
            game.Founder.CompanyName="Atlas Studio";game.Founder.Name="Robin";game.Founder.HasCreated=true; game.Paused=true;
            await U08Frames(2);
            GetTree().Root.AddChild(game); GetTree().CurrentScene=game;
            await U08Frames(24);game.SetStudioClockPaused(true); GetWindow().Size=new(1280,720);
            async Task Snap(string step) {
                GetWindow().Mode=Window.ModeEnum.Windowed; GetWindow().Size=new(1280,720);
                await U08Frames(8);await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                var image=GetViewport().GetTexture().GetImage(); if(image.GetSize()!=new Vector2I(1280,720) || image.SavePng(Path.Combine(folder,(ironman?"铁人-":"")+step+"-"+lang+".png"))!=Error.Ok) throw new Exception($"Capture failed {step} size={image.GetSize()} folder={folder}");
            }
            if(seasons){await U08Seasons(game,Snap);GetTree().Quit();return;}
            if(desks){await U08Desks(game,Snap);GetTree().Quit();return;}
            if(args.Contains("offers")) {
                async Task<Button> OfferButton(string key){await U08Frames(8);return game.U08Active.FindChildren("*","Button",true,false).OfType<Button>().First(b=>b.IsVisibleInTree() && b.Text==Loc.Tr(key) && !b.Disabled);}
                async Task Press(Button button,string shot){for(Node n=button.GetParent();n!=null;n=n.GetParent())if(n is ScrollContainer scroll){scroll.EnsureControlVisible(button);break;} await Snap(shot);button.EmitSignal(BaseButton.SignalName.Pressed);await U08Frames(6);}
                game.U08PrepareOffer();game.ShowEmpireDesk("world");await Press(await OfferButton("popup.reject"),"拒绝收购");
                if(game.PreviewPlayerAcquisition()!=null)throw new Exception("Reject failed");
                game.U08PrepareOffer();game.ShowEmpireDesk("world");var counter=await OfferButton("world_economy.division.counter");
                var price=counter.GetParent().GetChildren().OfType<SpinBox>().Single();price.Value=(double)game.PreviewPlayerAcquisition().Offer.Limit+100000;
                await Press(counter,"收购还价");if(game.PreviewPlayerAcquisition()!=null)throw new Exception("Counter did not withdraw");
                game.U08PrepareOffer();game.ShowEmpireDesk("world");await Press(await OfferButton("popup.accept_out"),"接受收购");
                if(game.PendingPlayerAcquisition==null)throw new Exception("Accept failed");GD.Print("U08 reject counter-withdraw accept passed");GetTree().Quit();return;
            }
            string journalFile=Path.Combine(OS.GetUserDataDir(),"u08-ironman-path.txt");
            if(resume)game.U08ResumeIronman(File.ReadAllText(journalFile)); else game.U08ProbeSale();
            await U08Frames(12);
            var panel=game.FindChild("U08Settlement",true,false) as DragPanel ?? throw new Exception("No settlement desk");
            int id=game.PendingPlayerAcquisition.OfferId;
            if(!resume){await Snap("自动交割");if(ironman){File.WriteAllText(journalFile,StudioSaveLibrary.ActivePath);GetTree().Quit();return;}game.U08ProbeReload(panel);}
            await U08Frames(14); panel=game.FindChildren("U08Settlement*","",true,false).OfType<DragPanel>().Last(p=>p.IsVisibleInTree());
            if(game.PendingPlayerAcquisition?.OfferId!=id || game.HasStudioClock) throw new Exception("Reload lost pending settlement");
            await Snap("读档交割");
            {
                if (GetTree().GetFirstNodeInGroup("studio_ending_screening") != null)
                    throw new Exception("Pending acquisition started a retired screening");
                var name=(LineEdit)panel.FindChild("U08Company",true,false);name.Text="Meridian Studio";name.EmitSignal(LineEdit.SignalName.TextChanged,name.Text);
                var start=(Button)panel.FindChild("U08Restart",true,false);if(start.Disabled)throw new Exception("Restart disabled");
                var cash=game.PendingPlayerAcquisition.FounderNet;start.EmitSignal(BaseButton.SignalName.Pressed);await U08Frames(16);
                if(game.Founder.CompanyName!="Meridian Studio" || !game.HasStudioClock || decimal.Parse(game.ResMgr.ExactCash,System.Globalization.CultureInfo.InvariantCulture)!=cash)throw new Exception("Restart failed");
                GD.Print($"U08 restart offer={id} expected={cash} exact={game.ResMgr.ExactCash} clock={game.HasStudioClock}");
            }
            await Snap("交割选择后");GetTree().Quit();
        } catch(Exception e) { GD.PrintErr("U08 FAIL "+e); GetTree().Quit(1); }
    }
}
public partial class GameManager
{
    internal void U08ResumeIronman(string path){if(!LoadGame(path,true)||!IsIronmanCareer)throw new Exception("Ironman cold load failed");}
    internal void U08IronmanOpening(){if(!EnableIronmanOpening())throw new Exception("Ironman opening failed");}
    internal FixF26AcquisitionState U08ProbeAcquisition => Acquisition;
    internal void U08PrepareOffer()=>U08ProbeSale(true);
    internal void U08ProbeSale(bool voluntary=false)
    {
        if(GameMonth==0) OnMonthEnd();
        RegisterOpeningMarketRivals();
        foreach(var studio in _competitor.Studios) {studio.LastQuarterProfit=2000000;studio.PostCash(40000000,StudioCashKind.Investment,"fixture");}
        _devMgr.SharesOutstanding=100;
        CompanyFinanceBook(0).PrivateShares=voluntary?0:55;
        var v=new EmpireValuation(7000000,1000000,1000000,1500000,3000000,300000,.05,false);
        var offer=MarketRivals.Firms.Select(f=>QuotePlayerAcquisition(f,v,false,GameMonth+(voluntary?2:-1))).First(o=>o!=null);
        PublishPlayerAcquisition(offer);
        if(voluntary)return;
        var funded=PreviewPlayerAcquisition(offer,true);
        GD.Print($"U08 vote month={GameMonth} shares={AcquisitionShares} outside={IssuerPrivateOutsideShares} automatic={CanAutoTenderPlayerShares} buyer={offer.Buyer} cost={funded.BuyerTotal} funds={AcquisitionWallet(RivalStudio(offer.Buyer))} blocked={funded.Unavailable}");
        ObservePlayerAcquisitionDeadline(v);
        GD.Print($"U08 due={DuePlayerAcquisition} seller={Founder.CompanyName} eligibleName={AcquisitionCompanyNameAvailable(Founder.CompanyName)}");
        CompleteDuePlayerAcquisition();
        if(PendingPlayerAcquisition==null||HasStudioClock)throw new Exception("Automatic close failed");
        GD.Print($"U08 automatic {PendingPlayerAcquisition.OfferId} net={PendingPlayerAcquisition.FounderNet} clock={HasStudioClock}");
    }
    internal void U08ProbeReload(DragPanel panel)
    {
        const string path="user://u08-checkpoint.json";
        if(!SaveGame(path))throw new Exception("Save failed");CloseManagementPanel(panel);
        if(!LoadGame(path,true))throw new Exception("Load failed");
    }
}
