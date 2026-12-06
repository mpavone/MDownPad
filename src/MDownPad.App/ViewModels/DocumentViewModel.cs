using System.ComponentModel;
using Avalonia.Threading;
using AvaloniaEdit.Document;
using CommunityToolkit.Mvvm.ComponentModel;
using MDownPad.App.Preview;
using MDownPad.App.Services;
using MDownPad.Core.Files;
using MDownPad.Core.Markdown;
using MDownPad.Core.Scheduling;
using MDownPad.Core.Settings;
using MDownPad.Core.Text;

namespace MDownPad.App.ViewModels;

/// <summary>
/// The state of one open document (one tab): its text, file, encoding, dirty flag and reactions to
/// changes made on disk by other programs. Must be used on the UI thread.
/// </summary>
public sealed partial class DocumentViewModel : ObservableObject, IDisposable
{
    /// <summary>Spec §5.6: the preview re-renders about 200 ms after the last change.</summary>
    private static readonly TimeSpan ParseDebounce = TimeSpan.FromMilliseconds(200);

    private static int s_untitledCounter;

    private readonly DocumentServices _services;
    private readonly string? _untitledName;
    /// <summary>Parses text snapshots: the text is built on the worker, never on the UI thread per keystroke.</summary>
    private readonly LatestOnlyScheduler<ITextSource, ParsedDocument> _parser;
    private FileChangeMonitor? _monitor;

    // The encoding the user chose via Reopen with Encoding; reloads keep honouring it.
    private TextEncodingKind? _forcedEncoding;
    private bool _disposed;

    // AvaloniaEdit's UndoStack.IsOriginalFile becomes true again after save -> undo -> new edit, so the
    // saved text is kept and compared whenever IsOriginalFile turns true (spec: never lose edits silently).
    private string _savedText = "";
    private bool _wasOriginal = true;
    private bool _differsFromSaved;

    private DocumentViewModel(DocumentServices services, ViewMode viewMode, string? untitledName)
    {
        _services = services;
        _untitledName = untitledName;
        ViewMode = viewMode;
        Encoding = TextEncodingInfo.Utf8NoBom;
        LineEnding = OperatingSystem.IsWindows() ? LineEndingStyle.CrLf : LineEndingStyle.Lf;
        _parser = new LatestOnlyScheduler<ITextSource, ParsedDocument>(
            (snapshot, _) => ParsedDocument.Parse(snapshot.Text),
            parsed => Parsed = parsed,
            ParseDebounce,
            TimeProvider.System,
            action => Dispatcher.UIThread.Post(action));
        Document = new TextDocument();
        Document.UndoStack.PropertyChanged += OnUndoStackChanged;
        Document.TextChanged += OnTextChanged;
    }

    /// <summary>Raised after the text was replaced from disk (load, reload, reopen); views should then
    /// move the caret to <see cref="CaretLine"/>/<see cref="CaretColumn"/> and reset their scroll position.</summary>
    public event EventHandler? ContentReplaced;

    /// <summary>Raised after a successful Save As, with the new full path.</summary>
    public event EventHandler<string>? SavedAs;

    public TextDocument Document { get; }

    /// <summary>Identifies this tab for the lifetime of the process (e.g. to name its browser-preview file).</summary>
    public Guid Id { get; } = Guid.NewGuid();

    /// <summary>Remote images are shown when this tab allows them or the setting loads them everywhere.</summary>
    public bool AllowsRemoteImages(MDownPad.Core.Settings.AppSettings settings) =>
        RemoteImagesAllowed || settings.LoadRemoteImages;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayName), nameof(HeaderText))]
    public partial string? FilePath { get; private set; }

    public string DisplayName => FilePath is null ? _untitledName! : Path.GetFileName(FilePath);

    public string HeaderText => DisplayName + (IsDirty ? " *" : "");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeaderText))]
    public partial bool IsDirty { get; private set; }

    [ObservableProperty]
    public partial ViewMode ViewMode { get; set; }

    [ObservableProperty]
    public partial TextEncodingInfo Encoding { get; private set; }

    [ObservableProperty]
    public partial LineEndingStyle LineEnding { get; private set; }

    [ObservableProperty]
    public partial bool IsMissingOnDisk { get; private set; }

    [ObservableProperty]
    public partial bool HasExternalChangePending { get; private set; }

    /// <summary>
    /// The parsed current text, for the preview. Updated off the UI thread whatever the view mode: 200 ms after the
    /// last edit (typing, paste, undo/redo, replace) and immediately after a load, reload or reopen. Null until the
    /// first parse has finished.
    /// </summary>
    [ObservableProperty]
    public partial ParsedDocument? Parsed { get; private set; }

    /// <summary>
    /// The user allowed this tab's remote images (the info bar's Load images, or the setting while it was on). For
    /// the session only: not persisted.
    /// </summary>
    [ObservableProperty]
    public partial bool RemoteImagesAllowed { get; set; }

    /// <summary>The number of distinct remote image URLs in <see cref="Parsed"/>.</summary>
    [ObservableProperty]
    public partial int RemoteImageCount { get; private set; }

    /// <summary>The distinct remote image URLs in <see cref="Parsed"/>.</summary>
    internal IReadOnlySet<string> RemoteImageUrls { get; private set; } = new HashSet<string>();

    /// <summary>A heading anchor the preview should scroll to once it shows this document (set when a link in
    /// another document points here); the view clears it after scrolling.</summary>
    [ObservableProperty]
    public partial string? PendingAnchor { get; set; }

    /// <summary>1-based caret line, kept up to date by the view.</summary>
    [ObservableProperty]
    public partial int CaretLine { get; set; } = 1;

    /// <summary>1-based caret column, kept up to date by the view.</summary>
    [ObservableProperty]
    public partial int CaretColumn { get; set; } = 1;

    partial void OnParsedChanged(ParsedDocument? value)
    {
        var urls = new HashSet<string>(StringComparer.Ordinal);
        if (value is not null)
        {
            foreach (var block in value.Ast)
            {
                RemoteImageService.CollectUrls(block, urls);
            }
        }

        RemoteImageUrls = urls;
        RemoteImageCount = urls.Count;
    }

    public static DocumentViewModel CreateNew(DocumentServices services) =>
        new(services, ViewMode.Edit, $"Untitled-{Interlocked.Increment(ref s_untitledCounter)}");

    /// <exception cref="IOException">The file cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">The file cannot be read.</exception>
    public static DocumentViewModel Open(string path, DocumentServices services)
    {
        var fullPath = Path.GetFullPath(path);
        var loaded = services.Files.Load(fullPath);
        var vm = new DocumentViewModel(services, ViewMode.Preview, untitledName: null) { FilePath = fullPath };
        vm.ApplyLoaded(loaded, keepCaret: false);
        vm.StartMonitor(loaded.Stamp);
        return vm;
    }

    /// <summary>Saves to the current file, asking for a path first if the document was never saved.</summary>
    public Task<bool> SaveAsync() => FilePath is null ? SaveAsAsync() : SaveToAsync(FilePath);

    /// <summary>Asks for a path and saves there; <see cref="SavedAs"/> is raised when it worked.</summary>
    public async Task<bool> SaveAsAsync()
    {
        var suggested = FilePath is null ? DisplayName + ".md" : DisplayName;
        var path = await _services.Dialogs.PickSavePathAsync(suggested);
        if (path is null || !await SaveToAsync(Path.GetFullPath(path)))
        {
            return false;
        }

        SavedAs?.Invoke(this, FilePath!);
        return true;
    }

    /// <summary>Replaces the text with the file's content on disk, discarding unsaved edits.</summary>
    public void ReloadFromDisk() => TryLoadFromDisk(_forcedEncoding, "reload");

    /// <summary>Dismisses a pending external change and keeps the edited text.</summary>
    public void KeepMine() => HasExternalChangePending = false;

    public async Task ReopenWithEncodingAsync()
    {
        if (FilePath is null)
        {
            return;
        }

        var kind = await _services.Dialogs.PickEncodingAsync(Encoding.Kind);
        if (kind is null)
        {
            return;
        }

        if (IsDirty)
        {
            var choice = await _services.Dialogs.AskSaveChangesAsync(DisplayName);
            if (choice == SaveChoice.Cancel || (choice == SaveChoice.Save && !await SaveAsync()))
            {
                return;
            }
        }

        if (TryLoadFromDisk(kind, "reopen"))
        {
            _forcedEncoding = kind;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Document.UndoStack.PropertyChanged -= OnUndoStackChanged;
        Document.TextChanged -= OnTextChanged;
        _parser.Dispose();
        _monitor?.Dispose();
        _monitor = null;
    }

    private async Task<bool> SaveToAsync(string path)
    {
        var encoding = Encoding;
        var text = Document.Text;
        FileStamp stamp;
        try
        {
            try
            {
                stamp = _services.Files.Save(path, text, encoding);
            }
            catch (UnrepresentableTextException)
            {
                // Never replace characters silently (spec §5.4): offer UTF-8 instead.
                if (!await _services.Dialogs.AskSaveAsUtf8Async(DisplayName, encoding.DisplayName))
                {
                    return false;
                }

                encoding = TextEncodingInfo.Utf8NoBom;
                text = Document.Text;
                stamp = _services.Files.Save(path, text, encoding);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _services.Dialogs.ShowError($"Could not save {path}: {ex.Message}");
            return false;
        }

        var pathChanged = !string.Equals(path, FilePath, StringComparison.Ordinal);
        FilePath = path;
        Encoding = encoding;
        if (_forcedEncoding is not null)
        {
            _forcedEncoding = encoding.Kind;
        }

        var lineEnding = LineEndings.Detect(text);
        if (lineEnding != LineEndingStyle.None)
        {
            LineEnding = lineEnding;
        }

        IsMissingOnDisk = false;
        HasExternalChangePending = false;
        MarkSaved(text);
        if (pathChanged || _monitor is null)
        {
            StartMonitor(stamp);
        }
        else
        {
            _monitor.Acknowledge(stamp);
        }

        return true;
    }

    private bool TryLoadFromDisk(TextEncodingKind? forced, string verb)
    {
        if (FilePath is null)
        {
            return false;
        }

        LoadedFile loaded;
        try
        {
            loaded = _services.Files.Load(FilePath, forced);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            IsMissingOnDisk = true;
            HasExternalChangePending = false;
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _services.Dialogs.ShowError($"Could not {verb} {FilePath}: {ex.Message}");
            return false;
        }

        ApplyLoaded(loaded, keepCaret: true);
        if (_monitor is null)
        {
            StartMonitor(loaded.Stamp);
        }
        else
        {
            _monitor.Acknowledge(loaded.Stamp);
        }

        return true;
    }

    private void ApplyLoaded(LoadedFile loaded, bool keepCaret)
    {
        var (line, column) = keepCaret ? (CaretLine, CaretColumn) : (1, 1);
        Document.Text = loaded.Text;
        Document.UndoStack.ClearAll();
        Encoding = loaded.Encoding;
        LineEnding = LineEndings.Detect(loaded.Text);
        IsMissingOnDisk = false;
        HasExternalChangePending = false;
        CaretLine = Math.Clamp(line, 1, Document.LineCount);
        CaretColumn = Math.Clamp(column, 1, Document.GetLineByNumber(CaretLine).Length + 1);
        MarkSaved(loaded.Text);
        _parser.SubmitNow(new StringTextSource(loaded.Text));
        ContentReplaced?.Invoke(this, EventArgs.Empty);
    }

    private void StartMonitor(FileStamp? stamp)
    {
        _monitor?.Dispose();
        _monitor = null;
        if (_disposed || FilePath is null)
        {
            return;
        }

        try
        {
            var monitor = new FileChangeMonitor(FilePath, stamp, _services.SettleDelay);
            monitor.Changed += kind => OnMonitorChanged(monitor, kind);
            _monitor = monitor;

            // A change between reading the file and starting the watcher would otherwise go unnoticed.
            var current = DocumentFileService.GetStamp(FilePath);
            if (current != stamp)
            {
                monitor.Acknowledge(current);
                OnMonitorChanged(monitor, current is null ? ExternalChangeKind.Deleted : ExternalChangeKind.Modified);
            }
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException
                                       or NotSupportedException)
        {
            // Watching is best effort (e.g. inotify limits reached): continue without external-change detection.
        }
    }

    // Runs on a pool thread while the monitor holds its lock: only queue the work, never block or throw.
    private void OnMonitorChanged(FileChangeMonitor source, ExternalChangeKind kind)
    {
        try
        {
            _services.Dispatch(() => HandleExternalChange(source, kind));
        }
        catch
        {
            // Nothing sensible can be done on the monitor's thread; the change is dropped.
        }
    }

    private void HandleExternalChange(FileChangeMonitor source, ExternalChangeKind kind)
    {
        if (_disposed || !ReferenceEquals(source, _monitor))
        {
            return;
        }

        switch (ExternalChangePolicy.Decide(kind, IsDirty))
        {
            case ExternalChangeAction.ReloadSilently:
                if (!TryLoadFromDisk(_forcedEncoding, "reload") && !IsMissingOnDisk)
                {
                    // Reading failed (e.g. the file is locked): let the user retry from the bar.
                    HasExternalChangePending = true;
                }

                break;
            case ExternalChangeAction.AskUser:
                IsMissingOnDisk = false;
                HasExternalChangePending = true;
                break;
            case ExternalChangeAction.MarkMissing:
                IsMissingOnDisk = true;
                break;
        }
    }

    private void OnUndoStackChanged(object? sender, PropertyChangedEventArgs e) => UpdateDirty();

    private void OnTextChanged(object? sender, EventArgs e)
    {
        UpdateDirty();
        _parser.Submit(Document.CreateSnapshot());
    }

    private void MarkSaved(string text)
    {
        _savedText = text;
        Document.UndoStack.MarkAsOriginalFile();
        _wasOriginal = true;
        _differsFromSaved = false;
        UpdateDirty();
    }

    private void UpdateDirty()
    {
        var original = Document.UndoStack.IsOriginalFile;
        if (original && !_wasOriginal)
        {
            // O(n) only on the transition back to the "original" undo position.
            _differsFromSaved = Document.TextLength != _savedText.Length
                || !string.Equals(Document.Text, _savedText, StringComparison.Ordinal);
        }

        _wasOriginal = original;
        IsDirty = !original || _differsFromSaved;
    }
}
