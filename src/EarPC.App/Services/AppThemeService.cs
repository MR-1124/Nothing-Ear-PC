using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Color = System.Windows.Media.Color;

namespace EarPC.App.Services;

internal static class AppThemeService
{
    private const int TransitionMs = 220;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public static BitmapSource? LoadEmbeddedPngBitmap(string fileName)
    {
        try
        {
            Assembly asm = typeof(AppThemeService).Assembly;
            string expectedSuffix = $"desktop-ui/icons/{fileName}";
            string? resName = asm.GetManifestResourceNames()
                .FirstOrDefault(n => n.Replace('\\', '/').Equals(expectedSuffix, StringComparison.OrdinalIgnoreCase));

            if (resName is null)
            {
                return null;
            }

            using Stream? stream = asm.GetManifestResourceStream(resName);
            if (stream is null)
            {
                return null;
            }

            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            ms.Position = 0;

            var decoder = new PngBitmapDecoder(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            if (decoder.Frames.Count == 0)
            {
                return null;
            }

            BitmapFrame frame = decoder.Frames[0];
            frame.Freeze();
            return frame;
        }
        catch
        {
            return null;
        }
    }

    public static Icon? CreateTrayIconFromEmbeddedPng(string fileName, int size = 32)
    {
        try
        {
            Assembly asm = typeof(AppThemeService).Assembly;
            string expectedSuffix = $"desktop-ui/icons/{fileName}";
            string? resName = asm.GetManifestResourceNames()
                .FirstOrDefault(n => n.Replace('\\', '/').Equals(expectedSuffix, StringComparison.OrdinalIgnoreCase));

            if (resName is null)
            {
                return null;
            }

            using Stream? stream = asm.GetManifestResourceStream(resName);
            if (stream is null)
            {
                return null;
            }

            using var sourceImg = Image.FromStream(stream);
            using var resizedBmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(resizedBmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(System.Drawing.Color.Transparent);
                g.DrawImage(sourceImg, 0, 0, size, size);
            }

            IntPtr hIcon = resizedBmp.GetHicon();
            try
            {
                using Icon rawIcon = Icon.FromHandle(hIcon);
                return (Icon)rawIcon.Clone();
            }
            finally
            {
                DestroyIcon(hIcon);
            }
        }
        catch
        {
            return null;
        }
    }

    public static string GetAppVersion()
    {
        Version? ver = typeof(AppThemeService).Assembly.GetName().Version;
        return ver is not null ? $"{ver.Major}.{ver.Minor}.{ver.Build}" : "1.1.4";
    }

    public static void AnimateBrush(SolidColorBrush brush, Color targetColor, bool animate)
    {
        if (brush.IsFrozen)
        {
            return;
        }

        if (!animate)
        {
            brush.BeginAnimation(SolidColorBrush.ColorProperty, null);
            brush.Color = targetColor;
            return;
        }

        var anim = new ColorAnimation(targetColor, TimeSpan.FromMilliseconds(TransitionMs))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        brush.BeginAnimation(SolidColorBrush.ColorProperty, anim);
    }

    public static void CrossFadeIconPair(UIElement darkIcon, UIElement lightIcon, bool isLight, bool animate)
    {
        double targetDark = isLight ? 0.0 : 1.0;
        double targetLight = isLight ? 1.0 : 0.0;

        if (!animate)
        {
            darkIcon.BeginAnimation(UIElement.OpacityProperty, null);
            lightIcon.BeginAnimation(UIElement.OpacityProperty, null);
            darkIcon.Opacity = targetDark;
            lightIcon.Opacity = targetLight;
            return;
        }

        var easing = new CubicEase { EasingMode = EasingMode.EaseInOut };
        darkIcon.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(targetDark, TimeSpan.FromMilliseconds(TransitionMs)) { EasingFunction = easing });
        lightIcon.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(targetLight, TimeSpan.FromMilliseconds(TransitionMs)) { EasingFunction = easing });
    }

    public static void AnimateResourceBrushes(
        ResourceDictionary resources,
        IReadOnlyDictionary<string, (Color Dark, Color Light)> map,
        bool isLight,
        bool animate)
    {
        foreach ((string key, (Color dark, Color light)) in map)
        {
            Color target = isLight ? light : dark;
            if (resources[key] is SolidColorBrush existing && !existing.IsFrozen)
            {
                AnimateBrush(existing, target, animate);
                continue;
            }

            // Brushes consumed by sealed WPF Styles/ControlTemplates freeze upon lookup.
            // Attach the animation BEFORE inserting into resources (an animated Freezable cannot be frozen),
            // and fall back to an explicit target-colored brush if WPF still freezes it synchronously.
            if (!animate)
            {
                resources[key] = new SolidColorBrush(target);
                continue;
            }

            Color startColor = resources[key] is SolidColorBrush prev ? prev.Color : (isLight ? dark : light);
            var mutable = new SolidColorBrush(startColor);
            AnimateBrush(mutable, target, animate: true);
            resources[key] = mutable;
            if (mutable.IsFrozen)
            {
                resources[key] = new SolidColorBrush(target);
            }
        }
    }

    public static void ApplyApplicationBrushes(bool isLight, bool animate)
    {
        ResourceDictionary? resources = System.Windows.Application.Current?.Resources;
        if (resources is null)
        {
            return;
        }

        var map = new Dictionary<string, (Color Dark, Color Light)>
        {
            ["ThemeWindowBgBrush"] = (Color.FromRgb(0x11, 0x11, 0x12), Color.FromRgb(0xF4, 0xF4, 0xF6)),
            ["ThemeChromeBgBrush"] = (Color.FromRgb(0x14, 0x14, 0x16), Color.FromRgb(0xFF, 0xFF, 0xFF)),
            ["ThemeCardBgBrush"] = (Color.FromRgb(0x1A, 0x1A, 0x1E), Color.FromRgb(0xFF, 0xFF, 0xFF)),
            ["ThemeElevatedBgBrush"] = (Color.FromRgb(0x20, 0x20, 0x25), Color.FromRgb(0xEC, 0xEC, 0xEF)),
            ["ThemeBorderBrush"] = (Color.FromRgb(0x27, 0x27, 0x2C), Color.FromRgb(0xDC, 0xDC, 0xE2)),
            ["ThemeStrongBorderBrush"] = (Color.FromRgb(0x3F, 0x3F, 0x46), Color.FromRgb(0xC4, 0xC4, 0xCC)),
            ["ThemePillBgBrush"] = (Color.FromRgb(0x1E, 0x1E, 0x22), Color.FromRgb(0xEC, 0xEC, 0xEF)),
            ["ThemeHoverBgBrush"] = (Color.FromRgb(0x25, 0x25, 0x29), Color.FromRgb(0xE4, 0xE4, 0xE8)),
            ["ThemePressedBgBrush"] = (Color.FromRgb(0x32, 0x32, 0x38), Color.FromRgb(0xD4, 0xD4, 0xDC)),
            ["ThemeTextPrimaryBrush"] = (Color.FromRgb(0xF4, 0xF4, 0xF5), Color.FromRgb(0x18, 0x18, 0x1B)),
            ["ThemeTextSecondaryBrush"] = (Color.FromRgb(0xD4, 0xD4, 0xD8), Color.FromRgb(0x3F, 0x3F, 0x46)),
            ["ThemeTextMutedBrush"] = (Color.FromRgb(0xA1, 0xA1, 0xAA), Color.FromRgb(0x52, 0x52, 0x5B)),
            ["ThemeAccentBtnBgBrush"] = (Color.FromRgb(0xFF, 0xFF, 0xFF), Color.FromRgb(0x18, 0x18, 0x1B)),
            ["ThemeAccentBtnFgBrush"] = (Color.FromRgb(0x09, 0x09, 0x0B), Color.FromRgb(0xFF, 0xFF, 0xFF)),
            ["ThemeBatteryFgBrush"] = (Color.FromRgb(0x4A, 0xDE, 0x80), Color.FromRgb(0x15, 0x80, 0x3D)),
            ["ThemeInputBgBrush"] = (Color.FromRgb(0x11, 0x11, 0x13), Color.FromRgb(0xF8, 0xF8, 0xFA)),
            ["ThemeSelectedItemBgBrush"] = (Color.FromRgb(0x29, 0x1A, 0x1C), Color.FromRgb(0xFE, 0xE2, 0xE2))
        };

        AnimateResourceBrushes(resources, map, isLight, animate);
    }
}
