using Godot;
using System.Collections.Generic;

/// <summary>可随镜头剖开的方块工作室。角色由 RoomManager 独立放置。</summary>
public partial class StudioRoom : Node3D
{
    public HouseTier Tier { get; private set; }
    public HouseInfo Info { get; private set; }
    public List<Vector3> WorkstationPositions { get; private set; } = new();
    public List<float> WorkstationRotationY { get; private set; } = new();

    private const float WallThickness = 0.15f;
    private const float SillTop = 0.28f;
    private static readonly Color Ink = new("243b48"), Iron = new("435d65"), Pine = new("31675e");
    private static readonly Color Sage = new("87ada2"), Mint = new("b7e1d0"), Glass = new("9dc9cb");
    private static readonly Color Paper = new("f1e5cb"), Plaster = new("ddd4ba"), Ochre = new("ebb457");
    private static readonly Color Cedar = new("aa7752"), Oak = new("d8a573"), Rust = new("bd7155");
    private static readonly Color[] FloorBoards = { new("b49373"), new("bd9d7a"), new("b99876") };

    // 一种不透明材质，一个单位立方体。固定装饰、每排工位、各面上墙分别提交。
    private readonly List<(Transform3D Pose, Color Tint)> _boxes = new();
    private readonly List<(MultiMeshInstance3D Mesh, Vector3 Outward, float Limit)> _walls = new();
    private BoxMesh _cube;
    private SurfaceTool _contacts;
    private Transform3D _frame = Transform3D.Identity;
    private enum Wall { Back, Left, Right, Front }

    public void Setup(HouseTier tier)
    {
        Tier = tier;
        Info = HouseData.Data[tier];
        float w = Info.Size.X, d = Info.Size.Z;
        _cube = new BoxMesh
        {
            Material = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true,
                VertexColorIsSrgb = true,
                Roughness = 0.9f,
                MetallicSpecular = 0.16f
            }
        };

        _contacts = new SurfaceTool();
        _contacts.Begin(Mesh.PrimitiveType.Triangles);
        BuildBase(w, d);
        if (tier == HouseTier.Garage) FurnishGarage();
        else FurnishOffice(w, d);
        FlushBoxes("Interior");
        PlaceWorkstations(w, d, w / 2, d / 2);
        FlushBoxes("Desks");
        FinishContactShadows();

        BuildWall(Wall.Back, w, new(0, 0, -d / 2), 0);
        BuildWall(Wall.Left, d, new(-w / 2, 0, 0), Mathf.Pi / 2);
        BuildWall(Wall.Right, d, new(w / 2, 0, 0), -Mathf.Pi / 2);
        BuildWall(Wall.Front, w, new(0, 0, d / 2), Mathf.Pi);
        UpdateCutaway();
    }

    public override void _Process(double delta) => UpdateCutaway();

    private void UpdateCutaway()
    {
        var camera = GetViewport()?.GetCamera3D();
        if (camera == null) return;
        var eye = ToLocal(camera.GetCameraTransform().Origin);
        foreach (var (mesh, outward, limit) in _walls)
        {
            // 越过墙面才切墙；滞回避免沿墙平移时来回闪动。
            bool show = outward.Dot(eye) < limit + (mesh.Visible ? 0.10f : -0.10f);
            if (mesh.Visible != show) mesh.Visible = show;
        }
    }

    private void BuildBase(float w, float d)
    {
        Contact(0.12f, -0.325f, -0.07f, w + 0.28f, d + 0.28f, 0.38f);
        Box(0, -0.20f, 0, w + 0.30f, 0.24f, d + 0.30f, Ink);
        Box(0, -0.068f, 0, w + 0.34f, 0.045f, d + 0.34f, Cedar);
        Box(0, 0.015f, 0, w + 0.24f, 0.12f, d + 0.24f, Iron);
        int boards = Mathf.CeilToInt(d / (Tier == HouseTier.Garage ? 0.48f : 0.8f));
        float depth = d / boards;
        for (int i = 0; i < boards; i++)
        {
            float z = -d / 2 + (i + 0.5f) * depth;
            float joint = w * (i % 3 + 1) / 4;
            Box((joint - w) / 2, 0.078f, z, joint - 0.012f, 0.024f, depth - 0.012f, FloorBoards[i % 3]);
            Box(joint / 2, 0.078f, z, w - joint - 0.012f, 0.024f, depth - 0.012f, FloorBoards[(i + 1) % 3]);
        }
        // 矮挡沿在任意方位都标出外轮廓；右边留出真正的入口。
        foreach (int sign in new[] { -1, 1 })
            Box(0, 0.175f, sign * d / 2, w + WallThickness, 0.21f, WallThickness, Pine);
        Box(-w / 2, 0.175f, 0, WallThickness, 0.21f, d - WallThickness, Pine);
        float wing = (d - 1.30f - WallThickness) / 2;
        foreach (int sign in new[] { -1, 1 })
            Box(w / 2, 0.175f, sign * (0.65f + wing / 2), WallThickness, 0.21f, wing, Pine);
        Box(w / 2, 0.085f, 0, 0.22f, 0.025f, 1.3f, Ochre);
    }

    // 墙局部 +Z 始终朝内，所有窗格、看板和门轨跟随所属墙一起剖开。
    private void BuildWall(Wall side, float length, Vector3 center, float yaw)
    {
        _frame = new Transform3D(new Basis(Vector3.Up, yaw), center);
        bool garage = Tier == HouseTier.Garage;
        if (garage && side == Wall.Back)
        {
            WallPanel(0, length, 2.12f);
            Window(-2.02f, 1.42f, 2.15f, 0.79f, 3);
            PixelPoster(-0.09f, 1.52f);
            Shutter(1.95f);
        }
        else if (garage && (side == Wall.Left || side == Wall.Right))
        {
            float sign = side == Wall.Left ? 1 : -1;
            float run = side == Wall.Left ? 3.05f : 1.48f;
            float x = sign * (length - run) / 2;
            WallPanel(x, run - WallThickness, 1.64f);
            if (side == Wall.Left) Board(x, 1.09f, 1.65f);
            else Window(x, 1.02f, 0.91f, 0.68f, 2);
        }
        else if (!garage && side == Wall.Right)
        {
            float wing = (length - 1.3f) / 2;
            foreach (int sign in new[] { -1, 1 })
            {
                float x = sign * (0.65f + wing / 2);
                WallPanel(x, wing - 0.08f, 1.80f);
                Window(x, 1.15f, Mathf.Min(wing - 0.3f, 3), 0.66f, 3);
            }
        }
        else if (!garage)
        {
            WallPanel(0, length - (side == Wall.Left ? WallThickness : 0), 1.95f);
            int bays = Mathf.Max(1, Mathf.RoundToInt(length / 3.5f));
            for (int i = 0; i < bays; i++)
            {
                float x = (i + 0.5f) * length / bays - length / 2;
                if (side == Wall.Left && i == bays / 2) Board(x, 1.22f, 1.85f);
                else Window(x, 1.28f, length / bays * 0.74f, 0.82f, 3);
            }
        }
        if (_boxes.Count != 0)
        {
            var outward = -_frame.Basis.Z;
            _walls.Add((FlushBoxes(side.ToString()), outward, outward.Dot(center)));
        }
        _frame = Transform3D.Identity;
    }

    private void WallPanel(float x, float width, float top)
    {
        Box(x, (SillTop + top) / 2, 0, width, top - SillTop, WallThickness, Plaster);
        Box(x, top + 0.035f, 0, width, 0.07f, 0.18f, Oak);
        Box(x, 0.44f, 0.083f, width, 0.32f, 0.028f, Sage);
        Box(x, 0.62f, 0.091f, width, 0.045f, 0.045f, Pine);
    }

    private void Window(float x, float y, float width, float height, int panes)
    {
        Box(x, y, 0.093f, width, height, 0.06f, Iron);
        float pane = (width - 0.08f) / panes;
        for (int i = 0; i < panes; i++)
            Box(x - width / 2 + 0.04f + (i + 0.5f) * pane, y, 0.13f, pane - 0.04f, height - 0.10f, 0.02f, i % 2 == 0 ? Glass : Mint);
        Box(x, y + height * 0.10f, 0.15f, width - 0.05f, 0.035f, 0.02f, Iron);
        Box(x, y - height / 2 - 0.025f, 0.14f, width + 0.12f, 0.07f, 0.20f, Oak);
    }

    private void Board(float x, float y, float width)
    {
        Box(x, y, 0.10f, width, 0.68f, 0.075f, Cedar);
        Box(x, y, 0.145f, width - 0.08f, 0.59f, 0.024f, Pine);
        for (int i = 0; i < 3; i++)
        {
            float col = x + (i - 1) * width * 0.29f;
            Box(col, y + 0.18f, 0.168f, width * 0.19f, 0.043f, 0.012f, Sage);
            Box(col, y + 0.038f, 0.17f, width * 0.16f, 0.14f, 0.017f, i == 1 ? Ochre : Paper);
            if (i != 2) Box(col, y - 0.14f, 0.17f, width * 0.16f, 0.12f, 0.017f, i == 0 ? Mint : Rust);
        }
    }

    private void PixelPoster(float x, float y)
    {
        Box(x, y, 0.097f, 1.22f, 0.93f, 0.065f, Cedar);
        Box(x, y, 0.142f, 1.13f, 0.84f, 0.035f, Ink);
        // 工作室的像素小怪，从天线、眼孔到两只脚都按同一像素网格画。
        string[] rows = { ".#...#.", "..###..", ".#####.", "##.#.##", "#######", ".#...#.", "##...##" };
        for (int row = 0; row < rows.Length; row++)
            for (int col = 0; col < rows[row].Length; col++)
                if (rows[row][col] == '#')
                    Box(x + (col - 3) * 0.095f, y + (3 - row) * 0.095f, 0.17f,
                        0.096f, 0.096f, 0.016f, row == 0 ? Ochre : Mint);
    }

    private void Shutter(float x)
    {
        // 卷帘上罩、边轨、分节门板和三格采光窗。
        Box(x, 1.12f, 0.105f, 2.56f, 1.67f, 0.08f, Iron);
        for (int i = 0; i < 6; i++)
            Box(x, 0.46f + i * 0.253f, 0.16f, 2.36f, 0.235f, 0.055f, i % 2 == 0 ? Sage : new Color("99b7a8"));
        for (int i = -1; i <= 1; i++)
        {
            Box(x + i * 0.74f, 1.72f, 0.195f, 0.62f, 0.145f, 0.028f, Ink);
            Box(x + i * 0.74f, 1.72f, 0.215f, 0.53f, 0.09f, 0.018f, Mint);
        }
        Box(x, 1.99f, 0.15f, 2.70f, 0.20f, 0.27f, Pine);
        Box(x, 1.91f, 0.295f, 2.42f, 0.035f, 0.03f, Ochre);
        Box(x, 0.56f, 0.21f, 0.35f, 0.07f, 0.05f, Iron);
    }

    private void FurnishGarage()
    {
        // 地垫围住两把椅子，暖木地面从床脚一直留到右侧入口。
        Box(0, 0.101f, -1.60f, 3.88f, 0.018f, 1.65f, Iron);
        Box(0, 0.115f, -1.60f, 3.79f, 0.016f, 1.56f, Pine);
        Box(0, 0.128f, -0.89f, 3.54f, 0.012f, 0.041f, Sage);
        // 创业时睡的折叠床，叠毯、帆布绑带与床头的零件箱。
        float x = -2.63f, z = 0.24f;
        Contact(x + 0.06f, 0.094f, z - 0.05f, 1.13f, 1.86f, 0.19f);
        Contact(x + 0.04f, 0.094f, -1.47f, 0.67f, 0.58f, 0.14f);
        Box(x, 0.19f, z, 1.05f, 0.20f, 1.87f, Iron);
        Box(x, 0.36f, z, 1.17f, 0.16f, 1.94f, Oak);
        Box(x, 0.49f, z, 1.11f, 0.15f, 1.87f, Paper);
        Box(x, 0.58f, z + 0.24f, 1.12f, 0.10f, 1.25f, Pine);
        Box(x, 0.65f, z + 0.63f, 1.15f, 0.08f, 0.47f, Sage);
        foreach (int sign in new[] { -1, 1 })
            Box(x + sign * 0.32f, 0.696f, z + 0.63f, 0.06f, 0.014f, 0.47f, Paper);
        Box(x, 0.62f, z - 0.61f, 0.80f, 0.12f, 0.35f, new Color("eddabb"));
        Box(x, 0.33f, -1.44f, 0.69f, 0.48f, 0.60f, Cedar);
        Box(x, 0.59f, -1.44f, 0.74f, 0.055f, 0.65f, Oak);
        Box(x, 0.63f, -1.44f, 0.45f, 0.06f, 0.34f, Rust);
        Box(x - 0.03f, 0.70f, -1.43f, 0.34f, 0.065f, 0.29f, Paper);

        Arcade(2.67f, -0.92f);
        Plant(2.89f, 1.65f);
        // 一张可搬动的矮桌：两只原型手柄与一张展开的关卡图。
        Contact(0.07f, 0.094f, 0.91f, 1.25f, 0.58f, 0.16f);
        Box(0.02f, 0.22f, 0.95f, 1.20f, 0.26f, 0.54f, Cedar);
        Box(0.02f, 0.405f, 0.95f, 1.50f, 0.11f, 0.78f, Oak);
        Box(-0.26f, 0.47f, 0.93f, 0.55f, 0.018f, 0.47f, Paper);
        Box(-0.29f, 0.484f, 0.91f, 0.33f, 0.012f, 0.15f, Sage);
        for (int i = 0; i < 2; i++)
        {
            Box(0.24f + i * 0.27f, 0.50f, 0.93f + i * 0.12f, 0.23f, 0.07f, 0.15f, Ink);
            Box(0.30f + i * 0.27f, 0.54f, 0.93f + i * 0.12f, 0.035f, 0.02f, 0.04f, Ochre);
        }
    }

    private void Arcade(float x, float z)
    {
        _frame = new Transform3D(new Basis(Vector3.Up, -0.29f), new Vector3(x, 0, z));
        Contact(0.06f, 0.094f, -0.04f, 0.77f, 0.72f, 0.19f);
        Box(0, 0.42f, 0, 0.73f, 0.66f, 0.62f, Ink);
        Box(0, 0.45f, 0.316f, 0.54f, 0.41f, 0.025f, Pine);
        Box(0, 0.45f, 0.34f, 0.16f, 0.065f, 0.02f, Ochre);
        Box(0, 0.81f, 0.075f, 0.79f, 0.13f, 0.79f, Cedar);
        Box(0, 1.17f, -0.06f, 0.74f, 0.62f, 0.50f, Ink);
        Box(0, 1.19f, 0.20f, 0.57f, 0.40f, 0.028f, Pine);
        // 小屏上的横向卷轴：台阶、玩家与金币。
        Box(-0.14f, 1.09f, 0.22f, 0.24f, 0.06f, 0.02f, Sage);
        Box(0.13f, 1.15f, 0.22f, 0.20f, 0.06f, 0.02f, Sage);
        Box(-0.14f, 1.16f, 0.224f, 0.07f, 0.08f, 0.025f, Paper);
        Box(0.16f, 1.29f, 0.224f, 0.055f, 0.055f, 0.025f, Ochre);
        foreach (int sign in new[] { -1, 1 }) Box(sign * 0.385f, 1.18f, -0.045f, 0.065f, 0.71f, 0.59f, Rust);
        Box(0, 1.56f, -0.03f, 0.85f, 0.18f, 0.65f, Pine);
        Box(0, 1.56f, 0.305f, 0.66f, 0.095f, 0.027f, Ochre);
        Box(-0.21f, 0.91f, 0.34f, 0.035f, 0.09f, 0.035f, Iron);
        Box(-0.21f, 0.97f, 0.34f, 0.09f, 0.08f, 0.09f, Rust);
        Box(0.20f, 0.89f, 0.34f, 0.085f, 0.032f, 0.085f, Ochre);
        _frame = Transform3D.Identity;
    }

    private void Plant(float x, float z)
    {
        Contact(x + 0.04f, 0.094f, z - 0.04f, 0.38f, 0.38f, 0.14f);
        Box(x, 0.26f, z, 0.40f, 0.34f, 0.40f, Rust);
        Box(x, 0.44f, z, 0.46f, 0.085f, 0.46f, Oak);
        Box(x, 0.66f, z, 0.15f, 0.43f, 0.14f, Pine);
        Box(x - 0.12f, 0.70f, z + 0.04f, 0.28f, 0.19f, 0.21f, Pine);
        Box(x + 0.12f, 0.81f, z - 0.05f, 0.21f, 0.23f, 0.18f, Sage);
        Box(x - 0.06f, 0.91f, z - 0.04f, 0.15f, 0.23f, 0.17f, new Color("71a681"));
    }

    private void FurnishOffice(float w, float d)
    {
        float z = d / 2 - 0.62f;
        Plant(w / 2 - 0.58f, z);
        float x = -w / 2 + 1.10f;
        Contact(x + 0.05f, 0.094f, z - 0.05f, 1.45f, 0.48f, 0.13f);
        Box(x, 0.41f, z, 1.47f, 0.64f, 0.49f, Iron);
        Box(x, 0.76f, z, 1.56f, 0.085f, 0.56f, Oak);
        for (int i = 0; i < 4; i++)
            Box(x - 0.48f + i * 0.16f, 0.94f, z, 0.12f, 0.27f + i % 2 * 0.06f, 0.24f, i % 2 == 0 ? Pine : Rust);
        if (Info.Capacity < 12) return;

        // 大办公室前方留有共创区，与最后一排椅子隔开。
        z -= 1.0f;
        Box(0, 0.104f, z, 4.05f, 0.022f, 2.22f, Pine);
        foreach (int sign in new[] { -1, 1 })
        {
            Box(sign * 0.90f, 0.41f, z, 0.19f, 0.60f, 0.70f, Iron);
            Box(0, 0.30f, z + sign * 0.78f, 2.24f, 0.37f, 0.32f, Cedar);
            Box(0, 0.51f, z + sign * 0.78f, 2.32f, 0.07f, 0.39f, Sage);
        }
        Box(0, 0.75f, z, 2.66f, 0.11f, 0.98f, Oak);
        Box(-0.46f, 0.82f, z, 0.74f, 0.03f, 0.53f, Paper);
        Box(0.55f, 0.86f, z, 0.46f, 0.11f, 0.35f, Rust);
    }

    private void PlaceWorkstations(float w, float d, float hw, float hd)
    {
        WorkstationPositions.Clear();
        WorkstationRotationY.Clear();
        int cap = Info.Capacity;
        float margin = WallThickness / 2 + 0.25f;

        if (cap <= 2)
        {
            // 小车库：背墙一排 2 个工位
            float deskW = Mathf.Min(1.3f, (w - 1.5f) / 2f);
            float deskD = 0.65f;
            float deskH = 0.72f;
            for (int i = 0; i < cap; i++)
            {
                float dx = -hw * 0.3f + i * hw * 0.6f;
                float dz = -hd + deskD / 2 + 0.12f;
                float chZ = dz + deskD / 2 + 0.2f;  // 椅子中心 Z
                PlaceSingleDesk(dx, deskH, dz, deskW, deskD, i);
                WorkstationPositions.Add(new Vector3(dx, 0, chZ));
                WorkstationRotationY.Add(180f);
            }
        }
        else if (cap <= 5)
        {
            // 小办公室：背墙 3 个 + 右墙 2 个
            int backCount = Mathf.Min(cap, 3);
            int sideCount = cap - backCount;
            float deskW = Mathf.Min(1.2f, (w - 1f) / backCount);
            float deskD = 0.65f;
            float deskH = 0.72f;
            float spacing = (w - deskW * backCount) / (backCount + 1);

            // 背墙（Z-）
            for (int i = 0; i < backCount; i++)
            {
                float dx = -hw + spacing + deskW / 2 + i * (deskW + spacing);
                float dz = -hd + deskD / 2 + 0.12f;
                float chZ = dz + deskD / 2 + 0.2f;  // 椅子中心 Z
                PlaceSingleDesk(dx, deskH, dz, deskW, deskD, i);
                WorkstationPositions.Add(new Vector3(dx, 0, chZ));
                WorkstationRotationY.Add(180f);
            }

            // 右墙（X+）, 每位置 Z 从前到后
            float sdW = 0.85f, sdD = 0.55f, sdH = 0.72f;
            float sSpacing = (d - sdD * sideCount) / (sideCount + 1);
            for (int i = 0; i < sideCount; i++)
            {
                float dz = -hd + sSpacing + sdD / 2 + i * (sdD + sSpacing);
                float dx = hw - sdW / 2 - margin;
                float chX = dx - sdW / 2 - 0.2f;  // 椅子中心 X
                PlaceSingleDesk(dx, sdH, dz, sdD, sdW, backCount + i, side: true);
                WorkstationPositions.Add(new Vector3(chX, 0, dz));
                WorkstationRotationY.Add(90f); // 面朝 +X（桌子在右）
            }
        }
        else
        {
            // 中大型：背墙一排 + 前排一排（留出过道）
            int rows = Mathf.Min(2 + cap / 12, 4);
            int perRow = Mathf.CeilToInt((float)cap / rows);
            float deskW = Mathf.Min(1.15f, (w - 1.2f) / perRow);
            float deskD = 0.6f;
            float deskH = 0.72f;
            float rowSpacing = Mathf.Min(2.0f, (d - 1.2f) / rows);
            float rowStartZ = -hd + deskD / 2 + 0.15f;
            int placed = 0;

            for (int r = 0; r < rows && placed < cap; r++)
            {
                int inRow = Mathf.Min(perRow, cap - placed);
                float spacing = (w - deskW * inRow) / (inRow + 1);
                float rowDz = rowStartZ + r * rowSpacing;
                for (int i = 0; i < inRow; i++)
                {
                    float dx = -hw + spacing + deskW / 2 + i * (deskW + spacing);
                    float chZ = rowDz + deskD / 2 + 0.2f;  // 椅子中心 Z
                    PlaceSingleDesk(dx, deskH, rowDz, deskW, deskD, placed);
                    WorkstationPositions.Add(new Vector3(dx, 0, chZ));
                    WorkstationRotationY.Add(180f);
                    placed++;
                }
                FlushBoxes($"DeskRow{r + 1}");
            }
        }
    }


    private void PlaceSingleDesk(float dx, float dH, float dz, float width, float depth, int idx, bool side = false)
    {
        // 将同一份桌椅模型转向，侧排的屏幕也朝向角色。
        _frame = new Transform3D(new Basis(Vector3.Up, side ? -Mathf.Pi / 2 : 0), new Vector3(dx, 0, dz));
        float receiver = Tier == HouseTier.Garage ? 0.125f : 0.094f;
        Contact(0.04f, receiver, 0, width - 0.10f, depth - 0.15f, 0.11f);
        Contact(0.04f, receiver, depth / 2 + 0.2f, 0.39f, 0.34f, 0.11f);
        Box(0, dH, 0, width, 0.075f, depth, idx % 3 == 1 ? new Color("cd986c") : Oak);
        foreach (int sign in new[] { -1, 1 })
            Box(sign * (width / 2 - 0.09f), 0.39f, 0, 0.075f, 0.59f, depth - 0.16f, Iron);
        float monitor = -depth / 2 + 0.11f;
        float screen = Mathf.Min(width * 0.78f, 0.78f);
        Box(0, dH + 0.13f, monitor, 0.085f, 0.21f, 0.065f, Iron);
        float screenY = dH + 0.28f;
        Box(0, screenY, monitor, screen, 0.42f, 0.068f, Ink);
        Box(0, screenY, monitor + 0.042f, screen - 0.07f, 0.34f, 0.022f, idx % 2 == 0 ? Pine : Iron);
        float glass = monitor + 0.061f;
        if (idx % 2 == 0)
        {
            for (int i = 0; i < 3; i++)
                Box(-screen * 0.11f, screenY + 0.09f - i * 0.08f, glass, screen * (i == 1 ? 0.25f : 0.47f), 0.032f, 0.012f, i == 1 ? Ochre : Mint);
        }
        else
        {
            Box(-screen * 0.17f, screenY - 0.07f, glass, screen * 0.37f, 0.045f, 0.012f, Sage);
            Box(screen * 0.17f, screenY, glass, screen * 0.28f, 0.045f, 0.012f, Mint);
            Box(-screen * 0.21f, screenY, glass, 0.055f, 0.075f, 0.012f, Ochre);
        }
        float keyboard = depth / 2 - 0.18f;
        Box(0, dH + 0.051f, keyboard, width * 0.49f, 0.026f, 0.17f, Iron);
        if (Info.Capacity <= 5)
        {
            Box(-0.02f, dH + 0.067f, keyboard, width * 0.34f, 0.012f, 0.032f, Sage);
            Box(width * 0.35f, dH + 0.096f, 0.016f, 0.09f, 0.115f, 0.09f, idx % 2 == 0 ? Ochre : Paper);
        }
        float chair = depth / 2 + 0.2f;
        Box(0, 0.22f, chair, 0.09f, 0.32f, 0.09f, Iron);
        Box(0, 0.38f, chair, 0.52f, 0.07f, 0.45f, Pine);
        Box(0, 0.52f, chair + 0.2f, 0.43f, 0.27f, 0.06f, Pine);
        _frame = Transform3D.Identity;
    }

    // 静态接触阴影烘成一张顶点透明度渐变的网格，包含底座与家具。
    private void Contact(float x, float y, float z, float width, float depth, float feather)
    {
        var tint = new Color("182b32");
        const float opacity = 0.28f;
        void Vertex(Vector2 point, float alpha)
        {
            _contacts.SetColor(new Color(tint, alpha));
            _contacts.AddVertex(_frame * new Vector3(x + point.X, y, z + point.Y));
        }
        Vector2 half = new(width / 2, depth / 2);
        Vector2[] corners = { -half, new(half.X, -half.Y), half, new(-half.X, half.Y) };
        Vector2[] normals = { Vector2.Up, Vector2.Right, Vector2.Down, Vector2.Left };
        Vertex(corners[0], opacity); Vertex(corners[1], opacity); Vertex(corners[2], opacity);
        Vertex(corners[0], opacity); Vertex(corners[2], opacity); Vertex(corners[3], opacity);
        for (int i = 0; i < 4; i++)
        {
            int next = (i + 1) % 4;
            var a = corners[i];
            var b = corners[next];
            var offset = normals[i] * feather;
            Vertex(a, opacity); Vertex(b, opacity); Vertex(b + offset, 0);
            Vertex(a, opacity); Vertex(b + offset, 0); Vertex(a + offset, 0);
            // 两段圆角柔化底座的投影，不把阴影拉成四个尖角。
            var diagonal = (normals[i] + normals[next]).Normalized() * feather;
            Vertex(b, opacity); Vertex(b + offset, 0); Vertex(b + diagonal, 0);
            Vertex(b, opacity); Vertex(b + diagonal, 0); Vertex(b + normals[next] * feather, 0);
        }
    }

    private void FinishContactShadows()
    {
        _contacts.SetMaterial(new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            VertexColorIsSrgb = true,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha
        });
        AddChild(new MeshInstance3D
        {
            Name = "ContactShadows",
            Mesh = _contacts.Commit(),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        });
        _contacts.Dispose();
        _contacts = null;
    }

    private void Box(float x, float y, float z, float width, float height, float depth, Color tint)
    {
        var pose = new Transform3D(Basis.FromScale(new Vector3(width, height, depth)), new Vector3(x, y, z));
        _boxes.Add((_frame * pose, tint));
    }

    private MultiMeshInstance3D FlushBoxes(string name)
    {
        if (_boxes.Count == 0) return null;
        var batch = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            Mesh = _cube,
            InstanceCount = _boxes.Count
        };
        for (int i = 0; i < _boxes.Count; i++)
        {
            batch.SetInstanceTransform(i, _boxes[i].Pose);
            batch.SetInstanceColor(i, _boxes[i].Tint);
        }
        var instance = new MultiMeshInstance3D
        {
            Name = name,
            Multimesh = batch,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
        };
        AddChild(instance);
        _boxes.Clear();
        return instance;
    }
}
