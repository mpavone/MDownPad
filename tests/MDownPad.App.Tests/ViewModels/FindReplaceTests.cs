using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using AvaloniaEdit.Document;
using MDownPad.App.Services;
using MDownPad.App.Tests.Fakes;
using MDownPad.App.ViewModels;
using MDownPad.App.Views;
using MDownPad.Core.Files;
using MDownPad.Core.Settings;

namespace MDownPad.App.Tests.ViewModels;

public sealed class FindReplaceTests
{
    private sealed class Fixture
    {
        public Fixture(string text)
        {
            Doc = new TextDocument(text);
            Vm = new FindReplaceViewModel(Doc, () => Selection, (s, l) => Selection = (s, l));
        }

        public TextDocument Doc { get; }

        public (int Start, int Length) Selection { get; private set; }

        public void Select(int start, int length) => Selection = (start, length);

        public FindReplaceViewModel Vm { get; }
    }

    [Fact]
    public void FindNext_SelectsMatchAndWraps()
    {
        var f = new Fixture("ab ab ab");
        f.Vm.Query = "ab";

        f.Vm.FindNextCommand.Execute(null);
        Assert.Equal((0, 2), f.Selection);
        Assert.Equal("1 of 3", f.Vm.Status);
        f.Vm.FindNextCommand.Execute(null);
        Assert.Equal((3, 2), f.Selection);
        f.Vm.FindNextCommand.Execute(null);
        Assert.Equal((6, 2), f.Selection);
        Assert.Equal("3 of 3", f.Vm.Status);
        f.Vm.FindNextCommand.Execute(null);
        Assert.Equal((0, 2), f.Selection);
    }

    [Fact]
    public void FindNext_NoMatch_ReportsNoResults()
    {
        var f = new Fixture("abc");
        f.Vm.Query = "zzz";
        f.Vm.FindNextCommand.Execute(null);
        Assert.Equal("No results", f.Vm.Status);
    }

    [Fact]
    public void FindPrevious_WalksBackwardAndWraps()
    {
        var f = new Fixture("ab ab ab");
        f.Vm.Query = "ab";

        f.Vm.FindPreviousCommand.Execute(null);
        Assert.Equal((6, 2), f.Selection);
        f.Vm.FindPreviousCommand.Execute(null);
        Assert.Equal((3, 2), f.Selection);
        Assert.Equal("2 of 3", f.Vm.Status);
        f.Vm.FindPreviousCommand.Execute(null);
        Assert.Equal((0, 2), f.Selection);
        f.Vm.FindPreviousCommand.Execute(null);
        Assert.Equal((6, 2), f.Selection);
    }

    [Fact]
    public void InvalidRegex_ShowsErrorNoThrow()
    {
        var f = new Fixture("abc");
        f.Vm.UseRegex = true;
        f.Vm.Query = "(";

        Assert.NotNull(f.Vm.Error);
        f.Vm.FindNextCommand.Execute(null);
        f.Vm.ReplaceCommand.Execute(null);
        f.Vm.ReplaceAllCommand.Execute(null);
        Assert.Equal("abc", f.Doc.Text);

        f.Vm.Query = "b";
        Assert.Null(f.Vm.Error);
    }

    [Fact]
    public void Replace_ReplacesCurrentAndMovesNext()
    {
        var f = new Fixture("ab ab ab");
        f.Vm.Query = "ab";
        f.Vm.Replacement = "xyz";

        f.Vm.FindNextCommand.Execute(null);
        f.Vm.ReplaceCommand.Execute(null);

        Assert.Equal("xyz ab ab", f.Doc.Text);
        Assert.Equal((4, 2), f.Selection);

        f.Vm.ReplaceCommand.Execute(null);
        f.Vm.ReplaceCommand.Execute(null);
        Assert.Equal("xyz xyz xyz", f.Doc.Text);
        Assert.Equal("No results", f.Vm.Status);
    }

    [Fact]
    public void Replace_WithoutSelectedMatch_OnlySelectsNext()
    {
        var f = new Fixture("ab ab");
        f.Vm.Query = "ab";
        f.Vm.Replacement = "x";

        f.Vm.ReplaceCommand.Execute(null);

        Assert.Equal("ab ab", f.Doc.Text);
        Assert.Equal((0, 2), f.Selection);
    }

    [Fact]
    public void Replace_RegexMatchLosingContext_IsSkippedNotInsertedLiterally()
    {
        var f = new Fixture("ab xb ab");
        f.Vm.UseRegex = true;
        f.Vm.Query = "(?<=a)b";
        f.Vm.Replacement = "X";
        f.Vm.FindNextCommand.Execute(null);
        Assert.Equal((1, 1), f.Selection);

        // The selected "b" no longer follows an "a".
        f.Doc.Replace(0, 1, "z");
        f.Vm.ReplaceCommand.Execute(null);

        Assert.Equal("zb xb ab", f.Doc.Text);
        Assert.Equal((7, 1), f.Selection);
    }

    [Fact]
    public void ReplaceAll_SingleUndoStep()
    {
        var f = new Fixture("ab ab ab");
        f.Doc.UndoStack.ClearAll();
        f.Vm.Query = "ab";
        f.Vm.Replacement = "x";

        f.Vm.ReplaceAllCommand.Execute(null);

        Assert.Equal("x x x", f.Doc.Text);
        Assert.Equal("Replaced 3", f.Vm.Status);
        f.Doc.UndoStack.Undo();
        Assert.Equal("ab ab ab", f.Doc.Text);
    }

    [Fact]
    public void ReplaceAll_RegexGroups()
    {
        var f = new Fixture("john smith, jane doe");
        f.Vm.UseRegex = true;
        f.Vm.Query = @"(\w+) (\w+)";
        f.Vm.Replacement = "$2 $1";

        f.Vm.ReplaceAllCommand.Execute(null);

        Assert.Equal("smith john, doe jane", f.Doc.Text);
        Assert.Equal("Replaced 2", f.Vm.Status);
    }

    [Fact]
    public void ReplaceAll_PlainModeKeepsDollarLiteral()
    {
        var f = new Fixture("a a");
        f.Vm.Query = "a";
        f.Vm.Replacement = "$1";
        f.Vm.ReplaceAllCommand.Execute(null);
        Assert.Equal("$1 $1", f.Doc.Text);
    }

    [Fact]
    public void ReplaceAll_RegexContextIsTheOriginalText()
    {
        // Each b follows an "a" in the original text; the later edits must not change that.
        var f = new Fixture("abab");
        f.Vm.UseRegex = true;
        f.Vm.Query = "(?<=a)b";
        f.Vm.Replacement = "c";
        f.Vm.ReplaceAllCommand.Execute(null);
        Assert.Equal("acac", f.Doc.Text);
    }

    [Fact]
    public void Status_NeverExceedsTotal_WhenFoundMatchOverlapsListedOnes()
    {
        var f = new Fixture("aaa");
        f.Vm.Query = "aa";
        f.Select(1, 0);

        f.Vm.FindNextCommand.Execute(null);

        Assert.Equal((1, 2), f.Selection);
        Assert.Equal("1 of 1", f.Vm.Status);
    }

    [Fact]
    public void ReplaceAll_RegexLookahead_UsesOriginalText()
    {
        var f = new Fixture("aXaXa");
        f.Vm.UseRegex = true;
        f.Vm.Query = "a(?=.a)";
        f.Vm.Replacement = "b";
        f.Vm.ReplaceAllCommand.Execute(null);
        Assert.Equal("bXbXa", f.Doc.Text);
    }

    [Theory]
    [InlineData("^")]
    [InlineData("a*")]
    public void ZeroLengthRegex_DoesNotHangAndReportsSensibly(string query)
    {
        var f = new Fixture("baab");
        f.Vm.UseRegex = true;
        f.Vm.Query = query;
        f.Vm.Replacement = "x";

        f.Vm.FindNextCommand.Execute(null);
        f.Vm.FindPreviousCommand.Execute(null);
        f.Vm.ReplaceCommand.Execute(null);
        f.Vm.ReplaceAllCommand.Execute(null);

        Assert.Equal("No results", f.Vm.Status);
        Assert.Equal(query == "^" ? "baab" : "bxb", f.Doc.Text);
    }

    [Fact]
    public void MatchCase_And_WholeWord_ArePassedThrough()
    {
        var f = new Fixture("Cat cat concat");
        f.Vm.Query = "cat";
        f.Vm.FindNextCommand.Execute(null);
        Assert.Equal("1 of 3", f.Vm.Status);

        f.Vm.MatchCase = true;
        f.Vm.FindNextCommand.Execute(null);
        Assert.Equal("1 of 2", f.Vm.Status);

        f.Vm.WholeWord = true;
        f.Vm.FindNextCommand.Execute(null);
        Assert.Equal("1 of 1", f.Vm.Status);
        Assert.Equal((4, 3), f.Selection);
    }

    [Fact]
    public void Close_RaisesCloseRequested()
    {
        var f = new Fixture("");
        var raised = 0;
        f.Vm.CloseRequested += (_, _) => raised++;
        f.Vm.CloseCommand.Execute(null);
        Assert.Equal(1, raised);
    }

    [Fact]
    public void Find_OnLargeDocument_IsFast()
    {
        var f = new Fixture(string.Concat(Enumerable.Repeat("lorem ipsum dolor sit amet\n", 40_000)) + "needle");
        var watch = Stopwatch.StartNew();
        f.Vm.Query = "needle";
        f.Vm.FindNextCommand.Execute(null);
        Assert.Equal("1 of 1", f.Vm.Status);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), watch.Elapsed.ToString());
    }

    // ---- view ----

    private sealed class ViewFixture : IDisposable
    {
        public ViewFixture(string text, ViewMode mode)
        {
            var services = new DocumentServices(new DocumentFileService(), new FakeDialogService(),
                TimeSpan.FromMilliseconds(150), action => Dispatcher.UIThread.Post(action));
            Vm = DocumentViewModel.CreateNew(services);
            Vm.Document.Text = text;
            Vm.ViewMode = mode;
            View = new DocumentView { Settings = new AppSettings(), DataContext = Vm };
            Window = new Window { Width = 800, Height = 600, Content = View };
            Window.Show();
            Dispatcher.UIThread.RunJobs();
        }

        public DocumentViewModel Vm { get; }

        public DocumentView View { get; }

        public Window Window { get; }

        public void Dispose()
        {
            Window.Close();
            Vm.Dispose();
        }
    }

    [AvaloniaFact]
    public void CtrlF_InPreviewMode_SwitchesToSplit()
    {
        using var f = new ViewFixture("hello world", ViewMode.Preview);
        Assert.False(f.View.FindBar.IsVisible);
        f.View.Preview.Focus();

        f.Window.KeyPressQwerty(PhysicalKey.F, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(ViewMode.Split, f.Vm.ViewMode);
        Assert.True(f.View.FindBar.IsVisible);
        Assert.False(f.View.FindBar.ReplaceRow.IsVisible);
    }

    [AvaloniaFact]
    public void CtrlH_ShowsReplaceAndEscCloses()
    {
        using var f = new ViewFixture("hello world", ViewMode.Edit);
        f.View.Editor.TextArea.Focus();

        f.Window.KeyPressQwerty(PhysicalKey.H, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(ViewMode.Edit, f.Vm.ViewMode);
        Assert.True(f.View.FindBar.IsVisible);
        Assert.True(f.View.FindBar.ReplaceRow.IsVisible);

        f.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.False(f.View.FindBar.IsVisible);
    }

    [AvaloniaFact]
    public void EnterAndShiftEnter_FindNextAndPrevious_SelectInEditor()
    {
        using var f = new ViewFixture("ab ab ab", ViewMode.Edit);
        f.View.Editor.TextArea.Focus();
        f.Window.KeyPressQwerty(PhysicalKey.F, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        f.View.FindBar.QueryBox.Text = "ab";
        Dispatcher.UIThread.RunJobs();

        f.Window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Assert.Equal((0, 2), (f.View.Editor.SelectionStart, f.View.Editor.SelectionLength));
        f.Window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Assert.Equal(3, f.View.Editor.SelectionStart);
        f.Window.KeyPress(Key.Enter, RawInputModifiers.Shift, PhysicalKey.Enter, null);
        Assert.Equal(0, f.View.Editor.SelectionStart);
    }

    [AvaloniaFact]
    public void CtrlF_AfterCtrlH_HidesReplaceRow()
    {
        using var f = new ViewFixture("hello", ViewMode.Edit);
        f.View.Editor.TextArea.Focus();
        f.Window.KeyPressQwerty(PhysicalKey.H, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.True(f.View.FindBar.ReplaceRow.IsVisible);

        f.Window.KeyPressQwerty(PhysicalKey.F, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.False(f.View.FindBar.ReplaceRow.IsVisible);
    }

    [AvaloniaFact]
    public void CtrlF_PrefillsSelection_EscapedInRegexMode()
    {
        using var f = new ViewFixture("a.b c", ViewMode.Edit);
        var bar = (FindReplaceViewModel)f.View.FindBar.DataContext!;
        f.View.Editor.TextArea.Focus();
        f.View.Editor.Select(0, 3);
        f.Window.KeyPressQwerty(PhysicalKey.F, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("a.b", bar.Query);

        bar.UseRegex = true;
        f.View.Editor.TextArea.Focus();
        f.View.Editor.Select(0, 3);
        f.Window.KeyPressQwerty(PhysicalKey.F, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(@"a\.b", bar.Query);
    }

    [AvaloniaFact]
    public void SwitchingToPreview_ClosesFindBar()
    {
        using var f = new ViewFixture("hello", ViewMode.Edit);
        f.View.Editor.TextArea.Focus();
        f.Window.KeyPressQwerty(PhysicalKey.F, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();
        Assert.True(f.View.FindBar.IsVisible);

        f.Vm.ViewMode = ViewMode.Split;
        Dispatcher.UIThread.RunJobs();
        Assert.True(f.View.FindBar.IsVisible);

        f.Vm.ViewMode = ViewMode.Preview;
        Dispatcher.UIThread.RunJobs();
        Assert.False(f.View.FindBar.IsVisible);
    }
}
