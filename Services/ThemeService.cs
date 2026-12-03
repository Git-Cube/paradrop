using System;
using Avalonia;
using Avalonia.Styling;

namespace paradrop.Services;

/// <summary>应用浅色 / 深色 / 跟随系统主题。</summary>
public static class ThemeService
{
    public static string Normalize(string? theme) => theme switch
    {
        "Light" => "Light",
        "Dark" => "Dark",
        _ => "Default",
    };

    public static void Apply(string? theme)
    {
        if (Application.Current is null)
            return;

        Application.Current.RequestedThemeVariant = Normalize(theme) switch
        {
            "Light" => ThemeVariant.Light,
            "Dark" => ThemeVariant.Dark,
            _ => ThemeVariant.Default,
        };
    }
}
