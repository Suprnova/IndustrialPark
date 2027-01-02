using IndustrialPark.Assets;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.IO;
using IndustrialPark.Rendering;

namespace IndustrialPark.Models.CollisionTree;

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
        BuildData data = new BuildData(vertices, triangles.Item2);
        BuildSector tree = BuildTreeGenerate(data);

        branchNodes = new xClumpCollBSPBranchNode[BuildTreeCountLeafNodes(tree) - 1];

        int iBranch = 0;
        int numTotalPolygons = 0;

        ConvertNode(tree, triangles.Item1, data.polygons, ref iBranch, ref numTotalPolygons);

        Assert(numTotalPolygons == data.numPolygons, $"Total polygon count mismatch: expected {data.numPolygons}, got {numTotalPolygons}.");
        Assert(numTotalPolygons == this.triangles.Length, $"Output triangle count mismatch: expected {this.triangles.Length}, got {numTotalPolygons}.");
        Assert(iBranch == branchNodes.Length, $"Branch node count mismatch: expected {branchNodes.Length}, got {iBranch}.");
    }

    private ushort ConvertNode(BuildSector sector, xClumpCollBSPTriangle[] tri, BuildPoly[] polygons, ref int iBranch, ref int numTotalPolygons)
    {
        if (sector.type < 0)
        {
            BuildPolySector polySector = sector as BuildPolySector;

            int last = polySector.iFirstPolygon + polySector.numPolygons;
            for (int i = polySector.iFirstPolygon; i < last; i++)
            {
                triangles[i] = tri[ToUInt16Checked(polygons[i].origIndex, "triangleMapIndex")];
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

            branch.LeftIndex = ConvertNode(planeSector.leftSubTree, tri, polygons, ref iBranch, ref numTotalPolygons);
            branch.RightIndex = ConvertNode(planeSector.rightSubTree, tri, polygons, ref iBranch, ref numTotalPolygons);

            return currentIndex;
        }
    }

    private static BinMeshPLG_050E FindBinMeshPLG(Geometry_000F geometry)
    {
        RWSection[] sections = geometry?.geometryExtension?.extensionSectionList;
        if (sections == null)
            return null;

        for (int i = 0; i < sections.Length; i++)
        {
            if (sections[i] is BinMeshPLG_050E binMesh)
                return binMesh;
        }

        return null;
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
        int totalAtomics = 0;
        int totalTriangles = 0;
        for (int clumpIndex = clumps.Length - 1; clumpIndex >= 0; clumpIndex--)
        {
            Clump_0010 clump = clumps[clumpIndex];
            totalAtomics += clump.atomicList.Length;
            for (int atomIndex = clump.atomicList.Length - 1; atomIndex >= 0; atomIndex--)
            {
                Atomic_0014 atomic = clump.atomicList[atomIndex];
                Geometry_000F geometry = clump.geometryList.geometryList[atomic.atomicStruct.geometryIndex];
                BinMeshPLG_050E binMeshPLG = FindBinMeshPLG(geometry);
                if (binMeshPLG == null)
                    throw new InvalidDataException("Geometry is missing a BinMeshPLG_050E extension section.");

                if (binMeshPLG.numMeshes < 0)
                    throw new InvalidDataException($"BinMeshPLG_050E has negative numMeshes ({binMeshPLG.numMeshes}).");

                BinMesh[] binMeshList = binMeshPLG.binMeshList;
                int meshCount = binMeshList != null ? Math.Min(binMeshPLG.numMeshes, binMeshList.Length) : 0;
                bool isTristrip = (binMeshPLG.binMeshHeaderFlags & BinMeshHeaderFlags.TriangleStrip) != 0;
                for (int meshIndex = 0; meshIndex < meshCount; meshIndex++)
                {
                    BinMesh mesh = binMeshList[meshIndex];
                    if (mesh.indexCount < 0)
                        throw new InvalidDataException($"BinMesh entry at index {meshIndex} has negative indexCount ({mesh.indexCount}).");

                    int indexCount = mesh.vertexIndices != null ? Math.Min(mesh.indexCount, mesh.vertexIndices.Length) : 0;
                    if (!isTristrip)
                    {
                        totalTriangles += indexCount / 3;
                    }
                    else
                    {
                        int[] indices = mesh.vertexIndices;
                        for (int vertIndex = 0; vertIndex + 2 < indexCount; vertIndex++)
                        {
                            if (!RenderWareModelFile.IsDegenerate(indices[vertIndex], indices[vertIndex + 1], indices[vertIndex + 2]))
                                totalTriangles++;
                        }
                    }
                }
            }
        }

        RenderWareFile.Triangle[] binTris = totalTriangles == 0 ? Array.Empty<RenderWareFile.Triangle>() : new RenderWareFile.Triangle[totalTriangles];
        xClumpCollBSPTriangle[] mTriangles = totalTriangles == 0 ? Array.Empty<xClumpCollBSPTriangle>() : new xClumpCollBSPTriangle[totalTriangles];

        xClumpCollBSPTriangle tri = new();
        tri.flags = ClumpCollBSPTriangleFlags.kCLUMPCOLL_HASNEXT;

        int atomicOffset = totalAtomics - 1;
        int clumpVertOffset = 0;
        int writeIndex = 0;
        for (int clumpIndex = clumps.Length - 1; clumpIndex >= 0; clumpIndex--)
        {
            Clump_0010 clump = clumps[clumpIndex];
            int[] clumpVertexOffsets = geometryVertexOffsets[clumpIndex];
            for (int atomIndex = clump.atomicList.Length - 1; atomIndex >= 0; atomIndex--)
            {
                Atomic_0014 atomic = clump.atomicList[atomIndex];
                int geometryIndex = atomic.atomicStruct.geometryIndex;
                Geometry_000F geometry = clump.geometryList.geometryList[geometryIndex];
                BinMeshPLG_050E binMeshPLG = FindBinMeshPLG(geometry);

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
                int meshCount = binMeshList != null ? Math.Min(binMeshPLG.numMeshes, binMeshList.Length) : 0;
                bool isTristrip = (binMeshPLG.binMeshHeaderFlags & BinMeshHeaderFlags.TriangleStrip) != 0;
                int step = isTristrip ? 1 : 3;
                for (int meshIndex = 0; meshIndex < meshCount; meshIndex++)
                {
                    BinMesh mesh = binMeshList[meshIndex];
                    tri.matIndex = (short)(mesh.materialIndex);

                    int[] indices = mesh.vertexIndices;
                    int indexCount = indices != null ? Math.Min(mesh.indexCount, indices.Length) : 0;
                    for (int vertIndex = 0; vertIndex + 2 < indexCount; vertIndex += step)
                    {
                        int v1 = indices[vertIndex];
                        int v2 = indices[vertIndex + 1];
                        int v3 = indices[vertIndex + 2];
                        if (isTristrip && RenderWareModelFile.IsDegenerate(v1, v2, v3))
                            continue;
                        tri.meshVertIndex = ToUInt16Checked(meshVertOffset + vertIndex, nameof(tri.meshVertIndex));
                        tri.rawIdx = clumpVertOffset + vertIndex;

                        binTris[writeIndex] = new RenderWareFile.Triangle()
                        {
                            materialIndex = ToUInt16Checked(mesh.materialIndex, nameof(mesh.materialIndex)),
                            vertex1 = ToUInt16Checked(v1 + geometryVertexOffset, "vertex1"),
                            vertex2 = ToUInt16Checked(v2 + geometryVertexOffset, "vertex2"),
                            vertex3 = ToUInt16Checked(v3 + geometryVertexOffset, "vertex3"),
                        };

                        if (isTristrip && (vertIndex & 1) != 0)
                            tri.flags |= ClumpCollBSPTriangleFlags.kCLUMPCOLL_ISREVERSE;
                        else
                            tri.flags &= ~ClumpCollBSPTriangleFlags.kCLUMPCOLL_ISREVERSE;
                        mTriangles[writeIndex] = tri;
                        writeIndex++;
                    }
                    meshVertOffset += mesh.indexCount;
                    clumpVertOffset += mesh.indexCount;
                }
            }
        }
        return (mTriangles, binTris);
    }

    private (Vertex3[] vertices, int[][] geometryVertexOffsets) InitVertices(params Clump_0010[] clumps)
    {
        if (clumps.Length == 1 && clumps[0].geometryList.geometryList.Length == 1)
        {
            Vertex3[] singleVertices = CollisionMeshValidator.ValidateGeometryVertices(
                clumps[0].geometryList.geometryList[0],
                "Clump geometry");
            return (singleVertices, [[0]]);
        }

        int totalVertices = 0;
        for (int clumpIndex = clumps.Length - 1; clumpIndex >= 0; clumpIndex--)
        {
            Geometry_000F[] geometries = clumps[clumpIndex].geometryList.geometryList;
            for (int geoIndex = geometries.Length - 1; geoIndex >= 0; geoIndex--)
            {
                totalVertices += CollisionMeshValidator.ValidateGeometryVertices(geometries[geoIndex], "Clump geometry").Length;
            }
        }

        Vertex3[] vertices = new Vertex3[totalVertices];
        int[][] geometryVertexOffsets = new int[clumps.Length][];
        int writeOffset = 0;
        for (int clumpIndex = clumps.Length - 1; clumpIndex >= 0; clumpIndex--)
        {
            Geometry_000F[] geometries = clumps[clumpIndex].geometryList.geometryList;
            int[] clumpOffsets = new int[geometries.Length];
            geometryVertexOffsets[clumpIndex] = clumpOffsets;

            for (int geoIndex = geometries.Length - 1; geoIndex >= 0; geoIndex--)
            {
                Vertex3[] geoVerts = CollisionMeshValidator.ValidateGeometryVertices(geometries[geoIndex], "Clump geometry");
                clumpOffsets[geoIndex] = writeOffset;
                Array.Copy(geoVerts, 0, vertices, writeOffset, geoVerts.Length);
                writeOffset += geoVerts.Length;
            }
        }
        return (vertices, geometryVertexOffsets);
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