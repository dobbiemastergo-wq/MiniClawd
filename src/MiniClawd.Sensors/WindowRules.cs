namespace MiniClawd.Sensors;

public enum Fullscreen { None, Game, Video, Presentation }

/// <summary>Small rules about windows and apps, kept apart from Windows so they can be tested.</summary>
public static class WindowRules
{
    /// <summary>Apps that are usually a video when they go full screen (rather than a game).</summary>
    private static readonly HashSet<string> VideoApps = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "vlc", "mpc-hc64", "mpc-be64", "PotPlayerMini64",
        "Video.UI", "Microsoft.Media.Player", "wmplayer", "mpv", "Netflix", "Plex", "Spotify",
    };

    /// <summary>Windows' own pop-ups that mean you opened the Start menu or search.</summary>
    private static readonly HashSet<string> StartApps = new(StringComparer.OrdinalIgnoreCase)
    {
        "StartMenuExperienceHost", "SearchHost", "SearchApp",
    };

    public static bool IsStartMenu(string? app) => app is not null && StartApps.Contains(app);

    /// <summary>The shell app that shows notifications (and the notification centre).</summary>
    public static bool IsNotificationHost(string? app) => string.Equals(app, "ShellExperienceHost", StringComparison.OrdinalIgnoreCase);

    public static bool IsCrashReporter(string? app) => string.Equals(app, "WerFault", StringComparison.OrdinalIgnoreCase);

    /// <summary>What's full screen, from Windows' notification state and the app in front.</summary>
    public static Fullscreen Classify(int notificationState, string? foregroundApp) => notificationState switch
    {
        Win32.QUNS_RUNNING_D3D_FULL_SCREEN => Fullscreen.Game,
        Win32.QUNS_PRESENTATION_MODE => Fullscreen.Presentation,
        Win32.QUNS_BUSY => foregroundApp is not null && VideoApps.Contains(foregroundApp) ? Fullscreen.Video : Fullscreen.Game,
        _ => Fullscreen.None,
    };

    /// <summary>
    /// "left", "right", "top-left", … when a window fills a half or a quarter of its screen's work area, else null.
    /// </summary>
    public static string? Snap(int left, int top, int right, int bottom, int workLeft, int workTop, int workRight, int workBottom)
    {
        const int slack = 10;
        static bool Near(int a, int b) => Math.Abs(a - b) <= slack;
        int halfW = (workRight - workLeft) / 2, halfH = (workBottom - workTop) / 2;
        int w = right - left, h = bottom - top;
        if (!Near(w, halfW)) return null;
        var side = Near(left, workLeft) ? "left" : Near(right, workRight) ? "right" : null;
        if (side is null) return null;
        if (Near(top, workTop) && Near(bottom, workBottom)) return side;
        if (Near(h, halfH) && Near(top, workTop)) return "top-" + side;
        if (Near(h, halfH) && Near(bottom, workBottom)) return "bottom-" + side;
        return null;
    }
}
