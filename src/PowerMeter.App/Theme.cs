using Microsoft.Win32;
using PowerMeter.Core;

namespace PowerMeter.App;

internal sealed record Palette(Color Ground, Color Panel, Color Ink, Color Muted, Color Line, Color Accent, Color Measured, Color Estimated);

internal static class Theme
{
    public static readonly Palette Light = new(
        Color.FromArgb(0xF3, 0xF0, 0xE8), Color.FromArgb(0xFB, 0xFA, 0xF6), Color.FromArgb(0x14, 0x33, 0x26),
        Color.FromArgb(0x4F, 0x63, 0x58), Color.FromArgb(0xDD, 0xD8, 0xCB), Color.FromArgb(0xC9, 0x5F, 0x38),
        Color.FromArgb(0x2F, 0x7D, 0x5B), Color.FromArgb(0xB9, 0x8A, 0x12));

    public static readonly Palette Dark = new(
        Color.FromArgb(0x0C, 0x14, 0x11), Color.FromArgb(0x11, 0x22, 0x19), Color.FromArgb(0xF7, 0xF5, 0xF0),
        Color.FromArgb(0x9F, 0xB0, 0xA7), Color.FromArgb(0x1F, 0x3A, 0x2D), Color.FromArgb(0xE3, 0x78, 0x50),
        Color.FromArgb(0x5C, 0xC5, 0x9A), Color.FromArgb(0xE5, 0xB5, 0x4B));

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
