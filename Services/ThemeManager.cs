using System;
using System.Windows;
using ImaraBankATM.Data;

namespace ImaraBankATM.Services;

public enum AppTheme
{
    Dark,
    Light
}

public static class ThemeManager
{
    private const string ThemeSettingKey = "Theme";
    private const string DarkColorsUri = "Themes/DarkColors.xaml";
    private const string LightColorsUri = "Themes/LightColors.xaml";

    public static AppTheme CurrentTheme { get; private set; } = AppTheme.Dark;

    public static event Action<AppTheme>? ThemeChanged;

    public static void InitializeSavedTheme()
    {
        string saved = DatabaseManager.GetSetting(ThemeSettingKey, nameof(AppTheme.Dark));
        var theme = Enum.TryParse<AppTheme>(saved, ignoreCase: true, out var parsed)
            ? parsed
            : AppTheme.Dark;
        ApplyTheme(theme, persist: false);
    }

    public static void ApplyTheme(AppTheme theme, bool persist = true)
    {
        if (Application.Current != null)
        {
            var dictionaries = Application.Current.Resources.MergedDictionaries;
            string sourcePath = theme == AppTheme.Light ? LightColorsUri : DarkColorsUri;
            var newPalette = new ResourceDictionary
            {
                Source = new Uri(sourcePath, UriKind.Relative)
            };

            if (dictionaries.Count > 0)
            {
                dictionaries[0] = newPalette;
            }
            else
            {
                dictionaries.Add(newPalette);
            }
        }

        CurrentTheme = theme;

        if (persist)
        {
            DatabaseManager.SetSetting(ThemeSettingKey, theme.ToString());
        }

        ThemeChanged?.Invoke(theme);
    }

    public static void ToggleTheme()
    {
        var next = CurrentTheme == AppTheme.Dark ? AppTheme.Light : AppTheme.Dark;
        ApplyTheme(next, persist: true);
    }
}
