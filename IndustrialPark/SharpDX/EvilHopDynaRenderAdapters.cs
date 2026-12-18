using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using SharpDX;
using System;
using System.Collections.Generic;

namespace IndustrialPark;

public sealed class EvilHopEnemySbRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    private readonly AssetHost host;
    private readonly DynamicAsset enemy;

    public EvilHopEnemySbRenderAdapter(AssetHost host, EnemySBDynamicAsset enemy)
        : this(host, (DynamicAsset)(enemy ?? throw new ArgumentNullException(nameof(enemy))))
    {
    }

    public EvilHopEnemySbRenderAdapter(AssetHost host, EnemyIN2DynamicAsset enemy)
        : this(host, (DynamicAsset)(enemy ?? throw new ArgumentNullException(nameof(enemy))))
    {
    }

    public EvilHopEnemySbRenderAdapter(AssetHost host, EnemyRATSDynamicAsset enemy)
        : this(host, (DynamicAsset)(enemy ?? throw new ArgumentNullException(nameof(enemy))))
    {
    }

    private EvilHopEnemySbRenderAdapter(AssetHost host, DynamicAsset enemy)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.enemy = enemy ?? throw new ArgumentNullException(nameof(enemy));
    }

    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;

    private uint ModelAssetId => enemy switch
    {
        EnemySBDynamicAsset sb => sb.Physical.ModelId.Value,
        EnemyIN2DynamicAsset in2 => in2.Physical.ModelId.Value,
        EnemyRATSDynamicAsset rats => rats.Physical.ModelId.Value,
        _ => 0u
    };

    private Vector3 PositionVector => enemy switch
    {
        EnemySBDynamicAsset sb => new(sb.Position.X, sb.Position.Y, sb.Position.Z),
        EnemyIN2DynamicAsset in2 => new(in2.Position.X, in2.Position.Y, in2.Position.Z),
        EnemyRATSDynamicAsset rats => new(rats.Position.X, rats.Position.Y, rats.Position.Z),
        _ => Vector3.Zero
    };

    private System.Numerics.Vector3 AngleRadians => enemy switch
    {
        EnemySBDynamicAsset sb => sb.Angle,
        EnemyIN2DynamicAsset in2 => in2.Angle,
        EnemyRATSDynamicAsset rats => rats.Angle,
        _ => System.Numerics.Vector3.Zero
    };

    private Vector3 ScaleVector => enemy switch
    {
        EnemySBDynamicAsset sb => new(sb.Scale.X, sb.Scale.Y, sb.Scale.Z),
        EnemyIN2DynamicAsset in2 => new(in2.Scale.X, in2.Scale.Y, in2.Scale.Z),
        EnemyRATSDynamicAsset rats => new(rats.Scale.X, rats.Scale.Y, rats.Scale.Z),
        _ => Vector3.One
    };

    private Vector4 ColorVector => enemy switch
    {
        EnemySBDynamicAsset sb => new(sb.ColorMultiplier.R, sb.ColorMultiplier.G, sb.ColorMultiplier.B, sb.ColorMultiplier.A),
        EnemyIN2DynamicAsset in2 => new(in2.ColorMultiplier.R, in2.ColorMultiplier.G, in2.ColorMultiplier.B, in2.ColorMultiplier.A),
        EnemyRATSDynamicAsset rats => new(rats.ColorMultiplier.R, rats.ColorMultiplier.G, rats.ColorMultiplier.B, rats.ColorMultiplier.A),
        _ => Vector4.One
    };

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        var angle = AngleRadians;
        world = EntityRenderAdapterHelpers.ComputeEntityWorld(
            renderer,
            ModelAssetId,
            ScaleVector,
            angle.X,
            angle.Y,
            angle.Z,
            PositionVector);

        boundingBox = EntityRenderAdapterHelpers.CreateEntityBoundingBox(renderer, ModelAssetId, world);
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawEntity(
            renderer,
            host.IsSelected,
            host.IsInvisible,
            IsAssetHidden(renderer, host),
            movementPreview: false,
            ModelAssetId,
            ref boundingBox);

    public override void Draw(SharpRenderer renderer) =>
        EntityRenderAdapterHelpers.DrawModelOrCube(
            renderer,
            ResolveModelAdapter(renderer, ModelAssetId),
            world,
            ColorVector,
            Vector3.Zero,
            host.IsSelected);

    public override bool SpecialBlendMode(SharpRenderer renderer) =>
        EntityRenderAdapterHelpers.HasSpecialBlendMode(renderer, ResolveModelAdapter(renderer, ModelAssetId));

    public override float GetDistanceFrom(Vector3 cameraPosition) => Vector3.Distance(cameraPosition, PositionVector);

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray) =>
        EntityRenderAdapterHelpers.RaycastModelOrCube(
            renderer,
            ray,
            ModelAssetId,
            world,
            ref boundingBox,
            ShouldDraw(renderer));

    public override bool TryGetExportableModel(AssetRenderer renderer, out uint modelAssetId, out string assetName, out Matrix exportWorld)
    {
        var visibility = renderer?.Visibility ?? AssetVisibilityState.Default;
        if (host.IsInvisible || visibility.IsHidden(host))
        {
            modelAssetId = 0;
            assetName = null;
            exportWorld = Matrix.Identity;
            return false;
        }

        modelAssetId = ModelAssetId;
        assetName = host.AssetName;
        exportWorld = world;
        return true;
    }
}

public sealed class EvilHopPointerDynaRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    private readonly AssetHost host;
    private readonly PointerDynamicAsset pointer;

    public EvilHopPointerDynaRenderAdapter(AssetHost host, PointerDynamicAsset pointer)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.pointer = pointer ?? throw new ArgumentNullException(nameof(pointer));
    }

    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        world = Matrix.RotationYawPitchRoll(
                MathUtil.DegreesToRadians(pointer.Yaw),
                MathUtil.DegreesToRadians(pointer.Pitch),
                MathUtil.DegreesToRadians(pointer.Roll))
            * Matrix.Translation(pointer.Position.X, pointer.Position.Y, pointer.Position.Z);
        boundingBox = RenderGeometryMath.CreateBoundingBox(renderer?.pyramidVertices, world);
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawWidget(
            renderer,
            host.IsSelected,
            host.IsInvisible,
            IsAssetHidden(renderer, host),
            ref boundingBox);

    public override void Draw(SharpRenderer renderer) => renderer.DrawPyramid(world, host.IsSelected, 1f);
    public override bool SpecialBlendMode(SharpRenderer renderer) => true;

    public override float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, new Vector3(pointer.Position.X, pointer.Position.Y, pointer.Position.Z));

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
            return RenderGeometryMath.TriangleIntersection(ray, renderer?.pyramidTriangles, renderer?.pyramidVertices, world);
        return null;
    }
}

public sealed class EvilHopRingDynaRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    private readonly AssetHost host;
    private readonly RingDynamicAsset ring;
    private readonly IArchiveContext archiveContext;
    private readonly DriverAttachmentTracker driverTracker;
    private BoundingBox localBoundingBox;

    public EvilHopRingDynaRenderAdapter(AssetHost host, RingDynamicAsset ring, IArchiveContext archiveContext = null)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.ring = ring ?? throw new ArgumentNullException(nameof(ring));
        this.archiveContext = archiveContext;
        driverTracker = new DriverAttachmentTracker(archiveContext: archiveContext, allowFallbackAdapter: false);
    }

    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;

    private static uint ResolveRingModelAssetId(SharpRenderer renderer) =>
        ResolveRingModelAssetId(renderer?.SceneState ?? renderer?.Assets?.SceneState);

    private static uint ResolveRingModelAssetId(SceneStateService sceneState)
    {
        if (sceneState != null && sceneState.HasRingModelState)
            return sceneState.RingModelAssetId;

        return SceneStateService.Default.RingModelAssetId;
    }

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        var phys = ring.Physical;
        uint ringModelAssetId = ResolveRingModelAssetId(renderer);
        world = EntityRenderAdapterHelpers.ComputeEntityWorld(
            renderer,
            ringModelAssetId,
            new Vector3(phys.Scale.X, phys.Scale.Y, phys.Scale.Z),
            MathUtil.DegreesToRadians(phys.Direction.X),
            MathUtil.DegreesToRadians(phys.Direction.Y),
            MathUtil.DegreesToRadians(phys.Direction.Z),
            new Vector3(phys.Location.X, phys.Location.Y, phys.Location.Z));

        boundingBox = EntityRenderAdapterHelpers.CreateEntityBoundingBox(
            renderer,
            ringModelAssetId,
            world);
        localBoundingBox = EntityRenderAdapterHelpers.CreateEntityLocalBoundingBox(
            renderer,
            ringModelAssetId);
        ResetMovementPreview();
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawEntity(
            renderer,
            host.IsSelected,
            host.IsInvisible,
            IsAssetHidden(renderer, host),
            EntityRenderAdapter.MovementPreview,
            ResolveRingModelAssetId(renderer),
            ref boundingBox);

    public override void Draw(SharpRenderer renderer) =>
        EntityRenderAdapterHelpers.DrawModelOrCube(
            renderer,
            ResolveModelAdapter(renderer, ResolveRingModelAssetId(renderer)),
            LocalWorld(renderer),
            Vector4.One,
            Vector3.Zero,
            host.IsSelected);

    public override bool SpecialBlendMode(SharpRenderer renderer) =>
        EntityRenderAdapterHelpers.HasSpecialBlendMode(renderer, ResolveModelAdapter(renderer, ResolveRingModelAssetId(renderer)));

    public override float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, new Vector3(ring.Physical.Location.X, ring.Physical.Location.Y, ring.Physical.Location.Z));

    public override void ResetMovementPreview()
    {
        var context = archiveContext ?? AssetServices.ArchiveContext;
        uint drivenById = ring.Physical.DrivenById.Value;
        DriverEntityReference? resolvedDriver = drivenById != 0 &&
            EntityRenderAdapterHelpers.TryResolveDriverEntity(context, drivenById, out var driverRef)
            ? driverRef
            : null;
        driverTracker.SetDriver(resolvedDriver, useRotation: true);
    }

    internal Matrix LocalWorld(SharpRenderer renderer)
    {
        if (EntityRenderAdapter.MovementPreview && driverTracker.HasDriver)
        {
            var phys = ring.Physical;
            Vector3 pos = new Vector3(phys.Location.X, phys.Location.Y, phys.Location.Z);
            Matrix localTransform = Matrix.Scaling(phys.Scale.X, phys.Scale.Y, phys.Scale.Z)
                * Matrix.RotationYawPitchRoll(
                    MathUtil.DegreesToRadians(phys.Direction.X),
                    MathUtil.DegreesToRadians(phys.Direction.Y),
                    MathUtil.DegreesToRadians(phys.Direction.Z));
            if (driverTracker.TryComputeDrivenLocalWorld(
                host.AssetID,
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

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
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

    public override bool TryGetExportableModel(AssetRenderer renderer, out uint modelAssetId, out string assetName, out Matrix exportWorld)
    {
        var visibility = renderer?.Visibility ?? AssetVisibilityState.Default;
        if (host.IsInvisible || visibility.IsHidden(host))
        {
            modelAssetId = 0;
            assetName = null;
            exportWorld = Matrix.Identity;
            return false;
        }

        modelAssetId = ResolveRingModelAssetId(renderer?.SceneState);
        assetName = host.AssetName;
        exportWorld = world;
        return true;
    }
}

public sealed class EvilHopTeleportDynaRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    private static readonly uint ModelAssetId = new AssetID("teleportation_box_bind");
    private readonly AssetHost host;
    private readonly TeleportDynamicAsset teleport;
    private Vector3 cachedPosition;
    private bool hasCachedPosition;

    public EvilHopTeleportDynaRenderAdapter(AssetHost host, TeleportDynamicAsset teleport)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.teleport = teleport ?? throw new ArgumentNullException(nameof(teleport));
    }

    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;

    private Vector3 ResolvePosition() =>
        EvilHopHostLookups.TryGetMarkerPosition(host, teleport.MarkerId.Value, out var pos)
            ? new Vector3(pos.X, pos.Y, pos.Z)
            : Vector3.Zero;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        Vector3 position = ResolvePosition();
        cachedPosition = position;
        hasCachedPosition = true;
        world = Matrix.RotationY(MathUtil.DegreesToRadians(teleport.LaunchAngle))
            * Matrix.Translation(position);

        boundingBox = EntityRenderAdapterHelpers.CreateEntityBoundingBox(
            renderer,
            ModelAssetId,
            world,
            renderer?.pyramidVertices,
            fallbackScale: 0.5f);
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawWidget(
            renderer,
            host.IsSelected,
            host.IsInvisible,
            IsAssetHidden(renderer, host),
            ref boundingBox);

    public override void Draw(SharpRenderer renderer)
    {
        var modelAdapter = ResolveModelAdapter(renderer, ModelAssetId);
        if (modelAdapter != null)
            modelAdapter.Draw(renderer, world, Vector4.One, Vector3.Zero, host.IsSelected);
        else
            renderer.DrawPyramid(world, host.IsSelected);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer) =>
        EntityRenderAdapterHelpers.HasSpecialBlendMode(renderer, ResolveModelAdapter(renderer, ModelAssetId));

    public override float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, hasCachedPosition ? cachedPosition : ResolvePosition());

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray) =>
        EntityRenderAdapterHelpers.RaycastModelOrPyramid(
            renderer,
            ray,
            ModelAssetId,
            world,
            ref boundingBox,
            ShouldDraw(renderer));
}

public sealed class EvilHopPyramidDynaRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    private readonly AssetHost host;
    private readonly Func<Vector3> getPosition;
    private readonly Func<(float Yaw, float Pitch, float Roll)> getRotation;
    private readonly float widgetScale;
    private readonly Matrix preRotation;
    private readonly bool rotationInDegrees;

    public EvilHopPyramidDynaRenderAdapter(
        AssetHost host,
        Func<Vector3> getPosition,
        Func<(float Yaw, float Pitch, float Roll)> getRotation,
        float widgetScale = 0.5f,
        Matrix? preRotation = null,
        bool rotationInDegrees = false)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.getPosition = getPosition ?? throw new ArgumentNullException(nameof(getPosition));
        this.getRotation = getRotation ?? throw new ArgumentNullException(nameof(getRotation));
        this.widgetScale = widgetScale;
        this.preRotation = preRotation ?? Matrix.Identity;
        this.rotationInDegrees = rotationInDegrees;
    }

    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        var (yaw, pitch, roll) = getRotation();
        if (rotationInDegrees)
        {
            yaw = MathUtil.DegreesToRadians(yaw);
            pitch = MathUtil.DegreesToRadians(pitch);
            roll = MathUtil.DegreesToRadians(roll);
        }

        world = preRotation
            * Matrix.RotationYawPitchRoll(yaw, pitch, roll)
            * Matrix.Translation(getPosition());
        boundingBox = RenderGeometryMath.CreateBoundingBox(renderer?.pyramidVertices, world, widgetScale);
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawWidget(
            renderer,
            host.IsSelected,
            host.IsInvisible,
            IsAssetHidden(renderer, host),
            ref boundingBox);

    public override void Draw(SharpRenderer renderer) =>
        renderer.DrawPyramid(world, host.IsSelected, widgetScale);

    public override bool SpecialBlendMode(SharpRenderer renderer) => true;

    public override float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, getPosition());

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
            return RenderGeometryMath.TriangleIntersection(
                ray,
                renderer?.pyramidTriangles,
                renderer?.pyramidVertices,
                Matrix.Scaling(widgetScale) * world);
        return null;
    }
}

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
    private VersionedModelAdapterCache pulseModelAdapterCache;

    public EvilHopInPickupDynaRenderAdapter(AssetHost host, INPickupDynamicAsset inPickup)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.inPickup = inPickup ?? throw new ArgumentNullException(nameof(inPickup));
    }

    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;

    private uint TypeHash => inPickup.Physical.TypeHash;
    private Vector3 PositionVector => new(inPickup.Physical.Position.X, inPickup.Physical.Position.Y, inPickup.Physical.Position.Z);

    private static RenderWareModelFile ResolveModel(SharpRenderer renderer, uint modelId) =>
        modelId != 0 ? renderer?.Assets?.GetModelFromRenderingDictionary(modelId) : null;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        world = Matrix.Translation(PositionVector);

        RenderWareModelFile primaryModel = null;
        RenderWareModelFile pulseModel = null;
        if (AssetTPIK.tpikEntries.TryGetValue(TypeHash, out var tpikEntry))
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
        if (host.IsSelected)
            return true;
        if (host.IsInvisible)
            return false;
        if (IsAssetHidden(renderer, host))
            return false;
        if (renderer?.SceneState?.RenderBasedOnLodt ?? false)
        {
            float maxDistance = SharpRenderer.DefaultLODTDistance;
            if (AssetTPIK.tpikEntries.TryGetValue(TypeHash, out var tpikEntry))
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

    public override void Draw(SharpRenderer renderer)
    {
        bool drew = false;
        if (AssetTPIK.tpikEntries.TryGetValue(TypeHash, out var tpikEntry))
        {
            var modelAdapter = ResolveModelAdapter(renderer, tpikEntry.Model);
            if (modelAdapter != null)
            {
                modelAdapter.Draw(renderer, world, Vector4.One, Vector3.Zero, host.IsSelected);
                drew = true;
            }

            var pulseAdapter = pulseModelAdapterCache.Resolve(renderer?.Assets, tpikEntry.PulseModel);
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

    public override bool SpecialBlendMode(SharpRenderer renderer)
    {
        if (AssetTPIK.tpikEntries.TryGetValue(TypeHash, out var tpikEntry))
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

    public override float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, PositionVector);

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (!ShouldDraw(renderer) || !ray.Intersects(ref boundingBox))
            return null;

        RenderWareModelFile primaryModel = null;
        RenderWareModelFile pulseModel = null;
        if (AssetTPIK.tpikEntries.TryGetValue(TypeHash, out var tpikEntry))
        {
            primaryModel = ResolveModel(renderer, tpikEntry.Model);
            pulseModel = ResolveModel(renderer, tpikEntry.PulseModel);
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

public sealed class EvilHopSphereDynaRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    private readonly AssetHost host;
    private readonly Func<Vector3> getPosition;
    private readonly Func<float> getRadius;
    private readonly bool useBoundingSphere;
    private BoundingSphere boundingSphere;

    public EvilHopSphereDynaRenderAdapter(
        AssetHost host,
        Func<Vector3> getPosition,
        Func<float> getRadius,
        bool useBoundingSphere = true)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.getPosition = getPosition ?? throw new ArgumentNullException(nameof(getPosition));
        this.getRadius = getRadius ?? throw new ArgumentNullException(nameof(getRadius));
        this.useBoundingSphere = useBoundingSphere;
    }

    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;
    public override bool IsWidget => true;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        Vector3 position = getPosition();
        float radius = getRadius();
        world = Matrix.Scaling(radius * 2f) * Matrix.Translation(position);
        boundingSphere = new BoundingSphere(position, radius);
        boundingBox = useBoundingSphere
            ? BoundingBox.FromSphere(boundingSphere)
            : RenderGeometryMath.CreateBoundingBox(renderer?.sphereVertices, world);
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawWidget(
            renderer,
            host.IsSelected,
            host.IsInvisible,
            IsAssetHidden(renderer, host),
            ref boundingBox);

    public override void Draw(SharpRenderer renderer)
    {
        if (useBoundingSphere)
            renderer.DrawSphere(boundingSphere, host.IsSelected, renderer.trigColor);
        else
            renderer.DrawSphere(world, host.IsSelected, renderer.trigColor);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer) => true;

    public override float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, getPosition());

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
            return RenderGeometryMath.TriangleIntersection(
                ray,
                renderer?.sphereTriangles,
                renderer?.sphereVertices,
                world);
        return null;
    }
}

public sealed class EvilHopLightningDynaRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    private static readonly List<Vector3> EmptyVertices = [];
    private static readonly List<Triangle> EmptyTriangles = [];

    private readonly AssetHost host;
    private readonly EffectLightningDynamicAsset lightning;
    private Matrix world2 = Matrix.Identity;

    public EvilHopLightningDynaRenderAdapter(AssetHost host, EffectLightningDynamicAsset lightning)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.lightning = lightning ?? throw new ArgumentNullException(nameof(lightning));
    }

    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;

    internal Matrix EndWorldMatrix => world2;

    private List<Vector3> GetVertexSource(SharpRenderer renderer) =>
        lightning.FollowStartId.Value == 0 ? renderer?.cubeVertices : EmptyVertices;

    private List<Triangle> GetTriangleSource(SharpRenderer renderer) =>
        lightning.FollowStartId.Value == 0 ? renderer?.cubeTriangles : EmptyTriangles;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        var start = lightning.Physical.StartPosition;
        var end = lightning.Physical.EndPosition;
        world = Matrix.Translation(start.X, start.Y, start.Z);
        world2 = Matrix.Translation(end.X, end.Y, end.Z);
        boundingBox = RenderGeometryMath.CreateBoundingBox(GetVertexSource(renderer), world, 0.5f);
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        lightning.FollowStartId.Value == 0 &&
        ShouldDrawWidget(
            renderer,
            host.IsSelected,
            host.IsInvisible,
            IsAssetHidden(renderer, host),
            ref boundingBox);

    public override void Draw(SharpRenderer renderer)
    {
        if (lightning.FollowStartId.Value == 0)
            renderer.DrawCube(world, host.IsSelected);
        if (host.IsSelected && lightning.FollowEndId.Value == 0)
            renderer.DrawCube(world2, true);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer) => true;

    public override float GetDistanceFrom(Vector3 position)
    {
        var start = lightning.Physical.StartPosition;
        return Vector3.Distance(position, new Vector3(start.X, start.Y, start.Z));
    }

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
            return RenderGeometryMath.TriangleIntersection(
                ray,
                GetTriangleSource(renderer),
                GetVertexSource(renderer),
                Matrix.Scaling(0.5f) * world);
        return null;
    }
}
