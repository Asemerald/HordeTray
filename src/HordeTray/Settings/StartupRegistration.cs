using Microsoft.Win32;

namespace HordeTray.Settings;

/// <summary>"Start with Windows", for the current user only and off until asked for.</summary>
public sealed class StartupRegistration(string command, string keyPath = @"Software\Microsoft\Windows\CurrentVersion\Run")
{
    private const string ValueName = "HordeTray";

    public bool IsEnabled
    {
        get
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(keyPath);
            return key?.GetValue(ValueName) as string == command;
        }
        set
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(keyPath);
            if (value)
            {
                key.SetValue(ValueName, command);
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }
        }
    }
}
