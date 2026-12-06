using System.Diagnostics;
using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Controls.Notifications;
using Avalonia.Platform.Storage;
using MDownPad.App.Views.Dialogs;
using MDownPad.Core.Text;

namespace MDownPad.App.Services;

/// <summary>
/// The real dialogs: questions are modal dialogs owned by the window returned by <c>getOwner</c> (the one the user
/// works in), pickers use that window's storage provider, and errors are non-modal notifications inside it. Without a
/// window, questions are answered Cancel, pickers return nothing and errors are only traced.
/// </summary>
public sealed class DialogService(Func<Window?> getOwner) : IDialogService
{
    private static readonly FilePickerFileType[] OpenFileTypes =
    [
        new("Markdown") { Patterns = ["*.md", "*.markdown", "*.mdown"] },
        new("Text") { Patterns = ["*.txt"] },
        new("All files") { Patterns = ["*"] },
    ];

    private static readonly FilePickerFileType[] SaveFileTypes =
    [
        new("Markdown") { Patterns = ["*.md"] },
        new("All files") { Patterns = ["*"] },
    ];

    private static readonly TimeSpan ErrorExpiration = TimeSpan.FromSeconds(10);

    private readonly ConditionalWeakTable<TopLevel, WindowNotificationManager> _notifications = new();

    public async Task<SaveChoice> AskSaveChangesAsync(string documentName) =>
        getOwner() is { } owner
            ? await new SaveChangesDialog(documentName).ShowDialog<SaveChoice?>(owner) ?? SaveChoice.Cancel
            : SaveChoice.Cancel;

    public async Task<MultiSaveChoice> AskSaveAllAsync(IReadOnlyList<string> documentNames) =>
        getOwner() is { } owner
            ? await new SaveAllDialog(documentNames).ShowDialog<MultiSaveChoice?>(owner) ?? MultiSaveChoice.Cancel
            : MultiSaveChoice.Cancel;

    public async Task<bool> AskSaveAsUtf8Async(string documentName, string encodingName) =>
        getOwner() is { } owner
        && await new SaveAsUtf8Dialog(documentName, encodingName).ShowDialog<bool?>(owner) == true;

    public async Task<TextEncodingKind?> PickEncodingAsync(TextEncodingKind current) =>
        getOwner() is { } owner
            ? await new EncodingDialog(current).ShowDialog<TextEncodingKind?>(owner)
            : null;

    public async Task<IReadOnlyList<string>> PickFilesToOpenAsync()
    {
        if (getOwner()?.StorageProvider is not { CanOpen: true } storage)
        {
            return [];
        }

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open",
            AllowMultiple = true,
            FileTypeFilter = OpenFileTypes,
        });
        return files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
    }

    public async Task<string?> PickSavePathAsync(string suggestedName)
    {
        if (getOwner()?.StorageProvider is not { CanSave: true } storage)
        {
            return null;
        }

        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save As",
            SuggestedFileName = suggestedName,
            DefaultExtension = "md",
            FileTypeChoices = SaveFileTypes,
            ShowOverwritePrompt = true,
        });
        return file?.TryGetLocalPath();
    }

    public async Task<string?> PickExportPathAsync(string suggestedName)
    {
        if (getOwner()?.StorageProvider is not { CanSave: true } storage)
        {
            return null;
        }

        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export as HTML",
            SuggestedFileName = suggestedName,
            DefaultExtension = "html",
            FileTypeChoices = [new FilePickerFileType("HTML files") { Patterns = ["*.html"] }],
            ShowOverwritePrompt = true,
        });
        return file?.TryGetLocalPath();
    }

    public async Task<bool> AskStopAssociationAsync() =>
        getOwner() is { } owner
        && await new StopAssociationDialog().ShowDialog<bool?>(owner) == true;

    public void ShowError(string message) => Notify("Error", message, NotificationType.Error);

    public void ShowInfo(string message) => Notify("MDownPad", message, NotificationType.Information);

    private void Notify(string title, string message, NotificationType type)
    {
        if (getOwner() is not { } owner)
        {
            Trace.TraceWarning($"MDownPad: {message}");
            return;
        }

        var notifications = _notifications.GetValue(owner, host => new WindowNotificationManager(host) { MaxItems = 3 });
        // A manager drops notifications until its template is applied (normally at the next layout pass).
        notifications.ApplyTemplate();
        notifications.Show(new Notification(title, message, type, ErrorExpiration));
    }
}
