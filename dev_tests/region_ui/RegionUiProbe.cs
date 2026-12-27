using Godot;
using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

public partial class RegionUiProbe : Node
{
    private GameManager game;
    private async Task Frames(int count = 5)
    {
        while (count-- > 0) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }
    private static void Check(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
        GD.Print("REGION_UI " + detail);
    }
    private T Widget<T>(string name) where T : Node =>
        game.FindChild(name, true, false) as T ?? throw new InvalidOperationException(name);
    private void Pick(string name, string text)
    {
        var menu = Widget<OptionButton>(name);
        int i = Enumerable.Range(0, menu.ItemCount).First(i => text.StartsWith("(", StringComparison.Ordinal)
            ? menu.GetItemText(i).EndsWith(text, StringComparison.Ordinal) : menu.GetItemText(i) == text);
        menu.Select(i);
        menu.EmitSignal(OptionButton.SignalName.ItemSelected, i);
    }
    private async Task MoveOffice(string market, string country)
    {
        typeof(GameManager).GetMethod("ShowHeadquartersRelocation", BindingFlags.NonPublic | BindingFlags.Instance)
            .Invoke(game, new object[] { (Action)(() => { }) });
        await Frames();
        Pick("HeadquartersMarket", WorldAtlas.Label(market));
        Pick("HeadquartersCountry", "(" + country + ")");
        var dialog = Widget<ConfirmationDialog>("HeadquartersRelocationQuote");
        Check(!dialog.GetOkButton().Disabled, "quote " + country);
        dialog.EmitSignal(AcceptDialog.SignalName.Confirmed);
        await Frames();
        Check(game.HomeRegion == market && game.HomeEconomy == country, $"relocation {game.HomeRegion}/{game.HomeEconomy}");
    }
    public override async void _Ready()
    {
        try
        {
            Check(SteamManager.QaIsolationActive, "QA isolation");
            GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = false;
            game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            AddChild(game);
            for (int i = 0; i < 900 && game.FindChild("OpeningRegion", true, false) == null; i++) await Frames(1);
            GetWindow().Mode = Window.ModeEnum.Windowed;
            GetWindow().Size = new Vector2I(1280, 720);
            await Frames(12);
            var opening = Widget<ConfirmationDialog>("CareerOpening");
            var size = GetViewport().GetVisibleRect().Size;
            Check(GetWindow().Size == new Vector2I(1280, 720) && opening.Size.X <= size.X && opening.Size.Y <= size.Y,
                $"window {GetWindow().Size} viewport {size} opening {opening.Size}");
            string cas = WorldAtlas.Label("CAS");
            Check(Widget<OptionButton>("OpeningRegion").ItemCount == 22, "22 geographic choices");
            Pick("OpeningRegion", cas);
            Pick("OpeningEconomy", "(UZB)");
            await Frames();
            Check(Widget<OptionButton>("OpeningEconomy").ItemCount == 5 && !opening.GetOkButton().Disabled, "CAS 5 choices");
            game.Founder.CompanyName = "Region QA";
            game.Founder.Name = "Probe";
            game.Founder.HasCreated = true;
            opening.EmitSignal(AcceptDialog.SignalName.Confirmed);
            await Frames(12);
            Check(game.HomeRegion == "CAS" && game.HomeEconomy == "UZB", $"opening {game.HomeRegion}/{game.HomeEconomy}");
            game.ShowExecutiveDesk(2);
            await Frames();
            var filter = Widget<OptionButton>("EcoMarketRegion");
            Check(filter.ItemCount == 17 && filter.Text == cas && filter.Size.X > 0 && filter.Size.X <= size.X,
                $"market {filter.Text} choices {filter.ItemCount} bounds {filter.GetGlobalRect()}");
            Pick("EcoMarketRegion", WorldAtlas.Label("SAS"));
            await Frames();
            Check(Widget<OptionButton>("EcoMarketRegion").Text == WorldAtlas.Label("SAS"), "market SAS");
            Pick("EcoMarketRegion", cas);
            await Frames();
            Check(Widget<OptionButton>("EcoMarketRegion").Text == cas, "market CAS");
            game.GetNode<ResourceManager>("ResourceManager").Money = 100000000;
            await MoveOffice("SAS", "IND");
            await MoveOffice("CAS", "UZB");
            GD.Print("REGION_UI PASS");
            GetTree().Quit();
        }
        catch (Exception e) { GD.PrintErr("REGION_UI FAIL " + e); GetTree().Quit(1); }
    }
}
