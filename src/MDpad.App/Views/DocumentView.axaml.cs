using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using AvaloniaEdit;
using MDpad.App.Editor;
using MDpad.App.Preview;
using MDpad.App.Services;
using MDpad.App.ViewModels;
using MDpad.Core.Markdown;
using MDpad.Core.Settings;

namespace MDpad.App.Views;

/// <summary>
/// One document (the content of a tab): the source editor and the preview side by side according to the view mode,
/// plus the external-change bar, the missing-file banner and the notice for links to non-Markdown files. The view
/// follows its <see cref="DocumentViewModel"/> only while it is in the visual tree; when it leaves the tree or gets
/// another document, the preview's controls and decoded images are released.
/// </summary>
public partial class DocumentView : UserControl
{
    private const double MinSplitterRatio = 0.1;

    /// <summary>One instance for the view's lifetime: <see cref="PreviewPanel.Update"/> rebuilds every block when the
    /// link callback changes.</summary>
    private readonly Action<LinkTarget> _linkHandler;

    private AppSettings _settings;
    private bool _attached;

    /// <summary>The document this view follows; set only while the view is in the visual tree.</summary>
    private DocumentViewModel? _vm;

    /// <summary>The local file the link notice offers to reveal.</summary>
    private string? _noticePath;

    public DocumentView()
    {
        InitializeComponent();
        _linkHandler = ActivateLink;
        _settings = App.Services.Settings;
        Launcher = App.Services.Launcher;
        EditorSetup.Configure(Editor, _settings);

        Editor.TextArea.Caret.PositionChanged += OnCaretPositionChanged;
        Splitter.DragCompleted += OnSplitterDragCompleted;
        ReloadButton.Click += (_, _) => _vm?.ReloadFromDisk();
        KeepMineButton.Click += (_, _) => _vm?.KeepMine();
        RevealButton.Click += (_, _) => RevealNoticePath();
        DismissNoticeButton.Click += (_, _) => HideLinkNotice();
    }

    /// <summary>Word wrap and the splitter ratio come from here; dragging the splitter stores the new ratio.</summary>
    public AppSettings Settings
    {
        get => _settings;
        set
        {
            _settings = value;
            EditorSetup.Configure(Editor, value);
            ApplyViewMode();
        }
    }

    /// <summary>Opens web links and reveals local files.</summary>
    public PlatformLauncher Launcher { get; set; }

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
        Follow(DataContext as DocumentViewModel);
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
            Follow(DataContext as DocumentViewModel);
        }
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
            Preview.ReleaseAll();
            HideLinkNotice();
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

        _vm = vm;
        vm.PropertyChanged += OnViewModelPropertyChanged;
        vm.ContentReplaced += OnContentReplaced;
        ApplyViewMode();
        UpdatePreview();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(DocumentViewModel.ViewMode):
                ApplyViewMode();
                break;
            case nameof(DocumentViewModel.Parsed):
            case nameof(DocumentViewModel.FilePath):
                UpdatePreview();
                break;
            case nameof(DocumentViewModel.PendingAnchor):
                ScrollToPendingAnchor();
                break;
        }
    }

    private void OnContentReplaced(object? sender, EventArgs e)
    {
        if (_vm is not null)
        {
            MoveCaretTo(_vm);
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

    private void UpdatePreview()
    {
        if (_vm?.Parsed is not { } parsed)
        {
            return;
        }

        Preview.Update(parsed, new RenderContext(_vm.FilePath, _linkHandler));
        ScrollToPendingAnchor();
    }

    /// <summary>While the view follows a document, the preview shows its latest <see cref="DocumentViewModel.Parsed"/>,
    /// so a pending anchor can be applied as soon as there is one.</summary>
    private void ScrollToPendingAnchor()
    {
        if (_vm is { PendingAnchor: { } id, Parsed: not null })
        {
            _vm.PendingAnchor = null;
            Preview.ScrollToAnchor(id);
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
    }

    private void OnSplitterDragCompleted(object? sender, VectorEventArgs e)
    {
        var editorWidth = PanesGrid.ColumnDefinitions[0].ActualWidth;
        var total = editorWidth + PanesGrid.ColumnDefinitions[2].ActualWidth;
        if (total > 0)
        {
            _settings.SplitterRatio = Math.Clamp(editorWidth / total, MinSplitterRatio, 1 - MinSplitterRatio);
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
        LinkNoticeText.Text = $"MDpad does not open files that are not Markdown: {path}";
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
