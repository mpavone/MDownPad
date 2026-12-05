using MDpad.Core.Association;

namespace MDpad.Core.Tests.Association;

public sealed class FileAssociationTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData("/home/u/.dotnet/dotnet", false)]
    [InlineData("C:\\x\\dotnet.exe", false)]
    [InlineData("/x/testhost", false)]
    [InlineData("/x/mdpad-0.1.0-linux-x64", true)]
    [InlineData("C:\\Apps\\My Tools\\mdpad.exe", true)]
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
    public void ForCurrentProcess_is_linux_only_with_a_usable_process_path()
    {
        // Only IsAvailable is read: nothing touches the real desktop.
        var association = FileAssociation.ForCurrentProcess(() => []);

        var expected = OperatingSystem.IsLinux() && FileAssociation.IsUsableExecutablePath(Environment.ProcessPath);
        Assert.Equal(expected, association.IsAvailable);
        Assert.Equal(expected, association is LinuxFileAssociation);
    }
}
