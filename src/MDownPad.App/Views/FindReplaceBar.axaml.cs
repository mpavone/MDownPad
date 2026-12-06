using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using MDownPad.App.ViewModels;

namespace MDownPad.App.Views;

/// <summary>The find / replace bar. Enter / Shift+Enter find the next / previous match.</summary>
public partial class FindReplaceBar : UserControl
{
    public FindReplaceBar()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Bubble);
    }

    /// <summary>Focuses the query field and selects its text, so typing replaces the previous query.</summary>
    internal void FocusQuery()
    {
        // Posted: a bar that was hidden a moment ago has not been laid out yet and would not take the focus.
        Dispatcher.UIThread.Post(() =>
        {
            QueryBox.Focus();
            QueryBox.SelectAll();
        });
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not FindReplaceViewModel vm)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Enter when e.Source is not Button:
                (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? vm.FindPreviousCommand : vm.FindNextCommand).Execute(null);
                e.Handled = true;
                break;
        }
    }
}
