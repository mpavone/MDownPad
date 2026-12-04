namespace MDpad.App.Tests;

public class AssemblySmokeTests
{
    [Fact]
    public void AppAssembly_IsNamedMdpad() =>
        Assert.Equal("mdpad", typeof(App).Assembly.GetName().Name);
}
