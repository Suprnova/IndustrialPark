using IndustrialPark.Archives.Container;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace IndustrialPark.Archives;

public static class ArchiveReportGenerator
{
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

    public static string GenerateReportTxt(ArchiveReportSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrEmpty(snapshot.CurrentFilePath))
            throw new InvalidOperationException("No file is currently open.");

        bool isDebug;
        var timeOfGeneration = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss zzz");
        string currentFilepath = snapshot.CurrentFilePath;
        var stopwatch = new Stopwatch();
        Func<int, string> convertSize = ArchiveSizeFormatter.FormatSize;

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
                    output.WriteLine($"\nSND Size (bytes): {sndSize} ({convertSize(sndSize)})");
                    output.WriteLine($"SNDS Size (bytes): {sndsSize} ({convertSize(sndsSize)})");
                }

                output.WriteLine($"\nLayer Size (Total):         {layerSizeTotal} ({convertSize(layerSizeTotal)})");
                output.WriteLine($"Layer Size (Data_Layer):    {layerSizeDataLayer} ({convertSize(layerSizeDataLayer)})");
                output.WriteLine($"Layer Size (Data_Asset):    {layerSizeDataAsset} ({convertSize(layerSizeDataAsset)})");
                output.WriteLine($"Layer Size (Padding_Asset): {layerSizePaddingAsset} ({convertSize(layerSizePaddingAsset)})");
                output.WriteLine($"Layer Size (Padding_Layer): {layerSizePaddingLayer} ({convertSize(layerSizePaddingLayer)})\n\n");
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

            output.WriteLine("\n#### END OF REPORT ####");
            stopwatch.Stop();
            output.WriteLine($"Report generated in {Math.Round(stopwatch.Elapsed.TotalMilliseconds, 2)} ms.");
        }

        return filepath;
    }

    public static void GenerateReportTxt(Archive archive, bool unsavedChanges, IArchiveHost host = null)
    {
        host ??= archive?.Host ?? ArchiveHostDefaults.Current;

        if (archive == null)
        {
            host.Prompts.ShowMessage("No file is currently open.");
            return;
        }

        ArchiveReportSnapshot snapshot = CaptureReportSnapshot(archive, unsavedChanges, host);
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

    public static string FormatEventName(GameVersion gameVersion, ushort eventId) =>
        GameEvents.NameOf(gameVersion, unchecked((short)eventId)) ?? eventId.ToString();
}
