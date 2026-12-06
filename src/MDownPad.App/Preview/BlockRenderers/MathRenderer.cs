using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using CSharpMath.Atom;
using CSharpMath.Avalonia;
using Markdig.Extensions.Mathematics;

namespace MDownPad.App.Preview.BlockRenderers;

/// <summary>
/// LaTeX math drawn by CSharpMath. Never throws: a formula that fails to parse, or any unexpected failure while
/// building the view, becomes an <c>md-math-error</c> text showing the source, with the error as its tooltip.
/// </summary>
internal static class MathRenderer
{
    /// <summary>Display math: centred, inside a horizontal <see cref="ScrollViewer"/> with class <c>md-math-block</c>.</summary>
    public static Control CreateBlock(MathBlock block) => CreateBlock(block.Lines.ToString(), CreateView);

    /// <summary>Inline math: a control with class <c>md-math-inline</c>, to embed in a paragraph.</summary>
    public static Control CreateInline(string latex) => CreateInline(latex, CreateView);

    internal static Control CreateBlock(string latex, Func<string, MathView> createView)
    {
        if (!TryCreate(latex, LineStyle.Display, createView, out var view, out var error))
        {
            return error;
        }

        view.HorizontalAlignment = HorizontalAlignment.Center;
        var scroller = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = view,
        };
        scroller.Classes.Add("md-math-block");
        return scroller;
    }

    internal static Control CreateInline(string latex, Func<string, MathView> createView)
    {
        if (!TryCreate(latex, LineStyle.Text, createView, out var view, out var error))
        {
            return error;
        }

        view.Classes.Add("md-math-inline");
        return view;
    }

    private static MathView CreateView(string latex) => new ThemedMathView { LaTeX = latex };

    private static bool TryCreate(
        string latex,
        LineStyle lineStyle,
        Func<string, MathView> createView,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out MathView? view,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(false)] out Control? error)
    {
        string? message;
        try
        {
            view = createView(latex);
            view.LineStyle = lineStyle;
            message = view.ErrorMessage;
        }
        // Deliberately catches everything: the preview must never fail because of math.
        catch (Exception e)
        {
            view = null;
            message = e.Message;
        }

        if (view is not null && string.IsNullOrEmpty(message))
        {
            error = null;
            return true;
        }

        view = null;
        error = CreateError(latex, string.IsNullOrEmpty(message) ? "Could not render this formula" : message);
        return false;
    }

    private static TextBlock CreateError(string latex, string message)
    {
        var text = new TextBlock
        {
            Text = latex,
            FontFamily = MarkdownRenderer.MonospaceFont,
            TextWrapping = TextWrapping.Wrap,
        };
        text.Classes.Add("md-math-error");
        ToolTip.SetTip(text, message);
        return text;
    }

    /// <summary>
    /// A <see cref="MathView"/> that draws in the inherited text colour and font size, so it follows the theme
    /// and the preview zoom, and whose layout and drawing never throw (a failure there shows nothing).
    /// </summary>
    private sealed class ThemedMathView : MathView
    {
        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            SyncForeground();
            SyncFontSize();
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == TextElement.ForegroundProperty)
            {
                SyncForeground();
            }
            else if (change.Property == TextElement.FontSizeProperty)
            {
                SyncFontSize();
            }
        }

        private void SyncForeground()
        {
            // A non-solid brush has no single colour: the last one is kept.
            if (GetValue(TextElement.ForegroundProperty) is ISolidColorBrush brush)
            {
                TextColor = brush.Color;
            }
        }

        private void SyncFontSize() => FontSize = (float)GetValue(TextElement.FontSizeProperty);

        protected override Size MeasureOverride(Size availableSize)
        {
            try
            {
                return base.MeasureOverride(availableSize);
            }
            // Deliberately catches everything: the preview must never fail because of math.
            catch (Exception)
            {
                return default;
            }
        }

        public override void Render(DrawingContext context)
        {
            try
            {
                base.Render(context);
            }
            // Deliberately catches everything: the preview must never fail because of math.
            catch (Exception)
            {
            }
        }
    }
}
