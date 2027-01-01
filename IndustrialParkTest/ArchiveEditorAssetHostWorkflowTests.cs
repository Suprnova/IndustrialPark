using EvilHop.Assets;
using EvilHop.Serialization;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Undo;
using RenderWareFile;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using EvilAsset = EvilHop.Assets.Asset;
using EvilLink = EvilHop.Assets.Link;
using LegacyAsset = IndustrialPark.Assets.Asset;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialParkTest;

public sealed class ArchiveEditorAssetHostWorkflowTests
{
    private static Archive CreateArchive(
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube,
        IArchiveHost host = null) =>
        new(platform, game, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), "2026-01-01",
            autoLayers: false, addDefaultAssets: false, subscriptions: false, host: host ?? HeadlessArchiveHost.Instance);

    private static AssetHost CreateEvilHopMarkerHost(string name, NumVector3 position, GameVersion game = GameVersion.BFBB, Platform platform = Platform.GameCube)
    {
        var marker = new MarkerAsset
        {
            Id = new AssetId(new AssetID(name)),
            Name = name,
            Position = position
        };
        return AssetHost.FromEvilHop(marker, game, platform);
    }

    private static AssetRecord CreateEvilHopRecord(EvilAsset evilAsset, AssetType assetType, GameVersion game = GameVersion.BFBB, Platform platform = Platform.GameCube)
    {
        var profile = Serializer.Create(game, platform).Profile;
        byte[] bytes = AssetCodec.Write(evilAsset, profile);
        return new AssetRecord
        {
            AssetID = evilAsset.Id.Value,
            AssetKind = new AssetKind(assetType),
            Flags = AssetFlags.SourceVirtual,
            AssetName = evilAsset.Name ?? "",
            AssetFileName = "",
            Checksum = 0,
            Data = bytes,
            Game = game,
            Platform = platform,
            Alignment = 0,
            FileSize = bytes.Length
        };
    }

    private sealed class FakeEditor(IReadOnlyList<AssetHost> selectedHosts)
    {
        public IReadOnlyList<AssetHost> SelectedHosts { get; } = selectedHosts;
        public bool HasSelectedAssets => SelectedHosts.Count > 0;
    }

    private sealed class FakePromptService(ArchiveHeaderEditResult? headerResult) : IArchivePromptService
    {
        public void ShowMessage(string message, string title = null, ArchivePromptIcon icon = ArchivePromptIcon.None) { }
        public bool Confirm(string message, string title = null, ArchivePromptIcon icon = ArchivePromptIcon.Question) => false;
        public ArchiveHeaderEditResult? PromptEditArchiveHeader(Platform currentPlatform, GameVersion currentGame, int currentCreatedDate, string currentCreatedDateString) => headerResult;
        public byte[] PromptChangeRenderWareVersion(string assetName, byte[] data, ref RWVersion? targetVersion, ref bool rememberForAll) => data;
    }

    private sealed class RecordingWorkspaceHost : IArchiveWorkspaceHost
    {
        public List<AssetHost> ClosedHosts { get; } = [];
        public List<LegacyAsset> ClosedLegacyAssets { get; } = [];
        public IEnumerable<Archive> OpenArchives => Array.Empty<Archive>();
        public Archive FindArchiveContainingAsset(uint assetID) => null;
        public Archive FindArchiveContainingAsset(LegacyAsset asset) => null;
        public void CloseAssetEditor(LegacyAsset asset) => ClosedLegacyAssets.Add(asset);
        public void CloseAssetEditor(AssetHost host) => ClosedHosts.Add(host);
        public void RegisterArchiveSubscriptions(Archive archive) { }
    }

    private sealed class FakeRaycastProvider(Func<Ray, uint, Vector3> handler) : IRaycastProvider
    {
        public Vector3 GetRayIntersectionPosition(Ray ray, uint ignoreAssetID) => handler(ray, ignoreAssetID);
    }

    private sealed class HostUndoTransactionHost(Func<AssetHost, object> hostOwnerResolver) : IUndoTransactionHost
    {
        public List<object> BeganOwners { get; } = [];
        public List<object> EndedOwners { get; } = [];
        public List<IReversibleAction> Actions { get; } = [];

        public object GetTransactionOwner(LegacyAsset asset) => null;
        public object GetTransactionOwner(AssetHost host) => hostOwnerResolver(host);
        public void BeginTransaction(object owner) => BeganOwners.Add(owner);
        public void EndTransaction(object owner) => EndedOwners.Add(owner);
        public void AddActionToTransaction(object owner, IReversibleAction action) => Actions.Add(action);
    }

    [Fact]
    public void OpenHeaderEditor_EvilHopOnlySelection_ResolvesHostWithoutThrowing()
    {
        var evilHost = CreateEvilHopMarkerHost("EVIL_HEADER_MRKR", new NumVector3(1f, 2f, 3f));
        var emptyEditor = new FakeEditor([]);
        var evilOnlyEditor = new FakeEditor([evilHost]);

        AssetHost editedHost = null;
        bool opened = ArchiveEditorManager.OpenHeaderEditor(
            [emptyEditor, evilOnlyEditor],
            e => e.HasSelectedAssets,
            e => e.SelectedHosts,
            (_, host) => editedHost = host);

        Assert.True(opened);
        Assert.Same(evilHost, editedHost);

        bool openedWhenEmpty = ArchiveEditorManager.OpenHeaderEditor(
            [emptyEditor],
            e => e.HasSelectedAssets,
            e => e.SelectedHosts,
            (_, _) => throw new InvalidOperationException("Should not invoke editHeader when nothing is selected."));

        Assert.False(openedWhenEmpty);
    }

    [Fact]
    public void WireHostPropertyChanged_EvilHopFlushesUndo_AndLegacyDoesNotDoubleFire()
    {
        var archive = CreateArchive(GameVersion.Incredibles, Platform.GameCube);
        int layer = archive.AddLayer(LayerType.Default);

        var slideFixture = (SlidePropertyAsset)EvilHopCodecParityFixtures.CreateAsset(AssetType.SlideProperty, GameVersion.Incredibles, Platform.GameCube);
        slideFixture.Name = "EVIL_UNDO_SLID";
        slideFixture.Id = new AssetId(new AssetID("EVIL_UNDO_SLID"));
        slideFixture.IsEnabled = true;

        var evilRecord = CreateEvilHopRecord(slideFixture, AssetType.SlideProperty, GameVersion.Incredibles, Platform.GameCube);
        var evilHost = archive.AddNewAssetHost(evilRecord, layer);
        Assert.True(evilHost.IsEvilHopBacked);
        Assert.Null(evilHost.LegacyAsset);

        var undoBuffer = new UndoBuffer();
        using var historyManager = new AssetHistoryManager(archive, undoBuffer);
        historyManager.AddAsset(evilHost);

        int evilDirtyCount = 0;
        var unwireEvil = ArchiveEditor.WireHostPropertyChanged(evilHost, (host, hard) =>
        {
            evilDirtyCount++;
            historyManager.FlushChangesToUndoBuffer(null, host, hard);
        });

        try
        {
            var hostedSlide = Assert.IsType<SlidePropertyAsset>(evilHost.EvilHopAsset);
            hostedSlide.IsEnabled = false;
            evilHost.NotifyAssetChanged(hard: true);

            Assert.Equal(1, evilDirtyCount);
            Assert.True(undoBuffer.CanUndo);

            undoBuffer.Undo();
            Assert.True(archive.TryGetHost(evilHost.AssetID, out var undoneHost));
            var undoneSlide = Assert.IsType<SlidePropertyAsset>(undoneHost.EvilHopAsset);
            Assert.True(undoneSlide.IsEnabled);

            undoBuffer.Redo();
            Assert.True(archive.TryGetHost(evilHost.AssetID, out var redoneHost));
            var redoneSlide = Assert.IsType<SlidePropertyAsset>(redoneHost.EvilHopAsset);
            Assert.False(redoneSlide.IsEnabled);
        }
        finally
        {
            unwireEvil?.Invoke();
        }

        // Legacy-backed host must fire exactly once whether triggered via NotifyAssetChanged or legacy InvokePropertyChanged.
        var legacyCounter = new AssetSCRP("LEGACY_NO_DOUBLE_FIRE") { ScriptStartTime = 1f };
        legacyCounter.SetGame(GameVersion.BFBB);
        var legacyHost = AssetHost.FromLegacy(legacyCounter, Platform.GameCube);

        int legacyNotificationCount = 0;
        var unwireLegacy = ArchiveEditor.WireHostPropertyChanged(legacyHost, (_, _) => legacyNotificationCount++);
        try
        {
            legacyHost.NotifyAssetChanged(hard: false);
            Assert.Equal(1, legacyNotificationCount);

            legacyCounter.InvokePropertyChanged(false);
            Assert.Equal(2, legacyNotificationCount);
        }
        finally
        {
            unwireLegacy?.Invoke();
        }
    }

    [Fact]
    public void FormatHostListInfo_FormatsEvilHopBaseLinksNonBaseAndLegacyHosts()
    {
        // EvilHop BaseAsset with links
        var timer = new TimerAsset
        {
            Id = new AssetId(new AssetID("EVIL_TIMR")),
            Name = "EVIL_TIMR"
        };
        timer.Links.Add(new EvilLink { SourceEvent = 1, DestinationEvent = 2, DestinationAssetId = new AssetId(0x12345678) });
        var baseHost = AssetHost.FromEvilHop(timer, GameVersion.BFBB, Platform.GameCube);

        var (baseInfo, baseLinks) = ArchiveEditor.FormatHostListInfo(baseHost);
        Assert.Equal("Time: 0", baseInfo);
        Assert.Equal("1", baseLinks);

        // Mutate EvilHop links and re-format (simulating UpdateListView refresh)
        timer.Links.Add(new EvilLink { SourceEvent = 3, DestinationEvent = 4, DestinationAssetId = new AssetId(0x87654321) });
        var (_, updatedLinks) = ArchiveEditor.FormatHostListInfo(baseHost);
        Assert.Equal("2", updatedLinks);

        // Non-Base EvilHop asset (MarkerAsset does not inherit EvilHop.Assets.BaseAsset)
        var markerHost = CreateEvilHopMarkerHost("EVIL_MRKR_LIST", new NumVector3(0f, 0f, 0f));
        var (markerInfo, markerLinks) = ArchiveEditor.FormatHostListInfo(markerHost);
        Assert.Equal("", markerInfo);
        Assert.Equal("-", markerLinks);

        // Legacy asset
        var legacyCounter = new AssetSCRP("LEGACY_SCRP_LIST") { ScriptStartTime = 7f };
        legacyCounter.SetGame(GameVersion.BFBB);
        var legacyHost = AssetHost.FromLegacy(legacyCounter, Platform.GameCube);
        var (legacyInfo, legacyLinks) = ArchiveEditor.FormatHostListInfo(legacyHost);
        Assert.Equal(AssetListSortHelper.TruncateInfo(legacyCounter.AssetInfo), legacyInfo);
        Assert.Equal(legacyCounter.AssetInfoLinks, legacyLinks);
    }

    [Fact]
    public void Archive_ImportAssetHosts_ReturnsBothEvilHopAndLegacyHosts()
    {
        var archive = CreateArchive(GameVersion.Incredibles, Platform.GameCube);
        int layer = archive.AddLayer(LayerType.Default);

        var evilSlide = EvilHopCodecParityFixtures.CreateAsset(AssetType.SlideProperty, GameVersion.Incredibles, Platform.GameCube);
        evilSlide.Name = "IMPORT_EVIL_SLID";
        evilSlide.Id = new AssetId(new AssetID("IMPORT_EVIL_SLID"));
        var evilRecord = CreateEvilHopRecord(evilSlide, AssetType.SlideProperty, GameVersion.Incredibles, Platform.GameCube);

        var legacyRecord = new AssetRecord
        {
            AssetID = new AssetID("IMPORT_LEGACY_GEN"),
            AssetKind = new AssetKind(AssetType.Credits),
            Flags = AssetFlags.SourceFile,
            AssetName = "IMPORT_LEGACY_GEN",
            AssetFileName = "",
            Checksum = 0,
            Data = [1, 2, 3, 4],
            Game = GameVersion.Incredibles,
            Platform = Platform.GameCube,
            Alignment = 0,
            FileSize = 4
        };

        List<AssetHost> imported = archive.ImportAssetHosts([evilRecord, legacyRecord], layer, overwrite: false);

        Assert.Equal(2, imported.Count);
        Assert.Contains(imported, h => h.AssetID == evilRecord.AssetID && h.IsEvilHopBacked && h.LegacyAsset == null);
        Assert.Contains(imported, h => h.AssetID == legacyRecord.AssetID && h.LegacyAsset != null);
    }

    [Fact]
    public void ArchiveEditorManager_HostClipboardAndHideToggle_HandleEvilHopAndLegacyHosts()
    {
        var archiveA = CreateArchive(GameVersion.BFBB, Platform.GameCube);
        int layerA = archiveA.AddLayer(LayerType.Default);
        var archiveB = CreateArchive(GameVersion.BFBB, Platform.GameCube);
        int layerB = archiveB.AddLayer(LayerType.Default);

        var evilHostA = archiveA.AddNewAssetHost(
            CreateEvilHopRecord(new MarkerAsset { Id = new AssetId(new AssetID("CLIP_EVIL_A")), Name = "CLIP_EVIL_A" }, AssetType.Marker),
            layerA);
        var evilHostB = archiveB.AddNewAssetHost(
            CreateEvilHopRecord(new MarkerAsset { Id = new AssetId(new AssetID("CLIP_EVIL_B")), Name = "CLIP_EVIL_B" }, AssetType.Marker),
            layerB);
        var detachedHost = CreateEvilHopMarkerHost("CLIP_DETACHED", NumVector3.Zero);

        // BuildClipboardForHosts includes resolved hosts and skips detached hosts
        List<AssetClipboard> clipboard = ArchiveEditorManager.BuildClipboardForHosts(
            [evilHostA, detachedHost, evilHostB],
            host => ReferenceEquals(host, evilHostA) ? archiveA : ReferenceEquals(host, evilHostB) ? archiveB : null,
            a => a.Platform,
            a => a.GetSoundData);

        Assert.Equal(2, clipboard.Count);
        Assert.Equal(evilHostA.AssetID, clipboard[0].AHDR.assetID);
        Assert.Equal(evilHostB.AssetID, clipboard[1].AHDR.assetID);

        // ToggleHideSelectedHosts hides, prunes on close, and unhides remaining hosts
        var selectedA = new List<AssetHost> { evilHostA };
        var selectedB = new List<AssetHost> { evilHostB };
        var editors = new List<Archive> { archiveA, archiveB };
        HashSet<AssetHost> hidden = null;
        var reselected = new Dictionary<Archive, List<AssetHost>>();

        ArchiveEditorManager.ToggleHideSelectedHosts(
            editors,
            ref hidden,
            a => ReferenceEquals(a, archiveA) ? selectedA : selectedB,
            (a, h) => a.TryGetHost(h.AssetID, out var found) && ReferenceEquals(found, h),
            (_, _) => { },
            (_, _) => { },
            (a, hosts) => reselected[a] = hosts.ToList());

        Assert.True(evilHostA.IsInvisible);
        Assert.True(evilHostB.IsInvisible);
        Assert.NotNull(hidden);
        Assert.Equal(2, hidden.Count);

        // Close archiveA -> prune its hidden host
        ArchiveEditorManager.PruneClosedEditorHiddenHosts(
            editors,
            archiveA,
            ref hidden,
            (a, h) => a.TryGetHost(h.AssetID, out var found) && ReferenceEquals(found, h));

        Assert.NotNull(hidden);
        Assert.Single(hidden, evilHostB);

        // Toggle again with empty selection -> unhides and re-selects evilHostB only
        selectedA.Clear();
        selectedB.Clear();
        ArchiveEditorManager.ToggleHideSelectedHosts(
            [archiveB],
            ref hidden,
            _ => selectedB,
            (a, h) => a.TryGetHost(h.AssetID, out var found) && ReferenceEquals(found, h),
            (_, _) => { },
            (_, _) => { },
            (a, hosts) => reselected[a] = hosts.ToList());

        Assert.False(evilHostB.IsInvisible);
        Assert.Null(hidden);
        Assert.True(reselected.TryGetValue(archiveB, out var reselectedB));
        Assert.Single(reselectedB, evilHostB);
    }

    [Fact]
    public void IsViewablePositionableHost_FiltersEvilHopPositionableAndNon3DSfx()
    {
        var markerHost = CreateEvilHopMarkerHost("VIEW_MRKR", new NumVector3(1f, 2f, 3f));
        Assert.True(ArchiveEditor.IsViewablePositionableHost(markerHost));

        var sfx3d = new SoundFXAsset
        {
            Id = new AssetId(new AssetID("VIEW_SFX_3D")),
            Name = "VIEW_SFX_3D",
            Positional = true
        };
        Assert.True(ArchiveEditor.IsViewablePositionableHost(AssetHost.FromEvilHop(sfx3d, GameVersion.BFBB, Platform.GameCube)));

        var sfx2d = new SoundFXAsset
        {
            Id = new AssetId(new AssetID("VIEW_SFX_2D")),
            Name = "VIEW_SFX_2D",
            Positional = false
        };
        Assert.False(ArchiveEditor.IsViewablePositionableHost(AssetHost.FromEvilHop(sfx2d, GameVersion.BFBB, Platform.GameCube)));

        var timerHost = AssetHost.FromEvilHop(
            new TimerAsset { Id = new AssetId(new AssetID("VIEW_TIMR")), Name = "VIEW_TIMR" },
            GameVersion.BFBB,
            Platform.GameCube);
        Assert.False(ArchiveEditor.IsViewablePositionableHost(timerHost));
    }

    [Fact]
    public void AssetTransformer_SetAssetPositionsPreserveRelative_PositionsEvilHopHostsAndBounds()
    {
        var markerA = new MarkerAsset { Id = new AssetId(1), Name = "M_A", Position = new NumVector3(0f, 0f, 0f) };
        var markerB = new MarkerAsset { Id = new AssetId(2), Name = "M_B", Position = new NumVector3(10f, 0f, 0f) };
        var hostA = AssetHost.FromEvilHop(markerA, GameVersion.BFBB, Platform.GameCube);
        var hostB = AssetHost.FromEvilHop(markerB, GameVersion.BFBB, Platform.GameCube);

        AssetTransformer.SetAssetPositionsPreserveRelative([hostA, hostB], new Vector3(100f, 20f, 30f));

        Assert.Equal(new NumVector3(95f, 20f, 30f), markerA.Position);
        Assert.Equal(new NumVector3(105f, 20f, 30f), markerB.Position);

        // Box TriggerAsset
        var boxTrig = new TriggerAsset
        {
            Id = new AssetId(3),
            Name = "EVIL_BOX_TRIG",
            Kind = TriggerAsset.Shape.Box,
            Position = new NumVector3(2f, 3f, 4f),
            TriggerPosition0 = new NumVector3(1f, 2f, 3f),
            TriggerPosition1 = new NumVector3(3f, 4f, 5f)
        };
        var boxTrigHost = AssetHost.FromEvilHop(boxTrig, GameVersion.BFBB, Platform.GameCube);
        AssetTransformer.SetAssetPositionsPreserveRelative([boxTrigHost], new Vector3(12f, 13f, 14f));

        Assert.Equal(new NumVector3(12f, 13f, 14f), boxTrig.Position);
        Assert.Equal(new NumVector3(11f, 12f, 13f), boxTrig.TriggerPosition0);
        Assert.Equal(new NumVector3(13f, 14f, 15f), boxTrig.TriggerPosition1);

        // Box VolumeAsset
        var boxVolu = new VolumeAsset
        {
            Id = new AssetId(4),
            Name = "EVIL_BOX_VOLU",
            Shape = new VolumeAsset.Bound.Box
            {
                Lower = new NumVector3(-2f, -2f, -2f),
                Upper = new NumVector3(2f, 2f, 2f)
            }
        };
        var boxVoluHost = AssetHost.FromEvilHop(boxVolu, GameVersion.BFBB, Platform.GameCube);
        AssetTransformer.SetAssetPositionsPreserveRelative([boxVoluHost], new Vector3(50f, 60f, 70f));

        var shiftedBox = Assert.IsType<VolumeAsset.Bound.Box>(boxVolu.Shape);
        Assert.Equal(new NumVector3(48f, 58f, 68f), shiftedBox.Lower);
        Assert.Equal(new NumVector3(52f, 62f, 72f), shiftedBox.Upper);

        // Legacy Box AssetVOLU
        var legacyBoxVolu = new AssetVOLU("LEGACY_BOX_VOLU", new Vector3(0f, 0f, 0f), AssetTemplate.Volume_Box);
        var legacyBoxShape = Assert.IsType<VolumeBox>(legacyBoxVolu.VolumeShape);
        legacyBoxShape.SetPositions(-2f, -2f, -2f, 2f, 2f, 2f);
        var legacyBoxVoluHost = AssetHost.FromLegacy(legacyBoxVolu, Platform.GameCube);
        AssetTransformer.SetAssetPositionsPreserveRelative([legacyBoxVoluHost], new Vector3(50f, 60f, 70f));

        Assert.Equal(50f, (float)legacyBoxShape.CenterX);
        Assert.Equal(60f, (float)legacyBoxShape.CenterY);
        Assert.Equal(70f, (float)legacyBoxShape.CenterZ);
        Assert.Equal(48f, (float)legacyBoxShape.MinimumX);
        Assert.Equal(58f, (float)legacyBoxShape.MinimumY);
        Assert.Equal(68f, (float)legacyBoxShape.MinimumZ);
        Assert.Equal(52f, (float)legacyBoxShape.MaximumX);
        Assert.Equal(62f, (float)legacyBoxShape.MaximumY);
        Assert.Equal(72f, (float)legacyBoxShape.MaximumZ);

        // Sphere TriggerAsset
        var sphereTrig = new TriggerAsset
        {
            Id = new AssetId(5),
            Name = "EVIL_SPHERE_TRIG",
            Kind = TriggerAsset.Shape.Sphere,
            Position = new NumVector3(1f, 1f, 1f),
            TriggerPosition0 = new NumVector3(1f, 1f, 1f)
        };
        var sphereTrigHost = AssetHost.FromEvilHop(sphereTrig, GameVersion.BFBB, Platform.GameCube);
        AssetTransformer.SetAssetPositionsPreserveRelative([sphereTrigHost], new Vector3(7f, 8f, 9f));

        Assert.Equal(new NumVector3(7f, 8f, 9f), sphereTrig.Position);
        Assert.Equal(new NumVector3(7f, 8f, 9f), sphereTrig.TriggerPosition0);
    }

    [Fact]
    public void AssetTransformer_DropAssets_HandlesEvilHopHostsSkipsTriggersVolumesAndGroupsTransactions()
    {
        var droppedIds = new List<uint>();
        var raycast = new FakeRaycastProvider((ray, ignoreId) =>
        {
            droppedIds.Add(ignoreId);
            return new Vector3(ray.Position.X, ray.Position.Y - 4f, ray.Position.Z);
        });

        var ownerA = new object();
        var ownerB = new object();

        var highMarker = new MarkerAsset { Id = new AssetId(101), Name = "HIGH", Position = new NumVector3(1f, 20f, 3f) };
        var lowMarker = new MarkerAsset { Id = new AssetId(102), Name = "LOW", Position = new NumVector3(1f, 5f, 3f) };
        var midMarker = new MarkerAsset { Id = new AssetId(103), Name = "MID", Position = new NumVector3(2f, 12f, 4f) };
        var trig = new TriggerAsset { Id = new AssetId(104), Name = "SKIP_TRIG", Kind = TriggerAsset.Shape.Sphere, Position = new NumVector3(0f, 1f, 0f) };
        var volu = new VolumeAsset { Id = new AssetId(105), Name = "SKIP_VOLU", Shape = new VolumeAsset.Bound.Sphere { Center = new NumVector3(0f, 2f, 0f), Radius = 1f } };

        var highHost = AssetHost.FromEvilHop(highMarker, GameVersion.BFBB, Platform.GameCube);
        var lowHost = AssetHost.FromEvilHop(lowMarker, GameVersion.BFBB, Platform.GameCube);
        var midHost = AssetHost.FromEvilHop(midMarker, GameVersion.BFBB, Platform.GameCube);
        var trigHost = AssetHost.FromEvilHop(trig, GameVersion.BFBB, Platform.GameCube);
        var voluHost = AssetHost.FromEvilHop(volu, GameVersion.BFBB, Platform.GameCube);

        int notifiedCount = 0;
        highHost.AssetPropertyChanged += _ => notifiedCount++;
        lowHost.AssetPropertyChanged += _ => notifiedCount++;
        midHost.AssetPropertyChanged += _ => notifiedCount++;

        var owners = new Dictionary<AssetHost, object>
        {
            [highHost] = ownerA,
            [lowHost] = ownerA,
            [midHost] = ownerB
        };
        var undoHost = new HostUndoTransactionHost(h => owners.GetValueOrDefault(h));

        AssetTransformer.DropAssets(raycast, undoHost, [highHost, trigHost, midHost, voluHost, lowHost]);

        Assert.Equal([102u, 103u, 101u], droppedIds);
        Assert.Equal(1f, lowMarker.Position.Y);
        Assert.Equal(8f, midMarker.Position.Y);
        Assert.Equal(16f, highMarker.Position.Y);
        Assert.Equal(1f, trig.Position.Y);
        Assert.Equal(2f, Assert.IsType<VolumeAsset.Bound.Sphere>(volu.Shape).Center.Y);
        Assert.Equal(3, notifiedCount);
        Assert.Equal(2, undoHost.BeganOwners.Count);
        Assert.Equal(2, undoHost.EndedOwners.Count);
    }

    [Fact]
    public void PrepareTemplatePlacementHosts_PositionsEvilHopHostsDirectly()
    {
        var marker = new MarkerAsset { Id = new AssetId(new AssetID("TMPL_EVIL_MRKR")), Name = "TMPL_EVIL_MRKR", Position = new NumVector3(1f, 2f, 3f) };
        var sourceHost = AssetHost.FromEvilHop(marker, GameVersion.BFBB, Platform.GameCube);

        string clipboardJson = null;
        var coordinator = new AssetClipboardAndTemplateCoordinator(
            getClipboardText: () => clipboardJson,
            setClipboardText: json => clipboardJson = json);

        coordinator.CopyAssetHostsToClipboard([sourceHost], includeHierarchy: false, Platform.GameCube, (_, d) => d);
        Assert.False(string.IsNullOrWhiteSpace(clipboardJson));

        var placement = coordinator.PrepareTemplatePlacementHosts(
            AssetTemplate.Paste_Clipboard,
            new Vector3(40f, 50f, 60f),
            autoLayers: true,
            selectedLayerIndex: 0,
            game: GameVersion.BFBB,
            platform: Platform.GameCube,
            containsAsset: _ => false,
            clipboardToAssetHosts: (p, g, _, _, _, _, _) =>
            [
                AssetHost.FromEvilHop(
                    new MarkerAsset { Id = new AssetId(new AssetID("TMPL_EVIL_MRKR_COPY")), Name = "TMPL_EVIL_MRKR_COPY", Position = new NumVector3(1f, 2f, 3f) },
                    g,
                    p)
            ]);

        Assert.True(placement.Succeeded);
        var placedHost = Assert.Single(placement.Hosts);
        Assert.True(placedHost.IsEvilHopBacked);
        var placedMarker = Assert.IsType<MarkerAsset>(placedHost.EvilHopAsset);
        Assert.Equal(new NumVector3(40f, 50f, 60f), placedMarker.Position);
    }

    [Fact]
    public void SharpCamera_ShowAssetOnViewport_FramesEvilHopCameraMarkerAndVolume()
    {
        var camera = new SharpCamera();

        // 1. EvilHop CameraAsset
        var evilCam = new FollowCameraAsset
        {
            Id = new AssetId(201),
            Name = "EVIL_CAM",
            Position = new NumVector3(10f, 20f, 30f),
            Forward = new NumVector3(0f, 0f, 1f),
            Up = new NumVector3(0f, 1f, 0f)
        };
        camera.ShowAssetOnViewport(AssetHost.FromEvilHop(evilCam, GameVersion.BFBB, Platform.GameCube));
        Assert.Equal(new Vector3(10f, 20f, 30f), camera.Position);

        // 2. EvilHop MarkerAsset (point positionable host)
        var markerHost = CreateEvilHopMarkerHost("CAM_MRKR", new NumVector3(100f, 0f, 0f));
        Vector3 forwardBefore = camera.Forward;
        camera.ShowAssetOnViewport(markerHost);
        Assert.Equal(new Vector3(100f, 0f, 0f) - 10f * forwardBefore, camera.Position);

        // 3. EvilHop Box VolumeAsset
        var boxVolu = new VolumeAsset
        {
            Id = new AssetId(202),
            Name = "CAM_VOLU",
            Shape = new VolumeAsset.Bound.Box
            {
                Lower = new NumVector3(18f, 18f, 18f),
                Upper = new NumVector3(22f, 22f, 22f)
            }
        };
        camera.ShowAssetOnViewport(AssetHost.FromEvilHop(boxVolu, GameVersion.BFBB, Platform.GameCube));
        Vector3 expectedCenter = new(20f, 20f, 20f);
        float expectedRadius = 0.5f * new Vector3(4f, 4f, 4f).Length();
        Vector3 expectedPos = expectedCenter - (10f + expectedRadius) * camera.Forward;
        Assert.InRange(Vector3.Distance(expectedPos, camera.Position), 0f, 0.001f);
    }

    [Fact]
    public void EditPackAndAddMultipleAssetHosts_SyncGameAndPlatformAndCloseEvilHopEditors()
    {
        var workspace = new RecordingWorkspaceHost();
        var promptResult = new ArchiveHeaderEditResult(
            Platform.PlayStation2,
            GameVersion.Incredibles,
            new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc),
            "2026-05-01");
        var archiveHost = new HeadlessArchiveHost(
            prompts: new FakePromptService(promptResult),
            workspace: workspace);

        var archive = CreateArchive(GameVersion.BFBB, Platform.GameCube, archiveHost);
        int layer = archive.AddLayer(LayerType.Default);

        var evilHost = archive.AddNewAssetHost(
            CreateEvilHopRecord(new MarkerAsset { Id = new AssetId(new AssetID("SYNC_EVIL_MRKR")), Name = "SYNC_EVIL_MRKR" }, AssetType.Marker),
            layer);
        Assert.Equal(GameVersion.BFBB, evilHost.Game);
        Assert.Equal(Platform.GameCube, evilHost.Platform);

        var changedProperties = new List<string>();
        evilHost.PropertyChanged += (_, e) => changedProperties.Add(e.PropertyName);

        bool edited = archive.Transformer.EditPack(out _);
        Assert.True(edited);
        Assert.Equal(GameVersion.Incredibles, evilHost.Game);
        Assert.Equal(Platform.PlayStation2, evilHost.Platform);
        Assert.Contains(nameof(AssetHost.Game), changedProperties);
        Assert.Contains(nameof(AssetHost.Platform), changedProperties);
        Assert.Single(workspace.ClosedHosts, evilHost);

        // AddMultipleAssetHosts from BFBB/GameCube into Incredibles/PlayStation2 archive syncs metadata on EvilHop host
        var incomingEvilHost = CreateEvilHopMarkerHost("INCOMING_EVIL_MRKR", new NumVector3(3f, 4f, 5f), GameVersion.BFBB, Platform.GameCube);
        var added = archive.AddMultipleAssetHosts([incomingEvilHost], layer, overwrite: false);

        var syncedHost = Assert.Single(added);
        Assert.Equal(GameVersion.Incredibles, syncedHost.Game);
        Assert.Equal(Platform.PlayStation2, syncedHost.Platform);
    }
}
