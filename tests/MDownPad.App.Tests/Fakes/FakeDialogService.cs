using MDownPad.App.Services;
using MDownPad.Core.Text;

namespace MDownPad.App.Tests.Fakes;

/// <summary>
/// Dialog service with scripted answers (one queue per dialog kind) and a log of every call made.
/// An unscripted question fails the test instead of guessing an answer.
/// </summary>
public sealed class FakeDialogService : IDialogService
{
    public Queue<SaveChoice> SaveChoices { get; } = new();

    public Queue<MultiSaveChoice> MultiSaveChoices { get; } = new();

    public Queue<IReadOnlyList<string>> FilesToOpen { get; } = new();

    public Queue<string?> SavePaths { get; } = new();

    public Queue<string?> ExportPaths { get; } = new();

    public Queue<bool> SaveAsUtf8Answers { get; } = new();

    public Queue<TextEncodingKind?> Encodings { get; } = new();

    public Queue<bool> StopAssociationAnswers { get; } = new();

    public List<string> Infos { get; } = [];

    /// <summary>When set, the next Save / Don't Save / Cancel question waits for this answer (then it is cleared),
    /// to keep a confirmation in progress.</summary>
    public TaskCompletionSource<SaveChoice>? PendingSaveChoice { get; set; }

    public List<string> Calls { get; } = [];

    public List<string> Errors { get; } = [];

    /// <summary>Runs on every call (with its log entry) before the answer is returned, to simulate what the
    /// user does in other windows while a dialog is open.</summary>
    public Action<string>? OnCall { get; set; }

    public Task<SaveChoice> AskSaveChangesAsync(string documentName)
    {
        Record($"AskSaveChanges:{documentName}");
        if (PendingSaveChoice is { } pending)
        {
            PendingSaveChoice = null;
            return pending.Task;
        }

        return Task.FromResult(Next(SaveChoices, nameof(SaveChoices)));
    }

    public Task<MultiSaveChoice> AskSaveAllAsync(IReadOnlyList<string> documentNames)
    {
        Record($"AskSaveAll:{string.Join(",", documentNames)}");
        return Task.FromResult(Next(MultiSaveChoices, nameof(MultiSaveChoices)));
    }

    public Task<IReadOnlyList<string>> PickFilesToOpenAsync()
    {
        Record("PickFilesToOpen");
        return Task.FromResult(Next(FilesToOpen, nameof(FilesToOpen)));
    }

    public Task<string?> PickSavePathAsync(string suggestedName)
    {
        Record($"PickSavePath:{suggestedName}");
        return Task.FromResult(Next(SavePaths, nameof(SavePaths)));
    }

    public Task<string?> PickExportPathAsync(string suggestedName)
    {
        Record($"PickExportPath:{suggestedName}");
        return Task.FromResult(Next(ExportPaths, nameof(ExportPaths)));
    }

    public Task<bool> AskSaveAsUtf8Async(string documentName, string encodingName)
    {
        Record($"AskSaveAsUtf8:{documentName}:{encodingName}");
        return Task.FromResult(Next(SaveAsUtf8Answers, nameof(SaveAsUtf8Answers)));
    }

    public Task<TextEncodingKind?> PickEncodingAsync(TextEncodingKind current)
    {
        Record($"PickEncoding:{current}");
        return Task.FromResult(Next(Encodings, nameof(Encodings)));
    }

    public void ShowError(string message)
    {
        Record("ShowError");
        Errors.Add(message);
    }

    public Task<bool> AskStopAssociationAsync()
    {
        Record("AskStopAssociation");
        return Task.FromResult(Next(StopAssociationAnswers, nameof(StopAssociationAnswers)));
    }

    public void ShowInfo(string message)
    {
        Record("ShowInfo");
        Infos.Add(message);
    }

    private static T Next<T>(Queue<T> queue, string name) =>
        queue.TryDequeue(out var answer)
            ? answer
            : throw new InvalidOperationException($"No scripted answer left in {name}.");

    private void Record(string call)
    {
        Calls.Add(call);
        OnCall?.Invoke(call);
    }
}
