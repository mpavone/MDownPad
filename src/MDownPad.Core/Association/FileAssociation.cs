using MDownPad.Core.Association.Windows;

namespace MDownPad.Core.Association;

/// <summary>Entry points for file association.</summary>
public static class FileAssociation
{
    private static readonly string[] HostNames = ["dotnet", "testhost"];

    /// <summary>
    /// Whether <paramref name="processPath"/> is a launchable MDownPad executable rather than a host such as
    /// <c>dotnet</c> or <c>testhost</c>; paths with control characters are refused.
    /// </summary>
    public static bool IsUsableExecutablePath(string? processPath)
    {
        if (string.IsNullOrWhiteSpace(processPath) || processPath.Any(char.IsControl))
        {
            return false;
        }

        // Both separators are handled by hand so Windows paths classify the same on every OS.
        var name = processPath[(processPath.LastIndexOfAny(['/', '\\']) + 1)..];
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^4];
        }

        return name.Length > 0 && !HostNames.Contains(name, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Picks the association implementation for this OS. <paramref name="iconPng"/> supplies the app icon lazily.</summary>
    public static IFileAssociation ForCurrentProcess(Func<byte[]> iconPng)
    {
        // The Store edition declares its file types in the package manifest; registry writes from a package would
        // not reach the rest of Windows.
        if (AppEdition.IsStore)
        {
            return new UnavailableFileAssociation();
        }

        var processPath = Environment.ProcessPath;
        if (OperatingSystem.IsLinux() && IsUsableExecutablePath(processPath))
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (home.StartsWith('/'))
            {
                return new LinuxFileAssociation(
                    processPath!,
                    LinuxDesktopPaths.FromEnvironment(Environment.GetEnvironmentVariable, home),
                    new ProcessRunner(),
                    File.Exists,
                    iconPng);
            }
        }

        if (OperatingSystem.IsWindows() && IsUsableExecutablePath(processPath))
        {
            return new WindowsFileAssociation(processPath!, new RegistryUserRegistry(), new WindowsShell(), File.Exists);
        }

        return new UnavailableFileAssociation();
    }
}
