using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MDownPad.App.Views.Dialogs;

namespace MDownPad.App.Tests.Views;

public sealed class CrashDialogTests : IDisposable
{
    private readonly Window _owner = new() { Width = 800, Height = 600 };

    public CrashDialogTests()
    {
        _owner.Show();
        Dispatcher.UIThread.RunJobs();
    }

    public void Dispose() => _owner.Close();

    [AvaloniaFact]
    public void Ask_ModalOwnedDialog_WithMessageAndExactButtons()
    {
        var answer = new CrashDialog("/cache/crash-1.log").AskAsync(_owner);

        Dispatcher.UIThread.RunJobs();
        var dialog = Assert.Single(_owner.OwnedWindows);
        Assert.Equal(["Save open documents and exit", "Exit without saving"], ButtonTexts(dialog));
        Assert.Contains("MDownPad ran into a problem. Details were saved to /cache/crash-1.log.", Texts(dialog));
        Assert.False(answer.IsCompleted);

        Click(dialog, "Exit without saving");

        Assert.Equal(CrashChoice.ExitWithoutSaving, answer.Result);
        Assert.Empty(_owner.OwnedWindows);
    }

    [AvaloniaFact]
    public void Ask_SaveAndExitButton()
    {
        var answer = new CrashDialog("/cache/crash-1.log").AskAsync(_owner);
        Dispatcher.UIThread.RunJobs();

        Click(Assert.Single(_owner.OwnedWindows), "Save open documents and exit");

        Assert.Equal(CrashChoice.SaveAndExit, answer.Result);
    }

    [AvaloniaFact]
    public void Ask_ClosedWithoutAnswer_IsSaveAndExit()
    {
        var answer = new CrashDialog("/cache/crash-1.log").AskAsync(_owner);
        Dispatcher.UIThread.RunJobs();

        Assert.Single(_owner.OwnedWindows).Close();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(CrashChoice.SaveAndExit, answer.Result);
    }

    [AvaloniaFact]
    public void Ask_WithoutOwner_ShowsWindow()
    {
        var dialog = new CrashDialog("");
        var answer = dialog.AskAsync(null);
        Dispatcher.UIThread.RunJobs();

        Assert.True(dialog.IsVisible);
        Assert.Contains("MDownPad ran into a problem. The details could not be saved.", Texts(dialog));
        Click(dialog, "Exit without saving");
        Assert.Equal(CrashChoice.ExitWithoutSaving, answer.Result);
    }

    [AvaloniaFact]
    public void Ask_AfterFailedSaves_NamesTheUnsavedDocuments()
    {
        var answer = new CrashDialog("/cache/crash-1.log", ["Untitled-1", "a.md"]).AskAsync(_owner);
        Dispatcher.UIThread.RunJobs();

        var dialog = Assert.Single(_owner.OwnedWindows);
        Assert.Contains(
            "MDownPad ran into a problem. Details were saved to /cache/crash-1.log.\n\n"
            + "These documents were not saved: Untitled-1, a.md.",
            Texts(dialog));
        Click(dialog, "Exit without saving");
        Assert.Equal(CrashChoice.ExitWithoutSaving, answer.Result);
    }

    [AvaloniaFact]
    public async Task Ask_DialogCannotBeShown_Faults()
    {
        var hiddenOwner = new Window();

        await Assert.ThrowsAnyAsync<InvalidOperationException>(
            () => new CrashDialog("/cache/crash-1.log").AskAsync(hiddenOwner).WaitAsync(TimeSpan.FromSeconds(5),
                TestContext.Current.CancellationToken));
    }

    private static List<string> ButtonTexts(Window dialog) =>
        dialog.GetVisualDescendants().OfType<Button>().Select(b => b.Content as string).OfType<string>().ToList();

    private static List<string> Texts(Window dialog) =>
        dialog.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).OfType<string>().ToList();

    private static void Click(Window dialog, string text)
    {
        dialog.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, text))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }
}
