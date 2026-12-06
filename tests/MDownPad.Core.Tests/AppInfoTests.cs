using MDownPad.Core;

namespace MDownPad.Core.Tests;

public class AppInfoTests
{
    [Fact]
    public void Name_IsMDownPad() => Assert.Equal("MDownPad", AppInfo.Name);

    [Fact]
    public void Version_IsSemVer() => Assert.Matches(@"^\d+\.\d+\.\d+", AppInfo.Version);
}
