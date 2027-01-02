using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;

namespace IndustrialPark.Rendering;

public sealed class EvilHopModelFallbackDynaRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    private readonly AssetHost host;
    private readonly Func<uint> getModelId;
    private readonly Func<Vector3> getPosition;
    private readonly Func<(float Yaw, float Pitch, float Roll)> getRotation;
    private readonly bool usePyramidFallback;
    private readonly bool premultiplyModelTransform;
    private readonly bool useEntityLod;
    private readonly bool rotationInDegrees;

    public EvilHopModelFallbackDynaRenderAdapter(
        AssetHost host,
        Func<uint> getModelId,
        Func<Vector3> getPosition,
        Func<(float Yaw, float Pitch, float Roll)> getRotation = null,
        bool usePyramidFallback = false,
        bool premultiplyModelTransform = false,
        bool useEntityLod = false,
        bool rotationInDegrees = false)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.getModelId = getModelId ?? throw new ArgumentNullException(nameof(getModelId));
        this.getPosition = getPosition ?? throw new ArgumentNullException(nameof(getPosition));
        this.getRotation = getRotation;
        this.usePyramidFallback = usePyramidFallback;
        this.premultiplyModelTransform = premultiplyModelTransform;
        this.useEntityLod = useEntityLod;
        this.rotationInDegrees = rotationInDegrees;
    }

    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;

    internal override void CollectReferencedModelIds(AssetRenderer renderer, List<uint> modelIds) =>
        AddReferencedModelId(modelIds, getModelId());

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        uint modelId = getModelId();
        Matrix transform = Matrix.Identity;

        if (premultiplyModelTransform)
        {
            var modelAdapter = ResolveModelAdapter(renderer, modelId);
            if (modelAdapter != null)
                transform = modelAdapter.TransformMatrix;
        }

        if (getRotation != null)
        {
            var (yaw, pitch, roll) = getRotation();
            if (rotationInDegrees)
            {
                yaw = MathUtil.DegreesToRadians(yaw);
                pitch = MathUtil.DegreesToRadians(pitch);
                roll = MathUtil.DegreesToRadians(roll);
            }

            transform *= Matrix.RotationYawPitchRoll(yaw, pitch, roll);
        }

        world = transform * Matrix.Translation(getPosition());
        boundingBox = EntityRenderAdapterHelpers.CreateEntityBoundingBox(
            renderer,
            modelId,
            world,
            usePyramidFallback ? renderer?.pyramidVertices : null);
    }

    public override bool ShouldDraw(SharpRenderer renderer)
    {
        if (useEntityLod)
        {
            return ShouldDrawEntity(
                renderer,
                host.IsSelected,
                host.IsInvisible,
                IsAssetHidden(renderer, host),
                movementPreview: false,
                getModelId(),
                ref boundingBox);
        }

        return ShouldDrawWidget(
            renderer,
            host.IsSelected,
            host.IsInvisible,
            IsAssetHidden(renderer, host),
            ref boundingBox);
    }

    public override void Draw(SharpRenderer renderer)
    {
        var modelAdapter = ResolveModelAdapter(renderer, getModelId());
        if (modelAdapter != null)
            modelAdapter.Draw(renderer, world, Vector4.One, Vector3.Zero, host.IsSelected);
        else if (usePyramidFallback)
            renderer.DrawPyramid(world, host.IsSelected);
        else
            renderer.DrawCube(world, host.IsSelected);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer) =>
        EntityRenderAdapterHelpers.HasSpecialBlendMode(renderer, ResolveModelAdapter(renderer, getModelId()));

    internal override ulong GetDrawPasses(SharpRenderer renderer) => GetModelDrawPasses(renderer, getModelId());

    public override float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, getPosition());

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray) =>
        usePyramidFallback
            ? EntityRenderAdapterHelpers.RaycastModelOrPyramid(
                renderer,
                ray,
                getModelId(),
                world,
                ref boundingBox,
                ShouldDraw(renderer))
            : EntityRenderAdapterHelpers.RaycastModelOrCube(
                renderer,
                ray,
                getModelId(),
                world,
                ref boundingBox,
                ShouldDraw(renderer));
}

public sealed class EvilHopInPickupDynaRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    private readonly AssetHost host;
    private readonly INPickupDynamicAsset inPickup;
    private readonly SceneStateService sceneState;
    private VersionedModelAdapterCache pulseModelAdapterCache;

    public EvilHopInPickupDynaRenderAdapter(
        AssetHost host,
        INPickupDynamicAsset inPickup,
        SceneStateService sceneState = null)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.inPickup = inPickup ?? throw new ArgumentNullException(nameof(inPickup));
        this.sceneState = sceneState;
    }

    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;

    private SceneStateService ResolveSceneState(AssetRenderer renderer) =>
        sceneState ?? renderer?.SceneState ?? SceneStateService.Default;

    private SceneStateService ResolveSceneState(SharpRenderer renderer) =>
        sceneState ?? renderer?.SceneState ?? SceneStateService.Default;

    internal override void CollectReferencedModelIds(AssetRenderer renderer, List<uint> modelIds)
    {
        if (ResolveSceneState(renderer).TryGetPickupType(TypeHash, out var tpikEntry))
        {
            AddReferencedModelId(modelIds, tpikEntry.ModelAssetId);
            AddReferencedModelId(modelIds, tpikEntry.PulseModelAssetId);
        }
    }

    private uint TypeHash => inPickup.Physical.TypeHash;
    private Vector3 PositionVector => new(inPickup.Physical.Position.X, inPickup.Physical.Position.Y, inPickup.Physical.Position.Z);

    private static RenderWareModelFile ResolveModel(SharpRenderer renderer, uint modelId) =>
        modelId != 0 ? renderer?.Assets?.GetModelFromRenderingDictionary(modelId) : null;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        world = Matrix.Translation(PositionVector);

        RenderWareModelFile primaryModel = null;
        RenderWareModelFile pulseModel = null;
        if (ResolveSceneState(renderer).TryGetPickupType(TypeHash, out var tpikEntry))
        {
            primaryModel = ResolveModel(renderer, tpikEntry.ModelAssetId);
            pulseModel = ResolveModel(renderer, tpikEntry.PulseModelAssetId);
        }

        if (primaryModel == null && pulseModel == null)
        {
            boundingBox = RenderGeometryMath.CreateBoundingBox(renderer?.cubeVertices, world, 0.5f);
            return;
        }

        bool hasBounds = false;
        BoundingBox merged = new BoundingBox();

        if (primaryModel != null && EntityRenderAdapterHelpers.TryTransformModelBoundingBox(primaryModel, in world, out BoundingBox primaryBox))
        {
            merged = primaryBox;
            hasBounds = true;
        }

        if (pulseModel != null && EntityRenderAdapterHelpers.TryTransformModelBoundingBox(pulseModel, in world, out BoundingBox pulseBox))
        {
            merged = hasBounds ? BoundingBox.Merge(merged, pulseBox) : pulseBox;
            hasBounds = true;
        }

        boundingBox = hasBounds ? merged : default;
    }

    public override bool ShouldDraw(SharpRenderer renderer)
    {
        if (host.IsSelected)
            return true;
        if (host.IsInvisible)
            return false;
        if (IsAssetHidden(renderer, host))
            return false;
        var activeSceneState = ResolveSceneState(renderer);
        if (activeSceneState.RenderBasedOnLodt)
        {
            float maxDistance = SharpRenderer.DefaultLODTDistance;
            if (activeSceneState.TryGetPickupType(TypeHash, out var tpikEntry))
            {
                bool hasResolvedModel = false;
                float resolvedMaxDistance = 0f;

                if (ResolveModel(renderer, tpikEntry.ModelAssetId) != null)
                {
                    resolvedMaxDistance = activeSceneState.GetMaxDistance(tpikEntry.ModelAssetId);
                    hasResolvedModel = true;
                }

                if (ResolveModel(renderer, tpikEntry.PulseModelAssetId) != null)
                {
                    float pulseDistance = activeSceneState.GetMaxDistance(tpikEntry.PulseModelAssetId);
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

    public override void Draw(SharpRenderer renderer)
    {
        bool drew = false;
        if (ResolveSceneState(renderer).TryGetPickupType(TypeHash, out var tpikEntry))
        {
            var modelAdapter = ResolveModelAdapter(renderer, tpikEntry.ModelAssetId);
            if (modelAdapter != null)
            {
                modelAdapter.Draw(renderer, world, Vector4.One, Vector3.Zero, host.IsSelected);
                drew = true;
            }

            var pulseAdapter = pulseModelAdapterCache.Resolve(renderer?.Assets, tpikEntry.PulseModelAssetId);
            if (pulseAdapter != null)
            {
                var color = new Vector4(tpikEntry.ColorRed, tpikEntry.ColorGreen, tpikEntry.ColorBlue, 1f);
                pulseAdapter.Draw(renderer, world, color, Vector3.Zero, host.IsSelected);
                drew = true;
            }
        }

        if (!drew)
            renderer.DrawCube(world, host.IsSelected);
    }

    internal override ulong GetDrawPasses(SharpRenderer renderer) =>
        ResolveSceneState(renderer).TryGetPickupType(TypeHash, out var tpikEntry)
            ? GetModelDrawPasses(renderer, tpikEntry.ModelAssetId) |
                (pulseModelAdapterCache.Resolve(renderer?.Assets, tpikEntry.PulseModelAssetId)?.GetDrawPasses(renderer) ?? 0)
            : 0;

    public override bool SpecialBlendMode(SharpRenderer renderer)
    {
        if (ResolveSceneState(renderer).TryGetPickupType(TypeHash, out var tpikEntry))
        {
            var modelAdapter = ResolveModelAdapter(renderer, tpikEntry.ModelAssetId);
            var pulseAdapter = pulseModelAdapterCache.Resolve(renderer?.Assets, tpikEntry.PulseModelAssetId);
            if (modelAdapter != null || pulseAdapter != null)
            {
                return (modelAdapter?.SpecialBlendMode(renderer) ?? false) ||
                       (pulseAdapter?.SpecialBlendMode(renderer) ?? false);
            }
        }

        return true;
    }

    public override float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, PositionVector);

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (!ShouldDraw(renderer) || !ray.Intersects(ref boundingBox))
            return null;

        RenderWareModelFile primaryModel = null;
        RenderWareModelFile pulseModel = null;
        if (ResolveSceneState(renderer).TryGetPickupType(TypeHash, out var tpikEntry))
        {
            primaryModel = ResolveModel(renderer, tpikEntry.ModelAssetId);
            pulseModel = ResolveModel(renderer, tpikEntry.PulseModelAssetId);
        }

        if (primaryModel == null && pulseModel == null)
        {
            return RenderGeometryMath.TriangleIntersection(
                ray,
                renderer?.cubeTriangles,
                renderer?.cubeVertices,
                Matrix.Scaling(0.5f) * world);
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
}
