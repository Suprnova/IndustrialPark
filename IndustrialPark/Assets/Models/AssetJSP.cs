using HipHopFile;
using RenderWareFile;
using SharpDX;
using System.Collections.Generic;
using System.ComponentModel;

namespace IndustrialPark.Assets;

public class AssetJSP : AssetRenderWareModel, IRenderableAsset
{
    private BoundingBox boundingBox;

    public static bool dontRender = false;

    public AssetJSP(string assetName, AssetType assetType, byte[] data) : base(assetName, assetType, data) { }

    public AssetJSP(Section_AHDR AHDR) : base(AHDR) { }

    public void CalculateTransformation(SharpRenderer renderer)
    {
        if (model != null)
            boundingBox = model.ComputeBoundingBox();
    }

    public BoundingBox GetBoundingBox() => boundingBox;

    public float GetDistanceFrom(Vector3 cameraPosition) => 0;

    public bool ShouldDraw(SharpRenderer renderer)
    {
        if (isSelected)
            return true;
        if (dontRender)
            return false;
        if (isInvisible)
            return false;

        return renderer.frustum.Intersects(ref boundingBox);
    }

    public void Draw(SharpRenderer renderer)
    {
        xJSPNodeInfo[] nodeInfos = renderer.Assets.GetFromJspNodeInfos(assetID);
        model?.RenderJsp(renderer, Matrix.Identity, isSelected, _dontDrawMeshNumber, nodeInfos);
    }

    public void DrawNode(SharpRenderer renderer, int atomicIndex, xJSPNodeInfo[] nodeInfos)
    {
        model?.RenderJsp(renderer, Matrix.Identity, isSelected, _dontDrawMeshNumber, nodeInfos, atomicIndex);
    }

    public static float? RaycastAtomics(
        Ray ray,
        ref BoundingBox wholeBounds,
        IReadOnlyList<Vector3> vertices,
        IReadOnlyList<Triangle> triangles,
        IReadOnlyList<RenderWareModelFile.AtomicBounds> atomicBounds)
    {
        if (vertices == null || triangles == null || triangles.Count == 0)
            return null;

        if (!ray.Intersects(ref wholeBounds))
            return null;

        float? smallestDistance = null;

        if (atomicBounds == null || atomicBounds.Count == 0)
        {
            for (int i = 0; i < triangles.Count; i++)
            {
                Triangle t = triangles[i];
                Vector3 v1 = vertices[t.vertex1];
                Vector3 v2 = vertices[t.vertex2];
                Vector3 v3 = vertices[t.vertex3];

                if (ray.Intersects(ref v1, ref v2, ref v3, out float distance))
                    if (!smallestDistance.HasValue || distance < smallestDistance.Value)
                        smallestDistance = distance;
            }

            return smallestDistance;
        }

        for (int a = 0; a < atomicBounds.Count; a++)
        {
            var bounds = atomicBounds[a];
            if (!bounds.HasGeometry || bounds.TriangleCount <= 0)
                continue;

            BoundingBox atomicBox = bounds.BoundingBox;
            if (!ray.Intersects(ref atomicBox, out float boxDistance))
                continue;

            if (smallestDistance.HasValue && boxDistance > smallestDistance.Value)
                continue;

            int end = bounds.TriangleStart + bounds.TriangleCount;
            if (end > triangles.Count)
                end = triangles.Count;

            for (int i = bounds.TriangleStart; i < end; i++)
            {
                Triangle t = triangles[i];
                Vector3 v1 = vertices[t.vertex1];
                Vector3 v2 = vertices[t.vertex2];
                Vector3 v3 = vertices[t.vertex3];

                if (ray.Intersects(ref v1, ref v2, ref v3, out float distance))
                    if (!smallestDistance.HasValue || distance < smallestDistance.Value)
                        smallestDistance = distance;
            }
        }

        return smallestDistance;
    }

    public float? GetIntersectionPosition(SharpRenderer renderer, Ray ray)
    {
        if (!ShouldDraw(renderer) || model == null)
            return null;

        return RaycastAtomics(ray, ref boundingBox, model.vertexListG, model.triangleList, model.atomicBounds);
    }

    [Browsable(false)]
    public bool SpecialBlendMode(SharpRenderer renderer) => false;
}