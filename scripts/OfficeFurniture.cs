using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using static OfficeEffect;

public enum OfficeEffect { None, Satisfaction, Recovery, Programming, Art, Audio, Design, Research, Inspiration }
public record OfficeItem(string Id, string Category, string Zh, string En, int BasePrice, OfficeEffect Effect, int Points)
{
    internal SupporterCosmetics.Asset CatalogAsset { get; init; }
    public int Price => SupporterCosmetics.IsDecoration(Id) ? 0 : !GameplayInterceptors.Listening(GameplayInterceptors.OfficePrice) ? BasePrice : (int)GameplayInterceptors.Number(
        GameplayInterceptors.OfficePrice, new() { ["id"] = Id, ["category"] = Category }, () => BasePrice, 0, 1000000000);
}

public static class OfficeFurniture
{
    internal const string FireExtinguisherId = "office_extinguisher", AccessControlId = "office_access";

    internal static Vector2I Size(string id) => id == "espresso_bar" ? new(2, 2) : Vector2I.One;
    internal static bool IsFloorCovering(string id) => id is "striped_mat" or "checker_mat" or "round_rug" or "fringe_runner";
    internal static BonusRoom? ExtraRoom(string id) => id != null && id.StartsWith("bonus_room/", StringComparison.Ordinal) &&
        Enum.TryParse<BonusRoom>(id[11..], out var bonus) && BonusRoomData.Data.ContainsKey(bonus) ? bonus : null;

    public const string WorkstationId = "staff_workstation";
    private static readonly IReadOnlyList<OfficeItem> BuiltIn;
    public static IReadOnlyList<OfficeItem> Items => SupporterCosmetics.Furniture.Count == 0 ? BuiltIn : BuiltIn.Concat(SupporterCosmetics.Furniture).ToArray();

    private static readonly Dictionary<string, OfficeItem> ById = new(StringComparer.Ordinal);

    static OfficeFurniture()
    {
        var items = new List<OfficeItem>();
        void Add(string id, string category, string zh, string en, int price, OfficeEffect effect, int points)
        {
            var item = new OfficeItem(id, category, zh, en, price, effect, points);
            ById.Add(id, item);
            items.Add(item);
        }
        void Decor(string id, string category, string zh, string en, int price)
            => Add(id, category, zh, en, price, None, 0);

        // 基准开局资金 500,000。每格陈设的加成从 1 到 4 点，越省空间，单点成本越高。
        Add(WorkstationId, "workstations", "员工桌椅", "Desk and chair", OfficeComputerCatalog.Data.DesktopSeatCost, None, 0);
        Add("team_mailbox", "social", "同事信箱", "Team Mailbox", 2000, Satisfaction, 1);
        Add("snack_cart", "social", "零食推车", "Snack Cart", 5500, Satisfaction, 2);
        Add("jukebox", "social", "唱片点播机", "Jukebox", 12000, Satisfaction, 3);
        Add("claw_machine", "social", "抓娃娃机", "Claw Machine", 21000, Satisfaction, 4);

        Add("water_cooler", "break", "桶装饮水机", "Water Cooler", 2200, Recovery, 1);
        Add("tea_stand", "break", "泡茶小桌", "Tea Stand", 6000, Recovery, 2);
        Add("lounge_chair", "break", "阅读扶手椅", "Reading Armchair", 13000, Recovery, 3);
        Add("espresso_bar", "break", "意式咖啡吧", "Espresso Bar", 23000, Recovery, 4);

        Add("parts_drawers", "code", "电子元件柜", "Component Drawers", 3000, Programming, 1);
        Add("debug_terminal", "code", "调试终端", "Debug Terminal", 8000, Programming, 2);
        Add("build_rack", "code", "构建机架", "Build Server Rack", 16500, Programming, 3);
        Add("test_bench", "code", "硬件测试台", "Hardware Test Bench", 28000, Programming, 4);

        Add("pigment_cart", "atelier", "颜料推车", "Pigment Cart", 2600, Art, 1);
        Add("studio_easel", "atelier", "木制画架", "Studio Easel", 7000, Art, 2);
        Add("light_table", "atelier", "透写台", "Tracing Light Table", 15000, Art, 3);
        Add("pen_display", "atelier", "数位屏工作台", "Pen Display Station", 25500, Art, 4);

        Add("mic_stand", "sound", "立式话筒", "Studio Microphone", 2800, Audio, 1);
        Add("monitor_speaker", "sound", "监听音箱", "Studio Monitor", 7500, Audio, 2);
        Add("synth_keys", "sound", "合成器键盘", "Synthesizer", 15500, Audio, 3);
        Add("tape_deck", "sound", "开盘录音机", "Reel-to-Reel Recorder", 26500, Audio, 4);

        Add("token_table", "planning", "桌游推演桌", "Playtest Table", 2400, Design, 1);
        Add("pin_board", "planning", "软木故事板", "Cork Storyboard", 6500, Design, 2);
        Add("map_table", "planning", "关卡沙盘", "Level Sandbox", 14000, Design, 3);
        Add("prototype_press", "planning", "卡牌打样压机", "Card Proofing Press", 24000, Design, 4);

        Add("archive_shelf", "lab", "资料书架", "Reference Shelf", 3200, Research, 1);
        Add("microscope", "lab", "显微观察台", "Microscope Station", 8500, Research, 2);
        Add("sample_carousel", "lab", "旋转样本架", "Sample Carousel", 18000, Research, 3);
        Add("compute_cluster", "lab", "并行计算机组", "Parallel Compute Cluster", 30000, Research, 4);

        Add("reading_stand", "ideas", "灵感读物架", "Book Lectern", 2500, Inspiration, 1);
        Add("orrery", "ideas", "行星轨道仪", "Clockwork Orrery", 6800, Inspiration, 2);
        Add("arcade_cabinet", "ideas", "像素街机", "Pixel Arcade Cabinet", 14500, Inspiration, 3);
        Add("film_projector", "ideas", "胶片放映机", "Film Projector", 25000, Inspiration, 4);

        Decor("cactus", "garden", "陶盆仙人掌", "Potted Cactus", 450);
        Decor("bamboo", "garden", "石槽翠竹", "Bamboo Trough", 800);
        Decor("bonsai", "garden", "矮松盆景", "Pine Bonsai", 2400);
        Decor("aloe", "garden", "蓝釉芦荟盆", "Glazed Aloe Pot", 500);
        Decor("sunflower", "garden", "向日葵花桶", "Sunflower Pail", 650);
        Decor("mushroom_log", "garden", "蘑菇木墩", "Mushroom Stump", 750);
        Decor("topiary", "garden", "双球造型树", "Double Topiary", 1600);
        Decor("reed_bowl", "garden", "水钵香蒲", "Cattail Bowl", 850);

        Decor("cone_lamp", "interior", "锥罩落地灯", "Cone Floor Lamp", 950);
        Decor("paper_lantern", "interior", "折纸灯笼", "Paper Lantern", 1000);
        Decor("tripod_lamp", "interior", "三脚摄影灯", "Tripod Spotlight", 1600);
        Decor("beacon_lamp", "interior", "航标灯摆件", "Harbor Beacon", 1300);
        Decor("striped_mat", "interior", "条纹门垫", "Striped Doormat", 250);
        Decor("checker_mat", "interior", "棋盘方毯", "Checkerboard Mat", 450);
        Decor("round_rug", "interior", "同心圆毯", "Concentric Rug", 600);
        Decor("fringe_runner", "interior", "流苏长毯", "Fringed Runner", 700);

        Decor("studio_cup", "curios", "黄铜纪念杯", "Brass Studio Cup", 1800);
        Decor("pixel_heart", "curios", "像素爱心", "Pixel Heart", 900);
        Decor("model_rocket", "curios", "模型火箭", "Model Rocket", 1500);
        Decor("desk_globe", "curios", "复古地球仪", "Vintage Globe", 1350);
        Decor("paper_boat", "curios", "纸船陈列台", "Paper Boat Display", 550);
        Decor("cat_figure", "curios", "招手猫摆件", "Waving Cat", 800);
        Decor("mountain_diorama", "curios", "雪山微缩景", "Alpine Diorama", 2200);
        Decor("film_slate", "curios", "导演场记板", "Director's Clapperboard", 750);

        Decor("milk_crate", "utility", "木条周转箱", "Slatted Crate", 350);
        Decor("suitcase_stack", "utility", "旅行箱叠架", "Vintage Luggage Stack", 1200);
        Decor("umbrella_rack", "utility", "门厅雨伞筒", "Umbrella Stand", 600);
        Decor("coat_tree", "utility", "枝杈衣帽架", "Wooden Coat Tree", 800);
        Decor("record_bin", "utility", "黑胶唱片箱", "Vinyl Record Bin", 950);
        Decor("parcel_stack", "utility", "叠放的包裹", "Stacked Parcels", 300);
        Decor("step_stool", "utility", "两级踏脚凳", "Two-Step Stool", 450);
        Decor("folding_screen", "utility", "三折屏风", "Folding Screen", 1700);
        Add(FireExtinguisherId, "utility", "", "", (int)GameManager.BuildRules.Items["extinguisher"].Price, None, 0);
        Add(AccessControlId, "utility", "", "", (int)GameManager.BuildRules.Items["access"].Price, None, 0);
        foreach (var (room, info) in BonusRoomData.Data)
            Add("bonus_room/" + room, "utility", "", "", (int)info.Cost, None, 0);
        BuiltIn = items.AsReadOnly();
    }

    /// <summary>按存档 ID 精确查找。空值及已移除的 ID 返回 null。</summary>
    public static OfficeItem Find(string id) => id != null && ById.TryGetValue(id, out var entry) ? entry : SupporterCosmetics.FindDecoration(id);

    public static string CategoryName(string key, bool en) => key switch
    {
        "launch_night_exhibit" => en ? Loc.Inline("Launch Night · Exhibits") : "首发之夜 · 展陈建筑",
        "launch_night_archive" => en ? Loc.Inline("Launch Night · Archive") : "首发之夜 · 典藏",
        "launch_night_workbench" => en ? Loc.Inline("Launch Night · Workbench") : "首发之夜 · 工位",
        "launch_night_premiere" => en ? Loc.Inline("Launch Night · Premiere") : "首发之夜 · 首映",
        "launch_night_lounge" => en ? Loc.Inline("Launch Night · Lounge") : "首发之夜 · 休息区",
        "workstations" => en ? Loc.Inline("Workstations") : "工位",
        "social" => en ? Loc.Inline("Team Corner") : "团队一角",
        "break" => en ? Loc.Inline("Break Room") : "休息补给",
        "code" => en ? Loc.Inline("Programming") : "编程设备",
        "atelier" => en ? Loc.Inline("Art Studio") : "美术工坊",
        "sound" => en ? Loc.Inline("Sound Studio") : "录音设备",
        "planning" => en ? Loc.Inline("Design Studio") : "策划工具",
        "lab" => en ? Loc.Inline("Research Lab") : "研究设备",
        "ideas" => en ? Loc.Inline("Inspiration") : "灵感收藏",
        "garden" => en ? Loc.Inline("Indoor Garden") : "室内园艺",
        "interior" => en ? Loc.Inline("Lamps & Rugs") : "灯具地毯",
        "curios" => en ? Loc.Inline("Display Pieces") : "陈列摆件",
        "utility" => en ? Loc.Inline("Hall & Storage") : "门厅收纳",
        _ => key ?? string.Empty
    };

    public static string EffectName(OfficeEffect effect, bool en) => effect switch
    {
        None => en ? Loc.Inline("Decoration only") : "纯装饰",
        Satisfaction => en ? Loc.Inline("Satisfaction") : "满意度",
        Recovery => en ? Loc.Inline("Fatigue recovery") : "疲劳恢复",
        Programming => en ? Loc.Inline("Programming") : "编程",
        Art => en ? Loc.Inline("Art") : "美术",
        Audio => en ? Loc.Inline("Audio") : "音频",
        Design => en ? Loc.Inline("Design") : "策划",
        Research => en ? Loc.Inline("Research") : "研究",
        Inspiration => en ? Loc.Inline("Inspiration") : "灵感",
        _ => effect.ToString()
    };
}
