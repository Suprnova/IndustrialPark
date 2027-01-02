using EvilHop.Assets;
using EvilHop.Serialization;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using IndustrialPark.SaveFile;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using Xunit;
using IndustrialPark.ArchiveEditors.Dialogs;
using IndustrialPark.ArchiveEditors.Other;
using Asset = IndustrialPark.Assets.Asset;
using EvilAsset = EvilHop.Assets.Asset;
using EvilLink = EvilHop.Assets.Link;
using LegacyLink = IndustrialPark.Assets.Link;

namespace IndustrialParkTest.Assets;

public sealed class HeadlessAssetHostServicesTests : IDisposable
{
    private readonly string tempRoot = Path.Combine(Path.GetTempPath(), $"ip_headless_host_{Guid.NewGuid():N}");

    public HeadlessAssetHostServicesTests()
    {
        Directory.CreateDirectory(tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(tempRoot))
            Directory.Delete(tempRoot, true);
    }

    private sealed class TestWorkspaceHost(params Archive[] archives) : IArchiveWorkspaceHost
    {
        public IEnumerable<Archive> OpenArchives => archives;

        public Archive FindArchiveContainingAsset(uint assetID) =>
            archives.FirstOrDefault(a => a.ContainsAsset(assetID));

        public Archive FindArchiveContainingAsset(Asset asset) =>
            archives.FirstOrDefault(a => a.ContainsAsset(asset));

        public void CloseAssetEditor(Asset asset) { }

        public void RegisterArchiveSubscriptions(Archive archive) { }
    }

    private static Archive CreateArchive(
        GameVersion game = GameVersion.BFBB,
        Platform platform = Platform.GameCube,
        bool autoLayers = false) =>
        new(platform, game, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), "test", autoLayers, false, false, HeadlessArchiveHost.Instance);

    private static GameVersion FindSupportedGame(AssetType assetType)
    {
        GameVersion[] allGames =
        [
            GameVersion.BFBB,
            GameVersion.Incredibles,
            GameVersion.TSSM,
            GameVersion.ROTU,
            GameVersion.Ratatouille,
            GameVersion.N100F
        ];
        return allGames.First(g => AssetSupport.Of(assetType, g) == SupportState.Typed);
    }

    [Fact]
    public void HostEventsAndNameRepository_TrackEvilHopNativeHosts_OnAddRemoveAndDispose()
    {
        var archive = CreateArchive();
        int layer = archive.AddLayer();
        var nameRepo = new NameRepository { Persistent = true };
        nameRepo.RegisterSubscriptions(archive);

        var addedHosts = new List<uint>();
        var removedHosts = new List<(uint Id, bool Disposing)>();
        archive.Subscriber.SubscribeToHostAdded(h => addedHosts.Add(h.AssetID));
        archive.Subscriber.SubscribeToHostRemoved((h, disposing) => removedHosts.Add((h.AssetID, disposing)));

        var curve = new CameraCurveAsset
        {
            Id = new AssetId(0x11112222),
            Name = "EVIL_CCRV_01"
        };
        var host = AssetHost.FromEvilHop(curve, GameVersion.BFBB, Platform.GameCube);
        archive.AddNewAssetHost(host, layer);

        Assert.Equal([0x11112222u], addedHosts);
        Assert.Equal("EVIL_CCRV_01", nameRepo.Get(0x11112222));

        // Persistent = true preserves name on archive dispose.
        archive.Dispose();
        Assert.Equal("EVIL_CCRV_01", nameRepo.Get(0x11112222));
        Assert.Contains((0x11112222u, true), removedHosts);

        // Explicit removal removes the EvilHop host name.
        archive.RemoveAsset(0x11112222);
        Assert.Equal("0x11112222", nameRepo.Get(0x11112222));
        Assert.Contains((0x11112222u, false), removedHosts);

        // Persistent = false removes name on dispose.
        nameRepo.Persistent = false;
        archive.AddNewAssetHost(host, layer);
        Assert.Equal("EVIL_CCRV_01", nameRepo.Get(0x11112222));
        archive.Dispose();
        Assert.Equal("0x11112222", nameRepo.Get(0x11112222));
    }

    [Fact]
    public void AssetHost_ReferenceHelpers_TraverseEvilHopAssetIdsLinksCollectionsStructsAndInterfaces_SkippingIdAndPhysical()
    {
        const uint selfId = 0x10000001;
        const uint curveTarget1 = 0x20000001;
        const uint curveTarget2 = 0x20000002;
        const uint linkDest = 0x20000003;
        const uint linkWidget = 0x20000004;
        const uint linkCheck = 0x20000005;
        const uint linkParamId = 0x20000006;

        var curve = new CameraCurveAsset
        {
            Id = new AssetId(selfId),
            Name = "CCRV_REFS",
            CurveId1 = new AssetId(curveTarget1),
            CurveId2 = new AssetId(curveTarget2)
        };
        curve.Physical.BaseId = new AssetId(selfId);
        curve.Links.Add(new EvilLink
        {
            SourceEvent = (short)BFBBEvent.SceneBegin,
            DestinationEvent = (short)BFBBEvent.Enable,
            DestinationAssetId = new AssetId(linkDest),
            ParamWidgetAssetId = new AssetId(linkWidget),
            CheckAssetId = new AssetId(linkCheck),
            Params =
            [
                new AssetIdParameter(new AssetId(linkParamId)),
                new FloatParameter(0f),
                new FloatParameter(0f),
                new FloatParameter(0f)
            ]
        });
        var curveHost = AssetHost.FromEvilHop(curve, GameVersion.BFBB, Platform.GameCube);

        // Asset.Id and Physical metadata must be skipped.
        Assert.False(curveHost.HasReference(selfId));
        Assert.DoesNotContain(selfId, curveHost.GetHierarchy());

        uint[] expectedCurveRefs = [curveTarget1, curveTarget2, linkDest, linkWidget, linkCheck, linkParamId];
        foreach (uint expected in expectedCurveRefs)
            Assert.True(curveHost.HasReference(expected));

        var hierarchy = curveHost.GetHierarchy();
        foreach (uint expected in expectedCurveRefs)
            Assert.Contains(expected, hierarchy);

        // Replace references across direct AssetId properties and Links (including AssetIdParameter).
        Assert.False(curveHost.ReplaceReferences(0, 0x99999999));
        Assert.True(curveHost.ReplaceReferences(curveTarget1, 0x30000001));
        Assert.True(curveHost.ReplaceReferences(linkDest, 0x30000003));
        Assert.True(curveHost.ReplaceReferences(linkParamId, 0x30000006));
        Assert.Equal(0x30000001u, curve.CurveId1.Value);
        Assert.Equal(0x30000003u, curve.Links[0].DestinationAssetId.Value);
        Assert.Equal(0x30000006u, Assert.IsType<AssetIdParameter>(curve.Links[0].Params[0]).Value.Value);

        // Struct entries in Collection<Entry> (CollisionTableAsset.Entry is a value type).
        var coll = new CollisionTableAsset { Id = new AssetId(0x10000002), Name = "EVIL_COLL" };
        coll.Entries.Add(new CollisionTableAsset.Entry
        {
            ModelId = new AssetId(0x40000001),
            CollisionModelId = new AssetId(0x40000002),
            CameraCollisionModelId = new AssetId(0x40000003)
        });
        var collHost = AssetHost.FromEvilHop(coll, GameVersion.BFBB, Platform.GameCube);
        Assert.True(collHost.HasReference(0x40000002));
        Assert.True(collHost.ReplaceReferences(0x40000002, 0x40000099));
        Assert.Equal(0x40000099u, coll.Entries[0].CollisionModelId.Value);

        // ImmutableArray<AssetId> on TaskBoxDynamicAsset.Stages (EvilHop requires exactly 6 elements).
        var taskBox = new TaskBoxDynamicAsset
        {
            Id = new AssetId(0x10000003),
            Name = "EVIL_TASK",
            TalkBoxId = new AssetId(0x50000001),
            Stages =
            [
                new AssetId(0x50000002),
                new AssetId(0x50000003),
                AssetId.None,
                AssetId.None,
                AssetId.None,
                AssetId.None
            ]
        };
        var taskHost = AssetHost.FromEvilHop(taskBox, GameVersion.BFBB, Platform.GameCube);
        Assert.True(taskHost.HasReference(0x50000002));
        Assert.True(taskHost.ReplaceReferences(0x50000002, 0x50000099));
        Assert.Equal(0x50000099u, taskBox.Stages[0].Value);
        Assert.Equal(0x50000003u, taskBox.Stages[1].Value);

        // Explicit interface properties (IHasModel, IHasSurface, IHasAnimList) on SimpleObjectAsset.
        var simp = new SimpleObjectAsset { Id = new AssetId(0x10000004), Name = "EVIL_SIMP" };
        ((IHasModel)simp).ModelId = new AssetId(0x60000001);
        ((IHasSurface)simp).SurfaceId = new AssetId(0x60000002);
        ((IHasAnimList)simp).AnimListId = new AssetId(0x60000003);
        var simpHost = AssetHost.FromEvilHop(simp, GameVersion.BFBB, Platform.GameCube);
        Assert.True(simpHost.HasReference(0x60000001));
        Assert.True(simpHost.HasReference(0x60000002));
        Assert.True(simpHost.HasReference(0x60000003));
        Assert.True(simpHost.ReplaceReferences(0x60000001, 0x60000091));
        Assert.Equal(0x60000091u, ((IHasModel)simp).ModelId.Value);
    }

    [Fact]
    public void ReferenceQueries_ReplaceReferences_Duplication_AndHierarchy_WorkForEvilHopAndLegacyHosts()
    {
        var archive = CreateArchive(GameVersion.ROTU, Platform.GameCube, autoLayers: false);
        int layer = archive.AddLayer();

        var targetAsset = EvilHopCodecParityFixtures.CreateAsset(AssetType.CutsceneTable, GameVersion.ROTU, Platform.GameCube);
        targetAsset.Name = "TARGET_CTOC";
        targetAsset.Id = new AssetId(new AssetID("TARGET_CTOC"));
        var targetHost = AssetHost.FromEvilHop(targetAsset, GameVersion.ROTU, Platform.GameCube);

        var evilReferencer = new CameraCurveAsset
        {
            Id = new AssetId(new AssetID("EVIL_CCRV_REF")),
            Name = "EVIL_CCRV_REF",
            CurveId1 = new AssetId(targetHost.AssetID)
        };
        var evilRefHost = AssetHost.FromEvilHop(evilReferencer, GameVersion.ROTU, Platform.GameCube);

        var legacyMvpt = new DynaEnemyIN2Rat("LEGACY_MVPT", Vector3.Zero) { Model = evilRefHost.AssetID };
        legacyMvpt.SetGame(GameVersion.ROTU);

        archive.AddNewAssetHost(targetHost, layer);
        archive.AddNewAssetHost(evilRefHost, layer);
        archive.AddNewAssetHost(AssetHost.FromLegacy(legacyMvpt, archive.Platform), layer);

        // HasWhoTargets detects EvilHop-native referencer; FindWhoTargetsHosts returns it; FindWhoTargets preserves legacy view.
        Assert.True(archive.HasWhoTargets(targetHost.AssetID));
        var targeters = archive.FindWhoTargetsHosts(targetHost.AssetID);
        Assert.Single(targeters);
        Assert.Same(evilRefHost, targeters[0]);
        Assert.Empty(archive.FindWhoTargets(targetHost.AssetID));

        // GetAssetHostsAndHierarchy resolves legacy -> EvilHop -> EvilHop chain.
        var workspace = new TestWorkspaceHost(archive);
        var hostHierarchy = AssetService.GetAssetHostsAndHierarchy([archive.GetHost(legacyMvpt.assetID)], workspace).ToList();
        Assert.Equal(3, hostHierarchy.Count);
        Assert.Contains(hostHierarchy, h => h.AssetID == legacyMvpt.assetID);
        Assert.Contains(hostHierarchy, h => h.AssetID == evilRefHost.AssetID);
        Assert.Contains(hostHierarchy, h => h.AssetID == targetHost.AssetID);

        // DuplicateAssetHosts rewrites references on EvilHop-native hosts.
        var duplicated = AssetService.DuplicateAssetHosts(
            [targetHost, evilRefHost],
            archive.GetLayerFromAssetID,
            archive.ContainsAsset,
            updateReferences: true).ToList();
        Assert.Equal(2, duplicated.Count);
        Assert.True(duplicated[0].host.IsEvilHopBacked);
        Assert.True(duplicated[1].host.IsEvilHopBacked);
        Assert.NotEqual(targetHost.AssetID, duplicated[0].host.AssetID);
        var dupCurve = Assert.IsType<CameraCurveAsset>(duplicated[1].host.EvilHopAsset);
        Assert.Equal(duplicated[0].host.AssetID, dupCurve.CurveId1.Value);

        // ArchiveTransformer.ReplaceReferences updates both EvilHop-native and legacy hosts and fires notifications.
        bool evilNotified = false;
        bool legacyNotified = false;
        evilRefHost.AssetPropertyChanged += _ => evilNotified = true;
        archive.GetHost(legacyMvpt.assetID).AssetPropertyChanged += _ => legacyNotified = true;

        archive.Transformer.ReplaceReferences(targetHost.AssetID, 0xCAFEBABE);
        archive.Transformer.ReplaceReferences(evilRefHost.AssetID, 0xDEADBEEF);

        Assert.True(evilNotified);
        Assert.True(legacyNotified);
        Assert.Equal(0xCAFEBABEu, evilReferencer.CurveId1.Value);
        Assert.Equal(0xDEADBEEFu, (uint)legacyMvpt.Model);
    }

    [Fact]
    public void ImportHip_PreservesEvilHopNativeStorage_ForAllOptInAssetTypes()
    {
        Assert.NotEmpty(EvilHopStoragePolicy.OptInAssetTypes);

        foreach (AssetType assetType in EvilHopStoragePolicy.OptInAssetTypes)
        {
            GameVersion game = FindSupportedGame(assetType);
            Platform platform = Platform.GameCube;
            EvilAsset fixture = EvilHopCodecParityFixtures.CreateAsset(assetType, game, platform);
            byte[] data = AssetCodec.Write(fixture, Serializer.Create(game, platform).Profile);

            var record = new AssetRecord
            {
                AssetID = fixture.Id.Value,
                AssetKind = new AssetKind(assetType),
                Flags = AssetFlags.SourceVirtual,
                AssetName = string.IsNullOrEmpty(fixture.Name) ? $"IMPORT_{assetType}" : fixture.Name,
                AssetFileName = fixture.FileName ?? "",
                Checksum = 0,
                Data = data,
                Game = game,
                Platform = platform,
                Alignment = 0,
                FileSize = data.Length
            };

            var container = new ArchiveContainer(
                game,
                platform,
                ArchiveService.GeneratePackage(platform, game, DateTime.UtcNow, "test"),
                [record],
                [new ArchiveLayerEntry { Type = LayerType.Default, AssetIds = [record.AssetID] }],
                new ArchiveHipbMetadata());

            var archive = CreateArchive(game, platform, autoLayers: false);
            var importedIds = archive.Transformer.ImportHip(container, forceOverwrite: true).ToList();

            Assert.Single(importedIds);
            Assert.True(archive.TryGetHost(record.AssetID, out AssetHost importedHost));
            Assert.True(importedHost.IsEvilHopBacked, $"Expected {assetType} ({game}) to stay EvilHop-backed on ImportHip.");
            Assert.Null(importedHost.LegacyAsset);
        }
    }

    [Fact]
    public void ClipboardAndCoordinator_PreserveEvilHopNativeStorage_ForAllOptInAssetTypes_AndRewriteReferences()
    {
        foreach (AssetType assetType in EvilHopStoragePolicy.OptInAssetTypes)
        {
            GameVersion game = FindSupportedGame(assetType);
            Platform platform = Platform.GameCube;
            EvilAsset fixture = EvilHopCodecParityFixtures.CreateAsset(assetType, game, platform);
            if (string.IsNullOrEmpty(fixture.Name))
                fixture.Name = $"CLIP_{assetType}";
            var sourceHost = AssetHost.FromEvilHop(fixture, game, platform);

            List<AssetClipboard> clipboard = AssetService.AssetHostsToClipboard([sourceHost], platform, (_, d) => d, HeadlessArchiveHost.Instance.Prompts);
            List<AssetHost> pastedHosts = AssetService.ClipboardToAssetHosts(platform, game, true, false, _ => false, false, clipboard, HeadlessArchiveHost.Instance.Prompts);

            Assert.Single(pastedHosts);
            Assert.True(pastedHosts[0].IsEvilHopBacked, $"Expected {assetType} ({game}) to stay EvilHop-backed through clipboard round-trip.");
            Assert.Null(pastedHosts[0].LegacyAsset);

            var destArchive = CreateArchive(game, platform, autoLayers: false);
            int layer = destArchive.AddLayer();
            List<AssetHost> added = destArchive.AddMultipleAssetHosts(pastedHosts, layer, overwrite: false);
            Assert.Single(added);
            Assert.True(destArchive.GetHost(added[0].AssetID).IsEvilHopBacked);
        }

        // Coordinator host-typed copy + paste with collision and reference rewriting.
        var archive = CreateArchive(GameVersion.ROTU, Platform.GameCube, autoLayers: false);
        int layerIndex = archive.AddLayer();

        var target = EvilHopCodecParityFixtures.CreateAsset(AssetType.CutsceneTable, GameVersion.ROTU, Platform.GameCube);
        target.Name = "CLIP_CTOC";
        target.Id = new AssetId(new AssetID("CLIP_CTOC"));
        var targetHost = AssetHost.FromEvilHop(target, GameVersion.ROTU, Platform.GameCube);

        var referencer = new CameraCurveAsset
        {
            Id = new AssetId(new AssetID("CLIP_CCRV")),
            Name = "CLIP_CCRV",
            CurveId1 = new AssetId(targetHost.AssetID)
        };
        var refHost = AssetHost.FromEvilHop(referencer, GameVersion.ROTU, Platform.GameCube);

        archive.AddNewAssetHost(targetHost, layerIndex);
        archive.AddNewAssetHost(refHost, layerIndex);

        string storedClipboard = null;
        var coordinator = new AssetClipboardAndTemplateCoordinator(
            getClipboardText: () => storedClipboard,
            setClipboardText: text => storedClipboard = text);

        string json = coordinator.CopyAssetHostsToClipboard([targetHost, refHost], includeHierarchy: false, Platform.GameCube, (_, d) => d);
        Assert.False(string.IsNullOrEmpty(json));

        PasteHostPreparationResult pasteResult = coordinator.PreparePasteHosts(
            autoLayers: false,
            selectedLayerIndex: layerIndex,
            platform: Platform.GameCube,
            game: GameVersion.ROTU,
            updateReferencesOnCopy: true,
            replaceAssetsOnPasteSetting: false,
            containsAsset: archive.ContainsAsset,
            promptOverwrite: () => OverwritePromptChoice.No);

        Assert.True(pasteResult.Succeeded);
        Assert.Equal(2, pasteResult.Hosts.Count);
        Assert.All(pasteResult.Hosts, h => Assert.True(h.IsEvilHopBacked));
        Assert.NotEqual(targetHost.AssetID, pasteResult.Hosts[0].AssetID);
        var pastedCurve = Assert.IsType<CameraCurveAsset>(pasteResult.Hosts[1].EvilHopAsset);
        Assert.Equal(pasteResult.Hosts[0].AssetID, pastedCurve.CurveId1.Value);

        // Template placement from clipboard preserves EvilHop-native hosts.
        TemplateHostPlacementResult templateResult = coordinator.PrepareTemplatePlacementHosts(
            AssetTemplate.Paste_Clipboard,
            Vector3.Zero,
            autoLayers: true,
            selectedLayerIndex: -1,
            GameVersion.ROTU,
            Platform.GameCube,
            archive.ContainsAsset);

        Assert.True(templateResult.Succeeded);
        Assert.Equal(2, templateResult.Hosts.Count);
        Assert.All(templateResult.Hosts, h => Assert.True(h.IsEvilHopBacked));
    }

    [Fact]
    public void ArchiveComparer_CompareAndCreateDeltaArchive_IncludesEvilHopNativeAndLegacyHosts()
    {
        var source = CreateArchive(GameVersion.ROTU, Platform.GameCube);
        var destination = CreateArchive(GameVersion.ROTU, Platform.GameCube);
        int srcLayer = source.AddLayer();
        int dstLayer = destination.AddLayer();

        var identicalSrc = new CameraCurveAsset { Id = new AssetId(0x01000001), Name = "SAME_CCRV", TransitionTime = 1.0f };
        var identicalDst = new CameraCurveAsset { Id = new AssetId(0x01000001), Name = "SAME_CCRV", TransitionTime = 1.0f };

        var modifiedSrc = new CameraCurveAsset { Id = new AssetId(0x01000002), Name = "MOD_CCRV", TransitionTime = 1.0f };
        var modifiedDst = new CameraCurveAsset { Id = new AssetId(0x01000002), Name = "MOD_CCRV", TransitionTime = 5.0f };

        var sourceOnly = new CameraCurveAsset { Id = new AssetId(0x01000003), Name = "SRC_ONLY_CCRV" };
        var destOnly = new CameraCurveAsset { Id = new AssetId(0x01000004), Name = "DST_ONLY_CCRV" };

        var legacyDestOnly = new DynaEnemyIN2Rat("LEGACY_SIMP", Vector3.Zero);
        legacyDestOnly.SetGame(GameVersion.ROTU);

        source.AddNewAssetHost(AssetHost.FromEvilHop(identicalSrc, GameVersion.ROTU, Platform.GameCube), srcLayer);
        source.AddNewAssetHost(AssetHost.FromEvilHop(modifiedSrc, GameVersion.ROTU, Platform.GameCube), srcLayer);
        source.AddNewAssetHost(AssetHost.FromEvilHop(sourceOnly, GameVersion.ROTU, Platform.GameCube), srcLayer);

        destination.AddNewAssetHost(AssetHost.FromEvilHop(identicalDst, GameVersion.ROTU, Platform.GameCube), dstLayer);
        destination.AddNewAssetHost(AssetHost.FromEvilHop(modifiedDst, GameVersion.ROTU, Platform.GameCube), dstLayer);
        destination.AddNewAssetHost(AssetHost.FromEvilHop(destOnly, GameVersion.ROTU, Platform.GameCube), dstLayer);
        destination.AddNewAssetHost(AssetHost.FromLegacy(legacyDestOnly, destination.Platform), dstLayer);

        ArchiveComparisonResult diff = ArchiveComparer.CompareArchives(source, destination);

        Assert.Single(diff.IdenticalAssets);
        Assert.Equal(0x01000001u, diff.IdenticalAssets[0].SourceHost.AssetID);
        Assert.Null(diff.IdenticalAssets[0].SourceAsset);

        Assert.Single(diff.ModifiedAssets);
        Assert.Equal(0x01000002u, diff.ModifiedAssets[0].DestinationHost.AssetID);
        Assert.Null(diff.ModifiedAssets[0].DestinationAsset);

        Assert.Single(diff.AssetsOnlyInSource);
        Assert.Equal(0x01000003u, diff.AssetsOnlyInSource[0].SourceHost.AssetID);

        Assert.Equal(2, diff.AssetsOnlyInDestination.Count);
        Assert.Contains(diff.AssetsOnlyInDestination, c => c.DestinationHost.AssetID == 0x01000004u && c.DestinationAsset == null);
        Assert.Contains(diff.AssetsOnlyInDestination, c => c.DestinationHost.AssetID == legacyDestOnly.assetID && c.DestinationAsset == legacyDestOnly);

        string report = ArchiveComparerCoordinator.BuildReport(diff);
        Assert.Contains("Assets present in source but not destination (1)", report);
        Assert.Contains("01000003 [CameraCurve] SRC_ONLY_CCRV", report);
        Assert.Contains("Assets present in destination but not source (2)", report);
        Assert.Contains("01000004 [CameraCurve] DST_ONLY_CCRV", report);
        Assert.Contains($"{legacyDestOnly.assetID:X8} [{legacyDestOnly.assetType}] {legacyDestOnly.assetName}", report);
        Assert.Contains("Assets present in both with modified data (1)", report);
        Assert.Contains("01000002 [CameraCurve] MOD_CCRV", report);
        Assert.Contains("Assets present in both with identical data (1)", report);
        Assert.Contains("01000001 [CameraCurve] SAME_CCRV", report);

        Archive delta = ArchiveComparer.CreateDeltaArchive(source, destination);
        Assert.False(delta.ContainsAsset(0x01000001u));
        Assert.True(delta.ContainsAsset(0x01000002u));
        Assert.True(delta.GetHost(0x01000002u).IsEvilHopBacked);
        Assert.True(delta.ContainsAsset(0x01000003u)); // tombstone
        AssetHost tombstoneHost = delta.GetHost(0x01000003u);
        Assert.False(tombstoneHost.IsEvilHopBacked);
        Assert.IsType<AssetGeneric>(tombstoneHost.LegacyAsset);
        Assert.Empty(tombstoneHost.ToAssetRecord(delta.Game, delta.Platform).Data);
        Assert.True(delta.ContainsAsset(0x01000004u));
        Assert.True(delta.GetHost(0x01000004u).IsEvilHopBacked);
        Assert.True(delta.ContainsAsset(legacyDestOnly.assetID));
    }

    [Fact]
    public void ArchiveComparer_CreateDeltaArchive_ClonesDestinationHostsAndPreservesEmptyTombstones()
    {
        var source = CreateArchive();
        var destination = CreateArchive();
        int srcLayer = source.AddLayer();
        int dstLayer = destination.AddLayer();

        var srcOnlyCounter = new CounterAsset { Id = new AssetId(0x09000001), Name = "SRC_ONLY_CNTR", InitialValue = 2 };
        var srcOnlyTask = new TaskBoxDynamicAsset { Id = new AssetId(0x09000002), Name = "SRC_ONLY_TASK" };
        srcOnlyTask.Physical.Version = 2;

        var modifiedSrcCounter = new CounterAsset { Id = new AssetId(0x09000003), Name = "MOD_CNTR", InitialValue = 1 };
        var modifiedDstCounter = new CounterAsset { Id = new AssetId(0x09000003), Name = "MOD_CNTR", InitialValue = 5 };

        var destOnlyCounter = new CounterAsset { Id = new AssetId(0x09000004), Name = "DST_ONLY_CNTR", InitialValue = 3 };
        var destOnlyLegacy = new AssetGeneric("DST_ONLY_RAW", AssetType.RawImage, [1, 2, 3, 4]) { assetID = 0x09000005u };
        destOnlyLegacy.SetGame(GameVersion.BFBB);

        source.AddNewAssetHost(AssetHost.FromEvilHop(srcOnlyCounter, GameVersion.BFBB, Platform.GameCube), srcLayer);
        source.AddNewAssetHost(AssetHost.FromEvilHop(srcOnlyTask, GameVersion.BFBB, Platform.GameCube), srcLayer);
        source.AddNewAssetHost(AssetHost.FromEvilHop(modifiedSrcCounter, GameVersion.BFBB, Platform.GameCube), srcLayer);

        destination.AddNewAssetHost(AssetHost.FromEvilHop(modifiedDstCounter, GameVersion.BFBB, Platform.GameCube), dstLayer);
        destination.AddNewAssetHost(AssetHost.FromEvilHop(destOnlyCounter, GameVersion.BFBB, Platform.GameCube), dstLayer);
        destination.AddNewAssetHost(AssetHost.FromLegacy(destOnlyLegacy, destination.Platform), dstLayer);

        Archive delta = ArchiveComparer.CreateDeltaArchive(source, destination);

        // 1. Source-only tombstones remain 0-byte AssetGeneric hosts for opted-in AssetType and DynamicKind.
        foreach (uint removedId in new[] { 0x09000001u, 0x09000002u })
        {
            AssetHost tombstone = delta.GetHost(removedId);
            Assert.False(tombstone.IsEvilHopBacked);
            Assert.IsType<AssetGeneric>(tombstone.LegacyAsset);
            Assert.Empty(tombstone.ToAssetRecord(delta.Game, delta.Platform).Data);
        }

        // 2. Modified and destination-only EvilHop hosts are cloned and isolated from destination mutations.
        AssetHost dstModHost = destination.GetHost(0x09000003u);
        AssetHost deltaModHost = delta.GetHost(0x09000003u);
        Assert.NotSame(dstModHost, deltaModHost);
        Assert.NotSame(dstModHost.EvilHopAsset, deltaModHost.EvilHopAsset);
        Assert.IsType<CounterAsset>(deltaModHost.EvilHopAsset).InitialValue = 42;
        Assert.Equal((short)5, Assert.IsType<CounterAsset>(dstModHost.EvilHopAsset).InitialValue);

        AssetHost dstOnlyHost = destination.GetHost(0x09000004u);
        AssetHost deltaOnlyHost = delta.GetHost(0x09000004u);
        Assert.NotSame(dstOnlyHost, deltaOnlyHost);
        Assert.NotSame(dstOnlyHost.EvilHopAsset, deltaOnlyHost.EvilHopAsset);
        Assert.IsType<CounterAsset>(deltaOnlyHost.EvilHopAsset).InitialValue = 99;
        Assert.Equal((short)3, Assert.IsType<CounterAsset>(dstOnlyHost.EvilHopAsset).InitialValue);

        // 3. Legacy-backed destination hosts are cloned and isolated from destination mutations.
        AssetHost dstLegacyHost = destination.GetHost(0x09000005u);
        AssetHost deltaLegacyHost = delta.GetHost(0x09000005u);
        Assert.NotSame(dstLegacyHost, deltaLegacyHost);
        Assert.NotSame(dstLegacyHost.LegacyAsset, deltaLegacyHost.LegacyAsset);
        Assert.IsType<AssetGeneric>(deltaLegacyHost.LegacyAsset).Data = [9, 8, 7];
        Assert.Equal([1, 2, 3, 4], Assert.IsType<AssetGeneric>(dstLegacyHost.LegacyAsset).Data);
    }

    [Fact]
    public void ArchiveTransformer_ImportHip_PreservesZeroByteOptInRecords()
    {
        var source = CreateArchive();
        int srcLayer = source.AddLayer();
        var emptyRecord = new AssetRecord("IMPORT_ZERO_CNTR", AssetType.Counter, AssetFlags.SourceVirtual, [], GameVersion.BFBB, Platform.GameCube);
        source.AddNewAssetHost(emptyRecord, srcLayer);

        string importPath = Path.Combine(tempRoot, "import_zero_optin.hip");
        source.Save(importPath);

        var target = CreateArchive();
        target.AddLayer();

        var importedIds = target.Transformer.ImportHip(importPath, forceOverwrite: true).ToList();
        Assert.Contains(emptyRecord.AssetID, importedIds);

        AssetHost importedHost = target.GetHost(emptyRecord.AssetID);
        Assert.False(importedHost.IsEvilHopBacked);
        Assert.IsType<AssetGeneric>(importedHost.LegacyAsset);
        Assert.Empty(importedHost.ToAssetRecord(target.Game, target.Platform).Data);
    }

    [Fact]
    public void Archive_SetAssetData_WithEmptyBytes_PreservesZeroByteAssetGenericHost()
    {
        var archive = CreateArchive();
        int layer = archive.AddLayer();

        var counter = new CounterAsset { Id = new AssetId(0x0A000001), Name = "SET_EMPTY_CNTR", InitialValue = 4 };
        archive.AddNewAssetHost(AssetHost.FromEvilHop(counter, GameVersion.BFBB, Platform.GameCube), layer);
        Assert.True(archive.GetHost(0x0A000001u).IsEvilHopBacked);

        archive.SetAssetData(0x0A000001u, [], GameVersion.BFBB, Platform.GameCube);

        AssetHost updatedHost = archive.GetHost(0x0A000001u);
        Assert.False(updatedHost.IsEvilHopBacked);
        Assert.IsType<AssetGeneric>(updatedHost.LegacyAsset);
        Assert.Empty(updatedHost.ToAssetRecord(GameVersion.BFBB, Platform.GameCube).Data);
    }

    [Fact]
    public void GenerateReportTxt_IncludesEvilHopHostsAndLinks_AndResolvesEvilHopTargets()
    {
        var archive = CreateArchive(GameVersion.BFBB, Platform.GameCube, autoLayers: false);
        int layer = archive.AddLayer();

        var target = EvilHopCodecParityFixtures.CreateAsset(AssetType.MorphTarget, GameVersion.BFBB, Platform.GameCube);
        target.Name = "EVIL_TARGET_MORP";
        target.Id = new AssetId(new AssetID("EVIL_TARGET_MORP"));
        var targetHost = AssetHost.FromEvilHop(target, GameVersion.BFBB, Platform.GameCube);

        var evilBase = new CameraCurveAsset
        {
            Id = new AssetId(new AssetID("EVIL_LINKER_CCRV")),
            Name = "EVIL_LINKER_CCRV"
        };
        evilBase.Links.Add(new EvilLink
        {
            SourceEvent = (short)BFBBEvent.SceneBegin,
            DestinationEvent = (short)BFBBEvent.Enable,
            DestinationAssetId = new AssetId(targetHost.AssetID)
        });
        var evilBaseHost = AssetHost.FromEvilHop(evilBase, GameVersion.BFBB, Platform.GameCube);

        var legacyScript = new DynaEnemyIN2Rat("LEGACY_LINKER_SIMP", Vector3.Zero)
        {
            Links =
            [
                new LegacyLink(GameVersion.BFBB)
                {
                    EventReceiveBFBB = BFBBEvent.SceneBegin,
                    EventSendBFBB = BFBBEvent.Run,
                    TargetAsset = targetHost.AssetID
                }
            ]
        };
        legacyScript.SetGame(GameVersion.BFBB);

        archive.AddNewAssetHost(targetHost, layer);
        archive.AddNewAssetHost(evilBaseHost, layer);
        archive.AddNewAsset(legacyScript, layer);

        string hipPath = Path.Combine(tempRoot, "report_test.hip");
        archive.Save(hipPath);

        ArchiveTransformer.GenerateReportTxt(archive, false, HeadlessArchiveHost.Instance);

        string reportPath = hipPath + "_IP_Report.txt";
        Assert.True(File.Exists(reportPath));
        string report = File.ReadAllText(reportPath);

        Assert.Contains("CameraCurve", report);
        Assert.Contains("MorphTarget", report);
        Assert.Contains("EVIL_LINKER_CCRV: 1 links", report);
        Assert.Contains("Enable => SceneBegin => EVIL_TARGET_MORP", report);
        Assert.Contains("LEGACY_LINKER_SIMP: 1 links", report);
        Assert.Contains("Run => SceneBegin => EVIL_TARGET_MORP", report);
    }

    [Fact]
    public void LogAssetOrder_HandlesEvilHopPlatformDynamicAndOptInHosts_WithoutThrowing()
    {
        var archive = CreateArchive(GameVersion.BFBB, Platform.GameCube, autoLayers: false);
        int layer = archive.AddLayer();

        var plat = new PlatformAsset { Id = new AssetId(0x02000001), Name = "EVIL_PLAT" };
        plat.Physical.PlatformType = EvilHop.Assets.PlatformType.ExtendRetract;
        var task = new TaskBoxDynamicAsset { Id = new AssetId(0x02000002), Name = "EVIL_TASK" };
        var curve = new CameraCurveAsset { Id = new AssetId(0x02000003), Name = "EVIL_CCRV" };
        var legacyScript = new DynaEnemyIN2Rat("LEGACY_SIMP", Vector3.Zero);
        legacyScript.SetGame(GameVersion.BFBB);

        var hosts = new[]
        {
            AssetHost.FromEvilHop(plat, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(task, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(curve, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromLegacy(legacyScript, Platform.GameCube)
        };

        var records = new Dictionary<uint, AssetRecord>();
        foreach (var h in hosts)
        {
            archive.AddNewAssetHost(h, layer);
            records[h.AssetID] = h.ToAssetRecord();
        }

        // Should complete cleanly without throwing KeyNotFoundException on EvilHop hosts.
        var ex = Record.Exception(() => ArchiveService.LogAssetOrder(archive, records));
        Assert.Null(ex);
    }

    [Fact]
    public void TableAssetManager_MergeTableAssets_MergesAllSixEvilHopTableModelsInPlaceAndNotifies()
    {
        var archive = CreateArchive(GameVersion.BFBB, Platform.GameCube, autoLayers: false);
        int layer = archive.AddLayer();

        // 1. CollisionTableAsset
        var coll1 = new CollisionTableAsset { Id = new AssetId(0x03000001), Name = "COLL_1" };
        coll1.Entries.Add(new CollisionTableAsset.Entry { ModelId = new AssetId(10), CollisionModelId = new AssetId(100) });
        coll1.Entries.Add(new CollisionTableAsset.Entry { ModelId = new AssetId(20), CollisionModelId = new AssetId(200) });
        var coll2 = new CollisionTableAsset { Id = new AssetId(0x03000002), Name = "COLL_2" };
        coll2.Entries.Add(new CollisionTableAsset.Entry { ModelId = new AssetId(20), CollisionModelId = new AssetId(202) });
        coll2.Entries.Add(new CollisionTableAsset.Entry { ModelId = new AssetId(30), CollisionModelId = new AssetId(300) });

        // 2. JawDataTableAsset
        var jaw1 = new JawDataTableAsset { Id = new AssetId(0x03000003), Name = "JAW_1" };
        jaw1.Entries.Add(new JawDataTableAsset.Entry { SoundId = new AssetId(11) });
        var jaw2 = new JawDataTableAsset { Id = new AssetId(0x03000004), Name = "JAW_2" };
        jaw2.Entries.Add(new JawDataTableAsset.Entry { SoundId = new AssetId(12) });

        // 3. LODTableAsset
        var lodt1 = new LODTableAsset { Id = new AssetId(0x03000005), Name = "LODT_1" };
        lodt1.Entries.Add(new LODTableAsset.Entry { BaseModelId = new AssetId(21), NoRenderDistance = 10f });
        var lodt2 = new LODTableAsset { Id = new AssetId(0x03000006), Name = "LODT_2" };
        lodt2.Entries.Add(new LODTableAsset.Entry { BaseModelId = new AssetId(21), NoRenderDistance = 50f });
        lodt2.Entries.Add(new LODTableAsset.Entry { BaseModelId = new AssetId(22), NoRenderDistance = 60f });

        // 4. PipeInfoTableAsset
        var pipt1 = new PipeInfoTableAsset { Id = new AssetId(0x03000007), Name = "PIPT_1" };
        pipt1.Entries.Add(new PipeInfoTableAsset.Entry { ModelId = new AssetId(31), SubObjectBits = 1, AlphaDiscard = 1 });
        var pipt2 = new PipeInfoTableAsset { Id = new AssetId(0x03000008), Name = "PIPT_2" };
        pipt2.Entries.Add(new PipeInfoTableAsset.Entry { ModelId = new AssetId(31), SubObjectBits = 1, AlphaDiscard = 9 });
        pipt2.Entries.Add(new PipeInfoTableAsset.Entry { ModelId = new AssetId(31), SubObjectBits = 2, AlphaDiscard = 2 });

        // 5. SimpleShadowTableAsset
        var shdw1 = new SimpleShadowTableAsset { Id = new AssetId(0x03000009), Name = "SHDW_1" };
        shdw1.Entries.Add(new SimpleShadowTableAsset.Entry { ModelId = new AssetId(41), ShadowModelId = new AssetId(401) });
        var shdw2 = new SimpleShadowTableAsset { Id = new AssetId(0x0300000A), Name = "SHDW_2" };
        shdw2.Entries.Add(new SimpleShadowTableAsset.Entry { ModelId = new AssetId(42), ShadowModelId = new AssetId(402) });

        // 6. SoundInfoAsset
        var sndi1 = new SoundInfoAsset { Id = new AssetId(0x0300000B), Name = "SNDI_1" };
        sndi1.Effects.Add(new SoundInfoAsset.DspHeader { SoundAssetId = new AssetId(51), SampleRate = 32000 });
        sndi1.SoundBanks.Add(new SoundInfoAsset.SoundBank { Version = 1 });
        sndi1.Sounds.Add(new SoundInfoAsset.Sound { SoundAssetId = new AssetId(61), SoundBankIndex = 0 });

        var sndi2 = new SoundInfoAsset { Id = new AssetId(0x0300000C), Name = "SNDI_2" };
        sndi2.Effects.Add(new SoundInfoAsset.DspHeader { SoundAssetId = new AssetId(51), SampleRate = 48000 }); // duplicate ignored
        sndi2.Effects.Add(new SoundInfoAsset.DspHeader { SoundAssetId = new AssetId(52), SampleRate = 44100 });
        sndi2.SoundBanks.Add(new SoundInfoAsset.SoundBank { Version = 2 });
        sndi2.Sounds.Add(new SoundInfoAsset.Sound { SoundAssetId = new AssetId(62), SoundBankIndex = 0 });

        var primaryHosts = new[]
        {
            AssetHost.FromEvilHop(coll1, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(jaw1, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(lodt1, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(pipt1, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(shdw1, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(sndi1, GameVersion.BFBB, Platform.GameCube)
        };
        var secondaryHosts = new[]
        {
            AssetHost.FromEvilHop(coll2, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(jaw2, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(lodt2, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(pipt2, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(shdw2, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(sndi2, GameVersion.BFBB, Platform.GameCube)
        };

        var notifications = new List<(uint Id, bool Hard)>();
        foreach (var h in primaryHosts)
        {
            h.AssetPropertyChanged += hard => notifications.Add((h.AssetID, hard));
            archive.AddNewAssetHost(h, layer);
        }
        foreach (var h in secondaryHosts)
            archive.AddNewAssetHost(h, layer);

        archive.TableManager.MergeTableAssets();

        // Only the 6 primary hosts remain.
        Assert.Equal(6, archive.AssetCount);
        foreach (var sec in secondaryHosts)
            Assert.False(archive.ContainsAsset(sec.AssetID));

        // Every primary host received NotifyAssetChanged(false).
        Assert.Equal(6, notifications.Count);
        Assert.All(notifications, n => Assert.False(n.Hard));

        // Verify merged contents.
        Assert.Equal(3, coll1.Entries.Count);
        Assert.Equal(202u, coll1.Entries.Single(e => e.ModelId.Value == 20).CollisionModelId.Value);

        Assert.Equal(2, jaw1.Entries.Count);

        Assert.Equal(2, lodt1.Entries.Count);
        Assert.Equal(50f, lodt1.Entries.Single(e => e.BaseModelId.Value == 21).NoRenderDistance);

        Assert.Equal(2, pipt1.Entries.Count);
        Assert.Equal((byte)9, pipt1.Entries.Single(e => e.SubObjectBits == 1).AlphaDiscard);

        Assert.Equal(2, shdw1.Entries.Count);

        Assert.Equal(2, sndi1.Effects.Count);
        Assert.Equal(32000u, sndi1.Effects.Single(e => e.SoundAssetId.Value == 51).SampleRate);
        Assert.Equal(2, sndi1.SoundBanks.Count);
        Assert.Equal((byte)1, sndi1.Sounds.Single(s => s.SoundAssetId.Value == 62).SoundBankIndex);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SaveFileScene_Read_DecodesEvilHopBaseAssetsDynamicKindsAndTaskBox(bool autoLayers)
    {
        var archive = CreateArchive(GameVersion.BFBB, Platform.GameCube, autoLayers: autoLayers);
        int layer = autoLayers ? -1 : archive.AddLayer();

        var evilPersistentTimer = new TimerAsset
        {
            Id = new AssetId(0x04000001),
            Name = "EVIL_TIMR_PERSIST",
            IsEnabled = true,
            IsPersistent = true
        };
        var evilNonPersistentCounter = new CounterAsset
        {
            Id = new AssetId(0x04000002),
            Name = "EVIL_CNTR_NONPERSIST",
            IsEnabled = true,
            IsPersistent = false
        };
        var evilTeleport = new TeleportDynamicAsset
        {
            Id = new AssetId(0x04000003),
            Name = "EVIL_TELEPORT",
            IsEnabled = true,
            IsPersistent = false
        };
        var evilTaskBox = new TaskBoxDynamicAsset
        {
            Id = new AssetId(0x04000004),
            Name = "EVIL_TASKBOX",
            IsEnabled = true,
            IsPersistent = false,
            MakesPersistent = true
        };
        var persistentSimp = new SimpleObjectAsset
        {
            Id = new AssetId(0x04000005),
            Name = "SIMP_PERSIST",
            IsEnabled = true,
            IsPersistent = true
        };

        archive.AddNewAssetHost(AssetHost.FromEvilHop(evilPersistentTimer, GameVersion.BFBB, Platform.GameCube), layer);
        archive.AddNewAssetHost(AssetHost.FromEvilHop(evilNonPersistentCounter, GameVersion.BFBB, Platform.GameCube), layer);
        archive.AddNewAssetHost(AssetHost.FromEvilHop(evilTeleport, GameVersion.BFBB, Platform.GameCube), layer);
        archive.AddNewAssetHost(AssetHost.FromEvilHop(evilTaskBox, GameVersion.BFBB, Platform.GameCube), layer);
        archive.AddNewAssetHost(AssetHost.FromEvilHop(persistentSimp, GameVersion.BFBB, Platform.GameCube), layer);

        // Build a valid BFBB GameCube room buffer with visited header (bit 0 = 1) + 2 floats + enough zero bits for all assets.
        byte[] roomData = new byte[64];
        roomData[3] = 0x01; // serial bit 0 = 1 in GameCube big-endian 32-bit word layout

        var state = SaveFileScene.Read(archive, Platform.GameCube, roomData);

        Assert.Null(state.Error);
        Assert.True(state.IsVisited);
        Assert.Equal(4, state.Assets.Count);

        var timerState = Assert.Single(state.Assets, a => a.AssetID == 0x04000001u);
        Assert.Equal((ushort)evilPersistentTimer.Physical.BaseFlags, timerState.BaseFlags);
        Assert.False(timerState.RuntimePersistent);
        Assert.Equal(3, timerState.Fields.Count); // Enabled, State, Seconds Left

        Assert.DoesNotContain(state.Assets, a => a.AssetID == 0x04000002u);

        var teleportState = Assert.Single(state.Assets, a => a.AssetID == 0x04000003u);
        Assert.True(teleportState.RuntimePersistent);
        Assert.Equal(4, teleportState.Fields.Count); // Enabled, Visible, Open, Current Player State

        var taskBoxState = Assert.Single(state.Assets, a => a.AssetID == 0x04000004u);
        Assert.True(taskBoxState.RuntimePersistent);
        Assert.Single(taskBoxState.Fields); // State

        Assert.Contains(state.Assets, a => a.AssetID == persistentSimp.Id.Value);
    }

    [Fact]
    public void DuplicateAndClipboardBatchRemapping_UpdatesLinkedEvilHopAndMixedLegacyHosts()
    {
        var archive = CreateArchive(GameVersion.BFBB, Platform.GameCube, autoLayers: false);
        int layer = archive.AddLayer();

        uint simpId = BKDRHash.Calculate("BATCH_SIMP_01");
        uint platId = BKDRHash.Calculate("BATCH_PLAT_01");
        uint timrId = BKDRHash.Calculate("BATCH_TIMR_01");
        uint grupId = BKDRHash.Calculate("BATCH_GRUP_01");
        uint externalModelId = BKDRHash.Calculate("EXTERNAL_MODL_01");

        var simp = new SimpleObjectAsset { Id = new AssetId(simpId), Name = "BATCH_SIMP_01" };
        ((IHasModel)simp).ModelId = new AssetId(externalModelId);
        simp.Links.Add(new EvilLink { DestinationAssetId = new AssetId(platId) });

        var plat = new PlatformAsset { Id = new AssetId(platId), Name = "BATCH_PLAT_01" };
        plat.Physical.ModelId = new AssetId(externalModelId);
        plat.Links.Add(new EvilLink { DestinationAssetId = new AssetId(timrId) });

        var timr = new TimerAsset { Id = new AssetId(timrId), Name = "BATCH_TIMR_01", Seconds = 3.0f };
        timr.Links.Add(new EvilLink { DestinationAssetId = new AssetId(grupId) });

        var grup = new GroupAsset { Id = new AssetId(grupId), Name = "BATCH_GRUP_01" };
        grup.Items.Add(new AssetId(simpId));
        grup.Items.Add(new AssetId(platId));
        grup.Items.Add(new AssetId(timrId));
        grup.Links.Add(new EvilLink { DestinationAssetId = new AssetId(simpId) });

        var legacyMvpt = new DynaEnemyIN2Rat("BATCH_LEGACY_MVPT_01", Vector3.Zero)
        {
            Links =
            [
                new IndustrialPark.Assets.Link(GameVersion.BFBB) { TargetAsset = simpId },
                new IndustrialPark.Assets.Link(GameVersion.BFBB) { TargetAsset = platId },
                new IndustrialPark.Assets.Link(GameVersion.BFBB) { TargetAsset = timrId },
                new IndustrialPark.Assets.Link(GameVersion.BFBB) { TargetAsset = grupId },
            ]
        };
        legacyMvpt.SetGame(GameVersion.BFBB);

        AssetHost[] sourceHosts =
        [
            AssetHost.FromEvilHop(simp, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(plat, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(timr, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromEvilHop(grup, GameVersion.BFBB, Platform.GameCube),
            AssetHost.FromLegacy(legacyMvpt, Platform.GameCube),
        ];

        foreach (AssetHost h in sourceHosts)
            archive.AddNewAssetHost(h, layer);

        // Guard null/empty dictionaries in ReplaceReferencesOn without mutating hosts.
        AssetService.ReplaceReferencesOn(sourceHosts[0], null);
        AssetService.ReplaceReferencesOn(sourceHosts[0], new Dictionary<uint, uint>());
        Assert.Equal(platId, simp.Links[0].DestinationAssetId.Value);

        // 1. DuplicateAssetHosts remaps internal references across both EvilHop and legacy hosts while preserving external IDs.
        var duplicated = AssetService.DuplicateAssetHosts(
            sourceHosts,
            _ => layer,
            archive.ContainsAsset,
            updateReferences: true).ToList();

        Assert.Equal(sourceHosts.Length, duplicated.Count);
        var dupByPrefix = duplicated.Select(d => d.host).ToList();
        var dupSimpHost = Assert.Single(dupByPrefix, h => h.AssetName.StartsWith("BATCH_SIMP", StringComparison.Ordinal));
        var dupPlatHost = Assert.Single(dupByPrefix, h => h.AssetName.StartsWith("BATCH_PLAT", StringComparison.Ordinal));
        var dupTimrHost = Assert.Single(dupByPrefix, h => h.AssetName.StartsWith("BATCH_TIMR", StringComparison.Ordinal));
        var dupGrupHost = Assert.Single(dupByPrefix, h => h.AssetName.StartsWith("BATCH_GRUP", StringComparison.Ordinal));
        var dupLegacyHost = Assert.Single(dupByPrefix, h => h.AssetName.StartsWith("BATCH_LEGACY_MVPT", StringComparison.Ordinal));

        var dupSimp = Assert.IsType<SimpleObjectAsset>(dupSimpHost.EvilHopAsset);
        var dupPlat = Assert.IsType<PlatformAsset>(dupPlatHost.EvilHopAsset);
        var dupTimr = Assert.IsType<TimerAsset>(dupTimrHost.EvilHopAsset);
        var dupGrup = Assert.IsType<GroupAsset>(dupGrupHost.EvilHopAsset);
        var dupLegacy = Assert.IsType<DynaEnemyIN2Rat>(dupLegacyHost.LegacyAsset);

        Assert.NotEqual(simpId, dupSimpHost.AssetID);
        Assert.Equal(externalModelId, ((IHasModel)dupSimp).ModelId.Value);
        Assert.Equal(dupPlatHost.AssetID, dupSimp.Links[0].DestinationAssetId.Value);
        Assert.Equal(dupTimrHost.AssetID, dupPlat.Links[0].DestinationAssetId.Value);
        Assert.Equal(dupGrupHost.AssetID, dupTimr.Links[0].DestinationAssetId.Value);
        Assert.Equal([dupSimpHost.AssetID, dupPlatHost.AssetID, dupTimrHost.AssetID], dupGrup.Items.Select(i => i.Value));
        Assert.Equal(dupSimpHost.AssetID, dupGrup.Links[0].DestinationAssetId.Value);
        Assert.Equal(
            [dupSimpHost.AssetID, dupPlatHost.AssetID, dupTimrHost.AssetID, dupGrupHost.AssetID],
            dupLegacy.Links.Select(l => (uint)l.TargetAsset));

        // 2. ClipboardToAssetHosts with colliding IDs remaps internal references across all pasted hosts.
        List<AssetClipboard> clipboard = AssetService.AssetHostsToClipboard(
            sourceHosts,
            Platform.GameCube,
            (_, data) => data,
            HeadlessArchiveHost.Instance.Prompts);

        List<AssetHost> pasted = AssetService.ClipboardToAssetHosts(
            Platform.GameCube,
            GameVersion.BFBB,
            updateRefs: true,
            replaceExisting: false,
            archive.ContainsAsset,
            isTemplate: false,
            clipboard,
            HeadlessArchiveHost.Instance.Prompts);

        Assert.Equal(sourceHosts.Length, pasted.Count);
        var pasteSimpHost = Assert.Single(pasted, h => h.AssetName.StartsWith("BATCH_SIMP", StringComparison.Ordinal));
        var pastePlatHost = Assert.Single(pasted, h => h.AssetName.StartsWith("BATCH_PLAT", StringComparison.Ordinal));
        var pasteTimrHost = Assert.Single(pasted, h => h.AssetName.StartsWith("BATCH_TIMR", StringComparison.Ordinal));
        var pasteGrupHost = Assert.Single(pasted, h => h.AssetName.StartsWith("BATCH_GRUP", StringComparison.Ordinal));

        var pasteSimp = Assert.IsType<SimpleObjectAsset>(pasteSimpHost.EvilHopAsset);
        var pastePlat = Assert.IsType<PlatformAsset>(pastePlatHost.EvilHopAsset);
        var pasteTimr = Assert.IsType<TimerAsset>(pasteTimrHost.EvilHopAsset);
        var pasteGrup = Assert.IsType<GroupAsset>(pasteGrupHost.EvilHopAsset);

        Assert.Equal(externalModelId, ((IHasModel)pasteSimp).ModelId.Value);
        Assert.Equal(pastePlatHost.AssetID, pasteSimp.Links[0].DestinationAssetId.Value);
        Assert.Equal(pasteTimrHost.AssetID, pastePlat.Links[0].DestinationAssetId.Value);
        Assert.Equal(pasteGrupHost.AssetID, pasteTimr.Links[0].DestinationAssetId.Value);
        Assert.Equal([pasteSimpHost.AssetID, pastePlatHost.AssetID, pasteTimrHost.AssetID], pasteGrup.Items.Select(i => i.Value));
        Assert.Equal(pasteSimpHost.AssetID, pasteGrup.Links[0].DestinationAssetId.Value);
    }
}
