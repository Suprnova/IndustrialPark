using IndustrialPark.Assets;
using SharpDX;
using System;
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

    [Fact]
    public void MinfParam_TypeEnum_ResolvesAllDefinedMembersDuplicatesAndUnknownHashes()
    {
        var param = new MinfParam();

        foreach (EMinfParamType expected in Enum.GetValues<EMinfParamType>())
        {
            param.Type_Hex = (uint)expected;
            Assert.Equal(expected, param.Type_Enum);

            param.Type_Enum = expected;
            Assert.Equal((uint)expected, (uint)param.Type_Hex);
        }

        // Duplicate underlying value 0xE9413A39 (eyeBone and EyeBone)
        const uint duplicateEyeBoneHash = 0xE9413A39u;
        param.Type_Hex = duplicateEyeBoneHash;
        Assert.Equal(EMinfParamType.eyeBone, param.Type_Enum);
        Assert.Equal(EMinfParamType.EyeBone, param.Type_Enum);

        // Unknown hashes including 0 return Unknown
        foreach (uint unknownHash in new[] { 0u, 1u, 0xDEADBEEFu, uint.MaxValue })
        {
            param.Type_Hex = unknownHash;
            Assert.Equal(EMinfParamType.Unknown, param.Type_Enum);
        }
    }

    [Fact]
    public void AssetMinf_BrainIdGetters_ResolveAllDefinedMembersAndUnknownHashes()
    {
        var minf = new AssetMINF("BRAIN_ID_PARITY_MINF");

        foreach (EBrainID_BFBB expected in Enum.GetValues<EBrainID_BFBB>())
        {
            minf.BrainID = (uint)expected;
            Assert.Equal(expected, minf.BrainID_BFBB);

            minf.BrainID_BFBB = expected;
            Assert.Equal((uint)expected, (uint)minf.BrainID);
        }

        foreach (EBrainID_Movie expected in Enum.GetValues<EBrainID_Movie>())
        {
            minf.BrainID = (uint)expected;
            Assert.Equal(expected, minf.BrainID_Movie);

            minf.BrainID_Movie = expected;
            Assert.Equal((uint)expected, (uint)minf.BrainID);
        }

        foreach (EBrainID_Incredibles expected in Enum.GetValues<EBrainID_Incredibles>())
        {
            minf.BrainID = (uint)expected;
            Assert.Equal(expected, minf.BrainID_Incredibles);

            minf.BrainID_Incredibles = expected;
            Assert.Equal((uint)expected, (uint)minf.BrainID);
        }

        foreach (EBrainID_ROTU expected in Enum.GetValues<EBrainID_ROTU>())
        {
            minf.BrainID = (uint)expected;
            Assert.Equal(expected, minf.BrainID_ROTU);

            minf.BrainID_ROTU = expected;
            Assert.Equal((uint)expected, (uint)minf.BrainID);
        }

        foreach (EBrainID_RatProto expected in Enum.GetValues<EBrainID_RatProto>())
        {
            minf.BrainID = (uint)expected;
            Assert.Equal(expected, minf.BrainID_RatProto);

            minf.BrainID_RatProto = expected;
            Assert.Equal((uint)expected, (uint)minf.BrainID);
        }

        foreach (uint unknownHash in new[] { 0u, 1u, 0xDEADBEEFu, uint.MaxValue })
        {
            minf.BrainID = unknownHash;
            Assert.Equal(EBrainID_BFBB.Unknown, minf.BrainID_BFBB);
            Assert.Equal(EBrainID_Movie.Unknown, minf.BrainID_Movie);
            Assert.Equal(EBrainID_Incredibles.Unknown, minf.BrainID_Incredibles);
            Assert.Equal(EBrainID_ROTU.Unknown, minf.BrainID_ROTU);
            Assert.Equal(EBrainID_RatProto.Unknown, minf.BrainID_RatProto);
        }

        // Hash valid only in BFBB must return Unknown for other games
        minf.BrainID = (uint)EBrainID_BFBB.NPC_TYPE_FODDER;
        Assert.Equal(EBrainID_BFBB.NPC_TYPE_FODDER, minf.BrainID_BFBB);
        Assert.Equal(EBrainID_Movie.Unknown, minf.BrainID_Movie);
        Assert.Equal(EBrainID_Incredibles.Unknown, minf.BrainID_Incredibles);
        Assert.Equal(EBrainID_ROTU.Unknown, minf.BrainID_ROTU);
        Assert.Equal(EBrainID_RatProto.Unknown, minf.BrainID_RatProto);
    }

    [Fact]
    public void AssetMinf_HotPaths_AllocateZeroBytesInSteadyState()
    {
        var minf = new AssetMINF("ZERO_ALLOC_MINF")
        {
            BrainID = (uint)EBrainID_BFBB.NPC_TYPE_FODDER,
            Parameters =
            [
                null,
                new MinfParam { Type_Hex = (uint)EMinfParamType.Acceleration, Value = "1.0" },
                new MinfParam { Type_Hex = 0xE9413A39u, Value = "2" },
                new MinfParam { Type_Hex = 0xDEADBEEFu, Value = "0.0" },
                new MinfParam { Type_Hex = (uint)EMinfParamType.ScaleModel, Value = "{ 1.5, 2.0, 0.5 }" }
            ]
        };

        var knownParam = minf.Parameters[1];
        var duplicateParam = minf.Parameters[2];
        var unknownParam = minf.Parameters[3];

        AllocationAssert.ZeroBytes(() => minf.CalculateTransformation());

        AllocationAssert.ZeroBytes(() =>
        {
            _ = knownParam.Type_Enum;
            _ = duplicateParam.Type_Enum;
            _ = unknownParam.Type_Enum;
        });

        AllocationAssert.ZeroBytes(() =>
        {
            _ = minf.BrainID_BFBB;
            _ = minf.BrainID_Movie;
            _ = minf.BrainID_Incredibles;
            _ = minf.BrainID_ROTU;
            _ = minf.BrainID_RatProto;
        });
    }
}
