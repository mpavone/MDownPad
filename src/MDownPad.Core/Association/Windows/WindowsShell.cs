using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace MDownPad.Core.Association.Windows;

/// <summary>
/// <see cref="IWindowsShell"/> over the real shell. Expected failures (a failing HRESULT, a cancelled dialog)
/// never throw: they read as null or do nothing.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed partial class WindowsShell : IWindowsShell
{
    private const int S_OK = 0;
    private const int S_FALSE = 1;
    // Without it, an extension with no registered handler yields the "Unknown" application (OpenWith.exe).
    private const uint ASSOCF_INIT_IGNOREUNKNOWN = 0x400;
    private const int ASSOCSTR_EXECUTABLE = 2;
    private const int SHCNE_ASSOCCHANGED = 0x08000000;
    private const uint SHCNF_IDLIST = 0x0000;
    private const int OAIF_ALLOW_REGISTRATION = 0x00000001;
    private const int OAIF_REGISTER_EXT = 0x00000002;
    private const int MaxPath = 260;

    /// <inheritdoc />
    public int OsBuild => Environment.OSVersion.Version.Build;

    /// <inheritdoc />
    public string? GetMergedClassDefault(string extension)
    {
        using var key = Registry.ClassesRoot.OpenSubKey(extension);
        return key?.GetValue("") as string;
    }

    /// <inheritdoc />
    public unsafe string? GetDefaultExecutable(string extension)
    {
        // A null buffer asks for the required size (S_FALSE), so the result can never be truncated.
        uint length = 0;
        var hr = AssocQueryString(ASSOCF_INIT_IGNOREUNKNOWN, ASSOCSTR_EXECUTABLE, extension, "open", null, ref length);
        if (hr != S_FALSE || length == 0 || length > short.MaxValue)
        {
            return null;
        }

        var buffer = new char[length];
        fixed (char* p = buffer)
        {
            hr = AssocQueryString(ASSOCF_INIT_IGNOREUNKNOWN, ASSOCSTR_EXECUTABLE, extension, "open", p, ref length);
        }

        if (hr != S_OK)
        {
            return null;
        }

        var span = buffer.AsSpan();
        var end = span.IndexOf('\0');
        var raw = new string(end >= 0 ? span[..end] : span);
        return raw.Length == 0 ? null : CanonicalPath(raw);
    }

    /// <inheritdoc />
    public void NotifyAssociationsChanged() => SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, 0, 0);

    /// <inheritdoc />
    public void OpenUri(string uri)
    {
        using var process = Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
    }

    /// <inheritdoc />
    public unsafe void ShowOpenWithDialog(nint owner, string extension)
    {
        var file = Marshal.StringToHGlobalUni(extension);
        try
        {
            var info = new OpenAsInfo
            {
                pcszFile = file,
                pcszClass = 0,
                oaifInFlags = OAIF_ALLOW_REGISTRATION | OAIF_REGISTER_EXT,
            };

            // The HRESULT is ignored: cancelling the dialog is a normal outcome, and the menu shows the real
            // state next time it opens.
            _ = SHOpenWithDialog(owner, &info);
        }
        finally
        {
            Marshal.FreeHGlobal(file);
        }
    }

    /// <summary>
    /// A canonical long path, so textual comparison with the stored exe path holds: drops a leading <c>\\?\</c>
    /// (<c>\\?\UNC\</c> becomes <c>\\</c>) and, when the file exists, expands 8.3 short names. When the expansion
    /// fails the prefix-stripped path is returned; on any exception the raw string.
    /// </summary>
    internal static string CanonicalPath(string raw)
    {
        try
        {
            var path = raw;
            if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            {
                path = @"\\" + path[8..];
            }
            else if (path.StartsWith(@"\\?\", StringComparison.Ordinal))
            {
                path = path[4..];
            }

            return File.Exists(path) ? LongPath(path) ?? path : path;
        }
        catch (Exception)
        {
            return raw;
        }
    }

    private static unsafe string? LongPath(string path)
    {
        var buffer = new char[MaxPath];
        for (var attempt = 0; attempt < 2; attempt++)
        {
            uint written;
            fixed (char* p = buffer)
            {
                written = GetLongPathName(path, p, (uint)buffer.Length);
            }

            if (written == 0)
            {
                return null;
            }

            // Success returns the length without the terminator; too small a buffer returns the size it needs.
            if (written < buffer.Length)
            {
                return new string(buffer, 0, (int)written);
            }

            if (written > short.MaxValue)
            {
                return null;
            }

            buffer = new char[written];
        }

        return null;
    }

    // HRESULT AssocQueryStringW(ASSOCF flags, ASSOCSTR str, LPCWSTR pszAssoc, LPCWSTR pszExtra, LPWSTR pszOut,
    //                           DWORD *pcchOut);  -- shlwapi.h
    [LibraryImport("shlwapi.dll", EntryPoint = "AssocQueryStringW", StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial int AssocQueryString(
        uint flags, int str, string pszAssoc, string? pszExtra, char* pszOut, ref uint pcchOut);

    // void SHChangeNotify(LONG wEventId, UINT uFlags, LPCVOID dwItem1, LPCVOID dwItem2);  -- shlobj_core.h
    [LibraryImport("shell32.dll", EntryPoint = "SHChangeNotify")]
    private static partial void SHChangeNotify(int wEventId, uint uFlags, nint dwItem1, nint dwItem2);

    // HRESULT SHOpenWithDialog(HWND hwndParent, const OPENASINFO *poainfo);  -- shlobj_core.h
    [LibraryImport("shell32.dll", EntryPoint = "SHOpenWithDialog")]
    private static unsafe partial int SHOpenWithDialog(nint hwndParent, OpenAsInfo* poainfo);

    // DWORD GetLongPathNameW(LPCWSTR lpszShortPath, LPWSTR lpszLongPath, DWORD cchBuffer);  -- fileapi.h
    [LibraryImport("kernel32.dll", EntryPoint = "GetLongPathNameW", SetLastError = true,
        StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial uint GetLongPathName(string lpszShortPath, char* lpszLongPath, uint cchBuffer);

    // typedef struct _openasinfo { LPCWSTR pcszFile; LPCWSTR pcszClass; OPEN_AS_INFO_FLAGS oaifInFlags; }
    // OPENASINFO;  -- shlobj_core.h. Strings are marshalled by hand so the struct stays blittable.
    [StructLayout(LayoutKind.Sequential)]
    private struct OpenAsInfo
    {
        public nint pcszFile;
        public nint pcszClass;
        public int oaifInFlags;
    }
}
