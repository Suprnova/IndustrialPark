using SharpDX;
using System.Collections.Generic;
using IndustrialPark.Rendering;

namespace IndustrialPark.Gizmos
{
    public class RotationGizmo(GizmoType type, IRenderContext renderContext = null) : GizmoBase(type, renderContext)
    {
        public void SetPosition(Vector3 Position, float distance, Matrix Rotation)
        {
            transformMatrix = Matrix.Scaling(distance / 4f, distance / 12f, distance / 4f);
            switch (Type)
            {
                case GizmoType.Pitch:
                    transformMatrix *= Matrix.RotationZ(MathUtil.PiOverTwo);
                    break;
                case GizmoType.Roll:
                    transformMatrix *= Matrix.RotationX(MathUtil.PiOverTwo);
                    break;
            }
            transformMatrix *= Rotation * Matrix.Translation(Position);

            ResetBounds(Rotation);
        }

        protected override SharpMesh GetMesh(IRenderContext context) => context?.Torus;
        protected override List<RenderWareFile.Triangle> triangleList => renderContext?.TorusTriangles ?? DefaultTorusTriangles;
        protected override List<Vector3> vertexList => renderContext?.TorusVertices ?? DefaultTorusVertices;
        protected override BoundingBox LocalBoundingBox => TorusLocalBounds;
        protected override bool drawLine => false;
    }
}