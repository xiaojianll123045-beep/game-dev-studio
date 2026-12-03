using System;
using System.Collections.Generic;
using Godot;
using Steamworks;

public partial class SteamManager
{
    // Published API names are case-sensitive, independent of the active UI language.
    private static readonly Dictionary<string, string> _achMap = new(StringComparer.Ordinal)
    {
        { "talent_zero", "ACH_TALENT_ZERO" },
        { "first_game", "初出茅庐" },
        { "first_hit", "一鸣惊人" },
        { "million_seller", "百万销量" },
        { "ten_million", "千万俱乐部" },
        { "score_95", "神作降临" },
        { "score_80", "评分过80" },
        { "ten_games", "高产似母猪" },
        { "fifty_games", "游戏工厂" },
        { "year_10", "十年老店" },
        { "year_30", "老乌龟" },
        { "money_100m", "亿万富翁" },
        { "team_50", "大公司" },
        { "engine_v5", "引擎大师" },
        { "all_tech", "全知全能" },
        { "fan_1m", "百万粉丝" },
        { "challenge_no_engine", "原始人" },
        { "challenge_solo", "独奏者" },
        { "challenge_10in10", "闪电侠" },
        { "challenge_three_aaa", "疯狂烧钱" },
        { "challenge_debt_zero", "洁癖患者" },
        { "challenge_no_marketing", "口碑相传" },
        { "challenge_open_source", "开源斗士" },
        { "challenge_all_genres", "全能导演" },
        { "easter_trash", "你是认真的吗？" },
        { "easter_bankrupt", "破产边缘" },
        { "easter_reject_100", "孤高の工作室" },
        { "easter_fired_ceo", "背叛" },
        { "easter_cease_desist", "律师函" },
        { "easter_man", "Man!" },
        { "easter_bug_feature", "Bug就是特性" },
        { "easter_free_game", "免费才是最贵的" },
        { "easter_trust_code", "相信代码" },
        { "easter_996", "996福报" },
        { "easter_remaster_king", "冷饭大师" },
        { "easter_lucky7", "Lucky 7" },
        { "easter_company_name", "知名工作室" },
        { "easter_founder_name", "致敬传奇" },
        { "easter_all_in", "我全都要" },
        { "easter_next_time", "下次一定" },
        { "easter_rival_hater", "友商是SB" },
        { "easter_crocodile_tears", "我哭了，我装的" },
        { "easter_regardless", "抛开事实不谈" },
        { "easter_god_like", "YYDS" },
        { "easter_broken", "破防了" },
        { "easter_lay_flat", "躺平" },
        { "easter_tanking", "摆烂" },
        { "easter_send_off", "送别" },
    };

    private const ulong AchievementGameId = 4960250;
    private const double StoreTimeoutSeconds = 30;
    private static readonly HashSet<string> _pending = new(StringComparer.Ordinal);
    // SetAchievement updates the client cache. Even a cached true still needs an ACK
    // if our earlier StoreStats failed or its callback has not arrived.
    private static readonly HashSet<string> _dirty = new(StringComparer.Ordinal);
    private static readonly HashSet<string> _submitted = new(StringComparer.Ordinal);
    private static readonly HashSet<string> _syncWarnings = new(StringComparer.Ordinal);
    private static Callback<UserStatsStored_t> _statsStored;
    private static ulong _achievementUser;
    private static bool _syncStarted, _waitingForStore;
    private static int _outstandingStores, _olderStores;
    private static double _delay, _backoff = 2;

    public static void UnlockAchievement(string id)
    {
        if (id == null || (!_achMap.ContainsKey(id) && !VictoryManager.IsKnown(id) &&
            !AchievementManager.CorporateAchievementIds.Contains(id) && Array.IndexOf(AchievementManager.FoundryAchievementIds, id) < 0)) return;
        if (_syncStarted) BindAchievementUser(CurrentAchievementUser());
        _pending.Add(id);
    }

    private static void StartAchievementSync()
    {
        _syncStarted = true;
        BindAchievementUser(CurrentAchievementUser());
    }

    private static void StopAchievementSync()
    {
        _syncStarted = false;
        _statsStored?.Dispose();
        _statsStored = null;
        ResetStoreTracking();
    }

    private static void ResetStoreTracking()
    {
        _submitted.Clear();
        _syncWarnings.Clear();
        _outstandingStores = _olderStores = 0;
        _waitingForStore = false;
        _delay = 0;
        _backoff = 2;
    }

    private static ulong CurrentAchievementUser()
    {
        try { return SteamUser.GetSteamID().m_SteamID; }
        catch (Exception e)
        {
            WarnOnce($"Steam user unavailable: {e.Message}");
            return 0;
        }
    }

    private static void BindAchievementUser(ulong user)
    {
        if (user == 0 || user == _achievementUser) return;
        if (_achievementUser != 0)
        {
            // Pending submissions belong to the previous account. Loading a save
            // under the new account supplies its own earned IDs.
            _pending.Clear();
            _dirty.Clear();
            // An outstanding store can still dispatch in this SDK session after the switch.
            int previousStores = _outstandingStores;
            ResetStoreTracking();
            _outstandingStores = previousStores;
        }
        _achievementUser = user;
    }

    private static void WarnOnce(string reason)
    {
        if (_syncWarnings.Add(reason)) GD.PushWarning($"[Steam] Achievement sync: {reason}");
    }

    private static void RetryAchievements()
    {
        _waitingForStore = false;
        _delay = _backoff;
        _backoff = Math.Min(120, _backoff * 2);
    }

    private static void TickAchievementSync(double delta)
    {
        if (!_syncStarted || _pending.Count == 0) return;
        _delay -= delta;
        if (_delay > 0) return;
        if (_waitingForStore)
        {
            WarnOnce("StoreStats callback timed out");
            RetryAchievements();
            return;
        }
        try
        {
            if (SteamUtils.GetAppID().m_AppId != AchievementGameId || !SteamUser.BLoggedOn())
            {
                RetryAchievements();
                return;
            }
            ulong user = CurrentAchievementUser();
            if (user == 0) { RetryAchievements(); return; }
            BindAchievementUser(user);
            if (_pending.Count == 0) return;
            _statsStored ??= Callback<UserStatsStored_t>.Create(OnAchievementStatsStored);
            FlushAchievements();
        }
        catch (Exception e)
        {
            WarnOnce($"{e.GetType().Name}: {e.Message}");
            RetryAchievements();
        }
    }

    private static void FlushAchievements()
    {
        // SDK 1.65 loads stats automatically. Both the schema and each row must be readable.
        var names = new HashSet<string>(StringComparer.Ordinal);
        uint count = SteamUserStats.GetNumAchievements();
        for (uint i = 0; i < count; i++) names.Add(SteamUserStats.GetAchievementName(i));
        var batch = new HashSet<string>(StringComparer.Ordinal);
        foreach (string id in new List<string>(_pending))
        {
            string name = _achMap.GetValueOrDefault(id, id); // Endings and corporate achievements use their exact catalogue ID.
            if (!names.Contains(name))
            {
                if (!names.Contains(id))
                {
                    if (count > 0) WarnOnce($"API name missing for {id} ({name})");
                    continue;
                }
                name = id;
            }
            if (!SteamUserStats.GetAchievement(name, out bool unlocked)) continue;
            if (unlocked && !_dirty.Contains(id))
            {
                _pending.Remove(id);
                continue;
            }
            if (!unlocked && !SteamUserStats.SetAchievement(name))
            {
                WarnOnce($"SetAchievement failed for {id} ({name})");
                continue;
            }
            _dirty.Add(id);
            batch.Add(id);
        }
        if (batch.Count == 0)
        {
            if (_pending.Count > 0) RetryAchievements();
            else _backoff = 2;
            return;
        }
        if (!SteamUserStats.StoreStats())
        {
            WarnOnce("StoreStats rejected the request");
            RetryAchievements();
            return;
        }
        if (!_submitted.SetEquals(batch))
        {
            _submitted.Clear();
            _submitted.UnionWith(batch);
            // Stored callbacks have no request ID. Discount outstanding older stores
            // before treating an OK as confirmation of this batch.
            _olderStores = _outstandingStores;
        }
        _outstandingStores++;
        _waitingForStore = true;
        _delay = StoreTimeoutSeconds;
    }

    private static void OnAchievementStatsStored(UserStatsStored_t result)
    {
        if (!_syncStarted || result.m_nGameID != AchievementGameId || _outstandingStores == 0 ||
            CurrentAchievementUser() != _achievementUser) return;
        _outstandingStores--;
        if (_submitted.Count == 0) return;
        if (result.m_eResult != EResult.k_EResultOK)
        {
            // A failure might be for the new batch. It cannot consume a potential older OK.
            _olderStores = Math.Min(_olderStores, _outstandingStores);
            WarnOnce($"StoreStats callback: {result.m_eResult}");
            RetryAchievements();
            return;
        }
        if (_olderStores > 0)
        {
            _olderStores--;
            if (_outstandingStores == 0) RetryAchievements();
            return;
        }
        _pending.ExceptWith(_submitted);
        _dirty.ExceptWith(_submitted);
        GD.Print($"[Steam] Achievement store confirmed ({_submitted.Count})");
        _submitted.Clear();
        _waitingForStore = false;
        _delay = 0;
        _backoff = 2;
    }
}
