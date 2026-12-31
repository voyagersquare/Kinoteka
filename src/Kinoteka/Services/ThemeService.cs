using System.Windows;
using Kinoteka.Models;

namespace Kinoteka.Services;

public interface IThemeService
{
    AppTheme CurrentTheme { get; }
    void ApplyTheme(AppTheme theme);
}

public sealed class ThemeService : IThemeService
{
    private const string LightThemeUri = "Themes/LightTheme.xaml";
    private const string DarkThemeUri = "Themes/DarkTheme.xaml";

    public AppTheme CurrentTheme { get; private set; } = AppTheme.Light;

    public void ApplyTheme(AppTheme theme)
    {
        CurrentTheme = theme;
        var app = Application.Current;
        if (app is null)
            return;

        var targetUri = theme == AppTheme.Dark ? DarkThemeUri : LightThemeUri;
        var dictionaries = app.Resources.MergedDictionaries;

        var existingTheme = dictionaries.FirstOrDefault(d =>
            d.Source is not null &&
            (d.Source.OriginalString.EndsWith(LightThemeUri, StringComparison.OrdinalIgnoreCase) ||
             d.Source.OriginalString.EndsWith(DarkThemeUri, StringComparison.OrdinalIgnoreCase)));

        var nextDict = new ResourceDictionary
        {
            Source = new Uri(targetUri, UriKind.Relative)
        };

        if (existingTheme is not null)
        {
            var idx = dictionaries.IndexOf(existingTheme);
            dictionaries[idx] = nextDict;
        }
        else
        {
            dictionaries.Insert(0, nextDict);
        }
    }
}
