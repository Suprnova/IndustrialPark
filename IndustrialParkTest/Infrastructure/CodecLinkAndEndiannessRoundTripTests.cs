#nullable enable
using EvilHop.Assets;
using EvilHop.Common;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using Xunit;

namespace IndustrialParkTest.Infrastructure;

public class CodecLinkAndEndiannessRoundTripTests
{
    private static EvilHop.Assets.Link CreateLink(ushort recvEvent, ushort sendEvent, uint targetAsset, uint param1, float param2) =>
        new()
        {
            SourceEvent = (short)recvEvent,
            DestinationEvent = (short)sendEvent,
            DestinationAssetId = new AssetId(targetAsset),
            Params =
            [
                new RawParameter(BitConverter.GetBytes(param1)),
                new RawParameter(BitConverter.GetBytes(param2)),
                new RawParameter(BitConverter.GetBytes(0x13579BDFu)),
                new RawParameter(BitConverter.GetBytes(-4.5f))
            ],
            ParamWidgetAssetId = new AssetId(0xCAFEBABEu),
            CheckAssetId = new AssetId(0xDEADBEEFu)
        };

    private static byte[] GetParamBytes(Parameter param) => param switch
    {
        RawParameter raw => raw.Bytes.AsSpan().ToArray(),
        FloatParameter fp => BitConverter.GetBytes(fp.Value),
        _ => throw new Xunit.Sdk.XunitException($"Unexpected parameter type: {param.GetType().Name}")
    };

    private static void AssertLinksEqual(IReadOnlyList<EvilHop.Assets.Link> expected, IReadOnlyList<EvilHop.Assets.Link> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (int i = 0; i < expected.Count; i++)
        {
            Assert.Equal(expected[i].SourceEvent, actual[i].SourceEvent);
            Assert.Equal(expected[i].DestinationEvent, actual[i].DestinationEvent);
            Assert.Equal(expected[i].DestinationAssetId, actual[i].DestinationAssetId);
            Assert.Equal(expected[i].Params.Length, actual[i].Params.Length);
            for (int p = 0; p < expected[i].Params.Length; p++)
                Assert.Equal(GetParamBytes(expected[i].Params[p]), GetParamBytes(actual[i].Params[p]));
            Assert.Equal(expected[i].ParamWidgetAssetId, actual[i].ParamWidgetAssetId);
            Assert.Equal(expected[i].CheckAssetId, actual[i].CheckAssetId);
        }
    }

    [Theory]
    [InlineData(Platform.PlayStation2)]
    [InlineData(Platform.GameCube)]
    public void CameraCurveAsset_RoundTripsMultipleLinks(Platform platform)
    {
        const GameVersion game = GameVersion.ROTU;

        var original = new CameraCurveAsset
        {
            Id = new AssetId(new AssetID("TEST_CCRV_LINKS")),
            Name = "TEST_CCRV_LINKS",
            IsEnabled = true,
            IsPersistent = true,
            VisibleDuringCutscenes = true,
            CameraType = CameraKind.Path,
            TransitionType = CameraTransitionKind.Linear,
            TransitionTime = 1.75f,
            CurveId1 = new AssetId(0x10203040u),
            CurveId2 = new AssetId(0x50607080u)
        };
        original.Beads.Add(new CameraCurveAsset.Bead
        {
            CurveU1 = 0.25f,
            CurveU2 = 0.75f,
            DistanceAdjust = 2.5f,
            PitchOffset = -0.5f,
            TargetRadius = 4.0f,
            TargetMarginAngle = 0.125f,
            LeadOffset = 1.0f,
            YOffset = 0.5f,
            NearWallAdjust = 0.75f,
            FarWallAdjust = 1.25f
        });
        original.Links.Add(CreateLink(0x0001, 0x0002, 0x11223344u, 0x01020304u, 1.5f));
        original.Links.Add(CreateLink(0x0010, 0x0020, 0x55667788u, 0x05060708u, -3.25f));

        var host = AssetHost.FromEvilHop(original, game, platform);
        AssetRecord record = host.ToAssetRecord(game, platform);
        byte[] serialized = record.Data;
        Assert.Equal(8 + 32 + 40 + 2 * IndustrialPark.Assets.Link.sizeOfStruct, serialized.Length);
        Assert.Equal((byte)2, serialized[5]);

        var parsedHost = AssetHost.FromRecord(record, preferEvilHop: true);
        Assert.True(parsedHost.IsEvilHopBacked);
        Assert.Null(parsedHost.LoadDiagnostic);
        var parsed = Assert.IsType<CameraCurveAsset>(parsedHost.EvilHopAsset);

        Assert.Equal(original.Id, parsed.Id);
        Assert.Equal(original.IsEnabled, parsed.IsEnabled);
        Assert.Equal(original.IsPersistent, parsed.IsPersistent);
        Assert.Equal(original.VisibleDuringCutscenes, parsed.VisibleDuringCutscenes);
        Assert.Equal(original.CameraType, parsed.CameraType);
        Assert.Equal(original.TransitionType, parsed.TransitionType);
        Assert.Equal(original.TransitionTime, parsed.TransitionTime);
        Assert.Equal(original.CurveId1, parsed.CurveId1);
        Assert.Equal(original.CurveId2, parsed.CurveId2);
        Assert.Single(parsed.Beads);
        Assert.Equal(original.Beads[0].CurveU1, parsed.Beads[0].CurveU1);
        Assert.Equal(original.Beads[0].FarWallAdjust, parsed.Beads[0].FarWallAdjust);
        AssertLinksEqual(original.Links, parsed.Links);

        byte[] reserialized = parsedHost.ToAssetRecord(game, platform).Data;
        Assert.Equal(serialized, reserialized);
    }

    [Theory]
    [InlineData(Platform.PlayStation2)]
    [InlineData(Platform.GameCube)]
    public void CameraCurveAsset_ZeroLinks_RoundTripsWithoutExtraBytes(Platform platform)
    {
        const GameVersion game = GameVersion.ROTU;

        var original = new CameraCurveAsset
        {
            Id = new AssetId(new AssetID("TEST_CCRV_NOLINKS")),
            Name = "TEST_CCRV_NOLINKS"
        };

        var host = AssetHost.FromEvilHop(original, game, platform);
        AssetRecord record = host.ToAssetRecord(game, platform);
        byte[] serialized = record.Data;
        Assert.Equal(8 + 32, serialized.Length);
        Assert.Equal((byte)0, serialized[5]);

        var parsedHost = AssetHost.FromRecord(record, preferEvilHop: true);
        Assert.True(parsedHost.IsEvilHopBacked);
        Assert.Null(parsedHost.LoadDiagnostic);
        var parsed = Assert.IsType<CameraCurveAsset>(parsedHost.EvilHopAsset);

        Assert.Empty(parsed.Links);
        Assert.Equal(serialized, parsedHost.ToAssetRecord(game, platform).Data);
    }
}
