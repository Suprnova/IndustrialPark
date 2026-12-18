using RenderWareFile;
using SharpDX;
using System.Collections.Generic;

namespace IndustrialPark;

public static partial class EntityRenderAdapterHelpers
{
    public static float? RaycastModelOrCube(
        SharpRenderer renderer,
        Ray ray,
        uint modelId,
        Matrix world,
        ref BoundingBox boundingBox,
        bool shouldDraw) =>
        RaycastModelOrFallback(
            renderer,
            ray,
            modelId,
            world,
            ref boundingBox,
            shouldDraw,
            renderer?.cubeTriangles,
            renderer?.cubeVertices);

    public static float? RaycastModelOrPyramid(
        SharpRenderer renderer,
        Ray ray,
        uint modelId,
        Matrix world,
        ref BoundingBox boundingBox,
        bool shouldDraw) =>
        RaycastModelOrFallback(
            renderer,
            ray,
            modelId,
            world,
            ref boundingBox,
            shouldDraw,
            renderer?.pyramidTriangles,
            renderer?.pyramidVertices);

    private static float? RaycastModelOrFallback(
        SharpRenderer renderer,
        Ray ray,
        uint modelId,
        Matrix world,
        ref BoundingBox boundingBox,
        bool shouldDraw,
        List<Triangle> fallbackTriangles,
        List<Vector3> fallbackVertices)
    {
        if (!shouldDraw || !ray.Intersects(ref boundingBox))
            return null;

        var model = renderer?.Assets?.GetModelFromRenderingDictionary(modelId);
        if (model != null)
        {
            return PickingMath.RaycastTransformedAtomics(
                ray,
                world,
                model.vertexListG,
                model.triangleList,
                model.atomicBounds);
        }

        return RenderGeometryMath.TriangleIntersection(
            ray,
            fallbackTriangles,
            fallbackVertices,
            world);
    }
}
