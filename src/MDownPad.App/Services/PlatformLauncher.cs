using System.ComponentModel;
using System.Diagnostics;
using MDownPad.Core.Association;
using MDownPad.Core.Settings;

namespace MDownPad.App.Services;

/// <summary>
/// Hands links and files to the operating system. Security boundary: only http, https and mailto URIs are ever
/// launched; local files are never opened or executed, only revealed in the file manager. Arguments are passed
/// through <see cref="ProcessStartInfo.ArgumentList"/>, never through a shell command line.
/// </summary>
public sealed class PlatformLauncher
{
    internal const string FallbackXdgOpen = "/usr/bin/xdg-open";
    internal const string MacOpen = "/usr/bin/open";

    private readonly Action<ProcessStartInfo> _start;
    private readonly HostOs _os;
    private readonly string _windowsDirectory;
    private readonly Func<string?> _getSearchPath;
    private readonly Func<string, bool> _fileExists;

    public PlatformLauncher()
        : this(
            info => Process.Start(info)?.Dispose(),
            OperatingSystem.IsWindows() ? HostOs.Windows : OperatingSystem.IsMacOS() ? HostOs.MacOS : HostOs.Linux,
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            () => Environment.GetEnvironmentVariable("PATH"),
            File.Exists)
    {
    }

    /// <summary>Test seam: process starter, host OS, Windows directory, PATH value and file-existence check.</summary>
    internal PlatformLauncher(
        Action<ProcessStartInfo> start,
        HostOs os,
        string windowsDirectory,
        Func<string?> getSearchPath,
        Func<string, bool> fileExists)
    {
        _start = start;
        _os = os;
        _windowsDirectory = windowsDirectory;
        _getSearchPath = getSearchPath;
        _fileExists = fileExists;
    }

    /// <summary>Opens an http, https or mailto URI with the system handler; any other URI is ignored.</summary>
    public void OpenUri(Uri uri)
    {
        if (!uri.IsAbsoluteUri || uri.Scheme is not ("http" or "https" or "mailto"))
        {
            return;
        }

        if (_os != HostOs.Linux)
        {
            TryStart(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            return;
        }

        // On Linux, shell-execute would look xdg-open up via PATH (see RevealInFileManager for why helpers are
        // started by absolute path only).
        if (FindXdgOpen() is not { } xdgOpen)
        {
            return;
        }

        var info = new ProcessStartInfo(xdgOpen) { UseShellExecute = false };
        info.ArgumentList.Add(uri.AbsoluteUri);
        TryStart(info);
    }

    /// <summary>Opens a local .html file (the browser preview) with the system handler, normally the default browser.
    /// Anything else (other extensions, relative or network paths) is ignored, so this never runs a program.
    /// Returns false when nothing was started (filtered out, no launcher, or the start failed).</summary>
    public bool OpenFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Any(char.IsControl) || !Path.IsPathFullyQualified(path)
            || (path.Length >= 2 && path[0] is ('/' or '\\') && path[1] is ('/' or '\\'))
            || !(path.EndsWith(".html", StringComparison.OrdinalIgnoreCase)
                 || path.EndsWith(".htm", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        var info = new ProcessStartInfo { UseShellExecute = false };
        switch (_os)
        {
            case HostOs.Windows:
                info.FileName = path;
                info.UseShellExecute = true;
                break;
            case HostOs.MacOS:
                info.FileName = MacOpen;
                info.ArgumentList.Add(path);
                break;
            default:
                if (FindXdgOpen() is not { } xdgOpen)
                {
                    return false;
                }

                info.FileName = xdgOpen;
                info.ArgumentList.Add(path);
                break;
        }

        return TryStart(info);
    }

    /// <summary>Shows a local file in the system file manager (Linux: opens its folder). Never opens the file itself.</summary>
    public void RevealInFileManager(string path)
    {
        // Network (UNC) paths are refused so revealing never touches a remote share.
        if (string.IsNullOrWhiteSpace(path) || path.Any(char.IsControl) || !Path.IsPathFullyQualified(path)
            || (path.Length >= 2 && path[0] is ('/' or '\\') && path[1] is ('/' or '\\')))
        {
            return;
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return;
        }

        // Helpers are always started by absolute path: a bare name could resolve to an executable planted in the
        // application or current directory (e.g. when MDownPad is started inside an untrusted repository).
        var info = new ProcessStartInfo { UseShellExecute = false };
        switch (_os)
        {
            case HostOs.Windows:
                if (!Path.IsPathFullyQualified(_windowsDirectory))
                {
                    return;
                }

                info.FileName = Path.Combine(_windowsDirectory, "explorer.exe");
                info.ArgumentList.Add("/select," + fullPath);
                break;
            case HostOs.MacOS:
                info.FileName = MacOpen;
                info.ArgumentList.Add("-R");
                info.ArgumentList.Add(fullPath);
                break;
            default:
                var directory = Directory.Exists(fullPath) ? fullPath : Path.GetDirectoryName(fullPath);
                var xdgOpen = FindXdgOpen();
                if (string.IsNullOrEmpty(directory) || xdgOpen is null)
                {
                    return;
                }

                info.FileName = xdgOpen;
                info.ArgumentList.Add(directory);
                break;
        }

        TryStart(info);
    }

    /// <summary>xdg-open from the absolute PATH entries only (empty and relative ones are skipped), else /usr/bin.</summary>
    private string? FindXdgOpen() => ToolLocator.Find("xdg-open", _getSearchPath(), _fileExists);

    private bool TryStart(ProcessStartInfo info)
    {
        try
        {
            _start(info);
            return true;
        }
        // A missing handler (no browser, no xdg-open) must not crash the app.
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or PlatformNotSupportedException)
        {
            return false;
        }
    }
}
