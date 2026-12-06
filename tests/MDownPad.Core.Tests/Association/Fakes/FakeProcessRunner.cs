using MDownPad.Core.Association;

namespace MDownPad.Core.Tests.Association.Fakes;

/// <summary>Records helper runs and returns scripted results; can emulate <c>xdg-mime</c> on mimeapps.list.</summary>
internal sealed class FakeProcessRunner : IProcessRunner
{
    public sealed record Call(
        string FileName,
        IReadOnlyList<string> Arguments,
        IReadOnlyDictionary<string, string>? Environment,
        TimeSpan Timeout);

    public List<Call> Calls { get; } = [];

    /// <summary>When true, <c>xdg-mime default/query default</c> edit or read <c>$XDG_CONFIG_HOME/mimeapps.list</c>.</summary>
    public bool EmulateXdgMime { get; set; }

    /// <summary>Exit code returned by every <c>xdg-mime</c> run when not 0 (e.g. -1 for a timeout).</summary>
    public int XdgMimeExitCode { get; set; }

    /// <summary>When true, <c>xdg-mime default</c> exits 0 without changing anything.</summary>
    public bool XdgMimeDefaultWritesNothing { get; set; }

    /// <summary>When set, <c>xdg-mime query default</c> prints this instead of reading mimeapps.list.</summary>
    public string? XdgMimeQueryOverride { get; set; }

    /// <summary>Runs before each call is answered, e.g. to simulate another program editing a list meanwhile.</summary>
    public Action<Call>? BeforeRun { get; set; }

    public ProcessResult Run(
        string fileName,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string>? environment,
        TimeSpan timeout)
    {
        var call = new Call(fileName, arguments.ToArray(), environment, timeout);
        Calls.Add(call);
        BeforeRun?.Invoke(call);
        if (!fileName.EndsWith("/xdg-mime", StringComparison.Ordinal))
        {
            return new ProcessResult(0, string.Empty);
        }

        if (XdgMimeExitCode != 0)
        {
            return new ProcessResult(XdgMimeExitCode, string.Empty);
        }

        if (!EmulateXdgMime || environment is null || !environment.TryGetValue("XDG_CONFIG_HOME", out var configHome))
        {
            return new ProcessResult(0, string.Empty);
        }

        var listPath = Path.Combine(configHome, "mimeapps.list");
        var list = MimeAppsList.Parse(File.Exists(listPath) ? File.ReadAllText(listPath) : string.Empty);
        if (arguments.Count >= 3 && arguments[0] == "default")
        {
            if (XdgMimeDefaultWritesNothing)
            {
                return new ProcessResult(0, string.Empty);
            }

            var desktopId = arguments[1];
            foreach (var mimeType in arguments.Skip(2))
            {
                list.Set(MimeAppsList.DefaultSection, mimeType, desktopId);
            }

            Directory.CreateDirectory(configHome);
            File.WriteAllText(listPath, list.ToString());
            return new ProcessResult(0, string.Empty);
        }

        if (arguments.Count == 3 && arguments[0] == "query" && arguments[1] == "default")
        {
            if (XdgMimeQueryOverride is not null)
            {
                return new ProcessResult(0, XdgMimeQueryOverride + "\n");
            }

            var mime = arguments[2];
            var value = list.Get(MimeAppsList.DefaultSection, mime);
            var first = value?.Split(';', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
            return new ProcessResult(0, first + "\n");
        }

        return new ProcessResult(0, string.Empty);
    }
}
