using System.Windows;
using Microsoft.Win32;

namespace HordeTray.Ui;

/// <summary>Follows the light or dark mode of Windows.</summary>
public static class Theme
{
    public static bool SystemUsesDark =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0;

    public static void Apply(FrameworkElement element, bool dark)
    {
        element.Resources.MergedDictionaries.Clear();
        foreach (string name in new[] { "Theme", dark ? "Dark" : "Light" })
        {
            element.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri($"pack://application:,,,/HordeTray;component/Ui/{name}.xaml"),
            });
        }
    }
}
