using System.Linq;

internal sealed record ShortcutCommunityPost(string WorkId, bool PracticeMaps, int Participants)
{
    internal string TextKey => PracticeMaps ? "industry.playtest_legacy.news.maps" : "industry.playtest_legacy.news.runs";
}

public partial class GameManager
{
    internal void TickIndustryPlaytestLegacy()
    {
        foreach (var p in _devMgr.ReleasedGameSources().Where(p => p.Playtest?.Legacy?.CollisionSeam == true).DistinctBy(p => p.DesktopId))
        {
            int members = IndustryPlaytestLegacy.AdvanceCommunity(p, GameMonth, out bool firstRun, out bool firstMap);
            if (members == 0) continue;
            _fanMgr.ChangeFans(diehard: members);
            _influenceRevision++;
            if (!firstRun && !firstMap) continue;
            var receipt = p.Playtest.Legacy;
            var post = new ShortcutCommunityPost(p.DesktopId, firstMap, firstMap ? receipt.MapAuthors : receipt.Runners);
            RecordIndustryMilestone(post.TextKey + "/" + p.DesktopId, post.TextKey, p.Name,
                post.Participants.ToString(System.Globalization.CultureInfo.InvariantCulture));
            PublishSocialPost(SocialPostKind.ShortcutCommunity, null, p.Name, community: post);
        }
    }
}
