namespace MDpad.Core.Association;

/// <summary>The Markdown file types MDpad registers for.</summary>
public static class MarkdownTypes
{
    /// <summary>File extensions, with the leading dot.</summary>
    public static readonly IReadOnlyList<string> Extensions = [".md", ".markdown", ".mdown"];

    /// <summary>MIME types.</summary>
    public static readonly IReadOnlyList<string> MimeTypes = ["text/markdown", "text/x-markdown"];
}

/// <summary>How MDpad is currently associated with Markdown files.</summary>
public enum AssociationState
{
    /// <summary>MDpad is not registered.</summary>
    Off,

    /// <summary>MDpad is registered and is the default app.</summary>
    On,

    /// <summary>MDpad is registered but another app is the default.</summary>
    NotDefault,

    /// <summary>The registration points at another copy of MDpad.</summary>
    OtherCopy,
}

/// <summary>Current association state; <paramref name="OtherCopyPath"/> is set for <see cref="AssociationState.OtherCopy"/>.</summary>
public sealed record AssociationStatus(AssociationState State, string? OtherCopyPath = null);

/// <summary>Result category of an enable or disable request.</summary>
public enum AssociationOutcome
{
    /// <summary>The association was registered.</summary>
    Enabled,

    /// <summary>The user must confirm in the system's default-app UI.</summary>
    NeedsConfirmation,

    /// <summary>The association was removed.</summary>
    Disabled,

    /// <summary>The operation failed.</summary>
    Failed,
}

/// <summary>Outcome of an enable or disable request, with an error message on failure.</summary>
public sealed record AssociationResult(AssociationOutcome Outcome, string? Error = null);
