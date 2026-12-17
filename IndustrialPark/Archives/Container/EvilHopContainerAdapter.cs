using EvilHop;
using EvilHop.Blocks;
using EvilHop.Common;
using EvilHop.Serialization;
using HipHopFile;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EvilAssetType = EvilHop.Common.AssetType;
using EvilLayerType = EvilHop.Common.LayerType;
using HipAssetType = HipHopFile.AssetType;
using HipLayerType = HipHopFile.LayerType;
using HipPlatform = HipHopFile.Platform;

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
        var hipb = TranslateHipbFromEvilHop(hipbBlock);
        GameVersion? hipbGame = ResolveHipbGame(hipb);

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
            hipb = TranslateHipbFromEvilHop(hipbBlock);
        }

        var packageBlock = evilArchive.Roots.OfType<Package>().FirstOrDefault()
            ?? throw new InvalidDataException("Archive is missing a PACK block.");
        var dictBlock = evilArchive.Roots.OfType<Dictionary>().FirstOrDefault()
            ?? throw new InvalidDataException("Archive is missing a DICT block.");
        var streamBlock = evilArchive.Roots.OfType<AssetStream>().FirstOrDefault()
            ?? throw new InvalidDataException("Archive is missing a STRM block.");

        var pack = TranslatePackageFromEvilHop(packageBlock);
        var effectiveGameVersion = resolvedGame ?? serializer.Profile.Game;
        GameVersion? containerGame = isUnresolvedAmbiguous ? null : effectiveGameVersion;
        var hipGame = Mappers.HipHopFileEnumMapper.ToHipHop(containerGame);
        var platform = ResolveReadPlatform(serializer.Profile.Platform, pack, hipb, effectiveGameVersion);

        long dpakDataStart = FindDpakDataStartOffset(stream, startPosition, streamBlock.Data);
        var dict = TranslateDictionaryFromEvilHop(dictBlock, streamBlock.Data, dpakDataStart, effectiveGameVersion, hipGame, platform);

        return new ArchiveContainer(containerGame, platform, pack, dict, hipb);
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
        var effectiveGame = Mappers.HipHopFileEnumMapper.ToHipHop(gameVersion);
        var serializer = CreateSerializer(gameVersion);

        container.DICT.ATOC.SortAHDRList();

        var assetDictionary = new Dictionary<uint, Section_AHDR>(container.DICT.ATOC.AHDRList.Count);
        foreach (var ahdr in container.DICT.ATOC.AHDRList)
            assetDictionary[ahdr.assetID] = ahdr;

        // Validate and sort layer asset lists before writing any stream data.
        foreach (var lhdr in container.DICT.LTOC.LHDRList)
        {
            bool isSRAM = gameVersion >= GameVersion.Incredibles
                ? (LayerType_TSSM)lhdr.layerType == LayerType_TSSM.SRAM
                : (LayerType_BFBB)lhdr.layerType == LayerType_BFBB.SRAM;

            lhdr.assetIDlist = lhdr.assetIDlist.OrderBy(u => assetDictionary[u].GetCompareValue(effectiveGame)).ToList();

            if (platform == HipPlatform.PS2 && isSRAM)
            {
                lhdr.assetIDlist = lhdr.assetIDlist
                    .GroupBy(u => assetDictionary[u].assetType)
                    .SelectMany(g => g.OrderBy(id => id))
                    .ToList();
            }
        }

        container.PACK.PCNT = new Section_PCNT(container.DICT.ATOC.AHDRList.Count, container.DICT.LTOC.LHDRList.Count);

        var hipaBlock = serializer.CreateBlock<HIPA>();
        var packageBlock = BuildPackageBlock(serializer, container.PACK, gameVersion);
        var (dictBlock, evilHeadersById) = BuildDictionaryBlock(serializer, container.DICT, gameVersion);

        // Measure the exact serialized length of HIPA + PACK + DICT so DPAK padding and asset offsets are exact.
        long preStrmLength;
        using (var measureStream = new MemoryStream())
        {
            serializer.Write(measureStream, [hipaBlock, packageBlock, dictBlock]);
            preStrmLength = measureStream.ToArray().Length;
        }

        // STRM header (8) + DHDR block (12) + DPAK header (8) = 28 bytes before DPAK's paddingAmount field.
        int firstPaddingPosition = checked((int)(preStrmLength + 8 + 12 + 8));
        int finalAlignment = platform == HipPlatform.GameCube ? 0x20 : 0x800;
        int firstPadding = (finalAlignment - (firstPaddingPosition + 4) % finalAlignment) % finalAlignment;
        long dpakDataStart = firstPaddingPosition + 4 + firstPadding;

        byte[] streamPayloadBytes = BuildStreamPayloadAndPopulateOffsets(
            container.DICT,
            assetDictionary,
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

        if (includeHipb && container.HIPB != null)
            roots.Add(BuildHipbBlock(serializer, container.HIPB));

        var evilArchive = new EvilHop.Archive(serializer, roots);
        using var nonClosing = new NonClosingStream(stream);
        evilArchive.Save(nonClosing);
    }

    public ArchiveContainer LoadFromIni(string iniPath)
    {
        var pack = new Section_PACK();
        var dict = new Section_DICT();

        string[] lines = File.ReadAllLines(iniPath);
        const char sep = ';';

        var assetIDlist = new List<uint>();
        var currentLhdr = new Section_LHDR();
        GameVersion? game = null;

        foreach (string line in lines)
        {
            if (line.StartsWith("Game="))
            {
                game = ParseIniGame(GetIniValue(line));
                if (game == GameVersion.BFBB || game >= GameVersion.Incredibles)
                    pack.PLAT = new Section_PLAT();
            }
            else if (line.StartsWith("IniVersion"))
            {
                if (Convert.ToInt32(GetIniValue(line)) != 2)
                    throw new InvalidDataException("Unsupported INI file. Please use HipHopFile v0.5.0 to import this INI.");
            }
            else if (line.StartsWith("PACK.PVER"))
            {
                string[] parts = GetIniValue(line).Split(sep);
                pack.PVER = new Section_PVER(Convert.ToInt32(parts[0]), Convert.ToInt32(parts[1]), Convert.ToInt32(parts[2]));
            }
            else if (line.StartsWith("PACK.PFLG"))
            {
                pack.PFLG = new Section_PFLG(Convert.ToInt32(GetIniValue(line)));
            }
            else if (line.StartsWith("PACK.PCRT"))
            {
                string[] parts = GetIniValue(line).Split(sep);
                pack.PMOD = new Section_PMOD(Convert.ToInt32(parts[0]));
                pack.PCRT = new Section_PCRT(Convert.ToInt32(parts[0]), parts[1]);
            }
            else if (line.StartsWith("PACK.PLAT.Target="))
            {
                pack.PLAT.targetPlatform = GetIniValue(line);
            }
            else if (line.StartsWith("PACK.PLAT.TargetPlatformName"))
            {
                pack.PLAT.targetPlatformName = GetIniValue(line);
            }
            else if (line.StartsWith("PACK.PLAT.RegionFormat"))
            {
                pack.PLAT.regionFormat = GetIniValue(line);
            }
            else if (line.StartsWith("PACK.PLAT.Language"))
            {
                pack.PLAT.language = GetIniValue(line);
            }
            else if (line.StartsWith("PACK.PLAT.TargetGame"))
            {
                pack.PLAT.targetGame = GetIniValue(line);
            }
            else if (line.StartsWith("DICT.ATOC.AINF"))
            {
                dict.ATOC.AINF = new Section_AINF(Convert.ToInt32(GetIniValue(line)));
            }
            else if (line.StartsWith("DICT.LTOC.LINF"))
            {
                dict.LTOC.LINF = new Section_LINF(Convert.ToInt32(GetIniValue(line)));
            }
            else if (line.StartsWith("LayerType"))
            {
                currentLhdr.layerType = Convert.ToInt32(GetIniValue(line).Split()[0]);
            }
            else if (line.StartsWith("Asset="))
            {
                AddIniAsset(GetIniValue(line).Split(sep), Mappers.HipHopFileEnumMapper.ToHipHop(game), HipPlatform.Unknown, dict, assetIDlist);
            }
            else if (line.StartsWith("LHDR.LDBG"))
            {
                currentLhdr.LDBG = new Section_LDBG(Convert.ToInt32(GetIniValue(line)));
            }
            else if (line.StartsWith("EndLayer"))
            {
                currentLhdr.assetIDlist = assetIDlist;
                dict.LTOC.LHDRList.Add(currentLhdr);
                assetIDlist = [];
                currentLhdr = new Section_LHDR();
            }
        }

        HipPlatform platform = pack.PLAT?.GetPlatform() ?? HipPlatform.Unknown;

        var assetDataDictionary = new Dictionary<uint, byte[]>();
        string baseDirectory = Path.GetDirectoryName(iniPath);
        if (!string.IsNullOrEmpty(baseDirectory))
        {
            foreach (string subDir in Directory.GetDirectories(baseDirectory))
            {
                foreach (string file in Directory.GetFiles(subDir))
                {
                    byte[] data = File.ReadAllBytes(file);
                    try
                    {
                        assetDataDictionary.Add(Convert.ToUInt32(Path.GetFileName(file).Substring(1, 8), 16), data);
                    }
                    catch (Exception e)
                    {
                        HipHopFile.Functions.SendMessage("Error importing asset " + Path.GetFileName(file) + ": " + e.Message);
                    }
                }
            }
        }

        var hipGame = Mappers.HipHopFileEnumMapper.ToHipHop(game);
        foreach (var ahdr in dict.ATOC.AHDRList.ToList())
        {
            if (!assetDataDictionary.TryGetValue(ahdr.assetID, out byte[] value))
            {
                HipHopFile.Functions.SendMessage($"Error: asset with ID [{ahdr.assetID:X8}] was not found. The asset will be removed from the archive.");
                dict.ATOC.AHDRList.Remove(ahdr);
                foreach (var lhdr in dict.LTOC.LHDRList)
                    lhdr.assetIDlist.Remove(ahdr.assetID);
            }
            else
            {
                ahdr.data = value;
                ahdr.Game = hipGame;
                ahdr.Platform = platform;
            }
        }

        return new ArchiveContainer(game, platform, pack, dict, new Section_HIPB());
    }

    public void ExportToIni(ArchiveContainer container, string unpackFolder, bool multiFolder = true, bool alphabetical = true)
    {
        ArgumentNullException.ThrowIfNull(container);
        Directory.CreateDirectory(unpackFolder);

        GameVersion game = container.Game
            ?? throw new InvalidOperationException("Unknown game");
        var pack = container.PACK;
        var dict = container.DICT;

        string fileName = Path.Combine(unpackFolder, "Settings.ini");
        using var iniWriter = new StreamWriter(new FileStream(fileName, FileMode.Create, FileAccess.Write, FileShare.None));
        iniWriter.WriteLine("Game=" + FormatIniGame(game));
        iniWriter.WriteLine("IniVersion=2");

        iniWriter.WriteLine($"PACK.PVER={pack.PVER.subVersion};{pack.PVER.clientVersion};{pack.PVER.compatible}");
        iniWriter.WriteLine("PACK.PFLG=" + pack.PFLG.flags);
        iniWriter.WriteLine($"PACK.PCRT={pack.PCRT.fileDate};{pack.PCRT.dateString}");

        if (game == GameVersion.BFBB || game >= GameVersion.Incredibles)
        {
            iniWriter.WriteLine("PACK.PLAT.Target=" + pack.PLAT.targetPlatform);
            iniWriter.WriteLine("PACK.PLAT.RegionFormat=" + pack.PLAT.regionFormat);
            iniWriter.WriteLine("PACK.PLAT.Language=" + pack.PLAT.language);
            iniWriter.WriteLine("PACK.PLAT.TargetGame=" + pack.PLAT.targetGame);
            if (game == GameVersion.BFBB)
                iniWriter.WriteLine("PACK.PLAT.TargetPlatformName=" + pack.PLAT.targetPlatformName);
        }
        else if (game != GameVersion.N100F)
        {
            throw new InvalidOperationException("Unknown game");
        }

        iniWriter.WriteLine();
        ExtractAssetsToFolders(dict, unpackFolder, multiFolder);

        iniWriter.WriteLine("DICT.ATOC.AINF=" + dict.ATOC.AINF.value);
        iniWriter.WriteLine("DICT.LTOC.LINF=" + dict.LTOC.LINF.value);
        iniWriter.WriteLine();

        var ahdrDictionary = new Dictionary<uint, Section_AHDR>(dict.ATOC.AHDRList.Count);
        foreach (var ahdr in dict.ATOC.AHDRList)
            ahdrDictionary.Add(ahdr.assetID, ahdr);

        foreach (var lhdr in dict.LTOC.LHDRList)
        {
            if (game >= GameVersion.Incredibles)
                iniWriter.WriteLine($"LayerType={lhdr.layerType} {(LayerType_TSSM)lhdr.layerType}");
            else
                iniWriter.WriteLine($"LayerType={lhdr.layerType} {(LayerType_BFBB)lhdr.layerType}");

            if (lhdr.assetIDlist.Count == 0)
                iniWriter.WriteLine("AssetAmount=0");
            iniWriter.WriteLine("LHDR.LDBG=" + lhdr.LDBG.value);

            var ahdrList = new List<Section_AHDR>(lhdr.assetIDlist.Count);
            foreach (uint id in lhdr.assetIDlist)
                ahdrList.Add(ahdrDictionary[id]);

            if (alphabetical)
                ahdrList = ahdrList.OrderBy(a => a.ADBG.assetName).ToList();

            foreach (var ahdr in ahdrList)
            {
                string assetLine = $"{ahdr.assetID:X8};{ahdr.assetType};{(int)ahdr.flags};{ahdr.ADBG.alignment};{ahdr.ADBG.assetName.Replace(';', '_')};{ahdr.ADBG.assetFileName};{ahdr.ADBG.checksum:X8}";
                if (ahdr.assetType == HipAssetType.Custom)
                    assetLine += ";" + Convert.ToHexString(ahdr.GetAssetTypeCode().Select(c => (byte)c).ToArray());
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

    private static Section_PACK TranslatePackageFromEvilHop(Package packageBlock)
    {
        var pack = new Section_PACK
        {
            PVER = new Section_PVER(
                unchecked((int)packageBlock.Version.SubVersion),
                unchecked((int)packageBlock.Version.ClientVersion),
                unchecked((int)packageBlock.Version.CompatVersion)),
            PFLG = new Section_PFLG(unchecked((int)packageBlock.Flags.Flags)),
            PCNT = new Section_PCNT(
                unchecked((int)packageBlock.Counts.AssetCount),
                unchecked((int)packageBlock.Counts.LayerCount),
                unchecked((int)packageBlock.Counts.MaxAssetSize),
                unchecked((int)packageBlock.Counts.MaxLayerSize),
                unchecked((int)packageBlock.Counts.MaxXFormAssetSize)),
            PCRT = new Section_PCRT(
                unchecked((int)packageBlock.Created.CreatedDate.ToUnixTimeSeconds()),
                packageBlock.Created.CreatedDateString ?? ""),
            PMOD = new Section_PMOD(unchecked((int)packageBlock.Modified.ModifiedDate.ToUnixTimeSeconds()))
        };

        if (packageBlock.Platform != null)
        {
            pack.PLAT = new Section_PLAT
            {
                targetPlatform = packageBlock.Platform.PlatformId,
                targetPlatformName = packageBlock.Platform.PlatformName,
                regionFormat = packageBlock.Platform.Region,
                language = packageBlock.Platform.Language,
                targetGame = packageBlock.Platform.GameName
            };
        }

        return pack;
    }

    private static Section_HIPB TranslateHipbFromEvilHop(HIPB hipbBlock)
    {
        if (hipbBlock == null)
            return new Section_HIPB();

        var hipb = new Section_HIPB
        {
            Version = unchecked((int)hipbBlock.Version),
            VersionMismatch = hipbBlock.Version > Section_HIPB.CurrentVersion,
            HasNoLayers = unchecked((int)hipbBlock.HasNoLayers),
            ScoobyPlatform = MapHipbPlatformFromEvilHop(hipbBlock.Platform),
            IncrediblesGame = MapHipbGameFromEvilHop(hipbBlock.Game),
            LayerNames = new Dictionary<int, string>(hipbBlock.LayerNames)
        };

        return hipb;
    }

    private static GameVersion? ResolveHipbGame(Section_HIPB hipb) =>
        hipb != null && hipb.IncrediblesGame != Game.Unknown
            ? Mappers.HipHopFileEnumMapper.FromHipHop(hipb.IncrediblesGame)
            : null;

    private static HipPlatform ResolveReadPlatform(
        EvilHop.Common.Platform? sniffedPlatform,
        Section_PACK pack,
        Section_HIPB hipb,
        GameVersion gameVersion)
    {
        if (sniffedPlatform.HasValue)
            return Mappers.HipHopFileEnumMapper.ToHipHop(sniffedPlatform.Value);

        HipPlatform platform = pack.PLAT != null ? pack.PLAT.GetPlatform() : HipPlatform.Unknown;

        if (platform == HipPlatform.Unknown && gameVersion == GameVersion.N100F)
        {
            DateTimeOffset hipCreated = DateTimeOffset.FromUnixTimeSeconds(pack.PCRT.fileDate);
            if (hipCreated.Year == 2002 && hipCreated.Month == 4)
                platform = HipPlatform.PS2;
            else if (hipCreated.Year == 2002 && hipCreated.Month == 8)
                platform = HipPlatform.GameCube;
            else if (hipCreated.Year == 2003)
                platform = HipPlatform.Xbox;
        }

        if (platform == HipPlatform.Unknown && hipb != null && hipb.ScoobyPlatform != HipPlatform.Unknown)
            platform = hipb.ScoobyPlatform;

        return platform;
    }

    private static Section_DICT TranslateDictionaryFromEvilHop(
        Dictionary dictBlock,
        StreamData streamData,
        long dpakDataStart,
        GameVersion gameVersion,
        Game game,
        HipPlatform platform)
    {
        var dict = new Section_DICT();
        dict.ATOC.AINF = new Section_AINF(unchecked((int)(dictBlock.AssetTable.Inf?.Value ?? 0)));
        dict.LTOC.LINF = new Section_LINF(unchecked((int)(dictBlock.LayerTable.Inf?.Value ?? 0)));

        var jspInfoAssetIds = new HashSet<uint>();
        foreach (var evilLayer in dictBlock.LayerTable.Headers)
        {
            int specificLayerType = LayerService.LayerTypeGenericToSpecific(evilLayer.Type, gameVersion);
            var assetIds = evilLayer.AssetIds.ToList();

            if (evilLayer.Type == EvilLayerType.JSPInfo || specificLayerType > 9)
            {
                foreach (uint id in assetIds)
                    jspInfoAssetIds.Add(id);
            }

            dict.LTOC.LHDRList.Add(new Section_LHDR
            {
                layerType = specificLayerType,
                assetIDlist = assetIds,
                LDBG = new Section_LDBG(unchecked((int)(evilLayer.Debug?.Value ?? 0)))
            });
        }

        byte[] payloadBuffer = streamData.Data ?? [];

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

            var adbg = new Section_ADBG(
                evilHeader.Debug?.Alignment ?? 0,
                evilHeader.Debug?.Name ?? "",
                evilHeader.Debug?.FileName ?? "",
                unchecked((int)(evilHeader.Debug?.Checksum ?? 0)));

            string rawTypeCode = DecodeFourCC((uint)evilHeader.Type);
            var ahdr = new Section_AHDR(
                evilHeader.Id,
                HipAssetType.Null,
                (AHDRFlags)evilHeader.Flags,
                adbg,
                data,
                game,
                platform)
            {
                fileOffset = unchecked((int)evilHeader.Offset),
                fileSize = unchecked((int)evilHeader.Size),
                plusValue = unchecked((int)evilHeader.Plus)
            };

            ahdr.assetType = ResolveAssetType(ahdr, rawTypeCode, platform);
            if (ahdr.assetType == HipAssetType.Custom)
                ahdr.customAssetTypeCode = rawTypeCode;
            else if (ahdr.assetType == HipAssetType.JSP && jspInfoAssetIds.Contains(ahdr.assetID))
                ahdr.assetType = HipAssetType.JSPInfo;

            dict.ATOC.AHDRList.Add(ahdr);
        }

        return dict;
    }

    private static HipAssetType ResolveAssetType(Section_AHDR ahdr, string rawTypeCode, HipPlatform platform)
    {
        if (rawTypeCode.Trim() == "DYNA")
            return ArchiveContainer.ResolveDynaAssetType(ahdr.data, platform);

        return ahdr.AssetTypeFromString(rawTypeCode, platform);
    }

    private static Package BuildPackageBlock(Serializer serializer, Section_PACK pack, GameVersion gameVersion)
    {
        var packageBlock = serializer.CreateBlock<Package>();

        var version = serializer.CreateBlock<PackageVersion>();
        version.SubVersion = unchecked((uint)pack.PVER.subVersion);
        version.ClientVersion = (ClientVersion)unchecked((uint)pack.PVER.clientVersion);
        version.CompatVersion = unchecked((uint)pack.PVER.compatible);
        packageBlock.Version = version;

        var flags = serializer.CreateBlock<PackageFlags>();
        flags.Flags = (PackFlags)unchecked((uint)pack.PFLG.flags);
        packageBlock.Flags = flags;

        var counts = serializer.CreateBlock<PackageCount>();
        counts.AssetCount = unchecked((uint)pack.PCNT.AHDRCount);
        counts.LayerCount = unchecked((uint)pack.PCNT.LHDRCount);
        counts.MaxAssetSize = unchecked((uint)pack.PCNT.sizeOfLargestSourceFileAsset);
        counts.MaxLayerSize = unchecked((uint)pack.PCNT.sizeOfLargestLayer);
        counts.MaxXFormAssetSize = unchecked((uint)pack.PCNT.sizeOfLargestSourceVirtualAsset);
        packageBlock.Counts = counts;

        var created = serializer.CreateBlock<PackageCreated>();
        created.CreatedDate = DateTimeOffset.FromUnixTimeSeconds(pack.PCRT.fileDate);
        created.CreatedDateString = pack.PCRT.dateString ?? "";
        packageBlock.Created = created;

        var modified = serializer.CreateBlock<PackageModified>();
        modified.ModifiedDate = DateTimeOffset.FromUnixTimeSeconds(pack.PMOD.modDate);
        packageBlock.Modified = modified;

        if (pack.PLAT != null && gameVersion != GameVersion.N100F)
        {
            var plat = serializer.CreateBlock<PackagePlatform>();
            plat.PlatformId = pack.PLAT.targetPlatform ?? "";
            plat.PlatformName = pack.PLAT.targetPlatformName ?? "";
            plat.Region = pack.PLAT.regionFormat ?? "";
            plat.Language = pack.PLAT.language ?? "";
            plat.GameName = pack.PLAT.targetGame ?? "";
            packageBlock.Platform = plat;
        }

        return packageBlock;
    }

    private static (Dictionary dictBlock, Dictionary<uint, AssetHeader> evilHeadersById) BuildDictionaryBlock(
        Serializer serializer,
        Section_DICT dict,
        GameVersion gameVersion)
    {
        var dictBlock = serializer.CreateBlock<Dictionary>();

        var assetTable = serializer.CreateBlock<AssetTable>();
        var assetInf = serializer.CreateBlock<AssetInf>();
        assetInf.Value = unchecked((uint)(dict.ATOC.AINF?.value ?? 0));
        assetTable.Inf = assetInf;

        var evilHeaders = new List<AssetHeader>(dict.ATOC.AHDRList.Count);
        var evilHeadersById = new Dictionary<uint, AssetHeader>(dict.ATOC.AHDRList.Count);

        foreach (var ahdr in dict.ATOC.AHDRList)
        {
            var evilHeader = serializer.CreateBlock<AssetHeader>();
            evilHeader.Id = ahdr.assetID;
            evilHeader.Type = (EvilAssetType)EncodeFourCC(ahdr.GetAssetTypeCode());
            evilHeader.Offset = unchecked((uint)ahdr.fileOffset);
            evilHeader.Size = unchecked((uint)ahdr.fileSize);
            evilHeader.Plus = unchecked((uint)ahdr.plusValue);
            evilHeader.Flags = (AssetFlags)unchecked((uint)ahdr.flags);

            var debug = serializer.CreateBlock<AssetDebug>();
            debug.Alignment = ahdr.ADBG?.alignment ?? 0;
            debug.Name = ahdr.ADBG?.assetName ?? "";
            debug.FileName = ahdr.ADBG?.assetFileName ?? "";
            debug.Checksum = unchecked((uint)(ahdr.ADBG?.checksum ?? 0));
            evilHeader.Debug = debug;

            evilHeaders.Add(evilHeader);
            evilHeadersById[ahdr.assetID] = evilHeader;
        }

        assetTable.Headers = evilHeaders;
        dictBlock.AssetTable = assetTable;

        var layerTable = serializer.CreateBlock<LayerTable>();
        var layerInf = serializer.CreateBlock<LayerInf>();
        layerInf.Value = unchecked((uint)(dict.LTOC.LINF?.value ?? 0));
        layerTable.Inf = layerInf;

        var evilLayers = new List<LayerHeader>(dict.LTOC.LHDRList.Count);
        foreach (var lhdr in dict.LTOC.LHDRList)
        {
            var evilLayer = serializer.CreateBlock<LayerHeader>();
            evilLayer.Type = LayerService.LayerTypeSpecificToGeneric(lhdr.layerType, gameVersion);
            evilLayer.AssetCount = (uint)lhdr.assetIDlist.Count;
            evilLayer.AssetIds = lhdr.assetIDlist;

            var layerDebug = serializer.CreateBlock<LayerDebug>();
            layerDebug.Value = unchecked((uint)(lhdr.LDBG?.value ?? 0));
            evilLayer.Debug = layerDebug;

            evilLayers.Add(evilLayer);
        }

        layerTable.Headers = evilLayers;
        dictBlock.LayerTable = layerTable;

        return (dictBlock, evilHeadersById);
    }

    private static byte[] BuildStreamPayloadAndPopulateOffsets(
        Section_DICT dict,
        Dictionary<uint, Section_AHDR> assetDictionary,
        Dictionary<uint, AssetHeader> evilHeadersById,
        GameVersion gameVersion,
        HipPlatform platform,
        long dpakDataStart,
        int finalAlignment)
    {
        using var dataStream = new MemoryStream();

        foreach (var lhdr in dict.LTOC.LHDRList)
        {
            long startLayer = dataStream.Position;
            bool isSRAM = gameVersion >= GameVersion.Incredibles
                ? (LayerType_TSSM)lhdr.layerType == LayerType_TSSM.SRAM
                : (LayerType_BFBB)lhdr.layerType == LayerType_BFBB.SRAM;

            int lastDataIndex = lhdr.assetIDlist.FindLastIndex(aid => (assetDictionary[aid].data?.Length ?? 0) != 0);
            uint lastSoundID = lhdr.assetIDlist.LastOrDefault(aid => assetDictionary[aid].assetType == HipAssetType.Sound);

            for (int i = 0; i < lhdr.assetIDlist.Count; i++)
            {
                uint assetId = lhdr.assetIDlist[i];
                var ahdr = assetDictionary[assetId];
                var evilHeader = evilHeadersById[assetId];
                byte[] assetData = ahdr.data ?? [];

                int fileOffset = checked((int)(dpakDataStart + dataStream.Position));
                dataStream.Write(assetData, 0, assetData.Length);
                int fileSize = assetData.Length;

                ahdr.fileOffset = fileOffset;
                ahdr.fileSize = fileSize;
                ahdr.plusValue = 0;

                int alignment = 16;
                switch (ahdr.assetType)
                {
                    case HipAssetType.SoundStream when gameVersion >= GameVersion.Incredibles && platform == HipPlatform.GameCube:
                        ahdr.ADBG.alignment = 1;
                        break;
                    case HipAssetType.SoundStream:
                        alignment = finalAlignment;
                        ahdr.ADBG.alignment = alignment;
                        break;
                    case HipAssetType.Sound:
                        if (platform == HipPlatform.PS2)
                        {
                            if (gameVersion == GameVersion.N100F)
                                alignment = 2048;
                            ahdr.ADBG.alignment = alignment;
                        }
                        else if (gameVersion >= GameVersion.Incredibles && platform == HipPlatform.GameCube)
                        {
                            ahdr.ADBG.alignment = 1;
                        }
                        else
                        {
                            alignment = finalAlignment;
                            ahdr.ADBG.alignment = alignment;
                        }
                        break;
                    case HipAssetType.Cutscene:
                        ahdr.ADBG.alignment = finalAlignment;
                        break;
                    case HipAssetType.TextureStream:
                    case HipAssetType.BinkVideo:
                    case HipAssetType.WireframeModel:
                        alignment = finalAlignment;
                        break;
                    case HipAssetType.JSP:
                    case HipAssetType.JSPInfo:
                    case HipAssetType.CutsceneStreamingSound:
                    case HipAssetType.LightKit:
                        ahdr.ADBG.alignment = alignment;
                        break;
                    case HipAssetType.BSP:
                        ahdr.ADBG.alignment = -1;
                        break;
                    default:
                        ahdr.ADBG.alignment = ahdr.assetType.IsDyna() ? -1 : 0;
                        break;
                }

                if (i < lastDataIndex)
                {
                    ahdr.plusValue = (alignment - (fileSize % alignment)) % alignment;
                    WritePadding(dataStream, ahdr.plusValue);
                }

                if (isSRAM && platform == HipPlatform.PS2 && gameVersion != GameVersion.N100F)
                {
                    if (ahdr.assetID == lastSoundID && ahdr.assetID != lhdr.assetIDlist.Last())
                    {
                        ahdr.plusValue = (int)(2048 - ((dataStream.Length - startLayer) % 2048)) % 2048;
                        WritePadding(dataStream, ahdr.plusValue);
                    }
                }

                evilHeader.Offset = unchecked((uint)ahdr.fileOffset);
                evilHeader.Size = unchecked((uint)ahdr.fileSize);
                evilHeader.Plus = unchecked((uint)ahdr.plusValue);
                evilHeader.Debug.Alignment = ahdr.ADBG.alignment;
            }

            long currentFilePos = dpakDataStart + dataStream.Position;
            int layerPadding = (int)((finalAlignment - currentFilePos % finalAlignment) % finalAlignment);
            WritePadding(dataStream, layerPadding);
        }

        return dataStream.ToArray();
    }

    private static HIPB BuildHipbBlock(Serializer serializer, Section_HIPB hipb)
    {
        var block = serializer.CreateBlock<HIPB>();
        block.Version = (uint)Section_HIPB.CurrentVersion;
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

    private static HipPlatform MapHipbPlatformFromEvilHop(HIPBPlatform platform) => platform switch
    {
        HIPBPlatform.PlayStation2 => HipPlatform.PS2,
        HIPBPlatform.GameCube => HipPlatform.GameCube,
        HIPBPlatform.Xbox => HipPlatform.Xbox,
        _ => HipPlatform.Unknown
    };

    private static HIPBPlatform MapHipbPlatformToEvilHop(HipPlatform platform) => platform switch
    {
        HipPlatform.PS2 => HIPBPlatform.PlayStation2,
        HipPlatform.GameCube => HIPBPlatform.GameCube,
        HipPlatform.Xbox => HIPBPlatform.Xbox,
        _ => HIPBPlatform.Unknown
    };

    private static Game MapHipbGameFromEvilHop(HIPBGame game) => game switch
    {
        HIPBGame.N100F => Game.Scooby,
        HIPBGame.BFBB => Game.BFBB,
        HIPBGame.Incredibles => Game.Incredibles,
        HIPBGame.ROTU => Game.ROTU,
        HIPBGame.Ratatouille => Game.RatProto,
        _ => Game.Unknown
    };

    private static HIPBGame MapHipbGameToEvilHop(Game game) => game switch
    {
        Game.Scooby => HIPBGame.N100F,
        Game.BFBB => HIPBGame.BFBB,
        Game.Incredibles => HIPBGame.Incredibles,
        Game.ROTU => HIPBGame.ROTU,
        Game.RatProto => HIPBGame.Ratatouille,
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

    private static string GetIniValue(string line)
    {
        int separator = line.IndexOf('=');
        if (separator < 0)
            throw new InvalidDataException($"Invalid INI line: {line}");
        return line[(separator + 1)..];
    }

    private static void AddIniAsset(string[] parts, Game game, HipPlatform platform, Section_DICT dict, List<uint> assetIDlist)
    {
        uint assetID = Convert.ToUInt32(parts[0], 16);
        string assetType = parts[1];
        var flags = (AHDRFlags)Convert.ToInt32(parts[2]);
        int align = Convert.ToInt32(parts[3]);
        string assetName = parts[4];
        string assetFileName = parts[5];
        int checksum = Convert.ToInt32(parts[6], 16);

        assetIDlist.Add(assetID);

        var adbg = new Section_ADBG(align, assetName, assetFileName, checksum);
        var ahdr = new Section_AHDR(assetID, assetType, flags, adbg, game, platform);
        if (ahdr.assetType == HipAssetType.Custom)
        {
            if (parts.Length < 8)
                throw new InvalidDataException("Custom asset type code is missing from the INI file.");
            ahdr.customAssetTypeCode = new string(Array.ConvertAll(Convert.FromHexString(parts[7]), b => (char)b));
            ahdr.GetAssetTypeCode();
        }

        dict.ATOC.AHDRList.Add(ahdr);
    }

    private static void ExtractAssetsToFolders(Section_DICT dict, string unpackFolder, bool multiFolder)
    {
        string directoryToUnpack = Path.Combine(unpackFolder, "files");

        foreach (var ahdr in dict.ATOC.AHDRList)
        {
            if (multiFolder)
                directoryToUnpack = Path.Combine(unpackFolder, ahdr.assetType.ToString());

            if (!Directory.Exists(directoryToUnpack))
                Directory.CreateDirectory(directoryToUnpack);

            string assetFileName = $"[{ahdr.assetID:X8}] {ahdr.ADBG.assetName}";
            foreach (char c in Path.GetInvalidFileNameChars())
                assetFileName = assetFileName.Replace(c, '_');

            File.WriteAllBytes(Path.Combine(directoryToUnpack, assetFileName), ahdr.data ?? []);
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
