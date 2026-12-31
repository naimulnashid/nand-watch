using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using NandWatch.App.Theme;
using NandWatch.Core.Naming;

namespace NandWatch.App.Controls;

/// <summary>
/// The mark beside an app's name: a picture from the data folder's logos\,
/// else the icon in the app's own program file, else a swatch of its chart
/// colour. The box is its final size from the first frame, so nothing moves
/// when the picture arrives. Data Usage's, which has no program files to ask.
/// </summary>
public static class AppIconView
{
    /// <summary>Kept for the session: a sort or a page turn asks for the same icons again.</summary>
    private static readonly Dictionary<string, Task<ImageSource?>> Held = new(StringComparer.OrdinalIgnoreCase);

    public static FrameworkElement Create(string name, global::Windows.UI.Color color, AppIcon? logo, string? program, double size = 20)
    {
        var box = new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(4),
            VerticalAlignment = VerticalAlignment.Center,
            Child = Ui.Swatch(color, size * 0.62),
        };
        ((FrameworkElement)box.Child).HorizontalAlignment = HorizontalAlignment.Center;
        ((FrameworkElement)box.Child).VerticalAlignment = VerticalAlignment.Center;
        if (logo is null && program is null) return box;

        box.Loaded += async (_, _) =>
        {
            // A skeleton keeps the swatch box: its icons would be stand-ins' icons.
            if (Views.Skeleton.Contains(box) || box.Child is Image) return;
            // A logo replaced under the same name is another picture.
            var key = logo is null ? program! : $"{logo.Path}|{File.GetLastWriteTimeUtc(logo.Path).Ticks}";
            if (!Held.TryGetValue(key, out var loading)) Held[key] = loading = logo is not null ? FromPicture(logo.Path) : FromProgram(program!);
            if (await loading is not { } source) return;
            if (logo is { Plate: true })
            {
                box.Background = new SolidColorBrush(OnyxTheme.From(OnyxPalette.For(!OnyxTheme.IsLight, OnyxTheme.Accent).Plate));
                box.Padding = new Thickness(1.5);
            }
            box.Child = new Image { Source = source, Stretch = Stretch.Uniform };
        };
        return box;
    }

    private static Task<ImageSource?> FromPicture(string path) =>
        Task.FromResult<ImageSource?>(new BitmapImage(new Uri(path)) { DecodePixelWidth = 128, CreateOptions = BitmapCreateOptions.IgnoreImageCache });

    /// <summary>
    /// The program file's own first icon; null when it has none, is gone, or
    /// is not the user's to read. Read from the file, not asked of Explorer's
    /// thumbnail service, which left a different few out each time (2026-12-31).
    /// </summary>
    private static async Task<ImageSource?> FromProgram(string path)
    {
        if (await Task.Run(() => Pixels(path)) is not { } pixels) return null;
        var image = new WriteableBitmap(IconSize, IconSize);
        using (var to = image.PixelBuffer.AsStream()) to.Write(pixels);
        image.Invalidate();
        return image;
    }

    /// <summary>Enough for a grid card's mark at 200% scale.</summary>
    private const int IconSize = 96;

    /// <summary>DrawIconEx's DI_NORMAL and DI_MASK.</summary>
    private const uint Normal = 3, Mask = 1;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint PrivateExtractIconsW(string file, int index, int width, int height, out IntPtr icon, out uint id, uint count, uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);

    [DllImport("user32.dll")]
    private static extern bool DrawIconEx(IntPtr dc, int x, int y, IntPtr icon, int width, int height, uint step, IntPtr brush, uint flags);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr dc, IntPtr o);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr o);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr dc, int[] info, uint usage, out IntPtr bits, IntPtr section, uint offset);

    /// <summary>Premultiplied BGRA, as a WriteableBitmap holds it.</summary>
    private static byte[]? Pixels(string path)
    {
        if (PrivateExtractIconsW(path, 0, IconSize, IconSize, out var icon, out _, 1, 0) is 0 or uint.MaxValue || icon == IntPtr.Zero) return null;
        var dc = CreateCompatibleDC(IntPtr.Zero);
        // BITMAPINFOHEADER: size, width, height (negative: top row first), one plane of 32 bits, uncompressed.
        var bitmap = CreateDIBSection(dc, [40, IconSize, -IconSize, 1 | 32 << 16, 0, 0, 0, 0, 0, 0], 0, out var bits, IntPtr.Zero, 0);
        try
        {
            if (bitmap == IntPtr.Zero) return null;
            var before = SelectObject(dc, bitmap);
            var pixels = new byte[IconSize * IconSize * 4];
            var drawn = DrawIconEx(dc, 0, 0, icon, IconSize, IconSize, 0, IntPtr.Zero, Normal);
            Marshal.Copy(bits, pixels, 0, pixels.Length);
            // An icon from before transparency has no alpha, only a mask: black where the picture is.
            if (!pixels.Where((_, i) => i % 4 == 3).Any(a => a != 0) && DrawIconEx(dc, 0, 0, icon, IconSize, IconSize, 0, IntPtr.Zero, Mask))
            {
                var mask = new byte[pixels.Length];
                Marshal.Copy(bits, mask, 0, mask.Length);
                for (var i = 0; i < pixels.Length; i += 4)
                    if (mask[i] == 0) pixels[i + 3] = 255;
                    else pixels[i] = pixels[i + 1] = pixels[i + 2] = 0;
            }
            SelectObject(dc, before);
            return drawn ? pixels : null;
        }
        finally
        {
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            DeleteDC(dc);
            DestroyIcon(icon);
        }
    }
}
