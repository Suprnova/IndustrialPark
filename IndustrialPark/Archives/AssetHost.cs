using EvilHop.Assets;
using EvilHop.Blocks;
using EvilHop.Serialization;
using IndustrialPark.Assets;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using EvilAsset = EvilHop.Assets.Asset;
using LegacyAssetModel = IndustrialPark.Assets.Asset;

namespace IndustrialPark.Archives;

/// <summary>
/// Composition-based asset host that wraps either a sealed <see cref="EvilHop.Assets.Asset"/>
/// instance or a transitional legacy <see cref="IndustrialPark.Assets.Asset"/> model without
/// subclassing concrete EvilHop types or taking SharpDX / WinForms dependencies.
/// </summary>
public sealed class AssetHost : INotifyPropertyChanged
{
    private uint assetId;
    private string assetName;
    private string assetFileName;
    private AssetFlags flags;
    private int checksum;
    private bool isSelected;
    private bool isInvisible;

    private AssetHost(
        uint assetId,
        string assetName,
        string assetFileName,
        AssetKind assetKind,
        AssetFlags flags,
        int checksum,
        GameVersion game,
        Platform platform,
        int alignment,
        string customAssetTypeCode,
        EvilAsset evilHopAsset,
        LegacyAssetModel legacyAsset,
        AssetDiagnostic? loadDiagnostic)
    {
        this.assetId = assetId;
        this.assetName = assetName ?? "";
        this.assetFileName = assetFileName ?? "";
        AssetKind = assetKind;
        this.flags = flags;
        this.checksum = checksum;
        Game = game;
        Platform = platform;
        Alignment = alignment;
        CustomAssetTypeCode = customAssetTypeCode;
        EvilHopAsset = evilHopAsset;
        LegacyAsset = legacyAsset;
        LoadDiagnostic = loadDiagnostic;
    }

    /// <summary>
    /// Hosted EvilHop asset model when decoded through <see cref="AssetCodec"/>.
    /// Null when hosted exclusively on a transitional legacy model.
    /// </summary>
    public EvilAsset EvilHopAsset { get; }

    /// <summary>
    /// Transitional legacy IndustrialPark asset model used when EvilHop 0.7.0 leaves an asset
    /// <see cref="SupportState.Untyped"/>, partially modeled, or otherwise bridged via legacy codecs.
    /// </summary>
    public LegacyAssetModel LegacyAsset { get; }

    /// <summary>
    /// Diagnostic returned by <see cref="AssetCodec.Read"/> if decoding degraded or reported an issue.
    /// </summary>
    public AssetDiagnostic? LoadDiagnostic { get; }

    /// <summary>
    /// Codec support state reported by EvilHop for the hosted asset.
    /// Returns <see cref="SupportState.Untyped"/> when no EvilHop asset is hosted.
    /// </summary>
    public SupportState SupportState => EvilHopAsset?.Support ?? SupportState.Untyped;

    /// <summary>
    /// True when this host carries a non-degraded <see cref="EvilHop.Assets.Asset"/>
    /// (<see cref="SupportState.Typed"/> or <see cref="SupportState.Payload"/>).
    /// </summary>
    public bool IsEvilHopBacked => EvilHopAsset != null && EvilHopAsset.Support != SupportState.Untyped;

    /// <summary>
    /// True when this host carries a transitional legacy <see cref="IndustrialPark.Assets.Asset"/>.
    /// </summary>
    public bool IsTransitionalLegacyBacked => LegacyAsset != null;

    public AssetKind AssetKind { get; }

    public AssetType AssetType => AssetKind.AssetType;

    public GameVersion Game { get; }

    public Platform Platform { get; }

    public int Alignment { get; }

    public string CustomAssetTypeCode { get; }

    public uint AssetID
    {
        get => LegacyAsset?.assetID ?? EvilHopAsset?.Id.Value ?? assetId;
        set
        {
            if (AssetID == value)
                return;

            assetId = value;
            if (EvilHopAsset != null)
                EvilHopAsset.Id = new AssetId(value);
            if (LegacyAsset != null)
                LegacyAsset.assetID = value;

            OnPropertyChanged();
        }
    }

    public string AssetName
    {
        get => LegacyAsset != null
            ? LegacyAsset.assetName ?? ""
            : EvilHopAsset != null
                ? EvilHopAsset.Name ?? ""
                : assetName;
        set
        {
            var normalized = value ?? "";
            if (AssetName == normalized)
                return;

            assetName = normalized;
            if (EvilHopAsset != null)
                EvilHopAsset.Name = normalized;
            if (LegacyAsset != null)
                LegacyAsset.assetName = normalized;

            OnPropertyChanged();
        }
    }

    public string AssetFileName
    {
        get => LegacyAsset != null
            ? LegacyAsset.assetFileName ?? ""
            : EvilHopAsset != null
                ? EvilHopAsset.FileName ?? ""
                : assetFileName;
        set
        {
            var normalized = value ?? "";
            if (AssetFileName == normalized)
                return;

            assetFileName = normalized;
            if (EvilHopAsset != null)
                EvilHopAsset.FileName = normalized;
            if (LegacyAsset != null)
                LegacyAsset.assetFileName = normalized;

            OnPropertyChanged();
        }
    }

    public AssetFlags Flags
    {
        get => LegacyAsset != null
            ? LegacyAsset.flags
            : EvilHopAsset != null
                ? EvilHopAsset.Physical.Flags
                : flags;
        set
        {
            if (Flags == value)
                return;

            flags = value;
            if (EvilHopAsset != null)
                EvilHopAsset.Physical.Flags = value;
            if (LegacyAsset != null)
                LegacyAsset.flags = value;

            OnPropertyChanged();
        }
    }

    public int Checksum
    {
        get => LegacyAsset != null
            ? LegacyAsset.checksum
            : EvilHopAsset != null
                ? unchecked((int)EvilHopAsset.Physical.Checksum)
                : checksum;
        set
        {
            if (Checksum == value)
                return;

            checksum = value;
            if (EvilHopAsset != null)
                EvilHopAsset.Physical.Checksum = unchecked((uint)value);
            if (LegacyAsset != null)
                LegacyAsset.checksum = value;

            OnPropertyChanged();
        }
    }

    public bool IsSelected
    {
        get => LegacyAsset?.isSelected ?? isSelected;
        set
        {
            if (IsSelected == value)
                return;

            isSelected = value;
            if (LegacyAsset != null)
                LegacyAsset.isSelected = value;

            OnPropertyChanged();
        }
    }

    public bool IsInvisible
    {
        get => LegacyAsset?.isInvisible ?? isInvisible;
        set
        {
            if (IsInvisible == value)
                return;

            isInvisible = value;
            if (LegacyAsset != null)
                LegacyAsset.isInvisible = value;

            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler PropertyChanged;

    /// <summary>
    /// Mirrors legacy <see cref="IndustrialPark.Assets.Asset.PropertyChanged"/> notifications
    /// (<c>hard == true</c> when structural or resource reloads are required).
    /// </summary>
    public event Action<bool> AssetPropertyChanged;

    public void NotifyAssetChanged(bool hard = false)
    {
        LegacyAsset?.InvokePropertyChanged(hard);
        AssetPropertyChanged?.Invoke(hard);
        OnPropertyChanged(nameof(EvilHopAsset));
    }

    public bool TryGetEvilHopAsset<T>(out T asset) where T : EvilAsset
    {
        if (EvilHopAsset is T typed)
        {
            asset = typed;
            return true;
        }

        asset = null;
        return false;
    }

    public bool TryGetLegacyAsset<T>(out T asset) where T : LegacyAssetModel
    {
        if (LegacyAsset is T typed)
        {
            asset = typed;
            return true;
        }

        asset = null;
        return false;
    }

    public static AssetHost FromEvilHop(
        EvilAsset evilHopAsset,
        GameVersion game,
        Platform platform,
        AssetFlags? flags = null,
        int? checksum = null,
        int? alignment = null,
        AssetKind? assetKindOverride = null,
        string customAssetTypeCode = null)
    {
        ArgumentNullException.ThrowIfNull(evilHopAsset);

        var kind = assetKindOverride ?? ResolveAssetKind(evilHopAsset);
        var resolvedFlags = flags ?? evilHopAsset.Physical.Flags;
        var resolvedChecksum = checksum ?? unchecked((int)evilHopAsset.Physical.Checksum);
        var resolvedAlignment = alignment ?? evilHopAsset.Physical.Alignment;

        if (flags.HasValue)
            evilHopAsset.Physical.Flags = resolvedFlags;
        if (checksum.HasValue)
            evilHopAsset.Physical.Checksum = unchecked((uint)resolvedChecksum);

        return new AssetHost(
            evilHopAsset.Id.Value,
            evilHopAsset.Name ?? "",
            evilHopAsset.FileName ?? "",
            kind,
            resolvedFlags,
            resolvedChecksum,
            game,
            platform,
            resolvedAlignment,
            customAssetTypeCode,
            evilHopAsset,
            legacyAsset: null,
            loadDiagnostic: null);
    }

    public static AssetHost FromLegacy(LegacyAssetModel legacyAsset, Platform platform, int alignment = 0)
    {
        ArgumentNullException.ThrowIfNull(legacyAsset);

        var host = new AssetHost(
            legacyAsset.assetID,
            legacyAsset.assetName ?? "",
            legacyAsset.assetFileName ?? "",
            legacyAsset.AssetKind,
            legacyAsset.flags,
            legacyAsset.checksum,
            legacyAsset.game,
            platform,
            alignment,
            legacyAsset.assetType.IsKnownAssetType() ? null : legacyAsset.assetType.GetCode(),
            evilHopAsset: null,
            legacyAsset,
            loadDiagnostic: null)
        {
            isSelected = legacyAsset.isSelected,
            isInvisible = legacyAsset.isInvisible
        };

        return host;
    }

    /// <summary>
    /// Creates an <see cref="AssetHost"/> from a serialized <see cref="AssetRecord"/>.
    /// When <paramref name="preferEvilHop"/> is true and EvilHop 0.7.0 declares non-<see cref="SupportState.Untyped"/>
    /// support for the asset type / dynamic kind, decodes via <see cref="AssetCodec.Read"/>; otherwise
    /// falls back cleanly to <paramref name="legacyFallback"/> when supplied.
    /// </summary>
    public static AssetHost FromRecord(
        AssetRecord record,
        bool preferEvilHop = true,
        Func<AssetRecord, LegacyAssetModel> legacyFallback = null)
    {
        ArgumentNullException.ThrowIfNull(record);

        var game = record.Game
            ?? throw new InvalidOperationException($"Asset '{record.AssetName}' [{record.AssetID:X8}] does not specify a GameVersion.");
        var platform = record.Platform
            ?? throw new InvalidOperationException($"Asset '{record.AssetName}' [{record.AssetID:X8}] does not specify a Platform.");

        AssetDiagnostic? diagnostic = null;
        EvilAsset decoded = null;

        if (preferEvilHop && IsEvilHopSupported(record, game, platform))
        {
            var serializer = Serializer.Create(game, platform);
            var header = BuildEvilHopHeader(serializer, record);
            decoded = AssetCodec.Read(record.Data ?? [], header, serializer.Profile, out diagnostic);

            if (decoded != null && decoded.Support != SupportState.Untyped && diagnostic == null)
            {
                return new AssetHost(
                    record.AssetID,
                    record.AssetName ?? "",
                    record.AssetFileName ?? "",
                    record.AssetKind,
                    record.Flags,
                    record.Checksum,
                    game,
                    platform,
                    record.Alignment,
                    record.CustomAssetTypeCode,
                    decoded,
                    legacyAsset: null,
                    loadDiagnostic: null);
            }
        }

        if (legacyFallback != null)
        {
            var legacy = legacyFallback(record);
            if (legacy != null)
            {
                return new AssetHost(
                    record.AssetID,
                    record.AssetName ?? "",
                    record.AssetFileName ?? "",
                    record.AssetKind,
                    record.Flags,
                    record.Checksum,
                    game,
                    platform,
                    record.Alignment,
                    record.CustomAssetTypeCode,
                    evilHopAsset: null,
                    legacy,
                    loadDiagnostic: diagnostic)
                {
                    isSelected = legacy.isSelected,
                    isInvisible = legacy.isInvisible
                };
            }
        }

        // No legacy fallback provided: host whatever EvilHop produced (including Untyped GenericAsset / GenericDynamicAsset).
        if (decoded != null)
        {
            return new AssetHost(
                record.AssetID,
                record.AssetName ?? "",
                record.AssetFileName ?? "",
                record.AssetKind,
                record.Flags,
                record.Checksum,
                game,
                platform,
                record.Alignment,
                record.CustomAssetTypeCode,
                decoded,
                legacyAsset: null,
                loadDiagnostic: diagnostic);
        }

        var fallbackSerializer = Serializer.Create(game, platform);
        var fallbackHeader = BuildEvilHopHeader(fallbackSerializer, record);
        var fallbackAsset = AssetCodec.Read(record.Data ?? [], fallbackHeader, fallbackSerializer.Profile, out var fallbackDiag);

        return new AssetHost(
            record.AssetID,
            record.AssetName ?? "",
            record.AssetFileName ?? "",
            record.AssetKind,
            record.Flags,
            record.Checksum,
            game,
            platform,
            record.Alignment,
            record.CustomAssetTypeCode,
            fallbackAsset,
            legacyAsset: null,
            loadDiagnostic: fallbackDiag ?? diagnostic);
    }

    /// <summary>
    /// Queries <see cref="AssetSupport.Of"/> for the given <see cref="AssetRecord"/> without decoding its body.
    /// </summary>
    public static SupportState GetEvilHopSupport(AssetRecord record, GameVersion game, Platform platform)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (record.AssetKind.IsJspInfo)
            return SupportState.Untyped;

        if (record.AssetKind.IsDynamic)
        {
            if (record.AssetKind.DynamicKind is not { } dynamicKind)
                return SupportState.Untyped;

            if (!TryReadDynamicVersion(record.Data, platform, out short version))
                return SupportState.Untyped;

            return AssetSupport.Of(dynamicKind, game, version);
        }

        if (!record.AssetType.IsKnownAssetType())
            return SupportState.Untyped;

        return AssetSupport.Of(record.AssetType, game);
    }

    public static bool IsEvilHopSupported(AssetRecord record, GameVersion game, Platform platform) =>
        GetEvilHopSupport(record, game, platform) != SupportState.Untyped;

    /// <summary>
    /// Serializes the hosted asset back into an <see cref="AssetRecord"/> using
    /// <see cref="AssetCodec.Write"/> when EvilHop-backed, or the transitional legacy serializer otherwise.
    /// </summary>
    public AssetRecord ToAssetRecord() => ToAssetRecord(Game, Platform);

    /// <summary>
    /// Serializes the hosted asset back into an <see cref="AssetRecord"/> for the specified
    /// <paramref name="game"/> and <paramref name="platform"/> using <see cref="AssetCodec.Write"/>
    /// when EvilHop-backed, or the transitional legacy serializer otherwise.
    /// </summary>
    public AssetRecord ToAssetRecord(GameVersion game, Platform platform)
    {
        if (EvilHopAsset != null)
        {
            var id = AssetID;
            var name = AssetName;
            var fileName = AssetFileName;
            var currentFlags = Flags;
            var currentChecksum = Checksum;

            EvilHopAsset.Id = new AssetId(id);
            EvilHopAsset.Name = name;
            EvilHopAsset.FileName = fileName;
            EvilHopAsset.Physical.Flags = currentFlags;
            EvilHopAsset.Physical.Checksum = unchecked((uint)currentChecksum);
            EvilHopAsset.Physical.Alignment = Alignment;

            var profile = Serializer.Create(game, platform).Profile;
            var data = AssetCodec.Write(EvilHopAsset, profile);

            return new AssetRecord
            {
                AssetID = id,
                AssetKind = AssetKind,
                Flags = currentFlags,
                AssetName = name,
                AssetFileName = fileName,
                Checksum = currentChecksum,
                CustomAssetTypeCode = CustomAssetTypeCode,
                Data = data,
                Game = game,
                Platform = platform,
                Alignment = Alignment,
                FileSize = data.Length
            };
        }

        if (LegacyAsset != null)
        {
            LegacyAsset.SetGame(game);
            return AssetService.BuildAssetRecord(LegacyAsset, platform) with
            {
                Alignment = Alignment,
                CustomAssetTypeCode = CustomAssetTypeCode ?? (AssetType.IsKnownAssetType() ? null : AssetType.GetCode())
            };
        }

        throw new InvalidOperationException($"AssetHost '{AssetName}' [{AssetID:X8}] does not host an EvilHop or legacy asset.");
    }

    public override string ToString() => $"{AssetName} [{AssetID:X8}]";

    private static AssetKind ResolveAssetKind(EvilAsset asset) =>
        asset is DynamicAsset dyna
            ? AssetKind.FromDynamic(dyna.Kind)
            : new AssetKind(asset.Type);

    private static AssetHeader BuildEvilHopHeader(Serializer serializer, AssetRecord record)
    {
        var header = serializer.CreateBlock<AssetHeader>();
        header.Id = record.AssetID;
        header.Type = record.AssetType;
        header.Size = (uint)(record.Data?.Length ?? 0);
        header.Flags = record.Flags;

        var debug = serializer.CreateBlock<AssetDebug>();
        debug.Alignment = record.Alignment;
        debug.Name = record.AssetName ?? "";
        debug.FileName = record.AssetFileName ?? "";
        debug.Checksum = unchecked((uint)record.Checksum);
        header.Debug = debug;

        return header;
    }

    private static bool TryReadDynamicVersion(byte[] data, Platform platform, out short version)
    {
        if (data == null || data.Length < 14)
        {
            version = 0;
            return false;
        }

        version = platform == Platform.GameCube
            ? BinaryPrimitives.ReadInt16BigEndian(data.AsSpan(12, 2))
            : BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(12, 2));
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
