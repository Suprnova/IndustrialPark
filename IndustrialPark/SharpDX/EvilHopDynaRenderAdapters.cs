using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using SharpDX;
using System;

namespace IndustrialPark;

public sealed class EvilHopEnemySbRenderAdapter : AssetRenderAdapterBase, IAssetPickAdapter
{
    private readonly AssetHost host;
    private readonly EnemySBDynamicAsset enemy;

    public EvilHopEnemySbRenderAdapter(AssetHost host, EnemySBDynamicAsset enemy)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.enemy = enemy ?? throw new ArgumentNullException(nameof(enemy));
    }

    public override uint AssetID => host.AssetID;
    public override object TargetAsset => host;
    public override bool IsSelected => host.IsSelected;

    private uint ModelAssetId => enemy.Physical.ModelId.Value;
    private Vector3 PositionVector => new(enemy.Position.X, enemy.Position.Y, enemy.Position.Z);
    private Vector3 ScaleVector => new(enemy.Scale.X, enemy.Scale.Y, enemy.Scale.Z);
    private Vector4 ColorVector => new(enemy.ColorMultiplier.R, enemy.ColorMultiplier.G, enemy.ColorMultiplier.B, enemy.ColorMultiplier.A);

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        world = EntityRenderAdapterHelpers.ComputeEntityWorld(
            renderer,
            ModelAssetId,
            ScaleVector,
            enemy.Angle.X,
            enemy.Angle.Y,
            enemy.Angle.Z,
            PositionVector);

        boundingBox = EntityRenderAdapterHelpers.CreateEntityBoundingBox(renderer, ModelAssetId, world, fallbackScale: 1f);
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
            ModelAssetId,
            world,
            ColorVector,
            Vector3.Zero,
            host.IsSelected);

    public override bool SpecialBlendMode(SharpRenderer renderer) =>
        EntityRenderAdapterHelpers.HasSpecialBlendMode(renderer, ModelAssetId);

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
    private DriverEntityReference? driver;
    private AssetRenderer cachedDriverRenderer;
    private int cachedDriverRendererVersion = -1;
    private uint cachedDriverAssetId;
    private IDriverEntityRenderAdapter cachedDriverAdapter;

    public EvilHopRingDynaRenderAdapter(AssetHost host, RingDynamicAsset ring, IArchiveContext archiveContext = null)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.ring = ring ?? throw new ArgumentNullException(nameof(ring));
        this.archiveContext = archiveContext;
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
            world,
            fallbackScale: 1f);
        ResetMovementPreview();
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawEntity(
            renderer,
            host.IsSelected,
            host.IsInvisible,
            IsAssetHidden(renderer, host),
            movementPreview: false,
            ResolveRingModelAssetId(renderer),
            ref boundingBox);

    public override void Draw(SharpRenderer renderer) =>
        EntityRenderAdapterHelpers.DrawModelOrCube(
            renderer,
            ResolveRingModelAssetId(renderer),
            LocalWorld(renderer),
            Vector4.One,
            Vector3.Zero,
            host.IsSelected);

    public override bool SpecialBlendMode(SharpRenderer renderer) =>
        EntityRenderAdapterHelpers.HasSpecialBlendMode(renderer, ResolveRingModelAssetId(renderer));

    public override float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, new Vector3(ring.Physical.Location.X, ring.Physical.Location.Y, ring.Physical.Location.Z));

    public override void ResetMovementPreview()
    {
        var context = archiveContext ?? AssetServices.ArchiveContext;
        uint drivenById = ring.Physical.DrivenById.Value;
        driver = drivenById != 0 &&
            EntityRenderAdapterHelpers.TryResolveDriverEntity(context, drivenById, out var driverRef)
            ? driverRef
            : null;
        cachedDriverAssetId = 0;
        cachedDriverRenderer = null;
        cachedDriverRendererVersion = -1;
        cachedDriverAdapter = null;
    }

    private IDriverEntityRenderAdapter ResolveDriverAdapter(SharpRenderer renderer)
    {
        if (!driver.HasValue)
            return null;

        var driverRef = driver.Value;
        var activeAssetRenderer = renderer?.Assets;
        if (activeAssetRenderer == null)
            return null;

        int version = activeAssetRenderer.RenderAdaptersVersion;
        if (cachedDriverAssetId == driverRef.AssetID &&
            ReferenceEquals(cachedDriverRenderer, activeAssetRenderer) &&
            cachedDriverRendererVersion == version)
        {
            return cachedDriverAdapter;
        }

        cachedDriverAdapter = activeAssetRenderer.TryGetRenderAdapter(driverRef.AssetID, out var adapter) &&
            adapter is IDriverEntityRenderAdapter driverAdapter
            ? driverAdapter
            : null;
        cachedDriverAssetId = driverRef.AssetID;
        cachedDriverRenderer = activeAssetRenderer;
        cachedDriverRendererVersion = version;
        return cachedDriverAdapter;
    }

    internal Matrix LocalWorld(SharpRenderer renderer)
    {
        if (EntityRenderAdapter.MovementPreview && driver.HasValue && ResolveDriverAdapter(renderer) is IDriverEntityRenderAdapter driverAdapter)
        {
            var phys = ring.Physical;
            Vector3 pos = new Vector3(phys.Location.X, phys.Location.Y, phys.Location.Z);
            return Matrix.Scaling(phys.Scale.X, phys.Scale.Y, phys.Scale.Z)
                * Matrix.RotationYawPitchRoll(
                    MathUtil.DegreesToRadians(phys.Direction.X),
                    MathUtil.DegreesToRadians(phys.Direction.Y),
                    MathUtil.DegreesToRadians(phys.Direction.Z))
                * Matrix.Translation(pos - driver.Value.Position)
                * driverAdapter.PlatLocalRotation()
                * Matrix.Translation(Vector3.TransformCoordinate(Vector3.Zero, driverAdapter.LocalWorld(renderer, null)));
        }

        return world;
    }

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray) =>
        EntityRenderAdapterHelpers.RaycastModelOrCube(
            renderer,
            ray,
            ResolveRingModelAssetId(renderer),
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
        var modelAdapter = renderer?.Assets?.GetModelAdapter(ModelAssetId);
        if (modelAdapter != null)
            modelAdapter.Draw(renderer, world, Vector4.One, Vector3.Zero, host.IsSelected);
        else
            renderer.DrawPyramid(world, host.IsSelected);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer) =>
        EntityRenderAdapterHelpers.HasSpecialBlendMode(renderer, ModelAssetId);

    public override float GetDistanceFrom(Vector3 position) => Vector3.Distance(position, ResolvePosition());

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
        {
            var model = renderer?.Assets?.GetModelFromRenderingDictionary(ModelAssetId);
            return RenderGeometryMath.TriangleIntersection(
                ray,
                model?.triangleList ?? renderer?.pyramidTriangles,
                model?.vertexListG ?? renderer?.pyramidVertices,
                world);
        }
        return null;
    }
}
