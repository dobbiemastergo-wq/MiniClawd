using Microsoft.Win32;

namespace MiniClawd.App;

/// <summary>
/// "Start with Windows": a value in your own Run key (HKCU, no admin) pointing at this .exe. Moving the .exe
/// elsewhere and switching it on again updates the path.
/// </summary>
internal static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "MiniClawd";

    private static string Command => $"\"{Environment.ProcessPath}\"";

    public static bool Enabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(Name) is string value && value.Length > 0;
        }
    }

    /// <summary>Whether it points at this copy of Mini Clawd (not an older one somewhere else).</summary>
    public static bool PointsHere
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return string.Equals(key?.GetValue(Name) as string, Command, StringComparison.OrdinalIgnoreCase);
        }
    }

    public static void Set(bool on)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) key.SetValue(Name, Command);
        else key.DeleteValue(Name, throwOnMissingValue: false);
    }
}
