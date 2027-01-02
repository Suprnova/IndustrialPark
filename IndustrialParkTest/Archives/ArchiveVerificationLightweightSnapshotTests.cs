using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using RenderWareFile;
using RenderWareFile.Sections;
using RenderWareFile.Textures;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using IndustrialPark.Other;

namespace IndustrialParkTest.Archives;

[Collection("Asset reference display")]
public class ArchiveVerificationLightweightSnapshotTests
{
    private sealed class RecordingProgress : IProgress<OperationProgress>
    {
        public List<OperationProgress> Reports { get; } = [];
        public void Report(OperationProgress value) => Reports.Add(value);
    }

    private static Archive CreateHeadlessArchive()
    {
        var archive = new Archive(
            Platform.GameCube,
            GameVersion.BFBB,
            DateTime.UnixEpoch,
            "VERIFY_TEST",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: HeadlessArchiveHost.Instance);
        archive.AddLayer(LayerType.Default);
        return archive;
    }

    private static AssetRWTX CreateSyntheticTextureAsset(string assetName, int width = 2, int height = 2)
    {
        var rwVersion = new RWVersion(3, 5, 0, 0);
        byte[] pixels = new byte[width * height * 4];
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = unchecked((byte)(i * 29 + 13));

        var native = new TextureNative_0015
        {
            textureNativeStruct = new TextureNativeStruct_0001
            {
                textureName = assetName,
                alphaName = "",
                width = (short)width,
                height = (short)height,
                mipMapCount = 1,
                addressModeU = TextureAddressMode.TEXTUREADDRESSWRAP,
                addressModeV = TextureAddressMode.TEXTUREADDRESSWRAP,
                filterMode = TextureFilterMode.FILTERLINEAR,
                bitDepth = 32,
                platformType = TexturePlatformID.PCD3D8,
                compression = 0,
                hasAlpha = true,
                rasterFormatFlags = TextureRasterFormat.RASTER_C8888,
                type = 4,
                mipMaps = [new MipMapEntry(pixels.Length, pixels)]
            },
            textureNativeExtension = new Extension_0003()
        };

        byte[] txdBytes = ReadFileMethods.ExportRenderWareFile(new TextureDictionary_0016(native), rwVersion);
        return new AssetRWTX(assetName, txdBytes);
    }

    private static byte[] CreateWorldPayloadWithTextureReferences(params string[] textureNames)
    {
        var rwVersion = new RWVersion(3, 5, 0, 0);
        Material_0007[] materials = textureNames
            .Select(name => new Material_0007(
                materialStruct: new MaterialStruct_0001
                {
                    color = new Color(255, 255, 255, 255),
                    isTextured = 1,
                    ambient = 1f,
                    specular = 1f,
                    diffuse = 1f
                },
                texture: new Texture_0006
                {
                    textureStruct = new TextureStruct_0001(),
                    diffuseTextureName = new String_0002(name),
                    alphaTextureName = new String_0002(""),
                    textureExtension = new Extension_0003()
                },
                materialExtension: new Extension_0003()))
            .ToArray();

        var world = new World_000B
        {
            worldStruct = new WorldStruct_0001
            {
                rootIsWorldSector = 1,
                inverseOrigin = new Vertex3(0, 0, 0),
                numTriangles = 0,
                numVertices = 0,
                numPlaneSectors = 0,
                numAtomicSectors = 0,
                colSectorSize = 0,
                worldFlags = (WorldFlags)0,
                boxMaximum = new Vertex3(1, 1, 1),
                boxMinimum = new Vertex3(-1, -1, -1)
            },
            materialList = new MaterialList_0008(materials),
            firstWorldChunk = new AtomicSector_0009
            {
                atomicSectorStruct = new AtomicSectorStruct_0001
                {
                    matListWindowBase = 0,
                    numTriangles = 0,
                    numVertices = 0,
                    boxMaximum = new Vertex3(1, 1, 1),
                    boxMinimum = new Vertex3(-1, -1, -1),
                    collSectorPresent = 0,
                    unused = 0,
                    vertexArray = [],
                    colorArray = [],
                    uvArray = [],
                    triangleArray = []
                },
                atomicSectorExtension = new Extension_0003()
            },
            worldExtension = new Extension_0003()
        };

        return ReadFileMethods.ExportRenderWareFile(world, rwVersion);
    }

    private static ArchiveVerificationSnapshot CaptureBaselineRecordOnlySnapshot(
        Archive archive,
        Func<uint, bool> hasReferencesTo)
    {
        List<AssetHost> orderedHosts = archive.Hosts
            .OrderBy(f => f.AssetName)
            .OrderBy(f => f.AssetType.ToString())
            .ToList();

        var orderedRecords = new List<AssetRecord>(orderedHosts.Count);
        var knownAssetIds = new HashSet<uint>();
        var knownAssetNames = new Dictionary<uint, string>();
        var referencedAssetIds = new HashSet<uint>();

        foreach (AssetHost host in orderedHosts)
        {
            knownAssetIds.Add(host.AssetID);
            knownAssetNames[host.AssetID] = host.AssetName;
            orderedRecords.Add(host.ToAssetRecord(archive.Game, archive.Platform, includePayload: true));

            if (host.AssetType is AssetType.Texture or AssetType.Model or AssetType.BSP or AssetType.JSP)
            {
                if (hasReferencesTo(host.AssetID))
                    referencedAssetIds.Add(host.AssetID);
            }
        }

        return new ArchiveVerificationSnapshot
        {
            Game = archive.Game,
            Platform = archive.Platform,
            FormatProfile = archive.FormatProfile,
            OrderedEntries = null,
            OrderedRecords = orderedRecords,
            KnownAssetIds = knownAssetIds,
            KnownAssetNames = knownAssetNames,
            ReferencedAssetIds = referencedAssetIds
        };
    }

    [Fact]
    public void VerifyArchive_LightweightMediaSnapshot_MatchesBaselineOutputAndProgressByteForByte()
    {
        var archive = CreateHeadlessArchive();
        try
        {
            // Textures: one used, one unused
            var usedTex = CreateSyntheticTextureAsset("USED_TEX.RW3");
            var unusedTex = CreateSyntheticTextureAsset("UNUSED_TEX.RW3");
            archive.AddNewAsset(usedTex, 0);
            archive.AddNewAsset(unusedTex, 0);

            // RenderWare models: valid with found+missing textures, invalid sections, JSP, BSP
            var validModl = new AssetMODL("VALID_MODL", CreateWorldPayloadWithTextureReferences("USED_TEX", "MISSING_TEX_A"))
            {
                assetID = 0x71000001u
            };
            var invalidModl = new AssetMODL("INVALID_MODL", [0xDE, 0xAD, 0xBE, 0xEF])
            {
                assetID = 0x71000002u
            };
            var jspModel = new AssetJSP("LEVEL_JSP", AssetType.JSP, CreateWorldPayloadWithTextureReferences("MISSING_JSP_TEX"))
            {
                assetID = 0x71000003u
            };
            var bspModel = new AssetJSP("LEVEL_BSP", AssetType.BSP, CreateWorldPayloadWithTextureReferences("USED_TEX"))
            {
                assetID = 0x71000004u
            };
            archive.AddNewAsset(validModl, 0);
            archive.AddNewAsset(invalidModl, 0);
            archive.AddNewAsset(jspModel, 0);
            archive.AddNewAsset(bspModel, 0);

            // Exact AssetSound and AssetWithData
            var soundAsset = new AssetSound("LEVEL_SND", AssetType.Sound, GameVersion.BFBB, Platform.GameCube, [1, 2, 3, 4, 5, 6, 7, 8])
            {
                assetID = 0x71000005u
            };
            var withDataAsset = new AssetWithData("RAW_PAYLOAD", AssetType.Sound, GameVersion.BFBB, Platform.GameCube, [9, 10, 11, 12])
            {
                assetID = 0x71000006u
            };
            archive.AddNewAsset(soundAsset, 0);
            archive.AddNewAsset(withDataAsset, 0);

            // AssetGeneric with Data_AsHex referencing one existing ID and one missing ID (GameCube big-endian)
            byte[] genericPayload;
            using (var writer = EndianIO.CreateWriter(Platform.GameCube.Endianness()))
            {
                writer.Write(usedTex.assetID);
                writer.Write(0x71999999u);
                genericPayload = writer.ToArray();
            }
            var genericAsset = new AssetGeneric("GENERIC_REFS", AssetType.RawImage, genericPayload)
            {
                assetID = 0x71000007u
            };
            archive.AddNewAsset(genericAsset, 0);

            // EvilHop asset with broken ModelId and broken Link
            var evilPlat = new PlatformAsset
            {
                Id = new AssetId(0x71000008u),
                Name = "BROKEN_EVIL_PLAT"
            };
            ((IHasModel)evilPlat).ModelId = new AssetId(0x71888888u);
            evilPlat.Links.Add(new EvilHop.Assets.Link
            {
                SourceEvent = 1,
                DestinationEvent = 2,
                DestinationAssetId = new AssetId(0x71777777u)
            });
            archive.AddNewAssetHost(AssetHost.FromEvilHop(evilPlat, GameVersion.BFBB, Platform.GameCube), 0);

            Func<uint, bool> hasRef = id => id == usedTex.assetID || id == bspModel.assetID;

            ArchiveVerificationSnapshot lightweightSnapshot = ArchiveTransformer.CaptureVerificationSnapshot(archive, hasReferencesTo: hasRef);
            ArchiveVerificationSnapshot baselineSnapshot = CaptureBaselineRecordOnlySnapshot(archive, hasRef);

            // Confirm single-pass sort preserves exact order
            Assert.Equal(
                baselineSnapshot.OrderedRecords.Select(r => (r.AssetID, r.AssetType, r.AssetName)).ToArray(),
                lightweightSnapshot.OrderedEntries.Select(e => (e.AssetID, e.AssetType, e.AssetName)).ToArray());

            var lightweightProgress = new RecordingProgress();
            var baselineProgress = new RecordingProgress();

            string actual = ArchiveTransformer.VerifyArchive(lightweightSnapshot, lightweightProgress, TestContext.Current.CancellationToken);
            string expected = ArchiveTransformer.VerifyArchive(baselineSnapshot, baselineProgress, TestContext.Current.CancellationToken);

            Assert.Equal(expected, actual);
            Assert.Equal(
                baselineProgress.Reports.Select(p => (p.Completed, p.Total, p.Status)).ToArray(),
                lightweightProgress.Reports.Select(p => (p.Completed, p.Total, p.Status)).ToArray());

            // Spot-check that every diagnostic category was actually exercised
            Assert.Contains("[Texture] UNUSED_TEX.RW3: Texture appears unused; no references found.", actual, StringComparison.Ordinal);
            Assert.DoesNotContain("[Texture] USED_TEX.RW3: Texture appears unused", actual, StringComparison.Ordinal);
            Assert.Contains("VALID_MODL: Texture MISSING_TEX_A referenced by model was not found.", actual, StringComparison.Ordinal);
            Assert.Contains("INVALID_MODL: Library failed to read model asset.", actual, StringComparison.Ordinal);
            Assert.Contains("LEVEL_JSP: Texture MISSING_JSP_TEX referenced by model was not found.", actual, StringComparison.Ordinal);
            Assert.Contains("0x71999999", actual, StringComparison.Ordinal);
            Assert.Contains("0x71888888", actual, StringComparison.Ordinal);
            Assert.Contains("0x71777777", actual, StringComparison.Ordinal);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void CaptureVerificationSnapshot_MediaHeavyArchive_SkipsMediaPayloads()
    {
        var (archive, _) = BuildMediaHeavyVerificationArchive();
        try
        {
            ArchiveVerificationSnapshot snapshot = ArchiveTransformer.CaptureVerificationSnapshot(archive);
            Assert.Equal(38, snapshot.OrderedEntries.Count);

            // Structural assertions: lightweight media and EvilHop entries carry no serialized byte[] payload
            Assert.Equal(16, snapshot.OrderedEntries.Count(e => e.Kind == VerificationEntryKind.Texture && e.Record == null));
            Assert.Equal(8, snapshot.OrderedEntries.Count(e => e.Kind == VerificationEntryKind.RenderWareModel && e.Record == null));
            Assert.Equal(12, snapshot.OrderedEntries.Count(e => e.Kind == VerificationEntryKind.NoOpPayload && e.Record == null));
            Assert.Equal(1, snapshot.OrderedEntries.Count(e => e.Kind == VerificationEntryKind.EvilHop && e.Record == null));
            Assert.Equal(1, snapshot.OrderedEntries.Count(e => e.Kind == VerificationEntryKind.Record && e.Record?.Data != null));
            Assert.Single(snapshot.OrderedRecords);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void CaptureVerificationSnapshot_MediaHeavyArchive_StaysWithinAllocationBudget()
    {
        var (archive, totalRawMediaPayloadBytes) = BuildMediaHeavyVerificationArchive();
        try
        {
            // Warm up caches/JIT
            ArchiveVerificationSnapshot warmup = ArchiveTransformer.CaptureVerificationSnapshot(archive);
            Assert.Equal(38, warmup.OrderedEntries.Count);

            long before = GC.GetAllocatedBytesForCurrentThread();
            ArchiveVerificationSnapshot snapshot = ArchiveTransformer.CaptureVerificationSnapshot(archive);
            long allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.Equal(38, snapshot.OrderedEntries.Count);

            // Deterministic allocation budget: capture allocations must be strictly below 10% of raw media payload bytes
            long budgetBytes = totalRawMediaPayloadBytes / 10;
            Assert.True(
                allocatedBytes < budgetBytes,
                $"Expected CaptureVerificationSnapshot allocations ({allocatedBytes:N0} B) to be strictly below 10% of raw media payloads ({budgetBytes:N0} B of {totalRawMediaPayloadBytes:N0} B).");
        }
        finally
        {
            archive.Dispose();
        }
    }

    private static (Archive Archive, long TotalRawMediaPayloadBytes) BuildMediaHeavyVerificationArchive()
    {
        var archive = CreateHeadlessArchive();
        long totalRawMediaPayloadBytes = 0;

        // 16 textures x 256x256 RGBA (~256 KB each = ~4 MB)
        for (int i = 0; i < 16; i++)
        {
            AssetRWTX tex = CreateSyntheticTextureAsset($"HEAVY_TEX_{i:D2}.RW3", width: 256, height: 256);
            totalRawMediaPayloadBytes += 256L * 256L * 4L;
            archive.AddNewAsset(tex, 0);
        }

        // 8 models with ~128 KB payload each (~1 MB)
        byte[] validModelBase = CreateWorldPayloadWithTextureReferences("HEAVY_TEX_00");
        for (int i = 0; i < 8; i++)
        {
            byte[] padded = new byte[Math.Max(validModelBase.Length, 128 * 1024)];
            Buffer.BlockCopy(validModelBase, 0, padded, 0, validModelBase.Length);
            var modl = new AssetMODL($"HEAVY_MODL_{i:D2}", padded) { assetID = 0x72000000u + (uint)i };
            // Prime cached metadata as happens during archive load/render
            _ = modl.Textures;
            totalRawMediaPayloadBytes += padded.Length;
            archive.AddNewAsset(modl, 0);
        }

        // 8 sounds x 256 KB (~2 MB)
        for (int i = 0; i < 8; i++)
        {
            byte[] soundBytes = new byte[256 * 1024];
            soundBytes[0] = (byte)(i + 1);
            var snd = new AssetSound($"HEAVY_SND_{i:D2}", AssetType.Sound, GameVersion.BFBB, Platform.GameCube, soundBytes)
            {
                assetID = 0x72001000u + (uint)i
            };
            totalRawMediaPayloadBytes += soundBytes.Length;
            archive.AddNewAsset(snd, 0);
        }

        // 4 AssetWithData x 128 KB (~512 KB)
        for (int i = 0; i < 4; i++)
        {
            byte[] rawBytes = new byte[128 * 1024];
            rawBytes[0] = (byte)(i + 10);
            var raw = new AssetWithData($"HEAVY_RAW_{i:D2}", AssetType.Sound, GameVersion.BFBB, Platform.GameCube, rawBytes)
            {
                assetID = 0x72002000u + (uint)i
            };
            totalRawMediaPayloadBytes += rawBytes.Length;
            archive.AddNewAsset(raw, 0);
        }

        // Plus fallback AssetGeneric and EvilHop asset
        var genericAsset = new AssetGeneric("FALLBACK_GENERIC", AssetType.RawImage, [1, 2, 3, 4])
        {
            assetID = 0x72003001u
        };
        archive.AddNewAsset(genericAsset, 0);

        var evilPlat = new PlatformAsset
        {
            Id = new AssetId(0x72003002u),
            Name = "FALLBACK_PLAT"
        };
        archive.AddNewAssetHost(AssetHost.FromEvilHop(evilPlat, GameVersion.BFBB, Platform.GameCube), 0);

        return (archive, totalRawMediaPayloadBytes);
    }
}
