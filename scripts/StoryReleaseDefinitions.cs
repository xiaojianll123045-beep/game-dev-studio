using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class StoryEvents
{
    private sealed record ReleaseDefinition(string TitleKey, string DescriptionKey, ReleaseOptionData[] Options,
        int? SalesAbove, int? BugCountAbove, string[][] Technology, bool Disabled = false, float? ScoreBelow = null, bool RequiresEngineLicensee = false);
    private sealed record ReleaseOptionData(string LabelKey, string LogKey, string ExtraLogKey, int Cost,
        string Category, float? SalesMultiplier, int FixBugs, int Cash, int DiehardFans,
        float? MonthlyDemandMultiplier, float? RefundShare, float? PatchRefundShare);

    internal static string ReleaseEventKey(GameProject project, string id) => $"release/{project.DesktopId}/{id}";
    private bool ReleaseSeen(GameProject project, string id) => _triggeredEvents.Contains(ReleaseEventKey(project, id));

    private enum ReleaseEventPhase { Launch, AfterLaunch, Awards, PreLaunch }

    private static ReleaseEventPhase ReleasePhase(string id) => id switch
    {
        "goty_nom" or "year_end_list" or "steam_award" => ReleaseEventPhase.Awards,
        "demo_feedback" or "license_issue" => ReleaseEventPhase.PreLaunch,
        "server_crash" or "day1_patch" or "crunch_protest" or "local_newspaper" or "industry_bulletin" or "major_review" or
            "streamer" or "steam_feature" or "crack_mock" => ReleaseEventPhase.Launch,
        _ => ReleaseEventPhase.AfterLaunch
    };

    private bool ReleaseFactsAllow(string id, GameProject game)
    {
        int age = _gm.GameMonth - game.OriginalReleaseMonth;
        bool audience = GameManager.StoryEventPaidAudience(game);
        bool store = _gm.StoryEventChannelMature("store");
        bool listed = store && _gm.StoryEventStoreTrade(game);
        bool social = _gm.StoryEventSocialReady;
        bool video = _gm.StoryEventVideoReady;
        bool canTimeRun = game.Genre is GameGenre.ACT or GameGenre.FPS or GameGenre.RAC or GameGenre.AVG;
        int days = _gm.BusinessDay - game.DesktopLaunchDay;
        return id switch
        {
            "server_crash" => audience && HostingAllows(id, game) && _gm.ClosedNetworkAvailable,
            "day1_patch" => audience && _gm.StoryEventTechnologyMature("network.fixed_broadband"),
            "local_newspaper" or "industry_bulletin" or "major_review" => audience,
            "steam_feature" => audience && listed,
            "streamer" => audience && video && listed,
            "crack_mock" => audience && listed && social && _gm.StoryEventDrmActive,
            "crunch_protest" => HasCampaignEvent($"crunch-two-months/{game.DesktopId}"),
            "review_war" => audience && days >= 7 && game.PublishedReviewScore.HasValue && GameDevManager.MediaReviewScores(game) is { Length: > 0 } reviews &&
                reviews.Max() - reviews.Min() >= 15,
            "refund_wave" => audience && days >= 3 && game.PriceModel == PriceModel.BuyToPlay && game.Market != null,
            "piracy" => audience && days >= 3 && listed && _gm.StoryEventDrmActive,
            "port_req" => audience && age >= 1,
            "modding" or "level_editor" => audience && age >= 1 && _gm.WorldTechnology.CanUse(GameManager.PlayerTechCompany, "tools.game_mod_kit"),
            "dlc_plan" => audience && age >= 1 && listed,
            "engine_backlash" => audience && age >= 1 && _compAI.Studios.Any(studio => studio.IsOperating && studio.HasPlayerEngine &&
                studio.Releases.Any(release => release.Score >= 85 && release.RoyaltyRate > 0 && release.Sales > 0 && release.ReleaseMonth >= _gm.GameMonth - 1)),
            "colorblind" => audience && age >= 1 && game.GraphicsScore > 0,
            "speedrun" or "bug_speedrun" => audience && days >= 7 && canTimeRun && game.BugCount > 0,
            "dev_challenge" => audience && days >= 7 && canTimeRun && social,
            "cultural" or "politician" => audience && days >= 7 && game.Theme is GameTheme.War or GameTheme.Historical &&
                game.Market?.Receipts.Any(receipt => receipt.RegionalTrades?.Any(trade => trade.Units > 0) == true) == true,
            "ost_req" => audience && age >= 1 && game.AudioScore > 0,
            "review_bomb" => audience && days >= 7 && listed && social && game.FanSatisfaction < .8f &&
                !HasCampaignEvent($"trust-bomb/{game.DesktopId}"),
            "humble_bundle" => audience && age >= 3 && listed,
            "engine_license" => audience && age >= 1 && game.SynergyBonus > 0 && _gm.Engines.Count > 0 &&
                _compAI.Studios.Any(studio => studio.IsOperating && !studio.HasPlayerEngine),
            "acquisition" => audience && age >= 3 && _gm.GameMonth >= 24 &&
                _compAI.Studios.Any(studio => studio.IsOperating && studio.IsListed && studio.Money >= 1_000_000),
            "education_use" => audience && age >= 6 && game.FinalScore >= 85 && !HasCampaignEvent($"textbook_{game.DesktopId}"),
            "streamer_meme" => audience && days >= 3 && game.BugCount > 0 && video && social,
            "collector_edition" => audience && age >= 3 && _gm.CanPlacePhysicalRetailOrder(game),
            "crossplay" => audience && age >= 1 && game.OnlineServices &&
                Services.GameDevManager.CompletedProjects.Any(other => other.BaseProject == game && other.IsReleased &&
                    other.Platform != game.Platform && other.OnlineServices),
            "art_poach" => false,
            "movie_deal" => audience && age >= 6 && _gm.HasFranchiseGameRights(game),
            "green_game" => false,
            "museum" => audience && age >= 24,
            "devlog_viral" => audience && days >= 7 && social && game.MarketingSprintStarted,
            "localization" => audience && age >= 1 && game.StoryScore > 0 && _gm.F18GameRegions(game).Length > 1,
            "strategy_guide" => audience && age >= 1 && game.Genre is GameGenre.RPG or GameGenre.SLG or GameGenre.RTS,
            "clone_game" => audience && age >= 3 && _compAI.Studios.Any(studio => studio.IsOperating &&
                studio.Releases.Any(release => release.ReleaseMonth > game.OriginalReleaseMonth && release.Sales > 0 &&
                    release.Genre == game.Genre && release.Theme == game.Theme)),
            "crossover" => audience && age >= 3 && _gm.HasFranchiseGameRights(game) && _compAI.Studios.Any(studio =>
                studio.IsOperating && studio.Releases.Any(release => release.Sales >= 30_000 && release.Genre == game.Genre)),
            "fan_contest" => audience && age >= 2 && Services.FanManager.DiehardFans >= 100 && (social || _gm.CanPlacePhysicalRetailOrder(game)),
            "subscription" => audience && age >= 1 && listed && _gm.StoryEventChannelMature("subscription"),
            "milestone_1m" => audience && game.Market?.Receipts is { Count: > 0 } receipts &&
                game.Sales >= 1_000_000 && game.Sales - receipts[^1].Units < 1_000_000,
            "ex_employee" => false,
            "charity_stream" => audience && days >= 3 && video && _gm.StoryEventTechnologyMature("commerce.digital_payments"),
            "player_letters" => audience && days >= 7 && game.BugCount > 0,
            "retail_reorder" => audience && days >= 3 && _gm.CanPlacePhysicalRetailOrder(game),
            "goty_nom" or "year_end_list" => audience && days >= 30 && game.PublishedReviewScore.HasValue,
            "steam_award" => audience && days >= 30 && listed && _gm.StoryEventChannelMature("store", 12),
            "license_issue" => !game.IsReleased && _gm.FixF02DomesticEvent(game),
            "demo_feedback" => false,
            _ => false
        };
    }

    private void AddDataReleaseOffers(List<ReleaseOffer> pool, GameProject project, GameDevManager dev)
    {
        var definitions = new Dictionary<string, ReleaseDefinition>(ReleaseRules.Value.Offers);
        foreach (var entry in EventModDB.CustomEvents)
        {
            if (!entry.TryGetValue("id", out var key) || key.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(key.GetString()) || !entry.TryGetValue("releaseDefinition", out var data) ||
                !ModTechnologiesAllow(entry.TryGetValue("requiredTech", out var requirements) ? requirements : default)) continue;
            try
            {
                var definition = data.Deserialize<ReleaseDefinition>();
                if (definition == null || !definition.Disabled && !ValidReleaseDefinition(definition)) continue;
                definitions[key.GetString()] = definition;
                pool.RemoveAll(offer => offer.Id == key.GetString());
            }
            catch (JsonException ex)
            {
                GD.PushWarning($"Invalid release definition for {key.GetString()}: {ex.Message}");
            }
        }
        foreach (var (id, definition) in definitions)
        {
            if (definition.Disabled || !ValidReleaseDefinition(definition) || ReleaseSeen(project, id) ||
                definition.SalesAbove is int sales && project.Sales <= sales ||
                definition.BugCountAbove is int bugs && project.BugCount <= bugs ||
                definition.ScoreBelow is float score && project.FinalScore >= score) continue;
            var licensee = definition.RequiresEngineLicensee && project.SynergyBonus > 0
                ? _compAI?.Studios.FirstOrDefault(studio => studio.HasPlayerEngine) : null;
            if (definition.RequiresEngineLicensee && licensee == null) continue;
            var technology = definition.Technology;
            if (technology != null && !technology.All(group => group.Any(_gm.WorldTechnology.IsAvailable))) continue;
            pool.Add(BuildDataReleaseOffer(id, definition, project, dev, licensee?.Name));
        }
    }

    private static bool ValidReleaseDefinition(ReleaseDefinition definition) =>
        !string.IsNullOrWhiteSpace(definition.TitleKey) && !string.IsNullOrWhiteSpace(definition.DescriptionKey) &&
        definition.Options is { Length: >= 2 and <= 4 } && definition.Options.All(option => option != null &&
            !string.IsNullOrWhiteSpace(option.LabelKey) && option.Cost >= 0 && option.Cash >= 0 && option.FixBugs >= 0 &&
            (option.MonthlyDemandMultiplier is null or >= 0 and <= 100) && (option.RefundShare is null or >= 0 and <= 1) &&
            (option.PatchRefundShare is null || option.PatchRefundShare is > 0 and <= 1 && option.Cost == 0 &&
                option.RefundShare == null && Array.IndexOf(definition.Options, option) == 3) &&
            (option.SalesMultiplier == null || option.SalesMultiplier is >= 0 and <= 100) &&
            (Array.IndexOf(definition.Options, option) != 3 || option.Cost == 0) &&
            (option.Cost == 0 && option.Cash == 0 || !string.IsNullOrWhiteSpace(option.Category))) &&
        (definition.Technology == null || definition.Technology.All(group => group is { Length: > 0 } &&
            group.All(tech => !string.IsNullOrWhiteSpace(tech))));

    private ReleaseOffer BuildDataReleaseOffer(string id, ReleaseDefinition definition, GameProject project, GameDevManager dev, string licensee)
    {
        var a = definition.Options[0];
        var b = definition.Options[1];
        var c = definition.Options.ElementAtOrDefault(2);
        var d = definition.Options.ElementAtOrDefault(3);
        string Label(ReleaseOptionData option)
        {
            if (option == null) return null;
            if (option.PatchRefundShare is float patchShare) return Loc.TrF(option.LabelKey, patchShare);
            string key = option.LabelKey == "sim.release.server_crash.optA" ? "story.paid.server_crash" : option.LabelKey;
            string label = Loc.Tr(key);
            if (option.Cost > 0)
                return string.IsNullOrWhiteSpace(label) || label == key ? Loc.Tr("story.paid.custom_action") : label;
            string effects = Effects(option);
            return effects == null ? label : label + " · " + effects;
        }
        string Effects(ReleaseOptionData option)
        {
            var effects = new List<string>();
            bool paid = option.Cost > 0;
            if (option.RefundShare is float refund) effects.Add(Loc.TrF("story.effect.refund", refund));
            if (option.MonthlyDemandMultiplier is float demand) effects.Add(Loc.TrF("story.effect.monthly_demand", demand - 1));
            if (option.SalesMultiplier is float sales && (!paid || sales != 1f))
                effects.Add(Loc.TrF(paid ? "story.paid.signed_sales" : "story.effect.sales", sales - 1));
            if (option.DiehardFans != 0) effects.Add(Loc.TrF(paid ? "story.paid.diehard" : "story.effect.diehard", option.DiehardFans));
            if (option.FixBugs > 0) effects.Add(Loc.TrF(paid ? "story.paid.fix_bugs" : "story.effect.bugs", option.FixBugs));
            if (option.Cash > 0) effects.Add(Loc.TrF(paid ? "story.paid.income" : "story.effect.cash", option.Cash));
            return effects.Count == 0 ? null : string.Join(" · ", effects);
        }
        string Preview(ReleaseOptionData option) => option is { Cost: > 0 } ? Effects(option) : null;
        (int Amount, string Category) Price(ReleaseOptionData option) => option == null ? default : (option.Cost, option.Category);
        Action Apply(ReleaseOptionData option) => option == null ? null : () =>
        {
            if (option.SalesMultiplier is float multiplier)
                project.Sales = (int)Math.Clamp(project.Sales * (double)multiplier, 0, int.MaxValue);
            if (option.FixBugs > 0) project.FixBugs(option.FixBugs);
            if (option.Cash > 0) _res.EarnMoney(option.Cash, option.Category);
            if (option.MonthlyDemandMultiplier is float demand) project.MonthlySalesBonus *= demand;
            if (option.RefundShare is float refund) ApplyStoryRefund(project, RefundAmount(project, refund), $"release/{id}/{_gm.GameMonth}");
            if (option.DiehardFans != 0) Services.FanManager?.ChangeFans(diehard: option.DiehardFans);
            if (!string.IsNullOrWhiteSpace(option.LogKey)) project.DevLog.Add(Loc.Tr(option.LogKey));
            if (!string.IsNullOrWhiteSpace(option.ExtraLogKey)) project.DevLog.Add(Loc.Tr(option.ExtraLogKey));
        };
        bool ApplyFourth()
        {
            if (d.PatchRefundShare is float share && !StartRefundPatch(project, dev, share)) return false;
            Apply(d)();
            return true;
        }
        return new(id, Loc.Tr(definition.TitleKey), Loc.TrF(definition.DescriptionKey, licensee ?? project.Name, project.BugCount),
            Apply(a), Apply(b), Apply(c), Label(a), Label(b), Label(c), Price(a), Price(b), Price(c),
            ModTriggerKey: ReleaseRules.Value.Dependencies.ContainsKey(id) ? null : id, OptionD: Label(d), OnD: d == null ? null : ApplyFourth,
            PreviewA: Preview(a), PreviewB: Preview(b), PreviewC: Preview(c));
    }
}
