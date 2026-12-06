using Avalonia.Controls;

namespace MDownPad.App.Views.Dialogs;

/// <summary>Asks whether a document its encoding cannot store may be saved as UTF-8 instead (result true); closing it
/// any other way is Cancel.</summary>
public partial class SaveAsUtf8Dialog : Window
{
    public SaveAsUtf8Dialog()
        : this(string.Empty, string.Empty)
    {
    }

    public SaveAsUtf8Dialog(string documentName, string encodingName)
    {
        Message = $"{documentName} contains characters that {encodingName} cannot store. Save it as UTF-8?";
        DataContext = this;
        InitializeComponent();
        SaveButton.Click += (_, _) => Close(true);
        CancelButton.Click += (_, _) => Close(false);
    }

    public string Message { get; }
}
