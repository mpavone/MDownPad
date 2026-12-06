namespace MDownPad.Core.Association;

/// <summary>Per-user registration of MDownPad as a Markdown file handler. No member throws.</summary>
public interface IFileAssociation
{
    /// <summary>Whether association is supported in this process.</summary>
    bool IsAvailable { get; }

    /// <summary>Current state; any error is reported as <see cref="AssociationState.Off"/>.</summary>
    AssociationStatus GetStatus();

    /// <summary>Registers MDownPad as a Markdown handler.</summary>
    AssociationResult Enable();

    /// <summary>Removes the registration.</summary>
    AssociationResult Disable();

    /// <summary>Re-points a registration to this copy; true when it did so.</summary>
    bool Repair();

    /// <summary>Opens the system default-app chooser (Windows); a no-op elsewhere.</summary>
    void OpenDefaultAppChooser(nint ownerWindow);
}

/// <summary>Association stand-in for platforms or launches where it is not supported.</summary>
public sealed class UnavailableFileAssociation : IFileAssociation
{
    /// <inheritdoc />
    public bool IsAvailable => false;

    /// <inheritdoc />
    public AssociationStatus GetStatus() => new(AssociationState.Off);

    /// <inheritdoc />
    public AssociationResult Enable() => new(AssociationOutcome.Failed, "not available");

    /// <inheritdoc />
    public AssociationResult Disable() => new(AssociationOutcome.Failed, "not available");

    /// <inheritdoc />
    public bool Repair() => false;

    /// <inheritdoc />
    public void OpenDefaultAppChooser(nint ownerWindow)
    {
    }
}
