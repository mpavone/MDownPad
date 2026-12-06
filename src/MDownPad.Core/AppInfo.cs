using System.Reflection;

namespace MDownPad.Core;

public static class AppInfo
{
    public const string Name = "MDownPad";

    public static string Version { get; } = ResolveVersion();

    private static string ResolveVersion()
    {
        var info = typeof(AppInfo).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrEmpty(info))
        {
            return "0.2.0";
        }

        // Strip SourceLink build metadata (e.g. "0.2.0+abcdef").
        var plus = info.IndexOf('+');
        return plus >= 0 ? info[..plus] : info;
    }
}
