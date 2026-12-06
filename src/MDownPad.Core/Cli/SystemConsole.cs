using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace MDownPad.Core.Cli;

/// <summary>
/// The real console for console mode. On Windows <c>mdownpad.exe</c> is a GUI program, so it has no console of its own:
/// output that is not redirected goes to the console of the shell that started it (<c>AttachConsole</c>), written
/// as UTF-16 so the console's code page does not matter.
/// </summary>
public sealed partial class SystemConsole : IConsoleIo, IDisposable
{
    private const int DefaultWidth = 80;

    private readonly Stream? output;
    private readonly Stream? error;
    private readonly SafeFileHandle? console;
    private readonly uint? originalMode;

    private SystemConsole(Stream? output, Stream? error, SafeFileHandle? console, uint? originalMode, int width, bool color)
    {
        this.output = output;
        this.error = error;
        this.console = console;
        this.originalMode = originalMode;
        Width = width;
        Color = color;
    }

    public int Width { get; }

    public bool Color { get; }

    /// <summary>Runs a console plan on the real console and returns the exit code.</summary>
    public static int Run(LaunchPlan plan)
    {
        using var io = Open();
        try
        {
            return ConsoleRunner.Run(plan, io);
        }
        catch (IOException)
        {
            // The reader went away (e.g. "mdownpad -mode cmd big.md | head"): nothing more to print.
            return 0;
        }
    }

    /// <summary>What standard input is connected to; see <see cref="StdinKind"/>.</summary>
    public static StdinKind ProbeStdin()
    {
        try
        {
            return OperatingSystem.IsWindows() ? ProbeWindowsStdin() : ProbeUnixStdin();
        }
        catch (Exception)
        {
            // Never keep the window from opening because the probe failed.
            return StdinKind.Other;
        }
    }

    public byte[] ReadStandardInput()
    {
        using var stdin = Console.OpenStandardInput();
        using var buffer = new MemoryStream();
        stdin.CopyTo(buffer);
        return buffer.ToArray();
    }

    public void Write(string text) => WriteTo(output, text);

    public void WriteError(string text) => WriteTo(error ?? (console is null ? output : null), text);

    public void Dispose()
    {
        if (console is not null && originalMode is { } mode && OperatingSystem.IsWindows())
        {
            SetConsoleMode(console, mode);
        }

        output?.Flush();
        error?.Flush();
        console?.Dispose();
    }

    /// <summary>Writes to <paramref name="stream"/>, or to the attached Windows console when it is null.</summary>
    private void WriteTo(Stream? stream, string text)
    {
        if (stream is not null)
        {
            stream.Write(Encoding.UTF8.GetBytes(text));
            stream.Flush();
        }
        else if (console is not null && OperatingSystem.IsWindows())
        {
            WriteConsole(console, text.Replace("\n", "\r\n"));
        }
    }

    private static SystemConsole Open()
    {
        if (!OperatingSystem.IsWindows())
        {
            var redirected = Console.IsOutputRedirected;
            var width = redirected ? ColumnsOrDefault() : SafeWindowWidth();
            return new SystemConsole(
                Console.OpenStandardOutput(), Console.OpenStandardError(), null, null, width, !redirected && ColorAllowed());
        }

        return OpenWindows();
    }

    [SupportedOSPlatform("windows")]
    private static SystemConsole OpenWindows()
    {
        var outIsFile = IsPipeOrFile(GetStdHandle(StdOutputHandle));
        var errIsFile = IsPipeOrFile(GetStdHandle(StdErrorHandle));
        var outStream = outIsFile ? Console.OpenStandardOutput() : null;
        var errStream = errIsFile ? Console.OpenStandardError() : null;
        if (outIsFile && errIsFile)
        {
            return new SystemConsole(outStream, errStream, null, null, ColumnsOrDefault(), false);
        }

        // Some output goes to a console: the one of the shell that started MDownPad.
        AttachConsole(AttachParentProcess);
        var handle = CreateFile("CONOUT$", GenericRead | GenericWrite, FileShareRead | FileShareWrite, 0, OpenExisting, 0, 0);
        if (handle.IsInvalid)
        {
            handle.Dispose();
            return new SystemConsole(outStream, errStream, null, null, ColumnsOrDefault(), false);
        }

        uint? original = null;
        var color = false;
        if (GetConsoleMode(handle, out var mode))
        {
            original = mode;
            color = !outIsFile && ColorAllowed()
                    && SetConsoleMode(handle, mode | EnableProcessedOutput | EnableVirtualTerminalProcessing);
        }

        var width = outIsFile ? ColumnsOrDefault() : ConsoleWidth(handle);

        // The shell has already printed its prompt: start below it.
        if (!outIsFile)
        {
            WriteConsole(handle, "\r\n");
        }

        return new SystemConsole(outStream, errStream, handle, original, width, color);
    }

    private static bool ColorAllowed() =>
        string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NO_COLOR"))
        && Environment.GetEnvironmentVariable("TERM") != "dumb";

    private static int ColumnsOrDefault() =>
        int.TryParse(Environment.GetEnvironmentVariable("COLUMNS"), out var columns) && columns > 0 ? columns : DefaultWidth;

    private static int SafeWindowWidth()
    {
        try
        {
            var width = Console.WindowWidth;
            return width > 0 ? width : ColumnsOrDefault();
        }
        catch (Exception e) when (e is IOException or PlatformNotSupportedException or InvalidOperationException)
        {
            return ColumnsOrDefault();
        }
    }

    private static StdinKind ProbeUnixStdin()
    {
        if (!Console.IsInputRedirected)
        {
            return StdinKind.Terminal;
        }

        // Linux names what descriptor 0 is: "pipe:[123]", a file path, "/dev/null", "socket:[45]", ...
        var target = new FileInfo("/proc/self/fd/0").LinkTarget;
        if (target is null)
        {
            return StdinKind.Other;
        }

        if (target.StartsWith("pipe:", StringComparison.Ordinal))
        {
            return StdinKind.Data;
        }

        return target.StartsWith('/') && !target.StartsWith("/dev/", StringComparison.Ordinal) && File.Exists(target)
            ? StdinKind.Data
            : StdinKind.Other;
    }

    [SupportedOSPlatform("windows")]
    private static StdinKind ProbeWindowsStdin()
    {
        var handle = GetStdHandle(StdInputHandle);
        if (handle is 0 or -1)
        {
            return StdinKind.Other;
        }

        return GetFileType(handle) switch
        {
            FileTypeDisk or FileTypePipe => StdinKind.Data,
            FileTypeChar => GetConsoleMode(handle, out _) ? StdinKind.Terminal : StdinKind.Other, // NUL is a char device
            _ => StdinKind.Other,
        };
    }

    [SupportedOSPlatform("windows")]
    private static bool IsPipeOrFile(nint handle) =>
        handle is not (0 or -1) && GetFileType(handle) is FileTypeDisk or FileTypePipe;

    [SupportedOSPlatform("windows")]
    private static int ConsoleWidth(SafeFileHandle handle) =>
        GetConsoleScreenBufferInfo(handle, out var info) && info.WindowRight > info.WindowLeft
            ? info.WindowRight - info.WindowLeft + 1
            : DefaultWidth;

    [SupportedOSPlatform("windows")]
    private static unsafe void WriteConsole(SafeFileHandle handle, string text)
    {
        fixed (char* p = text)
        {
            WriteConsoleW(handle, p, (uint)text.Length, out _, 0);
        }
    }

    private const int StdInputHandle = -10;
    private const int StdOutputHandle = -11;
    private const int StdErrorHandle = -12;
    private const uint AttachParentProcess = unchecked((uint)-1);
    private const uint FileTypeDisk = 1;
    private const uint FileTypeChar = 2;
    private const uint FileTypePipe = 3;
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint FileShareRead = 1;
    private const uint FileShareWrite = 2;
    private const uint OpenExisting = 3;
    private const uint EnableProcessedOutput = 0x1;
    private const uint EnableVirtualTerminalProcessing = 0x4;

    [StructLayout(LayoutKind.Sequential)]
    private struct ConsoleScreenBufferInfo
    {
        public short SizeX;
        public short SizeY;
        public short CursorX;
        public short CursorY;
        public ushort Attributes;
        public short WindowLeft;
        public short WindowTop;
        public short WindowRight;
        public short WindowBottom;
        public short MaxSizeX;
        public short MaxSizeY;
    }

    [LibraryImport("kernel32.dll")]
    private static partial nint GetStdHandle(int nStdHandle);

    [LibraryImport("kernel32.dll")]
    private static partial uint GetFileType(nint hFile);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachConsole(uint dwProcessId);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial SafeFileHandle CreateFile(
        string lpFileName, uint dwDesiredAccess, uint dwShareMode, nint lpSecurityAttributes,
        uint dwCreationDisposition, uint dwFlagsAndAttributes, nint hTemplateFile);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetConsoleMode(nint hConsoleHandle, out uint lpMode);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetConsoleMode(SafeFileHandle hConsoleHandle, out uint lpMode);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetConsoleMode(SafeFileHandle hConsoleHandle, uint dwMode);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetConsoleScreenBufferInfo(SafeFileHandle hConsoleOutput, out ConsoleScreenBufferInfo info);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool WriteConsoleW(
        SafeFileHandle hConsoleOutput, char* lpBuffer, uint nNumberOfCharsToWrite, out uint lpNumberOfCharsWritten, nint lpReserved);
}
