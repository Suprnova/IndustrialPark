using IndustrialPark.Assets;
using RenderWareFile;
using SharpDX;
using System.Collections.Generic;

namespace IndustrialPark;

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
        world = EntityRenderAdapterHelpers.ComputeEntityWorld(
            renderer,
            DynaGObjectRingControl.RingModelAssetID,
            new Vector3(ring.ScaleX, ring.ScaleY, ring.ScaleZ),
            MathUtil.DegreesToRadians(ring.Yaw),
            MathUtil.DegreesToRadians(ring.Pitch),
            MathUtil.DegreesToRadians(ring.Roll),
            new Vector3(ring.PositionX, ring.PositionY, ring.PositionZ));

        boundingBox = RenderGeometryMath.CreateBoundingBox(GetVertexSource(renderer), world);
        ResetMovementPreview();
    }

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawEntity(
            renderer,
            ring.isSelected,
            ring.isInvisible,
            renderer?.Visibility?.IsHidden(ring.Type) ?? false,
            movementPreview: false,
            DynaGObjectRingControl.RingModelAssetID,
            GetDistanceFrom,
            ref boundingBox);

    public override void Draw(SharpRenderer renderer)
    {
        var drawWorld = LocalWorld(renderer);
        var modelAdapter = renderer?.Assets?.GetModelAdapter(DynaGObjectRingControl.RingModelAssetID);
        if (modelAdapter != null)
            modelAdapter.Draw(renderer, drawWorld, Vector4.One, Vector3.Zero, ring.isSelected);
        else
            renderer.DrawCube(drawWorld, ring.isSelected);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer) =>
        EntityRenderAdapterHelpers.HasSpecialBlendMode(renderer, DynaGObjectRingControl.RingModelAssetID);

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

        boundingBox = EntityRenderAdapterHelpers.CreateEntityBoundingBox(renderer, ModelAssetId, world, renderer?.pyramidVertices, fallbackScale: 0.5f);
    }

    public override void Draw(SharpRenderer renderer)
    {
        var modelAdapter = renderer?.Assets?.GetModelAdapter(ModelAssetId);
        if (modelAdapter != null)
            modelAdapter.Draw(renderer, world, Vector4.One, Vector3.Zero, teleport.isSelected);
        else
            renderer.DrawPyramid(world, teleport.isSelected);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer) =>
        EntityRenderAdapterHelpers.HasSpecialBlendMode(renderer, ModelAssetId);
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

    public override bool SpecialBlendMode(SharpRenderer renderer) =>
        EntityRenderAdapterHelpers.HasSpecialBlendMode(renderer, freezable.Model);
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

    public override bool SpecialBlendMode(SharpRenderer renderer) =>
        EntityRenderAdapterHelpers.HasSpecialBlendMode(renderer, lever.Model);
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

    public override bool ShouldDraw(SharpRenderer renderer) =>
        ShouldDrawEntity(
            renderer,
            springBoard.isSelected,
            springBoard.isInvisible,
            renderer?.Visibility?.IsHidden(springBoard.Type) ?? false,
            movementPreview: false,
            springBoard.ModelID,
            GetDistanceFrom,
            ref boundingBox);

    public override void Draw(SharpRenderer renderer)
    {
        var modelAdapter = renderer?.Assets?.GetModelAdapter(springBoard.ModelID);
        if (modelAdapter != null)
            modelAdapter.Draw(renderer, world, Vector4.One, Vector3.Zero, springBoard.isSelected);
        else
            renderer.DrawPyramid(world, springBoard.isSelected);
    }

    public override bool SpecialBlendMode(SharpRenderer renderer) =>
        EntityRenderAdapterHelpers.HasSpecialBlendMode(renderer, springBoard.ModelID);
}
