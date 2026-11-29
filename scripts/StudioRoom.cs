using Godot;
using System.Collections.Generic;

/// <summary>可随镜头剖开的方块工作室。角色由 RoomManager 独立放置。</summary>
public partial class StudioRoom : Node3D
{
    public HouseTier Tier { get; private set; }
    public HouseInfo Info { get; private set; }
    public List<Vector3> WorkstationPositions { get; private set; } = new();
    public List<float> WorkstationRotationY { get; private set; } = new();

    public bool BuildingMode
    {
        get => _buildingMode;
        set
        {
            if (_buildingMode == value) return;
            _buildingMode = value;
            UpdateCutaway();
        }
    }

    private const float FloorTop = 0.09f;
    private const float EdgeClearance = 0.5f;
    private const float DeskDepth = 0.60f;
    private const float ChairOffset = DeskDepth / 2 + 0.20f;
    private const float RowPitch = 1.50f; // 包含桌子、椅背及椅后间距
    private const float WallThickness = 0.15f;
    private const float CutawayOpacity = 0.24f;
    private const float SillTop = 0.28f;
    private static readonly Color Ink = new("243b48"), Iron = new("435d65"), Pine = new("31675e");
    private static readonly Color Sage = new("87ada2"), Mint = new("b7e1d0"), Glass = new("9dc9cb");
    private static readonly Color Plaster = new("ddd4ba"), Ochre = new("ebb457");
    private static readonly Color Cedar = new("aa7752"), Oak = new("d8a573");
    private static readonly Color[] FloorBoards = { new("b49373"), new("bd9d7a"), new("b99876") };

    // 一种不透明材质，一个单位立方体。建筑、员工桌椅和各面高墙分别提交。
    private readonly List<(Transform3D Pose, Color Tint)> _boxes = new();
    private readonly List<(MultiMeshInstance3D Mesh, Vector3 Outward, float Limit)> _walls = new();
    private bool _buildingMode;
    private Node3D _shell, _staffDesks;
    private BoxMesh _cube;
    private StandardMaterial3D _cutawayMaterial;
    private SurfaceTool _contacts;
    private Transform3D _frame = Transform3D.Identity;
    private enum Wall { Back, Left, Right, Front }

    /// <summary>前方可建造区的宽、深（每格一米），只由房屋等级决定。</summary>
    public static Vector2I BuildGridSize(HouseTier tier)
    {
        var size = HouseData.Data[tier].Size;
        return new(Mathf.FloorToInt(size.X - 2 * EdgeClearance),
            Mathf.FloorToInt((size.Z - 2 * EdgeClearance) / 2));
    }

    /// <summary>房屋局部坐标。原点格在左前角，X 向右，Y 向后（负 Z）。</summary>
    public static Vector3 BuildCellCenter(HouseTier tier, Vector2I cell)
    {
        float front = HouseData.Data[tier].Size.Z / 2 - EdgeClearance;
        return new(cell.X + 0.5f - BuildGridSize(tier).X / 2f, FloorTop, front - cell.Y - 0.5f);
    }

    public void Setup(HouseTier tier, int employeeCount = 0)
    {
        if (_shell != null && Tier == tier)
        {
            UpdateStaffDesks(employeeCount);
            return;
        }
        if (_shell != null)
        {
            RemoveChild(_shell);
            _shell.QueueFree();
            _walls.Clear();
        }
        _shell = new Node3D { Name = "Shell" };
        AddChild(_shell);
        _staffDesks = new Node3D { Name = "StaffDesks" };
        _shell.AddChild(_staffDesks);
        WorkstationPositions.Clear();
        WorkstationRotationY.Clear();
        Tier = tier;
        Info = HouseData.Data[tier];
        float w = Info.Size.X, d = Info.Size.Z;
        _cube ??= new BoxMesh
        {
            Material = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true,
                VertexColorIsSrgb = true,
                Roughness = 0.9f,
                MetallicSpecular = 0.16f
            }
        };

        if (_cutawayMaterial == null)
        {
            _cutawayMaterial = (StandardMaterial3D)_cube.Material.Duplicate();
            _cutawayMaterial.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
            _cutawayMaterial.AlbedoColor = new Color(Colors.White, CutawayOpacity);
        }

        BeginContacts();
        BuildBase(w, d);
        FlushBoxes("Foundation", _shell);
        FinishContactShadows(_shell);

        BuildWall(Wall.Back, w, new(0, 0, -d / 2), 0);
        BuildWall(Wall.Left, d, new(-w / 2, 0, 0), Mathf.Pi / 2);
        BuildWall(Wall.Right, d, new(w / 2, 0, 0), -Mathf.Pi / 2);
        BuildWall(Wall.Front, w, new(0, 0, d / 2), Mathf.Pi);
        UpdateStaffDesks(employeeCount);
        UpdateCutaway();
    }

    public override void _Process(double delta) => UpdateCutaway();

    private void UpdateCutaway()
    {
        var camera = !BuildingMode && IsInsideTree() ? GetViewport()?.GetCamera3D() : null;
        var eye = camera == null ? Vector3.Zero : ToLocal(camera.GetCameraTransform().Origin);
        foreach (var (mesh, outward, limit) in _walls)
        {
            // 越过墙面才切墙；滞回避免沿墙平移时来回闪动。
            bool faded = mesh.MaterialOverride != null;
            bool shouldFade = BuildingMode || (camera != null && outward.Dot(eye) >= limit + (faded ? -0.10f : 0.10f));
            if (faded != shouldFade) mesh.MaterialOverride = shouldFade ? _cutawayMaterial : null;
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
            Box((joint - w) / 2, FloorTop - 0.012f, z, joint - 0.012f, 0.024f, depth - 0.012f, FloorBoards[i % 3]);
            Box(joint / 2, FloorTop - 0.012f, z, w - joint - 0.012f, 0.024f, depth - 0.012f, FloorBoards[(i + 1) % 3]);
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

    // 墙局部 +Z 始终朝内，所有窗格和门轨跟随所属墙一起剖开。
    private void BuildWall(Wall side, float length, Vector3 center, float yaw)
    {
        _frame = new Transform3D(new Basis(Vector3.Up, yaw), center);
        bool garage = Tier == HouseTier.Garage;
        if (garage && side == Wall.Back)
        {
            WallPanel(0, length, 2.12f);
            Window(-2.02f, 1.42f, 2.15f, 0.79f, 3);
            Shutter(1.95f);
        }
        else if (garage && (side == Wall.Left || side == Wall.Right))
        {
            float sign = side == Wall.Left ? 1 : -1;
            float run = side == Wall.Left ? 3.05f : 1.48f;
            float x = sign * (length - run) / 2;
            WallPanel(x, run - WallThickness, 1.64f);
            if (side == Wall.Right) Window(x, 1.02f, 0.91f, 0.68f, 2);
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
                Window(x, 1.28f, length / bays * 0.74f, 0.82f, 3);
            }
        }
        if (_boxes.Count != 0)
        {
            var outward = -_frame.Basis.Z;
            _walls.Add((FlushBoxes(side.ToString(), _shell), outward, outward.Dot(center)));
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

    public void UpdateStaffDesks(int employeeCount)
    {
        int count = Mathf.Max(0, employeeCount);
        if (_staffDesks == null || count == WorkstationPositions.Count) return;
        // 立即摘下旧批次，同一帧连续招聘/解雇也不会叠留桌椅和阴影。
        foreach (var child in _staffDesks.GetChildren())
        {
            _staffDesks.RemoveChild(child);
            child.QueueFree();
        }
        WorkstationPositions.Clear();
        WorkstationRotationY.Clear();
        if (count == 0) return;

        var grid = BuildGridSize(Tier);
        float back = -Info.Size.Z / 2 + EdgeClearance;
        float buildBack = BuildCellCenter(Tier, new Vector2I(0, grid.Y - 1)).Z - 0.5f;
        int maxRows = Mathf.Max(1, Mathf.FloorToInt((buildBack - back) / RowPitch));
        float usableWidth = Info.Size.X - 2 * EdgeClearance;
        // 优先用常规桌宽。旧存档额外工位需要更密时，只在后区横向加列。
        int columns = Mathf.Max(Mathf.FloorToInt(usableWidth / 1.40f), Mathf.CeilToInt((float)count / maxRows));
        float pitch = Mathf.Min(1.50f, usableWidth / columns);
        float deskWidth = Mathf.Min(1.20f, pitch - 0.10f);

        BeginContacts();
        for (int i = 0; i < count; i++)
        {
            int row = i / columns;
            int inRow = Mathf.Min(columns, count - row * columns);
            float x = (i % columns - (inRow - 1) / 2f) * pitch;
            float z = back + row * RowPitch + DeskDepth / 2;
            PlaceSingleDesk(x, z, deskWidth, i);
            WorkstationPositions.Add(new Vector3(x, 0.38f, z + ChairOffset));
            WorkstationRotationY.Add(180f);
        }
        FlushBoxes("Desks", _staffDesks);
        FinishContactShadows(_staffDesks);
    }

    private void PlaceSingleDesk(float dx, float dz, float width, int idx)
    {
        const float dH = 0.72f, depth = DeskDepth;
        _frame = new Transform3D(Basis.Identity, new Vector3(dx, 0, dz));
        Contact(0.04f, FloorTop + 0.004f, 0, width - 0.10f, depth - 0.15f, 0.11f);
        Contact(0.04f, FloorTop + 0.004f, ChairOffset, 0.39f, 0.34f, 0.11f);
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
        Box(0, 0.22f, ChairOffset, 0.09f, 0.32f, 0.09f, Iron);
        Box(0, 0.38f, ChairOffset, 0.52f, 0.07f, 0.45f, Pine);
        Box(0, 0.52f, ChairOffset + 0.2f, 0.43f, 0.27f, 0.06f, Pine);
        _frame = Transform3D.Identity;
    }

    private void BeginContacts()
    {
        _contacts = new SurfaceTool();
        _contacts.Begin(Mesh.PrimitiveType.Triangles);
    }

    // 底座和可替换的工位批次各自持有接触阴影。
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

    private void FinishContactShadows(Node3D parent)
    {
        _contacts.SetMaterial(new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true,
            VertexColorIsSrgb = true,
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha
        });
        parent.AddChild(new MeshInstance3D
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

    private MultiMeshInstance3D FlushBoxes(string name, Node3D parent)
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
        parent.AddChild(instance);
        _boxes.Clear();
        return instance;
    }
}
