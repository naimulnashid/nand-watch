using NandWatch.Core.Naming;
using Windows.UI;

namespace NandWatch.App.Theme;

/// <summary>
/// An app's own colour as painted, Data Usage's: the stored colour's CIE L*
/// held inside the theme's band, its hue kept. Brand colours were chosen
/// against black, and several are near-white: white bars on a white card.
/// </summary>
public static class AppInk
{
    public static Color Of(IReadOnlyDictionary<string, string> map, string name)
    {
        var hex = AppColors.Of(map, name);
        return OnyxTheme.IsLight ? Clamp(hex, 0, 74) : Clamp(hex, 38, 100);
    }

    public static string Hex(Color c) => $"#{c.R:x2}{c.G:x2}{c.B:x2}";

    private static Color Clamp(string hex, double min, double max)
    {
        // An unreadable stored colour paints as Onyx's remainder grey.
        var other = OnyxTheme.SeriesOtherColor;
        if (!AppColors.TryParse(hex, out var rgb)) rgb = (other.R, other.G, other.B);
        var l = AppColors.Lightness(rgb);
        if (l >= min && l <= max) return Color.FromArgb(255, (byte)rgb.R, (byte)rgb.G, (byte)rgb.B);
        // Blend toward black (too light) or white (too dark) by the least that
        // lands inside the band: a bisection on the blend fraction.
        var toward = l > max ? 0 : 255;
        var target = l > max ? max : min;
        double lo = 0, hi = 1;
        (int R, int G, int B) Blend(double t) => (
            (int)Math.Round(rgb.R + (toward - rgb.R) * t),
            (int)Math.Round(rgb.G + (toward - rgb.G) * t),
            (int)Math.Round(rgb.B + (toward - rgb.B) * t));
        for (var i = 0; i < 18; i++)
        {
            var mid = (lo + hi) / 2;
            var lm = AppColors.Lightness(Blend(mid));
            if (toward == 0 ? lm > target : lm < target) lo = mid; else hi = mid;
        }
        var c = Blend(hi);
        return Color.FromArgb(255, (byte)c.R, (byte)c.G, (byte)c.B);
    }
}
