using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

internal partial class WorldMapCanvas : Control
{
    internal readonly record struct Reading(Color Fill, bool Hatch, string Number, string Tooltip);
    internal Dictionary<string, Reading> Readings = new();
    internal Action<string> Pick;
    internal string Selected;
    private string hover;
    private Vector2 press, panStart, pointer, pan;
    private bool pressed, dragging;
    private float zoom = 1;
    private static readonly Vector2 Extent = new(2400, 1000);
    private static readonly Color Gold = new("ffce65");
    private readonly Dictionary<string, Rect2> labels = new();
    private readonly StyleBoxFlat chip = new() { BgColor = new Color("0b2536e8") };
    private readonly StyleBoxFlat tip = new() { BgColor = new Color("061925fa"), BorderColor = new Color("88b3bf") };
    private sealed class Atlas
    {
        internal readonly WorldMapGeometry Geometry = WorldMapGeometry.Load();
        internal readonly Dictionary<string, WorldMapGeometry.Region> Shapes;
        internal readonly ImageTexture Mask;
        internal readonly Vector2[][] Lines;
        internal Atlas()
        {
            Shapes = Geometry.Regions.ToDictionary(r => r.Id);
            using var ids = Geometry.CreateRegionIdImage();
            Mask = ImageTexture.CreateFromImage(ids);
            Lines = Geometry.Coastlines.Select(line => line.Select(p => p * Extent).ToArray()).ToArray();
        }
    }
    private TextureRect surface;
    private Control overlay, coast;
    private ShaderMaterial shader;
    // Read categorical pixels before interpolation: IDs never blend into a third region.
    private const string Paint = @"shader_type canvas_item;
        uniform vec4 palette[17];
        uniform int picked;
        uniform int hovered;
        int at_id(sampler2D tex, ivec2 p) {
            return int(round(texelFetch(tex,clamp(p,ivec2(0),textureSize(tex,0)-ivec2(1)),0).r*255.0));
        }
        vec4 fill_id(int id, float stripe) {
            vec4 c = palette[id];
            if(id==0) return vec4(0.0);
            if(c.a<0.9) c.rgb *= stripe;
            return vec4(c.rgb,1.0);
        }
        void fragment(){
            vec2 p = UV / TEXTURE_PIXEL_SIZE - 0.5;
            vec2 step_px = max(fwidth(p), vec2(0.001));
            ivec2 i = ivec2(floor(p));
            vec2 f = smoothstep(vec2(0.05),vec2(0.95),fract(p));
            int a = at_id(TEXTURE,i);
            int b = at_id(TEXTURE,i+ivec2(1,0));
            int c = at_id(TEXTURE,i+ivec2(0,1));
            int d = at_id(TEXTURE,i+ivec2(1,1));
            float stripe = 1.0 - 0.21 * smoothstep(4.0,5.5,mod(FRAGCOORD.x+FRAGCOORD.y,8.0));
            vec4 col=mix(mix(fill_id(a,stripe),fill_id(b,stripe),f.x),mix(fill_id(c,stripe),fill_id(d,stripe),f.x),f.y);
            col.rgb /= max(col.a,0.001);
            if(a!=b || a!=c || a!=d){
                bool gold = picked>0 && (a==picked || b==picked || c==picked || d==picked);
                bool focus = hovered>0 && (a==hovered || b==hovered || c==hovered || d==hovered);
                float border=1.0-abs(2.0*((1.0-f.x)*(1.0-f.y)+float(b==a)*f.x*(1.0-f.y)+float(c==a)*(1.0-f.x)*f.y+float(d==a)*f.x*f.y)-1.0);
                if(gold || focus){
                    vec3 edge = gold ? vec3(1.0,0.76,0.26) : vec3(0.12,0.72,0.88);
                    col = mix(col,vec4(edge,1.0),0.65+0.35*border);
                }
            }
            // Compare neighbouring land IDs at screen scale, even when a pixel spans several texels.
            if(col.a > 0.5){
                vec2 q = p + 0.5;
                vec2 span = step_px * 0.85;
                int mid = at_id(TEXTURE,ivec2(floor(q)));
                int west = at_id(TEXTURE,ivec2(floor(q-vec2(span.x,0.0))));
                int east = at_id(TEXTURE,ivec2(floor(q+vec2(span.x,0.0))));
                int north = at_id(TEXTURE,ivec2(floor(q-vec2(0.0,span.y))));
                int south = at_id(TEXTURE,ivec2(floor(q+vec2(0.0,span.y))));
                bool divide = mid>0 && ((west>0 && west!=mid) || (east>0 && east!=mid) ||
                    (north>0 && north!=mid) || (south>0 && south!=mid));
                if(divide){
                    bool selected_edge = picked>0 && (mid==picked || west==picked || east==picked || north==picked || south==picked);
                    bool hover_edge = hovered>0 && (mid==hovered || west==hovered || east==hovered || north==hovered || south==hovered);
                    vec3 line = selected_edge ? vec3(1.0,0.76,0.26) : (hover_edge ? vec3(0.12,0.72,0.88) : vec3(0.10,0.25,0.31));
                    col.rgb = mix(col.rgb,line,selected_edge || hover_edge ? 0.96 : 0.58);
                }
            }
            COLOR=col;
        }";

    internal void PaintRows()
    {
        if (atlas == null || shader == null) return;
        var palette = new Color[17];
        for (int i = 0; i < atlas.Geometry.Regions.Count; i++)
        {
            var id = atlas.Geometry.Regions[i].Id;
            palette[i + 1] = Readings.TryGetValue(id, out var r) ? new Color(r.Fill, r.Hatch ? .5f : 1f) : new Color("d4dadd80");
        }
        shader.SetShaderParameter("palette", palette);
        overlay.QueueRedraw();
        QueueRedraw();
    }
    private static Atlas shared;
    private Atlas atlas;
    private GradientTexture2D ocean;
    private float Factor => Mathf.Max(.001f, Mathf.Min((Size.X - 24) / Extent.X, (Size.Y - 48) / Extent.Y)) * zoom;
    private Vector2 Origin => (Size - Extent * Factor) / 2 + pan + new Vector2(0, 12);
    private Vector2 Screen(Vector2 uv) => Origin + uv * Extent * Factor;
    private Vector2 Uv(Vector2 at) => (at - Origin) / (Extent * Factor);

    public override void _Ready()
    {
        ClipContents = true;
        LayoutDirection = LayoutDirectionEnum.Ltr;
        FocusMode = FocusModeEnum.All;
        chip.SetCornerRadiusAll(6);
        tip.SetCornerRadiusAll(7);
        tip.SetBorderWidthAll(1);
        ocean = new GradientTexture2D { Width = 512, Height = 256, Fill = GradientTexture2D.FillEnum.Radial,
            FillFrom = new(.47f, .45f), FillTo = new(1, 1),
            Gradient = new Gradient { Colors = [new Color("174860"), new Color("071c30")] } };
        try { atlas = shared ??= new Atlas(); }
        catch (Exception ex) { GD.PushError(ex.Message); }
        if (atlas != null)
        {
            shader = new ShaderMaterial { Shader = new Shader { Code = Paint } };
            surface = new TextureRect { Texture = atlas.Mask, Material = shader, MouseFilter = MouseFilterEnum.Ignore,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, TextureFilter = TextureFilterEnum.Nearest };
            AddChild(surface);
            coast = new Control { MouseFilter = MouseFilterEnum.Ignore };
            AddChild(coast);
            coast.Draw += () =>
            {
                foreach (var line in atlas.Lines)
                    if (line.Length > 1) coast.DrawPolyline(line, new Color("c0e4e7aa"), .85f / Factor, true);
            };
            overlay = new Control { MouseFilter = MouseFilterEnum.Ignore };
            AddChild(overlay);
            overlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            overlay.Draw += DrawOverlay;
            PaintRows();
        }
        Resized += ClampView;
        FocusEntered += QueueRedraw;
        FocusExited += QueueRedraw;
        MouseExited += () => { hover = null; QueueRedraw(); };
    }

    private void ClampView()
    {
        var room = ((Extent * Factor - Size) / 2 + new Vector2(36, 52)).Max(Vector2.Zero);
        pan = pan.Clamp(-room, room);
        labels.Clear();
        hover = null;
        QueueRedraw();
    }

    internal void ResetView() { zoom = 1; pan = Vector2.Zero; ClampView(); }
    internal void Zoom(float ratio) => ZoomAt(Size / 2, ratio);
    private void ZoomAt(Vector2 at, float ratio)
    {
        var uv = Uv(at);
        zoom = Mathf.Clamp(zoom * ratio, 1, 8);
        pan += at - Screen(uv);
        if (zoom == 1) pan = Vector2.Zero;
        ClampView();
    }
    internal void Locate(string id)
    {
        if (atlas == null || id == null || !atlas.Shapes.TryGetValue(id, out var shape)) return;
        zoom = Mathf.Max(2.5f, zoom);
        pan += Size / 2 - Screen(shape.Anchor);
        ClampView();
    }

    private string Hit(Vector2 at)
    {
        if (atlas == null) return null;
        foreach (var pair in labels) if (pair.Value.HasPoint(at)) return pair.Key;
        foreach (var pair in atlas.Shapes)
            if (at.DistanceSquaredTo(Screen(pair.Value.Anchor)) <= 144) return pair.Key;
        var uv = Uv(at);
        return new Rect2(Vector2.Zero, Vector2.One).HasPoint(uv) ? atlas.Geometry.HitTest(uv) : null;
    }

    public override void _GuiInput(InputEvent input)
    {
        if (input is InputEventMouseMotion move)
        {
            pointer = move.Position;
            if (pressed && (dragging || press.DistanceSquaredTo(pointer) >= 16))
            {
                dragging = true;
                pan = panStart + pointer - press;
                ClampView();
            }
            else
            {
                string id = Hit(pointer);
                if (id != hover || id != null) QueueRedraw();
                hover = id;
            }
            MouseDefaultCursorShape = dragging ? CursorShape.Drag : hover == null ? CursorShape.Arrow : CursorShape.PointingHand;
        }
        if (input is InputEventMouseButton button)
        {
            if (button.Pressed && button.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown)
            {
                ZoomAt(button.Position, button.ButtonIndex == MouseButton.WheelUp ? 1.22f : 1 / 1.22f);
                AcceptEvent();
            }
            if (button.ButtonIndex != MouseButton.Left) return;
            if (button.Pressed)
            {
                GrabFocus();
                press = button.Position;
                panStart = pan;
                pressed = !button.DoubleClick;
                if (button.DoubleClick && Hit(press) is string id) { Pick?.Invoke(id); Locate(id); }
            }
            else
            {
                if (pressed && !dragging) Pick?.Invoke(Hit(button.Position));
                pressed = dragging = false;
            }
            AcceptEvent();
        }
        if (input is InputEventKey { Pressed: true } key && HasFocus())
        {
            switch (key.Keycode)
            {
                case Key.Home: ResetView(); break;
                case Key.Enter: Locate(Selected); break;
                case Key.Plus: case Key.Equal: Zoom(1.25f); break;
                case Key.Minus: Zoom(.8f); break;
                case Key.Left: case Key.Right:
                    var ids = EconomicRegionCatalog.ActiveIds.ToArray();
                    int i = Array.IndexOf(ids, Selected);
                    string next = ids[i < 0 ? 0 : (i + (key.Keycode == Key.Left ? -1 : 1) + ids.Length) % ids.Length];
                    Pick?.Invoke(next);
                    Locate(next);
                    break;
                default: return;
            }
            AcceptEvent();
        }
    }

    public override void _Draw()
    {
        if (Size.X < 1 || Size.Y < 1) return;
        DrawTextureRect(ocean, new Rect2(Vector2.Zero, Size), false);
        if (atlas == null)
        {
            DrawString(GetThemeFont("font", "Label"), new(0, Size.Y / 2), Loc.Tr("world_map.unavailable"), HorizontalAlignment.Center, Size.X);
            return;
        }
        surface.Position = Origin;
        surface.Size = Extent * Factor;
        coast.Position = Origin;
        if (coast.Scale.X != Factor)
        {
            coast.Scale = Vector2.One * Factor;
            coast.QueueRedraw();
        }
        int Id(string id)
        {
            if (id != null)
                for (int i = 0; i < atlas.Geometry.Regions.Count; i++)
                    if (atlas.Geometry.Regions[i].Id == id) return i + 1;
            return 0;
        }
        shader.SetShaderParameter("picked", Id(Selected));
        shader.SetShaderParameter("hovered", Id(hover));
        overlay.QueueRedraw();
    }

    private void DrawOverlay()
    {
        if (Size.X < 80 || Size.Y < 70) return;
        var font = GetThemeFont("font", "Label");
        var bounds = new Rect2(5, 42, Size.X - 10, Size.Y - 47);
        labels.Clear();
        foreach (var region in atlas.Geometry.Regions.OrderBy(r => r.Id == Selected ? 0 : r.Id == hover ? 1 : 2))
        {
            if (!Readings.TryGetValue(region.Id, out var r)) continue;
            bool selected = region.Id == Selected;
            var center = Screen(region.Anchor);
            if (!bounds.HasPoint(center)) continue;
            var text = r.Number;
            if (text.Length == 0 && !selected && region.Id != hover)
            {
                overlay.DrawCircle(center, 3, new Color("203e50"), true, -1, true);
                continue;
            }
            if (text.Length == 0) text = "—";
            var size = new Vector2(font.GetStringSize(text, fontSize: 13).X + 14, 24);
            foreach (var offset in Offsets)
            {
                var box = new Rect2(center + offset * size - size / 2, size);
                if (!bounds.Encloses(box) || labels.Values.Any(old => old.Grow(3).Intersects(box))) continue;
                if (offset != Vector2.Zero)
                {
                    overlay.DrawLine(center, box.GetCenter(), new Color("163849"), 1.8f, true);
                    overlay.DrawCircle(center, 3, new Color("163849"), true, -1, true);
                }
                labels[region.Id] = box;
                overlay.DrawStyleBox(chip, box);
                if (selected) overlay.DrawRect(box, Gold, false, 1.5f);
                overlay.DrawString(font, box.Position + new Vector2(0, 17), text, HorizontalAlignment.Center, size.X, 13, selected ? Gold : Colors.White);
                break;
            }
        }
        if (HasFocus()) overlay.DrawRect(new Rect2(Vector2.Zero, Size).Grow(-1), Gold, false, 1);
        if (hover == null || !Readings.TryGetValue(hover, out var info)) return;
        var lines = info.Tooltip.Split('\n');
        var dim = new Vector2(Mathf.Min(Size.X - 12, lines.Max(l => font.GetStringSize(l, fontSize: 14).X) + 26), lines.Length * 21 + 14);
        Vector2 pos = pointer + new Vector2(16, 18);
        if (pos.X + dim.X > Size.X) pos.X = pointer.X - dim.X - 16;
        if (pos.Y + dim.Y > Size.Y) pos.Y = pointer.Y - dim.Y - 16;
        var inset = new Vector2(6, 42);
        pos = pos.Clamp(inset, (Size - dim - new Vector2(6, 6)).Max(inset));
        overlay.DrawStyleBox(tip, new Rect2(pos, dim));
        for (int i = 0; i < lines.Length; i++)
            overlay.DrawString(font, pos + new Vector2(12, 22 + 21 * i), lines[i], HorizontalAlignment.Left, dim.X - 24, 14, i == 0 ? Gold : Colors.White);
    }

    private static readonly Vector2[] Offsets = [Vector2.Zero, new(0,-1.3f), new(0,1.3f), new(1,0), new(-1,0), new(1,1), new(-1,-1)];
}
