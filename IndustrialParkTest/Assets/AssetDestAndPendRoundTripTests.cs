#nullable enable
using System;
using System.Collections.Generic;
using EvilHop.Assets;
using EvilHop.Common;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using Xunit;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialParkTest.Assets;

public class AssetDestAndPendRoundTripTests
{
    private static readonly GameVersion[] AllGames =
    [
        GameVersion.N100F,
        GameVersion.BFBB,
        GameVersion.Incredibles,
        GameVersion.TSSM,
        GameVersion.ROTU,
        GameVersion.Ratatouille
    ];

    private static readonly Platform[] BothEndianPlatforms =
    [
        Platform.PlayStation2, // Little-endian
        Platform.GameCube      // Big-endian
    ];

    private static readonly GameVersion[] DestructibleGames =
    [
        GameVersion.TSSM,
        GameVersion.Incredibles,
        GameVersion.ROTU,
        GameVersion.Ratatouille
    ];

    public static IEnumerable<object[]> AllGamesAndPlatforms()
    {
        foreach (var game in AllGames)
        {
            foreach (var platform in BothEndianPlatforms)
                yield return [game, platform];
        }
    }

    public static IEnumerable<object[]> DestructibleGamesAndPlatforms()
    {
        foreach (var game in DestructibleGames)
        {
            foreach (var platform in BothEndianPlatforms)
                yield return [game, platform];
        }
    }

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
    [MemberData(nameof(DestructibleGamesAndPlatforms))]
    public void DestructibleAsset_PopulatedStates_RoundTripsWithoutTrailingSentinel(GameVersion game, Platform platform)
    {
        var original = new DestructibleAsset
        {
            Id = new AssetId(new AssetID($"TEST_DEST_{game}_{platform}")),
            Name = $"TEST_DEST_{game}_{platform}",
            ModelInfoId = new AssetId(0x11223344u),
            HitPoints = 150u,
            HealthPoints = 25u,
            ExperiencePoints = 75u,
            HealthChance = 0.375f,
            ExperienceChance = 0.625f,
            IdleSoundGroupId = new AssetId(0x55667788u),
            RespawnTime = 12.5f,
            TargetPriority = 7
        };
        var state0 = new DestructibleAsset.State
        {
            Percent = 100,
            ModelId = new AssetId(0x10101010u),
            ShrapnelId = new AssetId(0x20202020u),
            HitShrapnelId = new AssetId(0x30303030u),
            IdleSoundGroupId = new AssetId(0x40404040u),
            FxSoundGroupId = new AssetId(0x50505050u),
            HitSoundGroupId = new AssetId(0x60606060u),
            SwitchFxSoundGroupId = new AssetId(0x70707070u),
            SwitchHitSoundGroupId = new AssetId(0x80808080u),
            HitRumbleId = new AssetId(0x90909090u),
            SwitchRumbleId = new AssetId(0xA0A0A0A0u),
            FxFlags = 0x00000003u
        };
        state0.AnimationIds.Add(new AssetId(0x01020304u));
        state0.AnimationIds.Add(new AssetId(0x05060708u));
        var state1 = new DestructibleAsset.State
        {
            Percent = 50,
            ModelId = new AssetId(0xB0B0B0B0u),
            FxFlags = 0x0000000Cu
        };
        original.States.Add(state0);
        original.States.Add(state1);

        var host = AssetHost.FromEvilHop(original, game, platform);
        AssetRecord record = host.ToAssetRecord(game, platform);
        byte[] serialized = record.Data;

        int headerSize = game >= GameVersion.ROTU ? 60 : 40;
        int statesSize = (52 + 2 * 4) + 52;
        int endPaddingSize = 4;
        Assert.Equal(headerSize + statesSize + endPaddingSize, serialized.Length);

        var parsedHost = AssetHost.FromRecord(record, preferEvilHop: true);
        Assert.True(parsedHost.IsEvilHopBacked);
        Assert.Null(parsedHost.LoadDiagnostic);
        var parsed = Assert.IsType<DestructibleAsset>(parsedHost.EvilHopAsset);

        Assert.Equal(original.ModelInfoId, parsed.ModelInfoId);
        Assert.Equal(original.HitPoints, parsed.HitPoints);
        if (game >= GameVersion.ROTU)
        {
            Assert.Equal(original.HealthPoints, parsed.HealthPoints);
            Assert.Equal(original.ExperiencePoints, parsed.ExperiencePoints);
            Assert.Equal(original.HealthChance, parsed.HealthChance);
            Assert.Equal(original.ExperienceChance, parsed.ExperienceChance);
        }
        Assert.Equal(original.IdleSoundGroupId, parsed.IdleSoundGroupId);
        Assert.Equal(original.RespawnTime, parsed.RespawnTime);
        Assert.Equal(original.TargetPriority, parsed.TargetPriority);

        Assert.Equal(2, parsed.States.Count);
        Assert.Equal(100u, parsed.States[0].Percent);
        Assert.Equal(original.States[0].ModelId, parsed.States[0].ModelId);
        Assert.Equal(original.States[0].ShrapnelId, parsed.States[0].ShrapnelId);
        Assert.Equal(original.States[0].HitShrapnelId, parsed.States[0].HitShrapnelId);
        Assert.Equal(original.States[0].IdleSoundGroupId, parsed.States[0].IdleSoundGroupId);
        Assert.Equal(original.States[0].FxSoundGroupId, parsed.States[0].FxSoundGroupId);
        Assert.Equal(original.States[0].HitSoundGroupId, parsed.States[0].HitSoundGroupId);
        Assert.Equal(original.States[0].SwitchFxSoundGroupId, parsed.States[0].SwitchFxSoundGroupId);
        Assert.Equal(original.States[0].SwitchHitSoundGroupId, parsed.States[0].SwitchHitSoundGroupId);
        Assert.Equal(original.States[0].HitRumbleId, parsed.States[0].HitRumbleId);
        Assert.Equal(original.States[0].SwitchRumbleId, parsed.States[0].SwitchRumbleId);
        Assert.Equal(original.States[0].FxFlags, parsed.States[0].FxFlags);
        Assert.Equal(original.States[0].AnimationIds, parsed.States[0].AnimationIds);
        Assert.Equal(50u, parsed.States[1].Percent);
        Assert.Equal(original.States[1].ModelId, parsed.States[1].ModelId);
        Assert.Empty(parsed.States[1].AnimationIds);

        Assert.Equal(serialized, parsedHost.ToAssetRecord(game, platform).Data);
    }

    [Theory]
    [MemberData(nameof(DestructibleGamesAndPlatforms))]
    public void DestructibleAsset_ZeroStates_RoundTripsWithoutExtraBytes(GameVersion game, Platform platform)
    {
        var original = new DestructibleAsset
        {
            Id = new AssetId(new AssetID($"TEST_DEST_EMPTY_{game}_{platform}")),
            Name = $"TEST_DEST_EMPTY_{game}_{platform}",
            ModelInfoId = new AssetId(0xAABBCCDDu),
            RespawnTime = 4.25f,
            TargetPriority = 2
        };

        var host = AssetHost.FromEvilHop(original, game, platform);
        AssetRecord record = host.ToAssetRecord(game, platform);
        byte[] serialized = record.Data;
        int expectedLength = (game >= GameVersion.ROTU ? 60 : 40) + 4;
        Assert.Equal(expectedLength, serialized.Length);

        var parsedHost = AssetHost.FromRecord(record, preferEvilHop: true);
        Assert.True(parsedHost.IsEvilHopBacked);
        Assert.Null(parsedHost.LoadDiagnostic);
        var parsed = Assert.IsType<DestructibleAsset>(parsedHost.EvilHopAsset);

        Assert.Empty(parsed.States);
        Assert.Equal(original.ModelInfoId, parsed.ModelInfoId);
        Assert.Equal(original.RespawnTime, parsed.RespawnTime);
        Assert.Equal(original.TargetPriority, parsed.TargetPriority);
        Assert.Equal(serialized, parsedHost.ToAssetRecord(game, platform).Data);
    }

    [Theory]
    [MemberData(nameof(AllGamesAndPlatforms))]
    public void PendulumAsset_NonZeroFloatsAndLinks_RoundTripsAcrossAllGames(GameVersion game, Platform platform)
    {
        var original = new PendulumAsset
        {
            Id = new AssetId(new AssetID($"TEST_PEND_{game}_{platform}")),
            Name = $"TEST_PEND_{game}_{platform}",
            Position = new NumVector3(12.5f, -3.25f, 44.0f),
            Motion = new EntityMotion.Pendulum
            {
                PendulumFlags = 0x03,
                Plane = 0x02,
                Length = 10.5f,
                Range = 1.25f,
                Period = 3.5f,
                Phase = 0.75f
            }
        };
        original.Links.Add(CreateLink(0x0001, 0x0002, 0x11223344u, 0x01020304u, 1.5f));
        original.Links.Add(CreateLink(0x0010, 0x0020, 0x55667788u, 0x05060708u, -3.25f));

        var host = AssetHost.FromEvilHop(original, game, platform);
        AssetRecord record = host.ToAssetRecord(game, platform);
        byte[] serialized = record.Data;

        int ltOffset = 0x74 + (game == GameVersion.BFBB ? 4 : 0) + (game >= GameVersion.Incredibles ? 0x0C : 0);
        int motionEndOffset = (game == GameVersion.BFBB ? 0x54 : 0x50) + 0x18;
        Assert.Equal(ltOffset + 12 + 2 * IndustrialPark.Assets.Link.sizeOfStruct, serialized.Length);

        // Verify any padding gap between Motion_Pendulum and Lt is zero-filled.
        for (int i = motionEndOffset; i < ltOffset; i++)
            Assert.Equal((byte)0, serialized[i]);

        var parsedHost = AssetHost.FromRecord(record, preferEvilHop: true);
        Assert.True(parsedHost.IsEvilHopBacked);
        Assert.Null(parsedHost.LoadDiagnostic);
        var parsed = Assert.IsType<PendulumAsset>(parsedHost.EvilHopAsset);

        Assert.Equal(original.Motion.PendulumFlags, parsed.Motion.PendulumFlags);
        Assert.Equal(original.Motion.Plane, parsed.Motion.Plane);
        Assert.Equal(original.Motion.Length, parsed.Motion.Length);
        Assert.Equal(original.Motion.Range, parsed.Motion.Range, precision: 4);
        Assert.Equal(original.Motion.Period, parsed.Motion.Period);
        Assert.Equal(original.Motion.Phase, parsed.Motion.Phase, precision: 4);

        AssertLinksEqual(original.Links, parsed.Links);
        Assert.Equal(serialized, parsedHost.ToAssetRecord(game, platform).Data);
    }

    [Theory]
    [MemberData(nameof(AllGamesAndPlatforms))]
    public void PendulumAsset_ZeroLinks_RoundTripsWithExactSize(GameVersion game, Platform platform)
    {
        var original = new PendulumAsset
        {
            Id = new AssetId(new AssetID($"TEST_PEND_NOLINKS_{game}_{platform}")),
            Name = $"TEST_PEND_NOLINKS_{game}_{platform}",
            Position = new NumVector3(1.0f, 2.0f, 3.0f),
            Motion = new EntityMotion.Pendulum()
        };

        var host = AssetHost.FromEvilHop(original, game, platform);
        AssetRecord record = host.ToAssetRecord(game, platform);
        byte[] serialized = record.Data;
        int expectedLength = 0x74 + (game == GameVersion.BFBB ? 4 : 0) + (game >= GameVersion.Incredibles ? 0x0C : 0) + 12;
        Assert.Equal(expectedLength, serialized.Length);

        var parsedHost = AssetHost.FromRecord(record, preferEvilHop: true);
        Assert.True(parsedHost.IsEvilHopBacked);
        Assert.Null(parsedHost.LoadDiagnostic);
        var parsed = Assert.IsType<PendulumAsset>(parsedHost.EvilHopAsset);

        Assert.Empty(parsed.Links);
        Assert.Equal(serialized, parsedHost.ToAssetRecord(game, platform).Data);
    }
}
