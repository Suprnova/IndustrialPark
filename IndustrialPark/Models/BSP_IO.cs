using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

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

                int materialCount = w.materialList.materialList.Length;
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
                    string materialName = "default";
                    if (w.materialList.materialList[i].materialStruct.isTextured != 0)
                        materialName = w.materialList.materialList[i].texture.diffuseTextureName.stringString;

                    objWriter.WriteLine("g " + objectName + "_" + materialName);
                    objWriter.WriteLine("usemtl " + materialName + "_m");

                    List<Triangle> materialTriangles = trianglesByMaterial[i];
                    if (materialTriangles != null)
                    {
                        foreach (Triangle j in materialTriangles)
                        {
                            string v1 = j.vertex1.ToString(CultureInfo.InvariantCulture);
                            string v2 = j.vertex2.ToString(CultureInfo.InvariantCulture);
                            string v3 = j.vertex3.ToString(CultureInfo.InvariantCulture);
                            objWriter.WriteLine("f "
                                + v1 + "/" + v1 + "/" + v1 + " "
                                + v2 + "/" + v2 + "/" + v2 + " "
                                + v3 + "/" + v3 + "/" + v3);
                        }
                    }

                    objWriter.WriteLine();
                }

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
        if (AtomicSector.atomicSectorStruct.isNativeData)
        {
            GetNativeTriangleList(objWriter, AtomicSector.atomicSectorExtension, ref triangleList, ref totalVertexIndices, flipUVs);
            return;
        }

        //Write vertex list to obj
        if (AtomicSector.atomicSectorStruct.vertexArray != null)
            foreach (Vertex3 i in AtomicSector.atomicSectorStruct.vertexArray)
                objWriter.WriteLine("v "
                    + i.X.ToString(CultureInfo.InvariantCulture) + " "
                    + i.Y.ToString(CultureInfo.InvariantCulture) + " "
                    + i.Z.ToString(CultureInfo.InvariantCulture));

        objWriter.WriteLine();

        //Write uv list to obj
        if (AtomicSector.atomicSectorStruct.uvArray != null)
        {
            if (flipUVs)
                foreach (Vertex2 i in AtomicSector.atomicSectorStruct.uvArray)
                    objWriter.WriteLine("vt "
                        + i.X.ToString(CultureInfo.InvariantCulture) + " "
                        + (-i.Y).ToString(CultureInfo.InvariantCulture));
            else
                foreach (Vertex2 i in AtomicSector.atomicSectorStruct.uvArray)
                    objWriter.WriteLine("vt "
                        + i.X.ToString(CultureInfo.InvariantCulture) + " "
                        + i.Y.ToString(CultureInfo.InvariantCulture));
        }
        objWriter.WriteLine();

        // Write vcolors to obj
        if (AtomicSector.atomicSectorStruct.colorArray != null)
            foreach (Color i in AtomicSector.atomicSectorStruct.colorArray)
                objWriter.WriteLine("vc "
                    + i.R.ToString(CultureInfo.InvariantCulture) + " "
                    + i.G.ToString(CultureInfo.InvariantCulture) + " "
                    + i.B.ToString(CultureInfo.InvariantCulture) + " "
                    + i.A.ToString(CultureInfo.InvariantCulture));

        objWriter.WriteLine();

        if (AtomicSector.atomicSectorStruct.triangleArray != null)
        {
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

        List<Vertex3> vertexList_init = new List<Vertex3>();
        List<Vertex3> normalList_init = new List<Vertex3>();
        List<Color> colorList_init = new List<Color>();
        List<Vertex2> textCoordList_init = new List<Vertex2>();

        foreach (VertexAttribute d in n.attr)
        {
            if (d.attr == rwGCNVertexAttribute.rwGCNVA_POS)
            {
                var dec = (VertexAttribute<Vertex3>)d;
                foreach (var v in dec.entries)
                    vertexList_init.Add(v);
            }
            else if (d.attr == rwGCNVertexAttribute.rwGCNVA_NRM)
            {
                var dec = (VertexAttribute<Vertex3>)d;
                foreach (var v in dec.entries)
                    normalList_init.Add(v);
            }
            else if (d.attr == rwGCNVertexAttribute.rwGCNVA_CLR0)
            {
                var dec = (VertexAttribute<RenderWareFile.Color>)d;
                foreach (var c in dec.entries)
                    colorList_init.Add(c);
            }
            else if (d.attr == rwGCNVertexAttribute.rwGCNVA_TEX0)
            {
                var dec = (VertexAttribute<Vertex2>)d;
                foreach (var v in dec.entries)
                    textCoordList_init.Add(v);
            }
        }

        foreach (TriangleDeclaration td in n.displayList)
        {
            foreach (TriangleStrip tl in td.strips)
            {
                List<Vertex3> vertexList_final = new List<Vertex3>();
                List<Vertex3> normalList_final = new List<Vertex3>();
                List<Color> colorList_final = new List<Color>();
                List<Vertex2> textCoordList_final = new List<Vertex2>();

                foreach (ushort[] objectList in tl.indices)
                {
                    for (int j = 0; j < objectList.Length; j++)
                    {
                        if (n.attr[j].attr == rwGCNVertexAttribute.rwGCNVA_POS)
                        {
                            vertexList_final.Add(vertexList_init[objectList[j]]);
                        }
                        else if (n.attr[j].attr == rwGCNVertexAttribute.rwGCNVA_NRM)
                        {
                            normalList_final.Add(normalList_init[objectList[j]]);
                        }
                        else if (n.attr[j].attr == rwGCNVertexAttribute.rwGCNVA_CLR0)
                        {
                            colorList_final.Add(colorList_init[objectList[j]]);
                        }
                        else if (n.attr[j].attr == rwGCNVertexAttribute.rwGCNVA_TEX0)
                        {
                            textCoordList_final.Add(textCoordList_init[objectList[j]]);
                        }
                    }
                }

                bool control = true;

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
                    objWriter.WriteLine("v "
                        + i.X.ToString(CultureInfo.InvariantCulture) + " "
                        + i.Y.ToString(CultureInfo.InvariantCulture) + " "
                        + i.Z.ToString(CultureInfo.InvariantCulture));

                objWriter.WriteLine();

                //Write normal list to obj
                foreach (Vertex3 i in normalList_final)
                    objWriter.WriteLine("vn "
                        + i.X.ToString(CultureInfo.InvariantCulture) + " "
                        + i.Y.ToString(CultureInfo.InvariantCulture) + " "
                        + i.Z.ToString(CultureInfo.InvariantCulture));

                objWriter.WriteLine();

                //Write uv list to obj
                if (textCoordList_final.Count > 0)
                {
                    if (flipUVs)
                        foreach (Vertex2 i in textCoordList_final)
                            objWriter.WriteLine("vt "
                                + i.X.ToString(CultureInfo.InvariantCulture) + " "
                                + (-i.Y).ToString(CultureInfo.InvariantCulture));
                    else
                        foreach (Vertex2 i in textCoordList_final)
                            objWriter.WriteLine("vt "
                                + i.X.ToString(CultureInfo.InvariantCulture) + " "
                                + i.Y.ToString(CultureInfo.InvariantCulture));
                }
                objWriter.WriteLine();

                // Write vcolors to obj
                if (colorList_final.Count > 0)
                    foreach (Color i in colorList_final)
                        objWriter.WriteLine("vc "
                            + i.R.ToString(CultureInfo.InvariantCulture) + " "
                            + i.G.ToString(CultureInfo.InvariantCulture) + " "
                            + i.B.ToString(CultureInfo.InvariantCulture) + " "
                            + i.A.ToString(CultureInfo.InvariantCulture));

                objWriter.WriteLine();

                totalVertexIndices += vertexList_final.Count;
            }
        }
    }

    private static void WriteMaterialLib(MaterialList_0008 materialList, string materialLibrary)
    {
        using StreamWriter mtlWriter = new StreamWriter(materialLibrary, false);
        WriteMaterialLib(materialList, mtlWriter);
    }

    internal static void WriteMaterialLib(MaterialList_0008 materialList, TextWriter mtlWriter)
    {
        mtlWriter.WriteLine("# Exported by Industrial Park");

        for (int i = 0; i < materialList.materialList.Length; i++)
        {
            string materialName = "default";
            if (materialList.materialList[i].materialStruct.isTextured != 0)
                materialName = materialList.materialList[i].texture.diffuseTextureName.stringString;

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