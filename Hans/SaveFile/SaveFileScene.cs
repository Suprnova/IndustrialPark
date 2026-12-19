using IndustrialPark.Archives;
using IndustrialPark.Assets;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace IndustrialPark.SaveFile;

public static partial class SaveFileScene
{
    internal static long ReportArchiveOpenCount => ReportArchiveCache.OpenCount;
    internal static int ReportArchiveCacheCount => ReportArchiveCache.Count;
    internal static void ClearReportArchiveCache() => ReportArchiveCache.Clear();
    internal static void ResetReportArchiveOpenCount() => ReportArchiveCache.ResetOpenCount();

    public static SceneState Read(Archive archive, Platform platform, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(archive);
        return ReadCore(
            archive.LevelName,
            archive.Game,
            archive.Platform,
            platform,
            data,
            () => BuildReportArchiveDescriptor(archive));
    }

    private static SceneState Read(ReportArchiveDescriptor sceneArchive, Platform platform, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(sceneArchive);
        return ReadCore(
            sceneArchive.LevelName,
            sceneArchive.Game,
            sceneArchive.Platform,
            platform,
            data,
            () => sceneArchive);
    }

    private static SceneState ReadCore(
        string levelName,
        GameVersion archiveGame,
        Platform archivePlatform,
        Platform platform,
        byte[] data,
        Func<ReportArchiveDescriptor> getSceneDescriptor)
    {
        if (archiveGame != GameVersion.BFBB || (archivePlatform != Platform.GameCube && archivePlatform != Platform.PlayStation2) ||
            (platform != Platform.GameCube && platform != Platform.PlayStation2))
            throw new ArgumentException("Room bit reports support BFBB GameCube and PS2 saves and archives only.");

        var reader = new BitReader(data, platform.Endianness());
        var header = new List<SceneField>();
        var states = new List<SceneAssetState>();
        var paths = new List<string>();
        string error = null;
        bool complete = false;
        bool ReadField(List<SceneField> fields, string name, DataType type)
        {
            int start = reader.BitPosition;
            int width = BitWidth(type);
            if (width > reader.Buffer.Length - start)
            {
                error = $"INCOMPLETE: {name} needs {width} bits at bit {start}; only {reader.Buffer.Length - start} remain. Mapping stopped.";
                return false;
            }
            uint value = type switch
            {
                DataType.Bit1 => reader.ReadB1(),
                DataType.Bit7 => reader.ReadB7(),
                DataType.U8 => reader.ReadByte(),
                DataType.U16 or DataType.S16 => reader.ReadUInt16(),
                DataType.U32 or DataType.Float => reader.ReadUInt32(),
                _ => throw new ArgumentOutOfRangeException(nameof(type))
            };
            fields.Add(new SceneField(name, type, start, value, platform.Endianness()));
            return true;
        }
        SceneState Result() => new SceneState(levelName, data, header, states, paths, complete, reader.BitPosition, error, platform);
        if (!ReadField(header, "Scene saved", DataType.Bit1) || header[0].Bits == 0)
            return Result();
        if (!ReadField(header, "OffsetX", DataType.Float) || !ReadField(header, "OffsetY", DataType.Float))
            return Result();

        var sceneDescriptor = getSceneDescriptor();
        var packages = GetRuntimeArchives(sceneDescriptor, out complete);
        foreach (var package in packages)
            paths.Add(package.FilePath ?? "(unsaved scene HIP)");

        var loadedIDs = new HashSet<uint>();
        var assetsByKind = new Dictionary<AssetKind, List<(string FilePath, ReportAssetEntry Asset)>>();
        foreach (var package in packages)
        {
            var packageAssets = package.Assets;
            // Match PKR_FRIEND_assetIsGameDup's two exempt IDs, preserving repeated references within one package.
            for (int i = 0; i < packageAssets.Length; i++)
            {
                var asset = packageAssets[i];
                if (!loadedIDs.Contains(asset.AssetID) || asset.AssetID is 0x7AB6743A or 0x98A3F56C)
                {
                    if (!assetsByKind.TryGetValue(asset.AssetKind, out var list))
                    {
                        list = new List<(string, ReportAssetEntry)>();
                        assetsByKind[asset.AssetKind] = list;
                    }
                    list.Add((package.FilePath, asset));
                }
            }
            for (int i = 0; i < packageAssets.Length; i++)
                loadedIDs.Add(packageAssets[i].AssetID);
        }

        foreach (var entry in assetOrder)
        {
            if (!assetsByKind.TryGetValue(entry.Key, out var kindAssets))
                continue;

            foreach (var (packagePath, asset) in kindAssets)
            {
                if (!asset.HasBaseAsset)
                {
                    error = $"INCOMPLETE: [{entry.Key}] 0x{asset.AssetID:X8} {asset.AssetName} is not decoded as a base asset. Persistence cannot be determined. Mapping stopped at bit {reader.BitPosition}.";
                    return Result();
                }
                if (!asset.IsPersistent)
                    continue;
                var fields = new List<SceneField>(entry.Value.Length);
                int start = reader.BitPosition;
                foreach (var (name, type) in entry.Value)
                    if (!ReadField(fields, name, type))
                    {
                        states.Add(new SceneAssetState(packagePath, entry.Key, asset.AssetID, asset.AssetName, asset.BaseFlags, !asset.StateIsPersistent, start, fields));
                        return Result();
                    }
                states.Add(new SceneAssetState(packagePath, entry.Key, asset.AssetID, asset.AssetName, asset.BaseFlags, !asset.StateIsPersistent, start, fields));
            }
        }
        return Result();
    }

    internal static string FormatPlatformName(Platform platform) => platform switch
    {
        Platform.PlayStation2 => "PS2",
        Platform.GameCube => "GameCube",
        Platform.Xbox => "Xbox",
        _ => platform.ToString()
    };

    public static string GenerateReport(SceneState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var report = new StringBuilder();
        report.AppendLine($"BFBB {FormatPlatformName(state.SavePlatform)} room bit report");
        report.AppendLine($"Room buffer: {state.TotalBits / 8} bytes / {state.TotalBits} bits");
        report.AppendLine("Layout: zSceneSave/zSceneLoad, sInitTable followed by dynamic_types; assets in package then HIP layer/reference order.");
        report.AppendLine("Offsets are zero-based SERIAL bits, relative to this room's Data.");
        report.AppendLine(state.SavePlatform.Endianness() == Endianness.Big
            ? "For serial bit n: Data byte = 4*(n/32) + 3 - ((n%32)/8), byte bit = n%8 (LSB=0)."
            : "For serial bit n: Data byte = n/8, byte bit = n%8 (LSB=0).");
        report.AppendLine("Mapping assumes the exact game archives used by the save.");
        report.AppendLine();
        void AppendField(SceneField field) => report.AppendLine($"- bits {field.BitOffset}..{field.BitOffset + field.BitWidth - 1} [{field.Type}, {field.BitWidth} bits] {field.Name} = {field.FormattedValue}; raw={field.SerialBits()}");
        foreach (var field in state.Header)
            AppendField(field);
        if (state.Header.Count > 0 && !state.IsVisited)
        {
            report.AppendLine("Room has not been saved/visited. zSceneLoad ignores the remaining buffer; no asset state is mapped.");
            return report.ToString();
        }
        report.AppendLine();
        if (state.Packages.Count > 0)
        {
            report.AppendLine("Packages in load order:");
            foreach (var path in state.Packages)
                report.AppendLine($"- {path}");
            if (!state.CompleteContext)
                report.AppendLine("INCOMPLETE CONTEXT: Shared archives were not found. Fields below are a partial single-scene layout and may be shifted.");
            report.AppendLine();
        }
        foreach (var asset in state.Assets)
        {
            report.AppendLine($"[{asset.AssetType}] 0x{asset.AssetID:X8} {asset.Name} (base flags 0x{asset.BaseFlags:X4}{(asset.RuntimePersistent ? "; persistent at runtime" : "")}); source={Path.GetFileName(asset.Source) ?? "(unsaved)"}");
            if (asset.Fields.Count == 0 && state.Error == null)
                report.AppendLine($"- No room bits written by zSceneSave (next bit {asset.BitOffset}).");
            foreach (var field in asset.Fields)
                AppendField(field);
            report.AppendLine();
        }
        if (state.Error != null)
        {
            report.AppendLine(state.Error);
            return report.ToString();
        }
        int remaining = state.TotalBits - state.ConsumedBits;
        int setBits = new BitReader(state.CopyOriginal(), state.SavePlatform.Endianness()).Buffer.Skip(state.ConsumedBits).Count(b => b);
        report.AppendLine($"{(state.CompleteContext ? "Layout decoded" : "Partial layout decoded")}: {state.Assets.Count(a => a.Fields.Count > 0)} assets with saved fields; {state.ConsumedBits} bits consumed (including 65 header bits).");
        report.AppendLine($"Unmapped/padding: {remaining} bits starting at bit {state.ConsumedBits}; {setBits} set. Not interpreted as asset state.");
        if (setBits != 0)
            report.AppendLine("WARNING: Nonzero bits remain beyond the mapped layout. This can indicate missing assets or mismatched game archives; do not treat this as a verified mapping.");
        return report.ToString();
    }

    private static List<ReportArchiveDescriptor> GetRuntimeArchives(ReportArchiveDescriptor sceneArchive, out bool sharedArchivesFound)
    {
        var packages = new List<ReportArchiveDescriptor>();
        var directory = string.IsNullOrEmpty(sceneArchive.FilePath) ? null : new FileInfo(sceneArchive.FilePath).Directory;
        var root = directory;
        while (root != null && !File.Exists(Path.Combine(root.FullName, "boot.HIP")))
            root = root.Parent;

        sharedArchivesFound = root != null;
        if (root != null)
        {
            foreach (string relativePath in SharedArchivePaths)
                packages.Add(ReadReportArchive(Path.Combine(root.FullName, relativePath)));
        }

        if (directory != null)
        {
            string hopPath = Path.ChangeExtension(sceneArchive.FilePath, ".HOP");
            if (File.Exists(hopPath))
                packages.Add(ReadReportArchive(hopPath));
        }
        packages.Add(sceneArchive);
        return packages;
    }

    private static ReportArchiveDescriptor ReadReportArchive(string path) =>
        ReportArchiveCache.GetOrLoad(path, LoadReportArchiveDescriptor);

    private static ReportArchiveDescriptor LoadReportArchiveDescriptor(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("A game archive required for room reporting was not found.", path);

        // Only base-object types participate in zSceneSave.
        var openResult = Archive.Open(path, new ArchiveOpenOptions
        {
            ValidateMetadata = (game, platform) =>
            {
                if (game != GameVersion.BFBB || (platform != Platform.GameCube && platform != Platform.PlayStation2))
                    throw new InvalidDataException($"Room reporting requires a BFBB GameCube or PS2 archive: {path}");
            },
            AssetTypeFilter = reportAssetKinds.Contains
        });

        try
        {
            if (openResult.Errors.Count != 0)
                throw new InvalidDataException($"Unable to decode report assets in {path}: " +
                    string.Join("; ", openResult.Errors.Select(e => $"{e.assetName}: {e.reason} {e.exception}")));

            return BuildReportArchiveDescriptor(openResult.Archive);
        }
        finally
        {
            openResult.Archive?.Dispose();
        }
    }

    private static ReportArchiveDescriptor BuildReportArchiveDescriptor(Archive archive)
    {
        var entries = new List<ReportAssetEntry>();
        foreach (var host in GetAssetsInLoadOrder(archive))
        {
            if (host == null || !reportAssetKinds.Contains(host.AssetKind))
                continue;

            bool hasBaseAsset = TryGetBaseAssetPersistence(host, out ushort baseFlags, out bool stateIsPersistent, out bool isPersistent);
            entries.Add(new ReportAssetEntry(
                host.AssetID,
                host.AssetKind,
                host.AssetName,
                hasBaseAsset,
                baseFlags,
                stateIsPersistent,
                isPersistent));
        }

        return new ReportArchiveDescriptor(
            archive.CurrentFilePath,
            archive.LevelName,
            archive.Game,
            archive.Platform,
            entries.ToArray());
    }

    private static IEnumerable<AssetHost> GetAssetsInLoadOrder(Archive archive)
    {
        if (archive.AutoLayers)
            return LayerService.BuildLayers(archive.Hosts, archive.Game).SelectMany(l => l.AssetIDs).Select(archive.GetHost);

        return Enumerable.Range(0, archive.LayerCount).SelectMany(archive.GetLayerAssetIDs).Select(archive.GetHost);
    }

    private static bool TryGetBaseAssetPersistence(AssetHost host, out ushort baseFlags, out bool stateIsPersistent, out bool isPersistent)
    {
        if (host.LegacyAsset is BaseAsset legacyBase)
        {
            baseFlags = legacyBase.BaseFlags;
            stateIsPersistent = legacyBase.StateIsPersistent;
            isPersistent = stateIsPersistent ||
                legacyBase is AssetDYNA { Type: DynamicKind.Teleport or DynamicKind.Taxi or DynamicKind.Flythrough };
            return true;
        }

        if (host.EvilHopAsset is EvilHop.Assets.BaseAsset evilBase)
        {
            baseFlags = (ushort)evilBase.Physical.BaseFlags;
            stateIsPersistent = evilBase.IsPersistent;
            isPersistent = stateIsPersistent ||
                evilBase is EvilHop.Assets.DynamicAsset { Kind: DynamicKind.Teleport or DynamicKind.Taxi or DynamicKind.Flythrough } ||
                evilBase is EvilHop.Assets.TaskBoxDynamicAsset { MakesPersistent: true };
            return true;
        }

        baseFlags = 0;
        stateIsPersistent = false;
        isPersistent = false;
        return false;
    }

    internal static int BitWidth(DataType dataType) => dataType switch
    {
        DataType.Bit1 => 1,
        DataType.Bit7 => 7,
        DataType.U8 => 8,
        DataType.U16 or DataType.S16 => 16,
        DataType.U32 or DataType.Float => 32,
        _ => throw new ArgumentOutOfRangeException(nameof(dataType))
    };

    private static readonly (string, DataType)[] emptyFormat = [];
    private static readonly (string, DataType)[] baseFormat = [("Enabled", DataType.Bit1)];
    private static readonly (string, DataType)[] timerFormat = [.. baseFormat, ("State", DataType.U8), ("Seconds Left", DataType.Float)];
    private static readonly (string, DataType)[] counterFormat = [.. baseFormat, ("State", DataType.U8), ("Count", DataType.S16)];
    private static readonly (string, DataType)[] entFormat = [.. baseFormat, ("Visible", DataType.Bit1)];
    private static readonly (string, DataType)[] pickupFormat = [.. entFormat, ("State", DataType.Bit7), ("Pickup flags bit 1", DataType.Bit1)];
    private static readonly (string, DataType)[] buttonFormat = [.. entFormat, ("State is 3 (pressed)", DataType.Bit1), ("State is 1 (pressing)", DataType.Bit1)];
    private static readonly (string, DataType)[] destructibleObjectFormat = [.. entFormat, ("State", DataType.U32)];
    private static readonly (string, DataType)[] teleportBoxFormat = [.. entFormat, ("Open", DataType.Bit1), ("Current Player State", DataType.U32)];
    private static readonly (string, DataType)[] taskBoxFormat = [("State", DataType.U8)];

    private static readonly Dictionary<AssetKind, (string, DataType)[]> assetOrder = new Dictionary<AssetKind, (string, DataType)[]>
    {
        { AssetType.Trigger, entFormat },
        { AssetType.MovePoint, baseFormat },
        { AssetType.Pickup, pickupFormat },
        { AssetType.SimpleObject, entFormat },
        { AssetType.ParticleSystem, emptyFormat },
        { AssetType.ParticleEmitter, emptyFormat },
        { EvilHopExtensions.AssetTypeTrack, emptyFormat },
        { AssetType.Platform, entFormat },
        { AssetType.Pendulum, entFormat },
        { AssetType.Hangable, entFormat },
        { AssetType.DestructibleObject, destructibleObjectFormat },
        { AssetType.Boulder, emptyFormat },
        { AssetType.Villain, emptyFormat },
        { AssetType.Button, buttonFormat },
        { AssetType.Player, emptyFormat },
        { AssetType.Timer, timerFormat },
        { AssetType.Counter, counterFormat },
        { AssetType.SoundFX, baseFormat },
        { AssetType.Group, baseFormat },
        { AssetType.Portal, baseFormat },
        { AssetType.Camera, baseFormat },
        { AssetType.Surface, baseFormat },
        { AssetType.Gust, baseFormat },
        { AssetType.Volume, baseFormat },
        { AssetType.Conditional, baseFormat },
        { AssetType.LobMaster, emptyFormat },
        { AssetType.Environment, baseFormat },
        { AssetType.Dispatcher, baseFormat },
        { AssetType.UI, entFormat },
        { AssetType.UIFont, entFormat },
        { AssetType.Fog, baseFormat },
        { AssetType.Light, baseFormat },
        { AssetType.CutsceneManager, emptyFormat },
        { AssetType.ElectricArcGenerator, entFormat },
        { AssetType.Script, baseFormat },
        { AssetType.DiscoFloor, emptyFormat },
        { DynamicKind.Teleport, teleportBoxFormat },
        { DynamicKind.BusStop, emptyFormat },
        { DynamicKind.TextBox, emptyFormat },
        { DynamicKind.TalkBox, emptyFormat },
        { DynamicKind.TaskBox, taskBoxFormat },
        { DynamicKind.BoulderGenerator, emptyFormat },
        { DynamicKind.Taxi, baseFormat },
        { DynamicKind.HUDModel, emptyFormat },
        { DynamicKind.HUDMeterFont, emptyFormat },
        { DynamicKind.HUDMeterUnit, emptyFormat },
        { DynamicKind.HUDText, emptyFormat },
        { DynamicKind.BungeeHook, emptyFormat },
        { DynamicKind.Flythrough, baseFormat },
        { DynamicKind.CameraTweak, baseFormat },
    };

    private static readonly HashSet<AssetKind> reportAssetKinds = new HashSet<AssetKind>(assetOrder.Keys);

    public static (string, DataType)[] EmptyFormat => emptyFormat;
    public static (string, DataType)[] BaseFormat => baseFormat;
    public static (string, DataType)[] TimerFormat => timerFormat;
    public static (string, DataType)[] CounterFormat => counterFormat;
    public static (string, DataType)[] EntFormat => entFormat;
    public static (string, DataType)[] PickupFormat => pickupFormat;
    public static (string, DataType)[] ButtonFormat => buttonFormat;
    public static (string, DataType)[] DestructibleObjectFormat => destructibleObjectFormat;
    public static (string, DataType)[] TeleportBoxFormat => teleportBoxFormat;
    public static (string, DataType)[] TaskBoxFormat => taskBoxFormat;
    public static Dictionary<AssetKind, (string, DataType)[]> AssetOrder => assetOrder;
}