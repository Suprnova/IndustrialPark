using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PipeInfoTableAsset = EvilHop.Assets.PipeInfoTableAsset;

namespace IndustrialPark.Archives;

public sealed class ArchiveHipImportService
{
    private readonly ArchiveSession session;
    private readonly AssetRepository assetRepository;
    private readonly LayerRepository layerRepository;
    private readonly IArchiveHost host;

    public ArchiveHipImportService(
        ArchiveSession session,
        AssetRepository assetRepository,
        LayerRepository layerRepository,
        IArchiveHost host = null)
    {
        this.session = session ?? throw new ArgumentNullException(nameof(session));
        this.assetRepository = assetRepository ?? throw new ArgumentNullException(nameof(assetRepository));
        this.layerRepository = layerRepository ?? throw new ArgumentNullException(nameof(layerRepository));
        this.host = host ?? HeadlessArchiveHost.Instance;
    }

    public void ImportHip(
        string[] fileNames,
        bool forceOverwrite,
        GameVersion? knownGame = null,
        Func<IReadOnlyList<GameVersion>, GameVersion?> resolveAmbiguousGame = null)
    {
        foreach (string fileName in fileNames)
            ImportHip(fileName, forceOverwrite, knownGame, resolveAmbiguousGame);
    }

    public IEnumerable<uint> ImportHip(
        string fileName,
        bool forceOverwrite,
        GameVersion? knownGame = null,
        Func<IReadOnlyList<GameVersion>, GameVersion?> resolveAmbiguousGame = null)
    {
        var extension = Path.GetExtension(fileName);
        if (string.Equals(extension, ".hip", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(extension, ".hop", StringComparison.OrdinalIgnoreCase))
            return ImportHip(ArchiveContainerAdapter.Default.Load(fileName, knownGame, resolveAmbiguousGame), forceOverwrite);

        if (string.Equals(extension, ".ini", StringComparison.OrdinalIgnoreCase))
            return ImportHip(ArchiveContainerAdapter.Default.LoadFromIni(fileName), forceOverwrite);

        host.Prompts.ShowMessage("Invalid file: " + fileName);
        return null;
    }

    public IEnumerable<uint> ImportHip(ArchiveContainer hip, bool forceOverwrite)
    {
        if (hip.Game == null)
            throw new InvalidDataException("Unable to determine archive game version for import. Specify knownGame or resolveAmbiguousGame.");
        if (hip.Platform == null)
            hip.Platform = session.Platform;
        FormatProfileDetector.Apply(hip);

        var hipGame = hip.Game.Value;
        var hipPlatform = hip.Platform ?? session.Platform;

        var assetIDs = new List<uint>();
        var tableManager = new TableAssetManager(session, assetRepository, layerRepository);
        var importProfile = hip.FormatProfile ?? session.FormatProfile;
        var resolvedImportProfile = ArchiveSession.ResolveFormatProfile(importProfile, hipGame, hipPlatform);
        HashSet<uint> excludedAssetIds = null;
        Dictionary<uint, int> firstLayerIndexByAssetId = null;
        Dictionary<uint, AssetRecord> assetsById = null;

        try
        {
            foreach (AssetRecord record in hip.Assets)
            {
                var effectiveRecord = record.Game == hipGame && record.Platform == hipPlatform
                    ? record
                    : record with { Game = hipGame, Platform = hipPlatform };
                hip.TryTakePreDecodedEvilHopAsset(effectiveRecord.AssetID, resolvedImportProfile, out var preDecoded);
                AssetHost assetHost = Archive.CreateAssetHostForStorage(effectiveRecord, hipGame, hipPlatform, testBuild: true, out AssetError _, importProfile, preDecoded);

                if (tableManager.TryMergeHost(assetHost))
                {
                    (excludedAssetIds ??= new HashSet<uint>()).Add(assetHost.AssetID);
                    continue;
                }

                if (assetRepository.Contains(assetHost.AssetID))
                {
                    bool shouldOverwrite = forceOverwrite ||
                        host.Prompts.Confirm($"Asset [{assetHost.AssetID:X8}] {assetHost.AssetName} already present in archive. Do you wish to overwrite it?", "Asset already exists", ArchivePromptIcon.Warning);

                    if (!shouldOverwrite)
                    {
                        (excludedAssetIds ??= new HashSet<uint>()).Add(record.AssetID);
                        continue;
                    }

                    assetRepository.Remove(assetHost.AssetID);
                    layerRepository.RemoveAsset(assetHost.AssetID);
                }

                assetHost.SetArchiveTarget(session.Game, session.Platform, session.FormatProfile);
                assetRepository.AddHost(assetHost);
                assetIDs.Add(assetHost.AssetID);

                if (assetHost.LegacyAsset is AssetJSP_INFO jspInfo)
                {
                    if (firstLayerIndexByAssetId == null)
                    {
                        firstLayerIndexByAssetId = new Dictionary<uint, int>(hip.Assets.Count);
                        for (int i = 0; i < hip.Layers.Count; i++)
                        {
                            foreach (uint id in hip.Layers[i].AssetIds)
                                firstLayerIndexByAssetId.TryAdd(id, i);
                        }
                    }

                    if (assetsById == null)
                    {
                        assetsById = new Dictionary<uint, AssetRecord>(hip.Assets.Count);
                        foreach (AssetRecord hipRecord in hip.Assets)
                            assetsById[hipRecord.AssetID] = hipRecord;
                    }

                    int jspInfoLayerIndex = firstLayerIndexByAssetId.TryGetValue(assetHost.AssetID, out int layerIndex)
                        ? layerIndex
                        : -1;
                    jspInfo.JSP_AssetIDs = JSPService.GetDefaultJspAssetIds(hip, jspInfoLayerIndex, assetsById, excludedAssetIds);
                }
            }
        }
        finally
        {
            hip.ClearPreDecodedEvilHopAssets();
        }

        if (excludedAssetIds != null && excludedAssetIds.Count > 0)
        {
            Predicate<uint> isExcluded = excludedAssetIds.Contains;
            foreach (ArchiveLayerEntry layer in hip.Layers)
                layer.AssetIds.RemoveAll(isExcluded);
        }

        if (!layerRepository.AutoLayers)
        {
            for (int i = 0; i < hip.Layers.Count; i++)
                if (hip.Layers[i].AssetIds.Count != 0)
                {
                    var layer = LayerService.FromLayerEntry(hip.Layers[i], hip.Hipb?.GetLayerName(i));
                    layerRepository.Add(layer);
                }
            layerRepository.SortLayers(session.Game);
        }
        return assetIDs;
    }

    public void ReplaceReferences(uint oldAssetId, uint newAssetId)
    {
        if (oldAssetId == newAssetId)
            return;

        foreach (var assetHost in assetRepository.Hosts)
            if (assetHost.ReplaceReferences(oldAssetId, newAssetId))
                assetHost.NotifyAssetChanged(false);
    }

    public List<Asset> CreateJSPInfoAndBSPLayers(List<List<AssetRecord>> recordLists, bool overwrite, Func<uint, bool> containsAsset)
    {
        var jspInfos = new List<Asset>();

        foreach (var records in recordLists)
        {
            bool skip = false;
            foreach (var record in records)
            {
                if (containsAsset(record.AssetID))
                {
                    if (overwrite)
                    {
                        assetRepository.Remove(record.AssetID);
                        layerRepository.RemoveAsset(record.AssetID);
                    }
                    else skip = true;
                }
            }
            if (skip)
                continue;

            int layerIndex = layerRepository.GetJSPInfoInsertIndex();

            layerIndex = layerRepository.Add(LayerType.BSP, layerIndex);
            var jsp0 = (AssetJSP)AssetService.ConvertRecordToAsset(records[0], false, out _);
            assetRepository.Add(jsp0);
            layerRepository.AddAsset(layerIndex, jsp0.assetID);
            List<AssetJSP> bsps = [jsp0];

            layerIndex++;

            layerIndex = layerRepository.Add(LayerType.BSP, layerIndex);
            if (records.Count > 1)
            {
                var jsp1 = (AssetJSP)AssetService.ConvertRecordToAsset(records[1], false, out _);
                assetRepository.Add(jsp1);
                layerRepository.AddAsset(layerIndex, jsp1.assetID);
                bsps.Add(jsp1);
            }

            layerIndex++;

            layerIndex = layerRepository.Add(LayerType.BSP, layerIndex);
            if (records.Count > 2)
            {
                var jsp2 = (AssetJSP)AssetService.ConvertRecordToAsset(records[2], false, out _);
                assetRepository.Add(jsp2);
                layerRepository.AddAsset(layerIndex, jsp2.assetID);
                bsps.Add(jsp2);
            }

            layerIndex++;

            layerIndex = layerRepository.Add(LayerType.JSPInfo, layerIndex);

            AssetJSP_INFO info = new AssetJSP_INFO(records[0].AssetName[..^1], session.Game, session.Platform)
            {
                JSP_AssetIDs = [.. records.Select(a => (AssetID)a.AssetID)]
            };
            JSPService.GenerateJSPInfo(session.Game, session.Platform, info, bsps);

            if (containsAsset(info.assetID))
            {
                assetRepository.Remove(info.assetID);
                layerRepository.RemoveAsset(info.assetID);
            }

            assetRepository.Add(info);
            layerRepository.AddAsset(layerIndex, info.assetID);

            jspInfos.Add(info);
        }

        return jspInfos;
    }

    private List<AssetHost> MakeSimpHostsCore(IEnumerable<AssetHost> models, bool visible, bool solid, bool ledgeGrabSimps)
    {
        ArgumentNullException.ThrowIfNull(models);

        int layerIndex = layerRepository.GetOrCreateLayerOfType(LayerType.Default);
        var result = new List<AssetHost>();

        foreach (var model in models)
        {
            string simpName = "SIMP_" + model.AssetName.Replace(".dff", "").ToUpper();

            if (assetRepository.Contains(new AssetID(simpName)))
                continue;

            var createdHost = AssetFactory.GenerateTemplateHosts(
                session.Game,
                session.Platform,
                assetRepository.Contains,
                AssetTemplate.Simple_Object,
                simpName,
                Vector3.Zero,
                ignoreNumber: true,
                formatProfile: session.FormatProfile)[0];

            var evilSimp = (EvilHop.Assets.SimpleObjectAsset)createdHost.EvilHopAsset;
            evilSimp.Physical.ModelId = new EvilHop.Common.AssetId(model.AssetID);

            if (!visible)
                evilSimp.EntityFlags = EvilHop.Assets.EntityFlags.None;
            if (!solid)
                evilSimp.Physical.Collision = EvilHop.Assets.SimpleObjectAsset.CollisionKind.None;
            if (ledgeGrabSimps)
                evilSimp.Physical.CollisionFlags = (EvilHop.Assets.CollisionFlags)0x82;

            assetRepository.AddHost(createdHost);
            layerRepository.AddAsset(layerIndex, createdHost.AssetID);
            result.Add(createdHost);
        }

        return result;
    }

    public List<AssetHost> MakeSimpHosts(IEnumerable<AssetHost> models, bool visible, bool solid, bool ledgeGrabSimps) =>
        MakeSimpHostsCore(models, visible, solid, ledgeGrabSimps);

    public List<Asset> MakeSimps(List<Asset> models, bool visible, bool solid, bool ledgeGrabSimps)
    {
        ArgumentNullException.ThrowIfNull(models);

        var modelHosts = models.Select(m => assetRepository.TryGetHost(m.assetID, out var existing)
            ? existing
            : AssetHost.FromLegacy(m, session.Platform, m.alignment));
        return MakeSimpHostsCore(modelHosts, visible, solid, ledgeGrabSimps)
            .Select(host => host.LegacyAsset ?? AssetService.ConvertRecordToAsset(host.ToAssetRecord(session.Game, session.Platform), testBuild: false, out _, session.Game))
            .ToList();
    }

    public void MakePiptVcolors(List<Asset> models)
    {
        var piptHost = new TableAssetManager(session, assetRepository, layerRepository).GetPIPTHost(true);
        if (piptHost.TryGetEvilHopAsset(out PipeInfoTableAsset evilPipt))
        {
            var existingModels = new HashSet<uint>(evilPipt.Entries.Select(e => e.ModelId.Value));
            foreach (var asset in models.OfType<AssetMODL>())
            {
                if (!existingModels.Add(asset.assetID))
                    continue;

                var flags = session.Game >= GameVersion.Incredibles
                    ? new PipeInfoTableAsset.RenderBehavior(0u).WithLightingMode(PipeInfoTableAsset.LightingMode.PrelightOnly)
                    : new PipeInfoTableAsset.RenderBehavior((uint)PiptPreset.Default).WithLightingMode(PipeInfoTableAsset.LightingMode.PrelightOnly);

                evilPipt.Entries.Add(new PipeInfoTableAsset.Entry
                {
                    ModelId = new AssetId(asset.assetID),
                    SubObjectBits = 0xFFFFFFFFu,
                    Flags = flags
                });
            }
            piptHost.NotifyAssetChanged(false);
            return;
        }

        if (piptHost.TryGetLegacyAsset(out AssetPIPT pipt))
        {
            List<PipeInfo> entries = [.. pipt.Entries];

            models = [.. models.OfType<AssetMODL>().Where(asset => entries.All(e => e.Model != asset.assetID))];

            foreach (var asset in models)
            {
                var entry = PipeInfo.Create(session.Game);
                entry.Model = asset.assetID;
                entry.LightingMode = LightingMode.Prelight;
                entries.Add(entry);
            }
            pipt.Entries = [.. entries];
            piptHost.NotifyAssetChanged(false);
        }
    }
}
