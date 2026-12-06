using System.Text;

namespace MDownPad.Core.Text;

public static class TextCodec
{
    private static readonly byte[] Utf8Bom = [0xEF, 0xBB, 0xBF];
    private static readonly byte[] Utf16LeBom = [0xFF, 0xFE];
    private static readonly byte[] Utf16BeBom = [0xFE, 0xFF];

    private static readonly Encoding[] Strict;
    private static readonly Encoding[] Lenient;

    static TextCodec()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Strict = Build(strict: true);
        Lenient = Build(strict: false);
    }

    private static Encoding[] Build(bool strict)
    {
        var enc = strict ? EncoderFallback.ExceptionFallback : EncoderFallback.ReplacementFallback;
        var dec = strict ? DecoderFallback.ExceptionFallback : DecoderFallback.ReplacementFallback;
        var result = new Encoding[Enum.GetValues<TextEncodingKind>().Length];
        result[(int)TextEncodingKind.Utf8] = new UTF8Encoding(false, strict);
        result[(int)TextEncodingKind.Utf16LE] = new UnicodeEncoding(false, false, strict);
        result[(int)TextEncodingKind.Utf16BE] = new UnicodeEncoding(true, false, strict);
        result[(int)TextEncodingKind.Windows1252] = Encoding.GetEncoding(1252, enc, dec);
        result[(int)TextEncodingKind.Latin1] = Encoding.GetEncoding("iso-8859-1", enc, dec);
        return result;
    }

    /// <summary>
    /// Detects the encoding and decodes without ever replacing characters: invalid content falls back
    /// to an encoding that reproduces the original bytes exactly (Windows-1252, else Latin1).
    /// </summary>
    public static DecodedText Decode(ReadOnlySpan<byte> bytes)
    {
        if (TryBom(bytes, out var kind, out var bomLength))
        {
            try
            {
                return new DecodedText(
                    Strict[(int)kind].GetString(bytes[bomLength..]),
                    new TextEncodingInfo(kind, true));
            }
            catch (DecoderFallbackException)
            {
                return DecodeLatin1(bytes);
            }
        }

        try
        {
            return new DecodedText(Strict[(int)TextEncodingKind.Utf8].GetString(bytes), TextEncodingInfo.Utf8NoBom);
        }
        catch (DecoderFallbackException)
        {
            var text = Strict[(int)TextEncodingKind.Windows1252].GetString(bytes);
            var reencoded = Strict[(int)TextEncodingKind.Windows1252].GetBytes(text);
            return bytes.SequenceEqual(reencoded)
                ? new DecodedText(text, new TextEncodingInfo(TextEncodingKind.Windows1252, false))
                : DecodeLatin1(bytes);
        }
    }

    /// <summary>
    /// Decodes with the encoding the user explicitly chose. Invalid bytes are tolerated (replaced with
    /// U+FFFD), and a BOM matching the chosen encoding is stripped and reported via HasBom.
    /// </summary>
    public static DecodedText Decode(ReadOnlySpan<byte> bytes, TextEncodingKind forced)
    {
        var content = bytes;
        var hasBom = false;
        var bom = Preamble(forced);
        if (bom.Length > 0 && bytes.StartsWith(bom))
        {
            hasBom = true;
            content = bytes[bom.Length..];
        }

        return new DecodedText(Lenient[(int)forced].GetString(content), new TextEncodingInfo(forced, hasBom));
    }

    public static bool TryEncode(string text, TextEncodingInfo encoding, out byte[] bytes)
    {
        try
        {
            var body = Strict[(int)encoding.Kind].GetBytes(text);
            bytes = encoding.HasBom ? [.. Preamble(encoding.Kind), .. body] : body;
            return true;
        }
        catch (EncoderFallbackException)
        {
            bytes = [];
            return false;
        }
    }

    private static DecodedText DecodeLatin1(ReadOnlySpan<byte> bytes) =>
        new(Strict[(int)TextEncodingKind.Latin1].GetString(bytes), new TextEncodingInfo(TextEncodingKind.Latin1, false));

    private static byte[] Preamble(TextEncodingKind kind) => kind switch
    {
        TextEncodingKind.Utf8 => Utf8Bom,
        TextEncodingKind.Utf16LE => Utf16LeBom,
        TextEncodingKind.Utf16BE => Utf16BeBom,
        _ => [],
    };

    private static bool TryBom(ReadOnlySpan<byte> bytes, out TextEncodingKind kind, out int length)
    {
        foreach (var candidate in new[] { TextEncodingKind.Utf8, TextEncodingKind.Utf16LE, TextEncodingKind.Utf16BE })
        {
            var bom = Preamble(candidate);
            if (bytes.StartsWith(bom))
            {
                kind = candidate;
                length = bom.Length;
                return true;
            }
        }

        kind = default;
        length = 0;
        return false;
    }
}
