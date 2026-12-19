using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.IO;

namespace IndustrialPark.Models;

internal readonly struct GameCubeAttributeTable
{
    public VertexAttribute[] Attributes { get; init; }
    public List<Vertex3> Positions { get; init; }
    public List<Vertex3> Normals { get; init; }
    public List<Color> Colors { get; init; }
    public List<Vertex2> TexCoords0 { get; init; }
    public List<Vertex2> TexCoords1 { get; init; }

    public int PositionSlot { get; init; }
    public int NormalSlot { get; init; }
    public int ColorSlot { get; init; }
    public int TexCoord0Slot { get; init; }
    public int TexCoord1Slot { get; init; }

    public int PositionSlotCount { get; init; }
    public bool HasDuplicateNonLightmapSlots { get; init; }
    public bool HasDuplicateSlots { get; init; }
    public int MaxRequiredNonLightmapSlot { get; init; }

    public bool HasLightmapCoords => TexCoords1 != null && TexCoords1.Count > 0;
}

internal readonly struct GameCubeGroupedStrips
{
    public Dictionary<int, List<TriangleStrip>> StripsByMaterial { get; init; }
    public List<int> MaterialOrder { get; init; }
    public int EstimatedVertexCount { get; init; }
}

/// <summary>
/// Shared GameCube RenderWare native-data decoder consolidating Extension_0003 lookup,
/// attribute list merging, slot resolution, and display-list strip grouping.
/// </summary>
internal static class GameCubeNativeDataDecoder
{
    internal static bool TryExtractNativeData(
        Extension_0003 extension,
        out NativeDataGC gameCubeData,
        out NativeDataPS2 ps2Data,
        out bool hasEmptyBinMesh,
        bool requireTypedNativeData = true)
    {
        gameCubeData = null;
        ps2Data = null;
        hasEmptyBinMesh = false;

        RWSection[] sections = extension?.extensionSectionList;
        if (sections == null)
            return false;

        for (int i = 0; i < sections.Length; i++)
        {
            RWSection rw = sections[i];
            if (rw is BinMeshPLG_050E binmesh)
            {
                if (binmesh.numMeshes == 0)
                {
                    hasEmptyBinMesh = true;
                    gameCubeData = null;
                    ps2Data = null;
                    return false;
                }
            }

            if (rw is NativeDataPLG_0510 native)
            {
                if (native.nativeDataStruct != null)
                {
                    if (requireTypedNativeData)
                    {
                        if (native.nativeDataStruct.nativeDataType == NativeDataType.GameCube)
                            gameCubeData = native.nativeDataStruct.nativeData;
                        else if (native.nativeDataStruct.nativeDataType == NativeDataType.PS2)
                            ps2Data = native.nativeDataStruct.nativeDataPs2;
                    }
                    else
                    {
                        gameCubeData = native.nativeDataStruct.nativeData;
                        ps2Data = native.nativeDataStruct.nativeDataPs2;
                    }
                }

                if (requireTypedNativeData)
                    break;
            }
        }

        return gameCubeData != null || ps2Data != null;
    }

    internal static GameCubeAttributeTable ExtractAttributes(NativeDataGC nativeData) =>
        ExtractAttributes(nativeData?.attr);

    internal static GameCubeAttributeTable ExtractAttributes(VertexAttribute[] attributes)
    {
        List<Vertex3> positions = null;
        List<Vertex3> normals = null;
        List<Color> colors = null;
        List<Vertex2> texCoords0 = null;
        List<Vertex2> texCoords1 = null;

        bool copiedPositions = false;
        bool copiedNormals = false;
        bool copiedColors = false;
        bool copiedTexCoords0 = false;
        bool copiedTexCoords1 = false;

        int posSlot = -1;
        int nrmSlot = -1;
        int clrSlot = -1;
        int tex0Slot = -1;
        int tex1Slot = -1;
        int posSlotCount = 0;
        bool hasDuplicateNonLightmapSlots = false;
        bool hasDuplicateTex1Slot = false;

        if (attributes != null)
        {
            for (int i = 0; i < attributes.Length; i++)
            {
                VertexAttribute d = attributes[i];
                if (d == null)
                    continue;

                switch (d.attr)
                {
                    case rwGCNVertexAttribute.rwGCNVA_POS:
                        if (posSlot < 0)
                            posSlot = i;
                        else
                            hasDuplicateNonLightmapSlots = true;
                        posSlotCount++;
                        if (d is VertexAttribute<Vertex3> posAttr)
                            positions = CombineAttributeEntries(positions, posAttr.entries, ref copiedPositions);
                        break;
                    case rwGCNVertexAttribute.rwGCNVA_NRM:
                        if (nrmSlot < 0)
                            nrmSlot = i;
                        else
                            hasDuplicateNonLightmapSlots = true;
                        if (d is VertexAttribute<Vertex3> nrmAttr)
                            normals = CombineAttributeEntries(normals, nrmAttr.entries, ref copiedNormals);
                        break;
                    case rwGCNVertexAttribute.rwGCNVA_CLR0:
                        if (clrSlot < 0)
                            clrSlot = i;
                        else
                            hasDuplicateNonLightmapSlots = true;
                        if (d is VertexAttribute<Color> clrAttr)
                            colors = CombineAttributeEntries(colors, clrAttr.entries, ref copiedColors);
                        break;
                    case rwGCNVertexAttribute.rwGCNVA_TEX0:
                        if (tex0Slot < 0)
                            tex0Slot = i;
                        else
                            hasDuplicateNonLightmapSlots = true;
                        if (d is VertexAttribute<Vertex2> tex0Attr)
                            texCoords0 = CombineAttributeEntries(texCoords0, tex0Attr.entries, ref copiedTexCoords0);
                        break;
                    case rwGCNVertexAttribute.rwGCNVA_TEX1:
                        if (tex1Slot < 0)
                            tex1Slot = i;
                        else
                            hasDuplicateTex1Slot = true;
                        if (d is VertexAttribute<Vertex2> tex1Attr)
                            texCoords1 = CombineAttributeEntries(texCoords1, tex1Attr.entries, ref copiedTexCoords1);
                        break;
                }
            }
        }

        int maxRequiredNonLightmapSlot = Math.Max(Math.Max(posSlot, nrmSlot), Math.Max(clrSlot, tex0Slot));

        return new GameCubeAttributeTable
        {
            Attributes = attributes,
            Positions = positions,
            Normals = normals,
            Colors = colors,
            TexCoords0 = texCoords0,
            TexCoords1 = texCoords1,
            PositionSlot = posSlot,
            NormalSlot = nrmSlot,
            ColorSlot = clrSlot,
            TexCoord0Slot = tex0Slot,
            TexCoord1Slot = tex1Slot,
            PositionSlotCount = posSlotCount,
            HasDuplicateNonLightmapSlots = hasDuplicateNonLightmapSlots,
            HasDuplicateSlots = hasDuplicateNonLightmapSlots || hasDuplicateTex1Slot,
            MaxRequiredNonLightmapSlot = maxRequiredNonLightmapSlot
        };
    }

    internal static GameCubeGroupedStrips GroupStripsByMaterial(NativeDataGC nativeData)
    {
        var stripsByMaterial = new Dictionary<int, List<TriangleStrip>>();
        var materialOrder = new List<int>();
        int estimatedVertexCount = 0;

        if (nativeData?.displayList == null)
        {
            return new GameCubeGroupedStrips
            {
                StripsByMaterial = stripsByMaterial,
                MaterialOrder = materialOrder,
                EstimatedVertexCount = 0
            };
        }

        foreach (TriangleDeclaration td in nativeData.displayList)
        {
            if (td?.strips == null || td.strips.Count == 0)
                continue;

            List<TriangleStrip> materialStrips = null;
            for (int s = 0; s < td.strips.Count; s++)
            {
                TriangleStrip strip = td.strips[s];
                if (strip?.indices == null || strip.indices.Count == 0)
                    continue;

                if (materialStrips == null && !stripsByMaterial.TryGetValue(td.MaterialIndex, out materialStrips))
                {
                    materialStrips = new List<TriangleStrip>(td.strips.Count);
                    stripsByMaterial[td.MaterialIndex] = materialStrips;
                    materialOrder.Add(td.MaterialIndex);
                }

                materialStrips.Add(strip);
                estimatedVertexCount += strip.indices.Count + 3;
            }
        }

        return new GameCubeGroupedStrips
        {
            StripsByMaterial = stripsByMaterial,
            MaterialOrder = materialOrder,
            EstimatedVertexCount = estimatedVertexCount
        };
    }

    internal static bool IsValidVertexEntry(
        ushort[] objectList,
        VertexAttribute[] attributes,
        int positionCount,
        int normalCount,
        int colorCount,
        int texCoordCount)
    {
        if (objectList == null || attributes == null || objectList.Length > attributes.Length)
            return false;

        for (int j = 0; j < objectList.Length; j++)
        {
            VertexAttribute attribute = attributes[j];
            if (attribute == null)
                continue;

            int attrIndex = objectList[j];
            switch (attribute.attr)
            {
                case rwGCNVertexAttribute.rwGCNVA_POS:
                    if ((uint)attrIndex >= (uint)positionCount)
                        return false;
                    break;
                case rwGCNVertexAttribute.rwGCNVA_NRM:
                    if ((uint)attrIndex >= (uint)normalCount)
                        return false;
                    break;
                case rwGCNVertexAttribute.rwGCNVA_CLR0:
                    if ((uint)attrIndex >= (uint)colorCount)
                        return false;
                    break;
                case rwGCNVertexAttribute.rwGCNVA_TEX0:
                    if ((uint)attrIndex >= (uint)texCoordCount)
                        return false;
                    break;
            }
        }

        return true;
    }

    internal static void DecodeStripAttributesStrict(
        TriangleStrip strip,
        in GameCubeAttributeTable table,
        List<Vertex3> positionsOut,
        List<Vertex3> normalsOut,
        List<Color> colorsOut,
        List<Vertex2> texCoordsOut)
    {
        positionsOut.Clear();
        normalsOut.Clear();
        colorsOut.Clear();
        texCoordsOut.Clear();

        if (strip?.indices == null || table.Attributes == null)
            return;

        VertexAttribute[] attributes = table.Attributes;
        List<Vertex3> positions = table.Positions;
        List<Vertex3> normals = table.Normals;
        List<Color> colors = table.Colors;
        List<Vertex2> texCoords = table.TexCoords0;

        int posCount = positions?.Count ?? 0;
        int nrmCount = normals?.Count ?? 0;
        int clrCount = colors?.Count ?? 0;
        int uvCount = texCoords?.Count ?? 0;

        foreach (ushort[] objectList in strip.indices)
        {
            if (objectList == null)
                continue;

            if (objectList.Length > attributes.Length)
                throw new InvalidDataException($"Native GameCube vertex entry has {objectList.Length} attribute indices, exceeding attribute table length {attributes.Length}.");

            for (int j = 0; j < objectList.Length; j++)
            {
                VertexAttribute attribute = attributes[j];
                if (attribute == null)
                    continue;

                int attrIndex = objectList[j];
                switch (attribute.attr)
                {
                    case rwGCNVertexAttribute.rwGCNVA_POS:
                        if ((uint)attrIndex >= (uint)posCount)
                            throw new InvalidDataException($"Native GameCube position index {attrIndex} is out of range (count: {posCount}).");
                        positionsOut.Add(positions[attrIndex]);
                        break;
                    case rwGCNVertexAttribute.rwGCNVA_NRM:
                        if ((uint)attrIndex >= (uint)nrmCount)
                            throw new InvalidDataException($"Native GameCube normal index {attrIndex} is out of range (count: {nrmCount}).");
                        normalsOut.Add(normals[attrIndex]);
                        break;
                    case rwGCNVertexAttribute.rwGCNVA_CLR0:
                        if ((uint)attrIndex >= (uint)clrCount)
                            throw new InvalidDataException($"Native GameCube color index {attrIndex} is out of range (count: {clrCount}).");
                        colorsOut.Add(colors[attrIndex]);
                        break;
                    case rwGCNVertexAttribute.rwGCNVA_TEX0:
                        if ((uint)attrIndex >= (uint)uvCount)
                            throw new InvalidDataException($"Native GameCube UV index {attrIndex} is out of range (count: {uvCount}).");
                        texCoordsOut.Add(texCoords[attrIndex]);
                        break;
                }
            }
        }
    }

    internal static List<T> CombineAttributeEntries<T>(List<T> existing, List<T> incoming, ref bool copied)
    {
        if (incoming == null || incoming.Count == 0)
            return existing;

        if (existing == null)
            return incoming;

        if (!copied)
        {
            var combined = new List<T>(existing.Count + incoming.Count);
            combined.AddRange(existing);
            existing = combined;
            copied = true;
        }

        existing.AddRange(incoming);
        return existing;
    }
}
