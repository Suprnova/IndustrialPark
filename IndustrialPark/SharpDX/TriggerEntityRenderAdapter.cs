using IndustrialPark.Assets;
using SharpDX;
using System.Collections.Generic;

namespace IndustrialPark;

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
