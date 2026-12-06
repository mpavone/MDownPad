using MDownPad.Core.Text;

namespace MDownPad.App.Services;

public enum SaveChoice
{
    Save,
    DontSave,
    Cancel,
}

public enum MultiSaveChoice
{
    SaveAll,
    DiscardAll,
    Cancel,
}

/// <summary>The questions and pickers the view-models need from the UI.</summary>
public interface IDialogService
{
    Task<SaveChoice> AskSaveChangesAsync(string documentName);

    Task<MultiSaveChoice> AskSaveAllAsync(IReadOnlyList<string> documentNames);

    /// <summary>Returns the chosen paths; empty when cancelled.</summary>
    Task<IReadOnlyList<string>> PickFilesToOpenAsync();

    /// <summary>Returns the chosen path, or null when cancelled.</summary>
    Task<string?> PickSavePathAsync(string suggestedName);

    /// <summary>Returns the chosen .html path, or null when cancelled.</summary>
    Task<string?> PickExportPathAsync(string suggestedName);

    /// <summary>Asks whether a document its encoding cannot represent may be saved as UTF-8 instead.</summary>
    Task<bool> AskSaveAsUtf8Async(string documentName, string encodingName);

    /// <summary>Returns the chosen encoding, or null when cancelled.</summary>
    Task<TextEncodingKind?> PickEncodingAsync(TextEncodingKind current);

    /// <summary>Asks whether MDownPad should stop opening .md files.</summary>
    Task<bool> AskStopAssociationAsync();

    void ShowError(string message);

    /// <summary>Shows a non-modal informational notification.</summary>
    void ShowInfo(string message);
}
