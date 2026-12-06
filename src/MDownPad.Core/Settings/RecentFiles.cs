using MDownPad.Core.Files;

namespace MDownPad.Core.Settings;

public static class RecentFiles
{
    public const int Max = 10;

    /// <summary>Puts the path first, dropping any identical entry, and trims the list to <see cref="Max"/>.</summary>
    public static void Add(List<string> list, string path)
    {
        Remove(list, path);
        list.Insert(0, path);
        if (list.Count > Max)
        {
            list.RemoveRange(Max, list.Count - Max);
        }
    }

    public static void Remove(List<string> list, string path) =>
        list.RemoveAll(existing => PathIdentity.AreSame(existing, path));
}
