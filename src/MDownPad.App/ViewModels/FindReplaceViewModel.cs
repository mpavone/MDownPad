using AvaloniaEdit.Document;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MDownPad.Core.Text;

namespace MDownPad.App.ViewModels;

/// <summary>
/// The find / replace bar of one document. Searching is on demand (Enter, the buttons): typing only validates the
/// query, so a large document is scanned once per command rather than once per keystroke. The editor selection is
/// read and set through delegates, which keeps this class independent of the editor control.
/// </summary>
public sealed partial class FindReplaceViewModel : ObservableObject
{
    private readonly TextDocument _document;
    private readonly Func<(int Start, int Length)> _getSelection;
    private readonly Action<int, int> _select;

    public FindReplaceViewModel(TextDocument doc, Func<(int Start, int Length)> getSelection, Action<int, int> select)
    {
        _document = doc;
        _getSelection = getSelection;
        _select = select;
    }

    /// <summary>Raised by <see cref="CloseCommand"/>; the view hides the bar and returns the focus to the editor.</summary>
    public event EventHandler? CloseRequested;

    [ObservableProperty]
    public partial string Query { get; set; } = "";

    [ObservableProperty]
    public partial string Replacement { get; set; } = "";

    [ObservableProperty]
    public partial bool MatchCase { get; set; }

    [ObservableProperty]
    public partial bool WholeWord { get; set; }

    [ObservableProperty]
    public partial bool UseRegex { get; set; }

    [ObservableProperty]
    public partial bool IsReplaceVisible { get; set; }

    /// <summary>The regex error of the current query, or null.</summary>
    [ObservableProperty]
    public partial string? Error { get; private set; }

    /// <summary>"No results", "N of M" or "Replaced N"; empty when nothing was searched yet.</summary>
    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    private SearchOptions Options => new(MatchCase, WholeWord, UseRegex);

    partial void OnQueryChanged(string value) => QueryChanged();

    partial void OnMatchCaseChanged(bool value) => QueryChanged();

    partial void OnWholeWordChanged(bool value) => QueryChanged();

    partial void OnUseRegexChanged(bool value) => QueryChanged();

    private void QueryChanged()
    {
        Status = "";
        Validate();
    }

    private bool Validate()
    {
        TextSearch.TryValidate(Query, Options, out var error);
        Error = error;
        return error is null;
    }

    [RelayCommand]
    private void FindNext() => Find(backward: false);

    [RelayCommand]
    private void FindPrevious() => Find(backward: true);

    private void Find(bool backward)
    {
        if (!Validate() || Query.Length == 0)
        {
            return;
        }

        var (start, length) = _getSelection();
        Go(backward ? start : start + length, backward);
    }

    /// <summary>Selects the match after (before) <paramref name="from"/>, wrapping around, and updates the status.</summary>
    private void Go(int from, bool backward)
    {
        var text = _document.Text;
        if (TextSearch.FindNext(text, Query, from, Options, backward) is not { } match)
        {
            Status = "No results";
            return;
        }

        _select(match.Start, match.Length);
        var all = TextSearch.FindAll(text, Query, Options);
        if (all.Count == 0)
        {
            Status = "No results";
            return;
        }

        // The match found from a caret inside a listed match (overlapping matches) is not itself in the list:
        // count the listed matches before it instead.
        var before = 0;
        while (before < all.Count && all[before].Start < match.Start)
        {
            before++;
        }

        Status = $"{Math.Min(before + 1, all.Count)} of {all.Count}";
    }

    /// <summary>Replaces the selected match (if the selection is one) and selects the next match.</summary>
    [RelayCommand]
    private void Replace()
    {
        if (!Validate() || Query.Length == 0)
        {
            return;
        }

        var (start, length) = _getSelection();
        var text = _document.Text;
        var options = Options;
        if (TextSearch.FindNext(text, Query, start, options) is { } current
            && current.Start == start && current.Length == length)
        {
            // A null expansion means the match no longer matches in context: skip it, never insert literally.
            if (TextSearch.ExpandReplacement(text, current, Query, Replacement, options) is { } replacement)
            {
                _document.Replace(start, length, replacement);
                Go(start + replacement.Length, backward: false);
                return;
            }
        }

        Go(start + length, backward: false);
    }

    /// <summary>Replaces every match in one undo step.</summary>
    [RelayCommand]
    private void ReplaceAll()
    {
        if (!Validate() || Query.Length == 0)
        {
            return;
        }

        var text = _document.Text;
        var options = Options;
        // Expanded against the original text, before any edit changes the context of later matches.
        var edits = new List<(TextMatch Match, string Replacement)>();
        foreach (var match in TextSearch.FindAll(text, Query, options))
        {
            if (TextSearch.ExpandReplacement(text, match, Query, Replacement, options) is { } replacement)
            {
                edits.Add((match, replacement));
            }
        }

        if (edits.Count > 0)
        {
            _document.BeginUpdate();
            try
            {
                for (var i = edits.Count - 1; i >= 0; i--)
                {
                    _document.Replace(edits[i].Match.Start, edits[i].Match.Length, edits[i].Replacement);
                }
            }
            finally
            {
                _document.EndUpdate();
            }
        }

        Status = edits.Count == 0 ? "No results" : $"Replaced {edits.Count}";
    }

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke(this, EventArgs.Empty);
}
