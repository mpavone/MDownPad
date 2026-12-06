using System.Text.Json.Serialization;

namespace MDownPad.Core.Association;

/// <summary>What the Linux association did, stored in <c>$XDG_DATA_HOME/mdownpad/association.json</c>.</summary>
public sealed class LinuxAssociationRecord
{
    /// <summary>The executable the desktop file launches.</summary>
    public string ExePath { get; set; } = "";

    /// <summary>The user's own <c>[Default Applications]</c> entries before the first enable.</summary>
    public List<MimeEntrySnapshot> Snapshot { get; set; } = [];
}

/// <summary>One <c>[Default Applications]</c> entry of one list file; null <see cref="PreviousValue"/> means absent.</summary>
public sealed class MimeEntrySnapshot
{
    public string ListFile { get; set; } = "";

    public string MimeType { get; set; } = "";

    public string? PreviousValue { get; set; }

    /// <summary>
    /// Whether the list file existed before the first enable. When false, Disable deletes the file once only
    /// empty sections are left. Defaults to true, so a record without the field never causes a delete.
    /// </summary>
    public bool ListFileExisted { get; set; } = true;
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(LinuxAssociationRecord))]
public sealed partial class LinuxAssociationJsonContext : JsonSerializerContext;
