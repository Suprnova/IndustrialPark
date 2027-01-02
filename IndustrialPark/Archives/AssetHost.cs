using EvilHop.Assets;
using EvilHop.Blocks;
using EvilHop.Serialization;
using IndustrialPark.Assets;
using System;
using System.Buffers.Binary;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using IndustrialPark.AssetEditors;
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
        AssetDiagnostic? loadDiagnostic,
        FormatProfile formatProfile = null)
    {
        this.assetId = assetId;
        this.assetName = assetName ?? "";
        this.assetFileName = assetFileName ?? "";
        AssetKind = assetKind;
        this.flags = flags;
        this.checksum = checksum;
        Game = game;
        Platform = platform;
        FormatProfile = ResolveProfile(formatProfile, game, platform);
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
    /// Transitional legacy IndustrialPark asset model used when EvilHop 0.9.0 leaves an asset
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

    /// <summary>
    /// True when this host's transitional legacy asset is canonically backed by an EvilHop
    /// <see cref="PayloadAsset"/> (such as <see cref="AssetWithData"/> or payload <see cref="AssetGeneric"/>).
    /// </summary>
    internal bool HasBackingPayloadAsset => LegacyAsset is IPayloadBackedAsset { BackingPayloadAsset: not null };

    internal bool TryGetBackingEvilHopAsset(out EvilAsset asset)
    {
        if (IsEvilHopBacked && EvilHopAsset != null)
        {
            asset = EvilHopAsset;
            return true;
        }

        if (LegacyAsset is IPayloadBackedAsset { BackingPayloadAsset: { } payload })
        {
            asset = payload;
            return true;
        }

        asset = null;
        return false;
    }

    public bool TryGetPayloadBytes(out byte[] data)
    {
        if (EvilHopAsset is PayloadAsset evilPayload)
        {
            data = evilPayload.GetPayloadBytes();
            return true;
        }

        if (LegacyAsset is AssetWithData legacyWithData)
        {
            data = legacyWithData.Data;
            return true;
        }

        if (LegacyAsset is AssetGeneric legacyGeneric)
        {
            data = legacyGeneric.Data;
            return true;
        }

        data = null;
        return false;
    }

    public bool TrySetPayloadBytes(byte[] data)
    {
        if (EvilHopAsset is PayloadAsset evilPayload)
        {
            evilPayload.SetPayloadBytes(data);
            return true;
        }

        if (LegacyAsset is AssetWithData legacyWithData)
        {
            legacyWithData.Data = data;
            return true;
        }

        if (LegacyAsset is AssetGeneric legacyGeneric)
        {
            legacyGeneric.Data = data;
            return true;
        }

        return false;
    }

    public AssetKind AssetKind { get; }

    public AssetType AssetType => AssetKind.AssetType;

    public GameVersion Game { get; private set; }

    public Platform Platform { get; private set; }

    public FormatProfile FormatProfile { get; private set; }

    public void SetGame(GameVersion game)
    {
        if (Game != game)
        {
            Game = game;
            if (FormatProfile == null || FormatProfile.Game != game)
                FormatProfile = EvilHopSerializerCache.GetDefaultProfile(game, Platform);
            OnPropertyChanged(nameof(Game));
            OnPropertyChanged(nameof(FormatProfile));
        }

        LegacyAsset?.SetGame(game);
    }

    public void SetPlatform(Platform platform)
    {
        if (Platform == platform)
            return;

        Platform = platform;
        FormatProfile = ResolveProfile(FormatProfile, Game, platform);
        OnPropertyChanged(nameof(Platform));
        OnPropertyChanged(nameof(FormatProfile));
    }

    public void SetArchiveTarget(GameVersion game, Platform platform, FormatProfile formatProfile = null)
    {
        SetGame(game);
        SetPlatform(platform);

        var resolvedProfile = ResolveProfile(formatProfile ?? FormatProfile, game, platform);
        if (!Equals(FormatProfile, resolvedProfile))
        {
            FormatProfile = resolvedProfile;
            OnPropertyChanged(nameof(FormatProfile));
        }
    }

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
            {
                var newId = new AssetId(value);
                EvilHopAsset.Id = newId;
                EvilHopSelfIdSync.Sync(EvilHopAsset, newId, preserveExistingSpecialIds: false);
            }
            if (LegacyAsset != null)
                LegacyAsset.assetID = value;

            OnPropertyChanged();
        }
    }

    internal void SyncEmbeddedSelfIds(bool force = false)
    {
        if (EvilHopAsset == null)
            return;

        var id = new AssetId(AssetID);
        EvilHopAsset.Id = id;
        EvilHopSelfIdSync.Sync(EvilHopAsset, id, preserveExistingSpecialIds: !force);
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
        string customAssetTypeCode = null,
        FormatProfile formatProfile = null)
    {
        ArgumentNullException.ThrowIfNull(evilHopAsset);

        var kind = assetKindOverride ?? ResolveAssetKind(evilHopAsset);
        AssetFlags resolvedFlags;
        if (flags.HasValue)
        {
            resolvedFlags = flags.Value;
            evilHopAsset.Physical.Flags = resolvedFlags;
        }
        else if (evilHopAsset.Physical.Flags != AssetFlags.None)
        {
            resolvedFlags = evilHopAsset.Physical.Flags;
        }
        else
        {
            resolvedFlags = AssetService.AssetFlagsFromAssetType(kind, game, platform);
            evilHopAsset.Physical.Flags = resolvedFlags;
        }
        var resolvedChecksum = checksum ?? unchecked((int)evilHopAsset.Physical.Checksum);
        var resolvedAlignment = alignment ?? evilHopAsset.Physical.Alignment;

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
            loadDiagnostic: null,
            formatProfile: formatProfile);
    }

    public static AssetHost FromLegacy(LegacyAssetModel legacyAsset, Platform platform, int alignment = 0, FormatProfile formatProfile = null)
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
            loadDiagnostic: null,
            formatProfile: formatProfile)
        {
            isSelected = legacyAsset.isSelected,
            isInvisible = legacyAsset.isInvisible
        };

        return host;
    }

    /// <summary>
    /// Adopts a diagnostic-free, non-<see cref="SupportState.Untyped"/> <see cref="EvilAsset"/>
    /// that was already decoded from <paramref name="record"/> with <paramref name="formatProfile"/>,
    /// preserving all <see cref="AssetRecord"/> metadata without re-decoding.
    /// </summary>
    internal static AssetHost FromPreDecodedRecord(
        AssetRecord record,
        EvilAsset preDecodedAsset,
        FormatProfile formatProfile = null)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(preDecodedAsset);
        if (preDecodedAsset.Support == SupportState.Untyped)
            throw new ArgumentException("Pre-decoded EvilHop asset must not be Untyped.", nameof(preDecodedAsset));

        var game = record.Game
            ?? throw new InvalidOperationException($"Asset '{record.AssetName}' [{record.AssetID:X8}] does not specify a GameVersion.");
        var platform = record.Platform
            ?? throw new InvalidOperationException($"Asset '{record.AssetName}' [{record.AssetID:X8}] does not specify a Platform.");
        var resolvedProfile = ResolveProfile(formatProfile, game, platform);

        EvilHopSelfIdSync.Sync(preDecodedAsset, new AssetId(record.AssetID), preserveExistingSpecialIds: true);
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
            preDecodedAsset,
            legacyAsset: null,
            loadDiagnostic: null,
            formatProfile: resolvedProfile);
    }

    /// <summary>
    /// Creates an <see cref="AssetHost"/> from a serialized <see cref="AssetRecord"/>.
    /// When <paramref name="preferEvilHop"/> is true and EvilHop 0.9.0 declares non-<see cref="SupportState.Untyped"/>
    /// support for the asset type / dynamic kind, decodes via <see cref="AssetCodec.Read"/>; otherwise
    /// falls back cleanly to <paramref name="legacyFallback"/> when supplied.
    /// </summary>
    public static AssetHost FromRecord(
        AssetRecord record,
        bool preferEvilHop = true,
        Func<AssetRecord, LegacyAssetModel> legacyFallback = null,
        FormatProfile formatProfile = null)
    {
        ArgumentNullException.ThrowIfNull(record);

        var game = record.Game
            ?? throw new InvalidOperationException($"Asset '{record.AssetName}' [{record.AssetID:X8}] does not specify a GameVersion.");
        var platform = record.Platform
            ?? throw new InvalidOperationException($"Asset '{record.AssetName}' [{record.AssetID:X8}] does not specify a Platform.");
        var resolvedProfile = ResolveProfile(formatProfile, game, platform);

        AssetDiagnostic? diagnostic = null;
        EvilAsset decoded = null;

        if (preferEvilHop && IsEvilHopSupported(record, game, platform))
        {
            var serializer = EvilHopSerializerCache.GetSerializer(resolvedProfile);
            var header = BuildEvilHopHeader(serializer, record);
            decoded = AssetCodec.Read(record.Data ?? [], header, resolvedProfile, out diagnostic);

            if (decoded != null && decoded.Support != SupportState.Untyped && diagnostic == null)
            {
                EvilHopSelfIdSync.Sync(decoded, new AssetId(record.AssetID), preserveExistingSpecialIds: true);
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
                    loadDiagnostic: null,
                    formatProfile: resolvedProfile);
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
                    loadDiagnostic: diagnostic,
                    formatProfile: resolvedProfile)
                {
                    isSelected = legacy.isSelected,
                    isInvisible = legacy.isInvisible
                };
            }
        }

        // No legacy fallback provided: host whatever EvilHop produced (including Untyped GenericAsset / GenericDynamicAsset).
        if (decoded != null)
        {
            EvilHopSelfIdSync.Sync(decoded, new AssetId(record.AssetID), preserveExistingSpecialIds: true);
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
                loadDiagnostic: diagnostic,
                formatProfile: resolvedProfile);
        }

        var fallbackSerializer = EvilHopSerializerCache.GetSerializer(resolvedProfile);
        var fallbackHeader = BuildEvilHopHeader(fallbackSerializer, record);
        var fallbackAsset = AssetCodec.Read(record.Data ?? [], fallbackHeader, resolvedProfile, out var fallbackDiag);
        EvilHopSelfIdSync.Sync(fallbackAsset, new AssetId(record.AssetID), preserveExistingSpecialIds: true);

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
            loadDiagnostic: fallbackDiag ?? diagnostic,
            formatProfile: resolvedProfile);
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
    /// when EvilHop-backed (unless <paramref name="includePayload"/> is <see langword="false"/>),
    /// or the transitional legacy serializer otherwise.
    /// </summary>
    public AssetRecord ToAssetRecord(GameVersion game, Platform platform, bool includePayload = true)
    {
        if (EvilHopAsset != null)
        {
            var id = AssetID;
            var name = AssetName;
            var fileName = AssetFileName;
            var currentFlags = Flags;
            var currentChecksum = Checksum;

            byte[] data = null;
            if (includePayload)
            {
                var assetIdValue = new AssetId(id);
                EvilHopAsset.Id = assetIdValue;
                EvilHopAsset.Name = name;
                EvilHopAsset.FileName = fileName;
                EvilHopAsset.Physical.Flags = currentFlags;
                EvilHopAsset.Physical.Checksum = unchecked((uint)currentChecksum);
                EvilHopAsset.Physical.Alignment = Alignment;
                EvilHopSelfIdSync.Sync(EvilHopAsset, assetIdValue, preserveExistingSpecialIds: true);
                EvilHopEffectDynamicSync.SyncPolymorphicDiscriminators(EvilHopAsset, game);

                var profile = ResolveProfile(FormatProfile, game, platform);
                data = AssetCodec.Write(EvilHopAsset, profile);
            }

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
                FileSize = data?.Length ?? 0
            };
        }

        if (LegacyAsset != null)
        {
            LegacyAsset.SetGame(game);
            if (!includePayload)
            {
                return new AssetRecord
                {
                    AssetID = LegacyAsset.assetID,
                    AssetKind = LegacyAsset.AssetKind,
                    Flags = LegacyAsset.flags,
                    AssetName = LegacyAsset.assetName,
                    AssetFileName = LegacyAsset.assetFileName,
                    Checksum = LegacyAsset.checksum,
                    CustomAssetTypeCode = CustomAssetTypeCode ?? (AssetType.IsKnownAssetType() ? null : AssetType.GetCode()),
                    Data = null,
                    Game = game,
                    Platform = platform,
                    Alignment = Alignment,
                    FileSize = 0
                };
            }

            return AssetService.BuildAssetRecord(LegacyAsset, platform) with
            {
                Alignment = Alignment,
                CustomAssetTypeCode = CustomAssetTypeCode ?? (AssetType.IsKnownAssetType() ? null : AssetType.GetCode())
            };
        }

        throw new InvalidOperationException($"AssetHost '{AssetName}' [{AssetID:X8}] does not host an EvilHop or legacy asset.");
    }

    public bool HasReference(uint assetID)
    {
        if (LegacyAsset != null)
            return LegacyAsset.HasReference(assetID);

        if (EvilHopAsset == null)
            return false;

        AssetMetadataRegistration.EnsureRegistered();
        HashSet<EvilHopReferenceTraversal.VisitKey> visited = EvilHopReferenceTraversal.RentVisitedSet();
        try
        {
            return EvilHopReferenceTraversal.HasReference(EvilHopAsset, assetID, visited);
        }
        finally
        {
            EvilHopReferenceTraversal.ReturnVisitedSet(visited);
        }
    }

    public List<uint> GetHierarchy()
    {
        if (LegacyAsset != null)
            return LegacyAsset.GetHierarchy();

        var hierarchy = new List<uint>();
        if (EvilHopAsset == null)
            return hierarchy;

        AssetMetadataRegistration.EnsureRegistered();
        HashSet<uint> seenIds = EvilHopReferenceTraversal.RentSeenIdsSet();
        HashSet<EvilHopReferenceTraversal.VisitKey> visited = EvilHopReferenceTraversal.RentVisitedSet();
        try
        {
            EvilHopReferenceTraversal.CollectHierarchy(EvilHopAsset, hierarchy, seenIds, visited);
        }
        finally
        {
            EvilHopReferenceTraversal.ReturnVisitedSet(visited);
            EvilHopReferenceTraversal.ReturnSeenIdsSet(seenIds);
        }
        return hierarchy;
    }

    internal void CollectHierarchy(HashSet<uint> target)
    {
        if (target == null)
            return;

        if (LegacyAsset != null)
        {
            List<uint> legacyHierarchy = LegacyAsset.GetHierarchy();
            for (int i = 0; i < legacyHierarchy.Count; i++)
                target.Add(legacyHierarchy[i]);
            return;
        }

        if (EvilHopAsset == null)
            return;

        AssetMetadataRegistration.EnsureRegistered();
        HashSet<EvilHopReferenceTraversal.VisitKey> visited = EvilHopReferenceTraversal.RentVisitedSet();
        try
        {
            EvilHopReferenceTraversal.CollectHierarchy(EvilHopAsset, hierarchy: null, seenIds: target, visited);
        }
        finally
        {
            EvilHopReferenceTraversal.ReturnVisitedSet(visited);
        }
    }

    public bool ReplaceReferences(uint oldAssetId, uint newAssetId)
    {
        if (LegacyAsset != null)
            return LegacyAsset.ReplaceReferences(oldAssetId, newAssetId);

        if (EvilHopAsset == null || oldAssetId == 0 || oldAssetId == newAssetId)
            return false;

        AssetMetadataRegistration.EnsureRegistered();
        HashSet<EvilHopReferenceTraversal.VisitKey> visited = EvilHopReferenceTraversal.RentVisitedSet();
        try
        {
            return EvilHopReferenceTraversal.ReplaceReferences(EvilHopAsset, oldAssetId, newAssetId, visited);
        }
        finally
        {
            EvilHopReferenceTraversal.ReturnVisitedSet(visited);
        }
    }

    public bool ReplaceReferences(IReadOnlyDictionary<uint, uint> replacements)
    {
        if (replacements == null || replacements.Count == 0)
            return false;

        if (LegacyAsset != null)
        {
            bool replaced = false;
            foreach ((uint oldAssetId, uint newAssetId) in replacements)
            {
                if (oldAssetId != 0 && oldAssetId != newAssetId && LegacyAsset.ReplaceReferences(oldAssetId, newAssetId))
                    replaced = true;
            }
            return replaced;
        }

        if (EvilHopAsset == null)
            return false;

        AssetMetadataRegistration.EnsureRegistered();
        HashSet<EvilHopReferenceTraversal.VisitKey> visited = EvilHopReferenceTraversal.RentVisitedSet();
        try
        {
            return EvilHopReferenceTraversal.ReplaceReferences(EvilHopAsset, replacements, visited);
        }
        finally
        {
            EvilHopReferenceTraversal.ReturnVisitedSet(visited);
        }
    }

    public override string ToString() => $"{AssetName} [{AssetID:X8}]";

    private static FormatProfile ResolveProfile(FormatProfile formatProfile, GameVersion game, Platform platform) =>
        EvilHopSerializerCache.ResolveProfile(formatProfile, game, platform);

    private static AssetKind ResolveAssetKind(EvilAsset asset) =>
        asset is DynamicAsset dyna
            ? AssetKind.FromDynamic(dyna.Kind)
            : new AssetKind(asset.Type);

    internal static AssetHeader BuildEvilHopHeader(Serializer serializer, AssetRecord record)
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
