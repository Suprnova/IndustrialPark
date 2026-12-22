using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;

namespace IndustrialPark;

public sealed class PickupEntityRenderAdapter : EntityRenderAdapter
{
    private readonly AssetPKUP pkup;
    private readonly IPickupTableLookup pickupTableLookup;
    private VersionedPickupModelCache pickupModelCache;

    public PickupEntityRenderAdapter(
        AssetPKUP entity,
        AssetRenderer assetRenderer = null,
        IArchiveContext archiveContext = null,
        IPickupTableLookup pickupTableLookup = null)
        : base(entity, assetRenderer, archiveContext)
    {
        pkup = entity;
        this.pickupTableLookup = pickupTableLookup;
    }

    internal uint CachedPickupModelId => localWorldCache.ModelId;
    internal IModelResourceAdapter CachedPickupModelAdapter => localWorldCache.ModelAdapter;
    internal int CachedPickupModelAdaptersVersion => localWorldCache.ModelAdaptersVersion;

    protected override bool UsesPreviewLocalWorld => true;

    protected override uint ResolveRenderModelId(SharpRenderer renderer)
    {
        IPickupTableLookup lookup = pickupTableLookup ?? renderer?.SceneState ?? SceneStateService.Default;
        return pickupModelCache.ResolveModelId(lookup, pkup.PickReferenceID);
    }

    internal override void CollectReferencedModelIds(AssetRenderer renderer, List<uint> modelIds)
    {
        IPickupTableLookup lookup = pickupTableLookup ?? renderer?.SceneState ?? SceneStateService.Default;
        AddReferencedModelId(modelIds, pickupModelCache.ResolveModelId(lookup, pkup.PickReferenceID));
    }

    public override bool TryGetExportableModel(AssetRenderer renderer, out uint modelAssetId, out string assetName, out Matrix exportWorld)
    {
        modelAssetId = 0;
        assetName = null;
        exportWorld = Matrix.Identity;

        var visibility = renderer?.Visibility ?? AssetVisibilityState.Default;
        if (pkup.isInvisible || visibility.IsHidden(pkup))
            return false;

        IPickupTableLookup lookup = pickupTableLookup ?? renderer?.SceneState ?? SceneStateService.Default;
        if (!pickupModelCache.TryResolve(lookup, pkup.PickReferenceID, out uint resolvedModelId))
            return false;

        modelAssetId = resolvedModelId;
        assetName = pkup.assetName;
        exportWorld = world;
        return true;
    }

    public override Matrix PlatLocalRotation()
    {
        int generation = LocalPreviewGeneration;
        if (platLocalRotationCache.TryGet(generation, out Matrix cached))
            return cached;

        Matrix rotation = Matrix.RotationY((float)localFrameCounter * MathUtil.Pi / 60f);
        platLocalRotationCache.Store(generation, in rotation);
        return rotation;
    }

    private protected override bool TryComputePreviewLocalWorld(
        SharpRenderer renderer,
        HashSet<uint> visited,
        IDriverEntityRenderAdapter driverAdapter,
        out Matrix previewEntityWorld,
        out bool canCache)
    {
        bool cycleBroken = false;
        if (driverTracker.HasDriver)
        {
            Matrix localTransform = PlatLocalRotation()
                * Matrix.Scaling(pkup.ScaleVector)
                * Matrix.RotationYawPitchRoll(pkup.YawRadians, pkup.PitchRadians, pkup.RollRadians);
            if (driverTracker.TryComputeDrivenLocalWorld(
                pkup.assetID,
                renderer,
                visited,
                in localTransform,
                pkup.PositionVector,
                out previewEntityWorld,
                out cycleBroken,
                driverAdapter))
            {
                canCache = !cycleBroken;
                return true;
            }
        }

        previewEntityWorld = PlatLocalRotation()
            * Matrix.Scaling(pkup.ScaleVector)
            * Matrix.RotationYawPitchRoll(pkup.YawRadians, pkup.PitchRadians, pkup.RollRadians)
            * Matrix.Translation(pkup.PositionVector);
        canCache = !cycleBroken;
        return true;
    }
}

public sealed class NpcEntityRenderAdapter : EntityRenderAdapter
{
    private readonly AssetNPC npc;
    private Matrix detectionWorld;
    private float detectionFov;
    private bool hasDetectionVolume;

    public NpcEntityRenderAdapter(AssetNPC entity, AssetRenderer assetRenderer = null, IArchiveContext archiveContext = null)
        : base(entity, assetRenderer, archiveContext)
    {
        npc = entity;
    }

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        base.CalculateTransformation(renderer);

        hasDetectionVolume = EntityRenderAdapterHelpers.TryComputeNpcDetectionVolume(
            npc.PositionVector,
            npc.YawRadians,
            npc.ActivateFOV,
            npc.ActivateRadius,
            npc.DetectHeight,
            npc.DetectHeightOffset,
            out detectionWorld,
            out detectionFov);
    }

    public override void Draw(SharpRenderer renderer)
    {
        EntityRenderAdapterHelpers.DrawModelOrCube(
            renderer,
            ResolveModelAdapter(renderer, npc.Model),
            LocalWorld(renderer),
            npc.ColorVector,
            UvAnimOffset,
            npc.isSelected,
            ensureOpaqueAlpha: true);

        if (npc.isSelected && !renderer.isDrawingSelectionMask && hasDetectionVolume && IsLastDrawPass(renderer))
            renderer.DrawDetectionSector(detectionWorld, detectionFov);
    }
}

public sealed class VilEntityRenderAdapter : EntityRenderAdapter
{
    private readonly AssetVIL vil;
    private bool cachedMvptInitialized;
    private uint cachedMovePointId;
    private bool hasCachedMvpt;
    private Vector3 cachedMvptPosition;
    private float cachedMvptZoneRadius;

    public VilEntityRenderAdapter(AssetVIL entity, AssetRenderer assetRenderer = null, IArchiveContext archiveContext = null)
        : base(entity, assetRenderer, archiveContext)
    {
        vil = entity;
    }

    internal uint CachedMovePointId => cachedMovePointId;
    internal bool HasCachedMovePoint => hasCachedMvpt;

    public override void ResetMovementPreview()
    {
        base.ResetMovementPreview();
        CacheMovePointParameters();
    }

    private void CacheMovePointParameters()
    {
        cachedMovePointId = vil.MovePoint;
        cachedMvptInitialized = true;
        if (vil.MovePoint != 0 &&
            EntityRenderAdapterHelpers.TryResolveMovePointWithRadius(
                ResolveArchiveContext(),
                vil.MovePoint,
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

    public override void Draw(SharpRenderer renderer)
    {
        EntityRenderAdapterHelpers.DrawModelOrCube(
            renderer,
            ResolveModelAdapter(renderer, vil.Model),
            LocalWorld(renderer),
            vil.ColorVector,
            UvAnimOffset,
            vil.isSelected);
    }

    private bool HasActiveMovePoint => vil.MovePoint != 0 && hasCachedMvpt;

    protected override bool UsesPreviewLocalWorld => HasActiveMovePoint || driverTracker.HasDriver;

    protected override bool UsesDriverForPreview => !HasActiveMovePoint && driverTracker.HasDriver;

    protected override void PreparePreviewState()
    {
        if (vil.MovePoint != 0)
        {
            if (!cachedMvptInitialized || cachedMovePointId != vil.MovePoint)
            {
                CacheMovePointParameters();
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

    internal override bool IsTransformCacheValid(SharpRenderer renderer, HashSet<uint> visited)
    {
        if (vil.MovePoint != 0)
        {
            if (!cachedMvptInitialized || cachedMovePointId != vil.MovePoint)
                return false;
        }
        else if (cachedMovePointId != 0)
        {
            return false;
        }

        return base.IsTransformCacheValid(renderer, visited);
    }

    private protected override bool TryComputePreviewLocalWorld(
        SharpRenderer renderer,
        HashSet<uint> visited,
        IDriverEntityRenderAdapter driverAdapter,
        out Matrix previewEntityWorld,
        out bool canCache)
    {
        if (HasActiveMovePoint)
        {
            previewEntityWorld = Matrix.Scaling(vil.ScaleVector)
                * Matrix.Translation(cachedMvptPosition)
                * Matrix.Translation(
                    (float)(cachedMvptZoneRadius * Math.Cos(localFrameCounter * Math.PI / 180f)),
                    0f,
                    (float)(cachedMvptZoneRadius * Math.Sin(localFrameCounter * Math.PI / 180f)));
            canCache = true;
            return true;
        }

        return base.TryComputePreviewLocalWorld(renderer, visited, driverAdapter, out previewEntityWorld, out canCache);
    }
}

public sealed class PlyrEntityRenderAdapter : EntityRenderAdapter
{
    public PlyrEntityRenderAdapter(AssetPLYR entity, AssetRenderer assetRenderer = null, IArchiveContext archiveContext = null)
        : base(entity, assetRenderer, archiveContext)
    {
    }

    protected override void CreateBoundingBox(SharpRenderer renderer)
    {
        uint modelId = ResolveRenderModelId(renderer);
        EntityRenderAdapterHelpers.CreateEntityBoundingBoxes(
            renderer,
            modelId,
            world,
            out boundingBox,
            out localBoundingBox,
            renderer?.pyramidVertices,
            fallbackScale: 1f);
    }

    public override void Draw(SharpRenderer renderer)
    {
        EntityRenderAdapterHelpers.DrawModelOrPyramid(
            renderer,
            ResolveModelAdapter(renderer, ResolveRenderModelId(renderer)),
            LocalWorld(renderer),
            entity.ColorVector,
            UvAnimOffset,
            entity.isSelected,
            ensureOpaqueAlpha: true);
    }

    public override float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (!ShouldDraw(renderer))
            return null;

        Matrix pickWorld = MovementPreview ? LocalWorld(renderer) : world;
        BoundingBox pickBox = GetPickingBoundingBox(in pickWorld);
        return EntityRenderAdapterHelpers.RaycastModelOrPyramid(
            renderer,
            ray,
            ResolveRenderModelId(renderer),
            pickWorld,
            ref pickBox,
            shouldDraw: true,
            fallbackScale: 1f);
    }

    internal override float? GetIntersectionPositionAfterBoxCheck(SharpRenderer renderer, Ray ray)
    {
        if (!ShouldDraw(renderer))
            return null;

        Matrix pickWorld = MovementPreview ? LocalWorld(renderer) : world;
        return EntityRenderAdapterHelpers.RaycastModelOrPyramidAfterBoxCheck(
            renderer,
            ray,
            ResolveRenderModelId(renderer),
            pickWorld,
            shouldDraw: true,
            fallbackScale: 1f);
    }
}

public sealed class BoulEntityRenderAdapter : EntityRenderAdapter
{
    public BoulEntityRenderAdapter(AssetBOUL entity, AssetRenderer assetRenderer = null, IArchiveContext archiveContext = null)
        : base(entity, assetRenderer, archiveContext)
    {
    }

    public override void Draw(SharpRenderer renderer)
    {
        EntityRenderAdapterHelpers.DrawModelOrCube(
            renderer,
            ResolveModelAdapter(renderer, entity.Model),
            LocalWorld(renderer),
            entity.ColorVector,
            UvAnimOffset,
            entity.isSelected,
            ensureOpaqueAlpha: true);
    }
}
