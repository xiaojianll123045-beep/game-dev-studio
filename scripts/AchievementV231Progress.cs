using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;

/// <summary>
/// Account-level V2.3.1 achievements. This store has no reference to a save slot
/// or the simulation, and only accepts events from a settled, eligible transaction.
/// </summary>
public static class AchievementV231Progress
{
    public const string SchemaVersion = "2.3.1";
    public const int Count = 55;
    private const string ProfilePath = "user://player_profile.json";
    private static readonly string[] IdsInBitOrder =
    {
        "ach_garage_miracle", "ach_its_a_feature", "ach_buy_bug_get_game", "ach_new_folder", "ach_midprod_reboot", "ach_genre_founder", "ach_ninth_art", "ach_curse_and_pay", "ach_runtime_betrayal",
        "ach_huang_scalpel", "ach_red_to_green", "ach_dragonfruit_cpu", "ach_one_wafer_three_skus", "ach_glue_is_power", "ach_respin_burner", "ach_risk_production_win", "ach_silicon_legacy_debt", "ach_second_source_curse", "ach_fab_never_stops", "ach_sanction_bypass",
        "ach_one_core_working", "ach_apple_iron_fist", "ach_windows_curse", "ach_dragon_slayer", "ach_no_miners_allowed", "ach_osborne_waiters", "ach_gray_market_lock", "ach_format_war_victor", "ach_handheld_dimension_hit",
        "ach_alumni_mafia", "ach_corp_nursing_home", "ach_hardcore_grinder", "ach_underwater_options", "ach_negative_sale_price", "ach_going_private", "ach_white_knight_save", "ach_take_or_pay_bleed", "ach_price_protection_shock", "ach_power_is_compute",
        "ach_strongest_legal_dept", "ach_patent_mad_draw", "ach_injunction_bond_lost", "ach_npe_nightmare", "ach_frand_smackdown", "ach_rivals_as_tenants",
        "ach_y2k_apocalypse", "ach_y2k_savior", "ach_sega_comeback", "ach_rewrite_history", "ach_ai_blurry_mess", "ach_photonics_too_fragile", "ach_pim_programmer_hell", "ach_engineering_hedge", "ach_vertical_monster", SixPathsId, IronmanCareerAward.Id
    };
    private static readonly HashSet<string> AllowedIds = new(IdsInBitOrder, StringComparer.Ordinal);
    private static readonly object Sync = new();
    private static ulong _bits;
    private static int _completedSchools;
    internal const string SixPathsId = "ach_six_paths_master";
    private static JsonObject _profile = new();
    private static bool _loaded;

    public static bool IsKnown(string id) => id != null && AllowedIds.Contains(id);
    // Explicit cheat-console hook; calling this is permanent for the active process.
    private static bool _cheatConsoleUsed;
    public static void DisableForCheats() => _cheatConsoleUsed = true;
    public static IReadOnlyList<string> Ids { get; } = Array.AsReadOnly(IdsInBitOrder[..Count]);
    internal static string CategoryAt(int index) => index < 9 ? "GAME_DEVELOPMENT" : index < 20 ? "SEMICONDUCTOR" : index < 29 ? "OS_ECOSYSTEM" : index < 39 ? "GOVERNANCE" : index < 45 ? "LEGAL_WARFARE" : "ENDGAME";
    internal static bool IsHidden(string id) => id is "ach_its_a_feature" or "ach_buy_bug_get_game" or "ach_new_folder" or "ach_midprod_reboot" or "ach_curse_and_pay" or "ach_runtime_betrayal" or "ach_dragonfruit_cpu" or "ach_respin_burner" or "ach_silicon_legacy_debt" or "ach_second_source_curse" or "ach_one_core_working" or "ach_osborne_waiters" or "ach_gray_market_lock" or "ach_alumni_mafia" or "ach_corp_nursing_home" or "ach_underwater_options" or "ach_negative_sale_price" or "ach_take_or_pay_bleed" or "ach_price_protection_shock" or "ach_injunction_bond_lost" or "ach_frand_smackdown" or "ach_y2k_apocalypse" or "ach_ai_blurry_mess";

    public static bool IsUnlocked(string id)
    {
        lock (Sync) { Load(); return IsKnown(id) && (_bits & (1UL << BitIndex(id))) != 0; }
    }

    // Compatibility shims for gallery code owned by the parallel UI/catalog task.
    public static bool Contains(string id) => IsUnlocked(id);
    public static IEnumerable<string> Unlocked
    {
        get { lock (Sync) { Load(); return AllowedIds.Where(id => (_bits & (1UL << BitIndex(id))) != 0).ToArray(); } }
    }

    private static int BitIndex(string id) => Array.FindIndex(IdsInBitOrder, known => known == id);
    internal static int IndexOf(string id) => BitIndex(id);

    private static bool Eligible(GameManager game)
    {
        if (game == null || !game.OpeningAchievementsAllowed || !ModAPI.IsFeatureEnabled(ModAPI.Features.AchievementSystem)) return false;
        // Creator preset disables any of the endless rules. Disabling an individual
        // rule is also ineligible: toggling back on must not retroactively certify a run.
        if (game.HasIndustryCampaign && FrontierBalance.Rules.Any(rule => !game.IndustryEndlessRuleEnabled(rule))) return false;
        return !game.CommandAchievementsBlocked && !_cheatConsoleUsed && !CheatFuseActive(game);
    }

    internal static void MarkDebugConsoleUsed() => _cheatConsoleUsed = true;

    private static bool CheatFuseActive(GameManager game)
    {
        // Only explicit debug/audit switches can set this fuse. Ordinary popups named
        // "DevMenu" are production development tools and are not a cheat console.
        foreach (string name in new[] { "CheatsEnabled", "DebugCheatsEnabled", "CheatConsoleUsed", "AchievementCheatsDisabled" })
        {
            var field = game.GetType().GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            if (field?.FieldType == typeof(bool) && (bool)field.GetValue(game)) return true;
            var property = game.GetType().GetProperty(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            if (property?.PropertyType == typeof(bool) && property.GetIndexParameters().Length == 0 && (bool)property.GetValue(game, null)) return true;
        }
        return false;
    }

    public static bool TryUnlock(AchievementManager manager, string id) => TryUnlock(manager, id, out _);

    internal static bool TryUnlock(AchievementManager manager, string id, CampusAwardEvidence evidence) => TryUnlock(manager, id, out _, evidence);

    internal static bool SettleReceipt(AchievementManager manager, string id, CampusAwardEvidence evidence)
    {
        TryUnlock(manager, id, out bool settled, evidence);
        return settled;
    }

    private static bool TryUnlock(AchievementManager manager, string id, out bool settled, CampusAwardEvidence evidence = null)
    {
        settled = false;
        if (manager == null || !IsKnown(id)) return false;
        GameManager game;
        lock (Sync)
        {
            Load();
            game = manager.GetParent<GameManager>();
            ulong bit = 1UL << BitIndex(id);
            if ((_bits & bit) != 0 || !Eligible(game) || id == IronmanCareerAward.Id && !game.QualifiesForIronmanYear)
            {
                settled = true;
                return false;
            }
            if (game.IsIronmanCareer)
            {
                settled = true;
                return game.StageIronmanAward(id, evidence);
            }
            if (!Commit(_bits | bit, _completedSchools)) return false;
            settled = true;
        }
        game.RememberCampusAward(id, evidence);
        PublishUnlock(manager, game, id);
        return true;
    }

    private static void PublishUnlock(AchievementManager manager, GameManager game, string id)
    {
        manager.Unlocked.Add(id);
        manager.NewUnlocks.Add(id);
        game.PublishAfterMonth(() => SteamManager.UnlockAchievement(id));
        manager.ShowV231Unlock(id);
    }

    internal static void RecordFrontierSchool(GameManager game, AchievementManager manager, string school)
    {
        int index = Array.IndexOf(GameManager.FrontierSchoolIds, school);
        if (index < 0 || manager == null) return;
        lock (Sync)
        {
            Load();
            int schools = _completedSchools | (1 << index);
            if (schools == _completedSchools || !Eligible(game)) return;
            if (game.IsIronmanCareer)
            {
                game.StageIronmanSchool(school);
                return;
            }
            ulong bits = _bits;
            if (schools == (1 << GameManager.FrontierSchoolIds.Length) - 1) bits |= 1UL << BitIndex(SixPathsId);
            bool unlocked = bits != _bits;
            if (!Commit(bits, schools) || !unlocked) return;
        }
        game.RememberCampusAward(SixPathsId, game.CampusSchoolCompletion());
        PublishUnlock(manager, game, SixPathsId);
    }

    internal static bool PublishIronmanReceipt(AchievementManager manager, GameManager game, IronmanAwardReceipt receipt)
    {
        string award = receipt.Id;
        lock (Sync)
        {
            Load();
            ulong bits = _bits;
            int schools = _completedSchools;
            if (receipt.School != null)
            {
                schools |= 1 << Array.IndexOf(GameManager.FrontierSchoolIds, receipt.School);
                award = schools == (1 << GameManager.FrontierSchoolIds.Length) - 1 ? SixPathsId : null;
            }
            if (award != null) bits |= 1UL << BitIndex(award);
            if (bits == _bits && schools == _completedSchools) return true;
            if (bits == _bits) award = null;
            if (!Commit(bits, schools)) return false;
        }
        if (award != null) PublishUnlock(manager, game, award);
        return true;
    }

    private static void Load()
    {
        if (_loaded) return;
        try
        {
            string path = ProjectSettings.GlobalizePath(ProfilePath);
            // A temporarily unreadable account must be retried before it can be updated.
            string json = File.ReadAllText(path);
            _loaded = true;
            using var document = JsonDocument.Parse(json);
            _profile = JsonNode.Parse(document.RootElement.GetRawText()) as JsonObject ?? new JsonObject();
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("achievement_v231", out var progress) || progress.ValueKind != JsonValueKind.Object) return;
            if (!progress.TryGetProperty("schema_version", out var version) || version.GetString() != SchemaVersion) return;
            if (!progress.TryGetProperty("unlocked", out var unlocked) || unlocked.ValueKind != JsonValueKind.Array) return;
            // Any malformed row rejects the entire achievement block rather than
            // accidentally interpreting old IDs as positions in the new catalog.
            ulong bits = 0;
            foreach (var row in unlocked.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.String || !IsKnown(row.GetString())) return;
                bits |= 1UL << BitIndex(row.GetString());
            }
            _bits = bits;
            if (progress.TryGetProperty("completed_schools", out var schools) && schools.ValueKind == JsonValueKind.Array)
                foreach (var row in schools.EnumerateArray())
                {
                    int index = row.ValueKind == JsonValueKind.String ? Array.IndexOf(GameManager.FrontierSchoolIds, row.GetString()) : -1;
                    if (index >= 0) _completedSchools |= 1 << index;
                }
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            _loaded = true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            GD.PushWarning($"[Achievements V2.3.1] Account profile ignored: {error.Message}");
        }
    }

    private static JsonObject SteamConfirmations => (_profile["achievement_v231"] as JsonObject)?["steam_confirmed"] as JsonObject;

    private static HashSet<string> ReadSteamConfirmations(string user)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (SteamConfirmations?[user] is JsonArray confirmed)
            foreach (var row in confirmed)
                if (row is JsonValue value && value.TryGetValue<string>(out var id) && IsKnown(id)) ids.Add(id);
        return ids;
    }

    internal static string[] UnconfirmedSteamAchievements(ulong user)
    {
        lock (Sync)
        {
            Load();
            var confirmed = ReadSteamConfirmations(user.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return IdsInBitOrder.Where((id, index) => (_bits & (1UL << index)) != 0 && !confirmed.Contains(id)).ToArray();
        }
    }

    internal static void ConfirmSteamAchievements(ulong user, IEnumerable<string> ids)
    {
        lock (Sync)
        {
            Load();
            string key = user.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var confirmed = ReadSteamConfirmations(key);
            int previous = confirmed.Count;
            confirmed.UnionWith(ids.Where(id => IsKnown(id) && (_bits & (1UL << BitIndex(id))) != 0));
            if (previous == confirmed.Count) return;
            var accounts = SteamConfirmations?.DeepClone() as JsonObject ?? new JsonObject();
            accounts[key] = new JsonArray(IdsInBitOrder.Where(confirmed.Contains).Select(id => (JsonNode)id).ToArray());
            Commit(_bits, _completedSchools, accounts);
        }
    }

    private static bool Commit(ulong bits, int schools, JsonObject steamConfirmed = null)
    {
        if (!_loaded) return false;
        string target = ProjectSettings.GlobalizePath(ProfilePath);
        string temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            // Preserve unrelated account settings owned by other systems.
            var progress = new JsonObject
            {
                ["schema_version"] = SchemaVersion,
                ["unlocked"] = new JsonArray(IdsInBitOrder.Where(id => (bits & (1UL << BitIndex(id))) != 0).Select(id => (JsonNode)id).ToArray()),
                ["completed_schools"] = new JsonArray(GameManager.FrontierSchoolIds.Where((_, index) => (schools & (1 << index)) != 0)
                    .Select(school => (JsonNode)school).ToArray())
            };
            if ((steamConfirmed ?? SteamConfirmations?.DeepClone()) is { } confirmed) progress["steam_confirmed"] = confirmed;
            var profile = (JsonObject)_profile.DeepClone();
            profile["achievement_v231"] = progress;
            File.WriteAllText(temporary, profile.ToJsonString(), new System.Text.UTF8Encoding(false));
            File.Move(temporary, target, true);
            _profile = profile;
            _bits = bits;
            _completedSchools = schools;
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            GD.PushWarning($"[Achievements V2.3.1] Account profile not saved: {error.Message}");
            return false;
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}

public partial class AchievementManager
{
    private void AddV231Achievements()
    {
        // Prefer the parallel immutable catalog once it has been integrated.
        if (Type.GetType("AchievementV231Catalog") is { } catalog &&
            catalog.GetProperty("All", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)?.GetValue(null) is System.Collections.IEnumerable definitions)
        {
            foreach (object definition in definitions)
            {
                var type = definition.GetType();
                string id = type.GetProperty("Id")?.GetValue(definition) as string;
                if (!AchievementV231Progress.IsKnown(id)) continue;
                string title = type.GetProperty("Title")?.GetValue(definition) as string ?? id;
                string description = type.GetProperty("Description")?.GetValue(definition) as string ?? "";
                string category = type.GetProperty("Category")?.GetValue(definition)?.ToString() ?? AchievementV231Progress.CategoryAt(AchievementV231Progress.IndexOf(id));
                bool hidden = type.GetProperty("IsHidden")?.GetValue(definition) is true;
                AllAchievements.Add(new Achievement { Id = id, Name = title, Desc = description, Category = category, Rarity = hidden ? 3 : 0 });
            }
            if (AllAchievements.Count(entry => AchievementV231Progress.IsKnown(entry.Id)) == AchievementV231Progress.Count) return;
            AllAchievements.RemoveAll(entry => AchievementV231Progress.IsKnown(entry.Id));
        }

        // ID-only bootstrap: independent of catalog delivery or locale availability.
        for (int index = 0; index < AchievementV231Progress.Ids.Count; index++)
        {
            string id = AchievementV231Progress.Ids[index];
            AllAchievements.Add(new Achievement { Id = id, Name = Loc.Tr("ach." + id), Desc = Loc.Tr("ach." + id + "_desc"),
                Category = AchievementV231Progress.CategoryAt(index), Rarity = AchievementV231Progress.IsHidden(id) ? 3 : 0 });
        }
    }

    internal void ShowV231Unlock(string id)
    {
        var achievement = AllAchievements.Find(entry => entry.Id == id);
        if (achievement != null) ShowUnlockNotice(achievement);
    }
}
