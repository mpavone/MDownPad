using MDownPad.Core.Diagnostics;

namespace MDownPad.Core.Tests.Diagnostics;

public sealed class CrashLogTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mdownpad-crash-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void CrashLog_WritesFileWithExceptionText()
    {
        var path = CrashLog.Write(_dir, new InvalidOperationException("boom"));

        Assert.StartsWith(Path.Combine(_dir, "crash-"), path);
        Assert.EndsWith(".log", path);
        var text = File.ReadAllText(path);
        Assert.Contains("boom", text);
        Assert.Contains("InvalidOperationException", text);
        Assert.Contains(AppInfo.Version, text);
    }

    [Fact]
    public void CrashLog_TwoWritesSameSecond_KeepBoth()
    {
        var paths = Enumerable.Range(0, 5).Select(i => CrashLog.Write(_dir, new Exception($"err{i}"))).ToArray();

        Assert.Equal(5, paths.Distinct().Count());
        for (var i = 0; i < 5; i++)
        {
            Assert.Contains($"err{i}", File.ReadAllText(paths[i]));
        }
    }

    [Fact]
    public void CrashLog_CreatesMissingCacheDir()
    {
        var nested = Path.Combine(_dir, "a", "b");

        var path = CrashLog.Write(nested, new Exception("x"));

        Assert.True(File.Exists(path));
    }

    [Fact]
    public void CrashLog_UnwritableDir_ReturnsEmpty()
    {
        var blocker = Path.Combine(_dir, "file");
        File.WriteAllText(blocker, "x");

        // A directory path that is actually a file cannot be created or written to.
        var path = CrashLog.Write(Path.Combine(blocker, "sub"), new Exception("x"));

        Assert.Equal("", path);
    }
}
