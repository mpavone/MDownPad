using System.Text;
using MDownPad.Core.Text;

namespace MDownPad.Core.Tests.Text;

public class TextCodecTests
{
    [Fact]
    public void Decode_Utf8Bom()
    {
        var result = TextCodec.Decode(new byte[] { 0xEF, 0xBB, 0xBF, 0x61 });
        Assert.Equal("a", result.Text);
        Assert.Equal(new TextEncodingInfo(TextEncodingKind.Utf8, true), result.Encoding);
    }

    [Fact]
    public void Decode_Utf16LeBom()
    {
        var result = TextCodec.Decode(new byte[] { 0xFF, 0xFE, 0x61, 0x00 });
        Assert.Equal("a", result.Text);
        Assert.Equal(new TextEncodingInfo(TextEncodingKind.Utf16LE, true), result.Encoding);
    }

    [Fact]
    public void Decode_Utf16BeBom()
    {
        var result = TextCodec.Decode(new byte[] { 0xFE, 0xFF, 0x00, 0x61 });
        Assert.Equal("a", result.Text);
        Assert.Equal(new TextEncodingInfo(TextEncodingKind.Utf16BE, true), result.Encoding);
    }

    [Fact]
    public void Decode_ValidUtf8NoBom()
    {
        var result = TextCodec.Decode(Encoding.UTF8.GetBytes("café"));
        Assert.Equal("café", result.Text);
        Assert.Equal(TextEncodingInfo.Utf8NoBom, result.Encoding);
    }

    [Fact]
    public void Decode_InvalidUtf8_FallsBackTo1252()
    {
        var result = TextCodec.Decode(new byte[] { 0x63, 0x61, 0x66, 0xE9 });
        Assert.Equal("café", result.Text);
        Assert.Equal(new TextEncodingInfo(TextEncodingKind.Windows1252, false), result.Encoding);
    }

    [Fact]
    public void Decode_Empty_IsUtf8NoBom()
    {
        var result = TextCodec.Decode(ReadOnlySpan<byte>.Empty);
        Assert.Equal("", result.Text);
        Assert.Equal(TextEncodingInfo.Utf8NoBom, result.Encoding);
    }

    [Fact]
    public void Decode_Forced_Latin1()
    {
        var result = TextCodec.Decode(new byte[] { 0xE9 }, TextEncodingKind.Latin1);
        Assert.Equal("é", result.Text);
        Assert.Equal(new TextEncodingInfo(TextEncodingKind.Latin1, false), result.Encoding);
    }

    [Theory]
    [MemberData(nameof(RoundTripCases))]
    public void RoundTrip_IsByteExact(byte[] original)
    {
        var decoded = TextCodec.Decode(original);
        Assert.True(TextCodec.TryEncode(decoded.Text, decoded.Encoding, out var bytes));
        Assert.Equal(original, bytes);
    }

    public static TheoryData<byte[]> RoundTripCases() => new()
    {
        new byte[] { 0xEF, 0xBB, 0xBF, 0x68, 0xC3, 0xA9 },
        Encoding.UTF8.GetBytes("a\r\nb\nc\r\n"),
        new byte[] { 0xFF, 0xFE, 0x61, 0x00, 0x0D, 0x00, 0x0A, 0x00 },
        new byte[] { 0xFE, 0xFF, 0x00, 0x61, 0x00, 0x0D, 0x00, 0x0A },
        new byte[] { 0x80, 0xE9, 0x9C },
    };

    [Fact]
    public void Decode_Utf8BomWithInvalidContent_FallsBackToLatin1ByteExact()
    {
        var original = new byte[] { 0xEF, 0xBB, 0xBF, 0x61, 0xE9 };
        var result = TextCodec.Decode(original);
        Assert.Equal(new TextEncodingInfo(TextEncodingKind.Latin1, false), result.Encoding);
        Assert.True(TextCodec.TryEncode(result.Text, result.Encoding, out var bytes));
        Assert.Equal(original, bytes);
    }

    [Fact]
    public void Decode_Utf16LeBomOddLength_FallsBackToLatin1()
    {
        var original = new byte[] { 0xFF, 0xFE, 0x61, 0x00, 0x62 };
        var result = TextCodec.Decode(original);
        Assert.Equal(new TextEncodingInfo(TextEncodingKind.Latin1, false), result.Encoding);
        Assert.True(TextCodec.TryEncode(result.Text, result.Encoding, out var bytes));
        Assert.Equal(original, bytes);
    }

    [Fact]
    public void Decode_BomOnly_IsEmptyUtf8Bom()
    {
        var result = TextCodec.Decode(new byte[] { 0xEF, 0xBB, 0xBF });
        Assert.Equal("", result.Text);
        Assert.Equal(new TextEncodingInfo(TextEncodingKind.Utf8, true), result.Encoding);
    }

    [Fact]
    public void Decode_Forced_StripsMatchingBom()
    {
        var result = TextCodec.Decode(new byte[] { 0xFF, 0xFE, 0x61, 0x00 }, TextEncodingKind.Utf16LE);
        Assert.Equal("a", result.Text);
        Assert.Equal(new TextEncodingInfo(TextEncodingKind.Utf16LE, true), result.Encoding);
    }

    [Theory]
    [InlineData(TextEncodingKind.Utf8, new byte[] { 0xEF, 0xBB, 0xBF, 0x61 })]
    [InlineData(TextEncodingKind.Utf16LE, new byte[] { 0xFF, 0xFE, 0x61, 0x00 })]
    [InlineData(TextEncodingKind.Utf16BE, new byte[] { 0xFE, 0xFF, 0x00, 0x61 })]
    public void TryEncode_HasBom_EmitsPreamble(TextEncodingKind kind, byte[] expected)
    {
        Assert.True(TextCodec.TryEncode("a", new TextEncodingInfo(kind, true), out var bytes));
        Assert.Equal(expected, bytes);
    }

    [Fact]
    public void Decode_Undefined1252Byte_RoundTripsByteExact()
    {
        var original = new byte[] { 0x63, 0x81, 0xE9 };
        var result = TextCodec.Decode(original);
        Assert.True(TextCodec.TryEncode(result.Text, result.Encoding, out var bytes));
        Assert.Equal(original, bytes);
    }

    [Fact]
    public void TryEncode_Unrepresentable_ReturnsFalse()
    {
        Assert.False(TextCodec.TryEncode("€ 漢", new TextEncodingInfo(TextEncodingKind.Windows1252, false), out _));
        Assert.False(TextCodec.TryEncode("漢", new TextEncodingInfo(TextEncodingKind.Latin1, false), out _));
    }
}
