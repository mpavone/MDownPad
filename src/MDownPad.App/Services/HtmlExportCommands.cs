using System.Security.Cryptography;
using System.Text;
using MDownPad.App.ViewModels;
using MDownPad.Core.Export;
using MDownPad.Core.Markdown;
using MDownPad.Core.Settings;

namespace MDownPad.App.Services;

/// <summary>"Export as HTML" and "Open Preview in Browser" for one tab. The HTML is built on the UI thread (the
/// syntax tokenizer is thread-affine); only the file write is asynchronous.</summary>
public sealed class HtmlExportCommands(
    IDialogService dialogs,
    PlatformLauncher launcher,
    AppSettings settings,
    string cacheDir)
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>The folder under the cache directory that holds the browser-preview files.</summary>
    public static string PreviewDirectory(string cacheDir) => Path.Combine(cacheDir, "browser-preview");

    public async Task ExportAsync(DocumentViewModel tab)
    {
        try
        {
            var baseName = tab.FilePath is null ? null : Path.GetFileNameWithoutExtension(tab.FilePath);
            var suggested = string.IsNullOrEmpty(baseName) ? "Untitled.html" : baseName + ".html";
            if (await dialogs.PickExportPathAsync(suggested) is not { } path)
            {
                return;
            }

            var html = Build(tab, baseHref: null);
            await File.WriteAllBytesAsync(path, Utf8NoBom.GetBytes(html));
        }
        // Called from async event handlers: nothing may escape and crash the app.
        catch (Exception ex)
        {
            dialogs.ShowError($"Could not export the document: {ex.Message}");
        }
    }

    public async Task OpenInBrowserAsync(DocumentViewModel tab)
    {
        try
        {
            var html = Build(tab, BaseHref(tab.FilePath));
            var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(tab.FilePath ?? tab.Id.ToString("N"))));
            var directory = PreviewDirectory(cacheDir);
            Directory.CreateDirectory(directory);
            var file = Path.Combine(directory, key[..16].ToLowerInvariant() + ".html");
            await File.WriteAllBytesAsync(file, Utf8NoBom.GetBytes(html));
            if (!launcher.OpenFile(file))
            {
                dialogs.ShowError(
                    $"Could not open the preview in a browser. The file was written to {file}; you can open it by hand.");
            }
        }
        // Called from async event handlers: nothing may escape and crash the app.
        catch (Exception ex)
        {
            dialogs.ShowError($"Could not open the preview in the browser: {ex.Message}");
        }
    }

    /// <summary>Deletes preview files older than a day. Safe to run off the UI thread.</summary>
    public static void CleanPreviewCache(string cacheDir, DateTime nowUtc)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(PreviewDirectory(cacheDir), "*.html"))
            {
                try
                {
                    if (nowUtc - File.GetLastWriteTimeUtc(file) > TimeSpan.FromDays(1))
                    {
                        File.Delete(file);
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private string Build(DocumentViewModel tab, string? baseHref)
    {
        var text = tab.Document.Text;
        var parsed = tab.Parsed is { } p && string.Equals(p.Source, text, StringComparison.Ordinal)
            ? p
            : ParsedDocument.Parse(text);
        return HtmlExporter.Export(parsed, new HtmlExportOptions(
            tab.FilePath, tab.AllowsRemoteImages(settings), Preview.AvaloniaEditTokenizer.Instance, baseHref));
    }

    /// <summary>The document's folder as a file: URI with a trailing slash; null for an unsaved tab.</summary>
    private static string? BaseHref(string? filePath)
    {
        if (Path.GetDirectoryName(filePath) is not { Length: > 0 } directory)
        {
            return null;
        }

        return new Uri(Path.TrimEndingDirectorySeparator(directory) + Path.DirectorySeparatorChar).AbsoluteUri;
    }
}
