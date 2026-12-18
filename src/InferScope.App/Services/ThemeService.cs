using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace InferScope.App.Services;

/// <summary>Applies the light/dark/system theme.</summary>
public static class ThemeService
{
    public static IReadOnlyList<string> Themes { get; } = ["Dark", "Light", "System"];

    public static void Apply(string? theme)
    {
        switch (theme)
        {
            case "Light":
                ApplicationThemeManager.Apply(ApplicationTheme.Light, WindowBackdropType.Mica, true);
                break;
            case "System":
                ApplicationThemeManager.ApplySystemTheme(true);
                break;
            default:
                ApplicationThemeManager.Apply(ApplicationTheme.Dark, WindowBackdropType.Mica, true);
                break;
        }
    }
}
