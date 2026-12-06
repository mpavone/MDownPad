namespace MDownPad.Core.RemoteImages;

public sealed record RemoteImageLimits(
    long MaxBytes,
    TimeSpan Timeout,
    int MaxRedirects,
    int MaxConcurrent,
    TimeSpan MaxAge,
    long CacheCapBytes)
{
    public static RemoteImageLimits Default { get; } = new(
        MaxBytes: 20L * 1024 * 1024,
        Timeout: TimeSpan.FromSeconds(15),
        MaxRedirects: 5,
        MaxConcurrent: 4,
        MaxAge: TimeSpan.FromDays(7),
        CacheCapBytes: 200L * 1024 * 1024);
}
