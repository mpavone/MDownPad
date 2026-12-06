using Avalonia.Controls;
using Avalonia.Input.Platform;

namespace MDownPad.App.Services;

/// <summary>The system clipboard of the window that hosts a control (a no-op while the control has no window).</summary>
public sealed class ClipboardService(Func<TopLevel?> getTopLevel) : IClipboardService
{
    public Task SetTextAsync(string text) =>
        getTopLevel()?.Clipboard is { } clipboard ? clipboard.SetTextAsync(text) : Task.CompletedTask;
}
