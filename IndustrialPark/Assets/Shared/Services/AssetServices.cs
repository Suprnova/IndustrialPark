using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using IndustrialPark.AssetEditors;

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

    private const int MaxRetainedVisitedCapacity = 1024;

    [ThreadStatic]
    private static HashSet<Archives.EvilHopReferenceTraversal.VisitKey> activeVisited;

    [ThreadStatic]
    private static HashSet<Archives.EvilHopReferenceTraversal.VisitKey> reusableVisited;

    private static HashSet<Archives.EvilHopReferenceTraversal.VisitKey> RentVisitedSet()
    {
        HashSet<Archives.EvilHopReferenceTraversal.VisitKey> visited = reusableVisited;
        if (visited != null)
        {
            reusableVisited = null;
            return visited;
        }

        return new HashSet<Archives.EvilHopReferenceTraversal.VisitKey>(Archives.EvilHopReferenceTraversal.VisitKeyComparer.Instance);
    }

    private static void ReturnVisitedSet(HashSet<Archives.EvilHopReferenceTraversal.VisitKey> visited)
    {
        visited.Clear();
        if (visited.Capacity <= MaxRetainedVisitedCapacity)
            reusableVisited = visited;
    }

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

        HashSet<Archives.EvilHopReferenceTraversal.VisitKey> visited = RentVisitedSet();
        activeVisited = visited;
        try
        {
            VerifyObjectProperties(container, result, visited);
        }
        finally
        {
            activeVisited = null;
            ReturnVisitedSet(visited);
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

        HashSet<Archives.EvilHopReferenceTraversal.VisitKey> visited = RentVisitedSet();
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
            activeVisited = null;
            ReturnVisitedSet(visited);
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

        AssetVerificationPlanCache.TypeVerificationPlan typePlan =
            AssetVerificationPlanCache.GetPlan(instance.GetType(), viewType);
        if (typePlan.IsIgnoredType)
            return;

        if (!typePlan.IsValueType && !visited.Add(new Archives.EvilHopReferenceTraversal.VisitKey(instance, viewType)))
            return;

        if (typePlan.HasRootChecks)
        {
            if (game.HasValue)
            {
                switch (typePlan.EventValidationKind)
                {
                    case AssetVerificationPlanCache.EventValidationKind.EvilHopLink:
                        var evilLink = (EvilHop.Assets.Link)instance;
                        LinkEventValidation.VerifyReceiveEvent(game, evilLink.SourceEvent, result);
                        LinkEventValidation.VerifySendEvent(game, evilLink.DestinationEvent, result);
                        break;
                    case AssetVerificationPlanCache.EventValidationKind.ScriptEvent:
                        LinkEventValidation.VerifySendEvent(game, ((EvilHop.Assets.ScriptAsset.ScriptEvent)instance).ParamEvent, result);
                        break;
                    case AssetVerificationPlanCache.EventValidationKind.ProgressEvent:
                        LinkEventValidation.VerifySendEvent(game, ((EvilHop.Assets.ProgressScriptAsset.ProgressEvent)instance).ParamEvent, result);
                        break;
                }

                if (typePlan.IsAnimationAsset)
                    AnimationAssetWriteValidator.Validate((EvilHop.Assets.AnimationAsset)instance, game.Value, result);

                if (typePlan.IsParticleSystemAsset)
                    ParticleSystemAssetWriteValidator.Validate((EvilHop.Assets.ParticleSystemAsset)instance, game.Value, result);

                if (typePlan.IsVillainAsset && game.Value == GameVersion.BFBB)
                {
                    uint npcModelId = ((EvilHop.Assets.VillainAsset)instance).NpcModelId.Value;
                    if (!Enum.IsDefined((NpcType_BFBB)npcModelId))
                        result.Add("Unknown NpcType 0x" + npcModelId.ToString("X8"));
                }
            }

            if (typePlan.IsTextAsset)
            {
                string text = ((EvilHop.Assets.TextAsset)instance).Text;
                if (!string.IsNullOrEmpty(text))
                {
                    IReadOnlyList<string> assetNames = TextMarkupReferenceParser.ExtractAssetNames(text);
                    for (int i = 0; i < assetNames.Count; i++)
                    {
                        string name = assetNames[i];
                        if (!(AssetExists(BKDRHash.Calculate(name)) || AssetExists(BKDRHash.Calculate(name + ".RW3"))))
                            result.Add("No open archive contains asset " + name + ", which is referenced in this asset.");
                    }
                }
            }

            if (typePlan.IsCameraAsset)
            {
                var cam = (EvilHop.Assets.CameraAsset)instance;
                if (!SharpDX.MathUtil.IsOne(cam.Forward.Length()))
                    result.Add("Forward vector seems to not be normalized.");
                if (!SharpDX.MathUtil.IsOne(cam.Up.Length()))
                    result.Add("Up vector seems to not be normalized.");
                if (!SharpDX.MathUtil.IsOne(cam.Left.Length()))
                    result.Add("Left vector seems to not be normalized.");
            }

            if (typePlan.VerifyModel)
                VerifyAssetReference(((EvilHop.Assets.IHasModel)instance).ModelId.Value, nameof(EvilHop.Assets.IHasModel.ModelId), typePlan.ModelRequired, result);

            if (typePlan.VerifySurface)
                VerifyAssetReference(((EvilHop.Assets.IHasSurface)instance).SurfaceId.Value, nameof(EvilHop.Assets.IHasSurface.SurfaceId), typePlan.SurfaceRequired, result);

            if (typePlan.VerifyAnimList)
                VerifyAssetReference(((EvilHop.Assets.IHasAnimList)instance).AnimListId.Value, nameof(EvilHop.Assets.IHasAnimList.AnimListId), typePlan.AnimListRequired, result);
        }

        AssetVerificationPlanCache.PropertyVerificationStep[] steps = typePlan.Properties;
        if (steps.Length == 0)
            return;

        bool hasRootVisit = typePlan.HasConditionalRootSkipProperties
            && visited.Contains(new Archives.EvilHopReferenceTraversal.VisitKey(instance, null));

        for (int i = 0; i < steps.Length; i++)
        {
            ref readonly AssetVerificationPlanCache.PropertyVerificationStep step = ref steps[i];
            if (step.SkipWhenRootVisited && hasRootVisit)
                continue;

            switch (step.Kind)
            {
                case AssetVerificationPlanCache.PropertyStepKind.UInt32Reference:
                {
                    uint assetId = ((Func<object, uint>)step.Accessor)(instance);
                    VerifyAssetReference(assetId, step.Name, step.Required, result);
                    break;
                }
                case AssetVerificationPlanCache.PropertyStepKind.NullableUInt32Reference:
                {
                    uint? assetId = ((Func<object, uint?>)step.Accessor)(instance);
                    if (assetId.HasValue)
                        VerifyAssetReference(assetId.Value, step.Name, step.Required, result);
                    break;
                }
                case AssetVerificationPlanCache.PropertyStepKind.GenericAssetDataContainer:
                {
                    GenericAssetDataContainer gadc = ((Func<object, GenericAssetDataContainer>)step.Accessor)(instance);
                    if (gadc != null && !visited.Contains(new Archives.EvilHopReferenceTraversal.VisitKey(gadc, null)))
                        gadc.Verify(this, result);
                    break;
                }
                case AssetVerificationPlanCache.PropertyStepKind.LegacyAssetIDArray:
                {
                    AssetID[] assetIds = ((Func<object, AssetID[]>)step.Accessor)(instance);
                    if (assetIds != null)
                    {
                        for (int j = 0; j < assetIds.Length; j++)
                            VerifyAssetReference(assetIds[j], step.Name, step.Required, result);
                    }
                    break;
                }
                case AssetVerificationPlanCache.PropertyStepKind.LegacyAssetIDList:
                {
                    List<AssetID> assetIds = ((Func<object, List<AssetID>>)step.Accessor)(instance);
                    if (assetIds != null)
                    {
                        for (int j = 0; j < assetIds.Count; j++)
                            VerifyAssetReference(assetIds[j], step.Name, step.Required, result);
                    }
                    break;
                }
                case AssetVerificationPlanCache.PropertyStepKind.LegacyAssetIDImmutableArray:
                {
                    ImmutableArray<AssetID> assetIds = ((Func<object, ImmutableArray<AssetID>>)step.Accessor)(instance);
                    if (!assetIds.IsDefault)
                    {
                        for (int j = 0; j < assetIds.Length; j++)
                            VerifyAssetReference(assetIds[j], step.Name, step.Required, result);
                    }
                    break;
                }
                case AssetVerificationPlanCache.PropertyStepKind.LegacyAssetIDEnumerable:
                {
                    object raw = ((Func<object, object>)step.Accessor)(instance);
                    if (raw != null && (!step.CanBeDefaultImmutableArray || !Archives.EvilHopReferenceTraversal.IsDefaultImmutableArray(raw)))
                    {
                        if (raw is IList<AssetID> list)
                        {
                            for (int j = 0; j < list.Count; j++)
                                VerifyAssetReference(list[j], step.Name, step.Required, result);
                        }
                        else if (raw is IEnumerable<AssetID> assetIds)
                        {
                            foreach (AssetID assetID in assetIds)
                                VerifyAssetReference(assetID, step.Name, step.Required, result);
                        }
                    }
                    break;
                }
                case AssetVerificationPlanCache.PropertyStepKind.EvilHopAssetIdImmutableArray:
                {
                    ImmutableArray<AssetId> assetIds = ((Func<object, ImmutableArray<AssetId>>)step.Accessor)(instance);
                    if (!assetIds.IsDefault)
                    {
                        bool requireFirstOnly = step.RequireFirstOnly;
                        bool required = step.Required;
                        for (int j = 0; j < assetIds.Length; j++)
                            VerifyAssetReference(assetIds[j].Value, step.Name, requireFirstOnly ? j == 0 : required, result);
                    }
                    break;
                }
                case AssetVerificationPlanCache.PropertyStepKind.EvilHopAssetIdArray:
                {
                    AssetId[] assetIds = ((Func<object, AssetId[]>)step.Accessor)(instance);
                    if (assetIds != null)
                    {
                        bool requireFirstOnly = step.RequireFirstOnly;
                        bool required = step.Required;
                        for (int j = 0; j < assetIds.Length; j++)
                            VerifyAssetReference(assetIds[j].Value, step.Name, requireFirstOnly ? j == 0 : required, result);
                    }
                    break;
                }
                case AssetVerificationPlanCache.PropertyStepKind.EvilHopAssetIdList:
                {
                    List<AssetId> assetIds = ((Func<object, List<AssetId>>)step.Accessor)(instance);
                    if (assetIds != null)
                    {
                        bool requireFirstOnly = step.RequireFirstOnly;
                        bool required = step.Required;
                        for (int j = 0; j < assetIds.Count; j++)
                            VerifyAssetReference(assetIds[j].Value, step.Name, requireFirstOnly ? j == 0 : required, result);
                    }
                    break;
                }
                case AssetVerificationPlanCache.PropertyStepKind.EvilHopAssetIdEnumerable:
                {
                    object raw = ((Func<object, object>)step.Accessor)(instance);
                    if (raw != null && (!step.CanBeDefaultImmutableArray || !Archives.EvilHopReferenceTraversal.IsDefaultImmutableArray(raw)))
                    {
                        bool requireFirstOnly = step.RequireFirstOnly;
                        bool required = step.Required;
                        if (raw is IList<AssetId> list)
                        {
                            for (int j = 0; j < list.Count; j++)
                                VerifyAssetReference(list[j].Value, step.Name, requireFirstOnly ? j == 0 : required, result);
                        }
                        else if (raw is IEnumerable<AssetId> evilHopAssetIds)
                        {
                            int index = 0;
                            foreach (AssetId evilHopAssetId in evilHopAssetIds)
                            {
                                VerifyAssetReference(evilHopAssetId.Value, step.Name, requireFirstOnly ? index == 0 : required, result);
                                index++;
                            }
                        }
                    }
                    break;
                }
                case AssetVerificationPlanCache.PropertyStepKind.TypedEnumerableHandler:
                {
                    ((AssetVerificationPlanCache.EnumerablePropertyVerifier)step.Accessor)(
                        this, instance, step.Name, step.Required, result, visited);
                    break;
                }
                case AssetVerificationPlanCache.PropertyStepKind.GeneralEnumerable:
                {
                    object rawEnumerable = ((Func<object, object>)step.Accessor)(instance);
                    if (rawEnumerable != null && (!step.CanBeDefaultImmutableArray || !Archives.EvilHopReferenceTraversal.IsDefaultImmutableArray(rawEnumerable)))
                    {
                        if (rawEnumerable is IList list)
                        {
                            for (int j = 0; j < list.Count; j++)
                                VerifyEnumerableItem(list[j], step.Name, step.Required, result, visited);
                        }
                        else if (rawEnumerable is IEnumerable enumerable)
                        {
                            foreach (object item in enumerable)
                                VerifyEnumerableItem(item, step.Name, step.Required, result, visited);
                        }
                    }
                    break;
                }
                case AssetVerificationPlanCache.PropertyStepKind.NestedObject:
                {
                    object nestedValue = ((Func<object, object>)step.Accessor)(instance);
                    if (nestedValue == null)
                        break;

                    if (nestedValue is GenericAssetDataContainer nestedGadc)
                    {
                        if (!visited.Contains(new Archives.EvilHopReferenceTraversal.VisitKey(nestedGadc, null)))
                            nestedGadc.Verify(this, result);
                    }
                    else
                    {
                        VerifyObjectProperties(nestedValue, result, visited, step.NestedViewType);
                    }
                    break;
                }
            }
        }
    }

    internal void VerifyEnumerableItem<T>(
        T item,
        string propName,
        bool required,
        List<string> result,
        HashSet<Archives.EvilHopReferenceTraversal.VisitKey> visited)
    {
        if (item == null)
            return;

        if (item is AssetID id)
            VerifyAssetReference(id, propName, required, result);
        else if (item is AssetId evilHopId)
            VerifyAssetReference(evilHopId.Value, propName, required, result);
        else if (item is GenericAssetDataContainer gadc)
        {
            if (!visited.Contains(new Archives.EvilHopReferenceTraversal.VisitKey(gadc, null)))
                gadc.Verify(this, result);
        }
        else
        {
            VerifyObjectProperties(item, result, visited);
        }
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
