using Godot;

/// <summary>
/// 3D 员工角色模型 — 纯原始体搭建的小人
/// 坐在办公桌前工作的员工形象
/// 单击打开员工详情菜单
/// </summary>
public partial class EmployeeCharacter : Node3D
{
    public Employee Employee { get; set; }

    private const float HeadRadius = .11f;
    private readonly MeshInstance3D[] _eyes = new MeshInstance3D[2];
    private readonly MeshInstance3D[] _mouthCorners = new MeshInstance3D[2];
    private int? _mouthCurve;
    private float _eyeHeight;
    private float _blinkPeriod;
    internal const float OfficeScale = 1.3f;
    private float _animPhase;
    private TypingArm _leftArm, _rightArm;
    private static StandardMaterial3D _hiddenMouth;

    public void Build(Employee emp) => Build(emp, -1);

    internal void Build(Employee emp, int rosterIndex, float keyboardWidth = .588f)
    {
        Employee = emp;
        var keyboard = StudioRoom.KeyboardTopFromSeat / OfficeScale;
        float spacing = Mathf.Min(.16f, keyboardWidth * .27f / OfficeScale);
        var full = EmployeeModelMods.InstantiateBody();
        if (full != null)
        {
            AddChild(full);
            foreach (var node in full.FindChildren("*", "AnimationPlayer", true, false))
            {
                var player = (AnimationPlayer)node;
                if (!player.HasAnimation("Typing")) continue;
                player.GetAnimation("Typing").LoopMode = Animation.LoopModeEnum.Linear;
                player.Play("Typing");
            }
        }
        else if (!BuildOutfit(SupporterCosmetics.OutfitAt(rosterIndex), keyboard, spacing)) BuildOriginalBody(keyboard, spacing);
        if (EmployeeModelMods.ApplyParts(this) && full == null) GetNode<Node3D>("Face").Hide();
        int employeeId = emp?.Id ?? 0;
        _animPhase = employeeId * 1.7f;
        _blinkPeriod = 3.7f + (uint)employeeId % 7 * .31f;
        UpdateFace(_animPhase);
        AddClickArea();
    }

    private bool BuildOutfit(SupporterCosmetics.Asset outfit, Vector3 keyboard, float spacing)
    {
        if (outfit == null) return false;
        var model = SupporterCosmetics.SeatedOutfit(outfit.Id);
        if (model == null) return false;
        var head = model.FindChild("Head", true, false) as MeshInstance3D;
        var leftEye = model.FindChild("LeftEye", true, false) as Node3D;
        var rightEye = model.FindChild("RightEye", true, false) as Node3D;
        var leftHand = model.FindChild("HandL", true, false) as Node3D;
        var rightHand = model.FindChild("HandR", true, false) as Node3D;
        if (head == null || leftEye == null || rightEye == null || leftHand == null || rightHand == null) { model.Free(); return false; }
        model.Name = outfit.Id;
        AddChild(model);
        // The reviewed skins have a baked neutral face. Reuse the office expression at its anchor.
        leftEye.Hide(); rightEye.Hide();
        _hiddenMouth ??= new StandardMaterial3D { Transparency = BaseMaterial3D.TransparencyEnum.Alpha, AlbedoColor = Colors.Transparent };
        for (int i = 0; i < head.Mesh.GetSurfaceCount(); i++)
            if (head.Mesh.SurfaceGetMaterial(i)?.ResourceName == "703b40") head.SetSurfaceOverrideMaterial(i, _hiddenMouth);
        var center = head.Transform;
        for (var parent = head.GetParent<Node3D>(); parent != this; parent = parent.GetParent<Node3D>()) center = parent.Transform * center;
        BuildFace(center.Origin);
        // With the palms facing down, their centres sit slightly ahead of the wrists.
        var wrist = keyboard + new Vector3(0, .029f, -.022f);
        _leftArm = FitArm(leftHand, wrist + Vector3.Left * spacing);
        _rightArm = FitArm(rightHand, wrist + Vector3.Right * spacing);
        return true;
    }

    private void BuildOriginalBody(Vector3 keyboard, float spacing)
    {
        var shirt = new Color("17191f");
        var suspenders = new Color("f1ece2");
        var skin = new Color(1f, 0.85f, 0.7f);
        var pants = new Color("c3bfc2");
        var shoes = new Color(0.1f, 0.08f, 0.08f);
        var hair = new Color("282329");
        var fringe = new Color("3d353a");

        // 坐姿坐标约定：
        // Y=0 = 椅面顶部
        // +Z = 正面，朝桌子（角色最终会旋转 180° 使 +Z → 世界 -Z）
        // 骨骼从下往上搭，prevent clipping
        //   骨盆 → 躯干 → 肩 → 头
        //   大腿(贴椅面) → 小腿(下垂) → 脚
        //   上臂(下垂) → 前臂(前伸) → 手

        // ═══════════ 大腿 — 贴椅面，水平前伸 ═══════════
        float thighCY = 0.03f;         // 大腿中心 Y（略高于椅面）
        float thighCZ = 0.13f;         // 大腿中心 Z
        float thighSY = 0.06f;         // 大腿高（扁）
        float thighSZ = 0.22f;         // 大腿长（前后）
        float thighSX = 0.08f;         // 大腿宽
        AddBox(V3(0.06f, thighCY, thighCZ), V3(thighSX, thighSY, thighSZ), pants);
        AddBox(V3(-0.06f, thighCY, thighCZ), V3(thighSX, thighSY, thighSZ), pants);

        // ═══════════ 小腿 — 从大腿前缘垂下 ═══════════
        float calfCZ = thighCZ + thighSZ / 2 - 0.03f;  // 大腿前沿
        float calfCY = -0.13f;          // 小腿中心 Y
        float calfSY = 0.16f;           // 小腿长
        float calfSX = 0.07f;
        float calfSZ = 0.07f;
        AddBox(V3(0.06f, calfCY, calfCZ), V3(calfSX, calfSY, calfSZ), pants);
        AddBox(V3(-0.06f, calfCY, calfCZ), V3(calfSX, calfSY, calfSZ), pants);

        // ═══════════ 鞋 ═══════════
        float shoeCY = calfCY - calfSY / 2 - 0.02f;  // -0.13 - 0.08 - 0.02 = -0.23
        float shoeCZ = calfCZ + 0.04f;
        AddBox(V3(0.06f, shoeCY, shoeCZ), V3(0.08f, 0.04f, 0.11f), shoes).Name = "FootR";
        AddBox(V3(-0.06f, shoeCY, shoeCZ), V3(0.08f, 0.04f, 0.11f), shoes).Name = "FootL";

        // ═══════════ 躯干 — 骨盆之上 ═══════════
        float torsoCY = 0.21f;           // 躯干中心 Y
        float torsoSY = 0.32f;           // 躯干高
        float torsoSX = 0.26f;
        float torsoSZ = 0.14f;
        AddBox(V3(0, torsoCY, 0), V3(torsoSX, torsoSY, torsoSZ), shirt);
        AddBox(V3(0, .095f, .074f), V3(.186f, .102f, .025f), pants);
        foreach (float side in new[] { -1f, 1f })
        {
            AddBox(V3(side * .072f, .245f, .078f), V3(.033f, .219f, .017f), suspenders, -side * .07f);
            AddBox(V3(side * .072f, .366f, 0), V3(.033f, .017f, .152f), suspenders);
            AddBox(V3(side * .072f, .24f, -.078f), V3(.032f, .211f, .017f), suspenders, -side * .13f);
            AddBox(V3(side * .071f, .134f, .091f), V3(.025f, .023f, .008f), new Color("8d878b"));
        }

        // ═══════════ 头 ═══════════
        float headCY = torsoCY + torsoSY / 2 + HeadRadius - .01f;
        var headCenter = V3(0, headCY, .01f);
        var head = AddSphereRet(headCenter, HeadRadius, skin);
        head.Name = "Head";
        BuildFace(headCenter);

        // 中分的两束刘海向外落下，正中留出发缝。
        AddBox(V3(0, .042f, -.060f), V3(.184f, .135f, .116f), hair, parent: head);
        foreach (float side in new[] { -1f, 1f })
        {
            AddBox(V3(side * .055f, .097f, .012f), V3(.095f, .049f, .153f), hair, -side * .20f, head);
            AddBox(V3(side * .053f, .075f, .084f), V3(.094f, .042f, .045f), fringe, -side * .55f, head);
            AddBox(V3(side * .090f, .026f, .037f), V3(.031f, .072f, .078f), hair, -side * .10f, head);
        }

        var wrist = keyboard + Vector3.Up * .035f;
        _leftArm = FitArm(BuildArm("L", -.16f, shirt, skin), wrist + Vector3.Left * spacing);
        _rightArm = FitArm(BuildArm("R", .16f, shirt, skin), wrist + Vector3.Right * spacing);
    }

    private Node3D BuildArm(string side, float shoulderX, Color shirt, Color skin)
    {
        var shoulder = new Node3D { Name = "UpperArm" + side, Position = new(shoulderX, .35f, .035f) };
        AddChild(shoulder);
        AddBox(new(0, -.07f, 0), new(.07f, .15f, .07f), shirt, parent: shoulder);
        var elbow = new Node3D { Name = "Forearm" + side, Position = new(0, -.14f, 0) };
        shoulder.AddChild(elbow);
        AddSphereRet(Vector3.Zero, .035f, shirt, elbow);
        AddBox(new(0, -.0775f, 0), new(.064f, .165f, .066f), shirt, parent: elbow);
        var hand = AddSphereRet(new(0, -.155f, 0), .035f, skin, elbow);
        hand.Name = "Hand" + side;
        return hand;
    }

    private sealed record TypingArm(Node3D Shoulder, Quaternion Rest)
    {
        public void Tap(float lift) => Shoulder.Quaternion = new Quaternion(Vector3.Right, -.045f * lift) * Rest;
    }

    private TypingArm FitArm(Node3D hand, Vector3 wristInSeat)
    {
        var elbow = hand.GetParent<Node3D>();
        var shoulder = elbow.GetParent<Node3D>();
        // Work in the shoulder parent's frame, including the outfit's authored scale.
        var frame = Transform3D.Identity;
        for (var parent = shoulder.GetParent<Node3D>(); parent != this; parent = parent.GetParent<Node3D>())
            frame = parent.Transform * frame;
        var target = frame.AffineInverse() * wristInSeat - shoulder.Position;
        float upper = elbow.Position.Length(), lower = hand.Position.Length();
        float distance = Mathf.Clamp(target.Length(), Mathf.Abs(upper - lower) + .0001f, upper + lower - .0001f);
        var direction = target.Normalized();
        float along = (upper * upper - lower * lower + distance * distance) / (2 * distance);
        var bend = Vector3.Down.Slide(direction).Normalized();
        var elbowOffset = along * direction + Mathf.Sqrt(Mathf.Max(0, upper * upper - along * along)) * bend;
        var upperRotation = new Quaternion(elbow.Position.Normalized(), elbowOffset.Normalized());
        var lowerRotation = new Quaternion(hand.Position.Normalized(), (direction * distance - elbowOffset).Normalized());
        shoulder.Quaternion = upperRotation;
        elbow.Quaternion = upperRotation.Inverse() * lowerRotation;
        hand.Quaternion = lowerRotation.Inverse() * new Quaternion(Vector3.Right, -Mathf.Pi / 2);
        return new TypingArm(shoulder, upperRotation);
    }

    private void AddClickArea()
    {
        // ── 可点击区域：包围盒覆盖整个小人 ──
        var area = new Area3D();
        area.Name = "_clickArea";
        area.CollisionLayer = 1;
        area.CollisionMask = 0;
        var col = new CollisionShape3D();
        col.Shape = new BoxShape3D { Size = new Vector3(0.5f, 0.7f, 0.5f) };
        col.Position = new Vector3(0, 0.25f, 0.1f);
        area.AddChild(col);
        area.InputEvent += (cam, evt, pos, normal, shapeIdx) =>
        {
            if (evt is InputEventMouseButton mb && mb.Pressed && mb.ButtonIndex == MouseButton.Left)
            {
                var gm = GetNodeOrNull<GameManager>("/root/Main");
                gm?.OnCharacterClicked(Employee);
            }
        };
        AddChild(area);
    }

    internal static readonly Vector3 NameplateAnchor = new(0, .78f, 0);
    internal Label3D Nameplate { get; private set; }
    internal Vector2 NameplateHalfPixels { get; private set; }

    internal void ShowNameplate(string name, Font font)
    {
        var plate = Nameplate;
        if (plate == null)
        {
            plate = new Label3D
            {
                Name = "EmployeeNameplate", Position = NameplateAnchor,
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                NoDepthTest = true, RenderPriority = 3, OutlineRenderPriority = 2,
                Font = font, FontSize = 30, PixelSize = .007f, OutlineSize = 6,
                Modulate = Employee.IsFounder ? new Color("ffe6a1") : Colors.White, OutlineModulate = new Color("25353d")
            };
            Nameplate = plate;
            AddChild(plate);
        }
        plate.Text = name;
        var metrics = (plate.Font ?? ThemeDB.FallbackFont).GetMultilineStringSize(name, fontSize: plate.FontSize);
        NameplateHalfPixels = metrics * .5f + Vector2.One * (plate.OutlineSize + 2);
    }

    private Vector3 V3(float x, float y, float z) => new(x, y, z);

    public override void _Process(double delta)
    {
        var args = ModMethodOverride.Args(("delta", delta));
        ModMethodOverride.CallVoid("employeechar_process", args, () =>
        {
            if (_leftArm == null) return;
            float t = (float)Time.GetTicksMsec() / 1000f + _animPhase;
            float lift = .5f + .5f * Mathf.Sin(t * 6f);
            _leftArm.Tap(lift);
            _rightArm.Tap(1f - lift);
            UpdateFace(t);
        });
    }

    private void BuildFace(Vector3 headCenter)
    {
        var face = new Node3D { Name = "Face", Position = headCenter };
        AddChild(face);
        var eyeInk = new Color("302128");
        var mouthInk = new Color("703b40");
        for (int i = 0; i < _eyes.Length; i++)
        {
            float side = i == 0 ? -1f : 1f;
            _eyes[i] = AddBox(Vector3.Zero, V3(.025f, .030f, .012f), eyeInk, parent: face);
            _eyes[i].Name = i == 0 ? "LeftEye" : "RightEye";
            PlaceFacePart(_eyes[i], side * .039f, .009f, 0);
            _mouthCorners[i] = AddBox(Vector3.Zero, V3(.016f, .009f, .012f), mouthInk, parent: face);
            _mouthCorners[i].Name = i == 0 ? "LeftMouthCorner" : "RightMouthCorner";
        }
        var mouth = AddBox(Vector3.Zero, V3(.028f, .009f, .012f), mouthInk, parent: face);
        mouth.Name = "MouthCenter";
        PlaceFacePart(mouth, 0, -.040f, 0);
        _mouthCurve = null;
        _eyeHeight = 0f;
    }

    private static void PlaceFacePart(MeshInstance3D part, float x, float y, float roll)
    {
        // The back half of each mesh sits inside the sphere and the front follows its surface.
        float z = Mathf.Sqrt(HeadRadius * HeadRadius - x * x - y * y);
        var surface = new Vector3(x, y, z);
        part.Transform = new Transform3D(Basis.LookingAt(surface.Normalized(), Vector3.Up, true) *
            new Basis(Vector3.Back, roll), surface);
    }

    private void UpdateFace(float time)
    {
        if (_eyes[0] == null) return;
        bool tired = Employee?.Fatigue >= 75;
        bool unhappy = Employee?.Satisfaction < 30;
        bool happy = Employee?.Satisfaction >= 80;
        int curve = tired || unhappy ? -1 : happy ? 1 : 0;
        if (_mouthCurve != curve)
        {
            for (int i = 0; i < _mouthCorners.Length; i++)
            {
                float side = i == 0 ? -1f : 1f;
                PlaceFacePart(_mouthCorners[i], side * .018f, -.040f + curve * .0045f, side * curve * .42f);
            }
            _mouthCurve = curve;
        }

        const float halfBlink = .075f;
        float blink = Mathf.Clamp(Mathf.Abs(Mathf.PosMod(time, _blinkPeriod) - halfBlink) / halfBlink, .16f, 1f);
        float height = blink * (tired ? .53f : 1f);
        if (_eyeHeight == height) return;
        foreach (var eye in _eyes) eye.Scale = new Vector3(1f, height, 1f);
        _eyeHeight = height;
    }

    private MeshInstance3D AddBox(Vector3 pos, Vector3 size, Color color, float roll = 0f, Node3D parent = null)
    {
        var mi = new MeshInstance3D();
        mi.Mesh = new BoxMesh();
        ((BoxMesh)mi.Mesh).Size = size;
        mi.Position = pos;
        mi.Rotation = V3(0, 0, roll);
        mi.MaterialOverride = new StandardMaterial3D { AlbedoColor = color, Roughness = 0.6f };
        (parent ?? this).AddChild(mi);
        return mi;
    }

    private MeshInstance3D AddSphereRet(Vector3 pos, float radius, Color color, Node3D parent = null)
    {
        var mi = new MeshInstance3D();
        mi.Mesh = new SphereMesh();
        ((SphereMesh)mi.Mesh).Radius = radius;
        ((SphereMesh)mi.Mesh).Height = radius * 2;
        ((SphereMesh)mi.Mesh).RadialSegments = 12;
        ((SphereMesh)mi.Mesh).Rings = 8;
        mi.Position = pos;
        mi.MaterialOverride = new StandardMaterial3D { AlbedoColor = color, Roughness = 0.4f };
        (parent ?? this).AddChild(mi);
        return mi;
    }
}
