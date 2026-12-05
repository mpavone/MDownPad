using Avalonia.Controls;

namespace MDpad.App.Views.Dialogs;

/// <summary>Shown after an unhandled error: save the open documents and exit, or exit without saving. Closing it
/// any other way counts as "Save open documents and exit" (the choice that loses nothing).</summary>
public partial class CrashDialog : Window
{
    private readonly TaskCompletionSource<CrashChoice> _choice = new();

    public CrashDialog()
        : this(string.Empty)
    {
    }

    public CrashDialog(string logPath)
    {
        Message = logPath.Length > 0
            ? $"MDpad ran into a problem. Details were saved to {logPath}."
            : "MDpad ran into a problem. The details could not be saved.";
        DataContext = this;
        InitializeComponent();
        SaveAndExitButton.Click += (_, _) => Choose(CrashChoice.SaveAndExit);
        ExitButton.Click += (_, _) => Choose(CrashChoice.ExitWithoutSaving);
        Closed += (_, _) => _choice.TrySetResult(CrashChoice.SaveAndExit);
    }

    public string Message { get; }

    /// <summary>Shows the dialog (modal to <paramref name="owner"/> when there is one) and returns the choice.</summary>
    public Task<CrashChoice> AskAsync(Window? owner)
    {
        if (owner is not null)
        {
            _ = ShowDialog(owner);
        }
        else
        {
            Show();
        }

        return _choice.Task;
    }

    private void Choose(CrashChoice choice)
    {
        _choice.TrySetResult(choice);
        Close();
    }
}
