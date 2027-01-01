using IndustrialPark.Assets;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.Archives;

public static class ArchiveVerificationSnapshotCapturer
{
    private static readonly ConcurrentDictionary<AssetType, string> AssetTypeSortNameCache = new();

    internal static string GetAssetTypeSortName(AssetType assetType) =>
        AssetTypeSortNameCache.GetOrAdd(assetType, static type => type.ToString());

    public static ArchiveVerificationSnapshot Capture(
        Archive archive,
        IArchiveContext fallbackContext = null,
        Func<uint, bool> hasReferencesTo = null) =>
        CaptureCore(archive, fallbackContext, hasReferencesTo, deferWorkerExecution: false);

    /// <summary>
    /// Captures a minimal UI-thread verification manifest without running EvilHop asset verification
    /// or building <see cref="OpenArchiveReferenceIndex"/> synchronously.
    /// </summary>
    /// <remarks>
    /// Concurrent-edit boundary: <c>AsyncProgressOperationHost</c> disables the active <c>ArchiveEditor</c>
    /// while verification runs, whereas companion editor windows remain open. Flat <see cref="AssetHost"/>
    /// arrays are captured on the UI thread so worker threads never enumerate <c>Program.ArchiveEditors</c>
    /// or <c>Archive.Hosts</c>, and worker verification only reads captured state without mutating assets.
    /// </remarks>
    public static ArchiveVerificationSnapshot CaptureDeferred(
        Archive archive,
        IArchiveContext fallbackContext = null) =>
        CaptureCore(archive, fallbackContext, hasReferencesTo: null, deferWorkerExecution: true);

    private static ArchiveVerificationSnapshot CaptureCore(
        Archive archive,
        IArchiveContext fallbackContext,
        Func<uint, bool> hasReferencesTo,
        bool deferWorkerExecution)
    {
        ArgumentNullException.ThrowIfNull(archive);

        OpenArchiveReferenceIndex referenceIndex = null;
        Func<uint, bool> effectiveHasReferences = deferWorkerExecution
            ? null
            : hasReferencesTo ?? (id =>
            {
                referenceIndex ??= OpenArchiveReferenceIndex.Build(archive.Host?.Workspace);
                return referenceIndex.HasReference(id);
            });

        AssetHost[] orderedHosts;
        if (deferWorkerExecution)
        {
            orderedHosts = CopyArchiveHosts(archive);
        }
        else
        {
            orderedHosts = archive.Hosts
                .OrderBy(f => GetAssetTypeSortName(f.AssetType))
                .ThenBy(f => f.AssetName)
                .ToArray();
        }

        var workspace = archive.Host?.Workspace;
        List<Archive> openArchives = null;
        int totalWorkspaceHostCount = 0;
        if (workspace != null)
        {
            openArchives = new List<Archive>(4);
            foreach (var openArchive in workspace.OpenArchives)
            {
                if (openArchive == null)
                    continue;
                openArchives.Add(openArchive);
                totalWorkspaceHostCount += openArchive.AssetCount;
            }
        }

        int knownCapacity = Math.Max(orderedHosts.Length, totalWorkspaceHostCount);
        var orderedEntries = new List<ArchiveVerificationEntry>(orderedHosts.Length);
        var orderedRecords = new List<AssetRecord>();
        var knownAssetIds = new HashSet<uint>(knownCapacity);
        var knownAssetNames = new Dictionary<uint, string>(knownCapacity);
        HashSet<uint> referencedAssetIds = deferWorkerExecution ? null : new HashSet<uint>();
        bool needsReferenceIndex = false;

        foreach (AssetHost host in orderedHosts)
        {
            knownAssetIds.Add(host.AssetID);
            knownAssetNames[host.AssetID] = host.AssetName;
            if (host.AssetType is AssetType.Texture or AssetType.Model or AssetType.BSP or AssetType.JSP)
                needsReferenceIndex = true;
        }

        // Capture known asset IDs (and flat workspace hosts when deferred) from open archives on the UI thread
        // so worker verification never queries live Program.ArchiveEditors or Archive.Hosts collections.
        AssetHost[] workspaceHosts = null;
        if (openArchives != null)
        {
            AssetHost[] workspaceHostsBuffer = deferWorkerExecution && needsReferenceIndex && totalWorkspaceHostCount > 0
                ? new AssetHost[totalWorkspaceHostCount]
                : null;
            int workspaceHostIndex = 0;

            for (int a = 0; a < openArchives.Count; a++)
            {
                foreach (var openHost in openArchives[a].Hosts)
                {
                    if (openHost == null)
                        continue;
                    knownAssetIds.Add(openHost.AssetID);
                    knownAssetNames.TryAdd(openHost.AssetID, openHost.AssetName);
                    if (workspaceHostsBuffer != null)
                    {
                        if (workspaceHostIndex == workspaceHostsBuffer.Length)
                            Array.Resize(ref workspaceHostsBuffer, workspaceHostsBuffer.Length * 2);
                        workspaceHostsBuffer[workspaceHostIndex++] = openHost;
                    }
                }
            }

            if (deferWorkerExecution)
            {
                if (workspaceHostsBuffer == null || workspaceHostIndex == 0)
                {
                    workspaceHosts = Array.Empty<AssetHost>();
                }
                else
                {
                    if (workspaceHostIndex != workspaceHostsBuffer.Length)
                        Array.Resize(ref workspaceHostsBuffer, workspaceHostIndex);
                    workspaceHosts = workspaceHostsBuffer;
                }
            }
        }
        else if (deferWorkerExecution)
        {
            workspaceHosts = needsReferenceIndex
                ? OpenArchiveReferenceIndex.CaptureWorkspaceHosts(null)
                : Array.Empty<AssetHost>();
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
                else if (host.LegacyAsset is AssetTEXT legacyText && !string.IsNullOrEmpty(legacyText.Text))
                {
                    IReadOnlyList<string> assetNames = TextMarkupReferenceParser.ExtractAssetNames(legacyText.Text);
                    for (int i = 0; i < assetNames.Count; i++)
                    {
                        string name = assetNames[i];
                        TryCaptureFallbackAsset(BKDRHash.Calculate(name), fallbackContext, knownAssetIds, knownAssetNames);
                        TryCaptureFallbackAsset(BKDRHash.Calculate(name + ".RW3"), fallbackContext, knownAssetIds, knownAssetNames);
                    }
                }
                else if (host.EvilHopAsset is EvilHop.Assets.BaseAsset evilBase)
                {
                    foreach (var link in evilBase.Links)
                        TryCaptureFallbackAsset(link.DestinationAssetId.Value, fallbackContext, knownAssetIds, knownAssetNames);
                }
                else if (host.EvilHopAsset is EvilHop.Assets.TextAsset evilText && !string.IsNullOrEmpty(evilText.Text))
                {
                    IReadOnlyList<string> assetNames = TextMarkupReferenceParser.ExtractAssetNames(evilText.Text);
                    for (int i = 0; i < assetNames.Count; i++)
                    {
                        string name = assetNames[i];
                        TryCaptureFallbackAsset(BKDRHash.Calculate(name), fallbackContext, knownAssetIds, knownAssetNames);
                        TryCaptureFallbackAsset(BKDRHash.Calculate(name + ".RW3"), fallbackContext, knownAssetIds, knownAssetNames);
                    }
                }
            }
        }

        DefaultAssetVerificationService evilHopVerificationService = null;
        List<string> scratchDiagnostics = null;

        foreach (AssetHost host in orderedHosts)
        {
            if (host.IsEvilHopBacked && host.EvilHopAsset != null)
            {
                if (deferWorkerExecution)
                {
                    orderedEntries.Add(new ArchiveVerificationEntry
                    {
                        Kind = VerificationEntryKind.EvilHop,
                        AssetID = host.AssetID,
                        AssetType = host.AssetType,
                        AssetName = host.AssetName,
                        EvilHopAsset = host.EvilHopAsset
                    });
                }
                else
                {
                    evilHopVerificationService ??= new DefaultAssetVerificationService(
                        new ArchiveVerificationService.SnapshotArchiveContext(knownAssetIds, knownAssetNames),
                        static _ => false,
                        archive.Game);
                    scratchDiagnostics ??= new List<string>();
                    scratchDiagnostics.Clear();

                    string[] capturedDiagnostics = null;
                    string failureMessage = null;
                    try
                    {
                        evilHopVerificationService.VerifyAsset(host.EvilHopAsset, scratchDiagnostics);
                        if (scratchDiagnostics.Count > 0)
                            capturedDiagnostics = scratchDiagnostics.ToArray();
                    }
                    catch (Exception e)
                    {
                        failureMessage = e.Message;
                    }

                    orderedEntries.Add(new ArchiveVerificationEntry
                    {
                        Kind = VerificationEntryKind.EvilHop,
                        AssetID = host.AssetID,
                        AssetType = host.AssetType,
                        AssetName = host.AssetName,
                        Diagnostics = capturedDiagnostics,
                        FailureMessage = failureMessage
                    });
                }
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

            if (!deferWorkerExecution &&
                host.AssetType is AssetType.Texture or AssetType.Model or AssetType.BSP or AssetType.JSP)
            {
                if (effectiveHasReferences(host.AssetID))
                    referencedAssetIds.Add(host.AssetID);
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
            WorkspaceHosts = workspaceHosts,
            EntriesRequireSorting = deferWorkerExecution,
            PreCapturedErrorsByRecordIndex = null
        };
    }

    private static AssetHost[] CopyArchiveHosts(Archive archive)
    {
        int count = archive.AssetCount;
        if (count == 0)
            return Array.Empty<AssetHost>();

        var result = new AssetHost[count];
        int index = 0;
        foreach (AssetHost host in archive.Hosts)
        {
            if (host == null)
                continue;

            if (index == result.Length)
                Array.Resize(ref result, result.Length * 2);
            result[index++] = host;
        }

        if (index == 0)
            return Array.Empty<AssetHost>();
        if (index != result.Length)
            Array.Resize(ref result, index);
        return result;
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
}
