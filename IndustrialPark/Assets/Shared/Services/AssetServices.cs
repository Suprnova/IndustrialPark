using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace IndustrialPark.Assets;

public interface IArchiveContext
{
    bool AssetExists(uint assetID);
    string GetAssetName(uint assetID);
    bool TryGetHost(uint assetID, out Archives.AssetHost host);
    bool TryGetAsset(uint assetID, out Asset asset);
    bool TryGetAsset<T>(uint assetID, out T asset) where T : Asset;
    bool ContainsAssetInOpenArchives(uint assetID);
}

public interface IAssetVerificationService
{
    bool AssetExists(uint assetID);
    bool HasReferencesTo(uint assetID);
    void VerifyAssetReference(uint assetID, string propName, bool validReferenceRequired, List<string> result);
    void VerifyAsset(GenericAssetDataContainer container, List<string> result);
    void VerifyAsset(object asset, List<string> result);
}

public interface IAssetEditorService
{
    void OpenAssetEditor(uint assetID);
}

public readonly record struct LinkEditContext(GameVersion Game, LinkType LinkType, uint OwnerAssetID, bool IsBigEndian = false, Platform? Platform = null);

public interface ILinkContextProvider
{
    LinkEditContext GetLinkEditContext(string propertyName);
}

public interface ILinkEditorService
{
    Link[] EditLinks(GameVersion game, Link[] currentLinks, LinkType linkType, uint ownerAssetID);
}

public interface IAssetPropertyChangeNotifier
{
    void NotifyPropertyChanged();
}

public interface IAssetRenderInvalidator
{
    void NotifyFogBackgroundColorChanged(AssetFOG fog);
    void SetupAsset(Asset asset);
    void RecalculateTransformation(Asset asset);
    void RecalculateTransformation(uint assetID) { }
}

public sealed class HeadlessArchiveContext : IArchiveContext
{
    public static HeadlessArchiveContext Instance { get; } = new();

    public bool AssetExists(uint assetID) => false;

    public string GetAssetName(uint assetID) => $"0x{assetID:X8}";

    public bool TryGetHost(uint assetID, out Archives.AssetHost host)
    {
        host = null;
        return false;
    }

    public bool TryGetAsset(uint assetID, out Asset asset)
    {
        asset = null;
        return false;
    }

    public bool TryGetAsset<T>(uint assetID, out T asset) where T : Asset
    {
        asset = null;
        return false;
    }

    public bool ContainsAssetInOpenArchives(uint assetID) => false;
}

public sealed class DefaultAssetVerificationService : IAssetVerificationService
{
    private readonly IArchiveContext archiveContext;
    private readonly Func<uint, bool> hasReferencesTo;
    private readonly GameVersion? game;

    public DefaultAssetVerificationService(
        IArchiveContext archiveContext,
        Func<uint, bool> hasReferencesTo = null,
        GameVersion? game = null)
    {
        this.archiveContext = archiveContext ?? HeadlessArchiveContext.Instance;
        this.hasReferencesTo = hasReferencesTo ?? (static id => Archives.AssetService.HasWhoTargets(id));
        this.game = game;
    }

    public bool AssetExists(uint assetID) => archiveContext.AssetExists(assetID);

    public bool HasReferencesTo(uint assetID) => hasReferencesTo(assetID);

    public void VerifyAssetReference(uint assetID, string propName, bool validReferenceRequired, List<string> result)
    {
        if (result == null)
            return;

        if (assetID != 0 && !AssetExists(assetID))
            result.Add($"Asset 0x{assetID:X8} referenced in {propName} was not found in any open archive.");
        if (validReferenceRequired && assetID == 0)
            result.Add($"{propName} is 0");
    }

    [ThreadStatic]
    private static HashSet<Archives.EvilHopReferenceTraversal.VisitKey> activeVisited;

    public void VerifyAsset(GenericAssetDataContainer container, List<string> result)
    {
        if (container == null || result == null)
            return;

        AssetMetadataRegistration.EnsureRegistered();

        if (activeVisited != null)
        {
            VerifyObjectProperties(container, result, activeVisited);
            return;
        }

        var previousVisited = activeVisited;
        var visited = new HashSet<Archives.EvilHopReferenceTraversal.VisitKey>(Archives.EvilHopReferenceTraversal.VisitKeyComparer.Instance);
        activeVisited = visited;
        try
        {
            VerifyObjectProperties(container, result, visited);
        }
        finally
        {
            activeVisited = previousVisited;
        }
    }

    public void VerifyAsset(object asset, List<string> result)
    {
        if (asset == null || result == null)
            return;

        AssetMetadataRegistration.EnsureRegistered();

        if (activeVisited != null)
        {
            if (asset is GenericAssetDataContainer nestedContainer)
            {
                if (!activeVisited.Contains(new Archives.EvilHopReferenceTraversal.VisitKey(nestedContainer, null)))
                    nestedContainer.Verify(this, result);
            }
            else
            {
                VerifyObjectProperties(asset, result, activeVisited);
            }
            return;
        }

        var previousVisited = activeVisited;
        var visited = new HashSet<Archives.EvilHopReferenceTraversal.VisitKey>(Archives.EvilHopReferenceTraversal.VisitKeyComparer.Instance);
        activeVisited = visited;
        try
        {
            if (asset is GenericAssetDataContainer container)
                container.Verify(this, result);
            else
                VerifyObjectProperties(asset, result, visited);
        }
        finally
        {
            activeVisited = previousVisited;
        }
    }

    private void VerifyObjectProperties(
        object instance,
        List<string> result,
        HashSet<Archives.EvilHopReferenceTraversal.VisitKey> visited,
        Type viewType = null)
    {
        if (instance == null)
            return;

        Type type = instance.GetType();
        if (IsPrimitiveOrIgnoredType(type))
            return;

        if (!type.IsValueType && !visited.Add(new Archives.EvilHopReferenceTraversal.VisitKey(instance, viewType)))
            return;

        if (viewType == null)
        {
            VerifyEvilHopEvents(instance, result);
            VerifyAnimationAsset(instance, result);

            if (instance is EvilHop.Assets.IHasModel hasModel)
            {
                AssetMetadataRegistry.ResolvedEffectiveReferenceFlags modelFlags =
                    AssetReferenceMetadataResolver.ResolveEffectiveFlags(type, typeof(EvilHop.Assets.IHasModel), nameof(EvilHop.Assets.IHasModel.ModelId));
                if (!modelFlags.IgnoreVerification)
                    VerifyAssetReference(hasModel.ModelId.Value, nameof(EvilHop.Assets.IHasModel.ModelId), modelFlags.IsValidReferenceRequired, result);
            }
            if (instance is EvilHop.Assets.IHasSurface hasSurface)
            {
                AssetMetadataRegistry.ResolvedEffectiveReferenceFlags surfaceFlags =
                    AssetReferenceMetadataResolver.ResolveEffectiveFlags(type, typeof(EvilHop.Assets.IHasSurface), nameof(EvilHop.Assets.IHasSurface.SurfaceId));
                if (!surfaceFlags.IgnoreVerification)
                    VerifyAssetReference(hasSurface.SurfaceId.Value, nameof(EvilHop.Assets.IHasSurface.SurfaceId), surfaceFlags.IsValidReferenceRequired, result);
            }
            if (instance is EvilHop.Assets.IHasAnimList hasAnimList)
            {
                AssetMetadataRegistry.ResolvedEffectiveReferenceFlags animListFlags =
                    AssetReferenceMetadataResolver.ResolveEffectiveFlags(type, typeof(EvilHop.Assets.IHasAnimList), nameof(EvilHop.Assets.IHasAnimList.AnimListId));
                if (!animListFlags.IgnoreVerification)
                    VerifyAssetReference(hasAnimList.AnimListId.Value, nameof(EvilHop.Assets.IHasAnimList.AnimListId), animListFlags.IsValidReferenceRequired, result);
            }
        }

        bool hasRootVisit = viewType == null || visited.Contains(new Archives.EvilHopReferenceTraversal.VisitKey(instance, null));

        foreach (Archives.EvilHopReferenceTraversal.PropertyPlan plan in Archives.EvilHopReferenceTraversal.GetPropertyPlansForView(viewType ?? type))
        {
            if (plan.ShouldSkip(instance))
                continue;

            PropertyInfo prop = plan.Property;
            AssetMetadataRegistry.ResolvedEffectiveReferenceFlags flags =
                AssetReferenceMetadataResolver.ResolveEffectiveFlags(type, viewType, prop);
            if (flags.IgnoreVerification)
                continue;

            if (hasRootVisit)
            {
                if (plan.IsModelIdProperty && instance is EvilHop.Assets.IHasModel)
                    continue;
                if (plan.IsSurfaceIdProperty && instance is EvilHop.Assets.IHasSurface)
                    continue;
                if (plan.IsAnimListIdProperty && instance is EvilHop.Assets.IHasAnimList)
                    continue;
            }

            Type propType = plan.PropertyType;
            Type unwrappedType = plan.UnwrappedPropertyType;
            bool required = flags.IsValidReferenceRequired;

            if (plan.IsLegacyAssetID)
            {
                object raw = prop.GetValue(instance);
                if (raw is AssetID assetID)
                    VerifyAssetReference(assetID, plan.Name, required, result);
                continue;
            }

            if (plan.IsAssetId)
            {
                object raw = prop.GetValue(instance);
                if (raw is AssetId evilHopAssetId)
                    VerifyAssetReference(evilHopAssetId.Value, plan.Name, required, result);
                continue;
            }

            if (plan.IsUInt32)
            {
                if (flags.IsAssetReference)
                {
                    object raw = prop.GetValue(instance);
                    if (raw is uint rawAssetId)
                        VerifyAssetReference(rawAssetId, plan.Name, required, result);
                }
                continue;
            }

            if (plan.IsGenericAssetDataContainer)
            {
                if (prop.GetValue(instance) is GenericAssetDataContainer gadc
                    && !visited.Contains(new Archives.EvilHopReferenceTraversal.VisitKey(gadc, null)))
                    gadc.Verify(this, result);
                continue;
            }

            if (plan.IsString)
                continue;

            if (TryGetEnumerableElementType(propType, out Type elementType))
            {
                Type unwrappedElementType = Nullable.GetUnderlyingType(elementType) ?? elementType;
                if (unwrappedElementType == typeof(AssetID))
                {
                    object raw = prop.GetValue(instance);
                    if (raw != null && !Archives.EvilHopReferenceTraversal.IsDefaultImmutableArray(raw) && raw is IEnumerable<AssetID> assetIds)
                        foreach (AssetID assetID in assetIds)
                            VerifyAssetReference(assetID, plan.Name, required, result);
                    continue;
                }

                if (unwrappedElementType == typeof(AssetId))
                {
                    object raw = prop.GetValue(instance);
                    if (raw != null && !Archives.EvilHopReferenceTraversal.IsDefaultImmutableArray(raw) && raw is IEnumerable<AssetId> evilHopAssetIds)
                    {
                        bool requireFirstOnly = IsRingControlSoundsProperty(instance, viewType, plan);
                        int index = 0;
                        foreach (AssetId evilHopAssetId in evilHopAssetIds)
                        {
                            bool itemRequired = requireFirstOnly ? index == 0 : required;
                            VerifyAssetReference(evilHopAssetId.Value, plan.Name, itemRequired, result);
                            index++;
                        }
                    }
                    continue;
                }

                if (unwrappedElementType != typeof(object) && IsPrimitiveOrIgnoredType(unwrappedElementType))
                    continue;

                object rawEnumerable = prop.GetValue(instance);
                if (rawEnumerable != null && !Archives.EvilHopReferenceTraversal.IsDefaultImmutableArray(rawEnumerable) && rawEnumerable is IEnumerable enumerable)
                {
                    foreach (object item in enumerable)
                    {
                        if (item == null)
                            continue;
                        if (item is AssetID id)
                            VerifyAssetReference(id, plan.Name, required, result);
                        else if (item is AssetId evilHopId)
                            VerifyAssetReference(evilHopId.Value, plan.Name, required, result);
                        else if (item is GenericAssetDataContainer gadc)
                        {
                            if (!visited.Contains(new Archives.EvilHopReferenceTraversal.VisitKey(gadc, null)))
                                gadc.Verify(this, result);
                        }
                        else if (!IsPrimitiveOrIgnoredType(item.GetType()))
                            VerifyObjectProperties(item, result, visited);
                    }
                }
                continue;
            }

            if (plan.IsEnumerable)
            {
                object rawEnumerable = prop.GetValue(instance);
                if (rawEnumerable != null && !Archives.EvilHopReferenceTraversal.IsDefaultImmutableArray(rawEnumerable) && rawEnumerable is IEnumerable enumerable)
                {
                    foreach (object item in enumerable)
                    {
                        if (item == null)
                            continue;
                        if (item is AssetID id)
                            VerifyAssetReference(id, plan.Name, required, result);
                        else if (item is AssetId evilHopId)
                            VerifyAssetReference(evilHopId.Value, plan.Name, required, result);
                        else if (item is GenericAssetDataContainer gadc)
                        {
                            if (!visited.Contains(new Archives.EvilHopReferenceTraversal.VisitKey(gadc, null)))
                                gadc.Verify(this, result);
                        }
                        else if (!IsPrimitiveOrIgnoredType(item.GetType()))
                            VerifyObjectProperties(item, result, visited);
                    }
                }
                continue;
            }

            if (IsPrimitiveOrIgnoredType(unwrappedType))
                continue;

            object nestedValue = prop.GetValue(instance);
            if (nestedValue == null)
                continue;

            if (nestedValue is GenericAssetDataContainer nestedGadc)
            {
                if (!visited.Contains(new Archives.EvilHopReferenceTraversal.VisitKey(nestedGadc, null)))
                    nestedGadc.Verify(this, result);
            }
            else if (!IsPrimitiveOrIgnoredType(nestedValue.GetType()))
            {
                VerifyObjectProperties(nestedValue, result, visited, plan.NestedViewType);
            }
        }
    }

    private void VerifyEvilHopEvents(object instance, List<string> result)
    {
        if (!game.HasValue)
            return;

        if (instance is EvilHop.Assets.Link evilLink)
        {
            LinkEventValidation.VerifyReceiveEvent(game, evilLink.SourceEvent, result);
            LinkEventValidation.VerifySendEvent(game, evilLink.DestinationEvent, result);
        }
        else if (instance is EvilHop.Assets.ScriptAsset.ScriptEvent scriptEvent)
        {
            LinkEventValidation.VerifySendEvent(game, scriptEvent.ParamEvent, result);
        }
        else if (instance is EvilHop.Assets.ProgressScriptAsset.ProgressEvent progressEvent)
        {
            LinkEventValidation.VerifySendEvent(game, progressEvent.ParamEvent, result);
        }
    }

    private void VerifyAnimationAsset(object instance, List<string> result)
    {
        if (game.HasValue && instance is EvilHop.Assets.AnimationAsset animationAsset)
            AnimationAssetWriteValidator.Validate(animationAsset, game.Value, result);
    }

    private static readonly ConcurrentDictionary<Type, Type> EnumerableElementTypeCache = new();

    private static bool IsRingControlSoundsProperty(object instance, Type viewType, in Archives.EvilHopReferenceTraversal.PropertyPlan plan) =>
        plan.IsRingControlSoundsName
        && (instance is EvilHop.Assets.Physical.IRingControlDynamicAsset
            || viewType == typeof(EvilHop.Assets.Physical.IRingControlDynamicAsset));

    private static bool TryGetEnumerableElementType(Type type, out Type elementType)
    {
        if (type == null)
        {
            elementType = null;
            return false;
        }

        elementType = EnumerableElementTypeCache.GetOrAdd(type, ComputeEnumerableElementType);
        return elementType != null;
    }

    private static Type ComputeEnumerableElementType(Type type)
    {
        if (type.IsArray)
            return type.GetElementType();

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>))
            return type.GenericTypeArguments[0];

        foreach (Type iface in type.GetInterfaces())
        {
            if (iface.IsGenericType && iface.GetGenericTypeDefinition() == typeof(IEnumerable<>))
                return iface.GenericTypeArguments[0];
        }

        return null;
    }

    private static bool IsPrimitiveOrIgnoredType(Type type)
    {
        if (type == null)
            return true;

        type = Nullable.GetUnderlyingType(type) ?? type;

        if (type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal)
            || type == typeof(DateTime) || type == typeof(DateTimeOffset) || type == typeof(TimeSpan) || type == typeof(Guid)
            || type == typeof(AssetSingle) || type == typeof(AssetByte))
            return true;

        if (typeof(Delegate).IsAssignableFrom(type) || typeof(MemberInfo).IsAssignableFrom(type) || typeof(Stream).IsAssignableFrom(type))
            return true;

        string ns = type.Namespace;
        if (ns != null && (ns == "System" || ns.StartsWith("System.", StringComparison.Ordinal)
            || ns == "SharpDX" || ns.StartsWith("SharpDX.", StringComparison.Ordinal)))
            return true;

        return false;
    }
}

public static class AssetServices
{
    private static IArchiveContext archiveContext = HeadlessArchiveContext.Instance;
    private static IAssetVerificationService verificationService;
    private static Action<string> warningNotifier = static _ => { };

    public static IArchiveContext ArchiveContext
    {
        get => archiveContext;
        set
        {
            archiveContext = value ?? HeadlessArchiveContext.Instance;
            verificationService = null;
        }
    }

    public static IAssetVerificationService VerificationService
    {
        get => verificationService ??= new DefaultAssetVerificationService(archiveContext);
        set => verificationService = value;
    }

    public static IAssetEditorService EditorService { get; set; }

    public static ILinkEditorService LinkEditorService { get; set; }

    public static IAssetRenderInvalidator RenderInvalidator { get; set; }

    public static Func<bool> IsDarkModeProvider { get; set; } = static () => false;

    public static Action<string> WarningNotifier
    {
        get => warningNotifier;
        set => warningNotifier = value ?? (static _ => { });
    }

    public static void NotifyWarning(string message) => warningNotifier(message);

    public static void Configure(
        IArchiveContext archiveContext = null,
        IAssetVerificationService verificationService = null,
        IAssetEditorService editorService = null,
        ILinkEditorService linkEditorService = null,
        IAssetRenderInvalidator renderInvalidator = null,
        Func<bool> isDarkModeProvider = null,
        Action<string> warningNotifier = null)
    {
        if (archiveContext != null)
            ArchiveContext = archiveContext;
        if (verificationService != null)
            VerificationService = verificationService;
        if (editorService != null)
            EditorService = editorService;
        if (linkEditorService != null)
            LinkEditorService = linkEditorService;
        if (renderInvalidator != null)
            RenderInvalidator = renderInvalidator;
        if (isDarkModeProvider != null)
            IsDarkModeProvider = isDarkModeProvider;
        if (warningNotifier != null)
            WarningNotifier = warningNotifier;
    }
}
