namespace MDownPad.App.Tests;

public class AssemblySmokeTests
{
    [Fact]
    public void AppAssembly_IsNamedMdownpad() =>
        Assert.Equal("mdownpad", typeof(App).Assembly.GetName().Name);
}
