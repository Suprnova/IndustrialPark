using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using PipeInfoTableAsset = EvilHop.Assets.PipeInfoTableAsset;

namespace IndustrialPark.Archives;

public sealed record ArchiveConversionSnapshot(
    ArchiveHeaderEditResult Header,
    Platform SourcePlatform,
    GameVersion SourceGame,
    IReadOnlyList<AssetHost> Hosts);

public sealed record PreparedArchiveConversion(
    ArchiveHeaderEditResult Header,
    IReadOnlyList<string> Unconvertable);

public class ArchiveTransformer
{
    private readonly ArchiveSession session;
    private readonly AssetRepository assetRepository;
    private readonly LayerRepository layerRepository;
    private readonly IArchiveHost host;

    public ArchiveTransformer(
        ArchiveSession session,
        AssetRepository assetRepository,
        LayerRepository layerRepository,
        IArchiveHost host = null)
    {
        this.session = session;
        this.assetRepository = assetRepository;
        this.layerRepository = layerRepository;
        this.host = host ?? HeadlessArchiveHost.Instance;
    }

    public ArchiveHeaderEditResult? PromptEditArchiveHeader() =>
        host.Prompts.PromptEditArchiveHeader(
            session.Platform,
            session.Game,
            session.Package.CreatedDate,
            session.Package.CreatedDateString);

    public ArchiveConversionSnapshot CaptureEditPackSnapshot(ArchiveHeaderEditResult headerEdit) =>
        new(
            headerEdit,
            session.Platform,
            session.Game,
            assetRepository.Hosts.ToArray());

    public static PreparedArchiveConversion PrepareEditPack(ArchiveConversionSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        IReadOnlyList<string> unconvertable =
            snapshot.SourcePlatform != snapshot.Header.Platform || snapshot.SourceGame != snapshot.Header.Game
                ? AssetService.GetUnconvertableAssetHosts(snapshot.Hosts).ToArray()
                : Array.Empty<string>();

        return new PreparedArchiveConversion(snapshot.Header, unconvertable);
    }

    public IReadOnlyList<string> ApplyPreparedEditPack(PreparedArchiveConversion prepared)
    {
        ArgumentNullException.ThrowIfNull(prepared);

        ArchiveHeaderEditResult header = prepared.Header;
        session.SetArchiveHeader(header.Platform, header.Game, header.FileDate, header.DateString);

        foreach (var assetHost in assetRepository.Hosts)
        {
            assetHost.SetArchiveTarget(header.Game, header.Platform, session.FormatProfile);
            host.Workspace.CloseAssetEditor(assetHost);
        }

        return prepared.Unconvertable ?? Array.Empty<string>();
    }

    public bool EditPack(out IEnumerable<string> unconvertable)
    {
        unconvertable = null;

        var pack = PromptEditArchiveHeader();
        if (pack == null)
            return false;

        var snapshot = CaptureEditPackSnapshot(pack.Value);
        var prepared = PrepareEditPack(snapshot);
        bool targetChanged = snapshot.SourcePlatform != pack.Value.Platform || snapshot.SourceGame != pack.Value.Game;
        var result = ApplyPreparedEditPack(prepared);
        if (targetChanged)
            unconvertable = result;

        return true;
    }

    private bool TryBuildLayers(bool singleLayerOfEachType, out List<Layer> layers)
    {
        try
        {
            layers = LayerService.BuildLayers(assetRepository.Hosts, session.Game, singleLayerOfEachType);
            return true;
        }
        catch (Exception ex)
        {
            host.Prompts.ShowMessage($"Unable to create a layer setup for your archive: {ex.Message}");
            layers = null;
            return false;
        }
    }

    public bool BuildLayers(bool singleLayerOfEachType)
    {
        if (!TryBuildLayers(singleLayerOfEachType, out var layers))
            return false;

        layerRepository.SetLayers(layers);
        return true;
    }

    public bool SetAutoLayers(bool autoLayers)
    {
        if (layerRepository.AutoLayers == autoLayers)
            return true;

        if (autoLayers)
        {
            layerRepository.ClearLayers();
            layerRepository.AutoLayers = true;
            return true;
        }

        if (!TryBuildLayers(false, out var layers))
            return false;

        layerRepository.AutoLayers = false;
        layerRepository.SetLayers(layers);
        return true;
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

        var hipGame = hip.Game.Value;
        var hipPlatform = hip.Platform ?? session.Platform;

        var assetIDs = new List<uint>();
        var tableManager = new TableAssetManager(session, assetRepository, layerRepository);
        var importProfile = hip.FormatProfile ?? session.FormatProfile;
        HashSet<uint> excludedAssetIds = null;
        Dictionary<uint, int> firstLayerIndexByAssetId = null;
        Dictionary<uint, AssetRecord> assetsById = null;

        foreach (AssetRecord record in hip.Assets)
        {
            var effectiveRecord = record.Game == hipGame && record.Platform == hipPlatform
                ? record
                : record with { Game = hipGame, Platform = hipPlatform };
            AssetHost assetHost = Archive.CreateAssetHostForStorage(effectiveRecord, hipGame, hipPlatform, testBuild: true, out AssetError error, importProfile);

            if (assetRepository.ContainsType(assetHost.AssetType) && tableManager.TryMergeHost(assetHost))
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

    public List<Asset> CreateJSPInfoAndBSPLayers(List<List<AssetRecord>> recordLists, bool overwrite, Func<uint, bool> ContainsAsset)
    {
        var jspInfos = new List<Asset>();

        foreach (var records in recordLists)
        {
            bool skip = false;
            foreach (var record in records)
            {
                if (ContainsAsset(record.AssetID))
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

            if (ContainsAsset(info.assetID))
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

    private List<(AssetHost Host, AssetSIMP Template)> MakeSimpHostsCore(IEnumerable<AssetHost> models, bool visible, bool solid, bool ledgeGrabSimps)
    {
        ArgumentNullException.ThrowIfNull(models);

        int layerIndex = layerRepository.GetOrCreateLayerOfType(LayerType.Default);
        var result = new List<(AssetHost Host, AssetSIMP Template)>();

        foreach (var model in models)
        {
            string simpName = "SIMP_" + model.AssetName.Replace(".dff", "").ToUpper();

            if (assetRepository.Contains(new AssetID(simpName)))
                continue;

            var simp = (AssetSIMP)AssetFactory.GenerateTemplate(session.Game, session.Platform, assetRepository.Contains, AssetTemplate.Simple_Object, simpName, Vector3.Zero, true)[0];
            simp.Model = model.AssetID;

            if (!visible)
                simp.VisibilityFlags.FlagValueByte = 0;
            if (!solid)
                simp.CollType.FlagValueByte = 0;
            if (ledgeGrabSimps)
                simp.SolidityFlags.FlagValueByte = 0x82;

            var host = Archive.CreateAssetHostForStorage(simp, session.Game, session.Platform, session.FormatProfile);
            assetRepository.AddHost(host);
            layerRepository.AddAsset(layerIndex, host.AssetID);
            result.Add((host, simp));
        }

        return result;
    }

    public List<AssetHost> MakeSimpHosts(IEnumerable<AssetHost> models, bool visible, bool solid, bool ledgeGrabSimps) =>
        MakeSimpHostsCore(models, visible, solid, ledgeGrabSimps)
            .Select(entry => entry.Host)
            .ToList();

    public List<Asset> MakeSimps(List<Asset> models, bool visible, bool solid, bool ledgeGrabSimps)
    {
        ArgumentNullException.ThrowIfNull(models);

        var modelHosts = models.Select(m => assetRepository.TryGetHost(m.assetID, out var existing)
            ? existing
            : AssetHost.FromLegacy(m, session.Platform, m.alignment));
        return MakeSimpHostsCore(modelHosts, visible, solid, ledgeGrabSimps)
            .Select(entry => entry.Host.LegacyAsset ?? entry.Template)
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

    public static ArchiveReportSnapshot CaptureReportSnapshot(Archive archive, bool unsavedChanges, IArchiveHost host = null)
    {
        ArgumentNullException.ThrowIfNull(archive);
        host ??= archive.Host ?? ArchiveHostDefaults.Current;

        var allHosts = archive.Hosts.ToList();
        string environmentName = allHosts.FirstOrDefault(h => h.AssetType == AssetType.Environment)?.AssetName;

        var typeTotals = new Dictionary<AssetType, int>();
        foreach (AssetType assetType in Enum.GetValues(typeof(AssetType)))
            typeTotals[assetType] = 0;

        foreach (var assetHost in allHosts)
            typeTotals[assetHost.AssetType] = typeTotals.GetValueOrDefault(assetHost.AssetType) + 1;

        var layers = new List<ArchiveReportLayerSnapshot>(archive.LayerCount);
        for (int i = 0; i < archive.LayerCount; i++)
        {
            var assetTypesOnLayer = archive.AssetTypesOnLayer(i).ToList();
            var assetIdsOnLayer = archive.GetLayerAssetIDs(i).ToList();
            var layerAssets = new List<ArchiveReportAssetEntry>(assetIdsOnLayer.Count);
            foreach (uint id in assetIdsOnLayer)
            {
                AssetHost assetHost = archive.GetHost(id);
                if (assetHost != null)
                    layerAssets.Add(new ArchiveReportAssetEntry(assetHost.AssetID, assetHost.AssetName, assetHost.IsInvisible));
            }
            layers.Add(new ArchiveReportLayerSnapshot(archive.LayerToString(i), assetTypesOnLayer, layerAssets));
        }

        var assetLinks = new List<ArchiveReportAssetLinksSnapshot>();
        foreach (var assetHost in allHosts)
        {
            if (assetHost.LegacyAsset is BaseAsset baseAsset)
            {
                Link[] links = baseAsset.Links;
                if (links.Length > 0)
                {
                    var capturedLinks = new List<ArchiveReportLinkEntry>(links.Length);
                    foreach (var link in links)
                    {
                        string targetAssetName = archive.TryGetHost(link.TargetAsset, out var targetHost)
                            ? targetHost.AssetName
                            : link.TargetAsset.ToString();
                        capturedLinks.Add(new ArchiveReportLinkEntry(link.EventSendID, link.EventReceiveID, targetAssetName));
                    }
                    assetLinks.Add(new ArchiveReportAssetLinksSnapshot(assetHost.AssetName, capturedLinks));
                }
            }
            else if (assetHost.EvilHopAsset is EvilHop.Assets.BaseAsset evilBaseAsset)
            {
                var links = evilBaseAsset.Links;
                if (links.Count > 0)
                {
                    var capturedLinks = new List<ArchiveReportLinkEntry>(links.Count);
                    foreach (var link in links)
                    {
                        string targetAssetName = archive.TryGetHost(link.DestinationAssetId.Value, out var targetHost)
                            ? targetHost.AssetName
                            : link.DestinationAssetId.Value.ToString();
                        capturedLinks.Add(new ArchiveReportLinkEntry(
                            unchecked((ushort)link.DestinationEvent),
                            unchecked((ushort)link.SourceEvent),
                            targetAssetName));
                    }
                    assetLinks.Add(new ArchiveReportAssetLinksSnapshot(assetHost.AssetName, capturedLinks));
                }
            }
        }

        int numOfModels = 0;
        var unusedModels = new List<(uint AssetID, string AssetName)>();
        OpenArchiveReferenceIndex referenceIndex = null;
        foreach (var assetHost in allHosts)
        {
            if (assetHost.AssetType == AssetType.Model)
            {
                numOfModels++;
                referenceIndex ??= OpenArchiveReferenceIndex.Build(host.Workspace);
                if (!referenceIndex.HasReference(assetHost.AssetID))
                    unusedModels.Add((assetHost.AssetID, assetHost.AssetName));
            }
        }

        return new ArchiveReportSnapshot
        {
            CurrentFilePath = archive.CurrentFilePath,
            Platform = archive.Platform,
            Game = archive.Game,
            LayerCount = archive.LayerCount,
            AssetCount = allHosts.Count,
            UnsavedChanges = unsavedChanges,
            EnvironmentName = environmentName,
            TypeTotals = typeTotals,
            Layers = layers,
            AssetLinks = assetLinks,
            TotalModels = numOfModels,
            UnusedModels = unusedModels
        };
    }

    public static string GenerateReportTxt(ArchiveReportSnapshot snapshot, System.Threading.CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrEmpty(snapshot.CurrentFilePath))
            throw new InvalidOperationException("No file is currently open.");

        bool isDebug;
        var timeOfGeneration = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss zzz");
        string currentFilepath = snapshot.CurrentFilePath;
        var stopwatch = new Stopwatch();
        Func<int, string> ConvertSize = ArchiveSizeFormatter.FormatSize;

        // TODO: Change filetype to LIP or LOP
        string filepath = Path.Combine(
            Path.GetDirectoryName(currentFilepath),
            Path.GetFileName(currentFilepath) + "_IP_Report.txt");

#if DEBUG
        if (!File.Exists(currentFilepath))
            throw new FileNotFoundException($"HIP File \"{currentFilepath}\" not found", currentFilepath);

        ArchiveContainer hip = ArchiveContainerAdapter.Default.Load(currentFilepath);
#endif

        using (StreamWriter output = new StreamWriter(filepath))
        {
            stopwatch.Start();
            output.WriteLine("This report file was generated by Industrial Park.");
            output.WriteLine("Please visit https://github.com/igorseabra4/IndustrialPark for more information.");
            output.WriteLine("---------------------------");
            output.WriteLine("#### START OF REPORT ####\n");
            output.WriteLine($"Industrial Park Version: {new IPversion().version}");
#if DEBUG
            isDebug = true;
#else
            isDebug = false;
#endif
            output.WriteLine($"Is Debug Build: {isDebug}");
            output.WriteLine($"Time of Report Generation: {timeOfGeneration}");

            output.WriteLine("\nFILE INFORMATION");
            output.WriteLine("----------------");
            output.WriteLine($"File path: {currentFilepath}");
            output.WriteLine($"File size: {new FileInfo(currentFilepath).Length} Bytes");
            output.WriteLine($"Platform: {snapshot.Platform}");
            string game = snapshot.Game.IsIncrediblesOrTssm() ? "Incredibles/TSSM" : snapshot.Game.ToString();
            output.WriteLine($"Game: {game}");
            output.WriteLine($"Number of Layers: {snapshot.LayerCount}");
            output.WriteLine($"Number of Assets: {snapshot.AssetCount}");
            output.WriteLine($"Has unsaved changes: {snapshot.UnsavedChanges}");
            if (snapshot.EnvironmentName != null)
                output.WriteLine($"Environment Name: {snapshot.EnvironmentName}");

            output.WriteLine("\nTYPE TOTALS");
            output.WriteLine("-------------");

            foreach (KeyValuePair<AssetType, int> entry in snapshot.TypeTotals)
            {
                if (entry.Value != 0)
                {
                    output.WriteLine($"{entry.Key.ToString().PadRight(30, '.')}{entry.Value}");
                }
            }

#if DEBUG
            Dictionary<uint, AssetRecord> recordMap = new Dictionary<uint, AssetRecord>(hip.Assets.Count);
            foreach (var record in hip.Assets)
                recordMap.Add(record.AssetID, record);

            int padding = snapshot.Platform == Platform.GameCube ? 0x20 : 0x800;

            output.WriteLine("\n\nVerbose Layer Information\n------------------\n");
            int i = 0;
            foreach (var layer in hip.Layers)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int specificType = LayerService.LayerTypeGenericToSpecific(layer.Type, snapshot.Game);

                output.WriteLine($"Layer #{i} is Type {specificType} ({layer.Type})");
                output.WriteLine("-------------------");
                output.WriteLine("AssetName                       AssetID  Checksum Type Offset   Size     Plus Align");
                output.WriteLine("---------                       -------  -------- ---- ------   ----     ---- -----");

                int layerSizeTotal = 0, layerSizeDataAsset = 0, layerSizeDataLayer = 0, layerSizePaddingAsset = 0, layerSizePaddingLayer = 0;
                int sndSize = 0, sndsSize = 0;

                foreach (uint aid in layer.AssetIds)
                {
                    AssetRecord record = recordMap[aid];
                    output.Write(record.AssetName.PadRight(32, ' '));
                    output.Write(record.AssetID.ToString("X8") + ' ');
                    output.Write(record.Checksum.ToString("X8") + ' ');
                    output.Write(record.GetAssetTypeCode().PadRight(5, ' '));
                    output.Write(record.FileOffset.ToString("X8").PadRight(9, ' '));
                    output.Write(record.FileSize.ToString("X").PadRight(9, ' '));
                    output.Write(record.PlusValue.ToString().PadRight(5, ' '));
                    output.Write(record.Alignment.ToString().PadRight(6, ' ') + "\n");

                    if (record.AssetType == AssetType.Sound)
                        sndSize += record.FileSize + record.PlusValue;
                    else if (record.AssetType == AssetType.StreamingSound)
                        sndsSize += record.FileSize + record.PlusValue;

                    layerSizeTotal += record.FileSize + record.PlusValue;
                    layerSizeDataAsset += record.FileSize;
                    layerSizePaddingAsset += record.PlusValue;
                    layerSizeDataLayer += record.FileSize + record.PlusValue;
                }

                layerSizePaddingLayer = (padding - (layerSizeTotal % padding)) % padding;
                layerSizeTotal += layerSizePaddingLayer;

                if (layer.Type == LayerType.SRAM)
                {
                    output.WriteLine($"\nSND Size (bytes): {sndSize} ({ConvertSize(sndSize)})");
                    output.WriteLine($"SNDS Size (bytes): {sndsSize} ({ConvertSize(sndsSize)})");
                }

                output.WriteLine($"\nLayer Size (Total):         {layerSizeTotal} ({ConvertSize(layerSizeTotal)})");
                output.WriteLine($"Layer Size (Data_Layer):    {layerSizeDataLayer} ({ConvertSize(layerSizeDataLayer)})");
                output.WriteLine($"Layer Size (Data_Asset):    {layerSizeDataAsset} ({ConvertSize(layerSizeDataAsset)})");
                output.WriteLine($"Layer Size (Padding_Asset): {layerSizePaddingAsset} ({ConvertSize(layerSizePaddingAsset)})");
                output.WriteLine($"Layer Size (Padding_Layer): {layerSizePaddingLayer} ({ConvertSize(layerSizePaddingLayer)})\n\n");
                i++;
            }
#else
            output.WriteLine("\nLAYER INFORMATION");
            output.WriteLine("-------------");

            int numOfInvisibleAssets = 0;
            foreach (var layer in snapshot.Layers)
            {
                cancellationToken.ThrowIfCancellationRequested();
                output.WriteLine($"{layer.LayerDisplay}");
                output.Write($"{layer.AssetTypes.Count} asset type(s) [");
                foreach (var assetType in layer.AssetTypes)
                {
                    output.Write($"{assetType} ");
                }
                output.WriteLine("]");

                foreach (var assetEntry in layer.Assets)
                {
                    output.WriteLine($"    {Convert.ToString(assetEntry.AssetID, 16)}: {assetEntry.AssetName}");
                    if (assetEntry.IsInvisible)
                        numOfInvisibleAssets++;
                }
                output.WriteLine("");
            }
            output.WriteLine($"Number of invisible assets: {numOfInvisibleAssets}");
            output.WriteLine("");
#endif

            output.WriteLine("\nASSET LINKING INFO");
            output.WriteLine("-------------");

            foreach (var assetLinkGroup in snapshot.AssetLinks)
            {
                cancellationToken.ThrowIfCancellationRequested();
                output.WriteLine($"{assetLinkGroup.AssetName}: {assetLinkGroup.Links.Count} links");
                foreach (var link in assetLinkGroup.Links)
                {
                    string eventSendIDName = FormatEventName(snapshot.Game, link.SendEventId);
                    string eventReceiveIDName = FormatEventName(snapshot.Game, link.ReceiveEventId);
                    output.WriteLine($"  {eventSendIDName} => {eventReceiveIDName} => {link.TargetAssetName}");
                }
            }

            output.WriteLine("\nUNUSED MODELS");
            output.WriteLine("-------------");

            foreach (var (assetId, assetName) in snapshot.UnusedModels)
            {
                output.WriteLine($"  {Convert.ToString(assetId, 16)}: {assetName}");
            }

            output.WriteLine($"{snapshot.UnusedModels.Count} unused models out of {snapshot.TotalModels} total.");

            // Find who Targets Me throws an exception sometimes :(

            output.WriteLine("\n#### END OF REPORT ####");
            stopwatch.Stop();
            output.WriteLine($"Report generated in {Math.Round(stopwatch.Elapsed.TotalMilliseconds, 2)} ms.");
        }

        return filepath;
    }

    /// <summary>
    /// Generates a report for the HIP/HOP archive to a .txt in the same directory.
    /// </summary>
    /// 
    public static void GenerateReportTxt(Archive archive, bool UnsavedChanges, IArchiveHost host = null)
    {
        host ??= archive?.Host ?? ArchiveHostDefaults.Current;

        if (archive == null)
        {
            // TODO: Disable the menu button if no file is open
            host.Prompts.ShowMessage("No file is currently open.");
            return;
        }

        ArchiveReportSnapshot snapshot = CaptureReportSnapshot(archive, UnsavedChanges, host);
        string filepath;
        try
        {
            filepath = GenerateReportTxt(snapshot);
        }
        catch (FileNotFoundException ex)
        {
            host.Prompts.ShowMessage(ex.Message);
            return;
        }

        if (host.Prompts.Confirm($"Report \"{Path.GetFileName(filepath)}\" generated. Open file?",
            "Report generated",
            ArchivePromptIcon.Information))
        {
            Process.Start(new ProcessStartInfo { FileName = filepath, UseShellExecute = true });
        }
    }

    private static readonly ConcurrentDictionary<AssetType, string> AssetTypeSortNameCache = new();

    private static string GetAssetTypeSortName(AssetType assetType) =>
        AssetTypeSortNameCache.GetOrAdd(assetType, static type => type.ToString());

    public static ArchiveVerificationSnapshot CaptureVerificationSnapshot(
        Archive archive,
        IArchiveContext fallbackContext = null,
        Func<uint, bool> hasReferencesTo = null)
    {
        ArgumentNullException.ThrowIfNull(archive);

        IArchiveContext effectiveFallback = fallbackContext ?? AssetServices.ArchiveContext;
        OpenArchiveReferenceIndex referenceIndex = null;
        Func<uint, bool> effectiveHasReferences = hasReferencesTo ?? (id =>
        {
            referenceIndex ??= OpenArchiveReferenceIndex.Build(archive.Host?.Workspace);
            return referenceIndex.HasReference(id);
        });

        List<AssetHost> orderedHosts = archive.Hosts
            .OrderBy(f => GetAssetTypeSortName(f.AssetType))
            .ThenBy(f => f.AssetName)
            .ToList();

        var orderedEntries = new List<ArchiveVerificationEntry>(orderedHosts.Count);
        var orderedRecords = new List<AssetRecord>();
        var knownAssetIds = new HashSet<uint>(orderedHosts.Count);
        var knownAssetNames = new Dictionary<uint, string>(orderedHosts.Count);
        var referencedAssetIds = new HashSet<uint>();
        Dictionary<int, IReadOnlyList<string>> preCapturedErrors = null;

        foreach (AssetHost host in orderedHosts)
        {
            knownAssetIds.Add(host.AssetID);
            knownAssetNames[host.AssetID] = host.AssetName;

            List<string> animationErrors = null;
            if (host.EvilHopAsset is EvilHop.Assets.AnimationAsset animationAsset &&
                AnimationAssetWriteValidator.IsRevisedGame(archive.Game))
            {
                animationErrors = new List<string>();
                AnimationAssetWriteValidator.Validate(animationAsset, archive.Game, animationErrors);
            }

            if (animationErrors != null && animationErrors.Count > 0)
            {
                AssetRecord record = host.ToAssetRecord(archive.Game, archive.Platform, includePayload: false);
                preCapturedErrors ??= new Dictionary<int, IReadOnlyList<string>>();
                preCapturedErrors[orderedEntries.Count] = animationErrors;
                orderedRecords.Add(record);
                orderedEntries.Add(new ArchiveVerificationEntry
                {
                    Kind = VerificationEntryKind.Record,
                    AssetID = record.AssetID,
                    AssetType = record.AssetType,
                    AssetName = record.AssetName,
                    Record = record
                });
            }
            else if (!host.IsEvilHopBacked && host.LegacyAsset != null && TryCreateLightweightVerificationEntry(host, out ArchiveVerificationEntry lightweightEntry))
            {
                orderedEntries.Add(lightweightEntry);
            }
            else
            {
                AssetRecord record = host.ToAssetRecord(archive.Game, archive.Platform, includePayload: true);
                orderedRecords.Add(record);
                orderedEntries.Add(new ArchiveVerificationEntry
                {
                    Kind = VerificationEntryKind.Record,
                    AssetID = record.AssetID,
                    AssetType = record.AssetType,
                    AssetName = record.AssetName,
                    Record = record
                });
            }

            if (host.AssetType is AssetType.Texture or AssetType.Model or AssetType.BSP or AssetType.JSP)
            {
                if (effectiveHasReferences(host.AssetID))
                    referencedAssetIds.Add(host.AssetID);
            }
        }

        // Capture known asset IDs from other open archives on the UI thread so worker verification
        // never queries live Program.ArchiveEditors collections.
        var workspace = archive.Host?.Workspace;
        if (workspace != null)
        {
            foreach (var openArchive in workspace.OpenArchives)
            {
                if (openArchive == null)
                    continue;

                foreach (var openHost in openArchive.Hosts)
                {
                    if (openHost == null)
                        continue;
                    knownAssetIds.Add(openHost.AssetID);
                    knownAssetNames.TryAdd(openHost.AssetID, openHost.AssetName);
                }
            }
        }

        // Also probe any referenced IDs via fallbackContext (for headless tests supplying a custom IArchiveContext).
        if (fallbackContext != null)
        {
            foreach (AssetHost host in orderedHosts)
            {
                if (host.LegacyAsset is BaseAsset legacyBase)
                {
                    foreach (var link in legacyBase.Links)
                        TryCaptureFallbackAsset(link.TargetAsset, fallbackContext, knownAssetIds, knownAssetNames);
                }
                else if (host.EvilHopAsset is EvilHop.Assets.BaseAsset evilBase)
                {
                    foreach (var link in evilBase.Links)
                        TryCaptureFallbackAsset(link.DestinationAssetId.Value, fallbackContext, knownAssetIds, knownAssetNames);
                }
            }
        }

        return new ArchiveVerificationSnapshot
        {
            Game = archive.Game,
            Platform = archive.Platform,
            FormatProfile = archive.FormatProfile,
            OrderedEntries = orderedEntries,
            OrderedRecords = orderedRecords,
            KnownAssetIds = knownAssetIds,
            KnownAssetNames = knownAssetNames,
            ReferencedAssetIds = referencedAssetIds,
            PreCapturedErrorsByRecordIndex = preCapturedErrors
        };
    }

    private static bool TryCreateLightweightVerificationEntry(AssetHost host, out ArchiveVerificationEntry entry)
    {
        Asset legacyAsset = host.LegacyAsset;
        Type legacyType = legacyAsset.GetType();

        if (legacyType == typeof(AssetRWTX))
        {
            entry = new ArchiveVerificationEntry
            {
                Kind = VerificationEntryKind.Texture,
                AssetID = host.AssetID,
                AssetType = host.AssetType,
                AssetName = host.AssetName
            };
            return true;
        }

        if (legacyAsset is AssetRenderWareModel renderWareModel)
        {
            (bool hasValidSections, string[] textures) = renderWareModel.CaptureVerificationMetadata();
            entry = new ArchiveVerificationEntry
            {
                Kind = VerificationEntryKind.RenderWareModel,
                AssetID = host.AssetID,
                AssetType = host.AssetType,
                AssetName = host.AssetName,
                HasValidSections = hasValidSections,
                ModelTextures = textures
            };
            return true;
        }

        if (legacyType == typeof(AssetSound) || legacyType == typeof(AssetWithData))
        {
            entry = new ArchiveVerificationEntry
            {
                Kind = VerificationEntryKind.NoOpPayload,
                AssetID = host.AssetID,
                AssetType = host.AssetType,
                AssetName = host.AssetName
            };
            return true;
        }

        entry = null;
        return false;
    }

    private sealed class OpenArchiveReferenceIndex
    {
        private readonly HashSet<uint> referencedIds;
        private readonly List<AssetHost> fallbackHosts;

        private OpenArchiveReferenceIndex(HashSet<uint> referencedIds, List<AssetHost> fallbackHosts)
        {
            this.referencedIds = referencedIds;
            this.fallbackHosts = fallbackHosts;
        }

        public static OpenArchiveReferenceIndex Build(IArchiveWorkspaceHost workspace)
        {
            var effectiveWorkspace = workspace ?? ArchiveHostDefaults.Current.Workspace;
            var referencedIds = new HashSet<uint>();
            List<AssetHost> fallbackHosts = null;

            if (effectiveWorkspace?.OpenArchives != null)
            {
                foreach (var openArchive in effectiveWorkspace.OpenArchives)
                {
                    if (openArchive == null)
                        continue;

                    foreach (var openHost in openArchive.Hosts)
                    {
                        if (openHost == null)
                            continue;

                        if (openHost.LegacyAsset is AssetANIM_V1)
                            continue;

                        if (openHost.LegacyAsset is AssetCRDT or AssetCSN or AssetJSP_INFO or AssetDSCO)
                        {
                            fallbackHosts ??= new List<AssetHost>();
                            fallbackHosts.Add(openHost);
                            continue;
                        }

                        foreach (uint referencedId in openHost.GetHierarchy())
                            referencedIds.Add(referencedId);
                    }
                }
            }

            return new OpenArchiveReferenceIndex(referencedIds, fallbackHosts);
        }

        public bool HasReference(uint assetId)
        {
            if (referencedIds.Contains(assetId))
                return true;

            if (fallbackHosts != null)
            {
                for (int i = 0; i < fallbackHosts.Count; i++)
                {
                    if (fallbackHosts[i].HasReference(assetId))
                        return true;
                }
            }

            return false;
        }
    }

    private static void TryCaptureFallbackAsset(
        uint assetId,
        IArchiveContext fallbackContext,
        HashSet<uint> knownAssetIds,
        Dictionary<uint, string> knownAssetNames)
    {
        if (assetId == 0 || knownAssetIds.Contains(assetId))
            return;

        if (fallbackContext.AssetExists(assetId))
        {
            knownAssetIds.Add(assetId);
            string name = fallbackContext.GetAssetName(assetId);
            if (!string.IsNullOrEmpty(name))
                knownAssetNames.TryAdd(assetId, name);
        }
    }

    public static string VerifyArchive(
        ArchiveVerificationSnapshot snapshot,
        IProgress<IndustrialPark.Async.OperationProgress> progress = null,
        System.Threading.CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        IReadOnlyList<ArchiveVerificationEntry> entries = snapshot.OrderedEntries;
        IReadOnlyList<AssetRecord> legacyRecords = entries == null ? snapshot.OrderedRecords : null;
        int total = entries?.Count ?? legacyRecords?.Count ?? 0;

        var result = new List<string>();
        progress?.Report(IndustrialPark.Async.OperationProgress.Create(0, Math.Max(1, total), "Preparing verification..."));

        var archiveContext = new SnapshotArchiveContext(snapshot.KnownAssetIds, snapshot.KnownAssetNames);
        IAssetVerificationService verificationService = new DefaultAssetVerificationService(
            archiveContext,
            id => snapshot.ReferencedAssetIds.Contains(id),
            snapshot.Game);

        for (int i = 0; i < total; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            ArchiveVerificationEntry entry = entries != null ? entries[i] : null;
            AssetRecord record = entry != null ? entry.Record : legacyRecords[i];
            AssetType assetType = entry != null ? entry.AssetType : record.AssetType;
            string assetName = entry != null ? entry.AssetName : record.AssetName;

            if (snapshot.PreCapturedErrorsByRecordIndex != null &&
                snapshot.PreCapturedErrorsByRecordIndex.TryGetValue(i, out IReadOnlyList<string> preCapturedErrors))
            {
                foreach (string s in preCapturedErrors)
                    result.Add($"[{AssetTypeContainer.AssetTypeToString(assetType)}] {assetName}: " + s);

                progress?.Report(IndustrialPark.Async.OperationProgress.Create(i + 1, total, assetName));
                continue;
            }

            try
            {
                VerificationEntryKind kind = entry?.Kind ?? VerificationEntryKind.Record;
                switch (kind)
                {
                    case VerificationEntryKind.Texture:
                        if (!verificationService.HasReferencesTo(entry.AssetID))
                            result.Add($"[{AssetTypeContainer.AssetTypeToString(assetType)}] {assetName}: Texture appears unused; no references found.");
                        break;

                    case VerificationEntryKind.RenderWareModel:
                    {
                        string prefix = null;
                        if (!entry.HasValidSections)
                        {
                            prefix ??= $"[{AssetTypeContainer.AssetTypeToString(assetType)}] {assetName}: ";
                            result.Add(prefix + "Library failed to read model asset.");
                        }

                        if (entry.ModelTextures != null)
                        {
                            for (int t = 0; t < entry.ModelTextures.Count; t++)
                            {
                                string textureName = entry.ModelTextures[t];
                                if (!(verificationService.AssetExists(new AssetID(textureName)) ||
                                      verificationService.AssetExists(new AssetID(textureName + ".RW3"))))
                                {
                                    prefix ??= $"[{AssetTypeContainer.AssetTypeToString(assetType)}] {assetName}: ";
                                    result.Add(prefix + $"Texture {textureName} referenced by model was not found.");
                                }
                            }
                        }

                        if (!verificationService.HasReferencesTo(entry.AssetID))
                        {
                            prefix ??= $"[{AssetTypeContainer.AssetTypeToString(assetType)}] {assetName}: ";
                            result.Add(prefix + "Model appears unused; no references found.");
                        }
                        break;
                    }

                    case VerificationEntryKind.NoOpPayload:
                        break;

                    default:
                    {
                        AssetHost detachedHost = Archive.CreateAssetHostForStorage(
                            record,
                            snapshot.Game,
                            snapshot.Platform,
                            testBuild: false,
                            out _,
                            snapshot.FormatProfile);

                        var resultAsset = new List<string>();
                        if (detachedHost.IsEvilHopBacked && detachedHost.EvilHopAsset != null)
                            verificationService.VerifyAsset(detachedHost.EvilHopAsset, resultAsset);
                        else if (detachedHost.LegacyAsset != null)
                            detachedHost.LegacyAsset.Verify(verificationService, resultAsset);
                        else if (detachedHost.EvilHopAsset != null)
                            verificationService.VerifyAsset(detachedHost.EvilHopAsset, resultAsset);

                        foreach (string s in resultAsset)
                            result.Add($"[{AssetTypeContainer.AssetTypeToString(assetType)}] {assetName}: " + s);
                        break;
                    }
                }
            }
            catch (Exception e)
            {
                result.Add($"Failed verification on [{assetType}] {assetName}: " + e.Message);
            }

            progress?.Report(IndustrialPark.Async.OperationProgress.Create(i + 1, total, assetName));
        }

        return string.Join("\n", result);
    }

    private sealed class SnapshotArchiveContext(
        IReadOnlySet<uint> knownAssetIds,
        IReadOnlyDictionary<uint, string> knownAssetNames) : IArchiveContext
    {
        public bool AssetExists(uint assetID) => knownAssetIds.Contains(assetID);

        public string GetAssetName(uint assetID) =>
            knownAssetNames.TryGetValue(assetID, out string name) ? name : $"0x{assetID:X8}";

        public bool TryGetHost(uint assetID, out AssetHost host)
        {
            host = null;
            return false;
        }

        public bool TryGetAsset(uint assetID, out Asset asset)
        {
            asset = null;
            return false;
        }

        public bool TryGetAsset<T>(uint assetID, out T asset) where T : Asset
        {
            asset = null;
            return false;
        }

        public bool ContainsAssetInOpenArchives(uint assetID) => AssetExists(assetID);
    }

    public string VerifyArchive(IProgressBar progressBar)
    {
        var progress = new ProgressAdapter(progressBar);
        return VerifyArchive(progress, progressBar?.CancellationToken ?? System.Threading.CancellationToken.None);
    }

    public string VerifyArchive(
        IProgress<IndustrialPark.Async.OperationProgress> progress,
        System.Threading.CancellationToken cancellationToken = default)
    {
        List<string> result = new List<string>();

        List<AssetHost> ordered = assetRepository.Hosts
            .OrderBy(f => f.AssetName)
            .OrderBy(f => f.AssetType.ToString())
            .ToList();

        int total = ordered.Count;
        progress?.Report(IndustrialPark.Async.OperationProgress.Create(0, Math.Max(1, total), "Preparing verification..."));

        IAssetVerificationService verificationService = null;

        for (int i = 0; i < ordered.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            AssetHost assetHost = ordered[i];
            try
            {
                var resultAsset = new List<string>();
                if (assetHost.IsEvilHopBacked)
                {
                    verificationService ??= CreateVerificationService();
                    verificationService.VerifyAsset(assetHost.EvilHopAsset, resultAsset);
                }
                else if (assetHost.LegacyAsset != null)
                {
                    assetHost.LegacyAsset.Verify(ref resultAsset);
                }
                else if (assetHost.EvilHopAsset != null)
                {
                    verificationService ??= CreateVerificationService();
                    verificationService.VerifyAsset(assetHost.EvilHopAsset, resultAsset);
                }

                foreach (string s in resultAsset)
                    result.Add($"[{AssetTypeContainer.AssetTypeToString(assetHost.AssetType)}] {assetHost.AssetName}: " + s);
            }
            catch (Exception e)
            {
                result.Add($"Failed verification on [{assetHost.AssetType}] {assetHost.AssetName}: " + e.Message);
            }

            progress?.Report(IndustrialPark.Async.OperationProgress.Create(i + 1, total, assetHost.AssetName));
        }

        return string.Join("\n", result);
    }

    private DefaultAssetVerificationService CreateVerificationService() =>
        new DefaultAssetVerificationService(
            new RepositoryArchiveContext(assetRepository, AssetServices.ArchiveContext),
            game: session.Game);

    private sealed class RepositoryArchiveContext(AssetRepository repository, IArchiveContext fallback) : IArchiveContext
    {
        public bool AssetExists(uint assetID) =>
            repository.Contains(assetID) || (fallback?.AssetExists(assetID) ?? false);

        public string GetAssetName(uint assetID) =>
            repository.TryGetHost(assetID, out var host)
                ? host.AssetName
                : fallback?.GetAssetName(assetID);

        public bool TryGetHost(uint assetID, out AssetHost host)
        {
            if (repository.TryGetHost(assetID, out host))
                return true;
            if (fallback != null && fallback.TryGetHost(assetID, out host))
                return true;
            host = null;
            return false;
        }

        public bool TryGetAsset(uint assetID, out Asset asset)
        {
            if (repository.TryGet(assetID, out asset))
                return true;
            if (fallback != null && fallback.TryGetAsset(assetID, out asset))
                return true;
            asset = null;
            return false;
        }

        public bool TryGetAsset<T>(uint assetID, out T asset) where T : Asset
        {
            if (repository.TryGet(assetID, out asset))
                return true;
            if (fallback != null && fallback.TryGetAsset(assetID, out asset))
                return true;
            asset = null;
            return false;
        }

        public bool ContainsAssetInOpenArchives(uint assetID) => AssetExists(assetID);
    }

    internal static string FormatEventName(GameVersion gameVersion, ushort eventId) =>
        GameEvents.NameOf(gameVersion, unchecked((short)eventId)) ?? eventId.ToString();

    private sealed class ProgressAdapter(IProgressBar progressBar) : IProgress<IndustrialPark.Async.OperationProgress>
    {
        public void Report(IndustrialPark.Async.OperationProgress value) =>
            progressBar?.ReportProgress(value);
    }
}
