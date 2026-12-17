using EvilHop.Assets;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using IndustrialPark.Randomizer;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using EvilArchive = EvilHop.Archive;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public sealed class RandomizerEvilHopWave3Tests : IDisposable
{
    private readonly string tempRoot = Path.Combine(Path.GetTempPath(), $"ip_rand_w3_{Guid.NewGuid():N}");

    public RandomizerEvilHopWave3Tests()
    {
        Directory.CreateDirectory(tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(tempRoot))
            Directory.Delete(tempRoot, true);
    }

    [Fact]
    public void Wave3_Bfbb_RandomizeTextures_MakeLevelInvisible_ShuffleLevelModelMaterialColors_RoundTrip()
    {
        var sourcePath = Path.Combine(tempRoot, "jf01.hip");
        var outputPath = Path.Combine(tempRoot, "jf01_out.hip");

        byte[] texDataA = [0x10, 0x20, 0x30, 0x40];
        byte[] texDataB = [0x50, 0x60, 0x70, 0x80];
        byte[] texDataHud1 = [0xAA, 0xBB, 0xCC, 0xDD];
        byte[] texDataHud2 = [0xEE, 0xFF, 0x11, 0x22];

        var texA = new AssetWithData("LEVEL_TEX_A", AssetType.Texture, texDataA);
        var texB = new AssetWithData("LEVEL_TEX_B", AssetType.Texture, texDataB);
        var texHud1 = new AssetWithData("hud_icon_rw3_1", AssetType.Texture, texDataHud1);
        var texHud2 = new AssetWithData("hud_icon_rw3_2", AssetType.Texture, texDataHud2);

        var jspData = BuildSyntheticClumpBytes(new RenderWareFile.Color(10, 20, 30, 200), AtomicFlags.Render);
        var jspAsset = new AssetJSP("LEVEL_JSP_01", AssetType.JSP, jspData);

        WriteSyntheticHip(sourcePath, GameVersion.BFBB, Platform.GameCube, [texA, texB, texHud1, texHud2, jspAsset]);

        var archive = OpenRandomizable(sourcePath, GameVersion.BFBB, Platform.GameCube, 2026);

        // Verify Texture and JSP are EvilHop Payload-backed.
        Assert.Equal(SupportState.Payload, archive.GetAssetHost(texA.assetID).SupportState);
        Assert.Equal(SupportState.Payload, archive.GetAssetHost(jspAsset.assetID).SupportState);

        var settings = new RandomizerSettings();
        settings.SetAllFalse();
        settings.Textures = true;
        settings.Textures_Special = true; // hud=true -> only rw3 textures shuffled
        settings.Colors = true;
        settings.brightColors = true;
        settings.strongColors = false;
        settings.VertexColors = false; // exercises EvilHop Payload material-color branch
        settings.invisibleLevel = true;

        Assert.True(archive.Randomize(settings));
        archive.Save(outputPath);

        using var fs = File.OpenRead(outputPath);
        var evilArchive = EvilArchive.Load(fs, Serializer.Create(GameVersion.BFBB, Platform.GameCube));
        var assets = evilArchive.ReadAssets().Layers.SelectMany(l => l.Assets).ToList();

        // Non-rw3 textures must be untouched when Textures_Special (hud) == true.
        Assert.Equal(texDataA, ReadPayloadBytes(assets.Single(a => a.Id.Value == texA.assetID)));
        Assert.Equal(texDataB, ReadPayloadBytes(assets.Single(a => a.Id.Value == texB.assetID)));

        // rw3 textures must retain the multiset {texDataHud1, texDataHud2}.
        var savedHud1 = ReadPayloadBytes(assets.Single(a => a.Id.Value == texHud1.assetID));
        var savedHud2 = ReadPayloadBytes(assets.Single(a => a.Id.Value == texHud2.assetID));
        Assert.True(
            (savedHud1.SequenceEqual(texDataHud1) && savedHud2.SequenceEqual(texDataHud2)) ||
            (savedHud1.SequenceEqual(texDataHud2) && savedHud2.SequenceEqual(texDataHud1)));

        // JSP RenderWare clump must have AtomicFlags.None and bright material RGB with original alpha 200.
        var savedJspBytes = ReadPayloadBytes(assets.Single(a => a.Id.Value == jspAsset.assetID));
        var sections = ReadFileMethods.ReadRenderWareFile(savedJspBytes);
        var clump = Assert.IsType<Clump_0010>(sections[0]);
        Assert.Equal(AtomicFlags.None, clump.atomicList[0].atomicStruct.flags);
        var matColor = clump.geometryList.geometryList[0].materialList.materialList[0].materialStruct.color;
        Assert.Equal(200, matColor.A);
        Assert.InRange(matColor.R, 127, 255);
        Assert.InRange(matColor.G, 127, 255);
        Assert.InRange(matColor.B, 127, 255);
    }

    [Fact]
    public void Wave3_RandomizeSounds_GcnV1_And_ScoobyBoot_RoundTrip()
    {
        // 1. BFBB GCN V1 SoundInfo + SND + SNDS
        var bfbbPath = Path.Combine(tempRoot, "bb01_snd.hip");
        var bfbbOut = Path.Combine(tempRoot, "bb01_snd_out.hip");

        byte[] sndData1 = [0x01, 0x02, 0x03, 0x04];
        byte[] sndData2 = [0x05, 0x06, 0x07, 0x08];
        byte[] sndsData1 = [0x11, 0x12, 0x13, 0x14];
        byte[] sndsData2 = [0x15, 0x16, 0x17, 0x18];

        var snd1 = new AssetWithData("SFX_ONE", AssetType.Sound, sndData1);
        var snd2 = new AssetWithData("SFX_TWO", AssetType.Sound, sndData2);
        var snds1 = new AssetWithData("STRM_ONE", AssetType.StreamingSound, sndsData1);
        var snds2 = new AssetWithData("STRM_TWO", AssetType.StreamingSound, sndsData2);

        var sndi = new AssetSNDI_GCN_V1("SOUND_INFO")
        {
            Entries_SND =
            [
                new EntrySoundInfo_GCN_V1 { Sound = snd1.assetID, SoundHeader = CreateGcnHeader(22050) },
                new EntrySoundInfo_GCN_V1 { Sound = snd2.assetID, SoundHeader = CreateGcnHeader(44100) }
            ],
            Entries_SNDS =
            [
                new EntrySoundInfo_GCN_V1 { Sound = snds1.assetID, SoundHeader = CreateGcnHeader(32000) },
                new EntrySoundInfo_GCN_V1 { Sound = snds2.assetID, SoundHeader = CreateGcnHeader(48000) }
            ]
        };

        WriteSyntheticHip(bfbbPath, GameVersion.BFBB, Platform.GameCube, [snd1, snd2, snds1, snds2, sndi]);
        var bfbb = OpenRandomizable(bfbbPath, GameVersion.BFBB, Platform.GameCube, 77);

        Assert.Equal(SupportState.Typed, bfbb.GetAssetHost(sndi.assetID).SupportState);
        Assert.Equal(SupportState.Payload, bfbb.GetAssetHost(snd1.assetID).SupportState);
        Assert.True(bfbb.RandomizeSounds(mixTypes: false));
        bfbb.Save(bfbbOut);

        using (var fs = File.OpenRead(bfbbOut))
        {
            var evil = EvilArchive.Load(fs, Serializer.Create(GameVersion.BFBB, Platform.GameCube));
            var assets = evil.ReadAssets().Layers.SelectMany(l => l.Assets).ToList();
            var savedSndi = Assert.Single(assets.OfType<SoundInfoAsset>());
            Assert.Equal([snd1.assetID, snd2.assetID], savedSndi.Effects.Select(e => e.SoundAssetId.Value).ToArray());
            Assert.Equal([snds1.assetID, snds2.assetID], savedSndi.Streams.Select(e => e.SoundAssetId.Value).ToArray());
            var savedSnd1Data = ReadPayloadBytes(assets.Single(a => a.Id.Value == snd1.assetID));
            var savedSnd2Data = ReadPayloadBytes(assets.Single(a => a.Id.Value == snd2.assetID));
            Assert.True(
                (savedSnd1Data.SequenceEqual(sndData1) && savedSnd2Data.SequenceEqual(sndData2)) ||
                (savedSnd1Data.SequenceEqual(sndData2) && savedSnd2Data.SequenceEqual(sndData1)));
        }

        // 2. N100F scoobyBoot=true skips streams containing "thera"
        var scoobyPath = Path.Combine(tempRoot, "sb_boot.hip");
        byte[] theraData = [0x99, 0x88, 0x77, 0x66];
        var thera = new AssetWithData("music_thera_loop", AssetType.StreamingSound, theraData);
        var other1 = new AssetWithData("music_lobby_1", AssetType.StreamingSound, [0x21, 0x22, 0x23, 0x24]);
        var other2 = new AssetWithData("music_lobby_2", AssetType.StreamingSound, [0x31, 0x32, 0x33, 0x34]);
        var scoobySndi = new AssetSNDI_GCN_V1("SB_SNDI")
        {
            Entries_SND = [],
            Entries_SNDS =
            [
                new EntrySoundInfo_GCN_V1 { Sound = thera.assetID, SoundHeader = CreateGcnHeader(22050) },
                new EntrySoundInfo_GCN_V1 { Sound = other1.assetID, SoundHeader = CreateGcnHeader(32000) },
                new EntrySoundInfo_GCN_V1 { Sound = other2.assetID, SoundHeader = CreateGcnHeader(44100) }
            ]
        };

        WriteSyntheticHip(scoobyPath, GameVersion.N100F, Platform.GameCube, [thera, other1, other2, scoobySndi]);
        var scooby = OpenRandomizable(scoobyPath, GameVersion.N100F, Platform.GameCube, 88);
        Assert.True(scooby.RandomizeSounds(mixTypes: false, scoobyBoot: true));

        var theraHost = scooby.GetAssetHost(thera.assetID);
        Assert.True(theraHost.TryGetEvilHopAsset<EvilHop.Assets.PayloadAsset>(out var theraPayload));
        using var theraMs = new MemoryStream();
        theraPayload.SaveTo(theraMs);
        Assert.Equal(theraData, theraMs.ToArray());
    }

    private static byte[] CreateGcnHeader(uint sampleRate)
    {
        // GCN DSP header is 0x60 (96) bytes; sample rate is big-endian uint at offset 0x08.
        var header = new byte[0x60];
        header[8] = (byte)(sampleRate >> 24);
        header[9] = (byte)(sampleRate >> 16);
        header[10] = (byte)(sampleRate >> 8);
        header[11] = (byte)(sampleRate & 0xFF);
        return header;
    }

    private static byte[] BuildSyntheticClumpBytes(RenderWareFile.Color materialColor, AtomicFlags flags)
    {
        var material = new Material_0007(
            materialStruct: new MaterialStruct_0001
            {
                unusedFlags = 0,
                color = materialColor,
                unusedInt2 = 0,
                isTextured = 0,
                ambient = 1f,
                specular = 1f,
                diffuse = 1f
            },
            texture: null,
            materialExtension: new Extension_0003());

        var geometry = new Geometry_000F(
            materialList: new MaterialList_0008([material]),
            geometryStruct: new GeometryStruct_0001
            {
                geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS | GeometryFlags.rpGEOMETRYMODULATEMATERIALCOLOR,
                numTriangles = 0,
                numVertices = 1,
                numMorphTargets = 1,
                ambient = 1f,
                specular = 1f,
                diffuse = 1f,
                triangles = [],
                morphTargets =
                [
                    new MorphTarget
                    {
                        sphereCenter = new Vertex3(0f, 0f, 0f),
                        radius = 1f,
                        hasVertices = 1,
                        hasNormals = 0,
                        vertices = [new Vertex3(0f, 0f, 0f)]
                    }
                ]
            },
            geometryExtension: new Extension_0003());

        var clump = new Clump_0010(
            frameList: new FrameList_000E([new Frame { parentFrame = -1 }], [new Extension_0003()]),
            geometryList: new GeometryList_001A([geometry]),
            atomicList:
            [
                new Atomic_0014
                {
                    atomicStruct = new AtomicStruct_0001(0, 0, flags),
                    atomicExtension = new Extension_0003()
                }
            ],
            clumpExtension: new Extension_0003());

        ReadFileMethods.treatStuffAsByteArray = false;
        return ReadFileMethods.ExportRenderWareFile([clump], new RWVersion(3, 5, 0, 0));
    }

    private static byte[] ReadPayloadBytes(EvilHop.Assets.Asset asset)
    {
        var payload = Assert.IsAssignableFrom<EvilHop.Assets.PayloadAsset>(asset);
        using var ms = new MemoryStream();
        payload.SaveTo(ms);
        return ms.ToArray();
    }

    private RandomizableArchive OpenRandomizable(string path, GameVersion game, Platform platform, int seed)
    {
        return RandomizableArchive.Open(
            path,
            new ArchiveOpenOptions
            {
                Subscriptions = false,
                Host = HeadlessArchiveHost.Instance,
                KnownGame = game,
                KnownPlatform = platform
            },
            new Random(seed),
            tempRoot);
    }

    private static void WriteSyntheticHip(
        string outputPath,
        GameVersion game,
        Platform platform,
        IReadOnlyList<IndustrialPark.Assets.Asset> assets)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath));

        var package = ArchiveService.GeneratePackage(platform, game, new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc), "2025-01-01");
        var records = new List<AssetRecord>(assets.Count);
        foreach (var asset in assets)
        {
            asset.SetGame(game);
            records.Add(AssetService.BuildAssetRecord(asset, platform));
        }

        var layers = LayerService.BuildLayers(assets, game).Select(l => l.ToLayerEntry()).ToList();
        var hipb = new ArchiveHipbMetadata
        {
            HasNoLayers = 0,
            ScoobyPlatform = platform,
            IncrediblesGame = game,
            LayerNames = []
        };

        var container = new ArchiveContainer(game, platform, package, records, layers, hipb);
        new EvilHopContainerAdapter().Save(container, outputPath, includeHipb: true);
    }
}
