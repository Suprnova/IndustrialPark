using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;
using System.Collections.Generic;

namespace IndustrialPark.Rendering;

public sealed class EvilHopEnemySbRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    private readonly AssetHost host;
    private readonly DynamicAsset entity;
    private readonly IHasModel modelView;

    public EvilHopEnemySbRenderAdapter(AssetHost host, DynamicAsset entity)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.entity = entity ?? throw new ArgumentNullException(nameof(entity));
        if (entity is not (EnemySBDynamicAsset or EnemyIN2DynamicAsset or EnemyRATSDynamicAsset or TrainCarDynamicAsset or CarryingCarryableObjectDynamicAsset))
            throw new ArgumentException($"Dynamic asset '{entity.GetType().Name}' is not a supported entity dynamic asset.", nameof(entity));
        if (entity is not IHasModel modelView)
            throw new ArgumentException($"Dynamic asset '{entity.GetType().Name}' must implement {nameof(IHasModel)}.", nameof(entity));

        this.modelView = modelView;
    }

    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;

    internal override void CollectReferencedModelIds(AssetRenderer renderer, List<uint> modelIds) =>
        AddReferencedModelId(modelIds, ModelAssetId);

    private uint ModelAssetId => modelView.ModelId.Value;

    private Vector3 PositionVector => entity switch
    {
        EnemySBDynamicAsset sb => new(sb.Position.X, sb.Position.Y, sb.Position.Z),
        EnemyIN2DynamicAsset in2 => new(in2.Position.X, in2.Position.Y, in2.Position.Z),
        EnemyRATSDynamicAsset rats => new(rats.Position.X, rats.Position.Y, rats.Position.Z),
        TrainCarDynamicAsset trainCar => new(trainCar.Position.X, trainCar.Position.Y, trainCar.Position.Z),
        CarryingCarryableObjectDynamicAsset carryable => new(carryable.Position.X, carryable.Position.Y, carryable.Position.Z),
        _ => Vector3.Zero
    };

    private System.Numerics.Vector3 AngleRadians => entity switch
    {
        EnemySBDynamicAsset sb => sb.Angle,
        EnemyIN2DynamicAsset in2 => in2.Angle,
        EnemyRATSDynamicAsset rats => rats.Angle,
        TrainCarDynamicAsset trainCar => trainCar.Angle,
        CarryingCarryableObjectDynamicAsset carryable => carryable.Angle,
        _ => System.Numerics.Vector3.Zero
    };

    private Vector3 ScaleVector => entity switch
    {
        EnemySBDynamicAsset sb => new(sb.Scale.X, sb.Scale.Y, sb.Scale.Z),
        EnemyIN2DynamicAsset in2 => new(in2.Scale.X, in2.Scale.Y, in2.Scale.Z),
        EnemyRATSDynamicAsset rats => new(rats.Scale.X, rats.Scale.Y, rats.Scale.Z),
        TrainCarDynamicAsset trainCar => new(trainCar.Scale.X, trainCar.Scale.Y, trainCar.Scale.Z),
        CarryingCarryableObjectDynamicAsset carryable => new(carryable.Scale.X, carryable.Scale.Y, carryable.Scale.Z),
        _ => Vector3.One
    };

    private Vector4 ColorVector => entity switch
    {
        EnemySBDynamicAsset sb => new(sb.ColorMultiplier.R, sb.ColorMultiplier.G, sb.ColorMultiplier.B, sb.ColorMultiplier.A),
        EnemyIN2DynamicAsset in2 => new(in2.ColorMultiplier.R, in2.ColorMultiplier.G, in2.ColorMultiplier.B, in2.ColorMultiplier.A),
        EnemyRATSDynamicAsset rats => new(rats.ColorMultiplier.R, rats.ColorMultiplier.G, rats.ColorMultiplier.B, rats.ColorMultiplier.A),
        TrainCarDynamicAsset trainCar => new(trainCar.ColorMultiplier.R, trainCar.ColorMultiplier.G, trainCar.ColorMultiplier.B, trainCar.ColorMultiplier.A),
        CarryingCarryableObjectDynamicAsset carryable => new(carryable.ColorMultiplier.R, carryable.ColorMultiplier.G, carryable.ColorMultiplier.B, carryable.ColorMultiplier.A),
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

    internal override ulong GetDrawPasses(SharpRenderer renderer) => GetModelDrawPasses(renderer, ModelAssetId);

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

public sealed class EvilHopRingDynaRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    private readonly AssetHost host;
    private readonly RingDynamicAsset ring;
    private readonly IArchiveContext archiveContext;
    private readonly DriverAttachmentTracker driverTracker;
    private BoundingBox localBoundingBox;
    private int previewGeneration;
    private ScaleRotationMatrixCache scaleRotationCache;
    private LocalWorldTransformCache localWorldCache;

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

    internal override void CollectReferencedModelIds(AssetRenderer renderer, List<uint> modelIds) =>
        AddReferencedModelId(modelIds, ResolveRingModelAssetId(renderer?.SceneState));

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
        Vector3 scale = new Vector3(phys.Scale.X, phys.Scale.Y, phys.Scale.Z);
        scaleRotationCache.Precompute(scale, phys.Direction.X, phys.Direction.Y, phys.Direction.Z);
        uint ringModelAssetId = ResolveRingModelAssetId(renderer);
        world = EntityRenderAdapterHelpers.ComputeEntityWorld(
            renderer,
            ringModelAssetId,
            scale,
            phys.Direction.X,
            phys.Direction.Y,
            phys.Direction.Z,
            new Vector3(phys.Location.X, phys.Location.Y, phys.Location.Z));

        EntityRenderAdapterHelpers.CreateEntityBoundingBoxes(
            renderer,
            ringModelAssetId,
            world,
            out boundingBox,
            out localBoundingBox);
        previewGeneration++;
        ResetMovementPreview();
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawEntity(
            renderer,
            host.IsSelected,
            host.IsInvisible,
            IsAssetHidden(renderer, host),
            EntityRenderAdapterHelpers.MovementPreview,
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

    internal override ulong GetDrawPasses(SharpRenderer renderer) => GetModelDrawPasses(renderer, ResolveRingModelAssetId(renderer));

    public override float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, new Vector3(ring.Physical.Location.X, ring.Physical.Location.Y, ring.Physical.Location.Z));

    public override void UpdateMovementPreview(double frames)
    {
        previewGeneration++;
    }

    public override void ResetMovementPreview()
    {
        previewGeneration++;
        localWorldCache.Invalidate();
        var context = archiveContext ?? AssetServices.ArchiveContext;
        uint drivenById = ring.Physical.DrivenById.Value;
        DriverEntityReference? resolvedDriver = drivenById != 0 &&
            EntityRenderAdapterHelpers.TryResolveDriverEntity(context, drivenById, out var driverRef)
            ? driverRef
            : null;
        driverTracker.SetDriver(resolvedDriver, useRotation: true);
    }

    internal bool IsTransformCacheValid(SharpRenderer renderer)
    {
        if (!driverTracker.HasDriver)
            return true;

        var activeAssetRenderer = driverTracker.ResolveActiveAssetRenderer(renderer);
        int renderAdaptersVersion = activeAssetRenderer?.RenderAdaptersVersion ?? 0;
        var driverAdapter = driverTracker.ResolveAdapter(activeAssetRenderer, renderAdaptersVersion);
        int driverGeneration = driverAdapter?.TransformGeneration ?? 0;
        uint modelId = ResolveRingModelAssetId(renderer);
        IModelResourceAdapter modelAdapter = ResolveModelAdapter(renderer, modelId);
        int modelAdaptersVersion = renderer?.Assets?.ModelAdaptersVersion ?? 0;
        if (!localWorldCache.Matches(
            previewGeneration,
            activeAssetRenderer,
            renderAdaptersVersion,
            driverAdapter,
            driverGeneration,
            modelId,
            modelAdapter,
            modelAdaptersVersion))
        {
            return false;
        }

        return driverAdapter == null || driverTracker.IsDriverTransformCacheValid(host.AssetID, renderer, null, driverAdapter);
    }

    internal Matrix LocalWorld(SharpRenderer renderer)
    {
        if (EntityRenderAdapterHelpers.MovementPreview && driverTracker.HasDriver)
        {
            var activeAssetRenderer = driverTracker.ResolveActiveAssetRenderer(renderer);
            int renderAdaptersVersion = activeAssetRenderer?.RenderAdaptersVersion ?? 0;
            var driverAdapter = driverTracker.ResolveAdapter(activeAssetRenderer, renderAdaptersVersion);
            int driverGeneration = driverAdapter?.TransformGeneration ?? 0;
            uint modelId = ResolveRingModelAssetId(renderer);
            IModelResourceAdapter modelAdapter = ResolveModelAdapter(renderer, modelId);
            int modelAdaptersVersion = renderer?.Assets?.ModelAdaptersVersion ?? 0;

            if (driverAdapter != null &&
                localWorldCache.TryGet(
                    previewGeneration,
                    activeAssetRenderer,
                    renderAdaptersVersion,
                    driverAdapter,
                    driverGeneration,
                    modelId,
                    modelAdapter,
                    modelAdaptersVersion,
                    out Matrix cached) &&
                driverTracker.IsDriverTransformCacheValid(host.AssetID, renderer, null, driverAdapter))
            {
                return cached;
            }

            var phys = ring.Physical;
            Vector3 pos = new Vector3(phys.Location.X, phys.Location.Y, phys.Location.Z);
            Matrix localTransform = scaleRotationCache.GetOrCompute(
                new Vector3(phys.Scale.X, phys.Scale.Y, phys.Scale.Z),
                phys.Direction.X,
                phys.Direction.Y,
                phys.Direction.Z);
            if (driverTracker.TryComputeDrivenLocalWorld(
                host.AssetID,
                renderer,
                visited: null,
                in localTransform,
                pos,
                out Matrix drivenWorld,
                out bool cycleBroken,
                driverAdapter))
            {
                Matrix finalWorld = EntityRenderAdapterHelpers.PremultiplyModelTransform(modelAdapter, in drivenWorld);
                if (!cycleBroken)
                {
                    int freshDriverGeneration = driverAdapter?.TransformGeneration ?? 0;
                    localWorldCache.Store(
                        previewGeneration,
                        activeAssetRenderer,
                        renderAdaptersVersion,
                        driverAdapter,
                        freshDriverGeneration,
                        modelId,
                        modelAdapter,
                        modelAdaptersVersion,
                        in finalWorld);
                }
                return finalWorld;
            }
        }

        return world;
    }

    private BoundingBox GetPickingBoundingBox(in Matrix pickWorld)
    {
        if (!EntityRenderAdapterHelpers.MovementPreview || !PickingMath.IsValidBoundingBox(in localBoundingBox))
            return boundingBox;

        return BoundingBoxMath.TransformBoundingBox(in localBoundingBox, in pickWorld);
    }

    public override BoundingBox GetPickingBoundingBox(SharpRenderer renderer)
    {
        if (!EntityRenderAdapterHelpers.MovementPreview || !PickingMath.IsValidBoundingBox(in localBoundingBox))
            return boundingBox;

        Matrix pickWorld = LocalWorld(renderer);
        return BoundingBoxMath.TransformBoundingBox(in localBoundingBox, in pickWorld);
    }

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (!ShouldDraw(renderer))
            return null;

        Matrix pickWorld = EntityRenderAdapterHelpers.MovementPreview ? LocalWorld(renderer) : world;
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

    internal override void CollectReferencedModelIds(AssetRenderer renderer, List<uint> modelIds) =>
        AddReferencedModelId(modelIds, ModelAssetId);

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

    internal override ulong GetDrawPasses(SharpRenderer renderer) => GetModelDrawPasses(renderer, ModelAssetId);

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
