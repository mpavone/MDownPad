using MDpad.Core;

namespace MDpad.Core.Tests;

public class AppInfoTests
{
    [Fact]
    public void Name_IsMDpad() => Assert.Equal("MDpad", AppInfo.Name);

    [Fact]
    public void Version_IsSemVer() => Assert.Matches(@"^\d+\.\d+\.\d+", AppInfo.Version);
}
