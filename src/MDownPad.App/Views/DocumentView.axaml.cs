using System.ComponentModel;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using MDownPad.App.Editor;
using MDownPad.App.Preview;
using MDownPad.App.Services;
using MDownPad.App.ViewModels;
using MDownPad.Core.Markdown;
using MDownPad.Core.Settings;

namespace MDownPad.App.Views;

/// <summary>
/// One document (the content of a tab): the source editor and the preview side by side according to the view mode,
/// plus the external-change bar, the missing-file banner, the remote-images bar and the notice for links to
/// non-Markdown files. The view follows its <see cref="DocumentViewModel"/> only while it is in the visual tree; when
/// it leaves the tree or gets another document, the preview's controls and decoded images are released.
/// </summary>
public partial class DocumentView : UserControl
{
    private const double MinSplitterRatio = 0.1;

    /// <summary>Spec §3.3: finished downloads re-render the preview at most once per this interval.</summary>
    private static readonly TimeSpan RemoteImageUpdateDelay = TimeSpan.FromMilliseconds(100);

    /// <summary>One instance for the view's lifetime: <see cref="PreviewPanel.Update"/> rebuilds every block when the
    /// link callback changes.</summary>
    private readonly Action<LinkTarget> _linkHandler;

    private AppSettings _settings;
    private bool _attached;

    /// <summary>The document this view follows; set only while the view is in the visual tree.</summary>
    private DocumentViewModel? _vm;

    /// <summary>The local file the link notice offers to reveal.</summary>
    private string? _noticePath;

    /// <summary>True when <see cref="DocumentViewModel.Parsed"/> changed while the preview was hidden (Edit mode);
    /// the preview catches up when it is shown again.</summary>
    private bool _previewStale;

    /// <summary>The find / replace bar's state for the current document; null while no document is shown.</summary>
    private FindReplaceViewModel? _find;

    /// <summary>Syncs the panes' scrolling in Split mode for the current document; null while no document is shown.</summary>
    private ScrollSyncController? _scrollSync;

    /// <summary>The service whose <see cref="RemoteImageService.Changed"/> this view listens to while it follows a
    /// document.</summary>
    private RemoteImageService? _subscribedRemoteImages;

    /// <summary>True while a preview update is queued after a download finished.</summary>
    private bool _remoteImageUpdatePending;

    /// <summary>Whether remote images were allowed in the preview's last update.</summary>
    private bool _previewRemoteImagesAllowed;

    /// <summary>
    /// True when the document's failed remote images are to be retried at its next parse: it was just (re)opened in
    /// this view or reloaded (spec §3.1).
    /// </summary>
    private bool _retryFailedImages;

    public DocumentView()
    {
        InitializeComponent();
        _linkHandler = ActivateLink;
        _settings = App.Services.Settings;
        Launcher = App.Services.Launcher;
        RemoteImages = App.Services.RemoteImages;
        ConfigurePanes();

        // Tunnel: the editor and the preview would otherwise take Ctrl+F / Esc for themselves.
        AddHandler(KeyDownEvent, OnFindKeyDown, RoutingStrategies.Tunnel);
        Editor.TextArea.Caret.PositionChanged += OnCaretPositionChanged;
        Splitter.DragCompleted += OnSplitterDragCompleted;
        PanesGrid.SizeChanged += (_, _) => ApplyMinimumPaneWidths();
        Preview.RenderCompleted += (_, _) => ScrollToPendingAnchor();
        ReloadButton.Click += (_, _) => _vm?.ReloadFromDisk();
        KeepMineButton.Click += (_, _) => _vm?.KeepMine();
        RevealButton.Click += (_, _) => RevealNoticePath();
        DismissNoticeButton.Click += (_, _) => HideLinkNotice();
        LoadRemoteImagesButton.Click += (_, _) =>
        {
            if (_vm is not null)
            {
                _vm.RemoteImagesAllowed = true;
            }
        };
    }

    /// <summary>Word wrap, zoom and the splitter ratio come from here; dragging the splitter stores the new ratio
    /// (and asks <see cref="Workspace"/> to save the settings).</summary>
    public AppSettings Settings
    {
        get => _settings;
        set
        {
            _settings = value;
            ConfigurePanes();
            ApplyViewMode();
            SyncRemoteImages();
        }
    }

    /// <summary>Opens web links and reveals local files.</summary>
    public PlatformLauncher Launcher { get; set; }

    /// <summary>Where remote images are downloaded (shared by all tabs). Set it before the view shows a document.</summary>
    public RemoteImageService RemoteImages { get; set; }

    /// <summary>Where links to other Markdown files are opened; without it such links do nothing.</summary>
    public Workspace? Workspace { get; set; }

    /// <summary>
    /// Routes an activated preview link. Security boundary: only http, https and mailto links are handed to the
    /// system; local non-Markdown files are never opened or executed, only offered for revealing in the file manager.
    /// </summary>
    internal void ActivateLink(LinkTarget target)
    {
        switch (target)
        {
            case LinkTarget.External external:
                Launcher.OpenUri(external.Uri);
                break;
            case LinkTarget.Anchor anchor:
                Preview.ScrollToAnchor(anchor.Id);
                break;
            case LinkTarget.MarkdownFile file:
                OpenMarkdownFile(file);
                break;
            case LinkTarget.LocalFile file:
                ShowLinkNotice(file.Path);
                break;
            // LinkTarget.Unsupported (unknown schemes, unresolvable paths): ignored.
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        FollowDataContext();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _attached = false;
        Follow(null);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_attached)
        {
            FollowDataContext();
        }
    }

    private void FollowDataContext()
    {
        var vm = DataContext as DocumentViewModel;
        Follow(vm);
        if (vm is null)
        {
            DetachEditor();
        }
    }

    /// <summary>Without a document, the editor shows an empty read-only text, so typing changes nothing.</summary>
    private void DetachEditor()
    {
        if (Editor.Document.TextLength > 0 || !Editor.IsReadOnly)
        {
            Editor.Document = new TextDocument();
        }

        Editor.IsReadOnly = true;
    }

    private void Follow(DocumentViewModel? vm)
    {
        if (ReferenceEquals(vm, _vm))
        {
            return;
        }

        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnViewModelPropertyChanged;
            _vm.ContentReplaced -= OnContentReplaced;
            _vm = null;
            _scrollSync!.Dispose();
            _scrollSync = null;
            _previewStale = false;
            CloseFind();
            _find!.CloseRequested -= OnFindCloseRequested;
            _find = null;
            FindBar.DataContext = null;
            Preview.ReleaseAll();
            HideLinkNotice();
            _subscribedRemoteImages!.Changed -= OnRemoteImageChanged;
            _subscribedRemoteImages = null;
            _remoteImageUpdatePending = false;
            RemoteImageBar.IsVisible = false;
        }

        if (vm is null)
        {
            return;
        }

        // Re-attached to the same document: the editor keeps its caret and scroll position.
        if (!ReferenceEquals(Editor.Document, vm.Document))
        {
            Editor.Document = vm.Document;
            MoveCaretTo(vm);
        }

        Editor.IsReadOnly = false;
        _vm = vm;
        _find = new FindReplaceViewModel(vm.Document, GetEditorSelection, SelectInEditor);
        _find.CloseRequested += OnFindCloseRequested;
        FindBar.DataContext = _find;
        _scrollSync = new ScrollSyncController(Editor, Preview, () => _settings.ScrollSync, () => vm.ViewMode);
        vm.PropertyChanged += OnViewModelPropertyChanged;
        vm.ContentReplaced += OnContentReplaced;
        _subscribedRemoteImages = RemoteImages;
        _subscribedRemoteImages.Changed += OnRemoteImageChanged;
        _retryFailedImages = true;
        RetryFailedImages();
        SyncRemoteImages();
        ApplyViewMode();
        UpdatePreview();
    }

    private (int Start, int Length) GetEditorSelection() => (Editor.SelectionStart, Editor.SelectionLength);

    private void SelectInEditor(int start, int length)
    {
        Editor.Select(start, length);
        Editor.TextArea.Caret.BringCaretToView();
    }

    /// <summary>Ctrl+F / Ctrl+H (Cmd on macOS) open the bar; Esc closes it.</summary>
    private void OnFindKeyDown(object? sender, KeyEventArgs e)
    {
        if (_find is null)
        {
            return;
        }

        var command = e.KeyModifiers == KeyModifiers.Control
            || (OperatingSystem.IsMacOS() && e.KeyModifiers == KeyModifiers.Meta);
        if (command && e.Key is Key.F or Key.H)
        {
            OpenFind(replace: e.Key == Key.H);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None && FindBar.IsVisible)
        {
            CloseFind();
            e.Handled = true;
        }
    }

    /// <summary>Re-applies <see cref="Settings"/> after one of them changed (word wrap, zoom, scroll sync).</summary>
    internal void ApplySettings()
    {
        ConfigurePanes();
        SyncRemoteImages();
        if (_vm is not null && AreRemoteImagesAllowed(_vm) != _previewRemoteImagesAllowed)
        {
            UpdatePreview();
        }

        _scrollSync?.RequestSync();
    }

    /// <summary>Remote images are shown when the tab allows them or the setting loads them everywhere.</summary>
    private bool AreRemoteImagesAllowed(DocumentViewModel vm) => vm.AllowsRemoteImages(_settings);

    /// <summary>
    /// While the setting is on, a tab with remote images is allowed for good (turning the setting off later does
    /// not unload them, spec §3.1). The bar shows when the document has remote images the tab does not load.
    /// </summary>
    private void SyncRemoteImages()
    {
        if (_vm is not { } vm)
        {
            RemoteImageBar.IsVisible = false;
            return;
        }

        var count = vm.RemoteImageCount;
        if (_settings.LoadRemoteImages && count > 0 && !vm.RemoteImagesAllowed)
        {
            vm.RemoteImagesAllowed = true;
        }

        RemoteImageBarText.Text = $"This document has {count} remote image{(count == 1 ? "" : "s")}. "
                                  + "They are not loaded, so their sites can't see you opened it.";
        RemoteImageBar.IsVisible = count > 0 && !AreRemoteImagesAllowed(vm);
    }

    /// <summary>Once the document is parsed after a (re)open or reload, its failed remote images are forgotten so
    /// the preview requests them again.</summary>
    private void RetryFailedImages()
    {
        if (_retryFailedImages && _vm?.Parsed is not null)
        {
            _retryFailedImages = false;
            RemoteImages.ForgetFailures(_vm.RemoteImageUrls);
        }
    }

    /// <summary>A download finished: one of this document's images re-renders the preview (coalesced).</summary>
    private void OnRemoteImageChanged(string url)
    {
        if (_vm is not { } vm || _remoteImageUpdatePending || !AreRemoteImagesAllowed(vm)
            || !vm.RemoteImageUrls.Contains(url))
        {
            return;
        }

        _remoteImageUpdatePending = true;
        _ = Task.Delay(RemoteImageUpdateDelay).ContinueWith(
            _ => Dispatcher.UIThread.Post(() =>
            {
                // The view may have left the document meanwhile (tab closed or switched).
                if (_remoteImageUpdatePending && ReferenceEquals(_vm, vm))
                {
                    _remoteImageUpdatePending = false;
                    UpdatePreview();
                }
            }),
            TaskScheduler.Default);
    }

    /// <summary>The editor's word wrap and font size, and the preview's font scale, from the zoom.</summary>
    private void ConfigurePanes()
    {
        EditorSetup.Configure(Editor, _settings);
        Preview.FontScale = Math.Clamp(_settings.Zoom, AppSettings.MinZoom, AppSettings.MaxZoom);
    }

    /// <summary>Moves the keyboard focus into the document: the editor when it is shown, else the preview.</summary>
    internal void FocusContent()
    {
        if (!(Editor.IsEffectivelyVisible && Editor.TextArea.Focus()))
        {
            Preview.Focus();
        }
    }

    /// <summary>Closes the find bar; false when it was not open.</summary>
    internal bool CloseFindBar()
    {
        if (!FindBar.IsVisible)
        {
            return false;
        }

        CloseFind();
        return true;
    }

    /// <summary>Opens the find bar (with the replace row when <paramref name="replace"/>), as Ctrl+F / Ctrl+H do.</summary>
    internal void OpenFind(bool replace)
    {
        if (_vm is null || _find is null)
        {
            return;
        }

        // The editor is where matches get selected, so it has to be on screen.
        if (_vm.ViewMode == ViewMode.Preview)
        {
            _vm.ViewMode = ViewMode.Split;
        }

        _find.IsReplaceVisible = replace;

        var selected = Editor.SelectedText;
        if (selected.Length > 0 && !selected.Contains('\n') && !selected.Contains('\r'))
        {
            _find.Query = _find.UseRegex ? Regex.Escape(selected) : selected;
        }

        FindBar.IsVisible = true;
        FindBar.FocusQuery();
    }

    private void CloseFind()
    {
        if (!FindBar.IsVisible)
        {
            return;
        }

        FindBar.IsVisible = false;
        if (Editor.IsEffectivelyVisible)
        {
            Editor.Focus();
        }
    }

    private void OnFindCloseRequested(object? sender, EventArgs e) => CloseFind();

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(DocumentViewModel.ViewMode):
                var editorHadFocus = Editor.IsKeyboardFocusWithin || FindBar.IsKeyboardFocusWithin;
                if (_vm?.ViewMode == ViewMode.Preview)
                {
                    // Matches are selected in the editor, which Preview hides.
                    CloseFind();
                }

                ApplyViewMode();
                if (editorHadFocus && _vm?.ViewMode == ViewMode.Preview)
                {
                    // Keys must not reach the hidden editor (Ctrl+X, Ctrl+Z… would edit text out of sight).
                    Preview.Focus();
                }

                break;
            case nameof(DocumentViewModel.Parsed):
                RetryFailedImages();
                UpdatePreview();
                break;
            case nameof(DocumentViewModel.FilePath):
                UpdatePreview();
                break;
            case nameof(DocumentViewModel.PendingAnchor):
                ScrollToPendingAnchor();
                break;
            case nameof(DocumentViewModel.RemoteImageCount):
                SyncRemoteImages();
                break;
            case nameof(DocumentViewModel.RemoteImagesAllowed):
                SyncRemoteImages();
                UpdatePreview();
                break;
        }
    }

    private void OnContentReplaced(object? sender, EventArgs e)
    {
        if (_vm is not null)
        {
            MoveCaretTo(_vm);
            _retryFailedImages = true;
        }
    }

    private void MoveCaretTo(DocumentViewModel vm) =>
        Editor.TextArea.Caret.Position = new TextViewPosition(vm.CaretLine, vm.CaretColumn);

    private void OnCaretPositionChanged(object? sender, EventArgs e)
    {
        if (_vm is null)
        {
            return;
        }

        var caret = Editor.TextArea.Caret;
        _vm.CaretLine = caret.Line;
        _vm.CaretColumn = caret.Column;
    }

    /// <summary>
    /// Shows the latest <see cref="DocumentViewModel.Parsed"/>. Skipped while the preview is hidden (Edit mode):
    /// rendering a large document nobody sees would only cost time; it catches up when the preview is shown.
    /// </summary>
    private void UpdatePreview()
    {
        if (_vm?.Parsed is not { } parsed)
        {
            return;
        }

        if (_vm.ViewMode == ViewMode.Edit)
        {
            _previewStale = true;
            return;
        }

        _previewStale = false;
        _previewRemoteImagesAllowed = AreRemoteImagesAllowed(_vm);
        Preview.Update(parsed, new RenderContext(_vm.FilePath, _linkHandler)
        {
            RemoteImagesAllowed = _previewRemoteImagesAllowed,
            RemoteImages = RemoteImages,
        });
        _scrollSync?.OnParsed(parsed);
        ScrollToPendingAnchor();
    }

    /// <summary>
    /// Scrolls to the document's pending anchor and clears it, but only once the scroll really happened: the
    /// preview is shown, up to date, and has the anchor. Otherwise it is retried when the view mode changes, the
    /// preview is updated or finishes rendering.
    /// </summary>
    private void ScrollToPendingAnchor()
    {
        if (_vm is { PendingAnchor: { } id, Parsed: not null } vm && !_previewStale && vm.ViewMode != ViewMode.Edit
            && Preview.IsEffectivelyVisible && Preview.ScrollToAnchor(id))
        {
            vm.PendingAnchor = null;
        }
    }

    private void ApplyViewMode()
    {
        if (_vm is null)
        {
            return;
        }

        var mode = _vm.ViewMode;
        var ratio = Math.Clamp(_settings.SplitterRatio, MinSplitterRatio, 1 - MinSplitterRatio);
        var columns = PanesGrid.ColumnDefinitions;
        columns[0].Width = mode switch
        {
            ViewMode.Edit => new GridLength(1, GridUnitType.Star),
            ViewMode.Split => new GridLength(ratio, GridUnitType.Star),
            _ => new GridLength(0),
        };
        columns[1].Width = mode == ViewMode.Split ? GridLength.Auto : new GridLength(0);
        columns[2].Width = mode switch
        {
            ViewMode.Preview => new GridLength(1, GridUnitType.Star),
            ViewMode.Split => new GridLength(1 - ratio, GridUnitType.Star),
            _ => new GridLength(0),
        };
        Editor.IsVisible = mode != ViewMode.Preview;
        Splitter.IsVisible = mode == ViewMode.Split;
        Preview.IsVisible = mode != ViewMode.Edit;
        ApplyMinimumPaneWidths();

        if (_previewStale && mode != ViewMode.Edit)
        {
            UpdatePreview();
        }
        else
        {
            ScrollToPendingAnchor();
        }

        // Entering Split mode lines the preview up with the editor at once (a no-op when sync is off).
        _scrollSync?.RequestSync();
    }

    /// <summary>
    /// In Split mode neither pane can be dragged below <see cref="MinSplitterRatio"/> of the width, so the ratio
    /// shown always matches the clamped ratio stored when the drag ends.
    /// </summary>
    private void ApplyMinimumPaneWidths()
    {
        var columns = PanesGrid.ColumnDefinitions;
        var split = _vm?.ViewMode == ViewMode.Split;
        // The splitter's fixed Width, not its Bounds: those are still empty the first time Split mode is applied.
        var minimum = split ? MinSplitterRatio * Math.Max(0, PanesGrid.Bounds.Width - Splitter.Width) : 0;
        columns[0].MinWidth = minimum;
        columns[2].MinWidth = minimum;
    }

    private void OnSplitterDragCompleted(object? sender, VectorEventArgs e)
    {
        // The splitter has just set the new column widths; the actual widths follow only at the next layout pass.
        PanesGrid.UpdateLayout();
        var editorWidth = PanesGrid.ColumnDefinitions[0].ActualWidth;
        var total = editorWidth + PanesGrid.ColumnDefinitions[2].ActualWidth;
        if (total > 0)
        {
            _settings.SplitterRatio = Math.Clamp(editorWidth / total, MinSplitterRatio, 1 - MinSplitterRatio);
            Workspace?.RequestSettingsSave();
        }
    }

    private void OpenMarkdownFile(LinkTarget.MarkdownFile file)
    {
        if (Workspace is null)
        {
            return;
        }

        // Opens a tab (or activates the one already showing the file); failures are reported by the workspace.
        Workspace.OpenPaths([file.Path]);
        if (file.Anchor is not null && Workspace.FindOpen(file.Path) is { } open)
        {
            open.Document.PendingAnchor = file.Anchor;
        }
    }

    private void ShowLinkNotice(string path)
    {
        _noticePath = path;
        LinkNoticeText.Text = $"MDownPad does not open files that are not Markdown: {path}";
        LinkNotice.IsVisible = true;
    }

    private void HideLinkNotice()
    {
        _noticePath = null;
        LinkNotice.IsVisible = false;
    }

    private void RevealNoticePath()
    {
        if (_noticePath is { } path)
        {
            Launcher.RevealInFileManager(path);
        }

        HideLinkNotice();
    }
}
