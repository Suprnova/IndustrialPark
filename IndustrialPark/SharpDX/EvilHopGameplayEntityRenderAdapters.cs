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
