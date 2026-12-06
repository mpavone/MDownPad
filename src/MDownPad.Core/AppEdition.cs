namespace MDownPad.Core;

/// <summary>Which edition of MDownPad this is.</summary>
public enum Edition
{
    /// <summary>The normal edition: published executables, console mode and the file-association menu item.</summary>
    Standard,

    /// <summary>The Microsoft Store edition (built with <c>-p:StoreBuild=true</c>): no console mode, no association
    /// menu item, its own settings folder and single-instance channel.</summary>
    Store,
}

/// <summary>The edition this build is. This is the only place that tests the <c>STORE</c> compile constant: every
/// difference between the editions is plain logic that takes an <see cref="Edition"/>.</summary>
public static class AppEdition
{
#if STORE
    public static Edition Current => Edition.Store;
#else
    public static Edition Current => Edition.Standard;
#endif

    public static bool IsStore => Current == Edition.Store;

    /// <summary>Shown under the version in the About box; null for the normal edition.</summary>
    public static string? Label => IsStore ? "Microsoft Store edition" : null;
}
