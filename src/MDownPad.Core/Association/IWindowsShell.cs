namespace MDownPad.Core.Association;

/// <summary>The Windows shell calls the association logic needs.</summary>
public interface IWindowsShell
{
    /// <summary>The default value of <c>HKCR\&lt;extension&gt;</c> (HKCU over HKLM), or null.</summary>
    string? GetMergedClassDefault(string extension);

    /// <summary>The executable of the effective "open" verb for the extension (<c>AssocQueryString</c>), or null.</summary>
    string? GetDefaultExecutable(string extension);

    /// <summary>Tells the shell that associations changed (<c>SHChangeNotify(SHCNE_ASSOCCHANGED)</c>).</summary>
    void NotifyAssociationsChanged();

    /// <summary>The Windows build number.</summary>
    int OsBuild { get; }

    /// <summary>Opens a URI with the shell, such as an <c>ms-settings:</c> link.</summary>
    void OpenUri(string uri);

    /// <summary>Shows the system "Open with" chooser for the extension (<c>SHOpenWithDialog</c>).</summary>
    void ShowOpenWithDialog(nint owner, string extension);
}
