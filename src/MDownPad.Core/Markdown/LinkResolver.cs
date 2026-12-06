using System.Text.RegularExpressions;

namespace MDownPad.Core.Markdown;

/// <summary>What a clicked preview link should do.</summary>
public abstract record LinkTarget
{
    /// <summary>An http, https or mailto link to hand to the system.</summary>
    public sealed record External(Uri Uri) : LinkTarget;

    /// <summary>A local Markdown file, optionally with a heading anchor.</summary>
    public sealed record MarkdownFile(string Path, string? Anchor) : LinkTarget
    {
        // Declared explicitly: the nested LinkTarget.Anchor type would otherwise shadow the positional property.
        public new string? Anchor { get; init; } = Anchor;
    }

    /// <summary>An in-document anchor (without the leading '#').</summary>
    public sealed record Anchor(string Id) : LinkTarget;

    /// <summary>A local non-Markdown file.</summary>
    public sealed record LocalFile(string Path) : LinkTarget;

    /// <summary>Anything that must not be acted upon (unknown scheme, unresolvable, empty).</summary>
    public sealed record Unsupported(string Raw) : LinkTarget;
}

public static partial class LinkResolver
{
    private static readonly string[] MarkdownExtensions = [".md", ".markdown", ".mdown"];

    [GeneratedRegex(@"^([A-Za-z][A-Za-z0-9+.\-]*):")]
    private static partial Regex SchemeRegex();

    [GeneratedRegex(@"^[A-Za-z]:[\\/]")]
    private static partial Regex DriveRegex();

    private const int MaxPathLength = 4096;

    /// <summary>
    /// Decides what a clicked link does. Only http, https and mailto become External; unknown schemes,
    /// UNC/network paths, control characters and unresolvable paths yield Unsupported.
    /// </summary>
    public static LinkTarget Resolve(string url, string? documentPath)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return new LinkTarget.Unsupported(url ?? string.Empty);
        }

        var trimmed = url.Trim();
        if (HasControlCharacter(trimmed))
        {
            return new LinkTarget.Unsupported(url);
        }

        if (trimmed.StartsWith('#'))
        {
            var id = Unescape(trimmed[1..]);
            return id.Length == 0 ? new LinkTarget.Unsupported(url) : new LinkTarget.Anchor(id);
        }

        if (trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            return new LinkTarget.Unsupported(url);
        }

        var scheme = GetScheme(trimmed);
        if (scheme is not null)
        {
            var isExternal = scheme is "http" or "https" or "mailto";
            return isExternal && Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
                ? new LinkTarget.External(uri)
                : new LinkTarget.Unsupported(url);
        }

        var fragmentIndex = trimmed.IndexOf('#');
        var anchor = fragmentIndex >= 0 ? Unescape(trimmed[(fragmentIndex + 1)..]) : null;
        var pathPart = fragmentIndex >= 0 ? trimmed[..fragmentIndex] : trimmed;
        var queryIndex = pathPart.IndexOf('?');
        if (queryIndex >= 0)
        {
            pathPart = pathPart[..queryIndex];
        }

        var path = ToFullPath(Unescape(pathPart), documentPath);
        if (path is null)
        {
            return new LinkTarget.Unsupported(url);
        }

        var extension = Path.GetExtension(path);
        return MarkdownExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase)
            ? new LinkTarget.MarkdownFile(path, string.IsNullOrEmpty(anchor) ? null : anchor)
            : new LinkTarget.LocalFile(path);
    }

    /// <summary>Returns the absolute path of a local image, or null for remote, data or unresolvable URLs.</summary>
    public static string? ResolveLocalImage(string url, string? documentPath)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        var trimmed = url.Trim();
        if (HasControlCharacter(trimmed) || trimmed.StartsWith("//", StringComparison.Ordinal) || GetScheme(trimmed) is not null)
        {
            return null;
        }

        var end = trimmed.IndexOfAny(['?', '#']);
        var pathPart = end >= 0 ? trimmed[..end] : trimmed;
        return ToFullPath(Unescape(pathPart), documentPath);
    }

    /// <summary>True for http and https URLs (the only ones the preview may fetch images from).</summary>
    public static bool IsRemote(string url)
    {
        var scheme = string.IsNullOrWhiteSpace(url) ? null : GetScheme(url.Trim());
        return scheme is "http" or "https";
    }

    /// <summary>The lower-cased URI scheme, or null if absent or if the text is a Windows drive path.</summary>
    private static string? GetScheme(string text)
    {
        if (DriveRegex().IsMatch(text))
        {
            return null;
        }

        var match = SchemeRegex().Match(text);
        return match.Success ? match.Groups[1].Value.ToLowerInvariant() : null;
    }

    private static bool HasControlCharacter(string text) => text.Any(c => c < ' ');

    private static bool IsSeparator(char c) => c is '/' or '\\';

    /// <summary>Absolute path, or null when empty, network (UNC), invalid or unresolvable.</summary>
    private static string? ToFullPath(string path, string? documentPath)
    {
        if (path.Length == 0 || HasControlCharacter(path) || path.Length > MaxPathLength
            || (path.Length >= 2 && IsSeparator(path[0]) && IsSeparator(path[1])))
        {
            return null;
        }

        // A drive path is absolute even where the host OS does not know drive letters.
        if (DriveRegex().IsMatch(path))
        {
            return path;
        }

        try
        {
            string full;
            if (Path.IsPathRooted(path))
            {
                full = Path.GetFullPath(path);
            }
            else
            {
                var directory = documentPath is null ? null : Path.GetDirectoryName(documentPath);
                if (string.IsNullOrEmpty(directory))
                {
                    return null;
                }

                full = Path.GetFullPath(Path.Combine(directory, path));
            }

            return full.Length > MaxPathLength || full.StartsWith(@"\\", StringComparison.Ordinal) ? null : full;
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private static string Unescape(string value)
    {
        try
        {
            return Uri.UnescapeDataString(value);
        }
        catch (UriFormatException)
        {
            return value;
        }
    }
}
