using Avalonia;
using Avalonia.Controls;

namespace MDownPad.App.Preview;

/// <summary>Attached properties the preview puts on rendered block controls.</summary>
public static class PreviewProperties
{
    /// <summary>The heading id (Markdig GitHub auto-identifier) that <c>#anchor</c> links navigate to.</summary>
    public static readonly AttachedProperty<string?> AnchorIdProperty =
        AvaloniaProperty.RegisterAttached<Control, string?>("AnchorId", typeof(PreviewProperties));

    public static string? GetAnchorId(Control control) => control.GetValue(AnchorIdProperty);

    public static void SetAnchorId(Control control, string? value) => control.SetValue(AnchorIdProperty, value);
}
