using MDownPad.Core.Association;

namespace MDownPad.Core.Tests.Association.Fakes;

/// <summary>
/// In-memory HKCU with case-insensitive key paths and value names, like the real registry. It can be armed to
/// throw on the Nth mutating call (set or delete), counted from when it is armed; it throws only that once.
/// </summary>
internal sealed class FakeUserRegistry : IUserRegistry
{
    private readonly Dictionary<string, Dictionary<string, string>> _keys = new(StringComparer.OrdinalIgnoreCase);
    private int _writes;
    private int? _throwOnWrite;

    /// <summary>Mutating calls (set or delete) made since construction; arming does not reset it.</summary>
    public int TotalWrites { get; private set; }

    /// <summary>When true, every read throws.</summary>
    public bool ThrowOnRead { get; set; }

    /// <summary>Arms the fake: the <paramref name="n"/>th mutating call from now throws.</summary>
    public void ThrowOnNthWrite(int n)
    {
        _writes = 0;
        _throwOnWrite = n;
    }

    public string? GetString(string keyPath, string name)
    {
        Read();
        return _keys.TryGetValue(Norm(keyPath), out var values) && values.TryGetValue(name, out var v) ? v : null;
    }

    public IReadOnlyList<string> GetValueNames(string keyPath)
    {
        Read();
        return _keys.TryGetValue(Norm(keyPath), out var values) ? values.Keys.ToList() : [];
    }

    public IReadOnlyList<string> GetSubKeyNames(string keyPath)
    {
        Read();
        var prefix = Norm(keyPath) + "\\";
        return _keys.Keys
            .Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && !k[prefix.Length..].Contains('\\'))
            .Select(k => k[prefix.Length..])
            .ToList();
    }

    public void SetString(string keyPath, string name, string value)
    {
        Write();
        var path = Norm(keyPath);
        var parts = path.Split('\\');
        for (var i = 1; i <= parts.Length; i++)
        {
            var ancestor = string.Join('\\', parts[..i]);
            if (!_keys.ContainsKey(ancestor))
            {
                _keys[ancestor] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }
        }

        _keys[path][name] = value;
    }

    public void DeleteValue(string keyPath, string name)
    {
        Write();
        if (_keys.TryGetValue(Norm(keyPath), out var values))
        {
            values.Remove(name);
        }
    }

    public void DeleteTree(string keyPath)
    {
        Write();
        var path = Norm(keyPath);
        foreach (var key in _keys.Keys.Where(k => k.Equals(path, StringComparison.OrdinalIgnoreCase)
                                                  || k.StartsWith(path + "\\", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            _keys.Remove(key);
        }
    }

    public void DeleteKeyIfEmpty(string keyPath)
    {
        Write();
        var path = Norm(keyPath);
        if (_keys.TryGetValue(path, out var values) && values.Count == 0
            && !_keys.Keys.Any(k => k.StartsWith(path + "\\", StringComparison.OrdinalIgnoreCase)))
        {
            _keys.Remove(path);
        }
    }

    /// <summary>
    /// Sorted dump: one <c>key | name = value</c> line per value (<c>@</c> = default value) and one <c>key</c>
    /// line per key without values or subkeys, so empty keys left behind are visible.
    /// </summary>
    public IReadOnlyList<string> Snapshot()
    {
        var lines = new List<string>();
        foreach (var (key, values) in _keys)
        {
            lines.AddRange(values.Select(v => $"{key} | {(v.Key.Length == 0 ? "@" : v.Key)} = {v.Value}"));
            if (values.Count == 0 && !_keys.Keys.Any(k => k.StartsWith(key + "\\", StringComparison.OrdinalIgnoreCase)))
            {
                lines.Add(key);
            }
        }

        lines.Sort(StringComparer.OrdinalIgnoreCase);
        return lines;
    }

    private static string Norm(string keyPath) => keyPath.Trim('\\');

    private void Read()
    {
        if (ThrowOnRead)
        {
            throw new UnauthorizedAccessException("fake read failure");
        }
    }

    private void Write()
    {
        TotalWrites++;
        _writes++;
        if (_writes == _throwOnWrite)
        {
            throw new UnauthorizedAccessException($"fake write failure #{_writes}");
        }
    }
}
