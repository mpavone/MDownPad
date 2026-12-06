namespace MDownPad.Core.Tests;

public sealed class AppEditionTests
{
    [Fact]
    public void Current_IsStandard_InTheNormalBuild()
    {
        Assert.Equal(Edition.Standard, AppEdition.Current);
        Assert.False(AppEdition.IsStore);
    }

    [Fact]
    public void Label_IsNullForStandard() => Assert.Null(AppEdition.Label);
}
