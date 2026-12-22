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
        Func<uint, bool> hasReferencesTo = null)
    {
        ArgumentNullException.ThrowIfNull(archive);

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
