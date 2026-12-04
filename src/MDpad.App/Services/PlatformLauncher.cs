using System.ComponentModel;
using System.Diagnostics;
using MDpad.Core.Settings;

namespace MDpad.App.Services;

/// <summary>
/// Hands links and files to the operating system. Security boundary: only http, https and mailto URIs are ever
/// launched; local files are never opened or executed, only revealed in the file manager. Arguments are passed
/// through <see cref="ProcessStartInfo.ArgumentList"/>, never through a shell command line.
/// </summary>
public sealed class PlatformLauncher
{
    private readonly Action<ProcessStartInfo> _start;
    private readonly HostOs _os;

    public PlatformLauncher()
        : this(
            info => Process.Start(info)?.Dispose(),
            OperatingSystem.IsWindows() ? HostOs.Windows : OperatingSystem.IsMacOS() ? HostOs.MacOS : HostOs.Linux)
    {
    }

    internal PlatformLauncher(Action<ProcessStartInfo> start, HostOs os)
    {
        _start = start;
        _os = os;
    }

    /// <summary>Opens an http, https or mailto URI with the system handler; any other URI is ignored.</summary>
    public void OpenUri(Uri uri)
    {
        if (!uri.IsAbsoluteUri || uri.Scheme is not ("http" or "https" or "mailto"))
        {
            return;
        }

        TryStart(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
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

        var info = new ProcessStartInfo { UseShellExecute = false };
        switch (_os)
        {
            case HostOs.Windows:
                info.FileName = "explorer.exe";
                info.ArgumentList.Add("/select," + fullPath);
                break;
            case HostOs.MacOS:
                info.FileName = "open";
                info.ArgumentList.Add("-R");
                info.ArgumentList.Add(fullPath);
                break;
            default:
                var directory = Directory.Exists(fullPath) ? fullPath : Path.GetDirectoryName(fullPath);
                if (string.IsNullOrEmpty(directory))
                {
                    return;
                }

                info.FileName = "xdg-open";
                info.ArgumentList.Add(directory);
                break;
        }

        TryStart(info);
    }

    private void TryStart(ProcessStartInfo info)
    {
        try
        {
            _start(info);
        }
        // A missing handler (no browser, no xdg-open) must not crash the app.
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or PlatformNotSupportedException)
        {
        }
    }
}
