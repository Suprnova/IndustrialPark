using IndustrialPark.Assets;
using RenderWareFile;
using SharpDX;
using System;
using System.Collections.Generic;

namespace IndustrialPark;

public sealed class DynaRingRenderAdapter : DynaRotatableCubeRenderAdapter
{
    private readonly DynaGObjectRing ring;
    private readonly DriverAttachmentTracker driverTracker;
    private BoundingBox localBoundingBox;

    public DynaRingRenderAdapter(DynaGObjectRing ring, IArchiveContext archiveContext = null)
        : base(ring, archiveContext)
    {
        this.ring = ring;
        driverTracker = new DriverAttachmentTracker(archiveContext: archiveContext, allowFallbackAdapter: false);
    }

    private static uint ResolveRingModelAssetId(SharpRenderer renderer) =>
        ResolveRingModelAssetId(renderer?.SceneState ?? renderer?.Assets?.SceneState);

    private static uint ResolveRingModelAssetId(SceneStateService sceneState)
    {
        if (sceneState != null && sceneState.HasRingModelState)
            return sceneState.RingModelAssetId;

        return SceneStateService.Default.RingModelAssetId;
    }

    protected internal override List<Vector3> GetVertexSource(SharpRenderer renderer)
    {
        var model = renderer?.Assets?.GetModelFromRenderingDictionary(ResolveRingModelAssetId(renderer));
        return model?.vertexListG ?? renderer?.cubeVertices;
    }

    protected internal override List<Triangle> GetTriangleSource(SharpRenderer renderer) => renderer?.cubeTriangles;

    private BoundingBox GetPickingBoundingBox(in Matrix pickWorld)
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

    public override float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (!ShouldDraw(renderer))
            return null;

        Matrix pickWorld = EntityRenderAdapter.MovementPreview ? LocalWorld(renderer) : world;
        BoundingBox pickBox = GetPickingBoundingBox(in pickWorld);
        return EntityRenderAdapterHelpers.RaycastModelOrCube(
            renderer,
            ray,
            ResolveRingModelAssetId(renderer),
            pickWorld,
            ref pickBox,
            shouldDraw: true);
    }

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        uint ringModelAssetId = ResolveRingModelAssetId(renderer);
        world = EntityRenderAdapterHelpers.ComputeEntityWorld(
            renderer,
            ringModelAssetId,
            new Vector3(ring.ScaleX, ring.ScaleY, ring.ScaleZ),
            MathUtil.DegreesToRadians(ring.Yaw),
            MathUtil.DegreesToRadians(ring.Pitch),
            MathUtil.DegreesToRadians(ring.Roll),
            new Vector3(ring.PositionX, ring.PositionY, ring.PositionZ));

        boundingBox = EntityRenderAdapterHelpers.CreateEntityBoundingBox(renderer, ringModelAssetId, world);
        localBoundingBox = EntityRenderAdapterHelpers.CreateEntityLocalBoundingBox(renderer, ringModelAssetId);
        ResetMovementPreview();
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawEntity(
            renderer,
            ring.isSelected,
            ring.isInvisible,
            renderer?.Visibility?.IsHidden(ring.Type) ?? false,
            EntityRenderAdapter.MovementPreview,
            ResolveRingModelAssetId(renderer),
            ref boundingBox);

    public override void Draw(SharpRenderer renderer)
    {
        var drawWorld = LocalWorld(renderer);
        EntityRenderAdapterHelpers.DrawModelOrCube(
            renderer,
            ResolveModelAdapter(renderer, ResolveRingModelAssetId(renderer)),
            drawWorld,
            Vector4.One,
            Vector3.Zero,
            ring.isSelected);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer) =>
        EntityRenderAdapterHelpers.HasSpecialBlendMode(renderer, ResolveModelAdapter(renderer, ResolveRingModelAssetId(renderer)));

    public override void ResetMovementPreview()
    {
        var context = archiveContext ?? AssetServices.ArchiveContext;
        DriverEntityReference? resolvedDriver = ring.DriverPlatform != 0 &&
            EntityRenderAdapterHelpers.TryResolveDriverEntity(context, ring.DriverPlatform, out var driverRef)
            ? driverRef
            : null;
        driverTracker.SetDriver(resolvedDriver, useRotation: true);
    }

    internal Matrix LocalWorld(SharpRenderer renderer)
    {
        if (EntityRenderAdapter.MovementPreview && driverTracker.HasDriver)
        {
            Vector3 pos = new Vector3(ring.PositionX, ring.PositionY, ring.PositionZ);
            Matrix localTransform = Matrix.Scaling(ring.ScaleX, ring.ScaleY, ring.ScaleZ)
                * Matrix.RotationYawPitchRoll(
                    MathUtil.DegreesToRadians(ring.Yaw),
                    MathUtil.DegreesToRadians(ring.Pitch),
                    MathUtil.DegreesToRadians(ring.Roll));
            if (driverTracker.TryComputeDrivenLocalWorld(
                ring.assetID,
                renderer,
                visited: null,
                in localTransform,
                pos,
                out Matrix drivenWorld))
            {
                return drivenWorld;
            }
        }

        return world;
    }

    public override bool TryGetExportableModel(AssetRenderer renderer, out uint modelAssetId, out string assetName, out Matrix exportWorld)
    {
        if (ring.isInvisible || (renderer?.Visibility?.IsHidden(ring.Type) ?? false))
        {
            modelAssetId = 0;
            assetName = null;
            exportWorld = Matrix.Identity;
            return false;
        }

        modelAssetId = ResolveRingModelAssetId(renderer?.SceneState);
        assetName = ring.assetName;
        exportWorld = world;
        return true;
    }
}

public sealed class DynaInPickupRenderAdapter : RenderableDynaRenderAdapter
{
    private readonly DynaGObjectInPickup inPickup;
    private VersionedModelAdapterCache pulseModelAdapterCache;

    public DynaInPickupRenderAdapter(DynaGObjectInPickup inPickup, IArchiveContext archiveContext = null)
        : base(inPickup, archiveContext)
    {
        this.inPickup = inPickup;
    }

    private static RenderWareModelFile ResolveModel(SharpRenderer renderer, uint modelId) =>
        modelId != 0 ? renderer?.Assets?.GetModelFromRenderingDictionary(modelId) : null;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        world = Matrix.Translation(inPickup.PositionX, inPickup.PositionY, inPickup.PositionZ);

        RenderWareModelFile primaryModel = null;
        RenderWareModelFile pulseModel = null;
        if (AssetTPIK.tpikEntries.TryGetValue(inPickup.PickupHash, out var tpikEntry))
        {
            primaryModel = ResolveModel(renderer, tpikEntry.Model);
            pulseModel = ResolveModel(renderer, tpikEntry.PulseModel);
        }

        if (primaryModel == null && pulseModel == null)
        {
            boundingBox = RenderGeometryMath.CreateBoundingBox(renderer?.cubeVertices, world, 0.5f);
            return;
        }

        bool hasBounds = false;
        BoundingBox merged = new BoundingBox();

        if (primaryModel?.vertexListG is { Count: > 0 } primaryVertices)
        {
            merged = RenderGeometryMath.CreateBoundingBox(primaryVertices, world, 1f);
            hasBounds = true;
        }

        if (pulseModel?.vertexListG is { Count: > 0 } pulseVertices)
        {
            BoundingBox pulseBox = RenderGeometryMath.CreateBoundingBox(pulseVertices, world, 1f);
            merged = hasBounds ? BoundingBox.Merge(merged, pulseBox) : pulseBox;
        }

        boundingBox = merged;
    }

    public override bool ShouldDraw(SharpRenderer renderer)
    {
        if (inPickup.isSelected)
            return true;
        if (inPickup.isInvisible)
            return false;
        if (renderer?.Visibility?.IsHidden(inPickup.Type) ?? false)
            return false;
        if (renderer?.SceneState?.RenderBasedOnLodt ?? false)
        {
            float maxDistance = SharpRenderer.DefaultLODTDistance;
            if (AssetTPIK.tpikEntries.TryGetValue(inPickup.PickupHash, out var tpikEntry))
            {
                bool hasResolvedModel = false;
                float resolvedMaxDistance = 0f;

                if (ResolveModel(renderer, tpikEntry.Model) != null)
                {
                    resolvedMaxDistance = renderer.SceneState.GetMaxDistance(tpikEntry.Model);
                    hasResolvedModel = true;
                }

                if (ResolveModel(renderer, tpikEntry.PulseModel) != null)
                {
                    float pulseDistance = renderer.SceneState.GetMaxDistance(tpikEntry.PulseModel);
                    resolvedMaxDistance = hasResolvedModel
                        ? MathF.Max(resolvedMaxDistance, pulseDistance)
                        : pulseDistance;
                    hasResolvedModel = true;
                }

                if (hasResolvedModel)
                    maxDistance = resolvedMaxDistance;
            }

            if (GetDistanceFrom(renderer.Camera.Position) > maxDistance)
                return false;
        }

        return renderer.frustum.Intersects(ref boundingBox);
    }

    public override float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (!ShouldDraw(renderer) || !ray.Intersects(ref boundingBox))
            return null;

        RenderWareModelFile primaryModel = null;
        RenderWareModelFile pulseModel = null;
        if (AssetTPIK.tpikEntries.TryGetValue(inPickup.PickupHash, out var tpikEntry))
        {
            primaryModel = ResolveModel(renderer, tpikEntry.Model);
            pulseModel = ResolveModel(renderer, tpikEntry.PulseModel);
        }

        if (primaryModel == null && pulseModel == null)
        {
            return RenderGeometryMath.TriangleIntersection(
                ray,
                GetTriangleSource(renderer),
                GetVertexSource(renderer),
                Matrix.Scaling(WidgetScale) * world);
        }

        float? closestHit = null;

        if (primaryModel != null)
        {
            closestHit = PickingMath.RaycastTransformedAtomics(
                ray,
                world,
                primaryModel.vertexListG,
                primaryModel.triangleList,
                primaryModel.atomicBounds);
        }

        if (pulseModel != null && !ReferenceEquals(pulseModel, primaryModel))
        {
            float? pulseHit = PickingMath.RaycastTransformedAtomics(
                ray,
                world,
                pulseModel.vertexListG,
                pulseModel.triangleList,
                pulseModel.atomicBounds);

            if (pulseHit.HasValue && (!closestHit.HasValue || pulseHit.Value < closestHit.Value))
                closestHit = pulseHit;
        }

        return closestHit;
    }

    public override void Draw(SharpRenderer renderer)
    {
        bool drew = false;
        if (AssetTPIK.tpikEntries.TryGetValue(inPickup.PickupHash, out var tpikEntry))
        {
            var modelAdapter = ResolveModelAdapter(renderer, tpikEntry.Model);
            if (modelAdapter != null)
            {
                modelAdapter.Draw(renderer, world, Vector4.One, Vector3.Zero, inPickup.isSelected);
                drew = true;
            }
            var pulseAdapter = pulseModelAdapterCache.Resolve(renderer?.Assets, tpikEntry.PulseModel);
            if (pulseAdapter != null)
            {
                var color = new Vector4(tpikEntry.ColorRed, tpikEntry.ColorGreen, tpikEntry.ColorBlue, 1f);
                pulseAdapter.Draw(renderer, world, color, Vector3.Zero, inPickup.isSelected);
                drew = true;
            }
        }
        if (!drew)
            renderer.DrawCube(world, inPickup.isSelected);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer)
    {
        if (AssetTPIK.tpikEntries.TryGetValue(inPickup.PickupHash, out var tpikEntry))
        {
            var modelAdapter = ResolveModelAdapter(renderer, tpikEntry.Model);
            var pulseAdapter = pulseModelAdapterCache.Resolve(renderer?.Assets, tpikEntry.PulseModel);
            if (modelAdapter != null || pulseAdapter != null)
            {
                return (modelAdapter?.SpecialBlendMode(renderer) ?? false) ||
                       (pulseAdapter?.SpecialBlendMode(renderer) ?? false);
            }
        }
        return true;
    }
}

public sealed class DynaTeleportRenderAdapter : RenderableDynaRenderAdapter
{
    private static readonly uint ModelAssetId = new AssetID("teleportation_box_bind");
    private readonly DynaGObjectTeleport teleport;

    public DynaTeleportRenderAdapter(DynaGObjectTeleport teleport, IArchiveContext archiveContext = null)
        : base(teleport, archiveContext)
    {
        this.teleport = teleport;
    }

    protected internal override List<Vector3> GetVertexSource(SharpRenderer renderer)
    {
        var model = renderer?.Assets?.GetModelFromRenderingDictionary(ModelAssetId);
        return model?.vertexListG ?? renderer?.pyramidVertices;
    }

    protected internal override List<Triangle> GetTriangleSource(SharpRenderer renderer) => renderer?.pyramidTriangles;

    public override float? GetIntersectionPosition(SharpRenderer renderer, Ray ray) =>
        EntityRenderAdapterHelpers.RaycastModelOrPyramid(
            renderer,
            ray,
            ModelAssetId,
            world,
            ref boundingBox,
            ShouldDraw(renderer));

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        world = Matrix.RotationY(MathUtil.DegreesToRadians(teleport.LaunchAngle))
            * Matrix.Translation(teleport.PositionX, teleport.PositionY, teleport.PositionZ);

        boundingBox = EntityRenderAdapterHelpers.CreateEntityBoundingBox(renderer, ModelAssetId, world, renderer?.pyramidVertices, fallbackScale: 0.5f);
    }

    public override void Draw(SharpRenderer renderer)
    {
        var modelAdapter = ResolveModelAdapter(renderer, ModelAssetId);
        if (modelAdapter != null)
            modelAdapter.Draw(renderer, world, Vector4.One, Vector3.Zero, teleport.isSelected);
        else
            renderer.DrawPyramid(world, teleport.isSelected);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer) =>
        EntityRenderAdapterHelpers.HasSpecialBlendMode(renderer, ResolveModelAdapter(renderer, ModelAssetId));
}

public sealed class DynaFreezableObjectRenderAdapter : RenderableDynaRenderAdapter
{
    private readonly DynaGObjectFreezableObject freezable;

    public DynaFreezableObjectRenderAdapter(DynaGObjectFreezableObject freezable, IArchiveContext archiveContext = null)
        : base(freezable, archiveContext)
    {
        this.freezable = freezable;
    }

    protected internal override List<Vector3> GetVertexSource(SharpRenderer renderer)
    {
        var model = renderer?.Assets?.GetModelFromRenderingDictionary(freezable.Model);
        return model?.vertexListG ?? renderer?.cubeVertices;
    }

    protected internal override List<Triangle> GetTriangleSource(SharpRenderer renderer) => renderer?.cubeTriangles;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        world = Matrix.Translation(freezable.PositionX, freezable.PositionY, freezable.PositionZ);
        boundingBox = EntityRenderAdapterHelpers.CreateEntityBoundingBox(renderer, freezable.Model, world);
    }

    public override float? GetIntersectionPosition(SharpRenderer renderer, Ray ray) =>
        EntityRenderAdapterHelpers.RaycastModelOrCube(
            renderer,
            ray,
            freezable.Model,
            world,
            ref boundingBox,
            ShouldDraw(renderer));

    public override void Draw(SharpRenderer renderer)
    {
        EntityRenderAdapterHelpers.DrawModelOrCube(
            renderer,
            ResolveModelAdapter(renderer, freezable.Model),
            world,
            Vector4.One,
            Vector3.Zero,
            freezable.isSelected);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer) =>
        EntityRenderAdapterHelpers.HasSpecialBlendMode(renderer, ResolveModelAdapter(renderer, freezable.Model));
}

public sealed class DynaSwitchLeverRenderAdapter : DynaRotatableCubeRenderAdapter
{
    private readonly DynaInteractionSwitchLever lever;

    public DynaSwitchLeverRenderAdapter(DynaInteractionSwitchLever lever, IArchiveContext archiveContext = null)
        : base(lever, archiveContext)
    {
        this.lever = lever;
    }

    protected internal override List<Vector3> GetVertexSource(SharpRenderer renderer)
    {
        var model = renderer?.Assets?.GetModelFromRenderingDictionary(lever.Model);
        return model?.vertexListG ?? renderer?.pyramidVertices;
    }

    protected internal override List<Triangle> GetTriangleSource(SharpRenderer renderer) => renderer?.pyramidTriangles;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        world = Matrix.RotationYawPitchRoll(
                MathUtil.DegreesToRadians(lever.Yaw),
                MathUtil.DegreesToRadians(lever.Pitch),
                MathUtil.DegreesToRadians(lever.Roll))
            * Matrix.Translation(lever.PositionX, lever.PositionY, lever.PositionZ);

        boundingBox = EntityRenderAdapterHelpers.CreateEntityBoundingBox(
            renderer,
            lever.Model,
            world,
            renderer?.pyramidVertices);
    }

    public override float? GetIntersectionPosition(SharpRenderer renderer, Ray ray) =>
        EntityRenderAdapterHelpers.RaycastModelOrPyramid(
            renderer,
            ray,
            lever.Model,
            world,
            ref boundingBox,
            ShouldDraw(renderer));

    public override void Draw(SharpRenderer renderer)
    {
        var modelAdapter = ResolveModelAdapter(renderer, lever.Model);
        if (modelAdapter != null)
            modelAdapter.Draw(renderer, world, Vector4.One, Vector3.Zero, lever.isSelected);
        else
            renderer.DrawPyramid(world, lever.isSelected);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer) =>
        EntityRenderAdapterHelpers.HasSpecialBlendMode(renderer, ResolveModelAdapter(renderer, lever.Model));
}

public sealed class DynaSpringBoardRenderAdapter : DynaRotatableCubeRenderAdapter
{
    private readonly DynaCObjectSpringBoard springBoard;

    public DynaSpringBoardRenderAdapter(DynaCObjectSpringBoard springBoard, IArchiveContext archiveContext = null)
        : base(springBoard, archiveContext)
    {
        this.springBoard = springBoard;
    }

    protected internal override List<Vector3> GetVertexSource(SharpRenderer renderer)
    {
        var model = renderer?.Assets?.GetModelFromRenderingDictionary(springBoard.ModelID);
        return model?.vertexListG ?? renderer?.pyramidVertices;
    }

    protected internal override List<Triangle> GetTriangleSource(SharpRenderer renderer) => renderer?.pyramidTriangles;

    public override float? GetIntersectionPosition(SharpRenderer renderer, Ray ray) =>
        EntityRenderAdapterHelpers.RaycastModelOrPyramid(
            renderer,
            ray,
            springBoard.ModelID,
            world,
            ref boundingBox,
            ShouldDraw(renderer));

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        var modelAdapter = ResolveModelAdapter(renderer, springBoard.ModelID);
        world = (modelAdapter != null ? modelAdapter.TransformMatrix : Matrix.Identity)
            * Matrix.RotationYawPitchRoll(
                MathUtil.DegreesToRadians(springBoard.Yaw),
                MathUtil.DegreesToRadians(springBoard.Pitch),
                MathUtil.DegreesToRadians(springBoard.Roll))
            * Matrix.Translation(springBoard.PositionX, springBoard.PositionY, springBoard.PositionZ);

        boundingBox = EntityRenderAdapterHelpers.CreateEntityBoundingBox(
            renderer,
            springBoard.ModelID,
            world,
            renderer?.pyramidVertices);
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawEntity(
            renderer,
            springBoard.isSelected,
            springBoard.isInvisible,
            renderer?.Visibility?.IsHidden(springBoard.Type) ?? false,
            movementPreview: false,
            springBoard.ModelID,
            ref boundingBox);

    public override void Draw(SharpRenderer renderer)
    {
        var modelAdapter = ResolveModelAdapter(renderer, springBoard.ModelID);
        if (modelAdapter != null)
            modelAdapter.Draw(renderer, world, Vector4.One, Vector3.Zero, springBoard.isSelected);
        else
            renderer.DrawPyramid(world, springBoard.isSelected);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer) =>
        EntityRenderAdapterHelpers.HasSpecialBlendMode(renderer, ResolveModelAdapter(renderer, springBoard.ModelID));
}
