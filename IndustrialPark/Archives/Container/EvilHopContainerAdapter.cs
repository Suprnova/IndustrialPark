using EvilHop;
using EvilHop.Assets;
using EvilHop.Blocks;
using EvilHop.Primitives;
using EvilHop.Serialization;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using IndustrialPark.Other;

namespace IndustrialPark.Archives.Container;

public sealed class EvilHopContainerAdapter : IArchiveContainerAdapter
{

    public ArchiveContainer Load(string path, GameVersion? knownGame = null, Func<IReadOnlyList<GameVersion>, GameVersion?> resolveAmbiguousGame = null)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Load(stream, knownGame, resolveAmbiguousGame);
    }

    public ArchiveContainer Load(Stream stream, GameVersion? knownGame = null, Func<IReadOnlyList<GameVersion>, GameVersion?> resolveAmbiguousGame = null)
    {
        ArgumentNullException.ThrowIfNull(stream);

        if (!stream.CanSeek)
        {
            using var buffered = new MemoryStream();
            stream.CopyTo(buffered);
            buffered.Position = 0;
            return LoadSeekable(buffered, knownGame, resolveAmbiguousGame);
        }

        return LoadSeekable(stream, knownGame, resolveAmbiguousGame);
    }

    public ArchiveContainer Load(string path, ArchiveContainerLoadOptions options)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Load(stream, options);
    }

    public ArchiveContainer Load(Stream stream, ArchiveContainerLoadOptions options)
    {
        ArgumentNullException.ThrowIfNull(stream);

        if (options == null || (options.LoadAssetPayloads && options.AssetTypeFilter == null))
            return Load(stream, options?.KnownGame, options?.ResolveAmbiguousGame);

        if (!stream.CanSeek)
        {
            using var buffered = new MemoryStream();
            stream.CopyTo(buffered);
            buffered.Position = 0;
            return LoadSeekableSelective(buffered, options);
        }

        return LoadSeekableSelective(stream, options);
    }

    private ArchiveContainer LoadSeekable(Stream stream, GameVersion? knownGame, Func<IReadOnlyList<GameVersion>, GameVersion?> resolveAmbiguousGame)
    {
        long startPosition = stream.Position;
        using var nonClosing = new NonClosingStream(stream);

        var sniff = knownGame.HasValue
            ? Serializer.Sniff(nonClosing, knownGame.Value)
            : Serializer.Sniff(nonClosing);

        if (sniff.Confidence == EvilHop.Serialization.Sniffing.SniffConfidence.Unrecognized || sniff.Profile == null)
            throw new InvalidDataException("Stream is not a recognized HIP/HOP archive.");

        var serializer = Serializer.Create(sniff.Profile);

        stream.Position = startPosition;
        var evilArchive = EvilHop.Archive.Load(nonClosing, serializer);

        var hipbBlock = evilArchive.Roots.OfType<HIPB>().FirstOrDefault();
        var hipb = MapHipbFromEvilHop(hipbBlock);
        GameVersion? hipbGame = hipb?.IncrediblesGame;

        GameVersion? resolvedGame = null;
        bool isUnresolvedAmbiguous = false;

        if (knownGame.HasValue)
        {
            resolvedGame = knownGame.Value;
        }
        else if (hipbGame.HasValue)
        {
            if (hipbGame.Value == GameVersion.Incredibles &&
                sniff.Confidence == EvilHop.Serialization.Sniffing.SniffConfidence.Resolved &&
                sniff.Profile.Game == GameVersion.TSSM)
            {
                resolvedGame = GameVersion.TSSM;
            }
            else if (hipbGame.Value == GameVersion.Incredibles &&
                     sniff.Confidence == EvilHop.Serialization.Sniffing.SniffConfidence.Ambiguous &&
                     sniff.Candidates != null &&
                     sniff.Candidates.Any(c => c.Game == GameVersion.TSSM))
            {
                if (resolveAmbiguousGame != null)
                {
                    resolvedGame = resolveAmbiguousGame([GameVersion.Incredibles, GameVersion.TSSM])
                        ?? throw new OperationCanceledException("Game selection was canceled.");
                }
                else
                {
                    isUnresolvedAmbiguous = true;
                }
            }
            else
            {
                resolvedGame = hipbGame.Value;
            }
        }
        else if (sniff.Confidence == EvilHop.Serialization.Sniffing.SniffConfidence.Ambiguous &&
                 !AreCandidatesSameGameVersion(sniff.Candidates))
        {
            if (resolveAmbiguousGame != null)
            {
                var candidateGames = GetDistinctCandidateGames(sniff.Candidates);
                resolvedGame = resolveAmbiguousGame(candidateGames)
                    ?? throw new OperationCanceledException("Game selection was canceled.");
            }
            else
            {
                isUnresolvedAmbiguous = true;
            }
        }
        else if (serializer.Profile.Game == GameVersion.N100F && sniff.Signals.AssetTypes.Contains(AssetType.SimpleShadowTable.GetCode()))
        {
            // Early BFBB archives have no PLAT block either, but N100F has no shadow tables.
            resolvedGame = GameVersion.BFBB;
        }
        else
        {
            resolvedGame = serializer.Profile.Game;
        }

        if (resolvedGame.HasValue && resolvedGame.Value != serializer.Profile.Game)
        {
            stream.Position = startPosition;
            var fixedSniff = Serializer.Sniff(nonClosing, resolvedGame.Value);
            if (fixedSniff.Confidence == EvilHop.Serialization.Sniffing.SniffConfidence.Unrecognized || fixedSniff.Profile == null)
                throw new InvalidDataException("Stream is not a recognized HIP/HOP archive.");

            serializer = Serializer.Create(fixedSniff.Profile);
            stream.Position = startPosition;
            evilArchive = EvilHop.Archive.Load(nonClosing, serializer);
            hipbBlock = evilArchive.Roots.OfType<HIPB>().FirstOrDefault();
            hipb = MapHipbFromEvilHop(hipbBlock);
        }

        var packageBlock = evilArchive.Roots.OfType<Package>().FirstOrDefault()
            ?? throw new InvalidDataException("Archive is missing a PACK block.");
        var dictBlock = evilArchive.Roots.OfType<Dictionary>().FirstOrDefault()
            ?? throw new InvalidDataException("Archive is missing a DICT block.");
        var streamBlock = evilArchive.Roots.OfType<AssetStream>().FirstOrDefault()
            ?? throw new InvalidDataException("Archive is missing a STRM block.");
        if (streamBlock.Data == null)
            throw new InvalidDataException("Archive is missing a STRM/DPAK block.");

        var pack = MapPackageFromEvilHop(packageBlock);
        var effectiveGameVersion = resolvedGame ?? serializer.Profile.Game;
        GameVersion? containerGame = isUnresolvedAmbiguous ? null : effectiveGameVersion;
        var assetData = evilArchive.MeasureAssetData();
        var platform = ResolveReadPlatform(
            serializer.Profile.Platform ?? pack.Platform?.ResolvePlatform() ?? ReadTexturePlatform(dictBlock, assetData),
            hipb,
            pack.CreatedDate,
            effectiveGameVersion);

        var (assets, layers, assetTableInf, layerTableInf) = MapDictionaryFromEvilHop(
            dictBlock,
            assetData,
            containerGame,
            platform);

        return new ArchiveContainer(
            containerGame,
            platform,
            pack,
            assets,
            layers,
            hipb,
            assetTableInf,
            layerTableInf,
            evilHopArchive: evilArchive,
            formatProfile: serializer.Profile);
    }

    private ArchiveContainer LoadSeekableSelective(Stream stream, ArchiveContainerLoadOptions options)
    {
        long startPosition = stream.Position;
        using var nonClosing = new NonClosingStream(stream);

        var knownGame = options.KnownGame;
        var resolveAmbiguousGame = options.ResolveAmbiguousGame;

        var sniff = knownGame.HasValue
            ? Serializer.Sniff(nonClosing, knownGame.Value)
            : Serializer.Sniff(nonClosing);

        if (sniff.Confidence == EvilHop.Serialization.Sniffing.SniffConfidence.Unrecognized || sniff.Profile == null)
            throw new InvalidDataException("Stream is not a recognized HIP/HOP archive.");

        var skippingSerializer = new StreamSkippingSerializer(sniff.Profile);

        stream.Position = startPosition;
        var evilArchive = EvilHop.Archive.Load(nonClosing, skippingSerializer);

        var hipbBlock = evilArchive.Roots.OfType<HIPB>().FirstOrDefault();
        var hipb = MapHipbFromEvilHop(hipbBlock);
        GameVersion? hipbGame = hipb?.IncrediblesGame;

        GameVersion? resolvedGame = null;
        bool isUnresolvedAmbiguous = false;

        if (knownGame.HasValue)
        {
            resolvedGame = knownGame.Value;
        }
        else if (hipbGame.HasValue)
        {
            if (hipbGame.Value == GameVersion.Incredibles &&
                sniff.Confidence == EvilHop.Serialization.Sniffing.SniffConfidence.Resolved &&
                sniff.Profile.Game == GameVersion.TSSM)
            {
                resolvedGame = GameVersion.TSSM;
            }
            else if (hipbGame.Value == GameVersion.Incredibles &&
                     sniff.Confidence == EvilHop.Serialization.Sniffing.SniffConfidence.Ambiguous &&
                     sniff.Candidates != null &&
                     sniff.Candidates.Any(c => c.Game == GameVersion.TSSM))
            {
                if (resolveAmbiguousGame != null)
                {
                    resolvedGame = resolveAmbiguousGame([GameVersion.Incredibles, GameVersion.TSSM])
                        ?? throw new OperationCanceledException("Game selection was canceled.");
                }
                else
                {
                    isUnresolvedAmbiguous = true;
                }
            }
            else
            {
                resolvedGame = hipbGame.Value;
            }
        }
        else if (sniff.Confidence == EvilHop.Serialization.Sniffing.SniffConfidence.Ambiguous &&
                 !AreCandidatesSameGameVersion(sniff.Candidates))
        {
            if (resolveAmbiguousGame != null)
            {
                var candidateGames = GetDistinctCandidateGames(sniff.Candidates);
                resolvedGame = resolveAmbiguousGame(candidateGames)
                    ?? throw new OperationCanceledException("Game selection was canceled.");
            }
            else
            {
                isUnresolvedAmbiguous = true;
            }
        }
        else if (skippingSerializer.Profile.Game == GameVersion.N100F && sniff.Signals.AssetTypes.Contains(AssetType.SimpleShadowTable.GetCode()))
        {
            // Early BFBB archives have no PLAT block either, but N100F has no shadow tables.
            resolvedGame = GameVersion.BFBB;
        }
        else
        {
            resolvedGame = skippingSerializer.Profile.Game;
        }

        if (resolvedGame.HasValue && resolvedGame.Value != skippingSerializer.Profile.Game)
        {
            stream.Position = startPosition;
            var fixedSniff = Serializer.Sniff(nonClosing, resolvedGame.Value);
            if (fixedSniff.Confidence == EvilHop.Serialization.Sniffing.SniffConfidence.Unrecognized || fixedSniff.Profile == null)
                throw new InvalidDataException("Stream is not a recognized HIP/HOP archive.");

            skippingSerializer = new StreamSkippingSerializer(fixedSniff.Profile);
            stream.Position = startPosition;
            evilArchive = EvilHop.Archive.Load(nonClosing, skippingSerializer);
            hipbBlock = evilArchive.Roots.OfType<HIPB>().FirstOrDefault();
            hipb = MapHipbFromEvilHop(hipbBlock);
        }

        var packageBlock = evilArchive.Roots.OfType<Package>().FirstOrDefault()
            ?? throw new InvalidDataException("Archive is missing a PACK block.");
        var dictBlock = evilArchive.Roots.OfType<Dictionary>().FirstOrDefault()
            ?? throw new InvalidDataException("Archive is missing a DICT block.");
        var streamBlock = evilArchive.Roots.OfType<AssetStream>().FirstOrDefault()
            ?? throw new InvalidDataException("Archive is missing a STRM block.");
        if (streamBlock.Data == null || !skippingSerializer.HasStreamData)
            throw new InvalidDataException("Archive is missing a STRM/DPAK block.");

        long dpakFileOffset = skippingSerializer.StreamDataFileOffset;
        long dpakArchiveStart = dpakFileOffset - startPosition;
        long dpakDataLength = skippingSerializer.StreamDataLength;

        var pack = MapPackageFromEvilHop(packageBlock);
        var effectiveGameVersion = resolvedGame ?? skippingSerializer.Profile.Game;
        GameVersion? containerGame = isUnresolvedAmbiguous ? null : effectiveGameVersion;
        var platform = ResolveReadPlatform(
            skippingSerializer.Profile.Platform
                ?? pack.Platform?.ResolvePlatform()
                ?? ReadTexturePlatformFromStream(dictBlock, stream, dpakArchiveStart, dpakFileOffset, dpakDataLength),
            hipb,
            pack.CreatedDate,
            effectiveGameVersion)
            ?? options.KnownPlatform;

        var normalizedProfile = platform.HasValue
            ? skippingSerializer.Profile with { Platform = platform }
            : skippingSerializer.Profile;
        bool shouldProbeFormatProfile = options.LoadAssetPayloads &&
            FormatProfileDetector.IsCandidateArchive(containerGame, platform, normalizedProfile);

        var (assets, layers, assetTableInf, layerTableInf, retainedAssetIds, probeEntries, totalAllocatedBytes) = MapDictionaryFromEvilHopSelective(
            dictBlock,
            stream,
            dpakArchiveStart,
            dpakFileOffset,
            dpakDataLength,
            containerGame,
            platform,
            options.AssetTypeFilter,
            options.LoadAssetPayloads,
            shouldProbeFormatProfile);

        var container = new ArchiveContainer(
            containerGame,
            platform,
            pack,
            assets,
            layers,
            hipb,
            assetTableInf,
            layerTableInf,
            evilHopArchive: null,
            formatProfile: skippingSerializer.Profile);

        if (shouldProbeFormatProfile)
        {
            if (probeEntries is { Count: > 0 })
            {
                var probeRecords = new List<AssetRecord>(probeEntries.Count);
                for (int i = 0; i < probeEntries.Count; i++)
                {
                    var entry = probeEntries[i];
                    if (entry.RetainedRecord != null)
                    {
                        probeRecords.Add(entry.RetainedRecord);
                    }
                    else
                    {
                        totalAllocatedBytes = AddAllocatedPayloadBytes(totalAllocatedBytes, entry.EvilHeader.Size, dpakDataLength, entry.EvilHeader.Id);
                        byte[] sliceData = ReadStreamSlice(stream, entry.SliceFileOffset, entry.EvilHeader.Size);
                        probeRecords.Add(CreateAssetRecord(
                            entry.EvilHeader,
                            entry.Kind,
                            entry.CustomCode,
                            sliceData,
                            containerGame,
                            platform));
                    }
                }

                FormatProfileDetector.Apply(container, probeRecords, retainedAssetIds);
            }
            else
            {
                container.DetectedFormatProfile = container.FormatProfile;
            }
        }

        return container;
    }

    public void Save(ArchiveContainer container, string path, bool includeHipb = true)
    {
        ArgumentNullException.ThrowIfNull(container);
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        Save(container, stream, includeHipb);
    }

    public byte[] SaveToBytes(ArchiveContainer container, bool includeHipb = true)
    {
        ArgumentNullException.ThrowIfNull(container);
        using var stream = new MemoryStream();
        Save(container, stream, includeHipb);
        return stream.ToArray();
    }

    public void Save(ArchiveContainer container, Stream stream, bool includeHipb = true)
    {
        ArgumentNullException.ThrowIfNull(container);
        ArgumentNullException.ThrowIfNull(stream);

        var platform = container.Platform;
        var gameVersion = container.Game
            ?? throw new InvalidOperationException("Cannot save an archive with an unknown game.");
        var saveProfile = ResolveSaveProfile(container.FormatProfile, container.EvilHopArchive?.Serializer?.Profile, gameVersion, platform);
        var serializer = Serializer.Create(saveProfile);

        container.Assets.Sort((a, b) => a.AssetID.CompareTo(b.AssetID));

        var assetDictionary = new Dictionary<uint, AssetRecord>(container.Assets.Count);
        var assetIndexById = new Dictionary<uint, int>(container.Assets.Count);
        for (int i = 0; i < container.Assets.Count; i++)
        {
            var record = container.Assets[i];
            assetDictionary[record.AssetID] = record;
            assetIndexById[record.AssetID] = i;
        }

        Dictionary<uint, AssetHost> hostById = null;
        if (container.AssetHosts != null)
        {
            hostById = new Dictionary<uint, AssetHost>(container.AssetHosts.Count);
            foreach (var host in container.AssetHosts)
                hostById[host.AssetID] = host;
        }

        // Validate and sort layer asset lists before syncing into AssetSession.
        foreach (var layer in container.Layers.Where(layer => !layer.KeepsOpenedOrder))
        {
            var sorted = layer.AssetIds
                .OrderBy(u => ArchiveAssetOrdering.GetCompareValue(
                    assetDictionary[u],
                    saveProfile,
                    hostById != null && hostById.TryGetValue(u, out var host) ? host : null))
                .ToList();

            layer.AssetIds.Clear();
            layer.AssetIds.AddRange(sorted);
        }

        EvilHop.Archive evilArchive = container.EvilHopArchive;
        AssetSession assetSession;

        if (evilArchive != null && IsArchiveCompatible(evilArchive, gameVersion, platform, saveProfile))
        {
            evilArchive = CreateSaveTimeArchive(evilArchive, serializer, container.Hipb);
            assetSession = OpenAssets(evilArchive, platform);
        }
        else
        {
            evilArchive = EvilHop.Archive.Create(serializer);
            if (container.Hipb != null)
                (evilArchive, _) = EnsureHipbRoot(evilArchive, container.Hipb, syncLayerNames: false);

            assetSession = OpenAssets(evilArchive, platform);
        }

        var packageBlock = evilArchive.Roots.OfType<Package>().FirstOrDefault()
            ?? throw new InvalidDataException("Archive is missing a PACK block.");
        ApplyPackageMetadata(evilArchive.Serializer, packageBlock, container.Package ?? new ArchivePackageMetadata(), gameVersion);

        var resolvedPlatform = platform ?? saveProfile.Platform ?? Platform.PlayStation2;
        var reusedHostAssets = new List<(EvilHop.Assets.Asset Asset, uint OriginalChecksum)>();
        bool hasDuplicateListings;
        try
        {
            (_, hasDuplicateListings) = SyncSessionLayersAndAssets(assetSession, container.Layers, assetDictionary, hostById, reusedHostAssets, gameVersion, resolvedPlatform);
            assetSession.Commit();
        }
        finally
        {
            if (reusedHostAssets.Count > 0)
            {
                for (int i = 0; i < assetSession.Layers.Count; i++)
                {
                    var evilLayer = assetSession.Layers[i];
                    while (evilLayer.Assets.Count > 0)
                        evilLayer.Remove(evilLayer.Assets[evilLayer.Assets.Count - 1]);
                }

                for (int i = reusedHostAssets.Count - 1; i >= 0; i--)
                {
                    var (evilAsset, originalChecksum) = reusedHostAssets[i];
                    evilAsset.Physical.Checksum = originalChecksum;
                    evilAsset.Layer?.Remove(evilAsset);
                }
            }

            assetSession.Dispose();
        }

        var hipbBlock = evilArchive.Roots.OfType<HIPB>().FirstOrDefault();
        if (hipbBlock != null && container.Hipb != null)
            ApplyHipbMetadata(hipbBlock, container.Hipb, syncLayerNames: true);

        var dictBlock = evilArchive.Roots.OfType<Dictionary>().FirstOrDefault()
            ?? throw new InvalidDataException("Archive is missing a DICT block.");
        if (dictBlock.AssetTable.Inf != null)
            dictBlock.AssetTable.Inf.Value = unchecked((uint)container.AssetTableInf);
        if (dictBlock.LayerTable.Inf != null)
            dictBlock.LayerTable.Inf.Value = unchecked((uint)container.LayerTableInf);

        if (container.EmptyAssetOffsets is { } emptyOffsets)
        {
            foreach (var header in dictBlock.AssetTable.Headers)
            {
                if (header.Size == 0 && emptyOffsets.TryGetValue(header.Id, out uint offset))
                    header.Offset = offset;
            }
        }

        if (hasDuplicateListings)
            RestoreDuplicateLayerListings(evilArchive, packageBlock, dictBlock, container.Layers, platform);

        if (!saveProfile.StreamDataHasPaddingField)
            StripStreamDataPaddingField(evilArchive, dictBlock);

        UpdateContainerFromCommittedBlocks(container, packageBlock, dictBlock, assetIndexById);

        EvilHop.Archive archiveToSave = evilArchive;
        if (!includeHipb)
        {
            var rootsWithoutHipb = evilArchive.Roots.Where(r => r is not HIPB).ToList();
            archiveToSave = new EvilHop.Archive(evilArchive.Serializer, rootsWithoutHipb);
        }
        else if (container.Hipb != null && hipbBlock == null)
        {
            (evilArchive, _) = EnsureHipbRoot(evilArchive, container.Hipb);
            archiveToSave = evilArchive;
        }

        using var nonClosing = new NonClosingStream(stream);
        archiveToSave.Save(nonClosing);
        container.EvilHopArchive = evilArchive;
    }

    public ArchiveContainer LoadFromIni(string iniPath, Action<ArchiveDiagnostic> onDiagnostic = null)
    {
        var diagnostics = new List<ArchiveDiagnostic>();
        void ReportDiagnostic(ArchiveDiagnostic diagnostic)
        {
            diagnostics.Add(diagnostic);
            onDiagnostic?.Invoke(diagnostic);
        }

        uint subVersion = 2;
        ClientVersion clientVersion = ClientVersion.Default;
        uint compatVersion = 1;
        PackFlags packFlags = PackFlags.Default;
        int createdDate = 0;
        string createdDateString = "";
        int modifiedDate = 0;
        bool hasPlatform = false;
        string targetPlatform = "";
        string targetPlatformName = null;
        string regionFormat = "";
        string language = "";
        string targetGame = "";

        int assetTableInf = 0;
        int layerTableInf = 0;
        var assets = new List<AssetRecord>();
        var layers = new List<ArchiveLayerEntry>();

        var assetIDlist = new List<uint>();
        int currentRawLayerType = 0;
        int currentLayerDebug = 0;
        GameVersion? game = null;
        var formatProfileOverrides = new Dictionary<string, string>(StringComparer.Ordinal);
        string iniFileName = Path.GetFileName(iniPath);

        const char sep = ';';

        foreach (string line in File.ReadLines(iniPath))
        {
            if (line.StartsWith("Game="))
            {
                game = ParseIniGame(GetIniValue(line));
                if (game == GameVersion.BFBB || game >= GameVersion.Incredibles)
                    hasPlatform = true;
            }
            else if (line.StartsWith(FormatProfileIniPrefix, StringComparison.Ordinal))
            {
                int separator = line.IndexOf('=');
                if (separator < 0)
                {
                    ReportDiagnostic(new ArchiveDiagnostic(
                        "INI_INVALID_FORMAT_PROFILE",
                        $"Invalid FormatProfile entry in INI file: {line}",
                        FileName: iniFileName));
                }
                else
                {
                    string key = line[FormatProfileIniPrefix.Length..separator].Trim();
                    string value = line[(separator + 1)..].Trim();
                    formatProfileOverrides[key] = value;
                }
            }
            else if (line.StartsWith("IniVersion"))
            {
                if (Convert.ToInt32(GetIniValue(line)) != 2)
                    throw new InvalidDataException("Unsupported INI file. Please use HipHopFile v0.5.0 to import this INI.");
            }
            else if (line.StartsWith("PACK.PVER"))
            {
                string[] parts = GetIniValue(line).Split(sep);
                subVersion = unchecked((uint)Convert.ToInt32(parts[0]));
                clientVersion = (ClientVersion)unchecked((uint)Convert.ToInt32(parts[1]));
                compatVersion = unchecked((uint)Convert.ToInt32(parts[2]));
            }
            else if (line.StartsWith("PACK.PFLG"))
            {
                packFlags = (PackFlags)unchecked((uint)Convert.ToInt32(GetIniValue(line)));
            }
            else if (line.StartsWith("PACK.PCRT"))
            {
                string[] parts = GetIniValue(line).Split(sep);
                createdDate = Convert.ToInt32(parts[0]);
                modifiedDate = createdDate;
                createdDateString = parts[1];
            }
            else if (line.StartsWith("PACK.PLAT.Target="))
            {
                hasPlatform = true;
                targetPlatform = GetIniValue(line);
            }
            else if (line.StartsWith("PACK.PLAT.TargetPlatformName"))
            {
                hasPlatform = true;
                targetPlatformName = GetIniValue(line);
            }
            else if (line.StartsWith("PACK.PLAT.RegionFormat"))
            {
                hasPlatform = true;
                regionFormat = GetIniValue(line);
            }
            else if (line.StartsWith("PACK.PLAT.Language"))
            {
                hasPlatform = true;
                language = GetIniValue(line);
            }
            else if (line.StartsWith("PACK.PLAT.TargetGame"))
            {
                hasPlatform = true;
                targetGame = GetIniValue(line);
            }
            else if (line.StartsWith("DICT.ATOC.AINF"))
            {
                assetTableInf = Convert.ToInt32(GetIniValue(line));
            }
            else if (line.StartsWith("DICT.LTOC.LINF"))
            {
                layerTableInf = Convert.ToInt32(GetIniValue(line));
            }
            else if (line.StartsWith("LayerType"))
            {
                currentRawLayerType = Convert.ToInt32(GetIniValue(line).Split()[0]);
            }
            else if (line.StartsWith("Asset="))
            {
                AddIniAsset(GetIniValue(line).Split(sep), game, assets, assetIDlist);
            }
            else if (line.StartsWith("LHDR.LDBG"))
            {
                currentLayerDebug = Convert.ToInt32(GetIniValue(line));
            }
            else if (line.StartsWith("EndLayer"))
            {
                var layerType = LayerService.LayerTypeSpecificToGeneric(currentRawLayerType, game ?? GameVersion.BFBB);
                layers.Add(new ArchiveLayerEntry
                {
                    Type = layerType,
                    AssetIds = assetIDlist,
                    DebugValue = currentLayerDebug
                });
                assetIDlist = [];
                currentRawLayerType = 0;
                currentLayerDebug = 0;
            }
        }

        var platMetadata = hasPlatform
            ? new ArchivePlatformMetadata
            {
                PlatformId = targetPlatform,
                PlatformName = targetPlatformName,
                Region = regionFormat,
                Language = language,
                GameName = targetGame
            }
            : null;

        var pack = new ArchivePackageMetadata
        {
            SubVersion = subVersion,
            ClientVersion = clientVersion,
            CompatVersion = compatVersion,
            Flags = packFlags,
            CreatedDate = createdDate,
            CreatedDateString = createdDateString,
            ModifiedDate = modifiedDate,
            Platform = platMetadata
        };

        Platform? platform = platMetadata?.ResolvePlatform();
        FormatProfile resolvedFormatProfile = ResolveIniFormatProfile(
            game,
            platform,
            formatProfileOverrides,
            iniFileName,
            ReportDiagnostic);

        var assetDataDictionary = new Dictionary<uint, byte[]>(assets.Count);
        string baseDirectory = Path.GetDirectoryName(iniPath);
        if (!string.IsNullOrEmpty(baseDirectory))
        {
            foreach (string subDir in Directory.EnumerateDirectories(baseDirectory))
            {
                foreach (string file in Directory.EnumerateFiles(subDir))
                {
                    string fileName = Path.GetFileName(file);
                    try
                    {
                        uint assetId = Convert.ToUInt32(fileName.Substring(1, 8), 16);
                        byte[] data = File.ReadAllBytes(file);
                        assetDataDictionary.Add(assetId, data);
                    }
                    catch (Exception e)
                    {
                        ReportDiagnostic(new ArchiveDiagnostic(
                            "INI_ASSET_FILE_ERROR",
                            $"Error importing asset {fileName}: {e.Message}",
                            FileName: fileName));
                    }
                }
            }
        }

        var resolvedAssets = new List<AssetRecord>(assets.Count);
        HashSet<uint> missingAssetIds = null;
        foreach (var record in assets)
        {
            if (!assetDataDictionary.TryGetValue(record.AssetID, out byte[] value))
            {
                ReportDiagnostic(new ArchiveDiagnostic(
                    "INI_MISSING_ASSET_DATA",
                    $"Error: asset with ID [{record.AssetID:X8}] was not found. The asset will be removed from the archive.",
                    AssetId: record.AssetID));
                missingAssetIds ??= new HashSet<uint>();
                missingAssetIds.Add(record.AssetID);
            }
            else
            {
                var updatedKind = record.AssetKind;
                if (updatedKind.IsDynamic && !updatedKind.DynamicKind.HasValue && value.Length >= 12)
                {
                    var dynaKind = ArchiveContainer.ResolveDynamicKind(value, platform);
                    updatedKind = new AssetKind(AssetType.Dynamic, dynaKind);
                }

                resolvedAssets.Add(record with
                {
                    AssetKind = updatedKind,
                    Data = value,
                    FileSize = value.Length,
                    Game = game,
                    Platform = platform
                });
            }
        }

        if (missingAssetIds != null)
        {
            Predicate<uint> isMissing = missingAssetIds.Contains;
            foreach (var layer in layers)
                layer.AssetIds.RemoveAll(isMissing);
        }

        return new ArchiveContainer(
            game,
            platform,
            pack,
            resolvedAssets,
            layers,
            new ArchiveHipbMetadata(),
            assetTableInf,
            layerTableInf,
            diagnostics,
            formatProfile: resolvedFormatProfile);
    }

    public void ExportToIni(ArchiveContainer container, string unpackFolder, bool multiFolder = true, bool alphabetical = true)
    {
        ArgumentNullException.ThrowIfNull(container);
        Directory.CreateDirectory(unpackFolder);

        GameVersion game = container.Game
            ?? throw new InvalidOperationException("Unknown game");
        var pack = container.Package ?? new ArchivePackageMetadata();

        string fileName = Path.Combine(unpackFolder, "Settings.ini");
        using var iniWriter = new StreamWriter(new FileStream(fileName, FileMode.Create, FileAccess.Write, FileShare.None));
        iniWriter.WriteLine("Game=" + FormatIniGame(game));
        iniWriter.WriteLine("IniVersion=2");

        iniWriter.WriteLine($"PACK.PVER={unchecked((int)pack.SubVersion)};{unchecked((int)pack.ClientVersion)};{unchecked((int)pack.CompatVersion)}");
        iniWriter.WriteLine("PACK.PFLG=" + unchecked((int)pack.Flags));
        iniWriter.WriteLine($"PACK.PCRT={pack.CreatedDate};{pack.CreatedDateString}");

        if (game == GameVersion.BFBB || game >= GameVersion.Incredibles)
        {
            var plat = pack.Platform ?? new ArchivePlatformMetadata();
            iniWriter.WriteLine("PACK.PLAT.Target=" + plat.PlatformId);
            iniWriter.WriteLine("PACK.PLAT.RegionFormat=" + plat.Region);
            iniWriter.WriteLine("PACK.PLAT.Language=" + plat.Language);
            iniWriter.WriteLine("PACK.PLAT.TargetGame=" + plat.GameName);
            if (game == GameVersion.BFBB)
                iniWriter.WriteLine("PACK.PLAT.TargetPlatformName=" + plat.PlatformName);
        }
        else if (game != GameVersion.N100F)
        {
            throw new InvalidOperationException("Unknown game");
        }

        WriteFormatProfileOverrides(iniWriter, container.FormatProfile, game, container.Platform);

        iniWriter.WriteLine();
        ExtractAssetsToFolders(container.Assets, unpackFolder, multiFolder);

        iniWriter.WriteLine("DICT.ATOC.AINF=" + container.AssetTableInf);
        iniWriter.WriteLine("DICT.LTOC.LINF=" + container.LayerTableInf);
        iniWriter.WriteLine();

        var assetDictionary = new Dictionary<uint, AssetRecord>(container.Assets.Count);
        foreach (var record in container.Assets)
            assetDictionary.Add(record.AssetID, record);

        List<(AssetRecord Record, int Index)> sortedLayerAssets = alphabetical
            ? new List<(AssetRecord Record, int Index)>()
            : null;

        foreach (var layer in container.Layers)
        {
            int specificLayerType = LayerService.LayerTypeGenericToSpecific(layer.Type, game);
            iniWriter.WriteLine($"LayerType={specificLayerType} {FormatIniLayerTypeName(layer.Type)}");

            if (layer.AssetIds.Count == 0)
                iniWriter.WriteLine("AssetAmount=0");
            iniWriter.WriteLine("LHDR.LDBG=" + layer.DebugValue);

            if (alphabetical)
            {
                sortedLayerAssets.Clear();
                if (sortedLayerAssets.Capacity < layer.AssetIds.Count)
                    sortedLayerAssets.Capacity = layer.AssetIds.Count;

                for (int i = 0; i < layer.AssetIds.Count; i++)
                    sortedLayerAssets.Add((assetDictionary[layer.AssetIds[i]], i));

                if (sortedLayerAssets.Count > 1)
                    sortedLayerAssets.Sort(CompareLayerAssetsByNameStable);

                for (int i = 0; i < sortedLayerAssets.Count; i++)
                    WriteIniAssetLine(iniWriter, sortedLayerAssets[i].Record);
            }
            else
            {
                foreach (uint id in layer.AssetIds)
                    WriteIniAssetLine(iniWriter, assetDictionary[id]);
            }

            iniWriter.WriteLine("EndLayer");
            iniWriter.WriteLine();
        }
    }

    private static readonly Comparison<(AssetRecord Record, int Index)> CompareLayerAssetsByNameStable = static (a, b) =>
    {
        int cmp = Comparer<string>.Default.Compare(a.Record.AssetName, b.Record.AssetName);
        return cmp != 0 ? cmp : a.Index.CompareTo(b.Index);
    };

    private static void WriteIniAssetLine(StreamWriter iniWriter, AssetRecord record)
    {
        string legacyTypeName = GetIniAssetTypeName(record);
        string assetLine = $"{record.AssetID:X8};{legacyTypeName};{unchecked((int)record.Flags)};{record.Alignment};{(record.AssetName ?? "").Replace(';', '_')};{record.AssetFileName ?? ""};{record.Checksum:X8}";
        if (legacyTypeName == "Custom")
            assetLine += ";" + Convert.ToHexString(record.GetAssetTypeCode().Select(c => (byte)c).ToArray());
        iniWriter.WriteLine("Asset=" + assetLine);
    }

    internal static Serializer CreateSerializer(GameVersion gameVersion) => Serializer.Create(gameVersion);

    internal static IReadOnlyList<GameVersion> GetDistinctCandidateGames(
        IReadOnlyList<EvilHop.Serialization.Sniffing.SniffCandidate> candidates)
    {
        if (candidates == null || candidates.Count == 0)
            return [];

        var distinct = new List<GameVersion>(candidates.Count);
        var seen = new HashSet<GameVersion>();
        foreach (var candidate in candidates)
        {
            if (seen.Add(candidate.Game))
                distinct.Add(candidate.Game);
        }

        return distinct;
    }

    private static bool AreCandidatesSameGameVersion(
        IReadOnlyList<EvilHop.Serialization.Sniffing.SniffCandidate> candidates)
    {
        if (candidates == null || candidates.Count <= 1)
            return true;

        GameVersion first = candidates[0].Game;
        for (int i = 1; i < candidates.Count; i++)
        {
            if (candidates[i].Game != first)
                return false;
        }

        return true;
    }

    private static ArchivePackageMetadata MapPackageFromEvilHop(Package packageBlock)
    {
        ArchivePlatformMetadata platform = packageBlock.Platform != null
            ? new ArchivePlatformMetadata
            {
                PlatformId = packageBlock.Platform.PlatformId ?? "",
                PlatformName = packageBlock.Platform.PlatformName ?? "",
                Region = packageBlock.Platform.Region ?? "",
                Language = packageBlock.Platform.Language ?? "",
                GameName = packageBlock.Platform.GameName ?? ""
            }
            : null;

        return new ArchivePackageMetadata
        {
            SubVersion = packageBlock.Version.SubVersion,
            ClientVersion = packageBlock.Version.ClientVersion,
            CompatVersion = packageBlock.Version.CompatVersion,
            Flags = packageBlock.Flags.Flags,
            AssetCount = packageBlock.Counts.AssetCount,
            LayerCount = packageBlock.Counts.LayerCount,
            MaxAssetSize = packageBlock.Counts.MaxAssetSize,
            MaxLayerSize = packageBlock.Counts.MaxLayerSize,
            MaxXFormAssetSize = packageBlock.Counts.MaxXFormAssetSize,
            CreatedDate = unchecked((int)packageBlock.Created.CreatedDate.ToUnixTimeSeconds()),
            CreatedDateString = packageBlock.Created.CreatedDateString ?? "",
            ModifiedDate = unchecked((int)packageBlock.Modified.ModifiedDate.ToUnixTimeSeconds()),
            Platform = platform
        };
    }

    private static ArchiveHipbMetadata MapHipbFromEvilHop(HIPB hipbBlock)
    {
        if (hipbBlock == null)
            return new ArchiveHipbMetadata();

        return new ArchiveHipbMetadata
        {
            Version = unchecked((int)hipbBlock.Version),
            HasNoLayers = unchecked((int)hipbBlock.HasNoLayers),
            ScoobyPlatform = MapHipbPlatformFromEvilHop(hipbBlock.Platform),
            IncrediblesGame = MapHipbGameFromEvilHop(hipbBlock.Game),
            LayerNames = new Dictionary<int, string>(hipbBlock.LayerNames)
        };
    }

    private static Platform? ResolveReadPlatform(
        Platform? statedPlatform,
        ArchiveHipbMetadata hipb,
        int createdDate,
        GameVersion gameVersion)
    {
        if (statedPlatform.HasValue)
            return statedPlatform.Value;

        Platform? platform = null;

        if (gameVersion == GameVersion.N100F)
        {
            DateTimeOffset hipCreated = DateTimeOffset.FromUnixTimeSeconds(createdDate);
            if (hipCreated.Year == 2002 && hipCreated.Month == 4)
                platform = Platform.PlayStation2;
            else if (hipCreated.Year == 2002 && hipCreated.Month == 8)
                platform = Platform.GameCube;
            else if (hipCreated.Year == 2003)
                platform = Platform.Xbox;
        }

        return platform ?? hipb?.ScoobyPlatform;
    }

    /// <summary>
    /// Reads the platform stored in the archive's first RenderWare texture, for archives whose blocks don't name one.
    /// </summary>
    private static Platform? ReadTexturePlatform(Dictionary dictBlock, AssetData assetData)
    {
        // The texture dictionary, its struct, the native texture and its struct each start with a 12-byte header, and the
        // first struct holds 4 bytes.
        const int platformIdOffset = 52;

        foreach (var header in dictBlock.AssetTable.Headers)
        {
            if (DecodeFourCC((uint)header.Type) != AssetType.Texture.GetCode() ||
                !assetData.TryGetBytes(header, out var texture) ||
                texture.Length < platformIdOffset + sizeof(uint))
                continue;

            Platform? platform = ParseTexturePlatformId(texture.Span[platformIdOffset..]);
            if (platform != null)
                return platform;
        }

        return null;
    }

    private static Platform? ReadTexturePlatformFromStream(
        Dictionary dictBlock,
        Stream stream,
        long dpakArchiveStart,
        long dpakFileOffset,
        long dpakDataLength)
    {
        const int platformIdOffset = 52;
        const int prefixLength = platformIdOffset + sizeof(uint);
        Span<byte> prefix = stackalloc byte[prefixLength];

        foreach (var header in dictBlock.AssetTable.Headers)
        {
            if (DecodeFourCC((uint)header.Type) != AssetType.Texture.GetCode() ||
                header.Size < prefixLength ||
                !TryGetStreamSliceOffset(header, dpakArchiveStart, dpakFileOffset, dpakDataLength, out long sliceFileOffset))
                continue;

            stream.Position = sliceFileOffset;
            stream.ReadExactly(prefix);

            Platform? platform = ParseTexturePlatformId(prefix[platformIdOffset..]);
            if (platform != null)
                return platform;
        }

        return null;
    }

    private static Platform? ParseTexturePlatformId(ReadOnlySpan<byte> platformIdBytes) =>
        BinaryPrimitives.ReadUInt32BigEndian(platformIdBytes) switch
        {
            0x00000006 => Platform.GameCube,
            0x05000000 => Platform.Xbox,
            0x50533200 => Platform.PlayStation2,
            _ => null
        };

    private static bool TryGetStreamSliceOffset(
        AssetHeader header,
        long dpakArchiveStart,
        long dpakFileOffset,
        long dpakDataLength,
        out long sliceFileOffset)
    {
        if (header.Size == 0)
        {
            sliceFileOffset = dpakFileOffset;
            return true;
        }

        long relativeOffset = (long)header.Offset - dpakArchiveStart;
        if (relativeOffset < 0 || relativeOffset + header.Size > dpakDataLength)
        {
            sliceFileOffset = 0;
            return false;
        }

        sliceFileOffset = dpakFileOffset + relativeOffset;
        return true;
    }

    private static long AddAllocatedPayloadBytes(long totalAllocatedBytes, long sliceLength, long maxAllowedBytes, uint assetId)
    {
        if (sliceLength == 0)
            return totalAllocatedBytes;

        long nextTotal;
        try
        {
            nextTotal = checked(totalAllocatedBytes + sliceLength);
        }
        catch (OverflowException ex)
        {
            throw new InvalidDataException(
                $"Asset [{assetId:X8}] payload slice ({sliceLength} bytes) causes cumulative allocated payload bytes to exceed STRM/DPAK bounds ({maxAllowedBytes}).",
                ex);
        }

        if (nextTotal > maxAllowedBytes)
        {
            throw new InvalidDataException(
                $"Asset [{assetId:X8}] payload slice ({sliceLength} bytes) causes cumulative allocated payload bytes ({nextTotal}) to exceed STRM/DPAK bounds ({maxAllowedBytes}).");
        }

        return nextTotal;
    }

    private static byte[] ReadStreamSlice(Stream stream, long fileOffset, uint size)
    {
        if (size == 0)
            return [];

        byte[] data = new byte[size];
        stream.Position = fileOffset;
        stream.ReadExactly(data);
        return data;
    }

    private static AssetRecord CreateAssetRecord(
        AssetHeader evilHeader,
        AssetKind kind,
        string customCode,
        byte[] data,
        GameVersion? containerGame,
        Platform? platform) =>
        new()
        {
            AssetID = evilHeader.Id,
            AssetKind = kind,
            Flags = evilHeader.Flags,
            AssetName = evilHeader.Debug?.Name ?? "",
            AssetFileName = evilHeader.Debug?.FileName ?? "",
            Checksum = unchecked((int)(evilHeader.Debug?.Checksum ?? 0)),
            CustomAssetTypeCode = customCode,
            Data = data,
            Game = containerGame,
            Platform = platform,
            Alignment = evilHeader.Debug?.Alignment ?? 0,
            FileOffset = unchecked((int)evilHeader.Offset),
            FileSize = unchecked((int)evilHeader.Size),
            PlusValue = unchecked((int)evilHeader.Plus)
        };

    private readonly struct FormatProfileProbeEntry(
        AssetRecord retainedRecord,
        AssetHeader evilHeader,
        AssetKind kind,
        string customCode,
        long sliceFileOffset)
    {
        public AssetRecord RetainedRecord { get; } = retainedRecord;
        public AssetHeader EvilHeader { get; } = evilHeader;
        public AssetKind Kind { get; } = kind;
        public string CustomCode { get; } = customCode;
        public long SliceFileOffset { get; } = sliceFileOffset;
    }

    private static (
        List<AssetRecord> Assets,
        List<ArchiveLayerEntry> Layers,
        int AssetTableInf,
        int LayerTableInf,
        HashSet<uint> RetainedAssetIds,
        List<FormatProfileProbeEntry> ProbeEntries,
        long TotalAllocatedBytes) MapDictionaryFromEvilHopSelective(
        Dictionary dictBlock,
        Stream stream,
        long dpakArchiveStart,
        long dpakFileOffset,
        long dpakDataLength,
        GameVersion? containerGame,
        Platform? platform,
        Func<AssetKind, bool> assetTypeFilter,
        bool loadAssetPayloads,
        bool shouldProbeFormatProfile)
    {
        int assetTableInf = unchecked((int)(dictBlock.AssetTable.Inf?.Value ?? 0));
        int layerTableInf = unchecked((int)(dictBlock.LayerTable.Inf?.Value ?? 0));

        var jspInfoAssetIds = new HashSet<uint>();
        var layers = new List<ArchiveLayerEntry>();

        foreach (var evilLayer in dictBlock.LayerTable.Headers)
        {
            var assetIds = evilLayer.AssetIds.ToList();

            if (evilLayer.Type == LayerType.JSPInfo)
            {
                foreach (uint id in assetIds)
                    jspInfoAssetIds.Add(id);
            }

            layers.Add(new ArchiveLayerEntry
            {
                Type = evilLayer.Type,
                AssetIds = assetIds,
                DebugValue = unchecked((int)(evilLayer.Debug?.Value ?? 0))
            });
        }

        var assets = new List<AssetRecord>();
        HashSet<uint> retainedAssetIds = assetTypeFilter != null || shouldProbeFormatProfile ? new HashSet<uint>() : null;
        List<FormatProfileProbeEntry> probeEntries = shouldProbeFormatProfile ? [] : null;
        Span<byte> dynaPrefix = stackalloc byte[12];
        long totalAllocatedBytes = 0;

        foreach (var evilHeader in dictBlock.AssetTable.Headers)
        {
            if (!TryGetStreamSliceOffset(evilHeader, dpakArchiveStart, dpakFileOffset, dpakDataLength, out long sliceFileOffset))
            {
                long relativeOffset = (long)evilHeader.Offset - dpakArchiveStart;
                throw new InvalidDataException($"Asset [{evilHeader.Id:X8}] payload slice ({relativeOffset}..{relativeOffset + evilHeader.Size}) is outside STRM/DPAK bounds ({dpakDataLength}).");
            }

            string rawTypeCode = DecodeFourCC((uint)evilHeader.Type);
            AssetType assetType = EvilHopExtensions.AssetTypeFromCode(rawTypeCode);
            AssetKind kind;
            string customCode = null;

            if (assetType == AssetType.Dynamic)
            {
                DynamicKind? dynamicKind = null;
                if (evilHeader.Size >= 12)
                {
                    stream.Position = sliceFileOffset;
                    stream.ReadExactly(dynaPrefix);
                    dynamicKind = ArchiveContainer.ResolveDynamicKind(dynaPrefix, platform);
                }

                kind = new AssetKind(AssetType.Dynamic, dynamicKind);
            }
            else if (assetType == AssetType.JSP && jspInfoAssetIds.Contains(evilHeader.Id))
            {
                kind = AssetKind.JspInfo;
            }
            else if (!assetType.IsKnownAssetType())
            {
                kind = new AssetKind(assetType);
                customCode = rawTypeCode;
            }
            else
            {
                kind = new AssetKind(assetType);
            }

            bool retain = assetTypeFilter == null
                || (assetType == AssetType.Dynamic && platform is null)
                || assetTypeFilter(kind);

            if (retain)
            {
                byte[] data = [];
                if (loadAssetPayloads)
                {
                    totalAllocatedBytes = AddAllocatedPayloadBytes(totalAllocatedBytes, evilHeader.Size, dpakDataLength, evilHeader.Id);
                    data = ReadStreamSlice(stream, sliceFileOffset, evilHeader.Size);
                }

                var record = CreateAssetRecord(evilHeader, kind, customCode, data, containerGame, platform);
                assets.Add(record);
                retainedAssetIds?.Add(evilHeader.Id);

                if (shouldProbeFormatProfile && data.Length > 0 && FormatProfileDetector.DependsOnBuild(kind))
                    probeEntries.Add(new FormatProfileProbeEntry(record, evilHeader, kind, customCode, sliceFileOffset));
            }
            else if (shouldProbeFormatProfile && evilHeader.Size > 0 && FormatProfileDetector.DependsOnBuild(kind))
            {
                probeEntries.Add(new FormatProfileProbeEntry(null, evilHeader, kind, customCode, sliceFileOffset));
            }
        }

        if (assetTypeFilter != null)
        {
            foreach (var layer in layers)
                layer.AssetIds.RemoveAll(id => !retainedAssetIds.Contains(id));
        }

        return (assets, layers, assetTableInf, layerTableInf, retainedAssetIds, probeEntries, totalAllocatedBytes);
    }

    private static (List<AssetRecord> Assets, List<ArchiveLayerEntry> Layers, int AssetTableInf, int LayerTableInf) MapDictionaryFromEvilHop(
        Dictionary dictBlock,
        AssetData assetData,
        GameVersion? containerGame,
        Platform? platform)
    {
        int assetTableInf = unchecked((int)(dictBlock.AssetTable.Inf?.Value ?? 0));
        int layerTableInf = unchecked((int)(dictBlock.LayerTable.Inf?.Value ?? 0));

        var jspInfoAssetIds = new HashSet<uint>();
        var layers = new List<ArchiveLayerEntry>();

        foreach (var evilLayer in dictBlock.LayerTable.Headers)
        {
            var assetIds = evilLayer.AssetIds.ToList();

            if (evilLayer.Type == LayerType.JSPInfo)
            {
                foreach (uint id in assetIds)
                    jspInfoAssetIds.Add(id);
            }

            layers.Add(new ArchiveLayerEntry
            {
                Type = evilLayer.Type,
                AssetIds = assetIds,
                DebugValue = unchecked((int)(evilLayer.Debug?.Value ?? 0))
            });
        }

        var assets = new List<AssetRecord>();
        long totalAllocatedBytes = 0;

        foreach (var evilHeader in dictBlock.AssetTable.Headers)
        {
            if (!assetData.TryGetBytes(evilHeader, out var slice))
            {
                long relativeOffset = (long)evilHeader.Offset - assetData.Start;
                throw new InvalidDataException($"Asset [{evilHeader.Id:X8}] payload slice ({relativeOffset}..{relativeOffset + evilHeader.Size}) is outside STRM/DPAK bounds ({assetData.Data.Length}).");
            }

            totalAllocatedBytes = AddAllocatedPayloadBytes(totalAllocatedBytes, slice.Length, assetData.Data.Length, evilHeader.Id);
            byte[] data = slice.IsEmpty ? [] : slice.ToArray();

            string rawTypeCode = DecodeFourCC((uint)evilHeader.Type);
            AssetType assetType = EvilHopExtensions.AssetTypeFromCode(rawTypeCode);
            AssetKind kind;
            string customCode = null;

            if (assetType == AssetType.Dynamic)
            {
                kind = new AssetKind(AssetType.Dynamic, ArchiveContainer.ResolveDynamicKind(data, platform));
            }
            else if (assetType == AssetType.JSP && jspInfoAssetIds.Contains(evilHeader.Id))
            {
                kind = AssetKind.JspInfo;
            }
            else if (!assetType.IsKnownAssetType())
            {
                kind = new AssetKind(assetType);
                customCode = rawTypeCode;
            }
            else
            {
                kind = new AssetKind(assetType);
            }

            assets.Add(new AssetRecord
            {
                AssetID = evilHeader.Id,
                AssetKind = kind,
                Flags = evilHeader.Flags,
                AssetName = evilHeader.Debug?.Name ?? "",
                AssetFileName = evilHeader.Debug?.FileName ?? "",
                Checksum = unchecked((int)(evilHeader.Debug?.Checksum ?? 0)),
                CustomAssetTypeCode = customCode,
                Data = data,
                Game = containerGame,
                Platform = platform,
                Alignment = evilHeader.Debug?.Alignment ?? 0,
                FileOffset = unchecked((int)evilHeader.Offset),
                FileSize = unchecked((int)evilHeader.Size),
                PlusValue = unchecked((int)evilHeader.Plus)
            });
        }

        return (assets, layers, assetTableInf, layerTableInf);
    }

    internal static bool IsArchiveCompatible(
        EvilHop.Archive evilArchive,
        GameVersion gameVersion,
        Platform? platform,
        FormatProfile expectedProfile = null)
    {
        if (evilArchive?.Serializer?.Profile == null)
            return false;

        if (evilArchive.Serializer.Profile.Game != gameVersion)
            return false;

        if (platform.HasValue && evilArchive.Serializer.Profile.Platform.HasValue &&
            evilArchive.Serializer.Profile.Platform.Value != platform.Value)
            return false;

        if (expectedProfile != null &&
            (evilArchive.Serializer.Profile with { Platform = expectedProfile.Platform }) != expectedProfile)
            return false;

        return true;
    }

    private static FormatProfile ResolveSaveProfile(
        FormatProfile containerProfile,
        FormatProfile archiveProfile,
        GameVersion gameVersion,
        Platform? platform)
    {
        var baseProfile = containerProfile ?? archiveProfile;
        if (baseProfile != null && baseProfile.Game == gameVersion)
            return platform.HasValue ? baseProfile with { Platform = platform.Value } : baseProfile;

        return platform.HasValue
            ? Serializer.Create(gameVersion, platform.Value).Profile
            : CreateSerializer(gameVersion).Profile;
    }

    private static EvilHop.Archive CreateSaveTimeArchive(
        EvilHop.Archive retainedArchive,
        Serializer serializer,
        ArchiveHipbMetadata hipb)
    {
        var template = EvilHop.Archive.Create(serializer);
        var freshPackage = template.Roots.OfType<Package>().First();
        var emptyDict = template.Roots.OfType<Dictionary>().First();
        var emptyStream = template.Roots.OfType<AssetStream>().First();

        var roots = new List<Block>(retainedArchive.Roots.Count + 1);
        bool hasPackage = false;
        bool hasDictionary = false;
        bool hasStream = false;
        bool hasHipb = false;

        foreach (var root in retainedArchive.Roots)
        {
            switch (root)
            {
                case Package:
                    if (!hasPackage)
                    {
                        roots.Add(freshPackage);
                        hasPackage = true;
                    }
                    break;
                case Dictionary:
                    if (!hasDictionary)
                    {
                        roots.Add(emptyDict);
                        hasDictionary = true;
                    }
                    break;
                case AssetStream:
                    if (!hasStream)
                    {
                        roots.Add(emptyStream);
                        hasStream = true;
                    }
                    break;
                case HIPB existingHipb:
                    if (!hasHipb)
                    {
                        roots.Add(CloneHipbBlock(serializer, existingHipb));
                        hasHipb = true;
                    }
                    break;
                default:
                    roots.Add(root);
                    break;
            }
        }

        if (!hasDictionary)
            roots.Add(emptyDict);
        if (!hasStream)
            roots.Add(emptyStream);
        if (!hasHipb && hipb != null)
            roots.Add(BuildHipbBlock(serializer, hipb, syncLayerNames: false));

        return new EvilHop.Archive(serializer, roots);
    }

    private static HIPB CloneHipbBlock(Serializer serializer, HIPB source)
    {
        var clone = serializer.CreateBlock<HIPB>();
        clone.Version = source.Version;
        clone.HasNoLayers = source.HasNoLayers;
        clone.Platform = source.Platform;
        clone.Game = source.Game;
        foreach (var (index, name) in source.LayerNames)
            clone.LayerNames[index] = name;
        return clone;
    }

    internal static AssetSession OpenAssets(EvilHop.Archive evilArchive, Platform? platform)
    {
        var resolvedPlatform = platform ?? evilArchive.Serializer.Profile.Platform ?? Platform.PlayStation2;
        return evilArchive.OpenAssets(resolvedPlatform);
    }

    internal static (EvilHop.Archive Archive, HIPB Hipb) EnsureHipbRoot(EvilHop.Archive evilArchive, ArchiveHipbMetadata hipb, bool syncLayerNames = true)
    {
        var existing = evilArchive.Roots.OfType<HIPB>().FirstOrDefault();
        if (existing != null)
            return (evilArchive, existing);

        var hipbBlock = BuildHipbBlock(evilArchive.Serializer, hipb ?? new ArchiveHipbMetadata(), syncLayerNames);
        var roots = evilArchive.Roots.ToList();
        roots.Add(hipbBlock);
        return (new EvilHop.Archive(evilArchive.Serializer, roots), hipbBlock);
    }

    internal static void ApplyPackageMetadata(Serializer serializer, Package packageBlock, ArchivePackageMetadata pack, GameVersion gameVersion)
    {
        packageBlock.Version ??= serializer.CreateBlock<PackageVersion>();
        packageBlock.Version.SubVersion = pack.SubVersion;
        packageBlock.Version.ClientVersion = pack.ClientVersion;
        packageBlock.Version.CompatVersion = pack.CompatVersion;

        packageBlock.Flags ??= serializer.CreateBlock<PackageFlags>();
        packageBlock.Flags.Flags = pack.Flags;

        packageBlock.Created ??= serializer.CreateBlock<PackageCreated>();
        packageBlock.Created.CreatedDate = DateTimeOffset.FromUnixTimeSeconds(pack.CreatedDate);
        packageBlock.Created.CreatedDateString = pack.CreatedDateString ?? "";

        packageBlock.Modified ??= serializer.CreateBlock<PackageModified>();
        packageBlock.Modified.ModifiedDate = DateTimeOffset.FromUnixTimeSeconds(pack.ModifiedDate);

        if (pack.Platform != null && gameVersion != GameVersion.N100F)
        {
            var plat = packageBlock.Platform ?? serializer.CreateBlock<PackagePlatform>();
            plat.PlatformId = pack.Platform.PlatformId ?? "";
            plat.PlatformName = pack.Platform.PlatformName;
            plat.Region = pack.Platform.Region ?? "";
            plat.Language = pack.Platform.Language ?? "";
            plat.GameName = pack.Platform.GameName ?? "";
            packageBlock.Platform = plat;
        }
        else
        {
            packageBlock.Platform = null;
        }
    }

    private static void ApplyHipbMetadata(HIPB block, ArchiveHipbMetadata hipb, bool syncLayerNames)
    {
        block.Version = (uint)ArchiveHipbMetadata.CurrentVersion;
        block.HasNoLayers = unchecked((uint)hipb.HasNoLayers);
        block.Platform = MapHipbPlatformToEvilHop(hipb.ScoobyPlatform);
        block.Game = MapHipbGameToEvilHop(hipb.IncrediblesGame);

        if (syncLayerNames)
        {
            block.LayerNames.Clear();
            if (hipb.LayerNames != null)
            {
                foreach (var (index, name) in hipb.LayerNames)
                    block.LayerNames[index] = name;
            }
        }
    }

    internal static (bool LayersRecreated, bool HasDuplicateListings) SyncSessionLayersAndAssets(
        AssetSession assetSession,
        List<ArchiveLayerEntry> layers,
        Dictionary<uint, AssetRecord> assetDictionary,
        Dictionary<uint, AssetHost> hostById,
        List<(EvilHop.Assets.Asset Asset, uint OriginalChecksum)> reusedHostAssets,
        GameVersion gameVersion,
        Platform resolvedPlatform)
    {
        // Reconcile layer count and types if needed.
        bool layersMatch = assetSession.Layers.Count == layers.Count;
        if (layersMatch)
        {
            for (int i = 0; i < layers.Count; i++)
            {
                if (assetSession.Layers[i].Type != layers[i].Type)
                {
                    layersMatch = false;
                    break;
                }
            }
        }

        if (!layersMatch)
        {
            while (assetSession.Layers.Count > 0)
                assetSession.RemoveLayer(assetSession.Layers[assetSession.Layers.Count - 1]);

            for (int i = 0; i < layers.Count; i++)
            {
                var created = assetSession.InsertLayer(i, layers[i].Type);
                created.DebugValue = unchecked((uint)layers[i].DebugValue);
            }
        }
        else
        {
            for (int i = 0; i < layers.Count; i++)
                assetSession.Layers[i].DebugValue = unchecked((uint)layers[i].DebugValue);
        }

        var addedAssetIds = new HashSet<uint>();
        var usedEvilAssets = new HashSet<EvilHop.Assets.Asset>(ReferenceEqualityComparer.Instance);
        bool hasDuplicateListings = false;

        for (int i = 0; i < layers.Count; i++)
        {
            var evilLayer = assetSession.Layers[i];
            var targetAssets = new List<EvilHop.Assets.Asset>(layers[i].AssetIds.Count);

            foreach (uint assetId in layers[i].AssetIds)
            {
                if (!addedAssetIds.Add(assetId))
                {
                    hasDuplicateListings = true;
                    continue;
                }

                targetAssets.Add(PrepareSessionAsset(
                    assetId,
                    assetDictionary,
                    hostById,
                    usedEvilAssets,
                    reusedHostAssets,
                    gameVersion,
                    resolvedPlatform));
            }

            if (layersMatch && evilLayer.Assets.Count == targetAssets.Count)
            {
                bool rebuildLayer = false;
                for (int slot = 0; slot < targetAssets.Count; slot++)
                {
                    var existing = evilLayer.Assets[slot];
                    var replacement = targetAssets[slot];

                    if (ReferenceEquals(existing, replacement))
                        continue;

                    if (ReferenceEquals(replacement.Layer, evilLayer))
                    {
                        rebuildLayer = true;
                        break;
                    }

                    replacement.Layer?.Remove(replacement);

                    try
                    {
                        evilLayer.Replace(existing, replacement);
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
                    {
                        rebuildLayer = true;
                        break;
                    }
                }

                if (!rebuildLayer)
                    continue;
            }

            RebuildSessionLayer(evilLayer, targetAssets);
        }

        return (!layersMatch, hasDuplicateListings);
    }

    private static EvilHop.Assets.Asset PrepareSessionAsset(
        uint assetId,
        Dictionary<uint, AssetRecord> assetDictionary,
        Dictionary<uint, AssetHost> hostById,
        HashSet<EvilHop.Assets.Asset> usedEvilAssets,
        List<(EvilHop.Assets.Asset Asset, uint OriginalChecksum)> reusedHostAssets,
        GameVersion gameVersion,
        Platform resolvedPlatform)
    {
        AssetHost host = null;
        bool hasHost = hostById != null && hostById.TryGetValue(assetId, out host);

        if (hasHost &&
            host.TryGetBackingEvilHopAsset(out var backingEvilAsset) &&
            usedEvilAssets.Add(backingEvilAsset))
        {
            uint originalChecksum = unchecked((uint)host.Checksum);
            reusedHostAssets.Add((backingEvilAsset, originalChecksum));
            var hostAssetId = new AssetId(host.AssetID);
            backingEvilAsset.Id = hostAssetId;
            backingEvilAsset.Name = host.AssetName ?? "";
            backingEvilAsset.FileName = host.AssetFileName ?? "";
            backingEvilAsset.Physical.Flags = host.Flags;
            backingEvilAsset.Physical.Checksum = originalChecksum;
            backingEvilAsset.Physical.Alignment = host.Alignment;
            EvilHopSelfIdSync.Sync(backingEvilAsset, hostAssetId, preserveExistingSpecialIds: true);
            EvilHopEffectDynamicSync.SyncPolymorphicDiscriminators(backingEvilAsset);
            return backingEvilAsset;
        }

        var record = assetDictionary[assetId];
        byte[] payload = record.Data;
        if (payload == null && hasHost && host.TryGetBackingEvilHopAsset(out var backingAsset))
        {
            var prevId = backingAsset.Id;
            var prevName = backingAsset.Name;
            var prevFileName = backingAsset.FileName;
            var prevFlags = backingAsset.Physical.Flags;
            var prevChecksum = backingAsset.Physical.Checksum;
            var prevAlignment = backingAsset.Physical.Alignment;
            var prevSelfIds = EvilHopSelfIdSync.Capture(backingAsset);
            try
            {
                payload = host.ToAssetRecord(gameVersion, resolvedPlatform).Data;
            }
            finally
            {
                backingAsset.Id = prevId;
                backingAsset.Name = prevName;
                backingAsset.FileName = prevFileName;
                backingAsset.Physical.Flags = prevFlags;
                backingAsset.Physical.Checksum = prevChecksum;
                backingAsset.Physical.Alignment = prevAlignment;
                EvilHopSelfIdSync.Restore(backingAsset, prevSelfIds);
            }
        }

        var evilType = (AssetType)EncodeFourCC(record.GetAssetTypeCode());
        var emptyAsset = new EmptyAsset(evilType)
        {
            Id = new AssetId(record.AssetID),
            Name = record.AssetName ?? "",
            FileName = record.AssetFileName ?? ""
        };
        emptyAsset.Physical.Flags = record.Flags;
        emptyAsset.Physical.Checksum = unchecked((uint)record.Checksum);
        emptyAsset.Physical.Alignment = record.Alignment;
        emptyAsset.SetUnparsedTail(payload ?? []);
        return emptyAsset;
    }

    private static void RebuildSessionLayer(EvilHop.Assets.Layer evilLayer, List<EvilHop.Assets.Asset> targetAssets)
    {
        while (evilLayer.Assets.Count > 0)
            evilLayer.Remove(evilLayer.Assets[evilLayer.Assets.Count - 1]);

        foreach (var evilAsset in targetAssets)
        {
            evilAsset.Layer?.Remove(evilAsset);
            evilLayer.Add(evilAsset);
        }
    }

    private static void RestoreDuplicateLayerListings(
        EvilHop.Archive evilArchive,
        Package packageBlock,
        Dictionary dictBlock,
        List<ArchiveLayerEntry> layers,
        Platform? platform)
    {
        long oldDataStart = evilArchive.MeasureAssetData().Start;

        var evilLayerHeaders = dictBlock.LayerTable.Headers.ToList();
        for (int i = 0; i < layers.Count && i < evilLayerHeaders.Count; i++)
        {
            var layerIds = layers[i].AssetIds.ToList();
            evilLayerHeaders[i].AssetIds = layerIds;
            evilLayerHeaders[i].AssetCount = (uint)layerIds.Count;
        }

        var streamData = evilArchive.Roots.OfType<AssetStream>().FirstOrDefault()?.Data;
        long newDataStart;
        if (streamData != null && streamData.PaddingAmount.HasValue)
        {
            long unadjustedNewDataStart = evilArchive.MeasureAssetData().Start;
            long prePaddingPos = unadjustedNewDataStart - streamData.PaddingAmount.Value;
            var resolvedPlatform = platform ?? evilArchive.Serializer.Profile.Platform ?? Platform.PlayStation2;
            int dataAlignment = resolvedPlatform == Platform.GameCube ? 0x20 : 0x800;
            uint newPaddingAmount = (uint)((dataAlignment - (prePaddingPos % dataAlignment)) % dataAlignment);

            byte padByte = streamData.Padding is { Length: > 0 } ? streamData.Padding[0] : (byte)0x33;
            byte[] newPadding = new byte[newPaddingAmount];
            Array.Fill(newPadding, padByte);

            streamData.PaddingAmount = newPaddingAmount;
            streamData.Padding = newPadding;
            newDataStart = prePaddingPos + newPaddingAmount;
        }
        else
        {
            newDataStart = evilArchive.MeasureAssetData().Start;
        }

        long offsetDelta = newDataStart - oldDataStart;
        if (offsetDelta != 0)
        {
            foreach (var header in dictBlock.AssetTable.Headers)
            {
                if (header.Size > 0)
                    header.Offset = checked((uint)(header.Offset + offsetDelta));
            }
        }

        var headerById = new Dictionary<uint, AssetHeader>();
        foreach (var header in dictBlock.AssetTable.Headers)
            headerById[header.Id] = header;

        uint maxLayerSize = 0;
        foreach (var evilLayerHeader in evilLayerHeaders)
        {
            ulong layerSize = 0;
            foreach (uint id in evilLayerHeader.AssetIds)
            {
                if (headerById.TryGetValue(id, out var header))
                    layerSize += (ulong)header.Size + header.Plus;
            }

            if (layerSize > maxLayerSize)
                maxLayerSize = checked((uint)layerSize);
        }

        packageBlock.Counts.MaxLayerSize = maxLayerSize;
    }

    private static void StripStreamDataPaddingField(EvilHop.Archive evilArchive, Dictionary dictBlock)
    {
        var streamData = evilArchive.Roots.OfType<AssetStream>().FirstOrDefault()?.Data;
        if (streamData == null || (!streamData.PaddingAmount.HasValue && (streamData.Padding == null || streamData.Padding.Length == 0)))
            return;

        long oldDataStart = evilArchive.MeasureAssetData().Start;
        streamData.PaddingAmount = null;
        streamData.Padding = [];
        long newDataStart = evilArchive.MeasureAssetData().Start;

        long offsetDelta = newDataStart - oldDataStart;
        if (offsetDelta != 0)
        {
            foreach (var header in dictBlock.AssetTable.Headers)
            {
                if (header.Size > 0)
                    header.Offset = checked((uint)(header.Offset + offsetDelta));
            }
        }
    }

    private static void UpdateContainerFromCommittedBlocks(
        ArchiveContainer container,
        Package packageBlock,
        Dictionary dictBlock,
        Dictionary<uint, int> assetIndexById)
    {
        container.Package = (container.Package ?? new ArchivePackageMetadata()) with
        {
            AssetCount = packageBlock.Counts.AssetCount,
            LayerCount = packageBlock.Counts.LayerCount,
            MaxAssetSize = packageBlock.Counts.MaxAssetSize,
            MaxLayerSize = packageBlock.Counts.MaxLayerSize,
            MaxXFormAssetSize = packageBlock.Counts.MaxXFormAssetSize
        };

        foreach (var header in dictBlock.AssetTable.Headers)
        {
            if (assetIndexById.TryGetValue(header.Id, out int idx))
            {
                if (header.Debug != null)
                    header.Debug.Checksum = unchecked((uint)container.Assets[idx].Checksum);

                container.Assets[idx] = container.Assets[idx] with
                {
                    FileOffset = unchecked((int)header.Offset),
                    FileSize = unchecked((int)header.Size),
                    PlusValue = unchecked((int)header.Plus),
                    Alignment = header.Debug?.Alignment ?? container.Assets[idx].Alignment
                };
            }
        }
    }

    private static HIPB BuildHipbBlock(Serializer serializer, ArchiveHipbMetadata hipb, bool syncLayerNames = true)
    {
        var block = serializer.CreateBlock<HIPB>();
        ApplyHipbMetadata(block, hipb, syncLayerNames: syncLayerNames);
        return block;
    }

    private static string DecodeFourCC(uint raw) => new([
        (char)((raw >> 24) & 0xFF),
        (char)((raw >> 16) & 0xFF),
        (char)((raw >> 8) & 0xFF),
        (char)(raw & 0xFF)
    ]);

    private static uint EncodeFourCC(string code) =>
        ((uint)(byte)code[0] << 24) |
        ((uint)(byte)code[1] << 16) |
        ((uint)(byte)code[2] << 8) |
        (byte)code[3];

    private static Platform? MapHipbPlatformFromEvilHop(HIPBPlatform platform) => platform switch
    {
        HIPBPlatform.PlayStation2 => Platform.PlayStation2,
        HIPBPlatform.GameCube => Platform.GameCube,
        HIPBPlatform.Xbox => Platform.Xbox,
        _ => null
    };

    private static HIPBPlatform MapHipbPlatformToEvilHop(Platform? platform) => platform switch
    {
        Platform.PlayStation2 => HIPBPlatform.PlayStation2,
        Platform.GameCube => HIPBPlatform.GameCube,
        Platform.Xbox => HIPBPlatform.Xbox,
        _ => HIPBPlatform.Unknown
    };

    private static GameVersion? MapHipbGameFromEvilHop(HIPBGame game) => game switch
    {
        HIPBGame.N100F => GameVersion.N100F,
        HIPBGame.BFBB => GameVersion.BFBB,
        HIPBGame.Incredibles => GameVersion.Incredibles,
        HIPBGame.ROTU => GameVersion.ROTU,
        HIPBGame.Ratatouille => GameVersion.Ratatouille,
        _ => null
    };

    private static HIPBGame MapHipbGameToEvilHop(GameVersion? game) => game switch
    {
        GameVersion.N100F => HIPBGame.N100F,
        GameVersion.BFBB => HIPBGame.BFBB,
        GameVersion.Incredibles or GameVersion.TSSM => HIPBGame.Incredibles,
        GameVersion.ROTU => HIPBGame.ROTU,
        GameVersion.Ratatouille => HIPBGame.Ratatouille,
        _ => HIPBGame.Unknown
    };

    private const string FormatProfileIniPrefix = "FormatProfile.";

    private static readonly (string Name, Func<FormatProfile, bool> Get, Func<FormatProfile, bool, FormatProfile> Set)[] FormatProfileBoolProperties =
    [
        (nameof(FormatProfile.StreamDataHasPaddingField), p => p.StreamDataHasPaddingField, (p, v) => p with { StreamDataHasPaddingField = v }),
        (nameof(FormatProfile.EntityHasPadding), p => p.EntityHasPadding, (p, v) => p with { EntityHasPadding = v }),
        (nameof(FormatProfile.EntityHasExtendedFields), p => p.EntityHasExtendedFields, (p, v) => p with { EntityHasExtendedFields = v }),
        (nameof(FormatProfile.PickupTypesHasPulseFields), p => p.PickupTypesHasPulseFields, (p, v) => p with { PickupTypesHasPulseFields = v }),
        (nameof(FormatProfile.LinkHasExtendedFields), p => p.LinkHasExtendedFields, (p, v) => p with { LinkHasExtendedFields = v }),
        (nameof(FormatProfile.TriggerHasDirectionAndFlags), p => p.TriggerHasDirectionAndFlags, (p, v) => p with { TriggerHasDirectionAndFlags = v }),
        (nameof(FormatProfile.CameraHasExtendedFields), p => p.CameraHasExtendedFields, (p, v) => p with { CameraHasExtendedFields = v }),
        (nameof(FormatProfile.AnimationTableHasStateSpeed), p => p.AnimationTableHasStateSpeed, (p, v) => p with { AnimationTableHasStateSpeed = v }),
        (nameof(FormatProfile.EnvironmentHasExtendedFields), p => p.EnvironmentHasExtendedFields, (p, v) => p with { EnvironmentHasExtendedFields = v }),
        (nameof(FormatProfile.NPCHasExtendedFields), p => p.NPCHasExtendedFields, (p, v) => p with { NPCHasExtendedFields = v }),
        (nameof(FormatProfile.SurfaceHasDamageFields), p => p.SurfaceHasDamageFields, (p, v) => p with { SurfaceHasDamageFields = v }),
        (nameof(FormatProfile.VillainHasTaskWidgetSecondId), p => p.VillainHasTaskWidgetSecondId, (p, v) => p with { VillainHasTaskWidgetSecondId = v }),
        (nameof(FormatProfile.TimerHasRandomRange), p => p.TimerHasRandomRange, (p, v) => p with { TimerHasRandomRange = v }),
        (nameof(FormatProfile.DestructibleObjectHasSwapEffects), p => p.DestructibleObjectHasSwapEffects, (p, v) => p with { DestructibleObjectHasSwapEffects = v }),
        (nameof(FormatProfile.BoulderHasSoundFalloff), p => p.BoulderHasSoundFalloff, (p, v) => p with { BoulderHasSoundFalloff = v }),
        (nameof(FormatProfile.ShrapnelHasExtendedFragFields), p => p.ShrapnelHasExtendedFragFields, (p, v) => p with { ShrapnelHasExtendedFragFields = v }),
        (nameof(FormatProfile.ShrapnelSoundHasExtendedFields), p => p.ShrapnelSoundHasExtendedFields, (p, v) => p with { ShrapnelSoundHasExtendedFields = v }),
        (nameof(FormatProfile.ShrapnelProjectileHasIntermediateFields), p => p.ShrapnelProjectileHasIntermediateFields, (p, v) => p with { ShrapnelProjectileHasIntermediateFields = v }),
        (nameof(FormatProfile.UIHasForceAlphaWrite), p => p.UIHasForceAlphaWrite, (p, v) => p with { UIHasForceAlphaWrite = v }),
        (nameof(FormatProfile.FlameEmitterHasSound), p => p.FlameEmitterHasSound, (p, v) => p with { FlameEmitterHasSound = v }),
    ];

    private static readonly Dictionary<string, Func<FormatProfile, bool, FormatProfile>> FormatProfileBoolSetters =
        FormatProfileBoolProperties.ToDictionary(entry => entry.Name, entry => entry.Set, StringComparer.Ordinal);

    private static FormatProfile GetRetailDefaultProfile(GameVersion game, Platform? platform) =>
        platform.HasValue
            ? Serializer.Create(game, platform.Value).Profile
            : CreateSerializer(game).Profile;

    private static void WriteFormatProfileOverrides(
        StreamWriter iniWriter,
        FormatProfile formatProfile,
        GameVersion game,
        Platform? platform)
    {
        if (formatProfile == null || formatProfile.Game != game)
            return;

        FormatProfile defaultProfile = GetRetailDefaultProfile(game, platform);
        if (formatProfile.PlatformFieldOrder != defaultProfile.PlatformFieldOrder)
            iniWriter.WriteLine($"{FormatProfileIniPrefix}{nameof(FormatProfile.PlatformFieldOrder)}={formatProfile.PlatformFieldOrder}");

        foreach (var (name, get, _) in FormatProfileBoolProperties)
        {
            bool actualValue = get(formatProfile);
            if (actualValue != get(defaultProfile))
                iniWriter.WriteLine($"{FormatProfileIniPrefix}{name}={actualValue}");
        }
    }

    private static FormatProfile ResolveIniFormatProfile(
        GameVersion? game,
        Platform? platform,
        Dictionary<string, string> overrides,
        string iniFileName,
        Action<ArchiveDiagnostic> reportDiagnostic)
    {
        if (overrides.Count == 0)
            return null;

        if (!game.HasValue)
        {
            reportDiagnostic(new ArchiveDiagnostic(
                "INI_INVALID_FORMAT_PROFILE",
                "FormatProfile overrides were specified, but Game was not found in INI file.",
                FileName: iniFileName));
            return null;
        }

        FormatProfile profile = GetRetailDefaultProfile(game.Value, platform);
        int appliedCount = 0;

        foreach (var (key, value) in overrides)
        {
            if (string.Equals(key, nameof(FormatProfile.PlatformFieldOrder), StringComparison.Ordinal))
            {
                if (Enum.TryParse<PlatformFieldOrder>(value, ignoreCase: true, out var order) && Enum.IsDefined(order))
                {
                    profile = profile with { PlatformFieldOrder = order };
                    appliedCount++;
                }
                else
                {
                    reportDiagnostic(new ArchiveDiagnostic(
                        "INI_INVALID_FORMAT_PROFILE",
                        $"Invalid value '{value}' for {FormatProfileIniPrefix}{key}.",
                        FileName: iniFileName));
                }

                continue;
            }

            if (FormatProfileBoolSetters.TryGetValue(key, out var setter))
            {
                if (bool.TryParse(value, out bool boolValue))
                {
                    profile = setter(profile, boolValue);
                    appliedCount++;
                }
                else
                {
                    reportDiagnostic(new ArchiveDiagnostic(
                        "INI_INVALID_FORMAT_PROFILE",
                        $"Invalid boolean value '{value}' for {FormatProfileIniPrefix}{key}.",
                        FileName: iniFileName));
                }

                continue;
            }

            reportDiagnostic(new ArchiveDiagnostic(
                "INI_UNKNOWN_FORMAT_PROFILE_KEY",
                $"Unknown FormatProfile property '{key}' in INI file.",
                FileName: iniFileName));
        }

        return appliedCount > 0 ? profile : null;
    }

    private static string FormatIniGame(GameVersion game) => game switch
    {
        GameVersion.N100F => "Scooby",
        GameVersion.BFBB => "BFBB",
        GameVersion.Incredibles => "Incredibles",
        GameVersion.TSSM => "TSSM",
        GameVersion.ROTU => "ROTU",
        GameVersion.Ratatouille => "RatProto",
        _ => throw new InvalidOperationException("Unknown game")
    };

    private static GameVersion ParseIniGame(string value) => value switch
    {
        "Scooby" or "N100F" => GameVersion.N100F,
        "BFBB" => GameVersion.BFBB,
        "Incredibles" => GameVersion.Incredibles,
        "TSSM" => GameVersion.TSSM,
        "ROTU" => GameVersion.ROTU,
        "RatProto" or "Ratatouille" => GameVersion.Ratatouille,
        _ => throw new InvalidDataException("Unknown game: " + value)
    };

    private static string FormatIniLayerTypeName(LayerType layerType) => layerType switch
    {
        LayerType.Default => "DEFAULT",
        LayerType.Texture => "TEXTURE",
        LayerType.TextureStream => "TEXTURE_STRM",
        LayerType.BSP => "BSP",
        LayerType.Model => "MODEL",
        LayerType.Animation => "ANIMATION",
        LayerType.VRAM => "VRAM",
        LayerType.SRAM => "SRAM",
        LayerType.SoundTable => "SNDTOC",
        LayerType.Cutscene => "CUTSCENE",
        LayerType.CutsceneTable => "CUTSCENETOC",
        LayerType.JSPInfo => "JSPINFO",
        _ => layerType.ToString().ToUpperInvariant()
    };

    private static string GetIniAssetTypeName(AssetRecord record)
    {
        if (!record.AssetKind.IsDynamic && !record.AssetKind.IsJspInfo && !record.AssetType.IsKnownAssetType())
            return "Custom";

        return LegacyAssetNameTable.GetLegacyName(record.AssetKind);
    }

    private static string GetIniValue(string line)
    {
        int separator = line.IndexOf('=');
        if (separator < 0)
            throw new InvalidDataException($"Invalid INI line: {line}");
        return line[(separator + 1)..];
    }

    private static void AddIniAsset(string[] parts, GameVersion? game, List<AssetRecord> assets, List<uint> assetIDlist)
    {
        uint assetID = Convert.ToUInt32(parts[0], 16);
        string assetTypeName = parts[1];
        var flags = (AssetFlags)unchecked((uint)Convert.ToInt32(parts[2]));
        int align = Convert.ToInt32(parts[3]);
        string assetName = parts[4];
        string assetFileName = parts[5];
        int checksum = Convert.ToInt32(parts[6], 16);

        assetIDlist.Add(assetID);

        AssetKind kind;
        string customCode = null;

        if (assetTypeName == "Custom")
        {
            if (parts.Length < 8)
                throw new InvalidDataException("Custom asset type code is missing from the INI file.");
            customCode = new string(Array.ConvertAll(Convert.FromHexString(parts[7]), b => (char)b));
            kind = new AssetKind(EvilHopExtensions.AssetTypeFromCode(customCode));
        }
        else if (assetTypeName == "CustomDyna")
        {
            kind = new AssetKind(AssetType.Dynamic);
        }
        else if (LegacyAssetNameTable.TryParse(assetTypeName, out var parsedKind))
        {
            kind = parsedKind;
        }
        else if (EvilHopExtensions.TryAssetTypeFromCode(assetTypeName, out var codeType))
        {
            kind = new AssetKind(codeType);
            if (!codeType.IsKnownAssetType())
                customCode = assetTypeName;
        }
        else
        {
            throw new InvalidDataException($"Unknown asset type in INI file: {assetTypeName}");
        }

        var record = new AssetRecord
        {
            AssetID = assetID,
            AssetKind = kind,
            Flags = flags,
            AssetName = assetName,
            AssetFileName = assetFileName,
            Checksum = checksum,
            CustomAssetTypeCode = customCode,
            Alignment = align,
            Game = game
        };

        if (assetTypeName == "Custom")
            record.GetAssetTypeCode();

        assets.Add(record);
    }

    private static void ExtractAssetsToFolders(List<AssetRecord> assets, string unpackFolder, bool multiFolder)
    {
        if (assets.Count == 0)
            return;

        if (!multiFolder)
        {
            var filesDir = ExportPathSanitizer.ConfinedBaseDirectory.Create(Path.Combine(unpackFolder, "files"));
            Directory.CreateDirectory(filesDir.FullPath);
            var usedFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var record in assets)
            {
                string assetFileName = $"[{record.AssetID:X8}] {record.AssetName}";
                string destinationPath = ExportPathSanitizer.CombineSafeUniquePath(in filesDir, assetFileName, usedFileNames);
                File.WriteAllBytes(destinationPath, record.Data ?? []);
            }

            return;
        }

        var unpackBaseDir = ExportPathSanitizer.ConfinedBaseDirectory.Create(unpackFolder);
        var folderCache = new Dictionary<string, (ExportPathSanitizer.ConfinedBaseDirectory Dir, HashSet<string> UsedFileNames)>(StringComparer.Ordinal);
        var usedFileNamesByDir = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var record in assets)
        {
            string typeName = GetIniAssetTypeName(record);
            if (!folderCache.TryGetValue(typeName, out var folderEntry))
            {
                string directoryToUnpack = ExportPathSanitizer.CombineSafePath(in unpackBaseDir, typeName);
                var confinedDir = ExportPathSanitizer.ConfinedBaseDirectory.FromCanonicalFullPath(directoryToUnpack);

                if (!usedFileNamesByDir.TryGetValue(confinedDir.FullPath, out var usedFileNames))
                {
                    Directory.CreateDirectory(confinedDir.FullPath);
                    usedFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    usedFileNamesByDir[confinedDir.FullPath] = usedFileNames;
                }

                folderEntry = (confinedDir, usedFileNames);
                folderCache[typeName] = folderEntry;
            }

            string assetFileName = $"[{record.AssetID:X8}] {record.AssetName}";
            string destinationPath = ExportPathSanitizer.CombineSafeUniquePath(in folderEntry.Dir, assetFileName, folderEntry.UsedFileNames);
            File.WriteAllBytes(destinationPath, record.Data ?? []);
        }
    }

    internal sealed class StreamSkippingSerializer : Serializer
    {
        private readonly Serializer blockFactory;

        public bool HasStreamData { get; private set; }
        public long StreamDataFileOffset { get; private set; }
        public long StreamDataLength { get; private set; }

        public StreamSkippingSerializer(FormatProfile profile) : base(profile)
        {
            blockFactory = Create(profile);
            RegisterBlock(
                () => blockFactory.CreateBlock<StreamData>(),
                ReadStreamDataHeaderOnly,
                WriteStreamData);
        }

        private void ReadStreamDataHeaderOnly(EndianReader reader, StreamData block, uint size)
        {
            if (!Profile.StreamDataHasPaddingField || size < sizeof(uint))
            {
                block.PaddingAmount = null;
                block.Padding = [];
                StreamDataFileOffset = reader.BaseStream.Position;
                StreamDataLength = size;
                HasStreamData = true;
                if (size > 0)
                    reader.SkipBytes(size);
                block.Data = [];
                return;
            }

            uint paddingAmount = reader.ReadUInt32();
            block.PaddingAmount = paddingAmount;
            uint remaining = size - sizeof(uint);
            if (paddingAmount > remaining)
            {
                if (remaining > 0)
                    reader.SkipBytes(remaining);
                block.Padding = [];
                StreamDataFileOffset = reader.BaseStream.Position;
                StreamDataLength = 0;
                HasStreamData = true;
                block.Data = [];
                return;
            }

            if (paddingAmount > 0)
                reader.SkipBytes(paddingAmount);
            block.Padding = [];
            StreamDataFileOffset = reader.BaseStream.Position;
            StreamDataLength = remaining - paddingAmount;
            HasStreamData = true;
            if (StreamDataLength > 0)
                reader.SkipBytes(StreamDataLength);
            block.Data = [];
        }
    }

    internal sealed class NonClosingStream(Stream inner) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => inner.CanWrite;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => inner.Read(buffer);
        public override int ReadByte() => inner.ReadByte();
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => inner.SetLength(value);
        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
        public override void Write(ReadOnlySpan<byte> buffer) => inner.Write(buffer);
        public override void WriteByte(byte value) => inner.WriteByte(value);
        public override void CopyTo(Stream destination, int bufferSize) => inner.CopyTo(destination, bufferSize);
        protected override void Dispose(bool disposing) { }
    }
}
