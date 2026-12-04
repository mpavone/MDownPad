using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using MDpad.App.Views;

namespace MDpad.App.Tests;

public class ShellTests
{
    [AvaloniaFact]
    public void MainWindow_Shows_WithTitleMDpad()
    {
        var window = new MainWindow();
        window.Show();

        Assert.Equal("MDpad", window.Title);
        window.Close();
    }

    [AvaloniaFact]
    public void MainWindow_HasFileEditViewHelpMenus()
    {
        var window = new MainWindow();
        window.Show();

        var menu = Assert.IsType<Menu>(window.FindControl<Menu>("MainMenu"));
        var headers = menu.Items.OfType<MenuItem>().Select(i => i.Header).ToArray();
        Assert.Equal(new object[] { "_File", "_Edit", "_View", "_Help" }, headers);
        window.Close();
    }
}
