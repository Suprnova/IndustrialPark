using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Linq;

namespace IndustrialPark.Models;

using Triangle = RenderWareFile.Triangle;

public sealed class Collis_31 : Collis_Shared
{
    private RpCollBSPBranchNode[] branchNodes { get; set; }
    private RpCollBSPLeafNode[] leafNodes { get; set; }
    private ushort[] triangleMap { get; set; }

    public Collis_31() : base() { }

    public CollisionPLG_011D_Pre36001 RpCollisionGeometryBuildData(Geometry_000F geometry)
    {
        CollisionMeshValidator.ValidateGeometry(geometry, out var sourceVertices, out var sourceTriangles);
        ToUInt16Checked(sourceVertices.Length, "vertexCount");
        ToUInt16Checked(sourceTriangles.Length, "triangleCount");

        BuildData data = new BuildData(sourceVertices.Select(v => new Vector3(v.X, v.Y, v.Z)).ToArray(),
            sourceTriangles);
        BuildSector tree = BuildTreeGenerate(data);

        leafNodes = new RpCollBSPLeafNode[BuildTreeCountLeafNodes(tree)];
        branchNodes = new RpCollBSPBranchNode[leafNodes.Length - 1];

        int iBranch = 0;
        int iLeaf = 0;
        int numTotalPolygons = 0;

        ConvertNode(tree, ref iBranch, ref iLeaf, ref numTotalPolygons);

        Assert(iLeaf == leafNodes.Length, $"Leaf node count mismatch: expected {leafNodes.Length}, got {iLeaf}.");
        Assert(iBranch == branchNodes.Length, $"Branch node count mismatch: expected {branchNodes.Length}, got {iBranch}.");
        Assert(numTotalPolygons == data.numPolygons, $"Total polygon count mismatch: expected {data.numPolygons}, got {numTotalPolygons}.");

        triangleMap = new ushort[sourceTriangles.Length];
        for (int iTri = 0; iTri < sourceTriangles.Length; iTri++)
            triangleMap[iTri] = ToUInt16Checked(data.polygons[iTri].origIndex, "triangleMapIndex");

        return new CollisionPLG_011D_Pre36001(branchNodes, leafNodes, [.. triangleMap.Select(t => (int)t)]);
    }

    public CollisionPLG_011D_Pre36001 RpCollisionAtomicBuildData(AtomicSector_0009 atomic)
    {
        CollisionMeshValidator.ValidateAtomicSector(atomic, out var sourceVertices, out var sourceTriangles);
        ToUInt16Checked(sourceVertices.Length, "vertexCount");
        ToUInt16Checked(sourceTriangles.Length, "triangleCount");

        BuildData data = new BuildData(sourceVertices.Select(v => new Vector3(v.X, v.Y, v.Z)).ToArray(),
            sourceTriangles);
        BuildSector tree = BuildTreeGenerate(data);

        leafNodes = new RpCollBSPLeafNode[BuildTreeCountLeafNodes(tree)];
        branchNodes = new RpCollBSPBranchNode[leafNodes.Length - 1];

        int iBranch = 0;
        int iLeaf = 0;
        int numTotalPolygons = 0;

        ConvertNode(tree, ref iBranch, ref iLeaf, ref numTotalPolygons);

        Assert(iLeaf == leafNodes.Length, $"Leaf node count mismatch: expected {leafNodes.Length}, got {iLeaf}.");
        Assert(iBranch == branchNodes.Length, $"Branch node count mismatch: expected {branchNodes.Length}, got {iBranch}.");
        Assert(numTotalPolygons == data.numPolygons, $"Total polygon count mismatch: expected {data.numPolygons}, got {numTotalPolygons}.");

        triangleMap = new ushort[sourceTriangles.Length];
        for (int iTri = 0; iTri < sourceTriangles.Length; iTri++)
            triangleMap[iTri] = ToUInt16Checked(data.polygons[iTri].origIndex, "triangleMapIndex");

        return new CollisionPLG_011D_Pre36001(branchNodes, leafNodes, [.. triangleMap.Select(t => (int)t)]);
    }

    private ushort ConvertNode(BuildSector sector, ref int iBranch, ref int iLeaf, ref int numTotalPolygons)
    {
        if (sector.type < 0)
        {
            BuildPolySector polySector = (BuildPolySector)sector;
            ref RpCollBSPLeafNode node = ref leafNodes[iLeaf];

            node.numPolygons = polySector.numPolygons;
            node.firstPolygon = polySector.iFirstPolygon;

            numTotalPolygons += node.numPolygons;

            return ToUInt16Checked(iLeaf++, nameof(iLeaf));
        }
        else
        {
            BuildPlaneSector planeSector = (BuildPlaneSector)sector;
            ref RpCollBSPBranchNode branch = ref branchNodes[iBranch];

            branch.type = (SectorAxis)planeSector.type;
            branch.leftValue = planeSector.leftValue;
            branch.rightValue = planeSector.rightValue;
            branch.leftType = (planeSector.leftSubTree.type < 0) ? SectorType.rpCOLLBSP_LEAF_NODE : SectorType.rpCOLLBSP_BRANCH_NODE;
            branch.rightType = (planeSector.rightSubTree.type < 0) ? SectorType.rpCOLLBSP_LEAF_NODE : SectorType.rpCOLLBSP_BRANCH_NODE;

            ushort currentIndex = ToUInt16Checked(iBranch++, nameof(iBranch));

            branch.leftNode = ConvertNode(planeSector.leftSubTree, ref iBranch, ref iLeaf, ref numTotalPolygons);
            branch.rightNode = ConvertNode(planeSector.rightSubTree, ref iBranch, ref iLeaf, ref numTotalPolygons);

            return currentIndex;
        }
    }

}
