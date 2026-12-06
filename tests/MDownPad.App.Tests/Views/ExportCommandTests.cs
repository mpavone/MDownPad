using System.Diagnostics;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using MDownPad.App.Services;
using MDownPad.App.Tests.Fakes;
using MDownPad.App.ViewModels;
using MDownPad.App.Views;
using MDownPad.Core.Association;
using MDownPad.Core.Files;
using MDownPad.Core.Settings;

namespace MDownPad.App.Tests.Views;

public sealed class ExportCommandTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mdownpad-exportcmd-").FullName;
    private readonly FakeDialogService _dialogs = new();
    private readonly AppSettings _settings = new();
    private readonly List<ProcessStartInfo> _started = [];
    private readonly List<DocumentViewModel> _tabs = [];
    private readonly List<Action> _cleanup = [];

    public void Dispose()
    {
        foreach (var action in _cleanup)
        {
            action();
        }

        foreach (var tab in _tabs)
        {
            tab.Dispose();
        }

        Directory.Delete(_dir, recursive: true);
    }

    [AvaloniaFact]
    public async Task Export_WritesHtmlToPickedPath()
    {
        var tab = Tab("# Hello\n\nbody\n");
        var target = Path.Combine(_dir, "out.html");
        _dialogs.ExportPaths.Enqueue(target);

        await Commands().ExportAsync(tab);

        var bytes = await File.ReadAllBytesAsync(target);
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
        var html = Encoding.UTF8.GetString(bytes);
        Assert.StartsWith("<!DOCTYPE html>", html);
        Assert.Contains("<title>Hello</title>", html);
    }

    [AvaloniaFact]
    public async Task Export_Cancelled_WritesNothing()
    {
        _dialogs.ExportPaths.Enqueue(null);

        await Commands().ExportAsync(Tab("# x"));

        Assert.Empty(Directory.GetFiles(_dir));
        Assert.Empty(_dialogs.Errors);
    }

    [AvaloniaFact]
    public async Task Export_SuggestsBaseNameHtml()
    {
        var path = Path.Combine(_dir, "notes.md");
        await File.WriteAllTextAsync(path, "# n");
        _dialogs.ExportPaths.Enqueue(null);
        _dialogs.ExportPaths.Enqueue(null);

        await Commands().ExportAsync(Open(path));
        await Commands().ExportAsync(Tab("x"));

        Assert.Equal(["PickExportPath:notes.html", "PickExportPath:Untitled.html"], _dialogs.Calls);
    }

    [AvaloniaFact]
    public async Task Export_UsesUnsavedEditorText()
    {
        var path = Path.Combine(_dir, "doc.md");
        await File.WriteAllTextAsync(path, "# On disk");
        var tab = Open(path);
        tab.Document.Text = "# In editor";
        var target = Path.Combine(_dir, "out.html");
        _dialogs.ExportPaths.Enqueue(target);

        await Commands().ExportAsync(tab);

        var html = await File.ReadAllTextAsync(target);
        Assert.Contains("In editor", html);
        Assert.DoesNotContain("On disk", html);
    }

    [AvaloniaFact]
    public async Task OpenInBrowser_WritesCacheFile_AndLaunchesIt()
    {
        var path = Path.Combine(_dir, "My Docs", "doc.md");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, "# Page");
        var tab = Open(path);
        var cache = Path.Combine(_dir, "cache");

        await Commands(cache).OpenInBrowserAsync(tab);

        var file = Assert.Single(Directory.GetFiles(Path.Combine(cache, "browser-preview")));
        Assert.Matches("^[0-9a-f]{16}\\.html$", Path.GetFileName(file));
        var html = await File.ReadAllTextAsync(file);
        Assert.Contains("<base href=\"" + new Uri(Path.GetDirectoryName(path)! + "/").AbsoluteUri + "\">", html);
        Assert.Equal(file, Assert.Single(Assert.Single(_started).ArgumentList));

        // The same tab reuses the same file.
        await Commands(cache).OpenInBrowserAsync(tab);
        Assert.Single(Directory.GetFiles(Path.Combine(cache, "browser-preview")));
    }

    [AvaloniaFact]
    public async Task OpenInBrowser_RespectsTabRemoteImageState()
    {
        var cache = Path.Combine(_dir, "cache");
        var tab = Tab("![a](https://example.com/a.png)");

        await Commands(cache).OpenInBrowserAsync(tab);
        var file = Directory.GetFiles(Path.Combine(cache, "browser-preview")).Single();
        Assert.DoesNotContain("img-src data: http:", await File.ReadAllTextAsync(file));
        Assert.DoesNotContain("<img", await File.ReadAllTextAsync(file));

        tab.RemoteImagesAllowed = true;
        await Commands(cache).OpenInBrowserAsync(tab);
        var allowed = await File.ReadAllTextAsync(file);
        Assert.Contains("img-src data: http: https:", allowed);
        Assert.Contains("<img src=\"https://example.com/a.png\"", allowed);
    }

    [AvaloniaFact]
    public async Task Export_WriteFails_ShowsError()
    {
        _dialogs.ExportPaths.Enqueue(Path.Combine(_dir, "missing-folder", "out.html"));

        await Commands().ExportAsync(Tab("# x"));

        Assert.Single(_dialogs.Errors);
    }

    [Fact]
    public void CleanPreviewCache_RemovesOnlyOldHtml()
    {
        var folder = HtmlExportCommands.PreviewDirectory(_dir);
        Directory.CreateDirectory(folder);
        var old = Path.Combine(folder, "old.html");
        var fresh = Path.Combine(folder, "fresh.html");
        File.WriteAllText(old, "x");
        File.WriteAllText(fresh, "x");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-2));

        HtmlExportCommands.CleanPreviewCache(_dir, DateTime.UtcNow);

        Assert.False(File.Exists(old));
        Assert.True(File.Exists(fresh));
    }

    [AvaloniaFact]
    public async Task Export_UnexpectedException_ShowsError()
    {
        _dialogs.ExportPaths.Enqueue(Path.Combine(_dir, "out.html"));
        _dialogs.OnCall = call =>
        {
            if (call.StartsWith("PickExportPath", StringComparison.Ordinal))
            {
                throw new DivideByZeroException("boom");
            }
        };

        await Commands().ExportAsync(Tab("# x"));

        Assert.Contains("boom", Assert.Single(_dialogs.Errors));
    }

    [AvaloniaFact]
    public async Task OpenInBrowser_UnexpectedLaunchException_ShowsError()
    {
        var commands = new HtmlExportCommands(
            _dialogs,
            new PlatformLauncher(_ => throw new DivideByZeroException("boom"), HostOs.Linux, "", () => "",
                p => p == PlatformLauncher.FallbackXdgOpen),
            _settings,
            Path.Combine(_dir, "cache"));

        await commands.OpenInBrowserAsync(Tab("# x"));

        Assert.Contains("boom", Assert.Single(_dialogs.Errors));
    }

    [AvaloniaFact]
    public async Task OpenInBrowser_BrowserNotLaunchable_ShowsErrorWithFilePath()
    {
        var cache = Path.Combine(_dir, "cache");
        var commands = new HtmlExportCommands(
            _dialogs,
            new PlatformLauncher(_ => throw new System.ComponentModel.Win32Exception("none"), HostOs.Linux, "",
                () => "", p => p == PlatformLauncher.FallbackXdgOpen),
            _settings,
            cache);

        await commands.OpenInBrowserAsync(Tab("# x"));

        var error = Assert.Single(_dialogs.Errors);
        Assert.Contains(HtmlExportCommands.PreviewDirectory(cache), error);
        Assert.Contains(".html", error);
    }

    [AvaloniaFact]
    public async Task OpenInBrowser_XdgOpenMissing_ShowsError()
    {
        var commands = new HtmlExportCommands(
            _dialogs,
            new PlatformLauncher(_started.Add, HostOs.Linux, "", () => "", _ => false),
            _settings,
            Path.Combine(_dir, "cache"));

        await commands.OpenInBrowserAsync(Tab("# x"));

        Assert.Empty(_started);
        Assert.Contains(".html", Assert.Single(_dialogs.Errors));
    }

    [AvaloniaFact]
    public void CtrlShiftE_InvokesExport()
    {
        var (window, _) = ShowWindow();
        _dialogs.ExportPaths.Enqueue(null);

        Press(window, Key.E);

        Assert.Equal(["PickExportPath:Untitled.html"], _dialogs.Calls);
    }

    [AvaloniaFact]
    public void CtrlShiftB_InvokesOpenInBrowser()
    {
        var (window, _) = ShowWindow();

        Press(window, Key.B);
        for (var i = 0; i < 200 && _started.Count == 0; i++)
        {
            Thread.Sleep(10);
            Dispatcher.UIThread.RunJobs();
        }

        Assert.EndsWith(".html", Assert.Single(Assert.Single(_started).ArgumentList));
    }

    private (MainWindow Window, MainWindowViewModel Vm) ShowWindow()
    {
        var workspace = new Workspace(
            new DocumentServices(new DocumentFileService(), _dialogs, TimeSpan.FromMilliseconds(150),
                action => Dispatcher.UIThread.Post(action)),
            _settings);
        var vm = workspace.CreateWindow();
        workspace.LastActiveWindow = vm;
        vm.NewTab();
        var window = new MainWindow { Width = 800, Height = 600, DataContext = vm, ExportCommandsOverride = Commands() };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        _cleanup.Add(() =>
        {
            vm.RemoveAllTabs();
            window.Close();
        });
        return (window, vm);
    }

    private static void Press(Window window, Key key)
    {
        const RawInputModifiers mods = RawInputModifiers.Control | RawInputModifiers.Shift;
        window.KeyPress(key, mods, PhysicalKey.None, null);
        window.KeyRelease(key, mods, PhysicalKey.None, null);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void MenuItems_HaveShortcuts()
    {
        var workspace = new Workspace(
            new DocumentServices(new DocumentFileService(), _dialogs, TimeSpan.FromMilliseconds(150),
                action => Dispatcher.UIThread.Post(action)),
            _settings);
        var vm = workspace.CreateWindow();
        var window = new MainWindow { DataContext = vm };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(new KeyGesture(Key.E, KeyModifiers.Control | KeyModifiers.Shift), window.ExportHtmlItem.InputGesture);
            Assert.Equal(new KeyGesture(Key.B, KeyModifiers.Control | KeyModifiers.Shift), window.OpenInBrowserItem.InputGesture);
        }
        finally
        {
            vm.RemoveAllTabs();
            window.Close();
        }
    }

    private DocumentServices Services() => new(
        new DocumentFileService(), _dialogs, TimeSpan.FromMilliseconds(150), action => Dispatcher.UIThread.Post(action));

    private DocumentViewModel Open(string path)
    {
        var tab = DocumentViewModel.Open(path, Services());
        _tabs.Add(tab);
        return tab;
    }

    private DocumentViewModel Tab(string text)
    {
        var tab = DocumentViewModel.CreateNew(Services());
        tab.Document.Text = text;
        _tabs.Add(tab);
        return tab;
    }

    private HtmlExportCommands Commands(string? cache = null) => new(
        _dialogs,
        new PlatformLauncher(_started.Add, HostOs.Linux, "", () => "", p => p == PlatformLauncher.FallbackXdgOpen),
        _settings,
        cache ?? Path.Combine(_dir, "cache"));
}
