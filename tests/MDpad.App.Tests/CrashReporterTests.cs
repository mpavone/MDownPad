using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using MDpad.App.Services;
using MDpad.App.Tests.Fakes;
using MDpad.App.ViewModels;
using MDpad.Core.Files;
using MDpad.Core.Settings;

namespace MDpad.App.Tests;

public sealed class CrashReporterTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mdpad-crash-").FullName;
    private readonly FakeDialogService _dialogs = new();
    private readonly Workspace _workspace;
    private readonly List<string> _shownLogs = [];
    private readonly Queue<TaskCompletionSource<CrashChoice>> _answers = new();
    private readonly List<int> _exits = [];

    public CrashReporterTests()
    {
        _workspace = new Workspace(
            new DocumentServices(new DocumentFileService(), _dialogs, TimeSpan.FromMilliseconds(150), action => action()),
            new AppSettings());
    }

    private string CacheDir => Path.Combine(_dir, "cache");

    public void Dispose()
    {
        foreach (var tab in _workspace.Windows.SelectMany(w => w.Tabs))
        {
            tab.Dispose();
        }

        Directory.Delete(_dir, recursive: true);
    }

    [AvaloniaFact]
    public void Report_WritesLogAndShowsDialogOnce()
    {
        var pending = Answer();
        var reporter = NewReporter();

        reporter.Report(new InvalidOperationException("first"));
        reporter.Report(new InvalidOperationException("second"));

        var logs = Directory.GetFiles(CacheDir, "crash-*.log");
        Assert.Equal(2, logs.Length);
        Assert.Contains(Assert.Single(_shownLogs), logs);
        Assert.Contains("first", File.ReadAllText(_shownLogs[0]));
        Assert.Empty(_exits);
        pending.SetResult(CrashChoice.ExitWithoutSaving);
    }

    [AvaloniaFact]
    public async Task SaveAndExit_SavesDirtyDocumentsWithoutAskingThenExits()
    {
        var window = _workspace.CreateWindow();
        _workspace.LastActiveWindow = window;
        _workspace.OpenPaths([Write("a.md", "a")]);
        window.Tabs[0].Document.Insert(0, "edit ");
        window.NewTab();
        window.ActiveTab!.Document.Insert(0, "draft");
        var untitledTarget = Path.Combine(_dir, "draft.md");
        _dialogs.SavePaths.Enqueue(untitledTarget);
        Answer().SetResult(CrashChoice.SaveAndExit);

        NewReporter().Report(new InvalidOperationException("boom"));
        await PumpUntil(() => _exits.Count > 0);

        Assert.Equal("edit a", File.ReadAllText(Path.Combine(_dir, "a.md")));
        Assert.Equal("draft", File.ReadAllText(untitledTarget));
        Assert.DoesNotContain(_dialogs.Calls, c => c.StartsWith("AskSave", StringComparison.Ordinal));
        Assert.Empty(_workspace.Windows);
        Assert.Single(_exits);
    }

    [AvaloniaFact]
    public async Task SaveAndExit_SaveCancelled_ShowsDialogAgain()
    {
        var window = _workspace.CreateWindow();
        window.NewTab();
        window.ActiveTab!.Document.Insert(0, "draft");
        _dialogs.SavePaths.Enqueue(null);
        Answer().SetResult(CrashChoice.SaveAndExit);
        var second = Answer();

        NewReporter().Report(new InvalidOperationException("boom"));
        await PumpUntil(() => _shownLogs.Count == 2);

        Assert.Empty(_exits);
        Assert.Same(window, Assert.Single(_workspace.Windows));
        Assert.Equal(_shownLogs[0], _shownLogs[1]);
        second.SetResult(CrashChoice.ExitWithoutSaving);
        await PumpUntil(() => _exits.Count > 0);
        Assert.Empty(_workspace.Windows);
    }

    [AvaloniaFact]
    public async Task ExitWithoutSaving_RemovesWindowsWithoutSavingThenExits()
    {
        var window = _workspace.CreateWindow();
        _workspace.LastActiveWindow = window;
        var path = Write("a.md", "a");
        _workspace.OpenPaths([path]);
        window.Tabs[0].Document.Insert(0, "edit ");
        Answer().SetResult(CrashChoice.ExitWithoutSaving);

        NewReporter().Report(new InvalidOperationException("boom"));
        await PumpUntil(() => _exits.Count > 0);

        Assert.Equal("a", File.ReadAllText(path));
        Assert.Empty(_dialogs.Calls);
        Assert.Empty(_workspace.Windows);
    }

    [AvaloniaFact]
    public async Task DialogFails_LogsAndExits()
    {
        Answer().SetException(new InvalidOperationException("dialog broke"));

        NewReporter().Report(new InvalidOperationException("boom"));
        await PumpUntil(() => _exits.Count > 0);

        var logs = Directory.GetFiles(CacheDir, "crash-*.log").Select(File.ReadAllText).ToList();
        Assert.Contains(logs, text => text.Contains("dialog broke", StringComparison.Ordinal));
        Assert.Single(_exits);
    }

    private CrashReporter NewReporter() => new(
        CacheDir,
        _workspace,
        logPath =>
        {
            _shownLogs.Add(logPath);
            return _answers.Dequeue().Task;
        },
        _exits.Add);

    private TaskCompletionSource<CrashChoice> Answer()
    {
        var answer = new TaskCompletionSource<CrashChoice>();
        _answers.Enqueue(answer);
        return answer;
    }

    private string Write(string name, string text)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, text);
        return path;
    }

    private static async Task PumpUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out.");
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }
}
