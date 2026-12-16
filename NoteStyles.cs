using Microsoft.UI;
using Microsoft.UI.Xaml.Media;
using Color = Windows.UI.Color;

namespace iStick;

internal static class NoteStyles
{
    public static readonly Color Ink = Rgb(0x1F1F1F);

    public static readonly (string Name, Color Body, Color Header)[] Palette =
    [
        ("Yellow", Rgb(0xFFF8B8), Rgb(0xF6E27A)),
        ("Pink", Rgb(0xFFD3E4), Rgb(0xF4A6C6)),
        ("Blue", Rgb(0xCFE8FF), Rgb(0x92C5F0)),
        ("Green", Rgb(0xD7F5CC), Rgb(0x9ED88E)),
        ("White", Rgb(0xF7F7F7), Rgb(0xD8D8D8))
    ];

    public static Color Rgb(int rgb) => ColorHelper.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    public static SolidColorBrush Brush(Color color) => new(color);

    public static string Normalize(string? name) => Palette.Any(p => p.Name == name) ? name! : "Yellow";

    public static (Color Body, Color Header) Colors(string? name)
    {
        var entry = Palette.First(p => p.Name == Normalize(name));
        return (entry.Body, entry.Header);
    }

    public static Color Shade(Color color, double factor) => ColorHelper.FromArgb(
        255,
        (byte)Math.Clamp(color.R * factor, 0, 255),
        (byte)Math.Clamp(color.G * factor, 0, 255),
        (byte)Math.Clamp(color.B * factor, 0, 255));
}
