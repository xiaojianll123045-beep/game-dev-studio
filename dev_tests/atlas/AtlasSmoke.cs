#if DEBUG
using System;
using System.Linq;
using Godot;
public partial class AtlasSmoke : Node
{
    public override async void _Ready()
    {
        try {
            static void Need(bool b,string error){if(!b)throw new Exception(error);}
            Need(WorldAtlas.Countries.Count==250 && EconomyData.All.Count==243 && WorldAtlas.Markets.Count==22,"coverage");
            foreach(var e in EconomyData.All){
                Need(CareerOpening.ValidEconomy(e.Region,e.Code),e.Code);
                for(int y=1960;y<=2030;y++){
                    var r=EconomyData.Get(e.Code,y);var p=EconomyTrade.Policy(e.Code,y);
                    Need(r.Population>0 && r.Computers>=0 && r.Computers<=r.Population && r.Internet>=0 && r.Internet<=r.Population && double.IsFinite(r.Middle) && double.IsFinite(p.Software),e.Code+y);
                }
            }
            GD.Print("ATLAS_DATA_PASS 250/243/22 years=17253");
            Need(AtlasTime.Domestic("RUS","KAZ",1991,11)&&!AtlasTime.Domestic("RUS","KAZ",1991,12),"USSR");
            Need(!AtlasTime.Domestic("SVN","SRB",1991,7)&&AtlasTime.Domestic("BIH","SRB",1991,7)&&!AtlasTime.Domestic("BIH","SRB",1992,4),"Yugoslavia");
            Need(AtlasTime.Domestic("SDN","SSD",2011,6)&&!AtlasTime.Domestic("SDN","SSD",2011,7),"Sudan");
            Need(AtlasSales.Coverage("USA","EM",2023,["NAF"],4)<AtlasSales.Coverage("USA","EM",2023,["NAF"],3),"reach");
            var china=EconomyData.Get("CHN",1980);var people=china.Population;
            var budget=EconomyHardware.Budget("JPN",1980);
            try {china.Population*=2; Need(budget==EconomyHardware.Budget("JPN",1980),"Japan");} finally {china.Population=people;}
            Need(EconomyTrade.Route("AND","AND",2020,"game").Access==1 && EconomyTrade.Route("AND","SMR",2020,"game").Access<1,"foreign");
            GD.Print("ATLAS_HISTORY_PASS USSR YUG SDN SSD Japan budget and foreign trade");
            foreach(string region in WorldOpening.RegionIds){
                var sum=WorldAtlas.Markets.Sum(m=>AtlasSales.Coverage("KAZ",region,2020,[m]));
                Need(Math.Abs(sum-AtlasSales.Coverage("KAZ",region,2020,null))<.000001,region);
                var a=AtlasSales.Split("KAZ",2020,null,[new GameRegionTrade(region,Platform.PC,1597,21897.56,0,17777.77)]);
                Need(a.Sum(v=>v.Units)==1597 && Math.Abs(a.Sum(v=>v.Net)-17777.77)<.00001 && Math.Abs(a.Sum(v=>v.Gross)-21897.56)<.00001,"split "+region);
            }
            var sales=AtlasSales.Split("KAZ",2020,["CAS"],[new GameRegionTrade("EM",Platform.PC,129,500,0,340)]);
            Need(sales.Length==1 && sales[0].Market=="CAS" && sales[0].Units==129 && AtlasSales.Coverage("KAZ","EU",2020,["CAS"])==0,"leak");
            GD.Print("ATLAS_SALES_PASS");
            GlobalSettings.NewGame=GlobalSettings.TutorialCompleted=true; GlobalSettings.AutoSaveEnabled=GlobalSettings.LoadGame=false;
            var gm=GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            gm.Founder.HasCreated=true;
            foreach(var e in EconomyData.All){gm.SetCareerOpening(2020,e.Region,WorldOpening.For(2020).Area(e.Region).StandardCash,e.Code);Need(gm.HomeEconomy==e.Code,e.Code);}
            gm.SetCareerOpening(2020,"EM",WorldOpening.For(2020).Area("EM").StandardCash,"KAZ");
            await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);GetTree().Root.AddChild(gm);
            await ToSignal(GetTree().CreateTimer(1),SceneTreeTimer.SignalName.Timeout);
            Need(gm.HomeEconomy=="KAZ","main");GD.Print("ATLAS_OPEN_PASS "+gm.HomeEconomy);
            gm.AtlasTestUi();GetTree().Quit();
        }catch(Exception ex){ GD.PrintErr("ATLAS_FAIL "+ex);GetTree().Quit(1); }
    }
}
public partial class GameManager
{
    internal void AtlasTestUi()
    {
        _res.SetCashDuringPlay(10000000);
        if (!RelocateHeadquarters("UZB",HeadquartersRelocationQuote("UZB")) || HomeEconomy!="UZB" || _opening.Economy!="KAZ") throw new Exception("move");
        ShowOpeningForm(WorldOpening.For(2020));
        var query=(LineEdit)_openingDialog.FindChild("OpeningEconomySearch",true,false);
        var area=(OptionButton)_openingDialog.FindChild("OpeningRegion",true,false);
        var choice=(OptionButton)_openingDialog.FindChild("OpeningEconomy",true,false);
        if(area.ItemCount!=22)throw new Exception("regions");
        foreach(var (q,c) in new[]{("CN","CHN"),("RU","RUS"),("ATA","ATA"),("KAZ","KAZ")})
        {
            query.Text=q;query.EmitSignal(LineEdit.SignalName.TextChanged,q);
            if(choice.Selected<0 || choice.GetItemMetadata(choice.Selected).AsString()!=c || _openingDialog.GetOkButton().Disabled!=(c=="ATA"))throw new Exception(q);
        }
        GD.Print("ATLAS_UI_PASS 22 markets, CN RU ATA KAZ, move KAZ to UZB");
    }
}
#endif
