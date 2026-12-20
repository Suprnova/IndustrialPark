using IndustrialPark.Assets;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace IndustrialPark.Models;

using Triangle = RenderWareFile.Triangle;

public sealed class Collis_JSPINFO : Collis_Shared
{
    private xClumpCollBSPBranchNode[] branchNodes;
    private xClumpCollBSPTriangle[] triangles;

    public Collis_JSPINFO() : base(minPolygonsForSplit: 5) { }

    public HI_Tags_BEEF01 HIJSPCollisionBuild(params Clump_0010[] clumps)
    {
        ArgumentNullException.ThrowIfNull(clumps);

        if (clumps.Length != 1 && clumps.Length != 3)
            throw new ArgumentOutOfRangeException(nameof(clumps), "Only 1 or 3 clump(s) are accepted");

        CollisionMeshValidator.ValidateClumps(clumps);

        var (vertices, geometryVertexOffsets) = InitVertices(clumps);
        ToUInt16Checked(vertices.Length, "vertexCount");

        var tris = InitTriangles(clumps, geometryVertexOffsets);
        ToUInt16Checked(tris.Item1.Length, "triangleCount");
        triangles = new xClumpCollBSPTriangle[tris.Item1.Length];

        BuildTree(vertices, tris);

        return new HI_Tags_BEEF01()
        {
            branchNodes = this.branchNodes,
            triangles = this.triangles,
        };
    }

    private void BuildTree(Vertex3[] vertices, (xClumpCollBSPTriangle[], RenderWareFile.Triangle[]) triangles)
    {
        BuildData data = new BuildData(vertices.Select(v => new SharpDX.Vector3(v.X, v.Y, v.Z)).ToArray(), triangles.Item2);
        BuildSector tree = BuildTreeGenerate(data);

        branchNodes = new xClumpCollBSPBranchNode[BuildTreeCountLeafNodes(tree) - 1];

        ushort[] triangleMap = new ushort[triangles.Item2.Length];
        for (int iTri = 0; iTri < triangles.Item2.Length; iTri++)
            triangleMap[iTri] = ToUInt16Checked(data.polygons[iTri].origIndex, "triangleMapIndex");

        int iBranch = 0;
        int numTotalPolygons = 0;

        ConvertNode(tree, triangles.Item1, triangleMap, ref iBranch, ref numTotalPolygons);

        Assert(numTotalPolygons == data.numPolygons, $"Total polygon count mismatch: expected {data.numPolygons}, got {numTotalPolygons}.");
        Assert(numTotalPolygons == this.triangles.Length, $"Output triangle count mismatch: expected {this.triangles.Length}, got {numTotalPolygons}.");
        Assert(iBranch == branchNodes.Length, $"Branch node count mismatch: expected {branchNodes.Length}, got {iBranch}.");
    }

    private ushort ConvertNode(BuildSector sector, xClumpCollBSPTriangle[] tri, ushort[] triangleMap, ref int iBranch, ref int numTotalPolygons)
    {
        if (sector.type < 0)
        {
            BuildPolySector polySector = sector as BuildPolySector;

            int last = polySector.iFirstPolygon + polySector.numPolygons;
            for (int i = polySector.iFirstPolygon; i < last; i++)
            {
                triangles[i] = tri[triangleMap[i]];
                if (i == last - 1)
                    triangles[i].flags &= ~ClumpCollBSPTriangleFlags.kCLUMPCOLL_HASNEXT;
            }

            int triIndex = numTotalPolygons;
            numTotalPolygons += polySector.numPolygons;

            return ToUInt16Checked(triIndex, nameof(triIndex));
        }
        else
        {
            BuildPlaneSector planeSector = sector as BuildPlaneSector;
            ref xClumpCollBSPBranchNode branch = ref branchNodes[iBranch];

            branch.LeftAxis = ConvertDirection(planeSector.type);
            branch.RightAxis = branch.LeftAxis;
            branch.LeftValue = planeSector.leftValue;
            branch.RightValue = planeSector.rightValue;
            branch.LeftType = (planeSector.leftSubTree.type < 0) ? ClumpCollType.Leaf : ClumpCollType.Branch;
            branch.RightType = (planeSector.rightSubTree.type < 0) ? ClumpCollType.Leaf : ClumpCollType.Branch;

            ushort currentIndex = ToUInt16Checked(iBranch++, nameof(iBranch));

            branch.LeftIndex = ConvertNode(planeSector.leftSubTree, tri, triangleMap, ref iBranch, ref numTotalPolygons);
            branch.RightIndex = ConvertNode(planeSector.rightSubTree, tri, triangleMap, ref iBranch, ref numTotalPolygons);

            return currentIndex;
        }
    }

    /// <summary>
    /// </summary>
    /// <param name="clumps"></param>
    /// <returns>A tuple containing: <para/>
    /// - An Array of <see cref="xClumpCollBSPTriangle"/> representing the triangles in <see cref="HI_Tags_BEEF01.triangles"/>.
    /// Following flags are set: <see cref="ClumpCollBSPTriangleFlags.kCLUMPCOLL_ISSOLID"/>, <see cref="ClumpCollBSPTriangleFlags.kCLUMPCOLL_ISREVERSE"/> (in tristrips),
    /// <see cref="ClumpCollBSPTriangleFlags.kCLUMPCOLL_ISVISIBLE"/> (when <see cref="AtomicFlags.Render"/> flag is set).
    /// They are also all in a big unsorted chain for now (<see cref="ClumpCollBSPTriangleFlags.kCLUMPCOLL_HASNEXT"/>). <para/>
    /// - An array of <see cref="Triangle"/> used for building the collision tree.
    /// </returns>
    private (xClumpCollBSPTriangle[], RenderWareFile.Triangle[]) InitTriangles(Clump_0010[] clumps, int[][] geometryVertexOffsets)
    {
        List<RenderWareFile.Triangle> binTris = new();
        List<xClumpCollBSPTriangle> mTriangles = new();

        xClumpCollBSPTriangle tri = new();
        tri.flags = ClumpCollBSPTriangleFlags.kCLUMPCOLL_HASNEXT;

        int atomicOffset = clumps.Sum(c => c.atomicList.Length) - 1;
        int clumpVertOffset = 0;
        for (int clumpIndex = clumps.Length - 1; clumpIndex >= 0; clumpIndex--)
        {
            Clump_0010 clump = clumps[clumpIndex];
            int[] clumpVertexOffsets = geometryVertexOffsets[clumpIndex];
            for (int atomIndex = clump.atomicList.Length - 1; atomIndex >= 0; atomIndex--)
            {
                Atomic_0014 atomic = clump.atomicList[atomIndex];
                int geometryIndex = atomic.atomicStruct.geometryIndex;
                Geometry_000F geometry = clump.geometryList.geometryList[geometryIndex];
                BinMeshPLG_050E binMeshPLG = geometry?.geometryExtension?.extensionSectionList?.OfType<BinMeshPLG_050E>().FirstOrDefault();
                if (binMeshPLG == null)
                    throw new InvalidDataException("Geometry is missing a BinMeshPLG_050E extension section.");

                int geometryVertexOffset = clumpVertexOffsets[geometryIndex];
                tri.atomIndex = ToUInt16Checked(atomicOffset--, nameof(atomicOffset));

                if ((atomic.atomicStruct.flags & AtomicFlags.Render) != 0)
                    tri.flags |= ClumpCollBSPTriangleFlags.kCLUMPCOLL_ISVISIBLE;
                else
                    tri.flags &= ~ClumpCollBSPTriangleFlags.kCLUMPCOLL_ISVISIBLE;

                if ((atomic.atomicStruct.flags & AtomicFlags.CollisionTest) != 0)
                    tri.flags |= ClumpCollBSPTriangleFlags.kCLUMPCOLL_ISSOLID;
                else
                    tri.flags &= ~ClumpCollBSPTriangleFlags.kCLUMPCOLL_ISSOLID;

                int meshVertOffset = 0;
                BinMesh[] binMeshList = binMeshPLG.binMeshList;
                if (binMeshPLG.numMeshes < 0)
                    throw new InvalidDataException($"BinMeshPLG_050E has negative numMeshes ({binMeshPLG.numMeshes}).");
                int meshCount = binMeshList != null ? Math.Min(binMeshPLG.numMeshes, binMeshList.Length) : 0;
                for (int meshIndex = 0; meshIndex < meshCount; meshIndex++)
                {
                    BinMesh mesh = binMeshList[meshIndex];
                    if (mesh.indexCount < 0)
                        throw new InvalidDataException($"BinMesh entry at index {meshIndex} has negative indexCount ({mesh.indexCount}).");
                    tri.matIndex = (short)(mesh.materialIndex);

                    bool isTristrip = (binMeshPLG.binMeshHeaderFlags & BinMeshHeaderFlags.TriangleStrip) != 0;
                    int step = isTristrip ? 1 : 3;
                    int indexCount = mesh.vertexIndices != null ? Math.Min(mesh.indexCount, mesh.vertexIndices.Length) : 0;
                    for (int vertIndex = 0; vertIndex + 2 < indexCount; vertIndex += step)
                    {
                        if (isTristrip && RenderWareModelFile.IsDegenerate(mesh.vertexIndices[vertIndex], mesh.vertexIndices[vertIndex + 1], mesh.vertexIndices[vertIndex + 2]))
                            continue;
                        tri.meshVertIndex = ToUInt16Checked(meshVertOffset + vertIndex, nameof(tri.meshVertIndex));
                        tri.rawIdx = clumpVertOffset + vertIndex;

                        binTris.Add(new RenderWareFile.Triangle()
                        {
                            materialIndex = ToUInt16Checked(mesh.materialIndex, nameof(mesh.materialIndex)),
                            vertex1 = ToUInt16Checked(mesh.vertexIndices[vertIndex] + geometryVertexOffset, "vertex1"),
                            vertex2 = ToUInt16Checked(mesh.vertexIndices[vertIndex + 1] + geometryVertexOffset, "vertex2"),
                            vertex3 = ToUInt16Checked(mesh.vertexIndices[vertIndex + 2] + geometryVertexOffset, "vertex3"),
                        });

                        if (isTristrip && (vertIndex & 1) != 0)
                            tri.flags |= ClumpCollBSPTriangleFlags.kCLUMPCOLL_ISREVERSE;
                        else
                            tri.flags &= ~ClumpCollBSPTriangleFlags.kCLUMPCOLL_ISREVERSE;
                        mTriangles.Add(tri);
                    }
                    meshVertOffset += mesh.indexCount;
                    clumpVertOffset += mesh.indexCount;
                }
            }
        }
        return (mTriangles.ToArray(), binTris.ToArray());
    }

    private (Vertex3[] vertices, int[][] geometryVertexOffsets) InitVertices(params Clump_0010[] clumps)
    {
        List<Vertex3> vertices = new();
        int[][] geometryVertexOffsets = new int[clumps.Length][];
        for (int clumpIndex = clumps.Length - 1; clumpIndex >= 0; clumpIndex--)
        {
            Geometry_000F[] geometries = clumps[clumpIndex].geometryList.geometryList;
            int[] clumpOffsets = new int[geometries.Length];
            geometryVertexOffsets[clumpIndex] = clumpOffsets;

            for (int geoIndex = geometries.Length - 1; geoIndex >= 0; geoIndex--)
            {
                clumpOffsets[geoIndex] = vertices.Count;
                vertices.AddRange(CollisionMeshValidator.ValidateGeometryVertices(geometries[geoIndex], "Clump geometry"));
            }
        }
        return (vertices.ToArray(), geometryVertexOffsets);
    }

    private ClumpAxis ConvertDirection(int axis)
    {
        return axis switch
        {
            0 => ClumpAxis.X,
            4 => ClumpAxis.Y,
            8 => ClumpAxis.Z,
            _ => ClumpAxis.Unknown
        };
    }

}