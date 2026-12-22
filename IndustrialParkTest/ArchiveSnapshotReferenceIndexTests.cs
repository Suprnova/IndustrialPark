using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using RenderWareFile.Sections;
using RenderWareFile.Textures;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using IpAsset = IndustrialPark.Assets.Asset;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public class ArchiveSnapshotReferenceIndexTests
{
    private sealed class MultiArchiveWorkspaceHost : IArchiveWorkspaceHost
    {
        private readonly List<Archive> openArchives = [];

        public int OpenArchivesEnumerationCount { get; private set; }

        public void Register(Archive archive) => openArchives.Add(archive);

        public IEnumerable<Archive> OpenArchives => EnumerateOpenArchives();

        private IEnumerable<Archive> EnumerateOpenArchives()
        {
            OpenArchivesEnumerationCount++;
            foreach (var archive in openArchives)
                yield return archive;
        }

        public Archive FindArchiveContainingAsset(uint assetID) =>
            openArchives.FirstOrDefault(a => a.ContainsAsset(assetID));

        public Archive FindArchiveContainingAsset(IpAsset asset) =>
            asset == null ? null : openArchives.FirstOrDefault(a => a.ContainsAsset(asset.assetID));

        public void CloseAssetEditor(IpAsset asset) { }

        public void CloseAssetEditor(AssetHost host) { }

        public void RegisterArchiveSubscriptions(Archive archive) { }
    }

    private static Archive CreateHeadlessArchive(IArchiveHost host)
    {
        var archive = new Archive(
            Platform.GameCube,
            GameVersion.BFBB,
            DateTime.UnixEpoch,
            "TEST",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: host);
        archive.AddLayer(LayerType.Default);
        return archive;
    }

    private static AssetRWTX CreateSyntheticTextureAsset(string assetName, int width = 2, int height = 2)
    {
        var rwVersion = new RWVersion(3, 5, 0, 0);
        byte[] pixels = new byte[width * height * 4];
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = unchecked((byte)(i * 31 + 7));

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

    private static byte[] CreateWorldPayloadWithTextureReference(string textureName)
    {
        var rwVersion = new RWVersion(3, 5, 0, 0);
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
            materialList = new MaterialList_0008(
            [
                new Material_0007(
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
                        diffuseTextureName = new String_0002(textureName),
                        alphaTextureName = new String_0002(""),
                        textureExtension = new Extension_0003()
                    },
                    materialExtension: new Extension_0003())
            ]),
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

    private static AssetCSN CreateSyntheticCutscene(uint referencedExternalId, uint embeddedId)
    {
        byte[] embeddedBytes = [0x11, 0x22, 0x33, 0x44];
        byte[] data = new byte[0x1000];
        using (var ms = new MemoryStream(data))
        using (var bw = new BinaryWriter(ms))
        {
            bw.Write(new byte[] { (byte)'C', (byte)'T', (byte)'S', (byte)'N' });
            bw.Write(0x71000001u); // embeddedAssetID
            bw.Write(2u); // numData
            bw.Write(0u); // numTime
            bw.Write(0u); // maxModel
            bw.Write(0u); // maxBufEven
            bw.Write(0u); // maxBufOdd
            // headerSize - (numData*16 + numTime*4 + visSize*4 + breakCount*8 + 4) == 0x50
            bw.Write(0x50u + 2u * 16u + 4u);
            bw.Write(0u); // visCount
            bw.Write(0u); // visSize
            bw.Write(0u); // breakCount
            bw.Write(0u); // pad

            // 1 AudioTrackV1 (0x20 bytes)
            bw.Write(new byte[0x20]);

            // Entry 0: external reference (chunkSize == 0 && fileOffset == 0) -> HasReference == true
            bw.Write((uint)CutsceneDataType.Model);
            bw.Write(referencedExternalId);
            bw.Write(0u);
            bw.Write(0u);

            // Entry 1: embedded data (chunkSize > 0 && fileOffset > 0) -> HasReference == false
            bw.Write((uint)CutsceneDataType.Model);
            bw.Write(embeddedId);
            bw.Write((uint)embeddedBytes.Length);
            bw.Write(0x0800u);

            // total file size
            bw.Write((uint)data.Length);

            ms.Position = 0x0800;
            bw.Write(embeddedBytes);
        }

        var record = new AssetRecord
        {
            AssetID = 0x71000001u,
            AssetKind = new AssetKind(AssetType.Cutscene),
            Flags = AssetFlags.SourceFile,
            AssetName = "TEST_CSN",
            Data = data,
            Game = GameVersion.BFBB,
            Platform = Platform.Xbox,
            FileSize = data.Length
        };

        IpAsset asset = AssetService.ConvertRecordToAsset(record, testBuild: false, out var error);
        Assert.Equal(ErrorReason.NoError, error.reason);
        var csn = Assert.IsType<AssetCSN>(asset);
        csn.CutsceneData[1].chunkSize = (uint)embeddedBytes.Length;
        csn.CutsceneData[1].fileOffset = 0x0800u;
        return csn;
    }

    private static AssetANIM_V1 CreateSyntheticAnimV1()
    {
        byte[] data;
        using (var ms = new MemoryStream())
        using (var bw = new BinaryWriter(ms))
        {
            bw.Write(new byte[] { (byte)'S', (byte)'K', (byte)'B', (byte)'1' });
            bw.Write(0u); // Flags
            bw.Write((ushort)1); // BoneCount
            bw.Write((ushort)1); // timeCount
            bw.Write(1); // keyCount
            bw.Write(1.0f); // ScaleX
            bw.Write(1.0f); // ScaleY
            bw.Write(1.0f); // ScaleZ
            // 1 KeyFrame (16 bytes)
            bw.Write((ushort)0);
            bw.Write((short)0);
            bw.Write((short)0);
            bw.Write((short)0);
            bw.Write((short)0);
            bw.Write((short)0);
            bw.Write((short)0);
            bw.Write((short)0);
            // 1 Time (4 bytes)
            bw.Write(0.0f);
            data = ms.ToArray();
        }

        var record = new AssetRecord
        {
            AssetID = 0x72000001u,
            AssetKind = new AssetKind(AssetType.Animation),
            Flags = AssetFlags.SourceFile,
            AssetName = "TEST_ANIM_V1",
            Data = data,
            Game = GameVersion.BFBB,
            Platform = Platform.Xbox,
            FileSize = data.Length
        };

        using var reader = EndianIO.CreateReader(data, Endianness.Little);
        return new AssetANIM_V1(record, reader);
    }

    private static (Archive Archive, MultiArchiveWorkspaceHost Workspace) BuildSyntheticArchive(int totalHosts)
    {
        int modelCount = totalHosts / 5;
        int textureCount = totalHosts / 5;
        int platformCount = totalHosts - modelCount - textureCount;

        var workspace = new MultiArchiveWorkspaceHost();
        var host = new HeadlessArchiveHost(workspace: workspace);
        var archive = CreateHeadlessArchive(host);
        workspace.Register(archive);

        byte[] mediaPayload = new byte[4096];
        for (int i = 0; i < mediaPayload.Length; i++)
            mediaPayload[i] = unchecked((byte)(i * 31 + 7));

        uint[] modelIds = new uint[modelCount];
        for (int i = 0; i < modelCount; i++)
        {
            var modl = new AssetMODL($"SYNTH_MODL_{i:D4}", (byte[])mediaPayload.Clone())
            {
                assetID = 0x10000001u + (uint)i
            };
            modelIds[i] = modl.assetID;
            archive.AddNewAsset(modl, 0);
        }

        uint[] textureIds = new uint[textureCount];
        for (int i = 0; i < textureCount; i++)
        {
            var rwtx = CreateSyntheticTextureAsset($"SYNTH_RWTX_{i:D4}", width: 32, height: 32);
            rwtx.assetID = 0x20000001u + (uint)i;
            textureIds[i] = rwtx.assetID;
            archive.AddNewAsset(rwtx, 0);
        }

        for (int i = 0; i < platformCount; i++)
        {
            uint linkedModel = modelIds[i % (modelCount / 2)];
            uint linkedTex = textureIds[i % (textureCount / 2)];
            var plat = new PlatformAsset
            {
                Id = new AssetId(0x30000001u + (uint)i),
                Name = $"SYNTH_PLAT_{i:D4}"
            };
            ((IHasModel)plat).ModelId = new AssetId(linkedModel);
            plat.Links.Add(new EvilHop.Assets.Link
            {
                SourceEvent = 1,
                DestinationEvent = 2,
                DestinationAssetId = new AssetId(linkedModel)
            });
            plat.Links.Add(new EvilHop.Assets.Link
            {
                SourceEvent = 3,
                DestinationEvent = 4,
                DestinationAssetId = new AssetId(linkedTex)
            });
            archive.AddNewAssetHost(AssetHost.FromEvilHop(plat, GameVersion.BFBB, Platform.GameCube), 0);
        }

        return (archive, workspace);
    }

    private static long MeasureMedianAllocatedBytes(Action action, int trials = 5)
    {
        // Warmup
        action();

        long[] samples = new long[trials];
        for (int i = 0; i < trials; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            action();
            long after = GC.GetAllocatedBytesForCurrentThread();
            samples[i] = after - before;
        }

        Array.Sort(samples);
        return samples[trials / 2];
    }

    [Fact]
    public void SnapshotReferenceIndex_MatchesHasWhoTargetsAcrossMediaTypesCrossArchiveAndLegacyOverrides()
    {
        var workspace = new MultiArchiveWorkspaceHost();
        var archiveHost = new HeadlessArchiveHost(workspace: workspace);
        var targetArchive = CreateHeadlessArchive(archiveHost);
        var otherArchive = CreateHeadlessArchive(archiveHost);
        workspace.Register(targetArchive);
        workspace.Register(otherArchive);

        try
        {
            // Media hosts in targetArchive
            var localPlatModel = new AssetMODL("LOCAL_PLAT_MODEL", []) { assetID = 0x01000001u };
            var crossPlatModel = new AssetMODL("CROSS_PLAT_MODEL", []) { assetID = 0x01000002u };
            var csnRefModel = new AssetMODL("CSN_REF_MODEL", []) { assetID = 0x01000003u };
            var csnEmbeddedOnlyModel = new AssetMODL("CSN_EMBEDDED_ONLY_MODEL", []) { assetID = 0x01000004u };
            var dscoRefModel = new AssetMODL("DISCO_TILE_WHITE", []);
            var textRefModel = new AssetMODL("TEXT_INSERT_TARGET", []);
            var unusedModel = new AssetMODL("UNUSED_MODEL", []) { assetID = 0x01000099u };

            var crdtTexRef = CreateSyntheticTextureAsset("CRDT_TEX_REF");
            crdtTexRef.assetID = 0x02000001u;
            var crdtTextboxOnlyTex = CreateSyntheticTextureAsset("CRDT_TEXTBOX_ONLY_TEX");
            crdtTextboxOnlyTex.assetID = 0x02000002u;
            var rwModelTexRef = CreateSyntheticTextureAsset("rw_model_tex.RW3");
            var unusedTex = CreateSyntheticTextureAsset("UNUSED_TEX");
            unusedTex.assetID = 0x02000099u;

            var usedBsp = new AssetJSP("USED_BSP", AssetType.BSP, []) { assetID = 0x03000001u };
            var unusedBsp = new AssetJSP("UNUSED_BSP", AssetType.BSP, []) { assetID = 0x03000099u };

            var usedJsp = new AssetJSP("USED_JSP", AssetType.JSP, []) { assetID = 0x04000001u };
            var unusedJsp = new AssetJSP("UNUSED_JSP", AssetType.JSP, []) { assetID = 0x04000099u };

            IpAsset[] mediaAssets =
            [
                localPlatModel, crossPlatModel, csnRefModel, csnEmbeddedOnlyModel,
                dscoRefModel, textRefModel, unusedModel,
                crdtTexRef, crdtTextboxOnlyTex, rwModelTexRef, unusedTex,
                usedBsp, unusedBsp, usedJsp, unusedJsp
            ];

            foreach (var asset in mediaAssets)
                targetArchive.AddNewAsset(asset, 0);

            // Local EvilHop reference
            var localPlat = new PlatformAsset
            {
                Id = new AssetId(0x50000001u),
                Name = "LOCAL_PLAT"
            };
            ((IHasModel)localPlat).ModelId = new AssetId(localPlatModel.assetID);
            targetArchive.AddNewAssetHost(AssetHost.FromEvilHop(localPlat, GameVersion.BFBB, Platform.GameCube), 0);

            // Cross-archive EvilHop reference (model + BSP link)
            var crossPlat = new PlatformAsset
            {
                Id = new AssetId(0x50000002u),
                Name = "CROSS_PLAT"
            };
            ((IHasModel)crossPlat).ModelId = new AssetId(crossPlatModel.assetID);
            crossPlat.Links.Add(new EvilHop.Assets.Link
            {
                SourceEvent = 1,
                DestinationEvent = 2,
                DestinationAssetId = new AssetId(usedBsp.assetID)
            });
            otherArchive.AddNewAssetHost(AssetHost.FromEvilHop(crossPlat, GameVersion.BFBB, Platform.GameCube), 0);

            // Legacy override: AssetCRDT (Texture preset positive, Textbox preset negative)
            var crdt = new AssetCRDT("TEST_CRDT", GameVersion.BFBB)
            {
                Sections =
                [
                    new CreditsEntry
                    {
                        Presets =
                        [
                            new CreditsPreset
                            {
                                PresetType = PresetType.Texture,
                                TextStyle_TextureFront = new CreditsTextBox_Texture { TextureAssetID = crdtTexRef.assetID }
                            },
                            new CreditsPreset
                            {
                                PresetType = PresetType.Textbox,
                                TextStyle_TextureFront = new CreditsTextBox_Texture { TextureAssetID = crdtTextboxOnlyTex.assetID }
                            }
                        ]
                    }
                ]
            };
            otherArchive.AddNewAssetHost(AssetHost.FromLegacy(crdt, Platform.GameCube), 0);

            // Legacy override: AssetCSN (external positive, embedded negative)
            var csn = CreateSyntheticCutscene(csnRefModel.assetID, csnEmbeddedOnlyModel.assetID);
            otherArchive.AddNewAssetHost(AssetHost.FromLegacy(csn, Platform.GameCube), 0);

            // Legacy override: AssetJSP_INFO
            var jspInfo = new AssetJSP_INFO("TEST_JSP_INFO", GameVersion.BFBB, Platform.GameCube)
            {
                JSP_AssetIDs = [usedJsp.assetID]
            };
            otherArchive.AddNewAssetHost(AssetHost.FromLegacy(jspInfo, Platform.GameCube), 0);

            // Legacy override: AssetDSCO
            var dsco = new AssetDSCO("TEST_DSCO")
            {
                TileName_FirstWhite = "DISCO_TILE_WHITE"
            };
            otherArchive.AddNewAssetHost(AssetHost.FromLegacy(dsco, Platform.GameCube), 0);

            // Legacy override with GetHierarchy: AssetRenderWareModel (texture reference via World_000B)
            var rwModelReferencer = new AssetMODL("RW_MODEL_REFERENCER", CreateWorldPayloadWithTextureReference("rw_model_tex"));
            otherArchive.AddNewAssetHost(AssetHost.FromLegacy(rwModelReferencer, Platform.GameCube), 0);

            // Legacy override with GetHierarchy: AssetTEXT
            var textReferencer = new AssetTEXT("TEST_TEXT")
            {
                Text = "Hello {insert:TEXT_INSERT_TARGET} world"
            };
            otherArchive.AddNewAssetHost(AssetHost.FromLegacy(textReferencer, Platform.GameCube), 0);

            // Legacy override returning false: AssetANIM_V1
            var animV1 = CreateSyntheticAnimV1();
            otherArchive.AddNewAssetHost(AssetHost.FromLegacy(animV1, Platform.GameCube), 0);

            // Capture snapshots using the pre-indexed path
            ArchiveVerificationSnapshot verificationSnapshot = ArchiveTransformer.CaptureVerificationSnapshot(targetArchive);
            ArchiveReportSnapshot reportSnapshot = ArchiveTransformer.CaptureReportSnapshot(targetArchive, unsavedChanges: false);

            // Verify exact parity against AssetService.HasWhoTargets for every media asset
            var expectedReferencedIds = new HashSet<uint>();
            foreach (var asset in mediaAssets)
            {
                if (AssetService.HasWhoTargets(asset.assetID, workspace))
                    expectedReferencedIds.Add(asset.assetID);
            }

            Assert.Equal(expectedReferencedIds, verificationSnapshot.ReferencedAssetIds);

            // Explicit assertions for every positive and negative override case
            Assert.Contains(localPlatModel.assetID, verificationSnapshot.ReferencedAssetIds);
            Assert.Contains(crossPlatModel.assetID, verificationSnapshot.ReferencedAssetIds);
            Assert.Contains(csnRefModel.assetID, verificationSnapshot.ReferencedAssetIds);
            Assert.DoesNotContain(csnEmbeddedOnlyModel.assetID, verificationSnapshot.ReferencedAssetIds);
            Assert.Contains(dscoRefModel.assetID, verificationSnapshot.ReferencedAssetIds);
            Assert.Contains(textRefModel.assetID, verificationSnapshot.ReferencedAssetIds);
            Assert.DoesNotContain(unusedModel.assetID, verificationSnapshot.ReferencedAssetIds);

            Assert.Contains(crdtTexRef.assetID, verificationSnapshot.ReferencedAssetIds);
            Assert.DoesNotContain(crdtTextboxOnlyTex.assetID, verificationSnapshot.ReferencedAssetIds);
            Assert.Contains(rwModelTexRef.assetID, verificationSnapshot.ReferencedAssetIds);
            Assert.DoesNotContain(unusedTex.assetID, verificationSnapshot.ReferencedAssetIds);

            Assert.Contains(usedBsp.assetID, verificationSnapshot.ReferencedAssetIds);
            Assert.DoesNotContain(unusedBsp.assetID, verificationSnapshot.ReferencedAssetIds);

            Assert.Contains(usedJsp.assetID, verificationSnapshot.ReferencedAssetIds);
            Assert.DoesNotContain(unusedJsp.assetID, verificationSnapshot.ReferencedAssetIds);

            // Verify CaptureReportSnapshot UnusedModels parity
            var expectedUnusedModels = targetArchive.Hosts
                .Where(h => h.AssetType == AssetType.Model && !AssetService.HasWhoTargets(h.AssetID, workspace))
                .Select(h => (h.AssetID, h.AssetName))
                .ToList();

            Assert.Equal(7, reportSnapshot.TotalModels);
            Assert.Equal(expectedUnusedModels, reportSnapshot.UnusedModels);
            Assert.Contains((csnEmbeddedOnlyModel.assetID, csnEmbeddedOnlyModel.assetName), reportSnapshot.UnusedModels);
            Assert.Contains((unusedModel.assetID, unusedModel.assetName), reportSnapshot.UnusedModels);
        }
        finally
        {
            targetArchive.Dispose();
            otherArchive.Dispose();
        }
    }

    [Fact]
    public void CaptureVerificationSnapshot_EvilHopAndLegacyPayloadsRemainIsolatedAfterMutation()
    {
        var archive = CreateHeadlessArchive(HeadlessArchiveHost.Instance);
        try
        {
            var evilPlat = new PlatformAsset
            {
                Id = new AssetId(0x60000001u),
                Name = "ISOLATION_PLAT"
            };
            ((IHasModel)evilPlat).ModelId = new AssetId(0x11111111u);
            archive.AddNewAssetHost(AssetHost.FromEvilHop(evilPlat, GameVersion.BFBB, Platform.GameCube), 0);

            byte[] validModelBytes = CreateWorldPayloadWithTextureReference("ISOLATION_TEX");
            var legacyModl = new AssetMODL("ISOLATION_MODL", validModelBytes) { assetID = 0x60000002u };
            archive.AddNewAsset(legacyModl, 0);

            var legacyTex = CreateSyntheticTextureAsset("ISOLATION_TEX.RW3");
            archive.AddNewAsset(legacyTex, 0);

            var legacySound = new AssetSound("ISOLATION_SND", AssetType.Sound, GameVersion.BFBB, Platform.GameCube, [1, 2, 3, 4, 5, 6, 7, 8])
            {
                assetID = 0x60000004u
            };
            archive.AddNewAsset(legacySound, 0);

            var legacyGeneric = new AssetGeneric("ISOLATION_GEN", AssetType.RawImage, [0x11, 0x22, 0x33, 0x44])
            {
                assetID = 0x60000005u
            };
            archive.AddNewAsset(legacyGeneric, 0);

            ArchiveVerificationSnapshot snapshot = ArchiveTransformer.CaptureVerificationSnapshot(
                archive,
                hasReferencesTo: id => id == legacyTex.assetID || id == legacyModl.assetID);

            ArchiveVerificationEntry capturedEvilEntry = snapshot.OrderedEntries.Single(e => e.AssetID == evilPlat.Id.Value);
            ArchiveVerificationEntry capturedGenericEntry = snapshot.OrderedEntries.Single(e => e.AssetID == legacyGeneric.assetID);
            ArchiveVerificationEntry capturedModlEntry = snapshot.OrderedEntries.Single(e => e.AssetID == legacyModl.assetID);
            ArchiveVerificationEntry capturedTexEntry = snapshot.OrderedEntries.Single(e => e.AssetID == legacyTex.assetID);
            ArchiveVerificationEntry capturedSoundEntry = snapshot.OrderedEntries.Single(e => e.AssetID == legacySound.assetID);

            Assert.Equal(VerificationEntryKind.EvilHop, capturedEvilEntry.Kind);
            Assert.Equal(VerificationEntryKind.Record, capturedGenericEntry.Kind);
            Assert.Equal(VerificationEntryKind.RenderWareModel, capturedModlEntry.Kind);
            Assert.Equal(VerificationEntryKind.Texture, capturedTexEntry.Kind);
            Assert.Equal(VerificationEntryKind.NoOpPayload, capturedSoundEntry.Kind);

            Assert.Null(capturedEvilEntry.Record);
            Assert.Null(capturedModlEntry.Record);
            Assert.Null(capturedTexEntry.Record);
            Assert.Null(capturedSoundEntry.Record);
            Assert.True(capturedModlEntry.HasValidSections);
            Assert.Equal(["ISOLATION_TEX"], capturedModlEntry.ModelTextures);

            string[] evilDiagnosticsBeforeMutation = capturedEvilEntry.Diagnostics.ToArray();
            byte[] genericBytesBeforeMutation = (byte[])capturedGenericEntry.Record.Data.Clone();

            // Mutate live assets after capture
            ((IHasModel)evilPlat).ModelId = new AssetId(0x22222222u);
            evilPlat.Links.Add(new EvilHop.Assets.Link
            {
                SourceEvent = 9,
                DestinationEvent = 10,
                DestinationAssetId = new AssetId(0x33333333u)
            });
            legacyModl.Data = [0xFF, 2, 3, 4, 5, 6, 7, 8];
            legacyModl.assetName = "MUTATED_MODL";
            legacyTex.assetName = "MUTATED_TEX.RW3";
            legacySound.Data = [0xDE, 0xAD, 0xBE, 0xEF];
            legacySound.assetName = "MUTATED_SND";
            legacyGeneric.Data = [0x99, 0x88, 0x77, 0x66];

            Assert.Equal(evilDiagnosticsBeforeMutation, capturedEvilEntry.Diagnostics);
            Assert.Equal(genericBytesBeforeMutation, capturedGenericEntry.Record.Data);
            Assert.True(capturedModlEntry.HasValidSections);
            Assert.Equal(["ISOLATION_TEX"], capturedModlEntry.ModelTextures);

            string output = ArchiveTransformer.VerifyArchive(snapshot, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Contains("0x11111111", output, StringComparison.Ordinal);
            Assert.DoesNotContain("0x22222222", output, StringComparison.Ordinal);
            Assert.DoesNotContain("0x33333333", output, StringComparison.Ordinal);
            Assert.DoesNotContain("Library failed to read model asset.", output, StringComparison.Ordinal);
            Assert.DoesNotContain("MUTATED_MODL", output, StringComparison.Ordinal);
            Assert.DoesNotContain("MUTATED_TEX", output, StringComparison.Ordinal);
            Assert.DoesNotContain("MUTATED_SND", output, StringComparison.Ordinal);
            Assert.DoesNotContain("0x99887766", output, StringComparison.Ordinal);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void SnapshotCapture_DoublingArchiveSize_ScalesAllocationsSubQuadratically()
    {
        var (archive250, _) = BuildSyntheticArchive(250);
        var (archive500, _) = BuildSyntheticArchive(500);

        try
        {
            long verifyAlloc250 = MeasureMedianAllocatedBytes(() =>
            {
                var snap = ArchiveTransformer.CaptureVerificationSnapshot(archive250);
                Assert.Equal(250, snap.OrderedEntries.Count);
            });
            long verifyAlloc500 = MeasureMedianAllocatedBytes(() =>
            {
                var snap = ArchiveTransformer.CaptureVerificationSnapshot(archive500);
                Assert.Equal(500, snap.OrderedEntries.Count);
            });

            long reportAlloc250 = MeasureMedianAllocatedBytes(() =>
            {
                var snap = ArchiveTransformer.CaptureReportSnapshot(archive250, unsavedChanges: false);
                Assert.Equal(250, snap.AssetCount);
            });
            long reportAlloc500 = MeasureMedianAllocatedBytes(() =>
            {
                var snap = ArchiveTransformer.CaptureReportSnapshot(archive500, unsavedChanges: false);
                Assert.Equal(500, snap.AssetCount);
            });

            double verifyRatio = (double)verifyAlloc500 / verifyAlloc250;
            double reportRatio = (double)reportAlloc500 / reportAlloc250;

            Assert.True(
                verifyRatio <= 2.5,
                $"Expected CaptureVerificationSnapshot allocation scaling <= 2.5x for 2x archive size, got {verifyRatio:F2}x (250={verifyAlloc250:N0} B, 500={verifyAlloc500:N0} B).");
            Assert.True(
                reportRatio <= 2.5,
                $"Expected CaptureReportSnapshot allocation scaling <= 2.5x for 2x archive size, got {reportRatio:F2}x (250={reportAlloc250:N0} B, 500={reportAlloc500:N0} B).");
        }
        finally
        {
            archive250.Dispose();
            archive500.Dispose();
        }
    }

    [Fact]
    public void LiveVerifyArchive_MatchesSnapshotVerificationByteForByte_AcrossMediaFallbackTypesAndEvilHop()
    {
        var workspace = new MultiArchiveWorkspaceHost();
        var archiveHost = new HeadlessArchiveHost(workspace: workspace);
        var targetArchive = CreateHeadlessArchive(archiveHost);
        var otherArchive = CreateHeadlessArchive(archiveHost);
        workspace.Register(targetArchive);
        workspace.Register(otherArchive);

        try
        {
            // Media hosts in targetArchive
            var localPlatModel = new AssetMODL("LOCAL_PLAT_MODEL", CreateWorldPayloadWithTextureReference("local_model_tex")) { assetID = 0x01000001u };
            var crossPlatModel = new AssetMODL("CROSS_PLAT_MODEL", CreateWorldPayloadWithTextureReference("missing_model_tex")) { assetID = 0x01000002u };
            var csnRefModel = new AssetMODL("CSN_REF_MODEL", []) { assetID = 0x01000003u };
            var csnEmbeddedOnlyModel = new AssetMODL("CSN_EMBEDDED_ONLY_MODEL", []) { assetID = 0x01000004u };
            var dscoRefModel = new AssetMODL("DISCO_TILE_WHITE", []);
            var textRefModel = new AssetMODL("TEXT_INSERT_TARGET", []);
            var unusedModel = new AssetMODL("UNUSED_MODEL", []) { assetID = 0x01000099u };

            var localModelTex = CreateSyntheticTextureAsset("local_model_tex.RW3");
            var crdtTexRef = CreateSyntheticTextureAsset("CRDT_TEX_REF");
            crdtTexRef.assetID = 0x02000001u;
            var crdtTextboxOnlyTex = CreateSyntheticTextureAsset("CRDT_TEXTBOX_ONLY_TEX");
            crdtTextboxOnlyTex.assetID = 0x02000002u;
            var rwModelTexRef = CreateSyntheticTextureAsset("rw_model_tex.RW3");
            var unusedTex = CreateSyntheticTextureAsset("UNUSED_TEX");
            unusedTex.assetID = 0x02000099u;

            var usedBsp = new AssetJSP("USED_BSP", AssetType.BSP, []) { assetID = 0x03000001u };
            var unusedBsp = new AssetJSP("UNUSED_BSP", AssetType.BSP, []) { assetID = 0x03000099u };

            var usedJsp = new AssetJSP("USED_JSP", AssetType.JSP, []) { assetID = 0x04000001u };
            var unusedJsp = new AssetJSP("UNUSED_JSP", AssetType.JSP, []) { assetID = 0x04000099u };

            IpAsset[] mediaAssets =
            [
                localPlatModel, crossPlatModel, csnRefModel, csnEmbeddedOnlyModel,
                dscoRefModel, textRefModel, unusedModel,
                localModelTex, crdtTexRef, crdtTextboxOnlyTex, rwModelTexRef, unusedTex,
                usedBsp, unusedBsp, usedJsp, unusedJsp
            ];

            foreach (var asset in mediaAssets)
                targetArchive.AddNewAsset(asset, 0);

            // Local EvilHop assets (valid reference + broken reference)
            var localPlat = new PlatformAsset
            {
                Id = new AssetId(0x50000001u),
                Name = "LOCAL_PLAT"
            };
            ((IHasModel)localPlat).ModelId = new AssetId(localPlatModel.assetID);
            localPlat.Links.Add(new EvilHop.Assets.Link
            {
                SourceEvent = 1,
                DestinationEvent = 2,
                DestinationAssetId = new AssetId(0xDEADBEEFu)
            });
            targetArchive.AddNewAssetHost(AssetHost.FromEvilHop(localPlat, GameVersion.BFBB, Platform.GameCube), 0);

            // Cross-archive EvilHop reference (model + BSP link)
            var crossPlat = new PlatformAsset
            {
                Id = new AssetId(0x50000002u),
                Name = "CROSS_PLAT"
            };
            ((IHasModel)crossPlat).ModelId = new AssetId(crossPlatModel.assetID);
            crossPlat.Links.Add(new EvilHop.Assets.Link
            {
                SourceEvent = 1,
                DestinationEvent = 2,
                DestinationAssetId = new AssetId(usedBsp.assetID)
            });
            otherArchive.AddNewAssetHost(AssetHost.FromEvilHop(crossPlat, GameVersion.BFBB, Platform.GameCube), 0);

            // Fallback reference types in otherArchive
            var crdt = new AssetCRDT("TEST_CRDT", GameVersion.BFBB)
            {
                Sections =
                [
                    new CreditsEntry
                    {
                        Presets =
                        [
                            new CreditsPreset
                            {
                                PresetType = PresetType.Texture,
                                TextStyle_TextureFront = new CreditsTextBox_Texture { TextureAssetID = crdtTexRef.assetID }
                            },
                            new CreditsPreset
                            {
                                PresetType = PresetType.Textbox,
                                TextStyle_TextureFront = new CreditsTextBox_Texture { TextureAssetID = crdtTextboxOnlyTex.assetID }
                            }
                        ]
                    }
                ]
            };
            otherArchive.AddNewAssetHost(AssetHost.FromLegacy(crdt, Platform.GameCube), 0);

            var csn = CreateSyntheticCutscene(csnRefModel.assetID, csnEmbeddedOnlyModel.assetID);
            otherArchive.AddNewAssetHost(AssetHost.FromLegacy(csn, Platform.GameCube), 0);

            var jspInfo = new AssetJSP_INFO("TEST_JSP_INFO", GameVersion.BFBB, Platform.GameCube)
            {
                JSP_AssetIDs = [usedJsp.assetID]
            };
            otherArchive.AddNewAssetHost(AssetHost.FromLegacy(jspInfo, Platform.GameCube), 0);

            var dsco = new AssetDSCO("TEST_DSCO")
            {
                TileName_FirstWhite = "DISCO_TILE_WHITE"
            };
            otherArchive.AddNewAssetHost(AssetHost.FromLegacy(dsco, Platform.GameCube), 0);

            var rwModelReferencer = new AssetMODL("RW_MODEL_REFERENCER", CreateWorldPayloadWithTextureReference("rw_model_tex"));
            otherArchive.AddNewAssetHost(AssetHost.FromLegacy(rwModelReferencer, Platform.GameCube), 0);

            var textReferencer = new AssetTEXT("TEST_TEXT")
            {
                Text = "Hello {insert:TEXT_INSERT_TARGET} world"
            };
            otherArchive.AddNewAssetHost(AssetHost.FromLegacy(textReferencer, Platform.GameCube), 0);

            var animV1 = CreateSyntheticAnimV1();
            otherArchive.AddNewAssetHost(AssetHost.FromLegacy(animV1, Platform.GameCube), 0);

            ArchiveVerificationSnapshot snapshot = ArchiveTransformer.CaptureVerificationSnapshot(targetArchive);
            string snapshotReport = ArchiveTransformer.VerifyArchive(
                snapshot,
                progress: null,
                cancellationToken: TestContext.Current.CancellationToken);

            int enumCountBefore = workspace.OpenArchivesEnumerationCount;
            string liveReport = targetArchive.Transformer.VerifyArchive(
                progress: null,
                cancellationToken: TestContext.Current.CancellationToken);
            int enumCountDelta = workspace.OpenArchivesEnumerationCount - enumCountBefore;

            Assert.Equal(snapshotReport, liveReport);
            Assert.Equal(1, enumCountDelta);

            Assert.Contains("UNUSED_MODEL: Model appears unused; no references found.", liveReport, StringComparison.Ordinal);
            Assert.Contains("CSN_EMBEDDED_ONLY_MODEL: Model appears unused; no references found.", liveReport, StringComparison.Ordinal);
            Assert.Contains("UNUSED_TEX: Texture appears unused; no references found.", liveReport, StringComparison.Ordinal);
            Assert.Contains("CRDT_TEXTBOX_ONLY_TEX: Texture appears unused; no references found.", liveReport, StringComparison.Ordinal);
            Assert.Contains("UNUSED_BSP: Model appears unused; no references found.", liveReport, StringComparison.Ordinal);
            Assert.Contains("UNUSED_JSP: Model appears unused; no references found.", liveReport, StringComparison.Ordinal);
            Assert.Contains("Texture missing_model_tex referenced by model was not found.", liveReport, StringComparison.Ordinal);
            Assert.Contains("0xDEADBEEF", liveReport, StringComparison.Ordinal);

            Assert.DoesNotContain("LOCAL_PLAT_MODEL: Model appears unused", liveReport, StringComparison.Ordinal);
            Assert.DoesNotContain("CROSS_PLAT_MODEL: Model appears unused", liveReport, StringComparison.Ordinal);
            Assert.DoesNotContain("CSN_REF_MODEL: Model appears unused", liveReport, StringComparison.Ordinal);
            Assert.DoesNotContain("DISCO_TILE_WHITE: Model appears unused", liveReport, StringComparison.Ordinal);
            Assert.DoesNotContain("TEXT_INSERT_TARGET: Model appears unused", liveReport, StringComparison.Ordinal);
            Assert.DoesNotContain("CRDT_TEX_REF: Texture appears unused", liveReport, StringComparison.Ordinal);
            Assert.DoesNotContain("rw_model_tex.RW3: Texture appears unused", liveReport, StringComparison.Ordinal);
            Assert.DoesNotContain("local_model_tex.RW3: Texture appears unused", liveReport, StringComparison.Ordinal);
            Assert.DoesNotContain("[BSP] USED_BSP: Model appears unused", liveReport, StringComparison.Ordinal);
            Assert.DoesNotContain("[JSP] USED_JSP: Model appears unused", liveReport, StringComparison.Ordinal);
        }
        finally
        {
            targetArchive.Dispose();
            otherArchive.Dispose();
        }
    }

    [Fact]
    public void LiveVerifyArchive_BuildsReferenceIndexOncePerRun_AndScalesAllocationsLinearly()
    {
        var (archive200, workspace200) = BuildSyntheticArchive(200);
        var (archive1000, workspace1000) = BuildSyntheticArchive(1000);

        try
        {
            // Verify OpenArchiveReferenceIndex is built exactly once per live VerifyArchive call
            int before200 = workspace200.OpenArchivesEnumerationCount;
            string report200First = archive200.Transformer.VerifyArchive(progress: null, TestContext.Current.CancellationToken);
            int after200First = workspace200.OpenArchivesEnumerationCount;
            string report200Second = archive200.Transformer.VerifyArchive(progress: null, TestContext.Current.CancellationToken);
            int after200Second = workspace200.OpenArchivesEnumerationCount;

            Assert.Equal(1, after200First - before200);
            Assert.Equal(1, after200Second - after200First);
            Assert.Equal(report200First, report200Second);

            int before1000 = workspace1000.OpenArchivesEnumerationCount;
            string report1000 = archive1000.Transformer.VerifyArchive(progress: null, TestContext.Current.CancellationToken);
            Assert.Equal(1, workspace1000.OpenArchivesEnumerationCount - before1000);
            Assert.NotEmpty(report1000);

            // Verify linear GC allocation scaling from N=200 to N=1000 (5x size)
            long alloc200 = MeasureMedianAllocatedBytes(() =>
            {
                string output = archive200.Transformer.VerifyArchive(progress: null, TestContext.Current.CancellationToken);
                Assert.NotEmpty(output);
            });
            long alloc1000 = MeasureMedianAllocatedBytes(() =>
            {
                string output = archive1000.Transformer.VerifyArchive(progress: null, TestContext.Current.CancellationToken);
                Assert.NotEmpty(output);
            });

            double perAsset200 = (double)alloc200 / 200.0;
            double perAsset1000 = (double)alloc1000 / 1000.0;
            double perAssetGrowth = perAsset1000 / perAsset200;

            Assert.True(
                perAssetGrowth <= 1.5,
                $"Expected per-asset GC allocation growth <= 1.5x from N=200 to N=1000, got {perAssetGrowth:F2}x (N=200: {alloc200:N0} B [{perAsset200:F1} B/asset], N=1000: {alloc1000:N0} B [{perAsset1000:F1} B/asset]).");
        }
        finally
        {
            archive200.Dispose();
            archive1000.Dispose();
        }
    }
}
