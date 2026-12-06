using Avalonia.Controls;
using MDownPad.App.Services;

namespace MDownPad.App.Views.Dialogs;

/// <summary>Save / Don't Save / Cancel for one document with unsaved changes. Closing it any other way is Cancel.</summary>
public partial class SaveChangesDialog : Window
{
    public SaveChangesDialog()
        : this(string.Empty)
    {
    }

    public SaveChangesDialog(string documentName)
    {
        Message = $"Do you want to save the changes to {documentName}?";
        DataContext = this;
        InitializeComponent();
        SaveButton.Click += (_, _) => Close(SaveChoice.Save);
        DontSaveButton.Click += (_, _) => Close(SaveChoice.DontSave);
        CancelButton.Click += (_, _) => Close(SaveChoice.Cancel);
    }

    public string Message { get; }
}
