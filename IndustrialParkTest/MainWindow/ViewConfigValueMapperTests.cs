using IndustrialPark;
using SharpDX;
using Xunit;
using IndustrialPark.MainWindow.Other;
using IndustrialPark.Rendering;

namespace IndustrialParkTest.MainWindow;

public class ViewConfigValueMapperTests
{
    [Theory]
    [InlineData(float.NaN, 10000)]
    [InlineData(float.PositiveInfinity, 10000)]
    [InlineData(float.NegativeInfinity, 10000)]
    public void MapDrawDistance_NonFiniteValues_ReturnDefaultFarPlane(float input, decimal expected)
    {
        Assert.Equal(expected, ViewConfigValueMapper.MapDrawDistance(input));
    }

    [Theory]
    [InlineData(-500f, 1)]
    [InlineData(0f, 1)]
    [InlineData(0.5f, 1)]
    [InlineData(1f, 1)]
    [InlineData(400f, 400)]
    [InlineData(1000000f, 1000000)]
    [InlineData(5000000f, 1000000)]
    [InlineData(float.MaxValue, 1000000)]
    [InlineData(float.MinValue, 1)]
    public void MapDrawDistance_ClampsToNumericDrawDBounds(float input, decimal expected)
    {
        Assert.Equal(expected, ViewConfigValueMapper.MapDrawDistance(input));
    }

    [Theory]
    [InlineData(float.NaN, SharpCamera.DEFAULT_FAR_PLANE)]
    [InlineData(float.PositiveInfinity, SharpCamera.DEFAULT_FAR_PLANE)]
    [InlineData(float.NegativeInfinity, SharpCamera.DEFAULT_FAR_PLANE)]
    [InlineData(-100f, SharpCamera.MIN_FAR_PLANE)]
    [InlineData(0f, SharpCamera.MIN_FAR_PLANE)]
    [InlineData(250f, 250f)]
    [InlineData(2000000f, SharpCamera.MAX_FAR_PLANE)]
    public void ClampFarPlane_ReturnsFiniteBoundedDrawDistance(float input, float expected)
    {
        Assert.Equal(expected, SharpCamera.ClampFarPlane(input));
    }

    [Fact]
    public void MapFieldOfViewDegrees_HandlesNonFiniteAndOutOfBoundsValues()
    {
        Assert.Equal((decimal)SharpCamera.DEFAULT_FOV, ViewConfigValueMapper.MapFieldOfViewDegrees(float.NaN));
        Assert.Equal((decimal)SharpCamera.DEFAULT_FOV, ViewConfigValueMapper.MapFieldOfViewDegrees(float.PositiveInfinity));
        Assert.Equal((decimal)SharpCamera.DEFAULT_FOV, ViewConfigValueMapper.MapFieldOfViewDegrees(float.NegativeInfinity));

        Assert.Equal(ViewConfigValueMapper.MinFieldOfViewDegrees, ViewConfigValueMapper.MapFieldOfViewDegrees(-1f));
        Assert.Equal(ViewConfigValueMapper.MinFieldOfViewDegrees, ViewConfigValueMapper.MapFieldOfViewDegrees(0f));
        Assert.Equal(ViewConfigValueMapper.MaxFieldOfViewDegrees, ViewConfigValueMapper.MapFieldOfViewDegrees(MathUtil.Pi));
        Assert.Equal(ViewConfigValueMapper.MaxFieldOfViewDegrees, ViewConfigValueMapper.MapFieldOfViewDegrees(100f));

        decimal validFov = ViewConfigValueMapper.MapFieldOfViewDegrees(MathUtil.DegreesToRadians(60f));
        Assert.InRange(validFov, 59.999m, 60.001m);
    }

    [Fact]
    public void MapGridSize_HandlesNonFiniteAndOutOfBoundsValues()
    {
        Assert.Equal(1m, ViewConfigValueMapper.MapGridSize(float.NaN));
        Assert.Equal(1m, ViewConfigValueMapper.MapGridSize(float.PositiveInfinity));
        Assert.Equal(1m, ViewConfigValueMapper.MapGridSize(float.NegativeInfinity));

        Assert.Equal(ViewConfigValueMapper.MinGridSize, ViewConfigValueMapper.MapGridSize(-10f));
        Assert.Equal(ViewConfigValueMapper.MinGridSize, ViewConfigValueMapper.MapGridSize(0f));
        Assert.Equal(decimal.MaxValue, ViewConfigValueMapper.MapGridSize(float.MaxValue));
        Assert.Equal(2.5m, ViewConfigValueMapper.MapGridSize(2.5f));
    }

    [Fact]
    public void ToClampedDecimal_GuardsLargeFiniteFloatsAgainstDecimalOverflow()
    {
        Assert.Equal(decimal.MaxValue, ViewConfigValueMapper.ToClampedDecimal(float.MaxValue, decimal.MinValue, decimal.MaxValue));
        Assert.Equal(decimal.MinValue, ViewConfigValueMapper.ToClampedDecimal(float.MinValue, decimal.MinValue, decimal.MaxValue));
        Assert.Equal(0m, ViewConfigValueMapper.ToClampedDecimal(float.NaN, decimal.MinValue, decimal.MaxValue, 0f));
        Assert.Equal(0m, ViewConfigValueMapper.ToClampedDecimal(float.PositiveInfinity, decimal.MinValue, decimal.MaxValue, 0f));
        Assert.Equal(0m, ViewConfigValueMapper.ToClampedDecimal(float.NegativeInfinity, decimal.MinValue, decimal.MaxValue, 0f));
    }
}
