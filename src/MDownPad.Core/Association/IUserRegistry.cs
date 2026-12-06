namespace MDownPad.Core.Association;

/// <summary>
/// The current user's registry hive (<c>HKEY_CURRENT_USER</c>) only. Key paths are relative to it, such as
/// <c>Software\Classes\.md</c>; the value name <c>""</c> is the key's default value.
/// </summary>
public interface IUserRegistry
{
    /// <summary>A string value, or null when the key or value is missing.</summary>
    string? GetString(string keyPath, string name);

    /// <summary>The value names of a key; empty when the key is missing.</summary>
    IReadOnlyList<string> GetValueNames(string keyPath);

    /// <summary>The direct subkey names of a key; empty when the key is missing.</summary>
    IReadOnlyList<string> GetSubKeyNames(string keyPath);

    /// <summary>Writes a string value, creating the key and its parents as needed.</summary>
    void SetString(string keyPath, string name, string value);

    /// <summary>Deletes a value; a no-op when the key or value is missing.</summary>
    void DeleteValue(string keyPath, string name);

    /// <summary>Deletes a key with all its subkeys; a no-op when the key is missing.</summary>
    void DeleteTree(string keyPath);

    /// <summary>Deletes a key only when it has no values (the default value included) and no subkeys.</summary>
    void DeleteKeyIfEmpty(string keyPath);
}
