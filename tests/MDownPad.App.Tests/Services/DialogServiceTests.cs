using Avalonia.Controls;
using Avalonia.Controls.Notifications;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MDownPad.App.Services;
using MDownPad.App.Views.Dialogs;
using MDownPad.Core.Text;

namespace MDownPad.App.Tests.Services;

public sealed class DialogServiceTests : IDisposable
{
    private readonly Window _owner = new() { Width = 800, Height = 600 };
    private readonly DialogService _service;

    public DialogServiceTests()
    {
        _service = new DialogService(() => _owner);
        _owner.Show();
        Dispatcher.UIThread.RunJobs();
    }

    public void Dispose() => _owner.Close();

    [AvaloniaFact]
    public void AskSaveChanges_ModalOwnedDialog_WithExactButtons()
    {
        var answer = _service.AskSaveChangesAsync("notes.md");

        var dialog = OpenDialog();
        Assert.Equal(["Save", "Don't Save", "Cancel"], ButtonTexts(dialog));
        Assert.Contains(Texts(dialog), t => t.Contains("notes.md", StringComparison.Ordinal));
        Assert.False(answer.IsCompleted);

        ClickButton(dialog, "Don't Save");

        Assert.Equal(SaveChoice.DontSave, answer.Result);
        Assert.Empty(_owner.OwnedWindows);
    }

    [AvaloniaFact]
    public void AskSaveChanges_ClosedWithoutAnswer_IsCancel()
    {
        var answer = _service.AskSaveChangesAsync("notes.md");

        OpenDialog().Close();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(SaveChoice.Cancel, answer.Result);
    }

    [AvaloniaFact]
    public void AskSaveAll_ListsNames_WithExactButtons()
    {
        var answer = _service.AskSaveAllAsync(["a.md", "Untitled-3"]);

        var dialog = OpenDialog();
        Assert.Equal(["Save All", "Discard All", "Cancel"], ButtonTexts(dialog));
        var texts = Texts(dialog);
        Assert.Contains("a.md", texts);
        Assert.Contains("Untitled-3", texts);

        ClickButton(dialog, "Save All");

        Assert.Equal(MultiSaveChoice.SaveAll, answer.Result);
    }

    [AvaloniaFact]
    public void AskSaveAsUtf8_ExactQuestionAndButtons()
    {
        var answer = _service.AskSaveAsUtf8Async("notes.md", "Windows-1252");

        var dialog = OpenDialog();
        Assert.Equal(["Save as UTF-8", "Cancel"], ButtonTexts(dialog));
        Assert.Contains("notes.md contains characters that Windows-1252 cannot store. Save it as UTF-8?", Texts(dialog));

        ClickButton(dialog, "Save as UTF-8");

        Assert.True(answer.Result);
    }

    [AvaloniaFact]
    public void PickEncoding_StartsAtCurrent_ReturnsChoice()
    {
        var answer = _service.PickEncodingAsync(TextEncodingKind.Utf16LE);

        var dialog = OpenDialog();
        var list = dialog.GetVisualDescendants().OfType<ListBox>().Single();
        Assert.Equal(5, list.ItemCount);
        Assert.Equal(TextEncodingKind.Utf16LE, Assert.IsType<EncodingChoice>(list.SelectedItem).Kind);
        list.SelectedIndex = 3;
        ClickButton(dialog, "Reopen");

        Assert.Equal(TextEncodingKind.Windows1252, answer.Result);
    }

    [AvaloniaFact]
    public void PickEncoding_Cancel_ReturnsNull()
    {
        var answer = _service.PickEncodingAsync(TextEncodingKind.Utf8);

        ClickButton(OpenDialog(), "Cancel");

        Assert.Null(answer.Result);
    }

    [AvaloniaFact]
    public void ShowError_IsNonModalNotificationInTheWindow()
    {
        _service.ShowError("Could not open /x/a.md: denied");
        Dispatcher.UIThread.RunJobs();

        Assert.Empty(_owner.OwnedWindows);
        var card = Assert.Single(_owner.GetVisualDescendants().OfType<NotificationCard>());
        Assert.Contains(card.GetLogicalDescendants().OfType<TextBlock>(),
            t => t.Text == "Could not open /x/a.md: denied");
    }

    [AvaloniaFact]
    public async Task NoOwnerWindow_QuestionsCancelAndPickersReturnNothing()
    {
        var service = new DialogService(() => null);

        Assert.Equal(SaveChoice.Cancel, await service.AskSaveChangesAsync("a.md"));
        Assert.Equal(MultiSaveChoice.Cancel, await service.AskSaveAllAsync(["a.md", "b.md"]));
        Assert.False(await service.AskSaveAsUtf8Async("a.md", "UTF-16 LE"));
        Assert.Null(await service.PickEncodingAsync(TextEncodingKind.Utf8));
        Assert.Empty(await service.PickFilesToOpenAsync());
        Assert.Null(await service.PickSavePathAsync("a.md"));
        service.ShowError("ignored");
    }

    private Window OpenDialog()
    {
        Dispatcher.UIThread.RunJobs();
        var dialog = Assert.Single(_owner.OwnedWindows);
        Assert.True(dialog.IsVisible);
        return dialog;
    }

    private static List<string> ButtonTexts(Window dialog) =>
        dialog.GetVisualDescendants().OfType<Button>().Select(b => b.Content as string).OfType<string>().ToList();

    private static List<string> Texts(Window dialog) =>
        dialog.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).OfType<string>().ToList();

    private static void ClickButton(Window dialog, string text)
    {
        var button = dialog.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, text));
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }
}
