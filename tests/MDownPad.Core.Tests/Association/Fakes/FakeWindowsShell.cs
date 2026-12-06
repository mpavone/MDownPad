using MDownPad.Core.Association;

namespace MDownPad.Core.Tests.Association.Fakes;

/// <summary>
/// Scripted shell. The merged class default reads the HKCU value from <see cref="UserRegistry"/> first, then
/// <see cref="MachineDefaults"/> (HKLM), as HKCR does. Every call is recorded.
/// </summary>
internal sealed class FakeWindowsShell(FakeUserRegistry? userRegistry = null) : IWindowsShell
{
    public FakeUserRegistry? UserRegistry { get; } = userRegistry;

    public Dictionary<string, string> MachineDefaults { get; } = new(StringComparer.OrdinalIgnoreCase);

    public string? DefaultExecutable { get; set; }

    public int OsBuild { get; set; } = 22631;

    public int NotifyCount { get; private set; }

    public List<string> OpenedUris { get; } = [];

    public List<(nint Owner, string Extension)> OpenWithCalls { get; } = [];

    /// <summary>Called with the extension at the start of every <see cref="GetMergedClassDefault"/>.</summary>
    public Action<string>? OnGetMergedClassDefault { get; set; }

    public string? GetMergedClassDefault(string extension)
    {
        OnGetMergedClassDefault?.Invoke(extension);
        var user = UserRegistry?.GetString(@"Software\Classes\" + extension, "");
        return !string.IsNullOrEmpty(user) ? user : MachineDefaults.GetValueOrDefault(extension);
    }

    public string? GetDefaultExecutable(string extension) => extension == ".md" ? DefaultExecutable : null;

    public void NotifyAssociationsChanged() => NotifyCount++;

    public void OpenUri(string uri) => OpenedUris.Add(uri);

    public void ShowOpenWithDialog(nint owner, string extension) => OpenWithCalls.Add((owner, extension));
}
