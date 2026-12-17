using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace IndustrialPark.Archives;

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

    public bool EditPack(out IEnumerable<string> unconvertable)
    {
        unconvertable = null;

        var pack = host.Prompts.PromptEditArchiveHeader(session.Platform, session.Game, session.Package.CreatedDate, session.Package.CreatedDateString);

        if (pack != null)
        {
            if (session.Platform != pack.Value.Platform || session.Game != pack.Value.Game)
                unconvertable = AssetService.GetUnconvertableAssets(assetRepository.Assets);

            session.SetArchiveHeader(pack.Value.Platform, pack.Value.Game, pack.Value.FileDate, pack.Value.DateString);

            foreach (var asset in assetRepository.Assets)
                host.Workspace.CloseAssetEditor(asset);

            return true;
        }

        return false;
    }

    public bool BuildLayers(bool singleLayerOfEachType)
    {
        try
        {
            layerRepository.SetLayers(LayerService.BuildLayers(assetRepository.Hosts, session.Game, singleLayerOfEachType));
            return true;
        }
        catch (Exception ex)
        {
            host.Prompts.ShowMessage($"Unable to create a layer setup for your archive: {ex.Message}");
            return false;
        }
    }

    public void SetAutoLayers(bool autoLayers)
    {
        if (autoLayers)
        {
            layerRepository.AutoLayers = true;
            layerRepository.ClearLayers();
        }
        else
        {
            if (BuildLayers(false))
                layerRepository.AutoLayers = false;
        }
    }

    public void ImportHip(string[] fileNames, bool forceOverwrite)
    {
        foreach (string fileName in fileNames)
            ImportHip(fileName, forceOverwrite);
    }

    public IEnumerable<uint> ImportHip(string fileName, bool forceOverwrite)
    {
        var extension = Path.GetExtension(fileName);
        if (string.Equals(extension, ".hip", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(extension, ".hop", StringComparison.OrdinalIgnoreCase))
            return ImportHip(ArchiveContainerAdapter.Default.Load(fileName), forceOverwrite);

        if (string.Equals(extension, ".ini", StringComparison.OrdinalIgnoreCase))
            return ImportHip(ArchiveContainerAdapter.Default.LoadFromIni(fileName), forceOverwrite);

        host.Prompts.ShowMessage("Invalid file: " + fileName);
        return null;
    }

    public IEnumerable<uint> ImportHip(ArchiveContainer hip, bool forceOverwrite)
    {
        if (hip.Game == null)
            hip.Game = session.Game;
        if (hip.Platform == null)
            hip.Platform = session.Platform;

        var hipGame = hip.Game ?? session.Game;
        var hipPlatform = hip.Platform ?? session.Platform;

        void RemoveAssetFromImportedLayers(uint assetID)
        {
            foreach (ArchiveLayerEntry layer in hip.Layers)
                layer.AssetIds.Remove(assetID);
        }

        var assetIDs = new List<uint>();
        var tableManager = new TableAssetManager(session, assetRepository, layerRepository);

        foreach (AssetRecord record in hip.Assets)
        {
            var effectiveRecord = record.Game == hipGame && record.Platform == hipPlatform
                ? record
                : record with { Game = hipGame, Platform = hipPlatform };
            Asset asset = AssetService.ConvertRecordToAsset(effectiveRecord, true, out AssetError error);

            switch (asset)
            {
                case AssetCOLL coll when assetRepository.ContainsType(AssetType.CollisionTable):
                    RemoveAssetFromImportedLayers(asset.assetID);
                    tableManager.MergeTableAsset<AssetCOLL, EntryCOLL>(coll);
                    continue;
                case AssetJAW jaw when assetRepository.ContainsType(AssetType.JawDataTable):
                    RemoveAssetFromImportedLayers(asset.assetID);
                    tableManager.MergeTableAsset<AssetJAW, EntryJAW>(jaw);
                    continue;
                case AssetLODT lodt when assetRepository.ContainsType(AssetType.LODTable):
                    RemoveAssetFromImportedLayers(asset.assetID);
                    tableManager.MergeTableAsset<AssetLODT, EntryLODT>(lodt);
                    continue;
                case AssetPIPT pipt when assetRepository.ContainsType(AssetType.PipeInfoTable):
                    RemoveAssetFromImportedLayers(asset.assetID);
                    tableManager.MergeTableAsset<AssetPIPT, PipeInfo>(pipt);
                    continue;
                case AssetSHDW shdw when assetRepository.ContainsType(AssetType.SimpleShadowTable):
                    RemoveAssetFromImportedLayers(asset.assetID);
                    tableManager.MergeTableAsset<AssetSHDW, EntrySHDW>(shdw);
                    continue;
                case AssetSNDI_GCN_V1 sndi when assetRepository.ContainsType(AssetType.SoundInfo):
                    RemoveAssetFromImportedLayers(asset.assetID);
                    tableManager.MergeSoundInfo(sndi);
                    continue;
                case AssetSNDI_GCN_V2 sndi when assetRepository.ContainsType(AssetType.SoundInfo):
                    RemoveAssetFromImportedLayers(asset.assetID);
                    tableManager.MergeSoundInfo(sndi);
                    continue;
                case AssetSNDI_XBOX sndi when assetRepository.ContainsType(AssetType.SoundInfo):
                    RemoveAssetFromImportedLayers(asset.assetID);
                    tableManager.MergeSoundInfo(sndi);
                    continue;
                case AssetSNDI_PS2 sndi when assetRepository.ContainsType(AssetType.SoundInfo):
                    RemoveAssetFromImportedLayers(asset.assetID);
                    tableManager.MergeSoundInfo(sndi);
                    continue;
            }

            if (assetRepository.Contains(asset.assetID))
            {
                bool shouldOverwrite = forceOverwrite ||
                    host.Prompts.Confirm($"Asset [{asset.assetID:X8}] {asset.assetName} already present in archive. Do you wish to overwrite it?", "Asset already exists", ArchivePromptIcon.Warning);

                if (!shouldOverwrite)
                {
                    foreach (ArchiveLayerEntry layer in hip.Layers)
                        layer.AssetIds.Remove(record.AssetID);

                    continue;
                }

                assetRepository.Remove(asset.assetID);
                layerRepository.RemoveAsset(asset.assetID);
            }

            assetRepository.Add(asset);
            assetIDs.Add(asset.assetID);

            if (asset is AssetJSP_INFO jspInfo)
                jspInfo.JSP_AssetIDs = JSPService.GetDefaultJspAssetIds(hip, hip.Layers.FindIndex(layer => layer.AssetIds.Contains(asset.assetID)));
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

        foreach (var asset in assetRepository.Assets)
            if (asset.ReplaceReferences(oldAssetId, newAssetId))
                asset.InvokePropertyChanged(false);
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

    public List<Asset> MakeSimps(List<Asset> models, bool visible, bool solid, bool ledgeGrabSimps)
    {
        int layerIndex = layerRepository.GetOrCreateLayerOfType(LayerType.Default);
        var result = new List<Asset>();

        foreach (var model in models)
        {
            string simpName = "SIMP_" + model.assetName.Replace(".dff", "").ToUpper();

            if (assetRepository.Contains(new AssetID(simpName)))
                continue;

            var simp = (AssetSIMP)AssetFactory.GenerateTemplate(session.Game, session.Platform, assetRepository.Contains, AssetTemplate.Simple_Object, simpName, Vector3.Zero, true)[0];
            simp.Model = model.assetID;

            if (!visible)
                simp.VisibilityFlags.FlagValueByte = 0;
            if (!solid)
                simp.CollType.FlagValueByte = 0;
            if (ledgeGrabSimps)
                simp.SolidityFlags.FlagValueByte = 0x82;

            result.Add(simp);

            assetRepository.Add(simp);
            layerRepository.AddAsset(layerIndex, simp.assetID);
        }
        return result;
    }

    public void MakePiptVcolors(List<Asset> models)
    {
        bool containsPipt = assetRepository.ContainsType(AssetType.PipeInfoTable);
        var pipt = new TableAssetManager(session, assetRepository, layerRepository).GetPIPT(true);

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

        bool generationWasSuccessful = true;
        bool isDebug;
        var timeOfGeneration = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss zzz");
        string currentFilepath = archive.CurrentFilePath;
        var stopwatch = new Stopwatch();
        Func<int, string> ConvertSize = ArchiveSizeFormatter.FormatSize;

        // TODO: Change filetype to LIP or LOP
        string filepath = Path.Combine(
            Path.GetDirectoryName(currentFilepath),
            Path.GetFileName(currentFilepath) + "_IP_Report.txt");

#if DEBUG
        ArchiveContainer hip = ArchiveContainerAdapter.Default.Load(currentFilepath);
        if (!File.Exists(currentFilepath))
        {
            host.Prompts.ShowMessage($"HIP File \"{currentFilepath}\" not found");
            return;
        }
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
            output.WriteLine($"Platform: {archive.Platform}");
            string game = archive.Game.IsIncrediblesOrTssm() ? "Incredibles/TSSM" : archive.Game.ToString();
            output.WriteLine($"Game: {game}");
            output.WriteLine($"Number of Layers: {archive.LayerCount}");
            output.WriteLine($"Number of Assets: {archive.AssetCount}");
            output.WriteLine($"Has unsaved changes: {UnsavedChanges}");
            if (archive.Assets.OfType<AssetENV>().FirstOrDefault() is AssetENV env)
                output.WriteLine($"Environment Name: {env.assetName}");

            var allAssets = archive.Assets;
            Dictionary<AssetType, int> assetCount = new Dictionary<AssetType, int>();

            output.WriteLine("\nTYPE TOTALS");
            output.WriteLine("-------------");

            foreach (AssetType assetType in Enum.GetValues(typeof(AssetType)))
            {
                assetCount[assetType] = 0;
            }

            foreach (var asset in allAssets)
            {
                assetCount[asset.assetType] += 1;
            }

            foreach (KeyValuePair<AssetType, int> entry in assetCount)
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

            int padding = archive.Platform == Platform.GameCube ? 0x20 : 0x800;

            output.WriteLine("\n\nVerbose Layer Information\n------------------\n");
            int i = 0;
            foreach (var layer in hip.Layers)
            {
                int specificType = LayerService.LayerTypeGenericToSpecific(layer.Type, archive.Game);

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

            List<uint> assetIDsOnLayer;
            List<AssetKind> assetTypesOnLayer;
            int numOfInvisibleAssets = 0;


            for (int i = 0; i < archive.LayerCount; i++)
            {
                assetTypesOnLayer = archive.AssetTypesOnLayer(i).ToList();
                output.WriteLine($"{archive.LayerToString(i)}");
                output.Write($"{assetTypesOnLayer.Count} asset type(s) [");
                foreach (var assetType in assetTypesOnLayer)
                {
                    output.Write($"{assetType} ");
                }
                output.WriteLine("]");

                assetIDsOnLayer = archive.GetLayerAssetIDs(i).ToList();

                for (int j = 0; j < assetIDsOnLayer.Count; j++)
                {
                    Asset asset = archive.GetAsset(assetIDsOnLayer[j]);

                    output.WriteLine($"    {Convert.ToString(asset.assetID, 16)}: {asset.assetName}");
                    if (asset.isInvisible)
                        numOfInvisibleAssets++;
                }
                output.WriteLine("");
            }
            output.WriteLine($"Number of invisible assets: {numOfInvisibleAssets}");
            output.WriteLine("");
#endif

            output.WriteLine("\nASSET LINKING INFO");
            output.WriteLine("-------------");


            foreach (var asset in allAssets)
            {
                // If Base asset, get list of links.
                if (asset is BaseAsset baseAsset)
                {
                    Link[] links = baseAsset.Links;
                    if (links.Length > 0)
                    {
                        output.WriteLine($"{asset.assetName}: {links.Length} links");

                        foreach (var link in links)
                        {
                            string eventSendIDName = "";
                            string eventReceiveIDName = "";

                            switch (archive.Game)
                            {
                                case GameVersion.BFBB:
                                    eventSendIDName = link.EventSendBFBB.ToString();
                                    eventReceiveIDName = link.EventReceiveBFBB.ToString();
                                    break;
                                case GameVersion.N100F:
                                    eventSendIDName = link.EventSendScooby.ToString();
                                    eventReceiveIDName = link.EventReceiveScooby.ToString();
                                    break;
                                case GameVersion.Incredibles:
                                case GameVersion.TSSM:
                                    eventSendIDName = link.EventSendTSSM.ToString();
                                    eventReceiveIDName = link.EventReceiveTSSM.ToString();
                                    break;
                                case GameVersion.ROTU:
                                    eventSendIDName = link.EventSendROTU.ToString();
                                    eventReceiveIDName = link.EventReceiveROTU.ToString();
                                    break;
                                case GameVersion.Ratatouille:
                                    eventSendIDName = link.EventSendRatProto.ToString();
                                    eventReceiveIDName = link.EventReceiveRatProto.ToString();
                                    break;
                            }

                            // If event name not supplied, event ID used instead.
                            eventSendIDName = eventSendIDName == "" ? link.EventSendID.ToString() : eventSendIDName;
                            eventReceiveIDName = eventReceiveIDName == "" ? link.EventReceiveID.ToString() : eventReceiveIDName;

                            string targetAssetName = "";
                            try
                            {
                                // FIXME: Only searches current archive
                                targetAssetName = archive.GetAsset(link.TargetAsset).assetName;
                            }
                            catch
                            {
                                targetAssetName = link.TargetAsset.ToString();
                            }

                            output.WriteLine($"  {eventSendIDName} => {eventReceiveIDName} => {targetAssetName}");
                        }
                    }
                }
            }

            output.WriteLine("\nUNUSED MODELS");
            output.WriteLine("-------------");

            int numOfModels = 0;
            int numOfUnusedModels = 0;

            foreach (var asset in allAssets)
            {
                if (asset.assetType == AssetType.Model)
                {
                    numOfModels++;

                    if (!AssetService.HasWhoTargets(asset.assetID, host.Workspace))
                    {
                        output.WriteLine($"  {Convert.ToString(asset.assetID, 16)}: {asset.assetName}");
                        numOfUnusedModels++;
                    }
                }
            }

            output.WriteLine($"{numOfUnusedModels} unused models out of {numOfModels} total.");

            // Find who Targets Me throws an exception sometimes :(

            output.WriteLine("\n#### END OF REPORT ####");
            stopwatch.Stop();
            output.WriteLine($"Report generated in {Math.Round(stopwatch.Elapsed.TotalMilliseconds, 2)} ms.");
        }

        if (generationWasSuccessful)
        {
            if (host.Prompts.Confirm($"Report \"{Path.GetFileName(filepath)}\" generated. Open file?",
                "Report generated",
                ArchivePromptIcon.Information))
            {
                Process.Start(new ProcessStartInfo { FileName = filepath, UseShellExecute = true });
            }
        }
        else
        {
            host.Prompts.ShowMessage("File could not be generated successfully.", "Error", ArchivePromptIcon.Error);
        }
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
        new DefaultAssetVerificationService(new RepositoryArchiveContext(assetRepository, AssetServices.ArchiveContext));

    private sealed class RepositoryArchiveContext(AssetRepository repository, IArchiveContext fallback) : IArchiveContext
    {
        public bool AssetExists(uint assetID) =>
            repository.Contains(assetID) || (fallback?.AssetExists(assetID) ?? false);

        public string GetAssetName(uint assetID) =>
            repository.TryGetHost(assetID, out var host)
                ? host.AssetName
                : fallback?.GetAssetName(assetID);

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

    private sealed class ProgressAdapter(IProgressBar progressBar) : IProgress<IndustrialPark.Async.OperationProgress>
    {
        public void Report(IndustrialPark.Async.OperationProgress value) =>
            progressBar?.ReportProgress(value);
    }
}
