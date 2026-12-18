#nullable enable
using System.Collections.Generic;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using Xunit;

namespace IndustrialParkTest;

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

    public static IEnumerable<object[]> AllGamesAndPlatforms()
    {
        foreach (var game in AllGames)
        {
            foreach (var platform in BothEndianPlatforms)
                yield return [game, platform];
        }
    }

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
    [MemberData(nameof(AllGamesAndPlatforms))]
    public void AssetDEST_PopulatedStates_RoundTripsWithoutTrailingSentinel(GameVersion game, Platform platform)
    {
        Endianness endianness = platform.Endianness();

        var original = new AssetDEST($"TEST_DEST_{game}_{platform}");
        original.SetGame(game);
        original.ModelInfo = 0x11223344u;
        original.HitPoints = 150u;
        original.HitFilter = 0x0000001Fu;
        original.HitFilter_Excluded = 0x000000E0u;
        original.HealthPoints = 25u;
        original.ExpPoints = 75u;
        original.HealthChance = 0.375f;
        original.ExpChance = 0.625f;
        original.LaunchFlag.FlagValueInt = 0x00000005u;
        original.Behaviour = 3u;
        original.Flags.FlagValueInt = 0x0000000Au;
        original.SoundGroup_Idle = 0x55667788u;
        original.Respawn = 12.5f;
        original.TargetPriority = 7;
        original.States =
        [
            new DestState
            {
                Percent = 100,
                Model = 0x10101010u,
                Shrapnel_Destroy = 0x20202020u,
                Shrapnel_Hit = 0x30303030u,
                SoundGroup_Idle = 0x40404040u,
                SoundGroup_Fx = 0x50505050u,
                SoundGroup_Hit = 0x60606060u,
                SoundGroup_Fx_Switch = 0x70707070u,
                SoundGroup_Hit_Switch = 0x80808080u,
                Rumble_Hit = 0x90909090u,
                Rumble_Switch = 0xA0A0A0A0u,
                FxFlags = { FlagValueInt = 0x00000003u },
                Animations = [0x01020304u, 0x05060708u]
            },
            new DestState
            {
                Percent = 50,
                Model = 0xB0B0B0B0u,
                FxFlags = { FlagValueInt = 0x0000000Cu },
                Animations = []
            }
        ];

        byte[] serialized = original.Serialize(endianness);

        int headerSize = game >= GameVersion.ROTU ? 60 : 40;
        int statesSize = (52 + 2 * 4) + 52;
        Assert.Equal(headerSize + statesSize, serialized.Length);

        AssetRecord record = AssetService.BuildAssetRecord(original, platform);
        var parsed = Assert.IsType<AssetDEST>(AssetService.ConvertRecordToAsset(record, testBuild: true, out var error));
        Assert.Equal(ErrorReason.NoError, error.reason);

        Assert.Equal(original.ModelInfo, parsed.ModelInfo);
        Assert.Equal(original.HitPoints, parsed.HitPoints);
        Assert.Equal(original.HitFilter, parsed.HitFilter);
        if (game >= GameVersion.ROTU)
        {
            Assert.Equal(original.HitFilter_Excluded, parsed.HitFilter_Excluded);
            Assert.Equal(original.HealthPoints, parsed.HealthPoints);
            Assert.Equal(original.ExpPoints, parsed.ExpPoints);
            Assert.Equal((float)original.HealthChance, (float)parsed.HealthChance);
            Assert.Equal((float)original.ExpChance, (float)parsed.ExpChance);
        }
        Assert.Equal(original.LaunchFlag.FlagValueInt, parsed.LaunchFlag.FlagValueInt);
        Assert.Equal(original.Behaviour, parsed.Behaviour);
        Assert.Equal(original.Flags.FlagValueInt, parsed.Flags.FlagValueInt);
        Assert.Equal(original.SoundGroup_Idle, parsed.SoundGroup_Idle);
        Assert.Equal((float)original.Respawn, (float)parsed.Respawn);
        Assert.Equal(original.TargetPriority, parsed.TargetPriority);

        Assert.Equal(2, parsed.States.Length);
        Assert.Equal(100, parsed.States[0].Percent);
        Assert.Equal(original.States[0].Model, parsed.States[0].Model);
        Assert.Equal(original.States[0].Shrapnel_Destroy, parsed.States[0].Shrapnel_Destroy);
        Assert.Equal(original.States[0].Shrapnel_Hit, parsed.States[0].Shrapnel_Hit);
        Assert.Equal(original.States[0].SoundGroup_Idle, parsed.States[0].SoundGroup_Idle);
        Assert.Equal(original.States[0].SoundGroup_Fx, parsed.States[0].SoundGroup_Fx);
        Assert.Equal(original.States[0].SoundGroup_Hit, parsed.States[0].SoundGroup_Hit);
        Assert.Equal(original.States[0].SoundGroup_Fx_Switch, parsed.States[0].SoundGroup_Fx_Switch);
        Assert.Equal(original.States[0].SoundGroup_Hit_Switch, parsed.States[0].SoundGroup_Hit_Switch);
        Assert.Equal(original.States[0].Rumble_Hit, parsed.States[0].Rumble_Hit);
        Assert.Equal(original.States[0].Rumble_Switch, parsed.States[0].Rumble_Switch);
        Assert.Equal(original.States[0].FxFlags.FlagValueInt, parsed.States[0].FxFlags.FlagValueInt);
        Assert.Equal(original.States[0].Animations, parsed.States[0].Animations);
        Assert.Equal(50, parsed.States[1].Percent);
        Assert.Equal(original.States[1].Model, parsed.States[1].Model);
        Assert.Empty(parsed.States[1].Animations);

        Assert.Equal(serialized, parsed.Serialize(endianness));
    }

    [Theory]
    [MemberData(nameof(AllGamesAndPlatforms))]
    public void AssetDEST_ZeroStates_RoundTripsWithoutExtraBytes(GameVersion game, Platform platform)
    {
        Endianness endianness = platform.Endianness();

        var original = new AssetDEST($"TEST_DEST_EMPTY_{game}_{platform}");
        original.SetGame(game);
        original.ModelInfo = 0xAABBCCDDu;
        original.Respawn = 4.25f;
        original.TargetPriority = 2;
        original.States = [];

        byte[] serialized = original.Serialize(endianness);
        int expectedLength = game >= GameVersion.ROTU ? 60 : 40;
        Assert.Equal(expectedLength, serialized.Length);

        AssetRecord record = AssetService.BuildAssetRecord(original, platform);
        var parsed = Assert.IsType<AssetDEST>(AssetService.ConvertRecordToAsset(record, testBuild: true, out var error));
        Assert.Equal(ErrorReason.NoError, error.reason);

        Assert.Empty(parsed.States);
        Assert.Equal(original.ModelInfo, parsed.ModelInfo);
        Assert.Equal((float)original.Respawn, (float)parsed.Respawn);
        Assert.Equal(original.TargetPriority, parsed.TargetPriority);
        Assert.Equal(serialized, parsed.Serialize(endianness));
    }

    [Theory]
    [MemberData(nameof(AllGamesAndPlatforms))]
    public void AssetPEND_NonZeroFloatsAndLinks_RoundTripsAcrossAllGames(GameVersion game, Platform platform)
    {
        Endianness endianness = platform.Endianness();

        var original = new AssetPEND($"TEST_PEND_{game}_{platform}", new Vector3(12.5f, -3.25f, 44.0f));
        original.SetGame(game);
        original.Motion = new Motion_Pendulum(game)
        {
            UseBanking = true,
            MotionFlags = { FlagValueShort = 0x0005 },
            PendulumFlags = 0x03,
            Plane = 0x02,
            Length = 10.5f,
            Range = 45.0f,
            Period = 3.5f,
            Phase = 90.0f
        };
        original.Lt = 1.5f;
        original.Q1t = -2.25f;
        original.Q3t = 3.75f;
        original.Links =
        [
            CreateLink(game, 0x0001, 0x0002, 0x11223344u, 0x01020304u, 1.5f),
            CreateLink(game, 0x0010, 0x0020, 0x55667788u, 0x05060708u, -3.25f)
        ];

        byte[] serialized = original.Serialize(endianness);

        int ltOffset = 0x74 + (game == GameVersion.BFBB ? 4 : 0) + (game >= GameVersion.Incredibles ? 0x0C : 0);
        int motionEndOffset = (game == GameVersion.BFBB ? 0x54 : 0x50) + 0x18;
        Assert.Equal(ltOffset + 12 + 2 * Link.sizeOfStruct, serialized.Length);

        // Verify any padding gap between Motion_Pendulum and Lt is zero-filled.
        for (int i = motionEndOffset; i < ltOffset; i++)
            Assert.Equal((byte)0, serialized[i]);

        AssetRecord record = AssetService.BuildAssetRecord(original, platform);
        var parsed = Assert.IsType<AssetPEND>(AssetService.ConvertRecordToAsset(record, testBuild: true, out var error));
        Assert.Equal(ErrorReason.NoError, error.reason);

        Assert.Equal((float)original.Lt, (float)parsed.Lt);
        Assert.Equal((float)original.Q1t, (float)parsed.Q1t);
        Assert.Equal((float)original.Q3t, (float)parsed.Q3t);

        var origMotion = Assert.IsType<Motion_Pendulum>(original.Motion);
        var parsedMotion = Assert.IsType<Motion_Pendulum>(parsed.Motion);
        Assert.Equal(origMotion.UseBanking, parsedMotion.UseBanking);
        Assert.Equal(origMotion.MotionFlags.FlagValueShort, parsedMotion.MotionFlags.FlagValueShort);
        Assert.Equal(origMotion.PendulumFlags, parsedMotion.PendulumFlags);
        Assert.Equal(origMotion.Plane, parsedMotion.Plane);
        Assert.Equal((float)origMotion.Length, (float)parsedMotion.Length);
        Assert.Equal((float)origMotion.Range, (float)parsedMotion.Range, precision: 4);
        Assert.Equal((float)origMotion.Period, (float)parsedMotion.Period);
        Assert.Equal((float)origMotion.Phase, (float)parsedMotion.Phase, precision: 4);

        AssertLinksEqual(original.Links, parsed.Links);
        Assert.Equal(serialized, parsed.Serialize(endianness));
    }

    [Theory]
    [MemberData(nameof(AllGamesAndPlatforms))]
    public void AssetPEND_ZeroLinks_RoundTripsWithExactSize(GameVersion game, Platform platform)
    {
        Endianness endianness = platform.Endianness();

        var original = new AssetPEND($"TEST_PEND_NOLINKS_{game}_{platform}", new Vector3(1.0f, 2.0f, 3.0f));
        original.SetGame(game);
        original.Lt = 0.25f;
        original.Q1t = 0.5f;
        original.Q3t = 0.75f;
        original.Links = [];

        byte[] serialized = original.Serialize(endianness);
        int expectedLength = 0x74 + (game == GameVersion.BFBB ? 4 : 0) + (game >= GameVersion.Incredibles ? 0x0C : 0) + 12;
        Assert.Equal(expectedLength, serialized.Length);

        AssetRecord record = AssetService.BuildAssetRecord(original, platform);
        var parsed = Assert.IsType<AssetPEND>(AssetService.ConvertRecordToAsset(record, testBuild: true, out var error));
        Assert.Equal(ErrorReason.NoError, error.reason);

        Assert.Empty(parsed.Links);
        Assert.Equal((float)original.Lt, (float)parsed.Lt);
        Assert.Equal((float)original.Q1t, (float)parsed.Q1t);
        Assert.Equal((float)original.Q3t, (float)parsed.Q3t);
        Assert.Equal(serialized, parsed.Serialize(endianness));
    }
}
