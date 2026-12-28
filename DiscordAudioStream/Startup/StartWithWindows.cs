using System.Diagnostics;

using Microsoft.Win32;

namespace DiscordAudioStream;

/// <summary>The programs that Windows opens when the user signs in.</summary>
internal static class StartWithWindows
{
    private const string RUN_KEY = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static bool Enabled
    {
        get
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RUN_KEY);
            return key?.GetValue(BuildInfo.INTERNAL_NAME) != null;
        }
        set
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(RUN_KEY);
            if (value)
            {
                using Process process = Process.GetCurrentProcess();
                key.SetValue(BuildInfo.INTERNAL_NAME, $"\"{process.MainModule.FileName}\" --tray");
            }
            else
            {
                key.DeleteValue(BuildInfo.INTERNAL_NAME, throwOnMissingValue: false);
            }
        }
    }
}
