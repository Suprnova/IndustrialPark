using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace IndustrialParkTest;

[Collection("Asset reference display")]
public class ArchiveScaleSnapshotCapturerTests
{
    private static Archive CreateArchive(string name = "scale_snapshot_test", GameVersion game = GameVersion.BFBB, Platform platform = Platform.GameCube) =>
        new(
            platform,
            game,
            new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            name,
            false,
            false,
            false,
            HeadlessArchiveHost.Instance);

    private sealed class OpenArchivesWorkspaceHost(params Archive[] archives) : IArchiveWorkspaceHost
    {
        public IEnumerable<Archive> OpenArchives => archives;

        public Archive FindArchiveContainingAsset(uint assetID) =>
            archives.FirstOrDefault(a => a != null && a.ContainsAsset(assetID));

        public Archive FindArchiveContainingAsset(IndustrialPark.Assets.Asset asset) =>
            asset != null ? FindArchiveContainingAsset(asset.assetID) : null;

        public void CloseAssetEditor(IndustrialPark.Assets.Asset asset) { }

        public void RegisterArchiveSubscriptions(Archive archive) { }
    }

    private static AssetHost CreateEvilHopModlHost(string name, byte[] payloadBytes, GameVersion game = GameVersion.BFBB, Platform platform = Platform.GameCube)
    {
        uint id = AssetRecord.BKDRHash(name);
        var record = new AssetRecord
        {
            AssetID = id,
            AssetKind = new AssetKind(AssetType.Model),
            AssetName = name,
            Data = payloadBytes,
            FileSize = payloadBytes.Length,
            Game = game,
            Platform = platform
        };

        var host = AssetHost.FromRecord(record, preferEvilHop: true);
        Assert.True(host.IsEvilHopBacked);
        Assert.IsAssignableFrom<PayloadAsset>(host.EvilHopAsset);
        return host;
    }

    private static AssetHost CreateEvilHopSimpHost(string name, uint modelId, GameVersion game = GameVersion.BFBB, Platform platform = Platform.GameCube)
    {
        var simp = new SimpleObjectAsset
        {
            Id = new AssetId(AssetRecord.BKDRHash(name)),
            Name = name
        };
        simp.Physical.ModelId = new AssetId(modelId);
        return AssetHost.FromEvilHop(simp, game, platform);
    }

    [Fact]
    public void Capture_DeduplicatesSharedModelsAcrossEntities_AndMapsEveryHost()
    {
        var entityArchive = CreateArchive("entities");
        var modelArchive = CreateArchive("models");
        int entityLayer = entityArchive.AddLayer(LayerType.Default);
        int modelLayer = modelArchive.AddLayer(LayerType.Default);

        byte[] modelPayloadA = BuildSyntheticClump();
        byte[] modelPayloadB = BuildSyntheticClump();
        modelPayloadB[^1] ^= 0x5A;

        var modelHostA = CreateEvilHopModlHost("SHARED_MODEL_A", modelPayloadA);
        var modelHostB = CreateEvilHopModlHost("SHARED_MODEL_B", modelPayloadB);
        modelArchive.AddNewAssetHost(modelHostA, modelLayer);
        modelArchive.AddNewAssetHost(modelHostB, modelLayer);

        var entityHosts = new List<AssetHost>();
        for (int i = 0; i < 6; i++)
        {
            uint modelId = (i % 2 == 0) ? modelHostA.AssetID : modelHostB.AssetID;
            var simpHost = CreateEvilHopSimpHost($"SIMP_{i:D2}", modelId);
            entityArchive.AddNewAssetHost(simpHost, entityLayer);
            entityHosts.Add(simpHost);
        }

        var factor = new Vector3(1f, 2f, 1f);
        var host = new HeadlessArchiveHost(workspace: new OpenArchivesWorkspaceHost(entityArchive, modelArchive));
        var snapshot = ArchiveScaleSnapshotCapturer.Capture(entityArchive, factor, host: host);

        Assert.Empty(snapshot.Messages);
        Assert.Equal(2, snapshot.BakeWorkItems.Count);
        Assert.Equal(6, snapshot.BakedModelIdByHostId.Count);

        string expectedNameA = ArchiveModelBakeService.BuildBakedScaleAssetName("SHARED_MODEL_A", factor);
        string expectedNameB = ArchiveModelBakeService.BuildBakedScaleAssetName("SHARED_MODEL_B", factor);
        uint expectedIdA = AssetRecord.BKDRHash(expectedNameA);
        uint expectedIdB = AssetRecord.BKDRHash(expectedNameB);

        var workItemA = Assert.Single(snapshot.BakeWorkItems, item => item.SourceModelAssetId == modelHostA.AssetID);
        var workItemB = Assert.Single(snapshot.BakeWorkItems, item => item.SourceModelAssetId == modelHostB.AssetID);

        Assert.Equal(expectedNameA, workItemA.NewAssetName);
        Assert.Equal(expectedIdA, workItemA.NewAssetId);
        Assert.Equal(modelPayloadA, workItemA.DetachedRecord.Data);
        Assert.Equal(modelPayloadA.Length, workItemA.DetachedRecord.FileSize);

        Assert.Equal(expectedNameB, workItemB.NewAssetName);
        Assert.Equal(expectedIdB, workItemB.NewAssetId);
        Assert.Equal(modelPayloadB, workItemB.DetachedRecord.Data);
        Assert.Equal(modelPayloadB.Length, workItemB.DetachedRecord.FileSize);

        for (int i = 0; i < entityHosts.Count; i++)
        {
            uint expectedMappedId = (i % 2 == 0) ? expectedIdA : expectedIdB;
            Assert.Equal(expectedMappedId, snapshot.BakedModelIdByHostId[entityHosts[i].AssetID]);
        }
    }

    [Fact]
    public void Capture_EmitsPerEntityMessages_ForCachedMissingAndDuplicateArchiveModels()
    {
        var entityArchive = CreateArchive("entities");
        var modelArchive1 = CreateArchive("models_1");
        var modelArchive2 = CreateArchive("models_2");
        int entityLayer = entityArchive.AddLayer(LayerType.Default);
        int modelLayer1 = modelArchive1.AddLayer(LayerType.Default);
        int modelLayer2 = modelArchive2.AddLayer(LayerType.Default);

        uint missingModelId = 0xDEADBEEFu;
        byte[] clumpBytes = BuildSyntheticClump();
        var dupModel1 = CreateEvilHopModlHost("DUP_MODEL", clumpBytes);
        var dupModel2 = CreateEvilHopModlHost("DUP_MODEL", clumpBytes);
        modelArchive1.AddNewAssetHost(dupModel1, modelLayer1);
        modelArchive2.AddNewAssetHost(dupModel2, modelLayer2);

        entityArchive.AddNewAssetHost(CreateEvilHopSimpHost("MISSING_A", missingModelId), entityLayer);
        entityArchive.AddNewAssetHost(CreateEvilHopSimpHost("MISSING_B", missingModelId), entityLayer);
        entityArchive.AddNewAssetHost(CreateEvilHopSimpHost("DUP_A", dupModel1.AssetID), entityLayer);
        entityArchive.AddNewAssetHost(CreateEvilHopSimpHost("DUP_B", dupModel1.AssetID), entityLayer);

        var host = new HeadlessArchiveHost(workspace: new OpenArchivesWorkspaceHost(entityArchive, modelArchive1, modelArchive2));
        var snapshot = ArchiveScaleSnapshotCapturer.Capture(entityArchive, new Vector3(1f, 2f, 1f), host: host);

        Assert.Empty(snapshot.BakeWorkItems);
        Assert.Empty(snapshot.BakedModelIdByHostId);
        Assert.Equal(
            [
                $"Unable to bake scale for asset MISSING_A: model 0x{missingModelId:X8} not found in open archives.",
                $"Unable to bake scale for asset MISSING_B: model 0x{missingModelId:X8} not found in open archives.",
                $"Unable to bake scale for asset DUP_A: model 0x{dupModel1.AssetID:X8} found in more than one open archive.",
                $"Unable to bake scale for asset DUP_B: model 0x{dupModel1.AssetID:X8} found in more than one open archive."
            ],
            snapshot.Messages);
    }

    [Fact]
    public void Capture_PreExistingBakedModel_PopulatesMappingWithoutQueuingWorkItem()
    {
        var entityArchive = CreateArchive("entities");
        var modelArchive = CreateArchive("models");
        int entityLayer = entityArchive.AddLayer(LayerType.Default);
        int modelLayer = modelArchive.AddLayer(LayerType.Default);

        var factor = new Vector3(1f, 2f, 1f);
        byte[] clumpBytes = BuildSyntheticClump();
        var sourceModel = CreateEvilHopModlHost("EXISTING_SOURCE_MODEL", clumpBytes);
        modelArchive.AddNewAssetHost(sourceModel, modelLayer);

        string bakedName = ArchiveModelBakeService.BuildBakedScaleAssetName("EXISTING_SOURCE_MODEL", factor);
        var preExistingBakedModel = CreateEvilHopModlHost(bakedName, clumpBytes);
        modelArchive.AddNewAssetHost(preExistingBakedModel, modelLayer);

        var simp1 = CreateEvilHopSimpHost("SIMP_EXISTING_1", sourceModel.AssetID);
        var simp2 = CreateEvilHopSimpHost("SIMP_EXISTING_2", sourceModel.AssetID);
        entityArchive.AddNewAssetHost(simp1, entityLayer);
        entityArchive.AddNewAssetHost(simp2, entityLayer);

        var host = new HeadlessArchiveHost(workspace: new OpenArchivesWorkspaceHost(entityArchive, modelArchive));
        var snapshot = ArchiveScaleSnapshotCapturer.Capture(entityArchive, factor, host: host);

        Assert.Empty(snapshot.Messages);
        Assert.Empty(snapshot.BakeWorkItems);
        Assert.Equal(2, snapshot.BakedModelIdByHostId.Count);
        Assert.Equal(preExistingBakedModel.AssetID, snapshot.BakedModelIdByHostId[simp1.AssetID]);
        Assert.Equal(preExistingBakedModel.AssetID, snapshot.BakedModelIdByHostId[simp2.AssetID]);
    }

    [Fact]
    public void Capture_EvilHopAndLegacyModlAndMinf_ProduceEquivalentNamesIdsAndDetachedPayloads()
    {
        var factor = new Vector3(1.5f, 0.5f, 2f);
        byte[] clumpBytes = BuildSyntheticClump();

        // 1. EvilHop MODL vs Legacy AssetMODL
        var evilModlArchive = CreateArchive("evil_modl");
        int evilModlLayer = evilModlArchive.AddLayer(LayerType.Default);
        var evilModlHost = CreateEvilHopModlHost("EQUIV_MODL", (byte[])clumpBytes.Clone());
        evilModlArchive.AddNewAssetHost(evilModlHost, evilModlLayer);
        var evilModlSimp = CreateEvilHopSimpHost("SIMP_EQUIV_MODL", evilModlHost.AssetID);
        evilModlArchive.AddNewAssetHost(evilModlSimp, evilModlLayer);

        var legacyModlArchive = CreateArchive("legacy_modl");
        int legacyModlLayer = legacyModlArchive.AddLayer(LayerType.Default);
        var legacyModl = new AssetMODL("EQUIV_MODL", (byte[])clumpBytes.Clone());
        var legacyModlHost = AssetHost.FromLegacy(legacyModl, Platform.GameCube);
        Assert.False(legacyModlHost.IsEvilHopBacked);
        legacyModlArchive.AddNewAssetHost(legacyModlHost, legacyModlLayer);
        var legacyModlSimp = new AssetSIMP("SIMP_EQUIV_MODL", Vector3.Zero, AssetTemplate.Simple_Object)
        {
            Model = legacyModlHost.AssetID
        };
        legacyModlArchive.AddNewAsset(legacyModlSimp, legacyModlLayer);

        var evilModlSnap = ArchiveScaleSnapshotCapturer.Capture(
            evilModlArchive,
            factor,
            host: new HeadlessArchiveHost(workspace: new OpenArchivesWorkspaceHost(evilModlArchive)));
        var legacyModlSnap = ArchiveScaleSnapshotCapturer.Capture(
            legacyModlArchive,
            factor,
            host: new HeadlessArchiveHost(workspace: new OpenArchivesWorkspaceHost(legacyModlArchive)));

        var evilModlItem = Assert.Single(evilModlSnap.BakeWorkItems);
        var legacyModlItem = Assert.Single(legacyModlSnap.BakeWorkItems);

        Assert.Equal(evilModlItem.NewAssetName, legacyModlItem.NewAssetName);
        Assert.Equal(evilModlItem.NewAssetId, legacyModlItem.NewAssetId);
        Assert.Equal(evilModlItem.DetachedRecord.Data, legacyModlItem.DetachedRecord.Data);
        Assert.Equal(evilModlSnap.BakedModelIdByHostId[evilModlSimp.AssetID], legacyModlSnap.BakedModelIdByHostId[legacyModlSimp.assetID]);

        // Mutate live legacy MODL buffer after capture -> snapshot buffer must remain detached
        byte originalByte = legacyModlItem.DetachedRecord.Data[0];
        legacyModl.Data[0] ^= 0xFF;
        Assert.Equal(originalByte, legacyModlItem.DetachedRecord.Data[0]);

        // 2. EvilHop ModelInfoAsset vs Legacy AssetMINF
        var evilMinfArchive = CreateArchive("evil_minf");
        int evilMinfLayer = evilMinfArchive.AddLayer(LayerType.Default);
        var evilMinf = new ModelInfoAsset
        {
            Id = new AssetId(AssetRecord.BKDRHash("EQUIV_MINF")),
            Name = "EQUIV_MINF"
        };
        var evilMinfHost = AssetHost.FromEvilHop(evilMinf, GameVersion.BFBB, Platform.GameCube);
        evilMinfArchive.AddNewAssetHost(evilMinfHost, evilMinfLayer);
        var evilMinfSimp = CreateEvilHopSimpHost("SIMP_EQUIV_MINF", evilMinfHost.AssetID);
        evilMinfArchive.AddNewAssetHost(evilMinfSimp, evilMinfLayer);

        var legacyMinfArchive = CreateArchive("legacy_minf");
        int legacyMinfLayer = legacyMinfArchive.AddLayer(LayerType.Default);
        var legacyMinf = new AssetMINF("EQUIV_MINF");
        var legacyMinfHost = AssetHost.FromLegacy(legacyMinf, Platform.GameCube);
        Assert.False(legacyMinfHost.IsEvilHopBacked);
        legacyMinfArchive.AddNewAssetHost(legacyMinfHost, legacyMinfLayer);
        var legacyMinfSimp = new AssetSIMP("SIMP_EQUIV_MINF", Vector3.Zero, AssetTemplate.Simple_Object)
        {
            Model = legacyMinfHost.AssetID
        };
        legacyMinfArchive.AddNewAsset(legacyMinfSimp, legacyMinfLayer);

        var evilMinfSnap = ArchiveScaleSnapshotCapturer.Capture(
            evilMinfArchive,
            factor,
            host: new HeadlessArchiveHost(workspace: new OpenArchivesWorkspaceHost(evilMinfArchive)));
        var legacyMinfSnap = ArchiveScaleSnapshotCapturer.Capture(
            legacyMinfArchive,
            factor,
            host: new HeadlessArchiveHost(workspace: new OpenArchivesWorkspaceHost(legacyMinfArchive)));

        var evilMinfItem = Assert.Single(evilMinfSnap.BakeWorkItems);
        var legacyMinfItem = Assert.Single(legacyMinfSnap.BakeWorkItems);

        Assert.Equal(evilMinfItem.NewAssetName, legacyMinfItem.NewAssetName);
        Assert.Equal(evilMinfItem.NewAssetId, legacyMinfItem.NewAssetId);
        Assert.Equal(evilMinfSnap.BakedModelIdByHostId[evilMinfSimp.AssetID], legacyMinfSnap.BakedModelIdByHostId[legacyMinfSimp.assetID]);

        // 3. Legacy AssetMODL with null assetName produces identical name as empty string
        var nullNameArchive = CreateArchive("null_name_modl");
        int nullNameLayer = nullNameArchive.AddLayer(LayerType.Default);
        var nullNameModl = new AssetMODL("TEMP_NAME", (byte[])clumpBytes.Clone())
        {
            assetName = null
        };
        var nullNameHost = AssetHost.FromLegacy(nullNameModl, Platform.GameCube);
        nullNameArchive.AddNewAssetHost(nullNameHost, nullNameLayer);
        var nullNameSimp = CreateEvilHopSimpHost("SIMP_NULL_NAME", nullNameHost.AssetID);
        nullNameArchive.AddNewAssetHost(nullNameSimp, nullNameLayer);

        var nullNameSnap = ArchiveScaleSnapshotCapturer.Capture(
            nullNameArchive,
            factor,
            host: new HeadlessArchiveHost(workspace: new OpenArchivesWorkspaceHost(nullNameArchive)));

        var nullNameItem = Assert.Single(nullNameSnap.BakeWorkItems);
        string expectedNullBakedName = ArchiveModelBakeService.BuildBakedScaleAssetName("", factor);
        Assert.Equal(expectedNullBakedName, nullNameItem.NewAssetName);
        Assert.Equal(AssetRecord.BKDRHash(expectedNullBakedName), nullNameItem.NewAssetId);
    }

    [Fact]
    public void Capture_JspWorkItems_DetachPayloadsForEvilHopJspInfoEvilHopJspAndLegacyJsp()
    {
        var archive = CreateArchive("jsp_detachment");
        int layer = archive.AddLayer(LayerType.Default);

        byte[] clumpBytes = BuildSyntheticClump();

        // 1. EvilHop IsJspInfo payload
        var jspInfoLegacySource = new AssetJSP_INFO("EVILHOP_JSP_INFO", GameVersion.BFBB, Platform.GameCube);
        byte[] jspInfoBytes = AssetService.BuildAssetRecord(jspInfoLegacySource, Platform.GameCube).Data;
        var evilJspInfoRecord = new AssetRecord
        {
            AssetID = jspInfoLegacySource.assetID,
            AssetKind = AssetKind.JspInfo,
            AssetName = "EVILHOP_JSP_INFO",
            Data = (byte[])jspInfoBytes.Clone(),
            FileSize = jspInfoBytes.Length,
            Game = GameVersion.BFBB,
            Platform = Platform.GameCube
        };
        var evilJspInfoHost = AssetHost.FromRecord(evilJspInfoRecord, preferEvilHop: true);
        Assert.True(evilJspInfoHost.IsEvilHopBacked);
        Assert.True(evilJspInfoHost.AssetKind.IsJspInfo);
        Assert.IsAssignableFrom<PayloadAsset>(evilJspInfoHost.EvilHopAsset);
        archive.AddNewAssetHost(evilJspInfoHost, layer);

        // 2. EvilHop IsJspInfo with empty payload -> should be skipped
        var emptyJspInfoRecord = new AssetRecord
        {
            AssetID = AssetRecord.BKDRHash("EMPTY_JSP_INFO"),
            AssetKind = AssetKind.JspInfo,
            AssetName = "EMPTY_JSP_INFO",
            Data = Array.Empty<byte>(),
            FileSize = 0,
            Game = GameVersion.BFBB,
            Platform = Platform.GameCube
        };
        var emptyJspInfoHost = AssetHost.FromRecord(emptyJspInfoRecord, preferEvilHop: true);
        archive.AddNewAssetHost(emptyJspInfoHost, layer);

        // 3. EvilHop non-IsJspInfo JSP payload
        var evilJspRecord = new AssetRecord
        {
            AssetID = AssetRecord.BKDRHash("EVILHOP_JSP_RAW"),
            AssetKind = new AssetKind(AssetType.JSP),
            AssetName = "EVILHOP_JSP_RAW",
            Data = (byte[])clumpBytes.Clone(),
            FileSize = clumpBytes.Length,
            Game = GameVersion.BFBB,
            Platform = Platform.GameCube
        };
        var evilJspHost = AssetHost.FromRecord(evilJspRecord, preferEvilHop: true);
        Assert.True(evilJspHost.IsEvilHopBacked);
        Assert.False(evilJspHost.AssetKind.IsJspInfo);
        archive.AddNewAssetHost(evilJspHost, layer);

        // 4. Legacy AssetJSP
        byte[] legacyJspData = (byte[])clumpBytes.Clone();
        var legacyJsp = new AssetJSP("LEGACY_JSP_RAW", AssetType.JSP, legacyJspData);
        var legacyJspHost = AssetHost.FromLegacy(legacyJsp, Platform.GameCube);
        Assert.False(legacyJspHost.IsEvilHopBacked);
        archive.AddNewAssetHost(legacyJspHost, layer);

        var host = new HeadlessArchiveHost(workspace: new OpenArchivesWorkspaceHost(archive));
        var snapshot = ArchiveScaleSnapshotCapturer.Capture(archive, new Vector3(1f, 2f, 1f), host: host);

        Assert.Equal(3, snapshot.JspWorkItems.Count);

        var jspInfoItem = Assert.Single(snapshot.JspWorkItems, item => item.AssetId == evilJspInfoHost.AssetID);
        Assert.True(jspInfoItem.IsJspInfo);
        Assert.Null(jspInfoItem.RawData);
        Assert.NotNull(jspInfoItem.DetachedRecord);
        Assert.Equal(jspInfoBytes, jspInfoItem.DetachedRecord.Data);
        Assert.Equal(jspInfoBytes.Length, jspInfoItem.DetachedRecord.FileSize);

        var evilJspItem = Assert.Single(snapshot.JspWorkItems, item => item.AssetId == evilJspHost.AssetID);
        Assert.False(evilJspItem.IsJspInfo);
        Assert.Null(evilJspItem.DetachedRecord);
        Assert.Equal(clumpBytes, evilJspItem.RawData);

        var legacyJspItem = Assert.Single(snapshot.JspWorkItems, item => item.AssetId == legacyJspHost.AssetID);
        Assert.False(legacyJspItem.IsJspInfo);
        Assert.Null(legacyJspItem.DetachedRecord);
        Assert.Equal(clumpBytes, legacyJspItem.RawData);
        Assert.NotSame(legacyJspData, legacyJspItem.RawData);

        // Mutate live payloads in place after capture; captured work items must stay isolated.
        byte[] liveEvilJspInfoBytes = ((PayloadAsset)evilJspInfoHost.EvilHopAsset).GetPayloadBytes();
        Array.Fill(liveEvilJspInfoBytes, (byte)0xAA);
        ((PayloadAsset)evilJspInfoHost.EvilHopAsset).SetPayloadBytes(new byte[] { 0x01 });

        byte[] liveEvilJspBytes = ((PayloadAsset)evilJspHost.EvilHopAsset).GetPayloadBytes();
        Array.Fill(liveEvilJspBytes, (byte)0xBB);
        ((PayloadAsset)evilJspHost.EvilHopAsset).SetPayloadBytes(new byte[] { 0x02 });

        Array.Fill(legacyJspData, (byte)0xCC);
        legacyJsp.Data = Array.Empty<byte>();

        Assert.Equal(jspInfoBytes, jspInfoItem.DetachedRecord.Data);
        Assert.Equal(clumpBytes, evilJspItem.RawData);
        Assert.Equal(clumpBytes, legacyJspItem.RawData);
    }

    [Fact]
    public void Capture_SharedLargeModels_StaysBoundedByUniqueModelCountAllocations()
    {
        const int entityCount = 200;
        const int uniqueModelCount = 2;
        const int modelSizeBytes = 256 * 1024;
        var factor = new Vector3(1f, 2f, 1f);

        var archives = Enumerable.Range(0, 5)
            .Select(i => CreateArchive($"alloc_archive_{i}"))
            .ToArray();
        var entityArchive = archives[0];
        var modelArchive = archives[4];
        int entityLayer = entityArchive.AddLayer(LayerType.Default);
        int modelLayer = modelArchive.AddLayer(LayerType.Default);

        var modelIds = new uint[uniqueModelCount];
        for (int k = 0; k < uniqueModelCount; k++)
        {
            byte[] payload = new byte[modelSizeBytes];
            for (int b = 0; b < payload.Length; b++)
                payload[b] = (byte)((k * 17 + b) & 0xFF);

            var modelHost = CreateEvilHopModlHost($"ALLOC_SHARED_MODEL_{k}", payload);
            modelIds[k] = modelHost.AssetID;
            modelArchive.AddNewAssetHost(modelHost, modelLayer);
        }

        for (int i = 0; i < entityCount; i++)
        {
            var simpHost = CreateEvilHopSimpHost($"ALLOC_SIMP_{i:D3}", modelIds[i % uniqueModelCount]);
            entityArchive.AddNewAssetHost(simpHost, entityLayer);
        }

        var host = new HeadlessArchiveHost(workspace: new OpenArchivesWorkspaceHost(archives));

        // Warm up JIT and static caches before measuring allocations.
        var warmupSnapshot = ArchiveScaleSnapshotCapturer.Capture(entityArchive, factor, host: host);
        Assert.Equal(uniqueModelCount, warmupSnapshot.BakeWorkItems.Count);
        Assert.Equal(entityCount, warmupSnapshot.BakedModelIdByHostId.Count);

        long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
        var snapshot = ArchiveScaleSnapshotCapturer.Capture(entityArchive, factor, host: host);
        long allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;

        Assert.Equal(uniqueModelCount, snapshot.BakeWorkItems.Count);
        Assert.Equal(entityCount, snapshot.BakedModelIdByHostId.Count);
        Assert.Empty(snapshot.Messages);

        // With deduplicated capture, allocations are O(K * ModelSize + N) (~560 KiB for K=2, 256 KiB).
        // Per-entity serialization would allocate >= N * ModelSize (~50+ MiB).
        const long maxExpectedBytes = 4L * 1024 * 1024;
        Assert.True(
            allocatedBytes < maxExpectedBytes,
            $"Expected capture allocations to stay bounded by O(K * ModelSize) (< {maxExpectedBytes:N0} bytes), but allocated {allocatedBytes:N0} bytes.");
    }

    private static byte[] BuildSyntheticClump()
    {
        var material = new Material_0007(
            materialStruct: new MaterialStruct_0001
            {
                unusedFlags = 0,
                color = new RenderWareFile.Color(10, 20, 30, 255),
                unusedInt2 = 0,
                isTextured = 0,
                ambient = 1f,
                specular = 0f,
                diffuse = 1f
            },
            texture: null,
            materialExtension: new Extension_0003());

        var geometry = new Geometry_000F(
            materialList: new MaterialList_0008([material]),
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
                        sphereCenter = new Vertex3(1f, 2f, 3f),
                        radius = 1f,
                        hasVertices = 1,
                        hasNormals = 0,
                        vertices =
                        [
                            new Vertex3(1f, 2f, 3f),
                            new Vertex3(4f, 5f, 6f),
                            new Vertex3(7f, 8f, 9f)
                        ]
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
                    atomicStruct = new AtomicStruct_0001(0, 0, AtomicFlags.Render),
                    atomicExtension = new Extension_0003()
                }
            ],
            clumpExtension: new Extension_0003());

        return RenderWareModelSectionUtility.ExportSections([clump], new RWVersion(3, 5, 0, 0), treatStuffAsByteArray: false);
    }
}
