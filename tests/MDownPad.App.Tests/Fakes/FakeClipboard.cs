using MDownPad.App.Services;

namespace MDownPad.App.Tests.Fakes;

/// <summary>Clipboard that records every text it is given.</summary>
public sealed class FakeClipboard : IClipboardService
{
    public List<string> Texts { get; } = [];

    public string? Text => Texts.Count > 0 ? Texts[^1] : null;

    public Task SetTextAsync(string text)
    {
        Texts.Add(text);
        return Task.CompletedTask;
    }
}
