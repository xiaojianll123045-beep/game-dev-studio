using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private const int SocialPageSize = 12;

    private void ShowStudioSocial(StudioSocialPost selected = null)
    {
        var window = MakeWorkspaceWindow(Loc.Tr("social.title"), new(820, 620), new(440, 320));
        window.Name = "StudioSocialDesk";
        var scroll = AddScroll(window);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        scroll.FollowFocus = true;
        var content = WorkspaceUi.Stack(12);
        scroll.AddChild(content);
        AddWindowGuide(content, "social");

        var stats = WorkspaceUi.Card(content, WorkspaceUi.Soft, DeskTeal);
        var studioRating = WorkspaceUi.Text("", 17);
        var market = WorkspaceUi.Text("", 13, WorkspaceUi.Muted);
        stats.AddChild(studioRating);
        stats.AddChild(market);
        var feed = WorkspaceUi.Stack();
        content.AddChild(feed);
        string[] filterKeys = { "all", "petition", "rival", "studio" };
        int filter = 0, pageIndex = 0, renderedRevision = -1, renderedMonth = -1;
        int lastFeedScroll = 0;
        var drafts = new Dictionary<Guid, string>();

        void SetScroll(int value) => scroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, value);

        void Render()
        {
            renderedRevision = _socialRevision;
            renderedMonth = GameMonth;
            var profile = _devMgr.AudienceProfile();
            studioRating.Text = Loc.TrF("social.studio_rating", profile.Rating, profile.Titles);
            market.Text = Loc.TrF("social.market_stats", StudioAudience.MarketIntent(GameMonth), profile.PurchaseIntent,
                StudioAudience.MarketPrice(GameMonth) * profile.PricePremium, SocialReachAt(GameMonth));
            WorkspaceUi.Clear(feed);
            if (selected != null)
            {
                var toolbar = WorkspaceUi.Actions();
                feed.AddChild(toolbar);
                toolbar.AddChild(WorkspaceUi.ActionButton(Loc.Tr("social.back"), () => {
                    selected = null;
                    Render();
                    SetScroll(lastFeedScroll);
                }));
                RenderSocialThread(feed, selected, drafts, showReply => {
                    int previousScroll = scroll.ScrollVertical;
                    Render();
                    SetScroll(showReply ? int.MaxValue : previousScroll);
                });
                return;
            }

            var filters = WorkspaceUi.Actions();
            feed.AddChild(filters);
            for (int index = 0; index < filterKeys.Length; index++)
            {
                int choice = index;
                filters.AddChild(WorkspaceUi.ActionButton(Loc.Tr($"social.filter.{filterKeys[index]}"), () => {
                    if (filter == choice) return;
                    filter = choice;
                    pageIndex = 0;
                    Render();
                    SetScroll(0);
                }, primary: index == filter));
            }
            var posts = _socialPosts.AsEnumerable().Reverse().Where(post => filter switch
            {
                1 => post.Kind == SocialPostKind.Petition,
                2 => post.Kind is SocialPostKind.RivalTaunt or SocialPostKind.PressCampaign,
                3 => post.Kind is SocialPostKind.Release or SocialPostKind.PressCampaign,
                _ => true
            }).ToArray();
            if (posts.Length == 0)
            {
                WorkspaceUi.Card(feed).AddChild(WorkspaceUi.Text(Loc.Tr("social.empty"), color: WorkspaceUi.Muted));
                return;
            }
            int pages = (posts.Length + SocialPageSize - 1) / SocialPageSize;
            pageIndex = Math.Min(pageIndex, pages - 1);
            foreach (var post in posts.Skip(pageIndex * SocialPageSize).Take(SocialPageSize))
            {
                var card = SocialPostCard(feed, post);
                var actions = WorkspaceUi.Actions();
                card.AddChild(actions);
                actions.AddChild(WorkspaceUi.ActionButton(Loc.TrF("social.thread_count", post.Replies.Count), () => {
                    selected = post;
                    lastFeedScroll = scroll.ScrollVertical;
                    Render();
                    SetScroll(0);
                }));
            }
            if (pages <= 1) return;
            var paging = WorkspaceUi.Actions();
            feed.AddChild(paging);
            Button PageButton(string key, int offset) => WorkspaceUi.ActionButton(Loc.Tr(key), () => {
                pageIndex += offset;
                Render();
                SetScroll(0);
            });
            var previous = PageButton("social.previous", -1);
            var next = PageButton("social.next", 1);
            previous.Disabled = pageIndex == 0;
            next.Disabled = pageIndex == pages - 1;
            paging.AddChild(previous);
            paging.AddChild(WorkspaceUi.Text(Loc.TrF("social.page", pageIndex + 1, pages), color: WorkspaceUi.Muted));
            paging.AddChild(next);
        }

        Render();
        var timer = new Timer { WaitTime = .4, Autostart = true };
        window.AddChild(timer);
        timer.Timeout += () => {
            if (renderedRevision == _socialRevision && renderedMonth == GameMonth) return;
            if (WorkspaceUi.HasPendingButtonPress(feed) || window.GetViewport().GuiGetFocusOwner() is LineEdit input && feed.IsAncestorOf(input)) return;
            int position = scroll.ScrollVertical;
            Render();
            SetScroll(position);
        };
    }

    private VBoxContainer SocialPostCard(VBoxContainer content, StudioSocialPost post)
    {
        bool controversy = post.Kind is SocialPostKind.RivalTaunt or SocialPostKind.PressCampaign;
        var card = WorkspaceUi.Card(content, rail: controversy ? WorkspaceUi.Warn : DeskTeal);
        string kind = Loc.Tr($"social.kind.{post.Kind}");
        card.AddChild(WorkspaceUi.Text(Loc.TrF("social.post_meta", kind, SocialDate(post.Month, post.Day)), 12, WorkspaceUi.Muted));
        card.AddChild(WorkspaceUi.Text(post.Kind == SocialPostKind.Petition ? Loc.Tr("social.fan_community") : post.Author, 17));
        string body = post.Kind switch
        {
            SocialPostKind.Release => Loc.TrF("social.release", post.Subject, post.Score),
            SocialPostKind.Petition => Loc.TrF("social.petition", post.Genre.Name(), post.Theme.Name()),
            SocialPostKind.RivalTaunt => Loc.TrF("social.taunt", post.Subject),
            _ => Loc.TrF(post.CampaignSucceeded ? "social.press_success" : "social.press_backlash", post.Subject)
        };
        card.AddChild(WorkspaceUi.Text(body, 15));
        if (post.Kind == SocialPostKind.Petition)
        {
            string status = Loc.Tr(post.Petition is PetitionState.Declined or PetitionState.Fulfilled || post.AcceptsProject(GameMonth)
                ? $"social.petition_state.{post.Petition}" : "social.petition_state.Expired");
            card.AddChild(WorkspaceUi.Text(status, 13, post.AcceptsProject(GameMonth) ? WorkspaceUi.Accent : WorkspaceUi.Muted));
        }
        return card;
    }

    private void RenderSocialThread(VBoxContainer content, StudioSocialPost post, IDictionary<Guid, string> drafts, Action<bool> refresh)
    {
        var card = SocialPostCard(content, post);
        if (post.AcceptsProject(GameMonth))
        {
            card.AddChild(WorkspaceUi.Text(Loc.TrF("social.petition_deadline", post.Deadline / 12 + 1, post.Deadline % 12 + 1), 13));
            BuildFanPetitionRequirements(content, post);
            if (post.Petition == PetitionState.Open)
            {
                var choices = WorkspaceUi.Actions();
                content.AddChild(choices);
                foreach (var (key, choice) in new[] { ("social.petition_back", PetitionState.Backed), ("social.petition_decline", PetitionState.Declined) })
                    choices.AddChild(WorkspaceUi.ActionButton(Loc.Tr(key), () => {
                        if (RespondToPetition(post, choice)) refresh(false);
                    }, primary: choice == PetitionState.Backed));
            }
        }

        WorkspaceUi.Heading(content, Loc.TrF("social.thread_count", post.Replies.Count));
        foreach (var reply in post.Replies)
        {
            var entry = WorkspaceUi.Card(content, WorkspaceUi.Soft);
            string author = reply.Kind switch
            {
                SocialReplyKind.Rival => post.Author,
                SocialReplyKind.Community or SocialReplyKind.FulfillPetition => Loc.Tr("social.fan_community"),
                _ => Founder.CompanyName
            };
            entry.AddChild(WorkspaceUi.Text($"{author}  ·  {SocialDate(reply.Month, reply.Day)}", 13, WorkspaceUi.Muted));
            string text = reply.Kind == SocialReplyKind.Player ? reply.Text : Loc.TrF($"social.reply.{reply.Kind}", reply.Text ?? "");
            entry.AddChild(WorkspaceUi.Text(text, 14));
        }

        if (_gameOver || !_socialPosts.Contains(post) || !post.CanReply) return;
        var composer = WorkspaceUi.Card(content);
        var input = new LineEdit { Name = "SocialReplyInput", PlaceholderText = Loc.Tr("social.reply_placeholder"), MaxLength = SocialReplyLength,
            Text = drafts.TryGetValue(post.Id, out var draft) ? draft : "" };
        StyleBusinessInput(input);
        composer.AddChild(input);
        void Send()
        {
            if (!TryReplyToSocialPost(post, input.Text)) return;
            drafts.Remove(post.Id);
            refresh(true);
        }
        var actions = WorkspaceUi.Actions();
        composer.AddChild(actions);
        var send = WorkspaceUi.ActionButton(Loc.Tr("social.publish_reply"), Send, primary: true);
        send.Name = "SocialSendReply";
        send.Disabled = string.IsNullOrWhiteSpace(input.Text);
        actions.AddChild(send);
        input.TextChanged += value => { drafts[post.Id] = value; send.Disabled = string.IsNullOrWhiteSpace(value); };
        input.TextSubmitted += _ => Send();
    }

    private static string SocialDate(int month, int day) => Loc.TrF("social.date", month / 12 + 1, month % 12 + 1, day);
}
