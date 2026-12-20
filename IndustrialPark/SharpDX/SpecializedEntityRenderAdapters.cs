using IndustrialPark.Assets;
using SharpDX;
using SharpDX.Direct3D11;
using System;
using System.Collections.Generic;
using System.Drawing;

namespace IndustrialPark;

public sealed class PickupEntityRenderAdapter : EntityRenderAdapter
{
    private readonly AssetPKUP pkup;
    private readonly IPickupTableLookup pickupTableLookup;
    private VersionedPickupModelCache pickupModelCache;
    private uint cachedPickupModelId;
    private IModelResourceAdapter cachedPickupModelAdapter;
    private int cachedPickupModelAdaptersVersion;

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

    protected internal override Matrix LocalWorld(SharpRenderer renderer, HashSet<uint> visited)
    {
        if (MovementPreview)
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
                    (!driverAdapter.HasDriver || driverAdapter.IsTransformCacheValid(renderer)))
                {
                    return cachedDriven;
                }

                Matrix localTransform = PlatLocalRotation()
                    * Matrix.Scaling(pkup.ScaleVector)
                    * Matrix.RotationYawPitchRoll(pkup.YawRadians, pkup.PitchRadians, pkup.RollRadians);
                if (driverTracker.TryComputeDrivenLocalWorld(
                    pkup.assetID,
                    renderer,
                    visited,
                    in localTransform,
                    pkup.PositionVector,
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
                pkup.ScaleVector,
                pkup.YawRadians,
                pkup.PitchRadians,
                pkup.RollRadians,
                pkup.PositionVector);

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

        if (npc.isSelected && !renderer.isDrawingSelectionMask && hasDetectionVolume)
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

    protected internal override Matrix LocalWorld(SharpRenderer renderer, HashSet<uint> visited)
    {
        if (MovementPreview && vil.MovePoint != 0)
        {
            if (!cachedMvptInitialized || cachedMovePointId != vil.MovePoint)
            {
                CacheMovePointParameters();
                previewGeneration++;
            }

            if (hasCachedMvpt)
            {
                int generation = LocalPreviewGeneration;
                var activeAssetRenderer = driverTracker.ResolveActiveAssetRenderer(renderer);
                int version = activeAssetRenderer?.RenderAdaptersVersion ?? 0;
                if (localWorldCache.TryGet(generation, activeAssetRenderer, version, null, 0, out Matrix cached))
                    return cached;

                Matrix result = Matrix.Scaling(vil.ScaleVector)
                    * Matrix.Translation(cachedMvptPosition)
                    * Matrix.Translation(
                        (float)(cachedMvptZoneRadius * Math.Cos(localFrameCounter * Math.PI / 180f)),
                        0f,
                        (float)(cachedMvptZoneRadius * Math.Sin(localFrameCounter * Math.PI / 180f)));
                localWorldCache.Store(generation, activeAssetRenderer, version, null, 0, in result);
                return result;
            }
        }
        else if (cachedMovePointId != 0)
        {
            cachedMovePointId = 0;
            hasCachedMvpt = false;
            previewGeneration++;
        }

        return base.LocalWorld(renderer, visited);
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

public sealed class TrigEntityRenderAdapter : EntityRenderAdapter
{
    private readonly AssetTRIG trig;
    private BoundingSphere boundingSphere;
    private Matrix pivotWorld;

    public TrigEntityRenderAdapter(AssetTRIG entity, AssetRenderer assetRenderer = null, IArchiveContext archiveContext = null)
        : base(entity, assetRenderer, archiveContext)
    {
        trig = entity;
    }

    public override bool IsWidget => true;

    internal override void CollectReferencedModelIds(AssetRenderer renderer, List<uint> modelIds) { }

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        Vector3 min = new Vector3(trig.MinimumX, trig.MinimumY, trig.MinimumZ);
        Vector3 max = new Vector3(trig.MaximumX, trig.MaximumY, trig.MaximumZ);
        Vector3 pos = trig.PositionVector;

        world = EntityRenderAdapterHelpers.ComputeTriggerWorld(
            trig.Shape,
            min,
            max,
            trig.Radius,
            trig.Height,
            pos,
            trig.YawRadians,
            trig.PitchRadians,
            trig.RollRadians);

        pivotWorld = Matrix.Translation(pos);
        CreateBoundingBox(renderer);
    }

    protected override void CreateBoundingBox(SharpRenderer renderer)
    {
        if (trig.Shape == TriggerShape.Sphere)
        {
            boundingSphere = EntityRenderAdapterHelpers.ComputeTriggerSphereBounds(in world, trig.Radius, out boundingBox);
        }
        else
        {
            boundingBox = RenderGeometryMath.CreateBoundingBox(
                trig.Shape == TriggerShape.Box ? renderer?.cubeVertices : renderer?.cylinderVertices,
                world);
        }
    }

    public override void Draw(SharpRenderer renderer)
    {
        if (trig.Shape == TriggerShape.Box)
            renderer.DrawCube(world, trig.isSelected, 1f);
        else if (trig.Shape == TriggerShape.Sphere)
            renderer.DrawSphere(boundingSphere, trig.isSelected, renderer.trigColor);
        else
            renderer.DrawCylinder(world, trig.isSelected, renderer.trigColor);

        if (trig.isSelected)
            renderer.DrawCube(pivotWorld, trig.isSelected);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer) => true;

    public override bool TryGetExportableModel(AssetRenderer renderer, out uint modelAssetId, out string assetName, out Matrix exportWorld)
    {
        modelAssetId = 0;
        assetName = null;
        exportWorld = Matrix.Identity;
        return false;
    }

    public override float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (!ShouldDraw(renderer))
            return null;

        if (trig.Shape == TriggerShape.Box)
        {
            if (ray.Intersects(ref boundingBox))
                return RenderGeometryMath.TriangleIntersection(ray, renderer?.cubeTriangles, renderer?.cubeVertices, world);
        }
        else if (trig.Shape == TriggerShape.Sphere)
        {
            if (ray.Intersects(ref boundingSphere))
                return RenderGeometryMath.TriangleIntersection(ray, renderer?.sphereTriangles, renderer?.sphereVertices, world);
        }
        else
        {
            if (ray.Intersects(ref boundingBox))
                return RenderGeometryMath.TriangleIntersection(ray, renderer?.cylinderTriangles, renderer?.cylinderVertices, world);
        }

        return null;
    }

    internal override float? GetIntersectionPositionAfterBoxCheck(SharpRenderer renderer, Ray ray)
    {
        if (!ShouldDraw(renderer))
            return null;

        if (trig.Shape == TriggerShape.Box)
            return RenderGeometryMath.TriangleIntersection(ray, renderer?.cubeTriangles, renderer?.cubeVertices, world);

        if (trig.Shape == TriggerShape.Sphere)
        {
            if (ray.Intersects(ref boundingSphere))
                return RenderGeometryMath.TriangleIntersection(ray, renderer?.sphereTriangles, renderer?.sphereVertices, world);
            return null;
        }

        return RenderGeometryMath.TriangleIntersection(ray, renderer?.cylinderTriangles, renderer?.cylinderVertices, world);
    }

    public override float GetDistanceFrom(Vector3 cameraPosition)
    {
        if (trig.Shape == TriggerShape.Sphere)
            return Vector3.Distance(cameraPosition, boundingSphere.Center) - boundingSphere.Radius;

        return base.GetDistanceFrom(cameraPosition);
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
