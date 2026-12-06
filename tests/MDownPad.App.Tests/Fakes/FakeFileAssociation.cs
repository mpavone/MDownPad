using MDownPad.Core.Association;

namespace MDownPad.App.Tests.Fakes;

/// <summary>Scripted association that records every call; never touches the real desktop.</summary>
public sealed class FakeFileAssociation : IFileAssociation
{
    public bool IsAvailable { get; set; } = true;

    public AssociationStatus Status { get; set; } = new(AssociationState.Off);

    public AssociationResult EnableResult { get; set; } = new(AssociationOutcome.Enabled);

    public AssociationResult DisableResult { get; set; } = new(AssociationOutcome.Disabled);

    public List<string> Calls { get; } = [];

    /// <summary>Handle passed to the last <see cref="OpenDefaultAppChooser"/> call.</summary>
    public nint? ChooserOwner { get; private set; }

    /// <summary>Runs inside <see cref="Enable"/> (on the worker thread), to hold a toggle in progress.</summary>
    public Action? OnEnable { get; set; }

    public AssociationStatus GetStatus()
    {
        lock (Calls)
        {
            Calls.Add("GetStatus");
        }

        return Status;
    }

    public AssociationResult Enable()
    {
        lock (Calls)
        {
            Calls.Add("Enable");
        }

        OnEnable?.Invoke();
        return EnableResult;
    }

    public AssociationResult Disable()
    {
        lock (Calls)
        {
            Calls.Add("Disable");
        }

        return DisableResult;
    }

    public bool Repair()
    {
        lock (Calls)
        {
            Calls.Add("Repair");
        }

        return false;
    }

    public void OpenDefaultAppChooser(nint ownerWindow)
    {
        lock (Calls)
        {
            Calls.Add("OpenDefaultAppChooser");
        }

        ChooserOwner = ownerWindow;
    }
}
