using Godot;
using System.Collections.Generic;
using System.Linq;

public partial class MarketSystemEx
{
    internal static float AnnualStudioScore(float reputation, int fans) => reputation + fans / 1000f;

    internal void SettleAnnualAwards(int year)
    {
        string studioKey = $"{year}_studio_of_year";
        if (AwardHistory.ContainsKey(studioKey)) return;

        string player = _gm.Founder?.CompanyName ?? Loc.Tr("desk.studio_default");
        var rival = _compAI.Studios.Where(s => !s.IsAcquired)
            .OrderByDescending(s => AnnualStudioScore(s.Reputation, s.Fans)).FirstOrDefault();
        float playerScore = AnnualStudioScore(_devMgr.PublisherReputation * 100, Services.FanManager.TotalFans);
        bool wonStudio = rival == null || playerScore > AnnualStudioScore(rival.Reputation, rival.Fans);
        AwardHistory[studioKey] = wonStudio ? player : rival.Name;
        if (!wonStudio)
            _compAI.PushNews("🏆", Loc.Tr("award.studio_of_year"), rival.Name, Colors.Gold);

        var game = GetNomineeWithHighestScore(year);
        bool wonGame = game?.IsPlayer == true;
        if (game is { } winner)
        {
            AwardHistory[$"{year}_game_of_year"] = winner.Name;
            if (wonGame)
            {
                var project = _gm.PlayerAwardCandidates(year).OrderByDescending(p => p.FinalScore).First();
                _compAI.PushNews("🏆", Loc.TrF("misc.best_game", year),
                    Loc.TrF("interface.awards.score", project.Name, project.FinalScore), Colors.Gold);
            }
            else
            {
                var release = _compAI.Studios.Where(s => s.Name == winner.Name).SelectMany(s => s.Releases)
                    .Where(r => _gm.ReleasedInYear(r.ReleaseMonth, year)).OrderByDescending(r => r.Score).First();
                _compAI.PushNews("🌟", Loc.TrF("interface.awards.rival_title", winner.Name),
                    Loc.TrF("interface.awards.rival_score", release.Name, release.Score), Colors.Silver);
            }
        }
        var audienceNominees = _gm.PlayerAwardCandidates(year).Where(project =>
            GameManager.StoryEventPaidAudience(project) && _gm.BusinessDay - project.DesktopLaunchDay >= 30);
        if (_compAI.Studios.Any(studio => studio.Releases.Any(release => release.Sales > 0 && _gm.ReleasedInYear(release.ReleaseMonth, year))))
            foreach (var nominee in audienceNominees)
                _gm.GetNodeOrNull<StoryEvents>("StoryEvents")?.ProcessAnnualReleaseStory(nominee, _devMgr);
        if ((!wonGame && !wonStudio) || LastPrizeYear == year) return;
        LastPrizeYear = year;
        _devMgr.PlayerTrust = Mathf.Min(100, _devMgr.PlayerTrust + 10);
        _gm.ResMgr.AddCashDuringPlay(500000, "award_prize");
        var titles = new List<string>(2);
        if (wonGame) titles.Add(Loc.Tr("award.game_of_year"));
        if (wonStudio) titles.Add(Loc.Tr("award.studio_of_year"));
        _gm.ShowToast("🏆 " + Loc.Tr("award.player_won"), string.Join("\n", titles), Colors.Gold);
    }
}
