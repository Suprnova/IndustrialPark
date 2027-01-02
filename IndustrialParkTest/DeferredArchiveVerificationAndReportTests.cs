using EvilHop.Assets;
using EvilHop.Common;
using EvilHop.Primitives;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Async;
using RenderWareFile;
using RenderWareFile.Sections;
using RenderWareFile.Textures;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using EvilLink = EvilHop.Assets.Link;
using IpAsset = IndustrialPark.Assets.Asset;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public sealed class DeferredArchiveVerificationAndReportTests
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

    private sealed class RecordingProgress : IProgress<OperationProgress>
    {
        public List<OperationProgress> Reports { get; } = [];
        public void Report(OperationProgress value) => Reports.Add(value);
    }

    private sealed class CancellingProgress(int cancelAtCompleted, CancellationTokenSource cts) : IProgress<OperationProgress>
    {
        public int ReportCount { get; private set; }

        public void Report(OperationProgress value)
        {
            ReportCount++;
            if (value.Completed >= cancelAtCompleted)
                cts.Cancel();
        }
    }

    private sealed class StubArchiveContext(params uint[] existingIds) : IArchiveContext
    {
        private readonly HashSet<uint> existing = [.. existingIds];

        public bool AssetExists(uint assetID) => existing.Contains(assetID);
        public string GetAssetName(uint assetID) => $"EXT_0x{assetID:X8}";
        public bool TryGetHost(uint assetID, out AssetHost host) { host = null; return false; }
        public bool TryGetAsset(uint assetID, out IpAsset asset) { asset = null; return false; }
        public bool TryGetAsset<T>(uint assetID, out T asset) where T : IpAsset { asset = null; return false; }
        public bool ContainsAssetInOpenArchives(uint assetID) => existing.Contains(assetID);
    }

    private sealed class CountingReferenceAsset : AssetSIMP
    {
        private readonly uint[] extraReferences;
        private readonly Action onGetHierarchy;

        public int GetHierarchyCallCount { get; private set; }

        public CountingReferenceAsset(string assetName, uint[] extraReferences = null, Action onGetHierarchy = null)
            : base(assetName, SharpDX.Vector3.Zero, AssetTemplate.Simple_Object)
        {
            this.extraReferences = extraReferences ?? [];
            this.onGetHierarchy = onGetHierarchy;
        }

        public override List<uint> GetHierarchy()
        {
            GetHierarchyCallCount++;
            onGetHierarchy?.Invoke();
            List<uint> refs = base.GetHierarchy();
            refs.AddRange(extraReferences);
            return refs;
        }
    }

    private sealed class NoopScope : IDisposable
    {
        public void Dispose() { }
    }

    private static Archive CreateHeadlessArchive(
        IArchiveHost host = null,
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube,
        string currentFilePath = "")
    {
        var archive = new Archive(
            platform,
            game,
            DateTime.UnixEpoch,
            "DEFERRED_VERIFY_TEST",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: host ?? HeadlessArchiveHost.Instance);
        archive.AddLayer(LayerType.Default);
        if (!string.IsNullOrEmpty(currentFilePath))
            archive.Save(currentFilePath);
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

    private static ArchiveImportExportCoordinator CreateCoordinator(AsyncProgressOperationHost host, Archive archive) =>
        new(
            host,
            () => false,
            () => false,
            () => false,
            () => archive,
            () => new NoopScope());

    private static string NormalizeReportOutput(string reportText)
    {
        string[] lines = reportText.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].StartsWith("Time of Report Generation:", StringComparison.Ordinal))
                lines[i] = "Time of Report Generation: <NORMALIZED>";
            else if (lines[i].StartsWith("Report generated in ", StringComparison.Ordinal))
                lines[i] = "Report generated in <NORMALIZED> ms.";
        }

        return string.Join("\n", lines);
    }

    private static (Archive TargetHip, Archive CompanionHop, MultiArchiveWorkspaceHost Workspace) BuildTwoArchiveWorkspace(
        int targetAssetCount,
        int companionAssetCount,
        string targetFilePath = "")
    {
        var workspace = new MultiArchiveWorkspaceHost();
        var host = new HeadlessArchiveHost(workspace: workspace);
        var targetHip = CreateHeadlessArchive(host, GameVersion.TSSM, Platform.GameCube, targetFilePath);
        var companionHop = CreateHeadlessArchive(host, GameVersion.TSSM, Platform.GameCube);
        workspace.Register(targetHip);
        workspace.Register(companionHop);

        int targetModels = targetAssetCount / 6;
        int targetTextures = targetAssetCount / 6;
        int targetEvilHop = targetAssetCount - targetModels - targetTextures;

        uint[] modelIds = new uint[targetModels];
        uint[] textureIds = new uint[targetTextures];

        byte[] validModelBytes = CreateWorldPayloadWithTextureReferences("TEX_0000");

        for (int i = 0; i < targetTextures; i++)
        {
            var tex = CreateSyntheticTextureAsset($"TEX_{i:D4}.RW3");
            tex.assetID = 0x20000001u + (uint)i;
            textureIds[i] = tex.assetID;
            targetHip.AddNewAsset(tex, 0);
        }

        for (int i = 0; i < targetModels; i++)
        {
            var modl = new AssetMODL($"MODL_{i:D4}", (byte[])validModelBytes.Clone())
            {
                assetID = 0x10000001u + (uint)i
            };
            _ = modl.Textures;
            modelIds[i] = modl.assetID;
            targetHip.AddNewAsset(modl, 0);
        }

        for (int i = 0; i < targetEvilHop; i++)
        {
            uint id = 0x30000001u + (uint)i;
            uint refModel = modelIds[i % Math.Max(1, targetModels / 2)];
            uint refTex = textureIds[i % Math.Max(1, targetTextures / 2)];

            EvilHop.Assets.Asset evilAsset;
            switch (i % 4)
            {
                case 0:
                {
                    var plat = new PlatformAsset { Id = new AssetId(id), Name = $"HIP_PLAT_{i:D4}" };
                    plat.Physical.ModelId = new AssetId(refModel);
                    plat.Links.Add(new EvilLink
                    {
                        SourceEvent = 1,
                        DestinationEvent = 2,
                        DestinationAssetId = new AssetId(refTex)
                    });
                    evilAsset = plat;
                    break;
                }
                case 1:
                {
                    var simp = new SimpleObjectAsset { Id = new AssetId(id), Name = $"HIP_SIMP_{i:D4}" };
                    ((IHasModel)simp).ModelId = new AssetId(refModel);
                    evilAsset = simp;
                    break;
                }
                case 2:
                {
                    var trig = new TriggerAsset { Id = new AssetId(id), Name = $"HIP_TRIG_{i:D4}" };
                    trig.Links.Add(new EvilLink
                    {
                        SourceEvent = 1,
                        DestinationEvent = 2,
                        DestinationAssetId = new AssetId(refModel)
                    });
                    evilAsset = trig;
                    break;
                }
                default:
                {
                    evilAsset = new PortalAsset
                    {
                        Id = new AssetId(id),
                        Name = $"HIP_PORT_{i:D4}",
                        CameraId = new AssetId(refModel),
                        MarkerId = new AssetId(refTex),
                        SceneId = "HB01"
                    };
                    break;
                }
            }

            targetHip.AddNewAssetHost(AssetHost.FromEvilHop(evilAsset, GameVersion.TSSM, Platform.GameCube), 0);
        }

        for (int i = 0; i < companionAssetCount; i++)
        {
            uint id = 0x50000001u + (uint)i;
            uint refModel = modelIds[(targetModels / 2) + (i % Math.Max(1, targetModels / 4))];
            var plat = new PlatformAsset { Id = new AssetId(id), Name = $"HOP_PLAT_{i:D4}" };
            plat.Physical.ModelId = new AssetId(refModel);
            plat.Links.Add(new EvilLink
            {
                SourceEvent = 1,
                DestinationEvent = 2,
                DestinationAssetId = new AssetId(textureIds[i % Math.Max(1, targetTextures)])
            });
            companionHop.AddNewAssetHost(AssetHost.FromEvilHop(plat, GameVersion.TSSM, Platform.GameCube), 0);
        }

        return (targetHip, companionHop, workspace);
    }

    [Fact]
    public void VerifyArchive_DeferredSnapshot_MatchesSynchronousAndLiveDiagnosticParityByteForByte()
    {
        const uint fallbackTargetId = 0x7A009999u;
        var workspace = new MultiArchiveWorkspaceHost();
        var host = new HeadlessArchiveHost(workspace: workspace);
        var targetArchive = CreateHeadlessArchive(host, GameVersion.TSSM, Platform.GameCube);
        var companionArchive = CreateHeadlessArchive(host, GameVersion.TSSM, Platform.GameCube);
        workspace.Register(targetArchive);
        workspace.Register(companionArchive);

        try
        {
            var usedTex = CreateSyntheticTextureAsset("USED_TEX.RW3");
            var unusedTex = CreateSyntheticTextureAsset("UNUSED_TEX.RW3");
            targetArchive.AddNewAsset(usedTex, 0);
            targetArchive.AddNewAsset(unusedTex, 0);

            var localUsedModel = new AssetMODL("LOCAL_USED_MODL", CreateWorldPayloadWithTextureReferences("USED_TEX", "MISSING_TEX_1"))
            {
                assetID = 0x71000001u
            };
            var crossUsedModel = new AssetMODL("CROSS_USED_MODL", CreateWorldPayloadWithTextureReferences("USED_TEX"))
            {
                assetID = 0x71000002u
            };
            var unusedModel = new AssetMODL("UNUSED_MODL", [0xDE, 0xAD, 0xBE, 0xEF])
            {
                assetID = 0x71000003u
            };
            var usedBsp = new AssetJSP("USED_BSP", AssetType.BSP, CreateWorldPayloadWithTextureReferences("USED_TEX"))
            {
                assetID = 0x71000004u
            };
            var unusedBsp = new AssetJSP("UNUSED_BSP", AssetType.BSP, [])
            {
                assetID = 0x71000005u
            };
            var usedJsp = new AssetJSP("USED_JSP", AssetType.JSP, [])
            {
                assetID = 0x71000006u
            };
            var unusedJsp = new AssetJSP("UNUSED_JSP", AssetType.JSP, [])
            {
                assetID = 0x71000007u
            };
            targetArchive.AddNewAsset(localUsedModel, 0);
            targetArchive.AddNewAsset(crossUsedModel, 0);
            targetArchive.AddNewAsset(unusedModel, 0);
            targetArchive.AddNewAsset(usedBsp, 0);
            targetArchive.AddNewAsset(unusedBsp, 0);
            targetArchive.AddNewAsset(usedJsp, 0);
            targetArchive.AddNewAsset(unusedJsp, 0);

            var sound = new AssetSound("SND_NOOP", AssetType.Sound, GameVersion.TSSM, Platform.GameCube, [1, 2, 3, 4])
            {
                assetID = 0x71000008u
            };
            targetArchive.AddNewAsset(sound, 0);

            // Valid EvilHop asset referencing local model + fallback context target
            var validPortal = new PortalAsset
            {
                Id = new AssetId(0x71000010u),
                Name = "A_VALID_PORTAL",
                CameraId = new AssetId(localUsedModel.assetID),
                MarkerId = new AssetId(localUsedModel.assetID),
                SceneId = "HB01"
            };
            validPortal.Links.Add(new EvilLink
            {
                SourceEvent = (short)TSSMEvent.SceneBegin,
                DestinationEvent = (short)TSSMEvent.Enable,
                DestinationAssetId = new AssetId(fallbackTargetId)
            });
            targetArchive.AddNewAssetHost(AssetHost.FromEvilHop(validPortal, GameVersion.TSSM, Platform.GameCube), 0);

            // Broken EvilHop PlatformAsset
            var brokenPlat = new PlatformAsset
            {
                Id = new AssetId(0x71000011u),
                Name = "B_BROKEN_PLAT"
            };
            brokenPlat.Physical.ModelId = new AssetId(0x7100DEADu);
            brokenPlat.Physical.SurfaceId = new AssetId(0x7100BEEFu);
            brokenPlat.Links.Add(new EvilLink
            {
                SourceEvent = 9999,
                DestinationEvent = 803,
                DestinationAssetId = new AssetId(0x7100CAFEu)
            });
            targetArchive.AddNewAssetHost(AssetHost.FromEvilHop(brokenPlat, GameVersion.TSSM, Platform.GameCube), 0);

            // Companion archive references crossUsedModel, usedBsp, and usedJsp (via JSP_INFO fallback)
            var crossPlat = new PlatformAsset
            {
                Id = new AssetId(0x72000001u),
                Name = "COMPANION_PLAT"
            };
            crossPlat.Physical.ModelId = new AssetId(crossUsedModel.assetID);
            crossPlat.Links.Add(new EvilLink
            {
                SourceEvent = 1,
                DestinationEvent = 2,
                DestinationAssetId = new AssetId(usedBsp.assetID)
            });
            companionArchive.AddNewAssetHost(AssetHost.FromEvilHop(crossPlat, GameVersion.TSSM, Platform.GameCube), 0);

            var jspInfo = new AssetJSP_INFO("COMPANION_JSP_INFO", GameVersion.TSSM, Platform.GameCube)
            {
                JSP_AssetIDs = [usedJsp.assetID]
            };
            companionArchive.AddNewAssetHost(AssetHost.FromLegacy(jspInfo, Platform.GameCube), 0);

            var countingCompanion = new CountingReferenceAsset("COMPANION_COUNTER");
            companionArchive.AddNewAssetHost(AssetHost.FromLegacy(countingCompanion, Platform.GameCube), 0);

            var fallbackContext = new StubArchiveContext(fallbackTargetId);

            // Synchronous baseline
            ArchiveVerificationSnapshot syncSnapshot = ArchiveTransformer.CaptureVerificationSnapshot(targetArchive, fallbackContext);
            var syncProgress = new RecordingProgress();
            string syncOutput = ArchiveTransformer.VerifyArchive(syncSnapshot, syncProgress, TestContext.Current.CancellationToken);

            // Deferred path
            int enumBeforeCapture = workspace.OpenArchivesEnumerationCount;
            int hierarchyBeforeCapture = countingCompanion.GetHierarchyCallCount;

            ArchiveVerificationSnapshot deferredSnapshot = ArchiveTransformer.CaptureDeferredVerificationSnapshot(targetArchive, fallbackContext);

            int enumAfterCapture = workspace.OpenArchivesEnumerationCount;
            int hierarchyAfterCapture = countingCompanion.GetHierarchyCallCount;

            Assert.Equal(1, enumAfterCapture - enumBeforeCapture);
            Assert.Equal(0, hierarchyAfterCapture - hierarchyBeforeCapture);
            Assert.Null(deferredSnapshot.ReferencedAssetIds);
            Assert.NotNull(deferredSnapshot.WorkspaceHosts);
            Assert.Equal(targetArchive.AssetCount + companionArchive.AssetCount, deferredSnapshot.WorkspaceHosts.Count);

            // Every EvilHop entry must be deferred (Diagnostics/FailureMessage null, EvilHopAsset non-null)
            Assert.All(
                deferredSnapshot.OrderedEntries.Where(e => e.Kind == VerificationEntryKind.EvilHop),
                entry =>
                {
                    Assert.Null(entry.Diagnostics);
                    Assert.Null(entry.FailureMessage);
                    Assert.NotNull(entry.EvilHopAsset);
                });

            var deferredProgress = new RecordingProgress();
            string deferredOutput = ArchiveTransformer.VerifyArchive(deferredSnapshot, deferredProgress, TestContext.Current.CancellationToken);

            // Worker must NEVER re-enumerate workspace.OpenArchives, and must invoke CollectHierarchy once
            Assert.Equal(enumAfterCapture, workspace.OpenArchivesEnumerationCount);
            Assert.Equal(1, countingCompanion.GetHierarchyCallCount - hierarchyAfterCapture);

            // Exact byte-for-byte diagnostic parity
            Assert.Equal(syncOutput, deferredOutput);

            // Indexing progress phase reported before verification; all verification progress reports match baseline
            Assert.Equal("Indexing archive references...", deferredProgress.Reports[0].Status);
            Assert.Equal(0, deferredProgress.Reports[0].Completed);
            Assert.Equal(
                syncProgress.Reports.Select(p => (p.Completed, p.Total, p.Status)).ToArray(),
                deferredProgress.Reports.Skip(1).Select(p => (p.Completed, p.Total, p.Status)).ToArray());
        }
        finally
        {
            targetArchive.Dispose();
            companionArchive.Dispose();
        }
    }

    [Fact]
    public void VerifyArchive_DeferredSnapshotWithoutMedia_SkipsReferenceIndexingAndMatchesProgress()
    {
        var workspace = new MultiArchiveWorkspaceHost();
        var host = new HeadlessArchiveHost(workspace: workspace);
        var targetArchive = CreateHeadlessArchive(host);
        var companionArchive = CreateHeadlessArchive(host);
        workspace.Register(targetArchive);
        workspace.Register(companionArchive);

        try
        {
            var brokenPlat = new PlatformAsset
            {
                Id = new AssetId(0x73000001u),
                Name = "ONLY_EVIL_PLAT"
            };
            brokenPlat.Physical.ModelId = new AssetId(0x7300DEADu);
            targetArchive.AddNewAssetHost(AssetHost.FromEvilHop(brokenPlat, GameVersion.BFBB, Platform.GameCube), 0);

            var countingCompanion = new CountingReferenceAsset("COMPANION_COUNTER");
            companionArchive.AddNewAssetHost(AssetHost.FromLegacy(countingCompanion, Platform.GameCube), 0);

            ArchiveVerificationSnapshot syncSnapshot = ArchiveTransformer.CaptureVerificationSnapshot(targetArchive);
            var syncProgress = new RecordingProgress();
            string syncOutput = ArchiveTransformer.VerifyArchive(syncSnapshot, syncProgress, TestContext.Current.CancellationToken);

            ArchiveVerificationSnapshot deferredSnapshot = ArchiveTransformer.CaptureDeferredVerificationSnapshot(targetArchive);
            var deferredProgress = new RecordingProgress();
            string deferredOutput = ArchiveTransformer.VerifyArchive(deferredSnapshot, deferredProgress, TestContext.Current.CancellationToken);

            Assert.Equal(syncOutput, deferredOutput);
            Assert.Equal(0, countingCompanion.GetHierarchyCallCount);
            Assert.Equal(
                syncProgress.Reports.Select(p => (p.Completed, p.Total, p.Status)).ToArray(),
                deferredProgress.Reports.Select(p => (p.Completed, p.Total, p.Status)).ToArray());
        }
        finally
        {
            targetArchive.Dispose();
            companionArchive.Dispose();
        }
    }

    [Fact]
    public void GenerateReportTxt_DeferredSnapshot_MatchesSynchronousUnusedModelsAndContentParity()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ip_deferred_report_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string dummyHipPath = Path.Combine(tempDir, "level.hip");
        File.WriteAllBytes(dummyHipPath, [1, 2, 3, 4]);

        var workspace = new MultiArchiveWorkspaceHost();
        var host = new HeadlessArchiveHost(workspace: workspace);
        var targetArchive = CreateHeadlessArchive(host, GameVersion.BFBB, Platform.GameCube, dummyHipPath);
        var companionArchive = CreateHeadlessArchive(host, GameVersion.BFBB, Platform.GameCube);
        workspace.Register(targetArchive);
        workspace.Register(companionArchive);

        try
        {
            var localUsedModel = new AssetMODL("LOCAL_USED_MODEL", []) { assetID = 0x74000001u };
            var crossUsedModel = new AssetMODL("CROSS_USED_MODEL", []) { assetID = 0x74000002u };
            var unusedModel = new AssetMODL("UNUSED_REPORT_MODEL", []) { assetID = 0x74000003u };
            targetArchive.AddNewAsset(localUsedModel, 0);
            targetArchive.AddNewAsset(crossUsedModel, 0);
            targetArchive.AddNewAsset(unusedModel, 0);

            var localPlat = new PlatformAsset { Id = new AssetId(0x74000010u), Name = "LOCAL_PLAT" };
            ((IHasModel)localPlat).ModelId = new AssetId(localUsedModel.assetID);
            targetArchive.AddNewAssetHost(AssetHost.FromEvilHop(localPlat, GameVersion.BFBB, Platform.GameCube), 0);

            var countingCompanion = new CountingReferenceAsset("COMPANION_REF", [crossUsedModel.assetID]);
            companionArchive.AddNewAssetHost(AssetHost.FromLegacy(countingCompanion, Platform.GameCube), 0);

            // Synchronous baseline
            ArchiveReportSnapshot syncSnapshot = ArchiveTransformer.CaptureReportSnapshot(targetArchive, unsavedChanges: true, host);
            string syncReportPath = ArchiveTransformer.GenerateReportTxt(syncSnapshot, TestContext.Current.CancellationToken);
            string syncText = NormalizeReportOutput(File.ReadAllText(syncReportPath));

            // Deferred path
            int enumBeforeCapture = workspace.OpenArchivesEnumerationCount;
            int hierarchyBeforeCapture = countingCompanion.GetHierarchyCallCount;

            ArchiveReportSnapshot deferredSnapshot = ArchiveTransformer.CaptureDeferredReportSnapshot(targetArchive, unsavedChanges: true, host);

            Assert.Equal(1, workspace.OpenArchivesEnumerationCount - enumBeforeCapture);
            Assert.Equal(0, countingCompanion.GetHierarchyCallCount - hierarchyBeforeCapture);
            Assert.Null(deferredSnapshot.UnusedModels);
            Assert.Equal(3, deferredSnapshot.TotalModels);
            Assert.Equal(3, deferredSnapshot.ModelCandidates.Count);
            Assert.Equal(targetArchive.AssetCount + companionArchive.AssetCount, deferredSnapshot.WorkspaceHosts.Count);

            string deferredReportPath = ArchiveTransformer.GenerateReportTxt(deferredSnapshot, TestContext.Current.CancellationToken);
            string deferredText = NormalizeReportOutput(File.ReadAllText(deferredReportPath));

            Assert.Equal(1, workspace.OpenArchivesEnumerationCount - enumBeforeCapture);
            Assert.Equal(1, countingCompanion.GetHierarchyCallCount - hierarchyBeforeCapture);
            Assert.Equal(syncText, deferredText);
            Assert.Contains("UNUSED_REPORT_MODEL", deferredText, StringComparison.Ordinal);
            Assert.Contains("1 unused models out of 3 total.", deferredText, StringComparison.Ordinal);
        }
        finally
        {
            targetArchive.Dispose();
            companionArchive.Dispose();
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task VerifyArchiveAsync_And_GenerateReportAsync_DeferVerifyAssetAndReferenceIndexingToWorker()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ip_coord_deferred_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string dummyHipPath = Path.Combine(tempDir, "coord.hip");
        File.WriteAllBytes(dummyHipPath, [1, 2, 3, 4]);

        var workspace = new MultiArchiveWorkspaceHost();
        var archiveHost = new HeadlessArchiveHost(workspace: workspace);
        var targetArchive = CreateHeadlessArchive(archiveHost, GameVersion.BFBB, Platform.GameCube, dummyHipPath);
        var companionArchive = CreateHeadlessArchive(archiveHost, GameVersion.BFBB, Platform.GameCube);
        workspace.Register(targetArchive);
        workspace.Register(companionArchive);

        try
        {
            var model = new AssetMODL("COORD_MODEL", []) { assetID = 0x75000001u };
            targetArchive.AddNewAsset(model, 0);

            var brokenPlat = new PlatformAsset { Id = new AssetId(0x75000002u), Name = "COORD_BROKEN_PLAT" };
            ((IHasModel)brokenPlat).ModelId = new AssetId(0x7500DEADu);
            targetArchive.AddNewAssetHost(AssetHost.FromEvilHop(brokenPlat, GameVersion.BFBB, Platform.GameCube), 0);

            var countingCompanion = new CountingReferenceAsset("COORD_COUNTER", [model.assetID]);
            companionArchive.AddNewAssetHost(AssetHost.FromLegacy(countingCompanion, Platform.GameCube), 0);

            using var opHost = new AsyncProgressOperationHost();
            var coordinator = CreateCoordinator(opHost, targetArchive);

            // 1. VerifyArchiveAsync uses deferred manifest capture before RunWithProgressAsync
            ArchiveVerificationSnapshot capturedVerifySnapshot = null;
            int hierarchyCountAtWorkerStart = -1;
            string verifyResult = null;
            string verifyError = null;

            bool verifyOk = await coordinator.VerifyArchiveAsync(
                closeExistingResult: () => { },
                showResult: text => verifyResult = text,
                showError: err => verifyError = err,
                verifyArchive: (snapshot, progress, ct) =>
                {
                    capturedVerifySnapshot = snapshot;
                    hierarchyCountAtWorkerStart = countingCompanion.GetHierarchyCallCount;
                    return ArchiveTransformer.VerifyArchive(snapshot, progress, ct);
                });

            Assert.True(verifyOk);
            Assert.Null(verifyError);
            Assert.NotNull(capturedVerifySnapshot);
            Assert.Equal(0, hierarchyCountAtWorkerStart);
            Assert.Equal(1, countingCompanion.GetHierarchyCallCount);
            Assert.Null(capturedVerifySnapshot.ReferencedAssetIds);
            Assert.All(
                capturedVerifySnapshot.OrderedEntries.Where(e => e.Kind == VerificationEntryKind.EvilHop),
                e =>
                {
                    Assert.Null(e.Diagnostics);
                    Assert.Null(e.FailureMessage);
                    Assert.NotNull(e.EvilHopAsset);
                });
            Assert.Contains("0x7500DEAD", verifyResult, StringComparison.Ordinal);
            Assert.DoesNotContain("COORD_MODEL: Model appears unused", verifyResult, StringComparison.Ordinal);

            // 2. GenerateReportAsync uses deferred report capture before RunWithProgressAsync
            int hierarchyBeforeReport = countingCompanion.GetHierarchyCallCount;
            ArchiveReportSnapshot capturedReportSnapshot = null;
            int hierarchyCountAtReportWorkerStart = -1;
            string reportError = null;
            string generatedPath = null;

            bool reportOk = await coordinator.GenerateReportAsync(
                getUnsavedChanges: () => false,
                showNoFileOpen: _ => { },
                showError: err => reportError = err,
                confirmOpenGeneratedReport: path =>
                {
                    generatedPath = path;
                    return false;
                },
                generateReport: (snapshot, ct) =>
                {
                    capturedReportSnapshot = snapshot;
                    hierarchyCountAtReportWorkerStart = countingCompanion.GetHierarchyCallCount;
                    return ArchiveTransformer.GenerateReportTxt(snapshot, ct);
                });

            Assert.True(reportOk);
            Assert.Null(reportError);
            Assert.NotNull(capturedReportSnapshot);
            Assert.Equal(hierarchyBeforeReport, hierarchyCountAtReportWorkerStart);
            Assert.Equal(hierarchyBeforeReport + 1, countingCompanion.GetHierarchyCallCount);
            Assert.Null(capturedReportSnapshot.UnusedModels);
            Assert.Single(capturedReportSnapshot.ModelCandidates);
            Assert.NotNull(generatedPath);
            Assert.True(File.Exists(generatedPath));
            Assert.Contains("0 unused models out of 1 total.", File.ReadAllText(generatedPath), StringComparison.Ordinal);
        }
        finally
        {
            targetArchive.Dispose();
            companionArchive.Dispose();
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Cancellation_DuringReferenceIndexingAndEvilHopVerification_ThrowsCleanlyWithoutPartialOutput()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ip_cancel_deferred_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string dummyHipPath = Path.Combine(tempDir, "cancel.hip");
        File.WriteAllBytes(dummyHipPath, [1, 2, 3, 4]);

        var workspace = new MultiArchiveWorkspaceHost();
        var host = new HeadlessArchiveHost(workspace: workspace);
        var targetArchive = CreateHeadlessArchive(host, GameVersion.BFBB, Platform.GameCube, dummyHipPath);
        var companionArchive = CreateHeadlessArchive(host, GameVersion.BFBB, Platform.GameCube);
        workspace.Register(targetArchive);
        workspace.Register(companionArchive);

        try
        {
            var model = new AssetMODL("CANCEL_MODEL", []) { assetID = 0x76000001u };
            targetArchive.AddNewAsset(model, 0);

            for (int i = 0; i < 20; i++)
            {
                var plat = new PlatformAsset { Id = new AssetId(0x76000100u + (uint)i), Name = $"CANCEL_PLAT_{i:D2}" };
                plat.Physical.ModelId = new AssetId(0x76990000u + (uint)i);
                targetArchive.AddNewAssetHost(AssetHost.FromEvilHop(plat, GameVersion.BFBB, Platform.GameCube), 0);
            }

            CancellationTokenSource activeIndexCts = null;
            int visitedCompanionHosts = 0;
            for (int i = 0; i < 10; i++)
            {
                int index = i;
                var counter = new CountingReferenceAsset(
                    $"COMPANION_CANCEL_{i:D2}",
                    onGetHierarchy: () =>
                    {
                        visitedCompanionHosts++;
                        if (index == 2)
                            activeIndexCts?.Cancel();
                    });
                counter.assetID = 0x76100000u + (uint)i;
                companionArchive.AddNewAssetHost(AssetHost.FromLegacy(counter, Platform.GameCube), 0);
            }

            ArchiveVerificationSnapshot deferredVerify = ArchiveTransformer.CaptureDeferredVerificationSnapshot(targetArchive);
            ArchiveReportSnapshot deferredReport = ArchiveTransformer.CaptureDeferredReportSnapshot(targetArchive, unsavedChanges: false, host);

            // 1. Mid-indexing cancellation in OpenArchiveReferenceIndex.Build stops before visiting remaining hosts
            using (var indexCts = new CancellationTokenSource())
            {
                activeIndexCts = indexCts;
                visitedCompanionHosts = 0;
                Assert.Throws<OperationCanceledException>(
                    (Action)(() => OpenArchiveReferenceIndex.Build(deferredVerify.WorkspaceHosts, indexCts.Token)));
                Assert.Equal(3, visitedCompanionHosts);
            }

            // 2. Mid-indexing cancellation in VerifyArchive throws before verifying any assets
            using (var verifyIndexCts = new CancellationTokenSource())
            {
                activeIndexCts = verifyIndexCts;
                visitedCompanionHosts = 0;
                var progress = new RecordingProgress();
                Assert.Throws<OperationCanceledException>(
                    (Action)(() => ArchiveTransformer.VerifyArchive(deferredVerify, progress, verifyIndexCts.Token)));
                Assert.Equal(3, visitedCompanionHosts);
                Assert.Single(progress.Reports);
                Assert.Equal("Indexing archive references...", progress.Reports[0].Status);
            }

            // 3. Mid-indexing cancellation in GenerateReportTxt throws without writing _IP_Report.txt
            string expectedReportPath = Path.Combine(tempDir, Path.GetFileName(dummyHipPath) + "_IP_Report.txt");
            using (var reportIndexCts = new CancellationTokenSource())
            {
                activeIndexCts = reportIndexCts;
                visitedCompanionHosts = 0;
                Assert.Throws<OperationCanceledException>(
                    (Action)(() => ArchiveTransformer.GenerateReportTxt(deferredReport, reportIndexCts.Token)));
                Assert.Equal(3, visitedCompanionHosts);
                Assert.False(File.Exists(expectedReportPath));
            }

            // 4. Mid-run cancellation during deferred EvilHop verification stops cleanly after 5 entries
            activeIndexCts = null;
            using (var midVerifyCts = new CancellationTokenSource())
            {
                var progress = new CancellingProgress(cancelAtCompleted: 5, midVerifyCts);
                Assert.Throws<OperationCanceledException>(
                    (Action)(() => ArchiveTransformer.VerifyArchive(deferredVerify, progress, midVerifyCts.Token)));
                // Indexing report + Preparing report + 5 entry reports = 7 total
                Assert.Equal(7, progress.ReportCount);
            }
        }
        finally
        {
            targetArchive.Dispose();
            companionArchive.Dispose();
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact(Skip = "Manual Release microbenchmark; run explicitly to measure UI-phase time and allocations on the 2-archive, 2,000-asset workspace.")]
    public void Benchmark_TwoArchive2000Assets_DeferredVerificationAndReport_MeasuresUiPhaseReduction()
    {
        const int targetAssetCount = 1200;
        const int companionAssetCount = 800;
        const int warmupIterations = 35;
        const int measuredIterations = 25;

        string tempDir = Path.Combine(Path.GetTempPath(), "ip_bench_deferred_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string dummyHipPath = Path.Combine(tempDir, "bench.hip");
        File.WriteAllBytes(dummyHipPath, [1, 2, 3, 4]);

        var (targetHip, companionHop, _) = BuildTwoArchiveWorkspace(targetAssetCount, companionAssetCount, dummyHipPath);
        try
        {
            // Warmup JIT and caches
            for (int i = 0; i < warmupIterations; i++)
            {
                ArchiveVerificationSnapshot s1 = ArchiveTransformer.CaptureVerificationSnapshot(targetHip);
                string o1 = ArchiveTransformer.VerifyArchive(s1, progress: null, TestContext.Current.CancellationToken);
                ArchiveVerificationSnapshot s2 = ArchiveTransformer.CaptureDeferredVerificationSnapshot(targetHip);
                string o2 = ArchiveTransformer.VerifyArchive(s2, progress: null, TestContext.Current.CancellationToken);
                Assert.Equal(o1, o2);

                _ = ArchiveTransformer.CaptureReportSnapshot(targetHip, unsavedChanges: false);
                _ = ArchiveTransformer.CaptureDeferredReportSnapshot(targetHip, unsavedChanges: false);
            }

            double syncUiMsTotal = 0, syncWorkerMsTotal = 0;
            long syncUiAllocTotal = 0, syncWorkerAllocTotal = 0;
            double defUiMsTotal = 0, defWorkerMsTotal = 0;
            long defUiAllocTotal = 0, defWorkerAllocTotal = 0;

            for (int i = 0; i < measuredIterations; i++)
            {
                long a0 = GC.GetAllocatedBytesForCurrentThread();
                long t0 = Stopwatch.GetTimestamp();
                ArchiveVerificationSnapshot syncSnap = ArchiveTransformer.CaptureVerificationSnapshot(targetHip);
                long t1 = Stopwatch.GetTimestamp();
                long a1 = GC.GetAllocatedBytesForCurrentThread();
                string syncOut = ArchiveTransformer.VerifyArchive(syncSnap, progress: null, TestContext.Current.CancellationToken);
                long t2 = Stopwatch.GetTimestamp();
                long a2 = GC.GetAllocatedBytesForCurrentThread();

                syncUiMsTotal += (t1 - t0) * 1000.0 / Stopwatch.Frequency;
                syncWorkerMsTotal += (t2 - t1) * 1000.0 / Stopwatch.Frequency;
                syncUiAllocTotal += (a1 - a0);
                syncWorkerAllocTotal += (a2 - a1);

                long b0 = GC.GetAllocatedBytesForCurrentThread();
                long u0 = Stopwatch.GetTimestamp();
                ArchiveVerificationSnapshot defSnap = ArchiveTransformer.CaptureDeferredVerificationSnapshot(targetHip);
                long u1 = Stopwatch.GetTimestamp();
                long b1 = GC.GetAllocatedBytesForCurrentThread();
                string defOut = ArchiveTransformer.VerifyArchive(defSnap, progress: null, TestContext.Current.CancellationToken);
                long u2 = Stopwatch.GetTimestamp();
                long b2 = GC.GetAllocatedBytesForCurrentThread();

                defUiMsTotal += (u1 - u0) * 1000.0 / Stopwatch.Frequency;
                defWorkerMsTotal += (u2 - u1) * 1000.0 / Stopwatch.Frequency;
                defUiAllocTotal += (b1 - b0);
                defWorkerAllocTotal += (b2 - b1);

                Assert.Equal(syncOut, defOut);
            }

            double syncRepUiMsTotal = 0, defRepUiMsTotal = 0;
            long syncRepUiAllocTotal = 0, defRepUiAllocTotal = 0;
            for (int i = 0; i < measuredIterations; i++)
            {
                long a0 = GC.GetAllocatedBytesForCurrentThread();
                long t0 = Stopwatch.GetTimestamp();
                _ = ArchiveTransformer.CaptureReportSnapshot(targetHip, unsavedChanges: false);
                long t1 = Stopwatch.GetTimestamp();
                long a1 = GC.GetAllocatedBytesForCurrentThread();
                syncRepUiMsTotal += (t1 - t0) * 1000.0 / Stopwatch.Frequency;
                syncRepUiAllocTotal += (a1 - a0);

                long b0 = GC.GetAllocatedBytesForCurrentThread();
                long u0 = Stopwatch.GetTimestamp();
                _ = ArchiveTransformer.CaptureDeferredReportSnapshot(targetHip, unsavedChanges: false);
                long u1 = Stopwatch.GetTimestamp();
                long b1 = GC.GetAllocatedBytesForCurrentThread();
                defRepUiMsTotal += (u1 - u0) * 1000.0 / Stopwatch.Frequency;
                defRepUiAllocTotal += (b1 - b0);
            }

            double syncUiMs = syncUiMsTotal / measuredIterations;
            double syncWorkerMs = syncWorkerMsTotal / measuredIterations;
            double syncUiKiB = syncUiAllocTotal / (1024.0 * measuredIterations);
            double syncWorkerKiB = syncWorkerAllocTotal / (1024.0 * measuredIterations);

            double defUiMs = defUiMsTotal / measuredIterations;
            double defWorkerMs = defWorkerMsTotal / measuredIterations;
            double defUiKiB = defUiAllocTotal / (1024.0 * measuredIterations);
            double defWorkerKiB = defWorkerAllocTotal / (1024.0 * measuredIterations);

            double syncRepUiMs = syncRepUiMsTotal / measuredIterations;
            double syncRepUiKiB = syncRepUiAllocTotal / (1024.0 * measuredIterations);
            double defRepUiMs = defRepUiMsTotal / measuredIterations;
            double defRepUiKiB = defRepUiAllocTotal / (1024.0 * measuredIterations);

            TestContext.Current.TestOutputHelper?.WriteLine(
                $"VERIFY SYNC  (2000 assets): UI={syncUiMs:F3} ms ({syncUiKiB:F1} KiB), Worker={syncWorkerMs:F3} ms ({syncWorkerKiB:F1} KiB), UI%={syncUiMs / (syncUiMs + syncWorkerMs) * 100.0:F2}%");
            TestContext.Current.TestOutputHelper?.WriteLine(
                $"VERIFY DEFER (2000 assets): UI={defUiMs:F3} ms ({defUiKiB:F1} KiB), Worker={defWorkerMs:F3} ms ({defWorkerKiB:F1} KiB), UI%={defUiMs / (defUiMs + defWorkerMs) * 100.0:F2}%");
            TestContext.Current.TestOutputHelper?.WriteLine(
                $"REPORT UI    (2000 assets): Sync={syncRepUiMs:F3} ms ({syncRepUiKiB:F1} KiB), Defer={defRepUiMs:F3} ms ({defRepUiKiB:F1} KiB)");
        }
        finally
        {
            targetHip.Dispose();
            companionHop.Dispose();
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
