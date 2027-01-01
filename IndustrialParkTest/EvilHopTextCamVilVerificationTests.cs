using EvilHop.Assets;
using EvilHop.Common;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using RenderWareFile.Sections;
using RenderWareFile.Textures;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Xunit;
using IpAsset = IndustrialPark.Assets.Asset;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public sealed class EvilHopTextCamVilVerificationTests
{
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

    private sealed class SingleArchiveWorkspaceHost : IArchiveWorkspaceHost
    {
        public Archive Archive { get; set; }
        public IEnumerable<Archive> OpenArchives => Archive != null ? [Archive] : [];
        public Archive FindArchiveContainingAsset(uint assetID) => Archive != null && Archive.ContainsAsset(assetID) ? Archive : null;
        public Archive FindArchiveContainingAsset(IpAsset asset) => asset != null && Archive != null && Archive.ContainsAsset(asset.assetID) ? Archive : null;
        public void CloseAssetEditor(IpAsset asset) { }
        public void CloseAssetEditor(AssetHost host) { }
        public void RegisterArchiveSubscriptions(Archive archive) { }
    }

    private sealed class TestArchiveHost(IArchiveWorkspaceHost workspace) : IArchiveHost
    {
        public IArchivePromptService Prompts => HeadlessArchiveHost.Instance.Prompts;
        public IArchiveWorkspaceHost Workspace { get; } = workspace;
        public IArchiveDisplaySink Display => HeadlessArchiveHost.Instance.Display;
        public IRaycastProvider Raycast => HeadlessArchiveHost.Instance.Raycast;
        public IUndoTransactionHost Undo => HeadlessArchiveHost.Instance.Undo;
        public IResourcePathProvider Resources => HeadlessArchiveHost.Instance.Resources;
    }

    private static Archive CreateHeadlessArchive(
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube,
        IArchiveHost host = null)
    {
        var archive = new Archive(
            platform,
            game,
            DateTime.UnixEpoch,
            "EVILHOP_TEXT_CAM_VIL_TEST",
            autoLayers: false,
            addDefaultAssets: false,
            subscriptions: false,
            host: host ?? HeadlessArchiveHost.Instance);
        archive.AddLayer(LayerType.Default);
        return archive;
    }

    private static AssetRWTX CreateSyntheticTextureAsset(string assetName)
    {
        var rwVersion = new RWVersion(3, 5, 0, 0);
        byte[] pixels = new byte[2 * 2 * 4];
        var native = new TextureNative_0015
        {
            textureNativeStruct = new TextureNativeStruct_0001
            {
                textureName = assetName,
                alphaName = "",
                width = 2,
                height = 2,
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

    [Fact]
    public void TextMarkupReferenceParser_MatchesLegacyParsingAndHandlesEdgeCases()
    {
        Assert.Empty(TextMarkupReferenceParser.ExtractAssetNames(null));
        Assert.Empty(TextMarkupReferenceParser.ExtractAssetNames(string.Empty));
        Assert.Empty(TextMarkupReferenceParser.ExtractAssetNames("Plain dialogue without tags."));
        Assert.Empty(TextMarkupReferenceParser.ExtractAssetNames("{insert:}{i:}{tex:}{sound:}{timer:};speaker=}{insert:unclosed"));

        const string sample =
            "Hello {insert:INS_ASSET} and {i:SHORT_ASSET} " +
            "{tex:ICON_TEX;width=32;speaker=SPEAKER_NPC} " +
            "{sound:SFX_VOICE;vol=100} {timer:TIMER_A} plain";

        IReadOnlyList<string> parsed = TextMarkupReferenceParser.ExtractAssetNames(sample);
        Assert.Equal(
            ["INS_ASSET", "SHORT_ASSET", "ICON_TEX", "SPEAKER_NPC", "SFX_VOICE", "TIMER_A"],
            parsed);

        var legacyText = new AssetTEXT("LEGACY_TEXT") { Text = sample };
        List<uint> legacyHierarchy = legacyText.GetHierarchy();
        foreach (string name in parsed)
        {
            uint rawHash = BKDRHash.Calculate(name);
            uint rw3Hash = BKDRHash.Calculate(name + ".RW3");
            Assert.True(legacyText.HasReference(rawHash), $"Legacy AssetTEXT should reference raw hash for {name}");
            Assert.True(legacyText.HasReference(rw3Hash), $"Legacy AssetTEXT should reference .RW3 hash for {name}");
            Assert.Contains(rawHash, legacyHierarchy);
            Assert.Contains(rw3Hash, legacyHierarchy);
        }
    }

    [Fact]
    public void EvilHopTextAsset_HasReference_GetHierarchy_AndCollectHierarchy_CoverAllSixMarkupTags()
    {
        string[] expectedNames =
        [
            "TAG_INSERT",
            "TAG_SHORT",
            "TAG_TEX",
            "TAG_SPEAKER",
            "TAG_SOUND",
            "TAG_TIMER"
        ];

        var textAsset = new TextAsset
        {
            Id = new AssetId(BKDRHash.Calculate("EVIL_TEXT_TAGS")),
            Name = "EVIL_TEXT_TAGS",
            Text =
                "{insert:TAG_INSERT} {i:TAG_SHORT} " +
                "{tex:TAG_TEX;speaker=TAG_SPEAKER} " +
                "{sound:TAG_SOUND;pitch=1} {timer:TAG_TIMER}"
        };

        AssetHost host = AssetHost.FromEvilHop(textAsset, GameVersion.BFBB, Platform.GameCube);

        List<uint> hierarchy = host.GetHierarchy();
        var collected = new HashSet<uint>();
        host.CollectHierarchy(collected);

        Assert.Equal(hierarchy.Count, collected.Count);
        Assert.True(collected.SetEquals(hierarchy));

        foreach (string name in expectedNames)
        {
            uint rawHash = BKDRHash.Calculate(name);
            uint rw3Hash = BKDRHash.Calculate(name + ".RW3");

            Assert.True(host.HasReference(rawHash), $"Expected HasReference raw match for {name}");
            Assert.True(host.HasReference(rw3Hash), $"Expected HasReference .RW3 match for {name}");
            Assert.Contains(rawHash, hierarchy);
            Assert.Contains(rw3Hash, hierarchy);
            Assert.Contains(rawHash, collected);
            Assert.Contains(rw3Hash, collected);
        }

        Assert.False(host.HasReference(BKDRHash.Calculate("UNREFERENCED_ASSET")));

        // ReplaceReferences must not alter TextAsset.Text (matching legacy AssetTEXT)
        string originalText = textAsset.Text;
        Assert.False(host.ReplaceReferences(BKDRHash.Calculate("TAG_INSERT"), BKDRHash.Calculate("TAG_REPLACED")));
        Assert.Equal(originalText, textAsset.Text);

        // Generic string properties on non-TextAsset EvilHop assets must not be scanned as markup
        var portal = new PortalAsset
        {
            Id = new AssetId(0x70100001u),
            Name = "PORTAL_WITH_MARKUP_STRING",
            SceneId = "{tex:TAG_TEX}"
        };
        AssetHost portalHost = AssetHost.FromEvilHop(portal, GameVersion.BFBB, Platform.GameCube);
        Assert.False(portalHost.HasReference(BKDRHash.Calculate("TAG_TEX")));
        Assert.False(portalHost.HasReference(BKDRHash.Calculate("TAG_TEX.RW3")));
    }

    [Fact]
    public void EvilHopTextAsset_NullOrEmptyText_DoesNotThrowAcrossTraversalAndVerification()
    {
        var nullText = new TextAsset
        {
            Id = new AssetId(0x70100010u),
            Name = "NULL_TEXT",
            Text = null
        };
        var emptyText = new TextAsset
        {
            Id = new AssetId(0x70100011u),
            Name = "EMPTY_TEXT",
            Text = string.Empty
        };

        foreach (TextAsset textAsset in new[] { nullText, emptyText })
        {
            AssetHost host = AssetHost.FromEvilHop(textAsset, GameVersion.BFBB, Platform.GameCube);
            Assert.False(host.HasReference(BKDRHash.Calculate("ANYTHING")));
            Assert.Empty(host.GetHierarchy());

            var collected = new HashSet<uint>();
            host.CollectHierarchy(collected);
            Assert.Empty(collected);

            var verifier = new DefaultAssetVerificationService(HeadlessArchiveContext.Instance, game: GameVersion.BFBB);
            var diagnostics = new List<string>();
            verifier.VerifyAsset(textAsset, diagnostics);
            Assert.Empty(diagnostics);
        }

        var archive = CreateHeadlessArchive(GameVersion.BFBB, Platform.GameCube);
        try
        {
            archive.AddNewAssetHost(AssetHost.FromEvilHop(nullText, GameVersion.BFBB, Platform.GameCube), 0);
            archive.AddNewAssetHost(AssetHost.FromEvilHop(emptyText, GameVersion.BFBB, Platform.GameCube), 0);

            string liveReport = archive.Transformer.VerifyArchive(progress: null, TestContext.Current.CancellationToken);
            ArchiveVerificationSnapshot snapshot = ArchiveTransformer.CaptureVerificationSnapshot(archive, new StubArchiveContext());
            string snapshotReport = ArchiveTransformer.VerifyArchive(snapshot, progress: null, TestContext.Current.CancellationToken);

            Assert.Equal(string.Empty, liveReport);
            Assert.Equal(string.Empty, snapshotReport);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void EvilHopTextAsset_MarkupReferences_PreventUnusedTextureAndModelFalsePositives()
    {
        var workspace = new SingleArchiveWorkspaceHost();
        var hostService = new TestArchiveHost(workspace);
        var archive = CreateHeadlessArchive(GameVersion.BFBB, Platform.GameCube, hostService);
        workspace.Archive = archive;

        try
        {
            var usedTexture = CreateSyntheticTextureAsset("TEXT_ONLY_ICON.RW3");
            var unusedTexture = CreateSyntheticTextureAsset("ACTUALLY_UNUSED_TEX.RW3");
            var usedModel = new AssetMODL("TEXT_ONLY_MODEL", Array.Empty<byte>());
            var unusedModel = new AssetMODL("ACTUALLY_UNUSED_MODEL", Array.Empty<byte>());

            var textAsset = new TextAsset
            {
                Id = new AssetId(BKDRHash.Calculate("DIALOGUE_WITH_REFS")),
                Name = "DIALOGUE_WITH_REFS",
                Text = "Icon: {tex:TEXT_ONLY_ICON;w=32} Insert: {insert:TEXT_ONLY_MODEL}"
            };

            archive.AddNewAssetHost(AssetHost.FromLegacy(usedTexture, Platform.GameCube), 0);
            archive.AddNewAssetHost(AssetHost.FromLegacy(unusedTexture, Platform.GameCube), 0);
            archive.AddNewAssetHost(AssetHost.FromLegacy(usedModel, Platform.GameCube), 0);
            archive.AddNewAssetHost(AssetHost.FromLegacy(unusedModel, Platform.GameCube), 0);
            archive.AddNewAssetHost(AssetHost.FromEvilHop(textAsset, GameVersion.BFBB, Platform.GameCube), 0);

            OpenArchiveReferenceIndex index = OpenArchiveReferenceIndex.Build(workspace);
            Assert.True(index.HasReference(usedTexture.assetID));
            Assert.False(index.HasReference(unusedTexture.assetID));
            Assert.True(index.HasReference(usedModel.assetID));
            Assert.False(index.HasReference(unusedModel.assetID));

            string liveReport = archive.Transformer.VerifyArchive(progress: null, TestContext.Current.CancellationToken);
            ArchiveVerificationSnapshot snapshot = ArchiveTransformer.CaptureVerificationSnapshot(archive);
            string snapshotReport = ArchiveTransformer.VerifyArchive(snapshot, progress: null, TestContext.Current.CancellationToken);
            ArchiveVerificationSnapshot deferredSnapshot = ArchiveTransformer.CaptureDeferredVerificationSnapshot(archive);
            string deferredReport = ArchiveTransformer.VerifyArchive(deferredSnapshot, progress: null, TestContext.Current.CancellationToken);

            foreach (string report in new[] { liveReport, snapshotReport, deferredReport })
            {
                Assert.DoesNotContain("TEXT_ONLY_ICON.RW3: Texture appears unused; no references found.", report, StringComparison.Ordinal);
                Assert.Contains("ACTUALLY_UNUSED_TEX.RW3: Texture appears unused; no references found.", report, StringComparison.Ordinal);
            }

            ArchiveReportSnapshot reportSnapshot = ArchiveReportGenerator.CaptureReportSnapshot(archive, unsavedChanges: false, hostService);
            Assert.DoesNotContain(reportSnapshot.UnusedModels, m => m.AssetID == usedModel.assetID);
            Assert.Contains(reportSnapshot.UnusedModels, m => m.AssetID == unusedModel.assetID);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void EvilHopTextAsset_BrokenAndFallbackMarkupTags_ReportExactLegacyDiagnostics_LiveAndSnapshot()
    {
        uint extSoundId = BKDRHash.Calculate("EXT_SOUND");
        uint extTexRw3Id = BKDRHash.Calculate("EXT_TEX.RW3");
        var fallbackContext = new StubArchiveContext(extSoundId, extTexRw3Id);

        IArchiveContext previousContext = AssetServices.ArchiveContext;
        AssetServices.ArchiveContext = fallbackContext;

        var archive = CreateHeadlessArchive(GameVersion.BFBB, Platform.GameCube);
        try
        {
            var localTimer = new TimerAsset
            {
                Id = new AssetId(BKDRHash.Calculate("LOCAL_TIMER")),
                Name = "LOCAL_TIMER",
                Seconds = 2f
            };
            var textAsset = new TextAsset
            {
                Id = new AssetId(BKDRHash.Calculate("TEXT_WITH_BROKEN_TAGS")),
                Name = "TEXT_WITH_BROKEN_TAGS",
                Text =
                    "{timer:LOCAL_TIMER} {sound:EXT_SOUND;vol=100} {tex:EXT_TEX;w=16} " +
                    "{insert:MISSING_INSERT} {i:MISSING_SHORT} {tex:MISSING_TEX;speaker=MISSING_SPEAKER}"
            };

            archive.AddNewAssetHost(AssetHost.FromEvilHop(localTimer, GameVersion.BFBB, Platform.GameCube), 0);
            archive.AddNewAssetHost(AssetHost.FromEvilHop(textAsset, GameVersion.BFBB, Platform.GameCube), 0);

            string liveReport = archive.Transformer.VerifyArchive(progress: null, TestContext.Current.CancellationToken);
            ArchiveVerificationSnapshot snapshot = ArchiveTransformer.CaptureVerificationSnapshot(archive, fallbackContext);
            string snapshotReport = ArchiveTransformer.VerifyArchive(snapshot, progress: null, TestContext.Current.CancellationToken);
            ArchiveVerificationSnapshot deferredSnapshot = ArchiveTransformer.CaptureDeferredVerificationSnapshot(archive, fallbackContext);
            string deferredReport = ArchiveTransformer.VerifyArchive(deferredSnapshot, progress: null, TestContext.Current.CancellationToken);

            Assert.Equal(liveReport, snapshotReport);
            Assert.Equal(liveReport, deferredReport);

            Assert.Contains("No open archive contains asset MISSING_INSERT, which is referenced in this asset.", liveReport, StringComparison.Ordinal);
            Assert.Contains("No open archive contains asset MISSING_SHORT, which is referenced in this asset.", liveReport, StringComparison.Ordinal);
            Assert.Contains("No open archive contains asset MISSING_TEX, which is referenced in this asset.", liveReport, StringComparison.Ordinal);
            Assert.Contains("No open archive contains asset MISSING_SPEAKER, which is referenced in this asset.", liveReport, StringComparison.Ordinal);

            Assert.DoesNotContain("LOCAL_TIMER", liveReport, StringComparison.Ordinal);
            Assert.DoesNotContain("EXT_SOUND", liveReport, StringComparison.Ordinal);
            Assert.DoesNotContain("EXT_TEX", liveReport, StringComparison.Ordinal);
        }
        finally
        {
            archive.Dispose();
            AssetServices.ArchiveContext = previousContext;
        }
    }

    [Fact]
    public void EvilHopCameraAsset_NonUnitVectors_ReportExactLegacyDiagnostics_LiveAndSnapshot()
    {
        var archive = CreateHeadlessArchive(GameVersion.BFBB, Platform.GameCube);
        try
        {
            var validCam = new FollowCameraAsset
            {
                Id = new AssetId(0x70200001u),
                Name = "A_VALID_CAM",
                Forward = Vector3.UnitZ,
                Up = Vector3.UnitY,
                Left = Vector3.UnitX
            };

            var invalidCam = new StaticCameraAsset
            {
                Id = new AssetId(0x70200002u),
                Name = "B_INVALID_CAM",
                Forward = new Vector3(2f, 0f, 0f),
                Up = Vector3.Zero,
                Left = new Vector3(0f, 0f, 3f)
            };

            archive.AddNewAssetHost(AssetHost.FromEvilHop(validCam, GameVersion.BFBB, Platform.GameCube), 0);
            archive.AddNewAssetHost(AssetHost.FromEvilHop(invalidCam, GameVersion.BFBB, Platform.GameCube), 0);

            string liveReport = archive.Transformer.VerifyArchive(progress: null, TestContext.Current.CancellationToken);
            ArchiveVerificationSnapshot snapshot = ArchiveTransformer.CaptureVerificationSnapshot(archive);
            string snapshotReport = ArchiveTransformer.VerifyArchive(snapshot, progress: null, TestContext.Current.CancellationToken);
            ArchiveVerificationSnapshot deferredSnapshot = ArchiveTransformer.CaptureDeferredVerificationSnapshot(archive);
            string deferredReport = ArchiveTransformer.VerifyArchive(deferredSnapshot, progress: null, TestContext.Current.CancellationToken);

            Assert.Equal(liveReport, snapshotReport);
            Assert.Equal(liveReport, deferredReport);

            Assert.DoesNotContain("A_VALID_CAM", liveReport, StringComparison.Ordinal);
            Assert.Contains("B_INVALID_CAM: Forward vector seems to not be normalized.", liveReport, StringComparison.Ordinal);
            Assert.Contains("B_INVALID_CAM: Up vector seems to not be normalized.", liveReport, StringComparison.Ordinal);
            Assert.Contains("B_INVALID_CAM: Left vector seems to not be normalized.", liveReport, StringComparison.Ordinal);
        }
        finally
        {
            archive.Dispose();
        }
    }

    [Fact]
    public void EvilHopVillainAsset_BfbbNpcTypeCheck_FlagsUnknownOnlyInBfbb_LiveAndSnapshot()
    {
        const uint unknownNpcId = 0xDEADBEEFu;

        var bfbbArchive = CreateHeadlessArchive(GameVersion.BFBB, Platform.GameCube);
        try
        {
            var validVil = new VillainAsset
            {
                Id = new AssetId(0x70300001u),
                Name = "A_VALID_VIL",
                NpcModelId = new AssetId((uint)NpcType_BFBB.robot_0a_fodder_bind)
            };
            var unknownVil = new VillainAsset
            {
                Id = new AssetId(0x70300002u),
                Name = "B_UNKNOWN_VIL",
                NpcModelId = new AssetId(unknownNpcId)
            };

            bfbbArchive.AddNewAssetHost(AssetHost.FromEvilHop(validVil, GameVersion.BFBB, Platform.GameCube), 0);
            bfbbArchive.AddNewAssetHost(AssetHost.FromEvilHop(unknownVil, GameVersion.BFBB, Platform.GameCube), 0);

            string liveReport = bfbbArchive.Transformer.VerifyArchive(progress: null, TestContext.Current.CancellationToken);
            ArchiveVerificationSnapshot snapshot = ArchiveTransformer.CaptureVerificationSnapshot(bfbbArchive);
            string snapshotReport = ArchiveTransformer.VerifyArchive(snapshot, progress: null, TestContext.Current.CancellationToken);
            ArchiveVerificationSnapshot deferredSnapshot = ArchiveTransformer.CaptureDeferredVerificationSnapshot(bfbbArchive);
            string deferredReport = ArchiveTransformer.VerifyArchive(deferredSnapshot, progress: null, TestContext.Current.CancellationToken);

            Assert.Equal(liveReport, snapshotReport);
            Assert.Equal(liveReport, deferredReport);

            Assert.DoesNotContain("A_VALID_VIL: Unknown NpcType", liveReport, StringComparison.Ordinal);
            Assert.Contains("B_UNKNOWN_VIL: Unknown NpcType 0xDEADBEEF", liveReport, StringComparison.Ordinal);
        }
        finally
        {
            bfbbArchive.Dispose();
        }

        foreach (GameVersion nonBfbbGame in new[] { GameVersion.Incredibles, GameVersion.TSSM })
        {
            var otherArchive = CreateHeadlessArchive(nonBfbbGame, Platform.GameCube);
            try
            {
                var otherVil = new VillainAsset
                {
                    Id = new AssetId(0x70300003u),
                    Name = "NON_BFBB_VIL",
                    NpcModelId = new AssetId(unknownNpcId)
                };
                otherArchive.AddNewAssetHost(AssetHost.FromEvilHop(otherVil, nonBfbbGame, Platform.GameCube), 0);

                string liveReport = otherArchive.Transformer.VerifyArchive(progress: null, TestContext.Current.CancellationToken);
                ArchiveVerificationSnapshot snapshot = ArchiveTransformer.CaptureVerificationSnapshot(otherArchive);
                string snapshotReport = ArchiveTransformer.VerifyArchive(snapshot, progress: null, TestContext.Current.CancellationToken);
                ArchiveVerificationSnapshot deferredSnapshot = ArchiveTransformer.CaptureDeferredVerificationSnapshot(otherArchive);
                string deferredReport = ArchiveTransformer.VerifyArchive(deferredSnapshot, progress: null, TestContext.Current.CancellationToken);

                Assert.Equal(liveReport, snapshotReport);
                Assert.Equal(liveReport, deferredReport);
                Assert.DoesNotContain("Unknown NpcType", liveReport, StringComparison.Ordinal);
            }
            finally
            {
                otherArchive.Dispose();
            }
        }
    }
}
