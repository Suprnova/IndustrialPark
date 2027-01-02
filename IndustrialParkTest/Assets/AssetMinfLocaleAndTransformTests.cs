using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System.Globalization;
using Xunit;
using IndustrialPark.Rendering;

namespace IndustrialParkTest.Assets;

public class AssetMinfLocaleAndTransformTests
{
    private static (ModelInfoAsset Minf, EvilHopMinfModelResourceAdapter Adapter) CreateMinfAdapter(string name)
    {
        var minf = new ModelInfoAsset
        {
            Id = new AssetId(BKDRHash.Calculate(name)),
            Name = name
        };
        var host = AssetHost.FromEvilHop(minf, GameVersion.BFBB, Platform.GameCube);
        return (minf, new EvilHopMinfModelResourceAdapter(host, minf));
    }

    [Fact]
    public void DefaultAdapter_InitializesTransformMatrixToIdentity()
    {
        var (minf, adapter) = CreateMinfAdapter("DEFAULT_MINF");

        Assert.Equal(Matrix.Identity, adapter.TransformMatrix);
        Assert.NotNull(minf.Parameters);
        Assert.Empty(minf.Parameters);
    }

    [Fact]
    public void ScaleModel_ParsingAndApplyScaleRoundTrip_UsesInvariantCultureUnderCommaDecimalLocale()
    {
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");

            var (minf, adapter) = CreateMinfAdapter("LOCALE_MINF");
            minf.Parameters.Add(new ModelInfoParameter
            {
                HashId = (uint)EMinfParamType.ScaleModel,
                Value = "{ 1.5, 2.25, 0.5 }"
            });

            Assert.Equal(Matrix.Scaling(1.5f, 2.25f, 0.5f), adapter.TransformMatrix);

            adapter.ApplyScale(new Vector3(0.5f, 2.0f, 3.0f));

            var scaleParam = Assert.Single(minf.Parameters, p => p != null && (uint)p.HashId == (uint)EMinfParamType.ScaleModel);
            Assert.Equal("{ .75, 4.5, 1.5 }", scaleParam.Value);
            Assert.Equal(Matrix.Scaling(0.75f, 4.5f, 1.5f), adapter.TransformMatrix);

            // Creating a new ScaleModel parameter under de-DE also writes dot-decimal invariant syntax
            var (freshMinf, freshAdapter) = CreateMinfAdapter("FRESH_LOCALE_MINF");
            freshAdapter.ApplyScale(new Vector3(1.25f, 2.5f, 0.5f));

            var freshParam = Assert.Single(freshMinf.Parameters, p => p != null && (uint)p.HashId == (uint)EMinfParamType.ScaleModel);
            Assert.Equal("{ 1.25, 2.5, .5 }", freshParam.Value);
            Assert.Equal(Matrix.Scaling(1.25f, 2.5f, 0.5f), freshAdapter.TransformMatrix);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not a vector")]
    [InlineData("{ 1.0, 2.0 }")]
    [InlineData("{ abc, 2.0, 3.0 }")]
    [InlineData("{ NaN, 1.0, 1.0 }")]
    [InlineData("{ 1.0, Infinity, 1.0 }")]
    [InlineData("{ 1.0, 1.0, -Infinity }")]
    [InlineData("{ 1e40, 1.0, 1.0 }")]
    [InlineData("{ 1.0, -1e40, 1.0 }")]
    public void MalformedOrNonFiniteScaleModel_FallsBackToOneAndRecoversOnApplyScale(string invalidScaleValue)
    {
        var (minf, adapter) = CreateMinfAdapter("BAD_SCALE_MINF");
        minf.Parameters.Add(new ModelInfoParameter
        {
            HashId = (uint)EMinfParamType.ScaleModel,
            Value = invalidScaleValue
        });

        Assert.Equal(Matrix.Identity, adapter.TransformMatrix);

        adapter.ApplyScale(new Vector3(2f, 3f, 4f));
        Assert.Equal(Matrix.Scaling(2f, 3f, 4f), adapter.TransformMatrix);
    }

    [Fact]
    public void ApplyScale_NonFiniteOrOverflowScaleFactor_FallsBackToIdentityTransform()
    {
        var (_, nanAdapter) = CreateMinfAdapter("NAN_SCALE_MINF");
        nanAdapter.ApplyScale(new Vector3(float.NaN, 2f, 3f));
        Assert.Equal(Matrix.Identity, nanAdapter.TransformMatrix);

        var (_, infAdapter) = CreateMinfAdapter("INF_SCALE_MINF");
        infAdapter.ApplyScale(new Vector3(1f, float.PositiveInfinity, 3f));
        Assert.Equal(Matrix.Identity, infAdapter.TransformMatrix);

        var (overflowMinf, overflowAdapter) = CreateMinfAdapter("OVERFLOW_SCALE_MINF");
        overflowMinf.Parameters.Add(new ModelInfoParameter
        {
            HashId = (uint)EMinfParamType.ScaleModel,
            Value = "{ 1e25, 1.0, 1.0 }"
        });
        overflowAdapter.ApplyScale(new Vector3(1e25f, 1f, 1f));
        Assert.Equal(Matrix.Identity, overflowAdapter.TransformMatrix);

        // Subsequent finite ApplyScale recovers cleanly from non-finite parameter value
        overflowAdapter.ApplyScale(new Vector3(2f, 3f, 4f));
        Assert.Equal(Matrix.Scaling(2f, 3f, 4f), overflowAdapter.TransformMatrix);
    }

    [Fact]
    public void NullEntries_HandledSafely()
    {
        // Null parameter entry before valid ScaleModel entry
        var (minfWithNullEntry, adapterWithNullEntry) = CreateMinfAdapter("NULL_ENTRY_MINF");
        minfWithNullEntry.Parameters.Add(null);
        minfWithNullEntry.Parameters.Add(new ModelInfoParameter
        {
            HashId = (uint)EMinfParamType.ScaleModel,
            Value = "{ 2.0, 3.0, 4.0 }"
        });
        Assert.Equal(Matrix.Scaling(2f, 3f, 4f), adapterWithNullEntry.TransformMatrix);

        adapterWithNullEntry.ApplyScale(new Vector3(0.5f, 2f, 0.25f));
        Assert.Equal(Matrix.Scaling(1f, 6f, 1f), adapterWithNullEntry.TransformMatrix);

        // Only null entry with no ScaleModel -> appends new ScaleModel parameter
        var (minfOnlyNullEntry, adapterOnlyNullEntry) = CreateMinfAdapter("ONLY_NULL_ENTRY_MINF");
        minfOnlyNullEntry.Parameters.Add(null);
        Assert.Equal(Matrix.Identity, adapterOnlyNullEntry.TransformMatrix);

        adapterOnlyNullEntry.ApplyScale(new Vector3(3f, 4f, 5f));
        Assert.Equal(Matrix.Scaling(3f, 4f, 5f), adapterOnlyNullEntry.TransformMatrix);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void EvilHopMinfAdapter_TransformMatrixHotPath_AllocatesZeroBytesInSteadyState()
    {
        var (minf, adapter) = CreateMinfAdapter("ZERO_ALLOC_MINF");
        minf.Parameters.Add(null);
        minf.Parameters.Add(new ModelInfoParameter { HashId = (uint)EMinfParamType.Acceleration, Value = "1.0" });
        minf.Parameters.Add(new ModelInfoParameter { HashId = 0xE9413A39u, Value = "2" });
        minf.Parameters.Add(new ModelInfoParameter { HashId = 0xDEADBEEFu, Value = "0.0" });
        minf.Parameters.Add(new ModelInfoParameter { HashId = (uint)EMinfParamType.ScaleModel, Value = "{ 1.5, 2.0, 0.5 }" });

        _ = adapter.TransformMatrix;

        AllocationAssert.ZeroBytes(() => _ = adapter.TransformMatrix);
    }
}
