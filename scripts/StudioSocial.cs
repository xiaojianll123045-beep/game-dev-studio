using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

internal enum SocialPostKind { Release, Petition, RivalTaunt, PressCampaign }
internal enum PetitionState { Open, Backed, Declined, Fulfilled }
internal enum SocialReplyKind { Player, Rival, Community, BackPetition, DeclinePetition, FulfillPetition }

internal sealed record SocialReply(SocialReplyKind Kind, int Month, int Day, string Text = null);

internal sealed record StudioSocialPost(Guid Id, SocialPostKind Kind, int Month, int Day, string Author,
    string Subject = null, int Score = 0, GameGenre Genre = default, GameTheme Theme = default, bool CampaignSucceeded = false)
{
    public List<SocialReply> Replies { get; init; } = new();
    public PetitionState Petition { get; set; }
    public int? FirstReplyMonth { get; set; }

    internal const int PetitionMonths = 12;
    internal int Deadline => Month + PetitionMonths;
    internal bool AcceptsProject(int month) => Kind == SocialPostKind.Petition &&
        (Petition is PetitionState.Open or PetitionState.Backed) && month <= Deadline;
    internal bool CanReply => Replies.Count(reply => reply.Kind == SocialReplyKind.Player) < GameManager.SocialReplyLimit;
}

public partial class GameManager
{
    internal const int SocialReplyLength = 240, SocialReplyLimit = 8;
    private const int SocialHistoryLimit = 120;
    private readonly List<StudioSocialPost> _socialPosts = new();
    private int _socialRevision;
    private int SocialDay => StudioCalendar.DayIndex(GameMonth, MonthProgress) + 1;
    private StudioSocialPost ActiveFanPetition => _socialPosts.LastOrDefault(post => post.AcceptsProject(GameMonth));

    private StudioSocialPost PublishSocialPost(SocialPostKind kind, string author, string subject = null,
        int score = 0, GameGenre genre = default, GameTheme theme = default, bool campaignSucceeded = false)
    {
        var post = new StudioSocialPost(Guid.NewGuid(), kind, GameMonth, SocialDay, author, subject, score, genre, theme, campaignSucceeded);
        _socialPosts.Add(post);
        if (_socialPosts.Count > SocialHistoryLimit)
            _socialPosts.RemoveAt(_socialPosts.FindIndex(p => !p.AcceptsProject(GameMonth)));
        _socialRevision++;
        return post;
    }

    internal void PublishReleasePost(GameProject project) =>
        PublishSocialPost(SocialPostKind.Release, Founder.CompanyName, project.Name, project.ReleaseReviewScore);

    internal bool PublishRivalTaunt(string rival)
    {
        if (_socialPosts.Any(p => p.Kind == SocialPostKind.RivalTaunt && p.Month == GameMonth)) return false;
        QueueRivalSocialNotice(PublishSocialPost(SocialPostKind.RivalTaunt, rival, Founder.CompanyName));
        return true;
    }

    private void QueueRivalSocialNotice(StudioSocialPost post) =>
        QueueStudioEvent($"social:{post.Id}", () => GameMonth - post.Month <= 1 && _socialPosts.Contains(post),
            Loc.TrF("social.rival_notice", post.Author), Loc.Tr("social.rival_notice_body"), DeskTeal,
            StudioOption(Loc.Tr("social.open_post"), () => DeferSocialThread(post)), StudioOption(Loc.Tr("ui.got_it"), null));

    private void RestoreSocialNotices()
    {
        if (ActiveFanPetition is { Petition: PetitionState.Open } petition && _restoredEventMonths.ContainsKey(FanPetitionEventKey))
            QueueFanPetitionNotice(petition);
        foreach (var post in _socialPosts.Where(post => post.Kind == SocialPostKind.RivalTaunt && GameMonth - post.Month <= 1 &&
                     _restoredEventMonths.ContainsKey($"social:{post.Id}")))
            QueueRivalSocialNotice(post);
    }

    internal void PublishPressPost(string target, bool success) =>
        PublishSocialPost(SocialPostKind.PressCampaign, Founder.CompanyName, target, campaignSucceeded: success);

    private void DeferSocialThread(StudioSocialPost post) => Callable.From(() => {
        if (IsInsideTree() && !_gameOver) ShowStudioSocial(post);
    }).CallDeferred();

    internal double SocialReachAt(int month)
    {
        double attention = 0;
        for (int i = _socialPosts.Count - 1; i >= 0; i--)
        {
            var post = _socialPosts[i];
            int age = month - post.Month;
            if (age > 1) break;
            if (age < 0) continue;
            double reach = post.Kind switch
            {
                SocialPostKind.RivalTaunt => .05 + (post.FirstReplyMonth <= month ? .06 : 0),
                SocialPostKind.PressCampaign => post.CampaignSucceeded ? .035 : .055,
                _ => 0
            };
            attention += reach * (age == 0 ? 1 : .5);
        }
        return 1 + Math.Min(.22, attention);
    }

    private bool TryReplyToSocialPost(StudioSocialPost post, string text)
    {
        text = text?.Trim();
        if (_gameOver || string.IsNullOrEmpty(text) || text.Length > SocialReplyLength ||
            !_socialPosts.Contains(post) || !post.CanReply) return false;
        post.Replies.Add(new(SocialReplyKind.Player, GameMonth, SocialDay, text));
        if (post.Kind == SocialPostKind.RivalTaunt && post.FirstReplyMonth == null)
        {
            post.FirstReplyMonth = GameMonth;
            post.Replies.Add(new(SocialReplyKind.Rival, GameMonth, SocialDay));
            if (GameMonth - post.Month <= 1)
            {
                int fans = Math.Clamp(_fanMgr.CasualFans / 50, 8, 300);
                _fanMgr.ChangeFans(casual: fans);
                ShowToast(Loc.Tr("social.buzz"), Loc.TrF("social.reply_fans", fans), DeskTeal);
                MarkHUDDirty();
            }
        }
        else if (post.Kind == SocialPostKind.Petition && post.Replies.Count(r => r.Kind == SocialReplyKind.Player) == 1)
            post.Replies.Add(new(SocialReplyKind.Community, GameMonth, SocialDay));
        _socialRevision++;
        return true;
    }

    private string SaveStudioSocial() => JsonSerializer.Serialize(_socialPosts);

    private void RestoreStudioSocial(JsonElement save)
    {
        _socialPosts.Clear();
        _socialRevision++;
        if (!save.TryGetProperty("studioSocial", out var items) || items.ValueKind != JsonValueKind.Array) return;
        var ids = new HashSet<Guid>();
        foreach (var item in items.EnumerateArray().TakeLast(SocialHistoryLimit))
        {
            StudioSocialPost post;
            try { post = item.Deserialize<StudioSocialPost>(); }
            catch (JsonException) { continue; }
            if (post == null || post.Id == Guid.Empty || !Enum.IsDefined(post.Kind) || post.Month < 0 || post.Month > GameMonth ||
                post.Day < 1 || post.Day > 31 || !Enum.IsDefined(post.Petition) || !Enum.IsDefined(post.Genre) || !Enum.IsDefined(post.Theme) ||
                post.FirstReplyMonth is int first && (first < post.Month || first > GameMonth) || !ids.Add(post.Id)) continue;
            _socialPosts.Add(post with { Replies = (post.Replies ?? new()).Where(reply => reply != null &&
                Enum.IsDefined(reply.Kind) && reply.Month >= post.Month && reply.Month <= GameMonth && reply.Day is >= 1 and <= 31 &&
                (reply.Kind != SocialReplyKind.Player || (reply.Text?.Length ?? 0) is > 0 and <= SocialReplyLength)).ToList() });
        }
        var ordered = _socialPosts.OrderBy(post => post.Month).ThenBy(post => post.Day).ToArray();
        _socialPosts.Clear();
        _socialPosts.AddRange(ordered);
    }
}
