using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;

namespace IndustrialPark.Models;

public static class BSP_IO
{
    public static void ConvertBSPtoOBJ(string fileName, RWSection[] bspFile, bool flipUVs)
    {
        string materialLibrary = Path.ChangeExtension(fileName, "MTL");
        string fileNameWithoutExtension = Path.GetFileNameWithoutExtension(fileName);

        using StreamWriter objWriter = new StreamWriter(Path.ChangeExtension(fileName, "OBJ"), false);
        WriteBSPtoOBJ(
            objWriter,
            fileNameWithoutExtension,
            Path.GetFileName(materialLibrary),
            bspFile,
            flipUVs,
            materialList => WriteMaterialLib(materialList, materialLibrary));
    }

    internal static void WriteBSPtoOBJ(
        TextWriter objWriter,
        TextWriter mtlWriter,
        string objectName,
        string materialLibraryFileName,
        RWSection[] bspFile,
        bool flipUVs)
    {
        WriteBSPtoOBJ(
            objWriter,
            objectName,
            materialLibraryFileName,
            bspFile,
            flipUVs,
            materialList =>
            {
                if (mtlWriter != null)
                    WriteMaterialLib(materialList, mtlWriter);
            });
    }

    private static void WriteBSPtoOBJ(
        TextWriter objWriter,
        string objectName,
        string materialLibraryFileName,
        RWSection[] bspFile,
        bool flipUVs,
        Action<MaterialList_0008> writeMaterialLib)
    {
        if (bspFile == null)
            return;

        int totalVertexIndices = 1;
        List<Triangle> triangleList = new List<Triangle>();

        foreach (RWSection rw in bspFile)
        {
            if (rw is World_000B w)
            {
                objWriter.WriteLine("# Exported by Heroes Power Plant");
                objWriter.WriteLine("mtllib " + materialLibraryFileName);
                objWriter.WriteLine();
                if (w.firstWorldChunk?.sectionIdentifier == Section.AtomicSector)
                {
                    GetAtomicTriangleList(objWriter, (AtomicSector_0009)w.firstWorldChunk, ref triangleList, ref totalVertexIndices, flipUVs);
                }
                else if (w.firstWorldChunk?.sectionIdentifier == Section.PlaneSector)
                {
                    GetPlaneTriangleList(objWriter, (PlaneSector_000A)w.firstWorldChunk, ref triangleList, ref totalVertexIndices, flipUVs);
                }

                Material_0007[] materials = w.materialList?.materialList;
                int materialCount = materials?.Length ?? 0;
                List<Triangle>[] trianglesByMaterial = new List<Triangle>[materialCount];
                foreach (Triangle j in triangleList)
                {
                    if ((uint)j.materialIndex < (uint)materialCount)
                    {
                        trianglesByMaterial[j.materialIndex] ??= new List<Triangle>();
                        trianglesByMaterial[j.materialIndex].Add(j);
                    }
                }

                for (int i = 0; i < materialCount; i++)
                {
                    string materialName = AssimpMathAndMaterialHelpers.TryGetDiffuseTextureName(materials[i], out string diffuseTextureName)
                        ? diffuseTextureName
                        : "default";

                    objWriter.WriteLine("g " + objectName + "_" + materialName);
                    objWriter.WriteLine("usemtl " + materialName + "_m");

                    List<Triangle> materialTriangles = trianglesByMaterial[i];
                    if (materialTriangles != null)
                    {
                        foreach (Triangle j in materialTriangles)
                        {
                            WriteFaceLine(objWriter, j.vertex1, j.vertex2, j.vertex3);
                        }
                    }

                    objWriter.WriteLine();
                }

                if (w.materialList != null)
                    writeMaterialLib(w.materialList);
            }
        }
    }

    private static void GetPlaneTriangleList(TextWriter objWriter, PlaneSector_000A planeSection, ref List<Triangle> triangleList, ref int totalVertexIndices, bool flipUVs)
    {
        if (planeSection.leftSection is AtomicSector_0009 a1)
        {
            GetAtomicTriangleList(objWriter, a1, ref triangleList, ref totalVertexIndices, flipUVs);
        }
        else if (planeSection.leftSection is PlaneSector_000A p1)
        {
            GetPlaneTriangleList(objWriter, p1, ref triangleList, ref totalVertexIndices, flipUVs);
        }

        if (planeSection.rightSection is AtomicSector_0009 a2)
        {
            GetAtomicTriangleList(objWriter, a2, ref triangleList, ref totalVertexIndices, flipUVs);
        }
        else if (planeSection.rightSection is PlaneSector_000A p2)
        {
            GetPlaneTriangleList(objWriter, p2, ref triangleList, ref totalVertexIndices, flipUVs);
        }
    }

    private static void GetAtomicTriangleList(TextWriter objWriter, AtomicSector_0009 AtomicSector, ref List<Triangle> triangleList, ref int totalVertexIndices, bool flipUVs)
    {
        if (AtomicSector?.atomicSectorStruct == null)
            return;

        if (AtomicSector.atomicSectorStruct.isNativeData)
        {
            GetNativeTriangleList(objWriter, AtomicSector.atomicSectorExtension, ref triangleList, ref totalVertexIndices, flipUVs);
            return;
        }

        //Write vertex list to obj
        if (AtomicSector.atomicSectorStruct.vertexArray != null)
            foreach (Vertex3 i in AtomicSector.atomicSectorStruct.vertexArray)
                WriteVector3Line(objWriter, "v ", i);

        objWriter.WriteLine();

        //Write uv list to obj
        if (AtomicSector.atomicSectorStruct.uvArray != null)
        {
            if (flipUVs)
                foreach (Vertex2 i in AtomicSector.atomicSectorStruct.uvArray)
                    WriteUvLine(objWriter, i.X, -i.Y);
            else
                foreach (Vertex2 i in AtomicSector.atomicSectorStruct.uvArray)
                    WriteUvLine(objWriter, i.X, i.Y);
        }
        objWriter.WriteLine();

        // Write vcolors to obj
        if (AtomicSector.atomicSectorStruct.colorArray != null)
            foreach (Color i in AtomicSector.atomicSectorStruct.colorArray)
                WriteColorLine(objWriter, i);

        objWriter.WriteLine();

        if (AtomicSector.atomicSectorStruct.triangleArray != null)
        {
            triangleList.EnsureCapacity(triangleList.Count + AtomicSector.atomicSectorStruct.triangleArray.Length);
            foreach (RenderWareFile.Triangle i in AtomicSector.atomicSectorStruct.triangleArray)
            {
                triangleList.Add(new Triangle
                {
                    materialIndex = i.materialIndex,
                    vertex1 = i.vertex1 + totalVertexIndices,
                    vertex2 = i.vertex2 + totalVertexIndices,
                    vertex3 = i.vertex3 + totalVertexIndices,
                });
            }
        }

        if (AtomicSector.atomicSectorStruct.vertexArray != null)
            totalVertexIndices += AtomicSector.atomicSectorStruct.vertexArray.Length;
    }

    private static void GetNativeTriangleList(TextWriter objWriter, Extension_0003 extension, ref List<Triangle> triangleList, ref int totalVertexIndices, bool flipUVs)
    {
        NativeDataGC n = null;

        if (extension?.extensionSectionList != null)
        {
            foreach (RWSection rw in extension.extensionSectionList)
            {
                if (rw is BinMeshPLG_050E binmesh)
                {
                    if (binmesh.numMeshes == 0)
                        return;
                }
                if (rw is NativeDataPLG_0510 native)
                {
                    n = native.nativeDataStruct?.nativeData;
                }
            }
        }

        if (n == null)
            throw new InvalidDataException("Native atomic sector is missing NativeDataPLG_0510 GameCube native data.");

        if (n.attr == null || n.displayList == null)
            return;

        List<Vertex3> vertexList_init = new List<Vertex3>();
        List<Vertex3> normalList_init = new List<Vertex3>();
        List<Color> colorList_init = new List<Color>();
        List<Vertex2> textCoordList_init = new List<Vertex2>();

        foreach (VertexAttribute d in n.attr)
        {
            if (d == null)
                continue;

            if (d.attr == rwGCNVertexAttribute.rwGCNVA_POS)
            {
                if (d is VertexAttribute<Vertex3> dec && dec.entries != null)
                    vertexList_init.AddRange(dec.entries);
            }
            else if (d.attr == rwGCNVertexAttribute.rwGCNVA_NRM)
            {
                if (d is VertexAttribute<Vertex3> dec && dec.entries != null)
                    normalList_init.AddRange(dec.entries);
            }
            else if (d.attr == rwGCNVertexAttribute.rwGCNVA_CLR0)
            {
                if (d is VertexAttribute<RenderWareFile.Color> dec && dec.entries != null)
                    colorList_init.AddRange(dec.entries);
            }
            else if (d.attr == rwGCNVertexAttribute.rwGCNVA_TEX0)
            {
                if (d is VertexAttribute<Vertex2> dec && dec.entries != null)
                    textCoordList_init.AddRange(dec.entries);
            }
        }

        List<Vertex3> vertexList_final = new List<Vertex3>();
        List<Vertex3> normalList_final = new List<Vertex3>();
        List<Color> colorList_final = new List<Color>();
        List<Vertex2> textCoordList_final = new List<Vertex2>();

        foreach (TriangleDeclaration td in n.displayList)
        {
            if (td?.strips == null)
                continue;

            foreach (TriangleStrip tl in td.strips)
            {
                if (tl?.indices == null)
                    continue;

                vertexList_final.Clear();
                normalList_final.Clear();
                colorList_final.Clear();
                textCoordList_final.Clear();

                foreach (ushort[] objectList in tl.indices)
                {
                    if (objectList == null)
                        continue;

                    if (objectList.Length > n.attr.Length)
                        throw new InvalidDataException($"Native GameCube vertex entry has {objectList.Length} attribute indices, exceeding attribute table length {n.attr.Length}.");

                    for (int j = 0; j < objectList.Length; j++)
                    {
                        VertexAttribute attribute = n.attr[j];
                        if (attribute == null)
                            continue;

                        int attrIndex = objectList[j];
                        if (attribute.attr == rwGCNVertexAttribute.rwGCNVA_POS)
                        {
                            if ((uint)attrIndex >= (uint)vertexList_init.Count)
                                throw new InvalidDataException($"Native GameCube position index {attrIndex} is out of range (count: {vertexList_init.Count}).");
                            vertexList_final.Add(vertexList_init[attrIndex]);
                        }
                        else if (attribute.attr == rwGCNVertexAttribute.rwGCNVA_NRM)
                        {
                            if ((uint)attrIndex >= (uint)normalList_init.Count)
                                throw new InvalidDataException($"Native GameCube normal index {attrIndex} is out of range (count: {normalList_init.Count}).");
                            normalList_final.Add(normalList_init[attrIndex]);
                        }
                        else if (attribute.attr == rwGCNVertexAttribute.rwGCNVA_CLR0)
                        {
                            if ((uint)attrIndex >= (uint)colorList_init.Count)
                                throw new InvalidDataException($"Native GameCube color index {attrIndex} is out of range (count: {colorList_init.Count}).");
                            colorList_final.Add(colorList_init[attrIndex]);
                        }
                        else if (attribute.attr == rwGCNVertexAttribute.rwGCNVA_TEX0)
                        {
                            if ((uint)attrIndex >= (uint)textCoordList_init.Count)
                                throw new InvalidDataException($"Native GameCube UV index {attrIndex} is out of range (count: {textCoordList_init.Count}).");
                            textCoordList_final.Add(textCoordList_init[attrIndex]);
                        }
                    }
                }

                bool control = true;

                if (vertexList_final.Count > 2)
                    triangleList.EnsureCapacity(triangleList.Count + (vertexList_final.Count - 2));

                for (int i = 2; i < vertexList_final.Count; i++)
                {
                    if (control)
                    {
                        triangleList.Add(new Triangle
                        {
                            materialIndex = td.MaterialIndex,
                            vertex1 = i - 2 + totalVertexIndices,
                            vertex2 = i - 1 + totalVertexIndices,
                            vertex3 = i + totalVertexIndices
                        });
                    }
                    else
                    {
                        triangleList.Add(new Triangle
                        {
                            materialIndex = td.MaterialIndex,
                            vertex1 = i - 2 + totalVertexIndices,
                            vertex2 = i + totalVertexIndices,
                            vertex3 = i - 1 + totalVertexIndices
                        });
                    }
                    control = !control;
                }

                //Write vertex list to obj
                foreach (Vertex3 i in vertexList_final)
                    WriteVector3Line(objWriter, "v ", i);

                objWriter.WriteLine();

                //Write normal list to obj
                foreach (Vertex3 i in normalList_final)
                    WriteVector3Line(objWriter, "vn ", i);

                objWriter.WriteLine();

                //Write uv list to obj
                if (textCoordList_final.Count > 0)
                {
                    if (flipUVs)
                        foreach (Vertex2 i in textCoordList_final)
                            WriteUvLine(objWriter, i.X, -i.Y);
                    else
                        foreach (Vertex2 i in textCoordList_final)
                            WriteUvLine(objWriter, i.X, i.Y);
                }
                objWriter.WriteLine();

                // Write vcolors to obj
                if (colorList_final.Count > 0)
                    foreach (Color i in colorList_final)
                        WriteColorLine(objWriter, i);

                objWriter.WriteLine();

                totalVertexIndices += vertexList_final.Count;
            }
        }
    }

    private static void WriteVector3Line(TextWriter objWriter, ReadOnlySpan<char> prefix, Vertex3 v)
    {
        Span<char> buffer = stackalloc char[128];
        int pos = 0;
        if (TryAppendSpan(buffer, ref pos, prefix)
            && TryAppendFormatted(buffer, ref pos, v.X)
            && TryAppendChar(buffer, ref pos, ' ')
            && TryAppendFormatted(buffer, ref pos, v.Y)
            && TryAppendChar(buffer, ref pos, ' ')
            && TryAppendFormatted(buffer, ref pos, v.Z))
        {
            objWriter.WriteLine(buffer.Slice(0, pos));
            return;
        }

        objWriter.WriteLine(
            prefix.ToString()
            + v.X.ToString(CultureInfo.InvariantCulture) + " "
            + v.Y.ToString(CultureInfo.InvariantCulture) + " "
            + v.Z.ToString(CultureInfo.InvariantCulture));
    }

    private static void WriteUvLine(TextWriter objWriter, float u, float v)
    {
        Span<char> buffer = stackalloc char[128];
        int pos = 0;
        if (TryAppendSpan(buffer, ref pos, "vt ")
            && TryAppendFormatted(buffer, ref pos, u)
            && TryAppendChar(buffer, ref pos, ' ')
            && TryAppendFormatted(buffer, ref pos, v))
        {
            objWriter.WriteLine(buffer.Slice(0, pos));
            return;
        }

        objWriter.WriteLine(
            "vt "
            + u.ToString(CultureInfo.InvariantCulture) + " "
            + v.ToString(CultureInfo.InvariantCulture));
    }

    private static void WriteColorLine(TextWriter objWriter, Color c)
    {
        Span<char> buffer = stackalloc char[128];
        int pos = 0;
        if (TryAppendSpan(buffer, ref pos, "vc ")
            && TryAppendFormatted(buffer, ref pos, c.R)
            && TryAppendChar(buffer, ref pos, ' ')
            && TryAppendFormatted(buffer, ref pos, c.G)
            && TryAppendChar(buffer, ref pos, ' ')
            && TryAppendFormatted(buffer, ref pos, c.B)
            && TryAppendChar(buffer, ref pos, ' ')
            && TryAppendFormatted(buffer, ref pos, c.A))
        {
            objWriter.WriteLine(buffer.Slice(0, pos));
            return;
        }

        objWriter.WriteLine(
            "vc "
            + c.R.ToString(CultureInfo.InvariantCulture) + " "
            + c.G.ToString(CultureInfo.InvariantCulture) + " "
            + c.B.ToString(CultureInfo.InvariantCulture) + " "
            + c.A.ToString(CultureInfo.InvariantCulture));
    }

    private static void WriteFaceLine(TextWriter objWriter, int vertex1, int vertex2, int vertex3)
    {
        Span<char> buffer = stackalloc char[128];
        int pos = 0;
        if (TryAppendSpan(buffer, ref pos, "f ")
            && TryAppendFaceTriplet(buffer, ref pos, vertex1)
            && TryAppendChar(buffer, ref pos, ' ')
            && TryAppendFaceTriplet(buffer, ref pos, vertex2)
            && TryAppendChar(buffer, ref pos, ' ')
            && TryAppendFaceTriplet(buffer, ref pos, vertex3))
        {
            objWriter.WriteLine(buffer.Slice(0, pos));
            return;
        }

        string v1 = vertex1.ToString(CultureInfo.InvariantCulture);
        string v2 = vertex2.ToString(CultureInfo.InvariantCulture);
        string v3 = vertex3.ToString(CultureInfo.InvariantCulture);
        objWriter.WriteLine("f "
            + v1 + "/" + v1 + "/" + v1 + " "
            + v2 + "/" + v2 + "/" + v2 + " "
            + v3 + "/" + v3 + "/" + v3);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryAppendSpan(Span<char> buffer, ref int pos, ReadOnlySpan<char> text)
    {
        if (pos + text.Length > buffer.Length)
            return false;

        text.CopyTo(buffer.Slice(pos));
        pos += text.Length;
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryAppendChar(Span<char> buffer, ref int pos, char value)
    {
        if (pos >= buffer.Length)
            return false;

        buffer[pos++] = value;
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryAppendFormatted<T>(Span<char> buffer, ref int pos, T value)
        where T : ISpanFormattable
    {
        if (!value.TryFormat(buffer.Slice(pos), out int written, default, CultureInfo.InvariantCulture))
            return false;

        pos += written;
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryAppendFaceTriplet(Span<char> buffer, ref int pos, int vertexIndex)
    {
        Span<char> num = stackalloc char[16];
        if (!vertexIndex.TryFormat(num, out int len, default, CultureInfo.InvariantCulture))
            return false;

        int required = (len * 3) + 2;
        if (pos + required > buffer.Length)
            return false;

        ReadOnlySpan<char> formatted = num.Slice(0, len);
        formatted.CopyTo(buffer.Slice(pos));
        pos += len;
        buffer[pos++] = '/';
        formatted.CopyTo(buffer.Slice(pos));
        pos += len;
        buffer[pos++] = '/';
        formatted.CopyTo(buffer.Slice(pos));
        pos += len;
        return true;
    }

    private static void WriteMaterialLib(MaterialList_0008 materialList, string materialLibrary)
    {
        using StreamWriter mtlWriter = new StreamWriter(materialLibrary, false);
        WriteMaterialLib(materialList, mtlWriter);
    }

    internal static void WriteMaterialLib(MaterialList_0008 materialList, TextWriter mtlWriter)
    {
        mtlWriter.WriteLine("# Exported by Industrial Park");

        Material_0007[] materials = materialList?.materialList;
        if (materials == null)
            return;

        for (int i = 0; i < materials.Length; i++)
        {
            string materialName = AssimpMathAndMaterialHelpers.TryGetDiffuseTextureName(materials[i], out string diffuseTextureName)
                ? diffuseTextureName
                : "default";

            mtlWriter.WriteLine("newmtl " + materialName + "_m");
            mtlWriter.WriteLine("Ka 0.2 0.2 0.2");
            mtlWriter.WriteLine("Kd 0.8 0.8 0.8");
            mtlWriter.WriteLine("Ks 0 0 0");
            mtlWriter.WriteLine("Ns 10");
            mtlWriter.WriteLine("d 1.0");
            mtlWriter.WriteLine("illum 4");
            mtlWriter.WriteLine("map_Kd " + materialName + ".png");
            mtlWriter.WriteLine();
        }
    }
}