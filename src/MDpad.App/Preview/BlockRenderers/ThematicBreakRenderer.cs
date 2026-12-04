using Avalonia.Controls;

namespace MDpad.App.Preview.BlockRenderers;

internal static class ThematicBreakRenderer
{
    public static Control Render()
    {
        var rule = new Border();
        rule.Classes.Add("md-hr");
        return rule;
    }
}
