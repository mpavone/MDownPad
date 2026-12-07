using System.Diagnostics;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MDownPad.App.Editor;
using MDownPad.App.Preview;
using MDownPad.App.Services;
using MDownPad.App.Tests.Fakes;
using MDownPad.App.ViewModels;
using MDownPad.App.Views;
using MDownPad.Core.Settings;

namespace MDownPad.App.Tests;

/// <summary>
/// Settings persistence and live application through a real <see cref="AppServices"/> pointed at a temporary
/// settings directory (never the user's settings).
/// </summary>
public sealed class SettingsWiringTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mdownpad-settingswiring-").FullName;
    private readonly FakeDialogService _dialogs = new();
    private readonly List<ProcessStartInfo> _started = [];
    private readonly List<MainWindow> _windows = [];
    private readonly AppServices _services;

    public SettingsWiringTests()
    {
        _services = CreateServices(_dir);
    }

    private Workspace Workspace => _services.Workspace;

    private string SettingsFile => _services.Paths.SettingsFile;

    public void Dispose()
    {
        foreach (var vm in Workspace.Windows.ToList())
        {
            vm.RemoveAllTabs();
        }

        foreach (var window in _windows)
        {
            window.Close();
        }

        Dispatcher.UIThread.RunJobs();
        App.ApplyTheme(ThemePreference.System);
        Directory.Delete(_dir, recursive: true);
    }

    // ---- Zoom ----

    [AvaloniaFact]
    public void ZoomIn_IncreasesBy0_1_ClampedAt3()
    {
        var (window, vm) = ShowWindow();
        var view = ShowDocument(window, vm, "doc.md", "# Title\n\nBody text.");

        Press(window, Key.OemPlus);

        Assert.Equal(1.1, _services.Settings.Zoom, 3);
        Assert.Equal(EditorSetup.BaseFontSize * 1.1, view.Editor.FontSize, 3);
        Assert.Equal(1.1, view.Preview.FontScale, 3);
        Assert.Equal(PreviewPanel.BaseFontSize * 1.1, BodyText(view).FontSize, 3);
        Assert.Equal(28 * 1.1, HeadingText(view).FontSize, 3);
        Assert.Equal(1.1, Reload().Zoom, 3);

        for (var i = 0; i < 30; i++)
        {
            vm.ZoomIn();
        }

        Dispatcher.UIThread.RunJobs();
        Assert.Equal(3.0, _services.Settings.Zoom, 3);
        Assert.Equal(EditorSetup.BaseFontSize * 3, view.Editor.FontSize, 3);
        Assert.Equal(28 * 3.0, HeadingText(view).FontSize, 3);
        Assert.Equal(3.0, Reload().Zoom, 3);
    }

    [AvaloniaFact]
    public void ZoomReset_Returns1()
    {
        var (window, vm) = ShowWindow();
        var view = ShowDocument(window, vm, "doc.md", "# Title\n\nBody text.");
        vm.ZoomIn();
        vm.ZoomIn();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(1.2, Reload().Zoom, 3);

        Press(window, Key.D0);

        Assert.Equal(1.0, _services.Settings.Zoom, 3);
        Assert.Equal(EditorSetup.BaseFontSize, view.Editor.FontSize, 3);
        Assert.Equal(PreviewPanel.BaseFontSize, BodyText(view).FontSize, 3);
        Assert.Equal(28, HeadingText(view).FontSize, 3);
        Assert.Equal(1.0, Reload().Zoom, 3);
    }

    [AvaloniaFact]
    public void PersistedZoom_AppliesToNewViews()
    {
        _services.Settings.Zoom = 1.5;
        var (window, vm) = ShowWindow();

        var view = ShowDocument(window, vm, "doc.md", "# Title\n\nBody text.");

        Assert.Equal(EditorSetup.BaseFontSize * 1.5, view.Editor.FontSize, 3);
        Assert.Equal(28 * 1.5, HeadingText(view).FontSize, 3);
    }

    // ---- Theme ----

    [AvaloniaFact]
    public void ThemeDark_SetsRequestedThemeVariant()
    {
        var (window, vm) = ShowWindow();

        vm.Theme = ThemePreference.Dark;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(ThemeVariant.Dark, Application.Current!.RequestedThemeVariant);
        Assert.Equal(ThemeVariant.Dark, window.ActualThemeVariant);
        // Preview colors come from theme resources, so they follow the theme.
        Assert.True(window.TryFindResource("MdLinkBrush", window.ActualThemeVariant, out var brush));
        Assert.Equal(Color.Parse("#4493F8"), Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color);
        Assert.Equal(ThemePreference.Dark, Reload().Theme);

        App.ApplyTheme(ThemePreference.Light);
        Assert.Equal(ThemeVariant.Light, Application.Current.RequestedThemeVariant);
        App.ApplyTheme(ThemePreference.System);
        Assert.Equal(ThemeVariant.Default, Application.Current.RequestedThemeVariant);
    }

    // ---- Scroll sync and word wrap ----

    [AvaloniaFact]
    public void ScrollSyncChange_IsPersisted()
    {
        var (_, vm) = ShowWindow();

        vm.ScrollSync = ScrollSyncMode.Both;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(ScrollSyncMode.Both, Reload().ScrollSync);

        vm.IsScrollSyncOn = false;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(ScrollSyncMode.Off, Reload().ScrollSync);
    }

    [AvaloniaFact]
    public void SeveralChangesAtOnce_AreWrittenOnce()
    {
        var (_, vm) = ShowWindow();
        var before = _services.SettingsWriteCount;

        vm.WordWrap = false;
        vm.Theme = ThemePreference.Light;
        vm.ZoomIn();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(before + 1, _services.SettingsWriteCount);
        var reloaded = Reload();
        Assert.False(reloaded.WordWrap);
        Assert.Equal(ThemePreference.Light, reloaded.Theme);
        Assert.Equal(1.1, reloaded.Zoom, 3);
    }

    [AvaloniaFact]
    public void WordWrapChange_AppliesToAllOpenEditorsAtOnce()
    {
        var (window, vm) = ShowWindow();
        var first = ShowDocument(window, vm, "a.md", "a");
        var second = ShowDocument(window, vm, "b.md", "b");
        Assert.True(first.Editor.WordWrap && second.Editor.WordWrap);

        vm.WordWrap = false;
        Dispatcher.UIThread.RunJobs();

        Assert.False(first.Editor.WordWrap);
        Assert.False(second.Editor.WordWrap);
        Assert.False(Reload().WordWrap);
    }

    [AvaloniaFact]
    public void ShowLineNumbersChange_AppliesToAllOpenEditorsAtOnce()
    {
        var (window, vm) = ShowWindow();
        var first = ShowDocument(window, vm, "a.md", "a");
        var second = ShowDocument(window, vm, "b.md", "b");
        Assert.True(first.Editor.ShowLineNumbers && second.Editor.ShowLineNumbers);

        vm.ShowLineNumbers = false;
        Dispatcher.UIThread.RunJobs();

        Assert.False(first.Editor.ShowLineNumbers);
        Assert.False(second.Editor.ShowLineNumbers);
        Assert.False(Reload().ShowLineNumbers);
    }

    [AvaloniaFact]
    public void LoadRemoteImagesChange_IsPersisted()
    {
        var (window, vm) = ShowWindow();
        var item = window.FindControl<MenuItem>("LoadRemoteImagesItem")!;
        Assert.False(item.IsChecked);

        vm.LoadRemoteImages = true;
        Dispatcher.UIThread.RunJobs();

        Assert.True(_services.Settings.LoadRemoteImages);
        Assert.True(item.IsChecked);
        Assert.True(Reload().LoadRemoteImages);

        vm.LoadRemoteImages = false;
        Dispatcher.UIThread.RunJobs();
        Assert.False(Reload().LoadRemoteImages);
    }

    [AvaloniaFact]
    public void ScrollSyncChange_SyncsOpenViews()
    {
        _services.Settings.ScrollSync = ScrollSyncMode.Off;
        var (window, vm) = ShowWindow();
        var view = ShowDocument(window, vm, "long.md", LongDocument());
        vm.ActiveTab!.ViewMode = ViewMode.Split;
        Dispatcher.UIThread.RunJobs();
        view.Editor.ScrollToLine(100);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, PreviewOffset(view));

        vm.ScrollSync = ScrollSyncMode.EditorToPreview;
        Dispatcher.UIThread.RunJobs();

        Assert.True(PreviewOffset(view) > 0);
    }

    // ---- Splitter ----

    [AvaloniaFact]
    public void SplitterDrag_IsPersistedWhenTheDragEnds()
    {
        var (window, vm) = ShowWindow();
        var view = ShowDocument(window, vm, "doc.md", "text");
        vm.ActiveTab!.ViewMode = ViewMode.Split;
        Dispatcher.UIThread.RunJobs();
        var start = view.Splitter.TranslatePoint(new Point(2, 50), window)!.Value;
        var before = _services.SettingsWriteCount;

        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(start.WithX(start.X - 100));
        window.MouseMove(start.WithX(start.X - 200));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(before, _services.SettingsWriteCount);
        window.MouseUp(start.WithX(start.X - 200), MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(before + 1, _services.SettingsWriteCount);
        Assert.Equal(_services.Settings.SplitterRatio, Reload().SplitterRatio, 3);
        Assert.True(Reload().SplitterRatio < 0.45);
    }

    // ---- Recent files ----

    [AvaloniaFact]
    public void OpenFile_AppearsInOpenRecentMenu()
    {
        var (window, _) = ShowWindow();
        var older = Write("older.md", "x");
        var path = Write("my_notes.md", "y");

        Workspace.OpenPaths([older, path]);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal([path, older], RecentMenuPaths(window));
        Assert.Equal([path, older], Reload().RecentFiles);
    }

    [AvaloniaFact]
    public void SaveAs_AddsToRecentFiles()
    {
        var (window, vm) = ShowWindow();
        vm.NewTab();
        vm.ActiveTab!.Document.Insert(0, "draft");
        var path = Path.Combine(_dir, "saved.md");
        _dialogs.SavePaths.Enqueue(path);

        Assert.True(vm.ActiveTab.SaveAsync().Result);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal([path], RecentMenuPaths(window));
        Assert.Equal([path], Reload().RecentFiles);
    }

    [AvaloniaFact]
    public void RecentFiles_KeepTheLast10()
    {
        var (window, _) = ShowWindow();
        var paths = Enumerable.Range(0, 12).Select(i => Write($"f{i}.md", "x")).ToList();

        Workspace.OpenPaths(paths);
        Dispatcher.UIThread.RunJobs();

        var expected = paths.AsEnumerable().Reverse().Take(10).ToList();
        Assert.Equal(expected, RecentMenuPaths(window));
        Assert.Equal(expected, Reload().RecentFiles);
    }

    [AvaloniaFact]
    public void OpenRecent_MissingFile_ShowsErrorAndRemovesIt()
    {
        var (window, vm) = ShowWindow();
        var kept = Write("kept.md", "x");
        var gone = Write("gone.md", "y");
        Workspace.OpenPaths([kept, gone]);
        vm.RemoveAllTabs();
        File.Delete(gone);

        vm.OpenRecent(gone);
        Dispatcher.UIThread.RunJobs();

        Assert.Contains(_dialogs.Errors, e => e.Contains(gone, StringComparison.Ordinal));
        Assert.Empty(vm.Tabs);
        Assert.Equal([kept], RecentMenuPaths(window));
        Assert.Equal([kept], Reload().RecentFiles);
    }

    // ---- Window placement ----

    [AvaloniaFact]
    public void RestorePlacement_OffScreen_UsesDefault()
    {
        var window = new MainWindow();
        PixelRect[] screens = [new(0, 0, 1920, 1080)];

        Assert.False(window.RestorePlacement(new WindowPlacement(-5000, -4000, 800, 600, false), screens));
        Assert.False(window.RestorePlacement(new WindowPlacement(1900, 1070, 800, 600, true), screens));

        AssertDefaultPlacement(window);
    }

    [AvaloniaFact]
    public void RestorePlacement_NoScreens_UsesDefault()
    {
        var window = new MainWindow();

        Assert.False(window.RestorePlacement(new WindowPlacement(10, 10, 800, 600, false), []));
        Assert.False(window.RestorePlacement(null, [new PixelRect(0, 0, 1920, 1080)]));

        AssertDefaultPlacement(window);
    }

    [AvaloniaFact]
    public void RestorePlacement_OnScreen_AppliesSizePositionAndMaximized()
    {
        var window = new MainWindow();
        PixelRect[] screens = [new(0, 0, 1920, 1080), new(1920, 0, 2560, 1440)];

        Assert.True(window.RestorePlacement(new WindowPlacement(2000, 100, 900, 650, true), screens));

        Assert.Equal(900, window.Width);
        Assert.Equal(650, window.Height);
        Assert.Equal(new PixelPoint(2000, 100), window.Position);
        Assert.Equal(WindowStartupLocation.Manual, window.WindowStartupLocation);
        Assert.Equal(WindowState.Maximized, window.WindowState);
    }

    [AvaloniaFact]
    public void StartupPlacement_IsForTheFirstWindowOnly()
    {
        var placement = new WindowPlacement(10, 20, 800, 600, false);
        _services.Settings.Window = placement;

        Assert.Same(placement, _services.TakeStartupPlacement());
        Assert.Null(_services.TakeStartupPlacement());
    }

    [AvaloniaFact]
    public void ClosingWindow_SavesItsPlacement()
    {
        var (window, _) = ShowWindow();
        window.Width = 820;
        window.Height = 610;
        Dispatcher.UIThread.RunJobs();

        window.Close();
        Dispatcher.UIThread.RunJobs();

        var saved = Reload().Window;
        Assert.NotNull(saved);
        Assert.Equal(820, saved.Width);
        Assert.Equal(610, saved.Height);
        Assert.False(saved.Maximized);
    }

    // ---- Robustness ----

    [AvaloniaFact]
    public void SaveSettings_UnwritableLocation_DoesNotThrow()
    {
        // The settings directory cannot be created: a file stands where it should be.
        var blocker = Path.Combine(_dir, "blocked");
        File.WriteAllText(blocker, "not a directory");
        var services = CreateServices(_dir, configHome: Path.Combine(blocker, "config"));
        services.Settings.Zoom = 2;

        services.SaveSettings();
        Dispatcher.UIThread.RunJobs();
        services.FlushSettings();

        Assert.False(File.Exists(services.Paths.SettingsFile));
    }

    // ---- Focus ----

    [AvaloniaFact]
    public void SwitchingToPreview_MovesFocusOffTheEditor_EditingKeysChangeNothing()
    {
        var (window, vm) = ShowWindow();
        var view = ShowDocument(window, vm, "doc.md", "first line\nsecond line");
        var doc = vm.ActiveTab!;
        doc.ViewMode = ViewMode.Edit;
        Dispatcher.UIThread.RunJobs();
        view.Editor.TextArea.Focus();
        view.Editor.Document.Insert(0, "typed ");
        Dispatcher.UIThread.RunJobs();
        var text = doc.Document.Text;
        Assert.True(view.Editor.TextArea.IsKeyboardFocusWithin);

        Press(window, Key.D3);

        Assert.Equal(ViewMode.Preview, doc.ViewMode);
        Assert.False(view.Editor.IsKeyboardFocusWithin);
        Assert.True(view.Preview.IsKeyboardFocusWithin);
        Press(window, Key.X);
        Press(window, Key.V);
        Press(window, Key.Z);
        Press(window, Key.Back, RawInputModifiers.None);
        Assert.Equal(text, doc.Document.Text);
    }

    // ---- Helpers ----

    private AppServices CreateServices(string dir, string? configHome = null)
    {
        var config = configHome ?? Path.Combine(dir, "config");
        return new AppServices(
            new AppPaths(dir, HostOs.Linux, name => name switch
            {
                "XDG_CONFIG_HOME" => config,
                "XDG_CACHE_HOME" => Path.Combine(dir, "cache"),
                _ => null,
            }, dir),
            _dialogs,
            new FakeFileAssociation());
    }

    private static void AssertDefaultPlacement(MainWindow window)
    {
        var fresh = new MainWindow();
        Assert.Equal(fresh.Width, window.Width);
        Assert.Equal(fresh.Height, window.Height);
        Assert.Equal(fresh.Position, window.Position);
        Assert.Equal(fresh.WindowStartupLocation, window.WindowStartupLocation);
        Assert.Equal(WindowState.Normal, window.WindowState);
    }

    private AppSettings Reload() => new SettingsStore(SettingsFile).Load();

    private (MainWindow Window, MainWindowViewModel Vm) ShowWindow()
    {
        var vm = Workspace.CreateWindow();
        Workspace.LastActiveWindow = vm;
        var window = new MainWindow
        {
            Width = 1000,
            Height = 700,
            PlatformLauncher = new PlatformLauncher(_started.Add, HostOs.Linux, "", () => "",
                path => path == PlatformLauncher.FallbackXdgOpen),
            ClipboardService = new FakeClipboard(),
            DataContext = vm,
        };
        _windows.Add(window);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, vm);
    }

    private DocumentView ShowDocument(MainWindow window, MainWindowViewModel vm, string name, string text)
    {
        Workspace.OpenPaths([Write(name, text)]);
        WaitUntil(() => vm.ActiveTab?.Parsed is not null);
        Dispatcher.UIThread.RunJobs();
        return window.ViewFor(vm.ActiveTab!)!;
    }

    private static List<string> RecentMenuPaths(MainWindow window)
    {
        var file = window.FindControl<MenuItem>("FileMenu")!;
        file.Open();
        Dispatcher.UIThread.RunJobs();
        var paths = window.FindControl<MenuItem>("OpenRecentMenu")!.Items.OfType<MenuItem>()
            .Select(item => (item.Header as TextBlock)?.Text ?? "").ToList();
        file.Close();
        Dispatcher.UIThread.RunJobs();
        return paths;
    }

    private static SelectableTextBlock BodyText(DocumentView view) =>
        view.Preview.GetVisualDescendants().OfType<SelectableTextBlock>()
            .First(t => t.FindAncestorOfType<Border>() is not { } b || !b.Classes.Any(c => c.StartsWith("md-h", StringComparison.Ordinal)));

    private static SelectableTextBlock HeadingText(DocumentView view) =>
        view.Preview.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("md-h1"))
            .GetVisualDescendants().OfType<SelectableTextBlock>().First();

    private static double PreviewOffset(DocumentView view) =>
        view.Preview.GetVisualDescendants().OfType<ScrollViewer>().First().Offset.Y;

    private static string LongDocument() =>
        string.Join("\n\n", Enumerable.Range(0, 120).Select(i => $"Paragraph {i} " + string.Join(' ', Enumerable.Repeat("lorem", 20))));

    private static void Press(Window window, Key key, RawInputModifiers modifiers = RawInputModifiers.Control)
    {
        window.KeyPress(key, modifiers, PhysicalKey.None, null);
        window.KeyRelease(key, modifiers, PhysicalKey.None, null);
        Dispatcher.UIThread.RunJobs();
    }

    private string Write(string name, string text)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, text, new UTF8Encoding(false));
        return path;
    }

    private static void WaitUntil(Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), "Timed out waiting for the condition.");
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
    }
}
