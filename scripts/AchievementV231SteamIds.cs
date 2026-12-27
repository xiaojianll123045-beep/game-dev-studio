using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

/// <summary>Single V2.3.1 local achievement ID -> Steam numeric API-name mapping.</summary>
public static class AchievementV231SteamIds
{
    private static readonly Dictionary<string, string> Map = new(StringComparer.Ordinal)
    {
        ["ach_garage_miracle"] = "1001",
        ["ach_its_a_feature"] = "1002",
        ["ach_buy_bug_get_game"] = "1003",
        ["ach_new_folder"] = "1004",
        ["ach_midprod_reboot"] = "1005",
        ["ach_genre_founder"] = "1006",
        ["ach_ninth_art"] = "1007",
        ["ach_curse_and_pay"] = "1008",
        ["ach_runtime_betrayal"] = "1009",
        ["ach_huang_scalpel"] = "1010",
        ["ach_red_to_green"] = "1011",
        ["ach_dragonfruit_cpu"] = "1012",
        ["ach_one_wafer_three_skus"] = "1013",
        ["ach_glue_is_power"] = "1014",
        ["ach_respin_burner"] = "1015",
        ["ach_risk_production_win"] = "1016",
        ["ach_silicon_legacy_debt"] = "1017",
        ["ach_second_source_curse"] = "1018",
        ["ach_fab_never_stops"] = "1019",
        ["ach_sanction_bypass"] = "1020",
        ["ach_one_core_working"] = "1021",
        ["ach_apple_iron_fist"] = "1022",
        ["ach_windows_curse"] = "1023",
        ["ach_dragon_slayer"] = "1024",
        ["ach_no_miners_allowed"] = "1025",
        ["ach_osborne_waiters"] = "1026",
        ["ach_gray_market_lock"] = "1027",
        ["ach_format_war_victor"] = "1028",
        ["ach_handheld_dimension_hit"] = "1029",
        ["ach_alumni_mafia"] = "1030",
        ["ach_corp_nursing_home"] = "1031",
        ["ach_hardcore_grinder"] = "1032",
        ["ach_underwater_options"] = "1033",
        ["ach_negative_sale_price"] = "1034",
        ["ach_going_private"] = "1035",
        ["ach_white_knight_save"] = "1036",
        ["ach_take_or_pay_bleed"] = "1037",
        ["ach_price_protection_shock"] = "1038",
        ["ach_power_is_compute"] = "1039",
        ["ach_strongest_legal_dept"] = "1040",
        ["ach_patent_mad_draw"] = "1041",
        ["ach_injunction_bond_lost"] = "1042",
        ["ach_npe_nightmare"] = "1043",
        ["ach_frand_smackdown"] = "1044",
        ["ach_rivals_as_tenants"] = "1045",
        ["ach_y2k_apocalypse"] = "1046",
        ["ach_y2k_savior"] = "1047",
        ["ach_sega_comeback"] = "1048",
        ["ach_rewrite_history"] = "1049",
        ["ach_ai_blurry_mess"] = "1050",
        ["ach_photonics_too_fragile"] = "1051",
        ["ach_pim_programmer_hell"] = "1052",
        ["ach_engineering_hedge"] = "1053",
        ["ach_vertical_monster"] = "1054",
        ["ach_six_paths_master"] = "1055",
    };

    public static IReadOnlyDictionary<string, string> All =>
        new ReadOnlyDictionary<string, string>(Map);

    public static bool TryGetApiName(string id, out string apiName)
    {
        if (id != IronmanCareerAward.Id) return Map.TryGetValue(id ?? "", out apiName);
        apiName = "1056";
        return true;
    }

    public static string ApiName(string id) =>
        TryGetApiName(id, out string apiName) ? apiName : null;
}
