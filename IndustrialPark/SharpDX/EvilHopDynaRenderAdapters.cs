using EvilHop.Assets;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using RenderWareFile;
using SharpDX;
using System;
using System.Collections.Generic;

namespace IndustrialPark;

public sealed class EvilHopEnemySbRenderAdapter : IAssetRenderAdapter, IAssetPickAdapter
{
    private readonly AssetHost host;
    private readonly EnemySBDynamicAsset enemy;
    private Matrix world = Matrix.Identity;
    private BoundingBox boundingBox;

    public EvilHopEnemySbRenderAdapter(AssetHost host, EnemySBDynamicAsset enemy)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.enemy = enemy ?? throw new ArgumentNullException(nameof(enemy));
    }

    public uint AssetID => host.AssetID;
    public object TargetAsset => host;
    public bool IsSelected => host.IsSelected;
    public bool IsJsp => false;
    public bool IsWidget => false;
    public bool IsUI => false;
    public float UiSortZ => 0f;
    public bool IsUIAsset => false;
    public Matrix World => world;

    private uint ModelAssetId => enemy.Physical.ModelId.Value;
    private Vector3 PositionVector => new(enemy.Position.X, enemy.Position.Y, enemy.Position.Z);
    private Vector3 ScaleVector => new(enemy.Scale.X, enemy.Scale.Y, enemy.Scale.Z);
    private Vector4 ColorVector => new(enemy.ColorMultiplier.R, enemy.ColorMultiplier.G, enemy.ColorMultiplier.B, enemy.ColorMultiplier.A);

    public void CalculateTransformation(SharpRenderer renderer)
    {
        var modelAdapter = renderer?.Assets?.GetModelAdapter(ModelAssetId);
        world = (modelAdapter != null ? modelAdapter.TransformMatrix : Matrix.Identity)
            * Matrix.Scaling(ScaleVector)
            * Matrix.RotationYawPitchRoll(enemy.Angle.X, enemy.Angle.Y, enemy.Angle.Z)
            * Matrix.Translation(PositionVector);

        var model = renderer?.Assets?.GetModelFromRenderingDictionary(ModelAssetId);
        boundingBox = RenderGeometryMath.CreateBoundingBox(model?.vertexListG ?? renderer?.cubeVertices, world);
    }

    public bool ShouldDraw(SharpRenderer renderer)
    {
        if (host.IsSelected)
            return true;
        if (renderer?.Visibility?.IsHidden(host) ?? AssetVisibilityState.Default.IsHidden(host))
            return false;
        if (host.IsInvisible)
            return false;
        if ((renderer?.SceneState?.RenderBasedOnLodt ?? false) &&
            GetDistanceFrom(renderer.Camera.Position) > renderer.SceneState.GetMaxDistance(ModelAssetId))
            return false;

        return renderer.frustum.Intersects(ref boundingBox);
    }

    public void Draw(SharpRenderer renderer)
    {
        var modelAdapter = renderer?.Assets?.GetModelAdapter(ModelAssetId);
        if (modelAdapter != null)
            modelAdapter.Draw(renderer, world, ColorVector, Vector3.Zero, host.IsSelected);
        else
            renderer.DrawCube(world, host.IsSelected);
    }

    public bool SpecialBlendMode(SharpRenderer renderer)
    {
        var modelAdapter = renderer?.Assets?.GetModelAdapter(ModelAssetId);
        return modelAdapter == null || modelAdapter.SpecialBlendMode(renderer);
    }

    public float GetDistanceFrom(Vector3 cameraPosition) => Vector3.Distance(cameraPosition, PositionVector);

    public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward)
    {
        if (boundingBox.Minimum != boundingBox.Maximum)
        {
            Vector3 center = (boundingBox.Minimum + boundingBox.Maximum) * 0.5f;
            return Vector3.Dot(center - cameraPosition, cameraForward);
        }
        return GetDistanceFrom(cameraPosition);
    }

    public void UpdateMovementPreview(double frames) { }
    public void ResetMovementPreview() { }

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
        {
            var model = renderer?.Assets?.GetModelFromRenderingDictionary(ModelAssetId);
            if (model != null)
            {
                return PickingMath.RaycastTransformedAtomics(
                    ray,
                    world,
                    model.vertexListG,
                    model.triangleList,
                    model.atomicBounds);
            }

            return RenderGeometryMath.TriangleIntersection(ray, renderer?.cubeTriangles, renderer?.cubeVertices, world);
        }
        return null;
    }

    public BoundingBox GetBoundingBox() => boundingBox;

    public bool TryGetExportableModel(AssetRenderer renderer, out uint modelAssetId, out string assetName, out Matrix exportWorld)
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

public sealed class EvilHopPointerDynaRenderAdapter : IAssetRenderAdapter, IAssetPickAdapter
{
    private readonly AssetHost host;
    private readonly PointerDynamicAsset pointer;
    private Matrix world = Matrix.Identity;
    private BoundingBox boundingBox;

    public EvilHopPointerDynaRenderAdapter(AssetHost host, PointerDynamicAsset pointer)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.pointer = pointer ?? throw new ArgumentNullException(nameof(pointer));
    }

    public uint AssetID => host.AssetID;
    public object TargetAsset => host;
    public bool IsSelected => host.IsSelected;
    public bool IsJsp => false;
    public bool IsWidget => false;
    public bool IsUI => false;
    public float UiSortZ => 0f;
    public bool IsUIAsset => false;
    public Matrix World => world;

    public void CalculateTransformation(SharpRenderer renderer)
    {
        world = Matrix.RotationYawPitchRoll(
                MathUtil.DegreesToRadians(pointer.Yaw),
                MathUtil.DegreesToRadians(pointer.Pitch),
                MathUtil.DegreesToRadians(pointer.Roll))
            * Matrix.Translation(pointer.Position.X, pointer.Position.Y, pointer.Position.Z);
        boundingBox = RenderGeometryMath.CreateBoundingBox(renderer?.pyramidVertices, world);
    }

    public bool ShouldDraw(SharpRenderer renderer)
    {
        if (host.IsSelected)
            return true;
        if (renderer?.Visibility?.IsHidden(host) ?? AssetVisibilityState.Default.IsHidden(host))
            return false;
        if (host.IsInvisible)
            return false;
        if ((renderer?.SceneState?.RenderBasedOnLodt ?? false) &&
            GetDistanceFrom(renderer.Camera.Position) > SharpRenderer.DefaultLODTDistance)
            return false;

        return renderer.frustum.Intersects(ref boundingBox);
    }

    public void Draw(SharpRenderer renderer) => renderer.DrawPyramid(world, host.IsSelected, 1f);
    public bool SpecialBlendMode(SharpRenderer renderer) => true;
    public float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, new Vector3(pointer.Position.X, pointer.Position.Y, pointer.Position.Z));
    public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward)
    {
        if (boundingBox.Minimum != boundingBox.Maximum)
        {
            Vector3 center = (boundingBox.Minimum + boundingBox.Maximum) * 0.5f;
            return Vector3.Dot(center - cameraPosition, cameraForward);
        }
        return GetDistanceFrom(cameraPosition);
    }
    public void UpdateMovementPreview(double frames) { }
    public void ResetMovementPreview() { }

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
            return RenderGeometryMath.TriangleIntersection(ray, renderer?.pyramidTriangles, renderer?.pyramidVertices, world);
        return null;
    }

    public BoundingBox GetBoundingBox() => boundingBox;
}

public sealed class EvilHopRingDynaRenderAdapter : IAssetRenderAdapter, IAssetPickAdapter
{
    private readonly AssetHost host;
    private readonly RingDynamicAsset ring;
    private readonly IArchiveContext archiveContext;
    private Matrix world = Matrix.Identity;
    private BoundingBox boundingBox;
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

    public uint AssetID => host.AssetID;
    public object TargetAsset => host;
    public bool IsSelected => host.IsSelected;
    public bool IsJsp => false;
    public bool IsWidget => false;
    public bool IsUI => false;
    public float UiSortZ => 0f;
    public bool IsUIAsset => false;
    public Matrix World => world;

    private List<Vector3> GetVertexSource(SharpRenderer renderer)
    {
        var model = renderer?.Assets?.GetModelFromRenderingDictionary(DynaGObjectRingControl.RingModelAssetID);
        return model?.vertexListG ?? renderer?.cubeVertices;
    }

    private List<Triangle> GetTriangleSource(SharpRenderer renderer)
    {
        var model = renderer?.Assets?.GetModelFromRenderingDictionary(DynaGObjectRingControl.RingModelAssetID);
        return model?.triangleList ?? renderer?.cubeTriangles;
    }

    public void CalculateTransformation(SharpRenderer renderer)
    {
        var phys = ring.Physical;
        var modelAdapter = renderer?.Assets?.GetModelAdapter(DynaGObjectRingControl.RingModelAssetID);
        world = (modelAdapter != null ? modelAdapter.TransformMatrix : Matrix.Identity)
            * Matrix.Scaling(phys.Scale.X, phys.Scale.Y, phys.Scale.Z)
            * Matrix.RotationYawPitchRoll(
                MathUtil.DegreesToRadians(phys.Direction.X),
                MathUtil.DegreesToRadians(phys.Direction.Y),
                MathUtil.DegreesToRadians(phys.Direction.Z))
            * Matrix.Translation(phys.Location.X, phys.Location.Y, phys.Location.Z);

        boundingBox = RenderGeometryMath.CreateBoundingBox(GetVertexSource(renderer), world);
        ResetMovementPreview();
    }

    public bool ShouldDraw(SharpRenderer renderer)
    {
        if (host.IsSelected)
            return true;
        if (host.IsInvisible)
            return false;
        if (renderer?.Visibility?.IsHidden(host) ?? AssetVisibilityState.Default.IsHidden(host))
            return false;
        if ((renderer?.SceneState?.RenderBasedOnLodt ?? false) &&
            GetDistanceFrom(renderer.Camera.Position) > renderer.SceneState.GetMaxDistance(DynaGObjectRingControl.RingModelAssetID))
            return false;

        return renderer.frustum.Intersects(ref boundingBox);
    }

    public void Draw(SharpRenderer renderer)
    {
        var drawWorld = LocalWorld(renderer);
        var modelAdapter = renderer?.Assets?.GetModelAdapter(DynaGObjectRingControl.RingModelAssetID);
        if (modelAdapter != null)
            modelAdapter.Draw(renderer, drawWorld, Vector4.One, Vector3.Zero, host.IsSelected);
        else
            renderer.DrawCube(drawWorld, host.IsSelected);
    }

    public bool SpecialBlendMode(SharpRenderer renderer)
    {
        var modelAdapter = renderer?.Assets?.GetModelAdapter(DynaGObjectRingControl.RingModelAssetID);
        return modelAdapter == null || modelAdapter.SpecialBlendMode(renderer);
    }

    public float GetDistanceFrom(Vector3 position) =>
        Vector3.Distance(position, new Vector3(ring.Physical.Location.X, ring.Physical.Location.Y, ring.Physical.Location.Z));
    public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward)
    {
        if (boundingBox.Minimum != boundingBox.Maximum)
        {
            Vector3 center = (boundingBox.Minimum + boundingBox.Maximum) * 0.5f;
            return Vector3.Dot(center - cameraPosition, cameraForward);
        }
        return GetDistanceFrom(cameraPosition);
    }
    public void UpdateMovementPreview(double frames) { }

    public void ResetMovementPreview()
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

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
            return RenderGeometryMath.TriangleIntersection(ray, GetTriangleSource(renderer), GetVertexSource(renderer), world);
        return null;
    }

    public BoundingBox GetBoundingBox() => boundingBox;

    public bool TryGetExportableModel(AssetRenderer renderer, out uint modelAssetId, out string assetName, out Matrix exportWorld)
    {
        var visibility = renderer?.Visibility ?? AssetVisibilityState.Default;
        if (host.IsInvisible || visibility.IsHidden(host))
        {
            modelAssetId = 0;
            assetName = null;
            exportWorld = Matrix.Identity;
            return false;
        }

        modelAssetId = DynaGObjectRingControl.RingModelAssetID;
        assetName = host.AssetName;
        exportWorld = world;
        return true;
    }
}

public sealed class EvilHopTeleportDynaRenderAdapter : IAssetRenderAdapter, IAssetPickAdapter
{
    private static readonly uint ModelAssetId = new AssetID("teleportation_box_bind");
    private readonly AssetHost host;
    private readonly TeleportDynamicAsset teleport;
    private Matrix world = Matrix.Identity;
    private BoundingBox boundingBox;

    public EvilHopTeleportDynaRenderAdapter(AssetHost host, TeleportDynamicAsset teleport)
    {
        this.host = host ?? throw new ArgumentNullException(nameof(host));
        this.teleport = teleport ?? throw new ArgumentNullException(nameof(teleport));
    }

    public uint AssetID => host.AssetID;
    public object TargetAsset => host;
    public bool IsSelected => host.IsSelected;
    public bool IsJsp => false;
    public bool IsWidget => false;
    public bool IsUI => false;
    public float UiSortZ => 0f;
    public bool IsUIAsset => false;
    public Matrix World => world;

    private Vector3 ResolvePosition() =>
        EvilHopHostLookups.TryGetMarkerPosition(host, teleport.MarkerId.Value, out var pos)
            ? new Vector3(pos.X, pos.Y, pos.Z)
            : Vector3.Zero;

    public void CalculateTransformation(SharpRenderer renderer)
    {
        Vector3 position = ResolvePosition();
        world = Matrix.RotationY(MathUtil.DegreesToRadians(teleport.LaunchAngle))
            * Matrix.Translation(position);

        var model = renderer?.Assets?.GetModelFromRenderingDictionary(ModelAssetId);
        boundingBox = RenderGeometryMath.CreateBoundingBox(model?.vertexListG ?? renderer?.pyramidVertices, world, model == null ? 0.5f : 1f);
    }

    public bool ShouldDraw(SharpRenderer renderer)
    {
        if (host.IsSelected)
            return true;
        if (renderer?.Visibility?.IsHidden(host) ?? AssetVisibilityState.Default.IsHidden(host))
            return false;
        if (host.IsInvisible)
            return false;
        if ((renderer?.SceneState?.RenderBasedOnLodt ?? false) &&
            GetDistanceFrom(renderer.Camera.Position) > SharpRenderer.DefaultLODTDistance)
            return false;

        return renderer.frustum.Intersects(ref boundingBox);
    }

    public void Draw(SharpRenderer renderer)
    {
        var modelAdapter = renderer?.Assets?.GetModelAdapter(ModelAssetId);
        if (modelAdapter != null)
            modelAdapter.Draw(renderer, world, Vector4.One, Vector3.Zero, host.IsSelected);
        else
            renderer.DrawPyramid(world, host.IsSelected);
    }

    public bool SpecialBlendMode(SharpRenderer renderer)
    {
        var modelAdapter = renderer?.Assets?.GetModelAdapter(ModelAssetId);
        return modelAdapter == null || modelAdapter.SpecialBlendMode(renderer);
    }
    public float GetDistanceFrom(Vector3 position) => Vector3.Distance(position, ResolvePosition());
    public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward)
    {
        if (boundingBox.Minimum != boundingBox.Maximum)
        {
            Vector3 center = (boundingBox.Minimum + boundingBox.Maximum) * 0.5f;
            return Vector3.Dot(center - cameraPosition, cameraForward);
        }
        return GetDistanceFrom(cameraPosition);
    }
    public void UpdateMovementPreview(double frames) { }
    public void ResetMovementPreview() { }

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

    public BoundingBox GetBoundingBox() => boundingBox;
}
