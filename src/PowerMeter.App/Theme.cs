using Microsoft.Win32;
using PowerMeter.Core;

namespace PowerMeter.App;

internal sealed record Palette(Color Ground, Color Panel, Color Ink, Color Muted, Color Line, Color Accent, Color Measured, Color Estimated);

internal static class Theme
{
    public static readonly Palette Light = new(
        Color.FromArgb(0xE7, 0xEB, 0xEE), Color.FromArgb(0xF7, 0xF9, 0xFA), Color.FromArgb(0x0F, 0x1D, 0x28),
        Color.FromArgb(0x5B, 0x6B, 0x78), Color.FromArgb(0xD3, 0xDA, 0xE0), Color.FromArgb(0x1C, 0x4E, 0x91),
        Color.FromArgb(0x1B, 0x84, 0x58), Color.FromArgb(0xD9, 0x9A, 0x00));

    public static readonly Palette Dark = new(
        Color.FromArgb(0x0B, 0x14, 0x1C), Color.FromArgb(0x13, 0x1F, 0x29), Color.FromArgb(0xE7, 0xEE, 0xF3),
        Color.FromArgb(0x93, 0xA3, 0xB0), Color.FromArgb(0x25, 0x35, 0x42), Color.FromArgb(0x6F, 0xA3, 0xE8),
        Color.FromArgb(0x3F, 0xC1, 0x8B), Color.FromArgb(0xF0, 0xB4, 0x29));

    public static Palette For(Settings s) => IsDark(s) ? Dark : Light;

    public static bool IsDark(Settings s)
    {
        if (s.Theme == "dark") return true;
        if (s.Theme == "light") return false;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch (Exception e) when (e is System.Security.SecurityException or IOException) { return false; }
    }
}
