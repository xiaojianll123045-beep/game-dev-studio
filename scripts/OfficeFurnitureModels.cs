using Godot;
using System;

// 陈设坐标以厘米编排。Y 是离地高度，正 Z 是正面，提交顶点时统一换算成米。
internal sealed partial class OfficeFurnitureModels
{
    private static readonly Color Ink = new("243b48"), Iron = new("435d65"), Pine = new("31675e"), Sage = new("87ada2"),
        Mint = new("b7e1d0"), Paper = new("f1e5cb"), Gold = new("ebb457"), Cedar = new("aa7752"), Oak = new("d8a573"),
        Rust = new("bd7155"), Coral = new("e88072"), Lake = new("6596b3"), Leaf = new("639460"), Plum = new("886782");
    private static readonly Color[] Accents = { Coral, Gold, Sage, Lake, Plum, Mint };
    private static readonly int[] Signs = { -1, 1 };
    private static StandardMaterial3D _finish;
    // 同一套几何配方将有色三角形交给网格烘焙器或目录图标投影器。
    internal delegate void WriteFace(Vector3 a, Vector3 b, Vector3 c, Vector3 normal, Color color);
    private readonly WriteFace _writeFace;

    private readonly bool M10Distant;
    internal OfficeFurnitureModels(WriteFace writeFace) : this(writeFace, false) { }
    internal OfficeFurnitureModels(WriteFace writeFace, bool distant)
    {
        _writeFace=writeFace;
        M10Distant=distant;
    }
    private OfficeFurnitureModels M10Raised(float height)
    {
        var offset=Vector3.Up*height;
        return new((a,b,c,n,tint)=>_writeFace(a+offset,b+offset,c+offset,n,tint), M10Distant);
    }

    internal static ArrayMesh Bake(Action<OfficeFurnitureModels> draw)
    {
        using var surface = new SurfaceTool();
        surface.Begin(Mesh.PrimitiveType.Triangles);
        draw(new OfficeFurnitureModels((a, b, c, normal, color) =>
        {
            surface.SetNormal(normal);
            surface.SetColor(color);
            // 几何计算使用右手外法线，Godot 正面使用顺时针绕序。
            surface.AddVertex(a * 0.01f);
            surface.AddVertex(c * 0.01f);
            surface.AddVertex(b * 0.01f);
        }));
        _finish ??= new StandardMaterial3D { VertexColorUseAsAlbedo = true, VertexColorIsSrgb = true, Roughness = 0.9f, MetallicSpecular = 0.16f };
        surface.SetMaterial(_finish);
        surface.Index();
        return surface.Commit();
    }

    // The furniture mesh and seated character share these anchors (centimetres above the tile).
    private const float SeatTop = 32.5f, SeatZ = 27f, KeysZ = -5f, KeysTop = 69.8f;
    internal const float WorkstationKeyboardWidth = .46f;
    internal static Vector3 SeatOffset => new(0, SeatTop / 100, SeatZ / 100);
    internal static Vector3 KeyboardTopFromSeat => new(0, (KeysTop - SeatTop) / 100, (SeatZ - KeysZ) / 100);

    internal void Workstation()
    {
        M10Workstation();
        Box(0, 59, -20, 92, 7, 54, Oak);
        foreach (int side in new[] { -1, 1 }) Box(side * 37, 0, -20, 7, 59, 43, Iron);
        Box(0, 66, -36, 9, 16, 7, Iron);
        Box(0, 77, -36, 72, 38, 5, Ink);
        Box(0, 80, -33, 65, 32, 1.5f, Pine);
        for (int i = 0; i < 3; i++) Box(-10, 101 - 7 * i, -32, i == 1 ? 16 : 31, 2, 1, i == 1 ? Gold : Mint);
        float width = WorkstationKeyboardWidth * 100;
        Box(0, 66, KeysZ, width, 3, 17, Iron);
        for (int row = 0; row < 3; row++)
            for (int col = 0; col < 9; col++)
                Box((col - 4) * width / 10, 69, KeysZ - 5 + row * 3.2f, width * .077f, KeysTop - 69, 2.2f, Sage);
        Box(0, 69, KeysZ + 5, width * .46f, KeysTop - 69, 2.3f, Mint);
        // Five separate feet keep the chair legible against the under-desk shadow.
        for (int arm = 0; arm < 5; arm++) {
            float angle = arm * Mathf.Tau / 5;
            float x = 19 * Mathf.Cos(angle), z = SeatZ + 19 * Mathf.Sin(angle);
            Beam(0, 6, SeatZ, x, 3, z, 3.4f, Iron);
            Disc(x, 2.6f, z - 1.5f, 2.6f, 3, Ink, 8);
        }
        Bud(31, 66, KeysZ, 4.1f, 3, 6, Ink);
        Box(0, 3, SeatZ, 8, SeatTop - 10, 8, Iron);
        Box(0, SeatTop - 7, SeatZ, 52, 7, 43, Pine);
        Box(0, SeatTop, SeatZ + 19, 43, 25, 5, Pine);
    }

    private void Triangle(Vector3 a, Vector3 b, Vector3 c, Color color)
    {
        var normal = (b - a).Cross(c - a);
        if (normal.LengthSquared() < 0.000001f) return; // 锥尖处的重合顶点。
        _writeFace(a, b, c, normal.Normalized(), color);
    }

    private void Loft(Vector3[] bottom, Vector3[] top, Color color)
    {
        for (int i = 0; i < bottom.Length; i++)
        {
            int j = (i + 1) % bottom.Length;
            Triangle(bottom[i], top[i], top[j], color);
            Triangle(bottom[i], top[j], bottom[j], color);
        }
        for (int i = 1; i < bottom.Length - 1; i++)
        {
            Triangle(bottom[0], bottom[i], bottom[i + 1], color);
            Triangle(top[0], top[i + 1], top[i], color);
        }
    }

    private static Vector3[] Corners(Vector3 center, Vector3 u, Vector3 v) => new[]
        { center - u - v, center + u - v, center + u + v, center - u + v };

    private void Box(float x, float y, float z, float w, float h, float d, Color color)
    {
        if (!M10Distant && w>=20 && h>=4 && d>=14) {
            // Broken edges catch the overhead light on substantial timber and casework.
            float bevel=Mathf.Min(1.75f,Mathf.Min(w,d)*.055f);
            float shoulder=Mathf.Min(bevel,h*.18f);
            Vector3[] Ring(float level,float inset) {
                float rx=w*.5f-inset,rz=d*.5f-inset,corner=bevel*.9f;
                return [new(x-rx+corner,level,z-rz), new(x+rx-corner,level,z-rz),
                    new(x+rx,level,z-rz+corner),new(x+rx,level,z+rz-corner),
                    new(x+rx-corner,level,z+rz),new(x-rx+corner,level,z+rz),
                    new(x-rx,level,z+rz-corner),new(x-rx,level,z-rz+corner)];
            }
            var baseRing=Ring(y,bevel);var foot=Ring(y+shoulder,0);
            var shoulderRing=Ring(y+h-shoulder,0);var cap=Ring(y+h,bevel);
            for(int j=0;j<8;j++) {
                int k=(j+1)%8;
                Edge(baseRing,foot,j,k);Edge(foot,shoulderRing,j,k);Edge(shoulderRing,cap,j,k);
            }
            for(int j=1;j<7;j++) {
                Triangle(baseRing[0],baseRing[j],baseRing[j+1],color);
                Triangle(cap[0],cap[j+1],cap[j],color);
            }
            void Edge(Vector3[] low,Vector3[] high,int j,int k) {
                Triangle(low[j],high[j],high[k],color);Triangle(low[j],high[k],low[k],color);
            }
            return;
        }
        Vector3 a = new(x, y, z), u = new(w / 2, 0, 0), v = new(0, 0, d / 2);
        Loft(Corners(a, u, v), Corners(a + Vector3.Up * h, u, v), color);
    }

    // 任意起止点的方截面杆。倾斜家具腿用水平底板或脚垫收脚。
    private void Beam(float x, float y, float z, float tx, float ty, float tz, float width, Color color)
    {
        Vector3 a = new(x, y, z), b = new(tx, ty, tz);
        var axis = (b - a).Normalized();
        var reference = Mathf.Abs(axis.X) < 0.9f ? Vector3.Right : Vector3.Up;
        var v = reference.Cross(axis).Normalized() * (width / 2);
        var u = axis.Cross(v).Normalized() * (width / 2);
        Loft(Corners(a, u, v), Corners(b, u, v), color);
    }

    private void Rings(Vector3 a, Vector3 b, Vector3 u, Vector3 v, float lower, float upper, Color color, int sides)
    {
        if (M10Distant) sides=Mathf.Min(sides,8);
        var bottom = new Vector3[sides];
        var top = new Vector3[sides];
        for (int i = 0; i < sides; i++)
        {
            float angle = Mathf.Tau * i / sides;
            var ray = u * Mathf.Cos(angle) + v * Mathf.Sin(angle);
            bottom[i] = a + ray * lower;
            top[i] = b + ray * upper;
        }
        Loft(bottom, top, color);
    }

    private void Turn(float x, float y, float z, float h, float lower, float upper, Color color, int sides = 10)
        => Rings(new(x, y, z), new(x, y + h, z), Vector3.Right, Vector3.Back, lower, upper, color, sides);

    // 面向正 Z 的圆盘，适合扬声器、镜头、卷轴等立面结构。
    private void Disc(float x, float y, float z, float radius, float depth, Color color, int sides = 12)
        => Rings(new(x, y, z), new(x, y, z + depth), Vector3.Right, Vector3.Down, radius, radius, color, sides);

    private void Bud(float x, float y, float z, float rx, float h, float rz, Color color)
    {
        Vector3 a = new(x, y, z), mid = new(x, y + h * 0.47f, z), b = new(x, y + h, z);
        Vector3 u = new(rx, 0, 0), v = new(0, 0, rz);
        Rings(a, mid, u, v, 0.38f, 1, color, 8);
        Rings(mid, b, u, v, 1, 0.23f, color, 8);
    }

    private void Table(int w, int d, int top, Color color)
    {
        foreach (int sx in Signs)
            foreach (int sz in Signs)
                Box(sx * (w / 2 - 6), 0, sz * (d / 2 - 6), 6, top - 5, 6, Iron);
        Box(0, top - 5, 0, w, 5, d, color);
    }

    private void Stand(int top, int radius, Color color)
    {
        Turn(0, 0, 0, 5, radius, radius - 2, Iron);
        Turn(0, 5, 0, top - 5, 5, 4, color);
    }

    private void Cart(int w, int d, int shelf)
    {
        foreach (int sx in Signs)
            foreach (int sz in Signs)
            {
                int x = sx * (w / 2 - 5), z = sz * (d / 2 - 5);
                Disc(x, 5, z - 2, 5, 4, Ink);
                Box(x, 6, z, 4, shelf - 6, 4, Iron);
            }
        foreach (int side in Signs) Box(side * (w / 2 - 1), shelf, 0, 2, 4, d, Iron);
        Beam(-w / 2 + 4, shelf, -d / 2 + 4, -w / 2 + 4, shelf + 10, -d / 2 + 4, 3, Iron);
        Beam(w / 2 - 4, shelf, -d / 2 + 4, w / 2 - 4, shelf + 10, -d / 2 + 4, 3, Iron);
        Box(0, shelf + 9, -d / 2 + 4, w - 6, 3, 3, Iron);
        Box(0, 12, 0, w, 4, d, Cedar);
        Box(0, shelf - 4, 0, w, 4, d, Oak);
    }

    private void Pot(int radius, int top, Color color)
    {
        Turn(0, 0, 0, top - 4, radius * 0.72f, radius, color);
        Turn(0, 0, 0, 2, radius * .76f, radius * .76f, Iron);
        Turn(0, top - 4, 0, 4, radius + 1, radius + 1, color);
        Turn(0, top - 1, 0, 1.5f, radius - 2, radius - 2, Cedar);
    }

    // 团队一角、休息补给
    internal void Mailbox()
    {
        M10Mailbox();
        Stand(62, 22, Cedar);
        Box(0, 62, 0, 48, 36, 36, Pine);
        Box(0, 98, 0, 52, 5, 40, Oak);
        Box(0, 85, 18, 32, 5, 2, Ink);
        Box(0, 71, 18, 17, 8, 2, Paper);
        Box(25, 85, -3, 3, 22, 3, Rust);
        Box(25, 101, 2, 3, 7, 12, Coral);
    }

    internal void SnackCart()
    {
        M10SnackCart();
        Cart(72, 43, 57);
        Box(0, 16, 0, 42, 17, 26, Rust);
        Box(0, 22, 14, 20, 6, 2, Paper);
        for (int i = 0; i < 3; i++)
        {
            int x = (i - 1) * 21;
            Box(x, 57, -7, 15, 20 - i * 3, 12, Accents[i]);
            Turn(x, 57, 10, 11, 5, 5, Paper);
        }
        Box(-31, 57, -17, 3, 10, 3, Iron);
        Box(31, 57, -17, 3, 10, 3, Iron);
        Box(0, 65, -17, 64, 3, 3, Iron);
    }

    internal void Jukebox()
    {
        M10Jukebox();
        Box(0, 0, 0, 63, 8, 42, Ink);
        Box(0, 8, 0, 60, 83, 38, Cedar);
        Disc(0, 91, -19, 30, 38, Gold, 16);
        Disc(0, 91, 19, 24, 2, Pine);
        Disc(0, 91, 21, 15, 2, Ink);
        Disc(0, 91, 23, 5, 2, Coral);
        foreach (int sx in Signs) Box(sx * 25, 10, 20, 5, 80, 3, Gold);
        Box(0, 18, 20, 34, 42, 3, Ink);
        for (int i = 0; i < 5; i++) Box(0, 21 + i * 8, 22, 32, 2, 2, Sage);
        Box(0, 67, 20, 30, 9, 4, Paper);
    }

    internal void ClawMachine()
    {
        M10ClawMachine();
        Box(0, 0, 0, 65, 48, 53, Pine);
        Box(0, 7, 27, 27, 16, 2, Ink);
        Box(0, 48, 0, 67, 6, 56, Lake);
        foreach (int sx in Signs)
            foreach (int sz in Signs) Box(sx * 30, 54, sz * 24, 4, 61, 4, Mint);
        Box(0, 115, 0, 68, 11, 56, Coral);
        Box(0, 116, 29, 35, 7, 2, Paper);
        Beam(7, 115, 3, 7, 90, 3, 2, Iron);
        foreach (int sx in Signs) Beam(7, 91, 3, 7 + sx * 8, 80, 3, 3, Gold);
        Bud(-17, 54, 4, 9, 16, 9, Coral);
        Bud(7, 54, -8, 12, 19, 11, Gold);
        Bud(15, 54, 11, 8, 13, 8, Plum);
        Box(0, 41, 29, 56, 5, 13, Cedar);
        Turn(-16, 46, 30, 6, 2, 2, Ink);
        Bud(-16, 52, 30, 3, 4, 3, Coral);
        Turn(15, 46, 30, 2, 4, 4, Gold);
    }

    internal void WaterCooler()
    {
        M10WaterCooler();
        Box(0, 0, 0, 41, 66, 38, Paper);
        Box(0, 41, 18, 27, 19, 3, Iron);
        Box(0, 39, 21, 29, 3, 10, Sage);
        foreach (int sx in Signs) Box(sx * 7, 53, 22, 4, 5, 6, sx < 0 ? Lake : Coral);
        Turn(0, 66, 0, 8, 9, 16, Lake);
        Turn(0, 74, 0, 26, 16, 16, Lake);
        Turn(0, 100, 0, 4, 16, 13, Mint);
    }

    internal void TeaStand()
    {
        M10TeaStand();
        Table(66, 46, 47, Oak);
        Turn(-11, 47, -3, 3, 14, 14, Ink);
        Bud(-11, 50, -3, 13, 15, 11, Pine);
        Turn(-11, 64, -3, 3, 8, 6, Gold);
        Beam(-2, 57, -3, 10, 65, -3, 5, Pine);
        foreach (int sx in Signs) Turn(sx * 14, 47, 14, 7, 4, 5, Paper, 8);
    }

    internal void Armchair()
    {
        M10Armchair();
        foreach (int sx in Signs)
            foreach (int sz in Signs) Box(sx * 28, 0, sz * 26, 8, 13, 8, Cedar);
        Box(0, 12, 0, 73, 16, 68, Pine);
        Box(0, 28, 5, 54, 15, 53, Sage);
        Box(0, 27, -26, 68, 51, 16, Pine);
        foreach (int sx in Signs) Box(sx * 32, 28, 4, 12, 24, 57, Pine);
        Box(3, 43, -13, 29, 21, 11, Gold);
    }

    internal void EspressoBar()
    {
        M10EspressoBar();
        Box(0, 0, 0, 70, 64, 46, Cedar);
        Box(0, 64, 0, 76, 5, 52, Ink);
        Box(-5, 69, -6, 48, 8, 29, Iron);
        Box(-5, 77, -16, 48, 20, 9, Pine);
        Box(-5, 96, -5, 50, 13, 30, Coral);
        foreach (int sx in Signs)
        {
            Turn(-5 + sx * 12, 91, 3, 5, 3, 4, Ink);
            Turn(-5 + sx * 12, 77, 3, 8, 4, 5, Paper);
        }
        Turn(28, 69, -1, 20, 5, 5, Gold);
        Box(0, 48, 24, 26, 3, 2, Gold);
    }

    // 编程设备、美术工坊
    internal void PartsDrawers()
    {
        M10PartsDrawers();
        Box(0, 0, 0, 62, 78, 38, Iron);
        for (int row = 0; row < 4; row++)
            for (int col = 0; col < 3; col++)
            {
                int x = (col - 1) * 19, y = 5 + row * 18;
                Box(x, y, 20, 17, 15, 4, Accents[(row + col) % 6]);
                Box(x, y + 8, 23, 9, 3, 2, Paper);
            }
        Box(0, 78, 0, 66, 4, 41, Oak);
    }

    internal void DebugTerminal()
    {
        M10DebugTerminal();
        Table(69, 52, 66, Oak);
        Box(0, 66, -6, 37, 6, 22, Iron);
        Box(0, 72, -9, 53, 35, 26, Paper);
        Box(0, 76, 5, 42, 25, 3, Ink);
        for (int i = 0; i < 3; i++) Box(-11 + i, 93 - i * 5, 7, 11 + 2 * i, 2, 2, Mint);
        Box(1, 66, 16, 45, 4, 12, Iron);
        Box(-2, 70, 16, 32, 1, 6, Sage);
    }

    internal void BuildRack()
    {
        M10BuildRack();
        Box(0, 0, 0, 59, 6, 50, Ink);
        Box(0, 6, 0, 55, 102, 47, Iron);
        for (int i = 0; i < 6; i++)
        {
            int y = 11 + i * 15;
            Box(0, y, 24, 47, 12, 3, Ink);
            Box(-5, y + 5, 26, 25, 2, 2, Sage);
            Box(16, y + 5, 26, 4, 3, 2, i % 2 == 0 ? Gold : Mint);
        }
        Box(0, 108, 0, 59, 4, 50, Pine);
    }

    internal void TestBench()
    {
        M10TestBench();
        Table(80, 56, 67, Cedar);
        Box(0, 67, -21, 76, 34, 5, Iron);
        for (int i = 0; i < 3; i++)
        {
            Box(-24 + 9 * i, 78 + i * 2, -17, 3, 13, 4, Gold);
            Box(-24 + 9 * i, 89 + i * 2, -17, 5, 6, 4, Paper);
        }
        Box(19, 67, -7, 27, 23, 22, Paper);
        Box(16, 71, 5, 16, 14, 2, Ink);
        Beam(10, 76, 7, 16, 81, 7, 2, Mint);
        Beam(16, 81, 7, 22, 75, 7, 2, Mint);
        Box(-14, 67, 10, 34, 3, 19, Pine);
        Box(-17, 70, 10, 12, 3, 9, Ink);
        for (int i = 0; i < 3; i++) Box(-6 + i * 3, 70, 10, 2, 3, 7, Gold);
    }

    internal void PigmentCart()
    {
        M10PigmentCart();
        Cart(54, 44, 61);
        for (int i = 0; i < 4; i++)
        {
            int x = (i % 2) * 20 - 10, z = (i / 2) * 19 - 9;
            Turn(x, 61, z, 14, 7, 8, Paper);
            Turn(x, 75, z, 3, 8, 8, Accents[i]);
        }
        Box(-4, 16, 3, 36, 6, 22, Plum);
        Box(0, 22, 1, 31, 4, 24, Rust);
    }

    internal void Easel()
    {
        M10Easel();
        foreach (int sx in Signs)
        {
            Box(sx * 28, 0, 15, 7, 4, 7, Cedar);
            Beam(sx * 28, 3, 15, sx * 7, 118, -4, 5, Oak);
        }
        Box(0, 0, -27, 7, 4, 7, Cedar);
        Beam(0, 3, -27, 0, 109, -3, 5, Cedar);
        Box(0, 43, 8, 63, 5, 13, Cedar);
        Box(0, 48, 6, 51, 57, 4, Paper);
        Disc(12, 90, 8, 7, 1, Gold);
        Box(-8, 54, 8, 25, 16, 2, Lake);
        Box(9, 54, 9, 19, 10, 2, Pine);
    }

    internal void LightTable()
    {
        M10LightTable();
        foreach (int sx in Signs) Box(sx * 29, 0, 0, 10, 57, 39, Pine);
        Box(0, 13, -4, 56, 5, 7, Cedar);
        Box(0, 57, 0, 80, 12, 59, Iron);
        Box(0, 69, 0, 72, 2, 51, Mint);
        Box(-4, 71, 2, 39, 1, 30, Paper);
        Box(-4, 72, 3, 28, 1, 2, Lake);
        Box(18, 71, 0, 3, 2, 26, Cedar);
    }

    internal void PenDisplay()
    {
        M10PenDisplay();
        Stand(63, 27, Iron);
        Box(0, 63, 0, 77, 5, 50, Oak);
        Beam(0, 68, -6, 0, 91, -12, 6, Iron);
        // 笔屏和显示面采用同一斜面。
        Vector3 u = new(32, 0, 0), v = new(0, -14, 16);
        Vector3 c = new(0, 86, -3), lift = new(0, 3, 2.625f);
        Loft(Corners(c, u, v), Corners(c + lift, u, v), Ink);
        Loft(Corners(c + lift, u * 0.89f, v * 0.84f), Corners(c + lift * 1.08f, u * 0.89f, v * 0.84f), Lake);
        Beam(23, 69, 18, 6, 69, 18, 2, Plum);
    }

    // 录音设备、策划工具
    internal void Microphone()
    {
        M10Microphone();
        Stand(90, 20, Iron);
        Beam(0, 88, 0, 16, 105, 0, 4, Iron);
        Bud(16, 103, 0, 6, 18, 6, Ink);
        Turn(16, 112, 0, 4, 6, 6, Sage);
        Beam(0, 83, 0, 6, 105, 10, 2, Iron);
        Disc(7, 107, 9, 9, 2, Iron);
    }

    internal void MonitorSpeaker()
    {
        M10MonitorSpeaker();
        Stand(43, 25, Iron);
        Box(0, 43, 0, 46, 61, 37, Cedar);
        Box(0, 46, 19, 41, 55, 3, Ink);
        Disc(0, 65, 21, 15, 2, Sage);
        Disc(0, 65, 23, 11, 2, Iron);
        Disc(0, 65, 25, 6, 2, Ink);
        Disc(0, 89, 21, 6, 3, Gold);
    }

    internal void Synthesizer()
    {
        M10Synthesizer();
        foreach (int sz in Signs)
        {
            Box(0, 0, sz * 15, 62, 4, 6, Ink);
            foreach (int sx in Signs) Beam(sx * 27, 3, sz * 15, -sx * 25, 62, sz * 15, 4, Iron);
        }
        Box(0, 61, 0, 80, 9, 42, Pine);
        for (int i = 0; i < 13; i++)
        {
            int x = -30 + i * 5;
            Box(x, 70, 6, 4.8f, 2, 21, Paper);
            if (i % 7 != 2 && i % 7 != 6 && i < 12) Box(x + 2, 72, 2, 3, 2, 12, Ink);
        }
        for (int i = 0; i < 4; i++) Turn(-27 + i * 10, 70, -13, 3, 2, 2, Gold, 6);
    }

    internal void TapeDeck()
    {
        M10TapeDeck();
        Box(0, 0, 0, 56, 40, 41, Cedar);
        Box(0, 40, -3, 64, 54, 32, Iron);
        foreach (int sx in Signs)
        {
            Disc(sx * 15, 80, 13, 14, 5, Paper);
            Disc(sx * 15, 80, 18, 5, 2, Ink);
            for (int i = 0; i < 3; i++)
            {
                float a = i * Mathf.Tau / 3;
                Disc(sx * 15 + 8 * Mathf.Cos(a), 80 + 8 * Mathf.Sin(a), 18, 2, 1, Cedar, 6);
            }
            Beam(sx * 22, 70, 15, sx * 5, 60, 15, 2, Rust);
        }
        Box(0, 48, 14, 39, 7, 5, Ink);
        for (int i = 0; i < 4; i++) Box(-13 + i * 9, 50, 17, 6, 3, 2, i == 3 ? Coral : Paper);
    }

    internal void TokenTable()
    {
        M10TokenTable();
        Stand(58, 24, Cedar);
        Turn(0, 58, 0, 5, 39, 39, Oak, 8);
        Box(0, 63, 0, 41, 1, 35, Pine);
        for (int i = 0; i < 4; i++)
        {
            int x = -14 + i * 9, z = i % 2 == 0 ? -6 : 8;
            Turn(x, 64, z, 3, 3, 2, Accents[i], 6);
            Bud(x, 67, z, 3, 4, 3, Accents[i]);
        }
        Box(24, 63, 0, 9, 3, 14, Paper);
    }

    internal void PinBoard()
    {
        M10PinBoard();
        foreach (int sx in Signs)
        {
            Box(sx * 28, 0, 0, 9, 4, 38, Iron);
            Box(sx * 28, 4, 0, 4, 81, 4, Iron);
        }
        Box(0, 56, 0, 78, 61, 6, Cedar);
        Box(0, 60, 3, 70, 53, 2, Oak);
        for (int i = 0; i < 5; i++)
        {
            int x = -22 + (i % 3) * 22, y = 91 - (i / 3) * 19;
            Box(x, y, 5, 15, 13, 2, Accents[i]);
            Box(x, y + 10, 6, 3, 3, 2, Ink);
        }
    }

    internal void MapTable()
    {
        M10MapTable();
        Table(80, 63, 60, Cedar);
        Box(0, 60, 0, 73, 4, 55, Lake);
        Box(-13, 64, 0, 37, 3, 44, Sage);
        Box(18, 64, 11, 18, 3, 18, Sage);
        Turn(-16, 67, -8, 14, 13, 2, Pine, 5);
        Box(0, 67, 9, 28, 2, 6, Oak);
        Beam(19, 67, 7, 19, 88, 7, 2, Iron);
        Box(24, 82, 7, 10, 6, 2, Coral);
    }

    internal void ProofingPress()
    {
        M10ProofingPress();
        Table(69, 51, 56, Cedar);
        Box(0, 56, 0, 49, 6, 35, Ink);
        foreach (int sx in Signs) Box(sx * 21, 62, -2, 5, 36, 7, Pine);
        Box(0, 96, -2, 49, 6, 9, Pine);
        Turn(0, 77, -2, 36, 3, 3, Iron);
        Box(0, 75, -2, 35, 5, 22, Iron);
        Box(0, 62, 1, 29, 3, 20, Paper);
        Beam(-18, 111, -2, 18, 111, -2, 3, Cedar);
        foreach (int sx in Signs) Bud(sx * 17, 108, -2, 4, 6, 4, Gold);
    }

    // 研究设备、灵感收藏
    internal void ArchiveShelf()
    {
        M10ArchiveShelf();
        foreach (int sx in Signs) Box(sx * 32, 0, 0, 5, 103, 38, Cedar);
        for (int row = 0; row < 3; row++)
        {
            int y = row * 32 + 4;
            Box(0, y, 0, 64, 4, 38, Oak);
            for (int col = 0; col < 5; col++)
            {
                int x = -25 + col * 10;
                Box(x, y + 4, 2, 8, 18 + (col + row) % 3 * 3, 24, Accents[(col + row) % 6]);
                Box(x, y + 9, 14, 6, 3, 2, Paper);
            }
        }
        Box(0, 103, 0, 72, 4, 41, Oak);
    }

    internal void Microscope()
    {
        M10Microscope();
        Table(60, 48, 62, Oak);
        Box(0, 62, 0, 32, 5, 26, Iron);
        Beam(-11, 67, -5, -11, 88, -5, 6, Pine);
        Beam(-11, 88, -5, 4, 100, -5, 6, Pine);
        Beam(-2, 87, -1, 13, 107, -1, 7, Paper);
        Beam(10, 103, -1, 16, 111, -1, 5, Ink);
        Disc(-11, 87, -2, 5, 5, Gold);
        Box(-2, 78, 0, 22, 3, 16, Ink);
        Box(2, 81, 0, 10, 1, 6, Mint);
    }

    internal void SampleCarousel()
    {
        M10SampleCarousel();
        Stand(45, 25, Iron);
        Turn(0, 45, 0, 5, 32, 32, Pine, 12);
        Turn(0, 50, 0, 34, 4, 4, Iron);
        Turn(0, 83, 0, 5, 26, 26, Sage, 12);
        for (int tier = 0; tier < 2; tier++)
            for (int i = 0; i < 6; i++)
            {
                int y = 50 + tier * 38;
                float a = i * Mathf.Tau / 6, x = (22 - 4 * tier) * Mathf.Cos(a), z = (22 - 4 * tier) * Mathf.Sin(a);
                Turn(x, y, z, 4, 5, 5, Iron);
                Turn(x, y + 4, z, 13, 5, 5, Accents[(i + tier) % 6]);
                Turn(x, y + 17, z, 3, 5, 5, Paper);
            }
    }

    internal void ComputeCluster()
    {
        M10ComputeCluster();
        Box(0, 0, 0, 77, 7, 49, Ink);
        for (int i = 0; i < 3; i++)
        {
            int x = (i - 1) * 23, h = 69 + (i == 1 ? 19 : 0);
            Box(x, 7, 0, 20, h, 42, Pine);
            Disc(x, h - 5, 21, 8, 2, Ink);
            Disc(x, h - 5, 23, 4, 2, Lake);
            for (int row = 0; row < 4; row++) Box(x, 17 + 8 * row, 22, 13, 3, 3, Sage);
            Turn(x, h + 7, 0, 5, 7, 7, Gold, 8);
        }
        foreach (int sx in Signs) Beam(sx * 23, 79, -8, 0, 93, -8, 3, Iron);
    }

    internal void Lectern()
    {
        M10Lectern();
        Stand(73, 23, Cedar);
        Vector3 c = new(0, 79, 0), u = new(27, 0, 0), v = new(0, -7, 18), lift = new(0, 3, 1);
        Loft(Corners(c, u, v), Corners(c + lift, u, v), Oak);
        Box(0, 72, 0, 9, 8, 9, Cedar);
        foreach (int sx in Signs)
        {
            var page = c + lift + new Vector3(sx * 11, 0, 0);
            Loft(Corners(page, u * 0.4f, v * 0.77f), Corners(page + lift, u * 0.4f, v * 0.77f), Paper);
        }
        Box(0, 74, 19, 52, 4, 3, Cedar);
    }

    internal void Orrery()
    {
        M10Orrery();
        Turn(0, 0, 0, 11, 26, 22, Cedar);
        Turn(0, 11, 0, 32, 7, 4, Gold);
        Turn(0, 43, 0, 28, 3, 3, Iron);
        Bud(0, 69, 0, 12, 20, 12, Gold);
        Beam(0, 49, 0, -26, 49, 6, 3, Gold);
        Beam(-26, 49, 6, -26, 59, 6, 2, Iron);
        Bud(-26, 59, 6, 7, 12, 7, Lake);
        Beam(0, 57, 0, 22, 57, -14, 3, Gold);
        Bud(22, 57, -14, 9, 14, 9, Rust);
        Beam(0, 63, 0, 8, 63, 18, 2, Gold);
        Bud(8, 63, 18, 5, 8, 5, Mint);
    }

    internal void Arcade()
    {
        M10Arcade();
        Box(0, 0, 0, 58, 56, 49, Pine);
        Box(0, 56, 0, 64, 6, 56, Gold);
        Box(0, 62, -8, 57, 49, 33, Ink);
        Box(0, 70, 9, 44, 32, 3, Lake);
        Box(-9, 78, 11, 10, 7, 2, Mint);
        Box(9, 89, 11, 7, 6, 2, Gold);
        Box(0, 110, -4, 65, 13, 45, Coral);
        Box(0, 113, 19, 39, 6, 2, Paper);
        Turn(-14, 62, 18, 6, 2, 2, Iron);
        Bud(-14, 68, 18, 4, 6, 4, Coral);
        Turn(12, 62, 19, 2, 4, 4, Coral);
        Box(0, 32, 25, 10, 12, 2, Ink);
    }

    internal void FilmProjector()
    {
        M10FilmProjector();
        Table(65, 46, 48, Cedar);
        Box(0, 48, 0, 42, 5, 26, Iron);
        Box(-5, 53, 0, 39, 27, 22, Pine);
        Beam(-11, 76, 0, -20, 92, 0, 5, Iron);
        Beam(3, 76, 0, 13, 92, 0, 5, Iron);
        foreach (int x in new[] { -20, 13 })
        {
            Disc(x, 94, -3, 14, 6, Ink);
            Disc(x, 94, 3, 11, 1, Iron);
            Disc(x, 94, 4, 4, 2, Oak);
        }
        Beam(14, 66, 0, 28, 66, 0, 13, Ink);
        Box(28, 59, 0, 4, 14, 14, Lake);
    }

    // 枝叶的中脊横向展开，根部和叶尖收拢。
    private void Blade(float x, float y, float z, float tx, float ty, float tz, float width, Color color)
    {
        Vector3 a = new(x, y, z), b = new(tx, ty, tz);
        var direction = b - a;
        var side = new Vector3(-direction.Z, 0, direction.X).Normalized() * width;
        var ridge = direction.Cross(side).Normalized() * 1.6f;
        var mid = a.Lerp(b, 0.48f) + Vector3.Up * 2;
        var left = mid - side;
        var right = mid + side;
        var front = mid + ridge;
        var back = mid - ridge;
        var ring = new[] { right, back, left, front };
        for (int i = 0; i < ring.Length; i++)
        {
            int j = (i + 1) % ring.Length;
            Triangle(a, ring[i], ring[j], color);
            Triangle(b, ring[j], ring[i], color);
        }
    }

    // 室内园艺
    internal void Cactus()
    {
        M10Cactus();
        Pot(19, 28, Rust);
        Turn(0, 28, 0, 37, 8, 8, Pine, 7);
        Bud(0, 64, 0, 8, 9, 8, Pine);
        foreach (int sx in Signs)
        {
            int y = 40 + (sx > 0 ? 8 : 0);
            Beam(sx * 5, y, 0, sx * 17, y + 4, 0, 7, Pine);
            Turn(sx * 17, y + 3, 0, 12, 4, 4, Pine, 7);
            Bud(sx * 17, y + 14, 0, 4, 5, 4, Pine);
        }
        Bud(1, 71, 0, 4, 5, 4, Coral);
    }

    internal void Bamboo()
    {
        M10Bamboo();
        Box(0, 0, 0, 60, 22, 28, Iron);
        Box(0, 22, 0, 54, 1, 22, Cedar);
        for (int i = 0; i < 5; i++)
        {
            int x = (i - 2) * 10, z = (i % 2) * 9 - 4, h = 54 + (i * 17) % 37;
            Turn(x, 23, z, h, 2.5f, 2, Pine, 6);
            for (int y = 37; y < 23 + h; y += 17) Turn(x, y, z, 2, 3, 3, Sage, 6);
            int side = i % 2 == 0 ? -1 : 1;
            Blade(x, h + 7, z, x + side * 13, h + 22, z + 8, 3, Leaf);
        }
    }

    internal void Bonsai()
    {
        M10Bonsai();
        Box(0, 0, 0, 59, 12, 35, Pine);
        Box(0, 12, 0, 54, 2, 30, Cedar);
        Beam(-7, 13, 0, -13, 29, 0, 8, Cedar);
        Beam(-13, 28, 0, 9, 47, -2, 7, Cedar);
        Beam(1, 40, 0, -19, 46, 3, 5, Cedar);
        Bud(-19, 43, 3, 17, 12, 11, Pine);
        Bud(12, 44, -3, 19, 14, 14, Leaf);
        Bud(3, 54, -3, 13, 9, 10, Pine);
    }

    internal void Aloe()
    {
        M10Aloe();
        Pot(21, 24, Lake);
        for (int i = 0; i < 9; i++)
        {
            float a = i * Mathf.Tau / 9, reach = i % 2 == 0 ? 23 : 18;
            Blade(0, 24, 0, reach * Mathf.Cos(a), i % 2 == 0 ? 46 : 59, reach * Mathf.Sin(a), 5, i % 2 == 0 ? Sage : Pine);
        }
    }

    internal void Sunflower()
    {
        M10Sunflower();
        Pot(16, 25, Iron);
        Beam(0, 25, 0, 0, 86, 0, 3, Leaf);
        Blade(0, 44, 0, -18, 54, 4, 5, Leaf);
        Blade(0, 60, 0, 16, 69, -5, 5, Pine);
        for (int i = 0; i < 9; i++)
        {
            float a = i * Mathf.Tau / 9;
            Disc(10 * Mathf.Cos(a), 85 + 10 * Mathf.Sin(a), -2, 6, 3, Gold, 6);
        }
        Disc(0, 85, 0, 8, 4, Cedar, 10);
    }

    internal void MushroomLog()
    {
        M10MushroomLog();
        Bud(-7, 0, -4, 22, 11, 17, Pine);
        for (int i = 0; i < 3; i++)
        {
            int x = -12 + i * 10, z = i % 2 == 0 ? -2 : 8, h = 10 + i * 3;
            Turn(x, 28, z, h, 3, 3, Paper, 7);
            Turn(x, 28 + h, z, 7, 8 + i, 1, i == 1 ? Gold : Coral, 8);
        }
    }

    internal void Topiary()
    {
        M10Topiary();
        Pot(23, 31, Paper);
        Turn(0, 31, 0, 71, 4, 3, Cedar, 7);
        Bud(0, 46, 0, 26, 39, 26, Pine);
        Bud(0, 91, 0, 19, 32, 19, Leaf);
    }

    internal void ReedBowl()
    {
        M10ReedBowl();
        Turn(0, 0, 0, 16, 18, 31, Iron);
        Turn(0, 16, 0, 2, 29, 29, Lake);
        for (int i = 0; i < 5; i++)
        {
            int x = (i - 2) * 6, z = (i % 2) * 11 - 5, h = 38 + i % 3 * 9;
            Beam(x, 18, z, x + 3, h, z, 2, Leaf);
            Bud(x + 3, h - 1, z, 3, 12, 3, Cedar);
            Blade(x, 18, z, x - 9, h + 2, z + 4, 2, Pine);
        }
    }

    // 灯具地毯
    internal void ConeLamp()
    {
        M10ConeLamp();
        Stand(97, 21, Gold);
        Turn(0, 97, 0, 26, 27, 8, Pine, 12);
        Turn(0, 96, 0, 2, 26, 26, Paper, 12);
        Turn(0, 123, 0, 3, 5, 5, Gold);
    }

    internal void PaperLantern()
    {
        M10PaperLantern();
        Turn(0, 0, 0, 6, 17, 15, Cedar, 8);
        Turn(0, 6, 0, 8, 11, 11, Ink, 8);
        Turn(0, 14, 0, 13, 12, 23, Paper, 8);
        for (int i = 0; i < 4; i++)
        {
            Turn(0, 27 + i * 9, 0, 8, 23, 23, Paper, 8);
            Turn(0, 35 + i * 9, 0, 1, 23, 23, Oak, 8);
        }
        Turn(0, 63, 0, 13, 23, 12, Paper, 8);
        Turn(0, 76, 0, 4, 12, 12, Cedar, 8);
    }

    internal void TripodLamp()
    {
        M10TripodLamp();
        for (int i = 0; i < 3; i++)
        {
            float a = i * Mathf.Tau / 3, x = 27 * Mathf.Cos(a), z = 27 * Mathf.Sin(a);
            Turn(x, 0, z, 4, 4, 4, Ink, 6);
            Beam(x, 3, z, 0, 71, 0, 4, Oak);
        }
        Beam(0, 70, 0, 0, 89, 0, 5, Iron);
        Disc(0, 96, -18, 16, 31, Iron, 10);
        Disc(0, 96, 13, 17, 6, Gold, 10);
        Disc(0, 96, 19, 14, 2, Paper, 10);
    }

    internal void Beacon()
    {
        M10Beacon();
        Turn(0, 0, 0, 7, 21, 20, Iron, 8);
        Turn(0, 7, 0, 24, 17, 13, Paper, 8);
        Turn(0, 31, 0, 20, 13, 10, Rust, 8);
        Turn(0, 51, 0, 4, 15, 15, Iron, 8);
        Turn(0, 55, 0, 17, 9, 9, Gold, 8);
        foreach (int sx in Signs)
            foreach (int sz in Signs) Box(sx * 7, 55, sz * 7, 2, 17, 2, Iron);
        Turn(0, 72, 0, 10, 15, 2, Rust, 8);
    }

    internal void StripedMat()
    {
        M10StripedMat();
        Box(0, 0, 0, 80, 1, 49, Cedar);
        for (int i = 0; i < 5; i++) Box(0, 1, (i - 2) * 8, 73, 0.35f, 3, i == 2 ? Gold : Pine);
    }

    internal void CheckerMat()
    {
        M10CheckerMat();
        Box(0, 0, 0, 72, 1, 72, Cedar);
        Box(0, 1, 0, 64, 0.4f, 64, Paper);
        for (int row = 0; row < 4; row++)
            for (int col = 0; col < 4; col++)
                if ((row + col) % 2 == 0) Box(-24 + col * 16, 1.4f, -24 + row * 16, 16, 0.25f, 16, Pine);
    }

    internal void RoundRug()
    {
        M10RoundRug();
        Turn(0, 0, 0, 1.2f, 40, 40, Rust, 16);
        Turn(0, 1.2f, 0, 0.3f, 33, 33, Paper, 16);
        Turn(0, 1.5f, 0, 0.3f, 27, 27, Lake, 16);
        Turn(0, 1.8f, 0, 0.3f, 14, 14, Gold, 8);
    }

    internal void FringeRunner()
    {
        M10FringeRunner();
        Box(0, 0, 0, 42, 1.2f, 74, Pine);
        foreach (int sz in Signs)
        {
            for (int i = 0; i < 8; i++) Box(-18 + i * 5, 0, sz * 38, 2, 0.8f, 6, Paper);
            Box(0, 1.2f, sz * 27, 38, 0.4f, 4, Sage);
        }
        for (int i = -1; i <= 1; i++) Turn(0, 1.2f, i * 13, 0.5f, 6, 6, Gold, 4);
    }

    // 陈列摆件
    internal void Trophy()
    {
        M10Trophy();
        Box(0, 0, 0, 41, 12, 33, Cedar);
        Box(0, 3, 17, 23, 6, 2, Gold);
        Turn(0, 12, 0, 5, 12, 7, Gold);
        Turn(0, 17, 0, 14, 5, 5, Gold);
        Turn(0, 31, 0, 20, 6, 18, Gold);
        Turn(0, 51, 0, 3, 18, 18, Gold);
        Turn(0, 54, 0, 0.5f, 15, 15, Cedar);
        foreach (int sx in Signs)
        {
            Beam(sx * 14, 49, 0, sx * 24, 49, 0, 3, Gold);
            Beam(sx * 24, 49, 0, sx * 21, 37, 0, 3, Gold);
            Beam(sx * 21, 37, 0, sx * 10, 38, 0, 3, Gold);
        }
    }

    internal void PixelHeart()
    {
        Box(0,0,0,47,5,30,Ink);
        Box(0,5,0,39,12,22,Plum);
        for(int i=0;i<4;i++)Box(-12+i*8,8,12,5,4,2,i==3?Gold:Rust);
        Box(0,17,0,45,3,28,Iron);
        M10Raised(20).M10PixelHeartDisplay();
    }

    private void M10PixelHeartDisplay()
    {
        M10PixelHeart();
        Box(0, 0, 0, 44, 7, 27, Plum);
        Box(0, 7, 0, 4, 12, 4, Gold);
        int[] widths = { 8, 24, 40, 56, 56 };
        for (int i = 0; i < widths.Length; i++) Box(0, 19 + i * 8, 0, widths[i], 8, 10, Coral);
        foreach (int sx in Signs) Box(sx * 16, 59, 0, 16, 8, 10, Coral);
        Box(-16, 49, 5, 8, 6, 1, Paper);
    }

    internal void Rocket()
    {
        M10Rocket();
        Turn(0, 0, 0, 5, 23, 22, Iron);
        Turn(0, 5, 0, 12, 9, 7, Gold);
        Turn(0, 17, 0, 36, 9, 11, Paper, 8);
        Turn(0, 53, 0, 20, 11, 0, Coral, 8);
        Disc(0, 43, 9, 5, 2, Lake, 8);
        for (int i = 0; i < 3; i++)
        {
            float a = i * Mathf.Tau / 3, x = Mathf.Cos(a), z = Mathf.Sin(a);
            Beam(7 * x, 34, 7 * z, 18 * x, 10, 18 * z, 5, Coral);
        }
    }

    internal void Globe()
    {
        M10Globe();
        Stand(25, 18, Cedar);
        Beam(0, 25, 0, -17, 30, 0, 4, Gold);
        Beam(-17, 30, 0, -27, 46, 0, 4, Gold);
        Beam(-27, 46, 0, -24, 62, 0, 4, Gold);
        Beam(-24, 62, 0, -8, 76, 0, 4, Gold);
        Beam(-8, 76, 0, 9, 72, 0, 4, Gold);
        Vector3 center = new(0, 51, 0), u = Vector3.Right, v = Vector3.Back;
        for (int i = 0; i < 6; i++)
        {
            float a = i * Mathf.Pi / 6, b = (i + 1) * Mathf.Pi / 6;
            Rings(center - Vector3.Up * (22 * Mathf.Cos(a)), center - Vector3.Up * (22 * Mathf.Cos(b)),
                u, v, 22 * Mathf.Sin(a), 22 * Mathf.Sin(b), i == 0 || i == 5 ? Mint : Lake, 12);
        }
        Disc(-8, 55, 19, 6, 2, Leaf, 5);
        Disc(6, 46, 20, 5, 2, Sage, 6);
    }

    internal void PaperBoat()
    {
        foreach(int side in Signs) {
            Beam(side*24,2,-12,side*17,34,9,4,Cedar);
            Beam(side*24,2,12,side*17,34,-9,4,Cedar);
        }
        Beam(-22,15,0,22,15,0,3,Gold);
        Box(0,32,0,61,4,36,Oak);
        M10Raised(36).M10PaperBoatDisplay();
    }

    private void M10PaperBoatDisplay()
    {
        M10PaperBoat();
        Box(0, 0, 0, 62, 6, 37, Pine);
        Vector3[] hull = { new(-20, 6, 0), new(0, 6, -5), new(20, 6, 0), new(0, 6, 5) };
        Vector3[] rim = { new(-30, 22, 0), new(0, 15, -12), new(30, 22, 0), new(0, 15, 12) };
        Loft(hull, rim, Paper);
        Vector3[] fold = { new(-13, 17, 0), new(0, 16, -7), new(13, 17, 0), new(0, 16, 7) };
        Vector3 tip = new(0, 34, 0);
        Loft(fold, new[] { tip, tip, tip, tip }, Oak);
    }

    internal void CatFigure()
    {
        Turn(0,0,0,4,25,25,Ink,8);
        Turn(0,4,0,25,17,19,Rust,8);
        Turn(0,29,0,6,25,24,Oak,8);
        M10Raised(35).M10CatFigureDisplay();
    }

    private void M10CatFigureDisplay()
    {
        M10CatFigure();
        Bud(0, 0, 0, 16, 26, 14, Paper);
        Bud(0, 23, 0, 15, 22, 13, Paper);
        foreach (int sx in Signs)
        {
            Turn(sx * 9, 40, 0, 10, 6, 0, Rust, 3);
            Box(sx * 6, 34, 12, 4, 2, 2, Ink);
        }
        Box(0, 31, 13, 3, 2, 2, Coral);
        Turn(0, 23, 0, 3, 11, 11, Coral);
        Disc(0, 22, 12, 3, 2, Gold);
        Beam(12, 13, 1, 19, 29, 3, 7, Paper);
        Bud(19, 27, 3, 5, 9, 5, Paper);
    }

    internal void MountainDiorama()
    {
        Box(0,0,0,60,4,38,Ink);
        Box(0,4,0,55,28,33,Cedar);
        Box(0,13,17,31,11,2,Oak);
        Box(0,32,0,66,5,42,Iron);
        M10Raised(37).M10MountainDioramaDisplay();
    }

    private void M10MountainDioramaDisplay()
    {
        M10MountainDiorama();
        Box(0, 0, 0, 70, 6, 45, Cedar);
        Box(0, 6, 0, 65, 2, 40, Pine);
        Turn(-10, 8, -1, 26, 22, 8, Sage, 5);
        Turn(-10, 34, -1, 15, 8, 0, Paper, 5);
        Turn(15, 8, 3, 18, 14, 5, Iron, 5);
        Turn(15, 26, 3, 10, 5, 0, Mint, 5);
    }

    internal void FilmSlate()
    {
        foreach(int side in Signs) {
            Beam(side*24,1,-9,side*16,29,4,3,Iron);
            Beam(side*24,1,9,side*16,29,-4,3,Iron);
        }
        Box(0,27,0,54,4,25,Cedar);
        M10Raised(31).M10FilmSlateDisplay();
    }

    private void M10FilmSlateDisplay()
    {
        M10FilmSlate();
        Box(0, 0, 0, 53, 4, 25, Cedar);
        Box(0, 4, 0, 46, 34, 5, Ink);
        Box(0, 37, 0, 47, 5, 5, Paper);
        Beam(-21, 40, 0, 22, 54, 0, 5, Ink);
        for (int i = 0; i < 4; i++)
        {
            int x = -18 + 10 * i;
            Box(x, 37, 3, 5, 5, 1, Ink);
            Beam(x, 41 + i * 3.25f, 3, x + 4, 42.3f + i * 3.25f, 3, 3, Paper);
        }
        Box(0, 25, 3, 35, 2, 1, Paper);
        Box(-8, 16, 3, 19, 2, 1, Sage);
    }

    // 门厅收纳
    internal void Crate()
    {
        M10Crate();
        Box(0, 0, 0, 57, 4, 44, Cedar);
        foreach (int sx in Signs)
            foreach (int sz in Signs) Box(sx * 25, 4, sz * 18, 4, 29, 4, Cedar);
        for (int i = 0; i < 3; i++)
            foreach (int side in Signs)
            {
                Box(0, 5 + i * 10, side * 21, 57, 7, 2, Oak);
                Box(side * 28, 5 + i * 10, 0, 2, 7, 44, Oak);
            }
    }

    internal void Suitcases()
    {
        M10Suitcases();
        for (int i = 0; i < 3; i++)
        {
            int x = i % 2 == 0 ? -2 : 3, y = i * 16, w = 62 - i * 7, d = 42 - i * 4;
            Box(x, y, 0, w, 16, d, i == 0 ? Rust : i == 1 ? Pine : Oak);
            foreach (int sx in Signs) Box(x + sx * w / 4, y + 0.1f, 0, 3, 15.9f, d + 1, Gold);
            Box(x, y + 7, d / 2 + 1, 11, 4, 3, Ink);
        }
    }

    internal void UmbrellaStand()
    {
        M10UmbrellaStand();
        Turn(0, 0, 0, 30, 14, 17, Iron, 8);
        Turn(0, 30, 0, 4, 18, 18, Gold, 8);
        Turn(0, 34, 0, 1, 15, 15, Ink, 8);
        for (int i = 0; i < 3; i++)
        {
            int x = (i - 1) * 8, z = (i % 2) * 9 - 4, h = 20 + i * 4;
            Turn(x, 35, z, h, 3, 6, Accents[i], 6);
            Beam(x, 35 + h, z, x, 44 + h, z, 2, Cedar);
            Beam(x, 44 + h, z, x + 4, 44 + h, z, 2, Cedar);
            Beam(x + 4, 44 + h, z, x + 4, 41 + h, z, 2, Cedar);
        }
    }

    internal void CoatTree()
    {
        M10CoatTree();
        Stand(122, 23, Cedar);
        for (int i = 0; i < 5; i++)
        {
            float a = i * Mathf.Tau / 5, x = 21 * Mathf.Cos(a), z = 21 * Mathf.Sin(a);
            int y = 87 + i % 2 * 16;
            Beam(0, y, 0, x, y + 14, z, 4, Oak);
            Bud(x, y + 12, z, 3, 5, 3, Gold);
        }
    }

    internal void RecordBin()
    {
        M10RecordBin();
        Box(0, 0, 0, 56, 6, 49, Cedar);
        foreach (int sx in Signs) Box(sx * 26, 6, 0, 4, 28, 49, Oak);
        Box(0, 6, -23, 52, 33, 3, Cedar);
        Box(0, 6, 23, 52, 19, 3, Pine);
        for (int i = 0; i < 4; i++)
        {
            int z = -15 + i * 9;
            Box(-3 + i, 6, z, 36, 38 - i * 2, 3, Accents[i]);
        }
        Disc(0, 31, 14, 6, 1, Paper);
    }

    internal void Parcels()
    {
        M10Parcels();
        Box(0, 0, 0, 59, 29, 43, Oak);
        Box(-6, 0, 0, 6, 29.5f, 44, Paper);
        Box(5, 29.5f, -2, 38, 22, 31, Cedar);
        Box(10, 29.5f, -2, 4, 22.5f, 32, Paper);
        Box(-5, 38, 14, 12, 8, 1, Paper);
    }

    internal void StepStool()
    {
        M10StepStool();
        foreach (int sx in Signs)
        {
            Box(sx * 22, 0, 0, 5, 20, 43, Cedar);
            Box(sx * 22, 20, -10, 5, 19, 22, Cedar);
        }
        Box(0, 20, 10, 53, 4, 23, Oak);
        Box(0, 39, -11, 53, 4, 25, Oak);
        Box(0, 7, -17, 45, 5, 4, Cedar);
    }

    internal void FoldingScreen()
    {
        M10FoldingScreen();
        for (int i = 0; i < 3; i++)
        {
            int x = (i - 1) * 23, tilt = i == 1 ? -1 : 1;
            Vector3 c = new(x, 5, 0), u = new(11.5f, 0, tilt * 6), v = new(0, 0, 2);
            var rise = Vector3.Up * 94;
            Loft(Corners(c, u, v), Corners(c + rise, u, v), Cedar);
            var front = Vector3.Back * 2;
            Loft(Corners(c + front + Vector3.Up * 4, u * 0.83f, v * 0.1f),
                Corners(c + front + Vector3.Up * 90, u * 0.83f, v * 0.1f), i == 1 ? Mint : Sage);
            for (int j = 0; j < 3; j++)
                Beam(x - 10, 27 + 23 * j, -tilt * 5 + 2, x + 10, 27 + 23 * j, tilt * 5 + 2, 2, Pine);
        }
        foreach (int sx in Signs) Box(sx * 34, 0, sx * 6, 4, 7, 7, Cedar);
    }
}
