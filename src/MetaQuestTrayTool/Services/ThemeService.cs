using System.Windows.Media;
using MetaQuestTrayTool.Models;
using Color = System.Windows.Media.Color;

namespace MetaQuestTrayTool.Services;

public static class ThemeService
{
    public static event EventHandler<AppTheme>? Changed;
    public static AppTheme Current { get; private set; } = AppTheme.Black;

    public static void Apply(AppTheme theme)
    {
        Current = theme;
        foreach (var (key, color) in BrushColors(theme))
        {
            Set(key, color);
        }

        Changed?.Invoke(null, theme);
    }

    /// <summary>
    /// Every themed brush key and its color for <paramref name="theme"/>. XAML refers to these keys
    /// through DynamicResource, so a key missing here keeps its Pure Black default after a theme switch.
    /// </summary>
    public static IReadOnlyDictionary<string, Color> BrushColors(AppTheme theme)
    {
        var palette = Palette(theme);
        return new Dictionary<string, Color>(StringComparer.Ordinal)
        {
            ["AppBackgroundBrush"] = palette.Background,
            ["AppSurfaceBrush"] = palette.Surface,
            ["AppSidebarBrush"] = palette.Sidebar,
            ["AppBorderBrush"] = palette.Border,
            ["AppTextBrush"] = palette.Text,
            ["AppMutedBrush"] = palette.Muted,
            ["AppAccentBrush"] = palette.Accent,
            ["AppAccentDarkBrush"] = palette.AccentDark,
            ["AppAccentHoverBrush"] = palette.AccentHover,
            ["AppFieldBrush"] = palette.Field,
            ["AppHoverBrush"] = palette.Hover,
            ["AppNavSelectedBrush"] = palette.NavSelected,
            ["AppGhostButtonBrush"] = palette.Ghost,
            ["AppGhostButtonHoverBrush"] = palette.GhostHover,
            ["AppLogErrorBrush"] = palette.LogError,
            ["AppLogWarnBrush"] = palette.LogWarn,
            ["AppLogInfoBrush"] = palette.LogInfo,
            ["AppTooltipBackgroundBrush"] = palette.TooltipBackground,
            ["AppTooltipForegroundBrush"] = palette.TooltipForeground,
            ["AppTooltipBorderBrush"] = palette.TooltipBorder,
            ["AppScrollThumbBrush"] = palette.ScrollThumb,
            ["AppScrollThumbHoverBrush"] = palette.ScrollThumbHover
        };
    }

    public static TrayMenuPalette MenuPalette(AppTheme? theme = null)
    {
        var colors = Palette(theme ?? Current);
        return new TrayMenuPalette(
            Background: ToDrawing(colors.Background),
            Surface: ToDrawing(colors.Surface),
            Text: ToDrawing(colors.Text),
            Muted: ToDrawing(colors.Muted),
            Border: ToDrawing(colors.Border),
            Hover: ToDrawing(colors.Hover),
            Accent: ToDrawing(colors.Accent),
            AccentDark: ToDrawing(colors.AccentDark));
    }

    private static System.Drawing.Color ToDrawing(Color color) =>
        System.Drawing.Color.FromArgb(color.A, color.R, color.G, color.B);

    private static void Set(string key, Color color)
    {
        var resources = System.Windows.Application.Current.Resources;
        if (resources[key] is SolidColorBrush existing && !existing.IsFrozen)
        {
            existing.Color = color;
            return;
        }

        resources[key] = new SolidColorBrush(color);
    }

    private static ThemePalette Palette(AppTheme theme) => theme switch
    {
        AppTheme.Light => new ThemePalette(
            Background: Color.FromRgb(0xF3, 0xF5, 0xF8),
            Surface: Color.FromRgb(0xFF, 0xFF, 0xFF),
            Sidebar: Color.FromRgb(0xE7, 0xEC, 0xF3),
            Border: Color.FromRgb(0xC5, 0xCD, 0xD8),
            Text: Color.FromRgb(0x1B, 0x24, 0x33),
            Muted: Color.FromRgb(0x3D, 0x4A, 0x5C),
            Accent: Color.FromRgb(0x0A, 0x6F, 0x7A),
            AccentDark: Color.FromRgb(0x0D, 0x7A, 0x7A),
            AccentHover: Color.FromRgb(0x0A, 0x68, 0x68),
            Field: Color.FromRgb(0xFF, 0xFF, 0xFF),
            Hover: Color.FromRgb(0xD9, 0xE1, 0xEC),
            NavSelected: Color.FromRgb(0xCC, 0xD8, 0xE6),
            Ghost: Color.FromRgb(0xD0, 0xD8, 0xE4),
            GhostHover: Color.FromRgb(0xBE, 0xC8, 0xD6),
            LogError: Color.FromRgb(0xC6, 0x28, 0x28),
            LogWarn: Color.FromRgb(0xB2, 0x86, 0x00),
            LogInfo: Color.FromRgb(0x1B, 0x24, 0x33),
            TooltipBackground: Color.FromRgb(0xD6, 0xEE, 0xF8),
            TooltipForeground: Color.FromRgb(0x0A, 0x3D, 0x52),
            TooltipBorder: Color.FromRgb(0x0A, 0x8F, 0xA0),
            ScrollThumb: Color.FromRgb(0x76, 0x82, 0x8F),
            ScrollThumbHover: Color.FromRgb(0x56, 0x61, 0x6D)),
        AppTheme.Dark => new ThemePalette(
            Background: Color.FromRgb(0x0B, 0x12, 0x20),
            Surface: Color.FromRgb(0x15, 0x1D, 0x2E),
            Sidebar: Color.FromRgb(0x10, 0x18, 0x26),
            Border: Color.FromRgb(0x24, 0x30, 0x49),
            Text: Color.FromRgb(0xE8, 0xEE, 0xF8),
            Muted: Color.FromRgb(0xA8, 0xB4, 0xC8),
            Accent: Color.FromRgb(0x3D, 0xDC, 0xFF),
            AccentDark: Color.FromRgb(0x1A, 0xA6, 0xA6),
            AccentHover: Color.FromRgb(0x14, 0x88, 0x88),
            Field: Color.FromRgb(0x0B, 0x12, 0x20),
            Hover: Color.FromRgb(0x1C, 0x27, 0x3C),
            NavSelected: Color.FromRgb(0x24, 0x30, 0x49),
            Ghost: Color.FromRgb(0x24, 0x30, 0x49),
            GhostHover: Color.FromRgb(0x31, 0x40, 0x5F),
            LogError: Color.FromRgb(0xFF, 0x6B, 0x6B),
            LogWarn: Color.FromRgb(0xFF, 0xC1, 0x07),
            LogInfo: Color.FromRgb(0xE8, 0xEE, 0xF8),
            TooltipBackground: Color.FromRgb(0x12, 0x2A, 0x40),
            TooltipForeground: Color.FromRgb(0xD4, 0xF5, 0xFF),
            TooltipBorder: Color.FromRgb(0x3D, 0xDC, 0xFF),
            ScrollThumb: Color.FromRgb(0x5B, 0x6B, 0x8A),
            ScrollThumbHover: Color.FromRgb(0x7D, 0x8D, 0xAD)),
        _ => new ThemePalette(
            Background: Color.FromRgb(0x00, 0x00, 0x00),
            Surface: Color.FromRgb(0x0A, 0x0A, 0x0A),
            Sidebar: Color.FromRgb(0x05, 0x05, 0x05),
            Border: Color.FromRgb(0x2A, 0x2A, 0x2A),
            Text: Color.FromRgb(0xF5, 0xF5, 0xF5),
            Muted: Color.FromRgb(0xB0, 0xB0, 0xB0),
            Accent: Color.FromRgb(0x3D, 0xDC, 0xFF),
            AccentDark: Color.FromRgb(0x1A, 0xA6, 0xA6),
            AccentHover: Color.FromRgb(0x14, 0x88, 0x88),
            Field: Color.FromRgb(0x11, 0x11, 0x11),
            Hover: Color.FromRgb(0x1A, 0x1A, 0x1A),
            NavSelected: Color.FromRgb(0x22, 0x22, 0x22),
            Ghost: Color.FromRgb(0x1C, 0x1C, 0x1C),
            GhostHover: Color.FromRgb(0x2C, 0x2C, 0x2C),
            LogError: Color.FromRgb(0xFF, 0x6B, 0x6B),
            LogWarn: Color.FromRgb(0xFF, 0xC1, 0x07),
            LogInfo: Color.FromRgb(0xF5, 0xF5, 0xF5),
            TooltipBackground: Color.FromRgb(0x0B, 0x28, 0x38),
            TooltipForeground: Color.FromRgb(0xD4, 0xF5, 0xFF),
            TooltipBorder: Color.FromRgb(0x3D, 0xDC, 0xFF),
            ScrollThumb: Color.FromRgb(0x62, 0x62, 0x62),
            ScrollThumbHover: Color.FromRgb(0x8A, 0x8A, 0x8A))
    };

    private readonly record struct ThemePalette(
        Color Background,
        Color Surface,
        Color Sidebar,
        Color Border,
        Color Text,
        Color Muted,
        Color Accent,
        Color AccentDark,
        Color AccentHover,
        Color Field,
        Color Hover,
        Color NavSelected,
        Color Ghost,
        Color GhostHover,
        Color LogError,
        Color LogWarn,
        Color LogInfo,
        Color TooltipBackground,
        Color TooltipForeground,
        Color TooltipBorder,
        Color ScrollThumb,
        Color ScrollThumbHover);
}
