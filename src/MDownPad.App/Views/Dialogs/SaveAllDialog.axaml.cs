using Avalonia.Controls;
using MDownPad.App.Services;

namespace MDownPad.App.Views.Dialogs;

/// <summary>Save All / Discard All / Cancel for several documents with unsaved changes, listed by name. Closing it
/// any other way is Cancel.</summary>
public partial class SaveAllDialog : Window
{
    public SaveAllDialog()
        : this([])
    {
    }

    public SaveAllDialog(IReadOnlyList<string> documentNames)
    {
        DocumentNames = documentNames;
        DataContext = this;
        InitializeComponent();
        SaveAllButton.Click += (_, _) => Close(MultiSaveChoice.SaveAll);
        DiscardAllButton.Click += (_, _) => Close(MultiSaveChoice.DiscardAll);
        CancelButton.Click += (_, _) => Close(MultiSaveChoice.Cancel);
    }

    public IReadOnlyList<string> DocumentNames { get; }
}
