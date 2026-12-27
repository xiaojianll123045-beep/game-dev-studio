#if DEBUG
using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Godot;

// Runs entirely on synthetic projects. The fixture never enters GameManager._Ready / Steam / player storage.
public partial class ReleaseSmoke : Node
{
    private int _checks;
    private void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
        _checks++;
    }

    public override void _Ready()
    {
        var gm = new GameManager();
        try
        {
            Loc.Init();
            var dev = new GameDevManager { Name = "GameDevManager" };
            var tech = new TechManager { Name = "TechManager" };
            var ach = new AchievementManager { Name = "AchievementManager" };
            gm.AddChild(dev); gm.AddChild(tech); gm.AddChild(ach); ach._Ready();
            // The inbox receives event announcements without opening a window.
            var queue = (ICollection)Field("_studioEvents").GetValue(gm);
            var founder = new Team(); founder.Members.Add(new Employee { Id = 1 });
            var staff = new Team(); staff.Members.Add(new Employee { Id = 2 });
            GameProject Ship(int score = 60, int month = 0, PostReleaseType type = PostReleaseType.None)
            {
                var p = new GameProject { Name = "Game " + dev.Projects.Count, PublishedReviewScore = score, FinalScore = 99,
                    OriginalReleaseMonth = month, PostRelease = type, IsReleased = true, Phase = DevPhase.Released };
                p.BeginReleaseTracking(); dev.Projects.Add(p); dev.CompletedProjects.Add(p); return p;
            }
            void Reset() { ach.Unlocked.Clear(); ach.NewUnlocks.Clear(); dev.Projects.Clear(); dev.CompletedProjects.Clear(); }
            void Has(string id, bool expected = true) => Check(ach.Unlocked.Contains(id) == expected, id + " expected " + expected);
            void Replay()
            {
                int before = queue.Count; var month = gm.GameMonth; ach.NewUnlocks.Add("pending");
                ach.ReconcileReleasedHistory(); Check(queue.Count == before && ach.NewUnlocks.Count == 0 && gm.GameMonth == month, "silent replay");
            }
            const string retired = "easter_name_clash";
            Check(!ach.AllAchievements.Any(entry => entry.Id == retired) && !ach.TryUnlock(retired, true), "retired achievement unavailable");
            using (var legacy = System.Text.Json.JsonDocument.Parse("""{"achievements":["easter_name_clash","easter_company_name","mod.absent"]}"""))
            {
                ach.RestoreProgress(legacy.RootElement);
                Check(ach.GetProgress() == (1, ach.AllAchievements.Count) && ach.Unlocked.Contains("mod.absent"), "gallery counts only the earned active achievement");
            }
            Reset();
            gm.Founder.CompanyName = "　Ｇａｍｅ　 Ｓｃｉｅｎｃｅ　";
            gm.Founder.Name = "席德·梅尔";
            gm.Founder.HasCreated = false;
            ach.TrackFounderNames(); Has("easter_company_name", false); Has("easter_founder_name", false);
            gm.Founder.HasCreated = true;
            ach.CheckNow(); Has("easter_company_name"); Has("easter_founder_name");
            int afterNameAwards = queue.Count;
            ach.TrackFounderNames(); Check(queue.Count == afterNameAwards, "name awards only announced once");
            gm.Founder.CompanyName = "";
            Reset();
            var first = Ship(); first.Name = "Twin Title";
            var duplicate = Ship(); duplicate.Name = "TWIN TITLE"; duplicate.ReleaseEvidence.RandomTitle = true;
            ach.OnGameReleased(duplicate); Replay(); Has(retired, false);
            Reset();
            gm.Founder.Name = "退休的曼巴"; gm.Founder.HasCreated = true;
            ach.TrackFounderNames(); Has("easter_man", false);
            gm.Founder.Name = "小科比同学"; gm.Founder.HasCreated = false;
            ach.TrackFounderNames(); Has("easter_man", false);
            gm.Founder.HasCreated = true; ach.TrackFounderNames(); Has("easter_man");
            Reset(); Replay(); Has("easter_man"); gm.Founder.HasCreated = false;
            foreach (var name in new[] { "寻找科比", "黑曼巴归来" })
            {
                Reset(); var game = Ship(); game.Name = name; game.IsReleased = false;
                Replay(); Has("easter_man", false); game.IsReleased = true;
                ach.OnGameReleased(game); Has("easter_man"); ach.Unlocked.Clear(); Replay(); Has("easter_man");
            }
            Reset(); Ship(type: PostReleaseType.BugFixPatch).Name = "曼巴补丁"; Replay(); Has("easter_man", false);
            Reset();
            foreach (var type in Enum.GetValues<PostReleaseType>().Where(t => t is not (PostReleaseType.None or PostReleaseType.Sequel)))
            { var p = Ship(95, 78, type); p.Sales = 10_000_000; p.Name = "复活牢大"; }
            Ship(95).IsReleased = false; Replay(); Check(ach.Unlocked.Count == 0, "non-titles excluded, including lost BaseProject links");
            Reset(); var title = Ship(79, 78, PostReleaseType.Sequel); title.UsedStarterEngine = true; Replay(); Has("first_game"); Has("score_80", false); Has("challenge_no_engine", false);
            foreach (var test in new[] { (80, "score_80"), (85, "first_hit"), (95, "score_95") })
            { title.PublishedReviewScore = test.Item1 - 1; Replay(); Has(test.Item2, false); title.PublishedReviewScore++; Replay(); Has(test.Item2); }
            Has("challenge_no_engine");
            Reset(); title = Ship(69,78); title.RecordDevelopmentTeam(founder); Replay(); Has("challenge_solo",false); Has("easter_lucky7",false);
            title.PublishedReviewScore = 70; title.OriginalReleaseMonth = 66; Replay(); Has("challenge_solo"); Has("easter_lucky7",false);
            title.OriginalReleaseMonth = 78; Replay(); Has("easter_lucky7");
            Reset(); title = Ship(95); title.RecordDevelopmentTeam(founder); title.RecordDevelopmentTeam(staff); title.RecordDevelopmentTeam(founder); Replay(); Has("challenge_solo",false);
            title.BeginReleaseTracking(); title.RecordExternalDevelopment(); title.RecordDevelopmentTeam(founder); Replay(); Has("challenge_solo",false);
            Reset(); title = Ship(80); title.Phase = DevPhase.Polishing; title.BugCount=50; title.CaptureReleaseFacts(); title.BugCount=80; Replay(); Has("easter_bug_feature",false); Has("easter_trust_code");
            Reset(); title = Ship(80); title.Phase = DevPhase.ReadyToRelease; title.BugCount=51; title.CaptureReleaseFacts(); title.BugCount=0; Replay(); Has("easter_bug_feature"); Has("easter_trust_code",false);
            Reset(); title = Ship(80); title.ReleaseEvidence=null; Replay(); Has("challenge_solo",false); Has("easter_bug_feature",false); Has("easter_trust_code",false);
            Reset(); title = Ship(30); title.Sales=500_000; title.PriceModel=PriceModel.Free; ach.OnReleaseSalesChanged(title); Has("easter_free_game"); Has("easter_crocodile_tears",false);
            title.PublishedReviewScore=29; ach.OnReleaseSalesChanged(title); Has("easter_crocodile_tears",false); title.Sales++; ach.OnReleaseSalesChanged(title); Has("easter_crocodile_tears"); Replay(); Has("easter_trash");
            title.Sales=999_999; ach.OnReleaseSalesChanged(title); Has("million_seller",false); title.Sales++; title.RecordMarketingSpend(0); ach.OnReleaseSalesChanged(title); Has("million_seller"); Has("challenge_no_marketing"); Has("easter_regardless",false);
            title.Sales++; title.PublishedReviewScore=40; ach.OnReleaseSalesChanged(title); Has("easter_regardless",false); title.PublishedReviewScore--; ach.OnReleaseSalesChanged(title); Has("easter_regardless");
            title.Sales=9_999_999; ach.OnReleaseSalesChanged(title); Has("ten_million",false); title.Sales++; ach.OnReleaseSalesChanged(title); Has("ten_million");
            Reset(); title=Ship(80); title.RecordMarketingSpend(1); title.Sales=1_000_000; Replay(); Has("challenge_no_marketing",false); title.ReleaseEvidence=null; Replay(); Has("challenge_no_marketing",false);
            Reset(); var cheap=Ship(); cheap.PriceModel=PriceModel.Free; cheap.Sales=499_999; var paid=Ship(29); paid.Sales=1; paid.Revenue=1e9f; Replay(); Has("easter_free_game",false); Has("easter_crocodile_tears",false); Has("million_seller",false);
            cheap.MonthsOnMarket=17; ach.OnReleaseSalesChanged(cheap); Has("easter_god_like",false); cheap.ReleaseEvidence.MarketMonths=18; ach.OnReleaseSalesChanged(cheap); Has("easter_god_like");
            Reset(); for(int i=0;i<9;i++) Ship(60,119); Replay(); Has("ten_games",false); Ship(60,120); Replay(); Has("ten_games"); Has("challenge_10in10",false);
            Ship(60,119); gm.GameMonth=240; Replay(); Has("challenge_10in10"); while(dev.Projects.Count < 49) Ship(); Replay(); Has("fifty_games",false); Ship(); Replay(); Has("fifty_games");
            Reset();
            gm.WorldTechnology.Record(new("genre_hor", GameManager.PlayerTechCompany, WorldTechEvidenceKind.Actual,
                "player_research", gm.GameMonth, "fixture/genre_hor"));
            foreach (var genre in GameInitialUnlocks.StartGenres) Ship().Genre=genre;
            Ship().Genre=GameGenre.FTG; Replay(); Has("challenge_all_genres",false); Ship().Genre=GameGenre.HOR; Replay(); Has("challenge_all_genres");
            Reset(); Ship(39); Ship(40); Ship(39); Ship(39); Replay(); Has("easter_tanking",false); Ship(100,0,PostReleaseType.Port); Ship(39); Ship(95); Replay(); Has("easter_tanking");
            Reset(); title=Ship(); title.Name="Zelda"; Replay(); Has("easter_cease_desist",false); ach.OnGameReleased(title); Has("easter_cease_desist"); Check(title.ReleaseEvidence.LegalWarningIssued,"letter"); int popups=queue.Count; ach.OnGameReleased(title); Check(queue.Count==popups,"duplicate letter");
            ach.Unlocked.Clear(); Replay(); Has("easter_cease_desist"); Ship().Name="复活牢大"; Replay(); Has("easter_man");
            Reset(); for(int i=0;i<5;i++) dev.Projects.Add(new GameProject { BaseProject = Ship(), PostRelease = PostReleaseType.Remaster, IsReleased = i!=4 }); ach.OnRemasterReleased(dev); Has("easter_remaster_king",false); dev.Projects[^1].IsReleased=true; ach.OnRemasterReleased(dev); Has("easter_remaster_king"); Has("first_game",false);
            Reset(); title=Ship(85); title.RecordDevelopmentTeam(founder); title.RecordMarketingSpend(80000); title.Phase=DevPhase.ReadyToRelease; title.BugCount=51; title.CaptureReleaseFacts();
            var saved=RoundTrip(title); Check(saved.ReleaseReviewScore==85 && saved.ReleaseEvidence is { FounderOnly:true, PaidMarketing:true, SkippedQA:false, LaunchBugs:51 },"real save serializer");
            var twin=Ship(95); twin.Name=title.Name; var remaster=new GameProject { PostRelease=PostReleaseType.Remaster }; dev.Projects.Add(remaster);
            dev.CompletedProjects[0]=RoundTrip(title); dev.CompletedProjects[1]=RoundTrip(twin); using var links=JsonDocument.Parse("{\"completed\":[0,1],\"parents\":[-1,-1,1]}"); dev.RestoreReleaseLinks(links.RootElement);
            Check(ReferenceEquals(dev.CompletedProjects[0],title) && ReferenceEquals(dev.CompletedProjects[1],twin) && ReferenceEquals(remaster.BaseProject,twin),"same-name links");
            GD.Print($"RELEASES PASS {_checks} assertions"); GetTree().Quit();
        }
        catch(Exception e) { GD.PrintErr("RELEASES FAIL " + e); GetTree().Quit(1); }
        finally { gm.Free(); }
    }
    private static FieldInfo Field(string name) => typeof(GameManager).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
    private static GameProject RoundTrip(GameProject p)
    {
        const BindingFlags flags=BindingFlags.Static|BindingFlags.NonPublic;
        string json=(string)typeof(GameManager).GetMethod("SerializeProj",flags).Invoke(null,new object[]{p});
        using var document=JsonDocument.Parse(json);
        return (GameProject)typeof(GameManager).GetMethod("DeserializeProj",flags).Invoke(null,new object[]{document.RootElement});
    }
}
#endif
