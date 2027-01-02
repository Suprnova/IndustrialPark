using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;

namespace IndustrialPark.Rendering;

public sealed class EvilHopPickupEntityRenderAdapter : EvilHopEntityRenderAdapter
{
    private readonly PickupAsset pickup;
    private readonly IPickupTableLookup pickupTableLookup;
    private VersionedPickupModelCache pickupModelCache;

    public EvilHopPickupEntityRenderAdapter(
        AssetHost host,
        PickupAsset pickup,
        AssetRenderer assetRenderer = null,
        IArchiveContext archiveContext = null,
        IPickupTableLookup pickupTableLookup = null)
        : base(host, pickup, assetRenderer, archiveContext)
    {
        this.pickup = pickup;
        this.pickupTableLookup = pickupTableLookup;
    }

    internal uint CachedPickupModelId => localWorldCache.ModelId;
    internal IModelResourceAdapter CachedPickupModelAdapter => localWorldCache.ModelAdapter;
    internal int CachedPickupModelAdaptersVersion => localWorldCache.ModelAdaptersVersion;

    protected override bool UsesPreviewLocalWorld => true;

    protected override uint ResolveRenderModelId(SharpRenderer renderer)
    {
        IPickupTableLookup lookup = pickupTableLookup ?? renderer?.SceneState ?? SceneStateService.Default;
        return pickupModelCache.ResolveModelId(lookup, (uint)pickup.PickupHash);
    }

    internal override void CollectReferencedModelIds(AssetRenderer renderer, List<uint> modelIds)
    {
        IPickupTableLookup lookup = pickupTableLookup ?? renderer?.SceneState ?? SceneStateService.Default;
        AddReferencedModelId(modelIds, pickupModelCache.ResolveModelId(lookup, (uint)pickup.PickupHash));
    }

    public override bool TryGetExportableModel(AssetRenderer renderer, out uint modelAssetId, out string assetName, out Matrix exportWorld)
    {
        modelAssetId = 0;
        assetName = null;
        exportWorld = Matrix.Identity;

        var visibility = renderer?.Visibility ?? AssetVisibilityState.Default;
        if (host.IsInvisible || visibility.IsHidden(host))
            return false;

        IPickupTableLookup lookup = pickupTableLookup ?? renderer?.SceneState ?? SceneStateService.Default;
        if (!pickupModelCache.TryResolve(lookup, (uint)pickup.PickupHash, out uint resolvedModelId))
            return false;

        modelAssetId = resolvedModelId;
        assetName = host.AssetName;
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
                * Matrix.Scaling(ScaleVector)
                * Matrix.RotationYawPitchRoll(entity.Angle.X, entity.Angle.Y, entity.Angle.Z);
            if (driverTracker.TryComputeDrivenLocalWorld(
                host.AssetID,
                renderer,
                visited,
                in localTransform,
                PositionVector,
                out previewEntityWorld,
                out cycleBroken,
                driverAdapter))
            {
                canCache = !cycleBroken;
                return true;
            }
        }

        previewEntityWorld = PlatLocalRotation()
            * Matrix.Scaling(ScaleVector)
            * Matrix.RotationYawPitchRoll(entity.Angle.X, entity.Angle.Y, entity.Angle.Z)
            * Matrix.Translation(PositionVector);
        canCache = !cycleBroken;
        return true;
    }
}

public sealed class EvilHopNpcEntityRenderAdapter : EvilHopEntityRenderAdapter
{
    private readonly NPCAsset npc;
    private Matrix detectionWorld;
    private float detectionFov;
    private bool hasDetectionVolume;

    public EvilHopNpcEntityRenderAdapter(
        AssetHost host,
        NPCAsset npc,
        AssetRenderer assetRenderer = null,
        IArchiveContext archiveContext = null)
        : base(host, npc, assetRenderer, archiveContext)
    {
        this.npc = npc;
    }

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        base.CalculateTransformation(renderer);

        hasDetectionVolume = EntityRenderAdapterHelpers.TryComputeNpcDetectionVolume(
            PositionVector,
            npc.Angle.X,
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
            ResolveModelAdapter(renderer, ResolveRenderModelId(renderer)),
            LocalWorld(renderer),
            ColorVector,
            UvAnimOffset,
            host.IsSelected,
            ensureOpaqueAlpha: true);

        if (host.IsSelected && !renderer.isDrawingSelectionMask && hasDetectionVolume && IsLastDrawPass(renderer))
            renderer.DrawDetectionSector(detectionWorld, detectionFov);
    }
}

public sealed class EvilHopPlayerEntityRenderAdapter : EvilHopEntityRenderAdapter
{
    public EvilHopPlayerEntityRenderAdapter(
        AssetHost host,
        PlayerAsset player,
        AssetRenderer assetRenderer = null,
        IArchiveContext archiveContext = null)
        : base(host, player, assetRenderer, archiveContext)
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
            ColorVector,
            UvAnimOffset,
            host.IsSelected,
            ensureOpaqueAlpha: true);
    }

    public override float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (!ShouldDraw(renderer))
            return null;

        Matrix pickWorld = EntityRenderAdapterHelpers.MovementPreview ? LocalWorld(renderer) : world;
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

        Matrix pickWorld = EntityRenderAdapterHelpers.MovementPreview ? LocalWorld(renderer) : world;
        return EntityRenderAdapterHelpers.RaycastModelOrPyramidAfterBoxCheck(
            renderer,
            ray,
            ResolveRenderModelId(renderer),
            pickWorld,
            shouldDraw: true,
            fallbackScale: 1f);
    }
}

public sealed class EvilHopBoulderEntityRenderAdapter : EvilHopEntityRenderAdapter
{
    public EvilHopBoulderEntityRenderAdapter(
        AssetHost host,
        BoulderAsset boulder,
        AssetRenderer assetRenderer = null,
        IArchiveContext archiveContext = null)
        : base(host, boulder, assetRenderer, archiveContext)
    {
    }

    public override void Draw(SharpRenderer renderer)
    {
        EntityRenderAdapterHelpers.DrawModelOrCube(
            renderer,
            ResolveModelAdapter(renderer, ResolveRenderModelId(renderer)),
            LocalWorld(renderer),
            ColorVector,
            UvAnimOffset,
            host.IsSelected,
            ensureOpaqueAlpha: true);
    }
}

public sealed class EvilHopVillainEntityRenderAdapter : EvilHopEntityRenderAdapter
{
    private readonly VillainAsset villain;
    private uint cachedMovePointId;
    private bool cachedMvptInitialized;
    private bool hasCachedMvpt;
    private Vector3 cachedMvptPosition;
    private float cachedMvptZoneRadius;

    public EvilHopVillainEntityRenderAdapter(
        AssetHost host,
        VillainAsset villain,
        AssetRenderer assetRenderer = null,
        IArchiveContext archiveContext = null)
        : base(host, villain, assetRenderer, archiveContext)
    {
        this.villain = villain;
    }

    internal uint CachedMovePointId => cachedMovePointId;
    internal bool HasCachedMovePoint => hasCachedMvpt;

    private bool HasActiveMovePoint => villain.MovePointId.Value != 0 && hasCachedMvpt;

    protected override bool UsesPreviewLocalWorld => HasActiveMovePoint || driverTracker.HasDriver;

    protected override bool UsesDriverForPreview => !HasActiveMovePoint && driverTracker.HasDriver;

    public override void ResetMovementPreview()
    {
        base.ResetMovementPreview();
        CacheMovePointParameters();
    }

    private void CacheMovePointParameters()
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

    protected override void PreparePreviewState()
    {
        uint movePointId = villain.MovePointId.Value;
        if (movePointId != 0)
        {
            if (!cachedMvptInitialized || cachedMovePointId != movePointId)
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
            previewEntityWorld = Matrix.Scaling(ScaleVector)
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
