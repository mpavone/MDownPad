using MDownPad.Core.Association;

namespace MDownPad.Core.Tests.Association;

public sealed class FileAssociationTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData("/home/u/.dotnet/dotnet", false)]
    [InlineData("C:\\x\\dotnet.exe", false)]
    [InlineData("/x/testhost", false)]
    [InlineData("/x/mdownpad-0.1.0-linux-x64", true)]
    [InlineData("C:\\Apps\\My Tools\\mdownpad.exe", true)]
    [InlineData("/x/md\npad", false)]
    public void IsUsableExecutablePath_classifies(string? path, bool expected) =>
        Assert.Equal(expected, FileAssociation.IsUsableExecutablePath(path));

    [Fact]
    public void Unavailable_reports_off_and_fails_to_enable()
    {
        var association = new UnavailableFileAssociation();

        Assert.False(association.IsAvailable);
        Assert.Equal(AssociationState.Off, association.GetStatus().State);
        Assert.Equal(AssociationOutcome.Failed, association.Enable().Outcome);
        Assert.Equal(AssociationOutcome.Failed, association.Disable().Outcome);
        Assert.False(association.Repair());
    }

    [Fact]
    public void ForCurrentProcess_is_linux_or_windows_with_a_usable_process_path()
    {
        // Only IsAvailable is read: construction touches neither the real desktop nor the registry.
        var association = FileAssociation.ForCurrentProcess(() => []);

        var usable = FileAssociation.IsUsableExecutablePath(Environment.ProcessPath);
        var expected = (OperatingSystem.IsLinux() || OperatingSystem.IsWindows()) && usable;
        Assert.Equal(expected, association.IsAvailable);
        Assert.Equal(OperatingSystem.IsLinux() && usable, association is LinuxFileAssociation);
        Assert.Equal(OperatingSystem.IsWindows() && usable, association is WindowsFileAssociation);
    }
}
