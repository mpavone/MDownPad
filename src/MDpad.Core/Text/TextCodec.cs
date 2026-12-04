using System.Text;

namespace MDpad.Core.Text;

public static class TextCodec
{
    static TextCodec() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static DecodedText Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith("﻿"u8))
        {
            return new DecodedText(
                GetEncoding(TextEncodingKind.Utf8).GetString(bytes[3..]),
                new TextEncodingInfo(TextEncodingKind.Utf8, true));
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return new DecodedText(
                GetEncoding(TextEncodingKind.Utf16LE).GetString(bytes[2..]),
                new TextEncodingInfo(TextEncodingKind.Utf16LE, true));
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return new DecodedText(
                GetEncoding(TextEncodingKind.Utf16BE).GetString(bytes[2..]),
                new TextEncodingInfo(TextEncodingKind.Utf16BE, true));
        }

        try
        {
            var strict = new UTF8Encoding(false, throwOnInvalidBytes: true);
            return new DecodedText(strict.GetString(bytes), TextEncodingInfo.Utf8NoBom);
        }
        catch (DecoderFallbackException)
        {
            return Decode(bytes, TextEncodingKind.Windows1252);
        }
    }

    public static DecodedText Decode(ReadOnlySpan<byte> bytes, TextEncodingKind forced)
    {
        var hasBom = false;
        var content = bytes;
        var preamble = GetEncoding(forced).Preamble;
        if (forced is TextEncodingKind.Utf8 or TextEncodingKind.Utf16LE or TextEncodingKind.Utf16BE
            && bytes.StartsWith(preamble))
        {
            hasBom = true;
            content = bytes[preamble.Length..];
        }

        return new DecodedText(GetEncoding(forced).GetString(content), new TextEncodingInfo(forced, hasBom));
    }

    public static bool TryEncode(string text, TextEncodingInfo encoding, out byte[] bytes)
    {
        var strict = GetEncoding(encoding.Kind, throwOnInvalid: true);
        try
        {
            var body = strict.GetBytes(text);
            if (!encoding.HasBom)
            {
                bytes = body;
                return true;
            }

            var preamble = strict.GetPreamble();
            bytes = new byte[preamble.Length + body.Length];
            preamble.CopyTo(bytes, 0);
            body.CopyTo(bytes, preamble.Length);
            return true;
        }
        catch (EncoderFallbackException)
        {
            bytes = [];
            return false;
        }
    }

    private static Encoding GetEncoding(TextEncodingKind kind, bool throwOnInvalid = false) => kind switch
    {
        TextEncodingKind.Utf8 => new UTF8Encoding(true, throwOnInvalid),
        TextEncodingKind.Utf16LE => new UnicodeEncoding(false, true, throwOnInvalid),
        TextEncodingKind.Utf16BE => new UnicodeEncoding(true, true, throwOnInvalid),
        TextEncodingKind.Windows1252 => Encoding.GetEncoding(
            1252,
            throwOnInvalid ? EncoderFallback.ExceptionFallback : EncoderFallback.ReplacementFallback,
            DecoderFallback.ReplacementFallback),
        TextEncodingKind.Latin1 => throwOnInvalid
            ? Encoding.GetEncoding(
                "iso-8859-1", EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback)
            : Encoding.Latin1,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };
}
