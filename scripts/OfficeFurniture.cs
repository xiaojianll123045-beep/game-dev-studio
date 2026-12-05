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
    public const string WorkstationId = "staff_workstation";
    private static readonly IReadOnlyList<OfficeItem> BuiltIn;
    public static IReadOnlyList<OfficeItem> Items => SupporterCosmetics.Furniture.Count == 0 ? BuiltIn : BuiltIn.Concat(SupporterCosmetics.Furniture).ToArray();

    private static readonly Dictionary<string, (OfficeItem Item, Action<OfficeFurnitureModels> Draw)> ById = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, ArrayMesh> Meshes = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Texture2D> Thumbnails = new(StringComparer.Ordinal);

    static OfficeFurniture()
    {
        var items = new List<OfficeItem>();
        void Add(string id, string category, string zh, string en, int price, OfficeEffect effect, int points, Action<OfficeFurnitureModels> draw)
        {
            var item = new OfficeItem(id, category, zh, en, price, effect, points);
            ById.Add(id, (item, draw));
            items.Add(item);
        }
        void Decor(string id, string category, string zh, string en, int price, Action<OfficeFurnitureModels> draw)
            => Add(id, category, zh, en, price, None, 0, draw);

        // 基准开局资金 500,000。每格陈设的加成从 1 到 4 点，越省空间，单点成本越高。
        Add(WorkstationId, "workstations", "员工工位", "Staff Workstation", 2500, None, 0, m => m.Workstation());
        Add("team_mailbox", "social", "同事信箱", "Team Mailbox", 2000, Satisfaction, 1, m => m.Mailbox());
        Add("snack_cart", "social", "零食推车", "Snack Cart", 5500, Satisfaction, 2, m => m.SnackCart());
        Add("jukebox", "social", "唱片点播机", "Jukebox", 12000, Satisfaction, 3, m => m.Jukebox());
        Add("claw_machine", "social", "抓娃娃机", "Claw Machine", 21000, Satisfaction, 4, m => m.ClawMachine());

        Add("water_cooler", "break", "桶装饮水机", "Water Cooler", 2200, Recovery, 1, m => m.WaterCooler());
        Add("tea_stand", "break", "泡茶小桌", "Tea Stand", 6000, Recovery, 2, m => m.TeaStand());
        Add("lounge_chair", "break", "阅读扶手椅", "Reading Armchair", 13000, Recovery, 3, m => m.Armchair());
        Add("espresso_bar", "break", "意式咖啡吧", "Espresso Bar", 23000, Recovery, 4, m => m.EspressoBar());

        Add("parts_drawers", "code", "电子元件柜", "Component Drawers", 3000, Programming, 1, m => m.PartsDrawers());
        Add("debug_terminal", "code", "调试终端", "Debug Terminal", 8000, Programming, 2, m => m.DebugTerminal());
        Add("build_rack", "code", "构建机架", "Build Server Rack", 16500, Programming, 3, m => m.BuildRack());
        Add("test_bench", "code", "硬件测试台", "Hardware Test Bench", 28000, Programming, 4, m => m.TestBench());

        Add("pigment_cart", "atelier", "颜料推车", "Pigment Cart", 2600, Art, 1, m => m.PigmentCart());
        Add("studio_easel", "atelier", "木制画架", "Studio Easel", 7000, Art, 2, m => m.Easel());
        Add("light_table", "atelier", "透写台", "Tracing Light Table", 15000, Art, 3, m => m.LightTable());
        Add("pen_display", "atelier", "数位屏工作台", "Pen Display Station", 25500, Art, 4, m => m.PenDisplay());

        Add("mic_stand", "sound", "立式话筒", "Studio Microphone", 2800, Audio, 1, m => m.Microphone());
        Add("monitor_speaker", "sound", "监听音箱", "Studio Monitor", 7500, Audio, 2, m => m.MonitorSpeaker());
        Add("synth_keys", "sound", "合成器键盘", "Synthesizer", 15500, Audio, 3, m => m.Synthesizer());
        Add("tape_deck", "sound", "开盘录音机", "Reel-to-Reel Recorder", 26500, Audio, 4, m => m.TapeDeck());

        Add("token_table", "planning", "桌游推演桌", "Playtest Table", 2400, Design, 1, m => m.TokenTable());
        Add("pin_board", "planning", "软木故事板", "Cork Storyboard", 6500, Design, 2, m => m.PinBoard());
        Add("map_table", "planning", "关卡沙盘", "Level Sandbox", 14000, Design, 3, m => m.MapTable());
        Add("prototype_press", "planning", "卡牌打样压机", "Card Proofing Press", 24000, Design, 4, m => m.ProofingPress());

        Add("archive_shelf", "lab", "资料书架", "Reference Shelf", 3200, Research, 1, m => m.ArchiveShelf());
        Add("microscope", "lab", "显微观察台", "Microscope Station", 8500, Research, 2, m => m.Microscope());
        Add("sample_carousel", "lab", "旋转样本架", "Sample Carousel", 18000, Research, 3, m => m.SampleCarousel());
        Add("compute_cluster", "lab", "并行计算机组", "Parallel Compute Cluster", 30000, Research, 4, m => m.ComputeCluster());

        Add("reading_stand", "ideas", "灵感读物架", "Book Lectern", 2500, Inspiration, 1, m => m.Lectern());
        Add("orrery", "ideas", "行星轨道仪", "Clockwork Orrery", 6800, Inspiration, 2, m => m.Orrery());
        Add("arcade_cabinet", "ideas", "像素街机", "Pixel Arcade Cabinet", 14500, Inspiration, 3, m => m.Arcade());
        Add("film_projector", "ideas", "胶片放映机", "Film Projector", 25000, Inspiration, 4, m => m.FilmProjector());

        Decor("cactus", "garden", "陶盆仙人掌", "Potted Cactus", 450, m => m.Cactus());
        Decor("bamboo", "garden", "石槽翠竹", "Bamboo Trough", 800, m => m.Bamboo());
        Decor("bonsai", "garden", "矮松盆景", "Pine Bonsai", 2400, m => m.Bonsai());
        Decor("aloe", "garden", "蓝釉芦荟盆", "Glazed Aloe Pot", 500, m => m.Aloe());
        Decor("sunflower", "garden", "向日葵花桶", "Sunflower Pail", 650, m => m.Sunflower());
        Decor("mushroom_log", "garden", "蘑菇木墩", "Mushroom Stump", 750, m => m.MushroomLog());
        Decor("topiary", "garden", "双球造型树", "Double Topiary", 1600, m => m.Topiary());
        Decor("reed_bowl", "garden", "水钵香蒲", "Cattail Bowl", 850, m => m.ReedBowl());

        Decor("cone_lamp", "interior", "锥罩落地灯", "Cone Floor Lamp", 950, m => m.ConeLamp());
        Decor("paper_lantern", "interior", "折纸灯笼", "Paper Lantern", 1000, m => m.PaperLantern());
        Decor("tripod_lamp", "interior", "三脚摄影灯", "Tripod Spotlight", 1600, m => m.TripodLamp());
        Decor("beacon_lamp", "interior", "航标灯摆件", "Harbor Beacon", 1300, m => m.Beacon());
        Decor("striped_mat", "interior", "条纹门垫", "Striped Doormat", 250, m => m.StripedMat());
        Decor("checker_mat", "interior", "棋盘方毯", "Checkerboard Mat", 450, m => m.CheckerMat());
        Decor("round_rug", "interior", "同心圆毯", "Concentric Rug", 600, m => m.RoundRug());
        Decor("fringe_runner", "interior", "流苏长毯", "Fringed Runner", 700, m => m.FringeRunner());

        Decor("studio_cup", "curios", "黄铜纪念杯", "Brass Studio Cup", 1800, m => m.Trophy());
        Decor("pixel_heart", "curios", "像素爱心", "Pixel Heart", 900, m => m.PixelHeart());
        Decor("model_rocket", "curios", "模型火箭", "Model Rocket", 1500, m => m.Rocket());
        Decor("desk_globe", "curios", "复古地球仪", "Vintage Globe", 1350, m => m.Globe());
        Decor("paper_boat", "curios", "纸船陈列台", "Paper Boat Display", 550, m => m.PaperBoat());
        Decor("cat_figure", "curios", "招手猫摆件", "Waving Cat", 800, m => m.CatFigure());
        Decor("mountain_diorama", "curios", "雪山微缩景", "Alpine Diorama", 2200, m => m.MountainDiorama());
        Decor("film_slate", "curios", "导演场记板", "Director's Clapperboard", 750, m => m.FilmSlate());

        Decor("milk_crate", "utility", "木条周转箱", "Slatted Crate", 350, m => m.Crate());
        Decor("suitcase_stack", "utility", "旅行箱叠架", "Vintage Luggage Stack", 1200, m => m.Suitcases());
        Decor("umbrella_rack", "utility", "门厅雨伞筒", "Umbrella Stand", 600, m => m.UmbrellaStand());
        Decor("coat_tree", "utility", "枝杈衣帽架", "Wooden Coat Tree", 800, m => m.CoatTree());
        Decor("record_bin", "utility", "黑胶唱片箱", "Vinyl Record Bin", 950, m => m.RecordBin());
        Decor("parcel_stack", "utility", "叠放的包裹", "Stacked Parcels", 300, m => m.Parcels());
        Decor("step_stool", "utility", "两级踏脚凳", "Two-Step Stool", 450, m => m.StepStool());
        Decor("folding_screen", "utility", "三折屏风", "Folding Screen", 1700, m => m.FoldingScreen());
        BuiltIn = items.AsReadOnly();
    }

    /// <summary>按存档 ID 精确查找。空值及已移除的 ID 返回 null。</summary>
    public static OfficeItem Find(string id) => id != null && ById.TryGetValue(id, out var entry) ? entry.Item : SupporterCosmetics.FindDecoration(id);

    /// <summary>在 Godot 主线程调用。节点可独立放置或释放，重复陈设共享同一网格。</summary>
    public static Node3D CreateModel(OfficeItem item)
    {
        if (SupporterCosmetics.IsDecoration(item?.Id)) return SupporterCosmetics.DecorationModel(item.Id);
        if (item?.Id == null || !ById.TryGetValue(item.Id, out var entry))
            return new Node3D();
        if (!Meshes.TryGetValue(item.Id, out var mesh))
        {
            mesh = OfficeFurnitureModels.Bake(entry.Draw);
            Meshes.Add(item.Id, mesh);
        }
        return new MeshInstance3D { Name = item.Id, Mesh = mesh };
    }

    /// <summary>在 Godot 主线程同步取得目录图标。按存档 ID 缓存，未知物品返回 null。</summary>
    public static Texture2D CreateThumbnail(OfficeItem item)
    {
        if (item?.Id == null) return null;
        if (SupporterCosmetics.IsDecoration(item.Id)) return SupporterCosmetics.Thumbnail(SupporterCosmetics.Get(item.Id[SupporterCosmetics.FurniturePrefix.Length..]));
        if (Thumbnails.TryGetValue(item.Id, out var icon)) return icon;
        if (!ById.TryGetValue(item.Id, out var entry)) return null;

        icon = OfficeFurnitureThumbnail.Render(entry.Draw);
        Thumbnails.Add(item.Id, icon);
        return icon;
    }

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
