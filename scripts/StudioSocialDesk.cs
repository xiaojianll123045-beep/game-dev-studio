using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private const int SocialPageSize = 12;

    private string StudioSocialTitle => Loc.Tr(HasIndustryCampaign && !WorldTechnology.IsAvailable("social") ? "industry.archive.title" : "social.title");

    private void ShowStudioSocial(StudioSocialPost selected = null)
    {
        string title = StudioSocialTitle;
        var window = MakeWorkspaceWindow(title, new(820, 620), new(440, 320));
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
        var body = WorkspaceUi.Stack();
        content.AddChild(body);
        var feed = WorkspaceUi.Stack();
        var composer = WorkspaceUi.Stack();
        body.AddChild(feed);
        body.AddChild(composer);
        composer.Hide();
        string[] filterKeys = { "social.filter.all", "social.filter.petition", "social.filter.rival", "social.filter.studio", "industry.archive.title" };
        int filter = 0, pageIndex = 0, renderedRevision = -1, renderedMonth = -1;
        int renderedLanguage = -1;
        int lastFeedScroll = 0;
        StudioSocialPost composing = null;
        Action localizeComposer = null;

        void SetScroll(int value) => scroll.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, value);

        void Render(bool resetComposer = false)
        {
            renderedRevision = _socialRevision;
            renderedMonth = GameMonth;
            bool languageChanged = renderedLanguage != Loc.CurrentLang;
            renderedLanguage = Loc.CurrentLang;
            string nextTitle = StudioSocialTitle;
            if (nextTitle != title)
            {
                title = nextTitle;
                window.SetWorkspaceTitle(title);
            }
            var profile = _devMgr.AudienceProfile();
            studioRating.Text = Loc.TrF("social.studio_rating", profile.Rating, profile.Titles);
            var era = MarketPeriodAt(GameMonth);
            double organic = era is { } period ? period.Reachable(period.Rules.OrganicCapacity) : StudioAudience.MarketIntent(GameMonth);
            market.Text = Loc.TrF("social.market_stats", organic, profile.PurchaseIntent,
                MarketPriceAt(GameMonth) * profile.PricePremium, SocialReachAt(GameMonth));
            if (era.HasValue) market.Text += $"\n{Loc.Tr("fin.market_pred")} · {StudioCalendar.NewStartYear} ×1 → {IndustryYear} ×{era.Value.Potential:F2}";
            // Keep the same reply input through live updates so focus and IME composition survive.
            var replyTo = !_gameOver && selected is { CanReply: true } && _socialPosts.Contains(selected) ? selected : null;
            if (resetComposer || replyTo != composing)
            {
                composing = replyTo;
                localizeComposer = null;
                WorkspaceUi.Clear(composer);
                composer.Visible = replyTo != null;
                if (replyTo != null) localizeComposer = BuildSocialComposer(composer, replyTo, () => {
                    Render(resetComposer: true);
                    SetScroll(int.MaxValue);
                });
            }
            else if (languageChanged) localizeComposer?.Invoke();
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
                RenderSocialThread(feed, selected, () => {
                    int previousScroll = scroll.ScrollVertical;
                    Render();
                    SetScroll(previousScroll);
                });
                return;
            }

            var filters = WorkspaceUi.Actions();
            feed.AddChild(filters);
            for (int index = 0; index < filterKeys.Length; index++)
            {
                int choice = index;
                filters.AddChild(WorkspaceUi.ActionButton(Loc.Tr(filterKeys[index]), () => {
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
                2 => post.Kind is SocialPostKind.RivalTaunt or SocialPostKind.PressCampaign or SocialPostKind.RivalInfluence,
                3 => post.Kind is SocialPostKind.Release or SocialPostKind.PressCampaign || PlayerInfluenceSource(post.Influence) != null,
                4 => post.Kind is SocialPostKind.RivalInfluence or SocialPostKind.GenreRecognition or SocialPostKind.ShortcutCommunity,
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
            if (renderedRevision == _socialRevision && renderedMonth == GameMonth && renderedLanguage == Loc.CurrentLang) return;
            if (WorkspaceUi.HasPendingButtonPress(body)) return;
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
        string date = post.Influence is { } entry ? InfluenceDate(entry.Month) : SocialDate(post.Month, post.Day);
        card.AddChild(WorkspaceUi.Text(Loc.TrF("social.post_meta", kind, date), 12, WorkspaceUi.Muted));
        string author = post.Kind switch
        {
            SocialPostKind.Petition or SocialPostKind.ShortcutCommunity => Loc.Tr("social.fan_community"),
            SocialPostKind.GenreRecognition => Loc.Tr("industry.social.editor"),
            _ => post.Author
        };
        card.AddChild(WorkspaceUi.Text(author, 17));
        string body = post.Kind switch
        {
            SocialPostKind.Release => Loc.TrF("social.release", post.Subject, post.Score),
            SocialPostKind.Petition => Loc.TrF("social.petition", post.Genre.Name(), post.Theme.Name()),
            SocialPostKind.RivalTaunt => Loc.TrF("social.taunt", post.Subject),
            SocialPostKind.RivalInfluence => Loc.TrF("industry.social.release", post.Influence.Adopter.Title, post.Influence.Source.Title),
            SocialPostKind.GenreRecognition => InfluenceRecognition(post.Influence),
            SocialPostKind.ShortcutCommunity => Loc.TrF(post.Community.TextKey, post.Subject, post.Community.Participants),
            _ => Loc.TrF(post.CampaignSucceeded ? "social.press_success" : "social.press_backlash", post.Subject)
        };
        card.AddChild(WorkspaceUi.Text(body, 15));
        if (post.Kind == SocialPostKind.RivalInfluence) AddInfluenceDetails(card, post.Influence);
        if (post.Kind == SocialPostKind.Petition)
        {
            string status = Loc.Tr(post.Petition is PetitionState.Declined or PetitionState.Fulfilled || post.AcceptsProject(GameMonth)
                ? $"social.petition_state.{post.Petition}" : "social.petition_state.Expired");
            card.AddChild(WorkspaceUi.Text(status, 13, post.AcceptsProject(GameMonth) ? WorkspaceUi.Accent : WorkspaceUi.Muted));
        }
        return card;
    }

    private void RenderSocialThread(VBoxContainer content, StudioSocialPost post, Action refresh)
    {
        var card = SocialPostCard(content, post);
        if (post.Kind == SocialPostKind.GenreRecognition) AddInfluenceWitnesses(card, post.Influence);
        string workId = post.Community?.WorkId ?? PlayerInfluenceSource(post.Influence)?.WorkId;
        if (workId != null && FindProduct("game:" + workId) != null)
        {
            var actions = WorkspaceUi.Actions();
            card.AddChild(actions);
            actions.AddChild(WorkspaceUi.ActionButton(Loc.Tr("industry.open_archive"), () => OpenProduct("game:" + workId)));
        }
        if (post.AcceptsProject(GameMonth))
        {
            BuildFanPetitionRequirements(content, post);
            if (post.Petition == PetitionState.Open)
            {
                var choices = WorkspaceUi.Actions();
                content.AddChild(choices);
                foreach (var (key, choice) in new[] { ("social.petition_back", PetitionState.Backed), ("social.petition_decline", PetitionState.Declined) })
                    choices.AddChild(WorkspaceUi.ActionButton(Loc.Tr(key), () => {
                        if (RespondToPetition(post, choice)) refresh();
                    }, primary: choice == PetitionState.Backed));
            }
        }

        if (post.Kind == SocialPostKind.Petition && !post.AcceptsProject(GameMonth))
            card.AddChild(WorkspaceUi.Text(Loc.Tr("social.petition_terms"), 13, WorkspaceUi.Muted));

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
    }

    private Action BuildSocialComposer(VBoxContainer content, StudioSocialPost post, Action refresh)
    {
        var composer = WorkspaceUi.Card(content);
        var input = new LineEdit { Name = "SocialReplyInput", PlaceholderText = Loc.Tr("social.reply_placeholder"), MaxLength = SocialReplyLength,
            Text = _socialDrafts.GetValueOrDefault(post.Id, "") };
        StyleBusinessInput(input);
        composer.AddChild(input);
        void Send()
        {
            if (!TryReplyToSocialPost(post, input.Text)) return;
            _socialDrafts.Remove(post.Id);
            refresh();
        }
        var actions = WorkspaceUi.Actions();
        composer.AddChild(actions);
        var send = WorkspaceUi.ActionButton(Loc.Tr("social.publish_reply"), Send, primary: true);
        send.Name = "SocialSendReply";
        send.Disabled = string.IsNullOrWhiteSpace(input.Text);
        actions.AddChild(send);
        input.TextChanged += value => {
            if (string.IsNullOrWhiteSpace(value)) _socialDrafts.Remove(post.Id);
            else _socialDrafts[post.Id] = value;
            send.Disabled = string.IsNullOrWhiteSpace(value);
        };
        input.TextSubmitted += _ => Send();
        return () => {
            input.PlaceholderText = Loc.Tr("social.reply_placeholder");
            send.Text = Loc.Tr("social.publish_reply");
        };
    }

    private string SocialDate(int month, int day) => Loc.TrF("social.date", CalendarYearAt(month), month % 12 + 1, day);
}
