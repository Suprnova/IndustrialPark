using IndustrialPark.Assets;
using SharpDX;
using System.Globalization;
using System.Runtime.CompilerServices;
using Xunit;

namespace IndustrialParkTest;

public class AssetMinfLocaleAndTransformTests
{
    [Fact]
    public void NameConstructor_InitializesTransformMatrixToIdentity()
    {
        var minf = new AssetMINF("DEFAULT_MINF");

        Assert.Equal(Matrix.Identity, minf.TransformMatrix);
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

            var minf = new AssetMINF("LOCALE_MINF");
            minf.Parameters =
            [
                new MinfParam
                {
                    Type_Enum = EMinfParamType.ScaleModel,
                    Value = "{ 1.5, 2.25, 0.5 }"
                }
            ];

            Assert.Equal(Matrix.Scaling(1.5f, 2.25f, 0.5f), minf.TransformMatrix);

            minf.ApplyScale(new Vector3(0.5f, 2.0f, 3.0f));

            var scaleParam = Assert.Single(minf.Parameters, p => p != null && p.Type_Enum == EMinfParamType.ScaleModel);
            Assert.Equal("{ .75, 4.5, 1.5 }", scaleParam.Value);
            Assert.Equal(Matrix.Scaling(0.75f, 4.5f, 1.5f), minf.TransformMatrix);

            // Creating a new ScaleModel parameter under de-DE also writes dot-decimal invariant syntax
            var freshMinf = new AssetMINF("FRESH_LOCALE_MINF");
            freshMinf.ApplyScale(new Vector3(1.25f, 2.5f, 0.5f));

            var freshParam = Assert.Single(freshMinf.Parameters, p => p != null && p.Type_Enum == EMinfParamType.ScaleModel);
            Assert.Equal("{ 1.25, 2.5, .5 }", freshParam.Value);
            Assert.Equal(Matrix.Scaling(1.25f, 2.5f, 0.5f), freshMinf.TransformMatrix);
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
        var minf = new AssetMINF("BAD_SCALE_MINF")
        {
            Parameters =
            [
                new MinfParam
                {
                    Type_Enum = EMinfParamType.ScaleModel,
                    Value = invalidScaleValue
                }
            ]
        };

        Assert.Equal(Matrix.Identity, minf.TransformMatrix);

        minf.ApplyScale(new Vector3(2f, 3f, 4f));
        Assert.Equal(Matrix.Scaling(2f, 3f, 4f), minf.TransformMatrix);
    }

    [Fact]
    public void ApplyScale_NonFiniteOrOverflowScaleFactor_FallsBackToIdentityTransform()
    {
        var nanMinf = new AssetMINF("NAN_SCALE_MINF");
        nanMinf.ApplyScale(new Vector3(float.NaN, 2f, 3f));
        Assert.Equal(Matrix.Identity, nanMinf.TransformMatrix);

        var infMinf = new AssetMINF("INF_SCALE_MINF");
        infMinf.ApplyScale(new Vector3(1f, float.PositiveInfinity, 3f));
        Assert.Equal(Matrix.Identity, infMinf.TransformMatrix);

        var overflowMinf = new AssetMINF("OVERFLOW_SCALE_MINF")
        {
            Parameters =
            [
                new MinfParam
                {
                    Type_Enum = EMinfParamType.ScaleModel,
                    Value = "{ 1e25, 1.0, 1.0 }"
                }
            ]
        };
        overflowMinf.ApplyScale(new Vector3(1e25f, 1f, 1f));
        Assert.Equal(Matrix.Identity, overflowMinf.TransformMatrix);

        // Subsequent finite ApplyScale recovers cleanly from non-finite parameter value
        overflowMinf.ApplyScale(new Vector3(2f, 3f, 4f));
        Assert.Equal(Matrix.Scaling(2f, 3f, 4f), overflowMinf.TransformMatrix);
    }

    [Fact]
    public void NullParametersAndNullEntries_HandledSafely()
    {
        // Assigning Parameters = null resets to empty array and identity transform
        var minf = new AssetMINF("NULL_PARAMS_MINF");
        minf.ApplyScale(new Vector3(2f, 3f, 4f));
        Assert.Equal(Matrix.Scaling(2f, 3f, 4f), minf.TransformMatrix);

        minf.Parameters = null;
        Assert.NotNull(minf.Parameters);
        Assert.Empty(minf.Parameters);
        Assert.Equal(Matrix.Identity, minf.TransformMatrix);

        // Uninitialized AssetMINF with null _parameters
        var uninitializedMinf = (AssetMINF)RuntimeHelpers.GetUninitializedObject(typeof(AssetMINF));
        uninitializedMinf.CalculateTransformation();
        Assert.Equal(Matrix.Identity, uninitializedMinf.TransformMatrix);

        uninitializedMinf.ApplyScale(new Vector3(2f, 3f, 4f));
        Assert.Equal(Matrix.Scaling(2f, 3f, 4f), uninitializedMinf.TransformMatrix);

        // Null parameter entry before valid ScaleModel entry
        var minfWithNullEntry = new AssetMINF("NULL_ENTRY_MINF")
        {
            Parameters =
            [
                null,
                new MinfParam
                {
                    Type_Enum = EMinfParamType.ScaleModel,
                    Value = "{ 2.0, 3.0, 4.0 }"
                }
            ]
        };
        Assert.Equal(Matrix.Scaling(2f, 3f, 4f), minfWithNullEntry.TransformMatrix);

        minfWithNullEntry.ApplyScale(new Vector3(0.5f, 2f, 0.25f));
        Assert.Equal(Matrix.Scaling(1f, 6f, 1f), minfWithNullEntry.TransformMatrix);

        // Only null entry with no ScaleModel -> appends new ScaleModel parameter
        var minfOnlyNullEntry = new AssetMINF("ONLY_NULL_ENTRY_MINF")
        {
            Parameters = [null]
        };
        Assert.Equal(Matrix.Identity, minfOnlyNullEntry.TransformMatrix);

        minfOnlyNullEntry.ApplyScale(new Vector3(3f, 4f, 5f));
        Assert.Equal(Matrix.Scaling(3f, 4f, 5f), minfOnlyNullEntry.TransformMatrix);
    }
}
