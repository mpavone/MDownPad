using MDownPad.Core.Association;

namespace MDownPad.App.Services;

/// <summary>What the "Open .md files with MDownPad" menu item shows.</summary>
public sealed record AssociationMenuState(bool IsEnabled, bool IsChecked, string? ToolTip);

/// <summary>Drives the file-association menu item: reads the state and runs the toggle with its dialogs. The
/// association itself runs on the thread pool (it may start processes); the chooser and dialogs on the caller's
/// (UI) thread.</summary>
public sealed class FileAssociationController(IFileAssociation association, IDialogService dialogs)
{
    private const string UnavailableTip = "Available only when running the published MDownPad executable.";

    private int _busy;
    private AssociationMenuState _last = new(false, false, UnavailableTip);

    public async Task<AssociationMenuState> GetMenuStateAsync()
    {
        var state = await Task.Run(CurrentState).ConfigureAwait(true);
        _last = state.Menu;
        return state.Menu;
    }

    /// <summary>Toggles the association and returns the state to show afterwards; a call made while another one
    /// runs is ignored (it returns the last known state).</summary>
    public async Task<AssociationMenuState> ToggleAsync(Func<nint> ownerWindow)
    {
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
        {
            return _last;
        }

        try
        {
            var (menu, status) = await Task.Run(CurrentState).ConfigureAwait(true);
            if (menu.IsEnabled)
            {
                if (status.State == AssociationState.On)
                {
                    await DisableAsync().ConfigureAwait(true);
                }
                else
                {
                    await EnableAsync(ownerWindow).ConfigureAwait(true);
                }
            }

            return _last = (await Task.Run(CurrentState).ConfigureAwait(true)).Menu;
        }
        finally
        {
            Volatile.Write(ref _busy, 0);
        }
    }

    private async Task DisableAsync()
    {
        if (!await dialogs.AskStopAssociationAsync().ConfigureAwait(true))
        {
            return;
        }

        var result = await Task.Run(association.Disable).ConfigureAwait(true);
        if (result.Outcome == AssociationOutcome.Failed)
        {
            ShowFailure(result);
        }
        else
        {
            dialogs.ShowInfo("MDownPad no longer opens .md files.");
        }
    }

    private async Task EnableAsync(Func<nint> ownerWindow)
    {
        var result = await Task.Run(association.Enable).ConfigureAwait(true);
        switch (result.Outcome)
        {
            case AssociationOutcome.Failed:
                ShowFailure(result);
                break;
            case AssociationOutcome.NeedsConfirmation:
                dialogs.ShowInfo(
                    "Windows needs your confirmation: in the window that opens, choose MDownPad for .md files (select 'Always' if asked).");
                association.OpenDefaultAppChooser(ownerWindow());
                break;
            default:
                dialogs.ShowInfo("MDownPad now opens .md files.");
                break;
        }
    }

    private void ShowFailure(AssociationResult result) =>
        dialogs.ShowError($"Could not change the .md file association: {result.Error}");

    private (AssociationMenuState Menu, AssociationStatus Status) CurrentState()
    {
        if (!association.IsAvailable)
        {
            return (new AssociationMenuState(false, false, UnavailableTip), new AssociationStatus(AssociationState.Off));
        }

        var status = association.GetStatus();
        var menu = status.State switch
        {
            AssociationState.On => new AssociationMenuState(true, true, null),
            AssociationState.NotDefault => new AssociationMenuState(true, false,
                "MDownPad is registered, but another app opens .md files. Click to choose MDownPad."),
            AssociationState.OtherCopy => new AssociationMenuState(true, false,
                $"Another copy of MDownPad ({status.OtherCopyPath}) opens .md files. Click to use this copy."),
            _ => new AssociationMenuState(true, false, null),
        };
        return (menu, status);
    }
}
