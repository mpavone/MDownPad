using Avalonia.Headless.XUnit;

namespace MDpad.App.Tests;

public sealed class AppIconTests
{
    // The association installs this icon; the resource URI must use the real assembly name ("mdpad").
    [AvaloniaFact]
    public void LoadIconPng_ReturnsThe256PxPng()
    {
        var png = AppServices.LoadIconPng();

        Assert.True(png.Length > 24);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, png[..4]);
        // PNG IHDR: width and height, big-endian, at bytes 16-23.
        Assert.Equal(256, (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19]);
        Assert.Equal(256, (png[20] << 24) | (png[21] << 16) | (png[22] << 8) | png[23]);
    }
}
