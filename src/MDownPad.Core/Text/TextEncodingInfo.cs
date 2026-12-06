namespace MDownPad.Core.Text;

public enum TextEncodingKind
{
    Utf8,
    Utf16LE,
    Utf16BE,
    Windows1252,
    Latin1,
}

public sealed record TextEncodingInfo(TextEncodingKind Kind, bool HasBom)
{
    public static TextEncodingInfo Utf8NoBom { get; } = new(TextEncodingKind.Utf8, false);

    public string DisplayName => Kind switch
    {
        TextEncodingKind.Utf8 => HasBom ? "UTF-8 BOM" : "UTF-8",
        TextEncodingKind.Utf16LE => "UTF-16 LE",
        TextEncodingKind.Utf16BE => "UTF-16 BE",
        TextEncodingKind.Windows1252 => "Windows-1252",
        TextEncodingKind.Latin1 => "ISO-8859-1",
        _ => throw new ArgumentOutOfRangeException(nameof(Kind)),
    };
}

public sealed record DecodedText(string Text, TextEncodingInfo Encoding);
