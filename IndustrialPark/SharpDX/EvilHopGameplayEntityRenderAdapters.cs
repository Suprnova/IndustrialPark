using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System.Collections.Generic;

namespace IndustrialPark;

public sealed class EvilHopPickupEntityRenderAdapter : EvilHopEntityRenderAdapter
{
    private readonly PickupAsset pickup;
    private readonly IPickupTableLookup pickupTableLookup;
    private VersionedPickupModelCache pickupModelCache;
    private uint cachedPickupModelId;
    private IModelResourceAdapter cachedPickupModelAdapter;
    private int cachedPickupModelAdaptersVersion;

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

    internal uint CachedPickupModelId => cachedPickupModelId;
    internal IModelResourceAdapter CachedPickupModelAdapter => cachedPickupModelAdapter;
    internal int CachedPickupModelAdaptersVersion => cachedPickupModelAdaptersVersion;

    public override void ResetMovementPreview()
    {
        cachedPickupModelId = 0;
        cachedPickupModelAdapter = null;
        cachedPickupModelAdaptersVersion = 0;
        base.ResetMovementPreview();
    }

    internal override bool IsTransformCacheValid(SharpRenderer renderer, HashSet<uint> visited)
    {
        if (driverTracker.HasDriver)
        {
            var activeAssetRenderer = driverTracker.ResolveActiveAssetRenderer(renderer);
            int version = activeAssetRenderer?.RenderAdaptersVersion ?? 0;
            var driverAdapter = driverTracker.ResolveAdapter(activeAssetRenderer, version);
            if (driverAdapter != null)
                return base.IsTransformCacheValid(renderer, visited);
        }

        uint modelId = ResolveRenderModelId(renderer);
        IModelResourceAdapter modelAdapter = ResolveModelAdapter(renderer, modelId);
        int modelAdaptersVersion = renderer?.Assets?.ModelAdaptersVersion ?? 0;
        if (cachedPickupModelId != modelId ||
            !ReferenceEquals(cachedPickupModelAdapter, modelAdapter) ||
            cachedPickupModelAdaptersVersion != modelAdaptersVersion)
        {
            return false;
        }

        var activeRenderer = driverTracker.ResolveActiveAssetRenderer(renderer);
        int renderVersion = activeRenderer?.RenderAdaptersVersion ?? 0;
        return localWorldCache.Matches(LocalPreviewGeneration, activeRenderer, renderVersion, null, 0);
    }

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

    protected internal override Matrix LocalWorld(SharpRenderer renderer, HashSet<uint> visited)
    {
        if (EntityRenderAdapter.MovementPreview)
        {
            int generation = LocalPreviewGeneration;
            var activeAssetRenderer = driverTracker.ResolveActiveAssetRenderer(renderer);
            int renderAdaptersVersion = activeAssetRenderer?.RenderAdaptersVersion ?? 0;

            bool cycleBroken = false;
            if (driverTracker.HasDriver)
            {
                var driverAdapter = driverTracker.ResolveAdapter(activeAssetRenderer, renderAdaptersVersion);
                int driverGeneration = driverAdapter?.TransformGeneration ?? 0;
                if (driverAdapter != null &&
                    localWorldCache.TryGet(
                        generation,
                        activeAssetRenderer,
                        renderAdaptersVersion,
                        driverAdapter,
                        driverGeneration,
                        out Matrix cachedDriven) &&
                    driverTracker.IsDriverTransformCacheValid(host.AssetID, renderer, visited, driverAdapter))
                {
                    return cachedDriven;
                }

                Matrix localTransform = PlatLocalRotation()
                    * Matrix.Scaling(ScaleVector)
                    * Matrix.RotationYawPitchRoll(entity.Angle.X, entity.Angle.Y, entity.Angle.Z);
                if (driverTracker.TryComputeDrivenLocalWorld(
                    host.AssetID,
                    renderer,
                    visited,
                    in localTransform,
                    PositionVector,
                    out Matrix drivenWorld,
                    out cycleBroken,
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

            uint modelId = ResolveRenderModelId(renderer);
            IModelResourceAdapter modelAdapter = ResolveModelAdapter(renderer, modelId);
            int modelAdaptersVersion = renderer?.Assets?.ModelAdaptersVersion ?? 0;
            if (!cycleBroken &&
                cachedPickupModelId == modelId &&
                ReferenceEquals(cachedPickupModelAdapter, modelAdapter) &&
                cachedPickupModelAdaptersVersion == modelAdaptersVersion &&
                localWorldCache.TryGet(
                    generation,
                    activeAssetRenderer,
                    renderAdaptersVersion,
                    null,
                    0,
                    out Matrix cachedPickup))
            {
                return cachedPickup;
            }

            Matrix pickupWorld = EntityRenderAdapterHelpers.ComputePickupLocalWorld(
                modelAdapter,
                PlatLocalRotation(),
                ScaleVector,
                entity.Angle.X,
                entity.Angle.Y,
                entity.Angle.Z,
                PositionVector);

            if (!cycleBroken)
            {
                cachedPickupModelId = modelId;
                cachedPickupModelAdapter = modelAdapter;
                cachedPickupModelAdaptersVersion = modelAdaptersVersion;
                localWorldCache.Store(
                    generation,
                    activeAssetRenderer,
                    renderAdaptersVersion,
                    null,
                    0,
                    in pickupWorld);
            }

            return pickupWorld;
        }

        return world;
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

        if (host.IsSelected && !renderer.isDrawingSelectionMask && hasDetectionVolume)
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

        Matrix pickWorld = EntityRenderAdapter.MovementPreview ? LocalWorld(renderer) : world;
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

        Matrix pickWorld = EntityRenderAdapter.MovementPreview ? LocalWorld(renderer) : world;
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
