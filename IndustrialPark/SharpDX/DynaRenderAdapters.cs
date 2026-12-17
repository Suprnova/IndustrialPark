using IndustrialPark.Assets;
using RenderWareFile;
using SharpDX;
using System;
using System.Collections.Generic;

namespace IndustrialPark;

public sealed class DynaEnemyRenderAdapter : IAssetRenderAdapter, IAssetPickAdapter
{
    private readonly DynaEnemy enemy;
    private Matrix world = Matrix.Identity;
    private BoundingBox boundingBox;

    public DynaEnemyRenderAdapter(DynaEnemy enemy)
    {
        this.enemy = enemy ?? throw new ArgumentNullException(nameof(enemy));
    }

    public DynaEnemy EnemyAsset => enemy;
    public uint AssetID => enemy.assetID;
    public object TargetAsset => enemy;
    public bool IsSelected => enemy.isSelected;
    public bool IsJsp => false;
    public bool IsWidget => false;
    public bool IsUI => false;
    public float UiSortZ => 0f;
    public bool IsUIAsset => false;
    public Matrix World => world;

    public void CalculateTransformation(SharpRenderer renderer)
    {
        var modelAdapter = renderer?.Assets?.GetModelAdapter(enemy.Model);
        world = (modelAdapter != null ? modelAdapter.TransformMatrix : Matrix.Identity)
            * Matrix.Scaling(enemy.ScaleX, enemy.ScaleY, enemy.ScaleZ)
            * Matrix.RotationYawPitchRoll(
                MathUtil.DegreesToRadians(enemy.Yaw),
                MathUtil.DegreesToRadians(enemy.Pitch),
                MathUtil.DegreesToRadians(enemy.Roll))
            * Matrix.Translation(enemy.PositionX, enemy.PositionY, enemy.PositionZ);

        var model = renderer?.Assets?.GetModelFromRenderingDictionary(enemy.Model);
        boundingBox = RenderGeometryMath.CreateBoundingBox(model?.vertexListG ?? renderer?.cubeVertices, world);
    }

    public bool ShouldDraw(SharpRenderer renderer)
    {
        if (enemy.isSelected)
            return true;
        if (renderer?.Visibility?.IsHidden(enemy.Type) ?? false)
            return false;
        if (enemy.isInvisible)
            return false;
        if ((renderer?.SceneState?.RenderBasedOnLodt ?? false) &&
            GetDistanceFrom(renderer.Camera.Position) > renderer.SceneState.GetMaxDistance(enemy.Model))
            return false;

        return renderer.frustum.Intersects(ref boundingBox);
    }

    public void Draw(SharpRenderer renderer)
    {
        Vector4 color = new Vector4(enemy.ColorRed, enemy.ColorGreen, enemy.ColorBlue, enemy.ColorAlpha);
        var modelAdapter = renderer?.Assets?.GetModelAdapter(enemy.Model);
        if (modelAdapter != null)
            modelAdapter.Draw(renderer, world, color, Vector3.Zero, enemy.isSelected);
        else
            renderer.DrawCube(world, enemy.isSelected);
    }

    public bool SpecialBlendMode(SharpRenderer renderer)
    {
        var modelAdapter = renderer?.Assets?.GetModelAdapter(enemy.Model);
        return modelAdapter == null || modelAdapter.SpecialBlendMode(renderer);
    }

    public float GetDistanceFrom(Vector3 cameraPosition) =>
        Vector3.Distance(cameraPosition, new Vector3(enemy.PositionX, enemy.PositionY, enemy.PositionZ));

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
            var model = renderer?.Assets?.GetModelFromRenderingDictionary(enemy.Model);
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
        if (enemy.isInvisible || (renderer?.Visibility?.IsHidden(enemy.Type) ?? false))
        {
            modelAssetId = 0;
            assetName = null;
            exportWorld = Matrix.Identity;
            return false;
        }

        modelAssetId = enemy.Model;
        assetName = enemy.assetName;
        exportWorld = world;
        return true;
    }
}

public class RenderableDynaRenderAdapter : IAssetRenderAdapter, IAssetPickAdapter
{
    protected readonly RenderableDynaBase dyna;
    protected readonly IArchiveContext archiveContext;
    protected Matrix world = Matrix.Identity;
    protected BoundingBox boundingBox;

    public RenderableDynaRenderAdapter(RenderableDynaBase dyna, IArchiveContext archiveContext = null)
    {
        this.dyna = dyna ?? throw new ArgumentNullException(nameof(dyna));
        this.archiveContext = archiveContext;
    }

    public static RenderableDynaRenderAdapter Create(RenderableDynaBase dyna, IArchiveContext archiveContext = null) =>
        dyna switch
        {
            DynaGObjectRing ring => new DynaRingRenderAdapter(ring, archiveContext),
            DynaGObjectInPickup inPickup => new DynaInPickupRenderAdapter(inPickup, archiveContext),
            DynaGObjectTeleport teleport => new DynaTeleportRenderAdapter(teleport, archiveContext),
            DynaGObjectFreezableObject freezable => new DynaFreezableObjectRenderAdapter(freezable, archiveContext),
            DynaInteractionSwitchLever lever => new DynaSwitchLeverRenderAdapter(lever, archiveContext),
            DynaCObjectSpringBoard springBoard => new DynaSpringBoardRenderAdapter(springBoard, archiveContext),
            DynaEffectLight light => new DynaEffectLightRenderAdapter(light, archiveContext),
            DynaEffectScreenWarp screenWarp => new DynaScreenWarpRenderAdapter(screenWarp, archiveContext),
            DynaEffectRumbleSphere rumble => new DynaRumbleSphereRenderAdapter(rumble, archiveContext),
            DynaEffectLightning lightning => new DynaLightningRenderAdapter(lightning, archiveContext),
            DynaEffectParticleGenerator particle => new DynaOrientedPyramidRenderAdapter(particle, archiveContext),
            DynaGObjectVent vent => new DynaOrientedPyramidRenderAdapter(vent, archiveContext),
            DynaPointer pointer => new DynaPointerRenderAdapter(pointer, archiveContext),
            DynaEffectSmokeEmitter or DynaCameraPreset or DynaEffectFlamethrower or DynaInterestPointer =>
                new DynaPyramidRenderAdapter((RenderableRotatableDynaBase)dyna, archiveContext),
            RenderableRotatableDynaBase rotatable => new DynaRotatableCubeRenderAdapter(rotatable, archiveContext),
            _ => new RenderableDynaRenderAdapter(dyna, archiveContext),
        };

    public uint AssetID => dyna.assetID;
    public object TargetAsset => dyna;
    public bool IsSelected => dyna.isSelected;
    public bool IsJsp => false;
    public virtual bool IsWidget => false;
    public bool IsUI => false;
    public float UiSortZ => 0f;
    public bool IsUIAsset => false;
    public Matrix World => world;

    protected internal virtual List<Vector3> GetVertexSource(SharpRenderer renderer) => renderer?.cubeVertices;
    protected internal virtual List<Triangle> GetTriangleSource(SharpRenderer renderer) => renderer?.cubeTriangles;

    public virtual void CalculateTransformation(SharpRenderer renderer)
    {
        world = Matrix.Translation(dyna.PositionX, dyna.PositionY, dyna.PositionZ);
        boundingBox = RenderGeometryMath.CreateBoundingBox(GetVertexSource(renderer), world);
    }

    public virtual bool ShouldDraw(SharpRenderer renderer)
    {
        if (dyna.isSelected)
            return true;
        if (renderer?.Visibility?.IsHidden(dyna.Type) ?? false)
            return false;
        if (dyna.isInvisible)
            return false;
        if ((renderer?.SceneState?.RenderBasedOnLodt ?? false) &&
            GetDistanceFrom(renderer.Camera.Position) > SharpRenderer.DefaultLODTDistance)
            return false;

        return renderer.frustum.Intersects(ref boundingBox);
    }

    public virtual void Draw(SharpRenderer renderer) => renderer.DrawCube(world, dyna.isSelected);

    public virtual bool SpecialBlendMode(SharpRenderer renderer) => true;

    public float GetDistanceFrom(Vector3 cameraPosition) =>
        Vector3.Distance(cameraPosition, new Vector3(dyna.PositionX, dyna.PositionY, dyna.PositionZ));

    public float GetCameraDepth(Vector3 cameraPosition, Vector3 cameraForward)
    {
        if (boundingBox.Minimum != boundingBox.Maximum)
        {
            Vector3 center = (boundingBox.Minimum + boundingBox.Maximum) * 0.5f;
            return Vector3.Dot(center - cameraPosition, cameraForward);
        }
        return GetDistanceFrom(cameraPosition);
    }

    public virtual void UpdateMovementPreview(double frames) { }
    public virtual void ResetMovementPreview() { }

    public virtual float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (ShouldDraw(renderer) && ray.Intersects(ref boundingBox))
            return RenderGeometryMath.TriangleIntersection(ray, GetTriangleSource(renderer), GetVertexSource(renderer), world);
        return null;
    }

    public BoundingBox GetBoundingBox() => boundingBox;

    public virtual bool TryGetExportableModel(AssetRenderer renderer, out uint modelAssetId, out string assetName, out Matrix exportWorld)
    {
        modelAssetId = 0;
        assetName = null;
        exportWorld = Matrix.Identity;
        return false;
    }
}

public class DynaRotatableCubeRenderAdapter : RenderableDynaRenderAdapter
{
    protected readonly RenderableRotatableDynaBase rotatable;

    public DynaRotatableCubeRenderAdapter(RenderableRotatableDynaBase rotatable, IArchiveContext archiveContext = null)
        : base(rotatable, archiveContext)
    {
        this.rotatable = rotatable;
    }

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        world = Matrix.RotationYawPitchRoll(
                MathUtil.DegreesToRadians(rotatable.Yaw),
                MathUtil.DegreesToRadians(rotatable.Pitch),
                MathUtil.DegreesToRadians(rotatable.Roll))
            * Matrix.Translation(rotatable.PositionX, rotatable.PositionY, rotatable.PositionZ);

        boundingBox = RenderGeometryMath.CreateBoundingBox(GetVertexSource(renderer), world);
    }
}

public sealed class DynaPyramidRenderAdapter : DynaRotatableCubeRenderAdapter
{
    public DynaPyramidRenderAdapter(RenderableRotatableDynaBase rotatable, IArchiveContext archiveContext = null)
        : base(rotatable, archiveContext)
    {
    }

    protected internal override List<Vector3> GetVertexSource(SharpRenderer renderer) => renderer?.pyramidVertices;
    protected internal override List<Triangle> GetTriangleSource(SharpRenderer renderer) => renderer?.pyramidTriangles;
    public override void Draw(SharpRenderer renderer) => renderer.DrawPyramid(world, dyna.isSelected);
}

public sealed class DynaOrientedPyramidRenderAdapter : DynaRotatableCubeRenderAdapter
{
    public DynaOrientedPyramidRenderAdapter(RenderableRotatableDynaBase rotatable, IArchiveContext archiveContext = null)
        : base(rotatable, archiveContext)
    {
    }

    protected internal override List<Vector3> GetVertexSource(SharpRenderer renderer) => renderer?.pyramidVertices;
    protected internal override List<Triangle> GetTriangleSource(SharpRenderer renderer) => renderer?.pyramidTriangles;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        world = Matrix.RotationX(-MathUtil.PiOverTwo)
            * Matrix.RotationYawPitchRoll(
                MathUtil.DegreesToRadians(rotatable.Yaw),
                MathUtil.DegreesToRadians(rotatable.Pitch),
                MathUtil.DegreesToRadians(rotatable.Roll))
            * Matrix.Translation(rotatable.PositionX, rotatable.PositionY, rotatable.PositionZ);

        boundingBox = RenderGeometryMath.CreateBoundingBox(GetVertexSource(renderer), world);
    }

    public override void Draw(SharpRenderer renderer) => renderer.DrawPyramid(world, dyna.isSelected, 1f);
}

public sealed class DynaPointerRenderAdapter : RenderableDynaRenderAdapter
{
    private readonly DynaPointer pointer;

    public DynaPointerRenderAdapter(DynaPointer pointer, IArchiveContext archiveContext = null)
        : base(pointer, archiveContext)
    {
        this.pointer = pointer;
    }

    protected internal override List<Vector3> GetVertexSource(SharpRenderer renderer) => renderer?.pyramidVertices;
    protected internal override List<Triangle> GetTriangleSource(SharpRenderer renderer) => renderer?.pyramidTriangles;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        world = Matrix.RotationYawPitchRoll(
                MathUtil.DegreesToRadians(pointer.Yaw),
                MathUtil.DegreesToRadians(pointer.Pitch),
                MathUtil.DegreesToRadians(pointer.Roll))
            * Matrix.Translation(pointer.PositionX, pointer.PositionY, pointer.PositionZ);
        boundingBox = RenderGeometryMath.CreateBoundingBox(GetVertexSource(renderer), world);
    }

    public override void Draw(SharpRenderer renderer) => renderer.DrawPyramid(world, dyna.isSelected, 1f);
}

public sealed class DynaEffectLightRenderAdapter : RenderableDynaRenderAdapter
{
    private readonly DynaEffectLight light;

    public DynaEffectLightRenderAdapter(DynaEffectLight light, IArchiveContext archiveContext = null)
        : base(light, archiveContext)
    {
        this.light = light;
    }

    public override bool IsWidget => true;
    protected internal override List<Vector3> GetVertexSource(SharpRenderer renderer) => renderer?.sphereVertices;
    protected internal override List<Triangle> GetTriangleSource(SharpRenderer renderer) => renderer?.sphereTriangles;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        world = Matrix.Scaling(light.Radius * 2f) * Matrix.Translation(light.PositionX, light.PositionY, light.PositionZ);
        boundingBox = RenderGeometryMath.CreateBoundingBox(GetVertexSource(renderer), world);
    }

    public override void Draw(SharpRenderer renderer) => renderer.DrawSphere(world, light.isSelected, renderer.trigColor);
}

public sealed class DynaScreenWarpRenderAdapter : RenderableDynaRenderAdapter
{
    private readonly DynaEffectScreenWarp screenWarp;
    private BoundingSphere boundingSphere;

    public DynaScreenWarpRenderAdapter(DynaEffectScreenWarp screenWarp, IArchiveContext archiveContext = null)
        : base(screenWarp, archiveContext)
    {
        this.screenWarp = screenWarp;
    }

    public override bool IsWidget => true;
    protected internal override List<Vector3> GetVertexSource(SharpRenderer renderer) => renderer?.sphereVertices;
    protected internal override List<Triangle> GetTriangleSource(SharpRenderer renderer) => renderer?.sphereTriangles;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        Vector3 position = new Vector3(screenWarp.PositionX, screenWarp.PositionY, screenWarp.PositionZ);
        world = Matrix.Scaling(screenWarp.Radius * 2f) * Matrix.Translation(position);
        boundingSphere = new BoundingSphere(position, screenWarp.Radius);
        boundingBox = BoundingBox.FromSphere(boundingSphere);
    }

    public override void Draw(SharpRenderer renderer) => renderer.DrawSphere(boundingSphere, screenWarp.isSelected, renderer.trigColor);
}

public sealed class DynaRumbleSphereRenderAdapter : RenderableDynaRenderAdapter
{
    private readonly DynaEffectRumbleSphere rumble;
    private BoundingSphere boundingSphere;

    public DynaRumbleSphereRenderAdapter(DynaEffectRumbleSphere rumble, IArchiveContext archiveContext = null)
        : base(rumble, archiveContext)
    {
        this.rumble = rumble;
    }

    protected internal override List<Vector3> GetVertexSource(SharpRenderer renderer) => renderer?.sphereVertices;
    protected internal override List<Triangle> GetTriangleSource(SharpRenderer renderer) => renderer?.sphereTriangles;

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        Vector3 position = new Vector3(rumble.PositionX, rumble.PositionY, rumble.PositionZ);
        world = Matrix.Scaling(rumble.Radius * 2f) * Matrix.Translation(position);
        boundingSphere = new BoundingSphere(position, rumble.Radius);
        boundingBox = BoundingBox.FromSphere(boundingSphere);
    }

    public override void Draw(SharpRenderer renderer) => renderer.DrawSphere(boundingSphere, rumble.isSelected, renderer.trigColor);
}

public sealed class DynaLightningRenderAdapter : RenderableDynaRenderAdapter
{
    private readonly DynaEffectLightning lightning;
    private Matrix world2 = Matrix.Identity;

    public DynaLightningRenderAdapter(DynaEffectLightning lightning, IArchiveContext archiveContext = null)
        : base(lightning, archiveContext)
    {
        this.lightning = lightning;
    }

    protected internal override List<Vector3> GetVertexSource(SharpRenderer renderer) =>
        lightning.SimpleObject1 == 0 ? renderer?.cubeVertices : new List<Vector3>();

    protected internal override List<Triangle> GetTriangleSource(SharpRenderer renderer) =>
        lightning.SimpleObject1 == 0 ? renderer?.cubeTriangles : new List<Triangle>();

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        world2 = Matrix.Translation(lightning.PositionEndX, lightning.PositionEndY, lightning.PositionEndZ);
        base.CalculateTransformation(renderer);
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        (lightning.SimpleObject1 == 0) && base.ShouldDraw(renderer);

    public override void Draw(SharpRenderer renderer)
    {
        if (lightning.SimpleObject1 == 0)
            renderer.DrawCube(world, lightning.isSelected);
        if (lightning.isSelected && lightning.SimpleObject2 == 0)
            renderer.DrawCube(world2, true);
    }
}

public sealed class DynaRingRenderAdapter : DynaRotatableCubeRenderAdapter
{
    private readonly DynaGObjectRing ring;
    private EntityAsset driver;
    private AssetRenderer cachedDriverRenderer;
    private int cachedDriverRendererVersion = -1;
    private EntityAsset cachedDriverAsset;
    private EntityRenderAdapter cachedDriverAdapter;

    public DynaRingRenderAdapter(DynaGObjectRing ring, IArchiveContext archiveContext = null)
        : base(ring, archiveContext)
    {
        this.ring = ring;
    }

    protected internal override List<Vector3> GetVertexSource(SharpRenderer renderer)
    {
        var model = renderer?.Assets?.GetModelFromRenderingDictionary(DynaGObjectRingControl.RingModelAssetID);
        return model?.vertexListG ?? renderer?.cubeVertices;
    }

    protected internal override List<Triangle> GetTriangleSource(SharpRenderer renderer)
    {
        var model = renderer?.Assets?.GetModelFromRenderingDictionary(DynaGObjectRingControl.RingModelAssetID);
        return model?.triangleList ?? renderer?.cubeTriangles;
    }

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        var modelAdapter = renderer?.Assets?.GetModelAdapter(DynaGObjectRingControl.RingModelAssetID);
        world = (modelAdapter != null ? modelAdapter.TransformMatrix : Matrix.Identity)
            * Matrix.Scaling(ring.ScaleX, ring.ScaleY, ring.ScaleZ)
            * Matrix.RotationYawPitchRoll(
                MathUtil.DegreesToRadians(ring.Yaw),
                MathUtil.DegreesToRadians(ring.Pitch),
                MathUtil.DegreesToRadians(ring.Roll))
            * Matrix.Translation(ring.PositionX, ring.PositionY, ring.PositionZ);

        boundingBox = RenderGeometryMath.CreateBoundingBox(GetVertexSource(renderer), world);
        ResetMovementPreview();
    }

    public override bool ShouldDraw(SharpRenderer renderer)
    {
        if (ring.isSelected)
            return true;
        if (ring.isInvisible)
            return false;
        if (renderer?.Visibility?.IsHidden(ring.Type) ?? false)
            return false;
        if ((renderer?.SceneState?.RenderBasedOnLodt ?? false) &&
            GetDistanceFrom(renderer.Camera.Position) > renderer.SceneState.GetMaxDistance(DynaGObjectRingControl.RingModelAssetID))
            return false;

        return renderer.frustum.Intersects(ref boundingBox);
    }

    public override void Draw(SharpRenderer renderer)
    {
        var drawWorld = LocalWorld(renderer);
        var modelAdapter = renderer?.Assets?.GetModelAdapter(DynaGObjectRingControl.RingModelAssetID);
        if (modelAdapter != null)
            modelAdapter.Draw(renderer, drawWorld, Vector4.One, Vector3.Zero, ring.isSelected);
        else
            renderer.DrawCube(drawWorld, ring.isSelected);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer)
    {
        var modelAdapter = renderer?.Assets?.GetModelAdapter(DynaGObjectRingControl.RingModelAssetID);
        return modelAdapter == null || modelAdapter.SpecialBlendMode(renderer);
    }

    public override void ResetMovementPreview()
    {
        var context = archiveContext ?? AssetServices.ArchiveContext;
        driver = ring.DriverPlatform != 0 &&
            (context?.TryGetAsset<EntityAsset>(ring.DriverPlatform, out var entity) ?? false)
            ? entity
            : null;
        cachedDriverAsset = null;
        cachedDriverRenderer = null;
        cachedDriverRendererVersion = -1;
        cachedDriverAdapter = null;
    }

    private EntityRenderAdapter ResolveDriverAdapter(SharpRenderer renderer)
    {
        if (driver == null)
            return null;

        var activeAssetRenderer = renderer?.Assets;
        if (activeAssetRenderer == null)
            return null;

        int version = activeAssetRenderer.RenderAdaptersVersion;
        if (ReferenceEquals(cachedDriverAsset, driver) &&
            ReferenceEquals(cachedDriverRenderer, activeAssetRenderer) &&
            cachedDriverRendererVersion == version)
        {
            return cachedDriverAdapter;
        }

        cachedDriverAdapter = activeAssetRenderer.TryGetRenderAdapter(driver.assetID, out var adapter) &&
            adapter is EntityRenderAdapter entityAdapter
            ? entityAdapter
            : null;
        cachedDriverAsset = driver;
        cachedDriverRenderer = activeAssetRenderer;
        cachedDriverRendererVersion = version;
        return cachedDriverAdapter;
    }

    internal Matrix LocalWorld(SharpRenderer renderer)
    {
        if (EntityRenderAdapter.MovementPreview && ResolveDriverAdapter(renderer) is EntityRenderAdapter driverAdapter)
        {
            Vector3 pos = new Vector3(ring.PositionX, ring.PositionY, ring.PositionZ);
            return Matrix.Scaling(ring.ScaleX, ring.ScaleY, ring.ScaleZ)
                * Matrix.RotationYawPitchRoll(
                    MathUtil.DegreesToRadians(ring.Yaw),
                    MathUtil.DegreesToRadians(ring.Pitch),
                    MathUtil.DegreesToRadians(ring.Roll))
                * Matrix.Translation(pos - new Vector3(driver.PositionX, driver.PositionY, driver.PositionZ))
                * driverAdapter.PlatLocalRotation()
                * Matrix.Translation(Vector3.TransformCoordinate(Vector3.Zero, driverAdapter.LocalWorld(renderer)));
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

        modelAssetId = DynaGObjectRingControl.RingModelAssetID;
        assetName = ring.assetName;
        exportWorld = world;
        return true;
    }
}

public sealed class DynaInPickupRenderAdapter : RenderableDynaRenderAdapter
{
    private readonly DynaGObjectInPickup inPickup;

    public DynaInPickupRenderAdapter(DynaGObjectInPickup inPickup, IArchiveContext archiveContext = null)
        : base(inPickup, archiveContext)
    {
        this.inPickup = inPickup;
    }

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        world = Matrix.Translation(inPickup.PositionX, inPickup.PositionY, inPickup.PositionZ);
        var model = AssetTPIK.tpikEntries.TryGetValue(inPickup.PickupHash, out var tpikEntry)
            ? renderer?.Assets?.GetModelFromRenderingDictionary(tpikEntry.Model)
            : null;
        boundingBox = RenderGeometryMath.CreateBoundingBox(model?.vertexListG ?? renderer?.cubeVertices, world, model != null ? 1f : 0.5f);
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
            if (AssetTPIK.tpikEntries.TryGetValue(inPickup.PickupHash, out var tpikEntry))
            {
                if (GetDistanceFrom(renderer.Camera.Position) > renderer.SceneState.GetMaxDistance(tpikEntry.Model))
                    return false;
            }
            else if (GetDistanceFrom(renderer.Camera.Position) > SharpRenderer.DefaultLODTDistance)
            {
                return false;
            }
        }

        return renderer.frustum.Intersects(ref boundingBox);
    }

    public override void Draw(SharpRenderer renderer)
    {
        bool drew = false;
        if (AssetTPIK.tpikEntries.TryGetValue(inPickup.PickupHash, out var tpikEntry))
        {
            var modelAdapter = renderer?.Assets?.GetModelAdapter(tpikEntry.Model);
            if (modelAdapter != null)
            {
                modelAdapter.Draw(renderer, world, Vector4.One, Vector3.Zero, inPickup.isSelected);
                drew = true;
            }
            var pulseAdapter = renderer?.Assets?.GetModelAdapter(tpikEntry.PulseModel);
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
            var modelAdapter = tpikEntry.Model != 0 ? renderer?.Assets?.GetModelAdapter(tpikEntry.Model) : null;
            var pulseAdapter = tpikEntry.PulseModel != 0 ? renderer?.Assets?.GetModelAdapter(tpikEntry.PulseModel) : null;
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

    protected internal override List<Triangle> GetTriangleSource(SharpRenderer renderer)
    {
        var model = renderer?.Assets?.GetModelFromRenderingDictionary(ModelAssetId);
        return model?.triangleList ?? renderer?.pyramidTriangles;
    }

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        world = Matrix.RotationY(MathUtil.DegreesToRadians(teleport.LaunchAngle))
            * Matrix.Translation(teleport.PositionX, teleport.PositionY, teleport.PositionZ);

        var model = renderer?.Assets?.GetModelFromRenderingDictionary(ModelAssetId);
        boundingBox = RenderGeometryMath.CreateBoundingBox(model?.vertexListG ?? renderer?.pyramidVertices, world, model == null ? 0.5f : 1f);
    }

    public override void Draw(SharpRenderer renderer)
    {
        var modelAdapter = renderer?.Assets?.GetModelAdapter(ModelAssetId);
        if (modelAdapter != null)
            modelAdapter.Draw(renderer, world, Vector4.One, Vector3.Zero, teleport.isSelected);
        else
            renderer.DrawPyramid(world, teleport.isSelected);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer)
    {
        var modelAdapter = renderer?.Assets?.GetModelAdapter(ModelAssetId);
        return modelAdapter == null || modelAdapter.SpecialBlendMode(renderer);
    }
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

    protected internal override List<Triangle> GetTriangleSource(SharpRenderer renderer)
    {
        var model = renderer?.Assets?.GetModelFromRenderingDictionary(freezable.Model);
        return model?.triangleList ?? renderer?.cubeTriangles;
    }

    public override void Draw(SharpRenderer renderer)
    {
        var modelAdapter = renderer?.Assets?.GetModelAdapter(freezable.Model);
        if (modelAdapter != null)
            modelAdapter.Draw(renderer, world, Vector4.One, Vector3.Zero, freezable.isSelected);
        else
            renderer.DrawCube(world, freezable.isSelected);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer)
    {
        var modelAdapter = renderer?.Assets?.GetModelAdapter(freezable.Model);
        return modelAdapter == null || modelAdapter.SpecialBlendMode(renderer);
    }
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

    protected internal override List<Triangle> GetTriangleSource(SharpRenderer renderer)
    {
        var model = renderer?.Assets?.GetModelFromRenderingDictionary(lever.Model);
        return model?.triangleList ?? renderer?.pyramidTriangles;
    }

    public override void Draw(SharpRenderer renderer)
    {
        var modelAdapter = renderer?.Assets?.GetModelAdapter(lever.Model);
        if (modelAdapter != null)
            modelAdapter.Draw(renderer, world, Vector4.One, Vector3.Zero, lever.isSelected);
        else
            renderer.DrawPyramid(world, lever.isSelected);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer)
    {
        var modelAdapter = renderer?.Assets?.GetModelAdapter(lever.Model);
        return modelAdapter == null || modelAdapter.SpecialBlendMode(renderer);
    }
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

    protected internal override List<Triangle> GetTriangleSource(SharpRenderer renderer)
    {
        var model = renderer?.Assets?.GetModelFromRenderingDictionary(springBoard.ModelID);
        return model?.triangleList ?? renderer?.pyramidTriangles;
    }

    public override void CalculateTransformation(SharpRenderer renderer)
    {
        var modelAdapter = renderer?.Assets?.GetModelAdapter(springBoard.ModelID);
        world = (modelAdapter != null ? modelAdapter.TransformMatrix : Matrix.Identity)
            * Matrix.RotationYawPitchRoll(
                MathUtil.DegreesToRadians(springBoard.Yaw),
                MathUtil.DegreesToRadians(springBoard.Pitch),
                MathUtil.DegreesToRadians(springBoard.Roll))
            * Matrix.Translation(springBoard.PositionX, springBoard.PositionY, springBoard.PositionZ);

        boundingBox = RenderGeometryMath.CreateBoundingBox(GetVertexSource(renderer), world);
    }

    public override bool ShouldDraw(SharpRenderer renderer)
    {
        if (springBoard.isSelected)
            return true;
        if (springBoard.isInvisible)
            return false;
        if (renderer?.Visibility?.IsHidden(springBoard.Type) ?? false)
            return false;
        if ((renderer?.SceneState?.RenderBasedOnLodt ?? false) &&
            GetDistanceFrom(renderer.Camera.Position) > renderer.SceneState.GetMaxDistance(springBoard.ModelID))
            return false;

        return renderer.frustum.Intersects(ref boundingBox);
    }

    public override void Draw(SharpRenderer renderer)
    {
        var modelAdapter = renderer?.Assets?.GetModelAdapter(springBoard.ModelID);
        if (modelAdapter != null)
            modelAdapter.Draw(renderer, world, Vector4.One, Vector3.Zero, springBoard.isSelected);
        else
            renderer.DrawPyramid(world, springBoard.isSelected);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer)
    {
        var modelAdapter = renderer?.Assets?.GetModelAdapter(springBoard.ModelID);
        return modelAdapter == null || modelAdapter.SpecialBlendMode(renderer);
    }
}
