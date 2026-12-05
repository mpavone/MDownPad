using MDpad.App.ViewModels;
using MDpad.Core.Diagnostics;

namespace MDpad.App;

/// <summary>The answers of the crash dialog.</summary>
public enum CrashChoice
{
    SaveAndExit,
    ExitWithoutSaving,
}

/// <summary>
/// Handles unhandled UI-thread exceptions (spec §5.12): each one is written to a crash log; the first one shows
/// the crash dialog (later ones while it is open are only logged). "Save open documents and exit" saves every dirty
/// document without asking (Untitled ones through Save As) and exits; if a save fails or is cancelled the dialog is
/// shown again. "Exit without saving" drops all windows and exits. If the dialog itself fails, the failure is
/// logged and the process exits. Must be used on the UI thread.
/// </summary>
/// <param name="askAsync">Shows the crash dialog for the given log path and returns the choice.</param>
/// <param name="exit">Ends the process with the given exit code.</param>
internal sealed class CrashReporter(
    string cacheDir, Workspace workspace, Func<string, Task<CrashChoice>> askAsync, Action<int> exit)
{
    /// <summary>The exit code after a crash.</summary>
    public const int ExitCode = 1;

    private bool _handling;

    public void Report(Exception ex)
    {
        var logPath = CrashLog.Write(cacheDir, ex);
        if (_handling)
        {
            return;
        }

        _handling = true;
        _ = HandleAsync(logPath);
    }

    private async Task HandleAsync(string logPath)
    {
        try
        {
            while (true)
            {
                if (await askAsync(logPath) == CrashChoice.ExitWithoutSaving)
                {
                    workspace.CloseAllWithoutSaving();
                    break;
                }

                if (await workspace.ConfirmQuitAsync(saveAllWithoutAsking: true))
                {
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            CrashLog.Write(cacheDir, ex);
        }

        exit(ExitCode);
    }
}
