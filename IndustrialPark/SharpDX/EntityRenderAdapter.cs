using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;

namespace IndustrialPark;

public class EntityRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter, IDriverEntityRenderAdapter
{
    public static bool MovementPreview { get; set; }

    protected readonly EntityAsset entity;
    protected readonly AssetRenderer assetRenderer;
    protected readonly IArchiveContext archiveContext;

    protected Vector3 uvTransSpeed;
    protected double localFrameCounter = -1;
    protected BoundingBox localBoundingBox;
    private protected readonly DriverAttachmentTracker driverTracker;
    private protected int previewGeneration;
    private protected int cachedWorldVersion;
    private protected ScaleRotationMatrixCache scaleRotationCache;
    private protected LocalWorldTransformCache localWorldCache;
    private protected GenerationMatrixCache platLocalRotationCache;

    public EntityRenderAdapter(EntityAsset entity, AssetRenderer assetRenderer = null, IArchiveContext archiveContext = null)
    {
        this.entity = entity ?? throw new ArgumentNullException(nameof(entity));
        this.assetRenderer = assetRenderer;
        this.archiveContext = archiveContext;
        driverTracker = new DriverAttachmentTracker(assetRenderer, archiveContext, allowFallbackAdapter: true);
    }

    public static EntityRenderAdapter Create(EntityAsset entity, AssetRenderer assetRenderer = null, IArchiveContext archiveContext = null) =>
        entity switch
        {
            AssetPLAT plat => new PlatEntityRenderAdapter(plat, assetRenderer, archiveContext),
            AssetWithMotion motion => new MotionEntityRenderAdapter(motion, assetRenderer, archiveContext),
            AssetPKUP pkup => new PickupEntityRenderAdapter(pkup, assetRenderer, archiveContext),
            AssetNPC npc => new NpcEntityRenderAdapter(npc, assetRenderer, archiveContext),
            AssetVIL vil => new VilEntityRenderAdapter(vil, assetRenderer, archiveContext),
            AssetPLYR plyr => new PlyrEntityRenderAdapter(plyr, assetRenderer, archiveContext),
            AssetTRIG trig => new TrigEntityRenderAdapter(trig, assetRenderer, archiveContext),
            AssetBOUL boul => new BoulEntityRenderAdapter(boul, assetRenderer, archiveContext),
            AssetUI ui => new UiEntityRenderAdapter(ui, assetRenderer, archiveContext),
            _ => new EntityRenderAdapter(entity, assetRenderer, archiveContext)
        };

    protected IArchiveContext ResolveArchiveContext() => archiveContext ?? AssetServices.ArchiveContext;

    public EntityAsset Entity => entity;
    public override uint AssetID => entity.assetID;
    public override object TargetAsset => entity;
    public override bool IsSelected => entity.isSelected;
    public override bool IsUIAsset => entity.assetType is AssetType.UI or AssetType.UIFont;

    public Vector3 UvAnimOffset => MovementPreview ? uvTransSpeed * (float)localFrameCounter / 60f : Vector3.Zero;

    protected virtual uint ResolveRenderModelId(SharpRenderer renderer) => entity.Model;

    internal override void CollectReferencedModelIds(AssetRenderer renderer, List<uint> modelIds) =>
        AddReferencedModelId(modelIds, entity.Model);

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        Vector3 scale = entity.ScaleVector;
        float yaw = entity.YawRadians;
        float pitch = entity.PitchRadians;
        float roll = entity.RollRadians;
        scaleRotationCache.Precompute(scale, yaw, pitch, roll);

        world = EntityRenderAdapterHelpers.ComputeEntityWorld(
            renderer,
            ResolveRenderModelId(renderer),
            scale,
            yaw,
            pitch,
            roll,
            entity.PositionVector);

        CreateBoundingBox(renderer);
        previewGeneration++;
        ResetMovementPreview();
    }

    protected virtual void CreateBoundingBox(SharpRenderer renderer)
    {
        uint modelId = ResolveRenderModelId(renderer);
        EntityRenderAdapterHelpers.CreateEntityBoundingBoxes(
            renderer,
            modelId,
            world,
            out boundingBox,
            out localBoundingBox);
    }

    protected BoundingBox GetPickingBoundingBox(in Matrix pickWorld)
    {
        if (!MovementPreview || !PickingMath.IsValidBoundingBox(in localBoundingBox))
            return boundingBox;

        return BoundingBoxMath.TransformBoundingBox(in localBoundingBox, in pickWorld);
    }

    public override BoundingBox GetPickingBoundingBox(SharpRenderer renderer)
    {
        if (!MovementPreview || !PickingMath.IsValidBoundingBox(in localBoundingBox))
            return boundingBox;

        Matrix pickWorld = LocalWorld(renderer);
        return BoundingBoxMath.TransformBoundingBox(in localBoundingBox, in pickWorld);
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawEntity(
            renderer,
            entity.isSelected,
            entity.isInvisible,
            IsAssetHidden(renderer, entity),
            MovementPreview,
            ResolveRenderModelId(renderer),
            ref boundingBox);

    public override bool TryGetExportableModel(AssetRenderer renderer, out uint modelAssetId, out string assetName, out Matrix exportWorld)
    {
        modelAssetId = 0;
        assetName = null;
        exportWorld = Matrix.Identity;

        var visibility = renderer?.Visibility ?? AssetVisibilityState.Default;
        if (entity.isInvisible || visibility.IsHidden(entity))
            return false;

        modelAssetId = entity.Model;
        assetName = entity.assetName;
        exportWorld = world;
        return true;
    }

#if DEBUG
    protected void DrawDebug(SharpRenderer renderer)
    {
        renderer.DrawBoundingBox(boundingBox);
        renderer.debugSelectedObjects.Add($"[{entity.assetID:X8}] {entity.assetName}");
    }
#endif

    public override void Draw(SharpRenderer renderer)
    {
#if DEBUG
        if (entity.isSelected && !renderer.isDrawingSelectionMask)
            DrawDebug(renderer);
#endif
        EntityRenderAdapterHelpers.DrawModelOrCube(
            renderer,
            ResolveModelAdapter(renderer, ResolveRenderModelId(renderer)),
            LocalWorld(renderer),
            entity.ColorVector,
            UvAnimOffset,
            entity.isSelected);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer) =>
        EntityRenderAdapterHelpers.HasSpecialBlendMode(renderer, ResolveModelAdapter(renderer, ResolveRenderModelId(renderer)));

    internal override ulong GetDrawPasses(SharpRenderer renderer) => GetModelDrawPasses(renderer, ResolveRenderModelId(renderer));

    public virtual float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (!ShouldDraw(renderer))
            return null;

        Matrix pickWorld = MovementPreview ? LocalWorld(renderer) : world;
        BoundingBox pickBox = GetPickingBoundingBox(in pickWorld);
        return EntityRenderAdapterHelpers.RaycastModelOrCube(
            renderer,
            ray,
            ResolveRenderModelId(renderer),
            pickWorld,
            ref pickBox,
            shouldDraw: true);
    }

    float? IAssetPickAdapter.GetIntersectionPositionAfterBoxCheck(SharpRenderer renderer, Ray ray) =>
        GetIntersectionPositionAfterBoxCheck(renderer, ray);

    internal virtual float? GetIntersectionPositionAfterBoxCheck(SharpRenderer renderer, Ray ray)
    {
        if (!ShouldDraw(renderer))
            return null;

        Matrix pickWorld = MovementPreview ? LocalWorld(renderer) : world;
        return EntityRenderAdapterHelpers.RaycastModelOrCubeAfterBoxCheck(
            renderer,
            ray,
            ResolveRenderModelId(renderer),
            pickWorld,
            shouldDraw: true);
    }

    public override float GetDistanceFrom(Vector3 cameraPosition) =>
        BoundingBoxMath.DistanceToBoundingBoxOrOrigin(cameraPosition, in boundingBox, entity.PositionVector);

    public override float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward) =>
        ComputeBoundingBoxCameraDepth(in boundingBox, cameraPosition, cameraForward);

    private protected virtual int LocalPreviewGeneration => previewGeneration;

    internal int TransformGeneration => unchecked(LocalPreviewGeneration + cachedWorldVersion);

    int IDriverEntityRenderAdapter.TransformGeneration => TransformGeneration;

    bool IDriverEntityRenderAdapter.HasDriver => driverTracker.HasDriver;

    bool IDriverEntityRenderAdapter.IsTransformCacheValid(SharpRenderer renderer) =>
        IsTransformCacheValid(renderer, null);

    bool IDriverEntityRenderAdapter.IsTransformCacheValid(SharpRenderer renderer, HashSet<uint> visited) =>
        IsTransformCacheValid(renderer, visited);

    internal bool IsTransformCacheValid(SharpRenderer renderer) =>
        IsTransformCacheValid(renderer, null);

    protected virtual bool UsesPreviewLocalWorld => driverTracker.HasDriver;

    protected virtual bool UsesDriverForPreview => driverTracker.HasDriver;

    protected virtual bool CanUseLocalWorldCache(SharpRenderer renderer) => true;

    protected virtual void PreparePreviewState() { }

    internal virtual bool IsTransformCacheValid(SharpRenderer renderer, HashSet<uint> visited)
    {
        if (!CanUseLocalWorldCache(renderer))
            return false;

        if (!UsesPreviewLocalWorld)
            return true;

        var activeAssetRenderer = driverTracker.ResolveActiveAssetRenderer(renderer);
        int version = activeAssetRenderer?.RenderAdaptersVersion ?? 0;
        IDriverEntityRenderAdapter driverAdapter = null;
        int driverGeneration = 0;
        if (UsesDriverForPreview)
        {
            driverAdapter = driverTracker.ResolveAdapter(activeAssetRenderer, version);
            driverGeneration = driverAdapter?.TransformGeneration ?? 0;
        }

        uint modelId = ResolveRenderModelId(renderer);
        IModelResourceAdapter modelAdapter = ResolveModelAdapter(renderer, modelId);
        int modelAdaptersVersion = renderer?.Assets?.ModelAdaptersVersion ?? 0;
        if (!localWorldCache.Matches(
            LocalPreviewGeneration,
            activeAssetRenderer,
            version,
            driverAdapter,
            driverGeneration,
            modelId,
            modelAdapter,
            modelAdaptersVersion))
        {
            return false;
        }

        return driverAdapter == null || driverTracker.IsDriverTransformCacheValid(entity.assetID, renderer, visited, driverAdapter);
    }

    public override void UpdateMovementPreview(double frames)
    {
        localFrameCounter += frames;
        previewGeneration++;
    }

    public virtual Matrix PlatLocalRotation() => Matrix.Identity;

    Matrix IDriverEntityRenderAdapter.LocalWorld(SharpRenderer renderer, HashSet<uint> visited) =>
        LocalWorld(renderer, visited);

    protected EntityRenderAdapter ResolveDriverAdapter(SharpRenderer renderer) =>
        driverTracker.ResolveAdapter(renderer) as EntityRenderAdapter;

    private protected IDriverEntityRenderAdapter ResolveDriverEntityAdapter(SharpRenderer renderer) =>
        driverTracker.ResolveAdapter(renderer);

    protected bool TryBeginDriverTraversal(ref HashSet<uint> visited, out bool ownsVisited, out bool addedSelf) =>
        driverTracker.TryBeginDriverTraversal(entity.assetID, ref visited, out ownsVisited, out addedSelf);

    protected void EndDriverTraversal(HashSet<uint> visited, bool ownsVisited, bool addedSelf) =>
        DriverAttachmentTracker.EndDriverTraversal(entity.assetID, visited, ownsVisited, addedSelf);

    public Matrix LocalWorld(SharpRenderer renderer = null) => LocalWorld(renderer, null);

    protected internal virtual Matrix LocalWorld(SharpRenderer renderer, HashSet<uint> visited)
    {
        if (!MovementPreview)
            return world;

        PreparePreviewState();
        if (!UsesPreviewLocalWorld)
            return world;

        int generation = LocalPreviewGeneration;
        var activeAssetRenderer = driverTracker.ResolveActiveAssetRenderer(renderer);
        int renderAdaptersVersion = activeAssetRenderer?.RenderAdaptersVersion ?? 0;
        IDriverEntityRenderAdapter driverAdapter = null;
        int driverGeneration = 0;
        bool usesDriver = UsesDriverForPreview;
        if (usesDriver)
        {
            driverAdapter = driverTracker.ResolveAdapter(activeAssetRenderer, renderAdaptersVersion);
            driverGeneration = driverAdapter?.TransformGeneration ?? 0;
        }

        uint modelId = ResolveRenderModelId(renderer);
        IModelResourceAdapter modelAdapter = ResolveModelAdapter(renderer, modelId);
        int modelAdaptersVersion = renderer?.Assets?.ModelAdaptersVersion ?? 0;

        if (CanUseLocalWorldCache(renderer) &&
            localWorldCache.TryGet(
                generation,
                activeAssetRenderer,
                renderAdaptersVersion,
                driverAdapter,
                driverGeneration,
                modelId,
                modelAdapter,
                modelAdaptersVersion,
                out Matrix cached) &&
            (driverAdapter == null || driverTracker.IsDriverTransformCacheValid(entity.assetID, renderer, visited, driverAdapter)))
        {
            return cached;
        }

        if (!TryComputePreviewLocalWorld(
            renderer,
            visited,
            driverAdapter,
            out Matrix previewEntityWorld,
            out bool canCache))
        {
            return world;
        }

        Matrix finalWorld = EntityRenderAdapterHelpers.PremultiplyModelTransform(modelAdapter, in previewEntityWorld);

        if (canCache)
        {
            int freshGeneration = LocalPreviewGeneration;
            int freshDriverGeneration = 0;
            IDriverEntityRenderAdapter storedDriver = null;
            if (usesDriver && driverAdapter != null)
            {
                storedDriver = driverAdapter;
                freshDriverGeneration = driverAdapter.TransformGeneration;
                cachedWorldVersion++;
            }

            localWorldCache.Store(
                freshGeneration,
                activeAssetRenderer,
                renderAdaptersVersion,
                storedDriver,
                freshDriverGeneration,
                modelId,
                modelAdapter,
                modelAdaptersVersion,
                in finalWorld);
        }

        return finalWorld;
    }

    private protected virtual bool TryComputePreviewLocalWorld(
        SharpRenderer renderer,
        HashSet<uint> visited,
        IDriverEntityRenderAdapter driverAdapter,
        out Matrix previewEntityWorld,
        out bool canCache)
    {
        if (driverTracker.HasDriver)
        {
            Matrix localTransform = scaleRotationCache.GetOrCompute(
                entity.ScaleVector,
                entity.YawRadians,
                entity.PitchRadians,
                entity.RollRadians);
            if (driverTracker.TryComputeDrivenLocalWorld(
                entity.assetID,
                renderer,
                visited,
                in localTransform,
                entity.PositionVector,
                out previewEntityWorld,
                out bool cycleBroken,
                driverAdapter))
            {
                canCache = !cycleBroken;
                return true;
            }
        }

        previewEntityWorld = default;
        canCache = false;
        return false;
    }

    public override void ResetMovementPreview()
    {
        localFrameCounter = -1;
        previewGeneration++;
        localWorldCache.Invalidate();
        platLocalRotationCache.Invalidate();
        FindSurf();
        var (resolvedDriver, useRotation) = FindDriverAsset();
        driverTracker.SetDriver(resolvedDriver, useRotation);
    }

    protected (DriverEntityReference? driver, bool useRotation) FindDriverAsset()
    {
        var context = ResolveArchiveContext();
        if (context == null || entity.RawLinks == null)
            return (null, false);

        foreach (var link in entity.RawLinks)
        {
            uint platID;
            switch (link.EventSendBFBB)
            {
                case BFBBEvent.Drivenby:
                    platID = link.TargetAsset;
                    break;
                case BFBBEvent.Mount when entity is AssetPKUP:
                    platID = link.ArgumentAsset;
                    break;
                default:
                    continue;
            }
            if (platID != 0 && EntityRenderAdapterHelpers.TryResolveDriverEntity(context, platID, out var driverRef))
            {
                var useRotation = link.FloatParameter1 != 0 || link.EventSendBFBB == BFBBEvent.Mount;
                return (driverRef, useRotation);
            }
        }
        return (null, false);
    }

    private void FindSurf()
    {
        var context = ResolveArchiveContext();
        if (entity.Surface != 0 && EntityRenderAdapterHelpers.TryResolveSurfaceUvSpeed(context, entity.Surface, out var speed))
        {
            uvTransSpeed = speed;
            return;
        }
        uvTransSpeed = Vector3.Zero;
    }
}
