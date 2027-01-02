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
using System.Numerics;
using Xunit;
using EvilArchive = EvilHop.Archive;

namespace IndustrialParkTest.Randomizer;

[Collection("Asset reference display")]
public sealed class RandomizerMaterialColorTests : IDisposable
{
    private readonly string tempRoot = Path.Combine(Path.GetTempPath(), $"ip_rand_matcolor_{Guid.NewGuid():N}");

    public RandomizerMaterialColorTests()
    {
        Directory.CreateDirectory(tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(tempRoot))
            Directory.Delete(tempRoot, true);
    }

    [Theory]
    [InlineData(true, false, 12345)]
    [InlineData(false, true, 67890)]
    public void ShuffleLevelModelMaterialColors_MatchesReferenceDoubleParseByteForByte_AndPreservesRandomState(
        bool brightColors,
        bool strongColors,
        int seed)
    {
        var sourcePath = Path.Combine(tempRoot, $"equiv_{brightColors}_{strongColors}.hip");
        var outputPath = Path.Combine(tempRoot, $"equiv_{brightColors}_{strongColors}_out.hip");

        byte[] jsp1Bytes = BuildSyntheticClumpBytes(
            [
                [
                    new RenderWareFile.Color(10, 20, 30, 0),
                    new RenderWareFile.Color(40, 50, 60, 127),
                    new RenderWareFile.Color(70, 80, 90, 200)
                ],
                [
                    new RenderWareFile.Color(100, 110, 120, 1),
                    new RenderWareFile.Color(130, 140, 150, 255)
                ]
            ]);
        byte[] jsp2Bytes = BuildSyntheticClumpBytes(
            [
                [
                    new RenderWareFile.Color(15, 25, 35, 64),
                    new RenderWareFile.Color(45, 55, 65, 192)
                ]
            ]);

        var jsp1 = new AssetJSP("LEVEL_JSP_A", AssetType.JSP, jsp1Bytes);
        var jsp2 = new AssetJSP("LEVEL_JSP_B", AssetType.JSP, jsp2Bytes);

        WriteSyntheticHip(sourcePath, GameVersion.BFBB, Platform.GameCube, [jsp1, jsp2]);

        // Run refactored single-parse flow through RandomizableArchive.Randomize.
        var actualRandom = new Random(seed);
        var archive = OpenRandomizable(sourcePath, GameVersion.BFBB, Platform.GameCube, actualRandom);

        // Compute reference double-parse expected bytes in the exact host iteration order.
        var hostIds = archive
            .GetAssetHosts()
            .Where(h => h.AssetType == AssetType.JSP && !h.AssetKind.IsJspInfo)
            .Select(h => h.AssetID)
            .ToList();
        Assert.Equal(2, hostIds.Count);

        var expectedRandom = new Random(seed);
        var expectedById = new Dictionary<uint, byte[]>();
        foreach (var id in hostIds)
        {
            byte[] original = id == jsp1.assetID ? jsp1Bytes : jsp2Bytes;
            expectedById[id] = ReferenceDoubleParseShuffle(original, expectedRandom, brightColors, strongColors);
        }

        var settings = new RandomizerSettings();
        settings.SetAllFalse();
        settings.Colors = true;
        settings.brightColors = brightColors;
        settings.strongColors = strongColors;
        settings.VertexColors = false;

        Assert.True(archive.Randomize(settings));
        archive.Save(outputPath);

        // Verify exact Random state parity.
        for (int i = 0; i < 10; i++)
            Assert.Equal(expectedRandom.Next(), actualRandom.Next());

        // Verify byte-for-byte serialized JSP output parity.
        using var fs = File.OpenRead(outputPath);
        var evilArchive = EvilArchive.Load(fs, Serializer.Create(GameVersion.BFBB, Platform.GameCube));
        var savedAssets = evilArchive.ReadAssets().Layers.SelectMany(l => l.Assets).ToDictionary(a => a.Id.Value);

        Assert.Equal(expectedById[jsp1.assetID], ReadPayloadBytes(savedAssets[jsp1.assetID]));
        Assert.Equal(expectedById[jsp2.assetID], ReadPayloadBytes(savedAssets[jsp2.assetID]));
    }

    [Fact]
    public void ShuffleLevelModelMaterialColors_PreservesAllAlphaChannelsAcrossGeometries()
    {
        var sourcePath = Path.Combine(tempRoot, "alpha.hip");
        var outputPath = Path.Combine(tempRoot, "alpha_out.hip");

        byte[] expectedAlphasGeo0 = [0, 1, 64, 127];
        byte[] expectedAlphasGeo1 = [128, 200, 254, 255];

        byte[] jspBytes = BuildSyntheticClumpBytes(
            [
                expectedAlphasGeo0.Select((a, idx) => new RenderWareFile.Color((byte)(idx * 10), 20, 30, a)).ToArray(),
                expectedAlphasGeo1.Select((a, idx) => new RenderWareFile.Color(40, (byte)(idx * 10), 60, a)).ToArray()
            ]);

        var jsp = new AssetJSP("ALPHA_JSP", AssetType.JSP, jspBytes);
        WriteSyntheticHip(sourcePath, GameVersion.BFBB, Platform.GameCube, [jsp]);

        var archive = OpenRandomizable(sourcePath, GameVersion.BFBB, Platform.GameCube, new Random(42));
        Assert.True(archive.ShuffleLevelModelMaterialColors(brightColors: true, strongColors: false));
        archive.Save(outputPath);

        using var fs = File.OpenRead(outputPath);
        var evilArchive = EvilArchive.Load(fs, Serializer.Create(GameVersion.BFBB, Platform.GameCube));
        var savedJspBytes = ReadPayloadBytes(evilArchive.ReadAssets().Layers.SelectMany(l => l.Assets).Single(a => a.Id.Value == jsp.assetID));

        var clump = Assert.IsType<Clump_0010>(ReadFileMethods.ReadRenderWareFile(savedJspBytes)[0]);
        Assert.Equal(
            expectedAlphasGeo0,
            clump.geometryList.geometryList[0].materialList.materialList.Select(m => m.materialStruct.color.A).ToArray());
        Assert.Equal(
            expectedAlphasGeo1,
            clump.geometryList.geometryList[1].materialList.materialList.Select(m => m.materialStruct.color.A).ToArray());
    }

    [Fact]
    public void ShuffleLevelModelMaterialColors_ZeroMaterialJsp_ConsumesNoRng_AndDoesNotModifyHost()
    {
        var sourcePath = Path.Combine(tempRoot, "zero_mat.hip");

        byte[] emptyGeoClumpBytes = BuildSyntheticClumpBytes([]);
        byte[] zeroMatGeoClumpBytes = BuildSyntheticClumpBytes([[]]);

        var jspEmptyGeo = new AssetJSP("ZERO_GEO_JSP", AssetType.JSP, emptyGeoClumpBytes);
        var jspZeroMat = new AssetJSP("ZERO_MAT_JSP", AssetType.JSP, zeroMatGeoClumpBytes);
        WriteSyntheticHip(sourcePath, GameVersion.BFBB, Platform.GameCube, [jspEmptyGeo, jspZeroMat]);

        const int seed = 999;
        var archiveRandom = new Random(seed);
        var referenceRandom = new Random(seed);
        var archive = OpenRandomizable(sourcePath, GameVersion.BFBB, Platform.GameCube, archiveRandom);

        var emptyGeoHost = archive.GetAssetHost(jspEmptyGeo.assetID);
        var zeroMatHost = archive.GetAssetHost(jspZeroMat.assetID);

        int changedNotifications = 0;
        emptyGeoHost.AssetPropertyChanged += _ => changedNotifications++;
        zeroMatHost.AssetPropertyChanged += _ => changedNotifications++;

        Assert.False(emptyGeoHost.IsEvilHopBacked);
        Assert.False(zeroMatHost.IsEvilHopBacked);
        Assert.True(emptyGeoHost.TryGetPayloadBytes(out byte[] beforeEmptyGeo));
        Assert.True(zeroMatHost.TryGetPayloadBytes(out byte[] beforeZeroMat));

        bool colored = archive.ShuffleLevelModelMaterialColors(brightColors: true, strongColors: false);

        Assert.False(colored);
        Assert.Equal(0, changedNotifications);

        // RNG must not have been consumed at all.
        Assert.Equal(referenceRandom.Next(), archiveRandom.Next());

        // Payloads must remain byte-identical.
        Assert.True(archive.GetAssetHost(jspEmptyGeo.assetID).TryGetPayloadBytes(out byte[] afterEmptyGeo));
        Assert.True(archive.GetAssetHost(jspZeroMat.assetID).TryGetPayloadBytes(out byte[] afterZeroMat));
        Assert.Equal(beforeEmptyGeo, afterEmptyGeo);
        Assert.Equal(beforeZeroMat, afterZeroMat);
    }

    [Fact]
    public void ShuffleLevelModelMaterialColors_MalformedAndEmptyPayloads_DoNotAbortValidHosts_AndResetTreatStuffFlag()
    {
        var sourcePath = Path.Combine(tempRoot, "malformed.hip");
        var outputPath = Path.Combine(tempRoot, "malformed_out.hip");

        byte[] emptyBytes = [];
        byte[] corruptBytes = [0xDE, 0xAD, 0xBE, 0xEF, 0x01, 0x02, 0x03, 0x04];
        byte[] validBytes = BuildSyntheticClumpBytes([[new RenderWareFile.Color(10, 20, 30, 177)]]);

        var emptyJsp = new AssetJSP("EMPTY_JSP", AssetType.JSP, emptyBytes);
        var corruptJsp = new AssetJSP("CORRUPT_JSP", AssetType.JSP, corruptBytes);
        var validJsp = new AssetJSP("VALID_JSP", AssetType.JSP, validBytes);

        WriteSyntheticHip(sourcePath, GameVersion.BFBB, Platform.GameCube, [emptyJsp, corruptJsp, validJsp]);

        var archive = OpenRandomizable(sourcePath, GameVersion.BFBB, Platform.GameCube, new Random(77));

        bool colored = archive.ShuffleLevelModelMaterialColors(brightColors: true, strongColors: false);

        Assert.True(colored);
        Assert.False(ReadFileMethods.treatStuffAsByteArray);

        archive.Save(outputPath);

        using var fs = File.OpenRead(outputPath);
        var evilArchive = EvilArchive.Load(fs, Serializer.Create(GameVersion.BFBB, Platform.GameCube));
        var savedAssets = evilArchive.ReadAssets().Layers.SelectMany(l => l.Assets).ToDictionary(a => a.Id.Value);

        Assert.IsType<EmptyAsset>(savedAssets[emptyJsp.assetID]);
        Assert.Equal(corruptBytes, ReadPayloadBytes(savedAssets[corruptJsp.assetID]));

        // Empty payload safely returns false with null output; corrupt payload throws and resets treatStuffAsByteArray.
        Assert.False(
            RandomizableArchive.TryApplyMaterialColorsToRwModel(
                Array.Empty<byte>(),
                () => new Vector3(1f, 1f, 1f),
                out var emptyUpdated));
        Assert.Null(emptyUpdated);
        Assert.False(ReadFileMethods.treatStuffAsByteArray);

        Assert.ThrowsAny<Exception>(() =>
            RandomizableArchive.TryApplyMaterialColorsToRwModel(
                corruptBytes,
                () => new Vector3(1f, 1f, 1f),
                out _));
        Assert.False(ReadFileMethods.treatStuffAsByteArray);

        var validSavedBytes = ReadPayloadBytes(savedAssets[validJsp.assetID]);
        Assert.NotEqual(validBytes, validSavedBytes);
        var clump = Assert.IsType<Clump_0010>(ReadFileMethods.ReadRenderWareFile(validSavedBytes)[0]);
        var matColor = clump.geometryList.geometryList[0].materialList.materialList[0].materialStruct.color;
        Assert.Equal(177, matColor.A);
        Assert.InRange(matColor.R, 127, 255);
        Assert.InRange(matColor.G, 127, 255);
        Assert.InRange(matColor.B, 127, 255);
    }

    [Fact]
    public void TryApplyMaterialColorsToRwModel_ParsesEachJspExactlyOnce()
    {
        byte[] jspWithMaterials = BuildSyntheticClumpBytes(
            [
                [
                    new RenderWareFile.Color(10, 20, 30, 111),
                    new RenderWareFile.Color(40, 50, 60, 222)
                ]
            ]);
        byte[] jspWithoutMaterials = BuildSyntheticClumpBytes([[]]);

        // 1. Direct parse-count invariant for material-bearing JSP.
        int parseCountWithMaterials = 0;
        int rngCallsWithMaterials = 0;
        var rng1 = new Random(100);
        bool modified = RandomizableArchive.TryApplyMaterialColorsToRwModel(
            jspWithMaterials,
            () =>
            {
                rngCallsWithMaterials++;
                return ReferenceGetRandomColorVector(rng1, brightColors: true, strongColors: false);
            },
            data =>
            {
                parseCountWithMaterials++;
                return ParseModelSections(data);
            },
            out var updatedBytes);

        Assert.True(modified);
        Assert.NotNull(updatedBytes);
        Assert.Equal(1, parseCountWithMaterials);
        Assert.Equal(2, rngCallsWithMaterials);

        // 2. Direct parse-count invariant for zero-material JSP.
        int parseCountZeroMaterials = 0;
        int rngCallsZeroMaterials = 0;
        bool modifiedZero = RandomizableArchive.TryApplyMaterialColorsToRwModel(
            jspWithoutMaterials,
            () =>
            {
                rngCallsZeroMaterials++;
                return new Vector3(1f, 1f, 1f);
            },
            data =>
            {
                parseCountZeroMaterials++;
                return ParseModelSections(data);
            },
            out var updatedZeroBytes);

        Assert.False(modifiedZero);
        Assert.Null(updatedZeroBytes);
        Assert.Equal(1, parseCountZeroMaterials);
        Assert.Equal(0, rngCallsZeroMaterials);

        // 3. Byte-exact parity against double-parse reference on a multi-geometry JSP.
        byte[] largeJsp = BuildLargeSyntheticClumpBytes(geometryCount: 25, materialsPerGeometry: 4, verticesPerGeometry: 128, trianglesPerGeometry: 200);
        var singleRng = new Random(31415);
        bool singleResult = RandomizableArchive.TryApplyMaterialColorsToRwModel(
            largeJsp,
            () => ReferenceGetRandomColorVector(singleRng, brightColors: true, strongColors: false),
            out var singleBytes);
        var doubleRng = new Random(31415);
        byte[] doubleBytes = ReferenceDoubleParseShuffle(largeJsp, doubleRng, brightColors: true, strongColors: false);

        Assert.True(singleResult);
        Assert.Equal(doubleBytes, singleBytes);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void TryApplyMaterialColorsToRwModel_AllocatesLessThanDoubleParse()
    {
        // Allocation invariant: single-parse allocates strictly fewer bytes than double-parse on a multi-geometry JSP.
        byte[] largeJsp = BuildLargeSyntheticClumpBytes(geometryCount: 25, materialsPerGeometry: 4, verticesPerGeometry: 128, trianglesPerGeometry: 200);

        // Warmup JIT.
        RandomizableArchive.TryApplyMaterialColorsToRwModel(
            largeJsp,
            () => ReferenceGetRandomColorVector(new Random(1), true, false),
            out _);
        ReferenceDoubleParseShuffle(largeJsp, new Random(1), true, false);

        var singleRng = new Random(31415);
        long singleStart = GC.GetAllocatedBytesForCurrentThread();
        bool singleResult = RandomizableArchive.TryApplyMaterialColorsToRwModel(
            largeJsp,
            () => ReferenceGetRandomColorVector(singleRng, brightColors: true, strongColors: false),
            out var singleBytes);
        long singleAllocated = GC.GetAllocatedBytesForCurrentThread() - singleStart;

        var doubleRng = new Random(31415);
        long doubleStart = GC.GetAllocatedBytesForCurrentThread();
        byte[] doubleBytes = ReferenceDoubleParseShuffle(largeJsp, doubleRng, brightColors: true, strongColors: false);
        long doubleAllocated = GC.GetAllocatedBytesForCurrentThread() - doubleStart;

        Assert.True(singleResult);
        Assert.Equal(doubleBytes, singleBytes);
        Assert.True(
            singleAllocated < doubleAllocated,
            $"Expected single-parse allocations ({singleAllocated} B) to be strictly less than double-parse ({doubleAllocated} B).");
    }

    private static (RWSection[] Sections, int RenderWareVersion) ParseModelSections(byte[] data)
    {
        RWSection[] sections = RenderWareModelSectionUtility.ReadSections(data, out int renderWareVersion, treatStuffAsByteArray: true);
        return (sections, renderWareVersion);
    }

    private static byte[] ExportModelSections(RWSection[] sections, int renderWareVersion) =>
        RenderWareModelSectionUtility.ExportSections(sections, renderWareVersion, treatStuffAsByteArray: true);

    private static byte[] ReferenceDoubleParseShuffle(byte[] data, Random rng, bool brightColors, bool strongColors)
    {
        const float max = 255f;

        var colors = new List<RenderWareFile.Color>();
        var (firstSections, _) = ParseModelSections(data);
        foreach (RWSection rws in firstSections)
            if (rws is Clump_0010 clump)
                foreach (Geometry_000F geo in clump.geometryList.geometryList)
                    foreach (Material_0007 mat in geo.materialList.materialList)
                        colors.Add(mat.materialStruct.color);

        var colorArray = colors.ToArray();
        if (colorArray.Length == 0)
            return data;

        for (int i = 0; i < colorArray.Length; i++)
        {
            var color = ReferenceGetRandomColorVector(rng, brightColors, strongColors);
            colorArray[i] = new RenderWareFile.Color(
                (byte)(color.X * max),
                (byte)(color.Y * max),
                (byte)(color.Z * max),
                colorArray[i].A);
        }

        int idx = 0;
        var (secondSections, renderWareVersion) = ParseModelSections(data);
        foreach (RWSection rws in secondSections)
            if (rws is Clump_0010 clump)
                foreach (Geometry_000F geo in clump.geometryList.geometryList)
                    foreach (Material_0007 mat in geo.materialList.materialList)
                    {
                        if (idx >= colorArray.Length)
                            continue;

                        mat.materialStruct.color = colorArray[idx];
                        idx++;
                    }

        return ExportModelSections(secondSections, renderWareVersion);
    }

    private static Vector3 ReferenceGetRandomColorVector(Random rng, bool brightColors, bool strongColors)
    {
        float NextRandomFloat(float min, float max) => min + (max - min) * (float)rng.NextDouble();
        float ClampFloat(float value, float min = 0f, float max = 1f) => value < min ? min : (value > max ? max : value);

        float colorMin = brightColors ? 0.5f : 0f;
        float colorMax = 1f;

        var v = new Vector3(
            NextRandomFloat(colorMin, colorMax),
            NextRandomFloat(colorMin, colorMax),
            NextRandomFloat(colorMin, colorMax));

        if (strongColors)
        {
            float strongFactor = brightColors ? 0.4f : 0.7f;
            float doublestrongFactor = 2 * strongFactor;

            v -= new Vector3(strongFactor);

            int strongColor = rng.Next(0, 6);
            switch (strongColor)
            {
                case 0: v.X += doublestrongFactor; break;
                case 1: v.Y += doublestrongFactor; break;
                case 2: v.Z += doublestrongFactor; break;
                case 3: v.X += doublestrongFactor; v.Y += doublestrongFactor; break;
                case 4: v.X += doublestrongFactor; v.Z += doublestrongFactor; break;
                case 5: v.Y += doublestrongFactor; v.Z += doublestrongFactor; break;
            }
        }

        return new Vector3(ClampFloat(v.X), ClampFloat(v.Y), ClampFloat(v.Z));
    }

    private static byte[] BuildSyntheticClumpBytes(RenderWareFile.Color[][] geometryMaterials)
    {
        var geometries = new Geometry_000F[geometryMaterials.Length];
        var atomics = new Atomic_0014[geometryMaterials.Length];

        for (int g = 0; g < geometryMaterials.Length; g++)
        {
            var materials = geometryMaterials[g]
                .Select(c => new Material_0007(
                    materialStruct: new MaterialStruct_0001
                    {
                        unusedFlags = 0,
                        color = c,
                        unusedInt2 = 0,
                        isTextured = 0,
                        ambient = 1f,
                        specular = 0f,
                        diffuse = 1f
                    },
                    texture: null,
                    materialExtension: new Extension_0003()))
                .ToArray();

            geometries[g] = new Geometry_000F(
                materialList: new MaterialList_0008(materials),
                geometryStruct: new GeometryStruct_0001
                {
                    geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS,
                    numTriangles = 1,
                    numVertices = 3,
                    numMorphTargets = 1,
                    ambient = 1f,
                    specular = 0f,
                    diffuse = 1f,
                    triangles = [new Triangle { vertex1 = 0, vertex2 = 1, vertex3 = 2, materialIndex = 0 }],
                    morphTargets =
                    [
                        new MorphTarget
                        {
                            sphereCenter = new Vertex3(0f, 0f, 0f),
                            radius = 1f,
                            hasVertices = 1,
                            hasNormals = 0,
                            vertices =
                            [
                                new Vertex3(0f, 0f, 0f),
                                new Vertex3(1f, 0f, 0f),
                                new Vertex3(0f, 1f, 0f)
                            ]
                        }
                    ]
                },
                geometryExtension: new Extension_0003());

            atomics[g] = new Atomic_0014
            {
                atomicStruct = new AtomicStruct_0001(0, g, AtomicFlags.Render),
                atomicExtension = new Extension_0003()
            };
        }

        var clump = new Clump_0010(
            frameList: new FrameList_000E([new Frame { parentFrame = -1 }], [new Extension_0003()]),
            geometryList: new GeometryList_001A(geometries),
            atomicList: atomics,
            clumpExtension: new Extension_0003());

        return RenderWareModelSectionUtility.ExportSections([clump], new RWVersion(3, 5, 0, 0), treatStuffAsByteArray: false);
    }

    private static byte[] BuildLargeSyntheticClumpBytes(
        int geometryCount,
        int materialsPerGeometry,
        int verticesPerGeometry,
        int trianglesPerGeometry)
    {
        var geometries = new Geometry_000F[geometryCount];
        var atomics = new Atomic_0014[geometryCount];

        for (int g = 0; g < geometryCount; g++)
        {
            var materials = new Material_0007[materialsPerGeometry];
            for (int m = 0; m < materialsPerGeometry; m++)
            {
                materials[m] = new Material_0007(
                    materialStruct: new MaterialStruct_0001
                    {
                        unusedFlags = 0,
                        color = new RenderWareFile.Color(100, 150, 200, (byte)(200 + (m % 55))),
                        unusedInt2 = 0,
                        isTextured = 0,
                        ambient = 1f,
                        specular = 0f,
                        diffuse = 1f
                    },
                    texture: null,
                    materialExtension: new Extension_0003());
            }

            var vertices = new Vertex3[verticesPerGeometry];
            for (int v = 0; v < verticesPerGeometry; v++)
                vertices[v] = new Vertex3(v * 0.1f, g * 0.5f, (v % 16) * 0.25f);

            var triangles = new Triangle[trianglesPerGeometry];
            for (int t = 0; t < trianglesPerGeometry; t++)
            {
                triangles[t] = new Triangle
                {
                    vertex1 = (ushort)(t % verticesPerGeometry),
                    vertex2 = (ushort)((t + 1) % verticesPerGeometry),
                    vertex3 = (ushort)((t + 2) % verticesPerGeometry),
                    materialIndex = (ushort)(t % materialsPerGeometry)
                };
            }

            geometries[g] = new Geometry_000F(
                materialList: new MaterialList_0008(materials),
                geometryStruct: new GeometryStruct_0001
                {
                    geometryFlags = GeometryFlags.rpGEOMETRYPOSITIONS,
                    numTriangles = trianglesPerGeometry,
                    numVertices = verticesPerGeometry,
                    numMorphTargets = 1,
                    ambient = 1f,
                    specular = 0f,
                    diffuse = 1f,
                    triangles = triangles,
                    morphTargets =
                    [
                        new MorphTarget
                        {
                            sphereCenter = new Vertex3(0f, 0f, 0f),
                            radius = 10f,
                            hasVertices = 1,
                            hasNormals = 0,
                            vertices = vertices
                        }
                    ]
                },
                geometryExtension: new Extension_0003());

            atomics[g] = new Atomic_0014
            {
                atomicStruct = new AtomicStruct_0001(0, g, AtomicFlags.Render),
                atomicExtension = new Extension_0003()
            };
        }

        var clump = new Clump_0010(
            frameList: new FrameList_000E([new Frame { parentFrame = -1 }], [new Extension_0003()]),
            geometryList: new GeometryList_001A(geometries),
            atomicList: atomics,
            clumpExtension: new Extension_0003());

        return RenderWareModelSectionUtility.ExportSections([clump], new RWVersion(3, 5, 0, 0), treatStuffAsByteArray: false);
    }

    private static byte[] ReadPayloadBytes(EvilHop.Assets.Asset asset)
    {
        var payload = Assert.IsAssignableFrom<PayloadAsset>(asset);
        using var ms = new MemoryStream();
        payload.SaveTo(ms);
        return ms.ToArray();
    }

    private static void WriteSyntheticHip(
        string filePath,
        GameVersion game,
        Platform platform,
        IReadOnlyList<IndustrialPark.Assets.Asset> assets)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(filePath));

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
        new EvilHopContainerAdapter().Save(container, filePath, includeHipb: true);
    }

    private RandomizableArchive OpenRandomizable(string path, GameVersion game, Platform platform, Random rng) =>
        RandomizableArchive.Open(
            path,
            new ArchiveOpenOptions
            {
                Subscriptions = false,
                Host = HeadlessArchiveHost.Instance,
                KnownGame = game,
                KnownPlatform = platform
            },
            rng,
            tempRoot);
}
