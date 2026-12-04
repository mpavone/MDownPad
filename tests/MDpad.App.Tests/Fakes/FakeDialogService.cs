using MDpad.App.Services;
using MDpad.Core.Text;

namespace MDpad.App.Tests.Fakes;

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

    public Queue<bool> SaveAsUtf8Answers { get; } = new();

    public Queue<TextEncodingKind?> Encodings { get; } = new();

    public List<string> Calls { get; } = [];

    public List<string> Errors { get; } = [];

    public Task<SaveChoice> AskSaveChangesAsync(string documentName)
    {
        Calls.Add($"AskSaveChanges:{documentName}");
        return Task.FromResult(Next(SaveChoices, nameof(SaveChoices)));
    }

    public Task<MultiSaveChoice> AskSaveAllAsync(IReadOnlyList<string> documentNames)
    {
        Calls.Add($"AskSaveAll:{string.Join(",", documentNames)}");
        return Task.FromResult(Next(MultiSaveChoices, nameof(MultiSaveChoices)));
    }

    public Task<IReadOnlyList<string>> PickFilesToOpenAsync()
    {
        Calls.Add("PickFilesToOpen");
        return Task.FromResult(Next(FilesToOpen, nameof(FilesToOpen)));
    }

    public Task<string?> PickSavePathAsync(string suggestedName)
    {
        Calls.Add($"PickSavePath:{suggestedName}");
        return Task.FromResult(Next(SavePaths, nameof(SavePaths)));
    }

    public Task<bool> AskSaveAsUtf8Async(string documentName, string encodingName)
    {
        Calls.Add($"AskSaveAsUtf8:{documentName}:{encodingName}");
        return Task.FromResult(Next(SaveAsUtf8Answers, nameof(SaveAsUtf8Answers)));
    }

    public Task<TextEncodingKind?> PickEncodingAsync(TextEncodingKind current)
    {
        Calls.Add($"PickEncoding:{current}");
        return Task.FromResult(Next(Encodings, nameof(Encodings)));
    }

    public void ShowError(string message)
    {
        Calls.Add("ShowError");
        Errors.Add(message);
    }

    private static T Next<T>(Queue<T> queue, string name) =>
        queue.TryDequeue(out var answer)
            ? answer
            : throw new InvalidOperationException($"No scripted answer left in {name}.");
}
