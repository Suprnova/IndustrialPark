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

    internal virtual bool IsTransformCacheValid(SharpRenderer renderer, HashSet<uint> visited)
    {
        if (!driverTracker.HasDriver)
            return true;

        var activeAssetRenderer = driverTracker.ResolveActiveAssetRenderer(renderer);
        int version = activeAssetRenderer?.RenderAdaptersVersion ?? 0;
        var driverAdapter = driverTracker.ResolveAdapter(activeAssetRenderer, version);
        int driverGeneration = driverAdapter?.TransformGeneration ?? 0;
        if (!localWorldCache.Matches(LocalPreviewGeneration, activeAssetRenderer, version, driverAdapter, driverGeneration))
            return false;

        return driverTracker.IsDriverTransformCacheValid(host.AssetID, renderer, visited, driverAdapter);
    }

    private protected bool TryGetCachedLocalWorld(
        SharpRenderer renderer,
        HashSet<uint> visited,
        out int generation,
        out AssetRenderer activeAssetRenderer,
        out int renderAdaptersVersion,
        out IDriverEntityRenderAdapter driverAdapter,
        out int driverGeneration,
        out Matrix cached)
    {
        generation = LocalPreviewGeneration;
        activeAssetRenderer = driverTracker.ResolveActiveAssetRenderer(renderer);
        renderAdaptersVersion = activeAssetRenderer?.RenderAdaptersVersion ?? 0;
        if (driverTracker.HasDriver)
        {
            driverAdapter = driverTracker.ResolveAdapter(activeAssetRenderer, renderAdaptersVersion);
            driverGeneration = driverAdapter?.TransformGeneration ?? 0;
        }
        else
        {
            driverAdapter = null;
            driverGeneration = 0;
        }

        if (localWorldCache.TryGet(
            generation,
            activeAssetRenderer,
            renderAdaptersVersion,
            driverAdapter,
            driverGeneration,
            out cached))
        {
            if (driverTracker.IsDriverTransformCacheValid(host.AssetID, renderer, visited, driverAdapter))
                return true;
        }

        cached = default;
        return false;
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
        if (EntityRenderAdapter.MovementPreview && entity is VillainAsset villain)
        {
            uint movePointId = villain.MovePointId.Value;
            if (movePointId != 0)
            {
                if (!cachedMvptInitialized || cachedMovePointId != movePointId)
                {
                    CacheMovePointParameters(villain);
                    previewGeneration++;
                }

                if (hasCachedMvpt)
                {
                    int generation = LocalPreviewGeneration;
                    var activeAssetRenderer = driverTracker.ResolveActiveAssetRenderer(renderer);
                    int version = activeAssetRenderer?.RenderAdaptersVersion ?? 0;
                    if (localWorldCache.TryGet(generation, activeAssetRenderer, version, null, 0, out Matrix cachedVillain))
                        return cachedVillain;

                    Matrix villainWorld = Matrix.Scaling(ScaleVector)
                        * Matrix.Translation(cachedMvptPosition)
                        * Matrix.Translation(
                            (float)(cachedMvptZoneRadius * Math.Cos(localFrameCounter * Math.PI / 180f)),
                            0f,
                            (float)(cachedMvptZoneRadius * Math.Sin(localFrameCounter * Math.PI / 180f)));
                    localWorldCache.Store(generation, activeAssetRenderer, version, null, 0, in villainWorld);
                    return villainWorld;
                }
            }
            else if (cachedMovePointId != 0)
            {
                cachedMovePointId = 0;
                hasCachedMvpt = false;
                previewGeneration++;
            }
        }

        if (EntityRenderAdapter.MovementPreview && driverTracker.HasDriver)
        {
            if (TryGetCachedLocalWorld(
                renderer,
                visited,
                out int generation,
                out var activeAssetRenderer,
                out int renderAdaptersVersion,
                out var driverAdapter,
                out int driverGeneration,
                out Matrix cached))
            {
                return cached;
            }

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
                out Matrix drivenWorld,
                out bool cycleBroken,
                driverAdapter))
            {
                if (!cycleBroken)
                {
                    int freshDriverGeneration = driverAdapter?.TransformGeneration ?? 0;
                    cachedWorldVersion++;
                    localWorldCache.Store(
                        generation,
                        activeAssetRenderer,
                        renderAdaptersVersion,
                        driverAdapter,
                        freshDriverGeneration,
                        in drivenWorld);
                }
                return drivenWorld;
            }
        }

        return world;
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
