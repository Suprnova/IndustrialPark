using SharpDX;
using System;
using System.Collections.Generic;
using IndustrialPark.Rendering;

namespace IndustrialPark.Gizmos
{
    public class ScaleGizmo(GizmoType type, IRenderContext renderContext = null) : GizmoBase(type, renderContext)
    {
        public void SetPosition(Vector3 Position, float distance, Matrix Rotation)
        {
            distance = Math.Abs(distance / 4f);

            lineTransformMatrix = Matrix.Scaling(distance * 7f / 8f);
            transformMatrix = Matrix.Scaling(distance / 4f);

            switch (Type)
            {
                case GizmoType.ScaleX:
                    lineTransformMatrix *= Matrix.RotationY(MathUtil.PiOverTwo);
                    transformMatrix *= Matrix.Translation(distance, 0f, 0f);
                    break;
                case GizmoType.ScaleY:
                    lineTransformMatrix *= Matrix.RotationX(-MathUtil.PiOverTwo);
                    transformMatrix *= Matrix.Translation(0f, distance, 0f);
                    break;
                case GizmoType.ScaleZ:
                    transformMatrix *= Matrix.Translation(0f, 0f, distance);
                    break;
                case GizmoType.ScaleAll:
                    transformMatrix = Matrix.Scaling(distance / 5f);
                    break;
            }

            lineTransformMatrix *= Rotation * Matrix.Translation(Position);
            transformMatrix *= Rotation * Matrix.Translation(Position);

            ResetBounds(Rotation);
        }

        protected override SharpMesh GetMesh(IRenderContext context) => context?.Cube;
        protected override List<Vector3> vertexList => renderContext?.CubeVertices ?? DefaultCubeVertices;
        protected override List<RenderWareFile.Triangle> triangleList => renderContext?.CubeTriangles ?? DefaultCubeTriangles;
        protected override BoundingBox LocalBoundingBox => CubeLocalBounds;
        protected override bool drawLine => Type != GizmoType.ScaleAll;
    }
}