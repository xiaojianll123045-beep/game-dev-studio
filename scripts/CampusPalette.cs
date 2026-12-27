using Godot;
using System.Collections.Generic;

// All campus geometry samples the same small texture, including emissive glazing.
internal sealed class CampusPalette
{
    private const int Side = 64;
    private readonly Image _swatches = Image.CreateEmpty(Side, Side, false, Image.Format.Rgba8);
    private readonly Dictionary<uint, Color> _coordinates = new();
    private readonly ImageTexture _texture;
    private readonly Shader _shader = GD.Load<Shader>("res://scripts/campus_palette.gdshader");
    private bool _dirty;

    internal CampusPalette() => _texture = ImageTexture.CreateFromImage(_swatches);

    internal ShaderMaterial Material(float roughness, float metallic = 0)
    {
        var material = new ShaderMaterial { Shader = _shader };
        material.SetShaderParameter("palette", _texture);
        material.SetShaderParameter("surface_roughness", roughness);
        material.SetShaderParameter("surface_metallic", metallic);
        return material;
    }

    internal ShaderMaterial DisplayGlass()
    {
        var material = new ShaderMaterial { Shader = GD.Load<Shader>("res://scripts/campus_display_glass.gdshader") };
        material.SetShaderParameter("palette", _texture);
        return material;
    }

    internal void Paint(MultiMesh batch, int instance, Color tint)
    {
        uint key = tint.ToRgba32();
        if (!_coordinates.TryGetValue(key, out var uv))
        {
            int index = _coordinates.Count;
            // Procedural Mod colors beyond the atlas can still use ordinary instance tint.
            if (index == Side * Side)
            {
                batch.SetInstanceCustomData(instance, new Color(0, 0, 0, 0));
                batch.SetInstanceColor(instance, tint);
                return;
            }
            int x = index % Side, y = index / Side;
            _swatches.SetPixel(x, y, tint);
            uv = new Color((x + .5f) / Side, (y + .5f) / Side, 1, 1);
            _coordinates.Add(key, uv);
            _dirty = true;
        }
        batch.SetInstanceCustomData(instance, uv);
    }

    internal void Upload()
    {
        if (!_dirty) return;
        _texture.Update(_swatches);
        _dirty = false;
    }
}
