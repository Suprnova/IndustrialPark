using SharpDX;
using System;
using System.Collections.Generic;

namespace IndustrialPark.Gizmos
{
    public enum GizmoType
    {
        X,
        Y,
        Z,
        Yaw,
        Pitch,
        Roll,
        ScaleX,
        ScaleY,
        ScaleZ,
        ScaleAll,

        MinX,
        MinY,
        MinZ,
    }

    public enum GizmoMode
    {
        None,
        Cycle,
        Position,
        Rotation,
        Scale,
        PositionLocal
    }

    public abstract class GizmoBase
    {
        public static bool UseCones = true;
        public static SharpDX.Direct3D11.Buffer VertexBuffer;

        private static readonly ShapeGeometry DefaultConeShape = WidgetShapes.Cone();
        private static readonly ShapeGeometry DefaultPyramidShape = WidgetShapes.Pyramid();
        private static readonly ShapeGeometry DefaultTorusShape = WidgetShapes.Torus();
        private static readonly ShapeGeometry DefaultCubeShape = WidgetShapes.Box();

        protected static readonly BoundingBox ConeLocalBounds = BoundingBox.FromPoints(DefaultConeShape.Vertices.ToArray());
        protected static readonly BoundingBox PyramidLocalBounds = BoundingBox.FromPoints(DefaultPyramidShape.Vertices.ToArray());
        protected static readonly BoundingBox TorusLocalBounds = BoundingBox.FromPoints(DefaultTorusShape.Vertices.ToArray());
        protected static readonly BoundingBox CubeLocalBounds = BoundingBox.FromPoints(DefaultCubeShape.Vertices.ToArray());

        protected static List<Vector3> DefaultTorusVertices => DefaultTorusShape.Vertices;
        protected static List<RenderWareFile.Triangle> DefaultTorusTriangles => DefaultTorusShape.Triangles;
        protected static List<Vector3> DefaultCubeVertices => DefaultCubeShape.Vertices;
        protected static List<RenderWareFile.Triangle> DefaultCubeTriangles => DefaultCubeShape.Triangles;

        protected readonly IRenderContext renderContext;
        public GizmoType Type { get; protected set; }
        public bool isSelected;
        protected Matrix transformMatrix = Matrix.Identity;
        protected Matrix lineTransformMatrix = Matrix.Identity;

        public GizmoBase(GizmoType type, IRenderContext renderContext = null)
        {
            this.Type = type;
            this.renderContext = renderContext;

            switch (type)
            {
                case GizmoType.X:
                case GizmoType.Yaw:
                case GizmoType.ScaleX:
                    renderData.Color = new Vector4(1f, 0f, 0f, 0.4f);
                    break;
                case GizmoType.Y:
                case GizmoType.Pitch:
                case GizmoType.ScaleY:
                    renderData.Color = new Vector4(0f, 1f, 0f, 0.4f);
                    break;
                case GizmoType.Z:
                case GizmoType.Roll:
                case GizmoType.ScaleZ:
                    renderData.Color = new Vector4(0f, 0f, 1f, 0.4f);
                    break;
                case GizmoType.ScaleAll:
                    renderData.Color = new Vector4(0.7f, 0.7f, 0.7f, 0.4f);
                    break;
                case GizmoType.MinX:
                    renderData.Color = new Vector4(0f, 1f, 1f, 0.4f);
                    break;
                case GizmoType.MinY:
                    renderData.Color = new Vector4(1f, 0f, 1f, 0.4f);
                    break;
                case GizmoType.MinZ:
                    renderData.Color = new Vector4(1f, 1f, 0f, 0.4f);
                    break;
            }
            isSelected = false;
        }

        public Vector3 AxisVector => Type switch
        {
            GizmoType.X or GizmoType.MinX or GizmoType.ScaleX or GizmoType.Pitch => Vector3.UnitX,
            GizmoType.Y or GizmoType.MinY or GizmoType.ScaleY or GizmoType.Yaw => Vector3.UnitY,
            GizmoType.Z or GizmoType.MinZ or GizmoType.ScaleZ or GizmoType.Roll => Vector3.UnitZ,
            _ => throw new ArgumentException(),
        };

        public Vector3 Position { get; protected set; }

        public Matrix Rotation { get; protected set; }

        protected void ResetBounds(Matrix rotation)
        {
            Position = Vector3.TransformCoordinate(Vector3.Zero, transformMatrix);
            Rotation = rotation;
        }

        public virtual SharpMesh Mesh => GetMesh(renderContext);
        protected virtual SharpMesh GetMesh(IRenderContext context) => UseCones ? context?.Cone : context?.Pyramid;
        protected virtual List<Vector3> vertexList => UseCones
            ? (renderContext?.ConeVertices ?? DefaultConeShape.Vertices)
            : (renderContext?.PyramidVertices ?? DefaultPyramidShape.Vertices);
        protected virtual List<RenderWareFile.Triangle> triangleList => UseCones
            ? (renderContext?.ConeTriangles ?? DefaultConeShape.Triangles)
            : (renderContext?.PyramidTriangles ?? DefaultPyramidShape.Triangles);
        protected virtual BoundingBox LocalBoundingBox => UseCones ? ConeLocalBounds : PyramidLocalBounds;

        protected virtual bool drawLine => true;
        public bool HasLine => drawLine;

        protected RenderData.DefaultRenderData renderData;

        public void DrawMesh(SharpRenderer renderer, bool isMoving)
        {
            renderData.worldViewProjection = transformMatrix * renderer.viewProjection;
            renderData.Color.W = isMoving ? 0.18f : 0.4f;

            renderer.basicBuffer.UpdateValue(renderData);
            var mesh = GetMesh(renderContext ?? renderer);
            mesh?.Draw(renderer.device);
        }

        public void DrawAxisLine(SharpRenderer renderer, bool isMoving)
        {
            renderData.worldViewProjection = lineTransformMatrix * renderer.viewProjection;
            renderData.Color.W = isMoving ? 0.18f : 0.4f;

            renderer.basicBuffer.UpdateValue(renderData);
            renderer.device.DeviceContext.Draw(2, 0);
        }

        public float? IntersectsWith(Ray ray)
        {
            if (!TryTransformRayToLocal(ray, transformMatrix, out Ray localRay))
                return null;

            BoundingBox localBounds = LocalBoundingBox;
            if (!localRay.Intersects(ref localBounds))
                return null;

            var verts = vertexList;
            var tris = triangleList;
            float? smallestLocalDistance = null;

            for (int i = 0; i < tris.Count; i++)
            {
                var t = tris[i];
                Vector3 v1 = verts[t.vertex1];
                Vector3 v2 = verts[t.vertex2];
                Vector3 v3 = verts[t.vertex3];
                if (localRay.Intersects(ref v1, ref v2, ref v3, out float localDistance))
                {
                    if (smallestLocalDistance == null || localDistance < smallestLocalDistance.Value)
                        smallestLocalDistance = localDistance;
                }
            }

            if (smallestLocalDistance == null)
                return null;

            Vector3 localHitPoint = localRay.Position + localRay.Direction * smallestLocalDistance.Value;
            Vector3 worldHitPoint = Vector3.TransformCoordinate(localHitPoint, transformMatrix);
            return Vector3.Distance(ray.Position, worldHitPoint);
        }

        private static bool TryTransformRayToLocal(Ray worldRay, Matrix worldTransform, out Ray localRay)
        {
            float determinant = worldTransform.Determinant();
            if (!float.IsFinite(determinant) || MathF.Abs(determinant) <= 1e-24f)
            {
                localRay = default;
                return false;
            }

            Matrix.Invert(ref worldTransform, out Matrix inverseTransform);
            if (!float.IsFinite(inverseTransform.M11) || !float.IsFinite(inverseTransform.M22) ||
                !float.IsFinite(inverseTransform.M33) || !float.IsFinite(inverseTransform.M44))
            {
                localRay = default;
                return false;
            }

            Vector3 localOrigin = Vector3.TransformCoordinate(worldRay.Position, inverseTransform);
            Vector3 localDirection = Vector3.TransformNormal(worldRay.Direction, inverseTransform);
            float dirLengthSquared = localDirection.LengthSquared();
            if (!float.IsFinite(dirLengthSquared) || dirLengthSquared <= 1e-24f)
            {
                localRay = default;
                return false;
            }

            localDirection /= MathF.Sqrt(dirLengthSquared);
            localRay = new Ray(localOrigin, localDirection);
            return true;
        }

        public float GetDistance(Vector3 other) => Vector3.Distance(Position, other);
    }
}