using MDownPad.Core.Markdown;

namespace MDownPad.Core.Tests.Markdown;

public class SourceMapTests
{
    private static SourceMap CreateMap() =>
        new([new BlockInfo("a", 0, 0), new BlockInfo("b", 2, 5), new BlockInfo("c", 8, 8)]);

    [Fact]
    public void FromLine_InsideBlock_ReturnsBlockAndFraction()
    {
        Assert.Equal((1, 0.375), CreateMap().FromLine(3.5));
    }

    [Fact]
    public void FromLine_Gap_MapsToNextBlockStart()
    {
        Assert.Equal((1, 0.0), CreateMap().FromLine(1));
    }

    [Fact]
    public void FromLine_FirstLine_ReturnsFirstBlockStart()
    {
        Assert.Equal((0, 0.0), CreateMap().FromLine(0));
    }

    [Fact]
    public void FromLine_PastEnd_ReturnsLastBlockAtFractionOne()
    {
        Assert.Equal((2, 1.0), CreateMap().FromLine(20));
    }

    [Fact]
    public void FromLine_NegativeLine_ReturnsFirstBlockStart()
    {
        Assert.Equal((0, 0.0), CreateMap().FromLine(-3));
    }

    [Fact]
    public void ToLine_ComputesFractionalLine()
    {
        Assert.Equal(4.0, CreateMap().ToLine(1, 0.5));
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(2.0)]
    [InlineData(3.5)]
    [InlineData(5.9)]
    [InlineData(8.0)]
    public void ToLine_RoundTripsWithFromLine(double line)
    {
        var map = CreateMap();
        var (index, fraction) = map.FromLine(line);
        Assert.Equal(line, map.ToLine(index, fraction), 9);
    }

    [Fact]
    public void ToLine_ClampsBlockIndexAndFraction()
    {
        var map = CreateMap();
        Assert.Equal(0.5, map.ToLine(-5, 0.5));
        Assert.Equal(8.0, map.ToLine(99, -1));
        Assert.Equal(6.0, map.ToLine(1, 7));
    }

    [Fact]
    public void EmptyMap_FromLine_ReturnsNoBlock()
    {
        Assert.Equal((-1, 0.0), new SourceMap([]).FromLine(4));
    }

    [Fact]
    public void EmptyMap_ToLine_ReturnsZero()
    {
        Assert.Equal(0.0, new SourceMap([]).ToLine(0, 0.5));
    }
}
