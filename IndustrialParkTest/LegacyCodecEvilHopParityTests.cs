#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Numerics;
using EvilHop;
using EvilHop.Assets;
using EvilHop.Primitives;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using Xunit;
using EvilArchive = EvilHop.Archive;
using EvilAsset = EvilHop.Assets.Asset;
using EvilLink = EvilHop.Assets.Link;
using IpLink = IndustrialPark.Assets.Link;
using Endianness = IndustrialPark.Endianness;

namespace IndustrialParkTest;

public class LegacyCodecEvilHopParityTests
{
    private static readonly Platform[] BothEndianPlatforms =
    [
        Platform.PlayStation2,
        Platform.GameCube
    ];

    public static IEnumerable<object[]> DscoMatrix()
    {
        foreach (var game in new[] { GameVersion.BFBB, GameVersion.TSSM })
        {
            foreach (var platform in BothEndianPlatforms)
            {
                foreach (int linkCount in new[] { 0, 1, 2 })
                    yield return [game, platform, linkCount];
            }
        }
    }

    public static IEnumerable<object[]> ParsGamesAndPlatforms()
    {
        foreach (var game in new[]
        {
            GameVersion.N100F,
            GameVersion.BFBB,
            GameVersion.Incredibles,
            GameVersion.TSSM,
            GameVersion.ROTU,
            GameVersion.Ratatouille
        })
        {
            foreach (var platform in BothEndianPlatforms)
                yield return [game, platform];
        }
    }

    public static IEnumerable<object[]> BothPlatforms()
    {
        foreach (var platform in BothEndianPlatforms)
            yield return [platform];
    }

    private static IpLink CreateIpLink(GameVersion game, ushort recvEvent, ushort sendEvent, uint targetAsset, uint param1, float param2) =>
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

    private static EvilLink CreateEvilLink(int index) => new()
    {
        SourceEvent = (short)(1 + index),
        DestinationEvent = (short)(2 + index),
        DestinationAssetId = new AssetId(0x11223344u + (uint)index),
        Params = ImmutableArray.Create<Parameter>(
            new FloatParameter(1.5f),
            new IntParameter(42 + index),
            new AssetIdParameter(new AssetId(0xCAFEBABEu)),
            new FloatParameter(-2.25f)),
        ParamWidgetAssetId = new AssetId(0x55667788u),
        CheckAssetId = new AssetId(0x99AABBCCu)
    };

    private static void AssertLinksEqual(IpLink[] expected, IpLink[] actual)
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

    private static byte[] CommitAndExtractEvilHopBytes(EvilAsset fixture, GameVersion game, Platform platform)
    {
        var adapter = new EvilHopContainerAdapter();
        var package = ArchiveService.GeneratePackage(platform, game, new DateTime(2004, 5, 1, 0, 0, 0, DateTimeKind.Utc), "parity");
        var container = new ArchiveContainer(game, platform, package, [], [], hipb: new ArchiveHipbMetadata());
        byte[] emptyBytes = adapter.SaveToBytes(container, includeHipb: false);

        using var ms = new MemoryStream(emptyBytes);
        var evilArchive = EvilArchive.Load(ms, Serializer.Create(game, platform));

        using (var session = evilArchive.OpenAssets())
        {
            var layer = session.CreateLayer(LayerType.Default);
            layer.Add(fixture);
            session.Commit();
        }

        var view = evilArchive.ReadAssets();
        Assert.Empty(view.Diagnostics);
        var committed = Assert.Single(view.Layers.SelectMany(l => l.Assets), a => a.Id == fixture.Id);
        return view.GetBytes(committed).ToArray();
    }

    private static byte[] ReloadThroughEvilHopAndVerifyZeroDiagnostics(
        string assetName,
        uint assetId,
        AssetType assetType,
        byte[] payload,
        GameVersion game,
        Platform platform)
    {
        var adapter = new EvilHopContainerAdapter();
        var package = ArchiveService.GeneratePackage(platform, game, new DateTime(2004, 5, 1, 0, 0, 0, DateTimeKind.Utc), "parity");
        var kind = (AssetKind)assetType;
        var record = new AssetRecord
        {
            AssetID = assetId,
            AssetKind = kind,
            Flags = AssetService.AssetFlagsFromAssetType(kind),
            AssetName = assetName,
            AssetFileName = "",
            Checksum = 0,
            Data = payload,
            Game = game,
            Platform = platform,
            Alignment = 0,
            FileOffset = 0,
            FileSize = payload.Length,
            PlusValue = 0
        };

        var container = new ArchiveContainer(
            game,
            platform,
            package,
            [record],
            [new ArchiveLayerEntry { Type = LayerType.Default, AssetIds = [record.AssetID], DebugValue = -1 }],
            hipb: new ArchiveHipbMetadata());

        byte[] archiveBytes = adapter.SaveToBytes(container, includeHipb: false);
        using var readStream = new MemoryStream(archiveBytes);
        var reloadedArchive = EvilArchive.Load(readStream, Serializer.Create(game, platform));
        var view = reloadedArchive.ReadAssets();

        Assert.Empty(view.Diagnostics);
        var reloadedAsset = Assert.Single(view.Layers.SelectMany(l => l.Assets), a => a.Id.Value == assetId);
        Assert.Equal(SupportState.Typed, reloadedAsset.Support);
        return view.GetBytes(reloadedAsset).ToArray();
    }

    private static AssetRecord CreateRecord(
        string assetName,
        uint assetId,
        AssetType assetType,
        byte[] payload,
        GameVersion game,
        Platform platform)
    {
        var kind = (AssetKind)assetType;
        return new AssetRecord
        {
            AssetID = assetId,
            AssetKind = kind,
            Flags = AssetService.AssetFlagsFromAssetType(kind),
            AssetName = assetName,
            AssetFileName = "",
            Checksum = 0,
            Data = payload,
            Game = game,
            Platform = platform,
            Alignment = 0,
            FileOffset = 0,
            FileSize = payload.Length,
            PlusValue = 0
        };
    }

    [Theory]
    [MemberData(nameof(DscoMatrix))]
    public void AssetDSCO_BidirectionalEvilHopParity_ZeroSingleAndMultipleLinks_NonMultipleOf4Tiles(
        GameVersion game,
        Platform platform,
        int linkCount)
    {
        var evilDsco = new DiscoFloorAsset
        {
            Name = $"TEST_DSCO_{game}_{platform}_{linkCount}",
            IsEnabled = true,
            IsPersistent = false,
            VisibleDuringCutscenes = true,
            ReceivesShadows = true,
            Loop = true,
            TransitionDuration = 1.5f,
            StateDuration = 2.25f,
            OffPrefix = "OFF_TILE",
            TransitionPrefix = "TRN_TILE",
            OnPrefix = "ON_TILE"
        };
        evilDsco.CalculateId();

        var state0 = new DiscoFloorAsset.State();
        var state1 = new DiscoFloorAsset.State();
        for (int t = 0; t < 5; t++)
        {
            state0.Tiles.Add((DiscoFloorAsset.TileState)(t % 3));
            state1.Tiles.Add((DiscoFloorAsset.TileState)((t + 1) % 3));
        }
        evilDsco.States.Add(state0);
        evilDsco.States.Add(state1);

        for (int i = 0; i < linkCount; i++)
            evilDsco.Links.Add(CreateEvilLink(i));

        byte[] evilBytes = CommitAndExtractEvilHopBytes(evilDsco, game, platform);
        AssetRecord record = CreateRecord(evilDsco.Name, evilDsco.Id.Value, AssetType.DiscoFloor, evilBytes, game, platform);

        var parsed = Assert.IsType<AssetDSCO>(AssetService.ConvertRecordToAsset(record, testBuild: true, out var error));
        Assert.Equal(ErrorReason.NoError, error.reason);
        Assert.Equal(linkCount, parsed.Links.Length);
        Assert.Equal(5, parsed.AmountOfTiles);
        Assert.Equal("OFF_TILE", parsed.TileName_FirstWhite);
        Assert.Equal("TRN_TILE", parsed.TileName_FirstYellow);
        Assert.Equal("ON_TILE", parsed.TileName_FirstRed);
        Assert.Equal(2, parsed.Patterns.Length);

        byte[] ipBytes = parsed.Serialize(platform.Endianness());
        string? diff = EvilHopCodecParityTests.CompareBytes($"AssetDSCO(links={linkCount})", game, platform, evilBytes, ipBytes);
        Assert.Null(diff);

        byte[] reloadedBytes = ReloadThroughEvilHopAndVerifyZeroDiagnostics(
            evilDsco.Name, evilDsco.Id.Value, AssetType.DiscoFloor, ipBytes, game, platform);
        Assert.Equal(ipBytes, reloadedBytes);
    }

    [Theory]
    [MemberData(nameof(BothPlatforms))]
    public void AssetDSCO_RandomizeDiscoPatternRewrite_PreservesLinksAndEvilHopParity(Platform platform)
    {
        const GameVersion game = GameVersion.BFBB;
        Endianness endianness = platform.Endianness();

        var dsco = new AssetDSCO($"TEST_DSCO_RANDOMIZE_{platform}");
        dsco.SetGame(game);
        dsco.Flags.FlagValueInt = 3;
        dsco.TimeYellow = 1.25f;
        dsco.TimeRed = 2.0f;
        dsco.AmountOfTiles = 5;
        dsco.TileName_FirstWhite = "WHITE_01";
        dsco.TileName_FirstYellow = "YELLOW_01";
        dsco.TileName_FirstRed = "RED_01";
        dsco.Patterns =
        [
            new DiscoPattern(5),
            new DiscoPattern(5)
        ];
        dsco.Links =
        [
            CreateIpLink(game, 0x0001, 0x0002, 0x11223344u, 0x01020304u, 1.5f),
            CreateIpLink(game, 0x0003, 0x0004, 0x55667788u, 0x05060708u, -2.5f)
        ];

        // Mimic RandomizableArchive.RandomizeDisco rewriting Pattern arrays with AmountOfTiles entries.
        dsco.Patterns[0].Pattern =
        [
            DiscoTileState.On,
            DiscoTileState.Off,
            DiscoTileState.Random,
            DiscoTileState.On,
            DiscoTileState.Random
        ];
        dsco.Patterns[1].Pattern =
        [
            DiscoTileState.Random,
            DiscoTileState.On,
            DiscoTileState.Off,
            DiscoTileState.Random,
            DiscoTileState.On
        ];

        byte[] serialized = dsco.Serialize(endianness);
        AssetRecord record = AssetService.BuildAssetRecord(dsco, platform);
        var parsed = Assert.IsType<AssetDSCO>(AssetService.ConvertRecordToAsset(record, testBuild: true, out var error));
        Assert.Equal(ErrorReason.NoError, error.reason);
        Assert.Equal(5, parsed.AmountOfTiles);
        AssertLinksEqual(dsco.Links, parsed.Links);
        Assert.Equal(DiscoTileState.Random, parsed.Patterns[0].Pattern[4]);
        Assert.Equal(DiscoTileState.On, parsed.Patterns[1].Pattern[4]);

        byte[] reserialized = parsed.Serialize(endianness);
        Assert.Equal(serialized, reserialized);

        byte[] reloadedBytes = ReloadThroughEvilHopAndVerifyZeroDiagnostics(
            dsco.assetName, dsco.assetID, AssetType.DiscoFloor, reserialized, game, platform);
        Assert.Equal(reserialized, reloadedBytes);
    }

    [Theory]
    [MemberData(nameof(ParsGamesAndPlatforms))]
    public void AssetPARS_ParFlagsLayoutAndVisibility_MatchesGameVersion(GameVersion game, Platform platform)
    {
        bool expectParFlags = game == GameVersion.Incredibles;
        int expectedBodyBeforeLinks = expectParFlags ? 36 : 32;
        Endianness endianness = platform.Endianness();

        byte[] initialBytes;
        uint assetId = BKDRHash.Calculate($"TEST_PARS_{game}_{platform}");
        using (var writer = EndianIO.CreateWriter(endianness))
        {
            writer.Write(assetId);
            writer.Write((byte)BaseAssetType.ParticleSystem);
            writer.Write((byte)1); // 1 link
            writer.Write((ushort)0x001D);
            writer.Write(2);           // Type
            writer.Write(0x11112222u); // ParticleSystem
            writer.Write(0x33334444u); // Texture
            writer.Write((byte)0x05);  // Flags
            writer.Write((byte)0x02);  // Priority
            writer.Write((short)128);  // MaxParticles
            writer.Write((byte)1);     // RenderFunction
            writer.Write((byte)5);     // RenderSourceBlendMode
            writer.Write((byte)6);     // RenderDestBlendMode
            writer.Write((byte)0);     // cmdCount
            writer.Write(0);           // cmdSize
            if (expectParFlags)
                writer.Write(0x000000A5u); // ParFlags
            CreateIpLink(game, 1, 2, 0x11223344u, 9u, 3.25f).Serialize(LinkType.Normal, writer);
            initialBytes = writer.ToArray();
        }

        Assert.Equal(expectedBodyBeforeLinks + IpLink.sizeOfStruct, initialBytes.Length);

        AssetRecord record = CreateRecord($"TEST_PARS_{game}_{platform}", assetId, AssetType.ParticleSystem, initialBytes, game, platform);
        Assert.IsType<AssetGeneric>(AssetService.ConvertRecordToAsset(record, testBuild: false, out _));

        var host = AssetHost.FromRecord(record, preferEvilHop: true);
        Assert.Null(host.LoadDiagnostic);

        byte[] reserialized = host.ToAssetRecord(game, platform).Data;
        Assert.Equal(initialBytes, reserialized);

        if (AssetSupport.Of(AssetType.ParticleSystem, game) == SupportState.Typed)
        {
            Assert.True(host.IsEvilHopBacked);
            var pars = Assert.IsType<ParticleSystemAsset>(host.EvilHopAsset);
            Assert.Equal(0x11112222u, pars.ParentId.Value);
            Assert.Equal(0x33334444u, pars.TextureId.Value);
            Assert.Single(pars.Links);

            byte[] reloadedBytes = ReloadThroughEvilHopAndVerifyZeroDiagnostics(
                record.AssetName, assetId, AssetType.ParticleSystem, reserialized, game, platform);
            Assert.Equal(reserialized, reloadedBytes);
        }
        else
        {
            Assert.False(host.IsEvilHopBacked);
        }
    }

    [Theory]
    [MemberData(nameof(ParsGamesAndPlatforms))]
    public void ParticleSystem_WithPopulatedCommand_PreservesGameLayoutIncludingTssm(GameVersion game, Platform platform)
    {
        bool expectParFlags = game == GameVersion.Incredibles;
        int expectedBodyBeforeLinks = (expectParFlags ? 36 : 32) + 12; // 12-byte ParticleCommand_Age
        Endianness endianness = platform.Endianness();

        byte[] initialBytes;
        uint assetId = BKDRHash.Calculate($"TEST_PARS_CMD_{game}_{platform}");
        using (var writer = EndianIO.CreateWriter(endianness))
        {
            writer.Write(assetId);
            writer.Write((byte)BaseAssetType.ParticleSystem);
            writer.Write((byte)1); // 1 link
            writer.Write((ushort)0x001D);
            writer.Write(1);           // Type
            writer.Write(0x21000001u); // ParticleSystem
            writer.Write(0x21000002u); // Texture
            writer.Write((byte)0x81);  // Flags
            writer.Write((byte)0x03);  // Priority
            writer.Write((short)64);   // MaxParticles
            writer.Write((byte)0);     // RenderFunction
            writer.Write((byte)4);     // RenderSourceBlendMode
            writer.Write((byte)5);     // RenderDestBlendMode
            writer.Write((byte)1);     // cmdCount
            writer.Write(12);          // cmdSize
            if (expectParFlags)
                writer.Write(0x000000A5u); // ParFlags
            new ParticleCommand_Age { Enabled = true, Mode = 0, AgeRate = 1.5f }.Serialize(writer);
            CreateIpLink(game, 1, 2, 0x11223344u, 9u, 3.25f).Serialize(LinkType.Normal, writer);
            initialBytes = writer.ToArray();
        }

        Assert.Equal(expectedBodyBeforeLinks + IpLink.sizeOfStruct, initialBytes.Length);

        AssetRecord record = CreateRecord($"TEST_PARS_CMD_{game}_{platform}", assetId, AssetType.ParticleSystem, initialBytes, game, platform);
        Assert.IsType<AssetGeneric>(AssetService.ConvertRecordToAsset(record, testBuild: false, out _));

        var host = AssetHost.FromRecord(record, preferEvilHop: true);
        Assert.Null(host.LoadDiagnostic);

        byte[] reserialized = host.ToAssetRecord(game, platform).Data;
        Assert.Equal(initialBytes, reserialized);

        if (AssetSupport.Of(AssetType.ParticleSystem, game) == SupportState.Typed)
        {
            Assert.True(host.IsEvilHopBacked);
            var pars = Assert.IsType<ParticleSystemAsset>(host.EvilHopAsset);
            ParticleCommand[] decoded = EvilHopParticleCommandAdapter.DecodeCommands(
                pars.Physical.CommandData, pars.Physical.CommandCount, game, endianness);
            var ageCmd = Assert.IsType<ParticleCommand_Age>(Assert.Single(decoded));
            Assert.True(ageCmd.Enabled);
            Assert.Equal(1.5f, (float)ageCmd.AgeRate);
            Assert.Equal(pars.Physical.CommandData, EvilHopParticleCommandAdapter.EncodeCommands(decoded, endianness));
            Assert.Single(pars.Links);

            byte[] reloadedBytes = ReloadThroughEvilHopAndVerifyZeroDiagnostics(
                record.AssetName, assetId, AssetType.ParticleSystem, reserialized, game, platform);
            Assert.Equal(reserialized, reloadedBytes);
        }
        else
        {
            Assert.False(host.IsEvilHopBacked);
        }
    }
}
