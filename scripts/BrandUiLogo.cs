using Godot;
using System.Collections.Generic;

public partial class GameManager
{
    // A single resolution serves both the row and the profile. Cache only requested marks.
    private readonly Dictionary<uint, Texture2D> _brandMarks = new();
    private readonly Queue<uint> _brandMarkOrder = new();

    private Texture2D BrandMark(CompanyBrand brand)
    {
        uint seed = brand.LogoSeed;
        if (_brandMarks.TryGetValue(seed, out var cached)) return cached;
        var design = brand.Logo;
        string shape = design.Mark switch
        {
            0 => "M4 17L10 6L13 11L10 17Z M12 17L15 11L19 17Z",
            1 => "M5 6H15L12 10H9V18H5Z M11 12H19L16 16H11Z",
            2 => "M5 12Q5 5 14 5V9Q9 9 9 12T14 15V19Q5 19 5 12Z M12 12L19 9V15Z",
            3 => "M5 7L11 10V19L5 16Z M13 10L19 7V16L13 19Z",
            4 => "M4 16L9 7L12 12L15 7L20 16H16L15 14L12 19L9 14L8 16Z",
            5 => "M6 5H10V14H19V18H6Z M12 9H16V12H12Z",
            6 => "M5 13L13 5V10L5 18Z M11 15L19 7V12L11 20Z",
            _ => "M5 7H10V12H5Z M12 12H19V17H12Z M5 14H10V19H5Z"
        };
        int radius = 2 + design.Shape * 2;
        int rotation = design.Pattern * 90;
        string svg = $"<svg xmlns='http://www.w3.org/2000/svg' width='96' height='96' viewBox='0 0 24 24'>" +
            $"<rect width='24' height='24' rx='{radius}' fill='#{design.BackgroundRgb:X6}'/><g transform='rotate({rotation} 12 12)'>" +
            $"<path d='{shape}' fill='#{design.ForegroundRgb:X6}'/><circle cx='17' cy='6' r='2' fill='#{design.AccentRgb:X6}'/></g></svg>";
        using var image = new Image();
        if (image.LoadSvgFromString(svg) != Error.Ok) return null;
        image.GenerateMipmaps();
        var texture = ImageTexture.CreateFromImage(image);
        if (_brandMarks.Count >= 256) _brandMarks.Remove(_brandMarkOrder.Dequeue());
        _brandMarkOrder.Enqueue(seed);
        return _brandMarks[seed] = texture;
    }
    private TextureRect BrandIcon(CompanyBrand brand, float size) => new()
    {
        Name = "CompanyBrandLogo", Texture = BrandMark(brand), CustomMinimumSize = new(size, size),
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
        TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps, SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        MouseFilter = Control.MouseFilterEnum.Ignore
    };
}
