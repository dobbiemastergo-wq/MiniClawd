using Microsoft.Win32;

namespace MiniClawd.Sensors;

/// <summary>What sort of file a name is, from its extension only. Names themselves are never kept.</summary>
public static class FileKinds
{
    private static readonly Dictionary<string, string> Kinds = new(StringComparer.OrdinalIgnoreCase)
    {
        [".png"] = "image", [".jpg"] = "image", [".jpeg"] = "image", [".gif"] = "image", [".webp"] = "image",
        [".bmp"] = "image", [".heic"] = "image", [".svg"] = "image", [".avif"] = "image",
        [".mp4"] = "video", [".mkv"] = "video", [".mov"] = "video", [".avi"] = "video", [".webm"] = "video",
        [".mp3"] = "audio", [".wav"] = "audio", [".flac"] = "audio", [".ogg"] = "audio", [".m4a"] = "audio",
        [".zip"] = "archive", [".rar"] = "archive", [".7z"] = "archive", [".tar"] = "archive", [".gz"] = "archive",
        [".exe"] = "program", [".msi"] = "program", [".msix"] = "program", [".appx"] = "program",
        [".pdf"] = "document", [".doc"] = "document", [".docx"] = "document", [".txt"] = "document",
        [".xlsx"] = "document", [".pptx"] = "document", [".md"] = "document", [".csv"] = "document",
    };

    /// <summary>Browsers' and apps' unfinished or scratch files, which aren't downloads (yet).</summary>
    private static readonly HashSet<string> Unfinished = new(StringComparer.OrdinalIgnoreCase)
        { ".crdownload", ".part", ".partial", ".download", ".tmp", ".temp", ".opdownload", ".!ut", ".aria2" };

    public static string Of(string name) => Kinds.GetValueOrDefault(Path.GetExtension(name), "file");

    /// <summary>A real, finished file: not a temp, half-downloaded, hidden or Office lock file.</summary>
    public static bool IsFinished(string name)
    {
        var file = Path.GetFileName(name);
        return file.Length > 0 && !file.StartsWith('.') && !file.StartsWith("~$", StringComparison.Ordinal)
               && !Unfinished.Contains(Path.GetExtension(file))
               && !file.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// Mic and camera in use, from Windows' privacy records (the same ones behind the mic and camera icons in the
/// taskbar). Only whether they're in use, and by which app, is read.
/// </summary>
internal sealed class PrivacySensor(Action<string, string?> publish)
{
    private const string Store = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\";
    private string? _mic, _camera;
    private bool _started;

    public void Poll()
    {
        Check("microphone", "mic", ref _mic);
        Check("webcam", "camera", ref _camera);
        _started = true;
    }

    private void Check(string capability, string name, ref string? user)
    {
        var now = InUseBy(capability);
        if (now == user) return;
        var was = user;
        user = now;
        if (!_started) return; // already on when he woke up: nothing happened
        if (was is not null && now is null) publish(name + ".off", was);
        else if (was is null) publish(name + ".on", now);
    }

    /// <summary>The app using it right now, or null.</summary>
    private static string? InUseBy(string capability)
    {
        using var root = Registry.CurrentUser.OpenSubKey(Store + capability);
        if (root is null) return null;
        foreach (var app in root.GetSubKeyNames())
        {
            if (app == "NonPackaged")
            {
                using var desktop = root.OpenSubKey(app);
                foreach (var exe in desktop?.GetSubKeyNames() ?? [])
                    if (InUse(desktop!, exe)) return AppName(exe);
            }
            else if (InUse(root, app)) return AppName(app);
        }
        return null;
    }

    private static bool InUse(RegistryKey parent, string name)
    {
        using var key = parent.OpenSubKey(name);
        return key?.GetValue("LastUsedTimeStop") is long stop && stop == 0 && key.GetValue("LastUsedTimeStart") is long start && start != 0;
    }

    /// <summary>"C:#Program Files#Zoom#Zoom.exe" → "Zoom"; "Microsoft.WindowsCamera_8wekyb3d8bbwe" → "Microsoft.WindowsCamera".</summary>
    public static string AppName(string key)
    {
        var last = key[(key.LastIndexOf('#') + 1)..];
        if (last.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return last[..^4];
        var underscore = last.IndexOf('_');
        return underscore > 0 ? last[..underscore] : last;
    }
}

/// <summary>Something was copied: text, an image or files. Only the kind is looked at, never the contents.</summary>
internal sealed class ClipboardSensor(Action<string, string?> publish)
{
    private readonly uint _png = Win32.RegisterClipboardFormat("PNG");
    private uint _sequence = Win32.GetClipboardSequenceNumber();

    public void Poll()
    {
        var now = Win32.GetClipboardSequenceNumber();
        if (now == _sequence || now == 0) return;
        _sequence = now;
        publish("clipboard.copied",
            Win32.IsClipboardFormatAvailable(Win32.CF_HDROP) ? "files"
            : Win32.IsClipboardFormatAvailable(Win32.CF_DIB) || Win32.IsClipboardFormatAvailable(Win32.CF_DIBV5)
              || Win32.IsClipboardFormatAvailable(Win32.CF_BITMAP) || Win32.IsClipboardFormatAvailable(_png) ? "image"
            : Win32.IsClipboardFormatAvailable(Win32.CF_UNICODETEXT) ? "text"
            : "other");
    }
}

/// <summary>Recycle Bin filled or emptied (item counts only).</summary>
internal sealed class RecycleBinSensor(Action<string, string?> publish)
{
    private long _items = -1;

    public void Poll()
    {
        var info = new Win32.SHQUERYRBINFO { Size = System.Runtime.InteropServices.Marshal.SizeOf<Win32.SHQUERYRBINFO>() };
        if (Win32.SHQueryRecycleBin(null, ref info) != 0) return;
        var was = _items;
        _items = info.Items;
        if (was < 0) return;
        if (info.Items > was) publish("recycle.filled", null);
        else if (info.Items == 0 && was > 0) publish("recycle.emptied", null);
    }
}

/// <summary>
/// New downloads and things put on or taken off the desktop. Only the kind of file (from its extension) goes out;
/// names are dropped right away.
/// </summary>
internal sealed class FileSensor(Action<string, string?> publish) : IDisposable
{
    private static readonly Guid Downloads = new("374DE290-123F-4565-9164-39C4925E467B");
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly Lock _gate = new();
    private readonly Dictionary<string, long> _recent = [];
    private long _lastDesktop;

    public void Start()
    {
        if (Win32.KnownFolder(Downloads) is { } downloads && Directory.Exists(downloads))
        {
            var w = Watch(downloads);
            w.Created += (_, e) => Downloaded(e.FullPath);
            w.Renamed += (_, e) => Downloaded(e.FullPath);
        }
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (Directory.Exists(desktop))
        {
            var w = Watch(desktop);
            w.NotifyFilter |= NotifyFilters.DirectoryName;
            w.Created += (_, e) => Desktop(e.FullPath, "desktop.added");
            w.Deleted += (_, e) => Desktop(e.FullPath, "desktop.removed");
        }
    }

    private FileSystemWatcher Watch(string folder)
    {
        var w = new FileSystemWatcher(folder) { NotifyFilter = NotifyFilters.FileName, IncludeSubdirectories = false, InternalBufferSize = 8192 };
        w.EnableRaisingEvents = true;
        _watchers.Add(w);
        return w;
    }

    /// <summary>A finished file showed up. Wait a moment: browsers create the final name early, then fill it.</summary>
    private void Downloaded(string path)
    {
        if (!FileKinds.IsFinished(path)) return;
        var kind = FileKinds.Of(path);
        _ = Task.Delay(2000).ContinueWith(_ =>
        {
            try
            {
                var file = new FileInfo(path);
                if (!file.Exists || file.Length == 0 || File.Exists(path + ".part") || File.Exists(path + ".crdownload")) return;
            }
            catch (IOException)
            {
                return;
            }
            var now = Environment.TickCount64;
            lock (_gate)
            {
                foreach (var old in _recent.Where(r => now - r.Value > 60_000).Select(r => r.Key).ToList()) _recent.Remove(old);
                if (!_recent.TryAdd(path, now)) return; // the same download seen twice (created, then renamed)
            }
            publish("file.downloaded", kind);
        }, TaskScheduler.Default);
    }

    private void Desktop(string path, string type)
    {
        if (!FileKinds.IsFinished(path)) return;
        var now = Environment.TickCount64;
        lock (_gate)
        {
            if (now - _lastDesktop < 3000) return; // a bunch at once counts once
            _lastDesktop = now;
        }
        publish(type, FileKinds.Of(path));
    }

    public void Dispose()
    {
        foreach (var w in _watchers) w.Dispose();
        _watchers.Clear();
    }
}
