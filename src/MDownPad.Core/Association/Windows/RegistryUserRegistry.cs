using System.Runtime.Versioning;
using Microsoft.Win32;

namespace MDownPad.Core.Association.Windows;

/// <summary><see cref="IUserRegistry"/> over the real <c>HKEY_CURRENT_USER</c>; values are written as <c>REG_SZ</c>.</summary>
[SupportedOSPlatform("windows")]
internal sealed class RegistryUserRegistry : IUserRegistry
{
    private static RegistryKey Root => Registry.CurrentUser;

    /// <inheritdoc />
    public string? GetString(string keyPath, string name)
    {
        using var key = Root.OpenSubKey(keyPath);
        return key?.GetValue(name) as string;
    }

    /// <inheritdoc />
    public IReadOnlyList<string> GetValueNames(string keyPath)
    {
        using var key = Root.OpenSubKey(keyPath);
        return key?.GetValueNames() ?? [];
    }

    /// <inheritdoc />
    public IReadOnlyList<string> GetSubKeyNames(string keyPath)
    {
        using var key = Root.OpenSubKey(keyPath);
        return key?.GetSubKeyNames() ?? [];
    }

    /// <inheritdoc />
    public void SetString(string keyPath, string name, string value)
    {
        using var key = Root.CreateSubKey(keyPath, writable: true);
        key.SetValue(name, value, RegistryValueKind.String);
    }

    /// <inheritdoc />
    public void DeleteValue(string keyPath, string name)
    {
        using var key = Root.OpenSubKey(keyPath, writable: true);
        key?.DeleteValue(name, throwOnMissingValue: false);
    }

    /// <inheritdoc />
    public void DeleteTree(string keyPath) => Root.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);

    /// <inheritdoc />
    public void DeleteKeyIfEmpty(string keyPath)
    {
        using (var key = Root.OpenSubKey(keyPath))
        {
            // ValueCount includes the default value when it is set.
            if (key is null || key.ValueCount > 0 || key.SubKeyCount > 0)
            {
                return;
            }
        }

        // If the key gained subkeys meanwhile, DeleteSubKey throws InvalidOperationException; callers catch it.
        Root.DeleteSubKey(keyPath, throwOnMissingSubKey: false);
    }
}
