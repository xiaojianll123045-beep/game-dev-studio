using Godot;

internal static class StudioOsIdentity
{
    // A mirrored pixel emblem identifies the same studio system on the boot and task bars.
    internal static Texture2D Mark(string brand)
    {
        uint bits = 2166136261;
        foreach (char letter in brand) bits = unchecked((bits ^ letter) * 16777619);
        using var image = Image.CreateEmpty(24, 24, false, Image.Format.Rgba8);
        image.Fill(Colors.Transparent);
        for (int y = 0; y < 5; y++)
        {
            for (int x = 0; x < 3; x++)
            {
                if ((bits & (1u << (3 * y + x))) == 0 && !(x == 2 && y == 2)) continue;
                image.FillRect(new Rect2I(2 + 4 * x, 2 + 4 * y, 4, 4), Colors.White);
                image.FillRect(new Rect2I(2 + 4 * (4 - x), 2 + 4 * y, 4, 4), Colors.White);
            }
        }
        return ImageTexture.CreateFromImage(image);
    }
}
