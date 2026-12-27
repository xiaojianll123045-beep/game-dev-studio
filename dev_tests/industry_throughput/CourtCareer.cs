#if INDUSTRY_STEP6
using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;

public partial class CourtCareer : Node
{
    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    public override async void _Ready()
    {
        try
        {
            string[] args = OS.GetCmdlineUserArgs();
            const string slot = "user://pending-court.json";
            GlobalSettings.EnsureLoaded();
            GlobalSettings.NewGame = false;
            GlobalSettings.LoadGame = true;
            GlobalSettings.CustomSavePath = StudioSaveLibrary.ActivePath = slot;
            GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = GlobalSettings.AutoSaveEnabled = false;
            GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            Loc.SetLang(1); GD.Seed(198001);
            string pendingPath = Path.Combine(args[0], "pending.json");
            using var pending = JsonDocument.Parse(File.ReadAllBytes(pendingPath));
            var pendingLots = pending.RootElement.GetProperty("industryCampaign").GetProperty("Liquidation").GetProperty("Auctions");
            var pendingLine = pendingLots.EnumerateArray().Single(lot => lot.GetProperty("Kind").GetInt32() == (int)CompetitorLotKind.Line &&
                lot.GetProperty("Bids").TryGetProperty("0", out _));
            int lineId = pendingLine.GetProperty("Id").GetInt32();
            File.Copy(pendingPath, ProjectSettings.GlobalizePath(slot), true);
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            bool headless = args[1] == "headless";
            if (headless) game.EnableIndustryHeadless();
            game.SetIndustryReplaySeed(198001); game.Paused = true;
            await Frame(); GetTree().Root.AddChild(game); GetTree().CurrentScene = game;
            for (int i=0; i<180 && game.Engines.Count==0; i++) await Frame();
            if (game.GameMonth!=6 || game.Kernel.Month!=6 || game.ReplayStreams.Seed!=198001) throw new Exception("Pending auction save failed to load");
            game.Paused=true; game.CloseAll();
            var close=typeof(GameManager).GetMethod("OnMonthEnd",BindingFlags.Instance|BindingFlags.NonPublic).CreateDelegate<Action>(game);
            double[] cash = new double[4];
            var audit = new TierOneCheckMeter();
            StepSixMeter.Reset();
            for (int i=0; i<cash.Length; i++) {
                StepSixMeter.BeginMonth();
                long a=GC.GetAllocatedBytesForCurrentThread();
                if (headless) game.CloseIndustryHeadlessMonth(); else { game.MonthProgress=0; close(); }
                StepSixMeter.EndMonth(GC.GetAllocatedBytesForCurrentThread()-a);
                if (game.GameMonth!=7+i || game.Kernel.Month!=game.GameMonth || game.KernelLastStatement.Month!=game.GameMonth) throw new Exception("Failed monthly close");
                audit.Check(game, 198001, args[0]);
                if (i == cash.Length-1) audit.Check(game, 198001, args[0], terminal: true);
                cash[i]=game.ResMgr.Money;
            }
            string raw=(string)typeof(GameManager).GetMethod("BuildSaveJson",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(game,null);
            byte[] canonical=IndustryReplayWorld.Canonical(raw);
            using var doc=JsonDocument.Parse(canonical);
            var auctions=doc.RootElement.GetProperty("industryCampaign").GetProperty("Liquidation").GetProperty("Auctions");
            var used=auctions.EnumerateArray().Single(l=>l.GetProperty("Id").GetInt32()==lineId);
            if (used.GetProperty("Kind").GetInt32()!=(int)CompetitorLotKind.Line || used.GetProperty("Winner").GetInt32()<0 || used.GetProperty("Paid").GetDouble()<=0)
                throw new Exception("No paid used-line award from production monthly close: "+used.GetRawText());
            GD.Print("COURT_CAREER "+JsonSerializer.Serialize(new {mode=args[1],startMonth=6,endMonth=game.GameMonth,
                world=Convert.ToHexString(SHA256.HashData(canonical)),cashHash=Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(cash))),
                pendingLine, line=used, tier1=audit.Snapshot(), timing=StepSixMeter.CourtResults()}));
            GetTree().Quit();
        } catch(Exception e) { GD.PrintErr("COURT_FAIL "+e); GetTree().Quit(1); }
    }
}

internal static partial class StepSixMeter
{
    internal static object CourtResults() => new {months,stepUs=totalTicks*1e6/Stopwatch.Frequency/months,totalBytes,fullBytes,
        stages=Names.Select((name,i)=>new {name,us=ticks[i]*1e6/Stopwatch.Frequency/months,bytes=bytes[i],calls=calls[i]}).ToArray()};
}
#endif
