using MDownPad.App.ViewModels;
using MDownPad.Core.Diagnostics;

namespace MDownPad.App;

/// <summary>The answers of the crash dialog.</summary>
public enum CrashChoice
{
    SaveAndExit,
    ExitWithoutSaving,
}

/// <summary>
/// Handles unhandled UI-thread exceptions (spec §5.12). The first one is written to a crash log and shows the crash
/// dialog; while it is open, the next <see cref="MaxFurtherLogs"/> exceptions are logged too and any later ones are
/// only counted (a summary is logged at exit), so a repeating exception cannot flood the cache directory.
/// "Save open documents and exit" tries to save every dirty document without asking (Untitled ones through Save
/// As); when all are saved the process exits, otherwise (a save cancelled, failed or threw — the error is logged)
/// the dialog is shown again naming the unsaved documents, so the user can retry or exit without saving.
/// "Exit without saving" drops all windows and exits. If the dialog itself fails, that is logged and the process
/// exits. Must be used on the UI thread.
/// </summary>
/// <param name="askAsync">Shows the crash dialog for the log path and the names of the documents that could not be
/// saved (empty the first time), and returns the choice.</param>
/// <param name="exit">Ends the process with the given exit code.</param>
internal sealed class CrashReporter(
    string cacheDir,
    Workspace workspace,
    Func<string, IReadOnlyList<string>, Task<CrashChoice>> askAsync,
    Action<int> exit)
{
    /// <summary>The exit code after a crash.</summary>
    public const int ExitCode = 1;

    /// <summary>How many further exceptions are logged while the crash dialog is handled.</summary>
    public const int MaxFurtherLogs = 3;

    private bool _handling;
    private int _furtherLogged;
    private int _unlogged;

    public void Report(Exception ex)
    {
        if (!_handling)
        {
            _handling = true;
            _ = HandleAsync(CrashLog.Write(cacheDir, ex));
        }
        else if (_furtherLogged < MaxFurtherLogs)
        {
            _furtherLogged++;
            CrashLog.Write(cacheDir, ex);
        }
        else
        {
            _unlogged++;
        }
    }

    private async Task HandleAsync(string logPath)
    {
        IReadOnlyList<string> unsaved = [];
        while (true)
        {
            CrashChoice choice;
            try
            {
                choice = await askAsync(logPath, unsaved);
            }
            catch (Exception ex)
            {
                CrashLog.Write(cacheDir, ex);
                break;
            }

            if (choice == CrashChoice.ExitWithoutSaving)
            {
                break;
            }

            unsaved = await SaveAllAsync();
            if (unsaved.Count == 0)
            {
                break;
            }
        }

        try
        {
            workspace.CloseAllWithoutSaving();
        }
        catch (Exception ex)
        {
            CrashLog.Write(cacheDir, ex);
        }

        if (_unlogged > 0)
        {
            CrashLog.Write(cacheDir, new InvalidOperationException(
                $"{_unlogged} more unhandled exceptions occurred while the crash dialog was open; they were not logged."));
        }

        exit(ExitCode);
    }

    /// <summary>Tries to save every dirty document (a failure does not stop the others) and returns the names of
    /// those still unsaved afterwards.</summary>
    private async Task<IReadOnlyList<string>> SaveAllAsync()
    {
        foreach (var document in DirtyDocuments())
        {
            try
            {
                await document.SaveAsync();
            }
            catch (Exception ex)
            {
                CrashLog.Write(cacheDir, ex);
            }
        }

        // Re-read: a document may have become dirty again while the saves ran.
        return DirtyDocuments().Select(d => d.DisplayName).ToList();
    }

    private List<DocumentViewModel> DirtyDocuments() =>
        workspace.Windows.SelectMany(w => w.Tabs).Where(d => d.IsDirty).ToList();
}
