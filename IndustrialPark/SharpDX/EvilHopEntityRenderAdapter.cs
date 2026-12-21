using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;

namespace IndustrialPark;

public class EvilHopEntityRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter, IDriverEntityRenderAdapter
{
    protected readonly AssetHost host;
    protected readonly EvilHop.Assets.EntityAsset entity;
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
    private uint cachedMovePointId;
    private bool cachedMvptInitialized;
    private bool hasCachedMvpt;
    private Vector3 cachedMvptPosition;
    private float cachedMvptZoneRadius;

    public EvilHopEntityRenderAdapter(
        AssetHost host,
        EvilHop.Assets.EntityAsset entity,
        AssetRenderer assetRenderer = null,
        IArchiveContext archiveContext = null)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.entity = entity ?? throw new ArgumentNullException(nameof(entity));
        this.assetRenderer = assetRenderer;
        this.archiveContext = archiveContext;
        driverTracker = new DriverAttachmentTracker(assetRenderer, archiveContext, allowFallbackAdapter: true);
    }

    public static EvilHopEntityRenderAdapter Create(
        AssetHost host,
        EvilHop.Assets.EntityAsset entity,
        AssetRenderer assetRenderer = null,
        IArchiveContext archiveContext = null) =>
        entity switch
        {
            PlatformAsset platform => new EvilHopPlatEntityRenderAdapter(host, platform, assetRenderer, archiveContext),
            ButtonAsset button => new EvilHopMotionEntityRenderAdapter(host, button, assetRenderer, archiveContext),
            PendulumAsset pendulum => new EvilHopMotionEntityRenderAdapter(host, pendulum, assetRenderer, archiveContext),
            PickupAsset pickup => new EvilHopPickupEntityRenderAdapter(host, pickup, assetRenderer, archiveContext),
            NPCAsset npc => new EvilHopNpcEntityRenderAdapter(host, npc, assetRenderer, archiveContext),
            PlayerAsset player => new EvilHopPlayerEntityRenderAdapter(host, player, assetRenderer, archiveContext),
            BoulderAsset boulder => new EvilHopBoulderEntityRenderAdapter(host, boulder, assetRenderer, archiveContext),
            TriggerAsset trigger => new EvilHopTriggerEntityRenderAdapter(host, trigger, assetRenderer, archiveContext),
            UIFontAsset uiFont => new EvilHopUiEntityRenderAdapter(host, uiFont, assetRenderer, archiveContext),
            UIAsset ui => new EvilHopUiEntityRenderAdapter(host, ui, assetRenderer, archiveContext),
            _ => new EvilHopEntityRenderAdapter(host, entity, assetRenderer, archiveContext)
        };

    protected IArchiveContext ResolveArchiveContext() => archiveContext ?? AssetServices.ArchiveContext;

    public AssetHost Host => host;
    public EvilHop.Assets.EntityAsset EvilHopEntity => entity;
    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;
    public override bool IsUIAsset => host.AssetType is AssetType.UI or AssetType.UIFont;

    public Vector3 UvAnimOffset => EntityRenderAdapter.MovementPreview ? uvTransSpeed * (float)localFrameCounter / 60f : Vector3.Zero;

    protected virtual uint ModelAssetId => entity.Physical.ModelId.Value;
    protected Vector3 PositionVector => new(entity.Position.X, entity.Position.Y, entity.Position.Z);
    protected Vector3 ScaleVector => new(entity.Scale.X, entity.Scale.Y, entity.Scale.Z);
    protected Vector4 ColorVector => new(entity.ColorMultiplier.R, entity.ColorMultiplier.G, entity.ColorMultiplier.B, entity.ColorMultiplier.A);

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        Vector3 scale = ScaleVector;
        float yaw = entity.Angle.X;
        float pitch = entity.Angle.Y;
        float roll = entity.Angle.Z;
        scaleRotationCache.Precompute(scale, yaw, pitch, roll);

        world = EntityRenderAdapterHelpers.ComputeEntityWorld(
            renderer,
            ResolveRenderModelId(renderer),
            scale,
            yaw,
            pitch,
            roll,
            PositionVector);

        CreateBoundingBox(renderer);
        previewGeneration++;
        ResetMovementPreview();
    }

    protected virtual uint ResolveRenderModelId(SharpRenderer renderer) => ModelAssetId;

    internal override void CollectReferencedModelIds(AssetRenderer renderer, List<uint> modelIds) =>
        AddReferencedModelId(modelIds, ModelAssetId);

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
        if (!EntityRenderAdapter.MovementPreview || !PickingMath.IsValidBoundingBox(in localBoundingBox))
            return boundingBox;

        return BoundingBoxMath.TransformBoundingBox(in localBoundingBox, in pickWorld);
    }

    public override BoundingBox GetPickingBoundingBox(SharpRenderer renderer)
    {
        if (!EntityRenderAdapter.MovementPreview || !PickingMath.IsValidBoundingBox(in localBoundingBox))
            return boundingBox;

        Matrix pickWorld = LocalWorld(renderer);
        return BoundingBoxMath.TransformBoundingBox(in localBoundingBox, in pickWorld);
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawEntity(
            renderer,
            host.IsSelected,
            host.IsInvisible,
            IsAssetHidden(renderer, host),
            EntityRenderAdapter.MovementPreview,
            ResolveRenderModelId(renderer),
            ref boundingBox);

    public override bool TryGetExportableModel(AssetRenderer renderer, out uint modelAssetId, out string assetName, out Matrix exportWorld)
    {
        modelAssetId = 0;
        assetName = null;
        exportWorld = Matrix.Identity;

        var visibility = renderer?.Visibility ?? AssetVisibilityState.Default;
        if (host.IsInvisible || visibility.IsHidden(host))
            return false;

        modelAssetId = ModelAssetId;
        assetName = host.AssetName;
        exportWorld = world;
        return true;
    }

    public override void Draw(SharpRenderer renderer)
    {
#if DEBUG
        if (host.IsSelected && !renderer.isDrawingSelectionMask)
        {
            renderer.DrawBoundingBox(boundingBox);
            renderer.debugSelectedObjects.Add($"[{host.AssetID:X8}] {host.AssetName}");
        }
#endif
        EntityRenderAdapterHelpers.DrawModelOrCube(
            renderer,
            ResolveModelAdapter(renderer, ResolveRenderModelId(renderer)),
            LocalWorld(renderer),
            ColorVector,
            UvAnimOffset,
            host.IsSelected);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer) =>
        EntityRenderAdapterHelpers.HasSpecialBlendMode(renderer, ResolveModelAdapter(renderer, ResolveRenderModelId(renderer)));

    public virtual float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (!ShouldDraw(renderer))
            return null;

        Matrix pickWorld = EntityRenderAdapter.MovementPreview ? LocalWorld(renderer) : world;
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

        Matrix pickWorld = EntityRenderAdapter.MovementPreview ? LocalWorld(renderer) : world;
        return EntityRenderAdapterHelpers.RaycastModelOrCubeAfterBoxCheck(
            renderer,
            ray,
            ResolveRenderModelId(renderer),
            pickWorld,
            shouldDraw: true);
    }

    public override float GetDistanceFrom(Vector3 cameraPosition) =>
        BoundingBoxMath.DistanceToBoundingBoxOrOrigin(cameraPosition, in boundingBox, PositionVector);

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

    private bool HasActiveVillainMovePoint =>
        entity is VillainAsset villain && villain.MovePointId.Value != 0 && hasCachedMvpt;

    protected virtual bool UsesPreviewLocalWorld => HasActiveVillainMovePoint || driverTracker.HasDriver;

    protected virtual bool UsesDriverForPreview => !HasActiveVillainMovePoint && driverTracker.HasDriver;

    protected virtual bool CanUseLocalWorldCache(SharpRenderer renderer) => true;

    protected virtual void PreparePreviewState()
    {
        if (entity is VillainAsset villain)
        {
            uint movePointId = villain.MovePointId.Value;
            if (movePointId != 0)
            {
                if (!cachedMvptInitialized || cachedMovePointId != movePointId)
                {
                    CacheMovePointParameters(villain);
                    previewGeneration++;
                }
            }
            else if (cachedMovePointId != 0)
            {
                cachedMovePointId = 0;
                hasCachedMvpt = false;
                previewGeneration++;
            }
        }
    }

    internal virtual bool IsTransformCacheValid(SharpRenderer renderer, HashSet<uint> visited)
    {
        if (entity is VillainAsset villain)
        {
            uint movePointId = villain.MovePointId.Value;
            if (movePointId != 0)
            {
                if (!cachedMvptInitialized || cachedMovePointId != movePointId)
                    return false;
            }
            else if (cachedMovePointId != 0)
            {
                return false;
            }
        }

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

        return driverAdapter == null || driverTracker.IsDriverTransformCacheValid(host.AssetID, renderer, visited, driverAdapter);
    }

    public override void UpdateMovementPreview(double frames)
    {
        localFrameCounter += frames;
        previewGeneration++;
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
        if (entity is VillainAsset villain)
            CacheMovePointParameters(villain);
    }

    private void CacheMovePointParameters(VillainAsset villain)
    {
        uint movePointId = villain.MovePointId.Value;
        cachedMovePointId = movePointId;
        cachedMvptInitialized = true;
        if (movePointId != 0 &&
            EntityRenderAdapterHelpers.TryResolveMovePointWithRadius(
                ResolveArchiveContext(),
                movePointId,
                out var mvptPosition,
                out var mvptZoneRadius))
        {
            hasCachedMvpt = true;
            cachedMvptPosition = mvptPosition;
            cachedMvptZoneRadius = mvptZoneRadius;
            return;
        }

        hasCachedMvpt = false;
        cachedMvptPosition = Vector3.Zero;
        cachedMvptZoneRadius = 0f;
    }

    public virtual Matrix PlatLocalRotation() => Matrix.Identity;

    Matrix IDriverEntityRenderAdapter.LocalWorld(SharpRenderer renderer, HashSet<uint> visited) =>
        LocalWorld(renderer, visited);

    private protected IDriverEntityRenderAdapter ResolveDriverAdapter(SharpRenderer renderer) =>
        driverTracker.ResolveAdapter(renderer);

    protected bool TryBeginDriverTraversal(ref HashSet<uint> visited, out bool ownsVisited, out bool addedSelf) =>
        driverTracker.TryBeginDriverTraversal(host.AssetID, ref visited, out ownsVisited, out addedSelf);

    protected void EndDriverTraversal(HashSet<uint> visited, bool ownsVisited, bool addedSelf) =>
        DriverAttachmentTracker.EndDriverTraversal(host.AssetID, visited, ownsVisited, addedSelf);

    public virtual Matrix LocalWorld(SharpRenderer renderer = null) => LocalWorld(renderer, null);

    protected internal virtual Matrix LocalWorld(SharpRenderer renderer, HashSet<uint> visited)
    {
        if (!EntityRenderAdapter.MovementPreview)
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
            (driverAdapter == null || driverTracker.IsDriverTransformCacheValid(host.AssetID, renderer, visited, driverAdapter)))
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
        if (HasActiveVillainMovePoint)
        {
            previewEntityWorld = Matrix.Scaling(ScaleVector)
                * Matrix.Translation(cachedMvptPosition)
                * Matrix.Translation(
                    (float)(cachedMvptZoneRadius * Math.Cos(localFrameCounter * Math.PI / 180f)),
                    0f,
                    (float)(cachedMvptZoneRadius * Math.Sin(localFrameCounter * Math.PI / 180f)));
            canCache = true;
            return true;
        }

        if (driverTracker.HasDriver)
        {
            Matrix localTransform = scaleRotationCache.GetOrCompute(
                ScaleVector,
                entity.Angle.X,
                entity.Angle.Y,
                entity.Angle.Z);
            if (driverTracker.TryComputeDrivenLocalWorld(
                host.AssetID,
                renderer,
                visited,
                in localTransform,
                PositionVector,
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

    protected (DriverEntityReference? driver, bool useRotation) FindDriverAsset()
    {
        var context = ResolveArchiveContext();
        if (context == null || entity.Links == null)
            return (null, false);

        foreach (var link in entity.Links)
        {
            if (link == null)
                continue;

            var eventSend = (BFBBEvent)link.DestinationEvent;
            uint platID;
            switch (eventSend)
            {
                case BFBBEvent.Drivenby:
                    platID = link.DestinationAssetId.Value;
                    break;
                case BFBBEvent.Mount when entity is PickupAsset:
                    platID = link.ParamWidgetAssetId.Value;
                    break;
                default:
                    continue;
            }

            if (platID != 0 && EntityRenderAdapterHelpers.TryResolveDriverEntity(context, platID, out var driverRef))
            {
                var useRotation = EntityRenderAdapterHelpers.IsEvilHopLinkParamNonZero(link.Params, 0) || eventSend == BFBBEvent.Mount;
                return (driverRef, useRotation);
            }
        }

        return (null, false);
    }

    private void FindSurf()
    {
        var context = ResolveArchiveContext();
        uint surfaceId = entity.Physical.SurfaceId.Value;
        if (surfaceId != 0 && EntityRenderAdapterHelpers.TryResolveSurfaceUvSpeed(context, surfaceId, out var speed))
        {
            uvTransSpeed = speed;
            return;
        }

        uvTransSpeed = Vector3.Zero;
    }
}
