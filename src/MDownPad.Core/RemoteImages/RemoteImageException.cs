namespace MDownPad.Core.RemoteImages;

/// <summary>A remote image could not be fetched. The message is short, user-facing text.</summary>
public sealed class RemoteImageException(string reason) : Exception(reason);
