using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using MDownPad.App.Views;
using MDownPad.Core.Settings;

namespace MDownPad.App.Tests;

public class ShellTests
{
    [AvaloniaFact]
    public void MainWindow_Shows_WithTitleMDownPad()
    {
        var window = new MainWindow();
        try
        {
            window.Show();

            Assert.Equal("MDownPad", window.Title);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void MainWindow_HasFileEditViewHelpMenus()
    {
        var window = new MainWindow();
        try
        {
            window.Show();

            var menu = Assert.IsType<Menu>(window.FindControl<Menu>("MainMenu"));
            var headers = menu.Items.OfType<MenuItem>().Select(i => i.Header).ToArray();
            Assert.Equal(new object[] { "_File", "_Edit", "_View", "_Help" }, headers);
        }
        finally
        {
            window.Close();
        }
    }

    [Theory]
    [InlineData(ThemePreference.System, "Default")]
    [InlineData(ThemePreference.Light, "Light")]
    [InlineData(ThemePreference.Dark, "Dark")]
    public void Theme_MapsToThemeVariant(ThemePreference pref, string expected) =>
        Assert.Equal(expected, App.ToThemeVariant(pref).Key.ToString());
}
