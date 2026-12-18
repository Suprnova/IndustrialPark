#nullable enable
using EvilHop.Assets;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using Link = IndustrialPark.Assets.Link;
using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;
using Xunit;

namespace IndustrialParkTest;

public class CodecLinkAndEndiannessRoundTripTests
{
    private static Link CreateLink(GameVersion game, ushort recvEvent, ushort sendEvent, uint targetAsset, uint param1, float param2) =>
        new(game)
        {
            EventReceiveID = recvEvent,
            EventSendID = sendEvent,
            TargetAsset = targetAsset,
            Parameter1 = param1,
            FloatParameter2 = param2,
            Parameter3 = 0x13579BDFu,
            FloatParameter4 = -4.5f,
            ArgumentAsset = 0xCAFEBABEu,
            SourceCheckAsset = 0xDEADBEEFu
        };

    private static void AssertLinksEqual(Link[] expected, Link[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i].EventReceiveID, actual[i].EventReceiveID);
            Assert.Equal(expected[i].EventSendID, actual[i].EventSendID);
            Assert.Equal(expected[i].TargetAsset, actual[i].TargetAsset);
            Assert.Equal(expected[i].Parameter1, actual[i].Parameter1);
            Assert.Equal(expected[i].Parameter2, actual[i].Parameter2);
            Assert.Equal(expected[i].Parameter3, actual[i].Parameter3);
            Assert.Equal(expected[i].Parameter4, actual[i].Parameter4);
            Assert.Equal(expected[i].ArgumentAsset, actual[i].ArgumentAsset);
            Assert.Equal(expected[i].SourceCheckAsset, actual[i].SourceCheckAsset);
        }
    }

    [Theory]
    [InlineData(Platform.PlayStation2)]
    [InlineData(Platform.GameCube)]
    public void AssetCCRV_RoundTripsMultipleLinks(Platform platform)
    {
        const GameVersion game = GameVersion.ROTU;
        Endianness endianness = platform.Endianness();

        var original = new AssetCCRV("TEST_CCRV_LINKS");
        original.SetGame(game);
        original.BaseFlags = 0x001D;
        original.mVersion = 4;
        original.mCameraType = 2;
        original.mFlags.FlagValueInt = 0x000000A5u;
        original.mTransitionType = 1;
        original.mTransitionTime = 1.75f;
        original.mCurveID = 0x10203040u;
        original.mCurveID2 = 0x50607080u;
        original.CurveBeads =
        [
            new CameraCurveBead
            {
                mCurveU = 0.25f,
                mCurveU2 = 0.75f,
                mDistanceAdjust = 2.5f,
                mPitchOffset = -0.5f,
                mTargetRadius = 4.0f,
                mTargetMarginAngle = 0.125f,
                mLeadOffset = 1.0f,
                mYOffset = 0.5f,
                mNearWallAdjust = 0.75f,
                mFarWallAdjust = 1.25f
            }
        ];
        original.Links =
        [
            CreateLink(game, 0x0001, 0x0002, 0x11223344u, 0x01020304u, 1.5f),
            CreateLink(game, 0x0010, 0x0020, 0x55667788u, 0x05060708u, -3.25f)
        ];

        byte[] serialized = original.Serialize(endianness);
        Assert.Equal(8 + 32 + 40 + 2 * Link.sizeOfStruct, serialized.Length);
        Assert.Equal((byte)2, serialized[5]);

        AssetRecord record = AssetService.BuildAssetRecord(original, platform);
        var parsed = Assert.IsType<AssetCCRV>(AssetService.ConvertRecordToAsset(record, testBuild: true, out var error));
        Assert.Equal(ErrorReason.NoError, error.reason);

        Assert.Equal(original.assetID, parsed.assetID);
        Assert.Equal(original.BaseFlags, parsed.BaseFlags);
        Assert.Equal(original.mVersion, parsed.mVersion);
        Assert.Equal(original.mCameraType, parsed.mCameraType);
        Assert.Equal(original.mFlags.FlagValueInt, parsed.mFlags.FlagValueInt);
        Assert.Equal(original.mTransitionType, parsed.mTransitionType);
        Assert.Equal(original.mTransitionTime, parsed.mTransitionTime);
        Assert.Equal(original.mCurveID, parsed.mCurveID);
        Assert.Equal(original.mCurveID2, parsed.mCurveID2);
        Assert.Single(parsed.CurveBeads);
        Assert.Equal(original.CurveBeads[0].mCurveU, parsed.CurveBeads[0].mCurveU);
        Assert.Equal(original.CurveBeads[0].mFarWallAdjust, parsed.CurveBeads[0].mFarWallAdjust);
        AssertLinksEqual(original.Links, parsed.Links);

        byte[] reserialized = parsed.Serialize(endianness);
        Assert.Equal(serialized, reserialized);
    }

    [Theory]
    [InlineData(Platform.PlayStation2)]
    [InlineData(Platform.GameCube)]
    public void AssetCCRV_ZeroLinks_RoundTripsWithoutExtraBytes(Platform platform)
    {
        const GameVersion game = GameVersion.ROTU;
        Endianness endianness = platform.Endianness();

        var original = new AssetCCRV("TEST_CCRV_NOLINKS");
        original.SetGame(game);
        original.Links = [];

        byte[] serialized = original.Serialize(endianness);
        Assert.Equal(8 + 32, serialized.Length);
        Assert.Equal((byte)0, serialized[5]);

        AssetRecord record = AssetService.BuildAssetRecord(original, platform);
        var parsed = Assert.IsType<AssetCCRV>(AssetService.ConvertRecordToAsset(record, testBuild: true, out var error));
        Assert.Equal(ErrorReason.NoError, error.reason);

        Assert.Empty(parsed.Links);
        Assert.Equal(serialized, parsed.Serialize(endianness));
    }
}
