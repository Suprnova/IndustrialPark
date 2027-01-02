using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using EvilAssetId = EvilHop.Common.AssetId;
using EvilMovePointAsset = EvilHop.Assets.MovePointAsset;
using EvilSimpleObjectAsset = EvilHop.Assets.SimpleObjectAsset;
using EvilTriggerAsset = EvilHop.Assets.TriggerAsset;

namespace IndustrialParkTest.Archives;

public class ArchiveTransformerCollaboratorTests
{
    private sealed class ConfigurablePromptService : IArchivePromptService
    {
        public ArchiveHeaderEditResult? HeaderEditResult { get; set; }
        public bool ConfirmResult { get; set; } = true;
        public List<string> Messages { get; } = [];

        public void ShowMessage(string message, string title = null, ArchivePromptIcon icon = ArchivePromptIcon.None)
            => Messages.Add(message);
        public bool Confirm(string message, string title = null, ArchivePromptIcon icon = ArchivePromptIcon.Question) => ConfirmResult;
        public ArchiveHeaderEditResult? PromptEditArchiveHeader(Platform currentPlatform, GameVersion currentGame, int currentCreatedDate, string currentCreatedDateString) => HeaderEditResult;
        public byte[] PromptChangeRenderWareVersion(string assetName, byte[] data, ref RWVersion? targetVersion, ref bool rememberForAll) => data;
    }

    private sealed class RecordingWorkspaceHost : IArchiveWorkspaceHost
    {
        private readonly List<Archive> openArchives;

        public RecordingWorkspaceHost(params Archive[] archives)
        {
            openArchives = [.. archives];
        }

        public List<uint> ClosedEditorAssetIds { get; } = [];
        public IEnumerable<Archive> OpenArchives => openArchives;

        public Archive FindArchiveContainingAsset(uint assetID) => openArchives.FirstOrDefault(a => a.ContainsAsset(assetID));
        public Archive FindArchiveContainingAsset(Asset asset) => asset == null ? null : FindArchiveContainingAsset(asset.assetID);
        public void CloseAssetEditor(AssetHost assetHost)
        {
            if (assetHost != null)
                ClosedEditorAssetIds.Add(assetHost.AssetID);
        }
        public void CloseAssetEditor(Asset asset)
        {
            if (asset != null)
                ClosedEditorAssetIds.Add(asset.assetID);
        }
        public void RegisterArchiveSubscriptions(Archive archive) { }
    }

    private sealed class DictionaryArchiveContext : IArchiveContext
    {
        private readonly Dictionary<uint, string> assets;

        public DictionaryArchiveContext(Dictionary<uint, string> assets) => this.assets = assets;

        public bool AssetExists(uint assetID) => assets.ContainsKey(assetID);
        public bool TryGetHost(uint assetID, out AssetHost host) { host = null; return false; }
        public bool TryGetAsset(uint assetID, out Asset asset) { asset = null; return false; }
        public bool TryGetAsset<T>(uint assetID, out T asset) where T : Asset { asset = null; return false; }
        public string GetAssetName(uint assetID) => assets.TryGetValue(assetID, out string name) ? name : $"0x{assetID:X8}";
        public bool ContainsAssetInOpenArchives(uint assetID) => assets.ContainsKey(assetID);
    }

    private static Archive CreateArchive(
        Platform platform = Platform.GameCube,
        GameVersion game = GameVersion.BFBB,
        bool autoLayers = false,
        IArchiveHost host = null)
    {
        var archive = new Archive(
            platform,
            game,
            DateTime.UnixEpoch,
            "1970-01-01",
            autoLayers: autoLayers,
            addDefaultAssets: false,
            subscriptions: false,
            host: host ?? HeadlessArchiveHost.Instance);
        if (!autoLayers)
            archive.AddLayer(LayerType.Default);
        return archive;
    }

    [Fact]
    public void ArchivePackConverter_EditPackUpdatesHeaderAndClosesEditors()
    {
        var prompts = new ConfigurablePromptService
        {
            HeaderEditResult = new ArchiveHeaderEditResult(
                Platform.PlayStation2,
                GameVersion.BFBB,
                new DateTime(2003, 10, 31, 0, 0, 0, DateTimeKind.Utc),
                "2003-10-31")
        };
        var workspace = new RecordingWorkspaceHost();
        var host = new HeadlessArchiveHost(prompts: prompts, workspace: workspace);
        var archive = CreateArchive(Platform.GameCube, GameVersion.BFBB, host: host);

        var movePoint = new EvilMovePointAsset { Id = new EvilAssetId(0x11223344u), Name = "TEST_MVPT" };
        archive.AddNewAssetHost(AssetHost.FromEvilHop(movePoint, GameVersion.BFBB, Platform.GameCube), 0);

        bool edited = archive.Transformer.EditPack(out var unconvertable);
        Assert.True(edited);
        Assert.NotNull(unconvertable);
        Assert.Equal(Platform.PlayStation2, archive.Platform);
        Assert.Contains(0x11223344u, workspace.ClosedEditorAssetIds);
    }

    [Fact]
    public void ArchivePackConverter_SetAutoLayersTogglesCleanly()
    {
        var archive = CreateArchive(autoLayers: false);
        var movePoint = new EvilMovePointAsset { Id = new EvilAssetId(0x22334455u), Name = "LAYER_MVPT" };
        archive.AddNewAssetHost(AssetHost.FromEvilHop(movePoint, GameVersion.BFBB, Platform.GameCube), 0);

        Assert.False(archive.AutoLayers);
        Assert.True(archive.Transformer.SetAutoLayers(true));
        Assert.True(archive.AutoLayers);
        Assert.Equal(0, archive.LayerCount);

        Assert.True(archive.Transformer.SetAutoLayers(false));
        Assert.False(archive.AutoLayers);
        Assert.True(archive.LayerCount > 0);
    }

    [Fact]
    public void OpenArchiveReferenceIndex_ResolvesCrossArchiveReferences()
    {
        var archiveA = CreateArchive();
        var archiveB = CreateArchive();

        var target = new EvilMovePointAsset { Id = new EvilAssetId(0xAAAA1111u), Name = "TARGET_MVPT" };
        archiveA.AddNewAssetHost(AssetHost.FromEvilHop(target, GameVersion.BFBB, Platform.GameCube), 0);

        var referrer = new EvilSimpleObjectAsset { Id = new EvilAssetId(0xBBBB2222u), Name = "REF_SIMP" };
        referrer.Physical.ModelId = new EvilAssetId(0xAAAA1111u);
        archiveB.AddNewAssetHost(AssetHost.FromEvilHop(referrer, GameVersion.BFBB, Platform.GameCube), 0);

        var workspace = new RecordingWorkspaceHost(archiveA, archiveB);
        var index = OpenArchiveReferenceIndex.Build(workspace);

        Assert.True(index.HasReference(0xAAAA1111u));
        Assert.False(index.HasReference(0xCCCCCCCCu));
    }

    [Fact]
    public void ArchiveReportGenerator_CapturesSnapshotAndGeneratesFormattedReport()
    {
        string tempHip = Path.Combine(Path.GetTempPath(), $"ip_report_{Guid.NewGuid():N}.hip");
        string reportPath = null;
        try
        {
            var archive = CreateArchive();
            var movePoint = new EvilMovePointAsset { Id = new EvilAssetId(0x10101010u), Name = "REPORT_MVPT" };
            archive.AddNewAssetHost(AssetHost.FromEvilHop(movePoint, GameVersion.BFBB, Platform.GameCube), 0);
            archive.Save(tempHip);
            var opened = Archive.Open(tempHip, new ArchiveOpenOptions
            {
                Subscriptions = false,
                KnownPlatform = Platform.GameCube,
                ResolveUnknownGame = _ => GameVersion.BFBB
            }).Archive;

            var snapshot = ArchiveReportGenerator.CaptureReportSnapshot(opened, unsavedChanges: false);
            reportPath = ArchiveReportGenerator.GenerateReportTxt(snapshot, TestContext.Current.CancellationToken);

            Assert.True(File.Exists(reportPath));
            string report = File.ReadAllText(reportPath);
            Assert.Contains("REPORT_MVPT", report);
            Assert.Contains("GameCube", report);
        }
        finally
        {
            if (File.Exists(tempHip))
                File.Delete(tempHip);
            if (!string.IsNullOrEmpty(reportPath) && File.Exists(reportPath))
                File.Delete(reportPath);
        }
    }

    [Fact]
    public void ArchiveVerificationService_DetectsMissingReferencesAndUsesInjectedContext()
    {
        var archive = CreateArchive();
        var referrer = new EvilMovePointAsset
        {
            Id = new EvilAssetId(0x30303030u),
            Name = "BROKEN_MVPT"
        };
        referrer.Links.Add(new EvilHop.Assets.Link
        {
            SourceEvent = (short)BFBBEvent.SceneBegin,
            DestinationEvent = (short)BFBBEvent.Enable,
            DestinationAssetId = new EvilAssetId(0xDEADBEEFu)
        });
        archive.AddNewAssetHost(AssetHost.FromEvilHop(referrer, GameVersion.BFBB, Platform.GameCube), 0);

        var snapshotWithoutExternal = ArchiveVerificationSnapshotCapturer.Capture(archive, fallbackContext: null);
        string reportWithoutExternal = ArchiveVerificationService.VerifyArchive(
            snapshotWithoutExternal,
            progress: null,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.Contains("BROKEN_MVPT", reportWithoutExternal);
        Assert.Contains("DEADBEEF", reportWithoutExternal, StringComparison.OrdinalIgnoreCase);

        var externalContext = new DictionaryArchiveContext(new Dictionary<uint, string>
        {
            [0xDEADBEEFu] = "EXT_TARGET"
        });
        var snapshotWithExternal = ArchiveVerificationSnapshotCapturer.Capture(archive, fallbackContext: externalContext);
        string reportWithExternal = ArchiveVerificationService.VerifyArchive(
            snapshotWithExternal,
            progress: null,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.DoesNotContain("DEADBEEF", reportWithExternal, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ArchiveHipImportService_ImportsAssetsFromSavedHipFile()
    {
        string tempHip = Path.Combine(Path.GetTempPath(), $"ip_import_hip_{Guid.NewGuid():N}.hip");
        try
        {
            var source = CreateArchive();
            source.AddNewAssetHost(
                AssetHost.FromEvilHop(new EvilTriggerAsset { Id = new EvilAssetId(0x55556666u), Name = "IMPORTED_TRIG" }, GameVersion.BFBB, Platform.GameCube),
                0);
            source.Save(tempHip);

            var prompts = new ConfigurablePromptService { ConfirmResult = true };
            var host = new HeadlessArchiveHost(prompts: prompts);
            var target = CreateArchive(host: host);

            var imported = target.Transformer.ImportHip(tempHip, forceOverwrite: true, knownGame: GameVersion.BFBB);
            Assert.NotNull(imported);
            Assert.True(target.ContainsAsset(0x55556666u));
        }
        finally
        {
            if (File.Exists(tempHip))
                File.Delete(tempHip);
        }
    }
}
