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
    /// Transitional legacy IndustrialPark asset model used when EvilHop 0.8.0 leaves an asset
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

    public GameVersion Game { get; private set; }

    public Platform Platform { get; private set; }

    public FormatProfile FormatProfile { get; private set; }

    public void SetGame(GameVersion game)
    {
        if (Game != game)
        {
            Game = game;
            if (FormatProfile == null || FormatProfile.Game != game)
                FormatProfile = Serializer.Create(game, Platform).Profile;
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
    /// Creates an <see cref="AssetHost"/> from a serialized <see cref="AssetRecord"/>.
    /// When <paramref name="preferEvilHop"/> is true and EvilHop 0.8.0 declares non-<see cref="SupportState.Untyped"/>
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
            var serializer = Serializer.Create(resolvedProfile);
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

        var fallbackSerializer = Serializer.Create(resolvedProfile);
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

        var visited = new HashSet<VisitKey>(VisitKeyComparer.Instance);
        return HasReferenceInObject(EvilHopAsset, assetID, visited);
    }

    public List<uint> GetHierarchy()
    {
        if (LegacyAsset != null)
            return LegacyAsset.GetHierarchy();

        var hierarchy = new List<uint>();
        if (EvilHopAsset == null)
            return hierarchy;

        var seenIds = new HashSet<uint>();
        var visited = new HashSet<VisitKey>(VisitKeyComparer.Instance);
        CollectHierarchyFromObject(EvilHopAsset, hierarchy, seenIds, visited);
        return hierarchy;
    }

    public bool ReplaceReferences(uint oldAssetId, uint newAssetId)
    {
        if (LegacyAsset != null)
            return LegacyAsset.ReplaceReferences(oldAssetId, newAssetId);

        if (EvilHopAsset == null || oldAssetId == 0 || oldAssetId == newAssetId)
            return false;

        var visited = new HashSet<VisitKey>(VisitKeyComparer.Instance);
        return ReplaceReferencesInObject(EvilHopAsset, oldAssetId, newAssetId, visited);
    }

    public override string ToString() => $"{AssetName} [{AssetID:X8}]";

    private readonly record struct VisitKey(object Instance, Type ViewType);

    private sealed class VisitKeyComparer : IEqualityComparer<VisitKey>
    {
        public static VisitKeyComparer Instance { get; } = new();

        public bool Equals(VisitKey x, VisitKey y) =>
            ReferenceEquals(x.Instance, y.Instance) && x.ViewType == y.ViewType;

        public int GetHashCode(VisitKey obj) =>
            HashCode.Combine(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj.Instance), obj.ViewType);
    }

    private static IEnumerable<PropertyInfo> GetPropertiesForView(Type viewType)
    {
        if (!viewType.IsInterface)
            return viewType.GetProperties(BindingFlags.Public | BindingFlags.Instance);

        var props = new List<PropertyInfo>();
        var seen = new HashSet<PropertyInfo>();
        foreach (var p in viewType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (seen.Add(p))
                props.Add(p);
        }
        foreach (var iface in viewType.GetInterfaces())
        {
            foreach (var p in iface.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (seen.Add(p))
                    props.Add(p);
            }
        }
        return props;
    }

    private static Type ResolveNestedViewType(PropertyInfo prop) =>
        prop.Name == "Physical" && prop.PropertyType.IsInterface ? prop.PropertyType : null;

    private static bool HasReferenceInObject(object instance, uint targetAssetId, HashSet<VisitKey> visited, Type viewType = null)
    {
        if (instance == null)
            return false;

        if (instance is AssetId directId)
            return directId.Value == targetAssetId;

        Type runtimeType = instance.GetType();
        if (IsSkippedReferenceTraversalType(runtimeType))
            return false;

        if (!runtimeType.IsValueType && !visited.Add(new VisitKey(instance, viewType)))
            return false;

        if (viewType == null)
        {
            if (instance is IHasModel hasModel && hasModel.ModelId.Value == targetAssetId)
                return true;
            if (instance is IHasSurface hasSurface && hasSurface.SurfaceId.Value == targetAssetId)
                return true;
            if (instance is IHasAnimList hasAnimList && hasAnimList.AnimListId.Value == targetAssetId)
                return true;
        }

        foreach (PropertyInfo prop in GetPropertiesForView(viewType ?? runtimeType))
        {
            if (ShouldSkipProperty(instance, prop))
                continue;

            object propValue = prop.GetValue(instance);
            if (propValue == null)
                continue;

            if (propValue is AssetId assetId)
            {
                if (assetId.Value == targetAssetId)
                    return true;
                continue;
            }

            if (IsDefaultImmutableArray(propValue))
                continue;

            if (propValue is IEnumerable enumerable)
            {
                if (IsSkippedByteCollection(prop.PropertyType))
                    continue;

                foreach (object item in enumerable)
                {
                    if (item == null)
                        continue;
                    if (item is AssetId itemId)
                    {
                        if (itemId.Value == targetAssetId)
                            return true;
                    }
                    else if (HasReferenceInObject(item, targetAssetId, visited))
                    {
                        return true;
                    }
                }
                continue;
            }

            if (HasReferenceInObject(propValue, targetAssetId, visited, ResolveNestedViewType(prop)))
                return true;
        }

        return false;
    }

    private static void CollectHierarchyFromObject(
        object instance,
        List<uint> hierarchy,
        HashSet<uint> seenIds,
        HashSet<VisitKey> visited,
        Type viewType = null)
    {
        if (instance == null)
            return;

        if (instance is AssetId directId)
        {
            if (seenIds.Add(directId.Value))
                hierarchy.Add(directId.Value);
            return;
        }

        Type runtimeType = instance.GetType();
        if (IsSkippedReferenceTraversalType(runtimeType))
            return;

        if (!runtimeType.IsValueType && !visited.Add(new VisitKey(instance, viewType)))
            return;

        if (viewType == null)
        {
            if (instance is IHasModel hasModel && seenIds.Add(hasModel.ModelId.Value))
                hierarchy.Add(hasModel.ModelId.Value);
            if (instance is IHasSurface hasSurface && seenIds.Add(hasSurface.SurfaceId.Value))
                hierarchy.Add(hasSurface.SurfaceId.Value);
            if (instance is IHasAnimList hasAnimList && seenIds.Add(hasAnimList.AnimListId.Value))
                hierarchy.Add(hasAnimList.AnimListId.Value);
        }

        foreach (PropertyInfo prop in GetPropertiesForView(viewType ?? runtimeType))
        {
            if (ShouldSkipProperty(instance, prop))
                continue;

            object propValue = prop.GetValue(instance);
            if (propValue == null)
                continue;

            if (propValue is AssetId assetId)
            {
                if (seenIds.Add(assetId.Value))
                    hierarchy.Add(assetId.Value);
                continue;
            }

            if (IsDefaultImmutableArray(propValue))
                continue;

            if (propValue is IEnumerable enumerable)
            {
                if (IsSkippedByteCollection(prop.PropertyType))
                    continue;

                foreach (object item in enumerable)
                {
                    if (item == null)
                        continue;
                    if (item is AssetId itemId)
                    {
                        if (seenIds.Add(itemId.Value))
                            hierarchy.Add(itemId.Value);
                    }
                    else
                    {
                        CollectHierarchyFromObject(item, hierarchy, seenIds, visited);
                    }
                }
                continue;
            }

            CollectHierarchyFromObject(propValue, hierarchy, seenIds, visited, ResolveNestedViewType(prop));
        }
    }

    private static bool ReplaceReferencesInObject(
        object instance,
        uint oldAssetId,
        uint newAssetId,
        HashSet<VisitKey> visited,
        Type viewType = null)
    {
        if (instance == null)
            return false;

        Type runtimeType = instance.GetType();
        if (IsSkippedReferenceTraversalType(runtimeType))
            return false;

        if (!runtimeType.IsValueType && !visited.Add(new VisitKey(instance, viewType)))
            return false;

        bool replaced = false;

        if (viewType == null)
        {
            if (instance is IHasModel hasModel && hasModel.ModelId.Value == oldAssetId)
            {
                hasModel.ModelId = new AssetId(newAssetId);
                replaced = true;
            }
            if (instance is IHasSurface hasSurface && hasSurface.SurfaceId.Value == oldAssetId)
            {
                hasSurface.SurfaceId = new AssetId(newAssetId);
                replaced = true;
            }
            if (instance is IHasAnimList hasAnimList && hasAnimList.AnimListId.Value == oldAssetId)
            {
                hasAnimList.AnimListId = new AssetId(newAssetId);
                replaced = true;
            }
        }

        foreach (PropertyInfo prop in GetPropertiesForView(viewType ?? runtimeType))
        {
            if (ShouldSkipProperty(instance, prop))
                continue;

            object propValue = prop.GetValue(instance);
            if (propValue == null)
                continue;

            Type propType = prop.PropertyType;
            Type unwrappedPropType = Nullable.GetUnderlyingType(propType) ?? propType;

            if (unwrappedPropType == typeof(AssetId))
            {
                if (propValue is AssetId assetId && assetId.Value == oldAssetId && prop.CanWrite)
                {
                    prop.SetValue(instance, new AssetId(newAssetId));
                    replaced = true;
                }
                continue;
            }

            if (IsDefaultImmutableArray(propValue))
                continue;

            if (propValue is ImmutableArray<AssetId> immutableAssetIds)
            {
                bool arrayChanged = false;
                var builder = ImmutableArray.CreateBuilder<AssetId>(immutableAssetIds.Length);
                for (int i = 0; i < immutableAssetIds.Length; i++)
                {
                    if (immutableAssetIds[i].Value == oldAssetId)
                    {
                        builder.Add(new AssetId(newAssetId));
                        arrayChanged = true;
                    }
                    else
                    {
                        builder.Add(immutableAssetIds[i]);
                    }
                }

                if (arrayChanged && prop.CanWrite)
                {
                    prop.SetValue(instance, builder.MoveToImmutable());
                    replaced = true;
                }
                continue;
            }

            if (IsImmutableArrayType(propType, out Type immutableElementType))
            {
                if (IsSkippedReferenceTraversalType(immutableElementType))
                    continue;

                if (ReplaceReferencesInImmutableArray(prop, instance, propValue, immutableElementType, oldAssetId, newAssetId, visited))
                    replaced = true;
                continue;
            }

            if (propValue is IList list)
            {
                if (IsSkippedByteCollection(propType))
                    continue;

                for (int i = 0; i < list.Count; i++)
                {
                    object item = list[i];
                    if (item == null)
                        continue;

                    if (item is AssetId itemId)
                    {
                        if (itemId.Value == oldAssetId && !list.IsReadOnly)
                        {
                            list[i] = new AssetId(newAssetId);
                            replaced = true;
                        }
                    }
                    else if (ReplaceReferencesInObject(item, oldAssetId, newAssetId, visited))
                    {
                        replaced = true;
                        if (item.GetType().IsValueType && !list.IsReadOnly)
                            list[i] = item;
                    }
                }
                continue;
            }

            if (propValue is IEnumerable enumerable)
            {
                if (IsSkippedByteCollection(propType))
                    continue;

                foreach (object item in enumerable)
                {
                    if (item != null && item is not AssetId)
                        replaced |= ReplaceReferencesInObject(item, oldAssetId, newAssetId, visited);
                }
                continue;
            }

            if (ReplaceReferencesInObject(propValue, oldAssetId, newAssetId, visited, ResolveNestedViewType(prop)))
            {
                replaced = true;
                if (propValue.GetType().IsValueType && prop.CanWrite)
                    prop.SetValue(instance, propValue);
            }
        }

        return replaced;
    }

    private static bool ReplaceReferencesInImmutableArray(
        PropertyInfo prop,
        object parent,
        object immutableArrayObj,
        Type elementType,
        uint oldAssetId,
        uint newAssetId,
        HashSet<VisitKey> visited)
    {
        if (immutableArrayObj is not IEnumerable enumerable)
            return false;

        var items = new List<object>();
        bool anyChanged = false;
        foreach (object item in enumerable)
        {
            if (item != null && ReplaceReferencesInObject(item, oldAssetId, newAssetId, visited))
                anyChanged = true;
            items.Add(item);
        }

        if (anyChanged && elementType.IsValueType && prop.CanWrite)
        {
            Array typedArray = Array.CreateInstance(elementType, items.Count);
            for (int i = 0; i < items.Count; i++)
                typedArray.SetValue(items[i], i);

            MethodInfo createRange = typeof(ImmutableArray)
                .GetMethods(BindingFlags.Public | BindingFlags.Static)
                .First(m => m.Name == nameof(ImmutableArray.CreateRange)
                    && m.IsGenericMethodDefinition
                    && m.GetParameters().Length == 1
                    && m.GetParameters()[0].ParameterType.IsGenericType
                    && m.GetParameters()[0].ParameterType.GetGenericTypeDefinition() == typeof(IEnumerable<>))
                .MakeGenericMethod(elementType);

            object rebuilt = createRange.Invoke(null, [typedArray]);
            prop.SetValue(parent, rebuilt);
        }

        return anyChanged;
    }

    private static bool ShouldSkipProperty(object instance, PropertyInfo prop)
    {
        if (!prop.CanRead || prop.GetGetMethod(nonPublic: false) == null || prop.GetIndexParameters().Length != 0)
            return true;

        if (instance is EvilAsset && prop.Name is nameof(EvilAsset.Id)
            or nameof(EvilAsset.Type)
            or nameof(EvilAsset.Name)
            or nameof(EvilAsset.FileName)
            or nameof(EvilAsset.Layer)
            or nameof(EvilAsset.Support)
            or "ComputedChecksum")
            return true;

        if (instance is EvilHop.Assets.Physical.IAsset && prop.Name is
            nameof(EvilHop.Assets.Physical.IAsset.Type)
            or nameof(EvilHop.Assets.Physical.IAsset.Alignment)
            or nameof(EvilHop.Assets.Physical.IAsset.Flags)
            or nameof(EvilHop.Assets.Physical.IAsset.Checksum)
            or nameof(EvilHop.Assets.Physical.IBaseAsset.BaseId)
            or nameof(EvilHop.Assets.Physical.IDuplicatorAsset.TemplateBaseId)
            or nameof(EvilHop.Assets.Physical.IEnemySBDynamicAsset.EntityBaseId)
            or nameof(EvilHop.Assets.Physical.ISoundInfoAsset.SoundInfoId)
            or nameof(EvilHop.Assets.Physical.ICreditsAsset.CreditsId)
            or nameof(EvilHop.Assets.Physical.IShrapnelAsset.ShrapnelId)
            or nameof(EvilHop.Assets.Physical.ISurfaceMapperAsset.SelfId))
            return true;

        if (instance is EvilHop.Assets.Physical.ICutsceneHeader && prop.Name == nameof(EvilHop.Assets.Physical.ICutsceneHeader.AssetId))
            return true;

        return false;
    }

    private static bool IsSkippedReferenceTraversalType(Type type)
    {
        Type unwrapped = Nullable.GetUnderlyingType(type) ?? type;
        if (unwrapped == typeof(AssetId))
            return false;

        if (unwrapped.IsPrimitive
            || unwrapped.IsEnum
            || unwrapped == typeof(string)
            || unwrapped == typeof(decimal)
            || unwrapped == typeof(DateTime)
            || unwrapped == typeof(DateTimeOffset)
            || unwrapped == typeof(TimeSpan)
            || unwrapped == typeof(Guid)
            || unwrapped == typeof(Type)
            || unwrapped == typeof(EvilHop.Assets.Layer)
            || unwrapped == typeof(EvilHop.Primitives.Rgba))
            return true;

        string ns = unwrapped.Namespace;
        if (ns != null && (ns.StartsWith("System.Numerics", StringComparison.Ordinal) || ns == "System.Memory"))
            return true;

        if (unwrapped == typeof(ReadOnlyMemory<byte>) || unwrapped == typeof(Memory<byte>))
            return true;

        return false;
    }

    private static bool IsSkippedByteCollection(Type type) =>
        type == typeof(byte[])
        || type == typeof(ImmutableArray<byte>)
        || type == typeof(System.Collections.ObjectModel.Collection<byte>)
        || type == typeof(List<byte>);

    private static bool IsImmutableArrayType(Type type, out Type elementType)
    {
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ImmutableArray<>))
        {
            elementType = type.GetGenericArguments()[0];
            return true;
        }

        elementType = null;
        return false;
    }

    private static bool IsDefaultImmutableArray(object value)
    {
        Type type = value.GetType();
        if (!type.IsGenericType || type.GetGenericTypeDefinition() != typeof(ImmutableArray<>))
            return false;

        PropertyInfo isDefaultProp = type.GetProperty("IsDefault");
        return isDefaultProp != null && (bool)isDefaultProp.GetValue(value)!;
    }

    private static FormatProfile ResolveProfile(FormatProfile formatProfile, GameVersion game, Platform platform) =>
        formatProfile != null && formatProfile.Game == game
            ? formatProfile with { Platform = platform }
            : Serializer.Create(game, platform).Profile;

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
