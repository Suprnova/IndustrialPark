using IndustrialPark.Assets;
using IndustrialPark.Other.Async;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using IndustrialPark.ArchiveEditors.Other;

namespace IndustrialPark.Archives;

public sealed class ArchiveVerificationService
{
    private readonly ArchiveSession session;
    private readonly AssetRepository assetRepository;
    private readonly IArchiveHost host;

    public ArchiveVerificationService(
        ArchiveSession session,
        AssetRepository assetRepository,
        IArchiveHost host = null)
    {
        this.session = session ?? throw new ArgumentNullException(nameof(session));
        this.assetRepository = assetRepository ?? throw new ArgumentNullException(nameof(assetRepository));
        this.host = host;
    }

    public static ArchiveVerificationSnapshot CaptureVerificationSnapshot(
        Archive archive,
        IArchiveContext fallbackContext = null,
        Func<uint, bool> hasReferencesTo = null) =>
        ArchiveVerificationSnapshotCapturer.Capture(archive, fallbackContext, hasReferencesTo);

    public static ArchiveVerificationSnapshot CaptureDeferredVerificationSnapshot(
        Archive archive,
        IArchiveContext fallbackContext = null) =>
        ArchiveVerificationSnapshotCapturer.CaptureDeferred(archive, fallbackContext);

    public static string VerifyArchive(
        ArchiveVerificationSnapshot snapshot,
        IProgress<OperationProgress> progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        IReadOnlyList<ArchiveVerificationEntry> entries = snapshot.OrderedEntries;
        if (snapshot.EntriesRequireSorting && entries is { Count: > 1 })
        {
            cancellationToken.ThrowIfCancellationRequested();
            entries = entries
                .OrderBy(e => ArchiveVerificationSnapshotCapturer.GetAssetTypeSortName(e.AssetType))
                .ThenBy(e => e.AssetName)
                .ToArray();
        }

        IReadOnlyList<AssetRecord> legacyRecords = entries == null ? snapshot.OrderedRecords : null;
        int total = entries?.Count ?? legacyRecords?.Count ?? 0;

        var result = new List<string>();

        Func<uint, bool> hasReferencesTo;
        if (snapshot.ReferencedAssetIds != null)
        {
            hasReferencesTo = id => snapshot.ReferencedAssetIds.Contains(id);
        }
        else if (NeedsReferenceIndex(entries, legacyRecords))
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(OperationProgress.Create(0, Math.Max(1, total), "Indexing archive references..."));
            OpenArchiveReferenceIndex referenceIndex = OpenArchiveReferenceIndex.Build(snapshot.WorkspaceHosts, cancellationToken);
            hasReferencesTo = referenceIndex.HasReference;
        }
        else
        {
            hasReferencesTo = static _ => false;
        }

        progress?.Report(OperationProgress.Create(0, Math.Max(1, total), "Preparing verification..."));

        IAssetVerificationService verificationService = null;
        IAssetVerificationService GetVerificationService() =>
            verificationService ??= new DefaultAssetVerificationService(
                new SnapshotArchiveContext(snapshot.KnownAssetIds, snapshot.KnownAssetNames),
                hasReferencesTo,
                snapshot.Game);

        List<string> scratchEvilHopDiagnostics = null;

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

                progress?.Report(OperationProgress.Create(i + 1, total, assetName));
                continue;
            }

            try
            {
                VerificationEntryKind kind = entry?.Kind ?? VerificationEntryKind.Record;
                switch (kind)
                {
                    case VerificationEntryKind.EvilHop:
                        if (entry.FailureMessage != null)
                        {
                            result.Add($"Failed verification on [{assetType}] {assetName}: " + entry.FailureMessage);
                        }
                        else if (entry.Diagnostics is { Count: > 0 } diagnostics)
                        {
                            string prefix = $"[{AssetTypeContainer.AssetTypeToString(assetType)}] {assetName}: ";
                            for (int d = 0; d < diagnostics.Count; d++)
                                result.Add(prefix + diagnostics[d]);
                        }
                        else if (entry.EvilHopAsset != null)
                        {
                            scratchEvilHopDiagnostics ??= new List<string>();
                            scratchEvilHopDiagnostics.Clear();
                            GetVerificationService().VerifyAsset(entry.EvilHopAsset, scratchEvilHopDiagnostics);
                            if (scratchEvilHopDiagnostics.Count > 0)
                            {
                                string prefix = $"[{AssetTypeContainer.AssetTypeToString(assetType)}] {assetName}: ";
                                for (int d = 0; d < scratchEvilHopDiagnostics.Count; d++)
                                    result.Add(prefix + scratchEvilHopDiagnostics[d]);
                            }
                        }
                        break;

                    case VerificationEntryKind.Texture:
                        if (!GetVerificationService().HasReferencesTo(entry.AssetID))
                            result.Add($"[{AssetTypeContainer.AssetTypeToString(assetType)}] {assetName}: Texture appears unused; no references found.");
                        break;

                    case VerificationEntryKind.RenderWareModel:
                        VerifyRenderWareModelEntry(entry, assetType, assetName, GetVerificationService(), result);
                        break;

                    case VerificationEntryKind.NoOpPayload:
                        break;

                    default:
                        VerifyDetachedRecordEntry(record, snapshot, assetType, assetName, GetVerificationService(), result);
                        break;
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception e)
            {
                result.Add($"Failed verification on [{assetType}] {assetName}: " + e.Message);
            }

            progress?.Report(OperationProgress.Create(i + 1, total, assetName));
        }

        return string.Join("\n", result);
    }

    private static bool NeedsReferenceIndex(
        IReadOnlyList<ArchiveVerificationEntry> entries,
        IReadOnlyList<AssetRecord> legacyRecords)
    {
        if (entries != null)
        {
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i].AssetType is AssetType.Texture or AssetType.Model or AssetType.BSP or AssetType.JSP)
                    return true;
            }

            return false;
        }

        if (legacyRecords != null)
        {
            for (int i = 0; i < legacyRecords.Count; i++)
            {
                if (legacyRecords[i].AssetType is AssetType.Texture or AssetType.Model or AssetType.BSP or AssetType.JSP)
                    return true;
            }
        }

        return false;
    }

    public string VerifyArchive(IProgressBar progressBar)
    {
        var progress = new ProgressAdapter(progressBar);
        return VerifyArchive(progress, progressBar?.CancellationToken ?? CancellationToken.None);
    }

    public string VerifyArchive(
        IProgress<OperationProgress> progress,
        CancellationToken cancellationToken = default)
    {
        var result = new List<string>();

        List<AssetHost> ordered = assetRepository.Hosts
            .OrderBy(f => ArchiveVerificationSnapshotCapturer.GetAssetTypeSortName(f.AssetType))
            .ThenBy(f => f.AssetName)
            .ToList();

        int total = ordered.Count;
        progress?.Report(OperationProgress.Create(0, Math.Max(1, total), "Preparing verification..."));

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
                    verificationService ??= CreateVerificationService();
                    assetHost.LegacyAsset.Verify(verificationService, resultAsset);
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

            progress?.Report(OperationProgress.Create(i + 1, total, assetHost.AssetName));
        }

        return string.Join("\n", result);
    }

    private static void VerifyRenderWareModelEntry(
        ArchiveVerificationEntry entry,
        AssetType assetType,
        string assetName,
        IAssetVerificationService verificationService,
        List<string> result)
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
    }

    private static void VerifyDetachedRecordEntry(
        AssetRecord record,
        ArchiveVerificationSnapshot snapshot,
        AssetType assetType,
        string assetName,
        IAssetVerificationService verificationService,
        List<string> result)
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
    }

    private DefaultAssetVerificationService CreateVerificationService()
    {
        OpenArchiveReferenceIndex referenceIndex = null;
        return new DefaultAssetVerificationService(
            new RepositoryArchiveContext(assetRepository, AssetServices.ArchiveContext),
            id =>
            {
                referenceIndex ??= OpenArchiveReferenceIndex.Build(host?.Workspace);
                return referenceIndex.HasReference(id);
            },
            game: session.Game);
    }

    internal sealed class SnapshotArchiveContext(
        IReadOnlySet<uint> knownAssetIds,
        IReadOnlyDictionary<uint, string> knownAssetNames) : IArchiveContext
    {
        public bool AssetExists(uint assetID) => knownAssetIds.Contains(assetID);

        public string GetAssetName(uint assetID) =>
            knownAssetNames.TryGetValue(assetID, out string name) ? name : $"0x{assetID:X8}";

        public bool TryGetHost(uint assetID, out AssetHost host) { host = null; return false; }
        public bool TryGetAsset(uint assetID, out Asset asset) { asset = null; return false; }
        public bool TryGetAsset<T>(uint assetID, out T asset) where T : Asset { asset = null; return false; }
        public bool ContainsAssetInOpenArchives(uint assetID) => AssetExists(assetID);
    }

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
            if (repository.TryGetHost(assetID, out host)) return true;
            if (fallback != null && fallback.TryGetHost(assetID, out host)) return true;
            host = null;
            return false;
        }

        public bool TryGetAsset(uint assetID, out Asset asset)
        {
            if (repository.TryGet(assetID, out asset)) return true;
            if (fallback != null && fallback.TryGetAsset(assetID, out asset)) return true;
            asset = null;
            return false;
        }

        public bool TryGetAsset<T>(uint assetID, out T asset) where T : Asset
        {
            if (repository.TryGet(assetID, out asset)) return true;
            if (fallback != null && fallback.TryGetAsset(assetID, out asset)) return true;
            asset = null;
            return false;
        }

        public bool ContainsAssetInOpenArchives(uint assetID) => AssetExists(assetID);
    }

    private sealed class ProgressAdapter(IProgressBar progressBar) : IProgress<OperationProgress>
    {
        public void Report(OperationProgress value) =>
            progressBar?.ReportProgress(value);
    }
}
