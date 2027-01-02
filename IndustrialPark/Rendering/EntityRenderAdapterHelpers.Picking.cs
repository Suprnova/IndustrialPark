using RenderWareFile;
using SharpDX;
using System.Collections.Generic;

namespace IndustrialPark.Rendering;

public static partial class EntityRenderAdapterHelpers
{
    public static float? RaycastModelOrCube(
        SharpRenderer renderer,
        Ray ray,
        uint modelId,
        Matrix world,
        ref BoundingBox boundingBox,
        bool shouldDraw,
        float fallbackScale = 0.5f) =>
        RaycastModelOrFallback(
            renderer,
            ray,
            modelId,
            world,
            ref boundingBox,
            shouldDraw,
            renderer?.cubeTriangles,
            renderer?.cubeVertices,
            fallbackScale);

    public static float? RaycastModelOrPyramid(
        SharpRenderer renderer,
        Ray ray,
        uint modelId,
        Matrix world,
        ref BoundingBox boundingBox,
        bool shouldDraw,
        float fallbackScale = 0.5f) =>
        RaycastModelOrFallback(
            renderer,
            ray,
            modelId,
            world,
            ref boundingBox,
            shouldDraw,
            renderer?.pyramidTriangles,
            renderer?.pyramidVertices,
            fallbackScale);

    internal static float? RaycastModelOrCubeAfterBoxCheck(
        SharpRenderer renderer,
        Ray ray,
        uint modelId,
        Matrix world,
        bool shouldDraw,
        float fallbackScale = 0.5f) =>
        RaycastModelOrFallbackCore(
            renderer,
            ray,
            modelId,
            world,
            shouldDraw,
            renderer?.cubeTriangles,
            renderer?.cubeVertices,
            fallbackScale);

    internal static float? RaycastModelOrPyramidAfterBoxCheck(
        SharpRenderer renderer,
        Ray ray,
        uint modelId,
        Matrix world,
        bool shouldDraw,
        float fallbackScale = 0.5f) =>
        RaycastModelOrFallbackCore(
            renderer,
            ray,
            modelId,
            world,
            shouldDraw,
            renderer?.pyramidTriangles,
            renderer?.pyramidVertices,
            fallbackScale);

    private static float? RaycastModelOrFallback(
        SharpRenderer renderer,
        Ray ray,
        uint modelId,
        Matrix world,
        ref BoundingBox boundingBox,
        bool shouldDraw,
        List<Triangle> fallbackTriangles,
        List<Vector3> fallbackVertices,
        float fallbackScale = 0.5f)
    {
        if (!shouldDraw || !ray.Intersects(ref boundingBox))
            return null;

        return RaycastModelOrFallbackCore(
            renderer,
            ray,
            modelId,
            world,
            shouldDraw: true,
            fallbackTriangles,
            fallbackVertices,
            fallbackScale);
    }

    private static float? RaycastModelOrFallbackCore(
        SharpRenderer renderer,
        Ray ray,
        uint modelId,
        Matrix world,
        bool shouldDraw,
        List<Triangle> fallbackTriangles,
        List<Vector3> fallbackVertices,
        float fallbackScale = 0.5f)
    {
        if (!shouldDraw)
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
            Matrix.Scaling(fallbackScale) * world);
    }
}
