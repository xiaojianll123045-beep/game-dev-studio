using Godot;
using System;
using System.Collections.Generic;

/// <summary>从陈设原模型的有色三角面生成透明正投影。临时缓冲区只在第一次请求该陈设时使用。</summary>
internal sealed class OfficeFurnitureThumbnail
{
    private const int IconSize = 64;
    private const int SampleSize = IconSize * 2;
    private const int Margin = 3 * 2;

    // 相机在模型正面（+Z）略偏右，可以同时看到操作面板、侧面和桌面。
    private static readonly Vector3 TowardCamera = new Vector3(0.52f, 0.66f, 1f).Normalized();
    private static readonly Vector3 Right = Vector3.Up.Cross(TowardCamera).Normalized();
    private static readonly Vector3 Down = Right.Cross(TowardCamera);
    private static readonly Vector3 Light = new Vector3(-0.55f, 0.95f, 0.7f).Normalized();

    private readonly record struct Face(Vector3 A, Vector3 B, Vector3 C, Color Tint);
    private readonly List<Face> _faces = new();
    private Vector2 _min = new(float.PositiveInfinity, float.PositiveInfinity);
    private Vector2 _max = new(float.NegativeInfinity, float.NegativeInfinity);

    internal static Texture2D Render(Action<OfficeFurnitureModels> draw)
    {
        var preview = new OfficeFurnitureThumbnail();
        draw(new OfficeFurnitureModels(preview.CollectFace));
        var pixels = preview.Rasterize();
        using var image = Image.CreateFromData(SampleSize, SampleSize, false, Image.Format.Rgba8, pixels);
        // 先向透明像素扩散边缘的 RGB，缩小和按钮过滤时细枝、灯脚不会出现黑边。
        image.FixAlphaEdges();
        image.Resize(IconSize, IconSize, Image.Interpolation.Bilinear);
        return ImageTexture.CreateFromImage(image);
    }

    private Vector3 Project(Vector3 p)
    {
        var xy = new Vector2(Right.Dot(p), Down.Dot(p));
        _min = _min.Min(xy);
        _max = _max.Max(xy);
        return new Vector3(xy.X, xy.Y, TowardCamera.Dot(p));
    }

    private void CollectFace(Vector3 a, Vector3 b, Vector3 c, Vector3 normal, Color color)
    {
        if (normal.Dot(TowardCamera) <= 0) return;
        float light = 0.72f + 0.32f * Math.Max(0, normal.Dot(Light));
        _faces.Add(new Face(Project(a), Project(b), Project(c), new Color(color.R * light, color.G * light, color.B * light)));
    }

    private byte[] Rasterize()
    {
        var pixels = new byte[SampleSize * SampleSize * 4];
        if (_faces.Count == 0) return pixels;
        var depth = new float[SampleSize * SampleSize];
        Array.Fill(depth, float.NegativeInfinity);
        var extent = _max - _min;
        float scale = (SampleSize - 2 * Margin) / Math.Max(extent.X, extent.Y);
        var offset = Vector2.One * (SampleSize * 0.5f) - (_min + _max) * (0.5f * scale);
        Vector3 ToPixel(Vector3 v) => new(v.X * scale + offset.X, v.Y * scale + offset.Y, v.Z);

        foreach (var face in _faces)
            FillTriangle(ToPixel(face.A), ToPixel(face.B), ToPixel(face.C), face.Tint, depth, pixels);
        return pixels;
    }

    private static void FillTriangle(Vector3 a, Vector3 b, Vector3 c, Color tint, float[] depth, byte[] pixels)
    {
        var ab = b - a;
        var ac = c - a;
        float area = ab.X * ac.Y - ab.Y * ac.X;
        if (Math.Abs(area) < 0.0001f) return;
        float invArea = 1f / area;
        int left = Math.Max(0, Mathf.FloorToInt(Math.Min(a.X, Math.Min(b.X, c.X))));
        int right = Math.Min(SampleSize - 1, Mathf.CeilToInt(Math.Max(a.X, Math.Max(b.X, c.X))));
        int top = Math.Max(0, Mathf.FloorToInt(Math.Min(a.Y, Math.Min(b.Y, c.Y))));
        int bottom = Math.Min(SampleSize - 1, Mathf.CeilToInt(Math.Max(a.Y, Math.Max(b.Y, c.Y))));
        byte r = (byte)tint.R8, g = (byte)tint.G8, blue = (byte)tint.B8;

        for (int y = top; y <= bottom; y++)
        {
            float dy = y + 0.5f - a.Y;
            for (int x = left; x <= right; x++)
            {
                float dx = x + 0.5f - a.X;
                float wb = (dx * ac.Y - dy * ac.X) * invArea;
                float wc = (ab.X * dy - ab.Y * dx) * invArea;
                if (wb < 0 || wc < 0 || wb + wc > 1) continue;
                float z = a.Z + wb * ab.Z + wc * ac.Z;
                int i = y * SampleSize + x;
                if (z < depth[i]) continue;
                depth[i] = z;
                pixels[4 * i] = r;
                pixels[4 * i + 1] = g;
                pixels[4 * i + 2] = blue;
                pixels[4 * i + 3] = 255;
            }
        }
    }
}
