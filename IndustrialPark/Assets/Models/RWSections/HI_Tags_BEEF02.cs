using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Design;
using System.Runtime.InteropServices;
using IndustrialPark.Other;
using IndustrialPark.AssetEditors;
using Vector3 = SharpDX.Vector3;

namespace IndustrialPark.Assets;

public struct xJSPNodeInfo
{
    /// <summary>
    /// This is the value that will be placed in the <see cref="xClumpCollBSPTriangle.matIndex"/> field of all triangles.
    /// </summary>
    public int originalMatIndex { get; set; }
    /// <summary>
    /// Rendering flags
    /// </summary>
    public ushort nodeFlags { get; set; }
    public bool Visible
    {
        get => (nodeFlags & 1) != 0;
        set
        {
            if (value)
                nodeFlags |= 1;
            else
                unchecked { nodeFlags &= (ushort)~1; }
        }
    }

    public bool DisableZBufferWrite
    {
        get => (nodeFlags & 2) != 0;
        set
        {
            if (value)
                nodeFlags |= 2;
            else
                unchecked { nodeFlags &= (ushort)~2; }
        }
    }

    public bool DisableBackFaceCulling
    {
        get => (nodeFlags & 4) != 0;
        set
        {
            if (value)
                nodeFlags |= 4;
            else
                unchecked { nodeFlags &= (ushort)~4; }
        }
    }
    /// <summary>
    /// Only present in version 5 (>= TSSM)
    /// </summary>
    public short sortOrder { get; set; }

    [Browsable(false)]
    public int AlphaDiscard => DisableZBufferWrite ? 0 : ((nodeFlags >> 14) & 3) switch
    {
        1 => 100,
        2 => 150,
        3 => 200,
        _ => 0
    };
}

public struct xJSPNodeTreeBranch
{
    public ushort leftNode { get; set; }
    public ushort rightNode { get; set; }
    public byte leftType { get; set; }
    public byte rightType { get; set; }
    public ushort coord { get; set; }
    public float leftValue { get; set; }
    public float rightValue { get; set; }
}

public struct xJSPNodeTreeLeaf
{
    public int nodeIndex { get; set; }
    public int leafCount { get; set; }
    public Vector3 sup { get; set; }
    public Vector3 inf { get; set; }

    public BoundingBox BBox
    {
        get => new BoundingBox(inf, sup);
        set
        {
            sup = value.Maximum;
            inf = value.Minimum;
        }
    }
}

public class HI_Tags_BEEF02 : GenericAssetDataContainer
{
    public int RenderWareVersion;
    public Platform platform;

    /// <summary>
    /// Version 3 = BFBB. Version 5 = TSSM, Incredibles, ROTU, Ratproto
    /// </summary>
    [ReadOnly(true)]
    public int Version { get; set; }

    /// <summary>
    /// Rendering infos for all atomics 
    /// </summary>
    [Editor(typeof(AssetPropertyCollectionEditor), typeof(UITypeEditor))]
    public xJSPNodeInfo[] jspNodeList { get; set; }

    [Editor(typeof(AssetPropertyCollectionEditor), typeof(UITypeEditor))]
    public xJSPNodeTreeBranch[] branchNodes { get; set; }

    [Editor(typeof(AssetPropertyCollectionEditor), typeof(UITypeEditor))]
    public xJSPNodeTreeLeaf[] leafNodes { get; set; }

    /// <summary>
    /// Pre-calculated vertices, accessed by <see cref="xClumpCollBSPTriangle.meshVertIndex"/>
    /// </summary>
    [Editor(typeof(AssetPropertyCollectionEditor), typeof(UITypeEditor))]
    public Vertex3[] stripVecList { get; set; }

    /// <summary>
    /// 0x1 = Color <para/>
    /// 0x2 = Normal <para/>
    /// 0x4 = UV (int16) <para/>
    /// 0x8 = UV (float)
    /// </summary>
    public ushort VertDataFlags { get; set; }
    public ushort VertDataStride { get; set; }
    [Editor(typeof(AssetPropertyCollectionEditor), typeof(UITypeEditor))]
    public byte[] VertData { get; set; }

    public HI_Tags_BEEF02(EndianReader reader, Endianness endianness)
    {
        using (var leReader = reader.WithEndianness(Endianness.Little))
        {
            leReader.ReadInt32();
            leReader.ReadInt32();
            RenderWareVersion = leReader.ReadInt32();
            leReader.ReadChars(4);
        }

        using var dataReader = reader.WithEndianness(endianness);
        reader = dataReader;

        Version = reader.ReadInt32();
        int jspNodeCount = reader.ReadInt32();

        if (Version == 3)
            reader.BaseStream.Position += 12;
        else if (Version == 5)
        {
            reader.BaseStream.Position += 20;
            VertDataFlags = reader.ReadUInt16();
            VertDataStride = reader.ReadUInt16();
            reader.BaseStream.Position += 8;
        }

        jspNodeList = new xJSPNodeInfo[reader.RequireEntries(jspNodeCount, 8)];
        for (int i = 0; i < jspNodeCount; i++)
            if (Version == 3)
            {
                jspNodeList[i] = new xJSPNodeInfo()
                {
                    originalMatIndex = reader.ReadInt32(),
                    nodeFlags = (ushort)reader.ReadInt32(),
                };
            }
            else if (Version == 5)
            {
                jspNodeList[i] = new xJSPNodeInfo()
                {
                    originalMatIndex = reader.ReadInt32(),
                    nodeFlags = reader.ReadUInt16(),
                    sortOrder = reader.ReadInt16(),
                };
            }

        if (Version == 5)
        {
            int numBranchNodes = reader.ReadInt32();
            reader.BaseStream.Position += 4;
            int numLeafNodes = reader.ReadInt32();
            reader.BaseStream.Position += 4;

            branchNodes = new xJSPNodeTreeBranch[reader.RequireEntries(numBranchNodes, 16)];
            for (int i = 0; i < numBranchNodes; i++)
            {
                branchNodes[i] = new xJSPNodeTreeBranch()
                {
                    leftNode = reader.ReadUInt16(),
                    rightNode = reader.ReadUInt16(),
                    leftType = reader.ReadByte(),
                    rightType = reader.ReadByte(),
                    coord = reader.ReadUInt16(),
                    leftValue = reader.ReadSingle(),
                    rightValue = reader.ReadSingle(),
                };
            }

            leafNodes = new xJSPNodeTreeLeaf[reader.RequireEntries(numLeafNodes, 32)];
            for (int i = 0; i < numLeafNodes; i++)
            {
                leafNodes[i] = new xJSPNodeTreeLeaf()
                {
                    nodeIndex = reader.ReadInt32(),
                    leafCount = reader.ReadInt32(), // In vanilla this seems to contain garbage bytes often, like due to allocation
                    sup = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
                    inf = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle())
                };
            }

            int stripVecCount = reader.ReadInt32();
            stripVecList = new Vertex3[reader.RequireEntries(stripVecCount, 12)];
            for (int i = 0; i < stripVecCount; i++)
                stripVecList[i] = new Vertex3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

            if (VertDataFlags != 0)
                VertData = reader.ReadBytesChecked((long)VertDataStride * stripVecCount);
        }

    }

    public HI_Tags_BEEF02(GameVersion game, Platform platform) : this()
    {
        this.platform = platform;
        // Version 5 doesnt not load for some reason.
        // The game converts everything at runtime anyway as long as we don't use native data models
        Version = game == GameVersion.BFBB ? 3 : 5;
    }

    public HI_Tags_BEEF02()
    {
        jspNodeList = [];
        branchNodes = [];
        leafNodes = [];
        stripVecList = [];
    }

    public override void Serialize(EndianWriter writer)
    {
        var fileStart = writer.BaseStream.Position;
        writer.Write(new byte[12]);

        writer.WriteRawString("JSP\0");

        writer.Write(Version);
        writer.Write(jspNodeList.Length);

        if (Version == 3)
            writer.Write(new byte[12]);
        else if (Version == 5)
        {
            writer.Write(new byte[20]);
            writer.Write(VertDataFlags);
            writer.Write(VertDataStride);
            writer.Write(new byte[8]);
        }

        for (int i = 0; i < jspNodeList.Length; i++)
        {
            writer.Write(jspNodeList[i].originalMatIndex);
            if (Version == 3)
                writer.Write((int)jspNodeList[i].nodeFlags);
            else if (Version == 5)
            {
                writer.Write(jspNodeList[i].nodeFlags);
                writer.Write(jspNodeList[i].sortOrder);
            }
        }

        if (Version == 5)
        {
            writer.Write(branchNodes?.Length ?? 0);
            writer.Write(0);
            writer.Write(leafNodes?.Length ?? 0);
            writer.Write(0);

            for (int i = 0; i < branchNodes?.Length; i++)
            {
                writer.Write(branchNodes[i].leftNode);
                writer.Write(branchNodes[i].rightNode);
                writer.Write(branchNodes[i].leftType);
                writer.Write(branchNodes[i].rightType);
                writer.Write(branchNodes[i].coord);
                writer.Write(branchNodes[i].leftValue);
                writer.Write(branchNodes[i].rightValue);
            }

            for (int i = 0; i < leafNodes?.Length; i++) 
            {
                writer.Write(leafNodes[i].nodeIndex);
                writer.Write(leafNodes[i].leafCount);
                writer.Write(leafNodes[i].sup.X);
                writer.Write(leafNodes[i].sup.Y);
                writer.Write(leafNodes[i].sup.Z);
                writer.Write(leafNodes[i].inf.X);
                writer.Write(leafNodes[i].inf.Y);
                writer.Write(leafNodes[i].inf.Z);
            }

            writer.Write(stripVecList?.Length ?? 0);
            for (int i = 0; i < stripVecList?.Length; i++)
            {
                writer.Write(stripVecList[i].X);
                writer.Write(stripVecList[i].Y);
                writer.Write(stripVecList[i].Z);
            }

            if (VertDataFlags != 0)
                writer.Write(VertData);
        }

        var fileEnd = writer.BaseStream.Position;

        writer.BaseStream.Position = fileStart;
        using var leWriter = writer.WithEndianness(Endianness.Little);

        leWriter.Write((int)RenderWareFile.Section.HI_TAGS_BEEF02);
        leWriter.Write((uint)(fileEnd - fileStart - 0xC));
        leWriter.Write(RenderWareVersion);

        writer.BaseStream.Position = fileEnd;
    }

    #region JSPNodeTreeSplit

    private const float MAX_SPLIT = 1.0E38f;
    private const float MIN_SPLIT = -1.0E38f;

    private struct TempSplit
    {
        public TempSplitChild leftChild;
        public TempSplitChild rightChild;
        public int leftCount;
        public int rightCount;
        public int axis;
        public float leftValue;
        public float rightValue;
    }

    private struct TempSplitChild
    {
        public int node;
        public int type;
    }

    private static BoundingBox ComputeBoundingBox(Vertex3[] vertices)
    {
        if (vertices == null || vertices.Length == 0)
            return new BoundingBox(new Vector3(float.MaxValue), new Vector3(float.MinValue));

        return ComputeBoundingBox(vertices.AsSpan());
    }

    private static BoundingBox ComputeBoundingBox(List<Vertex3> vertices)
    {
        if (vertices == null || vertices.Count == 0)
            return new BoundingBox(new Vector3(float.MaxValue), new Vector3(float.MinValue));

        return ComputeBoundingBox(CollectionsMarshal.AsSpan(vertices));
    }

    private static BoundingBox ComputeBoundingBox(ReadOnlySpan<Vertex3> vertices)
    {
        float minX = float.MaxValue;
        float minY = float.MaxValue;
        float minZ = float.MaxValue;
        float maxX = float.MinValue;
        float maxY = float.MinValue;
        float maxZ = float.MinValue;

        for (int i = 0; i < vertices.Length; i++)
        {
            Vertex3 v = vertices[i];
            if (v.X < minX) minX = v.X;
            if (v.Y < minY) minY = v.Y;
            if (v.Z < minZ) minZ = v.Z;
            if (v.X > maxX) maxX = v.X;
            if (v.Y > maxY) maxY = v.Y;
            if (v.Z > maxZ) maxZ = v.Z;
        }

        return new BoundingBox(new Vector3(minX, minY, minZ), new Vector3(maxX, maxY, maxZ));
    }

    private static BoundingBox ComputeBoundingBox(List<Vertex4> vertices)
    {
        if (vertices == null || vertices.Count == 0)
            return new BoundingBox(new Vector3(float.MaxValue), new Vector3(float.MinValue));

        ReadOnlySpan<Vertex4> span = CollectionsMarshal.AsSpan(vertices);
        float minX = float.MaxValue;
        float minY = float.MaxValue;
        float minZ = float.MaxValue;
        float maxX = float.MinValue;
        float maxY = float.MinValue;
        float maxZ = float.MinValue;

        for (int i = 0; i < span.Length; i++)
        {
            Vertex4 v = span[i];
            if (v.X < minX) minX = v.X;
            if (v.Y < minY) minY = v.Y;
            if (v.Z < minZ) minZ = v.Z;
            if (v.X > maxX) maxX = v.X;
            if (v.Y > maxY) maxY = v.Y;
            if (v.Z > maxZ) maxZ = v.Z;
        }

        return new BoundingBox(new Vector3(minX, minY, minZ), new Vector3(maxX, maxY, maxZ));
    }

    private static NativeDataPLG_0510 FindNativeDataPLG(RWSection[] sections)
    {
        if (sections == null)
            return null;

        for (int i = 0; i < sections.Length; i++)
        {
            if (sections[i] is NativeDataPLG_0510 nativePLG)
                return nativePLG;
        }

        return null;
    }

    private float GetSplitVolumeSum(xJSPNodeTreeLeaf[] tleaf, int tleafIndex, int count, int axis, float coord)
    {
        int numLeft = 0;
        int numRight = 0;
        BoundingBox leftbox = new();
        BoundingBox rightbox = new();

        for (int i = 0; i < count; i++)
        {
            if (tleaf[tleafIndex + i].inf[axis] < coord)
            {
                if (numLeft == 0)
                    leftbox = new BoundingBox(tleaf[tleafIndex + i].inf, tleaf[tleafIndex + i].sup);
                else
                {
                    if (tleaf[tleafIndex + i].inf.X < leftbox.Minimum.X)
                        leftbox.Minimum.X = tleaf[tleafIndex + i].inf.X;
                    if (tleaf[tleafIndex + i].inf.Y < leftbox.Minimum.Y)
                        leftbox.Minimum.Y = tleaf[tleafIndex + i].inf.Y;
                    if (tleaf[tleafIndex + i].inf.Z < leftbox.Minimum.Z)
                        leftbox.Minimum.Z = tleaf[tleafIndex + i].inf.Z;
                    if (leftbox.Maximum.X <= tleaf[tleafIndex + i].sup.X)
                        leftbox.Maximum.X = tleaf[tleafIndex + i].sup.X;
                    if (leftbox.Maximum.Y <= tleaf[tleafIndex + i].sup.Y)
                        leftbox.Maximum.Y = tleaf[tleafIndex + i].sup.Y;
                    if (leftbox.Maximum.Z <= tleaf[tleafIndex + i].sup.Z)
                        leftbox.Maximum.Z = tleaf[tleafIndex + i].sup.Z;
                }
                numLeft++;
            }

            if (coord < tleaf[tleafIndex + i].sup[axis] || coord == tleaf[tleafIndex + i].inf[axis])
            {
                if (numRight == 0)
                    rightbox = new BoundingBox(tleaf[tleafIndex + i].inf, tleaf[tleafIndex + i].sup);
                else
                {
                    if (tleaf[tleafIndex + i].inf.X < rightbox.Minimum.X)
                        rightbox.Minimum.X = tleaf[tleafIndex + i].inf.X;
                    if (tleaf[tleafIndex + i].inf.Y < rightbox.Minimum.Y)
                        rightbox.Minimum.Y = tleaf[tleafIndex + i].inf.Y;
                    if (tleaf[tleafIndex + i].inf.Z < rightbox.Minimum.Z)
                        rightbox.Minimum.Z = tleaf[tleafIndex + i].inf.Z;
                    if (rightbox.Maximum.X <= tleaf[tleafIndex + i].sup.X)
                        rightbox.Maximum.X = tleaf[tleafIndex + i].sup.X;
                    if (rightbox.Maximum.Y <= tleaf[tleafIndex + i].sup.Y)
                        rightbox.Maximum.Y = tleaf[tleafIndex + i].sup.Y;
                    if (rightbox.Maximum.Z <= tleaf[tleafIndex + i].sup.Z)
                        rightbox.Maximum.Z = tleaf[tleafIndex + i].sup.Z;
                }
                numRight++;
            }
        }

        if (numLeft != count && numRight != count)
            return (leftbox.Size.X * leftbox.Size.Y * leftbox.Size.Z) + (rightbox.Size.X * rightbox.Size.Y * rightbox.Size.Z);
        else
            return MAX_SPLIT;
    }

    private bool ChooseSplit_MeanMinSum(xJSPNodeTreeLeaf[] tleaf, int count, int tleafIndex, out int bestaxis, out float bestcoord)
    {
        Vector3 mean = new();
        float bestvolume = MAX_SPLIT;
        Span<float> testarray = stackalloc float[3];
        bestaxis = 0;
        bestcoord = 0;

        for (int i = 0; i < count; i++)
            mean += tleaf[tleafIndex + i].inf + tleaf[tleafIndex + i].sup;
        mean /= count << 1;

        for (int axis = 0; axis < 3; axis++)
        {
            testarray[1] = mean[axis];
            testarray[0] = MIN_SPLIT;
            testarray[2] = MAX_SPLIT;

            for (int i = 0; i < count; i++)
            {
                float coord = tleaf[tleafIndex + i].inf[axis];
                if (coord <= testarray[1] && testarray[0] < coord)
                    testarray[0] = coord;
                if (coord < testarray[2] && testarray[1] <= coord)
                    testarray[2] = coord;
            }

            for (int i = 0; i < 3; i++)
            {
                float coord = GetSplitVolumeSum(tleaf, tleafIndex, count, axis, testarray[i]);
                if (coord < bestvolume)
                {
                    bestaxis = axis;
                    bestcoord = testarray[i];
                    bestvolume = coord;
                }
            }
        }

        return MAX_SPLIT == bestvolume;
    }

    private void RecurseSplitJSPNode(
        xJSPNodeTreeLeaf[] tleaf,
        int count,
        TempSplit[] tempSplits,
        ref int currSplitIndex,
        int parentSplitIndex,
        bool isRightChild,
        int tleafIndex)
    {
        if (count < 2 || ChooseSplit_MeanMinSum(tleaf, count, tleafIndex, out int bestaxis, out float bestcoord))
        {
            if (parentSplitIndex >= 0)
            {
                ref TempSplitChild child = ref isRightChild
                    ? ref tempSplits[parentSplitIndex].rightChild
                    : ref tempSplits[parentSplitIndex].leftChild;
                child.node = tleafIndex;
                child.type = 1;
            }
            tleaf[tleafIndex].leafCount = count;
        }
        else
        {
            int lastright = count;
            for (int i = 0; i < lastright; i++)
            {
                if (bestcoord <= 0.5 * (tleaf[tleafIndex + i].inf[bestaxis] + tleaf[tleafIndex + i].sup[bestaxis]))
                {
                    lastright--;
                    xJSPNodeTreeLeaf templeaf = tleaf[tleafIndex + i];
                    tleaf[tleafIndex + i] = tleaf[tleafIndex + lastright];
                    tleaf[tleafIndex + lastright] = templeaf;
                    i--;
                }
            }

            if (lastright == count || lastright == 0)
            {
                if (parentSplitIndex >= 0)
                {
                    ref TempSplitChild child = ref isRightChild
                        ? ref tempSplits[parentSplitIndex].rightChild
                        : ref tempSplits[parentSplitIndex].leftChild;
                    child.node = tleafIndex;
                    child.type = 1;
                }
                tleaf[tleafIndex].leafCount = count;
            }
            else
            {
                int splitIndex = currSplitIndex++;
                ref TempSplit split = ref tempSplits[splitIndex];
                split.axis = bestaxis;
                split.rightCount = count - lastright;
                split.leftCount = lastright;
                split.rightValue = MAX_SPLIT;
                split.leftValue = MIN_SPLIT;

                for (int i = 0; i < lastright; i++)
                {
                    if (split.leftValue <= tleaf[tleafIndex + i].sup[bestaxis])
                        split.leftValue = tleaf[tleafIndex + i].sup[bestaxis];
                }

                for (int i = lastright; i < count; i++)
                {
                    if (tleaf[tleafIndex + i].inf[bestaxis] <= split.rightValue)
                        split.rightValue = tleaf[tleafIndex + i].inf[bestaxis];
                }

                if (parentSplitIndex >= 0)
                {
                    ref TempSplitChild child = ref isRightChild
                        ? ref tempSplits[parentSplitIndex].rightChild
                        : ref tempSplits[parentSplitIndex].leftChild;
                    child.node = splitIndex;
                    child.type = 2;
                }

                RecurseSplitJSPNode(tleaf, lastright, tempSplits, ref currSplitIndex, splitIndex, false, tleafIndex);
                RecurseSplitJSPNode(tleaf, count - lastright, tempSplits, ref currSplitIndex, splitIndex, true, tleafIndex + lastright);
            }
        }
    }

    public void xJSPNodeTreeBuild(params Clump_0010[] clumps)
    {
        if (clumps == null || clumps.Length == 0)
        {
            branchNodes = [];
            leafNodes = [];
            return;
        }

        int totalAtomics = 0;
        for (int i = 0; i < clumps.Length; i++)
        {
            Atomic_0014[] atomicList = clumps[i]?.atomicList;
            if (atomicList != null)
                totalAtomics += atomicList.Length;
        }

        if (totalAtomics == 0)
        {
            branchNodes = [];
            leafNodes = [];
            return;
        }

        xJSPNodeTreeLeaf[] tleaf = new xJSPNodeTreeLeaf[totalAtomics];
        TempSplit[] tempSplits = new TempSplit[totalAtomics];
        int currSplitIndex = 0;

        int atomCount = 0;
        for (int clumpIndex = clumps.Length - 1; clumpIndex >= 0; clumpIndex--)
        {
            Clump_0010 clump = clumps[clumpIndex];
            Atomic_0014[] atomics = clump?.atomicList;
            if (atomics == null || atomics.Length == 0)
                continue;

            Geometry_000F[] geometries = clump.geometryList?.geometryList;
            for (int atomicIndex = atomics.Length - 1; atomicIndex >= 0; atomicIndex--)
            {
                Atomic_0014 atomic = atomics[atomicIndex];
                Geometry_000F geometry = null;
                if (atomic?.atomicStruct != null && geometries != null)
                {
                    int geometryIndex = atomic.atomicStruct.geometryIndex;
                    if (geometryIndex >= 0 && geometryIndex < geometries.Length)
                        geometry = geometries[geometryIndex];
                }

                NativeDataPLG_0510 nativePLG = FindNativeDataPLG(geometry?.geometryExtension?.extensionSectionList);

                BoundingBox bbox = new BoundingBox(new Vector3(MIN_SPLIT), new Vector3(MAX_SPLIT));
                if (nativePLG?.nativeDataStruct != null)
                {
                    switch (nativePLG.nativeDataStruct.nativeDataType)
                    {
                        case NativeDataType.GameCube:
                            NativeDataGC nativeDataGc = nativePLG.nativeDataStruct.nativeData;
                            if (nativeDataGc?.attr != null)
                            {
                                List<Vertex3> gcVertices = nativeDataGc.GetLinearVertices();
                                if (gcVertices is { Count: > 0 })
                                    bbox = ComputeBoundingBox(gcVertices);
                            }
                            break;
                        case NativeDataType.PS2:
                            NativeDataPS2 nativeDataPs2 = nativePLG.nativeDataStruct.nativeDataPs2;
                            if (nativeDataPs2?.Batches != null)
                            {
                                List<Vertex3> ps2Vertices = nativeDataPs2.GetLinearVerticesList();
                                if (ps2Vertices is { Count: > 0 })
                                {
                                    bbox = ComputeBoundingBox(ps2Vertices);
                                }
                                else
                                {
                                    List<Vertex4> ps2FlagVertices = nativeDataPs2.GetLinearVerticesFlagList();
                                    if (ps2FlagVertices is { Count: > 0 })
                                        bbox = ComputeBoundingBox(ps2FlagVertices);
                                }
                            }
                            break;
                        default:
                            throw new Exception("Unknown native data platform");
                    }
                }
                else if (geometry?.geometryStruct?.morphTargets is { Length: > 0 } morphTargets &&
                         morphTargets[0].vertices is { Length: > 0 } morphVertices)
                {
                    bbox = ComputeBoundingBox(morphVertices);
                }

                tleaf[atomCount].nodeIndex = atomCount;
                tleaf[atomCount].sup = bbox.Maximum;
                tleaf[atomCount].inf = bbox.Minimum;

                atomCount++;
            }
        }

        if (atomCount > 0)
            RecurseSplitJSPNode(tleaf, atomCount, tempSplits, ref currSplitIndex, -1, false, 0);

        branchNodes = new xJSPNodeTreeBranch[currSplitIndex];
        for (int i = 0; i < currSplitIndex; i++)
        {
            branchNodes[i].leftNode = (ushort)tempSplits[i].leftChild.node;
            branchNodes[i].leftType = (byte)tempSplits[i].leftChild.type;
            branchNodes[i].rightNode = (ushort)tempSplits[i].rightChild.node;
            branchNodes[i].rightType = (byte)tempSplits[i].rightChild.type;
            branchNodes[i].coord = (ushort)(tempSplits[i].axis * 4);
            branchNodes[i].leftValue = tempSplits[i].leftValue;
            branchNodes[i].rightValue = tempSplits[i].rightValue;
        }
        leafNodes = tleaf;
    }

    #endregion
}
