using Avalonia.Controls;

namespace MDownPad.App.Views.Dialogs;

/// <summary>Shown after an unhandled error: save the open documents and exit, or exit without saving. Closing it
/// any other way counts as "Save open documents and exit" (the choice that loses nothing).</summary>
public partial class CrashDialog : Window
{
    private readonly TaskCompletionSource<CrashChoice> _choice = new();

    public CrashDialog()
        : this(string.Empty)
    {
    }

    /// <param name="logPath">The crash log ("" when it could not be written).</param>
    /// <param name="unsaved">Documents a previous "Save open documents and exit" could not save.</param>
    public CrashDialog(string logPath, IReadOnlyList<string>? unsaved = null)
    {
        Message = logPath.Length > 0
            ? $"MDownPad ran into a problem. Details were saved to {logPath}."
            : "MDownPad ran into a problem. The details could not be saved.";
        if (unsaved is { Count: > 0 })
        {
            Message += $"\n\nThese documents were not saved: {string.Join(", ", unsaved)}.";
        }

        DataContext = this;
        InitializeComponent();
        SaveAndExitButton.Click += (_, _) => Choose(CrashChoice.SaveAndExit);
        ExitButton.Click += (_, _) => Choose(CrashChoice.ExitWithoutSaving);
        Closed += (_, _) => _choice.TrySetResult(CrashChoice.SaveAndExit);
    }

    public string Message { get; }

    /// <summary>Shows the dialog (modal to <paramref name="owner"/> when there is one) and returns the choice. If the
    /// dialog cannot be shown, the returned task faults instead of waiting forever.</summary>
    public Task<CrashChoice> AskAsync(Window? owner)
    {
        try
        {
            if (owner is not null)
            {
                ShowDialog(owner).ContinueWith(
                    shown => _choice.TrySetException(shown.Exception!.InnerExceptions),
                    CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }
            else
            {
                Show();
            }
        }
        catch (Exception ex)
        {
            _choice.TrySetException(ex);
        }

        return _choice.Task;
    }

    private void Choose(CrashChoice choice)
    {
        _choice.TrySetResult(choice);
        Close();
    }
}
