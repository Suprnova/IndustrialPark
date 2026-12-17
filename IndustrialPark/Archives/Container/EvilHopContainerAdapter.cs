using EvilHop;
using EvilHop.Blocks;
using EvilHop.Serialization;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace IndustrialPark.Archives.Container;

public sealed class EvilHopContainerAdapter : IArchiveContainerAdapter
{
    private const byte PaddingByte = 0x33;

    private static readonly byte[] PaddingBuffer = CreatePaddingBuffer();

    private static byte[] CreatePaddingBuffer()
    {
        byte[] buffer = new byte[0x800];
        Array.Fill(buffer, PaddingByte);
        return buffer;
    }

    public ArchiveContainer Load(string path, GameVersion? knownGame = null, Func<GameVersion?> resolveAmbiguousGame = null)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Load(stream, knownGame, resolveAmbiguousGame);
    }

    public ArchiveContainer Load(Stream stream, GameVersion? knownGame = null, Func<GameVersion?> resolveAmbiguousGame = null)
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

    private ArchiveContainer LoadSeekable(Stream stream, GameVersion? knownGame, Func<GameVersion?> resolveAmbiguousGame)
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
                while (resolvedGame is null)
                    resolvedGame = resolveAmbiguousGame();
            }
            else
            {
                isUnresolvedAmbiguous = true;
            }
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

        var pack = MapPackageFromEvilHop(packageBlock);
        var effectiveGameVersion = resolvedGame ?? serializer.Profile.Game;
        GameVersion? containerGame = isUnresolvedAmbiguous ? null : effectiveGameVersion;
        var platform = ResolveReadPlatform(serializer.Profile.Platform, pack, hipb, effectiveGameVersion);

        long dpakDataStart = FindDpakDataStartOffset(stream, startPosition, streamBlock.Data);
        var (assets, layers, assetTableInf, layerTableInf) = MapDictionaryFromEvilHop(
            dictBlock,
            streamBlock.Data,
            dpakDataStart,
            effectiveGameVersion,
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
            layerTableInf);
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
        var serializer = CreateSerializer(gameVersion);

        container.Assets.Sort((a, b) => a.AssetID.CompareTo(b.AssetID));

        var assetDictionary = new Dictionary<uint, AssetRecord>(container.Assets.Count);
        var assetIndexById = new Dictionary<uint, int>(container.Assets.Count);
        for (int i = 0; i < container.Assets.Count; i++)
        {
            var record = container.Assets[i];
            assetDictionary[record.AssetID] = record;
            assetIndexById[record.AssetID] = i;
        }

        // Validate and sort layer asset lists before writing any stream data.
        foreach (var layer in container.Layers)
        {
            bool isSRAM = layer.Type == LayerType.SRAM;

            var sorted = layer.AssetIds
                .OrderBy(u => ArchiveAssetOrdering.GetCompareValue(assetDictionary[u], gameVersion))
                .ToList();

            if (platform == Platform.PlayStation2 && isSRAM)
            {
                sorted = sorted
                    .GroupBy(u => assetDictionary[u].AssetKind)
                    .SelectMany(g => g.OrderBy(id => id))
                    .ToList();
            }

            layer.AssetIds.Clear();
            layer.AssetIds.AddRange(sorted);
        }

        container.Package = (container.Package ?? new ArchivePackageMetadata()) with
        {
            AssetCount = (uint)container.Assets.Count,
            LayerCount = (uint)container.Layers.Count,
            MaxAssetSize = 0,
            MaxLayerSize = 0,
            MaxXFormAssetSize = 0
        };

        var hipaBlock = serializer.CreateBlock<HIPA>();
        var packageBlock = BuildPackageBlock(serializer, container.Package, gameVersion);
        var (dictBlock, evilHeadersById) = BuildDictionaryBlock(serializer, container);

        // Measure the exact serialized length of HIPA + PACK + DICT so DPAK padding and asset offsets are exact.
        long preStrmLength;
        using (var measureStream = new MemoryStream())
        {
            serializer.Write(measureStream, [hipaBlock, packageBlock, dictBlock]);
            preStrmLength = measureStream.ToArray().Length;
        }

        // STRM header (8) + DHDR block (12) + DPAK header (8) = 28 bytes before DPAK's paddingAmount field.
        int firstPaddingPosition = checked((int)(preStrmLength + 8 + 12 + 8));
        int finalAlignment = platform == Platform.GameCube ? 0x20 : 0x800;
        int firstPadding = (finalAlignment - (firstPaddingPosition + 4) % finalAlignment) % finalAlignment;
        long dpakDataStart = firstPaddingPosition + 4 + firstPadding;

        byte[] streamPayloadBytes = BuildStreamPayloadAndPopulateOffsets(
            container,
            assetDictionary,
            assetIndexById,
            evilHeadersById,
            gameVersion,
            platform,
            dpakDataStart,
            finalAlignment);

        var assetStreamBlock = serializer.CreateBlock<AssetStream>();
        var streamHeaderBlock = serializer.CreateBlock<StreamHeader>();
        streamHeaderBlock.Value = unchecked((uint)-1);
        assetStreamBlock.Header = streamHeaderBlock;

        var streamDataBlock = serializer.CreateBlock<StreamData>();
        streamDataBlock.PaddingAmount = (uint)firstPadding;
        byte[] firstPaddingBytes = new byte[firstPadding];
        Array.Fill(firstPaddingBytes, PaddingByte);
        streamDataBlock.Padding = firstPaddingBytes;
        streamDataBlock.Data = streamPayloadBytes;
        assetStreamBlock.Data = streamDataBlock;

        var roots = new List<Block>(5)
        {
            hipaBlock,
            packageBlock,
            dictBlock,
            assetStreamBlock
        };

        if (includeHipb && container.Hipb != null)
            roots.Add(BuildHipbBlock(serializer, container.Hipb));

        var evilArchive = new EvilHop.Archive(serializer, roots);
        using var nonClosing = new NonClosingStream(stream);
        evilArchive.Save(nonClosing);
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

        string[] lines = File.ReadAllLines(iniPath);
        const char sep = ';';

        foreach (string line in lines)
        {
            if (line.StartsWith("Game="))
            {
                game = ParseIniGame(GetIniValue(line));
                if (game == GameVersion.BFBB || game >= GameVersion.Incredibles)
                    hasPlatform = true;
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

        var assetDataDictionary = new Dictionary<uint, byte[]>();
        string baseDirectory = Path.GetDirectoryName(iniPath);
        if (!string.IsNullOrEmpty(baseDirectory))
        {
            foreach (string subDir in Directory.GetDirectories(baseDirectory))
            {
                foreach (string file in Directory.GetFiles(subDir))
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
        foreach (var record in assets)
        {
            if (!assetDataDictionary.TryGetValue(record.AssetID, out byte[] value))
            {
                ReportDiagnostic(new ArchiveDiagnostic(
                    "INI_MISSING_ASSET_DATA",
                    $"Error: asset with ID [{record.AssetID:X8}] was not found. The asset will be removed from the archive.",
                    AssetId: record.AssetID));
                foreach (var layer in layers)
                    layer.AssetIds.Remove(record.AssetID);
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

        return new ArchiveContainer(
            game,
            platform,
            pack,
            resolvedAssets,
            layers,
            new ArchiveHipbMetadata(),
            assetTableInf,
            layerTableInf,
            diagnostics);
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

        iniWriter.WriteLine();
        ExtractAssetsToFolders(container.Assets, unpackFolder, multiFolder);

        iniWriter.WriteLine("DICT.ATOC.AINF=" + container.AssetTableInf);
        iniWriter.WriteLine("DICT.LTOC.LINF=" + container.LayerTableInf);
        iniWriter.WriteLine();

        var assetDictionary = new Dictionary<uint, AssetRecord>(container.Assets.Count);
        foreach (var record in container.Assets)
            assetDictionary.Add(record.AssetID, record);

        foreach (var layer in container.Layers)
        {
            int specificLayerType = LayerService.LayerTypeGenericToSpecific(layer.Type, game);
            iniWriter.WriteLine($"LayerType={specificLayerType} {FormatIniLayerTypeName(layer.Type)}");

            if (layer.AssetIds.Count == 0)
                iniWriter.WriteLine("AssetAmount=0");
            iniWriter.WriteLine("LHDR.LDBG=" + layer.DebugValue);

            var layerAssets = new List<AssetRecord>(layer.AssetIds.Count);
            foreach (uint id in layer.AssetIds)
                layerAssets.Add(assetDictionary[id]);

            if (alphabetical)
                layerAssets = layerAssets.OrderBy(a => a.AssetName).ToList();

            foreach (var record in layerAssets)
            {
                string legacyTypeName = GetIniAssetTypeName(record);
                string assetLine = $"{record.AssetID:X8};{legacyTypeName};{unchecked((int)record.Flags)};{record.Alignment};{(record.AssetName ?? "").Replace(';', '_')};{record.AssetFileName ?? ""};{record.Checksum:X8}";
                if (legacyTypeName == "Custom")
                    assetLine += ";" + Convert.ToHexString(record.GetAssetTypeCode().Select(c => (byte)c).ToArray());
                iniWriter.WriteLine("Asset=" + assetLine);
            }

            iniWriter.WriteLine("EndLayer");
            iniWriter.WriteLine();
        }
    }

    internal static Serializer CreateSerializer(GameVersion gameVersion) => Serializer.Create(gameVersion);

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
        Platform? sniffedPlatform,
        ArchivePackageMetadata pack,
        ArchiveHipbMetadata hipb,
        GameVersion gameVersion)
    {
        if (sniffedPlatform.HasValue)
            return sniffedPlatform.Value;

        Platform? platform = pack.Platform?.ResolvePlatform();

        if (platform is null && gameVersion == GameVersion.N100F)
        {
            DateTimeOffset hipCreated = DateTimeOffset.FromUnixTimeSeconds(pack.CreatedDate);
            if (hipCreated.Year == 2002 && hipCreated.Month == 4)
                platform = Platform.PlayStation2;
            else if (hipCreated.Year == 2002 && hipCreated.Month == 8)
                platform = Platform.GameCube;
            else if (hipCreated.Year == 2003)
                platform = Platform.Xbox;
        }

        if (platform is null && hipb?.ScoobyPlatform is not null)
            platform = hipb.ScoobyPlatform;

        return platform;
    }

    private static (List<AssetRecord> Assets, List<ArchiveLayerEntry> Layers, int AssetTableInf, int LayerTableInf) MapDictionaryFromEvilHop(
        Dictionary dictBlock,
        StreamData streamData,
        long dpakDataStart,
        GameVersion effectiveGameVersion,
        GameVersion? containerGame,
        Platform? platform)
    {
        int assetTableInf = unchecked((int)(dictBlock.AssetTable.Inf?.Value ?? 0));
        int layerTableInf = unchecked((int)(dictBlock.LayerTable.Inf?.Value ?? 0));

        var jspInfoAssetIds = new HashSet<uint>();
        var layers = new List<ArchiveLayerEntry>();

        foreach (var evilLayer in dictBlock.LayerTable.Headers)
        {
            int specificLayerType = LayerService.LayerTypeGenericToSpecific(evilLayer.Type, effectiveGameVersion);
            var assetIds = evilLayer.AssetIds.ToList();

            if (evilLayer.Type == LayerType.JSPInfo || specificLayerType > 9)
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

        byte[] payloadBuffer = streamData.Data ?? [];
        var assets = new List<AssetRecord>();

        foreach (var evilHeader in dictBlock.AssetTable.Headers)
        {
            byte[] data;
            if (evilHeader.Size == 0)
            {
                data = [];
            }
            else
            {
                int relativeOffset = checked((int)((long)evilHeader.Offset - dpakDataStart));
                int size = checked((int)evilHeader.Size);
                if (relativeOffset < 0 || relativeOffset + size > payloadBuffer.Length)
                    throw new InvalidDataException($"Asset [{evilHeader.Id:X8}] payload slice ({relativeOffset}..{relativeOffset + size}) is outside STRM/DPAK bounds ({payloadBuffer.Length}).");

                data = payloadBuffer.AsSpan(relativeOffset, size).ToArray();
            }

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

    private static Package BuildPackageBlock(Serializer serializer, ArchivePackageMetadata pack, GameVersion gameVersion)
    {
        var packageBlock = serializer.CreateBlock<Package>();

        var version = serializer.CreateBlock<PackageVersion>();
        version.SubVersion = pack.SubVersion;
        version.ClientVersion = pack.ClientVersion;
        version.CompatVersion = pack.CompatVersion;
        packageBlock.Version = version;

        var flags = serializer.CreateBlock<PackageFlags>();
        flags.Flags = pack.Flags;
        packageBlock.Flags = flags;

        var counts = serializer.CreateBlock<PackageCount>();
        counts.AssetCount = pack.AssetCount;
        counts.LayerCount = pack.LayerCount;
        counts.MaxAssetSize = pack.MaxAssetSize;
        counts.MaxLayerSize = pack.MaxLayerSize;
        counts.MaxXFormAssetSize = pack.MaxXFormAssetSize;
        packageBlock.Counts = counts;

        var created = serializer.CreateBlock<PackageCreated>();
        created.CreatedDate = DateTimeOffset.FromUnixTimeSeconds(pack.CreatedDate);
        created.CreatedDateString = pack.CreatedDateString ?? "";
        packageBlock.Created = created;

        var modified = serializer.CreateBlock<PackageModified>();
        modified.ModifiedDate = DateTimeOffset.FromUnixTimeSeconds(pack.ModifiedDate);
        packageBlock.Modified = modified;

        if (pack.Platform != null && gameVersion != GameVersion.N100F)
        {
            var plat = serializer.CreateBlock<PackagePlatform>();
            plat.PlatformId = pack.Platform.PlatformId ?? "";
            plat.PlatformName = pack.Platform.PlatformName ?? "";
            plat.Region = pack.Platform.Region ?? "";
            plat.Language = pack.Platform.Language ?? "";
            plat.GameName = pack.Platform.GameName ?? "";
            packageBlock.Platform = plat;
        }

        return packageBlock;
    }

    private static (Dictionary dictBlock, Dictionary<uint, AssetHeader> evilHeadersById) BuildDictionaryBlock(
        Serializer serializer,
        ArchiveContainer container)
    {
        var dictBlock = serializer.CreateBlock<Dictionary>();

        var assetTable = serializer.CreateBlock<AssetTable>();
        var assetInf = serializer.CreateBlock<AssetInf>();
        assetInf.Value = unchecked((uint)container.AssetTableInf);
        assetTable.Inf = assetInf;

        var evilHeaders = new List<AssetHeader>(container.Assets.Count);
        var evilHeadersById = new Dictionary<uint, AssetHeader>(container.Assets.Count);

        foreach (var record in container.Assets)
        {
            var evilHeader = serializer.CreateBlock<AssetHeader>();
            evilHeader.Id = record.AssetID;
            evilHeader.Type = (AssetType)EncodeFourCC(record.GetAssetTypeCode());
            evilHeader.Offset = unchecked((uint)record.FileOffset);
            evilHeader.Size = unchecked((uint)record.FileSize);
            evilHeader.Plus = unchecked((uint)record.PlusValue);
            evilHeader.Flags = record.Flags;

            var debug = serializer.CreateBlock<AssetDebug>();
            debug.Alignment = record.Alignment;
            debug.Name = record.AssetName ?? "";
            debug.FileName = record.AssetFileName ?? "";
            debug.Checksum = unchecked((uint)record.Checksum);
            evilHeader.Debug = debug;

            evilHeaders.Add(evilHeader);
            evilHeadersById[record.AssetID] = evilHeader;
        }

        assetTable.Headers = evilHeaders;
        dictBlock.AssetTable = assetTable;

        var layerTable = serializer.CreateBlock<LayerTable>();
        var layerInf = serializer.CreateBlock<LayerInf>();
        layerInf.Value = unchecked((uint)container.LayerTableInf);
        layerTable.Inf = layerInf;

        var evilLayers = new List<LayerHeader>(container.Layers.Count);
        foreach (var layer in container.Layers)
        {
            var evilLayer = serializer.CreateBlock<LayerHeader>();
            evilLayer.Type = layer.Type;
            evilLayer.AssetCount = (uint)layer.AssetIds.Count;
            evilLayer.AssetIds = layer.AssetIds;

            var layerDebug = serializer.CreateBlock<LayerDebug>();
            layerDebug.Value = unchecked((uint)layer.DebugValue);
            evilLayer.Debug = layerDebug;

            evilLayers.Add(evilLayer);
        }

        layerTable.Headers = evilLayers;
        dictBlock.LayerTable = layerTable;

        return (dictBlock, evilHeadersById);
    }

    private static byte[] BuildStreamPayloadAndPopulateOffsets(
        ArchiveContainer container,
        Dictionary<uint, AssetRecord> assetDictionary,
        Dictionary<uint, int> assetIndexById,
        Dictionary<uint, AssetHeader> evilHeadersById,
        GameVersion gameVersion,
        Platform? platform,
        long dpakDataStart,
        int finalAlignment)
    {
        using var dataStream = new MemoryStream();

        foreach (var layer in container.Layers)
        {
            long startLayer = dataStream.Position;
            bool isSRAM = layer.Type == LayerType.SRAM;

            int lastDataIndex = layer.AssetIds.FindLastIndex(aid => (assetDictionary[aid].Data?.Length ?? 0) != 0);
            uint lastSoundID = layer.AssetIds.LastOrDefault(aid => assetDictionary[aid].AssetType == AssetType.Sound);

            for (int i = 0; i < layer.AssetIds.Count; i++)
            {
                uint assetId = layer.AssetIds[i];
                var record = assetDictionary[assetId];
                var evilHeader = evilHeadersById[assetId];
                byte[] assetData = record.Data ?? [];

                int fileOffset = checked((int)(dpakDataStart + dataStream.Position));
                dataStream.Write(assetData, 0, assetData.Length);
                int fileSize = assetData.Length;
                int plusValue = 0;
                int debugAlignment = record.Alignment;

                int alignment = 16;
                switch (record.AssetType)
                {
                    case AssetType.StreamingSound when gameVersion >= GameVersion.Incredibles && platform == Platform.GameCube:
                        debugAlignment = 1;
                        break;
                    case AssetType.StreamingSound:
                        alignment = finalAlignment;
                        debugAlignment = alignment;
                        break;
                    case AssetType.Sound:
                        if (platform == Platform.PlayStation2)
                        {
                            if (gameVersion == GameVersion.N100F)
                                alignment = 2048;
                            debugAlignment = alignment;
                        }
                        else if (gameVersion >= GameVersion.Incredibles && platform == Platform.GameCube)
                        {
                            debugAlignment = 1;
                        }
                        else
                        {
                            alignment = finalAlignment;
                            debugAlignment = alignment;
                        }
                        break;
                    case AssetType.Cutscene:
                        debugAlignment = finalAlignment;
                        break;
                    case AssetType.StreamingTexture:
                    case AssetType.BinkVideo:
                    case AssetType.Wireframe:
                        alignment = finalAlignment;
                        break;
                    case AssetType.JSP:
                    case AssetType.CutsceneStreamingSound:
                    case AssetType.LightKit:
                        debugAlignment = alignment;
                        break;
                    case AssetType.BSP:
                        debugAlignment = -1;
                        break;
                    default:
                        debugAlignment = record.AssetKind.IsDynamic ? -1 : 0;
                        break;
                }

                if (i < lastDataIndex)
                {
                    plusValue = (alignment - (fileSize % alignment)) % alignment;
                    WritePadding(dataStream, plusValue);
                }

                if (isSRAM && platform == Platform.PlayStation2 && gameVersion != GameVersion.N100F)
                {
                    if (record.AssetID == lastSoundID && record.AssetID != layer.AssetIds.Last())
                    {
                        plusValue = (int)(2048 - ((dataStream.Length - startLayer) % 2048)) % 2048;
                        WritePadding(dataStream, plusValue);
                    }
                }

                var updated = record with
                {
                    FileOffset = fileOffset,
                    FileSize = fileSize,
                    PlusValue = plusValue,
                    Alignment = debugAlignment
                };
                assetDictionary[assetId] = updated;
                container.Assets[assetIndexById[assetId]] = updated;

                evilHeader.Offset = unchecked((uint)fileOffset);
                evilHeader.Size = unchecked((uint)fileSize);
                evilHeader.Plus = unchecked((uint)plusValue);
                evilHeader.Debug.Alignment = debugAlignment;
            }

            long currentFilePos = dpakDataStart + dataStream.Position;
            int layerPadding = (int)((finalAlignment - currentFilePos % finalAlignment) % finalAlignment);
            WritePadding(dataStream, layerPadding);
        }

        return dataStream.ToArray();
    }

    private static HIPB BuildHipbBlock(Serializer serializer, ArchiveHipbMetadata hipb)
    {
        var block = serializer.CreateBlock<HIPB>();
        block.Version = (uint)ArchiveHipbMetadata.CurrentVersion;
        block.HasNoLayers = unchecked((uint)hipb.HasNoLayers);
        block.Platform = MapHipbPlatformToEvilHop(hipb.ScoobyPlatform);
        block.Game = MapHipbGameToEvilHop(hipb.IncrediblesGame);

        if (hipb.LayerNames != null)
        {
            foreach (var (index, name) in hipb.LayerNames)
                block.LayerNames[index] = name;
        }

        return block;
    }

    private static long FindDpakDataStartOffset(Stream stream, long startPosition, StreamData streamData)
    {
        stream.Position = startPosition;
        Span<byte> header = stackalloc byte[8];

        while (stream.Position + 8 <= stream.Length)
        {
            stream.ReadExactly(header);
            uint tag = BinaryPrimitives.ReadUInt32BigEndian(header[..4]);
            uint size = BinaryPrimitives.ReadUInt32BigEndian(header[4..8]);
            long payloadStart = stream.Position;

            if (tag == 0x5354524Du) // "STRM"
            {
                long strmEnd = payloadStart + size;
                while (stream.Position + 8 <= strmEnd)
                {
                    stream.ReadExactly(header);
                    uint childTag = BinaryPrimitives.ReadUInt32BigEndian(header[..4]);
                    uint childSize = BinaryPrimitives.ReadUInt32BigEndian(header[4..8]);
                    long childPayloadStart = stream.Position;

                    if (childTag == 0x4450414Bu) // "DPAK"
                    {
                        long absoluteDataStart = streamData.PaddingAmount.HasValue
                            ? childPayloadStart + 4 + streamData.PaddingAmount.Value
                            : childPayloadStart;
                        return absoluteDataStart - startPosition;
                    }

                    stream.Position = childPayloadStart + childSize;
                }
                break;
            }

            stream.Position = payloadStart + size;
        }

        throw new InvalidDataException("Archive is missing a STRM/DPAK block.");
    }

    private static void WritePadding(Stream stream, int count)
    {
        while (count > 0)
        {
            int length = Math.Min(count, PaddingBuffer.Length);
            stream.Write(PaddingBuffer, 0, length);
            count -= length;
        }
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
        string directoryToUnpack = Path.Combine(unpackFolder, "files");

        foreach (var record in assets)
        {
            if (multiFolder)
                directoryToUnpack = Path.Combine(unpackFolder, GetIniAssetTypeName(record));

            if (!Directory.Exists(directoryToUnpack))
                Directory.CreateDirectory(directoryToUnpack);

            string assetFileName = $"[{record.AssetID:X8}] {record.AssetName}";
            foreach (char c in Path.GetInvalidFileNameChars())
                assetFileName = assetFileName.Replace(c, '_');

            File.WriteAllBytes(Path.Combine(directoryToUnpack, assetFileName), record.Data ?? []);
        }
    }

    private sealed class NonClosingStream(Stream inner) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => inner.CanWrite;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => inner.Read(buffer);
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => inner.SetLength(value);
        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
        public override void Write(ReadOnlySpan<byte> buffer) => inner.Write(buffer);
        protected override void Dispose(bool disposing) { }
    }
}
