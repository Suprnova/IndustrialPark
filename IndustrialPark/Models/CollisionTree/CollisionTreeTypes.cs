using RenderWareFile;
using SharpDX;
using System;
using System.IO;
using System.Runtime.CompilerServices;

namespace IndustrialPark.Models.CollisionTree;

public enum CollTreeVersion
{
    NONE,
    COLLTREE_31,
    COLLTREE_36,
    COLLTREE_36_SORTTRIANGLES
}

public abstract partial class Collis_Shared
{
    protected internal sealed class VisitStampCounter
    {
        public int value;
    }

    protected internal class BuildSector
    {
        public int type;

        public BuildSector(int type)
        {
            this.type = type;
        }
    }

    protected internal class BuildPolySector : BuildSector
    {
        public ushort numPolygons;
        public ushort iFirstPolygon;

        public BuildPolySector(ushort numPolygons, ushort iFirstPolygon) : base(-1)
        {
            this.numPolygons = numPolygons;
            this.iFirstPolygon = iFirstPolygon;
        }
    }

    protected internal class BuildPlaneSector : BuildSector
    {
        public BuildSector leftSubTree;
        public BuildSector rightSubTree;
        public float leftValue;
        public float rightValue;

        public BuildPlaneSector(int type, float left, float right) : base(type)
        {
            leftValue = left;
            rightValue = right;
        }
    }

    protected internal class BuildData
    {
        public int numVertices;
        public BuildVertex[] vertices;
        public BuildPoly[] polygons;

        public int bspDepth;
        public BoundingBox bbox;
        public int numPolygons;
        public int polygonOffset;

        public int numSortVerts;
        public int[] sortVertIndices;
        public float[] sortCoords;
        public VisitStampCounter visitStampCounter = new VisitStampCounter();

        public BuildData() { }

        public BuildData(Vector3[] vertices, RenderWareFile.Triangle[] polygons)
        {
            ArgumentNullException.ThrowIfNull(vertices);
            ArgumentNullException.ThrowIfNull(polygons);

            if (vertices.Length == 0)
                throw new InvalidDataException("Collision mesh must contain at least one vertex.");

            CollisionMeshValidator.ValidateTriangleIndices(polygons, vertices.Length);

            numVertices = vertices.Length;
            this.vertices = new BuildVertex[numVertices];
            for (int i = 0; i < numVertices; i++)
            {
                this.vertices[i].pos = vertices[i];
            }
            this.polygons = new BuildPoly[polygons.Length];
            for (int i = 0; i < polygons.Length; i++)
            {
                this.polygons[i] = new BuildPoly() { poly = polygons[i], origIndex = i };
            }
            bspDepth = 0;
            bbox = BoundingBox.FromPoints(vertices);
            numPolygons = polygons.Length;
            polygonOffset = 0;
            sortVertIndices = new int[numVertices];
            sortCoords = new float[numVertices];
        }

        public BuildData(Vertex3[] vertices, RenderWareFile.Triangle[] polygons)
        {
            ArgumentNullException.ThrowIfNull(vertices);
            ArgumentNullException.ThrowIfNull(polygons);

            if (vertices.Length == 0)
                throw new InvalidDataException("Collision mesh must contain at least one vertex.");

            CollisionMeshValidator.ValidateTriangleIndices(polygons, vertices.Length);

            numVertices = vertices.Length;
            this.vertices = new BuildVertex[numVertices];
            Vector3 min = new Vector3(float.MaxValue);
            Vector3 max = new Vector3(float.MinValue);
            for (int i = 0; i < numVertices; i++)
            {
                Vertex3 v = vertices[i];
                Vector3 pos = new Vector3(v.X, v.Y, v.Z);
                this.vertices[i].pos = pos;
                Vector3.Min(ref min, ref pos, out min);
                Vector3.Max(ref max, ref pos, out max);
            }
            this.polygons = new BuildPoly[polygons.Length];
            for (int i = 0; i < polygons.Length; i++)
            {
                this.polygons[i] = new BuildPoly() { poly = polygons[i], origIndex = i };
            }
            bspDepth = 0;
            bbox = new BoundingBox(min, max);
            numPolygons = polygons.Length;
            polygonOffset = 0;
            sortVertIndices = new int[numVertices];
            sortCoords = new float[numVertices];
        }

        public BuildData Clone()
        {
            return (BuildData)MemberwiseClone();
        }
    }

    protected internal struct BuildVertex
    {
        public Vector3 pos;
        public int flags;
        public int visitStamp;
    }

    protected internal struct BuildPoly
    {
        public RenderWareFile.Triangle poly;
        public int flags;
        public int origIndex;
    }

    protected internal struct ClipStats
    {
        public int nLeft;
        public int nRight;
        public float leftValue;
        public float rightValue;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static float GetCoord(Vector3 v, int size)
    {
        return size switch
        {
            0 => v.X,
            4 => v.Y,
            8 => v.Z,
            _ => v[size / 4],
        };
    }

    internal static void SetCoord(ref Vector3 v, int size, float value)
    {
        v[size / 4] = value;
    }
}
