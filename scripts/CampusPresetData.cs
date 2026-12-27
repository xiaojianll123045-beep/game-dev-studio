using System;
using System.Collections.Generic;
using System.Linq;

internal static class CampusPresetData
{
    internal const string Schema = "campus-preset/1";
    internal sealed record Entry(string Id, string Scope, CampusPresetConfiguration Configuration);

    private sealed record Block(int Count, double Width, double Depth, double Height);
    private sealed record Lift(int Building, string Id, int Count, int First, int Last, bool SkyLobbyExpress = false);
    private sealed record Seed(string Id, string Zh, string En, CampusPresetTags Tags, double Lot, string Material,
        int System, int Research, int Workshop, Block[] Blocks, Lift[] Lifts);

    private static readonly Lazy<Entry[]> Catalog = new(() => Seeds.Select(Create).ToArray());
    internal static IReadOnlyList<Entry> All => Catalog.Value;

    private static Block B(int count, double width, double depth, double height) => new(count, width, depth, height);
    private static Lift L(int building, string id, int count, int first, int last, bool express = false) =>
        new(building, id, count, first, last, express);

    private static Seed P(string id, string zh, string en, CampusPresetLocation location, int decade,
        CampusPresetScale scale, CampusPresetUse use, double lot, string material, int system, int research, int workshop,
        Block[] blocks, Lift[] lifts) => new(id, zh, en, new(location, decade, scale, use), lot, material, system, research, workshop, blocks, lifts);

    // Catalog BP01–BP40 from chapter-08-09-catalog-proposal.md. Current-world prices are supplied by the campus transaction.
    private static readonly Seed[] Seeds =
    [
        P("BP01", "农村农舍改造工作室", "Converted Farmhouse Studio",
            CampusPresetLocation.Rural, 1960, CampusPresetScale.SmallBuilding, CampusPresetUse.Office,
            400, "timber", 0, 0, 0, [B(2, 8, 8, 3.0)], []),
        P("BP02", "小镇沿街两层小楼", "Two-Storey Main Street Office",
            CampusPresetLocation.Town, 1960, CampusPresetScale.SmallBuilding, CampusPresetUse.Office,
            210, "brick", 0, 0, 0, [B(2, 8, 12, 3.2)], []),
        P("BP03", "郊区家庭车库", "Suburban Home Garage",
            CampusPresetLocation.Suburb, 1960, CampusPresetScale.Garage, CampusPresetUse.Office,
            120, "timber", 0, 0, 0, [B(1, 6, 6, 2.8)], []),
        P("BP04", "三层砖砌办公楼", "Three-Storey Brick Office",
            CampusPresetLocation.Downtown, 1960, CampusPresetScale.SmallBuilding, CampusPresetUse.Office,
            450, "brick", 1, 0, 0, [B(3, 14, 16, 3.4)], [L(0, "P1", 1, 1, 3)]),
        P("BP05", "1960 年代带大型机房的两层楼", "1960s Mainframe Research Building",
            CampusPresetLocation.TechnologyPark, 1960, CampusPresetScale.SmallBuilding, CampusPresetUse.Research,
            1300, "precast", 2, 2, 0, [B(2, 28, 22, 4.8)], [L(0, "P1", 1, 1, 2), L(0, "G1", 1, 1, 2)]),
        P("BP06", "乡道维修车库", "Roadside Repair Garage",
            CampusPresetLocation.Rural, 1970, CampusPresetScale.Garage, CampusPresetUse.Hardware,
            200, "blockwork", 1, 0, 1, [B(1, 8, 7, 3.3)], []),
        P("BP07", "镇广场服务楼", "Town Square Office",
            CampusPresetLocation.Town, 1970, CampusPresetScale.SmallBuilding, CampusPresetUse.Office,
            360, "stone", 1, 0, 0, [B(2, 13, 12, 3.3)], []),
        P("BP08", "仓库改造的开放办公室", "Warehouse-to-Office Conversion",
            CampusPresetLocation.Suburb, 1970, CampusPresetScale.SmallBuilding, CampusPresetUse.Office,
            1800, "brick", 1, 0, 0, [B(1, 36, 24, 5.6)], []),
        P("BP09", "市区租用写字楼的单层", "Leased Downtown Office Floor",
            CampusPresetLocation.Downtown, 1970, CampusPresetScale.OfficeTower, CampusPresetUse.Office,
            0, "glass", 1, 0, 0, [B(1, 24, 18, 3.6)], []),
        P("BP10", "小型科技园多栋楼", "Small Multi-Building Technology Park",
            CampusPresetLocation.TechnologyPark, 1970, CampusPresetScale.Campus, CampusPresetUse.Mixed,
            3600, "precast", 2, 2, 1, [B(2, 24, 18, 3.6), B(1, 20, 16, 4.2), B(1, 16, 12, 4.2)], [L(0, "P1", 1, 1, 2)]),
        P("BP11", "自建屋旁工作车库", "Detached Rural Studio Garage",
            CampusPresetLocation.Rural, 1980, CampusPresetScale.Garage, CampusPresetUse.Office,
            220, "timber", 0, 0, 0, [B(1, 8, 8, 3.0)], []),
        P("BP12", "镇街录音工作室", "High Street Audio Studio",
            CampusPresetLocation.Town, 1980, CampusPresetScale.SmallBuilding, CampusPresetUse.Research,
            520, "brick", 2, 1, 0, [B(2, 16, 14, 3.5)], [L(0, "P1", 1, 1, 2)]),
        P("BP13", "带样机车间的硬件研发楼", "Hardware R&D Building with Prototype Shop",
            CampusPresetLocation.Suburb, 1980, CampusPresetScale.SmallBuilding, CampusPresetUse.Hardware,
            2400, "precast", 2, 1, 3, [B(2, 32, 24, 4.6)], [L(0, "P1", 1, 1, 2), L(0, "G1", 1, 1, 2)]),
        P("BP14", "八层玻璃塔楼", "Eight-Storey Glass Tower",
            CampusPresetLocation.Downtown, 1980, CampusPresetScale.OfficeTower, CampusPresetUse.Office,
            1400, "glass", 2, 0, 0, [B(8, 30, 22, 3.6)], [L(0, "P3", 2, 1, 8)]),
        P("BP15", "带中庭和连廊的双楼园区", "Twin-Building Campus with Atrium and Skybridge",
            CampusPresetLocation.TechnologyPark, 1980, CampusPresetScale.Campus, CampusPresetUse.Mixed,
            4800, "glass", 2, 2, 2, [B(4, 36, 24, 4.0), B(4, 32, 24, 4.0)], [L(0, "P2", 2, 1, 4), L(1, "O2", 1, 1, 4)]),
        P("BP16", "谷仓式装配工坊", "Barn-Style Assembly Shop",
            CampusPresetLocation.Rural, 1990, CampusPresetScale.SmallBuilding, CampusPresetUse.Hardware,
            1200, "timber", 1, 0, 2, [B(1, 22, 16, 4.8)], []),
        P("BP17", "窄面街角办公室", "Narrow Corner Office",
            CampusPresetLocation.Town, 1990, CampusPresetScale.SmallBuilding, CampusPresetUse.Office,
            360, "brick", 1, 0, 0, [B(3, 12, 16, 3.3)], [L(0, "P1", 1, 1, 3)]),
        P("BP18", "澳大利亚带大面积遮阳的单层园区", "Australian Single-Storey Shaded Campus",
            CampusPresetLocation.Suburb, 1990, CampusPresetScale.Campus, CampusPresetUse.Office,
            5000, "timber", 1, 0, 0, [B(1, 32, 24, 3.8), B(1, 24, 18, 3.8), B(1, 18, 14, 3.8)], []),
        P("BP19", "带地下车库的高层", "High-Rise with Underground Parking",
            CampusPresetLocation.Downtown, 1990, CampusPresetScale.OfficeTower, CampusPresetUse.Office,
            2600, "glass", 3, 0, 0, [B(18, 32, 26, 3.8), B(2, 35, 20, 3.4)], [L(0, "P4", 3, -2, 18)]),
        P("BP20", "环境试验研究楼", "Environmental Test Research Building",
            CampusPresetLocation.TechnologyPark, 1990, CampusPresetScale.OfficeTower, CampusPresetUse.Research,
            2900, "precast", 2, 4, 0, [B(5, 30, 26, 4.1)], [L(0, "P2", 2, 1, 5), L(0, "G2", 1, 1, 5)]),
        P("BP21", "乡间模块装配棚", "Rural Module Assembly Shed",
            CampusPresetLocation.Rural, 2000, CampusPresetScale.SmallBuilding, CampusPresetUse.Hardware,
            1600, "blockwork", 1, 0, 3, [B(1, 28, 20, 4.4)], []),
        P("BP22", "庭院软件试验楼", "Courtyard Software Lab",
            CampusPresetLocation.Town, 2000, CampusPresetScale.SmallBuilding, CampusPresetUse.Research,
            900, "brick", 2, 2, 0, [B(2, 24, 20, 3.5)], [L(0, "P1", 1, 1, 2), L(0, "O1", 1, 1, 2)]),
        P("BP23", "环形总部", "Ring Headquarters",
            CampusPresetLocation.Suburb, 2000, CampusPresetScale.Campus, CampusPresetUse.Mixed,
            16000, "glass", 3, 4, 3, [B(4, 108, 108, 4.0)], [L(0, "P2", 4, 1, 4), L(0, "O2", 1, 1, 4)]),
        P("BP24", "阶梯露台媒体实验楼", "Terraced Media Lab",
            CampusPresetLocation.Downtown, 2000, CampusPresetScale.OfficeTower, CampusPresetUse.Research,
            1600, "stone", 2, 3, 0, [B(6, 26, 22, 3.8)], [L(0, "P2", 2, 1, 6)]),
        P("BP25", "双翼存储与验证园区", "Storage and Validation Campus",
            CampusPresetLocation.TechnologyPark, 2000, CampusPresetScale.Campus, CampusPresetUse.Mixed,
            5500, "precast", 3, 5, 2, [B(3, 32, 24, 3.8), B(4, 28, 24, 3.8)], [L(0, "P1", 1, 1, 3), L(1, "P2", 1, 1, 4), L(1, "G2", 1, 1, 4)]),
        P("BP26", "乡野被动遮阳工作室", "Rural Passive-Shade Studio",
            CampusPresetLocation.Rural, 2010, CampusPresetScale.SmallBuilding, CampusPresetUse.Office,
            850, "timber", 1, 0, 0, [B(1, 22, 14, 3.6)], []),
        P("BP27", "旧邮运站联合园区", "Former Postal Depot Campus",
            CampusPresetLocation.Town, 2010, CampusPresetScale.Campus, CampusPresetUse.Mixed,
            2600, "brick", 2, 2, 1, [B(2, 28, 16, 4.0), B(1, 20, 16, 4.5)], [L(0, "P1", 1, 1, 2)]),
        P("BP28", "木结构绿色办公楼", "Green Timber Office",
            CampusPresetLocation.Suburb, 2010, CampusPresetScale.SmallBuilding, CampusPresetUse.Office,
            1700, "engineered_timber", 2, 0, 0, [B(3, 30, 22, 3.8)], [L(0, "P1", 1, 1, 3)]),
        P("BP29", "都市制作与测试塔", "Urban Production and Test Tower",
            CampusPresetLocation.Downtown, 2010, CampusPresetScale.OfficeTower, CampusPresetUse.Mixed,
            2200, "glass", 3, 5, 2, [B(16, 28, 24, 4.0)], [L(0, "P4", 3, 1, 16)]),
        P("BP30", "八层硬件验证工厂楼", "Eight-Storey Hardware Validation Building",
            CampusPresetLocation.TechnologyPark, 2010, CampusPresetScale.OfficeTower, CampusPresetUse.Hardware,
            4700, "precast", 3, 2, 6, [B(8, 40, 32, 4.4)], [L(0, "P3", 2, 1, 8), L(0, "G3", 1, 1, 8)]),
        P("BP31", "深檐循环修造工坊", "Deep-Eave Repair Workshop",
            CampusPresetLocation.Rural, 2020, CampusPresetScale.SmallBuilding, CampusPresetUse.Hardware,
            1600, "engineered_timber", 2, 0, 3, [B(1, 30, 18, 4.4)], []),
        P("BP32", "小镇木构联创楼", "Town Timber Collaboration Office",
            CampusPresetLocation.Town, 2020, CampusPresetScale.SmallBuilding, CampusPresetUse.Office,
            1350, "engineered_timber", 2, 0, 0, [B(3, 26, 18, 3.6)], [L(0, "P1", 1, 1, 3)]),
        P("BP33", "双院声学研发园区", "Twin-Court Acoustic Research Campus",
            CampusPresetLocation.Suburb, 2020, CampusPresetScale.Campus, CampusPresetUse.Research,
            3400, "blockwork", 2, 4, 0, [B(2, 26, 22, 4.0), B(2, 24, 20, 4.0)], [L(0, "P1", 2, 1, 2)]),
        P("BP34", "媒体裙楼与研发塔", "Media Podium and R&D Tower",
            CampusPresetLocation.Downtown, 2020, CampusPresetScale.OfficeTower, CampusPresetUse.Mixed,
            3000, "glass", 3, 6, 2, [B(4, 44, 32, 4.2), B(8, 30, 24, 4.2)], [L(0, "P3", 3, 1, 12), L(0, "O3", 1, 1, 8), L(0, "E1", 2, 1, 2)]),
        P("BP35", "低碳硬件试制园区", "Low-Carbon Hardware Pilot Campus",
            CampusPresetLocation.TechnologyPark, 2020, CampusPresetScale.Campus, CampusPresetUse.Mixed,
            7400, "engineered_timber", 3, 4, 7, [B(3, 40, 28, 4.0), B(2, 32, 24, 4.0), B(1, 28, 20, 4.8)], [L(0, "P1", 1, 1, 3), L(1, "P1", 1, 1, 2), L(1, "G1", 1, 1, 2)]),
        P("BP36", "百叶式分布研发站", "Louvred Distributed Research Station",
            CampusPresetLocation.Rural, 2030, CampusPresetScale.SmallBuilding, CampusPresetUse.Research,
            1400, "engineered_timber", 2, 2, 0, [B(2, 24, 18, 3.6)], [L(0, "P1", 1, 1, 2)]),
        P("BP37", "快装原型车库", "Quick-Build Prototype Garage",
            CampusPresetLocation.Town, 2030, CampusPresetScale.Garage, CampusPresetUse.Hardware,
            300, "precast", 1, 0, 1, [B(1, 12, 8, 3.6)], []),
        P("BP38", "模块化分期研究园区", "Modular Research Campus",
            CampusPresetLocation.Suburb, 2030, CampusPresetScale.Campus, CampusPresetUse.Research,
            4500, "engineered_timber", 3, 6, 0, [B(4, 30, 24, 4.0), B(2, 24, 22, 4.0)], [L(0, "P2", 1, 1, 4), L(1, "P1", 1, 1, 2)]),
        P("BP39", "空中大堂办公塔", "Sky-Lobby Office Tower",
            CampusPresetLocation.Downtown, 2030, CampusPresetScale.OfficeTower, CampusPresetUse.Office,
            4000, "glass", 3, 0, 0, [B(34, 34, 30, 3.8)], [L(0, "P5", 2, 1, 34, true), L(0, "P2", 2, 17, 24)]),
        P("BP40", "机器人联调园区", "Robotics Integration Campus",
            CampusPresetLocation.TechnologyPark, 2030, CampusPresetScale.Campus, CampusPresetUse.Mixed,
            10000, "precast", 3, 6, 8, [B(4, 42, 30, 4.2), B(3, 34, 26, 4.2), B(1, 34, 24, 5.2)], [L(0, "P2", 1, 1, 4), L(1, "P1", 1, 1, 3), L(0, "G2", 1, 1, 4)]),
    ];

    private static Entry Create(Seed seed)
    {
        var groups = seed.Id is "BP19" or "BP34" ? new[] { seed.Blocks } : seed.Blocks.Select(b => new[] { b }).ToArray();
        var buildings = new List<CampusPresetBuilding>();
        var bridges = new List<CampusPresetBridge>();
        var canopies = new List<CampusPresetCanopy>();
        var devices = new List<CampusPresetDevice>();
        double x = 0;
        for (int i = 0; i < groups.Length; i++) {
            var blocks = groups[i];
            string id = $"B{i + 1}";
            double halfWidth = blocks.Max(b => b.Width) / 2;
            double gap = i == 1 ? BridgeLength(seed.Id) : 0;
            if (i > 0) x += (gap > 0 ? gap : 8) + halfWidth;
            var floors = MakeFloors(seed, i, id, blocks);
            var transport = Transport(seed, i, floors);
            floors = FitLiftClearances(floors, transport);
            var building = new CampusPresetBuilding(id, new(x, 0), seed.Material, Roof(seed.Id), floors,
                transport, Systems(seed, floors));
            if (gap > 0) {
                var previous = buildings[i - 1];
                var left = previous.Floors.Single(f => f.Level == 2);
                var right = floors.Single(f => f.Level == 2);
                bridges.Add(new(previous.Id, left.Id, new(left.Outline.Max(p => p.X), 0), id, right.Id,
                    new(right.Outline.Min(p => p.X), 0), seed.Id == "BP40" ? 4 : 3));
            }
            double canopyArea = CanopyArea(seed.Id, i);
            if (canopyArea > 0) {
                double depth = seed.Id is "BP18" or "BP40" ? 4 : 3;
                double length = canopyArea / depth;
                var ground = floors.First(f => f.Level == 1);
                double edge = ground.Outline.Min(p => p.Z);
                canopies.Add(new(id, Rect(-length / 2, edge - depth, length / 2, edge)));
            }
            buildings.Add(building);
            foreach (var zone in floors.SelectMany(f => f.Zones).Where(z => z.EquipmentUnits > 0)) {
                string catalogId = zone.Use switch {
                    "workshop" => "prototype_workbench",
                    "research_lab" when seed.Id is "BP25" or "BP40" => "eda_suite",
                    _ => "research_bench"
                };
                devices.Add(new(zone.Id + "-equipment", catalogId, zone.Id, zone.EquipmentUnits));
            }
            x += halfWidth;
        }
        bool lease = seed.Id == "BP09";
        var tenure = lease ? CampusPresetTenure.LeaseFitout : seed.Id is "BP01" or "BP03" or "BP08" or "BP27"
            ? CampusPresetTenure.Conversion : CampusPresetTenure.NewBuild;
        var configuration = new CampusPresetConfiguration(seed.Zh, seed.En, seed.Tags, tenure, seed.Lot,
            buildings.ToArray(), bridges.ToArray(), canopies.ToArray(), devices.ToArray()) {
            LeaseLevel = lease ? 3 : null, LeaseHostStoreys = lease ? 8 : null
        };
        return new(seed.Id, lease ? "SINGLE_FLOOR" : "WHOLE_BUILDING", configuration);
    }

    private static CampusPresetStorey[] MakeFloors(Seed seed, int buildingIndex, string id, Block[] blocks)
    {
        var floors = new List<CampusPresetStorey>();
        double elevation = 0;
        int level = 1;
        foreach (var block in seed.Id == "BP19" ? blocks.Take(1) : blocks.AsEnumerable()) {
            for (int i = 0; i < block.Count; i++) {
                floors.Add(MakeFloor(seed, buildingIndex, id, level, elevation, block));
                elevation += block.Height;
                level++;
            }
        }
        if (seed.Id == "BP19") {
            var basement = blocks[1];
            for (int i = 1; i <= basement.Count; i++)
                floors.Add(MakeFloor(seed, buildingIndex, id, -i, -i * basement.Height, basement));
        }
        return floors.OrderBy(f => f.Level).ToArray();
    }

    internal static CampusPresetStorey[] FitLiftClearances(CampusPresetStorey[] floors, CampusPresetTransport[] transport)
    {
        var installation = CampusPackageERules.Current.Lifts;
        var floorLevels = floors.ToDictionary(f => f.Id, f => f.Level, StringComparer.Ordinal);
        var topClearances = transport.Where(t => t.Stops.Length >= 2 && installation.ContainsKey(t.CatalogId))
            .GroupBy(t => (t.CatalogId, Shaft: t.ShaftId is > 0 ? $"shaft/{t.ShaftId}" : t.Id))
            .Select(g => (Level: g.SelectMany(t => t.Stops).Max(s => floorLevels[s.Floor]),
                Clearance: installation[g.Key.CatalogId].TopClearanceM))
            .GroupBy(l => l.Level).ToDictionary(g => g.Key, g => g.Max(l => l.Clearance));
        var fitted = floors.Select(f => f with { Height = Math.Max(f.Height, topClearances.GetValueOrDefault(f.Level)) }).ToArray();
        return fitted.Select(f => f with {
            Elevation = fitted.Where(other => f.Level > 0 ? other.Level > 0 && other.Level < f.Level :
                other.Level >= f.Level && other.Level < 0).Sum(other => other.Height) * Math.Sign(f.Level)
        }).ToArray();
    }

    private static CampusPresetStorey MakeFloor(Seed seed, int building, string buildingId, int level, double elevation, Block block)
    {
        string id = $"{buildingId}/F{level}";
        var zones = new List<CampusPresetZone>();
        var doors = new List<CampusPresetDoor>();
        var core = id + "/circulation";
        double w = block.Width / 2, d = block.Depth / 2;
        (double Width, double Depth) cut = seed.Id switch {
            "BP15" when building == 0 && level > 1 => (8, 6),
            "BP22" => (10, 6),
            "BP34" when level is 2 or 3 => (10, 8),
            _ => default
        };
        CampusPoint[] outline;
        CampusPoint[][] cutouts;
        var rooms = RoomUses(seed, building, level);
        if (seed.Id == "BP23") {
            outline = Circle(54);
            cutouts = [Circle(33)];
            zones.Add(new(core, "circulation", Circle(40), cutouts, 0));
            for (int i = 0; i < 4; i++) {
                var room = rooms[i % rooms.Count];
                string zone = id + $"/wing{i + 1}";
                zones.Add(new(zone, room.Use, AnnularSector(40, 54, i), [], i < rooms.Count ? room.Units : 0));
                var at = Polar(40, i * 16 + 8);
                doors.Add(new(zone, core, at));
                if (level == 1) doors.Add(new(zone, "outside", Polar(54, i * 16 + 8)));
            }
        } else {
            outline = Rect(-w, -d, w, d);
            cutouts = cut.Width > 0 ? [Rect(-cut.Width / 2, -cut.Depth / 2, cut.Width / 2, cut.Depth / 2)] : [];
            double shaftDepth = seed.Lifts.Any(l => l.Building == building) ? Math.Min(d - 1, 2.5) : 1;
            double coreDepth = seed.Id == "BP34" ? 5.5 : Math.Max(shaftDepth, cut.Depth / 2 + 1);
            if (level == 2 && BridgeLength(seed.Id) > 0 && building < 2) coreDepth = Math.Max(coreDepth, 2);
            zones.Add(new(core, "circulation", Rect(-w, -coreDepth, w, coreDepth), cutouts, 0));
            int north = (rooms.Count + 1) / 2;
            int south = rooms.Count - north;
            for (int i = 0; i < rooms.Count; i++) {
                bool up = i < north;
                int column = up ? i : i - north;
                int count = up ? north : south;
                double start = -w + block.Width * column / count;
                double end = -w + block.Width * (column + 1) / count;
                string zone = id + $"/room{i + 1}";
                var room = rooms[i];
                zones.Add(new(zone, room.Use, up ? Rect(start, -d, end, -coreDepth) : Rect(start, coreDepth, end, d), [], room.Units));
                doors.Add(new(zone, core, new((start + end) / 2, up ? -coreDepth : coreDepth)));
            }
            if (level == 1 && seed.Id != "BP09") {
                doors.Add(new(core, "outside", new(-w, 0)));
                if (seed.Tags.Scale != CampusPresetScale.Garage) doors.Add(new(core, "outside", new(w, 0)));
            }
        }
        return new(id, level, elevation, block.Height, outline, cutouts, zones.ToArray(), doors.ToArray());
    }

    private static List<(string Use, int Units)> RoomUses(Seed seed, int building, int level)
    {
        if (level < 0) return [("parking", 0), ("mechanical", 0)];
        if (seed.Id == "BP09") return [("office", 0), ("reception", 0), ("collaboration", 0)];
        var rooms = new List<(string Use, int Units)> { ("office", 0) };
        if (level == 1 && seed.Tags.Scale != CampusPresetScale.Garage)
            rooms.Add((seed.System > 0 ? "mechanical" : "reception", 0));
        int researchBuilding = seed.Id is "BP10" or "BP25" or "BP27" or "BP40" ? 1 : 0;
        int workshopBuilding = seed.Id switch { "BP10" => 2, "BP15" or "BP25" or "BP27" or "BP35" => 1, _ => 0 };
        if (building == researchBuilding && level <= 2 && seed.Research > 0) {
            bool split = seed.Id is not ("BP10" or "BP27");
            if (level == 1 || split) {
                int units = split ? (level == 1 ? (seed.Research + 1) / 2 : seed.Research / 2) : seed.Research;
                if (units > 0) rooms.Add(((seed.Id is "BP05" or "BP25") && level == 1 ? "machine_room" :
                    seed.Id is "BP12" or "BP24" or "BP33" ? "acoustic_lab" : "research_lab", units));
            }
        }
        if (level == 1 && seed.Workshop > 0) {
            if (seed.Id == "BP40" && building == 2) rooms.Add(("workshop", 2));
            if (building == workshopBuilding) rooms.Add(("workshop", seed.Workshop - (seed.Id == "BP40" ? 2 : 0)));
        }
        if (rooms.Count < 4 && (seed.Id is "BP01" or "BP08" or "BP18" or "BP22" or "BP23" or "BP26" or "BP32"))
            rooms.Add(("collaboration", 0));
        return rooms;
    }

    private static CampusPresetTransport[] Transport(Seed seed, int building, CampusPresetStorey[] floors)
    {
        if (floors.Length == 1) return [];
        var transport = new List<CampusPresetTransport>();
        double width = floors.Min(f => f.Outline.Max(p => p.X));
        double coreStart = floors.Max(f => f.Cutouts.SelectMany(c => c).Select(p => p.X).DefaultIfEmpty(0d).Max());
        if (seed.Id == "BP34") coreStart = 0;
        int stairs = floors.Length >= 4 || seed.Id == "BP04" ? 2 : 1;
        if (seed.Id == "BP23") stairs = 4;
        int ordinal = 0;
        int transportCount = stairs + seed.Lifts.Where(l => l.Building == building).Sum(l => l.Count) + (seed.Id == "BP19" ? 1 : 0);
        for (int i = 0; i < stairs; i++)
            Add(seed.Id is "BP01" or "BP07" ? "stair_straight" : "stair_switchback", floors);
        if (seed.Id == "BP19") Add("vehicle_ramp", floors.Where(f => f.Level <= 1));
        foreach (var lift in seed.Lifts.Where(l => l.Building == building)) {
            for (int i = 0; i < lift.Count; i++)
                Add(lift.Id, floors.Where(f => f.Level >= lift.First && f.Level <= lift.Last &&
                    (!lift.SkyLobbyExpress || f.Level <= 17 || f.Level >= 24)));
        }
        return transport.ToArray();

        void Add(string kind, IEnumerable<CampusPresetStorey> served)
        {
            int index = ordinal++;
            bool left = index % 2 == 0;
            double span = width - coreStart;
            double offset = coreStart + span * (index / 2 + 1) / ((transportCount + 1) / 2 + 1);
            CampusPoint point = seed.Id == "BP23" ? Polar(37, index * 64.0 / transportCount) :
                new(left ? -offset : offset, 0);
            if (seed.Id == "BP34") {
                // The two stairs clear the atrium on its long sides. The six other bays flank its short sides.
                double bay = index < 2 ? 3 : 7 + 3.4 * (index / 2 - 1);
                point = new(left ? -bay : bay, index < 2 ? (left ? -4.8 : 4.8) : 0);
            }

            var stops = served.Select(f => new CampusPresetStop(f.Id, point)).ToArray();
            if (kind == "E1" && !left) Array.Reverse(stops);
            transport.Add(new($"T{ordinal}", kind, stops));
        }
    }

    private static CampusPresetSystem[] Systems(Seed seed, CampusPresetStorey[] floors)
    {
        if (seed.Id == "BP09") return [];
        var ground = floors.First(f => f.Level == 1);
        var ids = floors.Select(f => f.Id).ToArray();
        string host = ground.Zones.FirstOrDefault(z => z.Use == "mechanical")?.Id ?? ground.Zones[0].Id;
        var result = new List<CampusPresetSystem> {
            new("power", "distribution_panel", host, ids),
            new("water", "water_service", host, ids),
            new("lighting", "basic_lighting", host, ids),
            new("air", seed.System == 0 ? "natural_ventilation" : seed.System == 1 ? "mechanical_exhaust" : "zoned_fresh_air", host, ids),
            new("fire", seed.System >= 2 ? "central_fire_panel" : "basic_fire_alarm", host, ids)
        };
        if (seed.System >= 2) result.Add(new("network", "network_distribution", host, ids));
        if (seed.System >= 3 || seed.Id is "BP05" or "BP25") result.Add(new("backup", "backup_power", host, ids));
        foreach (var floor in floors.Where(f => f.Zones.Any(z => z.Use is "machine_room" or "acoustic_lab"))) {
            string zone = floor.Zones.First(z => z.Use is "machine_room" or "acoustic_lab").Id;
            result.Add(new($"zone-air-{floor.Level}", "dedicated_room_air", zone, [floor.Id]));
        }
        if (seed.Id == "BP35") result.Add(new("solar", "rooftop_photovoltaic", host, [ids[^1]], ReserveOnly: true));
        return result.ToArray();
    }

    private static double BridgeLength(string id) => id switch {
        "BP15" => 18, "BP25" => 20, "BP33" => 16, "BP38" => 24, "BP40" => 20, _ => 0
    };

    private static double CanopyArea(string id, int building) => (id, building) switch {
        ("BP18", 0) => 144, ("BP18", 1) => 120, ("BP18", 2) => 96,
        ("BP26", 0) => 60, ("BP31", 0) => 108, ("BP33", 0) => 72, ("BP35", 1) => 160,
        ("BP36", 0) => 72, ("BP38", 0) => 96, ("BP40", 0) => 100, ("BP40", 1) => 80, _ => 0
    };

    private static string Roof(string id) => id switch {
        "BP01" => "saltbox", "BP16" => "barn", "BP28" => "green", "BP37" => "demountable", _ => "standard"
    };

    private static CampusPoint[] Rect(double x0, double z0, double x1, double z1) =>
        [new(x0, z0), new(x1, z0), new(x1, z1), new(x0, z1)];
    private static CampusPoint Polar(double radius, double index) =>
        new(radius * Math.Cos((index % 64) * Math.Tau / 64), radius * Math.Sin((index % 64) * Math.Tau / 64));
    private static CampusPoint[] Circle(double radius) => Enumerable.Range(0, 64).Select(i => Polar(radius, i)).ToArray();
    private static CampusPoint[] AnnularSector(double inner, double outer, int quarter)
    {
        var indices = Enumerable.Range(quarter * 16, 17).ToArray();
        return [..indices.Select(i => Polar(outer, i)), ..indices.Reverse().Select(i => Polar(inner, i))];
    }
}
