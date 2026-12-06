using Avalonia.Controls;

namespace MDownPad.App.Views.Dialogs;

/// <summary>Asks whether MDownPad should stop being the app that opens .md files (result true); closing it any other
/// way is Cancel.</summary>
public partial class StopAssociationDialog : Window
{
    public StopAssociationDialog()
    {
        InitializeComponent();
        StopButton.Click += (_, _) => Close(true);
        CancelButton.Click += (_, _) => Close(false);
    }
}
