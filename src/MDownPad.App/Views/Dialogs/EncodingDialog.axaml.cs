using Avalonia.Controls;
using MDownPad.Core.Text;

namespace MDownPad.App.Views.Dialogs;

/// <summary>Picks the encoding for File → Reopen with Encoding…; the result is the chosen <see cref="TextEncodingKind"/>,
/// or nothing when cancelled.</summary>
public partial class EncodingDialog : Window
{
    public EncodingDialog()
        : this(TextEncodingKind.Utf8)
    {
    }

    public EncodingDialog(TextEncodingKind current)
    {
        Choices =
        [
            new(TextEncodingKind.Utf8, "UTF-8"),
            new(TextEncodingKind.Utf16LE, "UTF-16 LE"),
            new(TextEncodingKind.Utf16BE, "UTF-16 BE"),
            new(TextEncodingKind.Windows1252, "Windows-1252"),
            new(TextEncodingKind.Latin1, "ISO-8859-1"),
        ];
        Selected = Choices.FirstOrDefault(c => c.Kind == current) ?? Choices[0];
        DataContext = this;
        InitializeComponent();
        ReopenButton.Click += (_, _) => Close(Selected?.Kind);
        CancelButton.Click += (_, _) => Close(null);
        ChoiceList.DoubleTapped += (_, _) => Close(Selected?.Kind);
    }

    public IReadOnlyList<EncodingChoice> Choices { get; }

    public EncodingChoice? Selected { get; set; }
}
